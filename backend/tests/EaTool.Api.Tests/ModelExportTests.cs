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

public sealed class ModelExportTests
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

        var auth = (await loginResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions))!;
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

    private static void AssertConformsToV1Schema(string rawJson)
    {
        var schemaPath = FindRepoFile("schemas", "ea-model-v1.schema.json");
        var schema = JsonSchema.FromText(File.ReadAllText(schemaPath, Encoding.UTF8));
        var node = JsonNode.Parse(rawJson);
        Assert.NotNull(node);

        var eval = schema.Evaluate(node!, new EvaluationOptions
        {
            OutputFormat = OutputFormat.List,
            RequireFormatValidation = true
        });

        Assert.True(eval.IsValid, $"Exported JSON failed ea-model-v1 schema validation. Raw JSON:\n{rawJson}");
    }

    [Theory]
    [InlineData("gasportfolio-example.v1.json")]
    [InlineData("uml251-showcase.v1.json")]
    [InlineData("order-fulfillment-bpmn.v1.json")]
    public async Task ExportJson_AllSampleModels_ConformToSchemaAndRoundTripCleanly(string sampleFileName)
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var sourceProject = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest($"Source {sampleFileName}", "Roundtrip Quellprojekt")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var samplePath = FindRepoFile("samples", sampleFileName);
        var sampleJson = await File.ReadAllTextAsync(samplePath, Encoding.UTF8);

        using (var importContent = new StringContent(sampleJson, Encoding.UTF8, "application/json"))
        {
            var importResp = await alice.PostAsync($"/api/projects/{sourceProject.Id}/import", importContent);
            Assert.Equal(HttpStatusCode.OK, importResp.StatusCode);
        }

        // Export project as JSON
        var exportResp = await alice.GetAsync($"/api/projects/{sourceProject.Id}/export");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);
        Assert.Equal("application/json", exportResp.Content.Headers.ContentType?.MediaType);
        var contentDisposition = exportResp.Content.Headers.ContentDisposition;
        Assert.NotNull(contentDisposition);
        var downloadName = contentDisposition!.FileNameStar ?? contentDisposition.FileName?.Trim('"');
        Assert.NotNull(downloadName);
        Assert.EndsWith(".v1.json", downloadName!, StringComparison.OrdinalIgnoreCase);

        var exportedJson = await exportResp.Content.ReadAsStringAsync();
        AssertConformsToV1Schema(exportedJson);

        var exportedPayload = JsonSerializer.Deserialize<ImportPayload>(exportedJson, JsonOptions);
        Assert.NotNull(exportedPayload);
        Assert.Equal("1.0", exportedPayload!.SchemaVersion);
        Assert.Equal("Urbanist", exportedPayload.Metadata?.SourceSystem);
        Assert.False(string.IsNullOrWhiteSpace(exportedPayload.Metadata?.ExportedAt));

        // Re-import exported JSON into a brand new empty project
        var targetProject = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest($"Target {sampleFileName}")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        using (var reimportContent = new StringContent(exportedJson, Encoding.UTF8, "application/json"))
        {
            var reimportResp = await alice.PostAsync($"/api/projects/{targetProject.Id}/import", reimportContent);
            Assert.Equal(HttpStatusCode.OK, reimportResp.StatusCode);
        }

        var sourceWs = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{sourceProject.Id}/workspace", JsonOptions))!;
        var targetWs = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{targetProject.Id}/workspace", JsonOptions))!;

        Assert.Equal(sourceWs.ModelRoots.Count, targetWs.ModelRoots.Count);
        Assert.Equal(sourceWs.Packages.Count, targetWs.Packages.Count);
        Assert.Equal(sourceWs.Elements.Count, targetWs.Elements.Count);
        Assert.Equal(sourceWs.Relationships.Count, targetWs.Relationships.Count);
        Assert.Equal(sourceWs.Views.Count, targetWs.Views.Count);
        Assert.Equal(
            sourceWs.Views.Sum(v => v.Nodes.Count),
            targetWs.Views.Sum(v => v.Nodes.Count));
        Assert.Equal(
            sourceWs.Views.Sum(v => v.Edges.Count),
            targetWs.Views.Sum(v => v.Edges.Count));
        Assert.Equal(
            sourceWs.Views.SelectMany(v => v.Nodes).Count(n => n.ParentNodeId.HasValue),
            targetWs.Views.SelectMany(v => v.Nodes).Count(n => n.ParentNodeId.HasValue));
        Assert.Equal(
            sourceWs.Elements.Select(e => e.Title).OrderBy(x => x),
            targetWs.Elements.Select(e => e.Title).OrderBy(x => x));
    }

    [Fact]
    public async Task ExportJson_PreservesNotesTagsCompartmentsRoutingAndNestedPackages()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var sourceProject = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Energiewirtschaft Überblick", "Modell mit Umlauten & Details")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/model-roots",
            new CreateModelRootRequest("Mixed Modell", ModelNotations.Mixed)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        var parentPkg = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Übergeordnetes Paket")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var childPkg = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/packages",
            new CreatePackageRequest(root.Id, parentPkg.Id, "Unterpaket")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var view = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/views",
            new CreateViewRequest(childPkg.Id, "Klassendiagramm", ViewTypes.UmlClass, "Übersicht")))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var clsA = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(
                PackageId: childPkg.Id,
                ElementType: ElementTypes.UmlClass,
                Title: "PortfolioService",
                Alias: "PS",
                Description: "Verwaltet Gas- & Stromportfolios",
                Tags: [new ElementTagDto("owner", "Handel"), new ElementTagDto("tier", "Core")],
                X: 100,
                Y: 120,
                Width: 240,
                Height: 140,
                Stereotype: "«service»",
                Attributes: ["- portfolioId: UUID"],
                Operations: ["+ berechnePosition(): Decimal"],
                Notes: "## Architektur-Notiz\n\nPrüfung mit **Umlauten** (äöüß).")))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        var clsB = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(
                PackageId: childPkg.Id,
                ElementType: ElementTypes.UmlInterface,
                Title: "IMarktdatenProvider",
                X: 520,
                Y: 120,
                Width: 220,
                Height: 100)))
            .Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;

        var relResp = await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/relationships",
            new CreateRelationshipRequest(
                SourceElementId: clsA.Element.Id,
                TargetElementId: clsB.Element.Id,
                RelationshipType: RelationshipTypes.Association,
                Name: "nutzt",
                ViewId: view.Id,
                SourceNodeId: clsA.Node.Id,
                TargetNodeId: clsB.Node.Id,
                SourceHandle: EdgeHandles.Right,
                TargetHandle: EdgeHandles.Left,
                Waypoints: [new EdgeWaypointDto(390, 170), new EdgeWaypointDto(450, 170)],
                IsDirected: true,
                SourceMultiplicity: "1",
                TargetMultiplicity: "0..*",
                SourceRole: "consumer",
                TargetRole: "provider"));
        Assert.Equal(HttpStatusCode.Created, relResp.StatusCode);

        var exportResp = await alice.GetAsync($"/api/projects/{sourceProject.Id}/export");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);
        var exportedJson = await exportResp.Content.ReadAsStringAsync();

        AssertConformsToV1Schema(exportedJson);
        // Verify umlauts & guillemets are emitted legibly rather than unicode-escaped
        Assert.Contains("«service»", exportedJson);
        Assert.Contains("Übergeordnetes Paket", exportedJson);
        Assert.Contains("äöüß", exportedJson);

        // Re-import into empty project and assert every detail survived
        var targetProject = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Reimport Detailprojekt")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        using var reimportContent = new StringContent(exportedJson, Encoding.UTF8, "application/json");
        var reimportResp = await alice.PostAsync($"/api/projects/{targetProject.Id}/import", reimportContent);
        Assert.Equal(HttpStatusCode.OK, reimportResp.StatusCode);

        var targetWs = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{targetProject.Id}/workspace", JsonOptions))!;
        var importedClsA = targetWs.Elements.Single(e => e.Title == "PortfolioService");
        Assert.Equal("PS", importedClsA.Alias);
        Assert.Equal("«service»", importedClsA.Stereotype);
        Assert.Equal(["- portfolioId: UUID"], importedClsA.Attributes);
        Assert.Equal(["+ berechnePosition(): Decimal"], importedClsA.Operations);
        Assert.Contains("äöüß", importedClsA.Notes);
        Assert.Equal(2, importedClsA.Tags.Count);

        var importedChildPkg = targetWs.Packages.Single(p => p.Name == "Unterpaket");
        var importedParentPkg = targetWs.Packages.Single(p => p.Name == "Übergeordnetes Paket");
        Assert.Equal(importedParentPkg.Id, importedChildPkg.ParentPackageId);

        var importedRel = Assert.Single(targetWs.Relationships);
        Assert.True(importedRel.IsDirected);
        Assert.Equal("1", importedRel.SourceMultiplicity);
        Assert.Equal("0..*", importedRel.TargetMultiplicity);
        Assert.Equal("consumer", importedRel.SourceRole);
        Assert.Equal("provider", importedRel.TargetRole);

        var importedEdge = Assert.Single(Assert.Single(targetWs.Views).Edges);
        Assert.Equal(EdgeHandles.Right, importedEdge.SourceHandle);
        Assert.Equal(EdgeHandles.Left, importedEdge.TargetHandle);
        Assert.Equal(2, importedEdge.Waypoints!.Count);
        Assert.Equal(390, importedEdge.Waypoints[0].X);
        Assert.Equal(450, importedEdge.Waypoints[1].X);
    }

    [Fact]
    public async Task ExportJson_EmptyProject_ReturnsValidV1Schema()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var emptyProject = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Leeres Projekt")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var exportResp = await alice.GetAsync($"/api/projects/{emptyProject.Id}/export");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);

        var exportedJson = await exportResp.Content.ReadAsStringAsync();
        AssertConformsToV1Schema(exportedJson);

        var payload = JsonSerializer.Deserialize<ImportPayload>(exportedJson, JsonOptions)!;
        Assert.Equal("1.0", payload.SchemaVersion);
        Assert.Empty(payload.ModelRoots);
        Assert.Empty(payload.Packages);
        Assert.Empty(payload.Elements);
        Assert.Empty(payload.Relationships);
        Assert.Empty(payload.Views);
    }

    [Fact]
    public async Task ExportJson_EnforcesRbacAndCrossTenantIsolation()
    {
        using var factory = new TestWebApplicationFactory();
        var admin = await CreateAuthenticatedClientAsync(factory, "admin@example.com", "Admin1234!");

        var teamA = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Export Team A")))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamB = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Export Team B")))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("export.editor@example.com", "Export Editor", "Password123!", false, teamA.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("export.commenter@example.com", "Export Commenter", "Password123!", false, teamA.Id, TeamRoles.Commenter));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("export.viewer@example.com", "Export Viewer", "Password123!", false, teamA.Id, TeamRoles.Viewer));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("export.outsider@example.com", "Export Outsider", "Password123!", false, teamB.Id, TeamRoles.Editor));

        var editor = await CreateAuthenticatedClientAsync(factory, "export.editor@example.com", "Password123!");
        var commenter = await CreateAuthenticatedClientAsync(factory, "export.commenter@example.com", "Password123!");
        var viewer = await CreateAuthenticatedClientAsync(factory, "export.viewer@example.com", "Password123!");
        var outsider = await CreateAuthenticatedClientAsync(factory, "export.outsider@example.com", "Password123!");
        var anon = factory.CreateClient();

        var project = (await (await editor.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Team A Export Projekt", null, teamA.Id)))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        // Editor, Commenter, and Viewer in Team A can export
        Assert.Equal(HttpStatusCode.OK, (await editor.GetAsync($"/api/projects/{project.Id}/export")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await commenter.GetAsync($"/api/projects/{project.Id}/export")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"/api/projects/{project.Id}/export")).StatusCode);

        // Team B outsider and SuperAdmin without Team A membership receive 404 (no cross-tenant leakage)
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/projects/{project.Id}/export")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/projects/{project.Id}/export")).StatusCode);

        // Unauthenticated client receives 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync($"/api/projects/{project.Id}/export")).StatusCode);
    }

    [Fact]
    public async Task ExportJson_PreservesElementExternalUrl_AndRejectsInvalidUrlOnImport()
    {
        using var factory = new TestWebApplicationFactory();
        var alice = await CreateAuthenticatedClientAsync(factory, "alice@example.com", "Demo1234!");

        var sourceProject = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Link Export Quelle")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Systeme")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var elWithLink = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "SAP S/4HANA",
                ExternalUrl: "https://wiki.firma.ch/systems/sap-s4hana")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        var elWithoutLink = (await (await alice.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "CRM")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        var exportResp = await alice.GetAsync($"/api/projects/{sourceProject.Id}/export");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);
        var exportedJson = await exportResp.Content.ReadAsStringAsync();
        AssertConformsToV1Schema(exportedJson);

        var exportedPayload = JsonSerializer.Deserialize<ImportPayload>(exportedJson, JsonOptions)!;
        Assert.Equal("https://wiki.firma.ch/systems/sap-s4hana",
            exportedPayload.Elements.Single(e => e.Id == elWithLink.Id).ExternalUrl);
        Assert.Null(exportedPayload.Elements.Single(e => e.Id == elWithoutLink.Id).ExternalUrl);

        // Re-import into empty project preserves externalUrl losslessly
        var targetProject = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Link Export Ziel")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        using (var reimportContent = new StringContent(exportedJson, Encoding.UTF8, "application/json"))
        {
            var reimportResp = await alice.PostAsync($"/api/projects/{targetProject.Id}/import", reimportContent);
            Assert.Equal(HttpStatusCode.OK, reimportResp.StatusCode);
        }

        var targetWs = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>(
            $"/api/projects/{targetProject.Id}/workspace", JsonOptions))!;
        Assert.Equal("https://wiki.firma.ch/systems/sap-s4hana",
            targetWs.Elements.Single(e => e.Title == "SAP S/4HANA").ExternalUrl);
        Assert.Null(targetWs.Elements.Single(e => e.Title == "CRM").ExternalUrl);

        // Invalid externalUrl in JSON import payload is rejected with semantic path
        var invalidProject = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Link Import Ungültig")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var jsonDoc = JsonNode.Parse(exportedJson)!;
        jsonDoc["elements"]![0]!["externalUrl"] = "javascript:alert(1)";
        using var invalidContent = new StringContent(jsonDoc.ToJsonString(), Encoding.UTF8, "application/json");
        var invalidResp = await alice.PostAsync($"/api/projects/{invalidProject.Id}/import", invalidContent);
        Assert.Equal(HttpStatusCode.BadRequest, invalidResp.StatusCode);

        var errorResp = (await invalidResp.Content.ReadFromJsonAsync<ImportErrorResponse>(JsonOptions))!;
        Assert.Contains(errorResp.Errors, e => e.JsonPath == "$.elements[0].externalUrl");
    }

    [Fact]
    public async Task ExportJson_RoundTripsDefaultViewId_PackageOwnerTeamName_AndElementAndViewOwners()
    {
        using var factory = new TestWebApplicationFactory();
        var admin = await CreateAuthenticatedClientAsync(factory, "admin@example.com", "Admin1234!");

        var teamOwner = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Architektur Owner")))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamShared = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Abteilung Betrieb")))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        var editorUser = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("ws.editor@example.com", "Eva Editor", "Password123!", false, teamOwner.Id, TeamRoles.Editor)))
            .Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;
        var opsUser = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("ws.ops@example.com", "Olaf Ops", "Password123!", false, teamShared.Id, TeamRoles.Editor)))
            .Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;

        var editor = await CreateAuthenticatedClientAsync(factory, "ws.editor@example.com", "Password123!");

        var sourceProject = (await (await editor.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("RoundTrip Extended", null, teamOwner.Id)))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        (await editor.PutAsJsonAsync($"/api/projects/{sourceProject.Id}/shares/{teamShared.Id}",
            new UpsertProjectTeamShareRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();

        var root = (await (await editor.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/model-roots",
            new CreateModelRootRequest("Modell", ModelNotations.Mixed)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var opsPkg = (await (await editor.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Betriebs-Package", OwnerTeamId: teamShared.Id)))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var view = (await (await editor.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/views",
            new CreateViewRequest(opsPkg.Id, "Startansicht", ViewTypes.ArchiMateLayered, OwnerUserId: opsUser.Id)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        (await editor.PatchAsJsonAsync($"/api/projects/{sourceProject.Id}",
            new { defaultViewId = view.Id })).EnsureSuccessStatusCode();

        var procEl = (await (await editor.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/elements",
            new CreateElementRequest(opsPkg.Id, ElementTypes.ArchiMateBusinessProcess, "Abrechnung", OwnerUserId: editorUser.Id)))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        var umlEl = (await (await editor.PostAsJsonAsync($"/api/projects/{sourceProject.Id}/elements",
            new CreateElementRequest(opsPkg.Id, ElementTypes.UmlClass, "Rechnung", OwnerUserId: opsUser.Id)))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        var exportedJson = await (await editor.GetAsync($"/api/projects/{sourceProject.Id}/export")).Content.ReadAsStringAsync();
        AssertConformsToV1Schema(exportedJson);

        var exportedPayload = JsonSerializer.Deserialize<ImportPayload>(exportedJson, JsonOptions)!;
        Assert.Equal(view.Id, exportedPayload.DefaultViewId);
        Assert.Equal("Abteilung Betrieb", Assert.Single(exportedPayload.Packages).OwnerTeamName);
        Assert.Equal("Eva Editor", exportedPayload.Elements.Single(e => e.Id == procEl.Id).Owner);
        Assert.Equal("Olaf Ops", exportedPayload.Elements.Single(e => e.Id == umlEl.Id).Owner);
        Assert.Equal("Olaf Ops", Assert.Single(exportedPayload.Views).Owner);

        // Re-import into a second empty workspace that also has teamShared
        var targetProject = (await (await editor.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Ziel Extended", null, teamOwner.Id)))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        (await editor.PutAsJsonAsync($"/api/projects/{targetProject.Id}/shares/{teamShared.Id}",
            new UpsertProjectTeamShareRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();

        using var content = new StringContent(exportedJson, Encoding.UTF8, "application/json");
        var importResp = await editor.PostAsync($"/api/projects/{targetProject.Id}/import", content);
        Assert.Equal(HttpStatusCode.OK, importResp.StatusCode);

        var targetWs = (await editor.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{targetProject.Id}/workspace", JsonOptions))!;
        Assert.NotNull(targetWs.Project.DefaultViewId);
        Assert.Equal(targetWs.Project.DefaultViewId, Assert.Single(targetWs.Views).Id);
        Assert.Equal(teamShared.Id, Assert.Single(targetWs.Packages).OwnerTeamId);
        Assert.Equal(editorUser.Id, targetWs.Elements.Single(e => e.Title == "Abrechnung").OwnerUserId);
        Assert.Equal(opsUser.Id, targetWs.Elements.Single(e => e.Title == "Rechnung").OwnerUserId);
        Assert.Equal(opsUser.Id, Assert.Single(targetWs.Views).OwnerUserId);
    }

    [Fact]
    public async Task CreateProjectFromImport_CreatesWorkspaceAtomically_RollsBackOnInvalidJson_AndEnforcesRbac()
    {
        using var factory = new TestWebApplicationFactory();
        var admin = await CreateAuthenticatedClientAsync(factory, "admin@example.com", "Admin1234!");

        var teamA = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Import Team A")))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamB = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Import Team B")))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("imp.editor@example.com", "Imp Editor", "Password123!", false, teamA.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("imp.viewer@example.com", "Imp Viewer", "Password123!", false, teamA.Id, TeamRoles.Viewer));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("imp.outsider@example.com", "Imp Outsider", "Password123!", false, teamB.Id, TeamRoles.Editor));

        var editor = await CreateAuthenticatedClientAsync(factory, "imp.editor@example.com", "Password123!");
        var viewer = await CreateAuthenticatedClientAsync(factory, "imp.viewer@example.com", "Password123!");
        var outsider = await CreateAuthenticatedClientAsync(factory, "imp.outsider@example.com", "Password123!");

        var samplePath = FindRepoFile("samples", "gasportfolio-example.v1.json");
        var sampleJson = await File.ReadAllTextAsync(samplePath, Encoding.UTF8);
        var sampleModel = JsonSerializer.Deserialize<JsonElement>(sampleJson);

        // 1. Viewer in teamA gets 403 Forbidden
        var viewerResp = await viewer.PostAsJsonAsync("/api/projects/import",
            new CreateProjectFromImportRequest("Verboten", null, teamA.Id, sampleModel));
        Assert.Equal(HttpStatusCode.Forbidden, viewerResp.StatusCode);

        // 2. Outsider from teamB gets 404 NotFound for teamA
        var outsiderResp = await outsider.PostAsJsonAsync("/api/projects/import",
            new CreateProjectFromImportRequest("Fremd", null, teamA.Id, sampleModel));
        Assert.Equal(HttpStatusCode.NotFound, outsiderResp.StatusCode);

        // 3. Invalid model rolls back completely (zero empty workspaces created)
        var brokenModel = JsonSerializer.Deserialize<JsonElement>("""{"schemaVersion":"invalid","modelRoots":[],"packages":[],"elements":[],"relationships":[],"views":[]}""");
        var brokenResp = await editor.PostAsJsonAsync("/api/projects/import",
            new CreateProjectFromImportRequest("Sollte nicht existieren", null, teamA.Id, brokenModel));
        Assert.Equal(HttpStatusCode.BadRequest, brokenResp.StatusCode);
        var projectsBefore = (await editor.GetFromJsonAsync<List<ProjectSummaryDto>>("/api/projects", JsonOptions))!;
        Assert.Empty(projectsBefore);

        // 4. Valid 1-click import succeeds with 201 Created
        var createResp = await editor.PostAsJsonAsync("/api/projects/import",
            new CreateProjectFromImportRequest("Gasportfolio 1-Klick", "Direkt aus JSON", teamA.Id, sampleModel));
        Assert.True(createResp.StatusCode == HttpStatusCode.Created, await createResp.Content.ReadAsStringAsync());

        var created = (await createResp.Content.ReadFromJsonAsync<CreateProjectFromImportResultDto>(JsonOptions))!;
        Assert.Equal("Gasportfolio 1-Klick", created.Project.Name);
        Assert.True(created.ImportResult.ElementsImported > 0);
        Assert.False(created.Project.IsEmpty);

        var projectsAfter = (await editor.GetFromJsonAsync<List<ProjectSummaryDto>>("/api/projects", JsonOptions))!;
        Assert.Single(projectsAfter);
        Assert.Equal(created.Project.Id, projectsAfter[0].Id);
    }
}
