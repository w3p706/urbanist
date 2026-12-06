using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Xunit;

namespace EaTool.Api.Tests;

/// <summary>Technology operating cost: capture on technology elements and equal allocation to the applications that use them.</summary>
public sealed class TechnologyCostAllocationTests : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly TestWebApplicationFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private async Task<HttpClient> CreateAliceAsync()
    {
        var client = _factory.CreateClient();
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("alice@example.com", "Demo1234!"));
        loginResp.EnsureSuccessStatusCode();
        var auth = await loginResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);
        return client;
    }

    private static async Task<(Guid ProjectId, Guid PackageId)> CreateProjectAsync(HttpClient client)
    {
        var project = (await (await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest($"Kosten-{Guid.NewGuid():N}", "Test")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await client.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots", new CreateModelRootRequest("EA", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await client.PostAsJsonAsync($"/api/projects/{project.Id}/packages", new CreatePackageRequest(root.Id, null, "Alles")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        return (project.Id, pkg.Id);
    }

    private static async Task<ModelElementDto> ElAsync(HttpClient c, Guid p, Guid pkg, string type, string title)
    {
        var resp = await c.PostAsJsonAsync($"/api/projects/{p}/elements", new CreateElementRequest(pkg, type, title));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
    }

    private static async Task RelAsync(HttpClient c, Guid p, Guid s, Guid t, string type)
    {
        var resp = await c.PostAsJsonAsync($"/api/projects/{p}/relationships", new CreateRelationshipRequest(s, t, type, ""));
        resp.EnsureSuccessStatusCode();
    }

    private static async Task SetCostAsync(HttpClient c, Guid p, Guid techId, object? cost)
    {
        var resp = await c.PatchAsJsonAsync($"/api/projects/{p}/portfolio/technologies/{techId}", new { technologyAnnualCost = cost });
        Assert.True(resp.IsSuccessStatusCode, await resp.Content.ReadAsStringAsync());
    }

    private static async Task<PortfolioOverviewDto> OverviewAsync(HttpClient c, Guid p) =>
        (await c.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{p}/portfolio", JsonOptions))!;

    [Fact]
    public async Task Patch_SetOmitClearAndValidate_TechnologyAnnualCost()
    {
        using var alice = await CreateAliceAsync();
        var (p, pkg) = await CreateProjectAsync(alice);
        var node = await ElAsync(alice, p, pkg, ElementTypes.ArchiMateNode, "Hetzner CX32");
        var app = await ElAsync(alice, p, pkg, ElementTypes.ArchiMateApplicationComponent, "Shop");

        var setResp = await alice.PatchAsJsonAsync($"/api/projects/{p}/portfolio/technologies/{node.Id}", new { technologyAnnualCost = 1200.5m });
        setResp.EnsureSuccessStatusCode();
        Assert.Equal(1200.5m, (await setResp.Content.ReadFromJsonAsync<TechnologyPortfolioItemDto>(JsonOptions))!.TechnologyAnnualCost);

        // Omitting the field keeps it
        var keep = await alice.PatchAsJsonAsync($"/api/projects/{p}/portfolio/technologies/{node.Id}", new { technologyStandardStatus = TechnologyStandardStatuses.Approved });
        keep.EnsureSuccessStatusCode();
        Assert.Equal(1200.5m, (await keep.Content.ReadFromJsonAsync<TechnologyPortfolioItemDto>(JsonOptions))!.TechnologyAnnualCost);

        // Negative values and non-technology elements are rejected
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PatchAsJsonAsync($"/api/projects/{p}/portfolio/technologies/{node.Id}", new { technologyAnnualCost = -1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PatchAsJsonAsync($"/api/projects/{p}/portfolio/technologies/{app.Id}", new { technologyAnnualCost = 10 })).StatusCode);

        // Explicit null clears it
        var clear = await alice.PatchAsJsonAsync($"/api/projects/{p}/portfolio/technologies/{node.Id}", new { technologyAnnualCost = (decimal?)null });
        clear.EnsureSuccessStatusCode();
        Assert.Null((await clear.Content.ReadFromJsonAsync<TechnologyPortfolioItemDto>(JsonOptions))!.TechnologyAnnualCost);
    }

    [Fact]
    public async Task Allocation_EqualShares_DeduplicatedAcrossPaths_AndRetiredExcluded()
    {
        using var alice = await CreateAliceAsync();
        var (p, pkg) = await CreateProjectAsync(alice);
        var appA = await ElAsync(alice, p, pkg, ElementTypes.ArchiMateApplicationComponent, "A");
        var appB = await ElAsync(alice, p, pkg, ElementTypes.ArchiMateApplicationComponent, "B");
        var appC = await ElAsync(alice, p, pkg, ElementTypes.ArchiMateApplicationComponent, "C");
        var node = await ElAsync(alice, p, pkg, ElementTypes.ArchiMateNode, "Server");
        var service = await ElAsync(alice, p, pkg, ElementTypes.ArchiMateTechnologyService, "Hosting-Paket");
        var os = await ElAsync(alice, p, pkg, ElementTypes.ArchiMateSystemSoftware, "Debian");

        // A reaches the node directly AND via the hosting service realized by it; B and C only via the service
        await RelAsync(alice, p, node.Id, service.Id, RelationshipTypes.Realization);
        await RelAsync(alice, p, node.Id, appA.Id, RelationshipTypes.Serving);
        await RelAsync(alice, p, service.Id, appA.Id, RelationshipTypes.Serving);
        await RelAsync(alice, p, service.Id, appB.Id, RelationshipTypes.Serving);
        await RelAsync(alice, p, service.Id, appC.Id, RelationshipTypes.Serving);
        // Operating system serves the node: derived host of every app that reaches the node
        await RelAsync(alice, p, os.Id, node.Id, RelationshipTypes.Serving);

        await SetCostAsync(alice, p, node.Id, 1200);
        await SetCostAsync(alice, p, os.Id, 300);

        // Own cost on app A
        (await alice.PatchAsJsonAsync($"/api/projects/{p}/portfolio/elements/{appA.Id}/metadata", new { annualOperatingCost = 500 })).EnsureSuccessStatusCode();

        var o = await OverviewAsync(alice, p);
        var a = o.Items.Single(i => i.ElementId == appA.Id);
        var b = o.Items.Single(i => i.ElementId == appB.Id);

        // Node (1200) and OS (300) are each counted exactly once per application, shared by 3 applications
        Assert.Equal(500m, a.AllocatedTechnologyCost);
        Assert.Equal(1000m, a.TotalAnnualCost);
        Assert.Equal(500m, b.AllocatedTechnologyCost);
        Assert.Equal(500m, b.TotalAnnualCost);
        var nodeShare = Assert.Single(a.TechnologyCostShares!, s => s.ElementId == node.Id);
        Assert.Equal(3, nodeShare.SharedByApplications);
        Assert.Equal(400m, nodeShare.Share);
        Assert.Equal(1200m, nodeShare.AnnualCost);
        Assert.Equal(3, o.Technologies!.Single(t => t.ElementId == node.Id).CostSharingApplications);

        // Retiring C moves its share to the others
        (await alice.PatchAsJsonAsync($"/api/projects/{p}/portfolio/elements/{appC.Id}/metadata", new { lifecycleStatus = PortfolioLifecycleStatuses.Retired })).EnsureSuccessStatusCode();
        o = await OverviewAsync(alice, p);
        var c = o.Items.Single(i => i.ElementId == appC.Id);
        Assert.Null(c.AllocatedTechnologyCost);
        Assert.Null(c.TotalAnnualCost);
        Assert.Empty(c.TechnologyCostShares!);
        Assert.Equal(750m, o.Items.Single(i => i.ElementId == appB.Id).AllocatedTechnologyCost);
        Assert.Equal(2, o.Technologies!.Single(t => t.ElementId == node.Id).CostSharingApplications);

        // The single-item path (PATCH response) yields the same figures as the overview
        var patchResp = await alice.PatchAsJsonAsync($"/api/projects/{p}/portfolio/elements/{appB.Id}/metadata", new { owner = "Ops" });
        var single = (await patchResp.Content.ReadFromJsonAsync<ApplicationPortfolioItemDto>(JsonOptions))!;
        Assert.Equal(750m, single.AllocatedTechnologyCost);

        // Without any user the cost is not allocated (no division by zero)
        var orphan = await ElAsync(alice, p, pkg, ElementTypes.ArchiMateNode, "Orphan");
        await SetCostAsync(alice, p, orphan.Id, 99);
        Assert.Equal(0, (await OverviewAsync(alice, p)).Technologies!.Single(t => t.ElementId == orphan.Id).CostSharingApplications);
    }

    [Fact]
    public async Task ImportExport_RoundTrip_And_RejectsNonTechnologyElements()
    {
        using var alice = await CreateAliceAsync();
        var (p, pkg) = await CreateProjectAsync(alice);
        var node = await ElAsync(alice, p, pkg, ElementTypes.ArchiMateNode, "Metanet Webhosting");
        await SetCostAsync(alice, p, node.Id, 480);

        var exported = await (await alice.GetAsync($"/api/projects/{p}/export")).Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(exported))
        {
            var el = doc.RootElement.GetProperty("elements").EnumerateArray().Single(e => e.GetProperty("title").GetString() == "Metanet Webhosting");
            Assert.Equal(480m, el.GetProperty("technologyAnnualCost").GetDecimal());
        }

        var target = (await (await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest($"Import-{Guid.NewGuid():N}", "Ziel")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        using (var content = new StringContent(exported, Encoding.UTF8, "application/json"))
        {
            (await alice.PostAsync($"/api/projects/{target.Id}/import", content)).EnsureSuccessStatusCode();
        }
        var imported = await OverviewAsync(alice, target.Id);
        Assert.Equal(480m, Assert.Single(imported.Technologies!, t => t.Title == "Metanet Webhosting").TechnologyAnnualCost);

        // technologyAnnualCost on an application component is rejected
        var broken = exported.Replace("\"title\":\"Metanet Webhosting\"", "\"title\":\"Metanet Webhosting\"")
            .Replace("ArchiMate_Node", ElementTypes.ArchiMateApplicationComponent);
        var other = (await (await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest($"Import2-{Guid.NewGuid():N}", "Ziel")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        using var brokenContent = new StringContent(broken, Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsync($"/api/projects/{other.Id}/import", brokenContent)).StatusCode);
    }

    [Fact]
    public async Task Dashboard_TotalIncludesAllocatedTechnologyCost()
    {
        using var alice = await CreateAliceAsync();
        var (p, pkg) = await CreateProjectAsync(alice);
        var app = await ElAsync(alice, p, pkg, ElementTypes.ArchiMateApplicationComponent, "Shop");
        var node = await ElAsync(alice, p, pkg, ElementTypes.ArchiMateNode, "Server");
        await RelAsync(alice, p, node.Id, app.Id, RelationshipTypes.Serving);
        await SetCostAsync(alice, p, node.Id, 1200);
        (await alice.PatchAsJsonAsync($"/api/projects/{p}/portfolio/elements/{app.Id}/metadata", new { annualOperatingCost = 500 })).EnsureSuccessStatusCode();

        var resp = await alice.GetAsync($"/api/me/dashboard?projectId={p}&refresh=1");
        Assert.True(resp.IsSuccessStatusCode, await resp.Content.ReadAsStringAsync());
        var dashboard = (await resp.Content.ReadFromJsonAsync<TenantDashboardDto>(JsonOptions))!;
        var chf = Assert.Single(dashboard.Portfolio.Costs, c => c.CurrencyCode == "CHF");
        Assert.Equal(1700m, chf.TotalCost);
        var row = Assert.Single(dashboard.Portfolio.Applications, a => a.ElementId == app.Id);
        Assert.Equal(500m, row.AnnualOperatingCost);
        Assert.Equal(1700m, row.TotalAnnualCost);
    }
}
