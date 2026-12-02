using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Xunit;

namespace EaTool.Api.Tests;

/// <summary>
/// Lifecycle planning dates and application succession («Wird abgelöst durch» / «Löst ab»).
/// </summary>
public sealed class PortfolioSuccessionTests : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly TestWebApplicationFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private async Task<HttpClient> LoginAsync(string email, string password)
    {
        var client = _factory.CreateClient();
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        loginResp.EnsureSuccessStatusCode();
        var auth = (await loginResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return client;
    }

    private static async Task<(Guid ProjectId, Guid RootId, Guid PackageId)> CreateProjectAsync(HttpClient client)
    {
        var project = (await (await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest($"Succession-{Guid.NewGuid():N}", "Test"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await client.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("EA", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await client.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Applikationen"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        return (project.Id, root.Id, pkg.Id);
    }

    private static async Task<Guid> CreateAppAsync(HttpClient client, Guid projectId, Guid packageId, string title, string type = ElementTypes.ArchiMateApplicationComponent)
    {
        var resp = await client.PostAsJsonAsync($"/api/projects/{projectId}/elements", new CreateElementRequest(packageId, type, title));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!.Id;
    }

    private static string SuccessorsUrl(Guid projectId, Guid appId) => $"/api/projects/{projectId}/portfolio/elements/{appId}/successors";

    private static async Task<ApplicationPortfolioItemDto> AddSuccessorAsync(HttpClient client, Guid projectId, Guid predId, Guid succId, string? scope = null)
    {
        var resp = await client.PostAsJsonAsync(SuccessorsUrl(projectId, predId), new CreateApplicationSuccessionRequest(succId, scope));
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions))!;
    }

    private static async Task<ApplicationPortfolioItemDto> GetItemAsync(HttpClient client, Guid projectId, Guid appId)
    {
        var overview = (await client.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions))!;
        return overview.Items.Single(i => i.ElementId == appId);
    }

    [Fact]
    public async Task Succession_AcceptanceExample_CrmClassic_ToCrmCloudAndErp()
    {
        using var alice = await LoginAsync("alice@example.com", "Demo1234!");
        var (projectId, _, pkgId) = await CreateProjectAsync(alice);
        var classic = await CreateAppAsync(alice, projectId, pkgId, "CRM Classic");
        var cloud = await CreateAppAsync(alice, projectId, pkgId, "CRM Cloud");
        var erp = await CreateAppAsync(alice, projectId, pkgId, "ERP");

        // Planned retirement only; missing-field count is not affected by planned dates / open succession
        var before = await GetItemAsync(alice, projectId, classic);
        var metaResp = await alice.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{classic}/metadata",
            new { plannedRetirementDate = "2027-12-31", lifecycleStatus = PortfolioLifecycleStatuses.PhaseOut });
        metaResp.EnsureSuccessStatusCode();
        var afterMeta = (await metaResp.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions))!;
        Assert.Equal(new DateOnly(2027, 12, 31), afterMeta.PlannedRetirementDate);
        Assert.False(afterMeta.RetiredWithoutSuccessor);
        Assert.Empty(afterMeta.Successors!);
        Assert.DoesNotContain(afterMeta.MissingFields!, f => f.StartsWith("Planned", StringComparison.Ordinal));
        Assert.Equal(before.MissingFields!.Count - 1, afterMeta.MissingFields!.Count); // only LifecycleStatus got filled

        await AddSuccessorAsync(alice, projectId, classic, cloud, "Kundenstammdaten");
        var withBoth = await AddSuccessorAsync(alice, projectId, classic, erp, "  Fakturierung  ");
        Assert.Equal(2, withBoth.Successors!.Count);
        Assert.Contains(withBoth.Successors!, s => s.SuccessorTitle == "ERP" && s.Scope == "Fakturierung");

        var cloudItem = await GetItemAsync(alice, projectId, cloud);
        var cloudPred = Assert.Single(cloudItem.Predecessors!);
        Assert.Equal("CRM Classic", cloudPred.PredecessorTitle);
        Assert.Equal("Kundenstammdaten", cloudPred.Scope);
        var erpPred = Assert.Single((await GetItemAsync(alice, projectId, erp)).Predecessors!);
        Assert.Equal("Fakturierung", erpPred.Scope);

        // Update scope
        var cloudSucc = withBoth.Successors!.Single(s => s.SuccessorElementId == cloud);
        var patchResp = await alice.PatchAsJsonAsync($"{SuccessorsUrl(projectId, classic)}/{cloudSucc.Id}", new { scope = "Kundenstamm & Kontakte" });
        patchResp.EnsureSuccessStatusCode();
        Assert.Equal("Kundenstamm & Kontakte", (await GetItemAsync(alice, projectId, cloud)).Predecessors!.Single().Scope);

        // Removing one keeps the other
        var delResp = await alice.DeleteAsync($"{SuccessorsUrl(projectId, classic)}/{cloudSucc.Id}?justification=Projekt%20gestoppt");
        delResp.EnsureSuccessStatusCode();
        var afterDelete = (await delResp.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions))!;
        Assert.Equal(erp, Assert.Single(afterDelete.Successors!).SuccessorElementId);
        Assert.Empty((await GetItemAsync(alice, projectId, cloud)).Predecessors!);

        // Setting the actual retirement keeps the planned date
        var retireResp = await alice.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{classic}/metadata",
            new { actualRetirementDate = "2028-03-31", lifecycleStatus = PortfolioLifecycleStatuses.Retired });
        retireResp.EnsureSuccessStatusCode();
        var retired = (await retireResp.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions))!;
        Assert.Equal(new DateOnly(2027, 12, 31), retired.PlannedRetirementDate);
        Assert.Equal(new DateOnly(2028, 3, 31), retired.ActualRetirementDate);

        // History
        var history = (await alice.GetFromJsonAsync<List<PortfolioHistoryEntryDto>>(
            $"/api/projects/{projectId}/portfolio/history?elementId={classic}", JsonOptions))!;
        Assert.Equal(2, history.Count(h => h.ChangeType == PortfolioHistoryChangeTypes.SuccessionCreated));
        Assert.Single(history, h => h.ChangeType == PortfolioHistoryChangeTypes.SuccessionUpdated);
        Assert.Contains(history, h => h.ChangeType == PortfolioHistoryChangeTypes.SuccessionDeleted && h.Justification == "Projekt gestoppt");
    }

    [Fact]
    public async Task PlannedDates_Validation_ChronologicalOrder_SameDayAllowed_EolIndependent()
    {
        using var alice = await LoginAsync("alice@example.com", "Demo1234!");
        var (projectId, _, pkgId) = await CreateProjectAsync(alice);
        var app = await CreateAppAsync(alice, projectId, pkgId, "Lager");
        var url = $"/api/projects/{projectId}/portfolio/elements/{app}/metadata";

        // Full set with same-day go-live / phase-out, EoL before everything (independent)
        var ok = await alice.PatchAsJsonAsync(url, new
        {
            plannedIntroductionStartDate = "2026-01-01",
            plannedGoLiveDate = "2026-06-01",
            plannedPhaseOutStartDate = "2026-06-01",
            plannedRetirementDate = "2030-12-31",
            endOfLifeDate = "2020-01-01",
            actualIntroductionDate = "2031-01-01"
        });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        // Violation against stored values (subset patch) → 400
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PatchAsJsonAsync(url, new { plannedGoLiveDate = "2025-12-31" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PatchAsJsonAsync(url, new { plannedRetirementDate = "2026-05-31" })).StatusCode);

        // Clearing the middle dates allows a non-adjacent subset that is still ordered
        Assert.Equal(HttpStatusCode.OK, (await alice.PatchAsJsonAsync(url, new { plannedGoLiveDate = (string?)null, plannedPhaseOutStartDate = (string?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PatchAsJsonAsync(url, new { plannedRetirementDate = "2025-01-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PatchAsJsonAsync(url, new { plannedGoLiveDate = "31.12.2026" })).StatusCode);

        var item = await GetItemAsync(alice, projectId, app);
        Assert.Equal(new DateOnly(2026, 1, 1), item.PlannedIntroductionStartDate);
        Assert.Null(item.PlannedGoLiveDate);
        Assert.Null(item.PlannedPhaseOutStartDate);
        Assert.Equal(new DateOnly(2030, 12, 31), item.PlannedRetirementDate);
    }

    [Fact]
    public async Task Succession_Validation_SelfDuplicateCycleTypeAndRetiredWithoutSuccessor()
    {
        using var alice = await LoginAsync("alice@example.com", "Demo1234!");
        var (projectId, _, pkgId) = await CreateProjectAsync(alice);
        var a = await CreateAppAsync(alice, projectId, pkgId, "A");
        var b = await CreateAppAsync(alice, projectId, pkgId, "B");
        var c = await CreateAppAsync(alice, projectId, pkgId, "C");
        var d = await CreateAppAsync(alice, projectId, pkgId, "D");
        var cap = await CreateAppAsync(alice, projectId, pkgId, "Fähigkeit", ElementTypes.ArchiMateCapability);

        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync(SuccessorsUrl(projectId, a), new CreateApplicationSuccessionRequest(a))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync(SuccessorsUrl(projectId, a), new CreateApplicationSuccessionRequest(cap))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync(SuccessorsUrl(projectId, a), new CreateApplicationSuccessionRequest(b, new string('x', 501)))).StatusCode);

        await AddSuccessorAsync(alice, projectId, a, b);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync(SuccessorsUrl(projectId, a), new CreateApplicationSuccessionRequest(b))).StatusCode);
        // Direct cycle B → A
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync(SuccessorsUrl(projectId, b), new CreateApplicationSuccessionRequest(a))).StatusCode);
        // Multi-step cycle A → B → C → A
        await AddSuccessorAsync(alice, projectId, b, c);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync(SuccessorsUrl(projectId, c), new CreateApplicationSuccessionRequest(a))).StatusCode);
        // Diamond is fine (DAG)
        await AddSuccessorAsync(alice, projectId, a, c);

        // PATCH re-pointing into a cycle → 400; harmless re-point → 200
        var cItem = await GetItemAsync(alice, projectId, c);
        await AddSuccessorAsync(alice, projectId, c, d);
        var cToD = (await GetItemAsync(alice, projectId, c)).Successors!.Single();
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PatchAsJsonAsync($"{SuccessorsUrl(projectId, c)}/{cToD.Id}", new { successorElementId = a })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PatchAsJsonAsync($"{SuccessorsUrl(projectId, c)}/{cToD.Id}", new { successorElementId = (Guid?)null })).StatusCode);
        Assert.Equal(2, cItem.Predecessors!.Count);

        // retiredWithoutSuccessor vs successors — both directions
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{a}/metadata", new { retiredWithoutSuccessor = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{d}/metadata", new { retiredWithoutSuccessor = true })).StatusCode);
        Assert.True((await GetItemAsync(alice, projectId, d)).RetiredWithoutSuccessor);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync(SuccessorsUrl(projectId, d), new CreateApplicationSuccessionRequest(b))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{d}/metadata", new { retiredWithoutSuccessor = false })).StatusCode);

        // Wrong predecessor in URL → 404
        Assert.Equal(HttpStatusCode.NotFound, (await alice.DeleteAsync($"{SuccessorsUrl(projectId, a)}/{cToD.Id}")).StatusCode);

        // Element type change is blocked while part of a succession
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/elements/{d}", new { elementType = ElementTypes.ArchiMateApplicationService })).StatusCode);

        // Deleting an element cleans up successions on both sides
        (await alice.DeleteAsync($"/api/projects/{projectId}/elements/{b}")).EnsureSuccessStatusCode();
        Assert.Equal(c, Assert.Single((await GetItemAsync(alice, projectId, a)).Successors!).SuccessorElementId);
        Assert.Equal(a, Assert.Single((await GetItemAsync(alice, projectId, c)).Predecessors!).PredecessorElementId);
    }

    [Fact]
    public async Task Succession_Rbac_TenantIsolation_RoleAndPackageBoundaries()
    {
        using var admin = await LoginAsync("admin@example.com", "Admin1234!");
        using var alice = await LoginAsync("alice@example.com", "Demo1234!");
        var (projectId, rootId, primaryPkgId) = await CreateProjectAsync(alice);
        var ws = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        var primaryApp = await CreateAppAsync(alice, projectId, primaryPkgId, "Zentral");
        var otherPrimaryApp = await CreateAppAsync(alice, projectId, primaryPkgId, "Zentral Neu");

        var deptTeam = (await (await admin.PostAsJsonAsync("/api/admin/teams", new { name = $"SuccDept-{Guid.NewGuid():N}", description = "" }))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var foreignTeam = (await (await admin.PostAsJsonAsync("/api/admin/teams", new { name = $"SuccForeign-{Guid.NewGuid():N}", description = "" }))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var deptEmail = $"succdept-{Guid.NewGuid():N}@example.com";
        var commenterEmail = $"succcomm-{Guid.NewGuid():N}@example.com";
        var viewerEmail = $"succview-{Guid.NewGuid():N}@example.com";
        var outsiderEmail = $"succout-{Guid.NewGuid():N}@example.com";
        (await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest(deptEmail, "Dept", "User1234!", false, deptTeam.Id, TeamRoles.Editor))).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest(commenterEmail, "Comm", "User1234!", false, ws.Project.TeamId, TeamRoles.Commenter))).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest(viewerEmail, "View", "User1234!", false, ws.Project.TeamId, TeamRoles.Viewer))).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest(outsiderEmail, "Out", "User1234!", false, foreignTeam.Id, TeamRoles.Editor))).EnsureSuccessStatusCode();

        (await alice.PutAsJsonAsync($"/api/projects/{projectId}/shares/{deptTeam.Id}", new UpsertProjectTeamShareRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();
        (await alice.PatchAsJsonAsync($"/api/projects/{projectId}/packages/{primaryPkgId}", new { ownerTeamId = ws.Project.TeamId })).EnsureSuccessStatusCode();
        var deptPkg = (await (await alice.PostAsJsonAsync($"/api/projects/{projectId}/packages",
            new CreatePackageRequest(rootId, null, "Fachbereich", "", null, deptTeam.Id))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var deptApp = await CreateAppAsync(alice, projectId, deptPkg.Id, "Fach-App");

        using var outsider = await LoginAsync(outsiderEmail, "User1234!");
        using var viewer = await LoginAsync(viewerEmail, "User1234!");
        using var commenter = await LoginAsync(commenterEmail, "User1234!");
        using var dept = await LoginAsync(deptEmail, "User1234!");

        var req = new CreateApplicationSuccessionRequest(otherPrimaryApp);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsJsonAsync(SuccessorsUrl(projectId, primaryApp), req)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync(SuccessorsUrl(projectId, primaryApp), req)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await commenter.PostAsJsonAsync(SuccessorsUrl(projectId, primaryApp), req)).StatusCode);
        // Dept editor cannot edit a foreign-department predecessor …
        Assert.Equal(HttpStatusCode.Forbidden, (await dept.PostAsJsonAsync(SuccessorsUrl(projectId, primaryApp), new CreateApplicationSuccessionRequest(deptApp))).StatusCode);
        // … but may pick a successor in another department package of the same project
        Assert.Equal(HttpStatusCode.Created, (await dept.PostAsJsonAsync(SuccessorsUrl(projectId, deptApp), new CreateApplicationSuccessionRequest(primaryApp, "Alles"))).StatusCode);
        Assert.Equal("Fach-App", Assert.Single((await GetItemAsync(alice, projectId, primaryApp)).Predecessors!).PredecessorTitle);
    }

    [Fact]
    public async Task Succession_JsonRoundTrip_RemapsIds_ValidatesAndAcceptsLegacyFiles()
    {
        using var alice = await LoginAsync("alice@example.com", "Demo1234!");
        var (sourceId, _, pkgId) = await CreateProjectAsync(alice);
        var classic = await CreateAppAsync(alice, sourceId, pkgId, "CRM Classic");
        var cloud = await CreateAppAsync(alice, sourceId, pkgId, "CRM Cloud");
        var erp = await CreateAppAsync(alice, sourceId, pkgId, "ERP");
        var legacy = await CreateAppAsync(alice, sourceId, pkgId, "Altsystem");

        (await alice.PatchAsJsonAsync($"/api/projects/{sourceId}/portfolio/elements/{classic}/metadata", new
        {
            plannedIntroductionStartDate = "2015-01-01",
            plannedGoLiveDate = "2015-06-01",
            plannedPhaseOutStartDate = "2027-01-01",
            plannedRetirementDate = "2027-12-31"
        })).EnsureSuccessStatusCode();
        (await alice.PatchAsJsonAsync($"/api/projects/{sourceId}/portfolio/elements/{legacy}/metadata", new { retiredWithoutSuccessor = true })).EnsureSuccessStatusCode();
        await AddSuccessorAsync(alice, sourceId, classic, cloud, "Kundenstammdaten");
        await AddSuccessorAsync(alice, sourceId, classic, erp, "Fakturierung");

        var exported = await (await alice.GetAsync($"/api/projects/{sourceId}/export")).Content.ReadAsStringAsync();

        // Import into a new project: UUIDs collide with the source project and are remapped
        var target = (await (await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest($"Target-{Guid.NewGuid():N}", "")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        using (var content = new StringContent(exported, Encoding.UTF8, "application/json"))
        {
            (await alice.PostAsync($"/api/projects/{target.Id}/import", content)).EnsureSuccessStatusCode();
        }

        var overview = (await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{target.Id}/portfolio", JsonOptions))!;
        var imported = overview.Items.Single(i => i.Title == "CRM Classic");
        Assert.NotEqual(classic, imported.ElementId);
        Assert.Equal(new DateOnly(2015, 6, 1), imported.PlannedGoLiveDate);
        Assert.Equal(new DateOnly(2027, 12, 31), imported.PlannedRetirementDate);
        Assert.Equal(2, imported.Successors!.Count);
        Assert.All(imported.Successors!, s => Assert.NotEqual(cloud, s.SuccessorElementId));
        Assert.All(imported.Successors!, s => Assert.NotEqual(erp, s.SuccessorElementId));
        Assert.Contains(imported.Successors!, s => s.SuccessorTitle == "ERP" && s.Scope == "Fakturierung");
        var importedCloud = overview.Items.Single(i => i.Title == "CRM Cloud");
        Assert.Equal(imported.ElementId, Assert.Single(importedCloud.Predecessors!).PredecessorElementId);
        Assert.True(overview.Items.Single(i => i.Title == "Altsystem").RetiredWithoutSuccessor);
        // Original succession untouched
        Assert.Equal(2, (await GetItemAsync(alice, sourceId, classic)).Successors!.Count);
        Assert.True((await GetItemAsync(alice, sourceId, legacy)).RetiredWithoutSuccessor);

        // Invalid import payloads: cycle, contradiction, wrong order
        async Task AssertImportRejectedAsync(Action<JsonObject> mutate)
        {
            var doc = JsonNode.Parse(exported)!.AsObject();
            mutate(doc);
            var target = (await (await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest($"Bad-{Guid.NewGuid():N}", "")))
                .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
            using var content = new StringContent(doc.ToJsonString(), Encoding.UTF8, "application/json");
            var resp = await alice.PostAsync($"/api/projects/{target.Id}/import", content);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        }

        JsonObject AssessmentOf(JsonObject doc, Guid id) => doc["applicationPortfolio"]!["assessments"]!.AsArray()
            .Select(n => n!.AsObject()).Single(n => Guid.Parse(n["elementId"]!.GetValue<string>()) == id);

        await AssertImportRejectedAsync(doc =>
        {
            var cloudAssessment = new JsonObject
            {
                ["elementId"] = cloud.ToString(),
                ["successors"] = new JsonArray(new JsonObject { ["successorElementId"] = classic.ToString() })
            };
            doc["applicationPortfolio"]!["assessments"]!.AsArray().Add(cloudAssessment);
        });
        await AssertImportRejectedAsync(doc => AssessmentOf(doc, classic)["retiredWithoutSuccessor"] = true);
        await AssertImportRejectedAsync(doc => AssessmentOf(doc, classic)["plannedGoLiveDate"] = "2014-01-01");
        await AssertImportRejectedAsync(doc => AssessmentOf(doc, classic)["successors"]!.AsArray()
            .Add(new JsonObject { ["successorElementId"] = classic.ToString() }));

        // Legacy file without the new fields still imports with empty planned dates & open succession
        var legacyDoc = JsonNode.Parse(exported)!.AsObject();
        foreach (var node in legacyDoc["applicationPortfolio"]!["assessments"]!.AsArray())
        {
            var obj = node!.AsObject();
            foreach (var key in new[] { "plannedIntroductionStartDate", "plannedGoLiveDate", "plannedPhaseOutStartDate", "plannedRetirementDate", "retiredWithoutSuccessor", "successors" })
            {
                obj.Remove(key);
            }
        }
        var legacyTarget = (await (await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest($"Legacy-{Guid.NewGuid():N}", "")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        using (var content = new StringContent(legacyDoc.ToJsonString(), Encoding.UTF8, "application/json"))
        {
            (await alice.PostAsync($"/api/projects/{legacyTarget.Id}/import", content)).EnsureSuccessStatusCode();
        }
        var legacyOverview = (await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{legacyTarget.Id}/portfolio", JsonOptions))!;
        Assert.All(legacyOverview.Items, i =>
        {
            Assert.Null(i.PlannedRetirementDate);
            Assert.False(i.RetiredWithoutSuccessor);
            Assert.Empty(i.Successors!);
            Assert.Empty(i.Predecessors!);
        });
    }
}
