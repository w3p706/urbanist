using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class AdminTenantSeparationTests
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

    private static async Task<AdminUserDto> CreateUserAsync(
        HttpClient admin,
        string email,
        string displayName,
        string password = "Password123!",
        bool isSuperAdmin = false,
        Guid? initialTeamId = null,
        string? initialTeamRole = null)
    {
        var resp = await admin.PostAsJsonAsync(
            "/api/admin/users",
            new CreateUserRequest(email, displayName, password, isSuperAdmin, initialTeamId, initialTeamRole));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;
    }

    private static async Task<Guid> CreateTenantAsync(HttpClient admin, string name, Guid administratorUserId)
    {
        var resp = await admin.PostAsJsonAsync("/api/tenants", new { name, administratorUserId });
        resp.EnsureSuccessStatusCode();
        var payload = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
        return payload.GetProperty("id").GetGuid();
    }

    private static async Task<AdminTeamDto> CreateTeamAsync(HttpClient client, Guid tenantId, string name, string description = "")
    {
        var resp = await client.PostAsJsonAsync($"/api/tenants/{tenantId}/teams", new CreateTeamRequest(name, description));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
    }

    [Fact]
    public async Task SummaryAndExport_EnforcesTenantIsolationAndTenantAdminAccess()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var adminA = await CreateUserAsync(admin, "ta.a@example.com", "TenantAdmin A");
        var memberA = await CreateUserAsync(admin, "member.a@example.com", "Member A");
        var adminB = await CreateUserAsync(admin, "ta.b@example.com", "TenantAdmin B");

        var tenantA = await CreateTenantAsync(admin, "Mandant Alpha", adminA.Id);
        var tenantB = await CreateTenantAsync(admin, "Mandant Beta", adminB.Id);

        var teamA = await CreateTeamAsync(admin, tenantA, "Team Alpha", "Kern-Team");
        (await admin.PutAsJsonAsync($"/api/tenants/{tenantA}/teams/{teamA.Id}/members/{memberA.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();

        var (clientAdminA, _) = await LoginAsync(factory, adminA.Email, "Password123!");
        var (clientMemberA, _) = await LoginAsync(factory, memberA.Email, "Password123!");
        var (clientAdminB, _) = await LoginAsync(factory, adminB.Email, "Password123!");

        var projResp = await clientMemberA.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Workspace Alpha", "Beschreibung", teamA.Id));
        projResp.EnsureSuccessStatusCode();

        // TenantAdmin A can read summary and export JSON on both primary route and alias
        var summaryResp = await clientAdminA.GetAsync($"/api/tenants/{tenantA}/summary");
        Assert.Equal(HttpStatusCode.OK, summaryResp.StatusCode);
        var summary = (await summaryResp.Content.ReadFromJsonAsync<AdminTenantSummaryDto>(JsonOptions))!;
        Assert.Equal(tenantA, summary.Id);
        Assert.Equal("Mandant Alpha", summary.Name);
        Assert.True(summary.IsActive);
        Assert.Equal(1, summary.TeamCount);
        Assert.Equal(2, summary.MemberCount);
        Assert.Equal(1, summary.WorkspaceCount);
        Assert.Equal(1, summary.AdminCount);

        var exportPrimary = await clientAdminA.GetAsync($"/api/tenants/{tenantA}/export");
        Assert.Equal(HttpStatusCode.OK, exportPrimary.StatusCode);
        var exportJson = await exportPrimary.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
        Assert.Equal("urbanist-tenant-v1", exportJson.GetProperty("format").GetString());

        var exportAlias = await clientAdminA.GetAsync($"/api/admin/tenants/{tenantA}/export");
        Assert.Equal(HttpStatusCode.OK, exportAlias.StatusCode);

        // Regular member gets 403 Forbidden (R-02)
        Assert.Equal(HttpStatusCode.Forbidden, (await clientMemberA.GetAsync($"/api/tenants/{tenantA}/summary")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await clientMemberA.GetAsync($"/api/tenants/{tenantA}/export")).StatusCode);

        // TenantAdmin of B gets 404 Not Found on Tenant A (anti-probing R-01)
        Assert.Equal(HttpStatusCode.NotFound, (await clientAdminB.GetAsync($"/api/tenants/{tenantA}/summary")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientAdminB.GetAsync($"/api/tenants/{tenantA}/export")).StatusCode);

        // Deactivate Tenant B: SuperAdmin still accesses summary & export, TenantAdmin B gets 404
        (await admin.PatchAsJsonAsync($"/api/admin/tenants/{tenantB}", new { isActive = false })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await clientAdminB.GetAsync($"/api/tenants/{tenantB}/summary")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientAdminB.GetAsync($"/api/tenants/{tenantB}/export")).StatusCode);

        var superSummary = await admin.GetFromJsonAsync<AdminTenantSummaryDto>($"/api/tenants/{tenantB}/summary", JsonOptions);
        Assert.NotNull(superSummary);
        Assert.False(superSummary!.IsActive);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/tenants/{tenantB}/export")).StatusCode);
    }

    [Fact]
    public async Task ListAllTenants_ReturnsCountsAcrossAllTenants_AndRestrictsToSuperAdmin()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");
        var taUser = await CreateUserAsync(admin, "ta.list@example.com", "List Admin");
        var tenantId = await CreateTenantAsync(admin, "Statistik Mandant", taUser.Id);
        var team = await CreateTeamAsync(admin, tenantId, "Architektur");

        var (taClient, _) = await LoginAsync(factory, taUser.Email, "Password123!");
        (await admin.PutAsJsonAsync($"/api/tenants/{tenantId}/teams/{team.Id}/members/{taUser.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();
        (await taClient.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Statistik WS", "", team.Id)))
            .EnsureSuccessStatusCode();

        // TenantAdmin cannot list all platform tenants
        Assert.Equal(HttpStatusCode.Forbidden, (await taClient.GetAsync("/api/admin/tenants")).StatusCode);

        var all = (await admin.GetFromJsonAsync<List<AdminTenantSummaryDto>>("/api/admin/tenants", JsonOptions))!;
        var created = Assert.Single(all, t => t.Id == tenantId);
        Assert.Equal("Statistik Mandant", created.Name);
        Assert.True(created.IsActive);
        Assert.Equal(1, created.TeamCount);
        Assert.Equal(1, created.MemberCount);
        Assert.Equal(1, created.WorkspaceCount);
        Assert.Equal(1, created.AdminCount);
    }

    [Fact]
    public async Task TenantAdmin_CanManageTeamsAndMembers_WithoutSuperAdminAccess()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var tenantAdmin = await CreateUserAsync(admin, "ta.ops@example.com", "TA Ops");
        var secondAdmin = await CreateUserAsync(admin, "ta.second@example.com", "TA Second");
        var tenantMember = await CreateUserAsync(admin, "member.ops@example.com", "Member Ops");
        var outsider = await CreateUserAsync(admin, "outsider.ops@example.com", "Outsider Ops");

        var tenantId = await CreateTenantAsync(admin, "Ops Mandant", tenantAdmin.Id);
        (await admin.PutAsJsonAsync($"/api/tenants/{tenantId}/administrators/{secondAdmin.Id}",
            new { isTenantAdmin = true })).EnsureSuccessStatusCode();

        var teamA = await CreateTeamAsync(admin, tenantId, "Team A", "Alt");
        (await admin.PutAsJsonAsync($"/api/tenants/{tenantId}/teams/{teamA.Id}/members/{tenantMember.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Viewer))).EnsureSuccessStatusCode();

        var (taClient, _) = await LoginAsync(factory, tenantAdmin.Email, "Password123!");

        // TenantAdmin creates & updates a team (name & description)
        var teamB = await CreateTeamAsync(taClient, tenantId, "Team B", "Initial");
        var patchTeam = await taClient.PatchAsJsonAsync($"/api/tenants/{tenantId}/teams/{teamB.Id}",
            new UpdateTeamRequest("Team B Neu", "Aktualisiert"));
        Assert.Equal(HttpStatusCode.OK, patchTeam.StatusCode);
        var updatedTeam = (await patchTeam.Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        Assert.Equal("Team B Neu", updatedTeam.Name);
        Assert.Equal("Aktualisiert", updatedTeam.Description);

        // TenantAdmin assigns existing tenant member to Team B and updates role
        var assignResp = await taClient.PutAsJsonAsync($"/api/tenants/{tenantId}/teams/{teamB.Id}/members/{tenantMember.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Editor));
        Assert.Equal(HttpStatusCode.OK, assignResp.StatusCode);

        // TenantAdmin cannot assign an outsider who has no TenantMembership (404)
        var outsiderAssign = await taClient.PutAsJsonAsync($"/api/tenants/{tenantId}/teams/{teamB.Id}/members/{outsider.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Viewer));
        Assert.Equal(HttpStatusCode.NotFound, outsiderAssign.StatusCode);

        // TenantAdmin cannot remove another TenantAdmin (403, R-04)
        var removeAdmin = await taClient.DeleteAsync($"/api/tenants/{tenantId}/members/{secondAdmin.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, removeAdmin.StatusCode);

        // TenantAdmin cannot rename/deactivate/delete tenant or access system endpoints (403, R-03/R-05)
        Assert.Equal(HttpStatusCode.Forbidden,
            (await taClient.PatchAsJsonAsync($"/api/admin/tenants/{tenantId}", new { name = "Hack" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await taClient.DeleteAsync($"/api/admin/tenants/{tenantId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await taClient.GetAsync("/api/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await taClient.GetAsync("/api/admin/mcp-tokens")).StatusCode);

        // TenantAdmin CAN remove a regular member
        var removeMember = await taClient.DeleteAsync($"/api/tenants/{tenantId}/members/{tenantMember.Id}");
        Assert.Equal(HttpStatusCode.NoContent, removeMember.StatusCode);

        // SuperAdmin can revoke IsTenantAdmin from secondAdmin
        var revokeAdmin = await admin.PutAsJsonAsync($"/api/tenants/{tenantId}/administrators/{secondAdmin.Id}",
            new { isTenantAdmin = false });
        Assert.Equal(HttpStatusCode.NoContent, revokeAdmin.StatusCode);

        var membersAfter = (await admin.GetFromJsonAsync<List<JsonElement>>($"/api/tenants/{tenantId}/members", JsonOptions))!;
        var secondEntry = Assert.Single(membersAfter, m => m.GetProperty("id").GetGuid() == secondAdmin.Id);
        Assert.False(secondEntry.GetProperty("isTenantAdmin").GetBoolean());
    }

    [Fact]
    public async Task PlatformUsersAndMcpTokens_IncludeTenantContextAcrossAllTenants()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var multiUser = await CreateUserAsync(admin, "multi.tenant@example.com", "Multi Tenant");
        var tenant1 = await CreateTenantAsync(admin, "Mandant Eins", multiUser.Id);
        var tenant2 = await CreateTenantAsync(admin, "Mandant Zwei", admin.DefaultRequestHeaders.Authorization is not null
            ? (await admin.GetFromJsonAsync<List<AdminUserDto>>("/api/admin/users", JsonOptions))!.First(u => u.Email == "admin@example.com").Id
            : Guid.Empty);

        var team1 = await CreateTeamAsync(admin, tenant1, "Team Eins");
        var team2 = await CreateTeamAsync(admin, tenant2, "Team Zwei");

        (await admin.PutAsJsonAsync($"/api/tenants/{tenant1}/teams/{team1.Id}/members/{multiUser.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/tenants/{tenant2}/teams/{team2.Id}/members/{multiUser.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Viewer))).EnsureSuccessStatusCode();

        // Create MCP tokens in both tenants as multiUser
        var (userClient, _) = await LoginAsync(factory, multiUser.Email, "Password123!");
        using var req1 = new HttpRequestMessage(HttpMethod.Post, "/api/mcp/tokens")
        {
            Content = JsonContent.Create(new CreatePersonalAccessTokenRequest("Token Eins", new[] { McpScopes.Read }))
        };
        req1.Headers.Add("X-Tenant-Id", tenant1.ToString());
        (await userClient.SendAsync(req1)).EnsureSuccessStatusCode();

        using var req2 = new HttpRequestMessage(HttpMethod.Post, "/api/mcp/tokens")
        {
            Content = JsonContent.Create(new CreatePersonalAccessTokenRequest("Token Zwei", new[] { McpScopes.Read }))
        };
        req2.Headers.Add("X-Tenant-Id", tenant2.ToString());
        (await userClient.SendAsync(req2)).EnsureSuccessStatusCode();

        // System users list includes both tenants & teams with tenant names
        var users = (await admin.GetFromJsonAsync<List<AdminUserDto>>("/api/admin/users", JsonOptions))!;
        var target = Assert.Single(users, u => u.Id == multiUser.Id);
        Assert.NotNull(target.Tenants);
        Assert.Equal(2, target.Tenants!.Count);
        Assert.Contains(target.Tenants, t => t.TenantId == tenant1 && t.TenantName == "Mandant Eins" && t.IsTenantAdmin);
        Assert.Contains(target.Tenants, t => t.TenantId == tenant2 && t.TenantName == "Mandant Zwei" && !t.IsTenantAdmin);
        Assert.NotNull(target.TeamMemberships);
        Assert.Contains(target.TeamMemberships!, tm => tm.TeamId == team1.Id && tm.TenantId == tenant1 && tm.TenantName == "Mandant Eins");
        Assert.Contains(target.TeamMemberships!, tm => tm.TeamId == team2.Id && tm.TenantId == tenant2 && tm.TenantName == "Mandant Zwei");

        // System MCP tokens list includes TenantId and TenantName
        var tokens = (await admin.GetFromJsonAsync<List<AdminPersonalAccessTokenDto>>("/api/admin/mcp-tokens", JsonOptions))!;
        Assert.Contains(tokens, t => t.Name == "Token Eins" && t.TenantId == tenant1 && t.TenantName == "Mandant Eins");
        Assert.Contains(tokens, t => t.Name == "Token Zwei" && t.TenantId == tenant2 && t.TenantName == "Mandant Zwei");
    }
}
