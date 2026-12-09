using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class McpServerTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public MutableTimeProvider(DateTimeOffset initialUtcNow)
        {
            _utcNow = initialUtcNow;
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private static async Task<(HttpClient Client, AuthResponse Auth)> LoginAsync(
        TestWebApplicationFactory factory,
        string email,
        string password)
    {
        using var bootstrap = factory.CreateClient();
        var resp = await bootstrap.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        resp.EnsureSuccessStatusCode();
        var auth = (await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions))!;
        var client = factory.CreateDefaultClient(new AutoRefreshBearerHandler(factory, auth));
        return (client, auth);
    }

    private sealed class AutoRefreshBearerHandler(TestWebApplicationFactory factory, AuthResponse initialAuth) : DelegatingHandler
    {
        private string _token = initialAuth.Token;
        private string? _refreshToken = initialAuth.RefreshToken;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            var response = await base.SendAsync(request, cancellationToken);
            if (response.StatusCode != HttpStatusCode.Unauthorized || string.IsNullOrWhiteSpace(_refreshToken))
            {
                return response;
            }

            using var refreshClient = factory.CreateClient();
            var refreshResp = await refreshClient.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(_refreshToken), cancellationToken);
            if (!refreshResp.IsSuccessStatusCode)
            {
                return response;
            }

            var refreshed = (await refreshResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions, cancellationToken))!;
            _token = refreshed.Token;
            _refreshToken = refreshed.RefreshToken;

            response.Dispose();
            using var retry = new HttpRequestMessage(request.Method, request.RequestUri);
            if (request.Content is not null)
            {
                var bytes = await request.Content.ReadAsByteArrayAsync(cancellationToken);
                retry.Content = new ByteArrayContent(bytes);
                foreach (var header in request.Content.Headers)
                {
                    retry.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }
            foreach (var header in request.Headers)
            {
                if (!string.Equals(header.Key, "Authorization", StringComparison.OrdinalIgnoreCase))
                {
                    retry.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }
            retry.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            return await base.SendAsync(retry, cancellationToken);
        }
    }

    private static HttpClient CreatePatClient(TestWebApplicationFactory factory, string rawPat)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", rawPat);
        return client;
    }

    private static async Task<(HttpResponseMessage Response, JsonDocument? Body)> PostMcpAsync(
        HttpClient client,
        object payload,
        string endpoint = "/api/mcp",
        string? sessionId = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            req.Headers.Add("Mcp-Session-Id", sessionId);
        }

        var resp = await client.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        JsonDocument? doc = null;
        if (!string.IsNullOrWhiteSpace(text))
        {
            try
            {
                doc = JsonDocument.Parse(text);
            }
            catch (JsonException)
            {
                doc = null;
            }
        }

        return (resp, doc);
    }

    private static async Task<(bool IsError, JsonDocument Payload)> CallMcpToolAsync(
        HttpClient client,
        string toolName,
        object? arguments,
        string endpoint = "/api/mcp",
        string? sessionId = null)
    {
        var (resp, doc) = await PostMcpAsync(client, new
        {
            jsonrpc = "2.0",
            id = Guid.NewGuid().ToString("N"),
            method = "tools/call",
            @params = new
            {
                name = toolName,
                arguments = arguments ?? new { }
            }
        }, endpoint, sessionId);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.NotNull(doc);
        using (doc)
        {
            var result = doc!.RootElement.GetProperty("result");
            var isError = result.GetProperty("isError").GetBoolean();
            var text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
            return (isError, JsonDocument.Parse(text));
        }
    }

    private sealed record McpFixture(
        Guid TeamAId,
        Guid TeamBId,
        Guid ProjectAId,
        Guid ProjectBId,
        Guid ModelRootId,
        Guid PackageId,
        Guid ViewId,
        Guid ElementAId,
        Guid ElementBId,
        HttpClient AdminClient,
        HttpClient EditorClient,
        AuthResponse EditorAuth,
        HttpClient CommenterClient,
        AuthResponse CommenterAuth,
        HttpClient ViewerClient,
        AuthResponse ViewerAuth,
        HttpClient OutsiderClient);

    private static async Task<McpFixture> SetupFixtureAsync(TestWebApplicationFactory factory)
    {
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var teamA = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("MCP Team A", "Hauptteam"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamB = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("MCP Team B", "Zweitteam"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("mcp.editor@example.com", "Eva Editor", "Password123!", false, teamA.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("mcp.commenter@example.com", "Carl Commenter", "Password123!", false, teamA.Id, TeamRoles.Commenter));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("mcp.viewer@example.com", "Vera Viewer", "Password123!", false, teamA.Id, TeamRoles.Viewer));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("mcp.outsider@example.com", "Otto Outsider", "Password123!", false, teamB.Id, TeamRoles.Editor));

        var (editor, editorAuth) = await LoginAsync(factory, "mcp.editor@example.com", "Password123!");
        var (commenter, commenterAuth) = await LoginAsync(factory, "mcp.commenter@example.com", "Password123!");
        var (viewer, viewerAuth) = await LoginAsync(factory, "mcp.viewer@example.com", "Password123!");
        var (outsider, _) = await LoginAsync(factory, "mcp.outsider@example.com", "Password123!");

        var projectA = (await (await editor.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("MCP Projekt A", "Hauptprojekt", teamA.Id))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var projectB = (await (await editor.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("MCP Projekt B", "Zweitprojekt", teamA.Id))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var root = (await (await editor.PostAsJsonAsync($"/api/projects/{projectA.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate Core", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await editor.PostAsJsonAsync($"/api/projects/{projectA.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Applications"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var view = (await (await editor.PostAsJsonAsync($"/api/projects/{projectA.Id}/views",
            new CreateViewRequest(pkg.Id, "Application Landscape", ViewTypes.ArchiMateApplication))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        var elA = (await (await editor.PostAsJsonAsync($"/api/projects/{projectA.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "Order Portal"))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        var elB = (await (await editor.PostAsJsonAsync($"/api/projects/{projectA.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateDataObject, "Order Record"))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        // Add a seed comment so Viewer comment-isolation can be verified
        var commentResp = await editor.PostAsJsonAsync($"/api/projects/{projectA.Id}/comments",
            new CreateCommentRequest(CommentTargetTypes.Element, elA.Id, "Interner Architektur-Kommentar"));
        Assert.Equal(HttpStatusCode.Created, commentResp.StatusCode);

        return new McpFixture(
            teamA.Id,
            teamB.Id,
            projectA.Id,
            projectB.Id,
            root.Id,
            pkg.Id,
            view.Id,
            elA.Id,
            elB.Id,
            admin,
            editor,
            editorAuth,
            commenter,
            commenterAuth,
            viewer,
            viewerAuth,
            outsider);
    }

    [Fact]
    public async Task TeamInvitations_RequireLiveTenantManagement_UnpinnedWriteToken_AndLocalTeam()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupFixtureAsync(factory);
        async Task<HttpClient> Connect(string scope, Guid? workspace = null)
        {
            var response = await fx.EditorClient.PostAsJsonAsync("/api/mcp/tokens",
                new CreatePersonalAccessTokenRequest("Einladungen", [scope], workspace));
            response.EnsureSuccessStatusCode();
            var token = await response.Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions);
            return CreatePatClient(factory, token!.RawToken);
        }

        var client = await Connect(McpScopes.Write);
        var args = new { teamId = fx.TeamAId, email = "invitee@example.com", role = TeamRoles.Viewer };
        Assert.True((await CallMcpToolAsync(client, "invite_team_member", args)).IsError);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
        var membership = await db.TenantMemberships.SingleAsync(m => m.UserId == fx.EditorAuth.User.Id);
        membership.IsTenantAdmin = true;
        var foreignTenant = new Tenant { Id = Guid.NewGuid(), Name = "Anderer Mandant" };
        var foreignTeam = new Team { Id = Guid.NewGuid(), TenantId = foreignTenant.Id, Name = "Fremdes Team" };
        db.AddRange(foreignTenant, foreignTeam);
        await db.SaveChangesAsync();

        Assert.True((await CallMcpToolAsync(await Connect(McpScopes.Read), "invite_team_member", args)).IsError);
        Assert.True((await CallMcpToolAsync(await Connect(McpScopes.Write, fx.ProjectAId), "invite_team_member", args)).IsError);
        Assert.True((await CallMcpToolAsync(client, "invite_team_member", args, $"/api/projects/{fx.ProjectAId}/mcp")).IsError);
        Assert.True((await CallMcpToolAsync(client, "invite_team_member", new { teamId = foreignTeam.Id, args.email, args.role })).IsError);

        var (_, tools) = await PostMcpAsync(client, new { jsonrpc = "2.0", id = 1, method = "tools/list" });
        using var toolList = tools!;
        Assert.Contains(toolList.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray(),
            tool => tool.GetProperty("name").GetString() == "invite_team_member");
        var (error, payload) = await CallMcpToolAsync(client, "invite_team_member", args);
        using var invitation = payload;
        Assert.False(error, invitation.RootElement.ToString());
        Assert.Equal("Pending", invitation.RootElement.GetProperty("status").GetString());
        Assert.Equal(args.teamId, invitation.RootElement.GetProperty("teamId").GetGuid());

        membership.IsTenantAdmin = false;
        await db.SaveChangesAsync();
        Assert.True((await CallMcpToolAsync(client, "invite_team_member", args)).IsError);
        Assert.Single(await db.UserInvitations.Where(i => i.Email == args.email).ToListAsync());
    }

    [Fact]
    public async Task PatLifecycle_Hashing_Expiry_Revocation_AdminOversight_And_RestIsolation()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero));
        using var factory = new TestWebApplicationFactory(timeProviderOverride: clock);
        var fx = await SetupFixtureAsync(factory);

        // 1. Create PAT (expires in 7 days)
        var createResp = await fx.EditorClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Claude Desktop", [McpScopes.Read, McpScopes.Write], null, 7));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = (await createResp.Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        Assert.StartsWith("urb_pat_", created.RawToken);
        Assert.Equal("Active", created.Token.Status);
        Assert.Equal([McpScopes.Read, McpScopes.Write], created.Token.Scopes);

        // Verify DB stores ONLY SHA-256 hash, never plaintext
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
            var stored = await db.PersonalAccessTokens.SingleAsync(t => t.Id == created.Token.Id);
            Assert.NotEqual(created.RawToken, stored.TokenHash);
            Assert.Equal(64, stored.TokenHash.Length);
        }

        // 2. PAT must NEVER authenticate regular REST endpoints
        var patClient = CreatePatClient(factory, created.RawToken);
        var restResp = await patClient.GetAsync("/api/projects");
        Assert.Equal(HttpStatusCode.Unauthorized, restResp.StatusCode);

        // 3. PAT authenticates /api/mcp and records LastUsedAt
        var (initResp, initDoc) = await PostMcpAsync(patClient, new
        {
            jsonrpc = "2.0",
            id = 1,
            method = "initialize",
            @params = new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "test", version = "1.0" } }
        });
        Assert.Equal(HttpStatusCode.OK, initResp.StatusCode);
        Assert.True(initResp.Headers.Contains("Mcp-Session-Id"));
        initDoc?.Dispose();

        var myOverview = (await fx.EditorClient.GetFromJsonAsync<PersonalAccessTokensOverviewDto>("/api/mcp/tokens", JsonOptions))!;
        var listed = Assert.Single(myOverview.Tokens, t => t.Id == created.Token.Id);
        Assert.NotNull(listed.LastUsedAt);

        // 4. Advance clock past 7-day expiry -> MCP rejects with 401 and overview shows Expired
        clock.Advance(TimeSpan.FromDays(8));
        var (expiredResp, _) = await PostMcpAsync(patClient, new { jsonrpc = "2.0", id = 2, method = "ping" });
        Assert.Equal(HttpStatusCode.Unauthorized, expiredResp.StatusCode);

        var expiredOverview = (await fx.EditorClient.GetFromJsonAsync<PersonalAccessTokensOverviewDto>("/api/mcp/tokens", JsonOptions))!;
        Assert.Equal("Expired", expiredOverview.Tokens.Single(t => t.Id == created.Token.Id).Status);

        // 5. Create second PAT and verify SuperAdmin oversight + immediate revocation
        var createResp2 = await fx.EditorClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Cursor IDE", [McpScopes.Read], null, null));
        var created2 = (await createResp2.Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        var patClient2 = CreatePatClient(factory, created2.RawToken);

        var (okPing, _) = await PostMcpAsync(patClient2, new { jsonrpc = "2.0", id = 3, method = "ping" });
        Assert.Equal(HttpStatusCode.OK, okPing.StatusCode);

        var adminList = (await fx.AdminClient.GetFromJsonAsync<List<AdminPersonalAccessTokenDto>>("/api/admin/mcp-tokens", JsonOptions))!;
        Assert.Contains(adminList, t => t.Id == created2.Token.Id && t.UserEmail == "mcp.editor@example.com");

        var adminRevoke = await fx.AdminClient.DeleteAsync($"/api/admin/mcp-tokens/{created2.Token.Id}");
        Assert.Equal(HttpStatusCode.NoContent, adminRevoke.StatusCode);

        var (revokedPing, _) = await PostMcpAsync(patClient2, new { jsonrpc = "2.0", id = 4, method = "ping" });
        Assert.Equal(HttpStatusCode.Unauthorized, revokedPing.StatusCode);

        // 6. Project-pinned PAT is cascade-deleted when the project is deleted (no fallback to unpinned!)
        var createPinned = await fx.EditorClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Pinned Project B", [McpScopes.Read], fx.ProjectBId, null));
        Assert.Equal(HttpStatusCode.Created, createPinned.StatusCode);
        var pinned = (await createPinned.Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        var pinnedClient = CreatePatClient(factory, pinned.RawToken);

        var delProj = await fx.EditorClient.DeleteAsync($"/api/projects/{fx.ProjectBId}");
        Assert.Equal(HttpStatusCode.NoContent, delProj.StatusCode);

        var (afterDeleteResp, _) = await PostMcpAsync(pinnedClient, new { jsonrpc = "2.0", id = 5, method = "ping" });
        Assert.Equal(HttpStatusCode.Unauthorized, afterDeleteResp.StatusCode);

        // 7. Deactivating a user revokes active PATs and immediately blocks MCP
        var createResp3 = await fx.EditorClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Active Token Before Deactivation", [McpScopes.Read], null, null));
        var created3 = (await createResp3.Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        var patClient3 = CreatePatClient(factory, created3.RawToken);

        var deactivateResp = await fx.AdminClient.PatchAsJsonAsync($"/api/admin/users/{fx.EditorAuth.User.Id}",
            new UpdateUserRequest(null, null, IsActive: false, null));
        Assert.Equal(HttpStatusCode.OK, deactivateResp.StatusCode);

        var (deactivatedPing, _) = await PostMcpAsync(patClient3, new { jsonrpc = "2.0", id = 6, method = "ping" });
        Assert.Equal(HttpStatusCode.Unauthorized, deactivatedPing.StatusCode);
    }

    [Fact]
    public async Task TwoStageRbacCapping_ViewerCommentIsolation_AntiProbing_And_Annotations()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupFixtureAsync(factory);

        // Stage 1: Creation-time RBAC capping
        var viewerWriteAttempt = await fx.ViewerClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Viewer Illegal Write", [McpScopes.Read, McpScopes.Write]));
        Assert.Equal(HttpStatusCode.Forbidden, viewerWriteAttempt.StatusCode);

        var viewerCommentAttempt = await fx.ViewerClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Viewer Illegal Comment", [McpScopes.Read, McpScopes.Comment]));
        Assert.Equal(HttpStatusCode.Forbidden, viewerCommentAttempt.StatusCode);

        var commenterWriteAttempt = await fx.CommenterClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Commenter Illegal Write", [McpScopes.Read, McpScopes.Write]));
        Assert.Equal(HttpStatusCode.Forbidden, commenterWriteAttempt.StatusCode);

        // Outsider pinning foreign project -> 404 Not Found (anti-probing!)
        var outsiderPinAttempt = await fx.OutsiderClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Foreign Pin", [McpScopes.Read], fx.ProjectAId));
        Assert.Equal(HttpStatusCode.NotFound, outsiderPinAttempt.StatusCode);

        // Outsider calling project-pinned MCP route -> 404 Not Found (anti-probing!)
        var outsiderPat = (await (await fx.OutsiderClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Outsider PAT", [McpScopes.Read]))).Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        var outsiderMcp = CreatePatClient(factory, outsiderPat.RawToken);

        var (foreignRouteResp, _) = await PostMcpAsync(outsiderMcp, new { jsonrpc = "2.0", id = 1, method = "ping" },
            endpoint: $"/api/projects/{fx.ProjectAId}/mcp");
        Assert.Equal(HttpStatusCode.NotFound, foreignRouteResp.StatusCode);

        var (foreignCallErr, foreignCallPayload) = await CallMcpToolAsync(outsiderMcp, "get_model_overview", new { projectId = fx.ProjectAId });
        using (foreignCallPayload)
        {
            Assert.True(foreignCallErr);
            Assert.Contains("Workspace nicht gefunden", foreignCallPayload.RootElement.GetProperty("error").GetString());
        }

        // Viewer with valid read PAT -> zero comment visibility, all listed tools have readOnlyHint = true
        var viewerPat = (await (await fx.ViewerClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Viewer Read", [McpScopes.Read]))).Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        var viewerMcp = CreatePatClient(factory, viewerPat.RawToken);

        var (_, viewerToolsDoc) = await PostMcpAsync(viewerMcp, new { jsonrpc = "2.0", id = 2, method = "tools/list" });
        using (viewerToolsDoc)
        {
            var toolsArr = viewerToolsDoc!.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray().ToList();
            var toolNames = toolsArr.Select(t => t.GetProperty("name").GetString()!).ToHashSet();

            Assert.Contains("list_workspaces", toolNames);
            Assert.DoesNotContain("create_project", toolNames);
            Assert.Contains("get_model_overview", toolNames);
            Assert.Contains("list_viewpoints", toolNames);
            Assert.DoesNotContain("list_comments", toolNames);
            Assert.DoesNotContain("create_comment", toolNames);
            Assert.DoesNotContain("update_element_fields", toolNames);
            Assert.DoesNotContain("create_element", toolNames);

            foreach (var tool in toolsArr)
            {
                var annotations = tool.GetProperty("annotations");
                Assert.True(annotations.GetProperty("readOnlyHint").GetBoolean(), $"Tool {tool.GetProperty("name")} must be readOnlyHint=true");
                Assert.False(annotations.GetProperty("destructiveHint").GetBoolean());
            }
        }

        // Viewer calling list_comments directly is rejected; get_element_details omits comments
        var (viewerCommentErr, _) = await CallMcpToolAsync(viewerMcp, "list_comments", new { projectId = fx.ProjectAId });
        Assert.True(viewerCommentErr);

        var (viewerDetailsErr, viewerDetailsDoc) = await CallMcpToolAsync(viewerMcp, "get_element_details",
            new { projectId = fx.ProjectAId, elementIdOrTitle = fx.ElementAId.ToString() });
        using (viewerDetailsDoc)
        {
            Assert.False(viewerDetailsErr);
            Assert.True(
                !viewerDetailsDoc.RootElement.TryGetProperty("comments", out var commentsProp) ||
                commentsProp.ValueKind == JsonValueKind.Null,
                "Viewer darf keine Kommentare in get_element_details sehen.");
        }

        // Stage 2: Editor creates full read+comment+write PAT -> check annotations -> live downgrade!
        var editorPat = (await (await fx.EditorClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Editor Full", [McpScopes.Read, McpScopes.Comment, McpScopes.Write]))).Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        var editorMcp = CreatePatClient(factory, editorPat.RawToken);

        var (_, editorToolsDoc) = await PostMcpAsync(editorMcp, new { jsonrpc = "2.0", id = 3, method = "tools/list" });
        using (editorToolsDoc)
        {
            var toolsArr = editorToolsDoc!.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray().ToList();
            var byName = toolsArr.ToDictionary(t => t.GetProperty("name").GetString()!);

            // UI-only tools of the AI chat (entity cards) are never exposed through MCP.
            Assert.DoesNotContain("show_entity_cards", byName.Keys);

            Assert.True(byName["get_model_overview"].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
            Assert.True(byName["list_comments"].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
            Assert.False(byName["create_project"].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
            Assert.False(byName["create_comment"].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
            Assert.False(byName["update_element_fields"].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
            Assert.False(byName["create_element"].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
            Assert.False(byName["create_or_extend_diagram_view"].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());

            Assert.True(byName["release_catalog_reference"].GetProperty("annotations").GetProperty("destructiveHint").GetBoolean());
            Assert.True(byName["remove_synchronization_point"].GetProperty("annotations").GetProperty("destructiveHint").GetBoolean());
            Assert.All(
                toolsArr.Where(t => t.GetProperty("name").GetString() is not ("remove_synchronization_point" or "release_catalog_reference")),
                t => Assert.False(t.GetProperty("annotations").GetProperty("destructiveHint").GetBoolean()));
        }

        var (creationError, project) = await CallMcpToolAsync(editorMcp, "create_project",
            new { name = "  Neues Projekt  ", description = "  Beschreibung  " });
        using (project)
        {
            Assert.False(creationError);
            var created = project.RootElement.Deserialize<ProjectSummaryDto>(JsonOptions)!;
            Assert.Equal(fx.TeamAId, created.TeamId);
            Assert.Equal(fx.EditorAuth.User.Id, created.CreatedByUserId);
            Assert.Equal("Neues Projekt", created.Name);
            Assert.Equal("Beschreibung", created.Description);
            var projects = await fx.EditorClient.GetFromJsonAsync<ProjectSummaryDto[]>("/api/projects");
            Assert.Contains(projects!, p => p.Id == created.Id && p.IsEmpty);

            var publication = new { projectId = fx.ProjectAId, elementId = fx.ElementAId, title = "Strategie",
                standardStatus = "Approved", strategicRecommendation = "ReplacementPlanned", alias = "STR-03", category = "ValueStreamStage", expectedVersion = 0 };
            Assert.True((await CallMcpToolAsync(viewerMcp, "publish_catalog_entry", publication)).IsError);
            var (publishError, published) = await CallMcpToolAsync(editorMcp, "publish_catalog_entry", publication);
            using var publishedDoc = published;
            Assert.False(publishError, published.RootElement.ToString());
            var entryId = published.RootElement.GetProperty("id").GetGuid();
            var (searchError, search) = await CallMcpToolAsync(viewerMcp, "search_catalog",
                new { projectId = fx.ProjectAId, query = "str-03", category = "ValueStreamStage" });
            using var searchDoc = search;
            Assert.False(searchError);
            var item = Assert.Single(search.RootElement.EnumerateArray());
            Assert.Equal(entryId, item.GetProperty("id").GetGuid());
            Assert.Equal("Approved", item.GetProperty("standardStatus").GetString());
            Assert.Equal("ReplacementPlanned", item.GetProperty("strategicRecommendation").GetString());
            Assert.False(item.TryGetProperty("annualOperatingCost", out _));
            Assert.False(item.TryGetProperty("effectiveRecommendation", out _));
            var (rootError, root) = await CallMcpToolAsync(editorMcp, "create_model_root",
                new { projectId = created.Id, name = "Strategie", notation = ModelNotations.ArchiMate, initialPackageName = "Planung" });
            using var rootDoc = root;
            Assert.False(rootError);
            var packageId = root.RootElement.GetProperty("initialPackage").GetProperty("id").GetGuid();
            var endpoint = $"/api/projects/{created.Id}/mcp";
            var (adoptError, adopted) = await CallMcpToolAsync(editorMcp, "adopt_catalog_reference", new { entryId, packageId }, endpoint);
            using var adoptedDoc = adopted;
            Assert.False(adoptError, adopted.RootElement.ToString());
            var referenceId = adopted.RootElement.GetProperty("id").GetGuid();
            var impactArgs = new { elementIdOrTitle = referenceId, includeLinkedWorkspaces = true };
            Assert.True((await CallMcpToolAsync(editorMcp, "analyze_element_impact", impactArgs, endpoint)).IsError);
            var (impactError, impact) = await CallMcpToolAsync(editorMcp, "analyze_element_impact",
                new { projectId = created.Id, elementIdOrTitle = referenceId, includeLinkedWorkspaces = true });
            using var impactDoc = impact;
            Assert.False(impactError, impact.RootElement.ToString());
            Assert.Contains(impact.RootElement.GetProperty("linkedWorkspacePaths").EnumerateArray(),
                path => path.GetProperty("steps").EnumerateArray().Last().GetProperty("elementId").GetGuid() == fx.ElementAId);

            Assert.False((await CallMcpToolAsync(editorMcp, "release_catalog_reference", new { referenceId }, endpoint)).IsError);

        }

        Assert.True((await CallMcpToolAsync(editorMcp, "create_project",
            new { name = "Fremd", teamId = fx.TeamBId })).IsError);
        Assert.True((await CallMcpToolAsync(editorMcp, "create_project",
            new { name = "Gebunden" }, $"/api/projects/{fx.ProjectAId}/mcp")).IsError);
        Assert.True((await CallMcpToolAsync(viewerMcp, "create_project", new { name = "Viewer" })).IsError);

        // Downgrade Editor -> Commenter live via Admin API
        var downgradeToCommenter = await fx.AdminClient.PutAsJsonAsync(
            $"/api/admin/teams/{fx.TeamAId}/members/{fx.EditorAuth.User.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Commenter));
        Assert.Equal(HttpStatusCode.OK, downgradeToCommenter.StatusCode);

        var (_, cappedCommenterToolsDoc) = await PostMcpAsync(editorMcp, new { jsonrpc = "2.0", id = 4, method = "tools/list" });
        using (cappedCommenterToolsDoc)
        {
            var names = cappedCommenterToolsDoc!.RootElement.GetProperty("result").GetProperty("tools")
                .EnumerateArray().Select(t => t.GetProperty("name").GetString()!).ToHashSet();
            Assert.Contains("create_comment", names);
            Assert.DoesNotContain("create_project", names);
            Assert.DoesNotContain("create_element", names);
            Assert.DoesNotContain("update_element_fields", names);
        }

        Assert.True((await CallMcpToolAsync(editorMcp, "create_project", new { name = "Gesperrt", teamId = fx.TeamAId })).IsError);

        var (writeBlockedErr, writeBlockedPayload) = await CallMcpToolAsync(editorMcp, "update_element_fields",
            new { projectId = fx.ProjectAId, elementId = fx.ElementAId.ToString(), title = "Should Fail" });
        using (writeBlockedPayload)
        {
            Assert.True(writeBlockedErr);
            Assert.Contains("RBAC", writeBlockedPayload.RootElement.GetProperty("error").GetString());
        }

        // Downgrade further Commenter -> Viewer live -> comments also blocked immediately
        var downgradeToViewer = await fx.AdminClient.PutAsJsonAsync(
            $"/api/admin/teams/{fx.TeamAId}/members/{fx.EditorAuth.User.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Viewer));
        Assert.Equal(HttpStatusCode.OK, downgradeToViewer.StatusCode);

        var (commentBlockedErr, _) = await CallMcpToolAsync(editorMcp, "create_comment",
            new { projectId = fx.ProjectAId, targetType = CommentTargetTypes.Element, targetId = fx.ElementAId.ToString(), body = "Blocked" });
        Assert.True(commentBlockedErr);
    }

    [Fact]
    public async Task StreamableHttpProtocol_Sessions_ProjectPinning_Notifications_And_Sse()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupFixtureAsync(factory);

        // Create PAT pinned to Project A
        var pinnedPat = (await (await fx.EditorClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Pinned A", [McpScopes.Read, McpScopes.Write], fx.ProjectAId))).Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        var client = CreatePatClient(factory, pinnedPat.RawToken);

        Assert.True((await CallMcpToolAsync(client, "create_project", new { name = "Gebunden" })).IsError);

        // Calling Project B's MCP route with a PAT pinned to Project A -> 403 Forbidden
        var (wrongProjectResp, _) = await PostMcpAsync(client, new { jsonrpc = "2.0", id = 1, method = "ping" },
            endpoint: $"/api/projects/{fx.ProjectBId}/mcp");
        Assert.Equal(HttpStatusCode.Forbidden, wrongProjectResp.StatusCode);

        // Initialize on Project A endpoint
        var pinnedEndpoint = $"/api/projects/{fx.ProjectAId}/mcp";
        var (initResp, initDoc) = await PostMcpAsync(client, new
        {
            jsonrpc = "2.0",
            id = "init-1",
            method = "initialize",
            @params = new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "mcp-inspector", version = "1.0" } }
        }, endpoint: pinnedEndpoint);
        Assert.Equal(HttpStatusCode.OK, initResp.StatusCode);
        var sessionId = Assert.Single(initResp.Headers.GetValues("Mcp-Session-Id"));
        using (initDoc)
        {
            Assert.Equal("2025-06-18", initDoc!.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString());
            Assert.Equal("urbanist-mcp", initDoc.RootElement.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString());
        }

        // Notification -> 202 Accepted
        var (notifResp, _) = await PostMcpAsync(client, new { jsonrpc = "2.0", method = "notifications/initialized" },
            endpoint: pinnedEndpoint, sessionId: sessionId);
        Assert.Equal(HttpStatusCode.Accepted, notifResp.StatusCode);

        // Call get_model_overview WITHOUT projectId argument (uses pinned project!)
        var (overviewErr, overviewDoc) = await CallMcpToolAsync(client, "get_model_overview", new { }, endpoint: pinnedEndpoint, sessionId: sessionId);
        using (overviewDoc)
        {
            Assert.False(overviewErr);
            Assert.Equal("MCP Projekt A", overviewDoc.RootElement.GetProperty("project").GetProperty("name").GetString());
        }

        // Passing Project B inside arguments of pinned PAT -> tool error
        var (mismatchErr, _) = await CallMcpToolAsync(client, "get_model_overview", new { projectId = fx.ProjectBId }, endpoint: pinnedEndpoint, sessionId: sessionId);
        Assert.True(mismatchErr);

        // GET without text/event-stream -> 405 Method Not Allowed
        var getJsonResp = await client.GetAsync(pinnedEndpoint);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, getJsonResp.StatusCode);

        // GET with Accept: text/event-stream -> 200 OK SSE stream
        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            using var sseReq = new HttpRequestMessage(HttpMethod.Get, pinnedEndpoint);
            sseReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
            sseReq.Headers.Add("Mcp-Session-Id", sessionId);

            using var sseResp = await client.SendAsync(sseReq, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            Assert.Equal(HttpStatusCode.OK, sseResp.StatusCode);
            Assert.Equal("text/event-stream", sseResp.Content.Headers.ContentType?.MediaType);

            await using var stream = await sseResp.Content.ReadAsStreamAsync(cts.Token);
            using var reader = new StreamReader(stream);
            var firstLine = await reader.ReadLineAsync(cts.Token);
            Assert.Contains("urbanist-mcp-stream-ready", firstLine);
        }

        // DELETE terminates session -> subsequent call with old sessionId gets 404
        using (var delReq = new HttpRequestMessage(HttpMethod.Delete, pinnedEndpoint))
        {
            delReq.Headers.Add("Mcp-Session-Id", sessionId);
            var delResp = await client.SendAsync(delReq);
            Assert.Equal(HttpStatusCode.NoContent, delResp.StatusCode);
        }

        var (staleResp, _) = await PostMcpAsync(client, new { jsonrpc = "2.0", id = 9, method = "ping" },
            endpoint: pinnedEndpoint, sessionId: sessionId);
        Assert.Equal(HttpStatusCode.NotFound, staleResp.StatusCode);
    }

    [Fact]
    public async Task McpModelTools_MetamodelValidation_DirectMutations_Comments_And_SignalRLiveSync()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupFixtureAsync(factory);

        // Connect live SignalR client as Eva Editor to observe real-time sync from MCP tool calls
        var receivedEvents = new ConcurrentQueue<string>();
        var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/collaboration"), options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(fx.EditorAuth.Token);
            })
            .Build();

        hub.On<ModelRootDto>("ModelRootCreated", _ => receivedEvents.Enqueue("ModelRootCreated"));
        hub.On<PackageDto>("PackageCreated", _ => receivedEvents.Enqueue("PackageCreated"));
        hub.On<ModelElementDto>("ElementCreated", _ => receivedEvents.Enqueue("ElementCreated"));
        hub.On<ModelElementDto>("ElementUpdated", _ => receivedEvents.Enqueue("ElementUpdated"));
        hub.On<ModelRelationshipDto>("RelationshipCreated", _ => receivedEvents.Enqueue("RelationshipCreated"));
        hub.On<DiagramViewDto>("ViewCreated", _ => receivedEvents.Enqueue("ViewCreated"));
        hub.On<ViewNodeDto>("ViewNodeAdded", _ => receivedEvents.Enqueue("ViewNodeAdded"));
        hub.On<CommentDto>("CommentCreated", _ => receivedEvents.Enqueue("CommentCreated"));
        hub.On<CommentDto>("CommentUpdated", _ => receivedEvents.Enqueue("CommentUpdated"));

        await hub.StartAsync();
        await hub.InvokeAsync("JoinProject", fx.ProjectAId);

        var pat = (await (await fx.EditorClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Full Editor PAT", [McpScopes.Read, McpScopes.Comment, McpScopes.Write]))).Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        var mcp = CreatePatClient(factory, pat.RawToken);

        // 1. list_workspaces
        var (listErr, listDoc) = await CallMcpToolAsync(mcp, "list_workspaces", new { });
        using (listDoc)
        {
            Assert.False(listErr);
            Assert.Equal(2, listDoc.RootElement.GetProperty("count").GetInt32());
        }

        // 2. get_metamodel_reference (pair validation query)
        var (refErr, refDoc) = await CallMcpToolAsync(mcp, "get_metamodel_reference", new
        {
            sourceElementType = ElementTypes.ArchiMateApplicationComponent,
            targetElementType = ElementTypes.ArchiMateDataObject
        });
        using (refDoc)
        {
            Assert.False(refErr);
            var allowed = refDoc.RootElement.GetProperty("allowedRelationshipTypes").EnumerateArray().Select(x => x.GetString()).ToList();
            Assert.Contains(RelationshipTypes.Access, allowed);
            Assert.DoesNotContain(RelationshipTypes.Composition, allowed);
        }

        // 3. create_model_root + initial package
        var (rootErr, rootDoc) = await CallMcpToolAsync(mcp, "create_model_root", new
        {
            projectId = fx.ProjectAId,
            name = "MCP ArchiMate Root",
            notation = ModelNotations.ArchiMate,
            initialPackageName = "Services"
        });
        Guid newPkgId;
        using (rootDoc)
        {
            Assert.False(rootErr);
            newPkgId = rootDoc.RootElement.GetProperty("initialPackage").GetProperty("id").GetGuid();
        }

        // 4. create_element
        var (elErr, elDoc) = await CallMcpToolAsync(mcp, "create_element", new
        {
            projectId = fx.ProjectAId,
            packageId = newPkgId,
            elementType = ElementTypes.ArchiMateApplicationService,
            title = "Payment API",
            tags = new[] { new { key = "owner", value = "Payments" } }
        });
        Guid newElId;
        using (elDoc)
        {
            Assert.False(elErr);
            newElId = elDoc.RootElement.GetProperty("element").GetProperty("id").GetGuid();
        }

        var (listViewpointsError, listViewpointsDoc) = await CallMcpToolAsync(
            mcp, "list_viewpoints", new { projectId = fx.ProjectAId, category = "Strategy", includeTypes = false });
        Assert.False(listViewpointsError);
        using (listViewpointsDoc)
            Assert.Equal(5, listViewpointsDoc!.RootElement.GetProperty("viewpoints").GetArrayLength());

        // 5. create_relationship -> invalid ArchiMate relationship rejected with allowedRelationshipTypes
        var (badRelErr, badRelDoc) = await CallMcpToolAsync(mcp, "create_relationship", new
        {
            projectId = fx.ProjectAId,
            sourceElementId = fx.ElementAId,
            targetElementId = fx.ElementBId,
            relationshipType = RelationshipTypes.Composition
        });
        using (badRelDoc)
        {
            Assert.True(badRelErr);
            Assert.True(badRelDoc.RootElement.TryGetProperty("allowedRelationshipTypes", out var allowedArr));
            Assert.Contains(allowedArr.EnumerateArray().Select(x => x.GetString()), r => r == RelationshipTypes.Access);
        }

        // 6. create_relationship -> valid Access (ReadWrite)
        var (goodRelErr, goodRelDoc) = await CallMcpToolAsync(mcp, "create_relationship", new
        {
            projectId = fx.ProjectAId,
            sourceElementId = fx.ElementAId,
            targetElementId = fx.ElementBId,
            relationshipType = RelationshipTypes.Access,
            accessType = AccessTypes.ReadWrite,
            name = "persists"
        });
        Guid accessRelationshipId;
        using (goodRelDoc)
        {
            Assert.False(goodRelErr);
            Assert.True(goodRelDoc.RootElement.GetProperty("created").GetBoolean());
            accessRelationshipId = goodRelDoc.RootElement.GetProperty("relationship").GetProperty("id").GetGuid();
        }

        var (endpointError, endpointDoc) = await CallMcpToolAsync(mcp, "create_relationship", new
        {
            projectId = fx.ProjectAId,
            sourceRelationshipId = accessRelationshipId,
            targetElementId = newElId,
            relationshipType = RelationshipTypes.Association
        });
        using (endpointDoc)
        {
            Assert.False(endpointError);
            Assert.Equal(accessRelationshipId, endpointDoc.RootElement.GetProperty("relationship").GetProperty("sourceRelationshipId").GetGuid());
        }

        // 7. update_element_fields (reuse of AiModelChatTools)
        var (updErr, updDoc) = await CallMcpToolAsync(mcp, "update_element_fields", new
        {
            projectId = fx.ProjectAId,
            elementId = newElId,
            appendNotes = "Erstellt via MCP-Client.",
            tags = new[] { new { key = "tier", value = "critical" } }
        });
        using (updDoc)
        {
            Assert.False(updErr);
            Assert.True(updDoc.RootElement.GetProperty("updated").GetBoolean());
        }

        // 8. create_or_extend_diagram_view (createView + extendView with auto-layout)
        var (viewErr, viewDoc) = await CallMcpToolAsync(mcp, "create_or_extend_diagram_view", new
        {
            projectId = fx.ProjectAId,
            mode = "createView",
            viewName = "MCP Generated Overview",
            viewType = ViewTypes.ArchiMateApplication,
            targetPackageId = newPkgId,
            nodes = new object[]
            {
                new { refId = "portal", existingElementId = fx.ElementAId.ToString() },
                new { refId = "svc", existingElementId = newElId.ToString() },
                new { refId = "db", elementType = ElementTypes.ArchiMateDataObject, title = "Payment Ledger" }
            },
            edges = new object[]
            {
                new { sourceRefId = "portal", targetRefId = "svc", relationshipType = RelationshipTypes.Realization },
                new { sourceRefId = "svc", targetRefId = "db", relationshipType = RelationshipTypes.Access, accessType = AccessTypes.Write }
            }
        });
        Guid createdViewId;
        using (viewDoc)
        {
            Assert.False(viewErr);
            createdViewId = viewDoc.RootElement.GetProperty("view").GetProperty("id").GetGuid();
            Assert.Equal(3, viewDoc.RootElement.GetProperty("addedViewNodeCount").GetInt32());
            Assert.Equal(2, viewDoc.RootElement.GetProperty("addedViewEdgeCount").GetInt32());
        }

        var (extErr, extDoc) = await CallMcpToolAsync(mcp, "create_or_extend_diagram_view", new
        {
            projectId = fx.ProjectAId,
            mode = "extendView",
            targetViewId = createdViewId,
            nodes = new object[]
            {
                new { refId = "svc", existingElementId = newElId.ToString() },
                new { refId = "gw", elementType = ElementTypes.ArchiMateApplicationInterface, title = "REST Gateway" }
            },
            edges = new object[]
            {
                new { sourceRefId = "gw", targetRefId = "svc", relationshipType = RelationshipTypes.Assignment }
            }
        });
        using (extDoc)
        {
            Assert.False(extErr);
            Assert.Equal(1, extDoc.RootElement.GetProperty("addedViewNodeCount").GetInt32());
        }

        // 9. create_comment + resolve_comment_thread
        var (commErr, commDoc) = await CallMcpToolAsync(mcp, "create_comment", new
        {
            projectId = fx.ProjectAId,
            targetType = CommentTargetTypes.View,
            targetId = createdViewId,
            body = "Automatisch erstelltes Architektur-Diagramm prüfen."
        });
        Guid createdCommentId;
        using (commDoc)
        {
            Assert.False(commErr);
            createdCommentId = commDoc.RootElement.GetProperty("commentId").GetGuid();
        }

        var (resErr, resDoc) = await CallMcpToolAsync(mcp, "resolve_comment_thread", new
        {
            projectId = fx.ProjectAId,
            commentId = createdCommentId,
            isResolved = true
        });
        using (resDoc)
        {
            Assert.False(resErr);
            Assert.True(resDoc.RootElement.GetProperty("isResolved").GetBoolean());
        }

        // Wait briefly for all SignalR broadcasts to land
        var deadline = DateTime.UtcNow.AddSeconds(3);
        string[] expectedSignals =
        [
            "ModelRootCreated",
            "PackageCreated",
            "ElementCreated",
            "ElementUpdated",
            "RelationshipCreated",
            "ViewCreated",
            "ViewNodeAdded",
            "CommentCreated",
            "CommentUpdated"
        ];
        while (DateTime.UtcNow < deadline && expectedSignals.Any(e => !receivedEvents.Contains(e)))
        {
            await Task.Delay(50);
        }

        foreach (var expected in expectedSignals)
        {
            Assert.Contains(expected, receivedEvents);
        }

        await hub.DisposeAsync();
    }

    [Fact]
    public async Task ViewExportLink_IssuesShortLivedPasswordlessReadOnlySnapshot_And_RespectsExpiryRevocationAndRbac()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using var factory = new TestWebApplicationFactory(timeProviderOverride: clock);
        var fx = await SetupFixtureAsync(factory);

        // Place ElementA on the view so the export snapshot contains ElementA but NOT unplaced ElementB
        var placeResp = await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectAId}/views/{fx.ViewId}/nodes",
            new { elementId = fx.ElementAId, x = 100, y = 100, width = 220, height = 96 });
        Assert.Equal(HttpStatusCode.Created, placeResp.StatusCode);

        // Viewer with read PAT can list and call get_view_export_link (readOnlyHint = true)
        var viewerPat = (await (await fx.ViewerClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Viewer Export", [McpScopes.Read]))).Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        var viewerMcp = CreatePatClient(factory, viewerPat.RawToken);

        var (_, toolsDoc) = await PostMcpAsync(viewerMcp, new { jsonrpc = "2.0", id = 1, method = "tools/list" });
        using (toolsDoc)
        {
            var exportTool = toolsDoc!.RootElement.GetProperty("result").GetProperty("tools")
                .EnumerateArray().Single(t => t.GetProperty("name").GetString() == "get_view_export_link");
            Assert.True(exportTool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
            Assert.False(exportTool.GetProperty("annotations").GetProperty("destructiveHint").GetBoolean());
        }

        // get_view_details includes studio viewUrl
        var (detailsErr, detailsDoc) = await CallMcpToolAsync(viewerMcp, "get_view_details",
            new { projectId = fx.ProjectAId, viewIdOrName = fx.ViewId.ToString() });
        using (detailsDoc)
        {
            Assert.False(detailsErr);
            Assert.StartsWith("http://localhost:8080/v/", detailsDoc.RootElement.GetProperty("viewUrl").GetString());
        }

        // Call get_view_export_link with format='pdf' and 3-minute TTL
        var (linkErr, linkDoc) = await CallMcpToolAsync(viewerMcp, "get_view_export_link",
            new { projectId = fx.ProjectAId, viewIdOrName = "Application Landscape", format = "pdf", expiresInMinutes = 3 });
        string exportToken;
        using (linkDoc)
        {
            Assert.False(linkErr);
            var root = linkDoc.RootElement;
            Assert.StartsWith("http://localhost:8080/v/", root.GetProperty("studioUrl").GetString());
            var exportUrl = root.GetProperty("exportUrl").GetString()!;
            Assert.StartsWith("http://localhost:8080/export/view#token=exp_", exportUrl);
            exportToken = exportUrl.Split("#token=")[1];
            Assert.Equal($"http://localhost:8080/export/view?autoExport=png#token={exportToken}", root.GetProperty("pngExportUrl").GetString());
            Assert.Equal($"http://localhost:8080/export/view?autoExport=pdf#token={exportToken}", root.GetProperty("pdfExportUrl").GetString());
            Assert.Equal($"http://localhost:8080/export/view?autoExport=pdf#token={exportToken}", root.GetProperty("selectedUrl").GetString());
        }

        // Anonymous browser fetches snapshot via POST body without any Authorization header
        var anonBrowser = factory.CreateClient();
        var snapResp = await anonBrowser.PostAsJsonAsync("/api/mcp/view-exports/snapshot", new InspectTokenRequest(exportToken));
        Assert.Equal(HttpStatusCode.OK, snapResp.StatusCode);
        Assert.Contains("no-store", snapResp.Headers.CacheControl?.ToString() ?? string.Empty);

        var snapshot = (await snapResp.Content.ReadFromJsonAsync<McpViewExportSnapshotDto>(JsonOptions))!;
        Assert.Equal(fx.ProjectAId, snapshot.ProjectId);
        Assert.Equal("MCP Projekt A", snapshot.ProjectName);
        Assert.Equal(fx.ViewId, snapshot.View.Id);
        Assert.Single(snapshot.Elements);
        Assert.Equal(fx.ElementAId, snapshot.Elements[0].Id); // Unplaced ElementB is NOT leaked!

        // Advance clock past 3 minutes -> export link expires immediately (404)
        clock.Advance(TimeSpan.FromMinutes(4));
        var expiredSnapResp = await anonBrowser.PostAsJsonAsync("/api/mcp/view-exports/snapshot", new InspectTokenRequest(exportToken));
        Assert.Equal(HttpStatusCode.NotFound, expiredSnapResp.StatusCode);

        // Issue a fresh link, then revoke the PAT -> export link immediately invalidates (404)
        var (linkErr2, linkDoc2) = await CallMcpToolAsync(viewerMcp, "get_view_export_link",
            new { projectId = fx.ProjectAId, viewIdOrName = fx.ViewId.ToString(), expiresInMinutes = 5 });
        string exportToken2;
        using (linkDoc2)
        {
            Assert.False(linkErr2);
            exportToken2 = linkDoc2.RootElement.GetProperty("exportUrl").GetString()!.Split("#token=")[1];
        }

        var revokeResp = await fx.ViewerClient.DeleteAsync($"/api/mcp/tokens/{viewerPat.Token.Id}");
        Assert.Equal(HttpStatusCode.NoContent, revokeResp.StatusCode);

        var revokedSnapResp = await anonBrowser.PostAsJsonAsync("/api/mcp/view-exports/snapshot", new InspectTokenRequest(exportToken2));
        Assert.Equal(HttpStatusCode.NotFound, revokedSnapResp.StatusCode);

        // Outsider cannot request export link for foreign project -> neutral error
        var outsiderPat = (await (await fx.OutsiderClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Outsider Export", [McpScopes.Read]))).Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        var outsiderMcp = CreatePatClient(factory, outsiderPat.RawToken);
        var (foreignErr, foreignPayload) = await CallMcpToolAsync(outsiderMcp, "get_view_export_link",
            new { projectId = fx.ProjectAId, viewIdOrName = fx.ViewId.ToString() });
        using (foreignPayload)
        {
            Assert.True(foreignErr);
            Assert.Contains("Workspace nicht gefunden", foreignPayload.RootElement.GetProperty("error").GetString());
        }
    }

    [Fact]
    public async Task CreateOrExtendDiagramView_EnforcesPackageStewardship_And_ViewWriteLock()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupFixtureAsync(factory);

        // Share ProjectA with TeamB (OutsiderClient) as Editor so OutsiderClient has Edit role in the workspace
        // but NO package stewardship over TeamA packages
        var shareResp = await fx.EditorClient.PutAsJsonAsync(
            $"/api/projects/{fx.ProjectAId}/shares/{fx.TeamBId}",
            new UpsertProjectTeamShareRequest(TeamRoles.Editor));
        Assert.Equal(HttpStatusCode.OK, shareResp.StatusCode);

        var teamAPkg = (await (await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectAId}/packages",
            new CreatePackageRequest(fx.ModelRootId, null, "Team A Bereich", OwnerTeamId: fx.TeamAId)))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var teamBPkg = (await (await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectAId}/packages",
            new CreatePackageRequest(fx.ModelRootId, null, "Team B Bereich", OwnerTeamId: fx.TeamBId)))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var teamAView = (await (await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectAId}/views",
            new CreateViewRequest(teamAPkg.Id, "Team A View", ViewTypes.ArchiMateApplication)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        var teamBView = (await (await fx.OutsiderClient.PostAsJsonAsync($"/api/projects/{fx.ProjectAId}/views",
            new CreateViewRequest(teamBPkg.Id, "Team B View", ViewTypes.ArchiMateApplication)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var patResp = await fx.OutsiderClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Team B MCP", [McpScopes.Read, McpScopes.Write]));
        patResp.EnsureSuccessStatusCode();
        var pat = (await patResp.Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        var teamBMcp = CreatePatClient(factory, pat.RawToken);

        // 1. createView into foreign teamAPkg -> isError == true
        var (pkgErr, pkgDoc) = await CallMcpToolAsync(teamBMcp, "create_or_extend_diagram_view", new
        {
            projectId = fx.ProjectAId,
            mode = "createView",
            viewName = "Fremde View",
            viewType = ViewTypes.ArchiMateApplication,
            targetPackageId = teamAPkg.Id,
            nodes = new object[]
            {
                new { refId = "n1", elementType = ElementTypes.ArchiMateApplicationComponent, title = "Verbotenes Element" }
            }
        });
        using (pkgDoc)
        {
            Assert.True(pkgErr);
        }

        // 2. createView into own teamBPkg, but second new node tries to write into foreign teamAPkg -> isError == true and atomic rollback
        var (nodePkgErr, nodePkgDoc) = await CallMcpToolAsync(teamBMcp, "create_or_extend_diagram_view", new
        {
            projectId = fx.ProjectAId,
            mode = "createView",
            viewName = "Gemischte View",
            viewType = ViewTypes.ArchiMateApplication,
            targetPackageId = teamBPkg.Id,
            nodes = new object[]
            {
                new { refId = "n1", elementType = ElementTypes.ArchiMateApplicationComponent, title = "Eigenes Element Abgebrochen" },
                new { refId = "n2", packageId = teamAPkg.Id.ToString(), elementType = ElementTypes.ArchiMateApplicationComponent, title = "Fremdes Node Element" }
            }
        });
        using (nodePkgDoc)
        {
            Assert.True(nodePkgErr);
        }

        // 3. extendView on foreign teamAView -> isError == true
        var (foreignViewErr, foreignViewDoc) = await CallMcpToolAsync(teamBMcp, "create_or_extend_diagram_view", new
        {
            projectId = fx.ProjectAId,
            mode = "extendView",
            targetViewId = teamAView.Id,
            nodes = new object[]
            {
                new { refId = "n1", existingElementId = fx.ElementAId.ToString() }
            }
        });
        using (foreignViewDoc)
        {
            Assert.True(foreignViewErr);
        }

        // 4. extendView on own, but locked teamBView -> isError == true (write-lock enforced)
        Assert.Equal(HttpStatusCode.OK, (await fx.OutsiderClient.PatchAsJsonAsync(
            $"/api/projects/{fx.ProjectAId}/views/{teamBView.Id}",
            new PatchViewRequest(IsLocked: true))).StatusCode);

        var (lockedErr, lockedDoc) = await CallMcpToolAsync(teamBMcp, "create_or_extend_diagram_view", new
        {
            projectId = fx.ProjectAId,
            mode = "extendView",
            targetViewId = teamBView.Id,
            nodes = new object[]
            {
                new { refId = "n1", elementType = ElementTypes.ArchiMateApplicationComponent, title = "Gesperrtes Element" }
            }
        });
        using (lockedDoc)
        {
            Assert.True(lockedErr);
            Assert.Contains("schreibgeschützt", lockedDoc.RootElement.GetProperty("error").GetString());
        }

        // Verify nothing leaked into the workspace
        var wsBeforeUnlock = (await (await fx.EditorClient.GetAsync($"/api/projects/{fx.ProjectAId}/workspace"))
            .Content.ReadFromJsonAsync<ProjectWorkspaceDto>(JsonOptions))!;
        Assert.DoesNotContain(wsBeforeUnlock.Views, v => v.Name is "Fremde View" or "Gemischte View");
        Assert.DoesNotContain(wsBeforeUnlock.Elements, e => e.Title is "Verbotenes Element" or "Eigenes Element Abgebrochen" or "Fremdes Node Element" or "Gesperrtes Element");
        Assert.Empty(wsBeforeUnlock.Views.Single(v => v.Id == teamBView.Id).Nodes);

        // 5. Unlock teamBView -> extendView succeeds
        Assert.Equal(HttpStatusCode.OK, (await fx.OutsiderClient.PatchAsJsonAsync(
            $"/api/projects/{fx.ProjectAId}/views/{teamBView.Id}",
            new PatchViewRequest(IsLocked: false))).StatusCode);

        var (unlockedErr, unlockedDoc) = await CallMcpToolAsync(teamBMcp, "create_or_extend_diagram_view", new
        {
            projectId = fx.ProjectAId,
            mode = "extendView",
            targetViewId = teamBView.Id,
            nodes = new object[]
            {
                new { refId = "portal", existingElementId = fx.ElementAId.ToString() },
                new { refId = "intake", elementType = ElementTypes.ArchiMateApplicationComponent, title = "Order Intake" }
            }
        });
        using (unlockedDoc)
        {
            Assert.False(unlockedErr, unlockedDoc.RootElement.ToString());
            Assert.Equal(2, unlockedDoc.RootElement.GetProperty("addedViewNodeCount").GetInt32());
        }
    }

    [Fact]
    public async Task AlignViewRows_AlignsLikeStudio_SnapsFreeShapeSizes_And_RespectsWriteLock()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupFixtureAsync(factory);

        var pat = (await (await fx.EditorClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Layout PAT", [McpScopes.Read, McpScopes.Write]))).Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        var mcp = CreatePatClient(factory, pat.RawToken);

        var (_, toolsDoc) = await PostMcpAsync(mcp, new { jsonrpc = "2.0", id = 1, method = "tools/list" });
        using (toolsDoc)
        {
            var names = toolsDoc!.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
                .Select(t => t.GetProperty("name").GetString()).ToList();
            Assert.Contains("align_view_rows", names);
        }

        // createView with an odd explicit size (230 x 98) and alignRows=true
        var (viewErr, viewDoc) = await CallMcpToolAsync(mcp, "create_or_extend_diagram_view", new
        {
            projectId = fx.ProjectAId,
            mode = "createView",
            viewName = "Ausgerichtete View",
            viewType = ViewTypes.ArchiMateApplication,
            nodes = new object[]
            {
                new { refId = "a", elementType = ElementTypes.ArchiMateApplicationComponent, title = "Portal", row = 0, col = 0, width = 230, height = 98 },
                new { refId = "b", elementType = ElementTypes.ArchiMateApplicationComponent, title = "Bestellung", row = 0, col = 1 },
                new { refId = "c", elementType = ElementTypes.ArchiMateApplicationService, title = "Bestellservice", row = 1, col = 0 }
            },
            edges = new object[]
            {
                new { sourceRefId = "a", targetRefId = "b", relationshipType = RelationshipTypes.Serving },
                new { sourceRefId = "b", targetRefId = "c", relationshipType = RelationshipTypes.Realization }
            },
            alignRows = true
        });
        Guid viewId;
        using (viewDoc)
        {
            Assert.False(viewErr, viewDoc.RootElement.ToString());
            viewId = viewDoc.RootElement.GetProperty("view").GetProperty("id").GetGuid();
            var alignment = viewDoc.RootElement.GetProperty("rowAlignment");
            Assert.True(alignment.GetProperty("applied").GetBoolean(), alignment.ToString());
            Assert.Equal(2, alignment.GetProperty("rowCount").GetInt32());
        }

        async Task<DiagramViewDto> LoadViewAsync()
        {
            var ws = (await (await fx.EditorClient.GetAsync($"/api/projects/{fx.ProjectAId}/workspace"))
                .Content.ReadFromJsonAsync<ProjectWorkspaceDto>(JsonOptions))!;
            return ws.Views.Single(v => v.Id == viewId);
        }

        var view = await LoadViewAsync();
        Assert.Equal(3, view.Nodes.Count);
        Assert.Contains(view.Nodes, n => n.Width == 240 && n.Height == 100); // 230 x 98 snapped to 20px steps
        Assert.All(view.Nodes, n =>
        {
            Assert.Equal(0, n.Width % 20);
            Assert.Equal(0, n.Height % 20);
            Assert.Equal(0, n.X % 10);
            Assert.Equal(0, n.Y % 10);
        });
        // Nodes of one row share one centre line -> the same-row edge is perfectly horizontal
        var rowZero = view.Nodes.Where(n => n.Y + n.Height / 2 == view.Nodes.Min(m => m.Y + m.Height / 2)).ToList();
        Assert.Equal(2, rowZero.Count);
        Assert.Contains(view.Edges, e => e.SourceHandle == EdgeHandles.Right && e.TargetHandle == EdgeHandles.Left);
        Assert.Contains(view.Edges, e => e.SourceHandle == EdgeHandles.Bottom && e.TargetHandle == EdgeHandles.Top);
        Assert.All(view.Edges, e => Assert.True(e.Waypoints is null || e.Waypoints.Count == 0));

        // Standalone tool on a messed-up view moves nodes back onto the row layout (idempotent)
        var moved = view.Nodes.First();
        Assert.Equal(HttpStatusCode.OK, (await fx.EditorClient.PutAsJsonAsync(
            $"/api/projects/{fx.ProjectAId}/views/{viewId}/layout",
            new BatchUpdateViewLayoutRequest(
                [new BatchViewNodeLayoutItem(moved.Id, moved.X + 17, moved.Y + 13)],
                []))).StatusCode);

        var (alignErr, alignDoc) = await CallMcpToolAsync(mcp, "align_view_rows", new { projectId = fx.ProjectAId, viewId });
        using (alignDoc)
        {
            Assert.False(alignErr, alignDoc.RootElement.ToString());
            Assert.True(alignDoc.RootElement.GetProperty("aligned").GetBoolean());
            Assert.Equal(2, alignDoc.RootElement.GetProperty("rowCount").GetInt32());
        }
        var realigned = await LoadViewAsync();
        Assert.Equal(
            view.Nodes.OrderBy(n => n.Id).Select(n => (n.X, n.Y)),
            realigned.Nodes.OrderBy(n => n.Id).Select(n => (n.X, n.Y)));

        // Write lock is respected
        Assert.Equal(HttpStatusCode.OK, (await fx.EditorClient.PatchAsJsonAsync(
            $"/api/projects/{fx.ProjectAId}/views/{viewId}",
            new PatchViewRequest(IsLocked: true))).StatusCode);
        var (lockedErr, lockedDoc) = await CallMcpToolAsync(mcp, "align_view_rows", new { projectId = fx.ProjectAId, viewId });
        using (lockedDoc)
        {
            Assert.True(lockedErr);
            Assert.Contains("schreibgeschützt", lockedDoc.RootElement.GetProperty("error").GetString());
        }
    }

    private async Task<(JsonDocument Result, List<(string Title, ViewNode Node)> Nodes)> CreateNestedViewAsync(
        TestWebApplicationFactory factory, McpFixture fx, object[] nodes, string viewType = "ArchiMateLayered")
    {
        var pat = (await (await fx.EditorClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Nesting PAT", [McpScopes.Read, McpScopes.Write]))).Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        var mcp = CreatePatClient(factory, pat.RawToken);

        var (err, doc) = await CallMcpToolAsync(mcp, "create_or_extend_diagram_view", new
        {
            projectId = fx.ProjectAId,
            mode = "createView",
            viewName = "Nesting " + Guid.NewGuid().ToString("N")[..6],
            viewType,
            nodes
        });
        Assert.False(err, doc.RootElement.ToString());

        var viewId = doc.RootElement.GetProperty("view").GetProperty("id").GetGuid();
        var titleById = doc.RootElement.GetProperty("createdElements").EnumerateArray()
            .ToDictionary(e => e.GetProperty("id").GetGuid(), e => e.GetProperty("title").GetString()!);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
        var viewNodes = await db.ViewNodes.AsNoTracking().Where(n => n.ViewId == viewId).ToListAsync();
        return (doc, viewNodes.Select(n => (titleById[n.ElementId], n)).ToList());
    }

    private static bool Overlaps(ViewNode a, ViewNode b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    [Fact]
    public async Task CreateOrExtendDiagramView_ArchiMateGrouping_EnclosesValueStreamsVisually()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupFixtureAsync(factory);

        var (doc, nodes) = await CreateNestedViewAsync(factory, fx, new object[]
        {
            new { refId = "grp", elementType = ElementTypes.ArchiMateGrouping, title = "Wertschöpfung" },
            new { refId = "s1", elementType = ElementTypes.ArchiMateValueStream, title = "Akquirieren", parentRefId = "grp" },
            new { refId = "s2", elementType = ElementTypes.ArchiMateValueStream, title = "Beraten", parentRefId = "grp" },
            new { refId = "s3", elementType = ElementTypes.ArchiMateValueStream, title = "Liefern", parentRefId = "grp" },
            new { refId = "other", elementType = ElementTypes.ArchiMateBusinessActor, title = "Kunde" }
        });
        using (doc)
        {
            Assert.Empty(doc.RootElement.GetProperty("warnings").EnumerateArray());
        }

        var grp = nodes.Single(n => n.Title == "Wertschöpfung").Node;
        var streams = nodes.Where(n => n.Title is "Akquirieren" or "Beraten" or "Liefern").Select(n => n.Node).ToList();
        Assert.Equal(3, streams.Count);

        // Visual enclosure only: no structural parent, absolute coordinates inside the container's box
        Assert.All(nodes, n => Assert.Null(n.Node.ParentNodeId));
        foreach (var child in streams)
        {
            Assert.True(child.X >= grp.X && child.Y >= grp.Y, "child must start inside the Grouping");
            Assert.True(child.X + child.Width <= grp.X + grp.Width, "child must end inside the Grouping (x)");
            Assert.True(child.Y + child.Height <= grp.Y + grp.Height, "child must end inside the Grouping (y)");
        }

        for (var i = 0; i < streams.Count; i++)
        {
            for (var j = i + 1; j < streams.Count; j++)
            {
                Assert.False(Overlaps(streams[i], streams[j]));
            }
        }

        // Unrelated top-level node must not collide with the (grown) container
        Assert.False(Overlaps(grp, nodes.Single(n => n.Title == "Kunde").Node));
    }

    [Fact]
    public async Task CreateOrExtendDiagramView_NestedGroupings_GrowParentsAndStayInside()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupFixtureAsync(factory);

        var (doc, nodes) = await CreateNestedViewAsync(factory, fx, new object[]
        {
            new { refId = "outer", elementType = ElementTypes.ArchiMateGrouping, title = "Aussen" },
            new { refId = "inner", elementType = ElementTypes.ArchiMateGrouping, title = "Innen", parentRefId = "outer" },
            new { refId = "vs", elementType = ElementTypes.ArchiMateValueStream, title = "Strom", parentRefId = "inner" }
        });
        doc.Dispose();

        var outer = nodes.Single(n => n.Title == "Aussen").Node;
        var inner = nodes.Single(n => n.Title == "Innen").Node;
        var vs = nodes.Single(n => n.Title == "Strom").Node;
        Assert.True(inner.X >= outer.X && inner.X + inner.Width <= outer.X + outer.Width);
        Assert.True(inner.Y >= outer.Y && inner.Y + inner.Height <= outer.Y + outer.Height);
        Assert.True(vs.X >= inner.X && vs.X + vs.Width <= inner.X + inner.Width);
        Assert.True(vs.Y >= inner.Y && vs.Y + vs.Height <= inner.Y + inner.Height);
    }

    [Fact]
    public async Task CreateOrExtendDiagramView_DisallowedNesting_FallsBackToTopLevelWithWarning()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupFixtureAsync(factory);

        var (doc, nodes) = await CreateNestedViewAsync(factory, fx, new object[]
        {
            new { refId = "parent", elementType = ElementTypes.ArchiMateValueStream, title = "Gesamtstrom" },
            new { refId = "a", elementType = ElementTypes.ArchiMateValueStream, title = "Etappe A", parentRefId = "parent" },
            new { refId = "b", elementType = ElementTypes.ArchiMateValueStream, title = "Etappe B", parentRefId = "parent", x = 30, y = 20 }
        });
        using (doc)
        {
            var warnings = doc.RootElement.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()!).ToList();
            Assert.Equal(2, warnings.Count);
            Assert.Contains(warnings, w => w.Contains("Etappe A") && w.Contains("Gesamtstrom") && w.Contains("Composition"));
            Assert.Contains(warnings, w => w.Contains("Etappe B") && w.Contains("Gesamtstrom"));
        }

        Assert.All(nodes, n => Assert.Null(n.Node.ParentNodeId));

        // Parent keeps its default size (no growth), everything sits at sane absolute positions without overlaps
        var parent = nodes.Single(n => n.Title == "Gesamtstrom").Node;
        Assert.True(parent.Width <= 300 && parent.Height <= 150);
        Assert.All(nodes, n => Assert.True(n.Node.X >= 30 && n.Node.Y >= 20));

        // Explicit coordinates are honoured as absolute for the stripped child
        var b = nodes.Single(n => n.Title == "Etappe B").Node;
        Assert.Equal(30, b.X);
        Assert.Equal(20, b.Y);

        var list = nodes.Select(n => n.Node).ToList();
        for (var i = 0; i < list.Count; i++)
        {
            for (var j = i + 1; j < list.Count; j++)
            {
                if (list[i] == b || list[j] == b) continue; // explicit position chosen by the caller
                Assert.False(Overlaps(list[i], list[j]));
            }
        }
    }

    [Fact]
    public async Task CreateOrExtendDiagramView_BpmnPoolLane_StaysStructuralWithRelativeCoordinates()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupFixtureAsync(factory);

        var (doc, nodes) = await CreateNestedViewAsync(factory, fx, new object[]
        {
            new { refId = "pool", elementType = ElementTypes.BpmnPool, title = "Vertrieb" },
            new { refId = "lane", elementType = ElementTypes.BpmnLane, title = "Innendienst", parentRefId = "pool" },
            new { refId = "task", elementType = ElementTypes.BpmnTask, title = "Offerte erstellen", parentRefId = "lane" }
        }, ViewTypes.BpmnCollaboration);
        using (doc)
        {
            Assert.Empty(doc.RootElement.GetProperty("warnings").EnumerateArray());
        }

        var pool = nodes.Single(n => n.Title == "Vertrieb").Node;
        var lane = nodes.Single(n => n.Title == "Innendienst").Node;
        var task = nodes.Single(n => n.Title == "Offerte erstellen").Node;
        Assert.Null(pool.ParentNodeId);
        Assert.Equal(pool.Id, lane.ParentNodeId);
        Assert.Equal(lane.Id, task.ParentNodeId);
        // Relative coordinates: the child sits inside the parent's own extent
        Assert.True(lane.X + lane.Width <= pool.Width && lane.Y + lane.Height <= pool.Height);
        Assert.True(task.X + task.Width <= lane.Width && task.Y + task.Height <= lane.Height);
    }

    [Fact]
    public async Task McpTools_CreateGetAndUpdateElementExternalUrl_ValidateAndSync()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupFixtureAsync(factory);

        var pat = (await (await fx.EditorClient.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Link MCP PAT", [McpScopes.Read, McpScopes.Write]))).Content
            .ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        var mcp = CreatePatClient(factory, pat.RawToken);

        // 1. Reject unsafe scheme in create_element
        var (badCreateErr, badCreateDoc) = await CallMcpToolAsync(mcp, "create_element", new
        {
            projectId = fx.ProjectAId,
            packageId = fx.PackageId,
            elementType = ElementTypes.ArchiMateApplicationComponent,
            title = "Bad Link App",
            externalUrl = "javascript:alert(1)"
        });
        using (badCreateDoc)
        {
            Assert.True(badCreateErr);
        }

        // 2. Create element with valid externalUrl
        var (createErr, createDoc) = await CallMcpToolAsync(mcp, "create_element", new
        {
            projectId = fx.ProjectAId,
            packageId = fx.PackageId,
            elementType = ElementTypes.ArchiMateApplicationComponent,
            title = "SAP S/4HANA",
            externalUrl = "https://wiki.firma.ch/systems/sap-s4hana"
        });
        Guid createdId;
        using (createDoc)
        {
            Assert.False(createErr, createDoc.RootElement.ToString());
            var el = createDoc.RootElement.GetProperty("element");
            createdId = el.GetProperty("id").GetGuid();
            Assert.Equal("https://wiki.firma.ch/systems/sap-s4hana", el.GetProperty("externalUrl").GetString());
        }

        // 3. Read back via get_element_details
        var (detailsErr, detailsDoc) = await CallMcpToolAsync(mcp, "get_element_details", new
        {
            projectId = fx.ProjectAId,
            elementIdOrTitle = createdId
        });
        using (detailsDoc)
        {
            Assert.False(detailsErr, detailsDoc.RootElement.ToString());
            Assert.Equal("https://wiki.firma.ch/systems/sap-s4hana",
                detailsDoc.RootElement.GetProperty("externalUrl").GetString());
        }

        // 4. Update via update_element_fields, then clear via clearExternalUrl=true
        var (updateErr, updateDoc) = await CallMcpToolAsync(mcp, "update_element_fields", new
        {
            projectId = fx.ProjectAId,
            elementId = createdId,
            externalUrl = "http://cmdb.firma.ch/ci/sap"
        });
        using (updateDoc)
        {
            Assert.False(updateErr, updateDoc.RootElement.ToString());
            Assert.Equal("http://cmdb.firma.ch/ci/sap",
                updateDoc.RootElement.GetProperty("element").GetProperty("externalUrl").GetString());
        }

        var (clearErr, clearDoc) = await CallMcpToolAsync(mcp, "update_element_fields", new
        {
            projectId = fx.ProjectAId,
            elementId = createdId,
            clearExternalUrl = true
        });
        using (clearDoc)
        {
            Assert.False(clearErr, clearDoc.RootElement.ToString());
            var elementJson = clearDoc.RootElement.GetProperty("element");
            Assert.True(!elementJson.TryGetProperty("externalUrl", out var clearedProp) ||
                        clearedProp.ValueKind == JsonValueKind.Null);
        }

        // 5. Confirm via get_element_details that externalUrl is null in persistence
        var (afterClearErr, afterClearDoc) = await CallMcpToolAsync(mcp, "get_element_details", new
        {
            projectId = fx.ProjectAId,
            elementIdOrTitle = createdId
        });
        using (afterClearDoc)
        {
            Assert.False(afterClearErr, afterClearDoc.RootElement.ToString());
            Assert.True(!afterClearDoc.RootElement.TryGetProperty("externalUrl", out var afterProp) ||
                        afterProp.ValueKind == JsonValueKind.Null);
        }
    }
}
