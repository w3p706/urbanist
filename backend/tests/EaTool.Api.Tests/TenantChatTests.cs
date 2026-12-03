using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.AI;
using Xunit;
using static EaTool.Api.Tests.AiModelChatTests;

namespace EaTool.Api.Tests;

/// <summary>Tenant-wide AI chat on the home page (<c>/api/me/ai/chat</c>) with per-workspace RBAC and entity cards.</summary>
public sealed class TenantChatTests
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed record Fixture(
        HttpClient Mixed,
        AuthResponse MixedAuth,
        HttpClient Owner,
        HttpClient Outsider,
        Guid EditorProjectId,
        Guid ViewerProjectId,
        Guid ForeignProjectId,
        Guid MixedTeamId,
        Guid OwnerTeamId);

    /// <summary>
    /// "mixed" is Editor in workspace A (own team), Viewer in workspace B (shared by another team) and has no access to C.
    /// </summary>
    private static async Task<Fixture> SetupAsync(TestWebApplicationFactory factory)
    {
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        async Task<Guid> CreateTeamAsync(string name) =>
            (await (await admin.PostAsJsonAsync("/api/admin/teams", new CreateTeamRequest(name, name)))
                .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!.Id;

        var mixedTeam = await CreateTeamAsync("TC Mixed");
        var ownerTeam = await CreateTeamAsync("TC Owner");
        var outsiderTeam = await CreateTeamAsync("TC Outsider");

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("tc.mixed@example.com", "TC Mixed", "Password123!", false, mixedTeam, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("tc.owner@example.com", "TC Owner", "Password123!", false, ownerTeam, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("tc.out@example.com", "TC Outsider", "Password123!", false, outsiderTeam, TeamRoles.Editor));

        var (mixed, mixedAuth) = await LoginAsync(factory, "tc.mixed@example.com", "Password123!");
        var (owner, _) = await LoginAsync(factory, "tc.owner@example.com", "Password123!");
        var (outsider, _) = await LoginAsync(factory, "tc.out@example.com", "Password123!");

        var editorProject = await CreateProjectAndImportSampleAsync(mixed, "gasportfolio-example.v1.json", mixedTeam);
        var viewerProject = await CreateProjectAndImportSampleAsync(owner, "gasportfolio-example.v1.json", ownerTeam);
        var foreignProject = await CreateProjectAndImportSampleAsync(outsider, "gasportfolio-example.v1.json", outsiderTeam);

        var share = await owner.PutAsJsonAsync($"/api/projects/{viewerProject}/shares/{mixedTeam}",
            new UpsertProjectTeamShareRequest(TeamRoles.Viewer));
        Assert.True(share.IsSuccessStatusCode);

        return new Fixture(mixed, mixedAuth, owner, outsider, editorProject, viewerProject, foreignProject, mixedTeam, ownerTeam);
    }

    private static async Task<Guid> FindGpmAsync(HttpClient client, Guid projectId)
    {
        var ws = (await client.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        return ws.Elements.First(e => e.Title.Contains("Gasportfoliomanagement", StringComparison.OrdinalIgnoreCase)).Id;
    }

    private static FunctionCallContent Call(string id, string tool, Dictionary<string, object?> args) => new(id, tool, args);

    private static ChatResponse ToolTurn(params FunctionCallContent[] calls) =>
        new(new ChatMessage(ChatRole.Assistant, calls.Cast<AIContent>().ToList()));

    private static ChatResponse Text(string text) => new(new ChatMessage(ChatRole.Assistant, text));

    private static async Task<AiChatJobStatusResponse> SendAsync(
        HttpClient client,
        string message,
        bool allowMutations = false,
        Guid? threadId = null)
    {
        if (threadId is null)
        {
            var created = await client.PostAsJsonAsync("/api/me/ai/chat/threads", new CreateAiChatThreadRequest(AllowMutations: allowMutations));
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            threadId = (await created.Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!.Id;
        }

        var sent = await client.PostAsJsonAsync($"/api/me/ai/chat/threads/{threadId}/messages",
            new SendAiChatMessageRequest(message, AllowMutations: allowMutations));
        Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);
        var started = (await sent.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;

        for (var i = 0; i < 100; i++)
        {
            var resp = await client.GetAsync($"/api/me/ai/chat/jobs/{started.JobId}");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var status = (await resp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
            if (status.Status is "completed" or "failed" or "cancelled")
            {
                return status;
            }
            await Task.Delay(50);
        }

        throw new TimeoutException("Tenant chat job did not finish in time.");
    }

    [Fact]
    public async Task Threads_AreIsolatedPerUser_AndNotVisibleInWorkspaceChat()
    {
        using var factory = new TestWebApplicationFactory(new ScriptedToolChatClient((_, _) => Text("Hallo")));
        var fx = await SetupAsync(factory);

        var created = await fx.Mixed.PostAsJsonAsync("/api/me/ai/chat/threads", new CreateAiChatThreadRequest());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var thread = (await created.Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;
        Assert.Null(thread.ProjectId);

        var mine = (await fx.Mixed.GetFromJsonAsync<List<AiChatThreadSummaryDto>>("/api/me/ai/chat/threads", JsonOptions))!;
        Assert.Single(mine);

        Assert.Empty((await fx.Owner.GetFromJsonAsync<List<AiChatThreadSummaryDto>>("/api/me/ai/chat/threads", JsonOptions))!);
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Owner.GetAsync($"/api/me/ai/chat/threads/{thread.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Owner.DeleteAsync($"/api/me/ai/chat/threads/{thread.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await fx.Owner.PostAsJsonAsync($"/api/me/ai/chat/threads/{thread.Id}/messages", new SendAiChatMessageRequest("hi"))).StatusCode);

        // Workspace chat of the same user does not list tenant threads and cannot open them.
        var workspaceThreads = (await fx.Mixed.GetFromJsonAsync<List<AiChatThreadSummaryDto>>(
            $"/api/projects/{fx.EditorProjectId}/ai/chat/threads", JsonOptions))!;
        Assert.Empty(workspaceThreads);
        Assert.Equal(HttpStatusCode.NotFound,
            (await fx.Mixed.GetAsync($"/api/projects/{fx.EditorProjectId}/ai/chat/threads/{thread.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await fx.Mixed.DeleteAsync($"/api/me/ai/chat/threads/{thread.Id}")).StatusCode);
    }

    [Fact]
    public async Task ToolList_HasTenantTools_ProjectIdSchema_AndNoDiagramTools()
    {
        var captured = new List<IReadOnlyList<AIFunction>>();
        var client = new ScriptedToolChatClient(
            (_, o) => { captured.Add(o!.Tools!.OfType<AIFunction>().ToList()); return Text("Nur lesen."); },
            (_, o) => { captured.Add(o!.Tools!.OfType<AIFunction>().ToList()); return Text("Mit Schreiben."); });

        using var factory = new TestWebApplicationFactory(client);
        var fx = await SetupAsync(factory);

        Assert.Equal("completed", (await SendAsync(fx.Mixed, "Übersicht?", allowMutations: false)).Status);
        Assert.Equal("completed", (await SendAsync(fx.Mixed, "Ändere etwas", allowMutations: true)).Status);

        var readOnly = captured[0].Select(f => f.Name).ToHashSet();
        var writable = captured[1].Select(f => f.Name).ToHashSet();

        foreach (var name in new[] { "list_workspaces", "get_tenant_dashboard", "get_my_owned_entities", "get_metamodel_reference", "show_entity_cards", "search_elements", "get_element_details" })
        {
            Assert.Contains(name, readOnly);
        }

        Assert.DoesNotContain("update_element_fields", readOnly);
        Assert.DoesNotContain("create_comment", readOnly);
        Assert.Contains("update_element_fields", writable);
        Assert.Contains("create_comment", writable);

        // Diagram drafts need the studio canvas.
        Assert.DoesNotContain("propose_new_diagram_view", writable);
        Assert.DoesNotContain("propose_extend_diagram_view", writable);

        var search = captured[1].Single(f => f.Name == "search_elements");
        var schema = search.JsonSchema;
        Assert.True(schema.GetProperty("properties").TryGetProperty("projectId", out _));
        Assert.Contains(schema.GetProperty("required").EnumerateArray(), r => r.GetString() == "projectId");
    }

    [Fact]
    public async Task WorkspaceTools_RespectLiveRbac_PerWorkspace()
    {
        var client = new ScriptedToolChatClient(
            // Turn 1: read tool on a workspace the user may not see, then a read in own workspace
            (_, _) => ToolTurn(
                Call("c1", "search_elements", new() { ["projectId"] = Guid.Empty.ToString(), ["query"] = "x" }),
                Call("c2", "search_elements", new() { ["projectId"] = "{FOREIGN}", ["query"] = "Gasportfolio" }),
                Call("c3", "search_elements", new() { ["projectId"] = "{EDITOR}", ["query"] = "Gasportfolio" })),
            (_, _) => Text("Fertig."),
            // Turn 2 (mutations on): viewer workspace is rejected, editor workspace works
            (_, _) => ToolTurn(
                Call("e1", "update_element_fields", new() { ["projectId"] = "{VIEWER}", ["elementId"] = "{GPM_VIEWER}", ["description"] = "Nicht erlaubt" }),
                Call("e2", "update_element_fields", new() { ["projectId"] = "{EDITOR}", ["elementId"] = "{GPM_EDITOR}", ["description"] = "Per Mandanten-Chat geändert" })),
            (_, _) => Text("Erledigt."));

        using var factory = new TestWebApplicationFactory(new RewritingClient(client));
        var fx = await SetupAsync(factory);
        RewritingClient.Replacements = new()
        {
            ["{FOREIGN}"] = fx.ForeignProjectId.ToString(),
            ["{EDITOR}"] = fx.EditorProjectId.ToString(),
            ["{VIEWER}"] = fx.ViewerProjectId.ToString(),
            ["{GPM_EDITOR}"] = (await FindGpmAsync(fx.Mixed, fx.EditorProjectId)).ToString(),
            ["{GPM_VIEWER}"] = (await FindGpmAsync(fx.Mixed, fx.ViewerProjectId)).ToString(),
            ["{GPM_FOREIGN}"] = (await FindGpmAsync(fx.Outsider, fx.ForeignProjectId)).ToString()
        };

        var receivedEvents = new ConcurrentQueue<string>();
        var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/collaboration"), o =>
            {
                o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                o.AccessTokenProvider = () => Task.FromResult<string?>(fx.MixedAuth.Token);
            })
            .Build();
        hub.On<ModelElementDto>("ElementUpdated", _ => receivedEvents.Enqueue("ElementUpdated"));
        await hub.StartAsync();
        await hub.InvokeAsync("JoinProject", fx.EditorProjectId);

        // --- Turn 1: read
        var read = await SendAsync(fx.Mixed, "Suche", allowMutations: false);
        Assert.Equal("completed", read.Status);
        var calls = read.AssistantMessage!.ToolCalls;
        Assert.Equal(3, calls.Count);
        Assert.All(calls.Take(2), c =>
        {
            Assert.False(c.Success);
            Assert.Equal("Workspace nicht gefunden.", c.Error);
        });
        Assert.True(calls[2].Success);
        Assert.Equal(fx.EditorProjectId, calls[2].ProjectId);

        // --- Turn 2: write
        var write = await SendAsync(fx.Mixed, "Ändere die Beschreibung", allowMutations: true);
        Assert.Equal("completed", write.Status);
        var writeCalls = write.AssistantMessage!.ToolCalls;
        Assert.Equal(2, writeCalls.Count);
        Assert.False(writeCalls[0].Success);
        Assert.Contains("Modelländerungen", writeCalls[0].Error);
        Assert.Equal(fx.ViewerProjectId, writeCalls[0].ProjectId);
        Assert.True(writeCalls[1].Success);
        Assert.Equal(fx.EditorProjectId, writeCalls[1].ProjectId);

        var viewerWs = (await fx.Owner.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{fx.ViewerProjectId}/workspace", JsonOptions))!;
        Assert.DoesNotContain(viewerWs.Elements, e => e.Description == "Nicht erlaubt");
        var editorWs = (await fx.Mixed.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{fx.EditorProjectId}/workspace", JsonOptions))!;
        Assert.Contains(editorWs.Elements, e => e.Description == "Per Mandanten-Chat geändert");

        for (var i = 0; i < 40 && receivedEvents.IsEmpty; i++)
        {
            await Task.Delay(50);
        }
        Assert.Contains("ElementUpdated", receivedEvents);
        await hub.DisposeAsync();
    }

    [Fact]
    public async Task MissingProjectId_ReturnsReadableWorkspaces_ForOneStepRetry()
    {
        string? toolResult = null;
        var client = new ScriptedToolChatClient(
            (_, _) => ToolTurn(Call("m1", "get_application_portfolio", new())),
            (msgs, _) =>
            {
                toolResult = string.Join("\n", msgs.Where(m => m.Role == ChatRole.Tool)
                    .SelectMany(m => m.Contents).OfType<FunctionResultContent>()
                    .Select(r => JsonSerializer.Serialize(r.Result)));
                return Text("Ok.");
            });

        using var factory = new TestWebApplicationFactory(client);
        var fx = await SetupAsync(factory);

        var done = await SendAsync(fx.Mixed, "Portfolio?");
        Assert.Equal("completed", done.Status);
        var call = Assert.Single(done.AssistantMessage!.ToolCalls);
        Assert.False(call.Success);
        Assert.Equal("Parameter 'projectId' (gültige Workspace-UUID) ist erforderlich.", call.Error);

        // The model gets its readable workspaces (own + shared), never a foreign one.
        Assert.Contains(fx.EditorProjectId.ToString(), toolResult!, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(fx.ViewerProjectId.ToString(), toolResult!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(fx.ForeignProjectId.ToString(), toolResult!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ShowEntityCards_ResolvesLiveCards_AndMarksUnavailableAfterAccessLoss()
    {
        var client = new ScriptedToolChatClient(
            (_, _) => ToolTurn(Call("k1", "show_entity_cards", new()
            {
                ["items"] = JsonSerializer.SerializeToElement(new object[]
                {
                    new { projectId = "{EDITOR}", entityId = "{GPM_EDITOR}", entityKind = "Element", reason = "Beispiel" },
                    new { projectId = "{VIEWER}", entityId = "{GPM_VIEWER}", entityKind = "Element" },
                    new { projectId = "{FOREIGN}", entityId = "{GPM_FOREIGN}", entityKind = "Element" }
                })
            })),
            (_, _) => Text("Hier sind die Entitäten."));

        using var factory = new TestWebApplicationFactory(new RewritingClient(client));
        var fx = await SetupAsync(factory);
        RewritingClient.Replacements = new()
        {
            ["{FOREIGN}"] = fx.ForeignProjectId.ToString(),
            ["{EDITOR}"] = fx.EditorProjectId.ToString(),
            ["{VIEWER}"] = fx.ViewerProjectId.ToString(),
            ["{GPM_EDITOR}"] = (await FindGpmAsync(fx.Mixed, fx.EditorProjectId)).ToString(),
            ["{GPM_VIEWER}"] = (await FindGpmAsync(fx.Mixed, fx.ViewerProjectId)).ToString(),
            ["{GPM_FOREIGN}"] = (await FindGpmAsync(fx.Outsider, fx.ForeignProjectId)).ToString()
        };

        var done = await SendAsync(fx.Mixed, "Zeig mir Entitäten");
        Assert.Equal("completed", done.Status);
        var cards = done.AssistantMessage!.Cards!;
        Assert.Equal(2, cards.Count); // foreign workspace is rejected
        Assert.All(cards, c => Assert.False(c.Unavailable));
        var own = cards.Single(c => c.ProjectId == fx.EditorProjectId);
        Assert.Equal("Beispiel", own.Reason);
        Assert.NotNull(own.Entity);
        Assert.Equal(Guid.Parse(RewritingClient.Replacements["{GPM_EDITOR}"]), own.Entity!.EntityId);
        Assert.Equal("Element", own.Entity.EntityKind);
        Assert.True(own.Entity.CanEdit);
        var shared = cards.Single(c => c.ProjectId == fx.ViewerProjectId);
        Assert.False(shared.Entity!.CanEdit);

        // Persisted as references only, resolved live on reload.
        var thread = (await fx.Mixed.GetFromJsonAsync<AiChatThreadDetailDto>($"/api/me/ai/chat/threads/{done.ThreadId}", JsonOptions))!;
        Assert.Equal(2, thread.Messages.Last().Cards!.Count);

        // Access to the shared workspace is revoked -> card is unavailable and carries no data.
        var revoke = await fx.Owner.DeleteAsync($"/api/projects/{fx.ViewerProjectId}/shares/{fx.MixedTeamId}");
        Assert.True(revoke.IsSuccessStatusCode);
        var after = (await fx.Mixed.GetFromJsonAsync<AiChatThreadDetailDto>($"/api/me/ai/chat/threads/{done.ThreadId}", JsonOptions))!;
        var cardsAfter = after.Messages.Last().Cards!;
        var revoked = cardsAfter.Single(c => c.ProjectId == fx.ViewerProjectId);
        Assert.True(revoked.Unavailable);
        Assert.Null(revoked.Entity);
        Assert.False(cardsAfter.Single(c => c.ProjectId == fx.EditorProjectId).Unavailable);
    }

    [Fact]
    public async Task TenantTools_ListWorkspaces_AndFocusInPrompt()
    {
        string? systemPrompt = null;
        string? workspacesJson = null;
        var client = new ScriptedToolChatClient(
            (msgs, _) =>
            {
                systemPrompt = msgs.First(m => m.Role == ChatRole.System).Text;
                return ToolTurn(Call("w1", "list_workspaces", new()));
            },
            (msgs, _) =>
            {
                workspacesJson = string.Join("\n", msgs.Where(m => m.Role == ChatRole.Tool)
                    .SelectMany(m => m.Contents).OfType<FunctionResultContent>()
                    .Select(r => JsonSerializer.Serialize(r.Result)));
                return Text("Zwei Workspaces.");
            });

        using var factory = new TestWebApplicationFactory(client);
        var fx = await SetupAsync(factory);

        var created = (await (await fx.Mixed.PostAsJsonAsync("/api/me/ai/chat/threads", new CreateAiChatThreadRequest()))
            .Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;
        var sent = await fx.Mixed.PostAsJsonAsync($"/api/me/ai/chat/threads/{created.Id}/messages",
            new SendAiChatMessageRequest(
                "Was ist hier los?",
                Context: new AiChatUiContextDto(Focus: new AiChatFocusDto("dashboard-card", "Risiko-Karte", fx.EditorProjectId))));
        var started = (await sent.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
        AiChatJobStatusResponse? done = null;
        for (var i = 0; i < 100 && done is null; i++)
        {
            var s = (await fx.Mixed.GetFromJsonAsync<AiChatJobStatusResponse>($"/api/me/ai/chat/jobs/{started.JobId}", JsonOptions))!;
            if (s.Status is "completed" or "failed") done = s; else await Task.Delay(50);
        }

        Assert.Equal("completed", done!.Status);
        Assert.Contains("BEZUG DES NUTZERS", systemPrompt);
        Assert.Contains("Risiko-Karte", systemPrompt);
        Assert.Contains(fx.EditorProjectId.ToString("D"), systemPrompt);
        Assert.Contains(fx.ViewerProjectId.ToString("D"), systemPrompt);
        Assert.DoesNotContain(fx.ForeignProjectId.ToString("D"), systemPrompt);
        Assert.Contains(fx.ViewerProjectId.ToString(), workspacesJson!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(fx.ForeignProjectId.ToString(), workspacesJson!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TenantChat_PromptFollowsTheAiAudienceOfTheUser()
    {
        string? systemPrompt = null;
        var client = new ScriptedToolChatClient(
            (msgs, _) =>
            {
                systemPrompt = msgs.First(m => m.Role == ChatRole.System).Text;
                return Text("Kurz gesagt: alles gut.");
            });

        using var factory = new TestWebApplicationFactory(client);
        var fx = await SetupAsync(factory);

        var pref = await fx.Mixed.PutAsJsonAsync("/api/auth/preferences", new UpdateMyPreferencesRequest(AiAudiences.Executive));
        Assert.Equal(HttpStatusCode.OK, pref.StatusCode);

        var created = (await (await fx.Mixed.PostAsJsonAsync("/api/me/ai/chat/threads", new CreateAiChatThreadRequest()))
            .Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;
        var sent = await fx.Mixed.PostAsJsonAsync($"/api/me/ai/chat/threads/{created.Id}/messages", new SendAiChatMessageRequest("Wie steht es?"));
        var started = (await sent.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
        AiChatJobStatusResponse? done = null;
        for (var i = 0; i < 100 && done is null; i++)
        {
            var s = (await fx.Mixed.GetFromJsonAsync<AiChatJobStatusResponse>($"/api/me/ai/chat/jobs/{started.JobId}", JsonOptions))!;
            if (s.Status is "completed" or "failed") done = s; else await Task.Delay(50);
        }

        Assert.Equal("completed", done!.Status);
        Assert.Contains("## ZIELGRUPPE", systemPrompt);
        Assert.Contains("Geschäftsleitung", systemPrompt);
    }

    [Fact]
    public async Task TenantChat_ThreadAudienceOverridesPersonalDefault_AndCanBeCleared()
    {
        var prompts = new List<string>();
        var client = new ScriptedToolChatClient(
            (msgs, _) => { prompts.Add(msgs.First(m => m.Role == ChatRole.System).Text); return Text("Ok."); },
            (msgs, _) => { prompts.Add(msgs.First(m => m.Role == ChatRole.System).Text); return Text("Ok."); });

        using var factory = new TestWebApplicationFactory(client);
        var fx = await SetupAsync(factory);

        // Personal default stays Executive; this thread overrides it with the technical audience.
        Assert.Equal(HttpStatusCode.OK, (await fx.Mixed.PutAsJsonAsync("/api/auth/preferences", new UpdateMyPreferencesRequest(AiAudiences.Executive))).StatusCode);
        var created = (await (await fx.Mixed.PostAsJsonAsync("/api/me/ai/chat/threads", new CreateAiChatThreadRequest()))
            .Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;
        Assert.Null(created.AiAudience);

        var patched = await fx.Mixed.PatchAsJsonAsync($"/api/me/ai/chat/threads/{created.Id}", new UpdateAiChatThreadRequest(AiAudience: AiAudiences.SolutionArchitect));
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        Assert.Equal(AiAudiences.SolutionArchitect, (await patched.Content.ReadFromJsonAsync<AiChatThreadSummaryDto>(JsonOptions))!.AiAudience);
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Mixed.PatchAsJsonAsync($"/api/me/ai/chat/threads/{created.Id}", new UpdateAiChatThreadRequest(AiAudience: "CEO"))).StatusCode);

        await SendAndWaitAsync(fx.Mixed, created.Id, "Erste Frage");

        // Empty string clears the override: the personal default applies again.
        var cleared = await fx.Mixed.PatchAsJsonAsync($"/api/me/ai/chat/threads/{created.Id}", new UpdateAiChatThreadRequest(AiAudience: ""));
        Assert.Null((await cleared.Content.ReadFromJsonAsync<AiChatThreadSummaryDto>(JsonOptions))!.AiAudience);
        await SendAndWaitAsync(fx.Mixed, created.Id, "Zweite Frage");

        Assert.Contains("Lösungsarchitektur und Technik", prompts[0]);
        Assert.DoesNotContain("**Geschäftsleitung**", prompts[0]);
        Assert.Contains("**Geschäftsleitung**", prompts[1]);
    }

    [Fact]
    public async Task Jobs_CannotBeReadFromAnotherTenant_OrAfterMembershipRevocation()
    {
        using var factory = new TestWebApplicationFactory(new ScriptedToolChatClient((_, _) => Text("Antwort in Mandant A.")));
        var fx = await SetupAsync(factory);
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var createTenantResp = await admin.PostAsJsonAsync("/api/tenants",
            new { name = "Mandant B", administratorUserId = fx.MixedAuth.User.Id });
        createTenantResp.EnsureSuccessStatusCode();
        var tenantB = (await createTenantResp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();

        var createdThread = await SendWithTenantAsync(
            fx.Mixed, HttpMethod.Post, "/api/me/ai/chat/threads", Tenant.InitialTenantId, new CreateAiChatThreadRequest());
        Assert.Equal(HttpStatusCode.Created, createdThread.StatusCode);
        var threadId = (await createdThread.Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!.Id;

        var sent = await SendWithTenantAsync(
            fx.Mixed, HttpMethod.Post, $"/api/me/ai/chat/threads/{threadId}/messages", Tenant.InitialTenantId, new SendAiChatMessageRequest("Hallo"));
        Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);
        var jobId = (await sent.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!.JobId;

        var completed = await WaitForJobAsync(fx.Mixed, jobId, Tenant.InitialTenantId);
        Assert.Equal("completed", completed.Status);

        // Same user in Tenant B must not read the job from InitialTenantId.
        var inTenantB = await SendWithTenantAsync(fx.Mixed, HttpMethod.Get, $"/api/me/ai/chat/jobs/{jobId}", tenantB);
        Assert.Equal(HttpStatusCode.NotFound, inTenantB.StatusCode);

        // Revoke membership in InitialTenantId.
        var removeResp = await admin.DeleteAsync($"/api/tenants/{Tenant.InitialTenantId}/members/{fx.MixedAuth.User.Id}");
        Assert.Equal(HttpStatusCode.NoContent, removeResp.StatusCode);

        Assert.Equal(HttpStatusCode.NotFound,
            (await SendWithTenantAsync(fx.Mixed, HttpMethod.Get, $"/api/me/ai/chat/jobs/{jobId}", Tenant.InitialTenantId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await SendWithTenantAsync(fx.Mixed, HttpMethod.Get, $"/api/me/ai/chat/jobs/{jobId}", tenantB)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await SendWithTenantAsync(fx.Mixed, HttpMethod.Get, $"/api/me/ai/chat/jobs/{jobId}", tenantId: null)).StatusCode);
    }

    [Fact]
    public async Task RunningJob_CannotBeCancelledFromAnotherTenant_OnlyFromOwningTenant()
    {
        var blockingClient = new BlockingChatClient();
        using var factory = new TestWebApplicationFactory(blockingClient);
        var fx = await SetupAsync(factory);
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var createTenantResp = await admin.PostAsJsonAsync("/api/tenants",
            new { name = "Mandant B", administratorUserId = fx.MixedAuth.User.Id });
        createTenantResp.EnsureSuccessStatusCode();
        var tenantB = (await createTenantResp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();

        var createdThread = await SendWithTenantAsync(
            fx.Mixed, HttpMethod.Post, "/api/me/ai/chat/threads", Tenant.InitialTenantId, new CreateAiChatThreadRequest());
        Assert.Equal(HttpStatusCode.Created, createdThread.StatusCode);
        var threadId = (await createdThread.Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!.Id;

        // Job 1: running in InitialTenantId; Tenant B cannot view or cancel it.
        var sent1 = await SendWithTenantAsync(
            fx.Mixed, HttpMethod.Post, $"/api/me/ai/chat/threads/{threadId}/messages", Tenant.InitialTenantId, new SendAiChatMessageRequest("Laufender Auftrag 1"));
        Assert.Equal(HttpStatusCode.Accepted, sent1.StatusCode);
        var job1Id = (await sent1.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!.JobId;

        await blockingClient.WaitUntilEnteredAsync();

        Assert.Equal(HttpStatusCode.NotFound,
            (await SendWithTenantAsync(fx.Mixed, HttpMethod.Get, $"/api/me/ai/chat/jobs/{job1Id}", tenantB)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await SendWithTenantAsync(fx.Mixed, HttpMethod.Delete, $"/api/me/ai/chat/jobs/{job1Id}", tenantB)).StatusCode);

        var stillRunning = await SendWithTenantAsync(fx.Mixed, HttpMethod.Get, $"/api/me/ai/chat/jobs/{job1Id}", Tenant.InitialTenantId);
        Assert.Equal(HttpStatusCode.OK, stillRunning.StatusCode);
        Assert.Equal("running", (await stillRunning.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!.Status);

        blockingClient.Release();
        var job1Done = await WaitForJobAsync(fx.Mixed, job1Id, Tenant.InitialTenantId);
        Assert.Equal("completed", job1Done.Status);

        // Job 2: running in InitialTenantId; cancelling from InitialTenantId succeeds.
        blockingClient.Reset();
        var sent2 = await SendWithTenantAsync(
            fx.Mixed, HttpMethod.Post, $"/api/me/ai/chat/threads/{threadId}/messages", Tenant.InitialTenantId, new SendAiChatMessageRequest("Laufender Auftrag 2"));
        Assert.Equal(HttpStatusCode.Accepted, sent2.StatusCode);
        var job2Id = (await sent2.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!.JobId;

        await blockingClient.WaitUntilEnteredAsync();

        Assert.Equal(HttpStatusCode.NoContent,
            (await SendWithTenantAsync(fx.Mixed, HttpMethod.Delete, $"/api/me/ai/chat/jobs/{job2Id}", Tenant.InitialTenantId)).StatusCode);
        var job2Done = await WaitForJobAsync(fx.Mixed, job2Id, Tenant.InitialTenantId);
        Assert.Equal("cancelled", job2Done.Status);
    }

    private static async Task<HttpResponseMessage> SendWithTenantAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        Guid? tenantId,
        object? body = null)
    {
        using var req = new HttpRequestMessage(method, url);
        if (tenantId.HasValue)
        {
            req.Headers.Add("X-Tenant-Id", tenantId.Value.ToString());
        }
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }
        return await client.SendAsync(req);
    }

    private static async Task<AiChatJobStatusResponse> WaitForJobAsync(HttpClient client, Guid jobId, Guid tenantId)
    {
        for (var i = 0; i < 100; i++)
        {
            var resp = await SendWithTenantAsync(client, HttpMethod.Get, $"/api/me/ai/chat/jobs/{jobId}", tenantId);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var status = (await resp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
            if (status.Status is "completed" or "failed" or "cancelled")
            {
                return status;
            }
            await Task.Delay(50);
        }

        throw new TimeoutException("Tenant chat job did not finish in time.");
    }

    private sealed class BlockingChatClient : IChatClient
    {
        private volatile TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Reset()
        {
            _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public Task WaitUntilEnteredAsync() => _entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        public void Release() => _release.TrySetResult();

        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            _entered.TrySetResult();
            await _release.Task.WaitAsync(cancellationToken);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "Fertig."));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var resp = await GetResponseAsync(messages, options, cancellationToken);
            foreach (var msg in resp.Messages)
            {
                yield return new ChatResponseUpdate { Role = msg.Role, Contents = msg.Contents.ToList() };
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }

    private static async Task SendAndWaitAsync(HttpClient http, Guid threadId, string message)
    {
        var sent = await http.PostAsJsonAsync($"/api/me/ai/chat/threads/{threadId}/messages", new SendAiChatMessageRequest(message));
        var started = (await sent.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
        for (var i = 0; i < 100; i++)
        {
            var s = (await http.GetFromJsonAsync<AiChatJobStatusResponse>($"/api/me/ai/chat/jobs/{started.JobId}", JsonOptions))!;
            if (s.Status == "completed") return;
            Assert.NotEqual("failed", s.Status);
            await Task.Delay(50);
        }
        Assert.Fail("Chat job did not complete.");
    }

    /// <summary>Replaces <c>{PLACEHOLDER}</c> tokens in scripted tool arguments with runtime ids.</summary>
    private sealed class RewritingClient : IChatClient
    {
        public static Dictionary<string, string> Replacements { get; set; } = new();

        private readonly IChatClient _inner;

        public RewritingClient(IChatClient inner) => _inner = inner;

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var response = await _inner.GetResponseAsync(messages, options, cancellationToken);
            foreach (var call in response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>())
            {
                if (call.Arguments is null) continue;
                foreach (var key in call.Arguments.Keys.ToList())
                {
                    switch (call.Arguments[key])
                    {
                        case string s:
                            call.Arguments[key] = Rewrite(s);
                            break;
                        case JsonElement je:
                            call.Arguments[key] = JsonSerializer.Deserialize<JsonElement>(Rewrite(je.GetRawText()));
                            break;
                    }
                }
            }
            return response;
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var resp = await GetResponseAsync(messages, options, cancellationToken);
            foreach (var msg in resp.Messages)
            {
                yield return new ChatResponseUpdate { Role = msg.Role, Contents = msg.Contents.ToList() };
            }
        }

        private static string Rewrite(string s) =>
            Replacements.Aggregate(s, (acc, kv) => acc.Replace(kv.Key, kv.Value, StringComparison.Ordinal));

        public object? GetService(Type serviceType, object? serviceKey = null) => _inner.GetService(serviceType, serviceKey);

        public void Dispose() => _inner.Dispose();
    }
}
