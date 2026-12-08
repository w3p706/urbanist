using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.AI;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class InformationFlowTests : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly TestWebApplicationFactory _factory = new();

    public void Dispose() => _factory.Dispose();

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

    private async Task<(Guid ProjectId, Guid RootId, Guid PackageId)> CreateWorkspaceAsync(
        HttpClient client,
        string name,
        Guid? teamId = null)
    {
        var projResp = await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest(name, "Information Flow Test", teamId));
        projResp.EnsureSuccessStatusCode();
        var project = (await projResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var rootResp = await client.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("Architektur", ModelNotations.ArchiMate));
        rootResp.EnsureSuccessStatusCode();
        var root = (await rootResp.Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        var pkgResp = await client.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Core"));
        pkgResp.EnsureSuccessStatusCode();
        var pkg = (await pkgResp.Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        return (project.Id, root.Id, pkg.Id);
    }

    private static async Task<ModelElementDto> CreateElementAsync(
        HttpClient client,
        Guid projectId,
        Guid packageId,
        string elementType,
        string title,
        string alias = "")
    {
        var resp = await client.PostAsJsonAsync($"/api/projects/{projectId}/elements",
            new CreateElementRequest(packageId, elementType, title, alias, "Beschreibung"));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
    }

    private static async Task<ModelRelationshipDto> CreateRelationshipAsync(
        HttpClient client,
        Guid projectId,
        string relType,
        Guid sourceId,
        Guid targetId,
        string name = "",
        string? accessType = null,
        string? crudFlags = null,
        bool? isSystemOfRecord = null,
        IReadOnlyList<Guid>? exchangedObjectIds = null)
    {
        var resp = await client.PostAsJsonAsync($"/api/projects/{projectId}/relationships",
            new CreateRelationshipRequest(
                sourceId,
                targetId,
                relType,
                Name: name,
                AccessType: accessType,
                CrudFlags: crudFlags,
                IsSystemOfRecord: isSystemOfRecord,
                ExchangedObjectIds: exchangedObjectIds));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<CreateRelationshipResponse>(JsonOptions))!.Relationship;
    }

    private static async Task<HttpResponseMessage> PatchJsonAsync(HttpClient client, string url, object body)
    {
        using var req = new HttpRequestMessage(HttpMethod.Patch, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json")
        };
        return await client.SendAsync(req);
    }

    private static async Task<(HttpResponseMessage Response, JsonDocument? Body)> PostMcpAsync(
        HttpClient client,
        object payload,
        string endpoint)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        var resp = await client.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        JsonDocument? doc = string.IsNullOrWhiteSpace(text) ? null : JsonDocument.Parse(text);
        return (resp, doc);
    }

    private static async Task<HubConnection> ConnectSignalRAsync(TestWebApplicationFactory factory, HttpClient authedClient)
    {
        var token = authedClient.DefaultRequestHeaders.Authorization?.Parameter
            ?? throw new InvalidOperationException("Missing Bearer token on HttpClient.");
        var baseAddress = factory.Server.BaseAddress ?? new Uri("http://localhost");
        var hubUri = new Uri(baseAddress, "/hubs/collaboration");

        var connection = new HubConnectionBuilder()
            .WithUrl(hubUri, options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            })
            .Build();

        await connection.StartAsync();
        return connection;
    }

    [Fact]
    public async Task Endpoints_EnforceRbac_AntiProbing_And_FilterParameters()
    {
        var (admin, _) = await LoginAsync(_factory, "admin@example.com", "Admin1234!");

        var teamA = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("IF Team A", "Team A"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamB = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("IF Team B", "Team B"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("if.editor@example.com", "IF Editor", "Password123!", false, teamA.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("if.viewer@example.com", "IF Viewer", "Password123!", false, teamA.Id, TeamRoles.Viewer));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("if.commenter@example.com", "IF Commenter", "Password123!", false, teamA.Id, TeamRoles.Commenter));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("if.outsider@example.com", "IF Outsider", "Password123!", false, teamB.Id, TeamRoles.Editor));

        var (editor, _) = await LoginAsync(_factory, "if.editor@example.com", "Password123!");
        var (viewer, _) = await LoginAsync(_factory, "if.viewer@example.com", "Password123!");
        var (commenter, _) = await LoginAsync(_factory, "if.commenter@example.com", "Password123!");
        var (outsider, _) = await LoginAsync(_factory, "if.outsider@example.com", "Password123!");

        var (projectId, _, pkgId) = await CreateWorkspaceAsync(editor, "IF Workspace", teamA.Id);
        var appA = await CreateElementAsync(editor, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Portal");
        var appB = await CreateElementAsync(editor, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Core");
        var bo = await CreateElementAsync(editor, projectId, pkgId, ElementTypes.ArchiMateBusinessObject, "Vertrag");

        await CreateRelationshipAsync(editor, projectId, RelationshipTypes.Flow, appA.Id, appB.Id, "Verträge", exchangedObjectIds: [bo.Id]);

        // Viewer and Commenter can read GET information-flow
        var viewerResp = await viewer.GetAsync($"/api/projects/{projectId}/analysis/information-flow");
        Assert.Equal(HttpStatusCode.OK, viewerResp.StatusCode);
        var flow = (await viewerResp.Content.ReadFromJsonAsync<InformationFlowResponseDto>(JsonOptions))!;
        Assert.Equal(2, flow.Summary.ApplicationCount);
        Assert.Equal(1, flow.Summary.EdgeCount);
        Assert.Single(flow.Edges[0].ExchangedObjects, o => o.ElementId == bo.Id);

        // Source toggle filter works
        var noFlowResp = await editor.GetFromJsonAsync<InformationFlowResponseDto>(
            $"/api/projects/{projectId}/analysis/information-flow?includeFlow=false", JsonOptions);
        Assert.NotNull(noFlowResp);
        Assert.Equal(0, noFlowResp!.Summary.EdgeCount);

        // Outsider receives 404 Not Found (anti-probing, never 403)
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/projects/{projectId}/analysis/information-flow")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsJsonAsync(
            $"/api/projects/{projectId}/analysis/information-flow/save-view",
            new SaveInformationFlowViewRequest("Illegal", pkgId))).StatusCode);

        // Viewer & Commenter get 403 Forbidden on save-view
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync(
            $"/api/projects/{projectId}/analysis/information-flow/save-view",
            new SaveInformationFlowViewRequest("Viewer Try", pkgId))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await commenter.PostAsJsonAsync(
            $"/api/projects/{projectId}/analysis/information-flow/save-view",
            new SaveInformationFlowViewRequest("Commenter Try", pkgId))).StatusCode);
    }

    [Fact]
    public async Task IncludeLinkedWorkspaces_RespectsCanReadIsolation_And_BridgesCatalogAppsAndDataObjects()
    {
        var (admin, _) = await LoginAsync(_factory, "admin@example.com", "Admin1234!");
        var teamPrimary = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Linked Primary", ""))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamReadable = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Linked Readable", ""))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamSecret = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Linked Secret", ""))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("link.user@example.com", "Link User", "Password123!", false, teamPrimary.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("link.readable@example.com", "Readable User", "Password123!", false, teamReadable.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("link.secret@example.com", "Secret User", "Password123!", false, teamSecret.Id, TeamRoles.Editor));

        var (user, userAuth) = await LoginAsync(_factory, "link.user@example.com", "Password123!");
        var (readableUser, _) = await LoginAsync(_factory, "link.readable@example.com", "Password123!");
        var (secretUser, _) = await LoginAsync(_factory, "link.secret@example.com", "Password123!");

        // Grant link.user Viewer access on teamReadable
        (await admin.PutAsJsonAsync($"/api/admin/teams/{teamReadable.Id}/members/{userAuth.User.Id}", new { role = TeamRoles.Viewer })).EnsureSuccessStatusCode();

        // Primary workspace (teamPrimary)
        var (primaryId, _, primaryPkgId) = await CreateWorkspaceAsync(user, "Primary WS", teamPrimary.Id);
        var coreApp = await CreateElementAsync(user, primaryId, primaryPkgId, ElementTypes.ArchiMateApplicationComponent, "Core App");
        var sharedBo = await CreateElementAsync(user, primaryId, primaryPkgId, ElementTypes.ArchiMateBusinessObject, "Kunde");
        await CreateRelationshipAsync(user, primaryId, RelationshipTypes.Access, coreApp.Id, sharedBo.Id, accessType: AccessTypes.Write, crudFlags: "CU", isSystemOfRecord: true);

        // Publish coreApp and sharedBo to tenant catalog
        var pubAppResp = await user.PostAsJsonAsync($"/api/projects/{primaryId}/elements/{coreApp.Id}/publications",
            new { title = "Core App", category = "CoreSystem", description = "", expectedVersion = 0 });
        pubAppResp.EnsureSuccessStatusCode();
        var pubAppEntryId = (await pubAppResp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();

        var pubBoResp = await user.PostAsJsonAsync($"/api/projects/{primaryId}/elements/{sharedBo.Id}/publications",
            new { title = "Kunde", category = "Glossary", description = "", expectedVersion = 0 });
        pubBoResp.EnsureSuccessStatusCode();
        var pubBoEntryId = (await pubBoResp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();

        // Readable linked workspace (owned by readableUser/teamReadable, user has Viewer access)
        var (readableId, _, readablePkgId) = await CreateWorkspaceAsync(readableUser, "Readable WS", teamReadable.Id);
        var readablePartner = await CreateElementAsync(readableUser, readableId, readablePkgId, ElementTypes.ArchiMateApplicationComponent, "Readable Partner");
        var adoptedApp = (await (await readableUser.PostAsJsonAsync($"/api/projects/{readableId}/catalog-references",
            new { entryId = pubAppEntryId, packageId = readablePkgId })).Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();
        var adoptedBo = (await (await readableUser.PostAsJsonAsync($"/api/projects/{readableId}/catalog-references",
            new { entryId = pubBoEntryId, packageId = readablePkgId })).Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();
        await CreateRelationshipAsync(readableUser, readableId, RelationshipTypes.Flow, adoptedApp, readablePartner.Id, "CrossFlow");
        await CreateRelationshipAsync(readableUser, readableId, RelationshipTypes.Access, readablePartner.Id, adoptedBo, accessType: AccessTypes.Read, crudFlags: "R");

        // Secret linked workspace (teamSecret, link.user has NO access; admin adopts via superadmin or secretUser adopts)
        var (secretId, _, secretPkgId) = await CreateWorkspaceAsync(secretUser, "Secret WS", teamSecret.Id);
        var secretPartner = await CreateElementAsync(secretUser, secretId, secretPkgId, ElementTypes.ArchiMateApplicationComponent, "TopSecret Partner");
        var secretAdoptedApp = (await (await secretUser.PostAsJsonAsync($"/api/projects/{secretId}/catalog-references",
            new { entryId = pubAppEntryId, packageId = secretPkgId })).Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();
        await CreateRelationshipAsync(secretUser, secretId, RelationshipTypes.Flow, secretAdoptedApp, secretPartner.Id, "SecretFlow");

        // Without includeLinkedWorkspaces: only coreApp
        var localOnly = await user.GetFromJsonAsync<InformationFlowResponseDto>(
            $"/api/projects/{primaryId}/analysis/information-flow", JsonOptions);
        Assert.Single(localOnly!.Nodes);

        // With includeLinkedWorkspaces=true: readablePartner appears with IsExternalWorkspace=true; secretPartner is silently excluded!
        var linked = await user.GetFromJsonAsync<InformationFlowResponseDto>(
            $"/api/projects/{primaryId}/analysis/information-flow?includeLinkedWorkspaces=true", JsonOptions);
        Assert.NotNull(linked);
        Assert.Contains(linked!.Nodes, n => n.ElementId == readablePartner.Id && n.IsExternalWorkspace && n.WorkspaceName == "Readable WS");
        Assert.DoesNotContain(linked.Nodes, n => n.ElementId == secretPartner.Id || n.WorkspaceName == "Secret WS");
        var crossEdge = Assert.Single(linked.Edges, e => e.SourceElementId == coreApp.Id && e.TargetElementId == readablePartner.Id);
        Assert.Contains(InformationFlowSources.ExplicitFlow, crossEdge.Sources);
        Assert.Contains(InformationFlowSources.CrudDerived, crossEdge.Sources);
    }

    [Fact]
    public async Task SaveView_CreatesEditableDiagramView_WithoutInventingSemantics_And_ChecksPackageOwnership()
    {
        var (admin, _) = await LoginAsync(_factory, "admin@example.com", "Admin1234!");
        var teamOwner = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("SV Owner", ""))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamForeign = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("SV Foreign", ""))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("sv.editor@example.com", "SV Editor", "Password123!", false, teamOwner.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("sv.dept@example.com", "SV Dept", "Password123!", false, teamForeign.Id, TeamRoles.Editor));

        var (editor, _) = await LoginAsync(_factory, "sv.editor@example.com", "Password123!");
        var (deptClient, _) = await LoginAsync(_factory, "sv.dept@example.com", "Password123!");
        var (projectId, rootId, ownPkgId) = await CreateWorkspaceAsync(editor, "SaveView WS", teamOwner.Id);

        // Share workspace with teamForeign (Editor) and create a package owned by teamOwner
        await editor.PutAsJsonAsync($"/api/projects/{projectId}/shares/{teamForeign.Id}", new { role = TeamRoles.Editor });
        var ownerOnlyPkg = (await (await editor.PostAsJsonAsync($"/api/projects/{projectId}/packages",
            new CreatePackageRequest(rootId, null, "Owner Only Pkg", OwnerTeamId: teamOwner.Id))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        // Build model: Flow + Interface + CRUD-only edge
        var appA = await CreateElementAsync(editor, projectId, ownPkgId, ElementTypes.ArchiMateApplicationComponent, "App A");
        var appB = await CreateElementAsync(editor, projectId, ownPkgId, ElementTypes.ArchiMateApplicationComponent, "App B");
        var appC = await CreateElementAsync(editor, projectId, ownPkgId, ElementTypes.ArchiMateApplicationComponent, "App C");
        var iface = await CreateElementAsync(editor, projectId, ownPkgId, ElementTypes.ArchiMateApplicationInterface, "IF-B");
        var dataObj = await CreateElementAsync(editor, projectId, ownPkgId, ElementTypes.ArchiMateDataObject, "SharedDO");

        await CreateRelationshipAsync(editor, projectId, RelationshipTypes.Composition, appB.Id, iface.Id);
        await CreateRelationshipAsync(editor, projectId, RelationshipTypes.Serving, iface.Id, appA.Id);
        await CreateRelationshipAsync(editor, projectId, RelationshipTypes.Access, appA.Id, dataObj.Id, accessType: AccessTypes.Write, crudFlags: "CU");
        await CreateRelationshipAsync(editor, projectId, RelationshipTypes.Access, appC.Id, dataObj.Id, accessType: AccessTypes.Read, crudFlags: "R");

        var wsBefore = await editor.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions);
        var elemCountBefore = wsBefore!.Elements.Count;
        var relCountBefore = wsBefore.Relationships.Count;

        // Shared team editor lacks package ownership on ownerOnlyPkg -> 403 Forbidden
        var forbiddenResp = await deptClient.PostAsJsonAsync(
            $"/api/projects/{projectId}/analysis/information-flow/save-view",
            new SaveInformationFlowViewRequest("Blocked View", ownerOnlyPkg.Id));
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenResp.StatusCode);

        // Connect SignalR to verify ViewCreated event
        await using var hub = await ConnectSignalRAsync(_factory, editor);
        var viewCreatedEvents = new ConcurrentQueue<DiagramViewDto>();
        hub.On<DiagramViewDto>("ViewCreated", dto => viewCreatedEvents.Enqueue(dto));
        await hub.InvokeAsync("JoinProject", projectId);

        // Save View into ownPkgId
        var saveResp = await editor.PostAsJsonAsync(
            $"/api/projects/{projectId}/analysis/information-flow/save-view",
            new SaveInformationFlowViewRequest("Informationsfluss (08.12.2026)", ownPkgId, IncludeIntermediates: true));
        Assert.Equal(HttpStatusCode.Created, saveResp.StatusCode);
        var saved = (await saveResp.Content.ReadFromJsonAsync<SaveInformationFlowViewResponseDto>(JsonOptions))!;

        Assert.Equal(ViewTypes.ArchiMateApplication, saved.View.ViewType);
        Assert.True(saved.PlacedNodeCount >= 5); // AppA, AppB, AppC, IF-B, SharedDO
        Assert.True(saved.PlacedEdgeCount >= 4); // Composition, Serving, 2x Access

        // 10px / 20px grid alignment invariant
        foreach (var node in saved.View.Nodes)
        {
            Assert.Equal(0, node.X % 10);
            Assert.Equal(0, node.Y % 10);
            Assert.Equal(0, node.Width % 20);
            Assert.Equal(0, node.Height % 20);
        }

        // Strict semantics invariant: zero new ModelElements or ModelRelationships created!
        var wsAfter = await editor.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions);
        Assert.Equal(elemCountBefore, wsAfter!.Elements.Count);
        Assert.Equal(relCountBefore, wsAfter.Relationships.Count);

        // Every ViewEdge maps to an existing ModelRelationship
        var relIds = wsAfter.Relationships.Select(r => r.Id).ToHashSet();
        Assert.All(saved.View.Edges, e => Assert.Contains(e.RelationshipId, relIds));

        // SignalR ViewCreated broadcast received
        for (var i = 0; i < 40 && viewCreatedEvents.IsEmpty; i++) await Task.Delay(25);
        Assert.Contains(viewCreatedEvents, v => v.Id == saved.View.Id);
    }

    [Fact]
    public async Task ExchangedObjectIds_Crud_LifecycleCleanup_OrphanSuppression_And_ExportRoundtrips()
    {
        var (alice, _) = await LoginAsync(_factory, "alice@example.com", "Demo1234!");
        var (projectId, _, pkgId) = await CreateWorkspaceAsync(alice, "ExchangedObjects WS");

        var appA = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Sender");
        var appB = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Receiver");
        var bo = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateBusinessObject, "Rechnung");
        var dataObj = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateDataObject, "RechnungsXML");
        var nonData = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateBusinessProcess, "Fakturierung");

        // 1. Validation: Non-Flow relationship with exchangedObjectIds -> 400
        var nonFlowResp = await alice.PostAsJsonAsync($"/api/projects/{projectId}/relationships",
            new CreateRelationshipRequest(appA.Id, appB.Id, RelationshipTypes.Serving, ExchangedObjectIds: [bo.Id]));
        Assert.Equal(HttpStatusCode.BadRequest, nonFlowResp.StatusCode);

        // 2. Validation: Non-Business/DataObject element in exchangedObjectIds -> 400
        var invalidElResp = await alice.PostAsJsonAsync($"/api/projects/{projectId}/relationships",
            new CreateRelationshipRequest(appA.Id, appB.Id, RelationshipTypes.Flow, ExchangedObjectIds: [nonData.Id]));
        Assert.Equal(HttpStatusCode.BadRequest, invalidElResp.StatusCode);

        // 3. Create valid Flow with deduplicated ordered exchangedObjectIds
        var flowRel = await CreateRelationshipAsync(
            alice, projectId, RelationshipTypes.Flow, appA.Id, appB.Id, "Rechnungsfluss",
            exchangedObjectIds: [bo.Id, dataObj.Id, bo.Id]);
        Assert.Equal([bo.Id, dataObj.Id], flowRel.ExchangedObjectIds);

        // 4. DataPortfolio recognizes Flow usage -> NO ORPHAN_DATA_OBJECT issue!
        var dataPortfolio = await alice.GetFromJsonAsync<DataPortfolioDto>($"/api/projects/{projectId}/portfolio/data", JsonOptions);
        Assert.NotNull(dataPortfolio);
        var boItem = dataPortfolio!.Items.Single(i => i.ElementId == bo.Id);
        Assert.DoesNotContain(boItem.QualityIssues, q => q.Code == "ORPHAN_DATA_OBJECT");

        // 5. Roundtrip ea-model-v1 JSON (target workspace must be empty)
        var exportedModelJson = await alice.GetStringAsync($"/api/projects/{projectId}/export");
        Assert.Contains(bo.Id.ToString(), exportedModelJson);
        var targetModelProj = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Model Import Target", "Empty"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var targetModelProjId = targetModelProj.Id;
        using (var content = new StringContent(exportedModelJson, Encoding.UTF8, "application/json"))
        {
            var impResp = await alice.PostAsync($"/api/projects/{targetModelProjId}/import", content);
            impResp.EnsureSuccessStatusCode();
        }
        var importedWs = await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{targetModelProjId}/workspace", JsonOptions);
        var importedFlow = Assert.Single(importedWs!.Relationships, r => r.RelationshipType == RelationshipTypes.Flow);
        Assert.Equal(2, importedFlow.ExchangedObjectIds.Count);

        // 6. Roundtrip ea-view-v1 JSON even when BO/DO are NOT placed on the view!
        var view = (await (await alice.PostAsJsonAsync($"/api/projects/{projectId}/views",
            new CreateViewRequest(pkgId, "Flow View", ViewTypes.ArchiMateApplication))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        var nA = (await (await alice.PostAsJsonAsync($"/api/projects/{projectId}/views/{view.Id}/nodes",
            new AddViewNodeRequest(appA.Id, 100, 100, 220, 100, AutoConnectExistingRelationships: false))).Content.ReadFromJsonAsync<AddViewNodeResponse>(JsonOptions))!;
        var nB = (await (await alice.PostAsJsonAsync($"/api/projects/{projectId}/views/{view.Id}/nodes",
            new AddViewNodeRequest(appB.Id, 420, 100, 220, 100, AutoConnectExistingRelationships: false))).Content.ReadFromJsonAsync<AddViewNodeResponse>(JsonOptions))!;
        (await alice.PostAsJsonAsync($"/api/projects/{projectId}/views/{view.Id}/edges",
            new AddViewEdgeRequest(flowRel.Id, nA.Node.Id, nB.Node.Id))).EnsureSuccessStatusCode();

        var exportedViewJson = await alice.GetStringAsync($"/api/projects/{projectId}/views/{view.Id}/export");
        Assert.Contains("exchangedObjects", exportedViewJson);

        // Import view into targetModelProjId (which already has BO/DO by title!)
        var targetWs = await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{targetModelProjId}/workspace", JsonOptions);
        var targetPkgId = targetWs!.Packages.First().Id;
        using (var viewContent = new StringContent(exportedViewJson, Encoding.UTF8, "application/json"))
        {
            var viewImpResp = await alice.PostAsync(
                $"/api/projects/{targetModelProjId}/views/import?targetPackageId={targetPkgId}&elementMatchMode=reuseById",
                viewContent);
            Assert.Equal(HttpStatusCode.Created, viewImpResp.StatusCode);
        }

        // 7. Roundtrip AMEFF XML (empty target workspace)
        var ameffXml = await alice.GetStringAsync($"/api/projects/{projectId}/export/archimate");
        Assert.Contains("urbanist:exchangedObjects", ameffXml);
        var ameffTargetProj = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("AMEFF Target", "Empty"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var ameffTargetProjId = ameffTargetProj.Id;
        using (var xmlContent = new StringContent(ameffXml, Encoding.UTF8, "application/xml"))
        {
            var ameffImpResp = await alice.PostAsync($"/api/projects/{ameffTargetProjId}/import/archimate", xmlContent);
            ameffImpResp.EnsureSuccessStatusCode();
        }
        var ameffWs = await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{ameffTargetProjId}/workspace", JsonOptions);
        var ameffFlow = Assert.Single(ameffWs!.Relationships, r => r.RelationshipType == RelationshipTypes.Flow);
        Assert.Equal(2, ameffFlow.ExchangedObjectIds.Count);

        // 8. SignalR RelationshipUpdated on element type change and element deletion
        await using var hub = await ConnectSignalRAsync(_factory, alice);
        var relUpdates = new ConcurrentQueue<ModelRelationshipDto>();
        hub.On<ModelRelationshipDto>("RelationshipUpdated", dto => relUpdates.Enqueue(dto));
        await hub.InvokeAsync("JoinProject", projectId);

        // Change dataObj type to ApplicationComponent -> cleans dataObj from flowRel.ExchangedObjectIds
        var patchTypeResp = await PatchJsonAsync(alice, $"/api/projects/{projectId}/elements/{dataObj.Id}",
            new { elementType = ElementTypes.ArchiMateApplicationComponent });
        patchTypeResp.EnsureSuccessStatusCode();

        for (var i = 0; i < 40 && relUpdates.IsEmpty; i++) await Task.Delay(25);
        Assert.True(relUpdates.TryDequeue(out var afterTypeChange));
        Assert.Equal([bo.Id], afterTypeChange!.ExchangedObjectIds);

        // Delete bo -> cleans bo from flowRel.ExchangedObjectIds & broadcasts RelationshipUpdated
        var delResp = await alice.DeleteAsync($"/api/projects/{projectId}/elements/{bo.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delResp.StatusCode);

        for (var i = 0; i < 40 && relUpdates.IsEmpty; i++) await Task.Delay(25);
        Assert.True(relUpdates.TryDequeue(out var afterDelete));
        Assert.Empty(afterDelete!.ExchangedObjectIds);
    }

    [Fact]
    public async Task ConsistencyCheck_Rule8_And_AiChat_And_McpTools_WorkEndToEnd()
    {
        var fakeClient = new ScriptedToolChatClient(
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("call-flow", "analyze_information_flow", new Dictionary<string, object?> { ["onlyProblems"] = true })
            ])),
            (msgs, _) =>
            {
                var toolResults = string.Join("\n", msgs.Where(m => m.Role == ChatRole.Tool)
                    .SelectMany(m => m.Contents).OfType<FunctionResultContent>()
                    .Select(r => JsonSerializer.Serialize(r.Result)));
                Assert.Contains("Kern-Hub", toolResults);
                Assert.Contains("HIDDEN_INTEGRATION_HUB", toolResults);
                return new ChatResponse(new ChatMessage(ChatRole.Assistant, "Versteckter Hub **Kern-Hub** erkannt."));
            });

        using var factory = new TestWebApplicationFactory(fakeClient);
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");
        var (projectId, _, pkgId) = await CreateWorkspaceAsync(alice, "Consistency & AI Flow WS");

        var hubApp = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Kern-Hub");
        var p1 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "P1");
        var p2 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "P2");
        var p3 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "P3");
        var p4 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "P4");
        var bo = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateBusinessObject, "Auftragsdaten");

        // Bidirectional + mesh >= 3 P2P partners + 5 edges total -> HIDDEN_INTEGRATION_HUB + FRAGILE_P2P_INTEGRATION + P2P_SPAGHETTI_LANDSCAPE
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Flow, p1.Id, hubApp.Id, "f1");
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Flow, hubApp.Id, p1.Id, "f1b");
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Flow, p2.Id, hubApp.Id, "f2");
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Flow, hubApp.Id, p3.Id, "f3");
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Flow, hubApp.Id, p4.Id, "f4");

        // 1. Consistency Check Rule 8
        var consistency = await alice.GetFromJsonAsync<ConsistencyCheckResponseDto>(
            $"/api/projects/{projectId}/analysis/consistency", JsonOptions);
        Assert.NotNull(consistency);
        Assert.Equal(8, consistency!.Summary.TotalChecks);
        var rule8 = Assert.Single(consistency.Checks, c => c.RuleId == "integration-and-information-flow");
        Assert.Contains(rule8.Findings, f => f.Code == "HIDDEN_INTEGRATION_HUB" && f.ElementId == hubApp.Id);
        Assert.Contains(rule8.Findings, f => f.Code == "FRAGILE_P2P_INTEGRATION");
        Assert.Contains(rule8.Findings, f => f.Code == "P2P_SPAGHETTI_LANDSCAPE");

        // 2. Studio AI Chat calling analyze_information_flow
        var threadResp = await alice.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads",
            new { title = "Flow Chat" });
        threadResp.EnsureSuccessStatusCode();
        var threadId = (await threadResp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();

        var sendResp = await alice.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads/{threadId}/messages",
            new SendAiChatMessageRequest("Welche versteckten Hubs und fragilen Kopplungen gibt es?"));
        sendResp.EnsureSuccessStatusCode();
        var jobId = (await sendResp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("jobId").GetGuid();

        AiChatJobStatusResponse? finalStatus = null;
        for (var i = 0; i < 60; i++)
        {
            finalStatus = await alice.GetFromJsonAsync<AiChatJobStatusResponse>(
                $"/api/projects/{projectId}/ai/chat/jobs/{jobId}", JsonOptions);
            if (finalStatus!.Status is "completed" or "failed") break;
            await Task.Delay(50);
        }
        Assert.Equal("completed", finalStatus!.Status);

        // 3. MCP PAT: tools/list + analyze_information_flow + create_relationship/update_relationship_fields with exchangedObjectIds
        var patResp = await alice.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Full Flow PAT", [McpScopes.Read, McpScopes.Write], null, 7));
        patResp.EnsureSuccessStatusCode();
        var pat = (await patResp.Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;

        using var mcpClient = factory.CreateClient();
        mcpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pat.RawToken);

        var (listResp, listDoc) = await PostMcpAsync(mcpClient, new
        {
            jsonrpc = "2.0",
            id = "list-1",
            method = "tools/list",
            @params = new { }
        }, "/api/mcp");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        using (listDoc)
        {
            var tools = listDoc!.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray().ToList();
            var infoFlowTool = Assert.Single(tools, t => t.GetProperty("name").GetString() == "analyze_information_flow");
            Assert.True(infoFlowTool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
            Assert.False(infoFlowTool.GetProperty("annotations").GetProperty("destructiveHint").GetBoolean());
        }

        // Call analyze_information_flow via global /api/mcp
        var (callResp, callDoc) = await PostMcpAsync(mcpClient, new
        {
            jsonrpc = "2.0",
            id = "call-1",
            method = "tools/call",
            @params = new
            {
                name = "analyze_information_flow",
                arguments = new { projectId = projectId.ToString(), onlyProblems = false }
            }
        }, "/api/mcp");
        Assert.Equal(HttpStatusCode.OK, callResp.StatusCode);
        using (callDoc)
        {
            var res = callDoc!.RootElement.GetProperty("result");
            Assert.False(res.GetProperty("isError").GetBoolean());
            var payload = JsonDocument.Parse(res.GetProperty("content")[0].GetProperty("text").GetString()!);
            using (payload)
            {
                Assert.Equal(1, payload.RootElement.GetProperty("summary").GetProperty("hiddenHubCount").GetInt32());
                Assert.Contains("/portfolio/data?dview=flow", payload.RootElement.GetProperty("studioUrl").GetString());
            }
        }

        // Call create_relationship with exchangedObjectIds via MCP
        var (createRelResp, createRelDoc) = await PostMcpAsync(mcpClient, new
        {
            jsonrpc = "2.0",
            id = "call-create-rel",
            method = "tools/call",
            @params = new
            {
                name = "create_relationship",
                arguments = new
                {
                    projectId = projectId.ToString(),
                    sourceElementId = p1.Id.ToString(),
                    targetElementId = p2.Id.ToString(),
                    relationshipType = RelationshipTypes.Flow,
                    name = "Direktfluss",
                    exchangedObjectIds = new[] { bo.Id.ToString() }
                }
            }
        }, "/api/mcp");
        Assert.Equal(HttpStatusCode.OK, createRelResp.StatusCode);
        Guid createdRelId;
        using (createRelDoc)
        {
            var res = createRelDoc!.RootElement.GetProperty("result");
            Assert.False(res.GetProperty("isError").GetBoolean());
            var payload = JsonDocument.Parse(res.GetProperty("content")[0].GetProperty("text").GetString()!);
            using (payload)
            {
                var relJson = payload.RootElement.GetProperty("relationship");
                createdRelId = relJson.GetProperty("id").GetGuid();
                var eoIds = relJson.GetProperty("exchangedObjectIds").EnumerateArray().Select(x => x.GetGuid()).ToList();
                Assert.Equal([bo.Id], eoIds);
            }
        }

        // Call update_relationship_fields to clear exchangedObjectIds via empty array []
        var (updRelResp, updRelDoc) = await PostMcpAsync(mcpClient, new
        {
            jsonrpc = "2.0",
            id = "call-upd-rel",
            method = "tools/call",
            @params = new
            {
                name = "update_relationship_fields",
                arguments = new
                {
                    projectId = projectId.ToString(),
                    relationshipId = createdRelId.ToString(),
                    exchangedObjectIds = Array.Empty<string>()
                }
            }
        }, "/api/mcp");
        Assert.Equal(HttpStatusCode.OK, updRelResp.StatusCode);
        using (updRelDoc)
        {
            var res = updRelDoc!.RootElement.GetProperty("result");
            Assert.False(res.GetProperty("isError").GetBoolean());
            var payload = JsonDocument.Parse(res.GetProperty("content")[0].GetProperty("text").GetString()!);
            using (payload)
            {
                var eoIds = payload.RootElement.GetProperty("relationship").GetProperty("exchangedObjectIds").EnumerateArray().ToList();
                Assert.Empty(eoIds);
            }
        }
    }

    private sealed class ScriptedToolChatClient(
        params Func<IList<ChatMessage>, ChatOptions?, ChatResponse>[] steps) : IChatClient
    {
        private int _index;

        public ChatClientMetadata Metadata => new("FakeProvider", new Uri("http://localhost"), "fake-model");

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var list = messages.ToList();
            var idx = Math.Min(_index++, steps.Length - 1);
            return Task.FromResult(steps[idx](list, options));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var resp = await GetResponseAsync(messages, options, cancellationToken);
            foreach (var content in resp.Messages.SelectMany(m => m.Contents))
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, [content]);
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
