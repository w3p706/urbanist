using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using EaTool.Api.Services;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class CapabilityPortfolioTests : IDisposable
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

    private async Task<(Guid ProjectId, Guid PackageId)> CreateProjectWithPackageAsync(
        HttpClient client,
        string prefix = "CapPortfolio",
        Guid? teamId = null)
    {
        var projResp = await client.PostAsJsonAsync(
            "/api/projects",
            new CreateProjectRequest($"{prefix}-{Guid.NewGuid():N}", "Capability Test", teamId));
        projResp.EnsureSuccessStatusCode();
        var project = (await projResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var rootResp = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("EA", ModelNotations.ArchiMate));
        rootResp.EnsureSuccessStatusCode();
        var root = (await rootResp.Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        var pkgResp = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Capabilities"));
        pkgResp.EnsureSuccessStatusCode();
        var pkg = (await pkgResp.Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        return (project.Id, pkg.Id);
    }

    private async Task<ModelElementDto> CreateElementAsync(
        HttpClient client,
        Guid projectId,
        Guid packageId,
        string elementType,
        string title,
        string description = "")
    {
        var resp = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/elements",
            new CreateElementRequest(packageId, elementType, title, "", description));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
    }

    private async Task CreateRelAsync(
        HttpClient client,
        Guid projectId,
        Guid sourceId,
        Guid targetId,
        string relType)
    {
        var resp = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/relationships",
            new CreateRelationshipRequest(sourceId, targetId, relType));
        resp.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Hierarchy_DomainInheritance_DeduplicatedRollup_CoverageTiers_TechHealth_And_Lineage()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, pkgId) = await CreateProjectWithPackageAsync(alice);

        // L1 -> L2 -> L3 hierarchy + cycle (L3 -> L1 ignored gracefully)
        var l1 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Kundenmanagement", "L1 Domäne");
        var l2 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Vertragsverwaltung", "L2 Capability");
        var l3 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Vertragsverlängerung", "L3 Capability");
        var whiteSpot = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Partnermanagement", "Ohne Apps");

        await CreateRelAsync(alice, projectId, l1.Id, l2.Id, RelationshipTypes.Composition);
        await CreateRelAsync(alice, projectId, l2.Id, l3.Id, RelationshipTypes.Aggregation);
        // Add cycle L3 -> L1 (Aggregation) to verify cycle protection
        await CreateRelAsync(alice, projectId, l3.Id, l1.Id, RelationshipTypes.Aggregation);

        // Set DomainRole on L1 only -> inherited to L2 and L3
        var patchL1 = await alice.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/capabilities/{l1.Id}", new
        {
            domainRole = CapabilityDomainRoles.Core,
            strategicImportance = 5,
            justification = "Domäne gesetzt"
        });
        patchL1.EnsureSuccessStatusCode();

        // Applications: App A linked to both L2 and L3 (must be deduplicated in L1/L2 rollup cost!), App B expired EoL, App C Retired
        var appA = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "CRM Core");
        var appB = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Vertragsportal");
        var appC = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Legacy Vertrags-Tool");

        await CreateRelAsync(alice, projectId, appA.Id, l2.Id, RelationshipTypes.Realization);
        await CreateRelAsync(alice, projectId, appA.Id, l3.Id, RelationshipTypes.Realization);
        await CreateRelAsync(alice, projectId, appB.Id, l2.Id, RelationshipTypes.Realization);
        await CreateRelAsync(alice, projectId, appC.Id, l2.Id, RelationshipTypes.Realization);

        // Seed portfolio config to obtain a technical criterion ID
        var initOverview = (await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions))!;
        var techCrit = initOverview.Config.Criteria.First(c => c.Dimension == PortfolioDimensions.Technical);

        (await alice.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{appA.Id}/metadata", new
        {
            annualOperatingCost = 1000m,
            lifecycleStatus = PortfolioLifecycleStatuses.Active,
        })).EnsureSuccessStatusCode();
        (await alice.PutAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{appA.Id}/assessment",
            new UpdateApplicationAssessmentRequest([new CriterionScoreInput(techCrit.Id, 4)]))).EnsureSuccessStatusCode();

        (await alice.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{appB.Id}/metadata", new
        {
            annualOperatingCost = 500m,
            lifecycleStatus = PortfolioLifecycleStatuses.Active,
            endOfLifeDate = "2020-01-01", // past EoL -> triggers risk count + health factor
        })).EnsureSuccessStatusCode();
        (await alice.PutAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{appB.Id}/assessment",
            new UpdateApplicationAssessmentRequest([new CriterionScoreInput(techCrit.Id, 2)]))).EnsureSuccessStatusCode();

        (await alice.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{appC.Id}/metadata", new
        {
            annualOperatingCost = 9000m,
            lifecycleStatus = PortfolioLifecycleStatuses.Retired, // Excluded from active count and rollup!
        })).EnsureSuccessStatusCode();

        // Lineage elements
        var goal = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateGoal, "Kundenbindung");
        var vs = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateValueStream, "Lead-to-Renewal");
        var proc = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateBusinessProcess, "Vertragsprüfung");
        var dataObj = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateDataObject, "Vertragsdaten");
        var actor = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateBusinessActor, "Vertrieb Innendienst");
        var wp = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateWorkPackage, "CRM Rollout");

        await CreateRelAsync(alice, projectId, l2.Id, goal.Id, RelationshipTypes.Realization);
        await CreateRelAsync(alice, projectId, l2.Id, vs.Id, RelationshipTypes.Serving);
        await CreateRelAsync(alice, projectId, proc.Id, l2.Id, RelationshipTypes.Realization);
        await CreateRelAsync(alice, projectId, proc.Id, dataObj.Id, RelationshipTypes.Access);
        await CreateRelAsync(alice, projectId, l2.Id, actor.Id, RelationshipTypes.Association);
        await CreateRelAsync(alice, projectId, wp.Id, l2.Id, RelationshipTypes.Association);

        var overview = (await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions))!;
        Assert.NotNull(overview.Capabilities);
        var capL1 = Assert.Single(overview.Capabilities!, c => c.ElementId == l1.Id);
        var capL2 = Assert.Single(overview.Capabilities!, c => c.ElementId == l2.Id);
        var capL3 = Assert.Single(overview.Capabilities!, c => c.ElementId == l3.Id);
        var capWhite = Assert.Single(overview.Capabilities!, c => c.ElementId == whiteSpot.Id);

        Assert.Equal(1, capL1.Level);
        Assert.Equal(2, capL2.Level);
        Assert.Equal(3, capL3.Level);

        Assert.Equal(CapabilityDomainRoles.Core, capL1.EffectiveDomainRole);
        Assert.Equal(CapabilityDomainRoles.Core, capL2.EffectiveDomainRole);
        Assert.Equal(CapabilityDomainRoles.Core, capL3.EffectiveDomainRole);

        // App C is Retired -> excluded; App A + App B = 2 -> Overlap, cost = 1000 + 500 = 1500 (deduplicated!)
        Assert.Equal(2, capL2.ActiveApplicationCount);
        Assert.Equal("Overlap", capL2.CoverageStatus);
        Assert.Equal(1500m, capL2.RollupAnnualCost);
        Assert.Equal(1500m, capL1.RollupAnnualCost);
        Assert.Equal(1, capL2.RiskApplicationCount);

        // Derived technology health should exist and incorporate both app scores and EoL risk penalty (< average 3.0)
        Assert.NotNull(capL2.DerivedTechnologyHealth);
        Assert.True(capL2.DerivedTechnologyHealth < 3.0m);
        Assert.NotEmpty(capL2.TechnologyHealthFactors);

        // Lineage assertions
        Assert.Contains(capL2.GoalsAndOutcomes, g => g.ElementId == goal.Id);
        Assert.Contains(capL2.ValueStreams, v => v.ElementId == vs.Id);
        Assert.Contains(capL2.BusinessProcesses, p => p.ElementId == proc.Id);
        Assert.Contains(capL2.DataObjects, d => d.ElementId == dataObj.Id);
        Assert.Contains(capL2.ResourcesAndActors, r => r.ElementId == actor.Id);
        Assert.Contains(capL2.WorkPackagesAndGaps, w => w.ElementId == wp.Id);

        // L3 has App A -> Covered; whiteSpot has 0 -> WhiteSpot
        Assert.Equal("Covered", capL3.CoverageStatus);
        Assert.Equal("WhiteSpot", capWhite.CoverageStatus);

        // Add 3rd active app to L2 -> Redundant (3+)
        var appD = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Zusatz-CRM");
        await CreateRelAsync(alice, projectId, appD.Id, l2.Id, RelationshipTypes.Realization);
        var updatedOverview = (await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions))!;
        Assert.Equal("Redundant", updatedOverview.Capabilities!.Single(c => c.ElementId == l2.Id).CoverageStatus);
    }

    [Fact]
    public async Task RestEndpoints_Rbac_PartialPatchNullClearing_And_History()
    {
        using var admin = await CreateAuthedClientAsync("admin@example.com", "Admin1234!");
        var teamResp = await admin.PostAsJsonAsync("/api/admin/teams", new CreateTeamRequest($"TeamA-{Guid.NewGuid():N}", "Team A"));
        teamResp.EnsureSuccessStatusCode();
        var teamAId = (await teamResp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();

        var viewerCreate = await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest($"viewer-{Guid.NewGuid():N}@example.com", "Vera Viewer", "Password123!", false, teamAId, TeamRoles.Viewer));
        viewerCreate.EnsureSuccessStatusCode();
        var viewerEmail = (await viewerCreate.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("email").GetString()!;

        var editorCreate = await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest($"editor-{Guid.NewGuid():N}@example.com", "Eddy Editor", "Password123!", false, teamAId, TeamRoles.Editor));
        editorCreate.EnsureSuccessStatusCode();
        var editorEmail = (await editorCreate.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("email").GetString()!;

        var teamBResp = await admin.PostAsJsonAsync("/api/admin/teams", new CreateTeamRequest($"TeamB-{Guid.NewGuid():N}", "Team B"));
        var teamBId = (await teamBResp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();
        var outsiderCreate = await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest($"out-{Guid.NewGuid():N}@example.com", "Otto Outsider", "Password123!", false, teamBId, TeamRoles.Editor));
        var outsiderEmail = (await outsiderCreate.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("email").GetString()!;

        using var editor = await CreateAuthedClientAsync(editorEmail, "Password123!");
        using var viewer = await CreateAuthedClientAsync(viewerEmail, "Password123!");
        using var outsider = await CreateAuthedClientAsync(outsiderEmail, "Password123!");

        var (projectId, pkgId) = await CreateProjectWithPackageAsync(editor, "CapRbac", teamAId);
        var cap = await CreateElementAsync(editor, projectId, pkgId, ElementTypes.ArchiMateCapability, "Abrechnung", "Fakturierung");
        var plateau = await CreateElementAsync(editor, projectId, pkgId, ElementTypes.ArchiMatePlateau, "Plateau 2028");

        // Outsider receives 404 (anti-probing), Viewer receives 403 on write
        var outResp = await outsider.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/capabilities/{cap.Id}", new { strategicImportance = 4 });
        Assert.Equal(HttpStatusCode.NotFound, outResp.StatusCode);

        var viewerPatch = await viewer.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/capabilities/{cap.Id}", new { strategicImportance = 4 });
        Assert.Equal(HttpStatusCode.Forbidden, viewerPatch.StatusCode);

        var viewerDecision = await viewer.PutAsJsonAsync($"/api/projects/{projectId}/portfolio/capabilities/{cap.Id}/plateaus/{plateau.Id}",
            new SetCapabilityPlateauDecisionRequest(CapabilityPlateauDecisions.Improve));
        Assert.Equal(HttpStatusCode.Forbidden, viewerDecision.StatusCode);

        // Editor patches maturity & override, then clears override explicitly with null while keeping domainRole
        var p1 = await editor.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/capabilities/{cap.Id}", new
        {
            domainRole = CapabilityDomainRoles.Core,
            differentiation = CapabilityDifferentiations.Differentiating,
            paceLayer = CapabilityPaceLayers.Differentiation,
            sourcingStrategy = CapabilitySourcingStrategies.Inhouse,
            strategicImportance = 5,
            processMaturity = 3,
            targetProcessMaturity = 5,
            technologyMaturityOverride = 4,
            targetTechnologyMaturity = 5,
            justification = "Initialbewertung"
        });
        p1.EnsureSuccessStatusCode();
        var item1 = (await p1.Content.ReadFromJsonAsync<CapabilityPortfolioItemDto>(JsonOptions))!;
        Assert.Equal(5, item1.StrategicImportance);
        Assert.Equal(4, item1.TechnologyMaturityOverride);
        Assert.Equal(4.0m, item1.EffectiveTechnologyMaturity);
        Assert.Equal(CapabilityDomainRoles.Core, item1.DomainRole);

        // Partial update clearing technologyMaturityOverride with explicit null while omitting domainRole
        var p2Resp = await editor.PatchAsync(
            $"/api/projects/{projectId}/portfolio/capabilities/{cap.Id}",
            new StringContent("""{"technologyMaturityOverride":null,"justification":"Override entfernen"}""", Encoding.UTF8, "application/json"));
        p2Resp.EnsureSuccessStatusCode();
        var item2 = (await p2Resp.Content.ReadFromJsonAsync<CapabilityPortfolioItemDto>(JsonOptions))!;
        Assert.Null(item2.TechnologyMaturityOverride);
        Assert.Equal(CapabilityDomainRoles.Core, item2.DomainRole);

        // Set & clear plateau decision
        var putDec = await editor.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/capabilities/{cap.Id}/plateaus/{plateau.Id}",
            new SetCapabilityPlateauDecisionRequest(CapabilityPlateauDecisions.Start, "Neuaufbau", "Roadmap"));
        putDec.EnsureSuccessStatusCode();
        var decItem = (await putDec.Content.ReadFromJsonAsync<CapabilityPortfolioItemDto>(JsonOptions))!;
        Assert.Contains(decItem.PlateauDecisions, d => d.PlateauElementId == plateau.Id && d.Decision == CapabilityPlateauDecisions.Start);

        // History contains both assessment and plateau decision updates
        var history = (await editor.GetFromJsonAsync<List<PortfolioHistoryEntryDto>>($"/api/projects/{projectId}/portfolio/history", JsonOptions))!;
        Assert.Contains(history, h => h.ChangeType == PortfolioHistoryChangeTypes.CapabilityAssessmentUpdated && h.ElementId == cap.Id);
        Assert.Contains(history, h => h.ChangeType == PortfolioHistoryChangeTypes.CapabilityPlateauDecisionUpdated && h.ElementId == cap.Id);
    }

    [Fact]
    public async Task SharedCore_Catalog_Publish_Adopt_LocalCoverage_And_LocalDecision()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (coreProjId, corePkgId) = await CreateProjectWithPackageAsync(alice, "CoreCatalog");
        var coreCap = await CreateElementAsync(alice, coreProjId, corePkgId, ElementTypes.ArchiMateCapability, "Identitätsverwaltung", "Konzernweite IAM-Fähigkeit");

        // Publish to Mandantenkatalog with capability profile
        var pubResp = await alice.PostAsJsonAsync($"/api/projects/{coreProjId}/elements/{coreCap.Id}/publications",
            new WorkspaceCatalogService.Publication(
                Title: "Identitätsverwaltung",
                Alias: "IAM",
                Description: "Konzernweite IAM-Fähigkeit",
                Category: "Capability",
                ExpectedVersion: 0,
                Owner: "Enterprise Architecture",
                StandardStatus: null,
                StrategicRecommendation: null,
                CapabilityDomainRole: CapabilityDomainRoles.Supporting,
                CapabilityDifferentiation: CapabilityDifferentiations.Commodity,
                CapabilityStrategicImportance: 4));
        pubResp.EnsureSuccessStatusCode();

        // Adopt into consumer workspace and link a local application
        var (deptProjId, deptPkgId) = await CreateProjectWithPackageAsync(alice, "DeptWorkspace");
        var catalogItems = (await alice.GetFromJsonAsync<List<JsonElement>>($"/api/projects/{deptProjId}/catalog", JsonOptions))!;
        var iamEntry = Assert.Single(catalogItems, i => i.GetProperty("title").GetString() == "Identitätsverwaltung");
        Assert.Equal(CapabilityDomainRoles.Supporting, iamEntry.GetProperty("capabilityDomainRole").GetString());
        Assert.Equal(CapabilityDifferentiations.Commodity, iamEntry.GetProperty("capabilityDifferentiation").GetString());
        Assert.Equal(4, iamEntry.GetProperty("capabilityStrategicImportance").GetInt32());

        var entryId = iamEntry.GetProperty("id").GetGuid();
        var adoptResp = await alice.PostAsJsonAsync($"/api/projects/{deptProjId}/catalog-references",
            new WorkspaceCatalogService.Adoption(entryId, deptPkgId));
        adoptResp.EnsureSuccessStatusCode();
        var adoptedDoc = JsonDocument.Parse(await adoptResp.Content.ReadAsStringAsync());
        var adoptedElId = adoptedDoc.RootElement.GetProperty("id").GetGuid();

        var localApp = await CreateElementAsync(alice, deptProjId, deptPkgId, ElementTypes.ArchiMateApplicationComponent, "Abteilungs-SSO");
        var deptPlateau = await CreateElementAsync(alice, deptProjId, deptPkgId, ElementTypes.ArchiMatePlateau, "Dept Ziel 2028");
        await CreateRelAsync(alice, deptProjId, localApp.Id, adoptedElId, RelationshipTypes.Realization);

        var deptOverview = (await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{deptProjId}/portfolio", JsonOptions))!;
        Assert.NotNull(deptOverview.Capabilities);
        var cap = Assert.Single(deptOverview.Capabilities!, c => c.ElementId == adoptedElId);
        Assert.True(cap.IsCatalogReference);
        Assert.False(cap.CanEdit);
        Assert.Equal(CapabilityDomainRoles.Supporting, cap.EffectiveDomainRole);
        Assert.Equal(CapabilityDifferentiations.Commodity, cap.Differentiation);
        Assert.Equal(4, cap.StrategicImportance);
        Assert.Equal(1, cap.ActiveApplicationCount);
        Assert.Equal("Covered", cap.CoverageStatus);

        // Shared core catalog profile cannot be patched in consumer workspace (403)
        var blockedPatch = await alice.PatchAsJsonAsync($"/api/projects/{deptProjId}/portfolio/capabilities/{adoptedElId}",
            new { domainRole = CapabilityDomainRoles.Strategic });
        Assert.Equal(HttpStatusCode.Forbidden, blockedPatch.StatusCode);

        // Local plateau steering decision IS allowed on the adopted capability
        var localDecResp = await alice.PutAsJsonAsync($"/api/projects/{deptProjId}/portfolio/capabilities/{adoptedElId}/plateaus/{deptPlateau.Id}",
            new SetCapabilityPlateauDecisionRequest(CapabilityPlateauDecisions.Keep, "Lokale Abdeckung bleibt"));
        localDecResp.EnsureSuccessStatusCode();
        var updatedCap = (await localDecResp.Content.ReadFromJsonAsync<CapabilityPortfolioItemDto>(JsonOptions))!;
        Assert.Contains(updatedCap.PlateauDecisions, d => d.PlateauElementId == deptPlateau.Id && d.Decision == CapabilityPlateauDecisions.Keep);
    }

    [Fact]
    public async Task JsonExportImport_RoundTrip_CapabilityPortfolio()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (srcProjId, srcPkgId) = await CreateProjectWithPackageAsync(alice, "CapExportSrc");

        var cap = await CreateElementAsync(alice, srcProjId, srcPkgId, ElementTypes.ArchiMateCapability, "Logistiksteuerung", "End-to-End Logistik");
        var plateau = await CreateElementAsync(alice, srcProjId, srcPkgId, ElementTypes.ArchiMatePlateau, "Plateau 2029");

        (await alice.PatchAsJsonAsync($"/api/projects/{srcProjId}/portfolio/capabilities/{cap.Id}", new
        {
            domainRole = CapabilityDomainRoles.Core,
            differentiation = CapabilityDifferentiations.Differentiating,
            paceLayer = CapabilityPaceLayers.Innovation,
            sourcingStrategy = CapabilitySourcingStrategies.StrategicPartner,
            strategicImportance = 5,
            processMaturity = 3,
            targetProcessMaturity = 5,
            dataQualityMaturity = 2,
            targetDataQualityMaturity = 4,
            skillsPeopleMaturity = 4,
            targetSkillsPeopleMaturity = 5,
            automationMaturity = 2,
            targetAutomationMaturity = 4,
            measurabilityMaturity = 3,
            targetMeasurabilityMaturity = 5,
            technologyMaturityOverride = 4,
            targetTechnologyMaturity = 5,
        })).EnsureSuccessStatusCode();

        (await alice.PutAsJsonAsync($"/api/projects/{srcProjId}/portfolio/capabilities/{cap.Id}/plateaus/{plateau.Id}",
            new SetCapabilityPlateauDecisionRequest(CapabilityPlateauDecisions.Improve, "Automatisieren"))).EnsureSuccessStatusCode();

        var exportedJson = await alice.GetStringAsync($"/api/projects/{srcProjId}/export");
        using var exportDoc = JsonDocument.Parse(exportedJson);
        Assert.True(exportDoc.RootElement.TryGetProperty("capabilityPortfolio", out var capPortEl));
        Assert.Single(capPortEl.GetProperty("assessments").EnumerateArray());

        var destProjResp = await alice.PostAsJsonAsync(
            "/api/projects",
            new CreateProjectRequest($"CapImportDest-{Guid.NewGuid():N}", "Import Target"));
        destProjResp.EnsureSuccessStatusCode();
        var destProjId = (await destProjResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!.Id;
        var importResp = await alice.PostAsync(
            $"/api/projects/{destProjId}/import",
            new StringContent(exportedJson, Encoding.UTF8, "application/json"));
        importResp.EnsureSuccessStatusCode();

        var destOverview = (await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{destProjId}/portfolio", JsonOptions))!;
        Assert.NotNull(destOverview.Capabilities);
        var importedCap = Assert.Single(destOverview.Capabilities!, c => c.Title == "Logistiksteuerung");
        Assert.Equal(CapabilityDomainRoles.Core, importedCap.DomainRole);
        Assert.Equal(CapabilityDifferentiations.Differentiating, importedCap.Differentiation);
        Assert.Equal(CapabilityPaceLayers.Innovation, importedCap.PaceLayer);
        Assert.Equal(CapabilitySourcingStrategies.StrategicPartner, importedCap.SourcingStrategy);
        Assert.Equal(5, importedCap.StrategicImportance);
        Assert.Equal(3, importedCap.ProcessMaturity);
        Assert.Equal(5, importedCap.TargetProcessMaturity);
        Assert.Equal(2, importedCap.DataQualityMaturity);
        Assert.Equal(4, importedCap.TechnologyMaturityOverride);
        Assert.Equal(5, importedCap.TargetTechnologyMaturity);
        var importedDec = Assert.Single(importedCap.PlateauDecisions);
        Assert.Equal(CapabilityPlateauDecisions.Improve, importedDec.Decision);
        Assert.Equal("Automatisieren", importedDec.Rationale);
    }

    [Fact]
    public async Task Quality_And_ConsistencyCheck_CapabilityRules()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, pkgId) = await CreateProjectWithPackageAsync(alice, "CapQuality");

        // L1 missing Owner + Description + "How" naming anti-pattern (system token + process verb suffix)
        var sapSystem = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "SAP", "ERP-System");
        var badL1 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "SAP Rechnungen verarbeiten", "");
        var l2 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Rechnungswesen", "Unterfähigkeit");
        var l3 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Kreditoren", "Detail");
        var l4 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Zahlungsfreigabe", "Zu tief");
        await CreateRelAsync(alice, projectId, badL1.Id, l2.Id, RelationshipTypes.Composition);
        await CreateRelAsync(alice, projectId, l2.Id, l3.Id, RelationshipTypes.Composition);
        await CreateRelAsync(alice, projectId, l3.Id, l4.Id, RelationshipTypes.Composition);

        // Commodity capability supported exclusively by an Invest application -> Consistency Rule 7
        var plateau = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMatePlateau, "Plateau 2028");
        var commodityCap = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Gehaltsabrechnung", "Standardprozess");
        var investApp = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Lohn-App");
        await CreateRelAsync(alice, projectId, investApp.Id, commodityCap.Id, RelationshipTypes.Realization);

        (await alice.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/capabilities/{commodityCap.Id}", new
        {
            differentiation = CapabilityDifferentiations.Commodity,
        })).EnsureSuccessStatusCode();
        (await alice.PutAsJsonAsync($"/api/projects/{projectId}/portfolio/capabilities/{commodityCap.Id}/plateaus/{plateau.Id}",
            new SetCapabilityPlateauDecisionRequest(CapabilityPlateauDecisions.Stop))).EnsureSuccessStatusCode();
        (await alice.PutAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{investApp.Id}/recommendation",
            new UpdateManualRecommendationRequest(PortfolioRecommendations.Invest, "Test Invest auf Commodity"))).EnsureSuccessStatusCode();

        var ownership = (await alice.GetFromJsonAsync<ProjectOwnershipOverviewDto>($"/api/projects/{projectId}/governance/ownership", JsonOptions))!;
        var l1Quality = Assert.Single(ownership.Items, i => i.EntityId == badL1.Id);
        Assert.Contains(l1Quality.Issues, i => i.Code == "MISSING_OWNER" && i.Severity == QualitySeverities.Error);
        Assert.Contains(l1Quality.Issues, i => i.Code == "MISSING_DESCRIPTION" && i.Severity == QualitySeverities.Error);
        Assert.Contains(l1Quality.Issues, i => i.Code == "CAPABILITY_NAMING_HOW");

        var l4Quality = Assert.Single(ownership.Items, i => i.EntityId == l4.Id);
        Assert.Contains(l4Quality.Issues, i => i.Code == "CAPABILITY_DEPTH_EXCEEDED");

        var consistency = (await alice.GetFromJsonAsync<ConsistencyCheckResponseDto>($"/api/projects/{projectId}/analysis/consistency", JsonOptions))!;
        var findings = consistency.Checks.SelectMany(c => c.Findings).ToList();
        Assert.Contains(findings, f => f.Code == "CAPABILITY_NAMING_HOW");
        Assert.Contains(findings, f => f.Code == "CAPABILITY_DEPTH_EXCEEDED");
        Assert.Contains(findings, f => f.Code == "INVEST_ON_COMMODITY_OR_STOP_CAPABILITY");
    }

    [Fact]
    public async Task Mcp_Tools_CapabilityPortfolio_ReadAndWrite()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, pkgId) = await CreateProjectWithPackageAsync(alice, "CapMcp");

        var cap = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Betrugsprävention", "Echtzeit-Erkennung");
        var app = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Fraud Engine");
        var plateau = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMatePlateau, "Plateau 2028");
        await CreateRelAsync(alice, projectId, app.Id, cap.Id, RelationshipTypes.Realization);

        // Read-only PAT: lists get_capability_portfolio & check_capability_demand, omits write tools
        var readPat = (await (await alice.PostAsJsonAsync(
            "/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Read-Cap", [McpScopes.Read], projectId, 7)))
            .Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;

        using var readMcp = _factory.CreateClient();
        readMcp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", readPat.RawToken);
        var listResp = await readMcp.PostAsJsonAsync($"/api/projects/{projectId}/mcp", new { jsonrpc = "2.0", id = 1, method = "tools/list" });
        listResp.EnsureSuccessStatusCode();
        using (var doc = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync()))
        {
            var names = doc.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
                .Select(t => t.GetProperty("name").GetString()!).ToHashSet();
            Assert.Contains("get_capability_portfolio", names);
            Assert.Contains("check_capability_demand", names);
            Assert.DoesNotContain("assess_capability_portfolio", names);
            Assert.DoesNotContain("set_capability_plateau_decision", names);
        }

        // Write PAT exercises read & write capability tools
        var writePat = (await (await alice.PostAsJsonAsync(
            "/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Write-Cap", [McpScopes.Read, McpScopes.Write], projectId, 7)))
            .Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;

        using var mcp = _factory.CreateClient();
        mcp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", writePat.RawToken);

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

        using (await CallToolAsync("assess_capability_portfolio", new
        {
            elementId = cap.Id.ToString("D"),
            domainRole = CapabilityDomainRoles.Strategic,
            differentiation = CapabilityDifferentiations.Differentiating,
            strategicImportance = 5,
            processMaturity = 3,
            targetProcessMaturity = 5,
            justification = "MCP Assessment"
        })) { }

        using (await CallToolAsync("set_capability_plateau_decision", new
        {
            elementId = cap.Id.ToString("D"),
            plateauElementId = plateau.Id.ToString("D"),
            decision = CapabilityPlateauDecisions.Improve,
            rationale = "Ausbau ML"
        })) { }

        using (var portfolioDoc = await CallToolAsync("get_capability_portfolio", new { domainRole = CapabilityDomainRoles.Strategic }))
        {
            var items = portfolioDoc.RootElement.GetProperty("capabilities").EnumerateArray().ToList();
            Assert.Single(items);
            Assert.Equal("Betrugsprävention", items[0].GetProperty("title").GetString());
        }

        using (var demandDoc = await CallToolAsync("check_capability_demand", new { demandQuery = "Betrug" }))
        {
            var matches = demandDoc.RootElement.GetProperty("workspaceMatches").EnumerateArray().ToList();
            Assert.NotEmpty(matches);
            Assert.Equal("Betrugsprävention", matches[0].GetProperty("title").GetString());
        }

        var overview = (await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions))!;
        Assert.NotNull(overview.Capabilities);
        var updatedCap = Assert.Single(overview.Capabilities!, c => c.ElementId == cap.Id);
        Assert.Equal(CapabilityDomainRoles.Strategic, updatedCap.DomainRole);
        Assert.Equal(CapabilityDifferentiations.Differentiating, updatedCap.Differentiation);
        Assert.Contains(updatedCap.PlateauDecisions, d => d.PlateauElementId == plateau.Id && d.Decision == CapabilityPlateauDecisions.Improve);
    }
}
