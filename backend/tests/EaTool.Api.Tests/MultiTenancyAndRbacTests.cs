using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Email;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class MultiTenancyAndRbacTests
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

    [Fact]
    public async Task TenantImport_RoundTripsExportAndRollsBackInvalidWorkspace()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");
        var memberships = await alice.GetFromJsonAsync<JsonElement>("/api/tenants");
        var team = memberships[0].GetProperty("teamIds")[0].GetGuid();
        var created = await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Test", "", team));
        var project = (await created.Content.ReadFromJsonAsync<ProjectSummaryDto>())!;
        (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("Modell", ModelNotations.ArchiMate))).EnsureSuccessStatusCode();
        var archive = await admin.GetFromJsonAsync<System.Text.Json.Nodes.JsonObject>($"/api/admin/tenants/{Tenant.InitialTenantId}/export");
        const string path = "/api/admin/tenants/import";
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.PostAsJsonAsync(path, archive)).StatusCode);
        var response = await admin.PostAsJsonAsync(path, archive);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var copy = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.NotEqual(Tenant.InitialTenantId, copy);
        var exported = await admin.GetFromJsonAsync<JsonElement>($"/api/admin/tenants/{copy}/export");
        var workspace = exported.GetProperty("workspaces")[0];
        Assert.NotEqual(project.Id, workspace.GetProperty("id").GetGuid());
        Assert.Equal("Modell", workspace.GetProperty("model").GetProperty("modelRoots")[0].GetProperty("name").GetString());
        Assert.Equal(archive!["members"]!.AsArray().Count, exported.GetProperty("members").GetArrayLength());
        archive["workspaces"]![0]!["model"]!["schemaVersion"] = "invalid";
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(path, archive)).StatusCode);
        Assert.Equal(2, (await admin.GetFromJsonAsync<JsonElement>("/api/admin/tenants")).GetArrayLength());
    }

    [Fact]
    public async Task TenantLifecycle_RestrictsMembersAndPreservesOtherTenants()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");
        var id = Tenant.InitialTenantId;
        var path = $"/api/admin/tenants/{id}";
        var tenants = await alice.GetFromJsonAsync<JsonElement>("/api/tenants");
        var team = tenants[0].GetProperty("teamIds")[0].GetGuid();
        var project = await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Exporttest", "", team));
        project.EnsureSuccessStatusCode();
        var projectId = (await project.Content.ReadFromJsonAsync<ProjectSummaryDto>())!.Id;
        var other = await admin.PostAsJsonAsync("/api/tenants", new { name = "Weiterer Mandant", administratorUserId = (await admin.GetFromJsonAsync<AdminUserDto[]>("/api/admin/users"))![0].Id });
        other.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.GetAsync(path + "/export")).StatusCode);
        (await admin.PatchAsJsonAsync(path, new { name = "Umbenannt" })).EnsureSuccessStatusCode();
        var data = await admin.GetFromJsonAsync<JsonElement>(path + "/export");
        Assert.Equal("Umbenannt", data.GetProperty("tenant").GetProperty("name").GetString());
        Assert.Contains(data.GetProperty("workspaces").EnumerateArray(), w => w.GetProperty("id").GetGuid() == projectId);
        alice.DefaultRequestHeaders.Add("X-Tenant-Id", id.ToString());
        (await admin.PatchAsJsonAsync(path, new { isActive = false })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await alice.GetAsync($"/api/projects/{projectId}/workspace")).StatusCode);
        (await admin.PatchAsJsonAsync(path, new { isActive = true })).EnsureSuccessStatusCode();
        (await alice.GetAsync($"/api/projects/{projectId}/workspace")).EnsureSuccessStatusCode();
        (await admin.DeleteAsync(path)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(path + "/export")).StatusCode);
        Assert.Single((await admin.GetFromJsonAsync<JsonElement>("/api/admin/tenants")).EnumerateArray());
    }

    [Fact]
    public async Task CrossTenantIsolation_TeamBCannotSeeOrMutateTeamAProjects_AndSuperAdminWithoutMembershipGets404()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var teamA = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Team Alpha", "Mandant A"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamB = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Team Beta", "Mandant B"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("editor.a@example.com", "Editor A", "Password123!", false, teamA.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("editor.b@example.com", "Editor B", "Password123!", false, teamB.Id, TeamRoles.Editor));

        var (clientA, _) = await LoginAsync(factory, "editor.a@example.com", "Password123!");
        var (clientB, _) = await LoginAsync(factory, "editor.b@example.com", "Password123!");

        // Team A creates a project + model + package + element
        var projAResp = await clientA.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Geheimes Projekt A", "Nur für Team Alpha", teamA.Id));
        Assert.Equal(HttpStatusCode.Created, projAResp.StatusCode);
        var projA = (await projAResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        Assert.Equal(teamA.Id, projA.TeamId);
        Assert.Equal(TeamRoles.Editor, projA.CurrentUserRole);

        var rootA = (await (await clientA.PostAsJsonAsync($"/api/projects/{projA.Id}/model-roots",
            new CreateModelRootRequest("Archi", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkgA = (await (await clientA.PostAsJsonAsync($"/api/projects/{projA.Id}/packages",
            new CreatePackageRequest(rootA.Id, null, "Core"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var elemA = (await (await clientA.PostAsJsonAsync($"/api/projects/{projA.Id}/elements",
            new CreateElementRequest(pkgA.Id, ElementTypes.ArchiMateApplicationComponent, "Secret App"))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        // Team B cannot see Team A's project in GET /api/projects
        var projectsForB = (await clientB.GetFromJsonAsync<List<ProjectSummaryDto>>("/api/projects", JsonOptions))!;
        Assert.Empty(projectsForB);

        // Team B gets 404 (never 403 or 200) on every direct project route
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/api/projects/{projA.Id}/workspace")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.DeleteAsync($"/api/projects/{projA.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.PostAsJsonAsync($"/api/projects/{projA.Id}/elements",
            new CreateElementRequest(pkgA.Id, ElementTypes.ArchiMateApplicationComponent, "Injected"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.PatchAsJsonAsync($"/api/projects/{projA.Id}/elements/{elemA.Id}",
            new PatchElementRequest(Title: "Hijacked"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.PostAsync($"/api/projects/{projA.Id}/import",
            new StringContent("{}", Encoding.UTF8, "application/json"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.PostAsJsonAsync($"/api/projects/{projA.Id}/ai/generate-diagram",
            new { mode = "createView", prompt = "test", notation = "ArchiMate" })).StatusCode);

        // SuperAdmin without explicit membership in Team A also receives 404 on workspace (least privilege)
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/projects/{projA.Id}/workspace")).StatusCode);

        // Team B cannot create a project inside Team A
        var crossCreateResp = await clientB.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Cross-Team Attempt", null, teamA.Id));
        Assert.Equal(HttpStatusCode.NotFound, crossCreateResp.StatusCode);

        // Non-SuperAdmin cannot access /api/admin/*
        Assert.Equal(HttpStatusCode.Forbidden, (await clientA.GetAsync("/api/admin/teams")).StatusCode);
    }

    [Fact]
    public async Task RbacRoles_ViewerAndCommenterAreReadOnly_EditorHasFullAccess_AndMultiTeamUserHasPerTeamPermissions()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var teamA = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Team RBAC A"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamB = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Team RBAC B"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        var viewerUser = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("viewer@example.com", "Vera Viewer", "Password123!", false, teamA.Id, TeamRoles.Viewer))).Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;
        var commenterUser = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("commenter@example.com", "Carl Commenter", "Password123!", false, teamA.Id, TeamRoles.Commenter))).Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;
        var multiUser = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("multi@example.com", "Mina Multi", "Password123!", false, teamA.Id, TeamRoles.Editor))).Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;
        await admin.PutAsJsonAsync($"/api/admin/teams/{teamB.Id}/members/{multiUser.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Viewer));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("editor.b@example.com", "Ben Editor B", "Password123!", false, teamB.Id, TeamRoles.Editor));

        var (viewer, _) = await LoginAsync(factory, "viewer@example.com", "Password123!");
        var (commenter, _) = await LoginAsync(factory, "commenter@example.com", "Password123!");
        var (multi, _) = await LoginAsync(factory, "multi@example.com", "Password123!");
        var (editorB, _) = await LoginAsync(factory, "editor.b@example.com", "Password123!");

        // Mina (Editor in Team A) creates a project in Team A
        var projA = (await (await multi.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Projekt A", null, teamA.Id))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var rootA = (await (await multi.PostAsJsonAsync($"/api/projects/{projA.Id}/model-roots",
            new CreateModelRootRequest("M1", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkgA = (await (await multi.PostAsJsonAsync($"/api/projects/{projA.Id}/packages",
            new CreatePackageRequest(rootA.Id, null, "P1"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        // Ben (Editor in Team B) creates a project in Team B
        var projB = (await (await editorB.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Projekt B", null, teamB.Id))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        // Viewer & Commenter can read Team A project & workspace, but get 403 on every mutation
        foreach (var (readOnlyClient, expectedRole) in new[] { (viewer, TeamRoles.Viewer), (commenter, TeamRoles.Commenter) })
        {
            var list = (await readOnlyClient.GetFromJsonAsync<List<ProjectSummaryDto>>($"/api/projects?teamId={teamA.Id}", JsonOptions))!;
            Assert.Single(list);
            Assert.Equal(expectedRole, list[0].CurrentUserRole);

            var wsResp = await readOnlyClient.GetAsync($"/api/projects/{projA.Id}/workspace");
            Assert.Equal(HttpStatusCode.OK, wsResp.StatusCode);

            Assert.Equal(HttpStatusCode.Forbidden, (await readOnlyClient.PostAsJsonAsync("/api/projects",
                new CreateProjectRequest("Forbidden Project", null, teamA.Id))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await readOnlyClient.PostAsJsonAsync($"/api/projects/{projA.Id}/elements",
                new CreateElementRequest(pkgA.Id, ElementTypes.ArchiMateApplicationComponent, "Nope"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await readOnlyClient.DeleteAsync($"/api/projects/{projA.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await readOnlyClient.PostAsync($"/api/projects/{projA.Id}/import",
                new StringContent("{}", Encoding.UTF8, "application/json"))).StatusCode);
        }

        // Multi-team user: Editor in Team A, Viewer in Team B
        Assert.Equal(HttpStatusCode.OK, (await multi.GetAsync($"/api/projects/{projB.Id}/workspace")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await multi.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Nope B", null, teamB.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await multi.DeleteAsync($"/api/projects/{projB.Id}")).StatusCode);

        // Editor in Team A can delete Team A's project
        Assert.Equal(HttpStatusCode.NoContent, (await multi.DeleteAsync($"/api/projects/{projA.Id}")).StatusCode);

        Assert.NotEqual(Guid.Empty, viewerUser.Id);
        Assert.NotEqual(Guid.Empty, commenterUser.Id);
    }

    [Fact]
    public async Task InvitationFlow_EndToEnd_OutboxWritesMailFile_NewAndExistingUsersAccept_AndInvalidTokensRejected()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var teamAlpha = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Team Invite Alpha"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamBeta = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Team Invite Beta"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        // 1. Invite brand-new user Clara into Team Alpha as Editor
        var invResp = await admin.PostAsJsonAsync($"/api/admin/teams/{teamAlpha.Id}/invitations",
            new CreateInvitationRequest("clara@example.com", TeamRoles.Editor));
        Assert.Equal(HttpStatusCode.Created, invResp.StatusCode);

        // Wait for EmailOutboxWorker + FileEmailTransport to write the .json & .eml files
        var mailFile = await WaitForMailFileAsync(factory.MailDropDirectory, "clara@example.com", teamAlpha.Name);
        Assert.True(File.Exists(Path.ChangeExtension(mailFile.FilePath, ".eml")));
        var rawToken = ExtractTokenFromText(mailFile.Record.TextBody);
        Assert.False(string.IsNullOrWhiteSpace(rawToken));

        // 2. Inspect invitation publicly via POST body (GET query route is disabled to avoid URL token leaks)
        var anon = factory.CreateClient();
        Assert.Equal(HttpStatusCode.MethodNotAllowed,
            (await anon.GetAsync($"/api/invitations/inspect?token={Uri.EscapeDataString(rawToken)}")).StatusCode);

        var inspectResp = await anon.PostAsJsonAsync("/api/invitations/inspect", new InspectTokenRequest(rawToken));
        Assert.Equal(HttpStatusCode.OK, inspectResp.StatusCode);
        var preview = (await inspectResp.Content.ReadFromJsonAsync<InvitationPreviewDto>(JsonOptions))!;
        Assert.Equal("clara@example.com", preview.Email);
        Assert.Equal(teamAlpha.Name, preview.TeamName);
        Assert.Equal(TeamRoles.Editor, preview.Role);
        Assert.False(preview.UserAlreadyExists);

        // 3. Accept invitation as new user
        var acceptResp = await anon.PostAsJsonAsync("/api/invitations/accept",
            new AcceptInvitationRequest(rawToken, DisplayName: "Clara Hoffmann", Password: "ClaraPassword123!"));
        Assert.Equal(HttpStatusCode.OK, acceptResp.StatusCode);
        var claraAuth = (await acceptResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions))!;
        Assert.Equal("Clara Hoffmann", claraAuth.User.DisplayName);
        Assert.Single(claraAuth.User.Memberships);
        Assert.Equal(teamAlpha.Id, claraAuth.User.Memberships[0].TeamId);
        Assert.Equal(TeamRoles.Editor, claraAuth.User.Memberships[0].Role);

        // 4. Reusing an already accepted token returns 410 Gone
        var reuseResp = await anon.PostAsJsonAsync("/api/invitations/inspect", new InspectTokenRequest(rawToken));
        Assert.Equal(HttpStatusCode.Gone, reuseResp.StatusCode);

        // 5. Invite existing user Clara into Team Beta as Viewer
        var inv2Resp = await admin.PostAsJsonAsync($"/api/admin/teams/{teamBeta.Id}/invitations",
            new CreateInvitationRequest("clara@example.com", TeamRoles.Viewer));
        Assert.Equal(HttpStatusCode.Created, inv2Resp.StatusCode);

        var mailFile2 = await WaitForMailFileAsync(factory.MailDropDirectory, "clara@example.com", teamBeta.Name);
        var rawToken2 = ExtractTokenFromText(mailFile2.Record.TextBody);

        var preview2Resp = await anon.PostAsJsonAsync("/api/invitations/inspect", new InspectTokenRequest(rawToken2));
        Assert.Equal(HttpStatusCode.OK, preview2Resp.StatusCode);
        var preview2 = (await preview2Resp.Content.ReadFromJsonAsync<InvitationPreviewDto>(JsonOptions))!;
        Assert.True(preview2.UserAlreadyExists);

        // Wrong password for existing account must fail with 401
        var badAccept = await anon.PostAsJsonAsync("/api/invitations/accept",
            new AcceptInvitationRequest(rawToken2, Password: "WrongPassword!"));
        Assert.Equal(HttpStatusCode.Unauthorized, badAccept.StatusCode);

        // Correct password joins Team Beta
        var goodAccept = await anon.PostAsJsonAsync("/api/invitations/accept",
            new AcceptInvitationRequest(rawToken2, Password: "ClaraPassword123!"));
        Assert.Equal(HttpStatusCode.OK, goodAccept.StatusCode);
        var updatedAuth = (await goodAccept.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions))!;
        Assert.Equal(2, updatedAuth.User.Memberships.Count);
        Assert.Contains(updatedAuth.User.Memberships, m => m.TeamId == teamAlpha.Id && m.Role == TeamRoles.Editor);
        Assert.Contains(updatedAuth.User.Memberships, m => m.TeamId == teamBeta.Id && m.Role == TeamRoles.Viewer);

        // 6. Revoked invitation returns 410 Gone
        var inv3 = (await (await admin.PostAsJsonAsync($"/api/admin/teams/{teamBeta.Id}/invitations",
            new CreateInvitationRequest("revoked@example.com", TeamRoles.Commenter))).Content.ReadFromJsonAsync<AdminInvitationDto>(JsonOptions))!;
        var mailFile3 = await WaitForMailFileAsync(factory.MailDropDirectory, "revoked@example.com", teamBeta.Name);
        var rawToken3 = ExtractTokenFromText(mailFile3.Record.TextBody);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/admin/invitations/{inv3.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await anon.PostAsJsonAsync("/api/invitations/inspect", new InspectTokenRequest(rawToken3))).StatusCode);
    }

    [Fact]
    public async Task SignalR_CrossTenantJoinProjectIsRejected_AndTeamMemberCanJoin()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var teamA = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("SignalR Team A"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamB = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("SignalR Team B"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("sr.editor.a@example.com", "SR Editor A", "Password123!", false, teamA.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("sr.viewer.a@example.com", "SR Viewer A", "Password123!", false, teamA.Id, TeamRoles.Viewer));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("sr.editor.b@example.com", "SR Editor B", "Password123!", false, teamB.Id, TeamRoles.Editor));

        var (editorA, _) = await LoginAsync(factory, "sr.editor.a@example.com", "Password123!");
        var (_, viewerAAuth) = await LoginAsync(factory, "sr.viewer.a@example.com", "Password123!");
        var (_, editorBAuth) = await LoginAsync(factory, "sr.editor.b@example.com", "Password123!");

        var projA = (await (await editorA.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("SignalR Projekt A", null, teamA.Id))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var hubUri = new Uri(factory.Server.BaseAddress, "/hubs/collaboration");

        await using var connB = new HubConnectionBuilder()
            .WithUrl(hubUri, options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>(editorBAuth.Token);
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            })
            .Build();
        await connB.StartAsync();

        var ex = await Assert.ThrowsAsync<HubException>(() => connB.InvokeAsync("JoinProject", projA.Id.ToString("D")));
        Assert.Contains("Project not found", ex.Message, StringComparison.OrdinalIgnoreCase);

        await using var connViewerA = new HubConnectionBuilder()
            .WithUrl(hubUri, options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>(viewerAAuth.Token);
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            })
            .Build();
        await connViewerA.StartAsync();

        // Viewer in Team A can join and set active view
        await connViewerA.InvokeAsync("JoinProject", projA.Id.ToString("D"));
        await connViewerA.InvokeAsync("SetActiveView", projA.Id.ToString("D"), null);
    }

    [Fact]
    public async Task DeactivatedUser_OpenSignalRConnectionsAreTerminated_AndCannotRejoinWorkspaceOrCommentGroups()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var team = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Deactivate SignalR Team"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        var ownerResp = await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("sr.owner@example.com", "SR Owner", "Password123!", false, team.Id, TeamRoles.Editor));
        ownerResp.EnsureSuccessStatusCode();
        var targetResp = await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("sr.target@example.com", "SR Target", "Password123!", false, team.Id, TeamRoles.Editor));
        targetResp.EnsureSuccessStatusCode();
        var targetUser = (await targetResp.Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;

        var outOfBandResp = await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("sr.oob@example.com", "SR OutOfBand", "Password123!", false, team.Id, TeamRoles.Editor));
        outOfBandResp.EnsureSuccessStatusCode();
        var outOfBandUser = (await outOfBandResp.Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;

        var (ownerClient, ownerAuth) = await LoginAsync(factory, "sr.owner@example.com", "Password123!");
        var (_, targetAuth) = await LoginAsync(factory, "sr.target@example.com", "Password123!");
        var (_, outOfBandAuth) = await LoginAsync(factory, "sr.oob@example.com", "Password123!");

        var project = (await (await ownerClient.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Deactivate SignalR Projekt", null, team.Id))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await ownerClient.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await ownerClient.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Core"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var view = (await (await ownerClient.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg.Id, "Main View", ViewTypes.ArchiMateApplication))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        var element = (await (await ownerClient.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "Core App"))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        var hubUri = new Uri(factory.Server.BaseAddress, "/hubs/collaboration");
        var serverHandler = factory.Server.CreateHandler();

        HubConnection BuildHub(string token) =>
            new HubConnectionBuilder()
                .WithUrl(hubUri, options =>
                {
                    options.HttpMessageHandlerFactory = _ => serverHandler;
                    options.AccessTokenProvider = () => Task.FromResult<string?>(token);
                    options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets;
                    options.WebSocketFactory = async (context, ct) =>
                    {
                        var wsClient = factory.Server.CreateWebSocketClient();
                        wsClient.ConfigureRequest = req =>
                        {
                            req.Headers.Authorization = $"Bearer {token}";
                        };
                        return await wsClient.ConnectAsync(context.Uri, ct);
                    };
                })
                .Build();

        await using var ownerHub = BuildHub(ownerAuth.Token);
        await using var joinedTargetHub = BuildHub(targetAuth.Token);
        await using var idleTargetHub = BuildHub(targetAuth.Token);
        await using var oobHub = BuildHub(outOfBandAuth.Token);

        var timeout = TimeSpan.FromSeconds(5);
        var joinedClosedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var idleClosedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var targetEventsAfterDeactivate = System.Threading.Channels.Channel.CreateUnbounded<string>();
        var ownerPresence = System.Threading.Channels.Channel.CreateUnbounded<IReadOnlyList<PresenceUserDto>>();

        joinedTargetHub.Closed += _ =>
        {
            joinedClosedTcs.TrySetResult();
            return Task.CompletedTask;
        };
        idleTargetHub.Closed += _ =>
        {
            idleClosedTcs.TrySetResult();
            return Task.CompletedTask;
        };

        var targetElementBeforeTcs = new TaskCompletionSource<ModelElementDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var targetCommentBeforeTcs = new TaskCompletionSource<CommentDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var trackTargetAfter = false;

        joinedTargetHub.On<ModelElementDto>("ElementUpdated", el =>
        {
            if (Volatile.Read(ref trackTargetAfter))
            {
                targetEventsAfterDeactivate.Writer.TryWrite($"ElementUpdated:{el.Title}");
            }
            else
            {
                targetElementBeforeTcs.TrySetResult(el);
            }
        });
        joinedTargetHub.On<CommentDto>("CommentCreated", c =>
        {
            if (Volatile.Read(ref trackTargetAfter))
            {
                targetEventsAfterDeactivate.Writer.TryWrite($"CommentCreated:{c.Body}");
            }
            else
            {
                targetCommentBeforeTcs.TrySetResult(c);
            }
        });
        ownerHub.On<IReadOnlyList<PresenceUserDto>>("PresenceUpdated", users => ownerPresence.Writer.TryWrite(users));

        await ownerHub.StartAsync();
        await joinedTargetHub.StartAsync();
        await idleTargetHub.StartAsync();
        await oobHub.StartAsync();

        var projectKey = project.Id.ToString("D");
        await ownerHub.InvokeAsync("JoinProject", projectKey);
        await joinedTargetHub.InvokeAsync("JoinProject", projectKey);

        // Verify live model and comment delivery before deactivation
        (await ownerClient.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{element.Id}",
            new PatchElementRequest(Title: "Core App v1"))).EnsureSuccessStatusCode();
        Assert.Equal("Core App v1", (await targetElementBeforeTcs.Task.WaitAsync(timeout)).Title);

        (await ownerClient.PostAsJsonAsync($"/api/projects/{project.Id}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, view.Id, "Before deactivate"))).EnsureSuccessStatusCode();
        Assert.Equal("Before deactivate", (await targetCommentBeforeTcs.Task.WaitAsync(timeout)).Body);

        while (ownerPresence.Reader.TryRead(out _)) { }
        Volatile.Write(ref trackTargetAfter, true);

        // 1. Admin deactivates targetUser -> both open connections are aborted immediately
        (await admin.PatchAsJsonAsync($"/api/admin/users/{targetUser.Id}",
            new UpdateUserRequest(IsActive: false))).EnsureSuccessStatusCode();

        await joinedClosedTcs.Task.WaitAsync(timeout);
        await idleClosedTcs.Task.WaitAsync(timeout);
        Assert.Equal(HubConnectionState.Disconnected, joinedTargetHub.State);
        Assert.Equal(HubConnectionState.Disconnected, idleTargetHub.State);

        // Remaining owner receives PresenceUpdated excluding deactivated user
        var latestPresence = await ownerPresence.Reader.ReadAsync().AsTask().WaitAsync(timeout);
        Assert.DoesNotContain(latestPresence, u => u.UserId == targetUser.Id);

        // Reconnecting with the existing token is rejected
        await using var reconnectHub = BuildHub(targetAuth.Token);
        await Assert.ThrowsAnyAsync<Exception>(() => reconnectHub.StartAsync());

        // 2. Out-of-band deactivation while oobHub is still open (connected, not yet joined to workspace)
        var oobEvents = System.Threading.Channels.Channel.CreateUnbounded<string>();
        oobHub.On<ModelElementDto>("ElementUpdated", el => oobEvents.Writer.TryWrite($"ElementUpdated:{el.Title}"));
        oobHub.On<CommentDto>("CommentCreated", c => oobEvents.Writer.TryWrite($"CommentCreated:{c.Body}"));

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
            await db.Users.Where(u => u.Id == outOfBandUser.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false));

            var accessService = scope.ServiceProvider.GetRequiredService<EaTool.Api.Services.ProjectAccessService>();
            var directAccess = await accessService.GetProjectAccessAsync(outOfBandUser.Id, project.Id);
            Assert.False(directAccess.HasAccess);
        }

        // Open connection cannot join workspace or comment groups, nor set active view
        await Assert.ThrowsAsync<HubException>(() => oobHub.InvokeAsync("JoinProject", projectKey));
        await Assert.ThrowsAsync<HubException>(() => oobHub.InvokeAsync("SetActiveView", projectKey, view.Id.ToString("D")));

        // Subsequent model & comment broadcasts reach owner, never deactivated users
        var ownerAfterElTcs = new TaskCompletionSource<ModelElementDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        ownerHub.On<ModelElementDto>("ElementUpdated", el => ownerAfterElTcs.TrySetResult(el));

        (await ownerClient.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{element.Id}",
            new PatchElementRequest(Title: "Core App v2"))).EnsureSuccessStatusCode();
        (await ownerClient.PostAsJsonAsync($"/api/projects/{project.Id}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, view.Id, "After deactivate"))).EnsureSuccessStatusCode();

        Assert.Equal("Core App v2", (await ownerAfterElTcs.Task.WaitAsync(timeout)).Title);
        await Task.Delay(150);
        Assert.False(targetEventsAfterDeactivate.Reader.TryRead(out _));
        Assert.False(oobEvents.Reader.TryRead(out _));
    }

    [Fact]
    public async Task DeleteTeam_EvictsMembersFromSharedWorkspaceAndCommentGroups_AndDowngradesDualTeamMembers()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var ownerTeam = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("DeleteTeam Owner"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var sharedEditorTeam = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("DeleteTeam Shared Editor"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var sharedViewerTeam = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("DeleteTeam Shared Viewer"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("dt.owner@example.com", "DT Owner", "Password123!", false, ownerTeam.Id, TeamRoles.Editor))).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("dt.sole@example.com", "DT Sole", "Password123!", false, sharedEditorTeam.Id, TeamRoles.Editor))).EnsureSuccessStatusCode();
        var dualUser = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("dt.dual@example.com", "DT Dual", "Password123!", false, sharedEditorTeam.Id, TeamRoles.Editor)))
            .Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;
        (await admin.PutAsJsonAsync($"/api/admin/teams/{sharedViewerTeam.Id}/members/{dualUser.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Viewer))).EnsureSuccessStatusCode();

        var (ownerClient, ownerAuth) = await LoginAsync(factory, "dt.owner@example.com", "Password123!");
        var (_, soleAuth) = await LoginAsync(factory, "dt.sole@example.com", "Password123!");
        var (_, dualAuth) = await LoginAsync(factory, "dt.dual@example.com", "Password123!");

        var project = (await (await ownerClient.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Shared Team Delete Projekt", null, ownerTeam.Id))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await ownerClient.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await ownerClient.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Core"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var view = (await (await ownerClient.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg.Id, "Main View", ViewTypes.ArchiMateApplication))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        var element = (await (await ownerClient.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "Shared App"))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        (await ownerClient.PutAsJsonAsync($"/api/projects/{project.Id}/shares/{sharedEditorTeam.Id}",
            new UpsertProjectTeamShareRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();
        (await ownerClient.PutAsJsonAsync($"/api/projects/{project.Id}/shares/{sharedViewerTeam.Id}",
            new UpsertProjectTeamShareRequest(TeamRoles.Viewer))).EnsureSuccessStatusCode();

        var hubUri = new Uri(factory.Server.BaseAddress, "/hubs/collaboration");
        var serverHandler = factory.Server.CreateHandler();

        HubConnection BuildHub(string token) =>
            new HubConnectionBuilder()
                .WithUrl(hubUri, options =>
                {
                    options.HttpMessageHandlerFactory = _ => serverHandler;
                    options.AccessTokenProvider = () => Task.FromResult<string?>(token);
                    options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets;
                    options.WebSocketFactory = async (context, ct) =>
                    {
                        var wsClient = factory.Server.CreateWebSocketClient();
                        wsClient.ConfigureRequest = req =>
                        {
                            req.Headers.Authorization = $"Bearer {token}";
                        };
                        return await wsClient.ConnectAsync(context.Uri, ct);
                    };
                })
                .Build();

        await using var ownerHub = BuildHub(ownerAuth.Token);
        await using var soleHub = BuildHub(soleAuth.Token);
        await using var dualHub = BuildHub(dualAuth.Token);

        var timeout = TimeSpan.FromSeconds(5);
        var soleAccessRevokedTcs = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dualAccessChangedTcs = new TaskCompletionSource<ProjectAccessChangedEventDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ownerSharesUpdated = System.Threading.Channels.Channel.CreateUnbounded<ProjectSharesUpdatedEventDto>();
        var ownerPresence = System.Threading.Channels.Channel.CreateUnbounded<IReadOnlyList<PresenceUserDto>>();

        var soleBeforeElTcs = new TaskCompletionSource<ModelElementDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var soleBeforeCommentTcs = new TaskCompletionSource<CommentDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dualBeforeElTcs = new TaskCompletionSource<ModelElementDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dualBeforeCommentTcs = new TaskCompletionSource<CommentDto>(TaskCreationOptions.RunContinuationsAsynchronously);

        var trackAfter = false;
        var soleAfterEvents = System.Threading.Channels.Channel.CreateUnbounded<string>();
        var dualAfterComments = System.Threading.Channels.Channel.CreateUnbounded<CommentDto>();
        var dualAfterElements = System.Threading.Channels.Channel.CreateUnbounded<ModelElementDto>();

        soleHub.On<JsonElement>("AccessRevoked", payload =>
        {
            if (payload.TryGetProperty("projectId", out var prop) && Guid.TryParse(prop.GetString(), out var pid))
            {
                soleAccessRevokedTcs.TrySetResult(pid);
            }
        });
        soleHub.On<ModelElementDto>("ElementUpdated", el =>
        {
            if (Volatile.Read(ref trackAfter)) soleAfterEvents.Writer.TryWrite($"ElementUpdated:{el.Title}");
            else soleBeforeElTcs.TrySetResult(el);
        });
        soleHub.On<CommentDto>("CommentCreated", c =>
        {
            if (Volatile.Read(ref trackAfter)) soleAfterEvents.Writer.TryWrite($"CommentCreated:{c.Body}");
            else soleBeforeCommentTcs.TrySetResult(c);
        });

        dualHub.On<ProjectAccessChangedEventDto>("ProjectAccessChanged", evt => dualAccessChangedTcs.TrySetResult(evt));
        dualHub.On<ModelElementDto>("ElementUpdated", el =>
        {
            if (Volatile.Read(ref trackAfter)) dualAfterElements.Writer.TryWrite(el);
            else dualBeforeElTcs.TrySetResult(el);
        });
        dualHub.On<CommentDto>("CommentCreated", c =>
        {
            if (Volatile.Read(ref trackAfter)) dualAfterComments.Writer.TryWrite(c);
            else dualBeforeCommentTcs.TrySetResult(c);
        });

        ownerHub.On<ProjectSharesUpdatedEventDto>("ProjectSharesUpdated", evt => ownerSharesUpdated.Writer.TryWrite(evt));
        ownerHub.On<IReadOnlyList<PresenceUserDto>>("PresenceUpdated", users => ownerPresence.Writer.TryWrite(users));

        await ownerHub.StartAsync();
        await soleHub.StartAsync();
        await dualHub.StartAsync();

        var projectKey = project.Id.ToString("D");
        await ownerHub.InvokeAsync("JoinProject", projectKey);
        await soleHub.InvokeAsync("JoinProject", projectKey);
        await dualHub.InvokeAsync("JoinProject", projectKey);

        // Both shared members initially receive model and comment updates
        (await ownerClient.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{element.Id}",
            new PatchElementRequest(Title: "Shared App v1"))).EnsureSuccessStatusCode();
        (await ownerClient.PostAsJsonAsync($"/api/projects/{project.Id}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, view.Id, "Initial shared comment"))).EnsureSuccessStatusCode();

        Assert.Equal("Shared App v1", (await soleBeforeElTcs.Task.WaitAsync(timeout)).Title);
        Assert.Equal("Initial shared comment", (await soleBeforeCommentTcs.Task.WaitAsync(timeout)).Body);
        Assert.Equal("Shared App v1", (await dualBeforeElTcs.Task.WaitAsync(timeout)).Title);
        Assert.Equal("Initial shared comment", (await dualBeforeCommentTcs.Task.WaitAsync(timeout)).Body);

        while (ownerSharesUpdated.Reader.TryRead(out _)) { }
        while (ownerPresence.Reader.TryRead(out _)) { }
        Volatile.Write(ref trackAfter, true);

        // Delete SharedEditorTeam -> soleMember loses all access; dualMember is downgraded to Viewer
        var deleteResp = await admin.DeleteAsync($"/api/admin/teams/{sharedEditorTeam.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResp.StatusCode);

        Assert.Equal(project.Id, await soleAccessRevokedTcs.Task.WaitAsync(timeout));
        var dualAccessEvt = await dualAccessChangedTcs.Task.WaitAsync(timeout);
        Assert.Equal(project.Id, dualAccessEvt.ProjectId);
        Assert.Equal(TeamRoles.Viewer, dualAccessEvt.Role);

        var sharesEvt = await ownerSharesUpdated.Reader.ReadAsync().AsTask().WaitAsync(timeout);
        Assert.DoesNotContain(sharesEvt.Shares, s => s.TeamId == sharedEditorTeam.Id);
        Assert.Contains(sharesEvt.Shares, s => s.TeamId == sharedViewerTeam.Id);

        var presenceAfterDelete = await ownerPresence.Reader.ReadAsync().AsTask().WaitAsync(timeout);
        Assert.DoesNotContain(presenceAfterDelete, u => u.Email == "dt.sole@example.com");
        Assert.Contains(presenceAfterDelete, u => u.Email == "dt.dual@example.com");

        // soleHub cannot re-join the workspace
        var rejoinEx = await Assert.ThrowsAsync<HubException>(() => soleHub.InvokeAsync("JoinProject", projectKey));
        Assert.Contains("Project not found", rejoinEx.Message, StringComparison.OrdinalIgnoreCase);

        // Post new comment & model update:
        // - soleHub receives neither
        // - dualHub receives ElementUpdated (still Viewer) but NO CommentCreated (removed from comments group)
        (await ownerClient.PostAsJsonAsync($"/api/projects/{project.Id}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, view.Id, "Post team delete comment"))).EnsureSuccessStatusCode();
        (await ownerClient.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{element.Id}",
            new PatchElementRequest(Title: "Shared App v2"))).EnsureSuccessStatusCode();

        var dualEl = await dualAfterElements.Reader.ReadAsync().AsTask().WaitAsync(timeout);
        Assert.Equal("Shared App v2", dualEl.Title);
        await Task.Delay(150);
        Assert.False(dualAfterComments.Reader.TryRead(out _));
        Assert.False(soleAfterEvents.Reader.TryRead(out _));
    }

    [Fact]
    public async Task DeactivatedUser_ImmediatelyLosesJwtAccess_AndLastSuperAdminCannotBeDeactivated()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, adminAuth) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        // Last SuperAdmin cannot deactivate or demote itself
        var selfDisableResp = await admin.PatchAsJsonAsync($"/api/admin/users/{adminAuth.User.Id}",
            new UpdateUserRequest(IsActive: false));
        Assert.Equal(HttpStatusCode.Conflict, selfDisableResp.StatusCode);

        var selfDemoteResp = await admin.PatchAsJsonAsync($"/api/admin/users/{adminAuth.User.Id}",
            new UpdateUserRequest(IsSuperAdmin: false));
        Assert.Equal(HttpStatusCode.Conflict, selfDemoteResp.StatusCode);

        // Create and login a regular user
        var user = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("temp@example.com", "Temp User", "Password123!", false, DbSeeder.DefaultDemoTeamId, TeamRoles.Viewer))).Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;

        var (userClient, _) = await LoginAsync(factory, "temp@example.com", "Password123!");
        Assert.Equal(HttpStatusCode.OK, (await userClient.GetAsync("/api/auth/me")).StatusCode);

        // Deactivate user -> existing JWT immediately returns 401
        Assert.Equal(HttpStatusCode.OK, (await admin.PatchAsJsonAsync($"/api/admin/users/{user.Id}",
            new UpdateUserRequest(IsActive: false))).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await userClient.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await userClient.GetAsync("/api/projects")).StatusCode);

        var reloginResp = await factory.CreateClient().PostAsJsonAsync("/api/auth/login",
            new LoginRequest("temp@example.com", "Password123!"));
        Assert.Equal(HttpStatusCode.Unauthorized, reloginResp.StatusCode);
    }

    [Fact]
    public async Task EmailOutboxProcessor_AppliesExponentialBackoff_AndMovesToDeadLetterAfterMaxAttempts()
    {
        using var factory = new TestWebApplicationFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();

        var fakeClock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero));
        var failingTransport = new AlwaysFailingEmailTransport();
        var opts = Options.Create(new EmailOptions
        {
            Outbox = new EmailOutboxOptions
            {
                BatchSize = 5,
                LeaseSeconds = 60,
                MaxAttempts = 3,
                BaseDelaySeconds = 10,
                MaxDelaySeconds = 300
            }
        });

        var msgId = Guid.NewGuid();
        db.EmailOutboxMessages.Add(new EmailOutboxMessage
        {
            Id = msgId,
            ToEmail = "backoff@example.com",
            ToName = "Backoff Test",
            Subject = "Retry test",
            HtmlBody = "<p>Test</p>",
            TextBody = "Test",
            Status = EmailOutboxStatuses.Pending,
            AttemptCount = 0,
            MaxAttempts = 3,
            NextAttemptAt = fakeClock.GetUtcNow().UtcDateTime,
            CreatedAt = fakeClock.GetUtcNow().UtcDateTime
        });
        await db.SaveChangesAsync();

        var processor = new EmailOutboxProcessor(db, failingTransport, opts, fakeClock, NullLogger<EmailOutboxProcessor>.Instance);

        // Attempt 1 fails -> backoff >= 10s
        Assert.Equal(1, await processor.ProcessBatchAsync());
        var after1 = await db.EmailOutboxMessages.AsNoTracking().SingleAsync(m => m.Id == msgId);
        Assert.Equal(EmailOutboxStatuses.Pending, after1.Status);
        Assert.Equal(1, after1.AttemptCount);
        Assert.True(after1.NextAttemptAt >= fakeClock.GetUtcNow().UtcDateTime.AddSeconds(10));
        Assert.Contains("Simulated SMTP failure", after1.LastError);

        // Before NextAttemptAt elapses, nothing is claimed
        fakeClock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(0, await processor.ProcessBatchAsync());

        // Attempt 2 fails -> backoff >= 20s (2^1 * 10s)
        fakeClock.SetUtcNow(new DateTimeOffset(after1.NextAttemptAt.AddSeconds(1), TimeSpan.Zero));
        Assert.Equal(1, await processor.ProcessBatchAsync());
        var after2 = await db.EmailOutboxMessages.AsNoTracking().SingleAsync(m => m.Id == msgId);
        Assert.Equal(EmailOutboxStatuses.Pending, after2.Status);
        Assert.Equal(2, after2.AttemptCount);
        Assert.True(after2.NextAttemptAt >= fakeClock.GetUtcNow().UtcDateTime.AddSeconds(20));

        // Attempt 3 fails -> reaches MaxAttempts (3) => DeadLetter
        fakeClock.SetUtcNow(new DateTimeOffset(after2.NextAttemptAt.AddSeconds(1), TimeSpan.Zero));
        Assert.Equal(1, await processor.ProcessBatchAsync());
        var after3 = await db.EmailOutboxMessages.AsNoTracking().SingleAsync(m => m.Id == msgId);
        Assert.Equal(EmailOutboxStatuses.DeadLetter, after3.Status);
        Assert.Equal(3, after3.AttemptCount);
        Assert.Null(after3.LockedUntil);
    }

    [Fact]
    public async Task EmailOutboxProcessor_MovesToDeadLetterImmediatelyOnSmtpAuthenticationFailure()
    {
        using var factory = new TestWebApplicationFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();

        var fakeClock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 25, 11, 0, 0, TimeSpan.Zero));
        var authFailTransport = new AuthFailingEmailTransport();
        var opts = Options.Create(new EmailOptions
        {
            Outbox = new EmailOutboxOptions { BatchSize = 5, LeaseSeconds = 60, MaxAttempts = 6, BaseDelaySeconds = 15 }
        });

        var msgId = Guid.NewGuid();
        db.EmailOutboxMessages.Add(new EmailOutboxMessage
        {
            Id = msgId,
            ToEmail = "authfail@example.com",
            ToName = "Auth Fail",
            Subject = "Auth test",
            HtmlBody = "<p>Test</p>",
            TextBody = "Test",
            Status = EmailOutboxStatuses.Pending,
            AttemptCount = 0,
            MaxAttempts = 6,
            NextAttemptAt = fakeClock.GetUtcNow().UtcDateTime,
            CreatedAt = fakeClock.GetUtcNow().UtcDateTime
        });
        await db.SaveChangesAsync();

        var processor = new EmailOutboxProcessor(db, authFailTransport, opts, fakeClock, NullLogger<EmailOutboxProcessor>.Instance);

        Assert.Equal(1, await processor.ProcessBatchAsync());
        var after1 = await db.EmailOutboxMessages.AsNoTracking().SingleAsync(m => m.Id == msgId);
        Assert.Equal(EmailOutboxStatuses.DeadLetter, after1.Status);
        Assert.Equal(1, after1.AttemptCount);
        Assert.Null(after1.LockedUntil);
        Assert.Contains("535", after1.LastError);

        // Must not be retried again
        fakeClock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(0, await processor.ProcessBatchAsync());
    }

    [Fact]
    public async Task ScalewayApiEmailTransport_SendsExpectedRequest_AndClassifiesPermanentVsTransientErrors()
    {
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;
        var nextResponse = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"emails":[{"id":"scw-email-123"}]}""", Encoding.UTF8, "application/json")
        };

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            capturedRequest = req;
            capturedBody = req.Content is null ? null : await req.Content.ReadAsStringAsync(ct);
            return nextResponse;
        });

        var factory = new StubHttpClientFactory(new HttpClient(handler));
        var opts = Options.Create(new EmailOptions
        {
            Transport = "Scaleway",
            FromEmail = "noreply@example.com",
            FromName = "Urbanist",
            Scaleway = new ScalewayEmailOptions
            {
                Region = "fr-par",
                ProjectId = "11111111-2222-3333-4444-555555555555",
                SecretKey = "scw-secret-test-key"
            }
        });

        var transport = new ScalewayApiEmailTransport(factory, opts, NullLogger<ScalewayApiEmailTransport>.Instance);
        var email = new OutboundEmail(
            Guid.NewGuid(),
            "invitee@example.com",
            "Clara",
            "Einladung",
            "<p>Hallo</p>",
            "Hallo");

        // 1. Success path
        await transport.SendAsync(email);
        Assert.NotNull(capturedRequest);
        Assert.Equal(HttpMethod.Post, capturedRequest!.Method);
        Assert.Equal("https://api.scaleway.com/transactional-email/v1alpha1/regions/fr-par/emails", capturedRequest.RequestUri!.ToString());
        Assert.Equal("scw-secret-test-key", capturedRequest.Headers.GetValues("X-Auth-Token").Single());
        Assert.NotNull(capturedBody);
        using (var doc = JsonDocument.Parse(capturedBody!))
        {
            Assert.Equal("11111111-2222-3333-4444-555555555555", doc.RootElement.GetProperty("project_id").GetString());
            Assert.Equal("noreply@example.com", doc.RootElement.GetProperty("from").GetProperty("email").GetString());
            Assert.Equal("invitee@example.com", doc.RootElement.GetProperty("to")[0].GetProperty("email").GetString());
            Assert.Equal("Einladung", doc.RootElement.GetProperty("subject").GetString());
        }

        // 2. 403 Forbidden -> permanent error (no retry)
        nextResponse = new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StringContent("""{"message":"denied"}""", Encoding.UTF8, "application/json")
        };
        await Assert.ThrowsAsync<EmailDeliveryPermanentException>(() => transport.SendAsync(email));

        // 3. 429 Too Many Requests -> transient error (triggers exponential backoff)
        nextResponse = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("""{"message":"rate limited"}""", Encoding.UTF8, "application/json")
        };
        await Assert.ThrowsAsync<HttpRequestException>(() => transport.SendAsync(email));
    }

    [Fact]
    public async Task PasswordReset_SelfServiceAndAdminTriggered_SendsOutboxMail_ResetsPassword_AndPreventsReuse()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var user = (await (await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("reset.me@example.com", "Rita Reset", "InitialPass1!", false, DbSeeder.DefaultDemoTeamId, TeamRoles.Viewer))).Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;

        var anon = factory.CreateClient();

        // Non-existent email still returns 200 OK (no account enumeration)
        var unknownResp = await anon.PostAsJsonAsync("/api/auth/forgot-password",
            new ForgotPasswordRequest("nobody@example.com"));
        Assert.Equal(HttpStatusCode.OK, unknownResp.StatusCode);

        // 1. Self-service forgot-password queues reset link via Outbox + FileEmailTransport
        var forgotResp = await anon.PostAsJsonAsync("/api/auth/forgot-password",
            new ForgotPasswordRequest("reset.me@example.com"));
        Assert.Equal(HttpStatusCode.OK, forgotResp.StatusCode);

        var resetMail = await WaitForMailFileAsync(factory.MailDropDirectory, "reset.me@example.com", "reset-password#token=");
        var resetToken = ExtractFragmentToken(resetMail.Record.TextBody, "reset-password");

        // GET ?token=... is disabled; Inspect succeeds via POST body
        Assert.Equal(HttpStatusCode.MethodNotAllowed,
            (await anon.GetAsync($"/api/auth/reset-password/inspect?token={Uri.EscapeDataString(resetToken)}")).StatusCode);

        var inspectResp = await anon.PostAsJsonAsync("/api/auth/reset-password/inspect", new InspectTokenRequest(resetToken));
        Assert.Equal(HttpStatusCode.OK, inspectResp.StatusCode);
        var preview = (await inspectResp.Content.ReadFromJsonAsync<ResetPasswordPreviewDto>(JsonOptions))!;
        Assert.Equal("reset.me@example.com", preview.Email);
        Assert.Equal("Rita Reset", preview.DisplayName);

        // Reset password
        var doReset = await anon.PostAsJsonAsync("/api/auth/reset-password",
            new ResetPasswordRequest(resetToken, "BrandNewPass2!"));
        Assert.Equal(HttpStatusCode.OK, doReset.StatusCode);

        // Old password fails, new password succeeds, token reuse fails with 410 Gone
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anon.PostAsJsonAsync("/api/auth/login", new LoginRequest("reset.me@example.com", "InitialPass1!"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await anon.PostAsJsonAsync("/api/auth/login", new LoginRequest("reset.me@example.com", "BrandNewPass2!"))).StatusCode);
        Assert.Equal(HttpStatusCode.Gone,
            (await anon.PostAsJsonAsync("/api/auth/reset-password/inspect", new InspectTokenRequest(resetToken))).StatusCode);

        // 2. Admin-triggered password reset email works identically
        var adminResetResp = await admin.PostAsync($"/api/admin/users/{user.Id}/send-password-reset", content: null);
        Assert.Equal(HttpStatusCode.OK, adminResetResp.StatusCode);

        var adminResetMail = await WaitForMailFileAsync(
            factory.MailDropDirectory,
            "reset.me@example.com",
            "reset-password#token=",
            excludeFilePath: resetMail.FilePath);
        var adminResetToken = ExtractFragmentToken(adminResetMail.Record.TextBody, "reset-password");

        Assert.Equal(HttpStatusCode.OK,
            (await anon.PostAsJsonAsync("/api/auth/reset-password", new ResetPasswordRequest(adminResetToken, "AdminResetPass3!"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await anon.PostAsJsonAsync("/api/auth/login", new LoginRequest("reset.me@example.com", "AdminResetPass3!"))).StatusCode);
    }

    private static async Task<(string FilePath, WrittenEmailFileRecord Record)> WaitForMailFileAsync(
        string directory,
        string expectedRecipient,
        string expectedSubstring,
        string? excludeFilePath = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            foreach (var jsonPath in Directory.GetFiles(directory, "*.json"))
            {
                if (excludeFilePath is not null && string.Equals(jsonPath, excludeFilePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    var text = await File.ReadAllTextAsync(jsonPath);
                    var record = JsonSerializer.Deserialize<WrittenEmailFileRecord>(text, JsonOptions);
                    if (record is not null &&
                        string.Equals(record.ToEmail, expectedRecipient, StringComparison.OrdinalIgnoreCase) &&
                        record.TextBody.Contains(expectedSubstring, StringComparison.OrdinalIgnoreCase))
                    {
                        return (jsonPath, record);
                    }
                }
                catch (IOException)
                {
                    // File might still be flushing
                }
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"Timed out waiting for email to '{expectedRecipient}' containing '{expectedSubstring}' in '{directory}'.");
    }

    private static string ExtractTokenFromText(string textBody) =>
        ExtractFragmentToken(textBody, "accept-invite");

    private static string ExtractFragmentToken(string textBody, string routeSegment)
    {
        var match = Regex.Match(textBody, Regex.Escape(routeSegment) + @"#token=([^\s""<>]+)");
        Assert.True(match.Success, $"URL with '{routeSegment}#token=...' not found in email body:\n{textBody}");
        return Uri.UnescapeDataString(match.Groups[1].Value);
    }

    private sealed class AlwaysFailingEmailTransport : IEmailTransport
    {
        public Task SendAsync(OutboundEmail email, CancellationToken ct = default) =>
            throw new IOException("Simulated SMTP failure");
    }

    private sealed class AuthFailingEmailTransport : IEmailTransport
    {
        public Task SendAsync(OutboundEmail email, CancellationToken ct = default) =>
            throw new MailKit.Security.AuthenticationException("535: 5.7.8 Error: authentication failed");
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;
        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) => _handler = handler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            _handler(request, cancellationToken);
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpClient _client;
        public StubHttpClientFactory(HttpClient client) => _client = client;
        public HttpClient CreateClient(string name) => _client;
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public MutableTimeProvider(DateTimeOffset initialUtcNow) => _utcNow = initialUtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);

        public void SetUtcNow(DateTimeOffset value) => _utcNow = value;
    }
}
