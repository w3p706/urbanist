using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Json.Schema;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class ViewJsonImportExportTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static async Task<(HttpClient Client, AuthResponse Auth)> LoginAsync(
        TestWebApplicationFactory factory,
        string email,
        string password)
    {
        var client = factory.CreateClient();
        var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        resp.EnsureSuccessStatusCode();
        var auth = (await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return (client, auth);
    }

    private static string FindRepoFile(params string[] relativeSegments)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(relativeSegments).ToArray());
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException($"Could not locate {Path.Combine(relativeSegments)}.");
    }

    private static void AssertConformsToViewSchema(string rawJson)
    {
        var schemaPath = FindRepoFile("schemas", "ea-view-v1.schema.json");
        var schema = JsonSchema.FromText(File.ReadAllText(schemaPath, Encoding.UTF8));
        var node = JsonNode.Parse(rawJson);
        Assert.NotNull(node);

        var eval = schema.Evaluate(node!, new EvaluationOptions
        {
            OutputFormat = OutputFormat.List,
            RequireFormatValidation = true
        });
        Assert.True(eval.IsValid, $"Exported view JSON failed ea-view-v1 schema validation:\n{rawJson}");
    }

    [Fact]
    public async Task ViewExportImport_ArchiMateUmlBpmn_RoundTripsStrictlyPlacedNodesAndEdges_D1()
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, aliceAuth) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var sourceProject = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("View Quelle", "Quellworkspace")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/model-roots",
            new CreateModelRootRequest("Mixed", ModelNotations.Mixed)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Core")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        // 1. ArchiMate View with unplaced SoR app, unplaced element, and undrawn relationship (D1 check)
        var archiView = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/views",
            new CreateViewRequest(pkg.Id, "Datenlandschaft", ViewTypes.ArchiMateApplication, "Systemübersicht", ViewStatuses.Approved, aliceAuth.User.Id)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var sorApp = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "ERP Master", OwnerUserId: aliceAuth.User.Id)))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        var dataNode = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/views/{archiView.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(
                PackageId: pkg.Id,
                ElementType: ElementTypes.ArchiMateDataObject,
                Title: "Kundendaten",
                Alias: "KD",
                Description: "Stammdaten",
                Tags: [new ElementTagDto("domain", "CRM")],
                X: 100,
                Y: 120,
                Width: 200,
                Height: 90,
                Notes: "Notiz mit äöü",
                ExternalUrl: "https://wiki.firma.ch/data/kunde")))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        (await alice.PatchAsJsonAsync($"/api/projects/{sourceProject.Id}/elements/{dataNode.Element.Id}",
            new { ownerUserId = aliceAuth.User.Id })).EnsureSuccessStatusCode();

        var sysSoftNode = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/views/{archiView.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(
                PackageId: pkg.Id,
                ElementType: ElementTypes.ArchiMateSystemSoftware,
                Title: "PostgreSQL",
                X: 420,
                Y: 120,
                Width: 200,
                Height: 90)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        // Configure DataGovernance (referencing UNPLACED sorApp) and Technology fields
        (await alice.PatchAsJsonAsync($"/api/projects/{sourceProject.Id}/portfolio/data/{dataNode.Element.Id}", new
        {
            classification = DataClassifications.Confidential,
            granularity = DataGranularities.CoreBusinessObject,
            systemOfRecordElementId = sorApp.Id
        })).EnsureSuccessStatusCode();

        (await alice.PatchAsJsonAsync($"/api/projects/{sourceProject.Id}/portfolio/technologies/{sysSoftNode.Element.Id}", new
        {
            vendorSupportEndDate = "2029-12-31",
            technologyStandardStatus = TechnologyStandardStatuses.Approved,
            technologyAnnualCost = 12500.50m
        })).EnsureSuccessStatusCode();

        // Drawn relationship on archiView
        (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/relationships",
            new CreateRelationshipRequest(
                SourceElementId: sysSoftNode.Element.Id,
                TargetElementId: dataNode.Element.Id,
                RelationshipType: RelationshipTypes.Access,
                Name: "speichert",
                ViewId: archiView.Id,
                SourceNodeId: sysSoftNode.Node.Id,
                TargetNodeId: dataNode.Node.Id,
                SourceHandle: EdgeHandles.Left,
                TargetHandle: EdgeHandles.Right,
                Waypoints: [new EdgeWaypointDto(350, 165)],
                AccessType: AccessTypes.ReadWrite,
                CrudFlags: "CRU"))).EnsureSuccessStatusCode();

        // Undrawn relationship between the SAME two placed elements (D1: must NOT appear in view JSON)
        (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/relationships",
            new CreateRelationshipRequest(
                SourceElementId: sysSoftNode.Element.Id,
                TargetElementId: dataNode.Element.Id,
                RelationshipType: RelationshipTypes.Association,
                Name: "Versteckte Beziehung"))).EnsureSuccessStatusCode();

        // Lock source view -> imported view must become unlocked (IsLocked = false)
        (await alice.PatchAsJsonAsync($"/api/projects/{sourceProject.Id}/views/{archiView.Id}",
            new PatchViewRequest(IsLocked: true))).EnsureSuccessStatusCode();

        // 2. UML View
        var umlView = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/views",
            new CreateViewRequest(pkg.Id, "Domänenmodell", ViewTypes.UmlClass)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var umlCls = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/views/{umlView.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.UmlClass, "Order", Stereotype: "«entity»", Attributes: ["- id: Guid"], Operations: ["+ confirm(): void"], X: 50, Y: 50, Width: 220, Height: 120)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        // 3. BPMN View with Pool -> Lane -> UserTask nesting
        var bpmnView = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/views",
            new CreateViewRequest(pkg.Id, "Bestellprozess", ViewTypes.BpmnCollaboration)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var pool = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/views/{bpmnView.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.BpmnPool, "Vertrieb", X: 20, Y: 20, Width: 600, Height: 300)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        var lane = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/views/{bpmnView.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.BpmnLane, "Innendienst", X: 30, Y: 10, Width: 560, Height: 270, ParentNodeId: pool.Node.Id)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        var task = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/views/{bpmnView.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.BpmnUserTask, "Auftrag prüfen", BpmnLoopCharacteristic: BpmnLoopCharacteristics.StandardLoop, X: 40, Y: 40, Width: 160, Height: 80, ParentNodeId: lane.Node.Id)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        // Export all 3 views & validate against ea-view-v1.schema.json
        var archiExportResp = await alice.GetAsync($"/api/projects/{sourceProject.Id}/views/{archiView.Id}/export");
        Assert.Equal(HttpStatusCode.OK, archiExportResp.StatusCode);
        Assert.Equal("application/json", archiExportResp.Content.Headers.ContentType?.MediaType);
        var archiFileName = archiExportResp.Content.Headers.ContentDisposition?.FileNameStar
                            ?? archiExportResp.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        Assert.NotNull(archiFileName);
        Assert.EndsWith(".view.v1.json", archiFileName!, StringComparison.OrdinalIgnoreCase);

        var archiJson = await archiExportResp.Content.ReadAsStringAsync();
        AssertConformsToViewSchema(archiJson);

        var archiPayload = JsonSerializer.Deserialize<ViewImportPayload>(archiJson, JsonOptions)!;
        Assert.Equal("ea-view-v1", archiPayload.Format);
        Assert.Equal("1.0", archiPayload.SchemaVersion);
        Assert.Equal(2, archiPayload.Elements.Count); // D1: sorApp is NOT placed, so only 2 elements
        Assert.Single(archiPayload.Relationships);     // D1: hidden Association is NOT drawn
        Assert.DoesNotContain("Versteckte Beziehung", archiJson);
        var exportedDataEl = archiPayload.Elements.Single(e => e.Id == dataNode.Element.Id);
        Assert.NotNull(exportedDataEl.SystemOfRecordRef);
        Assert.Equal(sorApp.Id, exportedDataEl.SystemOfRecordRef!.Id);
        Assert.Equal("ERP Master", exportedDataEl.SystemOfRecordRef.Title);

        var umlJson = await (await alice.GetAsync($"/api/projects/{sourceProject.Id}/views/{umlView.Id}/export")).Content.ReadAsStringAsync();
        AssertConformsToViewSchema(umlJson);
        var bpmnJson = await (await alice.GetAsync($"/api/projects/{sourceProject.Id}/views/{bpmnView.Id}/export")).Content.ReadAsStringAsync();
        AssertConformsToViewSchema(bpmnJson);

        // Import into target workspace (pre-seed "ERP Master" with DIFFERENT UUID to test 3-step step-(c) SoR resolution!)
        var targetProject = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("View Ziel")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var targetRoot = (await (await alice.PostAsJsonAsync($"/api/projects/{targetProject.Id}/model-roots",
            new CreateModelRootRequest("Ziel", ModelNotations.Mixed)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var targetPkg = (await (await alice.PostAsJsonAsync($"/api/projects/{targetProject.Id}/packages",
            new CreatePackageRequest(targetRoot.Id, null, "Importiert")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var targetSorApp = (await (await alice.PostAsJsonAsync($"/api/projects/{targetProject.Id}/elements",
            new CreateElementRequest(targetPkg.Id, ElementTypes.ArchiMateApplicationComponent, "ERP Master")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        // Import ArchiMate view with name override
        using (var content = new StringContent(archiJson, Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PostAsync(
                $"/api/projects/{targetProject.Id}/views/import?targetPackageId={targetPkg.Id}&viewName=Daten%20Importiert&elementMatchMode=reuseById",
                content);
            Assert.True(resp.StatusCode == HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
            var result = (await resp.Content.ReadFromJsonAsync<ViewImportResultDto>(JsonOptions))!;
            Assert.Equal("Daten Importiert", result.ViewName);
            Assert.Equal(2, result.ElementsCreated);
            Assert.Equal(0, result.ElementsReused);
            Assert.Equal(1, result.RelationshipsCreated);
            Assert.Equal(2, result.NodesImported);
            Assert.Equal(1, result.EdgesImported);
            Assert.Equal(2, result.Warnings.Count);
            Assert.All(result.Warnings, w => Assert.Contains("neue ID wurde vergeben", w));
        }

        // Import UML & BPMN views
        using (var umlContent = new StringContent(umlJson, Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PostAsync($"/api/projects/{targetProject.Id}/views/import?targetPackageId={targetPkg.Id}", umlContent);
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        }
        using (var bpmnContent = new StringContent(bpmnJson, Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PostAsync($"/api/projects/{targetProject.Id}/views/import?targetPackageId={targetPkg.Id}", bpmnContent);
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        }

        var targetWs = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{targetProject.Id}/workspace", JsonOptions))!;
        var importedArchiView = targetWs.Views.Single(v => v.Name == "Daten Importiert");
        Assert.False(importedArchiView.IsLocked);
        Assert.Equal(ViewStatuses.Approved, importedArchiView.Status);
        Assert.Equal(aliceAuth.User.Id, importedArchiView.OwnerUserId);
        Assert.NotEqual(archiView.ShortCode, importedArchiView.ShortCode);
        var importedEdge = Assert.Single(importedArchiView.Edges);
        Assert.Equal(EdgeHandles.Left, importedEdge.SourceHandle);
        Assert.Equal(EdgeHandles.Right, importedEdge.TargetHandle);
        Assert.Single(importedEdge.Waypoints!);

        var importedDataObj = targetWs.Elements.Single(e => e.Title == "Kundendaten");
        Assert.Equal("https://wiki.firma.ch/data/kunde", importedDataObj.ExternalUrl);
        Assert.Equal(targetSorApp.Id, importedDataObj.DataGovernance?.SystemOfRecordElementId);
        Assert.Equal(aliceAuth.User.Id, importedDataObj.OwnerUserId);

        var importedSysSoft = targetWs.Elements.Single(e => e.Title == "PostgreSQL");
        Assert.Equal(12500.50m, importedSysSoft.TechnologyAnnualCost);
        Assert.Equal(TechnologyStandardStatuses.Approved, importedSysSoft.TechnologyStandardStatus);

        var importedUmlCls = targetWs.Elements.Single(e => e.Id != umlCls.Element.Id && e.Title == "Order");
        Assert.Equal("«entity»", importedUmlCls.Stereotype);
        Assert.Equal(["- id: Guid"], importedUmlCls.Attributes);

        var importedBpmnView = targetWs.Views.Single(v => v.Name == "Bestellprozess");
        Assert.Equal(2, importedBpmnView.Nodes.Count(n => n.ParentNodeId.HasValue));
        Assert.Contains(targetWs.Elements, e => e.Id != task.Element.Id && e.Title == "Auftrag prüfen" && e.BpmnLoopCharacteristic == BpmnLoopCharacteristics.StandardLoop);
        _ = lane;
    }

    [Fact]
    public async Task ViewImport_ReuseByIdVsAlwaysCreateNew_AndCrossWorkspaceUuidCollision()
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Abgleich Test")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("Archi", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "P1")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var view = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg.Id, "Original View", ViewTypes.ArchiMateApplication)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var appA = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "App Original", Notes: "Original Notiz", X: 10, Y: 10, Width: 180, Height: 80)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        var appB = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.ArchiMateApplicationService, "Service Original", X: 250, Y: 10, Width: 180, Height: 80)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(appA.Element.Id, appB.Element.Id, RelationshipTypes.Serving, "bedient", ViewId: view.Id, SourceNodeId: appA.Node.Id, TargetNodeId: appB.Node.Id))).EnsureSuccessStatusCode();

        var exportedJson = await (await alice.GetAsync($"/api/projects/{project.Id}/views/{view.Id}/export")).Content.ReadAsStringAsync();

        // Modify element title in JSON payload to prove reuseById does NOT overwrite existing workspace element
        var doc = JsonNode.Parse(exportedJson)!;
        doc["elements"]![0]!["title"] = "Geänderter Titel in JSON";
        var modifiedJson = doc.ToJsonString();

        // 1. Re-import into SAME workspace with reuseById -> reuses existing elements & relationship, creates new view
        using (var c1 = new StringContent(modifiedJson, Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PostAsync(
                $"/api/projects/{project.Id}/views/import?targetPackageId={pkg.Id}&viewName=Kopie%20Reuse&elementMatchMode=reuseById", c1);
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            var res = (await resp.Content.ReadFromJsonAsync<ViewImportResultDto>(JsonOptions))!;
            Assert.Equal(2, res.ElementsReused);
            Assert.Equal(0, res.ElementsCreated);
            Assert.Equal(1, res.RelationshipsReused);
            Assert.Equal(0, res.RelationshipsCreated);
            Assert.NotEqual(view.Id, res.ViewId);
        }

        var wsAfterReuse = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        Assert.Equal(2, wsAfterReuse.Elements.Count);
        Assert.Contains(wsAfterReuse.Elements, e => e.Id == appA.Element.Id && e.Title == "App Original");

        // 2. Re-import into SAME workspace with alwaysCreateNew -> creates fresh elements & relationships
        using (var c2 = new StringContent(modifiedJson, Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PostAsync(
                $"/api/projects/{project.Id}/views/import?targetPackageId={pkg.Id}&viewName=Kopie%20Neu&elementMatchMode=alwaysCreateNew", c2);
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            var res = (await resp.Content.ReadFromJsonAsync<ViewImportResultDto>(JsonOptions))!;
            Assert.Equal(0, res.ElementsReused);
            Assert.Equal(2, res.ElementsCreated);
            Assert.Equal(0, res.RelationshipsReused);
            Assert.Equal(1, res.RelationshipsCreated);
        }

        var wsAfterNew = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        Assert.Equal(4, wsAfterNew.Elements.Count);
        Assert.Contains(wsAfterNew.Elements, e => e.Id != appA.Element.Id && e.Title == "Geänderter Titel in JSON");

        // 3. Import into SECOND workspace with reuseById -> global UUID collision produces new UUIDs + warnings
        var otherProject = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Anderer Workspace")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var otherRoot = (await (await alice.PostAsJsonAsync($"/api/projects/{otherProject.Id}/model-roots",
            new CreateModelRootRequest("M", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var otherPkg = (await (await alice.PostAsJsonAsync($"/api/projects/{otherProject.Id}/packages",
            new CreatePackageRequest(otherRoot.Id, null, "P2")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        using (var c3 = new StringContent(exportedJson, Encoding.UTF8, "application/json"))
        {
            var resp = await alice.PostAsync(
                $"/api/projects/{otherProject.Id}/views/import?targetPackageId={otherPkg.Id}&elementMatchMode=reuseById", c3);
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            var res = (await resp.Content.ReadFromJsonAsync<ViewImportResultDto>(JsonOptions))!;
            Assert.Equal(0, res.ElementsReused);
            Assert.Equal(2, res.ElementsCreated);
            Assert.Equal(2, res.Warnings.Count);
        }
    }

    [Fact]
    public async Task ViewExportImport_EnforcesRbac_PackageOwnership_AndTenantIsolation()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var teamOwner = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Owner Team View"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamDeptA = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Dept A View"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamOutsider = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Outsider View"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("v.owner@example.com", "Owner Editor", "Password123!", false, teamOwner.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("v.viewer@example.com", "Viewer User", "Password123!", false, teamOwner.Id, TeamRoles.Viewer));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("v.depta@example.com", "Dept A Editor", "Password123!", false, teamDeptA.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("v.outsider@example.com", "Outsider", "Password123!", false, teamOutsider.Id, TeamRoles.Editor));

        var (ownerEditor, _) = await LoginAsync(factory, "v.owner@example.com", "Password123!");
        var (viewer, _) = await LoginAsync(factory, "v.viewer@example.com", "Password123!");
        var (deptAEditor, _) = await LoginAsync(factory, "v.depta@example.com", "Password123!");
        var (outsider, _) = await LoginAsync(factory, "v.outsider@example.com", "Password123!");

        var project = (await (await ownerEditor.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("RBAC View WS", null, teamOwner.Id))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        (await ownerEditor.PutAsJsonAsync($"/api/projects/{project.Id}/shares/{teamDeptA.Id}",
            new UpsertProjectTeamShareRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();

        var root = (await (await ownerEditor.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("M", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var ownerPkg = (await (await ownerEditor.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Owner Package", OwnerTeamId: teamOwner.Id))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var deptAPkg = (await (await ownerEditor.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Dept A Package", OwnerTeamId: teamDeptA.Id))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var view = (await (await ownerEditor.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(ownerPkg.Id, "Exportable", ViewTypes.ArchiMateLayered))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        // Other workspace + package for 400 / 404 checks
        var otherProject = (await (await ownerEditor.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Fremder WS", null, teamOwner.Id))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var otherRoot = (await (await ownerEditor.PostAsJsonAsync($"/api/projects/{otherProject.Id}/model-roots",
            new CreateModelRootRequest("M2", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var otherPkg = (await (await ownerEditor.PostAsJsonAsync($"/api/projects/{otherProject.Id}/packages",
            new CreatePackageRequest(otherRoot.Id, null, "P2"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var otherView = (await (await ownerEditor.PostAsJsonAsync($"/api/projects/{otherProject.Id}/views",
            new CreateViewRequest(otherPkg.Id, "Fremde View", ViewTypes.ArchiMateLayered))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        // Viewer can export (200), cannot import (403)
        var viewerExport = await viewer.GetAsync($"/api/projects/{project.Id}/views/{view.Id}/export");
        Assert.Equal(HttpStatusCode.OK, viewerExport.StatusCode);
        var exportedJson = await viewerExport.Content.ReadAsStringAsync();

        using (var c = new StringContent(exportedJson, Encoding.UTF8, "application/json"))
        {
            Assert.Equal(HttpStatusCode.Forbidden,
                (await viewer.PostAsync($"/api/projects/{project.Id}/views/import?targetPackageId={ownerPkg.Id}", c)).StatusCode);
        }

        // Shared Editor without Pflegehoheit on ownerPkg gets 403; on deptAPkg gets 201
        using (var c = new StringContent(exportedJson, Encoding.UTF8, "application/json"))
        {
            Assert.Equal(HttpStatusCode.Forbidden,
                (await deptAEditor.PostAsync($"/api/projects/{project.Id}/views/import?targetPackageId={ownerPkg.Id}", c)).StatusCode);
        }
        using (var c = new StringContent(exportedJson, Encoding.UTF8, "application/json"))
        {
            Assert.Equal(HttpStatusCode.Created,
                (await deptAEditor.PostAsync($"/api/projects/{project.Id}/views/import?targetPackageId={deptAPkg.Id}", c)).StatusCode);
        }

        // targetPackageId from another workspace returns 400 Bad Request
        using (var c = new StringContent(exportedJson, Encoding.UTF8, "application/json"))
        {
            Assert.Equal(HttpStatusCode.BadRequest,
                (await ownerEditor.PostAsync($"/api/projects/{project.Id}/views/import?targetPackageId={otherPkg.Id}", c)).StatusCode);
        }

        // ViewId from another workspace returns 404; outsider gets 404
        Assert.Equal(HttpStatusCode.NotFound,
            (await ownerEditor.GetAsync($"/api/projects/{project.Id}/views/{otherView.Id}/export")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await outsider.GetAsync($"/api/projects/{project.Id}/views/{view.Id}/export")).StatusCode);
        using (var c = new StringContent(exportedJson, Encoding.UTF8, "application/json"))
        {
            Assert.Equal(HttpStatusCode.NotFound,
                (await outsider.PostAsync($"/api/projects/{project.Id}/views/import?targetPackageId={ownerPkg.Id}", c)).StatusCode);
        }
    }

    [Fact]
    public async Task ViewImport_CollectsAllValidationErrors_AndRollsBackAtomically()
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Validierung WS")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("M", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "P1")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var el1 = Guid.NewGuid();
        var el2 = Guid.NewGuid();
        var rel1 = Guid.NewGuid();
        var node1 = Guid.NewGuid();
        var node2 = Guid.NewGuid();
        var edge1 = Guid.NewGuid();
        var viewId = Guid.NewGuid();

        // Semantic error: cyclic parentNodeId (node1 <-> node2) AND edge1 points to wrong sourceNodeId (node2 instead of node1)
        var invalidSemanticPayload = new
        {
            format = "ea-view-v1",
            schemaVersion = "1.0",
            view = new
            {
                id = viewId,
                name = "Fehlerhafte View",
                viewType = ViewTypes.ArchiMateApplication,
                nodes = new[]
                {
                    new { id = node1, elementId = el1, parentNodeId = (Guid?)node2, x = 0.0, y = 0.0, width = 180.0, height = 80.0 },
                    new { id = node2, elementId = el2, parentNodeId = (Guid?)node1, x = 250.0, y = 0.0, width = 180.0, height = 80.0 }
                },
                edges = new[]
                {
                    new { id = edge1, relationshipId = rel1, sourceNodeId = node2, targetNodeId = node1 }
                }
            },
            elements = new[]
            {
                new { id = el1, elementType = ElementTypes.ArchiMateApplicationComponent, title = "A" },
                new { id = el2, elementType = ElementTypes.ArchiMateApplicationComponent, title = "B" }
            },
            relationships = new[]
            {
                new { id = rel1, sourceElementId = el1, targetElementId = el2, relationshipType = RelationshipTypes.Serving }
            }
        };

        var resp = await alice.PostAsJsonAsync(
            $"/api/projects/{project.Id}/views/import?targetPackageId={pkg.Id}", invalidSemanticPayload);
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);

        var err = (await resp.Content.ReadFromJsonAsync<ImportErrorResponse>(JsonOptions))!;
        Assert.Contains(err.Errors, e => e.JsonPath.Contains("parentNodeId", StringComparison.Ordinal));
        Assert.Contains(err.Errors, e => e.JsonPath == "$.view.edges[0].sourceNodeId");
        Assert.Contains(err.Errors, e => e.JsonPath == "$.view.edges[0].targetNodeId");

        // Schema error (wrong format)
        var badSchemaResp = await alice.PostAsJsonAsync(
            $"/api/projects/{project.Id}/views/import?targetPackageId={pkg.Id}", new { format = "wrong", schemaVersion = "1.0" });
        Assert.Equal(HttpStatusCode.BadRequest, badSchemaResp.StatusCode);

        // Verify zero partial views or elements leaked into the workspace
        var ws = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        Assert.Empty(ws.Views);
        Assert.Empty(ws.Elements);
        Assert.Empty(ws.Relationships);
    }
}
