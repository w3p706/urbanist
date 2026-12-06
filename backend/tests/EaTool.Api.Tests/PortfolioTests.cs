using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class PortfolioTests : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly TestWebApplicationFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private async Task<HttpClient> CreateAuthedClientAsync(string email, string password)
    {
        var client = _factory.CreateClient();
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        loginResp.EnsureSuccessStatusCode();
        var auth = await loginResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions);
        Assert.NotNull(auth);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);
        return client;
    }

    private async Task<(Guid ProjectId, Guid PackageId, Guid AppId)> CreateProjectWithAppAsync(
        HttpClient editorClient,
        string appTitle = "Kern-ERP")
    {
        var projResp = await editorClient.PostAsJsonAsync(
            "/api/projects",
            new CreateProjectRequest($"Portfolio-{Guid.NewGuid():N}", "Testprojekt"));
        projResp.EnsureSuccessStatusCode();
        var project = await projResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions);
        Assert.NotNull(project);

        var rootResp = await editorClient.PostAsJsonAsync(
            $"/api/projects/{project!.Id}/model-roots",
            new CreateModelRootRequest("EA", ModelNotations.ArchiMate));
        rootResp.EnsureSuccessStatusCode();
        var root = await rootResp.Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions);

        var pkgResp = await editorClient.PostAsJsonAsync(
            $"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root!.Id, null, "Applikationen"));
        pkgResp.EnsureSuccessStatusCode();
        var pkg = await pkgResp.Content.ReadFromJsonAsync<PackageDto>(JsonOptions);

        var elResp = await editorClient.PostAsJsonAsync(
            $"/api/projects/{project.Id}/elements",
            new CreateElementRequest(pkg!.Id, ElementTypes.ArchiMateApplicationComponent, appTitle, "ERP", "Zentrales ERP"));
        elResp.EnsureSuccessStatusCode();
        var el = await elResp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions);

        return (project.Id, pkg.Id, el!.Id);
    }

    [Fact]
    public async Task Portfolio_WeightedScores_UnratedExclusion_UnroundedThreshold_And_Classification()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, _, appId) = await CreateProjectWithAppAsync(alice, "ERP-System");

        // 1. Default overview lazily seeds 7 Business + 9 Technical criteria with threshold 3.0 & Swiss High German labels
        var overview = await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions);
        Assert.NotNull(overview);
        Assert.Equal(3.0m, overview!.Config.BusinessThreshold);
        Assert.Equal(3.0m, overview.Config.TechnicalThreshold);
        Assert.Equal("Ausser Betrieb nehmen", overview.Config.Retire.Label);
        Assert.Equal(7, overview.Config.Criteria.Count(c => c.Dimension == PortfolioDimensions.Business));
        Assert.Equal(9, overview.Config.Criteria.Count(c => c.Dimension == PortfolioDimensions.Technical));
        var appItem = Assert.Single(overview.Items);
        Assert.Equal(PortfolioRecommendations.Unclassified, appItem.AutoRecommendation);
        Assert.Null(appItem.BusinessScore);
        Assert.Null(appItem.TechnicalScore);

        // 2. Configure 2 Business criteria (weights 1 and 99) + 2 Technical criteria (weights 0 and 2)
        //    to verify: (a) unrated excluded, (b) zero weight produces null if only rated, (c) unrounded 2.99 < 3.0 -> LOW!
        var biz1Id = Guid.NewGuid();
        var biz2Id = Guid.NewGuid();
        var techZeroId = Guid.NewGuid();
        var techPosId = Guid.NewGuid();

        var cfgResp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/config",
            new UpdatePortfolioConfigRequest(
                BusinessThreshold: 3.0m,
                TechnicalThreshold: 3.0m,
                Invest: overview.Config.Invest,
                Migrate: overview.Config.Migrate,
                Sustain: overview.Config.Sustain,
                Retire: overview.Config.Retire,
                DefaultSizeProperty: PortfolioSizeProperties.None,
                DefaultColorProperty: PortfolioColorProperties.EffectiveRecommendation,
                VisibleProperties: PortfolioOptionalProperties.All,
                CurrencyCode: "CHF",
                ReviewIntervalMonths: 12,
                Criteria:
                [
                    new UpsertPortfolioCriterionRequest(biz1Id, PortfolioDimensions.Business, "Anforderungen", "", 1m, 0),
                    new UpsertPortfolioCriterionRequest(biz2Id, PortfolioDimensions.Business, "Nutzen", "", 99m, 1),
                    new UpsertPortfolioCriterionRequest(techZeroId, PortfolioDimensions.Technical, "Ohne Gewicht", "", 0m, 0),
                    new UpsertPortfolioCriterionRequest(techPosId, PortfolioDimensions.Technical, "Wartbarkeit", "", 2m, 1)
                ],
                Justification: "Testgewichtung"));
        cfgResp.EnsureSuccessStatusCode();

        // Rate only zero-weight technical criterion + Business (score 2 with weight 1, score 3 with weight 99 => 2.99!)
        var assessResp1 = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/assessment",
            new UpdateApplicationAssessmentRequest(
                [
                    new CriterionScoreInput(biz1Id, 2),
                    new CriterionScoreInput(biz2Id, 3),
                    new CriterionScoreInput(techZeroId, 5),
                    new CriterionScoreInput(techPosId, null)
                ]));
        assessResp1.EnsureSuccessStatusCode();
        var rated1 = await assessResp1.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions);
        Assert.NotNull(rated1);
        Assert.Equal(2.99m, rated1!.BusinessScore);
        Assert.Null(rated1.TechnicalScore); // Only zero-weight criterion rated -> Technical is Unrated!
        Assert.Equal(PortfolioRecommendations.Unclassified, rated1.AutoRecommendation);

        // Now rate techPosId = 3 (exact threshold 3.0 => HIGH), while Business stays 2.99 (< 3.0 => LOW) -> Sustain (Weiterbetreiben)!
        var assessResp2 = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/assessment",
            new UpdateApplicationAssessmentRequest(
                [
                    new CriterionScoreInput(biz1Id, 2),
                    new CriterionScoreInput(biz2Id, 3),
                    new CriterionScoreInput(techPosId, 3)
                ]));
        assessResp2.EnsureSuccessStatusCode();
        var rated2 = await assessResp2.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions);
        Assert.Equal(2.99m, rated2!.BusinessScore);
        Assert.Equal(3.0m, rated2.TechnicalScore);
        Assert.Equal(PortfolioRecommendations.Sustain, rated2.AutoRecommendation);

        // Exclude biz1Id (null) -> only biz2Id (score 3, weight 99) remains -> BusinessScore = 3.0 >= 3.0 -> Invest!
        var assessResp3 = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/assessment",
            new UpdateApplicationAssessmentRequest(
                [
                    new CriterionScoreInput(biz1Id, null),
                    new CriterionScoreInput(biz2Id, 3),
                    new CriterionScoreInput(techPosId, 3)
                ]));
        assessResp3.EnsureSuccessStatusCode();
        var rated3 = await assessResp3.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions);
        Assert.Equal(3.0m, rated3!.BusinessScore);
        Assert.Equal(PortfolioRecommendations.Invest, rated3.AutoRecommendation);

        // Lower technical score to 2 -> Business High (3.0), Technical Low (2.0) -> Migrate!
        var assessResp4 = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/assessment",
            new UpdateApplicationAssessmentRequest(
                [
                    new CriterionScoreInput(biz2Id, 3),
                    new CriterionScoreInput(techPosId, 2)
                ]));
        assessResp4.EnsureSuccessStatusCode();
        var rated4 = await assessResp4.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions);
        Assert.Equal(PortfolioRecommendations.Migrate, rated4!.AutoRecommendation);

        // Lower business score to 2 as well -> Retire (Ausser Betrieb nehmen)!
        var assessResp5 = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/assessment",
            new UpdateApplicationAssessmentRequest(
                [
                    new CriterionScoreInput(biz2Id, 2),
                    new CriterionScoreInput(techPosId, 2)
                ]));
        assessResp5.EnsureSuccessStatusCode();
        var rated5 = await assessResp5.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions);
        Assert.Equal(PortfolioRecommendations.Retire, rated5!.AutoRecommendation);
    }

    [Fact]
    public async Task Portfolio_ManualOverride_RequiresJustification_PreservedAcrossReclassification_And_DecoupledFromLifecycle()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, _, appId) = await CreateProjectWithAppAsync(alice, "Legacy-CRM");

        var overview = await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions);
        var bizCrit = overview!.Config.Criteria.First(c => c.Dimension == PortfolioDimensions.Business);
        var techCrit = overview.Config.Criteria.First(c => c.Dimension == PortfolioDimensions.Technical);

        // Set initial lifecycle = Active
        var metaResp = await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/metadata",
            new
            {
                annualOperatingCost = 185000,
                businessCriticality = PortfolioCriticalities.High,
                lifecycleStatus = PortfolioLifecycleStatuses.Active,
                organizationalUnit = "Vertrieb",
                applicationCategory = "Kundensystem",
                owner = "Team CRM"
            });
        metaResp.EnsureSuccessStatusCode();

        // Rate low/low -> Auto = Retire; Lifecycle MUST stay Active!
        var scoreResp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/assessment",
            new UpdateApplicationAssessmentRequest(
                [
                    new CriterionScoreInput(bizCrit.Id, 2),
                    new CriterionScoreInput(techCrit.Id, 2)
                ]));
        scoreResp.EnsureSuccessStatusCode();
        var scored = await scoreResp.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions);
        Assert.Equal(PortfolioRecommendations.Retire, scored!.AutoRecommendation);
        Assert.Equal(PortfolioLifecycleStatuses.Active, scored.LifecycleStatus);

        // Manual override WITHOUT justification must fail with 400
        var badOverrideResp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/recommendation",
            new UpdateManualRecommendationRequest(PortfolioRecommendations.Migrate, "   "));
        Assert.Equal(HttpStatusCode.BadRequest, badOverrideResp.StatusCode);

        // Manual override WITH justification succeeds and keeps AutoRecommendation separate
        var okOverrideResp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/recommendation",
            new UpdateManualRecommendationRequest(
                PortfolioRecommendations.Migrate,
                "Regulatorische Bindung bis Ende 2028 erfordert kontrollierte Migration."));
        okOverrideResp.EnsureSuccessStatusCode();
        var overridden = await okOverrideResp.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions);
        Assert.Equal(PortfolioRecommendations.Retire, overridden!.AutoRecommendation);
        Assert.Equal(PortfolioRecommendations.Migrate, overridden.ManualRecommendation);
        Assert.Equal(PortfolioRecommendations.Migrate, overridden.EffectiveRecommendation);
        Assert.Equal(PortfolioLifecycleStatuses.Active, overridden.LifecycleStatus);

        // Re-scoring (4/4 -> Auto = Invest) MUST NOT overwrite ManualRecommendation!
        var rescoreResp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/assessment",
            new UpdateApplicationAssessmentRequest(
                [
                    new CriterionScoreInput(bizCrit.Id, 4),
                    new CriterionScoreInput(techCrit.Id, 4)
                ],
                "Nachbewertung Q4"));
        rescoreResp.EnsureSuccessStatusCode();
        var rescored = await rescoreResp.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions);
        Assert.Equal(PortfolioRecommendations.Invest, rescored!.AutoRecommendation);
        Assert.Equal(PortfolioRecommendations.Migrate, rescored.ManualRecommendation);
        Assert.Equal("Regulatorische Bindung bis Ende 2028 erfordert kontrollierte Migration.", rescored.ManualJustification);
        Assert.Equal(PortfolioLifecycleStatuses.Active, rescored.LifecycleStatus);

        // Changing thresholds (BusinessThreshold -> 4.5 => Auto shifts Invest -> Sustain) creates AutoReclassifiedByConfig history
        var cfgUpdateResp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/config",
            new UpdatePortfolioConfigRequest(
                BusinessThreshold: 4.5m,
                TechnicalThreshold: 3.0m,
                Invest: overview.Config.Invest,
                Migrate: overview.Config.Migrate,
                Sustain: overview.Config.Sustain,
                Retire: overview.Config.Retire,
                DefaultSizeProperty: overview.Config.DefaultSizeProperty,
                DefaultColorProperty: overview.Config.DefaultColorProperty,
                VisibleProperties: overview.Config.VisibleProperties,
                CurrencyCode: overview.Config.CurrencyCode,
                ReviewIntervalMonths: overview.Config.ReviewIntervalMonths,
                Criteria: overview.Config.Criteria.Select(c =>
                    new UpsertPortfolioCriterionRequest(c.Id, c.Dimension, c.Name, c.Description, c.Weight, c.SortOrder)).ToList(),
                Justification: "Strengere fachliche Schwelle"));
        cfgUpdateResp.EnsureSuccessStatusCode();
        var updatedOverview = await cfgUpdateResp.Content.ReadFromJsonAsync<PortfolioOverviewDto>(JsonOptions);
        var updatedApp = Assert.Single(updatedOverview!.Items);
        Assert.Equal(PortfolioRecommendations.Sustain, updatedApp.AutoRecommendation);
        Assert.Equal(PortfolioRecommendations.Migrate, updatedApp.ManualRecommendation);

        // Verify complete audit trail
        var history = await alice.GetFromJsonAsync<List<PortfolioHistoryEntryDto>>(
            $"/api/projects/{projectId}/portfolio/history", JsonOptions);
        Assert.NotNull(history);
        Assert.Contains(history!, h => h.ChangeType == PortfolioHistoryChangeTypes.MetadataUpdated);
        Assert.Contains(history!, h => h.ChangeType == PortfolioHistoryChangeTypes.ScoresUpdated);
        Assert.Contains(history!, h => h.ChangeType == PortfolioHistoryChangeTypes.ManualRecommendationUpdated && !string.IsNullOrWhiteSpace(h.Justification));
        Assert.Contains(history!, h => h.ChangeType == PortfolioHistoryChangeTypes.ConfigurationUpdated);
        Assert.Contains(history!, h => h.ChangeType == PortfolioHistoryChangeTypes.AutoReclassifiedByConfig && h.ElementId == appId);
    }

    [Fact]
    public async Task Portfolio_Validation_RejectsNegativeWeight_And_OutOfScaleThresholds()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, _, _) = await CreateProjectWithAppAsync(alice);
        var overview = await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions);
        var cfg = overview!.Config;

        // Negative weight -> 400
        var negWeightResp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/config",
            new UpdatePortfolioConfigRequest(
                3.0m, 3.0m, cfg.Invest, cfg.Migrate, cfg.Sustain, cfg.Retire,
                cfg.DefaultSizeProperty, cfg.DefaultColorProperty, cfg.VisibleProperties, cfg.CurrencyCode, cfg.ReviewIntervalMonths,
                [new UpsertPortfolioCriterionRequest(null, PortfolioDimensions.Business, "Negativ", "", -0.5m, 0)]));
        Assert.Equal(HttpStatusCode.BadRequest, negWeightResp.StatusCode);

        // Threshold > 5.0 -> 400
        var badThresholdResp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/config",
            new UpdatePortfolioConfigRequest(
                5.5m, 3.0m, cfg.Invest, cfg.Migrate, cfg.Sustain, cfg.Retire,
                cfg.DefaultSizeProperty, cfg.DefaultColorProperty, cfg.VisibleProperties, cfg.CurrencyCode, cfg.ReviewIntervalMonths,
                [new UpsertPortfolioCriterionRequest(null, PortfolioDimensions.Business, "Ok", "", 1m, 0)]));
        Assert.Equal(HttpStatusCode.BadRequest, badThresholdResp.StatusCode);
    }

    [Fact]
    public async Task Portfolio_Rbac_EnforcesTenantIsolation_ViewerReadOnly_And_DepartmentPackageOwnership()
    {
        using var admin = await CreateAuthedClientAsync("admin@example.com", "Admin1234!");
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");

        // Create two teams: Department A (shared Editor) and External Team (no access)
        var deptTeamResp = await admin.PostAsJsonAsync("/api/admin/teams", new { name = $"Dept-{Guid.NewGuid():N}", description = "" });
        deptTeamResp.EnsureSuccessStatusCode();
        var deptTeam = await deptTeamResp.Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions);

        var otherDeptResp = await admin.PostAsJsonAsync("/api/admin/teams", new { name = $"OtherDept-{Guid.NewGuid():N}", description = "" });
        otherDeptResp.EnsureSuccessStatusCode();
        var otherDept = await otherDeptResp.Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions);

        var foreignTeamResp = await admin.PostAsJsonAsync("/api/admin/teams", new { name = $"Foreign-{Guid.NewGuid():N}", description = "" });
        foreignTeamResp.EnsureSuccessStatusCode();
        var foreignTeam = await foreignTeamResp.Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions);

        // Create users: deptEditor (Dept A Editor), viewer (Primary team Viewer), outsider (Foreign team Editor)
        var deptEditorEmail = $"dept-{Guid.NewGuid():N}@example.com";
        var viewerEmail = $"viewer-{Guid.NewGuid():N}@example.com";
        var outsiderEmail = $"outsider-{Guid.NewGuid():N}@example.com";

        var (projectId, primaryPkgId, primaryAppId) = await CreateProjectWithAppAsync(alice, "Zentral-App");
        var projSummary = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!.Project;

        (await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest(
            deptEditorEmail,
            "Dept Editor",
            "User1234!",
            false,
            deptTeam!.Id,
            TeamRoles.Editor))).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest(
            viewerEmail,
            "Viewer User",
            "User1234!",
            false,
            projSummary.TeamId,
            TeamRoles.Viewer))).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest(
            outsiderEmail,
            "Outsider",
            "User1234!",
            false,
            foreignTeam!.Id,
            TeamRoles.Editor))).EnsureSuccessStatusCode();

        // Share project with deptTeam (Editor) and otherDept (Editor)
        (await alice.PutAsJsonAsync($"/api/projects/{projectId}/shares/{deptTeam.Id}", new UpsertProjectTeamShareRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();
        (await alice.PutAsJsonAsync($"/api/projects/{projectId}/shares/{otherDept!.Id}", new UpsertProjectTeamShareRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();

        // Assign primaryPkgId to otherDept, create deptPkg owned by deptTeam
        var rootId = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!.ModelRoots[0].Id;
        (await alice.PatchAsJsonAsync($"/api/projects/{projectId}/packages/{primaryPkgId}", new { ownerTeamId = otherDept.Id })).EnsureSuccessStatusCode();

        var deptPkgResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/packages",
            new CreatePackageRequest(rootId, null, "Abteilung A", "", null, deptTeam.Id));
        deptPkgResp.EnsureSuccessStatusCode();
        var deptPkg = await deptPkgResp.Content.ReadFromJsonAsync<PackageDto>(JsonOptions);

        var deptAppResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/elements",
            new CreateElementRequest(deptPkg!.Id, ElementTypes.ArchiMateApplicationComponent, "Dept-App"));
        deptAppResp.EnsureSuccessStatusCode();
        var deptApp = await deptAppResp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions);

        using var outsider = await CreateAuthedClientAsync(outsiderEmail, "User1234!");
        using var viewer = await CreateAuthedClientAsync(viewerEmail, "User1234!");
        using var deptEditor = await CreateAuthedClientAsync(deptEditorEmail, "User1234!");

        // 1. Outsider gets 404 (never 403!)
        var outsiderGet = await outsider.GetAsync($"/api/projects/{projectId}/portfolio");
        Assert.Equal(HttpStatusCode.NotFound, outsiderGet.StatusCode);

        // 2. Viewer can READ overview & history, gets 403 on write
        var viewerOverviewResp = await viewer.GetAsync($"/api/projects/{projectId}/portfolio");
        Assert.Equal(HttpStatusCode.OK, viewerOverviewResp.StatusCode);
        var viewerOverview = await viewerOverviewResp.Content.ReadFromJsonAsync<PortfolioOverviewDto>(JsonOptions);
        var critId = viewerOverview!.Config.Criteria[0].Id;

        var viewerWrite = await viewer.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{primaryAppId}/assessment",
            new UpdateApplicationAssessmentRequest([new CriterionScoreInput(critId, 4)]));
        Assert.Equal(HttpStatusCode.Forbidden, viewerWrite.StatusCode);

        // 3. Dept Editor can assess own department's app, gets 403 on foreign department's app AND 403 on config
        var ownAssess = await deptEditor.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{deptApp!.Id}/assessment",
            new UpdateApplicationAssessmentRequest([new CriterionScoreInput(critId, 5)]));
        Assert.Equal(HttpStatusCode.OK, ownAssess.StatusCode);

        var foreignAssess = await deptEditor.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{primaryAppId}/assessment",
            new UpdateApplicationAssessmentRequest([new CriterionScoreInput(critId, 5)]));
        Assert.Equal(HttpStatusCode.Forbidden, foreignAssess.StatusCode);

        var deptCfg = await deptEditor.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/config",
            new UpdatePortfolioConfigRequest(
                3.2m, 3.2m, viewerOverview.Config.Invest, viewerOverview.Config.Migrate, viewerOverview.Config.Sustain, viewerOverview.Config.Retire,
                viewerOverview.Config.DefaultSizeProperty, viewerOverview.Config.DefaultColorProperty, viewerOverview.Config.VisibleProperties,
                "CHF", 12,
                viewerOverview.Config.Criteria.Select(c => new UpsertPortfolioCriterionRequest(c.Id, c.Dimension, c.Name, c.Description, c.Weight, c.SortOrder)).ToList()));
        Assert.Equal(HttpStatusCode.Forbidden, deptCfg.StatusCode);
    }

    [Fact]
    public async Task Portfolio_JsonExportAndImport_RoundTrip_PreservesPortfolioAndRemapsIds()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (sourceProjectId, _, appId) = await CreateProjectWithAppAsync(alice, "Abrechnungssystem");

        var overview = await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{sourceProjectId}/portfolio", JsonOptions);
        var bizCrit = overview!.Config.Criteria.First(c => c.Dimension == PortfolioDimensions.Business);
        var techCrit = overview.Config.Criteria.First(c => c.Dimension == PortfolioDimensions.Technical);

        (await alice.PutAsJsonAsync(
            $"/api/projects/{sourceProjectId}/portfolio/elements/{appId}/assessment",
            new UpdateApplicationAssessmentRequest(
                [new CriterionScoreInput(bizCrit.Id, 5), new CriterionScoreInput(techCrit.Id, 2)]))).EnsureSuccessStatusCode();

        (await alice.PutAsJsonAsync(
            $"/api/projects/{sourceProjectId}/portfolio/elements/{appId}/recommendation",
            new UpdateManualRecommendationRequest(PortfolioRecommendations.Invest, "Strategische Kernplattform"))).EnsureSuccessStatusCode();

        (await alice.PatchAsJsonAsync(
            $"/api/projects/{sourceProjectId}/portfolio/elements/{appId}/metadata",
            new
            {
                annualOperatingCost = 240000,
                businessCriticality = PortfolioCriticalities.VeryHigh,
                lifecycleStatus = PortfolioLifecycleStatuses.Active,
                organizationalUnit = "Finanzen",
                applicationCategory = "Kernanwendung",
                owner = "CFO Office"
            })).EnsureSuccessStatusCode();

        // Export JSON
        var exportResp = await alice.GetAsync($"/api/projects/{sourceProjectId}/export");
        exportResp.EnsureSuccessStatusCode();
        var exportedJson = await exportResp.Content.ReadAsStringAsync();
        Assert.Contains("\"applicationPortfolio\"", exportedJson);

        // Import into a brand new empty project (forces UUID remapping because sourceProject still exists in DB!)
        var targetProjResp = await alice.PostAsJsonAsync(
            "/api/projects",
            new CreateProjectRequest($"PortfolioImport-{Guid.NewGuid():N}", "Importziel"));
        targetProjResp.EnsureSuccessStatusCode();
        var targetProj = await targetProjResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions);

        using var importContent = new StringContent(exportedJson, Encoding.UTF8, "application/json");
        var importResp = await alice.PostAsync($"/api/projects/{targetProj!.Id}/import", importContent);
        importResp.EnsureSuccessStatusCode();

        var importedOverview = await alice.GetFromJsonAsync<PortfolioOverviewDto>(
            $"/api/projects/{targetProj.Id}/portfolio", JsonOptions);
        Assert.NotNull(importedOverview);
        var importedApp = Assert.Single(importedOverview!.Items);
        Assert.Equal("Abrechnungssystem", importedApp.Title);
        Assert.Equal(5m, importedApp.BusinessScore);
        Assert.Equal(2m, importedApp.TechnicalScore);
        Assert.Equal(PortfolioRecommendations.Migrate, importedApp.AutoRecommendation);
        Assert.Equal(PortfolioRecommendations.Invest, importedApp.ManualRecommendation);
        Assert.Equal("Strategische Kernplattform", importedApp.ManualJustification);
        Assert.Equal(240000m, importedApp.AnnualOperatingCost);
        Assert.Equal(PortfolioCriticalities.VeryHigh, importedApp.BusinessCriticality);
        Assert.Equal(PortfolioLifecycleStatuses.Active, importedApp.LifecycleStatus);
        Assert.Equal("Finanzen", importedApp.OrganizationalUnit);
    }

    [Fact]
    public async Task Portfolio_McpTools_ReadAndAssessApplication_Successfully()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, _, appId) = await CreateProjectWithAppAsync(alice, "Kundenportal");

        // Create PAT with read + write scopes pinned to project
        var patResp = await alice.PostAsJsonAsync(
            "/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Portfolio-MCP", [McpScopes.Read, McpScopes.Write], projectId, 7));
        patResp.EnsureSuccessStatusCode();
        var pat = await patResp.Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions);

        using var mcpClient = _factory.CreateClient();
        mcpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pat!.RawToken);
        mcpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        // Initialize MCP session
        var initResp = await mcpClient.PostAsJsonAsync(
            $"/api/projects/{projectId}/mcp",
            new
            {
                jsonrpc = "2.0",
                id = 1,
                method = "initialize",
                @params = new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "test", version = "1.0" } }
            });
        initResp.EnsureSuccessStatusCode();
        var sessionId = initResp.Headers.GetValues("Mcp-Session-Id").Single();
        mcpClient.DefaultRequestHeaders.Add("Mcp-Session-Id", sessionId);

        // Call assess_application_portfolio via MCP
        var callResp = await mcpClient.PostAsJsonAsync(
            $"/api/projects/{projectId}/mcp",
            new
            {
                jsonrpc = "2.0",
                id = 2,
                method = "tools/call",
                @params = new
                {
                    name = "assess_application_portfolio",
                    arguments = new
                    {
                        elementId = appId.ToString("D"),
                        scoresJson = "[{\"criterionName\":\"Geschäftlicher Nutzen\",\"score\":5},{\"criterionName\":\"Wartbarkeit\",\"score\":4}]",
                        annualOperatingCost = 95000,
                        owner = "Digital Team",
                        justification = "MCP-Bewertung"
                    }
                }
            });
        callResp.EnsureSuccessStatusCode();

        // Verify persisted via REST
        var overview = await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions);
        var app = Assert.Single(overview!.Items);
        Assert.Equal(5m, app.BusinessScore);
        Assert.Equal(4m, app.TechnicalScore);
        Assert.Equal(PortfolioRecommendations.Invest, app.AutoRecommendation);
        Assert.Equal(95000m, app.AnnualOperatingCost);
        Assert.Equal("Digital Team", app.Owner);
    }

    private async Task<ModelElementDto> CreateElementAsync(
        HttpClient client,
        Guid projectId,
        Guid packageId,
        string elementType,
        string title)
    {
        var resp = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/elements",
            new CreateElementRequest(packageId, elementType, title));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
    }

    private async Task<ModelRelationshipDto> CreateRelationshipAsync(
        HttpClient client,
        Guid projectId,
        Guid sourceElementId,
        Guid targetElementId,
        string relationshipType,
        string name = "")
    {
        var resp = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/relationships",
            new CreateRelationshipRequest(sourceElementId, targetElementId, relationshipType, name));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<ModelRelationshipDto>(JsonOptions))!;
    }

    [Fact]
    public async Task Portfolio_Stewardship_ApplicationDates_PatchOmitVsClear_And_Validation()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, _, appId) = await CreateProjectWithAppAsync(alice, "Kern-Billing");

        // Initial dates are unknown (null)
        var initial = await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions);
        var app0 = Assert.Single(initial!.Items);
        Assert.Null(app0.EndOfLifeDate);
        Assert.Null(app0.ActualIntroductionDate);
        Assert.Null(app0.ActualRetirementDate);

        // Invalid date format -> 400
        var badDate = await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/metadata",
            new { endOfLifeDate = "31.12.2028" });
        Assert.Equal(HttpStatusCode.BadRequest, badDate.StatusCode);

        // Set all three YYYY-MM-DD dates
        var setResp = await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/metadata",
            new
            {
                endOfLifeDate = "2028-12-31",
                actualIntroductionDate = "2019-04-01",
                actualRetirementDate = "2029-06-30"
            });
        setResp.EnsureSuccessStatusCode();
        var afterSet = (await setResp.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions))!;
        Assert.Equal(new DateOnly(2028, 12, 31), afterSet.EndOfLifeDate);
        Assert.Equal(new DateOnly(2019, 4, 1), afterSet.ActualIntroductionDate);
        Assert.Equal(new DateOnly(2029, 6, 30), afterSet.ActualRetirementDate);

        // PATCH omitting all date fields preserves them; explicit null clears ONLY actualRetirementDate
        var patchResp = await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/metadata",
            new
            {
                owner = "Billing Ops",
                actualRetirementDate = (string?)null
            });
        patchResp.EnsureSuccessStatusCode();
        var afterPatch = (await patchResp.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions))!;
        Assert.Equal("Billing Ops", afterPatch.Owner);
        Assert.Equal(new DateOnly(2028, 12, 31), afterPatch.EndOfLifeDate);
        Assert.Equal(new DateOnly(2019, 4, 1), afterPatch.ActualIntroductionDate);
        Assert.Null(afterPatch.ActualRetirementDate);
    }

    [Fact]
    public async Task Portfolio_Stewardship_SharedTechnology_DirectAndRealizedServing_And_TypeChangeCleanup()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, pkgId, appAId) = await CreateProjectWithAppAsync(alice, "Bestellportal");
        var appB = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Fakturierung");

        var pg = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "PostgreSQL 16");
        var host = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateNode, "Linux Cluster");
        var dbService = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateTechnologyService, "Managed DB Service");

        // Shared technology: PostgreSQL realizes Managed DB Service, which serves BOTH App A & App B
        await CreateRelationshipAsync(alice, projectId, pg.Id, dbService.Id, RelationshipTypes.Realization);
        await CreateRelationshipAsync(alice, projectId, dbService.Id, appAId, RelationshipTypes.Serving);
        await CreateRelationshipAsync(alice, projectId, dbService.Id, appB.Id, RelationshipTypes.Serving);
        // Direct Serving: Linux Cluster serves App A directly
        await CreateRelationshipAsync(alice, projectId, host.Id, appAId, RelationshipTypes.Serving);

        // Update PostgreSQL ONCE on its semantic element
        var techPatch = await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/technologies/{pg.Id}",
            new
            {
                vendorSupportEndDate = "2028-11-14",
                technologyStandardStatus = TechnologyStandardStatuses.Approved,
                justification = "Standard-RDBMS freigegeben"
            });
        techPatch.EnsureSuccessStatusCode();
        var updatedTech = (await techPatch.Content.ReadFromJsonAsync<TechnologyPortfolioItemDto>(JsonOptions))!;
        Assert.Equal(new DateOnly(2028, 11, 14), updatedTech.VendorSupportEndDate);
        Assert.Equal(TechnologyStandardStatuses.Approved, updatedTech.TechnologyStandardStatus);
        Assert.Equal(2, updatedTech.LinkedApplications.Count);
        Assert.All(updatedTech.LinkedApplications, link =>
        {
            Assert.Equal("ViaTechnologyService", link.LinkKind);
            Assert.Equal(dbService.Id, link.ViaTechnologyServiceId);
        });

        // Overview shows the same single-source technology on BOTH applications + direct Node on App A
        var overview = (await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions))!;
        var itemA = overview.Items.Single(i => i.ElementId == appAId);
        var itemB = overview.Items.Single(i => i.ElementId == appB.Id);

        Assert.Contains(itemA.Technologies!, t => t.ElementId == pg.Id && t.TechnologyStandardStatus == TechnologyStandardStatuses.Approved && t.LinkKind == "ViaTechnologyService");
        Assert.Contains(itemA.Technologies!, t => t.ElementId == host.Id && t.LinkKind == "DirectServing");
        Assert.Contains(itemA.Technologies!, t => t.ElementId == dbService.Id && t.LinkKind == "DirectServing");
        Assert.Contains(itemB.Technologies!, t => t.ElementId == pg.Id && t.VendorSupportEndDate == new DateOnly(2028, 11, 14));
        Assert.DoesNotContain(itemB.Technologies!, t => t.ElementId == host.Id);

        // PATCH omitting vendorSupportEndDate preserves it; explicit null clears technologyStandardStatus
        var clearStatusResp = await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/technologies/{pg.Id}",
            new { technologyStandardStatus = (string?)null });
        clearStatusResp.EnsureSuccessStatusCode();
        var clearedTech = (await clearStatusResp.Content.ReadFromJsonAsync<TechnologyPortfolioItemDto>(JsonOptions))!;
        Assert.Equal(new DateOnly(2028, 11, 14), clearedTech.VendorSupportEndDate);
        Assert.Null(clearedTech.TechnologyStandardStatus);

        // Non-technology element rejected with 400
        var nonTechResp = await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/technologies/{appAId}",
            new { technologyStandardStatus = TechnologyStandardStatuses.Approved });
        Assert.Equal(HttpStatusCode.BadRequest, nonTechResp.StatusCode);

        // Changing elementType of a technology away from SystemSoftware/Node/TechnologyService clears technology fields
        var changeTypeResp = await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/elements/{pg.Id}",
            new { elementType = ElementTypes.ArchiMateArtifact });
        changeTypeResp.EnsureSuccessStatusCode();
        var changedEl = (await changeTypeResp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Null(changedEl.VendorSupportEndDate);
        Assert.Null(changedEl.TechnologyStandardStatus);
    }

    [Fact]
    public async Task Portfolio_Stewardship_DerivedTechnologies_SharedAggregatedElement_DoesNotFanOutToAllHosts()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, pkgId, smokepingAppId) = await CreateProjectWithAppAsync(alice, "Monitoring");
        var osOnlyApp = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Intranet");
        var containerApp = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Shop");

        var hoster = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateNode, "Rechenzentrum");
        var nodeA = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateNode, "Host A");
        var nodeB = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateNode, "Host B");
        var nodeC = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateNode, "Host C");
        var ubuntu = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "Ubuntu 20.04");
        var smokeping = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "Smokeping");

        // Hoster composes all three hosts; each host aggregates the shared OS element
        foreach (var node in new[] { nodeA, nodeB, nodeC })
        {
            await CreateRelationshipAsync(alice, projectId, hoster.Id, node.Id, RelationshipTypes.Composition);
            await CreateRelationshipAsync(alice, projectId, node.Id, ubuntu.Id, RelationshipTypes.Aggregation);
        }
        await CreateRelationshipAsync(alice, projectId, nodeA.Id, smokeping.Id, RelationshipTypes.Composition);

        await CreateRelationshipAsync(alice, projectId, ubuntu.Id, smokepingAppId, RelationshipTypes.Serving);
        await CreateRelationshipAsync(alice, projectId, smokeping.Id, smokepingAppId, RelationshipTypes.Serving);
        await CreateRelationshipAsync(alice, projectId, ubuntu.Id, osOnlyApp.Id, RelationshipTypes.Serving);

        // Single-parent chain: Container -> Docker Engine -> Host D (unchanged behaviour)
        var nodeD = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateNode, "Host D");
        var docker = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "Docker Engine");
        var container = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "Shop-Container");
        await CreateRelationshipAsync(alice, projectId, nodeD.Id, docker.Id, RelationshipTypes.Aggregation);
        await CreateRelationshipAsync(alice, projectId, docker.Id, container.Id, RelationshipTypes.Composition);
        await CreateRelationshipAsync(alice, projectId, container.Id, containerApp.Id, RelationshipTypes.Serving);

        var overview = (await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions))!;

        // Application reaching Host A via Smokeping: only Host A (+ its hoster) is derived, not B/C
        var monitoring = overview.Items.Single(i => i.ElementId == smokepingAppId).Technologies!;
        Assert.Contains(monitoring, t => t.ElementId == ubuntu.Id && t.LinkKind == "DirectServing");
        Assert.Contains(monitoring, t => t.ElementId == smokeping.Id && t.LinkKind == "DirectServing");
        Assert.Contains(monitoring, t => t.ElementId == nodeA.Id && t.LinkKind == "Derived");
        Assert.Contains(monitoring, t => t.ElementId == hoster.Id && t.LinkKind == "Derived");
        Assert.DoesNotContain(monitoring, t => t.ElementId == nodeB.Id || t.ElementId == nodeC.Id);

        // Application served only by the shared OS: host is ambiguous, but the common hoster is still derived
        var intranet = overview.Items.Single(i => i.ElementId == osOnlyApp.Id).Technologies!;
        Assert.Contains(intranet, t => t.ElementId == ubuntu.Id && t.LinkKind == "DirectServing");
        Assert.Contains(intranet, t => t.ElementId == hoster.Id && t.LinkKind == "Derived");
        Assert.DoesNotContain(intranet, t => t.ElementId == nodeA.Id || t.ElementId == nodeB.Id || t.ElementId == nodeC.Id);

        // Single-parent chain still derives every hosting ancestor
        var shop = overview.Items.Single(i => i.ElementId == containerApp.Id).Technologies!;
        Assert.Contains(shop, t => t.ElementId == container.Id && t.LinkKind == "DirectServing");
        Assert.Contains(shop, t => t.ElementId == docker.Id && t.LinkKind == "Derived");
        Assert.Contains(shop, t => t.ElementId == nodeD.Id && t.LinkKind == "Derived");
        Assert.Equal(3, shop.Count);

        // Technology portfolio mirrors the same links
        Assert.Empty(overview.Technologies!.Single(t => t.ElementId == nodeB.Id).LinkedApplications);
        Assert.Equal(2, overview.Technologies!.Single(t => t.ElementId == hoster.Id).LinkedApplications.Count);
    }

    [Fact]
    public async Task Portfolio_Stewardship_DerivedTechnologies_IncludeOperatingSystemServingDerivedHost()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, pkgId, shopAppId) = await CreateProjectWithAppAsync(alice, "Shop");
        var otherAppId = (await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Intranet")).Id;

        // Shared OS element serving two hosts; each host runs its own Docker Engine with one container
        var debian = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "Debian 12");
        var nodeA = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateNode, "docker-1");
        var nodeB = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateNode, "docker-2");
        var dockerA = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "Docker Engine (docker-1)");
        var dockerB = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "Docker Engine (docker-2)");
        var containerA = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "shop-1");
        var containerB = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "intranet-1");
        var wireGuard = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "WireGuard");

        await CreateRelationshipAsync(alice, projectId, debian.Id, nodeA.Id, RelationshipTypes.Serving);
        await CreateRelationshipAsync(alice, projectId, debian.Id, nodeB.Id, RelationshipTypes.Serving);
        await CreateRelationshipAsync(alice, projectId, nodeA.Id, dockerA.Id, RelationshipTypes.Aggregation);
        await CreateRelationshipAsync(alice, projectId, nodeB.Id, dockerB.Id, RelationshipTypes.Aggregation);
        await CreateRelationshipAsync(alice, projectId, dockerA.Id, containerA.Id, RelationshipTypes.Composition);
        await CreateRelationshipAsync(alice, projectId, dockerB.Id, containerB.Id, RelationshipTypes.Composition);
        await CreateRelationshipAsync(alice, projectId, containerA.Id, shopAppId, RelationshipTypes.Serving);
        await CreateRelationshipAsync(alice, projectId, containerB.Id, otherAppId, RelationshipTypes.Serving);
        // Sibling software aggregated by the host is not a platform dependency of its applications
        await CreateRelationshipAsync(alice, projectId, nodeA.Id, wireGuard.Id, RelationshipTypes.Aggregation);

        // Service-to-service chains are not followed
        var dns = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateTechnologyService, "DNS");
        var registrar = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateTechnologyService, "Domain-Registrierung");
        await CreateRelationshipAsync(alice, projectId, registrar.Id, dns.Id, RelationshipTypes.Serving);
        await CreateRelationshipAsync(alice, projectId, dns.Id, shopAppId, RelationshipTypes.Serving);

        var overview = (await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions))!;

        var shop = overview.Items.Single(i => i.ElementId == shopAppId).Technologies!;
        Assert.Contains(shop, t => t.ElementId == containerA.Id && t.LinkKind == "DirectServing");
        Assert.Contains(shop, t => t.ElementId == dns.Id && t.LinkKind == "DirectServing");
        Assert.Contains(shop, t => t.ElementId == dockerA.Id && t.LinkKind == "Derived");
        Assert.Contains(shop, t => t.ElementId == nodeA.Id && t.LinkKind == "Derived");
        Assert.Contains(shop, t => t.ElementId == debian.Id && t.LinkKind == "Derived");
        Assert.DoesNotContain(shop, t => t.ElementId == nodeB.Id || t.ElementId == dockerB.Id);
        Assert.DoesNotContain(shop, t => t.ElementId == wireGuard.Id || t.ElementId == registrar.Id);
        Assert.Equal(5, shop.Count);

        var intranet = overview.Items.Single(i => i.ElementId == otherAppId).Technologies!;
        Assert.Contains(intranet, t => t.ElementId == debian.Id && t.LinkKind == "Derived");
        Assert.Contains(intranet, t => t.ElementId == nodeB.Id && t.LinkKind == "Derived");
        Assert.DoesNotContain(intranet, t => t.ElementId == nodeA.Id);

        // Technology portfolio lists both applications for the shared OS
        Assert.Equal(2, overview.Technologies!.Single(t => t.ElementId == debian.Id).LinkedApplications.Count);
    }

    [Fact]
    public async Task Portfolio_Stewardship_ActivePlateauSwitching_And_TargetStatusValidation()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, pkgId, appId) = await CreateProjectWithAppAsync(alice, "Kernbankensystem");
        var plateau2027 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMatePlateau, "Plateau 2027");
        var plateau2029 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMatePlateau, "Plateau 2029");
        var capability = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Zahlungsverkehr");

        // Foreign project plateau for cross-project rejection test
        var (otherProjectId, otherPkgId, _) = await CreateProjectWithAppAsync(alice, "Fremd-App");
        var foreignPlateau = await CreateElementAsync(alice, otherProjectId, otherPkgId, ElementTypes.ArchiMatePlateau, "Fremdes Plateau");

        // Reject non-plateau and cross-project plateau references (400)
        var nonPlateauResp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/active-plateau",
            new UpdateActivePlateauRequest(capability.Id));
        Assert.Equal(HttpStatusCode.BadRequest, nonPlateauResp.StatusCode);

        var foreignPlateauResp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/active-plateau",
            new UpdateActivePlateauRequest(foreignPlateau.Id));
        Assert.Equal(HttpStatusCode.BadRequest, foreignPlateauResp.StatusCode);

        var badTargetStatusPlateau = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/plateaus/{foreignPlateau.Id}",
            new SetApplicationPlateauStatusRequest(PortfolioTargetStatuses.InTarget));
        Assert.Equal(HttpStatusCode.BadRequest, badTargetStatusPlateau.StatusCode);

        // Select Plateau 2027 as active
        var active1Resp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/active-plateau",
            new UpdateActivePlateauRequest(plateau2027.Id, "Zielbild 2027 aktiviert"));
        active1Resp.EnsureSuccessStatusCode();
        var ov1 = (await active1Resp.Content.ReadFromJsonAsync<PortfolioOverviewDto>(JsonOptions))!;
        Assert.Equal(plateau2027.Id, ov1.Config.ActivePlateauElementId);
        Assert.Equal("Plateau 2027", ov1.Config.ActivePlateauTitle);

        // Store distinct statuses for Plateau 2027 (InTarget) and Plateau 2029 (OutOfTarget)
        var set2027 = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/plateaus/{plateau2027.Id}",
            new SetApplicationPlateauStatusRequest(PortfolioTargetStatuses.InTarget));
        set2027.EnsureSuccessStatusCode();
        var itemAfter2027 = (await set2027.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions))!;
        Assert.Equal(PortfolioTargetStatuses.InTarget, itemAfter2027.ActivePlateauTargetStatus);

        var set2029 = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/plateaus/{plateau2029.Id}",
            new SetApplicationPlateauStatusRequest(PortfolioTargetStatuses.OutOfTarget));
        set2029.EnsureSuccessStatusCode();
        var itemStill2027 = (await set2029.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions))!;
        Assert.Equal(PortfolioTargetStatuses.InTarget, itemStill2027.ActivePlateauTargetStatus);
        Assert.Equal(2, itemStill2027.PlateauStatuses!.Count);

        // Switch active plateau to Plateau 2029 -> ActivePlateauTargetStatus switches to OutOfTarget!
        var active2Resp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/active-plateau",
            new UpdateActivePlateauRequest(plateau2029.Id, "Wechsel auf Zielbild 2029"));
        active2Resp.EnsureSuccessStatusCode();
        var ov2 = (await active2Resp.Content.ReadFromJsonAsync<PortfolioOverviewDto>(JsonOptions))!;
        var appIn2029 = Assert.Single(ov2.Items);
        Assert.Equal(plateau2029.Id, ov2.Config.ActivePlateauElementId);
        Assert.Equal(PortfolioTargetStatuses.OutOfTarget, appIn2029.ActivePlateauTargetStatus);

        // Clear target status for Plateau 2029 -> becomes null (unknown)
        var clear2029 = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/plateaus/{plateau2029.Id}",
            new SetApplicationPlateauStatusRequest(null));
        clear2029.EnsureSuccessStatusCode();
        var itemCleared = (await clear2029.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions))!;
        Assert.Null(itemCleared.ActivePlateauTargetStatus);
        Assert.Single(itemCleared.PlateauStatuses!);
    }

    [Fact]
    public async Task Portfolio_Stewardship_MultipleExceptions_LinkValidation_Patch_Close_And_Delete()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, pkgId, appId) = await CreateProjectWithAppAsync(alice, "Altsystem-Archiv");
        var constraint = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateConstraint, "TLS 1.2 Übergangsfrist");
        var assessment = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateAssessment, "Sicherheitsbewertung Q3");
        var capability = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Archivierung");

        var (otherProjId, otherPkgId, _) = await CreateProjectWithAppAsync(alice, "Fremd");
        var foreignConstraint = await CreateElementAsync(alice, otherProjId, otherPkgId, ElementTypes.ArchiMateConstraint, "Fremde Vorgabe");

        // Reject invalid link type (Capability) and foreign-project Constraint
        var badTypeResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/exceptions",
            new CreateApplicationExceptionRequest("Ungültig", "Falscher Typ", "2027-06-30", capability.Id));
        Assert.Equal(HttpStatusCode.BadRequest, badTypeResp.StatusCode);

        var foreignLinkResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/exceptions",
            new CreateApplicationExceptionRequest("Fremd", "Anderes Projekt", "2027-06-30", foreignConstraint.Id));
        Assert.Equal(HttpStatusCode.BadRequest, foreignLinkResp.StatusCode);

        // Create two exceptions for the same application (Constraint + Assessment)
        var create1 = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/exceptions",
            new CreateApplicationExceptionRequest("Ausnahme 1", "Übergangsbetrieb", "2027-06-30", constraint.Id));
        Assert.Equal(HttpStatusCode.Created, create1.StatusCode);

        var create2 = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/exceptions",
            new CreateApplicationExceptionRequest("Ausnahme 2", "Audit-Befund offen", "2027-12-31", assessment.Id));
        Assert.Equal(HttpStatusCode.Created, create2.StatusCode);
        var itemWith2 = (await create2.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions))!;
        Assert.Equal(2, itemWith2.Exceptions!.Count);
        var ex1 = itemWith2.Exceptions.Single(e => e.Title == "Ausnahme 1");
        var ex2 = itemWith2.Exceptions.Single(e => e.Title == "Ausnahme 2");
        Assert.Equal(constraint.Id, ex1.LinkedElementId);
        Assert.Equal(assessment.Id, ex2.LinkedElementId);
        Assert.True(ex1.IsOpen);
        Assert.True(ex2.IsOpen);

        // PATCH omitting linkedElementId keeps it; explicit null clears expiresAt
        var patchEx1 = await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/exceptions/{ex1.Id}",
            new { rationale = "Aktualisierte Begründung", expiresAt = (string?)null });
        patchEx1.EnsureSuccessStatusCode();
        var itemAfterPatch = (await patchEx1.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions))!;
        var updatedEx1 = itemAfterPatch.Exceptions!.Single(e => e.Id == ex1.Id);
        Assert.Equal("Aktualisierte Begründung", updatedEx1.Rationale);
        Assert.Equal(constraint.Id, updatedEx1.LinkedElementId);
        Assert.Null(updatedEx1.ExpiresAt);

        // Close ex1 -> stamps ClosedAt and marks IsOpen == false
        var closeEx1 = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/exceptions/{ex1.Id}/close",
            new CloseApplicationExceptionRequest("2026-11-27", "Behoben"));
        closeEx1.EnsureSuccessStatusCode();
        var itemAfterClose = (await closeEx1.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions))!;
        var closedEx1 = itemAfterClose.Exceptions!.Single(e => e.Id == ex1.Id);
        Assert.False(closedEx1.IsOpen);
        Assert.Equal(new DateOnly(2026, 11, 27), closedEx1.ClosedAt);

        // Delete ex2 -> only ex1 remains
        var delEx2 = await alice.DeleteAsync($"/api/projects/{projectId}/portfolio/elements/{appId}/exceptions/{ex2.Id}");
        delEx2.EnsureSuccessStatusCode();
        var itemAfterDelete = (await delEx2.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions))!;
        Assert.Single(itemAfterDelete.Exceptions!);

        // History records Created, Updated, Closed, Deleted
        var history = (await alice.GetFromJsonAsync<List<PortfolioHistoryEntryDto>>(
            $"/api/projects/{projectId}/portfolio/history", JsonOptions))!;
        Assert.Contains(history, h => h.ChangeType == PortfolioHistoryChangeTypes.ExceptionCreated);
        Assert.Contains(history, h => h.ChangeType == PortfolioHistoryChangeTypes.ExceptionUpdated);
        Assert.Contains(history, h => h.ChangeType == PortfolioHistoryChangeTypes.ExceptionClosed);
        Assert.Contains(history, h => h.ChangeType == PortfolioHistoryChangeTypes.ExceptionDeleted);
    }

    [Fact]
    public async Task Portfolio_Stewardship_ModelReview_TimestampsStrictlySeparatedFromEditsAndTimeAssessment()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, pkgId, appId) = await CreateProjectWithAppAsync(alice, "HR-System");
        var cap = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Personalverwaltung");

        // 1. Confirm review on Application -> sets LastReviewedAt WITHOUT creating TIME LastAssessedAt or touching UpdatedAt
        var wsBefore = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        var updatedAtBefore = wsBefore.Elements.Single(e => e.Id == appId).UpdatedAt;

        var confirmApp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/review/confirm",
            new ConfirmElementReviewRequest("2026-10-15", "Modellprüfung Q4"));
        confirmApp.EnsureSuccessStatusCode();
        var reviewItem = (await confirmApp.Content.ReadFromJsonAsync<ModelElementReviewItemDto>(JsonOptions))!;
        Assert.Equal(new DateOnly(2026, 10, 15), reviewItem.LastReviewedAt);

        var ovAfterReview = (await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions))!;
        var appAfterReview = Assert.Single(ovAfterReview.Items);
        Assert.Equal(new DateOnly(2026, 10, 15), appAfterReview.LastReviewedAt);
        Assert.Null(appAfterReview.LastAssessedAt); // TIME assessment still untouched!

        var wsAfterReview = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        Assert.Equal(updatedAtBefore, wsAfterReview.Elements.Single(e => e.Id == appId).UpdatedAt);

        // 2. Normal element edit updates UpdatedAt WITHOUT altering LastReviewedAt
        await Task.Delay(25);
        var normalEdit = await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/elements/{appId}",
            new { description = "Aktualisierte Beschreibung" });
        normalEdit.EnsureSuccessStatusCode();
        var editedEl = (await normalEdit.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Equal(new DateOnly(2026, 10, 15), editedEl.LastReviewedAt);
        Assert.True(editedEl.UpdatedAt >= updatedAtBefore);

        // 3. TIME assessment sets LastAssessedAt WITHOUT altering LastReviewedAt
        var bizCrit = ovAfterReview.Config.Criteria.First(c => c.Dimension == PortfolioDimensions.Business);
        var techCrit = ovAfterReview.Config.Criteria.First(c => c.Dimension == PortfolioDimensions.Technical);
        var timeResp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{appId}/assessment",
            new UpdateApplicationAssessmentRequest([new CriterionScoreInput(bizCrit.Id, 4), new CriterionScoreInput(techCrit.Id, 4)]));
        timeResp.EnsureSuccessStatusCode();
        var afterTime = (await timeResp.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions))!;
        Assert.NotNull(afterTime.LastAssessedAt);
        Assert.Equal(new DateOnly(2026, 10, 15), afterTime.LastReviewedAt);

        // 4. Confirm review on non-application element (Capability) + explicit clear via PATCH
        var confirmCap = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{cap.Id}/review/confirm",
            new ConfirmElementReviewRequest("2026-11-01"));
        confirmCap.EnsureSuccessStatusCode();
        Assert.Equal(new DateOnly(2026, 11, 1), (await confirmCap.Content.ReadFromJsonAsync<ModelElementReviewItemDto>(JsonOptions))!.LastReviewedAt);

        var clearCap = await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{cap.Id}/review",
            new { lastReviewedAt = (string?)null });
        clearCap.EnsureSuccessStatusCode();
        Assert.Null((await clearCap.Content.ReadFromJsonAsync<ModelElementReviewItemDto>(JsonOptions))!.LastReviewedAt);
    }

    [Fact]
    public async Task Portfolio_Stewardship_CapabilityCoverageRedundancy_And_SeparateFlowsAndInterfaces()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, pkgId, crmAId) = await CreateProjectWithAppAsync(alice, "CRM Nord");
        var crmB = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "CRM Süd");
        var erp = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "ERP Core");
        var capCustomer = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Kundenmanagement");
        var capUncovered = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Risikoanalyse");
        var crmApi = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationInterface, "CRM REST API");

        // Direct Realization App -> Capability (2 apps realize Kundenmanagement => redundant!)
        await CreateRelationshipAsync(alice, projectId, crmAId, capCustomer.Id, RelationshipTypes.Realization);
        await CreateRelationshipAsync(alice, projectId, crmB.Id, capCustomer.Id, RelationshipTypes.Realization);
        // Separate Application Interface & Flow relationships
        await CreateRelationshipAsync(alice, projectId, crmAId, crmApi.Id, RelationshipTypes.Composition);
        await CreateRelationshipAsync(alice, projectId, crmAId, erp.Id, RelationshipTypes.Flow, "Kundenstamm-Sync");

        var overview = (await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions))!;

        // Capability coverage & redundancy
        var custCov = overview.CapabilityCoverage!.Single(c => c.ElementId == capCustomer.Id);
        Assert.True(custCov.IsRedundant);
        Assert.False(custCov.IsUncovered);
        Assert.Equal(2, custCov.RealizingApplications.Count);

        var uncov = overview.CapabilityCoverage!.Single(c => c.ElementId == capUncovered.Id);
        Assert.True(uncov.IsUncovered);
        Assert.Empty(uncov.RealizingApplications);

        // CRM Nord has capability, interface, and outgoing flow separated cleanly; ERP has missing capability flagged
        var crmAItem = overview.Items.Single(i => i.ElementId == crmAId);
        var erpItem = overview.Items.Single(i => i.ElementId == erp.Id);
        Assert.Single(crmAItem.Capabilities!);
        Assert.DoesNotContain("Capability", crmAItem.MissingFields!);
        Assert.Contains(crmAItem.ApplicationInterfaces!, i => i.ElementId == crmApi.Id);
        Assert.Contains(crmAItem.Flows!, f => f.Direction == "Outgoing" && f.OtherElementId == erp.Id && f.Name == "Kundenstamm-Sync");

        Assert.Empty(erpItem.Capabilities!);
        Assert.Contains("Capability", erpItem.MissingFields!);
        Assert.Contains(erpItem.Flows!, f => f.Direction == "Incoming" && f.OtherElementId == crmAId);
    }

    [Fact]
    public async Task Portfolio_Stewardship_Rbac_PackageBoundaries_OwnerOnlyPlateau_And_TenantIsolation()
    {
        using var admin = await CreateAuthedClientAsync("admin@example.com", "Admin1234!");
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");

        var (projectId, primaryPkgId, primaryAppId) = await CreateProjectWithAppAsync(alice, "Zentrale App");
        var ws = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        var rootId = ws.ModelRoots[0].Id;

        // Create teams
        var deptTeam = (await (await admin.PostAsJsonAsync("/api/admin/teams", new { name = $"StewardDept-{Guid.NewGuid():N}", description = "" }))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var foreignTeam = (await (await admin.PostAsJsonAsync("/api/admin/teams", new { name = $"StewardForeign-{Guid.NewGuid():N}", description = "" }))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        var deptEmail = $"sdept-{Guid.NewGuid():N}@example.com";
        var commenterEmail = $"scomm-{Guid.NewGuid():N}@example.com";
        var viewerEmail = $"sview-{Guid.NewGuid():N}@example.com";
        var outsiderEmail = $"sout-{Guid.NewGuid():N}@example.com";

        (await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest(deptEmail, "Dept Editor", "User1234!", false, deptTeam.Id, TeamRoles.Editor))).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest(commenterEmail, "Commenter", "User1234!", false, ws.Project.TeamId, TeamRoles.Commenter))).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest(viewerEmail, "Viewer", "User1234!", false, ws.Project.TeamId, TeamRoles.Viewer))).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest(outsiderEmail, "Outsider", "User1234!", false, foreignTeam.Id, TeamRoles.Editor))).EnsureSuccessStatusCode();

        // Share project with deptTeam (Editor) and assign primaryPkgId to owner team so deptTeam cannot edit it
        (await alice.PutAsJsonAsync($"/api/projects/{projectId}/shares/{deptTeam.Id}", new UpsertProjectTeamShareRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();
        (await alice.PatchAsJsonAsync($"/api/projects/{projectId}/packages/{primaryPkgId}", new { ownerTeamId = ws.Project.TeamId })).EnsureSuccessStatusCode();

        var plateau = await CreateElementAsync(alice, projectId, primaryPkgId, ElementTypes.ArchiMatePlateau, "Zielbild 2028");
        var primaryTech = await CreateElementAsync(alice, projectId, primaryPkgId, ElementTypes.ArchiMateSystemSoftware, "Zentral-DB");

        var deptPkg = (await (await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/packages",
            new CreatePackageRequest(rootId, null, "Fachbereich A", "", null, deptTeam.Id)))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var deptApp = await CreateElementAsync(alice, projectId, deptPkg.Id, ElementTypes.ArchiMateApplicationComponent, "Fachbereichs-App");
        var deptTech = await CreateElementAsync(alice, projectId, deptPkg.Id, ElementTypes.ArchiMateNode, "Fachbereichs-Server");

        using var outsider = await CreateAuthedClientAsync(outsiderEmail, "User1234!");
        using var viewer = await CreateAuthedClientAsync(viewerEmail, "User1234!");
        using var commenter = await CreateAuthedClientAsync(commenterEmail, "User1234!");
        using var deptEditor = await CreateAuthedClientAsync(deptEmail, "User1234!");

        // 1. Outsider gets 404 (anti-probing) on all new endpoints
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PutAsJsonAsync($"/api/projects/{projectId}/portfolio/active-plateau", new UpdateActivePlateauRequest(plateau.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PutAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{primaryAppId}/plateaus/{plateau.Id}", new SetApplicationPlateauStatusRequest(PortfolioTargetStatuses.InTarget))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{primaryAppId}/exceptions", new CreateApplicationExceptionRequest("X", "Y"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/technologies/{primaryTech.Id}", new { technologyStandardStatus = TechnologyStandardStatuses.Approved })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{primaryAppId}/review/confirm", new ConfirmElementReviewRequest())).StatusCode);

        // 2. Viewer & Commenter can read overview (200) but get 403 on every write
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"/api/projects/{projectId}/portfolio")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await commenter.GetAsync($"/api/projects/{projectId}/portfolio")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{primaryAppId}/review/confirm", new ConfirmElementReviewRequest())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await commenter.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/technologies/{primaryTech.Id}", new { technologyStandardStatus = TechnologyStandardStatuses.Approved })).StatusCode);

        // 3. Shared-team Editor CANNOT set active plateau (Project-Owner-Team only -> 403)
        Assert.Equal(HttpStatusCode.Forbidden, (await deptEditor.PutAsJsonAsync($"/api/projects/{projectId}/portfolio/active-plateau", new UpdateActivePlateauRequest(plateau.Id))).StatusCode);

        // 4. Shared-team Editor gets 403 on foreign-package elements, 200/201 on own-package elements
        Assert.Equal(HttpStatusCode.Forbidden, (await deptEditor.PutAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{primaryAppId}/plateaus/{plateau.Id}", new SetApplicationPlateauStatusRequest(PortfolioTargetStatuses.InTarget))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await deptEditor.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/technologies/{primaryTech.Id}", new { technologyStandardStatus = TechnologyStandardStatuses.Approved })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await deptEditor.PostAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{primaryAppId}/review/confirm", new ConfirmElementReviewRequest())).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await deptEditor.PutAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{deptApp.Id}/plateaus/{plateau.Id}", new SetApplicationPlateauStatusRequest(PortfolioTargetStatuses.Transition))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await deptEditor.PostAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{deptApp.Id}/exceptions", new CreateApplicationExceptionRequest("Eigene Ausnahme", "Begründet"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await deptEditor.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/technologies/{deptTech.Id}", new { technologyStandardStatus = TechnologyStandardStatuses.Trial })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await deptEditor.PostAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{deptTech.Id}/review/confirm", new ConfirmElementReviewRequest("2026-11-20"))).StatusCode);
    }

    [Fact]
    public async Task Portfolio_Stewardship_JsonRoundTrip_PreservesAllNewFieldsAndRemapsIds()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (sourceProjectId, pkgId, appId) = await CreateProjectWithAppAsync(alice, "Vertragsverwaltung");
        var plateauA = await CreateElementAsync(alice, sourceProjectId, pkgId, ElementTypes.ArchiMatePlateau, "Plateau 2027");
        var plateauB = await CreateElementAsync(alice, sourceProjectId, pkgId, ElementTypes.ArchiMatePlateau, "Plateau 2030");
        var constraint = await CreateElementAsync(alice, sourceProjectId, pkgId, ElementTypes.ArchiMateConstraint, "DSGVO Vorgabe");
        var tech = await CreateElementAsync(alice, sourceProjectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "Oracle 19c");
        var cap = await CreateElementAsync(alice, sourceProjectId, pkgId, ElementTypes.ArchiMateCapability, "Vertragsmanagement");

        await CreateRelationshipAsync(alice, sourceProjectId, appId, cap.Id, RelationshipTypes.Realization);
        await CreateRelationshipAsync(alice, sourceProjectId, tech.Id, appId, RelationshipTypes.Serving);

        // Populate every new stewardship field
        (await alice.PutAsJsonAsync($"/api/projects/{sourceProjectId}/portfolio/active-plateau", new UpdateActivePlateauRequest(plateauB.Id))).EnsureSuccessStatusCode();
        (await alice.PatchAsJsonAsync($"/api/projects/{sourceProjectId}/portfolio/elements/{appId}/metadata", new
        {
            endOfLifeDate = "2029-12-31",
            actualIntroductionDate = "2018-03-15",
            actualRetirementDate = "2030-06-30"
        })).EnsureSuccessStatusCode();
        (await alice.PutAsJsonAsync($"/api/projects/{sourceProjectId}/portfolio/elements/{appId}/plateaus/{plateauA.Id}", new SetApplicationPlateauStatusRequest(PortfolioTargetStatuses.Transition))).EnsureSuccessStatusCode();
        (await alice.PutAsJsonAsync($"/api/projects/{sourceProjectId}/portfolio/elements/{appId}/plateaus/{plateauB.Id}", new SetApplicationPlateauStatusRequest(PortfolioTargetStatuses.OutOfTarget))).EnsureSuccessStatusCode();

        var exResp = await alice.PostAsJsonAsync($"/api/projects/{sourceProjectId}/portfolio/elements/{appId}/exceptions",
            new CreateApplicationExceptionRequest("Altlizenz", "Laufzeit bis Migration", "2028-06-30", constraint.Id, "2026-11-25"));
        exResp.EnsureSuccessStatusCode();

        (await alice.PatchAsJsonAsync($"/api/projects/{sourceProjectId}/portfolio/technologies/{tech.Id}", new
        {
            vendorSupportEndDate = "2027-04-30",
            technologyStandardStatus = TechnologyStandardStatuses.Restricted
        })).EnsureSuccessStatusCode();

        (await alice.PostAsJsonAsync($"/api/projects/{sourceProjectId}/portfolio/elements/{tech.Id}/review/confirm",
            new ConfirmElementReviewRequest("2026-11-10"))).EnsureSuccessStatusCode();
        (await alice.PostAsJsonAsync($"/api/projects/{sourceProjectId}/portfolio/elements/{appId}/review/confirm",
            new ConfirmElementReviewRequest("2026-11-12"))).EnsureSuccessStatusCode();

        // Export JSON
        var exportResp = await alice.GetAsync($"/api/projects/{sourceProjectId}/export");
        exportResp.EnsureSuccessStatusCode();
        var exportedJson = await exportResp.Content.ReadAsStringAsync();

        // Import into a brand new empty project (forces UUID remapping)
        var targetProj = (await (await alice.PostAsJsonAsync(
            "/api/projects",
            new CreateProjectRequest($"StewardshipRoundTrip-{Guid.NewGuid():N}", "Importziel")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        using var importContent = new StringContent(exportedJson, Encoding.UTF8, "application/json");
        var importResp = await alice.PostAsync($"/api/projects/{targetProj.Id}/import", importContent);
        importResp.EnsureSuccessStatusCode();

        var imported = (await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{targetProj.Id}/portfolio", JsonOptions))!;
        Assert.Equal("Plateau 2030", imported.Config.ActivePlateauTitle);
        Assert.NotNull(imported.Config.ActivePlateauElementId);
        Assert.NotEqual(plateauB.Id, imported.Config.ActivePlateauElementId); // UUID remapped!

        var impApp = Assert.Single(imported.Items);
        Assert.Equal(new DateOnly(2029, 12, 31), impApp.EndOfLifeDate);
        Assert.Equal(new DateOnly(2018, 3, 15), impApp.ActualIntroductionDate);
        Assert.Equal(new DateOnly(2030, 6, 30), impApp.ActualRetirementDate);
        Assert.Equal(new DateOnly(2026, 11, 12), impApp.LastReviewedAt);
        Assert.Equal(PortfolioTargetStatuses.OutOfTarget, impApp.ActivePlateauTargetStatus);
        Assert.Equal(2, impApp.PlateauStatuses!.Count);

        var impEx = Assert.Single(impApp.Exceptions!);
        Assert.Equal("Altlizenz", impEx.Title);
        Assert.Equal(new DateOnly(2028, 6, 30), impEx.ExpiresAt);
        Assert.Equal(new DateOnly(2026, 11, 25), impEx.ClosedAt);
        Assert.Equal("DSGVO Vorgabe", impEx.LinkedElementTitle);
        Assert.NotEqual(constraint.Id, impEx.LinkedElementId); // Remapped!

        var impTech = Assert.Single(imported.Technologies!);
        Assert.Equal(new DateOnly(2027, 4, 30), impTech.VendorSupportEndDate);
        Assert.Equal(TechnologyStandardStatuses.Restricted, impTech.TechnologyStandardStatus);
        Assert.Equal(new DateOnly(2026, 11, 10), impTech.LastReviewedAt);
        Assert.Single(impTech.LinkedApplications);
    }

    [Fact]
    public async Task Portfolio_McpTools_StewardshipReadWrite_And_ScopeFiltering()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, pkgId, appId) = await CreateProjectWithAppAsync(alice, "E-Commerce");
        var plateau = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMatePlateau, "Zielbild 2028");
        var tech = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "Redis 7");
        var constraint = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateConstraint, "PCI-DSS");
        await CreateRelationshipAsync(alice, projectId, tech.Id, appId, RelationshipTypes.Serving);

        // 1. Read-only PAT exposes stewardship read tools only
        var readPat = (await (await alice.PostAsJsonAsync(
            "/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Read-Only-Stewardship", [McpScopes.Read], projectId, 7)))
            .Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;

        using var readMcp = _factory.CreateClient();
        readMcp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", readPat.RawToken);
        readMcp.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var readListResp = await readMcp.PostAsJsonAsync($"/api/projects/{projectId}/mcp", new { jsonrpc = "2.0", id = 1, method = "tools/list" });
        readListResp.EnsureSuccessStatusCode();
        using (var doc = JsonDocument.Parse(await readListResp.Content.ReadAsStringAsync()))
        {
            var names = doc.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
                .Select(t => t.GetProperty("name").GetString()!).ToHashSet();
            Assert.Contains("get_application_portfolio", names);
            Assert.Contains("get_technology_portfolio", names);
            Assert.Contains("get_model_review_status", names);
            Assert.DoesNotContain("set_application_target_status", names);
            Assert.DoesNotContain("manage_application_exception", names);
            Assert.DoesNotContain("update_technology_governance", names);
            Assert.DoesNotContain("mark_element_reviewed", names);
        }

        // 2. Read+Write PAT exercises every stewardship tool end-to-end
        var writePat = (await (await alice.PostAsJsonAsync(
            "/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Write-Stewardship", [McpScopes.Read, McpScopes.Write], projectId, 7)))
            .Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;

        using var mcp = _factory.CreateClient();
        mcp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", writePat.RawToken);
        mcp.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        async Task<JsonDocument> CallToolAsync(string name, object args)
        {
            var resp = await mcp.PostAsJsonAsync($"/api/projects/{projectId}/mcp", new
            {
                jsonrpc = "2.0",
                id = Guid.NewGuid().ToString("N"),
                method = "tools/call",
                @params = new { name, arguments = args }
            });
            resp.EnsureSuccessStatusCode();
            using var envelope = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var result = envelope.RootElement.GetProperty("result");
            Assert.False(result.GetProperty("isError").GetBoolean(), $"MCP tool {name} returned error: {result.GetProperty("content")[0].GetProperty("text").GetString()}");
            return JsonDocument.Parse(result.GetProperty("content")[0].GetProperty("text").GetString()!);
        }

        // Activate plateau via update_application_portfolio_config
        using (await CallToolAsync("update_application_portfolio_config", new
        {
            activePlateauElementId = plateau.Id.ToString("D"),
            justification = "MCP Zielbild"
        })) { }

        // Set application dates via assess_application_portfolio
        using (await CallToolAsync("assess_application_portfolio", new
        {
            elementId = appId.ToString("D"),
            endOfLifeDate = "2029-09-30",
            actualIntroductionDate = "2022-01-15"
        })) { }

        // Set target status
        using (await CallToolAsync("set_application_target_status", new
        {
            elementId = appId.ToString("D"),
            plateauElementId = plateau.Id.ToString("D"),
            targetStatus = PortfolioTargetStatuses.InTarget
        })) { }

        // Create & close exception
        string exceptionId;
        using (var exCreatedDoc = await CallToolAsync("manage_application_exception", new
        {
            action = "create",
            elementId = appId.ToString("D"),
            title = "PCI Übergang",
            rationale = "Tokenisierung in Arbeit",
            expiresAt = "2027-06-30",
            linkedElementId = constraint.Id.ToString("D")
        }))
        {
            exceptionId = exCreatedDoc.RootElement.GetProperty("exceptions")[0].GetProperty("id").GetString()!;
        }

        using (await CallToolAsync("manage_application_exception", new
        {
            action = "close",
            elementId = appId.ToString("D"),
            exceptionId,
            closedAt = "2026-11-27"
        })) { }

        // Update technology governance
        using (await CallToolAsync("update_technology_governance", new
        {
            elementId = tech.Id.ToString("D"),
            vendorSupportEndDate = "2028-03-31",
            technologyStandardStatus = TechnologyStandardStatuses.Approved
        })) { }

        // Mark element reviewed
        using (await CallToolAsync("mark_element_reviewed", new
        {
            elementId = tech.Id.ToString("D"),
            reviewedAt = "2026-11-26"
        })) { }

        // Read back via MCP read tools
        using (var techDoc = await CallToolAsync("get_technology_portfolio", new { }))
        {
            var t = techDoc.RootElement.GetProperty("technologies")[0];
            Assert.Equal("2028-03-31", t.GetProperty("vendorSupportEndDate").GetString());
            Assert.Equal(TechnologyStandardStatuses.Approved, t.GetProperty("technologyStandardStatus").GetString());
        }

        using (var reviewDoc = await CallToolAsync("get_model_review_status", new { }))
        {
            Assert.Equal(1, reviewDoc.RootElement.GetProperty("reviewedCount").GetInt32());
        }

        using (var detailsDoc = await CallToolAsync("get_element_details", new { elementIdOrTitle = tech.Id.ToString("D") }))
        {
            var root = detailsDoc.RootElement;
            Assert.Equal("2028-03-31", root.GetProperty("vendorSupportEndDate").GetString());
            Assert.Equal("2026-11-26", root.GetProperty("lastReviewedAt").GetString());
        }

        // Verify full state via REST
        var finalOverview = (await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions))!;
        Assert.Equal(plateau.Id, finalOverview.Config.ActivePlateauElementId);
        var finalApp = Assert.Single(finalOverview.Items);
        Assert.Equal(new DateOnly(2029, 9, 30), finalApp.EndOfLifeDate);
        Assert.Equal(PortfolioTargetStatuses.InTarget, finalApp.ActivePlateauTargetStatus);
        var finalEx = Assert.Single(finalApp.Exceptions!);
        Assert.False(finalEx.IsOpen);
        Assert.Equal(new DateOnly(2026, 11, 27), finalEx.ClosedAt);
    }
}
