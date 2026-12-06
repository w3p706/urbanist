using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using EaTool.Api.Services.Layout;
using Xunit;

namespace EaTool.Api.Tests;

/// <summary>
/// Pure geometry rules shared with the frontend (nodeSizing.ts / computeRowAlignedLayout).
/// The row-alignment expectations are identical to frontend/src/utils/__tests__/diagramAutoLayout.spec.ts
/// so both implementations are proven to compute the same layout.
/// </summary>
public sealed class DiagramGeometryTests
{
    [Theory]
    [InlineData(ElementTypes.ArchiMateApplicationComponent, true)]
    [InlineData(ElementTypes.UmlClass, true)]
    [InlineData(ElementTypes.BpmnTask, true)]
    [InlineData(ElementTypes.BpmnSubProcess, true)]
    [InlineData(ElementTypes.UmlLifeline, false)]
    [InlineData(ElementTypes.UmlExecutionSpecification, false)]
    [InlineData(ElementTypes.UmlCombinedFragment, false)]
    [InlineData(ElementTypes.UmlInitialNode, false)]
    [InlineData(ElementTypes.BpmnStartEvent, false)]
    [InlineData(ElementTypes.BpmnExclusiveGateway, false)]
    [InlineData(ElementTypes.BpmnPool, false)]
    [InlineData(ElementTypes.BpmnLane, false)]
    public void UsesFreeShapeSizeStep_MatchesFrontendRule(string elementType, bool expected)
    {
        Assert.Equal(expected, NodeSizing.UsesFreeShapeSizeStep(elementType));
    }

    [Fact]
    public void SnapAndCeilSize_UseTheTypeSpecificStep()
    {
        Assert.Equal(100, NodeSizing.SnapSize(ElementTypes.ArchiMateNode, 98));
        Assert.Equal(240, NodeSizing.SnapSize(ElementTypes.ArchiMateNode, 230));
        Assert.Equal(140, NodeSizing.CeilSize(ElementTypes.UmlClass, 125));
        Assert.Equal(130, NodeSizing.CeilSize(ElementTypes.BpmnLane, 125));
        Assert.Equal(90, NodeSizing.SnapToGrid(87));
    }

    [Fact]
    public void BpmnDefaultSizes_OfFreeShapes_UseTwentyPixelSteps()
    {
        foreach (var type in new[]
                 {
                     ElementTypes.BpmnTask, ElementTypes.BpmnSubProcess, ElementTypes.BpmnCallActivity,
                     ElementTypes.BpmnTextAnnotation, ElementTypes.BpmnGroup
                 })
        {
            var (w, h) = BpmnRelationshipMatrix.GetDefaultNodeSize(type);
            Assert.Equal(0, w % NodeSizing.FreeShapeSizeStep);
            Assert.Equal(0, h % NodeSizing.FreeShapeSizeStep);
        }
    }

    [Fact]
    public void RowAlignedLayout_MatchesFrontendReference()
    {
        Guid Id(int i) => new($"00000000-0000-0000-0000-{i:D12}");
        var nodes = new List<RowAlignedLayout.NodeInput>
        {
            new(Id(1), 500, 55, 220, 98),  // r0-a
            new(Id(3), 320, 220, 220, 98), // r1-b
            new(Id(2), 80, 200, 220, 98),  // r1-a
            new(Id(4), 640, 215, 220, 98), // r1-c
            new(Id(6), 450, 420, 220, 98), // r2-b
            new(Id(5), 120, 410, 220, 98), // r2-a
        };
        var edges = new List<RowAlignedLayout.EdgeInput>
        {
            new(Id(101), Id(1), Id(3)), // down
            new(Id(102), Id(5), Id(2)), // up
            new(Id(103), Id(2), Id(3)), // same row, left to right
            new(Id(104), Id(6), Id(5)), // same row, right to left
            new(Id(105), Id(2), Id(2)), // self loop -> skipped
            new(Id(106), Id(2), Id(999)), // unknown -> skipped
        };

        var res = RowAlignedLayout.Compute(nodes, edges);

        Assert.Equal(3, res.RowCount);
        var byId = res.Nodes.ToDictionary(n => n.NodeId);
        Assert.Equal((350d, 41d), (byId[Id(1)].X, byId[Id(1)].Y));
        Assert.Equal((40d, 271d), (byId[Id(2)].X, byId[Id(2)].Y));
        Assert.Equal((350d, 271d), (byId[Id(3)].X, byId[Id(3)].Y));
        Assert.Equal((660d, 271d), (byId[Id(4)].X, byId[Id(4)].Y));
        Assert.Equal((200d, 501d), (byId[Id(5)].X, byId[Id(5)].Y));
        Assert.Equal((510d, 501d), (byId[Id(6)].X, byId[Id(6)].Y));
        Assert.All(res.Nodes, n =>
        {
            Assert.Equal(0, (n.X + n.Width / 2) % 10);
            Assert.Equal(0, (n.Y + n.Height / 2) % 10);
        });

        Assert.Equal(
            new[]
            {
                (Id(101), EdgeHandles.Bottom, EdgeHandles.Top),
                (Id(102), EdgeHandles.Top, EdgeHandles.Bottom),
                (Id(103), EdgeHandles.Right, EdgeHandles.Left),
                (Id(104), EdgeHandles.Left, EdgeHandles.Right),
            },
            res.Edges.Select(e => (e.EdgeId, e.SourceHandle, e.TargetHandle)).ToArray());
    }

