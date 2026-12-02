using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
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

        // Advance 15 hours (past the 12-hour access JWT lifetime, simulating overnight browser tab)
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

        // Admin changes Alice's password -> Alice's existing refresh token must fail immediately
        using (var patchPwd = new HttpRequestMessage(HttpMethod.Patch, $"/api/admin/users/{aliceAuth.User.Id}"))
        {
            patchPwd.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.Token);
            patchPwd.Content = JsonContent.Create(new { newPassword = "NewSecurePassword123!" });
            var patchRes = await client.SendAsync(patchPwd);
            Assert.Equal(HttpStatusCode.OK, patchRes.StatusCode);
        }

        var refreshAfterPasswordChange = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest(aliceAuth.RefreshToken!));
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterPasswordChange.StatusCode);

        // Alice logs in with new password, then gets deactivated -> refresh token must fail immediately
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

        var refreshAfterDeactivate = await client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest(aliceNewAuth.RefreshToken!));
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterDeactivate.StatusCode);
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
