using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Ai;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using OpenAI;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class AiModelChatTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    internal static async Task<(HttpClient Client, AuthResponse Auth)> LoginAsync(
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

    internal static string FindRepoFile(params string[] relativeSegments)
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
        throw new FileNotFoundException($"Could not locate {Path.Combine(relativeSegments)}.");
    }

    internal static async Task<Guid> CreateProjectAndImportSampleAsync(HttpClient client, string sampleFileName, Guid? teamId = null)
    {
        var projResp = await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest($"Chat Test {sampleFileName}", "Testprojekt für Talk with your Model", teamId));
        Assert.Equal(HttpStatusCode.Created, projResp.StatusCode);
        var project = (await projResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var sampleJson = await File.ReadAllTextAsync(FindRepoFile("samples", sampleFileName));
        using var content = new StringContent(sampleJson, Encoding.UTF8, "application/json");
        var importResp = await client.PostAsync($"/api/projects/{project.Id}/import", content);
        Assert.Equal(HttpStatusCode.OK, importResp.StatusCode);
        return project.Id;
    }

    private static async Task<AiChatJobStatusResponse> WaitForJobCompletionAsync(
        HttpClient client,
        Guid projectId,
        Guid jobId)
    {
        for (var i = 0; i < 60; i++)
        {
            var resp = await client.GetAsync($"/api/projects/{projectId}/ai/chat/jobs/{jobId}");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var status = (await resp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
            if (status.Status is "completed" or "failed" or "cancelled")
            {
                return status;
            }
            await Task.Delay(50);
        }

        throw new TimeoutException($"AI chat job {jobId} did not finish in time.");
    }

    [Fact]
    public async Task ChatThreads_ExecuteReadTools_PersistHistory_AndIsolatePerUser()
    {
        var gpmId = "30000000-0000-4000-8000-000000000001";
        var fakeClient = new ScriptedToolChatClient(
            // Round 1: call search_elements
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("call-1", "search_elements", new Dictionary<string, object?> { ["query"] = "Gasportfolio" })
            ])),
            // Round 2: call get_element_details
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("call-2", "get_element_details", new Dictionary<string, object?> { ["elementIdOrTitle"] = gpmId })
            ])),
            // Round 3: final markdown response using retrieved tool outputs
            (msgs, _) =>
            {
                var toolResults = string.Join("\n", msgs.Where(m => m.Role == ChatRole.Tool)
                    .SelectMany(m => m.Contents).OfType<FunctionResultContent>()
                    .Select(r => JsonSerializer.Serialize(r.Result)));
                Assert.Contains("Gasportfoliomanagement", toolResults);
                Assert.Contains("Zeitreihenmanagement", toolResults);
                return new ChatResponse(new ChatMessage(ChatRole.Assistant,
                    "Das zentrale System **Gasportfoliomanagement (GPM)** wird von **Zeitreihenmanagement** über eine `Serving`-Beziehung unterstützt."));
            });

        using var factory = new TestWebApplicationFactory(fakeClient);
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");
        var (bob, _) = await LoginAsync(factory, "bob@example.com", "Demo1234!");

        var projectId = await CreateProjectAndImportSampleAsync(alice, "gasportfolio-example.v1.json");

        // Create thread
        var createResp = await alice.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads", new CreateAiChatThreadRequest());
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var thread = (await createResp.Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;
        Assert.True(thread.AllowMutations);

        // Send question
        var sendResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/chat/threads/{thread.Id}/messages",
            new SendAiChatMessageRequest("Welche Systeme hängen an Gasportfoliomanagement?"));
        Assert.Equal(HttpStatusCode.Accepted, sendResp.StatusCode);
        var started = (await sendResp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;

        var finished = await WaitForJobCompletionAsync(alice, projectId, started.JobId);
        Assert.Equal("completed", finished.Status);
        Assert.NotNull(finished.AssistantMessage);
        Assert.Contains("Gasportfoliomanagement", finished.AssistantMessage!.Content);
        Assert.Equal(2, finished.AssistantMessage.ToolCalls.Count);
        Assert.Contains(finished.AssistantMessage.ToolCalls, tc => tc.ToolName == "search_elements" && tc.Success);
        Assert.Contains(finished.AssistantMessage.ToolCalls, tc => tc.ToolName == "get_element_details" && tc.TargetId == Guid.Parse(gpmId));

        // Reload persisted thread from PostgreSQL/SQLite
        var reloaded = (await alice.GetFromJsonAsync<AiChatThreadDetailDto>(
            $"/api/projects/{projectId}/ai/chat/threads/{thread.Id}", JsonOptions))!;
        Assert.Equal(2, reloaded.Messages.Count);
        Assert.Equal("user", reloaded.Messages[0].Role);
        Assert.Equal("assistant", reloaded.Messages[1].Role);
        Assert.Equal(2, reloaded.Messages[1].ToolCalls.Count);
        Assert.NotEqual("Neuer Modell-Chat", reloaded.Title);

        // Bob (another Editor in the same project) MUST NOT see or access Alice's private chat thread
        var bobThreads = (await bob.GetFromJsonAsync<List<AiChatThreadSummaryDto>>(
            $"/api/projects/{projectId}/ai/chat/threads", JsonOptions))!;
        Assert.Empty(bobThreads);
        Assert.Equal(HttpStatusCode.NotFound,
            (await bob.GetAsync($"/api/projects/{projectId}/ai/chat/threads/{thread.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await bob.DeleteAsync($"/api/projects/{projectId}/ai/chat/threads/{thread.Id}")).StatusCode);
    }

    [Fact]
    public async Task GeminiSseToolCallIndexFix_GivesParallelStreamedToolCallsDistinctIndexes()
    {
        // Real shape from Gemini's OpenAI-compatible stream: every parallel call is its own chunk and has no "index".
        static string Chunk(string id, string project, string extra = "") =>
            "data: {\"choices\":[{\"delta\":{\"role\":\"assistant\",\"tool_calls\":[{" + extra +
            "\"function\":{\"arguments\":\"{\\\"projectId\\\":\\\"" + project + "\\\"}\",\"name\":\"get_synchronization_points\"},\"id\":\"" + id +
            "\",\"type\":\"function\"}]},\"index\":0}],\"model\":\"gemini-flash-lite-latest\"}\n\n";

        var sse =
            "data: {\"choices\":[{\"delta\":{\"content\":\"Hallo\"},\"index\":0}]}\n\n" +
            Chunk("call_a", "p1", "\"extra_content\":{\"google\":{\"thought_signature\":\"ab+/c==\"}},") +
            Chunk("call_b", "p2") +
            Chunk("call_c", "p3") +
            // A continuation chunk without id and an entry that already has an index must be left alone.
            "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":7,\"function\":{\"arguments\":\"x\"}}]},\"index\":0}]}\n\n" +
            "data: [DONE]\n\n";

        // Feed in small pieces so lines are split across reads.
        await using var source = new MemoryStream(Encoding.UTF8.GetBytes(sse));
        await using var slow = new ChunkedReadStream(source, 11);
        await using var fixedStream = new GeminiSseToolCallIndexFixStream(slow);
        using var reader = new StreamReader(fixedStream, Encoding.UTF8);
        var output = await reader.ReadToEndAsync();

        var indexes = output.Split('\n')
            .Where(l => l.StartsWith("data: {", StringComparison.Ordinal) && l.Contains("\"tool_calls\"", StringComparison.Ordinal))
            .Select(l => JsonDocument.Parse(l[6..]).RootElement.GetProperty("choices")[0].GetProperty("delta")
                .GetProperty("tool_calls")[0].GetProperty("index").GetInt32())
            .ToList();

        Assert.Equal(new[] { 0, 1, 2, 7 }, indexes);
        Assert.Contains("data: {\"choices\":[{\"delta\":{\"content\":\"Hallo\"},\"index\":0}]}", output);
        Assert.Contains("ab+/c==", output); // signature is not mangled by re-serialization
        Assert.Contains("data: [DONE]", output);
    }

    private sealed class ChunkedReadStream(Stream inner, int maxChunk) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, Math.Min(count, maxChunk));
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task ShowEntityCards_InWorkspaceChat_ReturnsLiveCards_AndRejectsForeignIds()
    {
        var gpmId = "30000000-0000-4000-8000-000000000001";
        var fakeClient = new ScriptedToolChatClient(
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("call-cards", "show_entity_cards", new Dictionary<string, object?>
                {
                    ["items"] = JsonSerializer.SerializeToElement(new object[]
                    {
                        new { entityId = gpmId, entityKind = "Element", reason = "Zentrales System" },
                        new { entityId = Guid.NewGuid().ToString(), entityKind = "Element" }
                    })
                })
            ])),
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant, "Diese Entität solltest du prüfen.")));

        using var factory = new TestWebApplicationFactory(fakeClient);
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");
        var projectId = await CreateProjectAndImportSampleAsync(alice, "gasportfolio-example.v1.json");

        var thread = (await (await alice.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads",
            new CreateAiChatThreadRequest())).Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;
        var sent = await alice.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads/{thread.Id}/messages",
            new SendAiChatMessageRequest("Was soll ich prüfen?"));
        var started = (await sent.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
        var done = await WaitForJobCompletionAsync(alice, projectId, started.JobId);

        Assert.Equal("completed", done.Status);
        var card = Assert.Single(done.AssistantMessage!.Cards!);
        Assert.False(card.Unavailable);
        Assert.Equal(projectId, card.ProjectId);
        Assert.Equal("Zentrales System", card.Reason);
        Assert.NotNull(card.Entity);
        Assert.Equal(Guid.Parse(gpmId), card.Entity!.EntityId);
        Assert.InRange(card.Entity.QualityScore, 0, 100);
        Assert.Contains(done.AssistantMessage.ToolCalls, tc => tc.ToolName == "show_entity_cards" && tc.Success && tc.ProjectId == projectId);

        var reloaded = (await alice.GetFromJsonAsync<AiChatThreadDetailDto>(
            $"/api/projects/{projectId}/ai/chat/threads/{thread.Id}", JsonOptions))!;
        Assert.Single(reloaded.Messages.Last().Cards!);
    }

    [Fact]
    public async Task EditorWithMutationsEnabled_CanUpdateElementFieldsAndCreateCommentWithMention()
    {
        var gpmId = "30000000-0000-4000-8000-000000000001";
        var fakeClient = new ScriptedToolChatClient(
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("call-edit", "update_element_fields", new Dictionary<string, object?>
                {
                    ["elementId"] = gpmId,
                    ["description"] = "Aktualisierte Fachbeschreibung durch KI-Modell-Chat",
                    ["appendNotes"] = "## KI-Risikoanalyse\n- Hohe Kritikalität für Gasbeschaffung",
                    ["tags"] = JsonSerializer.SerializeToElement(new[] { new { key = "kritikalitaet", value = "hoch" } }),
                    ["tagsMode"] = "merge"
                }),
                new FunctionCallContent("call-comment", "create_comment", new Dictionary<string, object?>
                {
                    ["targetType"] = "Element",
                    ["targetId"] = gpmId,
                    ["body"] = "Bitte Schnittstellen-SLA prüfen @Bob Klein"
                })
            ])),
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant,
                "Ich habe Beschreibung, Notizen und den Tag `kritikalitaet=hoch` an **Gasportfoliomanagement** aktualisiert sowie einen Kommentar mit `@Bob Klein` erfasst.")));

        using var factory = new TestWebApplicationFactory(fakeClient);
        var (alice, aliceAuth) = await LoginAsync(factory, "alice@example.com", "Demo1234!");
        var projectId = await CreateProjectAndImportSampleAsync(alice, "gasportfolio-example.v1.json");

        var wsBefore = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        var gpmBefore = wsBefore.Elements.Single(e => e.Id == Guid.Parse(gpmId));
        var existingTagCount = gpmBefore.Tags.Count;

        var thread = (await (await alice.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads",
            new CreateAiChatThreadRequest(AllowMutations: true))).Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;

        var sendResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/chat/threads/{thread.Id}/messages",
            new SendAiChatMessageRequest("Aktualisiere GPM und kommentiere für Bob", AllowMutations: true));
        Assert.Equal(HttpStatusCode.Accepted, sendResp.StatusCode);
        var job = (await sendResp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
        var done = await WaitForJobCompletionAsync(alice, projectId, job.JobId);

        Assert.Equal("completed", done.Status);
        Assert.Equal(2, done.AssistantMessage!.ToolCalls.Count);
        Assert.All(done.AssistantMessage.ToolCalls, tc => Assert.True(tc.Success));

        // Verify persisted element update (merge kept previous tags and added kritikalitaet=hoch)
        var wsAfter = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        var gpmAfter = wsAfter.Elements.Single(e => e.Id == Guid.Parse(gpmId));
        Assert.Equal("Aktualisierte Fachbeschreibung durch KI-Modell-Chat", gpmAfter.Description);
        Assert.Contains("KI-Risikoanalyse", gpmAfter.Notes);
        Assert.Contains(gpmAfter.Tags, t => t.Key == "kritikalitaet" && t.Value == "hoch");
        Assert.True(gpmAfter.Tags.Count >= existingTagCount + 1);

        // Verify comment authored by Alice and mention notification queued for Bob
        var comments = (await alice.GetFromJsonAsync<List<CommentDto>>($"/api/projects/{projectId}/comments", JsonOptions))!;
        var createdComment = Assert.Single(comments);
        Assert.Equal(aliceAuth.User.Id, createdComment.AuthorUserId);
        Assert.Equal(Guid.Parse(gpmId), createdComment.TargetId);
        Assert.Contains("@Bob Klein", createdComment.Body);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
        var pendingCount = await db.PendingCommentNotifications.CountAsync(n => n.CommentId == createdComment.Id);
        Assert.Equal(1, pendingCount);
    }

    [Fact]
    public async Task AlignViewRows_WithoutViewId_AlignsTheOpenView()
    {
        var fakeClient = new ScriptedToolChatClient(
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("call-align", "align_view_rows", new Dictionary<string, object?>())
            ])),
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant, "Ich habe die View in Zeilen ausgerichtet.")));

        using var factory = new TestWebApplicationFactory(fakeClient);
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");
        var projectId = await CreateProjectAndImportSampleAsync(alice, "gasportfolio-example.v1.json");

        var wsBefore = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        var view = wsBefore.Views.Where(v => v.Nodes.Count(n => n.ParentNodeId is null) >= 2).OrderByDescending(v => v.Nodes.Count).First();

        var thread = (await (await alice.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads",
            new CreateAiChatThreadRequest(AllowMutations: true))).Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;

        var sendResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/chat/threads/{thread.Id}/messages",
            new SendAiChatMessageRequest("Räum diese View auf", AllowMutations: true, Context: new AiChatUiContextDto(ActiveViewId: view.Id)));
        Assert.Equal(HttpStatusCode.Accepted, sendResp.StatusCode);
        var job = (await sendResp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
        var done = await WaitForJobCompletionAsync(alice, projectId, job.JobId);

        Assert.Equal("completed", done.Status);
        var call = Assert.Single(done.AssistantMessage!.ToolCalls);
        Assert.Equal("align_view_rows", call.ToolName);
        Assert.True(call.Success, call.Summary);
        Assert.Equal(view.Id, call.TargetId);

        var wsAfter = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        var aligned = wsAfter.Views.Single(v => v.Id == view.Id);
        var topIds = aligned.Nodes.Where(n => n.ParentNodeId is null).Select(n => n.Id).ToHashSet();
        Assert.All(aligned.Nodes.Where(n => topIds.Contains(n.Id)), n =>
        {
            Assert.Equal(0, (n.X + n.Width / 2) % 10);
            Assert.Equal(0, (n.Y + n.Height / 2) % 10);
        });
        Assert.All(
            aligned.Edges.Where(e => topIds.Contains(e.SourceNodeId!.Value) && topIds.Contains(e.TargetNodeId!.Value) && e.SourceNodeId != e.TargetNodeId),
            e => Assert.True(e.Waypoints is null || e.Waypoints.Count == 0));
    }

    [Fact]
    public async Task UpdateElementFields_OwnerOnlyChange_IsAcceptedAndPersisted()
    {
        var gpmId = "30000000-0000-4000-8000-000000000001";
        var fakeClient = new ScriptedToolChatClient(
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("call-owner", "update_element_fields", new Dictionary<string, object?>
                {
                    ["elementId"] = gpmId,
                    ["ownerUserId"] = "bob@example.com"
                })
            ])),
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant, "Owner gesetzt.")));

        using var factory = new TestWebApplicationFactory(fakeClient);
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");
        var (_, bobAuth) = await LoginAsync(factory, "bob@example.com", "Demo1234!");
        var projectId = await CreateProjectAndImportSampleAsync(alice, "gasportfolio-example.v1.json");

        var thread = (await (await alice.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads",
            new CreateAiChatThreadRequest(AllowMutations: true))).Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;
        var sendResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/chat/threads/{thread.Id}/messages",
            new SendAiChatMessageRequest("Setze Bob als Owner von GPM", AllowMutations: true));
        var job = (await sendResp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
        var done = await WaitForJobCompletionAsync(alice, projectId, job.JobId);

        Assert.Equal("completed", done.Status);
        var call = Assert.Single(done.AssistantMessage!.ToolCalls);
        Assert.True(call.Success, call.Error);

        var ws = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        Assert.Equal(bobAuth.User.Id, ws.Elements.Single(e => e.Id == Guid.Parse(gpmId)).OwnerUserId);
    }

    [Fact]
    public async Task EditorWithReadOnlyMode_DoesNotExposeWriteTools_AndBlocksHallucinatedWriteCalls()
    {
        var gpmId = "30000000-0000-4000-8000-000000000001";
        IReadOnlyList<string> exposedToolNames = Array.Empty<string>();

        var fakeClient = new ScriptedToolChatClient(
            (_, options) =>
            {
                exposedToolNames = options?.Tools?.OfType<AIFunction>().Select(f => f.Name).ToList() ?? [];
                // Simulate a model hallucinating a write tool call despite read-only mode
                return new ChatResponse(new ChatMessage(ChatRole.Assistant,
                [
                    new FunctionCallContent("bad-write", "update_element_fields", new Dictionary<string, object?>
                    {
                        ["elementId"] = gpmId,
                        ["title"] = "SHOULD_NOT_CHANGE"
                    })
                ]));
            },
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant,
                "Der Schreibmodus ist deaktiviert, daher wurde nichts geändert.")));

        using var factory = new TestWebApplicationFactory(fakeClient);
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");
        var projectId = await CreateProjectAndImportSampleAsync(alice, "gasportfolio-example.v1.json");

        var thread = (await (await alice.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads",
            new CreateAiChatThreadRequest(AllowMutations: false))).Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;
        Assert.False(thread.AllowMutations);

        var sendResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/chat/threads/{thread.Id}/messages",
            new SendAiChatMessageRequest("Benenne GPM um", AllowMutations: false));
        Assert.Equal(HttpStatusCode.Accepted, sendResp.StatusCode);
        var job = (await sendResp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
        var done = await WaitForJobCompletionAsync(alice, projectId, job.JobId);

        Assert.Equal("completed", done.Status);
        Assert.DoesNotContain("update_element_fields", exposedToolNames);
        Assert.DoesNotContain("create_comment", exposedToolNames);
        Assert.Contains("search_elements", exposedToolNames);
        Assert.Contains("list_comments", exposedToolNames);

        var ws = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        var gpm = ws.Elements.Single(e => e.Id == Guid.Parse(gpmId));
        Assert.Equal("Gasportfoliomanagement", gpm.Title);
    }

    [Fact]
    public async Task RbacEnforcement_CommenterCanCommentOnly_AndViewerCannotSeeCommentsOrEdit()
    {
        var gpmId = "30000000-0000-4000-8000-000000000001";
        IReadOnlyList<string> commenterTools = Array.Empty<string>();
        IReadOnlyList<string> viewerTools = Array.Empty<string>();
        string viewerElementDetailsPayload = string.Empty;

        var fakeClient = new ScriptedToolChatClient(
            // Turn 1 (Commenter): capture tools and create comment
            (_, options) =>
            {
                commenterTools = options?.Tools?.OfType<AIFunction>().Select(f => f.Name).ToList() ?? [];
                return new ChatResponse(new ChatMessage(ChatRole.Assistant,
                [
                    new FunctionCallContent("c-1", "create_comment", new Dictionary<string, object?>
                    {
                        ["targetType"] = "Element",
                        ["targetId"] = gpmId,
                        ["body"] = "Interner Review-Hinweis vom Commenter"
                    })
                ]));
            },
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant, "Kommentar wurde erfasst.")),
            // Turn 2 (Viewer): capture tools and inspect GPM details
            (_, options) =>
            {
                viewerTools = options?.Tools?.OfType<AIFunction>().Select(f => f.Name).ToList() ?? [];
                return new ChatResponse(new ChatMessage(ChatRole.Assistant,
                [
                    new FunctionCallContent("v-1", "get_element_details", new Dictionary<string, object?>
                    {
                        ["elementIdOrTitle"] = gpmId
                    })
                ]));
            },
            (msgs, _) =>
            {
                viewerElementDetailsPayload = string.Join("\n", msgs.Where(m => m.Role == ChatRole.Tool)
                    .SelectMany(m => m.Contents).OfType<FunctionResultContent>()
                    .Select(r => JsonSerializer.Serialize(r.Result)));
                return new ChatResponse(new ChatMessage(ChatRole.Assistant, "Hier sind die Basisinfos zu GPM."));
            });

        using var factory = new TestWebApplicationFactory(fakeClient);
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var team = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Chat RBAC Team", "RBAC Test"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("chat.editor@example.com", "Chat Editor", "Password123!", false, team.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("chat.commenter@example.com", "Chat Commenter", "Password123!", false, team.Id, TeamRoles.Commenter));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("chat.viewer@example.com", "Chat Viewer", "Password123!", false, team.Id, TeamRoles.Viewer));

        var (editorClient, _) = await LoginAsync(factory, "chat.editor@example.com", "Password123!");
        var (commenterClient, _) = await LoginAsync(factory, "chat.commenter@example.com", "Password123!");
        var (viewerClient, _) = await LoginAsync(factory, "chat.viewer@example.com", "Password123!");

        var projectId = await CreateProjectAndImportSampleAsync(editorClient, "gasportfolio-example.v1.json", team.Id);

        // 1. Commenter turn
        var cThread = (await (await commenterClient.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads",
            new CreateAiChatThreadRequest(AllowMutations: true))).Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;
        Assert.True(cThread.AllowMutations);

        var cSend = await commenterClient.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/chat/threads/{cThread.Id}/messages",
            new SendAiChatMessageRequest("Kommentiere GPM", AllowMutations: true));
        Assert.Equal(HttpStatusCode.Accepted, cSend.StatusCode);
        var cJob = (await cSend.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
        var cDone = await WaitForJobCompletionAsync(commenterClient, projectId, cJob.JobId);
        Assert.Equal("completed", cDone.Status);

        Assert.Contains("create_comment", commenterTools);
        Assert.Contains("list_comments", commenterTools);
        Assert.DoesNotContain("update_element_fields", commenterTools);
        Assert.DoesNotContain("update_relationship_fields", commenterTools);

        // 2. Viewer turn (tries to pass AllowMutations = true, server must force false and omit all comment/edit tools)
        var vThread = (await (await viewerClient.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads",
            new CreateAiChatThreadRequest(AllowMutations: true))).Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;
        Assert.False(vThread.AllowMutations);

        var vSend = await viewerClient.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/chat/threads/{vThread.Id}/messages",
            new SendAiChatMessageRequest("Zeige Details zu GPM", AllowMutations: true));
        Assert.Equal(HttpStatusCode.Accepted, vSend.StatusCode);
        var vJob = (await vSend.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
        var vDone = await WaitForJobCompletionAsync(viewerClient, projectId, vJob.JobId);
        Assert.Equal("completed", vDone.Status);

        Assert.Contains("get_element_details", viewerTools);
        Assert.DoesNotContain("list_comments", viewerTools);
        Assert.DoesNotContain("create_comment", viewerTools);
        Assert.DoesNotContain("resolve_comment_thread", viewerTools);
        Assert.DoesNotContain("update_element_fields", viewerTools);
        // Critical security check: Comment text must NOT leak into Viewer's get_element_details result!
        Assert.DoesNotContain("Interner Review-Hinweis vom Commenter", viewerElementDetailsPayload);
    }

    [Fact]
    public async Task ToolSchemas_AreStrictProviderCompatible_NoUnionTypesAdditionalPropertiesDefaultsOrEmptyObjects()
    {
        IReadOnlyList<AIFunction> capturedTools = Array.Empty<AIFunction>();
        var fakeClient = new ScriptedToolChatClient((_, options) =>
        {
            capturedTools = options?.Tools?.OfType<AIFunction>().ToList() ?? [];
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "OK"));
        });

        using var factory = new TestWebApplicationFactory(fakeClient);
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");
        var projectId = await CreateProjectAndImportSampleAsync(alice, "gasportfolio-example.v1.json");

        var thread = (await (await alice.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads",
            new CreateAiChatThreadRequest(AllowMutations: true))).Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;

        var sendResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/chat/threads/{thread.Id}/messages",
            new SendAiChatMessageRequest("Kurzer Schema-Check", AllowMutations: true));
        Assert.Equal(HttpStatusCode.Accepted, sendResp.StatusCode);
        var job = (await sendResp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
        var done = await WaitForJobCompletionAsync(alice, projectId, job.JobId);
        Assert.Equal("completed", done.Status);

        Assert.Equal(43, capturedTools.Count);
        Assert.Contains(capturedTools, tool => tool.Name == "list_viewpoints");

        static void AssertSchemaNodeIsProviderSafe(string toolName, JsonElement node)
        {
            if (node.ValueKind == JsonValueKind.Object)
            {
                Assert.False(node.TryGetProperty("$schema", out _), $"Tool '{toolName}' contains forbidden $schema.");
                Assert.False(node.TryGetProperty("additionalProperties", out _), $"Tool '{toolName}' contains forbidden additionalProperties.");
                Assert.False(node.TryGetProperty("default", out _), $"Tool '{toolName}' contains forbidden default.");
                Assert.False(node.TryGetProperty("$ref", out _), $"Tool '{toolName}' contains $ref.");

                if (node.TryGetProperty("type", out var typeProp))
                {
                    Assert.Equal(JsonValueKind.String, typeProp.ValueKind);
                    if (typeProp.GetString() == "object")
                    {
                        Assert.True(
                            node.TryGetProperty("properties", out var props) &&
                            props.ValueKind == JsonValueKind.Object &&
                            props.EnumerateObject().Any(),
                            $"Tool '{toolName}' has an object schema with empty or missing properties.");
                    }
                }

                foreach (var prop in node.EnumerateObject())
                {
                    AssertSchemaNodeIsProviderSafe(toolName, prop.Value);
                }
            }
            else if (node.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in node.EnumerateArray())
                {
                    AssertSchemaNodeIsProviderSafe(toolName, item);
                }
            }
        }

        foreach (var tool in capturedTools)
        {
            AssertSchemaNodeIsProviderSafe(tool.Name, tool.JsonSchema);
        }
    }

    [Fact]
    public async Task GeminiThoughtSignatureHandler_PreservesExtraContentAcrossStreamingToolCallRoundtrip()
    {
        var capturedSecondRequestBody = string.Empty;
        var innerHandler = new FakeGeminiSseHttpHandler(body => capturedSecondRequestBody = body);
        var httpClient = new HttpClient(new GeminiThoughtSignatureHandler(innerHandler));
        var openAiClient = new OpenAIClient(
            new ApiKeyCredential("test-key"),
            new OpenAIClientOptions
            {
                Endpoint = new Uri("https://generativelanguage.googleapis.com/v1beta/openai/"),
                Transport = new HttpClientPipelineTransport(httpClient)
            });

        var chatClient = openAiClient.GetChatClient("gemini-3-flash-preview").AsIChatClient();

        using var factory = new TestWebApplicationFactory(chatClient);
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");
        var projectId = await CreateProjectAndImportSampleAsync(alice, "gasportfolio-example.v1.json");

        var thread = (await (await alice.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads",
            new CreateAiChatThreadRequest(AllowMutations: true))).Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;

        var sendResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/chat/threads/{thread.Id}/messages",
            new SendAiChatMessageRequest("Zeige mir eine Modell-Übersicht", AllowMutations: true));
        Assert.Equal(HttpStatusCode.Accepted, sendResp.StatusCode);
        var job = (await sendResp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
        var done = await WaitForJobCompletionAsync(alice, projectId, job.JobId);

        Assert.Equal("completed", done.Status);
        Assert.Contains("Erfolgreich mit thought_signature", done.AssistantMessage!.Content);
        Assert.Contains("sig-gemini-opaque-token-12345", capturedSecondRequestBody);
        Assert.Contains("\"extra_content\"", capturedSecondRequestBody);
    }

    [Fact]
    public async Task EmptyAnswerAfterReadTools_TriggersSynthesisRetryWithoutTools_AndProducesFullAnswer()
    {
        ChatOptions? synthesisOptionsCaptured = null;

        var fakeClient = new ScriptedToolChatClient(
            // Round 0: model calls get_model_overview
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("call-ov", "get_model_overview", new Dictionary<string, object?> { ["includeStatistics"] = true })
            ])),
            // Round 1: model returns empty visible text (e.g. thinking-starved turn)
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant, [new TextReasoningContent("Langes internes Denken...")]))
            {
                FinishReason = ChatFinishReason.Length
            },
            // Synthesis recovery pass: must be called without tools and produce the full answer
            (_, opts) =>
            {
                synthesisOptionsCaptured = opts;
                return new ChatResponse(new ChatMessage(ChatRole.Assistant,
                    "### Klärungspunkte mit dem Business\n1. Regulatorische Anforderungen prüfen\n2. Stakeholder-Ziele abgleichen"));
            });

        using var factory = new TestWebApplicationFactory(fakeClient);
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");
        var projectId = await CreateProjectAndImportSampleAsync(alice, "gasportfolio-example.v1.json");

        var thread = (await (await alice.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads",
            new CreateAiChatThreadRequest(AllowMutations: true))).Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;

        var sendResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/chat/threads/{thread.Id}/messages",
            new SendAiChatMessageRequest("Was müssen wir mit dem Business klären?"));
        Assert.Equal(HttpStatusCode.Accepted, sendResp.StatusCode);
        var job = (await sendResp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
        var done = await WaitForJobCompletionAsync(alice, projectId, job.JobId);

        Assert.Equal("completed", done.Status);
        Assert.NotNull(synthesisOptionsCaptured);
        Assert.IsType<NoneChatToolMode>(synthesisOptionsCaptured!.ToolMode);
        Assert.Contains("Klärungspunkte mit dem Business", done.AssistantMessage!.Content);
        Assert.DoesNotContain("Die angeforderten Modell-Aktionen wurden ausgeführt", done.AssistantMessage.Content);
    }

    private sealed class FakeGeminiSseHttpHandler : HttpMessageHandler
    {
        private readonly Action<string> _onSecondRequest;
        private int _requestCount;

        public FakeGeminiSseHttpHandler(Action<string> onSecondRequest)
        {
            _onSecondRequest = onSecondRequest;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var reqNum = Interlocked.Increment(ref _requestCount);
            var body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : string.Empty;

            if (reqNum == 1)
            {
                var sse =
                    "data: {\"id\":\"chatcmpl-1\",\"object\":\"chat.completion.chunk\",\"created\":1700000000,\"model\":\"gemini-3-flash-preview\",\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"tool_calls\":[{\"index\":0,\"id\":\"call_gemini_1\",\"type\":\"function\",\"function\":{\"name\":\"get_model_overview\",\"arguments\":\"{}\"},\"extra_content\":{\"google\":{\"thought_signature\":\"sig-gemini-opaque-token-12345\"}}}]},\"finish_reason\":\"tool_calls\"}]}\n\n" +
                    "data: [DONE]\n\n";
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(sse, Encoding.UTF8, "text/event-stream")
                };
                return resp;
            }

            _onSecondRequest(body);

            if (!body.Contains("sig-gemini-opaque-token-12345", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent(
                        "[{\"error\":{\"code\":400,\"message\":\"Function call is missing a thought_signature in functionCall parts.\"}}]",
                        Encoding.UTF8,
                        "application/json")
                };
            }

            var finalSse =
                "data: {\"id\":\"chatcmpl-2\",\"object\":\"chat.completion.chunk\",\"created\":1700000001,\"model\":\"gemini-3-flash-preview\",\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":\"Erfolgreich mit thought_signature geantwortet!\"},\"finish_reason\":\"stop\"}]}\n\n" +
                "data: [DONE]\n\n";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(finalSse, Encoding.UTF8, "text/event-stream")
            };
        }
    }

    [Fact]
    public async Task AdminAiProviders_SupportsMultipleProvidersSimultaneously_EncryptsKeys_AndExposesEnabledModelsInStatus()
    {
        var fakeCatalog = new FakeAiModelCatalogService();
        using var factory = new TestWebApplicationFactory(catalogServiceOverride: fakeCatalog);

        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        // Non-SuperAdmin MUST be forbidden from /api/admin/ai/providers
        var forbiddenResp = await alice.GetAsync("/api/admin/ai/providers");
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenResp.StatusCode);

        // Initially unconfigured
        var initialStatus = (await alice.GetFromJsonAsync<AiStatusResponse>("/api/ai/status", JsonOptions))!;
        Assert.False(initialStatus.Configured);
        Assert.Empty(initialStatus.Models ?? Array.Empty<AvailableAiModelDto>());

        // Configure all 3 providers simultaneously (OpenAI, Anthropic, Gemini)
        var openAiKey = "sk-test-openai-secret-9999";
        var anthropicKey = "sk-ant-secret-8888";
        var geminiKey = "AIzaSyTestGeminiKey-7777";

        var r1 = await admin.PutAsJsonAsync("/api/admin/ai/providers/OpenAI", new UpsertAiProviderRequest(openAiKey, true));
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        var openAiCfg = (await r1.Content.ReadFromJsonAsync<AdminAiProviderConfigDto>(JsonOptions))!;
        Assert.True(openAiCfg.HasApiKey);
        Assert.DoesNotContain(openAiKey, openAiCfg.ApiKeyHint);
        Assert.Contains("9999", openAiCfg.ApiKeyHint);
        Assert.NotEmpty(openAiCfg.AvailableModels);

        var r2 = await admin.PutAsJsonAsync("/api/admin/ai/providers/Anthropic", new UpsertAiProviderRequest(anthropicKey, true));
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);

        var r3 = await admin.PutAsJsonAsync("/api/admin/ai/providers/Gemini", new UpsertAiProviderRequest(geminiKey, true));
        Assert.Equal(HttpStatusCode.OK, r3.StatusCode);

        // Verify API keys are encrypted at rest in DB (no plaintext keys stored)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
            var stored = await db.AiProviderConfigs.AsNoTracking().ToListAsync();
            Assert.Equal(3, stored.Count);
            Assert.All(stored, cfg =>
            {
                Assert.StartsWith("v1:", cfg.EncryptedApiKey);
                Assert.DoesNotContain(openAiKey, cfg.EncryptedApiKey);
                Assert.DoesNotContain(anthropicKey, cfg.EncryptedApiKey);
                Assert.DoesNotContain(geminiKey, cfg.EncryptedApiKey);
            });
        }

        // Enable models across all 3 providers
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/admin/ai/providers/OpenAI/models",
            new UpdateAiProviderModelsRequest([new EnableAiModelInput("gpt-4.1", "GPT-4.1", false)]))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/admin/ai/providers/Anthropic/models",
            new UpdateAiProviderModelsRequest([new EnableAiModelInput("claude-sonnet-4-20250514", "Claude Sonnet 4", true)]))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/admin/ai/providers/Gemini/models",
            new UpdateAiProviderModelsRequest([new EnableAiModelInput("gemini-2.5-pro", "Gemini 2.5 Pro", true)]))).StatusCode);

        // Set Anthropic model as global default
        var defResp = await admin.PutAsJsonAsync("/api/admin/ai/default-model",
            new SetDefaultAiModelRequest("Anthropic", "claude-sonnet-4-20250514"));
        Assert.Equal(HttpStatusCode.OK, defResp.StatusCode);

        // Regular user sees all 3 enabled models + default in /api/ai/status
        var status = (await alice.GetFromJsonAsync<AiStatusResponse>("/api/ai/status", JsonOptions))!;
        Assert.True(status.Configured);
        Assert.Equal("Anthropic", status.DefaultProvider);
        Assert.Equal("claude-sonnet-4-20250514", status.DefaultModelId);
        Assert.NotNull(status.Models);
        Assert.Equal(3, status.Models!.Count);
        Assert.Contains(status.Models, m => m.Provider == "OpenAI" && m.ModelId == "gpt-4.1");
        Assert.Contains(status.Models, m => m.Provider == "Anthropic" && m.ModelId == "claude-sonnet-4-20250514" && m.IsDefault);
        Assert.Contains(status.Models, m => m.Provider == "Gemini" && m.ModelId == "gemini-2.5-pro" && m.SupportsThinking);
    }

    [Fact]
    public async Task ChatDiagramTool_ProposesNewDiagramView_AndPersistsThinkingContent()
    {
        var diagramJson = """
        {
          "viewName": "KI-Chat Kundenportal",
          "viewType": "ArchiMateApplication",
          "viewDescription": "Aus dem KI-Chat vorgeschlagene Anwendungssicht",
          "elements": [
            { "action": "reuse", "existingElementId": "30000000-0000-4000-8000-000000000001" },
            { "action": "create", "tempId": "portal-1", "elementType": "ArchiMate_ApplicationComponent", "title": "Kundenportal" }
          ],
          "relationships": [
            { "sourceRef": "30000000-0000-4000-8000-000000000001", "targetRef": "portal-1", "relationshipType": "Serving", "name": "Portfoliodaten" }
          ]
        }
        """;

        var fakeClient = new ScriptedToolChatClient(
            // Round 1 (chat): thinking + call propose_new_diagram_view
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new TextReasoningContent("Ich analysiere das Gasportfolio-Modell und entwerfe eine neue Anwendungssicht."),
                new FunctionCallContent("call-diag-1", "propose_new_diagram_view", new Dictionary<string, object?>
                {
                    ["prompt"] = "Erstelle eine ArchiMate-Anwendungssicht mit GPM und einem neuen Kundenportal",
                    ["notation"] = "ArchiMate",
                    ["viewType"] = "ArchiMateApplication"
                })
            ])),
            // Inner call from AiDiagramService.GenerateDraftAsync
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant, diagramJson)),
            // Round 2 (chat): final summary text after diagram tool returns
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant,
                "Ich habe die Vorschau **KI-Chat Kundenportal** auf dem Canvas bereitgestellt (1 bestehendes, 1 neues Element).")));

        using var factory = new TestWebApplicationFactory(fakeClient);
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");
        var projectId = await CreateProjectAndImportSampleAsync(alice, "gasportfolio-example.v1.json");

        var wsBefore = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        var viewCountBefore = wsBefore.Views.Count;

        var thread = (await (await alice.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads",
            new CreateAiChatThreadRequest(AllowMutations: true))).Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;

        var sendResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/chat/threads/{thread.Id}/messages",
            new SendAiChatMessageRequest(
                Message: "Erstelle eine neue Anwendungssicht mit GPM und Kundenportal",
                AllowMutations: true,
                ReasoningEffort: "medium"));
        Assert.Equal(HttpStatusCode.Accepted, sendResp.StatusCode);
        var started = (await sendResp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;

        var finished = await WaitForJobCompletionAsync(alice, projectId, started.JobId);
        Assert.Equal("completed", finished.Status);
        Assert.NotNull(finished.StagedDiagramDraft);
        Assert.Equal("KI-Chat Kundenportal", finished.StagedDiagramDraft!.ProposedViewName);
        Assert.Equal(1, finished.StagedDiagramDraft.Stats.ReusedElements);
        Assert.Equal(1, finished.StagedDiagramDraft.Stats.NewElements);
        Assert.NotNull(finished.AssistantMessage);
        Assert.Contains("Ich analysiere das Gasportfolio-Modell", finished.AssistantMessage!.ThinkingContent);
        Assert.Contains(finished.AssistantMessage.ToolCalls, tc => tc.ToolName == "propose_new_diagram_view" && tc.Kind == "diagram" && tc.Success);

        // Database MUST remain untouched until user confirms "Übernehmen & Speichern"
        var wsAfter = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        Assert.Equal(viewCountBefore, wsAfter.Views.Count);
    }

    [Fact]
    public async Task ChatTools_UpdateAndReadExternalUrl_ViaUpdateElementFieldsAndGetElementDetails()
    {
        var gpmId = "30000000-0000-4000-8000-000000000001";
        string? capturedDetailsPayload = null;
        string? capturedInvalidError = null;
        string? capturedClearedPayload = null;

        var fakeClient = new ScriptedToolChatClient(
            // 1. Set externalUrl on GPM
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("c-set", "update_element_fields", new Dictionary<string, object?>
                {
                    ["elementId"] = gpmId,
                    ["externalUrl"] = "https://wiki.firma.ch/systems/gpm"
                })
            ])),
            // 2. Read details back and verify externalUrl is present
            (msgs, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("c-get", "get_element_details", new Dictionary<string, object?>
                {
                    ["elementIdOrTitle"] = gpmId
                })
            ])),
            // 3. Attempt invalid scheme (should return tool error and not overwrite)
            (msgs, _) =>
            {
                capturedDetailsPayload = msgs.SelectMany(m => m.Contents).OfType<FunctionResultContent>()
                    .FirstOrDefault(r => r.CallId == "c-get")?.Result?.ToString();
                return new ChatResponse(new ChatMessage(ChatRole.Assistant,
                [
                    new FunctionCallContent("c-bad", "update_element_fields", new Dictionary<string, object?>
                    {
                        ["elementId"] = gpmId,
                        ["externalUrl"] = "javascript:alert(1)"
                    })
                ]));
            },
            // 4. Clear externalUrl via clearExternalUrl=true
            (msgs, _) =>
            {
                capturedInvalidError = msgs.SelectMany(m => m.Contents).OfType<FunctionResultContent>()
                    .FirstOrDefault(r => r.CallId == "c-bad")?.Result?.ToString();
                return new ChatResponse(new ChatMessage(ChatRole.Assistant,
                [
                    new FunctionCallContent("c-clear", "update_element_fields", new Dictionary<string, object?>
                    {
                        ["elementId"] = gpmId,
                        ["clearExternalUrl"] = true
                    })
                ]));
            },
            (msgs, _) =>
            {
                capturedClearedPayload = msgs.SelectMany(m => m.Contents).OfType<FunctionResultContent>()
                    .FirstOrDefault(r => r.CallId == "c-clear")?.Result?.ToString();
                return new ChatResponse(new ChatMessage(ChatRole.Assistant, "Link wurde gepflegt und wieder entfernt."));
            });

        using var factory = new TestWebApplicationFactory(fakeClient);
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");
        var projectId = await CreateProjectAndImportSampleAsync(alice, "gasportfolio-example.v1.json");

        var thread = (await (await alice.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads",
            new CreateAiChatThreadRequest(AllowMutations: true))).Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;

        var sendResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/chat/threads/{thread.Id}/messages",
            new SendAiChatMessageRequest("Setze den Link für GPM, prüfe ihn und entferne ihn wieder.", AllowMutations: true));
        Assert.Equal(HttpStatusCode.Accepted, sendResp.StatusCode);
        var started = (await sendResp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;

        var finished = await WaitForJobCompletionAsync(alice, projectId, started.JobId);
        Assert.Equal("completed", finished.Status);
        Assert.NotNull(capturedDetailsPayload);
        Assert.Contains("https://wiki.firma.ch/systems/gpm", capturedDetailsPayload);
        Assert.NotNull(capturedInvalidError);
        Assert.Contains("http://", capturedInvalidError);
        Assert.NotNull(capturedClearedPayload);

        var ws = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        var gpm = ws.Elements.Single(e => e.Id == Guid.Parse(gpmId));
        Assert.Null(gpm.ExternalUrl);
    }

    private sealed class FakeAiModelCatalogService : IAiModelCatalogService
    {
        public Task<IReadOnlyList<DiscoveredAiModelDto>> FetchAvailableModelsAsync(
            string provider,
            string apiKey,
            CancellationToken ct)
        {
            IReadOnlyList<DiscoveredAiModelDto> list = provider switch
            {
                AiProviders.OpenAI => [new DiscoveredAiModelDto("gpt-4.1", "GPT-4.1", false), new DiscoveredAiModelDto("o3", "o3", true)],
                AiProviders.Anthropic => [new DiscoveredAiModelDto("claude-sonnet-4-20250514", "Claude Sonnet 4", true)],
                AiProviders.Gemini => [new DiscoveredAiModelDto("gemini-2.5-pro", "Gemini 2.5 Pro", true)],
                _ => Array.Empty<DiscoveredAiModelDto>()
            };
            return Task.FromResult(list);
        }
    }

    internal sealed class ScriptedToolChatClient : IChatClient
    {
        private readonly Queue<Func<IEnumerable<ChatMessage>, ChatOptions?, ChatResponse>> _handlers;

        public ScriptedToolChatClient(params Func<IEnumerable<ChatMessage>, ChatOptions?, ChatResponse>[] handlers)
        {
            _handlers = new Queue<Func<IEnumerable<ChatMessage>, ChatOptions?, ChatResponse>>(handlers);
        }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var handler = _handlers.Count > 0
                ? _handlers.Dequeue()
                : (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant, "Fallback"));
            return Task.FromResult(handler(messages, options));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var resp = await GetResponseAsync(messages, options, cancellationToken);
            foreach (var msg in resp.Messages)
            {
                yield return new ChatResponseUpdate
                {
                    Role = msg.Role,
                    Contents = msg.Contents.ToList()
                };
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null && serviceType == typeof(IChatClient) ? this : null;

        public void Dispose()
        {
        }
    }
}
