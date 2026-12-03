using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using EaTool.Api.Services.Ai;
using EaTool.Api.Services.Email;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class RateLimitingAndAiConcurrencyTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Login_RateLimitedPerAccountAndPerIp_AndResetsAfterWindow()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero));
        var config = new Dictionary<string, string?>
        {
            ["RateLimiting:LoginPerAccountPermitLimit"] = "3",
            ["RateLimiting:LoginPerIpPermitLimit"] = "5",
            ["RateLimiting:LoginWindowSeconds"] = "300"
        };

        await using var factory = new TestWebApplicationFactory(
            timeProviderOverride: clock,
            configurationOverrides: config);
        using var client = factory.CreateClient();

        // 1. Per-account limit blocks brute force against alice@example.com even across distinct proxy IPs
        for (var i = 0; i < 3; i++)
        {
            using var req = CreateJsonPost("/api/auth/login", new LoginRequest("alice@example.com", "WrongPass!"), $"198.51.100.{i + 1}");
            var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }

        using (var blockedAccountReq = CreateJsonPost("/api/auth/login", new LoginRequest("ALICE@example.com", "Demo1234!"), "198.51.100.99"))
        {
            var blocked = await client.SendAsync(blockedAccountReq);
            Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
            Assert.True(blocked.Headers.TryGetValues("Retry-After", out var retryAfterValues));
            Assert.True(int.TryParse(retryAfterValues.Single(), out var retrySeconds) && retrySeconds > 0);
        }

        // Bob from a clean IP is unaffected
        using (var bobOkReq = CreateJsonPost("/api/auth/login", new LoginRequest("bob@example.com", "Demo1234!"), "198.51.100.200"))
        {
            var bobOk = await client.SendAsync(bobOkReq);
            Assert.Equal(HttpStatusCode.OK, bobOk.StatusCode);
        }

        // 2. Per-IP limit blocks password spraying from a single IP without locking out other accounts from clean IPs
        const string sprayIp = "203.0.113.50";
        for (var i = 0; i < 5; i++)
        {
            using var req = CreateJsonPost("/api/auth/login", new LoginRequest($"spray{i}@example.com", "WrongPass!"), sprayIp);
            var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }

        using (var ipBlockedReq = CreateJsonPost("/api/auth/login", new LoginRequest("bob@example.com", "Demo1234!"), sprayIp))
        {
            var ipBlocked = await client.SendAsync(ipBlockedReq);
            Assert.Equal(HttpStatusCode.TooManyRequests, ipBlocked.StatusCode);
            Assert.True(ipBlocked.Headers.Contains("Retry-After"));
        }

        // Because the IP bucket rejected before touching bob's account bucket, bob can still log in from another IP
        using (var bobOtherIpReq = CreateJsonPost("/api/auth/login", new LoginRequest("bob@example.com", "Demo1234!"), "198.51.100.201"))
        {
            var bobOtherIp = await client.SendAsync(bobOtherIpReq);
            Assert.Equal(HttpStatusCode.OK, bobOtherIp.StatusCode);
        }

        // 3. Advancing past the sliding window restores alice@example.com login
        clock.Advance(TimeSpan.FromSeconds(301));
        using var aliceRecoveredReq = CreateJsonPost("/api/auth/login", new LoginRequest("alice@example.com", "Demo1234!"), "198.51.100.99");
        var aliceRecovered = await client.SendAsync(aliceRecoveredReq);
        Assert.Equal(HttpStatusCode.OK, aliceRecovered.StatusCode);
    }

    [Fact]
    public async Task ForwardedHeaders_UntrustedPublicRemoteIp_CannotSpoofXForwardedFor()
    {
        var config = new Dictionary<string, string?>
        {
            ["RateLimiting:LoginPerAccountPermitLimit"] = "20",
            ["RateLimiting:LoginPerIpPermitLimit"] = "3",
            ["RateLimiting:LoginWindowSeconds"] = "300"
        };

        await using var factory = new TestWebApplicationFactory(configurationOverrides: config);
        var publicAttackerIp = IPAddress.Parse("203.0.113.77");

        // Direct connection from an untrusted public IP tries to rotate X-Forwarded-For on every request
        for (var i = 0; i < 3; i++)
        {
            var resp = await factory.Server.SendAsync(ctx =>
            {
                ctx.Connection.RemoteIpAddress = publicAttackerIp;
                ctx.Request.Method = HttpMethod.Post.Method;
                ctx.Request.Path = "/api/auth/login";
                ctx.Request.Headers["X-Forwarded-For"] = $"198.51.100.{i + 1}";
                ctx.Request.ContentType = "application/json";
                var payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new LoginRequest($"attacker{i}@example.com", "WrongPass!")));
                ctx.Request.Body = new MemoryStream(payload);
            });
            Assert.Equal(StatusCodes.Status401Unauthorized, resp.Response.StatusCode);
        }

        var throttled = await factory.Server.SendAsync(ctx =>
        {
            ctx.Connection.RemoteIpAddress = publicAttackerIp;
            ctx.Request.Method = HttpMethod.Post.Method;
            ctx.Request.Path = "/api/auth/login";
            ctx.Request.Headers["X-Forwarded-For"] = "198.51.100.250";
            ctx.Request.ContentType = "application/json";
            var payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new LoginRequest("attacker99@example.com", "WrongPass!")));
            ctx.Request.Body = new MemoryStream(payload);
        });
        Assert.Equal(StatusCodes.Status429TooManyRequests, throttled.Response.StatusCode);
    }

    [Fact]
    public async Task PasswordReset_RateLimitedPerAccountAndPerIp_PreservesValidResetLink_AndPreventsEnumeration()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));
        var config = new Dictionary<string, string?>
        {
            ["RateLimiting:PasswordResetPerAccountPermitLimit"] = "2",
            ["RateLimiting:PasswordResetPerIpPermitLimit"] = "6",
            ["RateLimiting:PasswordResetVerifyPerIpPermitLimit"] = "3",
            ["RateLimiting:PasswordResetWindowSeconds"] = "900"
        };

        await using var factory = new TestWebApplicationFactory(
            timeProviderOverride: clock,
            configurationOverrides: config);
        using var client = factory.CreateClient();

        // 1. Request reset link for alice@example.com and capture the valid token
        using (var req1 = CreateJsonPost("/api/auth/forgot-password", new ForgotPasswordRequest("alice@example.com"), "198.51.100.10"))
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(req1)).StatusCode);
        }

        var token1 = await WaitForLatestResetTokenAsync(factory.MailDropDirectory, "alice@example.com");

        // Second request within limit issues token2
        using (var req2 = CreateJsonPost("/api/auth/forgot-password", new ForgotPasswordRequest("alice@example.com"), "198.51.100.11"))
        {
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(req2)).StatusCode);
        }

        var token2 = await WaitForLatestResetTokenAsync(factory.MailDropDirectory, "alice@example.com", excludeToken: token1);
        var mailCountBeforeThrottle = Directory.GetFiles(factory.MailDropDirectory, "*.json").Length;

        // 3rd request for alice@example.com is blocked with 429 and does NOT invalidate token2 or enqueue extra mail
        using (var req3 = CreateJsonPost("/api/auth/forgot-password", new ForgotPasswordRequest("alice@example.com"), "198.51.100.12"))
        {
            var resp3 = await client.SendAsync(req3);
            Assert.Equal(HttpStatusCode.TooManyRequests, resp3.StatusCode);
            Assert.True(resp3.Headers.Contains("Retry-After"));
        }

        await Task.Delay(250);
        Assert.Equal(mailCountBeforeThrottle, Directory.GetFiles(factory.MailDropDirectory, "*.json").Length);

        // Non-existent account returns identical 200 OK up to limit, then identical 429 (no account enumeration)
        for (var i = 0; i < 2; i++)
        {
            using var unknownReq = CreateJsonPost("/api/auth/forgot-password", new ForgotPasswordRequest("nobody@example.com"), $"198.51.100.{20 + i}");
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(unknownReq)).StatusCode);
        }
        using (var unknownBlockedReq = CreateJsonPost("/api/auth/forgot-password", new ForgotPasswordRequest("nobody@example.com"), "198.51.100.25"))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(unknownBlockedReq)).StatusCode);
        }

        // Legitimate token2 MUST still inspect and complete the password reset!
        using (var inspectReq = CreateJsonPost("/api/auth/reset-password/inspect", new InspectTokenRequest(token2), "198.51.100.30"))
        {
            var inspectResp = await client.SendAsync(inspectReq);
            Assert.Equal(HttpStatusCode.OK, inspectResp.StatusCode);
        }

        using (var resetReq = CreateJsonPost("/api/auth/reset-password", new ResetPasswordRequest(token2, "BrandNewPass123!"), "198.51.100.30"))
        {
            var resetResp = await client.SendAsync(resetReq);
            Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);
        }

        // Verification endpoint per-IP limit (limit 3, already used 2 from 198.51.100.30 -> 3rd ok/not-found, 4th 429)
        using (var verify3 = CreateJsonPost("/api/auth/reset-password/inspect", new InspectTokenRequest("bogus"), "198.51.100.30"))
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(verify3)).StatusCode);
        }
        using (var verify4 = CreateJsonPost("/api/auth/reset-password/inspect", new InspectTokenRequest("bogus"), "198.51.100.30"))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(verify4)).StatusCode);
        }
    }

    [Fact]
    public async Task AiJobs_CappedPerUserAcrossChatDiagramLayoutAndBriefing_WithoutOrphanMessages()
    {
        var blockingClient = new BlockingChatClient();
        var config = new Dictionary<string, string?>
        {
            ["Ai:MaxConcurrentJobsPerUser"] = "2",
            ["Ai:MaxConcurrentJobsPerTenant"] = "6"
        };

        await using var factory = new TestWebApplicationFactory(
            chatClientOverride: blockingClient,
            configurationOverrides: config);

        var (alice, _) = await AiModelChatTests.LoginAsync(factory, "alice@example.com", "Demo1234!");
        var (bob, _) = await AiModelChatTests.LoginAsync(factory, "bob@example.com", "Demo1234!");
        var projectId = await AiModelChatTests.CreateProjectAndImportSampleAsync(alice, "gasportfolio-example.v1.json");

        var aliceThread = (await (await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/chat/threads",
            new CreateAiChatThreadRequest())).Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;

        // 1. Alice starts Job 1 (chat)
        var chatResp1 = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/chat/threads/{aliceThread.Id}/messages",
            new SendAiChatMessageRequest("Erste parallele Frage"));
        Assert.Equal(HttpStatusCode.Accepted, chatResp1.StatusCode);
        var chatJob1 = (await chatResp1.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;

        // 2. Alice starts Job 2 (diagram background job) -> fills Alice's cap of 2
        var diagramResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/generate-diagram/jobs",
            new GenerateAiDiagramRequest("Erzeuge eine Sicht", "createView", ModelNotations.ArchiMate));
        Assert.Equal(HttpStatusCode.Accepted, diagramResp.StatusCode);
        var diagramJob = (await diagramResp.Content.ReadFromJsonAsync<AiDiagramJobStatusResponse>(JsonOptions))!;

        await blockingClient.WaitUntilEnteredCountAsync(2);

        // 3. Alice's 3rd concurrent AI request is rejected with 429 across all AI endpoints
        var chatRejected = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/chat/threads/{aliceThread.Id}/messages",
            new SendAiChatMessageRequest("Darf nicht gespeichert werden"));
        Assert.Equal(HttpStatusCode.TooManyRequests, chatRejected.StatusCode);
        var chatRejectedBody = await chatRejected.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
        Assert.Contains("maximale Anzahl paralleler KI-Aufträge", chatRejectedBody.GetProperty("message").GetString());

        // Verify rejected chat request did NOT persist an orphaned user message
        var threadDetailAfterReject = (await alice.GetFromJsonAsync<AiChatThreadDetailDto>(
            $"/api/projects/{projectId}/ai/chat/threads/{aliceThread.Id}", JsonOptions))!;
        Assert.Single(threadDetailAfterReject.Messages);
        Assert.Equal("Erste parallele Frage", threadDetailAfterReject.Messages[0].Content);

        var layoutRejected = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/optimize-layout/jobs",
            new OptimizeAiLayoutRequest(
                "ArchiMateApplication",
                "Test View",
                [new AiLayoutNodeInput("n1", "ArchiMate_ApplicationComponent", "GPM")],
                Array.Empty<AiLayoutEdgeInput>()));
        Assert.Equal(HttpStatusCode.TooManyRequests, layoutRejected.StatusCode);

        var briefingRejected = await alice.PostAsJsonAsync("/api/me/dashboard/briefing", new DashboardFilterRequest());
        Assert.Equal(HttpStatusCode.TooManyRequests, briefingRejected.StatusCode);

        // 4. Bob in the same tenant can still start his own AI job
        var bobThread = (await (await bob.PostAsJsonAsync(
            "/api/me/ai/chat/threads",
            new CreateAiChatThreadRequest())).Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;
        var bobJobResp = await bob.PostAsJsonAsync(
            $"/api/me/ai/chat/threads/{bobThread.Id}/messages",
            new SendAiChatMessageRequest("Bob startet parallel"));
        Assert.Equal(HttpStatusCode.Accepted, bobJobResp.StatusCode);
        var bobJob = (await bobJobResp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;

        // 5. Cancelling Alice's diagram job frees her slot once it reaches terminal state
        Assert.Equal(HttpStatusCode.NoContent,
            (await alice.DeleteAsync($"/api/projects/{projectId}/ai/generate-diagram/jobs/{diagramJob.JobId}")).StatusCode);
        await WaitForDiagramJobTerminalAsync(alice, projectId, diagramJob.JobId);

        var layoutAllowedNow = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/optimize-layout/jobs",
            new OptimizeAiLayoutRequest(
                "ArchiMateApplication",
                "Test View",
                [new AiLayoutNodeInput("n1", "ArchiMate_ApplicationComponent", "GPM")],
                Array.Empty<AiLayoutEdgeInput>()));
        Assert.Equal(HttpStatusCode.Accepted, layoutAllowedNow.StatusCode);

        // Release remaining blocking calls for clean shutdown
        blockingClient.ReleaseAll();
        await WaitForChatJobTerminalAsync(alice, $"/api/projects/{projectId}/ai/chat/jobs/{chatJob1.JobId}");
        await WaitForChatJobTerminalAsync(bob, $"/api/me/ai/chat/jobs/{bobJob.JobId}");
    }

    [Fact]
    public async Task AiJobs_CappedPerTenantAcrossUsers_AndIsolatedAcrossTenants()
    {
        var blockingClient = new BlockingChatClient();
        var config = new Dictionary<string, string?>
        {
            ["Ai:MaxConcurrentJobsPerUser"] = "3",
            ["Ai:MaxConcurrentJobsPerTenant"] = "2"
        };

        await using var factory = new TestWebApplicationFactory(
            chatClientOverride: blockingClient,
            configurationOverrides: config);

        var (admin, _) = await AiModelChatTests.LoginAsync(factory, "admin@example.com", "Admin1234!");
        var (alice, aliceAuth) = await AiModelChatTests.LoginAsync(factory, "alice@example.com", "Demo1234!");
        var (bob, _) = await AiModelChatTests.LoginAsync(factory, "bob@example.com", "Demo1234!");

        // Create second tenant for Alice
        var createTenantResp = await admin.PostAsJsonAsync("/api/tenants",
            new { name = "Mandant B", administratorUserId = aliceAuth.User.Id });
        createTenantResp.EnsureSuccessStatusCode();
        var tenantB = (await createTenantResp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();

        var aliceThreadA = await CreateTenantThreadAsync(alice, Tenant.InitialTenantId);
        var bobThreadA = await CreateTenantThreadAsync(bob, Tenant.InitialTenantId);
        var aliceThreadB = await CreateTenantThreadAsync(alice, tenantB);

        // 2 jobs in InitialTenantId (Alice + Bob) reach the per-tenant cap of 2
        var jobA1Resp = await SendTenantMessageAsync(alice, Tenant.InitialTenantId, aliceThreadA, "Mandant A - 1");
        Assert.Equal(HttpStatusCode.Accepted, jobA1Resp.StatusCode);
        var jobA1 = (await jobA1Resp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;

        var jobA2Resp = await SendTenantMessageAsync(bob, Tenant.InitialTenantId, bobThreadA, "Mandant A - 2");
        Assert.Equal(HttpStatusCode.Accepted, jobA2Resp.StatusCode);
        var jobA2 = (await jobA2Resp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;

        await blockingClient.WaitUntilEnteredCountAsync(2);

        // 3rd job in InitialTenantId is rejected by the tenant cap even though Alice only has 1 job
        var jobA3Rejected = await SendTenantMessageAsync(alice, Tenant.InitialTenantId, aliceThreadA, "Mandant A - 3");
        Assert.Equal(HttpStatusCode.TooManyRequests, jobA3Rejected.StatusCode);
        var rejectedJson = await jobA3Rejected.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
        Assert.Contains("In diesem Mandanten läuft bereits die maximale Anzahl paralleler KI-Aufträge", rejectedJson.GetProperty("message").GetString());

        // Alice can still start a job in Mandant B (independent tenant budget)
        var jobB1Resp = await SendTenantMessageAsync(alice, tenantB, aliceThreadB, "Mandant B - 1");
        Assert.Equal(HttpStatusCode.Accepted, jobB1Resp.StatusCode);
        var jobB1 = (await jobB1Resp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;

        blockingClient.ReleaseAll();
        await WaitForChatJobTerminalAsync(alice, $"/api/me/ai/chat/jobs/{jobA1.JobId}", Tenant.InitialTenantId);
        await WaitForChatJobTerminalAsync(bob, $"/api/me/ai/chat/jobs/{jobA2.JobId}", Tenant.InitialTenantId);
        await WaitForChatJobTerminalAsync(alice, $"/api/me/ai/chat/jobs/{jobB1.JobId}", tenantB);
    }

    [Fact]
    public async Task ChatDiagramTool_WithMaxConcurrentJobsPerUserOne_DoesNotSelfDeadlockOrDoubleCount()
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

        var fakeClient = new AiModelChatTests.ScriptedToolChatClient(
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("call-diag-1", "propose_new_diagram_view", new Dictionary<string, object?>
                {
                    ["prompt"] = "Erstelle eine ArchiMate-Applikationssicht mit GPM und einem neuen Kundenportal",
                    ["notation"] = "ArchiMate",
                    ["viewType"] = "ArchiMateApplication"
                })
            ])),
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant, diagramJson)),
            (_, _) => new ChatResponse(new ChatMessage(ChatRole.Assistant, "Vorschau bereit.")));

        var config = new Dictionary<string, string?>
        {
            ["Ai:MaxConcurrentJobsPerUser"] = "1",
            ["Ai:MaxConcurrentJobsPerTenant"] = "1"
        };

        await using var factory = new TestWebApplicationFactory(
            chatClientOverride: fakeClient,
            configurationOverrides: config);

        var (alice, _) = await AiModelChatTests.LoginAsync(factory, "alice@example.com", "Demo1234!");
        var projectId = await AiModelChatTests.CreateProjectAndImportSampleAsync(alice, "gasportfolio-example.v1.json");

        var thread = (await (await alice.PostAsJsonAsync($"/api/projects/{projectId}/ai/chat/threads",
            new CreateAiChatThreadRequest(AllowMutations: true))).Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!;

        var sendResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/ai/chat/threads/{thread.Id}/messages",
            new SendAiChatMessageRequest(
                Message: "Erstelle eine neue View mit GPM und Kundenportal",
                AllowMutations: true));
        Assert.Equal(HttpStatusCode.Accepted, sendResp.StatusCode);
        var started = (await sendResp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;

        var finished = await WaitForChatJobTerminalAsync(alice, $"/api/projects/{projectId}/ai/chat/jobs/{started.JobId}");
        Assert.Equal("completed", finished.Status);
        Assert.NotNull(finished.StagedDiagramDraft);
    }

    private static HttpRequestMessage CreateJsonPost<T>(string path, T body, string forwardedForIp)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body)
        };
        req.Headers.Add("X-Forwarded-For", forwardedForIp);
        return req;
    }

    private static async Task<Guid> CreateTenantThreadAsync(HttpClient client, Guid tenantId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/me/ai/chat/threads")
        {
            Content = JsonContent.Create(new CreateAiChatThreadRequest())
        };
        req.Headers.Add("X-Tenant-Id", tenantId.ToString());
        var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<AiChatThreadDetailDto>(JsonOptions))!.Id;
    }

    private static async Task<HttpResponseMessage> SendTenantMessageAsync(
        HttpClient client,
        Guid tenantId,
        Guid threadId,
        string message)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/me/ai/chat/threads/{threadId}/messages")
        {
            Content = JsonContent.Create(new SendAiChatMessageRequest(message))
        };
        req.Headers.Add("X-Tenant-Id", tenantId.ToString());
        return await client.SendAsync(req);
    }

    private static async Task<AiChatJobStatusResponse> WaitForChatJobTerminalAsync(
        HttpClient client,
        string jobUrl,
        Guid? tenantId = null)
    {
        for (var i = 0; i < 100; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, jobUrl);
            if (tenantId.HasValue)
            {
                req.Headers.Add("X-Tenant-Id", tenantId.Value.ToString());
            }
            var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var status = (await resp.Content.ReadFromJsonAsync<AiChatJobStatusResponse>(JsonOptions))!;
            if (status.Status is "completed" or "failed" or "cancelled")
            {
                return status;
            }
            await Task.Delay(30);
        }

        throw new TimeoutException($"AI chat job at {jobUrl} did not finish in time.");
    }

    private static async Task<AiDiagramJobStatusResponse> WaitForDiagramJobTerminalAsync(
        HttpClient client,
        Guid projectId,
        Guid jobId)
    {
        for (var i = 0; i < 100; i++)
        {
            var resp = await client.GetAsync($"/api/projects/{projectId}/ai/generate-diagram/jobs/{jobId}");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var status = (await resp.Content.ReadFromJsonAsync<AiDiagramJobStatusResponse>(JsonOptions))!;
            if (status.Status is "completed" or "failed" or "cancelled")
            {
                return status;
            }
            await Task.Delay(30);
        }

        throw new TimeoutException($"AI diagram job {jobId} did not finish in time.");
    }

    private static async Task<string> WaitForLatestResetTokenAsync(
        string directory,
        string recipientEmail,
        string? excludeToken = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            foreach (var jsonPath in Directory.GetFiles(directory, "*.json").OrderByDescending(File.GetCreationTimeUtc))
            {
                try
                {
                    var text = await File.ReadAllTextAsync(jsonPath);
                    var record = JsonSerializer.Deserialize<WrittenEmailFileRecord>(text, JsonOptions);
                    if (record is not null &&
                        string.Equals(record.ToEmail, recipientEmail, StringComparison.OrdinalIgnoreCase) &&
                        record.TextBody.Contains("reset-password#token=", StringComparison.OrdinalIgnoreCase))
                    {
                        var match = Regex.Match(record.TextBody, @"reset-password#token=([^\s""<>]+)");
                        if (match.Success)
                        {
                            var token = Uri.UnescapeDataString(match.Groups[1].Value);
                            if (!string.Equals(token, excludeToken, StringComparison.Ordinal))
                            {
                                return token;
                            }
                        }
                    }
                }
                catch (IOException)
                {
                }
            }

            await Task.Delay(50);
        }

        throw new TimeoutException($"Timed out waiting for password reset email for '{recipientEmail}'.");
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public MutableTimeProvider(DateTimeOffset initialUtcNow) => _utcNow = initialUtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed class BlockingChatClient : IChatClient
    {
        private readonly object _sync = new();
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _enteredCount;
        private int _targetCount;
        private TaskCompletionSource? _targetWaiter;

        public Task WaitUntilEnteredCountAsync(int expectedCount)
        {
            lock (_sync)
            {
                if (_enteredCount >= expectedCount)
                {
                    return Task.CompletedTask;
                }

                _targetCount = expectedCount;
                _targetWaiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                return _targetWaiter.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }

        public void ReleaseAll() => _release.TrySetResult();

        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                _enteredCount++;
                if (_targetWaiter is not null && _enteredCount >= _targetCount)
                {
                    _targetWaiter.TrySetResult();
                }
            }

            await _release.Task.WaitAsync(cancellationToken);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "Fertig."));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var resp = await GetResponseAsync(messages, options, cancellationToken);
            foreach (var msg in resp.Messages)
            {
                yield return new ChatResponseUpdate { Role = msg.Role, Contents = msg.Contents.ToList() };
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null && serviceType == typeof(IChatClient) ? this : null;

        public void Dispose()
        {
        }
    }
}
