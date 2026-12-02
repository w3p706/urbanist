using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using EaTool.Api.Services.Dashboard;
using Microsoft.Extensions.AI;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class TenantDashboardTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class StubChatClient(string answer) : IChatClient
    {
        public string LastPrompt { get; private set; } = string.Empty;
        public ChatOptions? LastOptions { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            LastPrompt = string.Join("\n", messages.Select(m => m.Text));
            LastOptions = options;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, answer)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null && serviceType == typeof(IChatClient) ? this : null;

        public void Dispose()
        {
        }
    }

    private static async Task<(HttpClient Client, AuthResponse Auth)> LoginAsync(
        TestWebApplicationFactory factory, string email, string password)
    {
        var client = factory.CreateClient();
        var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        resp.EnsureSuccessStatusCode();
        var auth = (await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return (client, auth);
    }

    private sealed record Workspace(Guid Id, Guid PackageId, Guid RootId, Guid AppId);

    private sealed record Fixture(
        Guid TeamA,
        Guid TeamB,
        HttpClient AEditor,
        AuthResponse AEditorAuth,
        HttpClient AViewer,
        HttpClient BEditor,
        Workspace PrivateA,
        Workspace SharedA,
        Workspace WsB);

    private static async Task<ModelElementDto> CreateElementAsync(HttpClient client, Guid projectId, Guid packageId, string type, string title)
    {
        var resp = await client.PostAsJsonAsync($"/api/projects/{projectId}/elements", new CreateElementRequest(packageId, type, title));
        Assert.True(resp.IsSuccessStatusCode, await resp.Content.ReadAsStringAsync());
        return (await resp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
    }

    private static async Task<Workspace> CreateWorkspaceAsync(HttpClient client, Guid teamId, string name, string appTitle)
    {
        var project = (await (await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest(name, "Dashboard-Test", teamId))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await client.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("EA", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await client.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Applikationen"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var app = await CreateElementAsync(client, project.Id, pkg.Id, ElementTypes.ArchiMateApplicationComponent, appTitle);
        return new Workspace(project.Id, pkg.Id, root.Id, app.Id);
    }

    private static async Task<Fixture> SetupAsync(TestWebApplicationFactory factory)
    {
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");
        var teamA = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Dash Team A", "A"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamB = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Dash Team B", "B"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("d.aeditor@example.com", "Anna Editor", "Password123!", false, teamA.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("d.aviewer@example.com", "Aaron Viewer", "Password123!", false, teamA.Id, TeamRoles.Viewer));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("d.beditor@example.com", "Bruno Editor", "Password123!", false, teamB.Id, TeamRoles.Editor));

        var (aEditor, aAuth) = await LoginAsync(factory, "d.aeditor@example.com", "Password123!");
        var (aViewer, _) = await LoginAsync(factory, "d.aviewer@example.com", "Password123!");
        var (bEditor, _) = await LoginAsync(factory, "d.beditor@example.com", "Password123!");

        var privateA = await CreateWorkspaceAsync(aEditor, teamA.Id, "Dash-Privat-A", "CRM Classic");
        var sharedA = await CreateWorkspaceAsync(aEditor, teamA.Id, "Dash-Geteilt-A", "ERP Core");
        var wsB = await CreateWorkspaceAsync(bEditor, teamB.Id, "Dash-Team-B", "HR Suite");

        (await aEditor.PutAsJsonAsync($"/api/projects/{sharedA.Id}/shares/{teamB.Id}",
            new UpsertProjectTeamShareRequest(TeamRoles.Viewer))).EnsureSuccessStatusCode();

        return new Fixture(teamA.Id, teamB.Id, aEditor, aAuth, aViewer, bEditor, privateA, sharedA, wsB);
    }

    private static async Task<TenantDashboardDto> GetDashboardAsync(HttpClient client, string query = "")
    {
        var resp = await client.GetAsync("/api/me/dashboard" + query);
        Assert.True(resp.IsSuccessStatusCode, $"{resp.StatusCode}: {await resp.Content.ReadAsStringAsync()}");
        return (await resp.Content.ReadFromJsonAsync<TenantDashboardDto>(JsonOptions))!;
    }

    private static async Task PatchMetadataAsync(HttpClient client, Guid projectId, Guid appId, object body)
    {
        var resp = await client.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{appId}/metadata", body);
        Assert.True(resp.IsSuccessStatusCode, await resp.Content.ReadAsStringAsync());
    }

    private static Dictionary<string, Guid> WorkspaceIds(TenantDashboardDto d) =>
        d.Workspaces.ToDictionary(w => w.Name, w => w.Id);

    // ------------------------------------------------------------------ visibility / anti-probing

    [Fact]
    public async Task Dashboard_ListsOnlyReadableWorkspaces_AndIncludesSharedOnes()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        var aView = await GetDashboardAsync(fx.AEditor);
        Assert.Equal(DashboardScopes.Tenant, aView.Filter.Scope);
        Assert.Equal(["Dash-Geteilt-A", "Dash-Privat-A"], aView.Workspaces.Select(w => w.Name).Where(n => n.StartsWith("Dash-", StringComparison.Ordinal)).Order().ToArray());
        Assert.DoesNotContain(aView.Workspaces, w => w.Name == "Dash-Team-B");

        // Team B only reads the shared workspace of team A, never its private one.
        var bView = await GetDashboardAsync(fx.BEditor);
        var bNames = bView.Workspaces.Select(w => w.Name).ToList();
        Assert.Contains("Dash-Geteilt-A", bNames);
        Assert.Contains("Dash-Team-B", bNames);
        Assert.DoesNotContain("Dash-Privat-A", bNames);
        Assert.DoesNotContain(bView.WorkspaceHealth, w => w.Name == "Dash-Privat-A");
    }

    [Fact]
    public async Task Dashboard_Viewer_CanRead()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        var dashboard = await GetDashboardAsync(fx.AViewer);
        Assert.True(dashboard.WorkspaceCount >= 2);
    }

    [Fact]
    public async Task Dashboard_ForeignTeamOrWorkspace_Returns404()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        Assert.Equal(HttpStatusCode.NotFound, (await fx.AEditor.GetAsync($"/api/me/dashboard?scope=team&teamId={fx.TeamB}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fx.AEditor.GetAsync($"/api/me/dashboard?teamId=&projectId={fx.WsB.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fx.BEditor.GetAsync($"/api/me/dashboard?projectId={fx.PrivateA.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.AEditor.GetAsync("/api/me/dashboard?scope=team")).StatusCode);

        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/me/dashboard")).StatusCode);
    }

    // ------------------------------------------------------------------ portfolio

    [Fact]
    public async Task Dashboard_AggregatesCostsPerCurrency_AndCostAtRisk()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        await PatchMetadataAsync(fx.AEditor, fx.PrivateA.Id, fx.PrivateA.AppId, new { annualOperatingCost = 100000m });
        await PatchMetadataAsync(fx.AEditor, fx.SharedA.Id, fx.SharedA.AppId, new { annualOperatingCost = 50000m });
        // CRM Classic is marked for retirement -> its cost is "at risk"
        (await fx.AEditor.PutAsJsonAsync($"/api/projects/{fx.PrivateA.Id}/portfolio/elements/{fx.PrivateA.AppId}/recommendation",
            new UpdateManualRecommendationRequest(PortfolioRecommendations.Retire, "Ablösung beschlossen"))).EnsureSuccessStatusCode();

        // The shared workspace books in EUR: currencies must never be merged.
        var overview = (await fx.AEditor.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{fx.SharedA.Id}/portfolio", JsonOptions))!;
        var cfg = overview.Config;
        (await fx.AEditor.PutAsJsonAsync($"/api/projects/{fx.SharedA.Id}/portfolio/config",
            new UpdatePortfolioConfigRequest(
                cfg.BusinessThreshold, cfg.TechnicalThreshold, cfg.Invest, cfg.Migrate, cfg.Sustain, cfg.Retire,
                cfg.DefaultSizeProperty, cfg.DefaultColorProperty, cfg.VisibleProperties, "EUR", cfg.ReviewIntervalMonths,
                cfg.Criteria.Select(c => new UpsertPortfolioCriterionRequest(c.Id, c.Dimension, c.Name, c.Description, c.Weight, c.SortOrder)).ToList()))).EnsureSuccessStatusCode();

        var dashboard = await GetDashboardAsync(fx.AEditor, "?refresh=1");
        var chf = Assert.Single(dashboard.Portfolio.Costs, c => c.CurrencyCode == "CHF");
        var eur = Assert.Single(dashboard.Portfolio.Costs, c => c.CurrencyCode == "EUR");
        Assert.Equal(100000m, chf.TotalCost);
        Assert.Equal(100000m, chf.CostAtRisk);
        Assert.Equal(50000m, eur.TotalCost);
        Assert.Equal(0m, eur.CostAtRisk);
        Assert.True(dashboard.Portfolio.Time.Retire >= 1);
        Assert.Contains(dashboard.Portfolio.Applications, a => a.Title == "CRM Classic" && a.Recommendation == PortfolioRecommendations.Retire && a.AtRisk);
    }

    [Fact]
    public async Task Dashboard_Snapshot_IsCached_UntilRefresh()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        await PatchMetadataAsync(fx.AEditor, fx.PrivateA.Id, fx.PrivateA.AppId, new { annualOperatingCost = 10m });
        var first = await GetDashboardAsync(fx.AEditor, $"?projectId={fx.PrivateA.Id}");
        Assert.Equal(10m, Assert.Single(first.Portfolio.Costs).TotalCost);

        await PatchMetadataAsync(fx.AEditor, fx.PrivateA.Id, fx.PrivateA.AppId, new { annualOperatingCost = 20m });
        var cached = await GetDashboardAsync(fx.AEditor, $"?projectId={fx.PrivateA.Id}");
        Assert.Equal(10m, Assert.Single(cached.Portfolio.Costs).TotalCost);
        // the shown date is the age of the snapshot, not the time of the request
        Assert.Equal(first.GeneratedAt, cached.GeneratedAt);

        var refreshed = await GetDashboardAsync(fx.AEditor, $"?projectId={fx.PrivateA.Id}&refresh=true");
        Assert.Equal(20m, Assert.Single(refreshed.Portfolio.Costs).TotalCost);
        Assert.True(refreshed.GeneratedAt > first.GeneratedAt);
    }

    // ------------------------------------------------------------------ scopes

    [Fact]
    public async Task Dashboard_MineScope_OnlyCountsElementsOwnedByTheUser()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);
        var other = await CreateElementAsync(fx.AEditor, fx.PrivateA.Id, fx.PrivateA.PackageId, ElementTypes.ArchiMateApplicationComponent, "Fremde Applikation");
        await PatchMetadataAsync(fx.AEditor, fx.PrivateA.Id, fx.PrivateA.AppId, new { ownerUserId = fx.AEditorAuth.User.Id });

        var all = await GetDashboardAsync(fx.AEditor, $"?projectId={fx.PrivateA.Id}&refresh=1");
        Assert.Equal(2, all.Portfolio.TotalApplications);

        var mine = await GetDashboardAsync(fx.AEditor, "?scope=mine");
        Assert.Equal(DashboardScopes.Mine, mine.Filter.Scope);
        var app = Assert.Single(mine.Portfolio.Applications);
        Assert.Equal("CRM Classic", app.Title);
        Assert.DoesNotContain(mine.Portfolio.Applications, a => a.ElementId == other.Id);
        // only workspaces with content in scope stay in the table
        Assert.Equal(["Dash-Privat-A"], mine.WorkspaceHealth.Select(w => w.Name).ToArray());
    }

    [Fact]
    public async Task Dashboard_TeamScope_IncludesOwnWorkspaces_AndPackagesUnderTheDepartmentsAuthority()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        // In the shared workspace of team A, a package falls under the authority of team B.
        var bPackage = (await (await fx.AEditor.PostAsJsonAsync($"/api/projects/{fx.SharedA.Id}/packages",
            new CreatePackageRequest(fx.SharedA.RootId, null, "Pflegehoheit B", OwnerTeamId: fx.TeamB))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        await CreateElementAsync(fx.AEditor, fx.SharedA.Id, bPackage.Id, ElementTypes.ArchiMateApplicationComponent, "Payroll");

        var dashboard = await GetDashboardAsync(fx.BEditor, $"?scope=team&teamId={fx.TeamB}&refresh=1");
        var titles = dashboard.Portfolio.Applications.Select(a => a.Title).Order().ToArray();
        // own workspace (whole) + only the package of team B in the shared workspace of team A
        Assert.Equal(["HR Suite", "Payroll"], titles);
        Assert.DoesNotContain(dashboard.Portfolio.Applications, a => a.Title is "ERP Core" or "CRM Classic");
        Assert.Equal(DashboardScopes.Team, dashboard.Filter.Scope);
        Assert.Equal(fx.TeamB, dashboard.Filter.TeamId);
        Assert.Contains(dashboard.Teams, t => t.Id == fx.TeamB);
    }

    // ------------------------------------------------------------------ transformation

    [Fact]
    public async Task Dashboard_CountsExpiredAndExpiringExceptions_AndSuccessionGaps()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2027, 1, 15, 8, 0, 0, TimeSpan.Zero));
        using var factory = new TestWebApplicationFactory(timeProviderOverride: clock);
        var fx = await SetupAsync(factory);
        var w = fx.PrivateA;

        async Task Exception(string title, string expiresAt)
        {
            var resp = await fx.AEditor.PostAsJsonAsync($"/api/projects/{w.Id}/portfolio/elements/{w.AppId}/exceptions",
                new CreateApplicationExceptionRequest(title, "Übergangsbetrieb", expiresAt));
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        }

        await Exception("Abgelaufen", "2027-01-01");
        await Exception("Bald fällig", "2027-03-01");
        await Exception("Weit weg", "2027-12-31");

        // succession gap: the predecessor ends before the successor goes live
        var successor = await CreateElementAsync(fx.AEditor, w.Id, w.PackageId, ElementTypes.ArchiMateApplicationComponent, "CRM Cloud");
        await PatchMetadataAsync(fx.AEditor, w.Id, w.AppId, new { plannedRetirementDate = "2027-03-01", lifecycleStatus = PortfolioLifecycleStatuses.PhaseOut });
        await PatchMetadataAsync(fx.AEditor, w.Id, successor.Id, new { plannedGoLiveDate = "2027-06-01" });
        (await fx.AEditor.PostAsJsonAsync($"/api/projects/{w.Id}/portfolio/elements/{w.AppId}/successors",
            new CreateApplicationSuccessionRequest(successor.Id))).EnsureSuccessStatusCode();

        var dashboard = await GetDashboardAsync(fx.AEditor, $"?projectId={w.Id}&refresh=1");
        var ex = dashboard.Transformation.Exceptions;
        Assert.Equal(3, ex.Open);
        Assert.Equal(1, ex.Expired);
        Assert.Equal(1, ex.ExpiringSoon);
        Assert.Equal(1, dashboard.Transformation.Successions.Replaced);
        Assert.Equal(1, dashboard.Transformation.Successions.Gaps);
        Assert.Contains(dashboard.Findings, f => f.Code == "SUCCESSION_GAP" && f.Drilldown == "transformation/successions");
        Assert.Contains(dashboard.Findings, f => f.Code == "EXCEPTION_EXPIRING_SOON" && f.Drilldown == "transformation/exceptions");
        Assert.Equal(DashboardTrafficLights.Red, Assert.Single(dashboard.WorkspaceHealth).Transformation);
    }

    [Fact]
    public async Task Dashboard_FlagsOverdueSynchronizationPoints_WithDrilldown()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2027, 1, 15, 8, 0, 0, TimeSpan.Zero));
        using var factory = new TestWebApplicationFactory(timeProviderOverride: clock);
        var fx = await SetupAsync(factory);
        var w = fx.PrivateA;

        var from = await CreateElementAsync(fx.AEditor, w.Id, w.PackageId, ElementTypes.ArchiMatePlateau, "Parallelbetrieb");
        var to = await CreateElementAsync(fx.AEditor, w.Id, w.PackageId, ElementTypes.ArchiMatePlateau, "Neubetrieb");
        var evt = await CreateElementAsync(fx.AEditor, w.Id, w.PackageId, ElementTypes.ArchiMateImplementationEvent, "CRM-Cutover");
        var url = $"/api/projects/{w.Id}/elements/{evt.Id}/synchronization-point";
        (await fx.AEditor.PutAsJsonAsync(url, new UpsertSynchronizationPointRequest(from.Id, to.Id, "2027-01-10", fx.AEditorAuth.User.Id, null, null))).EnsureSuccessStatusCode();
        (await fx.AEditor.PostAsJsonAsync($"{url}/criteria",
            new CreateSynchronizationPointCriterionRequest("Betrieb übernommen", null, fx.AEditorAuth.User.Id))).EnsureSuccessStatusCode();

        var dashboard = await GetDashboardAsync(fx.AEditor, $"?projectId={w.Id}&refresh=1");
        var sync = dashboard.Transformation.SyncPoints;
        Assert.Equal(1, sync.Total);
        Assert.Equal(1, sync.Overdue);
        Assert.Equal(1, sync.Open);
        Assert.Equal(1, sync.CriteriaTotal);
        Assert.Equal(0, sync.CriteriaFulfilled);
        var finding = Assert.Single(dashboard.Findings, f => f.Code == "SYNC_POINT_OVERDUE");
        Assert.Equal($"transformation/transitions?show=overdue&syncPointId={evt.Id:D}", finding.Drilldown);

        // the open acceptance criterion also shows up in the action center of its owner
        Assert.Contains(dashboard.Actions, a => a.Type == "AcceptanceCriterion" && a.TargetId == evt.Id);

        // Plateau filter: another plateau than the ones of the synchronization point hides it.
        var other = await CreateElementAsync(fx.AEditor, w.Id, w.PackageId, ElementTypes.ArchiMatePlateau, "Unbeteiligt");
        (await fx.AEditor.PutAsJsonAsync($"/api/projects/{w.Id}/portfolio/active-plateau", new UpdateActivePlateauRequest(from.Id))).EnsureSuccessStatusCode();
        var filtered = await GetDashboardAsync(fx.AEditor, $"?projectId={w.Id}&plateauId={other.Id}&refresh=1");
        Assert.Equal(0, filtered.Transformation.SyncPoints.Total);
        Assert.Contains(filtered.Plateaus, p => p.ElementId == other.Id);
        var matching = await GetDashboardAsync(fx.AEditor, $"?projectId={w.Id}&plateauId={to.Id}");
        Assert.Equal(1, matching.Transformation.SyncPoints.Total);
        Assert.Equal(to.Id, matching.Filter.PlateauId);

        // A plateau is workspace specific: without a single workspace the filter is ignored.
        var tenantWide = await GetDashboardAsync(fx.AEditor, $"?plateauId={to.Id}");
        Assert.Null(tenantWide.Filter.PlateauId);
    }

    // ------------------------------------------------------------------ governance

    [Fact]
    public async Task Dashboard_CountsMissingOwners_WithOwnershipDrilldown()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        var dashboard = await GetDashboardAsync(fx.AEditor, $"?projectId={fx.PrivateA.Id}");
        Assert.True(dashboard.Governance.MissingOwner >= 1);
        Assert.Equal(dashboard.Governance.MissingOwner, Assert.Single(dashboard.WorkspaceHealth).Counts["missingOwner"]);
        Assert.Contains(dashboard.Findings, f => f.Code == "MISSING_OWNER" && f.Drilldown == "quality/ownership?issue=MISSING_OWNER");
        Assert.Equal(DashboardTrafficLightRules.ForQuality(dashboard.Governance.TotalEntities, dashboard.Governance.AverageQuality), dashboard.Governance.QualityLight);
    }

    // ------------------------------------------------------------------ pure helpers

    [Theory]
    [InlineData("2027-03-01", "2027-06-01", SuccessionGapKind.Gap)]
    [InlineData("2027-06-01", "2027-03-01", SuccessionGapKind.Ok)]
    [InlineData("2027-03-01", "2027-03-01", SuccessionGapKind.Ok)]
    [InlineData(null, "2027-03-01", SuccessionGapKind.Incomplete)]
    [InlineData("2027-03-01", null, SuccessionGapKind.Incomplete)]
    [InlineData(null, null, SuccessionGapKind.Incomplete)]
    public void SuccessionGapCalculator_MatchesTheFrontendRules(string? retirement, string? goLive, SuccessionGapKind expected)
    {
        static DateOnly? Parse(string? v) => v is null ? null : DateOnly.Parse(v);
        Assert.Equal(expected, SuccessionGapCalculator.Compute(Parse(retirement), Parse(goLive)));
    }

    [Theory]
    [InlineData(0, 0, DashboardTrafficLights.None)]
    [InlineData(5, 100, DashboardTrafficLights.Green)]
    [InlineData(5, 85, DashboardTrafficLights.Green)]
    [InlineData(5, 84, DashboardTrafficLights.Yellow)]
    [InlineData(5, 50, DashboardTrafficLights.Yellow)]
    [InlineData(5, 49, DashboardTrafficLights.Red)]
    public void QualityTrafficLight_UsesTheThresholds85And50(int entities, int average, string expected) =>
        Assert.Equal(expected, DashboardTrafficLightRules.ForQuality(entities, average));

    [Fact]
    public void Drilldowns_UseOnlyKnownQueryParameters()
    {
        Assert.Equal("quality/ownership?issue=MISSING_OWNER", DashboardDrilldowns.OwnershipIssue("MISSING_OWNER"));
        Assert.Equal("quality/ownership?filter=overdue-reviews", DashboardDrilldowns.OverdueReviews());
        Assert.Equal("portfolio/applications?rec=Retire", DashboardDrilldowns.PortfolioApplications("Retire"));
        Assert.Equal("transformation/transitions?show=overdue", DashboardDrilldowns.OverdueSyncPoints());
        var id = Guid.NewGuid();
        Assert.Equal($"model?elementId={id:D}&open=impact", DashboardDrilldowns.Impact(id));
        Assert.Equal("quality/consistency?rule=spof-and-tech-risks", DashboardDrilldowns.Consistency("spof-and-tech-risks"));
    }

    // ------------------------------------------------------------------ briefing

    [Fact]
    public async Task Briefing_UsesTheConfiguredModel_WithPermissionFilteredContext()
    {
        var chat = new StubChatClient("- Dash-Privat-A braucht Owner.\n- Zweiter Punkt.\n- Dritter Punkt.");
        using var factory = new TestWebApplicationFactory(chatClientOverride: chat);
        var fx = await SetupAsync(factory);

        var resp = await fx.BEditor.PostAsJsonAsync("/api/me/dashboard/briefing", new DashboardFilterRequest());
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var briefing = (await resp.Content.ReadFromJsonAsync<DashboardBriefingDto>(JsonOptions))!;
        Assert.StartsWith("- Dash-Privat-A", briefing.Markdown);
        // Team B must not leak the private workspace of team A into the prompt.
        Assert.DoesNotContain("Dash-Privat-A", chat.LastPrompt.Replace("Dash-Privat-A braucht Owner", string.Empty));
        Assert.Contains("Dash-Team-B", chat.LastPrompt);
        Assert.Null(chat.LastOptions?.MaxOutputTokens);
    }

    [Fact]
    public async Task Briefing_PromptFollowsTheAiAudienceOfTheUser()
    {
        var chat = new StubChatClient("- Eins.\n- Zwei.\n- Drei.");
        using var factory = new TestWebApplicationFactory(chatClientOverride: chat);
        var fx = await SetupAsync(factory);

        // Default audience first, then switched to the management audience.
        Assert.Equal(HttpStatusCode.OK, (await fx.BEditor.PostAsJsonAsync("/api/me/dashboard/briefing", new DashboardFilterRequest())).StatusCode);
        Assert.Contains("Enterprise-Architektur", chat.LastPrompt);

        Assert.Equal(HttpStatusCode.OK, (await fx.BEditor.PutAsJsonAsync("/api/auth/preferences", new UpdateMyPreferencesRequest(AiAudiences.Executive))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fx.BEditor.PostAsJsonAsync("/api/me/dashboard/briefing", new DashboardFilterRequest())).StatusCode);
        Assert.Contains("Geschäftsleitung", chat.LastPrompt);
        Assert.Contains("genau drei Stichpunkte", chat.LastPrompt);
    }

    [Fact]
    public async Task Briefing_AudienceQueryOverridesPersonalDefault_AndRejectsUnknownValues()
    {
        var chat = new StubChatClient("- Eins.\n- Zwei.\n- Drei.");
        using var factory = new TestWebApplicationFactory(chatClientOverride: chat);
        var fx = await SetupAsync(factory);

        Assert.Equal(HttpStatusCode.OK, (await fx.BEditor.PostAsJsonAsync("/api/me/dashboard/briefing?audience=ProjectManager", new DashboardFilterRequest())).StatusCode);
        Assert.Contains("**Projektleitung**", chat.LastPrompt);

        Assert.Equal(HttpStatusCode.BadRequest, (await fx.BEditor.PostAsJsonAsync("/api/me/dashboard/briefing?audience=CEO", new DashboardFilterRequest())).StatusCode);
    }

    [Fact]
    public async Task Briefing_WithoutConfiguredModel_Returns503()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        var resp = await fx.AEditor.PostAsJsonAsync("/api/me/dashboard/briefing", new DashboardFilterRequest());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("message").GetString()));
    }

    // ------------------------------------------------------------------ MCP

    private static async Task<(bool IsError, JsonDocument Payload)> CallToolAsync(HttpClient client, string tool, object args, string endpoint = "/api/mcp")
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = Guid.NewGuid().ToString("N"),
                method = "tools/call",
                @params = new { name = tool, arguments = args }
            }), Encoding.UTF8, "application/json")
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var result = doc.RootElement.GetProperty("result");
        var text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
        return (result.GetProperty("isError").GetBoolean(), JsonDocument.Parse(text));
    }

    [Fact]
    public async Task McpTool_GetTenantDashboard_MatchesRest_AndHonoursPinnedWorkspace()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        async Task<HttpClient> Connect(Guid? workspace)
        {
            var resp = await fx.AEditor.PostAsJsonAsync("/api/mcp/tokens",
                new CreatePersonalAccessTokenRequest("Dashboard", [McpScopes.Read], workspace));
            resp.EnsureSuccessStatusCode();
            var token = (await resp.Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
            var client = factory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.RawToken);
            return client;
        }

        var rest = await GetDashboardAsync(fx.AEditor);
        var global = await Connect(null);
        var (error, payload) = await CallToolAsync(global, "get_tenant_dashboard", new { });
        Assert.False(error);
        Assert.Equal(rest.WorkspaceCount, payload.RootElement.GetProperty("workspaceCount").GetInt32());
        Assert.Equal(rest.Portfolio.TotalApplications, payload.RootElement.GetProperty("portfolio").GetProperty("totalApplications").GetInt32());

        // A workspace-bound token only sees its own workspace.
        var pinned = await Connect(fx.PrivateA.Id);
        var (pinnedError, pinnedPayload) = await CallToolAsync(pinned, "get_tenant_dashboard", new { }, $"/api/projects/{fx.PrivateA.Id}/mcp");
        Assert.False(pinnedError);
        Assert.Equal(1, pinnedPayload.RootElement.GetProperty("workspaceCount").GetInt32());
        Assert.Equal(fx.PrivateA.Id, pinnedPayload.RootElement.GetProperty("filter").GetProperty("projectId").GetGuid());

        var (otherError, _) = await CallToolAsync(pinned, "get_tenant_dashboard", new { projectId = fx.SharedA.Id }, $"/api/projects/{fx.PrivateA.Id}/mcp");
        Assert.True(otherError);
    }
}
