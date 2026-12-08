using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class AnalysisTests : IDisposable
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

    private async Task<(Guid ProjectId, Guid RootId, Guid PackageId)> CreateArchiProjectAsync(
        HttpClient client,
        string name,
        Guid? teamId = null,
        string notation = ModelNotations.ArchiMate)
    {
        var projResp = await client.PostAsJsonAsync(
            "/api/projects",
            new CreateProjectRequest(name, "Analysis Test Project", teamId));
        projResp.EnsureSuccessStatusCode();
        var project = (await projResp.Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var rootResp = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("Architektur", notation));
        rootResp.EnsureSuccessStatusCode();
        var root = (await rootResp.Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        var pkgResp = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Hauptpaket"));
        pkgResp.EnsureSuccessStatusCode();
        var pkg = (await pkgResp.Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        return (project.Id, root.Id, pkg.Id);
    }

    private async Task<ModelElementDto> CreateElementAsync(
        HttpClient client,
        Guid projectId,
        Guid packageId,
        string elementType,
        string title,
        string alias = "",
        string description = "Beschreibung vorhanden",
        List<ElementTagDto>? tags = null)
    {
        var resp = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/elements",
            new CreateElementRequest(packageId, elementType, title, alias, description, Tags: tags));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
    }

    private async Task<ModelRelationshipDto> CreateRelationshipAsync(
        HttpClient client,
        Guid projectId,
        string relationshipType,
        Guid sourceId,
        Guid targetId,
        string name = "",
        string? influenceModifier = null,
        string? accessType = null)
    {
        var resp = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/relationships",
            new CreateRelationshipRequest(
                sourceId,
                targetId,
                relationshipType,
                name,
                AccessType: accessType,
                InfluenceModifier: influenceModifier));
        resp.EnsureSuccessStatusCode();
        var created = (await resp.Content.ReadFromJsonAsync<CreateRelationshipResponse>(JsonOptions))!;
        return created.Relationship;
    }

    private async Task<DiagramViewDto> CreateViewWithElementsAsync(
        HttpClient client,
        Guid projectId,
        Guid packageId,
        string name,
        params Guid[] elementIds)
    {
        var viewResp = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/views",
            new CreateViewRequest(packageId, name, ViewTypes.ArchiMateLayered, ""));
        viewResp.EnsureSuccessStatusCode();
        var view = (await viewResp.Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        for (var i = 0; i < elementIds.Length; i++)
        {
            var nodeResp = await client.PostAsJsonAsync(
                $"/api/projects/{projectId}/views/{view.Id}/nodes",
                new AddViewNodeRequest(elementIds[i], 100 + i * 220, 100, 180, 72));
            nodeResp.EnsureSuccessStatusCode();
        }

        return view;
    }

    private static async Task<HttpResponseMessage> PatchJsonAsync(HttpClient client, string url, object body)
    {
        using var req = new HttpRequestMessage(HttpMethod.Patch, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json")
        };
        return await client.SendAsync(req);
    }

    private static async Task<(HttpResponseMessage Response, JsonDocument? Body)> PostMcpAsync(
        HttpClient client,
        object payload,
        string endpoint)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        var resp = await client.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        JsonDocument? doc = string.IsNullOrWhiteSpace(text) ? null : JsonDocument.Parse(text);
        return (resp, doc);
    }

    [Fact]
    public async Task ImpactAnalysis_DownstreamWeroChain_WeakestLink_SlaBudget_And_AssociationExclusion()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, _, pkgId) = await CreateArchiProjectAsync(alice, "WERO Blast Radius");

        // Build canonical 9-hop chain modeled after WERO Finanzmanufaktur Section 5:
        // T-01 (Node) -Composition-> T-03 (SystemSoftware) -Realization-> T-05 (TechService)
        //   -Serving-> A-01 (AppComponent) -Realization-> A-07 (AppService)
        //   -Serving-> B-04 (BusinessProcess) -Realization-> S-06 (Capability)
        //   -Serving-> S-02 (ValueStream) -Realization-> M-09 (Requirement, slaPercent=99.95)
        //   -Influence(++)-> M-07 (Goal)
        var t01 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateNode, "RZ Primary Cluster", "T-01");
        var t03 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "PostgreSQL 16 HA-Cluster", "T-03");
        var t05 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateTechnologyService, "Relational DB Hosting", "T-05");
        var t04 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "Monitoring Agent", "T-04");

        var a01 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Core Banking Engine", "A-01");
        var a07 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationService, "Payment Clearing Service", "A-07");

        var b04 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateBusinessProcess, "Zahlungsverkehr abwickeln", "B-04");
        var s06 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Zahlungsverkehrsabwicklung", "S-06");
        var s02 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateValueStream, "Zahlungs-Wertstrom", "S-02");

        var m09 = await CreateElementAsync(
            alice, projectId, pkgId, ElementTypes.ArchiMateRequirement,
            "Hochverfügbarkeit 99.95%", "M-09",
            tags: [new ElementTagDto("slaPercent", "99.95")]);
        var m07 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateGoal, "Operative Exzellenz & FINMA-Konformität", "M-07");
        var m06 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateOutcome, "Vertrauen & Markenreputation", "M-06");

        // Add operating cost & criticality to A-01 via portfolio metadata PATCH
        var portfolioResp = await alice.GetAsync($"/api/projects/{projectId}/portfolio");
        portfolioResp.EnsureSuccessStatusCode();
        var metaResp = await PatchJsonAsync(
            alice,
            $"/api/projects/{projectId}/portfolio/elements/{a01.Id}/metadata",
            new
            {
                annualOperatingCost = 480000m,
                businessCriticality = PortfolioCriticalities.VeryHigh,
                lifecycleStatus = PortfolioLifecycleStatuses.Active,
                owner = "Core IT",
                justification = "Initialkosten"
            });
        metaResp.EnsureSuccessStatusCode();

        // Wire relationships (hard 9-hop chain ending in M-09 -Realization-> M-07, plus optional Influence to M-06)
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Composition, t01.Id, t03.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Realization, t03.Id, t05.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Serving, t05.Id, a01.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Realization, a01.Id, a07.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Serving, a07.Id, b04.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Realization, b04.Id, s06.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Serving, s06.Id, s02.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Realization, s02.Id, m09.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Realization, m09.Id, m07.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Influence, m07.Id, m06.Id, influenceModifier: "++");

        // Association from T-03 to T-04 should NOT propagate by default
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Association, t03.Id, t04.Id);

        // Execute Downstream Blast Radius from T-01 (default: includeInfluence=false, includeAssociations=false)
        var impact = await alice.GetFromJsonAsync<ImpactAnalysisResponseDto>(
            $"/api/projects/{projectId}/analysis/impact?elementId={t01.Id}&direction=downstream",
            JsonOptions);

        Assert.NotNull(impact);
        Assert.Equal(t01.Id, impact!.RootElement.ElementId);
        Assert.Equal(ImpactAnalysisDirections.Downstream, impact.Direction);
        Assert.Equal(9, impact.Summary.MaxHopReached);
        Assert.Equal(9, impact.Summary.TotalAffectedElements); // T-04 (Association) and M-06 (Influence) excluded by default!
        Assert.DoesNotContain(impact.ImpactedElements, e => e.ElementId == t04.Id);
        Assert.DoesNotContain(impact.ImpactedElements, e => e.ElementId == m06.Id);

        // Verify KPI aggregations
        Assert.Equal(1, impact.Summary.AffectedApplicationsCount);
        Assert.Equal(1, impact.Summary.AffectedCriticalApplicationsCount);
        Assert.Equal(480000m, impact.Summary.TotalAnnualCostAtRisk);
        Assert.Equal(1, impact.Summary.AffectedProcessesCount);
        Assert.Equal(1, impact.Summary.AffectedCapabilitiesCount);
        Assert.Equal(1, impact.Summary.ViolatedMotivationElementsCount); // M-07 (Goal)
        Assert.Equal(2, impact.LayerSummaries.Single(l => l.LayerKey == "Motivation").AffectedCount); // M-09 + M-07

        // Verify SLA downtime budget (99.95% -> 4.38 h/year, 262.8 min/year)
        var sla = Assert.Single(impact.Summary.SlaImpacts);
        Assert.Equal(m09.Id, sla.ElementId);
        Assert.Equal(99.95m, sla.TargetPercent);
        Assert.Equal(4.38m, sla.MaxDowntimeHoursPerYear);
        Assert.Equal(262.8m, sla.MaxDowntimeMinutesPerYear);

        // Verify ArchiMate 3.2 Appendix B Weakest-Link derivation
        var t03Impact = impact.ImpactedElements.Single(e => e.ElementId == t03.Id);
        Assert.Equal(1, t03Impact.MinHop);
        Assert.Equal(RelationshipTypes.Composition, t03Impact.DerivedRelationship);

        var t05Impact = impact.ImpactedElements.Single(e => e.ElementId == t05.Id);
        Assert.Equal(2, t05Impact.MinHop);
        Assert.Equal(RelationshipTypes.Realization, t05Impact.DerivedRelationship);

        var s02Impact = impact.ImpactedElements.Single(e => e.ElementId == s02.Id);
        Assert.Equal(7, s02Impact.MinHop);
        Assert.Equal(RelationshipTypes.Serving, s02Impact.DerivedRelationship);

        var m07Impact = impact.ImpactedElements.Single(e => e.ElementId == m07.Id);
        Assert.Equal(9, m07Impact.MinHop);
        Assert.Equal("GoalImpact", m07Impact.DerivedRelationship);

        // Including associations & influence explicitly brings in T-04 (hop 2) and M-06 (hop 10)
        var impactWithExtras = await alice.GetFromJsonAsync<ImpactAnalysisResponseDto>(
            $"/api/projects/{projectId}/analysis/impact?elementId={t01.Id}&direction=downstream&includeAssociations=true&includeInfluence=true",
            JsonOptions);
        Assert.NotNull(impactWithExtras);
        Assert.Contains(impactWithExtras!.ImpactedElements, e => e.ElementId == t04.Id && e.MinHop == 2);
        Assert.Contains(impactWithExtras.ImpactedElements, e => e.ElementId == m06.Id && e.MinHop == 10);

        // Explicit targetElementId path focus narrows HighlightedChain to that exact target
        var focused = await alice.GetFromJsonAsync<ImpactAnalysisResponseDto>(
            $"/api/projects/{projectId}/analysis/impact?elementId={t01.Id}&direction=downstream&targetElementId={b04.Id}",
            JsonOptions);
        Assert.NotNull(focused);
        Assert.Equal(b04.Id, focused!.HighlightedTargetElementId);
        Assert.Equal(5, focused.HighlightedChain.Count);
        Assert.Equal(t01.Id, focused.HighlightedChain.First().SourceElementId);
        Assert.Equal(b04.Id, focused.HighlightedChain.Last().TargetElementId);
    }

    [Fact]
    public async Task ImpactAnalysis_UpstreamDependencies_And_UmlInvertedDependencyDirection()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, _, pkgId) = await CreateArchiProjectAsync(alice, "Upstream & UML", notation: ModelNotations.Mixed);

        // ArchiMate chain: T-01 -> T-03 -> A-01 -> B-04
        var t01 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateNode, "Hosting Cluster", "T-01");
        var t03 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "DB Engine", "T-03");
        var a01 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Order App", "A-01");
        var b04 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateBusinessProcess, "Order Processing", "B-04");

        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Composition, t01.Id, t03.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Serving, t03.Id, a01.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Serving, a01.Id, b04.Id);

        // Upstream from B-04 must trace back to A-01 (hop 1), T-03 (hop 2), T-01 (hop 3)
        var upstream = await alice.GetFromJsonAsync<ImpactAnalysisResponseDto>(
            $"/api/projects/{projectId}/analysis/impact?elementId={b04.Id}&direction=upstream",
            JsonOptions);
        Assert.NotNull(upstream);
        Assert.Equal(ImpactAnalysisDirections.Upstream, upstream!.Direction);
        Assert.Equal(3, upstream.Summary.TotalAffectedElements);
        Assert.Equal(1, upstream.ImpactedElements.Single(e => e.ElementId == a01.Id).MinHop);
        Assert.Equal(2, upstream.ImpactedElements.Single(e => e.ElementId == t03.Id).MinHop);
        Assert.Equal(3, upstream.ImpactedElements.Single(e => e.ElementId == t01.Id).MinHop);

        // UML Dependency: Client --Dependency--> Supplier
        // Changing Supplier impacts Client (downstream = inverted arrow!)
        var umlClient = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.UmlComponent, "Checkout Frontend");
        var umlSupplier = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.UmlComponent, "Pricing API");
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Dependency, umlClient.Id, umlSupplier.Id);

        var supplierBlast = await alice.GetFromJsonAsync<ImpactAnalysisResponseDto>(
            $"/api/projects/{projectId}/analysis/impact?elementId={umlSupplier.Id}&direction=downstream",
            JsonOptions);
        Assert.NotNull(supplierBlast);
        Assert.Single(supplierBlast!.ImpactedElements, e => e.ElementId == umlClient.Id && e.MinHop == 1);

        // Upstream from Client finds Supplier
        var clientDeps = await alice.GetFromJsonAsync<ImpactAnalysisResponseDto>(
            $"/api/projects/{projectId}/analysis/impact?elementId={umlClient.Id}&direction=upstream",
            JsonOptions);
        Assert.NotNull(clientDeps);
        Assert.Single(clientDeps!.ImpactedElements, e => e.ElementId == umlSupplier.Id && e.MinHop == 1);
    }

    [Fact]
    public async Task ImpactAnalysis_BothDirections_ReturnsUnionWithClosestHop()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, _, pkgId) = await CreateArchiProjectAsync(alice, "Both Directions");

        // Chain: T-01 -> T-03 -> A-01 -> B-04, analysis starts in the middle at T-03
        var t01 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateNode, "Hosting Cluster", "T-01");
        var t03 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "DB Engine", "T-03");
        var a01 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Order App", "A-01");
        var b04 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateBusinessProcess, "Order Processing", "B-04");

        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Composition, t01.Id, t03.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Serving, t03.Id, a01.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Serving, a01.Id, b04.Id);

        var both = await alice.GetFromJsonAsync<ImpactAnalysisResponseDto>(
            $"/api/projects/{projectId}/analysis/impact?elementId={t03.Id}&direction=both",
            JsonOptions);

        Assert.NotNull(both);
        Assert.Equal(ImpactAnalysisDirections.Both, both!.Direction);
        Assert.Equal(ImpactAnalysisDirections.Both, both.Parameters.Direction);
        Assert.Equal(3, both.Summary.TotalAffectedElements);
        Assert.Equal(1, both.ImpactedElements.Single(e => e.ElementId == t01.Id).MinHop); // upstream
        Assert.Equal(1, both.ImpactedElements.Single(e => e.ElementId == a01.Id).MinHop); // downstream
        Assert.Equal(2, both.ImpactedElements.Single(e => e.ElementId == b04.Id).MinHop); // downstream
        Assert.DoesNotContain(both.ImpactedElements, e => e.ElementId == t03.Id);
        Assert.Equal(3, both.ImpactedRelationshipIds.Count);

        // Unknown values still fall back to downstream
        var fallback = await alice.GetFromJsonAsync<ImpactAnalysisResponseDto>(
            $"/api/projects/{projectId}/analysis/impact?elementId={t03.Id}&direction=sideways",
            JsonOptions);
        Assert.Equal(ImpactAnalysisDirections.Downstream, fallback!.Direction);
        Assert.DoesNotContain(fallback.ImpactedElements, e => e.ElementId == t01.Id);
    }

    [Fact]
    public async Task PortfolioStewardship_MultiHopCapabilities_And_DerivedHostingNode_WithoutFlowLeakage()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, _, pkgId) = await CreateArchiProjectAsync(alice, "Multi-Hop Stewardship");

        var node = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateNode, "RZ-Cluster-A", "T-01");
        var sysSw = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "PostgreSQL 16", "T-03");
        var techSvc = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateTechnologyService, "DB Hosting", "T-05");
        var appA = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Core Banking", "A-01");
        var appPeer = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Reporting Tool", "A-02");
        var appSvc = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationService, "Ledger Service", "A-07");
        var bizProc = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateBusinessProcess, "Buchung ausführen", "B-04");
        var cap = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Finanzbuchhaltung", "S-06");

        // Tech hosting chain: Node -Composition-> SystemSoftware -Realization-> TechService -Serving-> AppA
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Composition, node.Id, sysSw.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Realization, sysSw.Id, techSvc.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Serving, techSvc.Id, appA.Id);

        // Capability chain: AppA -Realization-> AppService -Serving-> BusinessProcess -Realization-> Capability
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Realization, appA.Id, appSvc.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Serving, appSvc.Id, bizProc.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Realization, bizProc.Id, cap.Id);

        // Peer horizontal Flow: AppPeer -Flow-> AppA (must NOT leak capability to AppPeer!)
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Flow, appPeer.Id, appA.Id);

        var overview = await alice.GetFromJsonAsync<PortfolioOverviewDto>($"/api/projects/{projectId}/portfolio", JsonOptions);
        Assert.NotNull(overview);

        var appAItem = overview!.Items.Single(i => i.ElementId == appA.Id);
        var appPeerItem = overview.Items.Single(i => i.ElementId == appPeer.Id);

        // AppA derives Capability multi-hop AND receives TechService (DirectServing), SystemSoftware (ViaTechnologyService), Node (Derived)
        Assert.NotNull(appAItem.Capabilities);
        Assert.NotNull(appAItem.Technologies);
        Assert.Contains(appAItem.Capabilities!, c => c.ElementId == cap.Id);
        Assert.Contains(appAItem.Technologies!, t => t.ElementId == techSvc.Id && t.LinkKind == "DirectServing");
        Assert.Contains(appAItem.Technologies!, t => t.ElementId == sysSw.Id && t.LinkKind == "ViaTechnologyService");
        Assert.Contains(appAItem.Technologies!, t => t.ElementId == node.Id && t.LinkKind == "Derived");

        // AppPeer must NOT falsely inherit AppA's capability via horizontal Flow!
        Assert.DoesNotContain(appPeerItem.Capabilities ?? [], c => c.ElementId == cap.Id);
    }

    [Fact]
    public async Task ConsistencyCheck_DetectsOrphans_LayerBypass_MotivationGaps_Spof_Redundancy_And_Governance()
    {
        using var alice = await CreateAuthedClientAsync("alice@example.com", "Demo1234!");
        var (projectId, _, pkgId) = await CreateArchiProjectAsync(alice, "Consistency Audit");

        // 1. Orphans & Reuse: shared app appears in 2 views, orphan element has 0 relationships & 0 views
        var app1 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Core App 1", "A-01");
        var app2 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Core App 2", "A-02");
        var app3 = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Core App 3", "A-03");
        var orphan = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Einsames System", "A-99", description: "");

        // 2. Tech SPoF (>=3 served apps) + expired support date + Tech->Business layer bypass
        var spofDb = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "Legacy Oracle 11g", "T-01");
        var bizProc = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateBusinessProcess, "Abrechnung", "B-01");

        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Serving, spofDb.Id, app1.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Serving, spofDb.Id, app2.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Serving, spofDb.Id, app3.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Serving, spofDb.Id, bizProc.Id); // Layer bypass!

        // Mark spofDb with expired VendorSupportEndDate & Retired standard status
        var techGovResp = await PatchJsonAsync(
            alice,
            $"/api/projects/{projectId}/portfolio/technologies/{spofDb.Id}",
            new
            {
                vendorSupportEndDate = "2023-12-31",
                technologyStandardStatus = TechnologyStandardStatuses.Retired
            });
        techGovResp.EnsureSuccessStatusCode();

        // 3. Redundancy & Data Silos: 2 apps realizing same ApplicationService + 2 apps accessing same DataObject + White-Spot Capability
        var sharedSvc = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationService, "Kundenstammdaten-Service", "A-S1");
        var sharedData = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateDataObject, "Kundenstamm", "D-01");
        var whiteSpotCap = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateCapability, "Unversorgte Fähigkeit", "S-99");
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Realization, app1.Id, sharedSvc.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Realization, app2.Id, sharedSvc.Id);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Access, app1.Id, sharedData.Id, accessType: AccessTypes.Write);
        await CreateRelationshipAsync(alice, projectId, RelationshipTypes.Access, app2.Id, sharedData.Id, accessType: AccessTypes.ReadWrite);

        // 4. Motivation & Migration closure: unconcretized Principle + unaddressed Gap
        var unlinkedPrinciple = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMatePrinciple, "Cloud First", "M-P1");
        var unaddressedGap = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateGap, "Legacy-Ablösung offen", "I-G1");
        _ = whiteSpotCap;
        _ = unlinkedPrinciple;
        _ = unaddressedGap;

        // 5. Portfolio / Plateau Governance: active plateau with app1 set to Retire + InTarget + expired open exception
        var plateau = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMatePlateau, "Zielbild 2028", "P-2028");
        var overviewResp = await alice.GetAsync($"/api/projects/{projectId}/portfolio");
        overviewResp.EnsureSuccessStatusCode();

        var plateauResp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/active-plateau",
            new UpdateActivePlateauRequest(plateau.Id, "Aktives Plateau setzen"));
        plateauResp.EnsureSuccessStatusCode();

        // Set app1 manual recommendation to Retire
        var retireResp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{app1.Id}/recommendation",
            new UpdateManualRecommendationRequest(PortfolioRecommendations.Retire, "Altsystem ablösen"));
        retireResp.EnsureSuccessStatusCode();

        // Contradiction: mark app1 as InTarget on active plateau
        var targetResp = await alice.PutAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{app1.Id}/plateaus/{plateau.Id}",
            new SetApplicationPlateauStatusRequest(PortfolioTargetStatuses.InTarget));
        targetResp.EnsureSuccessStatusCode();

        // Add expired open exception on app1
        var excResp = await alice.PostAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/elements/{app1.Id}/exceptions",
            new CreateApplicationExceptionRequest(
                Title: "Übergangsbetrieb",
                Rationale: "Migration verzögert",
                ExpiresAt: "2024-01-15"));
        excResp.EnsureSuccessStatusCode();

        // Create two views so app1 is reused across views (multi-view reuse > 0)
        await CreateViewWithElementsAsync(alice, projectId, pkgId, "View 1", app1.Id, spofDb.Id);
        await CreateViewWithElementsAsync(alice, projectId, pkgId, "View 2", app1.Id, app2.Id);

        // Execute Consistency Check
        var report = await alice.GetFromJsonAsync<ConsistencyCheckResponseDto>(
            $"/api/projects/{projectId}/analysis/consistency",
            JsonOptions);

        Assert.NotNull(report);
        Assert.Equal(8, report!.Summary.TotalChecks);
        Assert.True(report.Summary.Metrics.MultiViewReuseCount >= 1);
        Assert.True(report.Summary.Metrics.SemanticOrphanCount >= 1);

        var byId = report.Checks.ToDictionary(c => c.RuleId);

        // Rule 1: SSOT / Orphans
        Assert.Contains(byId["ssot-orphans-and-reuse"].Findings, f => f.ElementId == orphan.Id && f.Code == "SEMANTIC_ORPHAN");

        // Rule 2: Layer decoupling
        Assert.Contains(byId["layer-decoupling-and-direction"].Findings, f => f.Code == "DIRECT_TECH_TO_BUSINESS_SERVING");

        // Rule 3: Motivation & Migration closure
        Assert.Contains(byId["motivation-and-migration-closure"].Findings, f => f.Code == "UNCONCRETIZED_PRINCIPLE");
        Assert.Contains(byId["motivation-and-migration-closure"].Findings, f => f.Code == "UNADDRESSED_GAP");

        // Rule 4: Naming & completeness (orphan has empty description)
        Assert.Contains(byId["naming-and-completeness"].Findings, f => f.Code == "MISSING_DESCRIPTION" && f.ElementId == orphan.Id);

        // Rule 5: SPoF & Tech risks
        Assert.Contains(byId["spof-and-tech-risks"].Findings, f => f.Code == "SPOF_HIGH_BLAST_RADIUS" && f.ElementId == spofDb.Id && f.CanRunImpactAnalysis);
        Assert.Contains(byId["spof-and-tech-risks"].Findings, f => f.Code == "TECH_SUPPORT_EXPIRED" && f.ElementId == spofDb.Id);

        // Rule 6: Redundancies & Data Silos
        Assert.Contains(byId["redundancies-and-data-silos"].Findings, f => f.Code == "REDUNDANT_SERVICE_REALIZATION" && f.ElementId == sharedSvc.Id);
        Assert.Contains(byId["redundancies-and-data-silos"].Findings, f => f.Code == "REDUNDANT_DATA_ACCESS" && f.ElementId == sharedData.Id);

        // Rule 7: Portfolio & Plateau Governance + White-Spots
        Assert.Contains(byId["portfolio-plateau-governance"].Findings, f => f.Code == "CAPABILITY_WHITE_SPOT");
        Assert.Contains(byId["portfolio-plateau-governance"].Findings, f => f.Code == "RETIRE_APP_IN_TARGET_PLATEAU" && f.ElementId == app1.Id);
        Assert.Contains(byId["portfolio-plateau-governance"].Findings, f => f.Code == "EXPIRED_OPEN_EXCEPTION" && f.ElementId == app1.Id);
    }

    [Fact]
    public async Task AnalysisEndpoints_And_McpTools_EnforceReadAccess_And_TenantIsolation()
    {
        using var admin = await CreateAuthedClientAsync("admin@example.com", "Admin1234!");

        var teamA = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Analysis Team A", "Team A"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamB = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Analysis Team B", "Team B"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("ana.editor@example.com", "Anna Editor", "Password123!", false, teamA.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("ana.viewer@example.com", "Victor Viewer", "Password123!", false, teamA.Id, TeamRoles.Viewer));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("ana.outsider@example.com", "Olaf Outsider", "Password123!", false, teamB.Id, TeamRoles.Editor));

        using var editor = await CreateAuthedClientAsync("ana.editor@example.com", "Password123!");
        using var viewer = await CreateAuthedClientAsync("ana.viewer@example.com", "Password123!");
        using var outsider = await CreateAuthedClientAsync("ana.outsider@example.com", "Password123!");

        var (projectId, _, pkgId) = await CreateArchiProjectAsync(editor, "Tenant Analysis Project", teamA.Id);
        var dbNode = await CreateElementAsync(editor, projectId, pkgId, ElementTypes.ArchiMateSystemSoftware, "Postgres DB", "T-01");
        var app = await CreateElementAsync(editor, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Billing App", "A-01");
        await CreateRelationshipAsync(editor, projectId, RelationshipTypes.Serving, dbNode.Id, app.Id);

        // 1. Viewer CAN access both read-only REST endpoints (200 OK)
        var viewerImpactResp = await viewer.GetAsync($"/api/projects/{projectId}/analysis/impact?elementId={dbNode.Id}");
        Assert.Equal(HttpStatusCode.OK, viewerImpactResp.StatusCode);
        var viewerConsistencyResp = await viewer.GetAsync($"/api/projects/{projectId}/analysis/consistency");
        Assert.Equal(HttpStatusCode.OK, viewerConsistencyResp.StatusCode);

        // 2. Outsider from Team B gets 404 Not Found (anti-probing, never 403!)
        var outsiderImpactResp = await outsider.GetAsync($"/api/projects/{projectId}/analysis/impact?elementId={dbNode.Id}");
        Assert.Equal(HttpStatusCode.NotFound, outsiderImpactResp.StatusCode);
        var outsiderConsistencyResp = await outsider.GetAsync($"/api/projects/{projectId}/analysis/consistency");
        Assert.Equal(HttpStatusCode.NotFound, outsiderConsistencyResp.StatusCode);

        // 3. Viewer creates a read-only PAT and invokes MCP tools/list & tools/call on /api/projects/{id}/mcp
        var patResp = await viewer.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Read-Only Analysis PAT", [McpScopes.Read], projectId, 7));
        Assert.Equal(HttpStatusCode.Created, patResp.StatusCode);
        var pat = (await patResp.Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;

        using var patClient = _factory.CreateClient();
        patClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pat.RawToken);
        var mcpEndpoint = $"/api/projects/{projectId}/mcp";

        // tools/list must expose analyze_element_impact and check_model_consistency with readOnlyHint=true
        var (listResp, listDoc) = await PostMcpAsync(patClient, new
        {
            jsonrpc = "2.0",
            id = "list-1",
            method = "tools/list",
            @params = new { }
        }, mcpEndpoint);
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        using (listDoc)
        {
            var tools = listDoc!.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray().ToList();
            var impactTool = Assert.Single(tools, t => t.GetProperty("name").GetString() == "analyze_element_impact");
            Assert.True(impactTool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());

            var consistencyTool = Assert.Single(tools, t => t.GetProperty("name").GetString() == "check_model_consistency");
            Assert.True(consistencyTool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        }

        // tools/call analyze_element_impact (also tests alias resolution via "T-01")
        var (impactCallResp, impactCallDoc) = await PostMcpAsync(patClient, new
        {
            jsonrpc = "2.0",
            id = "call-impact",
            method = "tools/call",
            @params = new
            {
                name = "analyze_element_impact",
                arguments = new { elementIdOrTitle = "T-01", direction = "downstream" }
            }
        }, mcpEndpoint);
        Assert.Equal(HttpStatusCode.OK, impactCallResp.StatusCode);
        using (impactCallDoc)
        {
            var res = impactCallDoc!.RootElement.GetProperty("result");
            Assert.False(res.GetProperty("isError").GetBoolean());
            var innerJson = JsonDocument.Parse(res.GetProperty("content")[0].GetProperty("text").GetString()!);
            using (innerJson)
            {
                Assert.Equal(1, innerJson.RootElement.GetProperty("summary").GetProperty("totalAffectedElements").GetInt32());
                Assert.Equal(app.Id.ToString(), innerJson.RootElement.GetProperty("impactedElements")[0].GetProperty("elementId").GetString());
            }
        }

        // tools/call check_model_consistency
        var (consistencyCallResp, consistencyCallDoc) = await PostMcpAsync(patClient, new
        {
            jsonrpc = "2.0",
            id = "call-consistency",
            method = "tools/call",
            @params = new
            {
                name = "check_model_consistency",
                arguments = new { }
            }
        }, mcpEndpoint);
        Assert.Equal(HttpStatusCode.OK, consistencyCallResp.StatusCode);
        using (consistencyCallDoc)
        {
            var res = consistencyCallDoc!.RootElement.GetProperty("result");
            Assert.False(res.GetProperty("isError").GetBoolean());
            var innerJson = JsonDocument.Parse(res.GetProperty("content")[0].GetProperty("text").GetString()!);
            using (innerJson)
            {
                Assert.Equal(8, innerJson.RootElement.GetProperty("summary").GetProperty("totalChecks").GetInt32());
            }
        }
    }
}