    [Fact]
    public void RowAlignedLayout_CentresShorterNodes_AndCentresNarrowerRows()
    {
        Guid Id(int i) => new($"00000000-0000-0000-0000-{i:D12}");
        var res = RowAlignedLayout.Compute(
            [
                new(Id(1), 10, 20, 320, 160),  // wide
                new(Id(2), 400, 30, 180, 80),  // short
                new(Id(3), 20, 240, 260, 110), // below
            ],
            [new(Id(10), Id(1), Id(3))]);

        var byId = res.Nodes.ToDictionary(n => n.NodeId);
        Assert.Equal(2, res.RowCount);
        Assert.Equal((40d, 40d), (byId[Id(1)].X, byId[Id(1)].Y));
        Assert.Equal((450d, 80d), (byId[Id(2)].X, byId[Id(2)].Y));
        Assert.Equal((210d, 335d), (byId[Id(3)].X, byId[Id(3)].Y));
        Assert.Equal((EdgeHandles.Bottom, EdgeHandles.Top), (res.Edges[0].SourceHandle, res.Edges[0].TargetHandle));
    }

    [Fact]
    public async Task AddViewNodeAndEdge_WithExplicitIds_RestoresOriginalIds_AndRejectsConflicts()
    {
        var jsonOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        using var factory = new TestWebApplicationFactory();
        var client = factory.CreateClient();
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("alice@example.com", "Demo1234!"));
        loginResp.EnsureSuccessStatusCode();
        var auth = (await loginResp.Content.ReadFromJsonAsync<AuthResponse>(jsonOpts))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);

        var project = (await (await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Undo ID Test", "Test")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(jsonOpts))!;
        var root = (await (await client.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(jsonOpts))!;
        var pkg = (await (await client.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "App"))).Content.ReadFromJsonAsync<PackageDto>(jsonOpts))!;
        var view = (await (await client.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg.Id, "Main View", ViewTypes.ArchiMateApplication))).Content.ReadFromJsonAsync<DiagramViewDto>(jsonOpts))!;

        var elA = (await (await client.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "App A"))).Content.ReadFromJsonAsync<ModelElementDto>(jsonOpts))!;
        var elB = (await (await client.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "App B"))).Content.ReadFromJsonAsync<ModelElementDto>(jsonOpts))!;

        var placedA = (await (await client.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes",
            new AddViewNodeRequest(elA.Id, 100, 100, 220, 100))).Content.ReadFromJsonAsync<AddViewNodeResponse>(jsonOpts))!;
        var placedB = (await (await client.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes",
            new AddViewNodeRequest(elB.Id, 420, 100, 220, 100))).Content.ReadFromJsonAsync<AddViewNodeResponse>(jsonOpts))!;

        var relResp = await client.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(
                elA.Id,
                elB.Id,
                RelationshipTypes.Flow,
                Name: "Data",
                ViewId: view.Id,
                SourceNodeId: placedA.Node.Id,
                TargetNodeId: placedB.Node.Id,
                SourceHandle: EdgeHandles.Right,
                TargetHandle: EdgeHandles.Left,
                Waypoints: [new EdgeWaypointDto(350, 150)]));
        Assert.Equal(HttpStatusCode.Created, relResp.StatusCode);
        var relResult = (await relResp.Content.ReadFromJsonAsync<CreateRelationshipResponse>(jsonOpts))!;
        Assert.NotNull(relResult.ViewEdge);
        var originalNodeId = placedB.Node.Id;
        var originalEdgeId = relResult.ViewEdge!.Id;

        // Conflict when trying to add a node or edge with an already-existing ID
        var dupNodeResp = await client.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes",
            new AddViewNodeRequest(elB.Id, 420, 100, 220, 100, AutoConnectExistingRelationships: false, Id: originalNodeId));
        Assert.Equal(HttpStatusCode.Conflict, dupNodeResp.StatusCode);

        var dupEdgeResp = await client.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/edges",
            new AddViewEdgeRequest(relResult.Relationship.Id, placedA.Node.Id, originalNodeId, EdgeHandles.Right, EdgeHandles.Left, [new EdgeWaypointDto(350, 150)], Id: originalEdgeId));
        Assert.Equal(HttpStatusCode.Conflict, dupEdgeResp.StatusCode);

        // Delete node B (also removes incident ViewEdge)
        var delResp = await client.DeleteAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/{originalNodeId}");
        Assert.Equal(HttpStatusCode.NoContent, delResp.StatusCode);

        // Restore node B and edge with their exact original IDs
        var restoreNodeResp = await client.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes",
            new AddViewNodeRequest(elB.Id, 420, 100, 220, 100, AutoConnectExistingRelationships: false, Id: originalNodeId));
        Assert.Equal(HttpStatusCode.Created, restoreNodeResp.StatusCode);
        var restoredNode = (await restoreNodeResp.Content.ReadFromJsonAsync<AddViewNodeResponse>(jsonOpts))!;
        Assert.Equal(originalNodeId, restoredNode.Node.Id);
        Assert.Empty(restoredNode.AddedEdges);

        var restoreEdgeResp = await client.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/edges",
            new AddViewEdgeRequest(relResult.Relationship.Id, placedA.Node.Id, originalNodeId, EdgeHandles.Right, EdgeHandles.Left, [new EdgeWaypointDto(350, 150)], Id: originalEdgeId));
        Assert.Equal(HttpStatusCode.Created, restoreEdgeResp.StatusCode);
        var restoredEdge = (await restoreEdgeResp.Content.ReadFromJsonAsync<ViewEdgeDto>(jsonOpts))!;
        Assert.Equal(originalEdgeId, restoredEdge.Id);
        Assert.NotNull(restoredEdge.Waypoints);
        Assert.Single(restoredEdge.Waypoints!);
        Assert.Equal(350, restoredEdge.Waypoints[0].X);
        Assert.Equal(150, restoredEdge.Waypoints[0].Y);
    }
}
