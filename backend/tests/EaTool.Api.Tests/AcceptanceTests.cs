using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class AcceptanceTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static async Task<HttpClient> CreateAuthenticatedClientAsync(
        TestWebApplicationFactory factory,
        string email,
        string password)
    {
        var client = factory.CreateClient();
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        loginResp.EnsureSuccessStatusCode();

        var auth = await loginResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions);
        Assert.NotNull(auth);
        Assert.False(string.IsNullOrWhiteSpace(auth!.Token));

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return client;
    }

    private static string FindRepoFile(params string[] relativeSegments)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(relativeSegments).ToArray());
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate {Path.Combine(relativeSegments)} from {AppContext.BaseDirectory}.");
    }

    [Fact]
    public async Task ArchiMateRelationshipEndpointsPersistRoundTripAndCascadeWithinOneView()
    {
        using var factory = new TestWebApplicationFactory();
        using var client = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        async Task<T> Create<T>(string url, object payload)
        {
            using var response = await client.PostAsJsonAsync(url, payload);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
        }

        var project = await Create<ProjectSummaryDto>("/api/projects", new CreateProjectRequest("Endpoint model"));
        var path = $"/api/projects/{project.Id}";
        var model = await Create<ModelRootDto>($"{path}/model-roots", new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate));
        var package = await Create<PackageDto>($"{path}/packages", new CreatePackageRequest(model.Id, null, "Business"));
        var view = await Create<DiagramViewDto>($"{path}/views", new CreateViewRequest(package.Id, "Original", ViewTypes.ArchiMateBusiness));
        var viewPath = $"{path}/views/{view.Id}";
        Task<CreateElementAndNodeResponse> AddElement(string type, string name) =>
            Create<CreateElementAndNodeResponse>($"{viewPath}/nodes/create-element", new CreateElementAndNodeRequest(package.Id, type, name));

        var source = await AddElement(ElementTypes.ArchiMateBusinessProcess, "Source");
        var target = await AddElement(ElementTypes.ArchiMateBusinessProcess, "Target");
        var grouping = await AddElement(ElementTypes.ArchiMateGrouping, "Grouping");
        var location = await AddElement(ElementTypes.ArchiMateLocation, "Location");
        var flow = await Create<CreateRelationshipResponse>($"{path}/relationships",
            new CreateRelationshipRequest(source.Element.Id, target.Element.Id, RelationshipTypes.Flow,
                Name: "Main flow", ViewId: view.Id, SourceNodeId: source.Node.Id, TargetNodeId: target.Node.Id));
        Assert.NotNull(flow.ViewEdge);
        var aggregation = new CreateRelationshipRequest(grouping.Element.Id, null, RelationshipTypes.Aggregation,
            Name: "Groups flow", ViewId: view.Id, SourceNodeId: grouping.Node.Id,
            TargetRelationshipId: flow.Relationship.Id, TargetEdgeId: flow.ViewEdge.Id);
        var link = await Create<CreateRelationshipResponse>($"{path}/relationships", aggregation);
        Assert.Equal(flow.Relationship.Id, link.Relationship.TargetRelationshipId);
        Assert.Null(link.Relationship.TargetElementId);
        Assert.Equal(flow.ViewEdge.Id, link.ViewEdge!.TargetEdgeId);

        await Create<CreateRelationshipResponse>($"{path}/relationships", aggregation with
        {
            Name = "Located flow", SourceElementId = location.Element.Id, SourceNodeId = location.Node.Id,
            RelationshipType = RelationshipTypes.Composition
        });
        await Create<CreateRelationshipResponse>($"{path}/relationships", aggregation with
        {
            Name = "Association to flow", SourceElementId = source.Element.Id, SourceNodeId = source.Node.Id,
            RelationshipType = RelationshipTypes.Association
        });
        var reverse = new CreateRelationshipRequest(null, target.Element.Id, RelationshipTypes.Association,
            Name: "Association from flow", ViewId: view.Id, TargetNodeId: target.Node.Id,
            SourceRelationshipId: flow.Relationship.Id, SourceEdgeId: flow.ViewEdge.Id);
        var reversed = await Create<CreateRelationshipResponse>($"{path}/relationships", reverse);
        Assert.Equal(flow.Relationship.Id, reversed.Relationship.SourceRelationshipId);
        Assert.Equal(flow.ViewEdge.Id, reversed.ViewEdge!.SourceEdgeId);

        foreach (var invalid in new[]
        {
            reverse with { RelationshipType = RelationshipTypes.Composition },
            aggregation with { SourceElementId = source.Element.Id, SourceNodeId = source.Node.Id },
            aggregation with { RelationshipType = RelationshipTypes.Realization },
            reverse with { TargetElementId = null, TargetRelationshipId = link.Relationship.Id, TargetNodeId = null, TargetEdgeId = link.ViewEdge.Id }
        })
        {
            using var response = await client.PostAsJsonAsync($"{path}/relationships", invalid);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var copiedView = await Create<DiagramViewDto>($"{viewPath}/duplicate", new { name = "Copy" });
        Assert.Equal(5, copiedView.Edges.Count);
        using var removeEdge = await client.DeleteAsync($"{viewPath}/edges/{flow.ViewEdge.Id}");
        Assert.Equal(HttpStatusCode.NoContent, removeEdge.StatusCode);

        var workspace = (await client.GetFromJsonAsync<ProjectWorkspaceDto>($"{path}/workspace", JsonOptions))!;
        Assert.Equal(5, workspace.Relationships.Count);
        Assert.Empty(workspace.Views.Single(v => v.Id == view.Id).Edges);
        Assert.Equal(5, workspace.Views.Single(v => v.Id == copiedView.Id).Edges.Count);

        var viewJson = await client.GetStringAsync($"{path}/views/{copiedView.Id}/export");
        using var viewImport = await client.PostAsync(
            $"{path}/views/import?targetPackageId={package.Id}&elementMatchMode=reuseById",
            new StringContent(viewJson, Encoding.UTF8, "application/json"));
        Assert.True(viewImport.IsSuccessStatusCode, await viewImport.Content.ReadAsStringAsync());
        var viewImportResult = (await viewImport.Content.ReadFromJsonAsync<ViewImportResultDto>(JsonOptions))!;
        Assert.Equal(5, viewImportResult.RelationshipsReused);
        Assert.Equal(0, viewImportResult.RelationshipsCreated);

        var xml = await client.GetStringAsync($"{path}/export/archimate");
        var xmlProject = await Create<ProjectSummaryDto>("/api/projects", new CreateProjectRequest("XML endpoint model"));
        using var xmlResponse = await client.PostAsync($"/api/projects/{xmlProject.Id}/import/archimate?mode=empty&strict=true",
            new StringContent(xml, Encoding.UTF8, "application/xml"));
        Assert.True(xmlResponse.IsSuccessStatusCode, await xmlResponse.Content.ReadAsStringAsync());
        var xmlModel = (await client.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{xmlProject.Id}/workspace", JsonOptions))!;
        var xmlFlow = xmlModel.Relationships.Single(r => r.Name == "Main flow");
        var xmlAggregation = xmlModel.Relationships.Single(r => r.Name == "Groups flow");
        Assert.Equal(xmlFlow.Id, xmlAggregation.TargetRelationshipId);
        var xmlView = xmlModel.Views.First(v => v.Edges.Count > 0);
        Assert.Equal(xmlView.Edges.Single(e => e.RelationshipId == xmlFlow.Id).Id,
            xmlView.Edges.Single(e => e.RelationshipId == xmlAggregation.Id).TargetEdgeId);

        var json = await client.GetStringAsync($"{path}/export");
        var importedProject = await Create<ProjectSummaryDto>("/api/projects", new CreateProjectRequest("Imported endpoint model"));
        var importedPath = $"/api/projects/{importedProject.Id}";
        var invalidJson = JsonNode.Parse(json)!;
        var invalidLink = invalidJson["relationships"]!.AsArray().Single(r => r!["name"]!.GetValue<string>() == "Groups flow")!;
        invalidLink["targetRelationshipId"] = invalidLink["id"]!.GetValue<string>();
        using var rejectedImport = await client.PostAsync($"{importedPath}/import",
            new StringContent(invalidJson.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, rejectedImport.StatusCode);
        using var importedResponse = await client.PostAsync($"{importedPath}/import", new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.True(importedResponse.IsSuccessStatusCode, await importedResponse.Content.ReadAsStringAsync());
        var imported = (await client.GetFromJsonAsync<ProjectWorkspaceDto>($"{importedPath}/workspace", JsonOptions))!;
        var importedFlow = imported.Relationships.Single(r => r.Name == "Main flow");
        var importedAggregation = imported.Relationships.Single(r => r.Name == "Groups flow");
        Assert.Equal(RelationshipTypes.Aggregation, importedAggregation.RelationshipType);
        Assert.Equal(importedFlow.Id, importedAggregation.TargetRelationshipId);
        var importedView = imported.Views.First(v => v.Edges.Count > 0);
        Assert.Equal(importedView.Edges.Single(e => e.RelationshipId == importedFlow.Id).Id,
            importedView.Edges.Single(e => e.RelationshipId == importedAggregation.Id).TargetEdgeId);

        using var deleteRelationship = await client.DeleteAsync($"{path}/relationships/{flow.Relationship.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteRelationship.StatusCode);
        var afterDelete = (await client.GetFromJsonAsync<ProjectWorkspaceDto>($"{path}/workspace", JsonOptions))!;
        Assert.Empty(afterDelete.Relationships);
        Assert.All(afterDelete.Views, item => Assert.Empty(item.Edges));
    }

    [Fact]
    public async Task AcceptanceTest1And3_MultiModel_SameElementInMultipleViews_CrossNotationLink_AndMixedView()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        // Create empty project
        var projResp = await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Gasportfolio Projekt", "Testprojekt"));
        Assert.Equal(HttpStatusCode.Created, projResp.StatusCode);
        var project = await projResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions);
        Assert.NotNull(project);
        Assert.True(project!.IsEmpty);

        // Create two models: ArchiMate and UML
        var archiRootResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate Anwendungslandschaft", ModelNotations.ArchiMate));
        Assert.Equal(HttpStatusCode.Created, archiRootResp.StatusCode);
        var archiRoot = (await archiRootResp.Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        var umlRootResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("UML Systemarchitektur", ModelNotations.Uml));
        Assert.Equal(HttpStatusCode.Created, umlRootResp.StatusCode);
        var umlRoot = (await umlRootResp.Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        // Create packages in different models
        var energiePkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(archiRoot.Id, null, "Energiewirtschaft"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var querschnittPkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(archiRoot.Id, null, "Querschnittssysteme"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var umlPkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(umlRoot.Id, null, "Gasportfolio Komponenten"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        // Create ArchiMate views "Nach Medium" and "Zeitreihen Betroffene Systeme"
        var nachMediumView = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(energiePkg.Id, "Nach Medium", ViewTypes.ArchiMateApplication))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var zeitreihenView = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(querschnittPkg.Id, "Zeitreihen Betroffene Systeme", ViewTypes.ArchiMateApplication))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        // Create ArchiMate application "Gasportfoliomanagement" directly on "Nach Medium"
        var gpmCreateResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{nachMediumView.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(
                PackageId: energiePkg.Id,
                ElementType: ElementTypes.ArchiMateApplicationComponent,
                Title: "Gasportfoliomanagement",
                Alias: "GPM",
                Description: "Zentrale Gasportfolio-Anwendung",
                Tags: [new ElementTagDto("domain", "Gas")],
                X: 120,
                Y: 140,
                Width: 220,
                Height: 90));
        Assert.Equal(HttpStatusCode.Created, gpmCreateResp.StatusCode);
        var gpmCreated = (await gpmCreateResp.Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        // Place the SAME semantic element in "Zeitreihen Betroffene Systeme" at a different position
        var placeSecondResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{zeitreihenView.Id}/nodes",
            new AddViewNodeRequest(gpmCreated.Element.Id, X: 460, Y: 220, Width: 220, Height: 90));
        Assert.Equal(HttpStatusCode.Created, placeSecondResp.StatusCode);
        var gpmNodeInZeitreihen = (await placeSecondResp.Content.ReadFromJsonAsync<AddViewNodeResponse>(JsonOptions))!;
        Assert.Equal(gpmCreated.Element.Id, gpmNodeInZeitreihen.Node.ElementId);

        // Create UML component diagram & UML component "Gasportfolio Core Service"
        var umlView = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(umlPkg.Id, "UML Komponentendiagramm", ViewTypes.UmlComponent))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var umlCompResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{umlView.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(
                PackageId: umlPkg.Id,
                ElementType: ElementTypes.UmlComponent,
                Title: "Gasportfolio Core Service",
                Alias: "GPM-CORE",
                X: 150,
                Y: 160));
        Assert.Equal(HttpStatusCode.Created, umlCompResp.StatusCode);
        var umlComp = (await umlCompResp.Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        // Link UML component to ArchiMate application (cross-model & cross-notation)
        var relResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(
                SourceElementId: umlComp.Element.Id,
                TargetElementId: gpmCreated.Element.Id,
                RelationshipType: RelationshipTypes.Realization,
                Name: "realisiert"));
        Assert.Equal(HttpStatusCode.Created, relResp.StatusCode);
        var relCreated = (await relResp.Content.ReadFromJsonAsync<CreateRelationshipResponse>(JsonOptions))!;
        Assert.Null(relCreated.ViewEdge);

        // Place the UML component (from model 2 / package 3) into ArchiMate view "Nach Medium" (from model 1 / package 1)
        // Auto-connect should automatically create a ViewEdge for the existing Realization relationship!
        var crossModelPlaceResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{nachMediumView.Id}/nodes",
            new AddViewNodeRequest(umlComp.Element.Id, X: 460, Y: 300, AutoConnectExistingRelationships: true));
        Assert.Equal(HttpStatusCode.Created, crossModelPlaceResp.StatusCode);
        var crossModelPlaced = (await crossModelPlaceResp.Content.ReadFromJsonAsync<AddViewNodeResponse>(JsonOptions))!;

        Assert.Single(crossModelPlaced.AddedEdges);
        Assert.Equal(relCreated.Relationship.Id, crossModelPlaced.AddedEdges[0].RelationshipId);
        Assert.Equal(crossModelPlaced.Node.Id, crossModelPlaced.AddedEdges[0].SourceNodeId);
        Assert.Equal(gpmCreated.Node.Id, crossModelPlaced.AddedEdges[0].TargetNodeId);

        // Reload workspace and verify everything
        var workspace = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        Assert.False(workspace.Project.IsEmpty);
        Assert.Equal(2, workspace.ModelRoots.Count);
        Assert.Equal(3, workspace.Packages.Count);
        Assert.Equal(2, workspace.Elements.Count);
        Assert.Single(workspace.Relationships);
        Assert.Equal(3, workspace.Views.Count);

        var loadedNachMedium = workspace.Views.Single(v => v.Id == nachMediumView.Id);
        var loadedZeitreihen = workspace.Views.Single(v => v.Id == zeitreihenView.Id);
        Assert.Equal(2, loadedNachMedium.Nodes.Count); // Elements from 2 different models/packages in one view
        Assert.Single(loadedNachMedium.Edges);
        Assert.Contains(loadedNachMedium.Nodes, n => n.ElementId == gpmCreated.Element.Id);
        Assert.Contains(loadedNachMedium.Nodes, n => n.ElementId == umlComp.Element.Id);
        Assert.Contains(loadedZeitreihen.Nodes, n => n.ElementId == gpmCreated.Element.Id);

        // Removing a node from a view must NOT delete the semantic element
        var removeNodeResp = await alice.DeleteAsync($"/api/projects/{project.Id}/views/{nachMediumView.Id}/nodes/{crossModelPlaced.Node.Id}");
        Assert.Equal(HttpStatusCode.NoContent, removeNodeResp.StatusCode);

        var workspaceAfterNodeRemove = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        Assert.Contains(workspaceAfterNodeRemove.Elements, e => e.Id == umlComp.Element.Id);
        Assert.Single(workspaceAfterNodeRemove.Views.Single(v => v.Id == umlView.Id).Nodes);
        Assert.Empty(workspaceAfterNodeRemove.Views.Single(v => v.Id == nachMediumView.Id).Edges);
    }

    [Fact]
    public async Task AcceptanceTest2And3_ConcurrentEditing_AliceRenamesElementWhileBobMovesNode_BothPersistCleanly()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");
        var bob = await CreateAuthenticatedClientAsync(factory, "bob@example.com", "Demo1234!");

        // Setup project with ArchiMate + UML models
        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Concurrency Projekt"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var archiRoot = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var umlRoot = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("UML", ModelNotations.Uml))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        var archiPkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(archiRoot.Id, null, "Energiewirtschaft"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var umlPkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(umlRoot.Id, null, "Komponenten"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var nachMediumView = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(archiPkg.Id, "Nach Medium", ViewTypes.ArchiMateApplication))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        var zeitreihenView = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(archiPkg.Id, "Zeitreihen Betroffene Systeme", ViewTypes.ArchiMateApplication))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        // Create "Gasportfoliomanagement" in "Nach Medium" and also place in "Zeitreihen Betroffene Systeme"
        var gpm = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{nachMediumView.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(
                PackageId: archiPkg.Id,
                ElementType: ElementTypes.ArchiMateApplicationComponent,
                Title: "Gasportfoliomanagement",
                Alias: "GPM",
                Description: "Ursprungsbeschreibung",
                Tags: [new ElementTagDto("domain", "Gas")],
                X: 100,
                Y: 100,
                Width: 220,
                Height: 90))).Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        var gpmInZeitreihen = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{zeitreihenView.Id}/nodes",
            new AddViewNodeRequest(gpm.Element.Id, X: 300, Y: 400, Width: 220, Height: 90))).Content.ReadFromJsonAsync<AddViewNodeResponse>(JsonOptions))!;

        // Create UML component and link it to GPM
        var umlComp = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(umlPkg.Id, ElementTypes.UmlComponent, "Gasportfolio Core Service", "GPM-CORE"))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        var umlRel = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(umlComp.Id, gpm.Element.Id, RelationshipTypes.Realization, "realisiert"))).Content.ReadFromJsonAsync<CreateRelationshipResponse>(JsonOptions))!;

        // Concurrently execute Alice's element rename/tag update AND Bob's node move on "Nach Medium"
        var aliceRenameTask = alice.PatchAsJsonAsync(
            $"/api/projects/{project.Id}/elements/{gpm.Element.Id}",
            new PatchElementRequest(
                Title: "Gasportfoliomanagement Nord",
                Alias: "", // explicitly clear alias to empty string while omitting description
                Tags: [new ElementTagDto("domain", "Gas"), new ElementTagDto("region", "Nord")]));

        var bobMoveTask = bob.PatchAsJsonAsync(
            $"/api/projects/{project.Id}/views/{nachMediumView.Id}/nodes/{gpm.Node.Id}/position",
            new PatchViewNodePositionRequest(X: 550, Y: 360));

        await Task.WhenAll(aliceRenameTask, bobMoveTask);

        var aliceResp = await aliceRenameTask;
        var bobResp = await bobMoveTask;
        Assert.Equal(HttpStatusCode.OK, aliceResp.StatusCode);
        Assert.Equal(HttpStatusCode.OK, bobResp.StatusCode);

        // Reload full workspace as Bob and verify BOTH concurrent changes persisted without overwriting each other
        var workspace = (await bob.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;

        var updatedElement = workspace.Elements.Single(e => e.Id == gpm.Element.Id);
        Assert.Equal("Gasportfoliomanagement Nord", updatedElement.Title);
        Assert.Equal("", updatedElement.Alias);
        Assert.Equal("Ursprungsbeschreibung", updatedElement.Description); // Omitted field preserved!
        Assert.Equal(2, updatedElement.Tags.Count);
        Assert.Contains(updatedElement.Tags, t => t.Key == "region" && t.Value == "Nord");

        // Both ArchiMate views reference the exact same updated elementId
        var nachMediumNode = workspace.Views.Single(v => v.Id == nachMediumView.Id).Nodes.Single(n => n.Id == gpm.Node.Id);
        var zeitreihenNode = workspace.Views.Single(v => v.Id == zeitreihenView.Id).Nodes.Single(n => n.Id == gpmInZeitreihen.Node.Id);

        Assert.Equal(gpm.Element.Id, nachMediumNode.ElementId);
        Assert.Equal(gpm.Element.Id, zeitreihenNode.ElementId);

        // ONLY "Nach Medium" changed position
        Assert.Equal(550, nachMediumNode.X);
        Assert.Equal(360, nachMediumNode.Y);
        Assert.Equal(220, nachMediumNode.Width);
        Assert.Equal(90, nachMediumNode.Height);

        Assert.Equal(300, zeitreihenNode.X);
        Assert.Equal(400, zeitreihenNode.Y);

        // UML link still points to the same UML component and renamed ArchiMate application
        var loadedRel = workspace.Relationships.Single(r => r.Id == umlRel.Relationship.Id);
        Assert.Equal(umlComp.Id, loadedRel.SourceElementId);
        Assert.Equal(gpm.Element.Id, loadedRel.TargetElementId);
    }

    [Fact]
    public async Task AcceptanceTest4_JsonImport_ImportsSampleFilePreservingIdsAndAllowsSubsequentEdits()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Imported Gasportfolio"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        Assert.True(project.IsEmpty);

        var samplePath = FindRepoFile("samples", "gasportfolio-example.v1.json");
        var sampleJson = await File.ReadAllTextAsync(samplePath, Encoding.UTF8);

        using var content = new StringContent(sampleJson, Encoding.UTF8, "application/json");
        var importResp = await alice.PostAsync($"/api/projects/{project.Id}/import", content);
        Assert.Equal(HttpStatusCode.OK, importResp.StatusCode);

        var importResult = await importResp.Content.ReadFromJsonAsync<ImportResultDto>(JsonOptions);
        Assert.NotNull(importResult);
        Assert.Equal(2, importResult!.ModelRootsImported);
        Assert.Equal(3, importResult.PackagesImported);
        Assert.Equal(6, importResult.ElementsImported);
        Assert.Equal(5, importResult.RelationshipsImported);
        Assert.Equal(3, importResult.ViewsImported);
        Assert.Equal(9, importResult.NodesImported);
        Assert.Equal(6, importResult.EdgesImported);

        var workspace = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        Assert.False(workspace.Project.IsEmpty);

        var gpmId = Guid.Parse("30000000-0000-4000-8000-000000000001");
        var umlCoreId = Guid.Parse("30000000-0000-4000-8000-000000000005");

        var gpmElement = workspace.Elements.Single(e => e.Id == gpmId);
        Assert.Equal("Gasportfoliomanagement", gpmElement.Title);
        Assert.Equal("GPM", gpmElement.Alias);

        // Both ArchiMate views reference the exact same elementId at different coordinates
        var nachMedium = workspace.Views.Single(v => v.Name == "Nach Medium");
        var zeitreihen = workspace.Views.Single(v => v.Name == "Zeitreihen Betroffene Systeme");

        var gpmInNachMedium = nachMedium.Nodes.Single(n => n.ElementId == gpmId);
        var gpmInZeitreihen = zeitreihen.Nodes.Single(n => n.ElementId == gpmId);
        Assert.NotEqual(gpmInNachMedium.X, gpmInZeitreihen.X);
        Assert.NotEqual(gpmInNachMedium.Y, gpmInZeitreihen.Y);

        // Cross-model UML component is also in "Nach Medium"
        Assert.Contains(nachMedium.Nodes, n => n.ElementId == umlCoreId);

        // UML-to-ArchiMate Realization relationship exists
        Assert.Contains(workspace.Relationships, r =>
            r.SourceElementId == umlCoreId &&
            r.TargetElementId == gpmId &&
            r.RelationshipType == RelationshipTypes.Realization);

        // Verify a new element can be added afterward via the normal REST API
        var energiePkgId = Guid.Parse("20000000-0000-4000-8000-000000000001");
        var newElResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(
                PackageId: energiePkgId,
                ElementType: ElementTypes.ArchiMateApplicationService,
                Title: "Fahrplanmanagement Service",
                Alias: "FMS"));
        Assert.Equal(HttpStatusCode.Created, newElResp.StatusCode);

        var workspaceAfterAdd = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        Assert.Equal(7, workspaceAfterAdd.Elements.Count);
        Assert.Contains(workspaceAfterAdd.Elements, e => e.Title == "Fahrplanmanagement Service");
    }

    [Fact]
    public async Task ImportValidation_SchemaViolation_BrokenReferenceRollback_AndNonEmptyConflict()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var samplePath = FindRepoFile("samples", "gasportfolio-example.v1.json");
        var sampleJson = await File.ReadAllTextAsync(samplePath, Encoding.UTF8);

        // 1. Schema violation -> exact jsonPath reported, project remains empty
        var emptyProject1 = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Schema Fail Project"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var badSchemaNode = JsonNode.Parse(sampleJson)!.AsObject();
        badSchemaNode["elements"]!.AsArray()[0]!.AsObject()["title"] = ""; // violates minLength: 1

        using (var content = new StringContent(badSchemaNode.ToJsonString(), Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PostAsync($"/api/projects/{emptyProject1.Id}/import", content);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);

            var errorBody = await resp.Content.ReadFromJsonAsync<ImportErrorResponse>(JsonOptions);
            Assert.NotNull(errorBody);
            Assert.Contains(errorBody!.Errors, e => e.JsonPath == "$.elements[0].title");
        }

        var wsAfterSchemaFail = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{emptyProject1.Id}/workspace", JsonOptions))!;
        Assert.True(wsAfterSchemaFail.Project.IsEmpty);
        Assert.Empty(wsAfterSchemaFail.ModelRoots);

        // 2. Broken elementId reference -> exact jsonPath + entityId reported, transaction rolled back / project stays completely empty
        var badRefNode = JsonNode.Parse(sampleJson)!.AsObject();
        var brokenNodeObj = badRefNode["views"]!.AsArray()[0]!.AsObject()["nodes"]!.AsArray()[0]!.AsObject();
        var expectedNodeId = brokenNodeObj["id"]!.GetValue<string>();
        brokenNodeObj["elementId"] = "99999999-0000-4000-8000-000000000099";

        using (var content = new StringContent(badRefNode.ToJsonString(), Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PostAsync($"/api/projects/{emptyProject1.Id}/import", content);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);

            var errorBody = await resp.Content.ReadFromJsonAsync<ImportErrorResponse>(JsonOptions);
            Assert.NotNull(errorBody);
            Assert.Contains(errorBody!.Errors, e =>
                e.JsonPath == "$.views[0].nodes[0].elementId" &&
                e.EntityId == expectedNodeId);
        }

        var wsAfterRefFail = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{emptyProject1.Id}/workspace", JsonOptions))!;
        Assert.True(wsAfterRefFail.Project.IsEmpty);
        Assert.Empty(wsAfterRefFail.ModelRoots);
        Assert.Empty(wsAfterRefFail.Packages);
        Assert.Empty(wsAfterRefFail.Elements);
        Assert.Empty(wsAfterRefFail.Views);

        // 3. Import valid JSON into emptyProject1, then attempt to import again -> 409 Conflict
        using (var validContent = new StringContent(sampleJson, Encoding.UTF8, "application/json"))
        {
            var okResp = await alice.PostAsync($"/api/projects/{emptyProject1.Id}/import", validContent);
            Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
        }

        using (var secondContent = new StringContent(sampleJson, Encoding.UTF8, "application/json"))
        {
            var conflictResp = await alice.PostAsync($"/api/projects/{emptyProject1.Id}/import", secondContent);
            Assert.Equal(HttpStatusCode.Conflict, conflictResp.StatusCode);

            var errorBody = await conflictResp.Content.ReadFromJsonAsync<ImportErrorResponse>(JsonOptions);
            Assert.NotNull(errorBody);
            Assert.NotEmpty(errorBody!.Errors);
        }
    }

    [Fact]
    public async Task HealthAuthAndElementCascadeDelete_WorkAsExpected()
    {
        using var factory = new TestWebApplicationFactory();
        var anonClient = factory.CreateClient();

        // Anonymous health check
        var healthResp = await anonClient.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);

        // Self-registration endpoint must no longer exist (provisioning only)
        var oldRegResp = await anonClient.PostAsJsonAsync("/api/auth/register",
            new { email = "carol@example.com", displayName = "Carol Meyer", password = "Secret123!" });
        Assert.Equal(HttpStatusCode.NotFound, oldRegResp.StatusCode);

        // SuperAdmin provisions Carol into the demo team as Editor
        var admin = await CreateAuthenticatedClientAsync(factory, "admin@example.com", "Admin1234!");
        var createUserResp = await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest(
                Email: "carol@example.com",
                DisplayName: "Carol Meyer",
                Password: "Secret123!",
                IsSuperAdmin: false,
                InitialTeamId: EaTool.Api.Data.DbSeeder.DefaultDemoTeamId,
                InitialTeamRole: TeamRoles.Editor));
        Assert.Equal(HttpStatusCode.Created, createUserResp.StatusCode);

        // Duplicate provisioning returns 409
        var dupUserResp = await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("carol@example.com", "Carol Duplicate", "Secret123!"));
        Assert.Equal(HttpStatusCode.Conflict, dupUserResp.StatusCode);

        // Login & /api/auth/me works with JWT
        var carolClient = await CreateAuthenticatedClientAsync(factory, "carol@example.com", "Secret123!");
        anonClient = carolClient;
        var me = await anonClient.GetFromJsonAsync<UserDto>("/api/auth/me", JsonOptions);
        Assert.NotNull(me);
        Assert.Equal("Carol Meyer", me!.DisplayName);
        Assert.Single(me.Memberships);
        Assert.Equal(TeamRoles.Editor, me.Memberships[0].Role);

        // Delete element cascades view nodes, relationships, and view edges cleanly
        var project = (await (await anonClient.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Cascade Test"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await anonClient.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("M1", ModelNotations.Mixed))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await anonClient.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "P1"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var view = (await (await anonClient.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg.Id, "V1", ViewTypes.ArchiMateApplication))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var e1 = (await (await anonClient.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "App A"))).Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        var e2 = (await (await anonClient.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "App B"))).Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        var relResp = await anonClient.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(
                e1.Element.Id,
                e2.Element.Id,
                RelationshipTypes.Serving,
                "serves",
                ViewId: view.Id,
                SourceNodeId: e1.Node.Id,
                TargetNodeId: e2.Node.Id));
        Assert.Equal(HttpStatusCode.Created, relResp.StatusCode);

        var delElResp = await anonClient.DeleteAsync($"/api/projects/{project.Id}/elements/{e1.Element.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delElResp.StatusCode);

        var ws = (await anonClient.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        Assert.Single(ws.Elements);
        Assert.Empty(ws.Relationships);
        Assert.Single(ws.Views[0].Nodes);
        Assert.Empty(ws.Views[0].Edges);

        // GET /api/projects returns project summary with accurate counts
        var projects = await anonClient.GetFromJsonAsync<List<ProjectSummaryDto>>("/api/projects", JsonOptions);
        Assert.NotNull(projects);
        var summary = Assert.Single(projects!, p => p.Id == project.Id);
        Assert.False(summary.IsEmpty);
        Assert.Equal(1, summary.ElementCount);
        Assert.Equal(1, summary.ViewCount);
    }

    [Fact]
    public async Task ImportValidation_CollectsMultipleSemanticErrors_DuplicatesCyclesAndEdgeMismatches()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Multi Error Import"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var samplePath = FindRepoFile("samples", "gasportfolio-example.v1.json");
        var sampleJson = await File.ReadAllTextAsync(samplePath, Encoding.UTF8);
        var doc = JsonNode.Parse(sampleJson)!.AsObject();

        // Introduce 3 distinct semantic errors simultaneously:
        // 1. Cyclic package hierarchy: packages[0].parentPackageId = packages[1].id, packages[1].parentPackageId = packages[0].id
        var pkgs = doc["packages"]!.AsArray();
        var pkg0Id = pkgs[0]!.AsObject()["id"]!.GetValue<string>();
        var pkg1Id = pkgs[1]!.AsObject()["id"]!.GetValue<string>();
        pkgs[0]!.AsObject()["parentPackageId"] = pkg1Id;
        pkgs[1]!.AsObject()["parentPackageId"] = pkg0Id;

        // 2. Duplicate entity ID: copy element[0].id into relationship[0].id
        var dupId = doc["elements"]!.AsArray()[0]!.AsObject()["id"]!.GetValue<string>();
        doc["relationships"]!.AsArray()[0]!.AsObject()["id"] = dupId;

        // 3. Mismatched edge sourceNodeId: swap sourceNodeId and targetNodeId on views[0].edges[0]
        var edge0 = doc["views"]!.AsArray()[0]!.AsObject()["edges"]!.AsArray()[0]!.AsObject();
        var origSource = edge0["sourceNodeId"]!.GetValue<string>();
        var origTarget = edge0["targetNodeId"]!.GetValue<string>();
        edge0["sourceNodeId"] = origTarget;
        edge0["targetNodeId"] = origSource;

        using var content = new StringContent(doc.ToJsonString(), Encoding.UTF8, "application/json");
        var resp = await alice.PostAsync($"/api/projects/{project.Id}/import", content);
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);

        var err = await resp.Content.ReadFromJsonAsync<ImportErrorResponse>(JsonOptions);
        Assert.NotNull(err);
        Assert.Contains(err!.Errors, e => e.JsonPath == "$.packages[0].parentPackageId");
        Assert.Contains(err.Errors, e => e.JsonPath == "$.relationships[0].id" && e.EntityId == dupId);
        Assert.Contains(err.Errors, e => e.JsonPath == "$.views[0].edges[0].sourceNodeId");

        // Project must remain completely empty
        var ws = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        Assert.True(ws.Project.IsEmpty);
    }

    [Fact]
    public async Task PackagePatch_PreservesOrClearsParentPackage_AndRejectsCycles()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Package Hierarchy Test"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        var parentPkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Parent"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var childPkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, parentPkg.Id, "Child"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        // Rename child without sending parentPackageId -> parentPackageId must stay intact
        using (var renameBody = new StringContent("""{"name":"Child Renamed"}""", Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PatchAsync($"/api/projects/{project.Id}/packages/{childPkg.Id}", renameBody);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var updated = (await resp.Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
            Assert.Equal("Child Renamed", updated.Name);
            Assert.Equal(parentPkg.Id, updated.ParentPackageId);
        }

        // Reject cycle: moving parent under child
        using (var cycleBody = new StringContent($"{{\"parentPackageId\":\"{childPkg.Id:D}\"}}", Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PatchAsync($"/api/projects/{project.Id}/packages/{parentPkg.Id}", cycleBody);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        }

        // Explicitly pass parentPackageId: null -> moves child to root level
        using (var clearParentBody = new StringContent("""{"parentPackageId":null}""", Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PatchAsync($"/api/projects/{project.Id}/packages/{childPkg.Id}", clearParentBody);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var updated = (await resp.Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
            Assert.Null(updated.ParentPackageId);
        }
    }

    [Fact]
    public async Task ParallelEdges_HandleSelection_WaypointsPatch_AndImportRoundtrip()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Parallel Edges Project"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Core"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var view = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg.Id, "Main", ViewTypes.ArchiMateApplication))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var compA = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "Comp A", X: 100, Y: 100)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        var compB = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "Comp B", X: 520, Y: 100)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        // 1. Create two parallel relationships A -> B and one reverse B -> A with explicit handles & waypoints
        var rel1Resp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(
                compA.Element.Id,
                compB.Element.Id,
                RelationshipTypes.Flow,
                "Marktdaten",
                ViewId: view.Id,
                SourceNodeId: compA.Node.Id,
                TargetNodeId: compB.Node.Id,
                SourceHandle: EdgeHandles.Right,
                TargetHandle: EdgeHandles.Left));
        Assert.Equal(HttpStatusCode.Created, rel1Resp.StatusCode);
        var rel1 = (await rel1Resp.Content.ReadFromJsonAsync<CreateRelationshipResponse>(JsonOptions))!;
        Assert.NotNull(rel1.ViewEdge);
        Assert.Equal(EdgeHandles.Right, rel1.ViewEdge!.SourceHandle);
        Assert.Equal(EdgeHandles.Left, rel1.ViewEdge.TargetHandle);
        Assert.Empty(rel1.ViewEdge.Waypoints!);

        var rel2Resp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(
                compA.Element.Id,
                compB.Element.Id,
                RelationshipTypes.Serving,
                "API",
                ViewId: view.Id,
                SourceNodeId: compA.Node.Id,
                TargetNodeId: compB.Node.Id,
                Waypoints: [new EdgeWaypointDto(310, 40)]));
        Assert.Equal(HttpStatusCode.Created, rel2Resp.StatusCode);
        var rel2 = (await rel2Resp.Content.ReadFromJsonAsync<CreateRelationshipResponse>(JsonOptions))!;
        Assert.NotNull(rel2.ViewEdge);
        Assert.Null(rel2.ViewEdge!.SourceHandle);
        Assert.Single(rel2.ViewEdge.Waypoints!);
        Assert.Equal(310, rel2.ViewEdge.Waypoints![0].X);
        Assert.Equal(40, rel2.ViewEdge.Waypoints[0].Y);

        var rel3Resp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(
                compB.Element.Id,
                compA.Element.Id,
                RelationshipTypes.Triggering,
                "Callback",
                ViewId: view.Id,
                SourceNodeId: compB.Node.Id,
                TargetNodeId: compA.Node.Id));
        Assert.Equal(HttpStatusCode.Created, rel3Resp.StatusCode);

        // 2. PATCH waypoints only -> preserves existing handles on edge 1
        using (var patchWp = new StringContent("""{"waypoints":[{"x":300,"y":60},{"x":380,"y":60}]}""", Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PatchAsync($"/api/projects/{project.Id}/views/{view.Id}/edges/{rel1.ViewEdge.Id}", patchWp);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var updated = (await resp.Content.ReadFromJsonAsync<ViewEdgeDto>(JsonOptions))!;
            Assert.Equal(EdgeHandles.Right, updated.SourceHandle);
            Assert.Equal(EdgeHandles.Left, updated.TargetHandle);
            Assert.Equal(2, updated.Waypoints!.Count);
            Assert.Equal(300, updated.Waypoints[0].X);
            Assert.Equal(380, updated.Waypoints[1].X);
        }

        // 3. PATCH sourceHandle to bottom and reset targetHandle to null -> preserves waypoints
        using (var patchHandles = new StringContent("""{"sourceHandle":"bottom","targetHandle":null}""", Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PatchAsync($"/api/projects/{project.Id}/views/{view.Id}/edges/{rel1.ViewEdge.Id}", patchHandles);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var updated = (await resp.Content.ReadFromJsonAsync<ViewEdgeDto>(JsonOptions))!;
            Assert.Equal(EdgeHandles.Bottom, updated.SourceHandle);
            Assert.Null(updated.TargetHandle);
            Assert.Equal(2, updated.Waypoints!.Count);
        }

        // 4. Reject invalid handle
        using (var badHandle = new StringContent("""{"sourceHandle":"diagonal"}""", Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PatchAsync($"/api/projects/{project.Id}/views/{view.Id}/edges/{rel1.ViewEdge.Id}", badHandle);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        }

        // 5. Clear waypoints explicitly
        using (var clearWp = new StringContent("""{"waypoints":[]}""", Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PatchAsync($"/api/projects/{project.Id}/views/{view.Id}/edges/{rel1.ViewEdge.Id}", clearWp);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var updated = (await resp.Content.ReadFromJsonAsync<ViewEdgeDto>(JsonOptions))!;
            Assert.Empty(updated.Waypoints!);
        }

        // 6. Verify workspace returns all 3 edges with persisted routing fields
        var ws = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        Assert.Equal(3, ws.Views.Single(v => v.Id == view.Id).Edges.Count);
        var loadedEdge1 = ws.Views.Single(v => v.Id == view.Id).Edges.Single(e => e.Id == rel1.ViewEdge.Id);
        Assert.Equal(EdgeHandles.Bottom, loadedEdge1.SourceHandle);
        Assert.Null(loadedEdge1.TargetHandle);
        Assert.Empty(loadedEdge1.Waypoints!);

        // 7. JSON import preserves optional sourceHandle, targetHandle, and waypoints
        var importProject = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Import Routing Test"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var samplePath = FindRepoFile("samples", "gasportfolio-example.v1.json");
        var sampleJson = await File.ReadAllTextAsync(samplePath, Encoding.UTF8);
        var doc = JsonNode.Parse(sampleJson)!.AsObject();
        var edge0 = doc["views"]!.AsArray()[0]!.AsObject()["edges"]!.AsArray()[0]!.AsObject();
        edge0["sourceHandle"] = "bottom";
        edge0["targetHandle"] = "top";
        edge0["waypoints"] = new JsonArray(new JsonObject { ["x"] = 250, ["y"] = 180 });
        var edge0Id = Guid.Parse(edge0["id"]!.GetValue<string>());

        using var importContent = new StringContent(doc.ToJsonString(), Encoding.UTF8, "application/json");
        var importResp = await alice.PostAsync($"/api/projects/{importProject.Id}/import", importContent);
        Assert.Equal(HttpStatusCode.OK, importResp.StatusCode);

        var importedWs = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{importProject.Id}/workspace", JsonOptions))!;
        var importedEdge = importedWs.Views.SelectMany(v => v.Edges).Single(e => e.Id == edge0Id);
        Assert.Equal("bottom", importedEdge.SourceHandle);
        Assert.Equal("top", importedEdge.TargetHandle);
        Assert.Single(importedEdge.Waypoints!);
        Assert.Equal(250, importedEdge.Waypoints![0].X);
        Assert.Equal(180, importedEdge.Waypoints[0].Y);
    }

    [Fact]
    public async Task AcceptanceTest9_ArchiMate32_FullMetamodel_StrictRelationshipMatrix_AndAttributes()
    {
        // 1. Verify full ArchiMate 3.2 + UML 2.5.1 + BPMN 2.0.2 metamodel counts (62 + 52 + 30 = 144 elements, 11 + 26 + 3 = 40 relationships, 7 + 14 + 2 = 23 view types)
        Assert.Equal(144, ElementTypes.Allowed.Count);
        Assert.Equal(62, ElementTypes.Allowed.Count(t => t.StartsWith("ArchiMate_", StringComparison.Ordinal)));
        Assert.Equal(52, ElementTypes.Allowed.Count(t => t.StartsWith("UML_", StringComparison.Ordinal)));
        Assert.Equal(30, ElementTypes.Allowed.Count(t => t.StartsWith("BPMN_", StringComparison.Ordinal)));
        Assert.Equal(40, RelationshipTypes.Allowed.Count);
        Assert.Equal(23, ViewTypes.Allowed.Count);

        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("ArchiMate 3.2 Volltest"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate 3.2 Modell", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Enterprise"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var view = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg.Id, "Schichtensicht", ViewTypes.ArchiMateLayered))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        Assert.Equal(ViewTypes.ArchiMateLayered, view.ViewType);

        // 2. Create elements across all ArchiMate 3.2 layers (Strategy, Motivation, Business, Application, Technology/Physical, Impl&Migration, Composite) + UML
        async Task<ModelElementDto> CreateEl(string type, string title)
        {
            var resp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
                new CreateElementRequest(pkg.Id, type, title));
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            return (await resp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        }

        var driver = await CreateEl(ElementTypes.ArchiMateDriver, "Energiewende");
        var goal = await CreateEl(ElementTypes.ArchiMateGoal, "Netzstabilität sichern");
        var outcome = await CreateEl(ElementTypes.ArchiMateOutcome, "Reduzierte Spitzenlast");
        var capability = await CreateEl(ElementTypes.ArchiMateCapability, "Dynamische Tarifierung");
        var appComp = await CreateEl(ElementTypes.ArchiMateApplicationComponent, "Energiedatenmanagement");
        var dataObj = await CreateEl(ElementTypes.ArchiMateDataObject, "Lastgang");
        var material = await CreateEl(ElementTypes.ArchiMateMaterial, "Erdgas");
        var equipment = await CreateEl(ElementTypes.ArchiMateEquipment, "Messstation");
        var plateau = await CreateEl(ElementTypes.ArchiMatePlateau, "Zielarchitektur 2027");
        var umlComp = await CreateEl(ElementTypes.UmlComponent, "EDM-Worker");

        // 3. Valid ArchiMate 3.2 relationships including 3.2-specific rules & attributes
        // Driver -> Goal via Influence with modifier "++"
        var influenceResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(driver.Id, goal.Id, RelationshipTypes.Influence, "treibt", InfluenceModifier: "++"));
        Assert.Equal(HttpStatusCode.Created, influenceResp.StatusCode);
        var influence = (await influenceResp.Content.ReadFromJsonAsync<CreateRelationshipResponse>(JsonOptions))!;
        Assert.Equal("++", influence.Relationship.InfluenceModifier);

        // ApplicationComponent -> DataObject via Access with AccessType ReadWrite
        var accessResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(appComp.Id, dataObj.Id, RelationshipTypes.Access, "verwaltet", AccessType: AccessTypes.ReadWrite));
        Assert.Equal(HttpStatusCode.Created, accessResp.StatusCode);
        var access = (await accessResp.Content.ReadFromJsonAsync<CreateRelationshipResponse>(JsonOptions))!;
        Assert.Equal(AccessTypes.ReadWrite, access.Relationship.AccessType);

        // ArchiMate 3.2 new rule: Plateau -> Outcome via Composition
        var plateauOutcomeResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(plateau.Id, outcome.Id, RelationshipTypes.Composition));
        Assert.Equal(HttpStatusCode.Created, plateauOutcomeResp.StatusCode);

        // ArchiMate 3.2 new rule: Material -> Equipment via Realization
        var matEquipResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(material.Id, equipment.Id, RelationshipTypes.Realization));
        Assert.Equal(HttpStatusCode.Created, matEquipResp.StatusCode);

        // Directed Association (ArchiMate 3.1/3.2)
        var assocResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(capability.Id, goal.Id, RelationshipTypes.Association, "unterstützt", IsDirected: true));
        Assert.Equal(HttpStatusCode.Created, assocResp.StatusCode);
        var assoc = (await assocResp.Content.ReadFromJsonAsync<CreateRelationshipResponse>(JsonOptions))!;
        Assert.True(assoc.Relationship.IsDirected);

        // 4. Reject invalid ArchiMate 3.2 relationships
        // DataObject -> Driver via Serving is NOT allowed in ArchiMate 3.2
        var invalidServingResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(dataObj.Id, driver.Id, RelationshipTypes.Serving));
        Assert.Equal(HttpStatusCode.BadRequest, invalidServingResp.StatusCode);

        // UML-only Dependency between two ArchiMate elements is NOT allowed under strict ArchiMate 3.2 mode
        var invalidDepResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(appComp.Id, capability.Id, RelationshipTypes.Dependency));
        Assert.Equal(HttpStatusCode.BadRequest, invalidDepResp.StatusCode);

        // Invalid attribute for relationship type (AccessType on Serving)
        var invalidAttrResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(appComp.Id, capability.Id, RelationshipTypes.Realization, AccessType: AccessTypes.Read));
        Assert.Equal(HttpStatusCode.BadRequest, invalidAttrResp.StatusCode);

        // 5. Cross-notation ArchiMate <-> UML remains flexible (Trace & Dependency allowed)
        var crossResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(umlComp.Id, appComp.Id, RelationshipTypes.Trace, "umgesetzt durch"));
        Assert.Equal(HttpStatusCode.Created, crossResp.StatusCode);

        // 6. PATCH relationship updates type & 3.2 attributes and re-validates
        using (var patchContent = new StringContent("""{"accessType":"Read","name":"liest"}""", Encoding.UTF8, "application/json"))
        {
            var patchResp = await alice.PatchAsync($"/api/projects/{project.Id}/relationships/{access.Relationship.Id}", patchContent);
            Assert.Equal(HttpStatusCode.OK, patchResp.StatusCode);
            var patched = (await patchResp.Content.ReadFromJsonAsync<ModelRelationshipDto>(JsonOptions))!;
            Assert.Equal(AccessTypes.Read, patched.AccessType);
            Assert.Equal("liest", patched.Name);
        }

        // PATCH relationship to invalid type for (ApplicationComponent -> DataObject) fails
        using (var badPatch = new StringContent("""{"relationshipType":"Serving"}""", Encoding.UTF8, "application/json"))
        {
            var patchResp = await alice.PatchAsync($"/api/projects/{project.Id}/relationships/{access.Relationship.Id}", badPatch);
            Assert.Equal(HttpStatusCode.BadRequest, patchResp.StatusCode);
        }

        // 7. Changing ElementType of DataObject to Driver would break Access from ApplicationComponent -> rejected
        var badTypeChange = await alice.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{dataObj.Id}",
            new PatchElementRequest(ElementType: ElementTypes.ArchiMateDriver));
        Assert.Equal(HttpStatusCode.BadRequest, badTypeChange.StatusCode);
    }

    [Fact]
    public async Task AcceptanceTest10_JsonImport_SameModelIntoSecondProject_RemapsCollidingIdsCleanly()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var project1 = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Import Copy 1"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var project2 = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Import Copy 2"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var samplePath = FindRepoFile("samples", "gasportfolio-example.v1.json");
        var sampleJson = await File.ReadAllTextAsync(samplePath, Encoding.UTF8);

        // First import preserves original UUIDs
        using (var content1 = new StringContent(sampleJson, Encoding.UTF8, "application/json"))
        {
            var resp1 = await alice.PostAsync($"/api/projects/{project1.Id}/import", content1);
            Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);
        }

        // Second import of identical JSON into a different project succeeds by remapping colliding IDs
        using (var content2 = new StringContent(sampleJson, Encoding.UTF8, "application/json"))
        {
            var resp2 = await alice.PostAsync($"/api/projects/{project2.Id}/import", content2);
            Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);

            var result2 = (await resp2.Content.ReadFromJsonAsync<ImportResultDto>(JsonOptions))!;
            Assert.Equal(2, result2.ModelRootsImported);
            Assert.Equal(3, result2.PackagesImported);
            Assert.Equal(6, result2.ElementsImported);
            Assert.Equal(5, result2.RelationshipsImported);
            Assert.Equal(3, result2.ViewsImported);
            Assert.Equal(9, result2.NodesImported);
            Assert.Equal(6, result2.EdgesImported);
        }

        var ws1 = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project1.Id}/workspace", JsonOptions))!;
        var ws2 = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project2.Id}/workspace", JsonOptions))!;

        var originalGpmId = Guid.Parse("30000000-0000-4000-8000-000000000001");
        Assert.Contains(ws1.Elements, e => e.Id == originalGpmId);
        Assert.DoesNotContain(ws2.Elements, e => e.Id == originalGpmId);
        Assert.Equal(ws1.Elements.Count, ws2.Elements.Count);
        Assert.Equal(ws1.Relationships.Count, ws2.Relationships.Count);
        Assert.Equal(ws1.Views.Count, ws2.Views.Count);

        // Ensure all remapped internal references in project 2 remain consistent
        var ws2ElementIds = ws2.Elements.Select(e => e.Id).ToHashSet();
        var ws2RelIds = ws2.Relationships.Select(r => r.Id).ToHashSet();
        Assert.All(ws2.Relationships, r =>
        {
            Assert.Contains(r.SourceElementId!.Value, ws2ElementIds);
            Assert.Contains(r.TargetElementId!.Value, ws2ElementIds);
        });
        Assert.All(ws2.Views, v =>
        {
            var nodeIds = v.Nodes.Select(n => n.Id).ToHashSet();
            Assert.All(v.Nodes, n => Assert.Contains(n.ElementId, ws2ElementIds));
            Assert.All(v.Edges, e =>
            {
                Assert.Contains(e.RelationshipId, ws2RelIds);
                Assert.Contains(e.SourceNodeId!.Value, nodeIds);
                Assert.Contains(e.TargetNodeId!.Value, nodeIds);
            });
        });
    }

    [Fact]
    public async Task AcceptanceTest11_Uml251_ElementsViewsCompartmentsAndStereotypes()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("UML 2.5.1 Elemente & Views"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("UML 2.5.1 Modell", ModelNotations.Uml))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Core"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        // 1. All 14 UML 2.5.1 diagram types can be created
        var allUmlViewTypes = new[]
        {
            ViewTypes.UmlClass,
            ViewTypes.UmlObject,
            ViewTypes.UmlComponent,
            ViewTypes.UmlCompositeStructure,
            ViewTypes.UmlDeployment,
            ViewTypes.UmlPackage,
            ViewTypes.UmlProfile,
            ViewTypes.UmlUseCase,
            ViewTypes.UmlActivity,
            ViewTypes.UmlStateMachine,
            ViewTypes.UmlSequence,
            ViewTypes.UmlCommunication,
            ViewTypes.UmlInteractionOverview,
            ViewTypes.UmlTiming
        };

        DiagramViewDto? classView = null;
        foreach (var vt in allUmlViewTypes)
        {
            var viewResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
                new CreateViewRequest(pkg.Id, $"Diagram {vt}", vt));
            Assert.Equal(HttpStatusCode.Created, viewResp.StatusCode);
            var createdView = (await viewResp.Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
            Assert.Equal(vt, createdView.ViewType);
            if (vt == ViewTypes.UmlClass) classView = createdView;
        }
        Assert.NotNull(classView);

        // 2. Create UML Class directly in view with Stereotype, Attributes and Operations
        var createInViewResp = await alice.PostAsJsonAsync(
            $"/api/projects/{project.Id}/views/{classView!.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(
                pkg.Id,
                ElementTypes.UmlClass,
                "Order",
                Alias: "ORD",
                Description: "Bestell-Entität",
                Stereotype: "«entity»",
                Attributes: new List<string> { "- id: UUID", "- total: Decimal" },
                Operations: new List<string> { "+ submit(): Boolean" }));
        Assert.Equal(HttpStatusCode.Created, createInViewResp.StatusCode);
        var created = (await createInViewResp.Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        Assert.Equal("«entity»", created.Element.Stereotype);
        Assert.Equal(2, created.Element.Attributes?.Count);
        Assert.Equal(1, created.Element.Operations?.Count);

        // 3. Patch Stereotype, Attributes & Operations, then clear them cleanly via empty string / empty lists
        var patchResp = await alice.PatchAsJsonAsync(
            $"/api/projects/{project.Id}/elements/{created.Element.Id}",
            new PatchElementRequest(
                Stereotype: "«aggregateRoot»",
                Attributes: new List<string> { "- id: UUID" },
                Operations: new List<string> { "+ submit(): Boolean", "+ cancel(): void" }));
        Assert.Equal(HttpStatusCode.OK, patchResp.StatusCode);
        var patched = (await patchResp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Equal("«aggregateRoot»", patched.Stereotype);
        Assert.Single(patched.Attributes!);
        Assert.Equal(2, patched.Operations!.Count);

        var clearResp = await alice.PatchAsJsonAsync(
            $"/api/projects/{project.Id}/elements/{created.Element.Id}",
            new PatchElementRequest(
                Stereotype: "",
                Attributes: new List<string>(),
                Operations: new List<string>()));
        Assert.Equal(HttpStatusCode.OK, clearResp.StatusCode);
        var cleared = (await clearResp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Null(cleared.Stereotype);
        Assert.Empty(cleared.Attributes!);
        Assert.Empty(cleared.Operations!);
    }

    [Fact]
    public async Task AcceptanceTest12_Uml251_StrictRelationshipMatrixAndMultiplicities()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("UML 2.5.1 Matrix"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("UML Modell", ModelNotations.Uml))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Design"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        async Task<ModelElementDto> CreateEl(string type, string title)
        {
            var resp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
                new CreateElementRequest(pkg.Id, type, title));
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            return (await resp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        }

        var orderClass = await CreateEl(ElementTypes.UmlClass, "Order");
        var itemClass = await CreateEl(ElementTypes.UmlClass, "OrderItem");
        var pricingIface = await CreateEl(ElementTypes.UmlInterface, "IPricing");
        var ucOrder = await CreateEl(ElementTypes.UmlUseCase, "Place Order");
        var ucPay = await CreateEl(ElementTypes.UmlUseCase, "Pay");
        var initNode = await CreateEl(ElementTypes.UmlInitialNode, "Start");
        var actionNode = await CreateEl(ElementTypes.UmlAction, "Validate");
        var finalNode = await CreateEl(ElementTypes.UmlActivityFinalNode, "Done");
        var stateDraft = await CreateEl(ElementTypes.UmlState, "Draft");
        var finalState = await CreateEl(ElementTypes.UmlFinalState, "Closed");
        var lifeA = await CreateEl(ElementTypes.UmlLifeline, "web");
        var lifeB = await CreateEl(ElementTypes.UmlLifeline, "api");
        var note = await CreateEl(ElementTypes.UmlNote, "Note");

        // Valid UML 2.5.1 relationships
        var compResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(
                orderClass.Id, itemClass.Id, RelationshipTypes.Composition, "contains",
                SourceMultiplicity: "1", TargetMultiplicity: "1..*", SourceRole: "order", TargetRole: "items"));
        Assert.Equal(HttpStatusCode.Created, compResp.StatusCode);
        var comp = (await compResp.Content.ReadFromJsonAsync<CreateRelationshipResponse>(JsonOptions))!;
        Assert.Equal("1", comp.Relationship.SourceMultiplicity);
        Assert.Equal("1..*", comp.Relationship.TargetMultiplicity);
        Assert.Equal("order", comp.Relationship.SourceRole);
        Assert.Equal("items", comp.Relationship.TargetRole);

        Assert.Equal(HttpStatusCode.Created, (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(orderClass.Id, pricingIface.Id, RelationshipTypes.InterfaceRealization))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(ucOrder.Id, ucPay.Id, RelationshipTypes.Include))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(initNode.Id, actionNode.Id, RelationshipTypes.ControlFlow))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(stateDraft.Id, finalState.Id, RelationshipTypes.Transition))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(lifeA.Id, lifeB.Id, RelationshipTypes.SyncMessage, "submit()"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(note.Id, orderClass.Id, RelationshipTypes.Anchor))).StatusCode);

        // Invalid UML 2.5.1 combinations must be rejected with 400 Bad Request
        // 1) ArchiMate-only Serving between two UML classes
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(orderClass.Id, itemClass.Id, RelationshipTypes.Serving))).StatusCode);
        // 2) Include between two UML classes
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(orderClass.Id, itemClass.Id, RelationshipTypes.Include))).StatusCode);
        // 3) ControlFlow leaving ActivityFinalNode or entering InitialNode
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(finalNode.Id, actionNode.Id, RelationshipTypes.ControlFlow))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(actionNode.Id, initNode.Id, RelationshipTypes.ControlFlow))).StatusCode);
        // 4) Transition leaving FinalState
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(finalState.Id, stateDraft.Id, RelationshipTypes.Transition))).StatusCode);
        // 5) Multiplicity on Generalization (not allowed)
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(itemClass.Id, orderClass.Id, RelationshipTypes.Generalization, SourceMultiplicity: "1"))).StatusCode);

        // PATCH relationship: update multiplicities, roles & stereotype, then switch type to Dependency (auto-clears multiplicities)
        using (var patchUml = new StringContent("""{"targetMultiplicity":"0..*","stereotype":"«owns»"}""", Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PatchAsync($"/api/projects/{project.Id}/relationships/{comp.Relationship.Id}", patchUml);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var dto = (await resp.Content.ReadFromJsonAsync<ModelRelationshipDto>(JsonOptions))!;
            Assert.Equal("0..*", dto.TargetMultiplicity);
            Assert.Equal("«owns»", dto.Stereotype);
        }

        using (var switchToDep = new StringContent("""{"relationshipType":"Dependency"}""", Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PatchAsync($"/api/projects/{project.Id}/relationships/{comp.Relationship.Id}", switchToDep);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var dto = (await resp.Content.ReadFromJsonAsync<ModelRelationshipDto>(JsonOptions))!;
            Assert.Equal(RelationshipTypes.Dependency, dto.RelationshipType);
            Assert.Null(dto.SourceMultiplicity);
            Assert.Null(dto.TargetMultiplicity);
            Assert.Null(dto.SourceRole);
            Assert.Null(dto.TargetRole);
        }
    }

    [Fact]
    public async Task AcceptanceTest13_Uml251_JsonImportShowcaseModel_PersistsAllUmlFieldsCleanly()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("UML 2.5.1 Showcase Import"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var showcasePath = FindRepoFile("samples", "uml251-showcase.v1.json");
        var showcaseJson = await File.ReadAllTextAsync(showcasePath, Encoding.UTF8);

        using var content = new StringContent(showcaseJson, Encoding.UTF8, "application/json");
        var resp = await alice.PostAsync($"/api/projects/{project.Id}/import", content);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode == HttpStatusCode.OK, $"Import failed ({resp.StatusCode}): {body}");

        var ws = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        Assert.Equal(5, ws.Views.Count);
        Assert.Contains(ws.Views, v => v.ViewType == ViewTypes.UmlClass);
        Assert.Contains(ws.Views, v => v.ViewType == ViewTypes.UmlUseCase);
        Assert.Contains(ws.Views, v => v.ViewType == ViewTypes.UmlActivity);
        Assert.Contains(ws.Views, v => v.ViewType == ViewTypes.UmlSequence);
        Assert.Contains(ws.Views, v => v.ViewType == ViewTypes.UmlDeployment);

        var order = Assert.Single(ws.Elements, e => e.Title == "Order");
        Assert.Equal("«entity»", order.Stereotype);
        Assert.Equal(3, order.Attributes?.Count);
        Assert.Equal(3, order.Operations?.Count);

        var compRel = Assert.Single(ws.Relationships, r => r.RelationshipType == RelationshipTypes.Composition);
        Assert.Equal("1", compRel.SourceMultiplicity);
        Assert.Equal("1..*", compRel.TargetMultiplicity);
        Assert.Equal("order", compRel.SourceRole);
        Assert.Equal("items", compRel.TargetRole);
    }

    [Fact]
    public async Task AcceptanceTest13_Bpmn202_MetamodelAndRelationshipRules_EnforcedStrictly()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("BPMN 2.0.2 Rules"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var bpmnRoot = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("Geschäftsprozesse", ModelNotations.Bpmn))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var bpmnPkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(bpmnRoot.Id, null, "Kernprozesse"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var archiRoot = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var archiPkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(archiRoot.Id, null, "Apps"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var procViewResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(bpmnPkg.Id, "Prozess", ViewTypes.BpmnProcess));
        Assert.Equal(HttpStatusCode.Created, procViewResp.StatusCode);

        var collabViewResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(bpmnPkg.Id, "Kollaboration", ViewTypes.BpmnCollaboration));
        Assert.Equal(HttpStatusCode.Created, collabViewResp.StatusCode);

        // Create valid BPMN elements with OMG BPMN 2.0.2 properties
        var start = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(bpmnPkg.Id, ElementTypes.BpmnStartEvent, "Bestellung erhalten",
                BpmnEventDefinition: BpmnEventDefinitions.Message))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        var task = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(bpmnPkg.Id, ElementTypes.BpmnServiceTask, "ERP buchen",
                BpmnLoopCharacteristic: BpmnLoopCharacteristics.StandardLoop))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        var gw = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(bpmnPkg.Id, ElementTypes.BpmnExclusiveGateway, "Gültig?"))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        var end = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(bpmnPkg.Id, ElementTypes.BpmnEndEvent, "Fertig",
                BpmnEventDefinition: BpmnEventDefinitions.Terminate))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        var pool = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(bpmnPkg.Id, ElementTypes.BpmnPool, "Kunde", BpmnIsExpanded: false))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        var dataObj = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(bpmnPkg.Id, ElementTypes.BpmnDataObject, "Auftrag",
                BpmnIsCollection: true, BpmnDataState: "geprüft"))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        var archiApp = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(archiPkg.Id, ElementTypes.ArchiMateApplicationComponent, "SAP ERP"))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        Assert.Equal(BpmnEventDefinitions.Message, start.BpmnEventDefinition);
        Assert.Equal(BpmnLoopCharacteristics.StandardLoop, task.BpmnLoopCharacteristic);
        Assert.True(dataObj.BpmnIsCollection);
        Assert.Equal("geprüft", dataObj.BpmnDataState);

        // Invalid event trigger: Terminate on StartEvent (forbidden per OMG Table 10.84)
        var badEventResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(bpmnPkg.Id, ElementTypes.BpmnStartEvent, "Bad Start",
                BpmnEventDefinition: BpmnEventDefinitions.Terminate));
        Assert.Equal(HttpStatusCode.BadRequest, badEventResp.StatusCode);

        // Valid BPMN relationships (Tables 7.3 & 7.4)
        var sf1 = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(start.Id, task.Id, RelationshipTypes.SequenceFlow));
        Assert.Equal(HttpStatusCode.Created, sf1.StatusCode);

        var sfCond = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(gw.Id, end.Id, RelationshipTypes.SequenceFlow, "Ja",
                ConditionExpression: "amount > 0"));
        Assert.Equal(HttpStatusCode.Created, sfCond.StatusCode);

        var sfDef = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(gw.Id, task.Id, RelationshipTypes.SequenceFlow, "Sonst",
                IsDefaultFlow: true));
        Assert.Equal(HttpStatusCode.Created, sfDef.StatusCode);

        var mf = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(pool.Id, start.Id, RelationshipTypes.MessageFlow, "Anfrage"));
        Assert.Equal(HttpStatusCode.Created, mf.StatusCode);

        var da = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(task.Id, dataObj.Id, RelationshipTypes.DataAssociation));
        Assert.Equal(HttpStatusCode.Created, da.StatusCode);

        // Invalid BPMN relationships (must be rejected)
        // EndEvent cannot be source of SequenceFlow (Table 7.3)
        var badSfEnd = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(end.Id, task.Id, RelationshipTypes.SequenceFlow));
        Assert.Equal(HttpStatusCode.BadRequest, badSfEnd.StatusCode);

        // Gateway cannot send MessageFlow (Table 7.4)
        var badMfGw = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(gw.Id, pool.Id, RelationshipTypes.MessageFlow));
        Assert.Equal(HttpStatusCode.BadRequest, badMfGw.StatusCode);

        // ArchiMate-only Serving between two BPMN elements is rejected
        var badServing = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(start.Id, task.Id, RelationshipTypes.Serving));
        Assert.Equal(HttpStatusCode.BadRequest, badServing.StatusCode);

        // Default flow cannot also have a conditionExpression
        var badBoth = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(gw.Id, end.Id, RelationshipTypes.SequenceFlow,
                IsDefaultFlow: true, ConditionExpression: "x == 1"));
        Assert.Equal(HttpStatusCode.BadRequest, badBoth.StatusCode);

        // Cross-notation ArchiMate -> BPMN remains flexible
        var cross = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(archiApp.Id, task.Id, RelationshipTypes.Serving, "unterstützt"));
        Assert.Equal(HttpStatusCode.Created, cross.StatusCode);
    }

    [Fact]
    public async Task AcceptanceTest14_Bpmn202_ParentChildContainment_And_MultiUserColumnConcurrency()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");
        var bob = await CreateAuthenticatedClientAsync(factory, "bob@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("BPMN Containment & Concurrency"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("BPMN", ModelNotations.Bpmn))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Prozesse"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var view = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg.Id, "Kollaboration", ViewTypes.BpmnCollaboration))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        // 1. Build Pool -> Lane -> UserTask -> BoundaryEvent parent-child hierarchy
        var poolRes = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.BpmnPool, "Unternehmen", X: 50, Y: 50, BpmnIsExpanded: true)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        Assert.Equal(720, poolRes.Node.Width);
        Assert.Null(poolRes.Node.ParentNodeId);

        var laneRes = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.BpmnLane, "Vertrieb", X: 36, Y: 0, ParentNodeId: poolRes.Node.Id)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        Assert.Equal(poolRes.Node.Id, laneRes.Node.ParentNodeId);

        var taskRes = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.BpmnUserTask, "Prüfen", X: 80, Y: 25, ParentNodeId: laneRes.Node.Id)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        Assert.Equal(laneRes.Node.Id, taskRes.Node.ParentNodeId);

        var boundaryRes = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.BpmnBoundaryEvent, "Timeout",
                X: 110, Y: 60, ParentNodeId: taskRes.Node.Id,
                BpmnEventDefinition: BpmnEventDefinitions.Timer, BpmnIsInterrupting: false)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        Assert.Equal(taskRes.Node.Id, boundaryRes.Node.ParentNodeId);

        // 2. Invalid containment & cycle detection
        // Cannot put Pool inside Task (both invalid containment & circular!)
        using (var cycleContent = new StringContent($$"""{"x":0,"y":0,"parentNodeId":"{{taskRes.Node.Id}}"}""", Encoding.UTF8, "application/json"))
        {
            var cycleResp = await alice.PatchAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/{poolRes.Node.Id}/position", cycleContent);
            Assert.Equal(HttpStatusCode.BadRequest, cycleResp.StatusCode);
        }

        // Cannot attach BoundaryEvent directly to a Pool (must be an Activity)
        using (var badAttach = new StringContent($$"""{"x":10,"y":10,"parentNodeId":"{{poolRes.Node.Id}}"}""", Encoding.UTF8, "application/json"))
        {
            var badAttachResp = await alice.PatchAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/{boundaryRes.Node.Id}/position", badAttach);
            Assert.Equal(HttpStatusCode.BadRequest, badAttachResp.StatusCode);
        }

        // 3. Multi-user column-granular PATCH (Zero Lost Updates):
        // Alice updates bpmnEventDefinition on boundaryRes while Bob updates title on boundaryRes
        using (var alicePatch = new StringContent("""{"bpmnEventDefinition":"Error"}""", Encoding.UTF8, "application/json"))
        using (var bobPatch = new StringContent("""{"title":"Fehler abfangen"}""", Encoding.UTF8, "application/json"))
        {
            var r1 = await alice.PatchAsync($"/api/projects/{project.Id}/elements/{boundaryRes.Element.Id}", alicePatch);
            var r2 = await bob.PatchAsync($"/api/projects/{project.Id}/elements/{boundaryRes.Element.Id}", bobPatch);
            Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
            Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        }

        // Multi-user position concurrency: Alice moves Pool, Bob moves Task inside Lane simultaneously
        var movePoolResp = await alice.PatchAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/{poolRes.Node.Id}/position",
            new PatchViewNodePositionRequest(X: 120, Y: 90));
        var moveTaskResp = await bob.PatchAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/{taskRes.Node.Id}/position",
            new PatchViewNodePositionRequest(X: 150, Y: 35));
        Assert.Equal(HttpStatusCode.OK, movePoolResp.StatusCode);
        Assert.Equal(HttpStatusCode.OK, moveTaskResp.StatusCode);

        var wsAfterConcurrent = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        var updatedBoundary = Assert.Single(wsAfterConcurrent.Elements, e => e.Id == boundaryRes.Element.Id);
        Assert.Equal("Fehler abfangen", updatedBoundary.Title);
        Assert.Equal(BpmnEventDefinitions.Error, updatedBoundary.BpmnEventDefinition);
        Assert.False(updatedBoundary.BpmnIsInterrupting);

        var viewAfterMove = Assert.Single(wsAfterConcurrent.Views, v => v.Id == view.Id);
        var movedPool = Assert.Single(viewAfterMove.Nodes, n => n.Id == poolRes.Node.Id);
        var movedTask = Assert.Single(viewAfterMove.Nodes, n => n.Id == taskRes.Node.Id);
        Assert.Equal(120, movedPool.X);
        Assert.Equal(90, movedPool.Y);
        Assert.Equal(150, movedTask.X);
        Assert.Equal(35, movedTask.Y);
        Assert.Equal(laneRes.Node.Id, movedTask.ParentNodeId);

        // 4. Deleting the Lane safely promotes Task to Pool with adjusted coordinates (150 + 36 = 186, 35 + 0 = 35)
        var delLaneResp = await alice.DeleteAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/{laneRes.Node.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delLaneResp.StatusCode);

        var wsAfterDelete = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        var promotedTask = Assert.Single(wsAfterDelete.Views.Single().Nodes, n => n.Id == taskRes.Node.Id);
        Assert.Equal(poolRes.Node.Id, promotedTask.ParentNodeId);
        Assert.Equal(186, promotedTask.X);
        Assert.Equal(35, promotedTask.Y);
    }

    [Fact]
    public async Task AcceptanceTest15_Bpmn202_JsonImport_OrderFulfillmentSample_RoundtripAndRemap()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var project1 = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("BPMN Sample Import 1"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var project2 = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("BPMN Sample Import 2"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var samplePath = FindRepoFile("samples", "order-fulfillment-bpmn.v1.json");
        var sampleJson = await File.ReadAllTextAsync(samplePath, Encoding.UTF8);

        using (var content1 = new StringContent(sampleJson, Encoding.UTF8, "application/json"))
        {
            var resp1 = await alice.PostAsync($"/api/projects/{project1.Id}/import", content1);
            var body1 = await resp1.Content.ReadAsStringAsync();
            Assert.True(resp1.StatusCode == HttpStatusCode.OK, $"Import 1 failed ({resp1.StatusCode}): {body1}");
        }

        // Second import verifies ParentNodeId remapping works cleanly on UUID collision
        using (var content2 = new StringContent(sampleJson, Encoding.UTF8, "application/json"))
        {
            var resp2 = await alice.PostAsync($"/api/projects/{project2.Id}/import", content2);
            var body2 = await resp2.Content.ReadAsStringAsync();
            Assert.True(resp2.StatusCode == HttpStatusCode.OK, $"Import 2 failed ({resp2.StatusCode}): {body2}");
        }

        var ws1 = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project1.Id}/workspace", JsonOptions))!;
        var ws2 = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project2.Id}/workspace", JsonOptions))!;

        var view1 = Assert.Single(ws1.Views);
        Assert.Equal(ViewTypes.BpmnCollaboration, view1.ViewType);
        Assert.Equal(13, view1.Nodes.Count);
        Assert.Equal(9, view1.Edges.Count);
        Assert.Contains(view1.Nodes, n => n.ParentNodeId.HasValue);

        // Verify all remapped parentNodeIds in project2 point to nodes within project2's view
        var view2 = Assert.Single(ws2.Views);
        var nodeIds2 = view2.Nodes.Select(n => n.Id).ToHashSet();
        Assert.All(view2.Nodes.Where(n => n.ParentNodeId.HasValue), n =>
            Assert.Contains(n.ParentNodeId!.Value, nodeIds2));
    }

    [Fact]
    public async Task AcceptanceTest16_ElementMarkdownNotes_CreatePatchConcurrentAndImport()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");
        var bob = await CreateAuthenticatedClientAsync(factory, "bob@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Markdown Notes Projekt"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Komponenten"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var view = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg.Id, "Übersicht", ViewTypes.ArchiMateApplication))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var initialNotes = "## Architektur\n- **Status**: Aktiv\n- [x] API-Gateway angebunden";
        var createResp = await alice.PostAsJsonAsync(
            $"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(
                PackageId: pkg.Id,
                ElementType: ElementTypes.ArchiMateApplicationComponent,
                Title: "Billing Service",
                Description: "Abrechnungssystem",
                X: 100,
                Y: 120,
                Notes: initialNotes));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = (await createResp.Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        Assert.Equal(initialNotes, created.Element.Notes);

        // Concurrent column-granular edits: Alice updates Markdown notes while Bob updates Description
        var updatedNotes = "## Architektur\n- **Status**: Produktiv\n- [x] Monitoring aktiv";
        using var aliceNotesReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/projects/{project.Id}/elements/{created.Element.Id}")
        {
            Content = JsonContent.Create(new { notes = updatedNotes })
        };
        using var bobDescReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/projects/{project.Id}/elements/{created.Element.Id}")
        {
            Content = JsonContent.Create(new { description = "Zentrales Abrechnungssystem v2" })
        };

        var r1 = await alice.SendAsync(aliceNotesReq);
        var r2 = await bob.SendAsync(bobDescReq);
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);

        var ws = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        var el = Assert.Single(ws.Elements, e => e.Id == created.Element.Id);
        Assert.Equal(updatedNotes, el.Notes);
        Assert.Equal("Zentrales Abrechnungssystem v2", el.Description);
        Assert.Equal("Billing Service", el.Title);

        // JSON Import with optional notes field
        var importProject = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Markdown Notes Import"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var rootId = Guid.NewGuid();
        var pkgId = Guid.NewGuid();
        var elId = Guid.NewGuid();
        var importPayload = JsonSerializer.Serialize(new
        {
            schemaVersion = "1.0",
            modelRoots = new[] { new { id = rootId, name = "Model", notation = "ArchiMate", sortOrder = 0 } },
            packages = new[] { new { id = pkgId, modelRootId = rootId, parentPackageId = (Guid?)null, name = "Pkg", description = "", sortOrder = 0 } },
            elements = new[]
            {
                new
                {
                    id = elId,
                    packageId = pkgId,
                    elementType = "ArchiMate_ApplicationComponent",
                    title = "Imported Component",
                    alias = "IMP",
                    description = "Desc",
                    notes = "# Imported Notes\n\n`hello()`"
                }
            },
            relationships = Array.Empty<object>(),
            views = Array.Empty<object>()
        });

        using var importContent = new StringContent(importPayload, Encoding.UTF8, "application/json");
        var importResp = await alice.PostAsync($"/api/projects/{importProject.Id}/import", importContent);
        var importBody = await importResp.Content.ReadAsStringAsync();
        Assert.True(importResp.StatusCode == HttpStatusCode.OK, $"Import failed ({importResp.StatusCode}): {importBody}");

        var importWs = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{importProject.Id}/workspace", JsonOptions))!;
        var importedEl = Assert.Single(importWs.Elements);
        Assert.Equal("# Imported Notes\n\n`hello()`", importedEl.Notes);
    }

    [Fact]
    public async Task Project_Rename_And_DefaultView_Lifecycle_And_Cleanup()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Ursprungsname", "Alte Beschreibung"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        Assert.Null(project.DefaultViewId);

        // Create model root, package, and two views
        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("Architektur", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Views"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var viewA = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg.Id, "Ansicht A", ViewTypes.ArchiMateApplication))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        var viewB = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg.Id, "Ansicht B", ViewTypes.ArchiMateApplication))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        // 1. Set viewB as default view
        using var setDefaultReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/projects/{project.Id}")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { defaultViewId = viewB.Id }), Encoding.UTF8, "application/json")
        };
        var setDefaultResp = await alice.SendAsync(setDefaultReq);
        Assert.Equal(HttpStatusCode.OK, setDefaultResp.StatusCode);
        var updatedAfterDefault = (await setDefaultResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        Assert.Equal(viewB.Id, updatedAfterDefault.DefaultViewId);
        Assert.Equal("Ursprungsname", updatedAfterDefault.Name);

        // 2. Rename project without touching defaultViewId (omitted field preserves existing defaultViewId)
        using var renameReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/projects/{project.Id}")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { name = "  Neuer Projektname  ", description = "Neue Beschreibung" }), Encoding.UTF8, "application/json")
        };
        var renameResp = await alice.SendAsync(renameReq);
        Assert.Equal(HttpStatusCode.OK, renameResp.StatusCode);
        var renamed = (await renameResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        Assert.Equal("Neuer Projektname", renamed.Name);
        Assert.Equal("Neue Beschreibung", renamed.Description);
        Assert.Equal(viewB.Id, renamed.DefaultViewId);

        // 3. Reject empty name and invalid defaultViewId
        using var emptyNameReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/projects/{project.Id}")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { name = "   " }), Encoding.UTF8, "application/json")
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.SendAsync(emptyNameReq)).StatusCode);

        using var badViewReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/projects/{project.Id}")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { defaultViewId = Guid.NewGuid() }), Encoding.UTF8, "application/json")
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.SendAsync(badViewReq)).StatusCode);

        // 4. Verify workspace and project list reflect renamed project + defaultViewId
        var ws = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        Assert.Equal("Neuer Projektname", ws.Project.Name);
        Assert.Equal(viewB.Id, ws.Project.DefaultViewId);

        var projectList = (await alice.GetFromJsonAsync<List<ProjectSummaryDto>>("/api/projects", JsonOptions))!;
        var listed = Assert.Single(projectList, p => p.Id == project.Id);
        Assert.Equal("Neuer Projektname", listed.Name);
        Assert.Equal(viewB.Id, listed.DefaultViewId);

        // 5. Deleting the default view clears DefaultViewId automatically
        var delViewResp = await alice.DeleteAsync($"/api/projects/{project.Id}/views/{viewB.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delViewResp.StatusCode);

        var wsAfterDelete = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        Assert.Null(wsAfterDelete.Project.DefaultViewId);

        // 6. Set viewA as default, then explicitly clear it with defaultViewId: null
        using var setViewAReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/projects/{project.Id}")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { defaultViewId = viewA.Id }), Encoding.UTF8, "application/json")
        };
        Assert.Equal(HttpStatusCode.OK, (await alice.SendAsync(setViewAReq)).StatusCode);

        using var clearDefaultReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/projects/{project.Id}")
        {
            Content = new StringContent("{\"defaultViewId\":null}", Encoding.UTF8, "application/json")
        };
        var clearResp = await alice.SendAsync(clearDefaultReq);
        Assert.Equal(HttpStatusCode.OK, clearResp.StatusCode);
        var cleared = (await clearResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        Assert.Null(cleared.DefaultViewId);
        Assert.Equal("Neuer Projektname", cleared.Name);
    }

    [Fact]
    public async Task View_Duplicate_And_Tree_Move_Reorder_With_Cycle_Protection()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Tree & Duplicate Test"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var rootA = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("Modell A", ModelNotations.Bpmn))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var rootB = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("Modell B", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        var pkg1 = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(rootA.Id, null, "Ordner 1"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var pkg2 = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(rootA.Id, null, "Ordner 2"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var pkgChild = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(rootA.Id, pkg1.Id, "Unterordner 1.1"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var view1 = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg1.Id, "Bestellprozess", ViewTypes.BpmnProcess, "Originalbeschreibung"))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        // Create Pool + 2 Tasks (nested inside Pool) + SequenceFlow with custom handle & waypoint
        var pool = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view1.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg1.Id, ElementTypes.BpmnPool, "Vertrieb", X: 40, Y: 40, Width: 700, Height: 260))).Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        var taskA = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view1.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg1.Id, ElementTypes.BpmnUserTask, "Auftrag prüfen", X: 60, Y: 60, Width: 150, Height: 70, ParentNodeId: pool.Node.Id))).Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        var taskB = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view1.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg1.Id, ElementTypes.BpmnServiceTask, "Auftrag buchen", X: 300, Y: 60, Width: 150, Height: 70, ParentNodeId: pool.Node.Id))).Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        var relRes = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(
                taskA.Element.Id,
                taskB.Element.Id,
                RelationshipTypes.SequenceFlow,
                Name: "weiter",
                ViewId: view1.Id,
                SourceNodeId: taskA.Node.Id,
                TargetNodeId: taskB.Node.Id,
                SourceHandle: "right",
                TargetHandle: "left",
                Waypoints: [new EdgeWaypointDto(250, 95)]))).Content.ReadFromJsonAsync<CreateRelationshipResponse>(JsonOptions))!;
        Assert.NotNull(relRes.ViewEdge);

        // 1. Duplicate view1
        var dupResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view1.Id}/duplicate", new DuplicateViewRequest());
        Assert.Equal(HttpStatusCode.Created, dupResp.StatusCode);
        var viewCopy = (await dupResp.Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        Assert.NotEqual(view1.Id, viewCopy.Id);
        Assert.NotEqual(view1.ShortCode, viewCopy.ShortCode);
        Assert.Equal("Bestellprozess (Kopie)", viewCopy.Name);
        Assert.Equal("Originalbeschreibung", viewCopy.Description);
        Assert.Equal(view1.ViewType, viewCopy.ViewType);
        Assert.Equal(pkg1.Id, viewCopy.PackageId);
        Assert.Equal(3, viewCopy.Nodes.Count);
        Assert.Single(viewCopy.Edges);

        var copiedPool = Assert.Single(viewCopy.Nodes, n => n.ElementId == pool.Element.Id);
        var copiedTaskA = Assert.Single(viewCopy.Nodes, n => n.ElementId == taskA.Element.Id);
        var copiedTaskB = Assert.Single(viewCopy.Nodes, n => n.ElementId == taskB.Element.Id);
        Assert.NotEqual(pool.Node.Id, copiedPool.Id);
        Assert.Equal(copiedPool.Id, copiedTaskA.ParentNodeId);
        Assert.Equal(copiedPool.Id, copiedTaskB.ParentNodeId);
        Assert.Equal(300, copiedTaskB.X);

        var copiedEdge = Assert.Single(viewCopy.Edges);
        Assert.Equal(relRes.Relationship.Id, copiedEdge.RelationshipId);
        Assert.Equal(copiedTaskA.Id, copiedEdge.SourceNodeId);
        Assert.Equal(copiedTaskB.Id, copiedEdge.TargetNodeId);
        Assert.Equal("right", copiedEdge.SourceHandle);
        Assert.Equal("left", copiedEdge.TargetHandle);
        Assert.Single(copiedEdge.Waypoints!);

        // 2. Move elements into pkg2 in reversed order via tree/reorder
        var reorderElResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/tree/reorder",
            new ReorderTreeItemsRequest("Element", [taskB.Element.Id, pool.Element.Id, taskA.Element.Id], TargetPackageId: pkg2.Id));
        Assert.Equal(HttpStatusCode.OK, reorderElResp.StatusCode);

        // 3. Reorder views in pkg1 (put viewCopy before view1), then move viewCopy to pkg2 via PATCH
        var reorderViewResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/tree/reorder",
            new ReorderTreeItemsRequest("View", [viewCopy.Id, view1.Id], TargetPackageId: pkg1.Id));
        Assert.Equal(HttpStatusCode.OK, reorderViewResp.StatusCode);

        var wsMid = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        var elsInPkg2 = wsMid.Elements.Where(e => e.PackageId == pkg2.Id).ToList();
        Assert.Equal([taskB.Element.Id, pool.Element.Id, taskA.Element.Id], elsInPkg2.Select(e => e.Id).ToList());
        Assert.Equal([viewCopy.Id, view1.Id], wsMid.Views.Where(v => v.PackageId == pkg1.Id).Select(v => v.Id).ToList());

        using var moveViewPatch = new HttpRequestMessage(HttpMethod.Patch, $"/api/projects/{project.Id}/views/{viewCopy.Id}")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { packageId = pkg2.Id }), Encoding.UTF8, "application/json")
        };
        var moveViewResp = await alice.SendAsync(moveViewPatch);
        Assert.Equal(HttpStatusCode.OK, moveViewResp.StatusCode);
        var movedView = (await moveViewResp.Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        Assert.Equal(pkg2.Id, movedView.PackageId);

        // 4. Reject cyclic package move (moving pkg1 into its own child pkgChild)
        var cycleResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/tree/reorder",
            new ReorderTreeItemsRequest("Package", [pkg1.Id], TargetPackageId: pkgChild.Id));
        Assert.Equal(HttpStatusCode.BadRequest, cycleResp.StatusCode);

        // 5. Move pkg1 (with its child pkgChild) to rootB — subtree ModelRootId must propagate
        var moveRootResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/tree/reorder",
            new ReorderTreeItemsRequest("Package", [pkg1.Id], TargetPackageId: null, TargetModelRootId: rootB.Id));
        Assert.Equal(HttpStatusCode.OK, moveRootResp.StatusCode);

        var wsFinal = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        Assert.Equal(rootB.Id, Assert.Single(wsFinal.Packages, p => p.Id == pkg1.Id).ModelRootId);
        Assert.Equal(rootB.Id, Assert.Single(wsFinal.Packages, p => p.Id == pkgChild.Id).ModelRootId);
    }
}
