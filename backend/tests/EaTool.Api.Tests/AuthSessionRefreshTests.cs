using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using EaTool.Api.Services.Email;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class AuthSessionRefreshTests
{
    [Fact]
    public async Task ExpiredAccessToken_CanBeRefreshedAfterOvernightIdle_AndRefreshTokenSlides()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero));
        await using var factory = new TestWebApplicationFactory(timeProviderOverride: clock);
        using var client = factory.CreateClient();

        var loginRes = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("alice@example.com", "Demo1234!"));
        Assert.Equal(HttpStatusCode.OK, loginRes.StatusCode);

        var initialAuth = await loginRes.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(initialAuth);
        Assert.False(string.IsNullOrWhiteSpace(initialAuth.Token));
        Assert.False(string.IsNullOrWhiteSpace(initialAuth.RefreshToken));

        // Initially valid
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", initialAuth.Token);
            var meOk = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, meOk.StatusCode);
        }

        // Advance 15 hours (past the 60-minute access JWT lifetime, simulating overnight browser tab)
        clock.Advance(TimeSpan.FromHours(15));

        using (var expiredReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me"))
        {
            expiredReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", initialAuth.Token);
            var meExpired = await client.SendAsync(expiredReq);
            Assert.Equal(HttpStatusCode.Unauthorized, meExpired.StatusCode);
        }

        // Refresh succeeds without re-entering credentials
        var refreshRes = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(initialAuth.RefreshToken!));
        Assert.Equal(HttpStatusCode.OK, refreshRes.StatusCode);

        var refreshedAuth = await refreshRes.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(refreshedAuth);
        Assert.NotEqual(initialAuth.Token, refreshedAuth.Token);
        Assert.False(string.IsNullOrWhiteSpace(refreshedAuth.RefreshToken));

        using (var freshReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me"))
        {
            freshReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", refreshedAuth.Token);
            var meRefreshed = await client.SendAsync(freshReq);
            Assert.Equal(HttpStatusCode.OK, meRefreshed.StatusCode);
        }

        // Advance another 14.5 days: initial refresh token expired, but the rotated refresh token still works (sliding window)
        clock.Advance(TimeSpan.FromDays(13.5));

        var oldRefreshAttempt = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(initialAuth.RefreshToken!));
        Assert.Equal(HttpStatusCode.Unauthorized, oldRefreshAttempt.StatusCode);

        var slidingRefreshAttempt = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(refreshedAuth.RefreshToken!));
        Assert.Equal(HttpStatusCode.OK, slidingRefreshAttempt.StatusCode);
    }

    [Fact]
    public async Task TokenIsolation_RefreshTokenRejectedAsBearer_AndAccessTokenRejectedAsRefresh()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        await using var factory = new TestWebApplicationFactory(timeProviderOverride: clock);
        using var client = factory.CreateClient();

        var loginRes = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("alice@example.com", "Demo1234!"));
        var auth = await loginRes.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(auth);

        // Refresh token must NOT authenticate API calls
        using (var bearerWithRefresh = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me"))
        {
            bearerWithRefresh.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.RefreshToken);
            var res = await client.SendAsync(bearerWithRefresh);
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        }

        // Access token must NOT be accepted on /api/auth/refresh
        var refreshWithAccess = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(auth.Token));
        Assert.Equal(HttpStatusCode.Unauthorized, refreshWithAccess.StatusCode);
    }

    [Fact]
    public async Task RefreshToken_InvalidatedImmediately_WhenPasswordChangesOrUserDeactivated()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        await using var factory = new TestWebApplicationFactory(timeProviderOverride: clock);
        using var client = factory.CreateClient();

        var adminLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin@example.com", "Admin1234!"));
        var adminAuth = await adminLogin.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(adminAuth);

        var aliceLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("alice@example.com", "Demo1234!"));
        var aliceAuth = await aliceLogin.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(aliceAuth);

        // Admin changes Alice's password -> Alice's existing access JWT and refresh token must fail immediately
        using (var patchPwd = new HttpRequestMessage(HttpMethod.Patch, $"/api/admin/users/{aliceAuth.User.Id}"))
        {
            patchPwd.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.Token);
            patchPwd.Content = JsonContent.Create(new { newPassword = "NewSecurePassword123!" });
            var patchRes = await client.SendAsync(patchPwd);
            Assert.Equal(HttpStatusCode.OK, patchRes.StatusCode);
        }

        using (var accessAfterPasswordChange = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me"))
        {
            accessAfterPasswordChange.Headers.Authorization = new AuthenticationHeaderValue("Bearer", aliceAuth.Token);
            var meRes = await client.SendAsync(accessAfterPasswordChange);
            Assert.Equal(HttpStatusCode.Unauthorized, meRes.StatusCode);
        }

        var refreshAfterPasswordChange = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest(aliceAuth.RefreshToken!));
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterPasswordChange.StatusCode);

        // Alice logs in with new password, then gets deactivated -> access JWT and refresh token must fail immediately
        var aliceRelogin = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("alice@example.com", "NewSecurePassword123!"));
        var aliceNewAuth = await aliceRelogin.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(aliceNewAuth);

        using (var deactivateReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/admin/users/{aliceNewAuth.User.Id}"))
        {
            deactivateReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.Token);
            deactivateReq.Content = JsonContent.Create(new { isActive = false });
            var patchRes = await client.SendAsync(deactivateReq);
            Assert.Equal(HttpStatusCode.OK, patchRes.StatusCode);
        }

        using (var accessAfterDeactivate = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me"))
        {
            accessAfterDeactivate.Headers.Authorization = new AuthenticationHeaderValue("Bearer", aliceNewAuth.Token);
            var meRes = await client.SendAsync(accessAfterDeactivate);
            Assert.Equal(HttpStatusCode.Unauthorized, meRes.StatusCode);
        }

        var refreshAfterDeactivate = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest(aliceNewAuth.RefreshToken!));
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterDeactivate.StatusCode);
    }

    [Fact]
    public async Task Logout_RevokesCopiedAccessAndRefreshTokensImmediately_WhileOtherSessionsRemainValid()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        await using var factory = new TestWebApplicationFactory(timeProviderOverride: clock);
        using var client = factory.CreateClient();

        // Two independent sessions for the same user (e.g., two browser tabs)
        var login1 = await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("alice@example.com", "Demo1234!")))
            .Content.ReadFromJsonAsync<AuthResponse>();
        var login2 = await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("alice@example.com", "Demo1234!")))
            .Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(login1);
        Assert.NotNull(login2);

        // Unauthenticated logout with no token fails
        var anonLogout = await client.PostAsync("/api/auth/logout", content: null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonLogout.StatusCode);

        // Logout session 1 using Bearer + RefreshToken
        using (var logoutReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout"))
        {
            logoutReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login1.Token);
            logoutReq.Content = JsonContent.Create(new LogoutRequest(login1.RefreshToken));
            var logoutRes = await client.SendAsync(logoutReq);
            Assert.Equal(HttpStatusCode.NoContent, logoutRes.StatusCode);
        }

        // Copied access JWT from session 1 is immediately rejected
        using (var copiedAccessReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me"))
        {
            copiedAccessReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login1.Token);
            var meRes = await client.SendAsync(copiedAccessReq);
            Assert.Equal(HttpStatusCode.Unauthorized, meRes.StatusCode);
        }

        // Copied refresh token from session 1 is immediately rejected
        var copiedRefreshRes = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(login1.RefreshToken!));
        Assert.Equal(HttpStatusCode.Unauthorized, copiedRefreshRes.StatusCode);

        // Independent session 2 remains fully valid
        using (var session2Req = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me"))
        {
            session2Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login2.Token);
            var meRes = await client.SendAsync(session2Req);
            Assert.Equal(HttpStatusCode.OK, meRes.StatusCode);
        }

        // Session 3 logs in, access token expires overnight, logout via refresh token still revokes the session
        var login3 = await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("alice@example.com", "Demo1234!")))
            .Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(login3);

        clock.Advance(TimeSpan.FromHours(15));

        using (var expiredLogoutReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout"))
        {
            expiredLogoutReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login3.Token);
            expiredLogoutReq.Content = JsonContent.Create(new LogoutRequest(login3.RefreshToken));
            var logoutRes = await client.SendAsync(expiredLogoutReq);
            Assert.Equal(HttpStatusCode.NoContent, logoutRes.StatusCode);
        }

        var refreshAfterExpiredLogout = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(login3.RefreshToken!));
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterExpiredLogout.StatusCode);
    }

    [Fact]
    public async Task RefreshTokenRotation_InvalidatesConsumedRefreshTokenImmediately()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        await using var factory = new TestWebApplicationFactory(timeProviderOverride: clock);
        using var client = factory.CreateClient();

        var initial = await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("alice@example.com", "Demo1234!")))
            .Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(initial);

        var refreshRes = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(initial.RefreshToken!));
        Assert.Equal(HttpStatusCode.OK, refreshRes.StatusCode);
        var rotated = await refreshRes.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(rotated);
        Assert.NotEqual(initial.RefreshToken, rotated.RefreshToken);

        // Replaying the consumed refresh token immediately (even within the same second) must fail
        var replayRes = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(initial.RefreshToken!));
        Assert.Equal(HttpStatusCode.Unauthorized, replayRes.StatusCode);

        // The rotated session's access token and refresh token remain usable
        using (var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me"))
        {
            meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rotated.Token);
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(meReq)).StatusCode);
        }

        var nextRefreshRes = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(rotated.RefreshToken!));
        Assert.Equal(HttpStatusCode.OK, nextRefreshRes.StatusCode);
    }

    [Fact]
    public async Task PasswordReset_InvalidatesExistingAccessAndRefreshTokensImmediately()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        await using var factory = new TestWebApplicationFactory(timeProviderOverride: clock);
        using var client = factory.CreateClient();

        var aliceAuth = await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("alice@example.com", "Demo1234!")))
            .Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(aliceAuth);

        var forgotRes = await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest("alice@example.com"));
        Assert.Equal(HttpStatusCode.OK, forgotRes.StatusCode);

        var resetToken = await WaitForResetTokenAsync(factory.MailDropDirectory, "alice@example.com");
        var resetRes = await client.PostAsJsonAsync("/api/auth/reset-password", new ResetPasswordRequest(resetToken, "ResetPassword123!"));
        Assert.Equal(HttpStatusCode.OK, resetRes.StatusCode);

        using (var meAfterReset = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me"))
        {
            meAfterReset.Headers.Authorization = new AuthenticationHeaderValue("Bearer", aliceAuth.Token);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(meAfterReset)).StatusCode);
        }

        var refreshAfterReset = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(aliceAuth.RefreshToken!));
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterReset.StatusCode);
    }

    [Fact]
    public async Task DefaultAccessTokenExpiresAfter60Minutes_AndHubTicketIsSingleUseAndRejectsRawJwtInQuery()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        await using var factory = new TestWebApplicationFactory(timeProviderOverride: clock);
        using var client = factory.CreateClient();

        // Anonymous request to /api/auth/hub-ticket is rejected
        var anonTicket = await client.PostAsync("/api/auth/hub-ticket", content: null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonTicket.StatusCode);

        var loginRes = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("alice@example.com", "Demo1234!"));
        Assert.Equal(HttpStatusCode.OK, loginRes.StatusCode);
        var auth = (await loginRes.Content.ReadFromJsonAsync<AuthResponse>())!;

        // 1. Default access JWT lifetime is 60 minutes (plus 1-minute ClockSkew)
        clock.Advance(TimeSpan.FromMinutes(55));
        using (var stillValidReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me"))
        {
            stillValidReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(stillValidReq)).StatusCode);
        }

        clock.Advance(TimeSpan.FromMinutes(7)); // total +62 min -> past 60 min + 1 min skew
        using (var expiredReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me"))
        {
            expiredReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(expiredReq)).StatusCode);
        }

        // Refresh to obtain a fresh access JWT
        var refreshed = (await (await client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(auth.RefreshToken!)))
            .Content.ReadFromJsonAsync<AuthResponse>())!;

        // 2. Raw session JWT passed in ?access_token= on /hubs/collaboration must be rejected
        var rawJwtQueryResp = await client.PostAsync(
            $"/hubs/collaboration/negotiate?negotiateVersion=1&access_token={Uri.EscapeDataString(refreshed.Token)}",
            content: null);
        Assert.Equal(HttpStatusCode.Unauthorized, rawJwtQueryResp.StatusCode);

        // 3. Issue a hub ticket via Bearer header
        HubTicketResponse ticket1;
        using (var ticketReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/hub-ticket"))
        {
            ticketReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", refreshed.Token);
            var ticketResp = await client.SendAsync(ticketReq);
            Assert.Equal(HttpStatusCode.OK, ticketResp.StatusCode);
            Assert.Contains("no-store", ticketResp.Headers.CacheControl?.ToString() ?? string.Empty);
            ticket1 = (await ticketResp.Content.ReadFromJsonAsync<HubTicketResponse>())!;
            Assert.StartsWith("wst_", ticket1.Ticket);
        }

        // Negotiate with ticket in Authorization header succeeds without consuming the single-use query allowance
        using (var headerNegReq = new HttpRequestMessage(HttpMethod.Post, "/hubs/collaboration/negotiate?negotiateVersion=1"))
        {
            headerNegReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ticket1.Ticket);
            var headerNegResp = await client.SendAsync(headerNegReq);
            Assert.Equal(HttpStatusCode.OK, headerNegResp.StatusCode);
        }

        // Query usage succeeds ONCE...
        var firstQueryResp = await client.PostAsync(
            $"/hubs/collaboration/negotiate?negotiateVersion=1&access_token={Uri.EscapeDataString(ticket1.Ticket)}",
            content: null);
        Assert.Equal(HttpStatusCode.OK, firstQueryResp.StatusCode);

        // ...and immediate replay of the same ticket in query fails with 401 Unauthorized
        var replayQueryResp = await client.PostAsync(
            $"/hubs/collaboration/negotiate?negotiateVersion=1&access_token={Uri.EscapeDataString(ticket1.Ticket)}",
            content: null);
        Assert.Equal(HttpStatusCode.Unauthorized, replayQueryResp.StatusCode);

        // 4. Issue a second ticket and let it expire (> 30s) -> rejected in both header and query
        HubTicketResponse ticket2;
        using (var ticketReq2 = new HttpRequestMessage(HttpMethod.Post, "/api/auth/hub-ticket"))
        {
            ticketReq2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", refreshed.Token);
            ticket2 = (await (await client.SendAsync(ticketReq2)).Content.ReadFromJsonAsync<HubTicketResponse>())!;
        }

        clock.Advance(TimeSpan.FromSeconds(35));

        using (var expiredHeaderNeg = new HttpRequestMessage(HttpMethod.Post, "/hubs/collaboration/negotiate?negotiateVersion=1"))
        {
            expiredHeaderNeg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ticket2.Ticket);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(expiredHeaderNeg)).StatusCode);
        }

        var expiredQueryNeg = await client.PostAsync(
            $"/hubs/collaboration/negotiate?negotiateVersion=1&access_token={Uri.EscapeDataString(ticket2.Ticket)}",
            content: null);
        Assert.Equal(HttpStatusCode.Unauthorized, expiredQueryNeg.StatusCode);
    }

    private static async Task<string> WaitForResetTokenAsync(string directory, string recipientEmail)
    {
        var jsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            foreach (var jsonPath in Directory.GetFiles(directory, "*.json"))
            {
                try
                {
                    var text = await File.ReadAllTextAsync(jsonPath);
                    var record = JsonSerializer.Deserialize<WrittenEmailFileRecord>(text, jsonOptions);
                    if (record is not null &&
                        string.Equals(record.ToEmail, recipientEmail, StringComparison.OrdinalIgnoreCase) &&
                        record.TextBody.Contains("reset-password#token=", StringComparison.OrdinalIgnoreCase))
                    {
                        var match = Regex.Match(record.TextBody, @"reset-password#token=([^\s""<>]+)");
                        if (match.Success)
                        {
                            return Uri.UnescapeDataString(match.Groups[1].Value);
                        }
                    }
                }
                catch (IOException)
                {
                    // File might still be flushing
                }
            }

            await Task.Delay(100);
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

    [Fact]
    public async Task AiAudience_DefaultsToEnterpriseArchitect_AndCanBeChanged()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        var auth = (await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("alice@example.com", "Demo1234!")))
            .Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);

        Assert.Equal(AiAudiences.EnterpriseArchitect, auth.User.AiAudience);

        var put = await client.PutAsJsonAsync("/api/auth/preferences", new UpdateMyPreferencesRequest(AiAudiences.Executive));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Equal(AiAudiences.Executive, (await put.Content.ReadFromJsonAsync<UserDto>())!.AiAudience);

        var me = (await client.GetFromJsonAsync<UserDto>("/api/auth/me"))!;
        Assert.Equal(AiAudiences.Executive, me.AiAudience);

        var invalid = await client.PutAsJsonAsync("/api/auth/preferences", new UpdateMyPreferencesRequest("CEO"));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(AiAudiences.Executive, (await client.GetFromJsonAsync<UserDto>("/api/auth/me"))!.AiAudience);
    }

    [Fact]
    public async Task AiAudience_Preferences_RequireAuthentication()
    {
        await using var factory = new TestWebApplicationFactory();
        using var anon = factory.CreateClient();

        var res = await anon.PutAsJsonAsync("/api/auth/preferences", new UpdateMyPreferencesRequest(AiAudiences.Business));

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }
}
