using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using EaTool.Api.Services.Governance;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class OwnershipAndQualityTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static async Task<(HttpClient Client, AuthResponse Auth)> LoginAsync(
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

    private sealed record Fixture(
        Guid ProjectId,
        Guid ModelRootId,
        Guid ItPackageId,
        Guid OpenPackageId,
        HttpClient Ea,
        HttpClient Sales,
        HttpClient It,
        HttpClient Audit,
        HttpClient Outsider,
        Guid SalesUserId,
        Guid ItUserId,
        Guid OutsiderUserId);

    private static async Task<Fixture> SetupAsync(TestWebApplicationFactory factory)
    {
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        async Task<Guid> CreateTeamAsync(string name) =>
            (await (await admin.PostAsJsonAsync("/api/admin/teams", new CreateTeamRequest(name, name)))
                .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!.Id;

        var eaTeam = await CreateTeamAsync("EA");
        var salesTeam = await CreateTeamAsync("Vertrieb");
        var itTeam = await CreateTeamAsync("IT");
        var auditTeam = await CreateTeamAsync("Revision");
        var outsiderTeam = await CreateTeamAsync("Extern");

        await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest("ea@example.com", "Elena Architekt", "Password123!", false, eaTeam, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest("sales@example.com", "Sven Vertrieb", "Password123!", false, salesTeam, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest("it@example.com", "Inga IT", "Password123!", false, itTeam, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest("audit@example.com", "Arne Revision", "Password123!", false, auditTeam, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest("out@example.com", "Otto Extern", "Password123!", false, outsiderTeam, TeamRoles.Editor));

        var (ea, _) = await LoginAsync(factory, "ea@example.com", "Password123!");
        var (sales, salesAuth) = await LoginAsync(factory, "sales@example.com", "Password123!");
        var (it, itAuth) = await LoginAsync(factory, "it@example.com", "Password123!");
        var (audit, _) = await LoginAsync(factory, "audit@example.com", "Password123!");
        var (outsider, outsiderAuth) = await LoginAsync(factory, "out@example.com", "Password123!");

        var project = (await (await ea.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Owner-Projekt", null, eaTeam)))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await ea.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
                new CreateModelRootRequest("Modell", ModelNotations.Mixed)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        await ea.PutAsJsonAsync($"/api/projects/{project.Id}/shares/{salesTeam}", new UpsertProjectTeamShareRequest(TeamRoles.Editor));
        await ea.PutAsJsonAsync($"/api/projects/{project.Id}/shares/{itTeam}", new UpsertProjectTeamShareRequest(TeamRoles.Editor));
        await ea.PutAsJsonAsync($"/api/projects/{project.Id}/shares/{auditTeam}", new UpsertProjectTeamShareRequest(TeamRoles.Viewer));

        var itPkg = (await (await ea.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
                new CreatePackageRequest(root.Id, null, "IT-Systeme", OwnerTeamId: itTeam)))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var openPkg = (await (await ea.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
                new CreatePackageRequest(root.Id, null, "Offen")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        return new Fixture(project.Id, root.Id, itPkg.Id, openPkg.Id, ea, sales, it, audit, outsider,
            salesAuth.User.Id, itAuth.User.Id, outsiderAuth.User.Id);
    }

    [Fact]
    public async Task OwnerAssignment_Validation_And_ForeignDepartmentOwnerPrivilege()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);
        var p = fx.ProjectId;

        var sap = (await (await fx.It.PostAsJsonAsync($"/api/projects/{p}/elements",
                new CreateElementRequest(fx.ItPackageId, ElementTypes.ArchiMateApplicationComponent, "SAP ERP")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Null(sap.OwnerUserId);

        // Owner must be an active project member
        var outsiderAssign = await fx.It.PatchAsJsonAsync($"/api/projects/{p}/elements/{sap.Id}", new { ownerUserId = fx.OutsiderUserId });
        Assert.Equal(HttpStatusCode.BadRequest, outsiderAssign.StatusCode);

        // Only owner-relevant element types carry an owner
        var role = (await (await fx.It.PostAsJsonAsync($"/api/projects/{p}/elements",
                new CreateElementRequest(fx.ItPackageId, ElementTypes.ArchiMateBusinessRole, "Rolle")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        var roleAssign = await fx.It.PatchAsJsonAsync($"/api/projects/{p}/elements/{role.Id}", new { ownerUserId = fx.SalesUserId });
        Assert.Equal(HttpStatusCode.BadRequest, roleAssign.StatusCode);

        // Sales (foreign department) cannot edit before being owner
        Assert.Equal(HttpStatusCode.Forbidden,
            (await fx.Sales.PatchAsJsonAsync($"/api/projects/{p}/elements/{sap.Id}", new { description = "x" })).StatusCode);

        // IT (package authority) assigns Sven as owner
        var assignResp = await fx.It.PatchAsJsonAsync($"/api/projects/{p}/elements/{sap.Id}", new { ownerUserId = fx.SalesUserId });
        Assert.Equal(HttpStatusCode.OK, assignResp.StatusCode);
        var assigned = (await assignResp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Equal(fx.SalesUserId, assigned.OwnerUserId);
        Assert.Equal("Sven Vertrieb", assigned.OwnerDisplayName);

        // Owner may now edit content in the foreign department package ...
        var ownerEdit = await fx.Sales.PatchAsJsonAsync($"/api/projects/{p}/elements/{sap.Id}",
            new { title = "SAP S/4HANA", description = "ERP-Kernsystem" });
        Assert.Equal(HttpStatusCode.OK, ownerEdit.StatusCode);
        var edited = (await ownerEdit.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Equal("SAP S/4HANA", edited.Title);
        Assert.Equal(fx.SalesUserId, edited.OwnerUserId);

        // ... portfolio metadata and model review ...
        Assert.Equal(HttpStatusCode.OK, (await fx.Sales.PatchAsJsonAsync(
            $"/api/projects/{p}/portfolio/elements/{sap.Id}/metadata",
            new { businessCriticality = PortfolioCriticalities.High })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fx.Sales.PostAsJsonAsync(
            $"/api/projects/{p}/portfolio/elements/{sap.Id}/review/confirm",
            new ConfirmElementReviewRequest())).StatusCode);

        // ... but not move, delete or hand over ownership
        Assert.Equal(HttpStatusCode.Forbidden,
            (await fx.Sales.PatchAsJsonAsync($"/api/projects/{p}/elements/{sap.Id}", new { packageId = fx.OpenPackageId })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await fx.Sales.PatchAsJsonAsync($"/api/projects/{p}/elements/{sap.Id}", new { ownerUserId = fx.ItUserId })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await fx.Sales.PatchAsJsonAsync($"/api/projects/{p}/portfolio/elements/{sap.Id}/metadata", new { ownerUserId = (Guid?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await fx.Sales.DeleteAsync($"/api/projects/{p}/elements/{sap.Id}")).StatusCode);

        // Viewer stays read-only, non-members get 404
        Assert.Equal(HttpStatusCode.Forbidden,
            (await fx.Audit.PatchAsJsonAsync($"/api/projects/{p}/elements/{sap.Id}", new { description = "y" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await fx.Outsider.PatchAsJsonAsync($"/api/projects/{p}/elements/{sap.Id}", new { description = "y" })).StatusCode);

        // Portfolio item reflects the user reference as single source of truth
        var overview = (await (await fx.It.GetAsync($"/api/projects/{p}/portfolio")).Content
            .ReadFromJsonAsync<PortfolioOverviewDto>(JsonOptions))!;
        var app = Assert.Single(overview.Items, i => i.ElementId == sap.Id);
        Assert.Equal(fx.SalesUserId, app.OwnerUserId);
        Assert.Equal("Sven Vertrieb", app.Owner);
        Assert.DoesNotContain("Owner", app.MissingFields ?? []);

        // Legacy free-text owner resolves to a project member via the portfolio endpoint
        Assert.Equal(HttpStatusCode.OK, (await fx.It.PatchAsJsonAsync(
            $"/api/projects/{p}/portfolio/elements/{sap.Id}/metadata", new { owner = "it@example.com" })).StatusCode);
        var afterLegacy = (await (await fx.It.GetAsync($"/api/projects/{p}/workspace")).Content
            .ReadFromJsonAsync<ProjectWorkspaceDto>(JsonOptions))!;
        Assert.Equal(fx.ItUserId, afterLegacy.Elements.Single(e => e.Id == sap.Id).OwnerUserId);

        // Explicit null clears the owner; changing type to a non-relevant type clears it as well
        var clearResp = await fx.It.PatchAsJsonAsync($"/api/projects/{p}/elements/{sap.Id}", new { ownerUserId = (Guid?)null });
        Assert.Null((await clearResp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!.OwnerUserId);

        var cap = (await (await fx.It.PostAsJsonAsync($"/api/projects/{p}/elements",
                new CreateElementRequest(fx.ItPackageId, ElementTypes.ArchiMateCapability, "Fakturierung", OwnerUserId: fx.SalesUserId)))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Equal(fx.SalesUserId, cap.OwnerUserId);
        var retyped = (await (await fx.It.PatchAsJsonAsync($"/api/projects/{p}/elements/{cap.Id}",
                new { elementType = ElementTypes.ArchiMateBusinessRole }))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Null(retyped.OwnerUserId);
    }

    [Fact]
    public async Task ViewOwner_MaintainsViewInForeignPackage_ButCannotDeleteOrReassign()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);
        var p = fx.ProjectId;

        var view = (await (await fx.It.PostAsJsonAsync($"/api/projects/{p}/views",
                new CreateViewRequest(fx.ItPackageId, "IT-Landschaft", ViewTypes.ArchiMateApplication, OwnerUserId: fx.SalesUserId)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        Assert.Equal(fx.SalesUserId, view.OwnerUserId);
        Assert.Equal("Sven Vertrieb", view.OwnerDisplayName);

        var el = (await (await fx.It.PostAsJsonAsync($"/api/projects/{p}/elements",
                new CreateElementRequest(fx.ItPackageId, ElementTypes.ArchiMateApplicationComponent, "CRM")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        var patchResp = await fx.Sales.PatchAsJsonAsync($"/api/projects/{p}/views/{view.Id}",
            new { description = "Überblick", status = ViewStatuses.InReview });
        Assert.Equal(HttpStatusCode.OK, patchResp.StatusCode);
        Assert.Equal(ViewStatuses.InReview, (await patchResp.Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!.Status);

        Assert.Equal(HttpStatusCode.Created, (await fx.Sales.PostAsJsonAsync(
            $"/api/projects/{p}/views/{view.Id}/nodes", new AddViewNodeRequest(el.Id, 10, 10))).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await fx.Sales.PatchAsJsonAsync($"/api/projects/{p}/views/{view.Id}", new { ownerUserId = (Guid?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await fx.Sales.PatchAsJsonAsync($"/api/projects/{p}/views/{view.Id}", new { packageId = fx.OpenPackageId })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await fx.Sales.DeleteAsync($"/api/projects/{p}/views/{view.Id}")).StatusCode);

        // Owner reassignment by package authority incl. explicit clear
        var cleared = (await (await fx.It.PatchAsJsonAsync($"/api/projects/{p}/views/{view.Id}", new { ownerUserId = (Guid?)null }))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        Assert.Null(cleared.OwnerUserId);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await fx.Sales.PatchAsJsonAsync($"/api/projects/{p}/views/{view.Id}", new { description = "z" })).StatusCode);
    }

    [Fact]
    public async Task AssignableOwnersEndpoint_ListsViewerMembers_ForEditors_AndIsolatesTenants()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);
        var url = $"/api/projects/{fx.ProjectId}/governance/assignable-owners";

        var owners = (await fx.Sales.GetFromJsonAsync<List<AssignableOwnerDto>>(url, JsonOptions))!;
        Assert.Contains(owners, o => o.Email == "sales@example.com");
        Assert.Contains(owners, o => o.Email == "audit@example.com"); // Viewer can own entities

        // Viewer of a shared team: member of the workspace, but role lacks permission -> 403
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.Audit.GetAsync(url)).StatusCode);
        // Not a member of any participating team -> 404 (anti-probing)
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Outsider.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Workspace_AssignableOwners_OnlyForEditors()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        var salesWs = (await (await fx.Sales.GetAsync($"/api/projects/{fx.ProjectId}/workspace")).Content
            .ReadFromJsonAsync<ProjectWorkspaceDto>(JsonOptions))!;
        var owners = salesWs.AssignableOwners ?? [];
        Assert.Contains(owners, o => o.Email == "sales@example.com");
        Assert.Contains(owners, o => o.Email == "it@example.com");
        Assert.Contains(owners, o => o.Email == "audit@example.com"); // Viewers can own entities
        Assert.DoesNotContain(owners, o => o.Email == "out@example.com");

        var auditWs = (await (await fx.Audit.GetAsync($"/api/projects/{fx.ProjectId}/workspace")).Content
            .ReadFromJsonAsync<ProjectWorkspaceDto>(JsonOptions))!;
        Assert.Empty(auditWs.AssignableOwners ?? []);
    }

    [Fact]
    public async Task GovernanceOverview_And_MyOwnedEntities_ComputeQuality()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);
        var p = fx.ProjectId;

        var sap = (await (await fx.It.PostAsJsonAsync($"/api/projects/{p}/elements",
                new CreateElementRequest(fx.ItPackageId, ElementTypes.ArchiMateApplicationComponent, "SAP ERP", OwnerUserId: fx.SalesUserId)))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        var node = (await (await fx.It.PostAsJsonAsync($"/api/projects/{p}/elements",
                new CreateElementRequest(fx.ItPackageId, ElementTypes.ArchiMateNode, "Server-Cluster", Description: "Rechenzentrum")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        await fx.It.PostAsJsonAsync($"/api/projects/{p}/elements",
            new CreateElementRequest(fx.ItPackageId, ElementTypes.ArchiMateBusinessRole, "Rolle (nicht relevant)"));
        var view = (await (await fx.It.PostAsJsonAsync($"/api/projects/{p}/views",
                new CreateViewRequest(fx.ItPackageId, "Leere Sicht", ViewTypes.ArchiMateApplication, OwnerUserId: fx.SalesUserId)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        // Tenant isolation & Viewer read access
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Outsider.GetAsync($"/api/projects/{p}/governance/ownership")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fx.Audit.GetAsync($"/api/projects/{p}/governance/ownership")).StatusCode);

        var overview = (await (await fx.Sales.GetAsync($"/api/projects/{p}/governance/ownership")).Content
            .ReadFromJsonAsync<ProjectOwnershipOverviewDto>(JsonOptions))!;
        Assert.Equal(3, overview.Items.Count); // SAP, Node, View — BusinessRole is not owner-relevant
        Assert.Equal(2, overview.Kpis.MyEntities);
        Assert.Equal(1, overview.Kpis.UnassignedEntities);

        var sapItem = overview.Items.Single(i => i.EntityId == sap.Id);
        Assert.True(sapItem.CanEdit);
        Assert.False(sapItem.CanAssignOwner);
        Assert.Equal(OwnerRelevantElementTypes.CategoryApplications, sapItem.Category);
        var sapCodes = sapItem.Issues.Select(i => i.Code).ToHashSet();
        Assert.DoesNotContain("MISSING_OWNER", sapCodes);
        Assert.Contains("MISSING_DESCRIPTION", sapCodes);
        Assert.Contains("REVIEW_MISSING", sapCodes);
        Assert.Contains("SEMANTIC_ORPHAN", sapCodes);
        Assert.Contains("MISSING_CAPABILITY", sapCodes);
        Assert.Contains("UNCLASSIFIED_TIME", sapCodes);
        Assert.Equal(QualityLevels.Critical, sapItem.QualityLevel);

        var nodeItem = overview.Items.Single(i => i.EntityId == node.Id);
        Assert.False(nodeItem.CanEdit);
        Assert.Contains(nodeItem.Issues, i => i.Code == "MISSING_OWNER");
        Assert.Contains(nodeItem.Issues, i => i.Code == "MISSING_VENDOR_SUPPORT_END");

        var viewItem = overview.Items.Single(i => i.EntityId == view.Id);
        Assert.Equal(OwnedEntityKinds.View, viewItem.EntityKind);
        Assert.Contains(viewItem.Issues, i => i.Code == "EMPTY_VIEW");
        Assert.Contains(viewItem.Issues, i => i.Code == "VIEW_NOT_APPROVED");

        // Fixing issues raises the score
        await fx.Sales.PatchAsJsonAsync($"/api/projects/{p}/elements/{sap.Id}", new { description = "ERP" });
        await fx.Sales.PostAsJsonAsync($"/api/projects/{p}/portfolio/elements/{sap.Id}/review/confirm", new ConfirmElementReviewRequest());
        var after = (await (await fx.Sales.GetAsync($"/api/projects/{p}/governance/ownership")).Content
            .ReadFromJsonAsync<ProjectOwnershipOverviewDto>(JsonOptions))!;
        var sapAfter = after.Items.Single(i => i.EntityId == sap.Id);
        Assert.True(sapAfter.QualityScore > sapItem.QualityScore);
        Assert.DoesNotContain(sapAfter.Issues, i => i.Code is "MISSING_DESCRIPTION" or "REVIEW_MISSING");

        // Cross-project view
        var mine = (await (await fx.Sales.GetAsync("/api/me/owned-entities")).Content
            .ReadFromJsonAsync<MyOwnedEntitiesDto>(JsonOptions))!;
        Assert.Equal(2, mine.TotalCount);
        Assert.All(mine.Items, i => Assert.Equal("Owner-Projekt", i.ProjectName));
        Assert.Single(mine.Projects);

        var outsiderMine = (await (await fx.Outsider.GetAsync("/api/me/owned-entities")).Content
            .ReadFromJsonAsync<MyOwnedEntitiesDto>(JsonOptions))!;
        Assert.Equal(0, outsiderMine.TotalCount);

        // Consistency check speaks the same language
        var consistency = (await (await fx.It.GetAsync($"/api/projects/{p}/analysis/consistency")).Content
            .ReadFromJsonAsync<ConsistencyCheckResponseDto>(JsonOptions))!;
        var findings = consistency.Checks.Single(c => c.RuleId == "naming-and-completeness").Findings;
        Assert.Contains(findings, f => f.Code == "MISSING_OWNER" && f.ElementId == node.Id);
    }

    [Fact]
    public void QualityScore_TrafficLightThresholds()
    {
        Assert.Equal((100, QualityLevels.Good), EntityQualityService.Score([]));
        Assert.Equal((88, QualityLevels.Good), EntityQualityService.Score([new("A", QualitySeverities.Warning, "a")]));
        Assert.Equal((76, QualityLevels.NeedsAttention),
            EntityQualityService.Score([new("A", QualitySeverities.Warning, "a"), new("B", QualitySeverities.Warning, "b")]));
        Assert.Equal((70, QualityLevels.Critical), EntityQualityService.Score([new("E", QualitySeverities.Error, "e")]));
    }
}
