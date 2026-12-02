using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class DepartmentCollaborationTests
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

    [Fact]
    public async Task ConsultantMustSelectTenantAndCannotShareAcrossTenants()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");
        var (alice, identity) = await LoginAsync(factory, "alice@example.com", "Demo1234!");
        var (bob, _) = await LoginAsync(factory, "bob@example.com", "Demo1234!");
        var created = await admin.PostAsJsonAsync("/api/tenants", new { name = "Kunde B", administratorUserId = identity.User.Id });
        created.EnsureSuccessStatusCode();
        var tenantB = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var teamResponse = await alice.PostAsJsonAsync($"/api/tenants/{tenantB}/teams", new CreateTeamRequest("Energiehandel Architektur"));
        teamResponse.EnsureSuccessStatusCode();
        var teamB = (await teamResponse.Content.ReadFromJsonAsync<AdminTeamDto>())!;
        (await alice.PutAsJsonAsync($"/api/tenants/{tenantB}/teams/{teamB.Id}/members/{identity.User.Id}",
            new { role = TeamRoles.Editor })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.BadRequest, (await alice.GetAsync("/api/projects")).StatusCode);
        alice.DefaultRequestHeaders.Add("X-Tenant-Id", tenantB.ToString());
        var workspaceResponse = await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Workspace B", "", teamB.Id));
        workspaceResponse.EnsureSuccessStatusCode();
        var workspace = (await workspaceResponse.Content.ReadFromJsonAsync<ProjectSummaryDto>())!;
        var tokenResponse = await alice.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Kunde B", ["read"]));
        tokenResponse.EnsureSuccessStatusCode();
        var pat = (await tokenResponse.Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>())!;
        var mcp = factory.CreateClient();
        mcp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pat.RawToken);
        var teamA = identity.User.Memberships.Single().TeamId;
        Assert.Equal(HttpStatusCode.NotFound, (await alice.PutAsJsonAsync($"/api/projects/{workspace.Id}/shares/{teamA}",
            new UpsertProjectTeamShareRequest(TeamRoles.Editor))).StatusCode);
        var tenants = await alice.GetFromJsonAsync<JsonElement>("/api/tenants");
        var tenantA = tenants.EnumerateArray().Single(t => t.GetProperty("id").GetGuid() != tenantB).GetProperty("id").GetGuid();
        alice.DefaultRequestHeaders.Remove("X-Tenant-Id");
        alice.DefaultRequestHeaders.Add("X-Tenant-Id", tenantA.ToString());
        Assert.Equal(HttpStatusCode.NotFound, (await alice.GetAsync($"/api/projects/{workspace.Id}/workspace")).StatusCode);
        bob.DefaultRequestHeaders.Add("X-Tenant-Id", tenantB.ToString());
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync("/api/projects")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/tenants/{tenantB}/teams")).StatusCode);
        var inA = await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Workspace A", "", teamA));
        inA.EnsureSuccessStatusCode();
        var idA = (await inA.Content.ReadFromJsonAsync<ProjectSummaryDto>())!.Id;
        Assert.Equal(HttpStatusCode.NotFound, (await mcp.PostAsJsonAsync($"/api/projects/{idA}/mcp", new { })).StatusCode);
        (await admin.DeleteAsync($"/api/tenants/{tenantB}/members/{identity.User.Id}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await mcp.PostAsJsonAsync("/api/mcp", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync($"/api/projects/{idA}/workspace")).StatusCode);
    }

    private sealed record DepartmentFixture(
        Guid EaTeamId,
        Guid SalesTeamId,
        Guid ItTeamId,
        Guid AuditTeamId,
        Guid OutsiderTeamId,
        Guid ProjectId,
        Guid ModelRootId,
        HttpClient EaEditor,
        HttpClient SalesEditor,
        HttpClient ItEditor,
        HttpClient AuditEditor,
        HttpClient OutsiderEditor);

    private static async Task<DepartmentFixture> SetupDepartmentsAsync(TestWebApplicationFactory factory)
    {
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var eaTeam = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Enterprise Architecture", "Zentrale EA"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var salesTeam = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Vertrieb", "Fachabteilung Vertrieb"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var itTeam = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("IT-Plattform", "IT-Systeme"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var auditTeam = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Revision", "Interne Revision"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var outsiderTeam = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Externes Team", "Ohne Projektzugriff"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("ea.lead@example.com", "Elena Architekt", "Password123!", false, eaTeam.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("sales.ed@example.com", "Sven Vertrieb", "Password123!", false, salesTeam.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("it.ed@example.com", "Inga IT", "Password123!", false, itTeam.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("audit.ed@example.com", "Arne Revision", "Password123!", false, auditTeam.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("out.ed@example.com", "Otto Extern", "Password123!", false, outsiderTeam.Id, TeamRoles.Editor));

        var (eaClient, _) = await LoginAsync(factory, "ea.lead@example.com", "Password123!");
        var (salesClient, _) = await LoginAsync(factory, "sales.ed@example.com", "Password123!");
        var (itClient, _) = await LoginAsync(factory, "it.ed@example.com", "Password123!");
        var (auditClient, _) = await LoginAsync(factory, "audit.ed@example.com", "Password123!");
        var (outsiderClient, _) = await LoginAsync(factory, "out.ed@example.com", "Password123!");

        var project = (await (await eaClient.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Unternehmensmodell 2026", "Gemeinsames EA-Repository", eaTeam.Id)))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var root = (await (await eaClient.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("Unternehmensarchitektur", ModelNotations.Mixed)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        // Share project with Sales (Editor), IT (Editor), Audit (Viewer)
        Assert.Equal(HttpStatusCode.OK, (await eaClient.PutAsJsonAsync(
            $"/api/projects/{project.Id}/shares/{salesTeam.Id}",
            new UpsertProjectTeamShareRequest(TeamRoles.Editor))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await eaClient.PutAsJsonAsync(
            $"/api/projects/{project.Id}/shares/{itTeam.Id}",
            new UpsertProjectTeamShareRequest(TeamRoles.Editor))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await eaClient.PutAsJsonAsync(
            $"/api/projects/{project.Id}/shares/{auditTeam.Id}",
            new UpsertProjectTeamShareRequest(TeamRoles.Viewer))).StatusCode);

        return new DepartmentFixture(
            eaTeam.Id,
            salesTeam.Id,
            itTeam.Id,
            auditTeam.Id,
            outsiderTeam.Id,
            project.Id,
            root.Id,
            eaClient,
            salesClient,
            itClient,
            auditClient,
            outsiderClient);
    }

    [Fact]
    public async Task MultiTeamProjectSharing_EnforcesRoles_AntiProbing_And_CrossTeamMentions()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupDepartmentsAsync(factory);

        // Sales sees the shared project when querying by Sales teamId
        var salesProjects = (await (await fx.SalesEditor.GetAsync($"/api/projects?teamId={fx.SalesTeamId}"))
            .Content.ReadFromJsonAsync<List<ProjectSummaryDto>>(JsonOptions))!;
        var sharedSummary = Assert.Single(salesProjects, p => p.Id == fx.ProjectId);
        Assert.Equal(TeamRoles.Editor, sharedSummary.CurrentUserRole);
        Assert.False(sharedSummary.CanManageProject);
        Assert.Contains(fx.SalesTeamId, sharedSummary.EditableTeamIds ?? []);

        // Outsider team still gets strict 404 (anti-probing)
        var outsiderWsResp = await fx.OutsiderEditor.GetAsync($"/api/projects/{fx.ProjectId}/workspace");
        Assert.Equal(HttpStatusCode.NotFound, outsiderWsResp.StatusCode);

        // Audit (shared as Viewer even though Editor in Audit team -> capped at Viewer) can read workspace, gets 403 on comments
        var auditWsResp = await fx.AuditEditor.GetAsync($"/api/projects/{fx.ProjectId}/workspace");
        Assert.Equal(HttpStatusCode.OK, auditWsResp.StatusCode);
        var auditWs = (await auditWsResp.Content.ReadFromJsonAsync<ProjectWorkspaceDto>(JsonOptions))!;
        Assert.Equal(TeamRoles.Viewer, auditWs.Project.CurrentUserRole);
        Assert.Empty(auditWs.MentionableUsers ?? []);

        var auditCommentResp = await fx.AuditEditor.GetAsync($"/api/projects/{fx.ProjectId}/comments");
        Assert.Equal(HttpStatusCode.Forbidden, auditCommentResp.StatusCode);

        // Mentionable users for Sales include EA, Sales, IT, but strictly exclude Audit (Viewer)
        var mentionables = (await (await fx.SalesEditor.GetAsync($"/api/projects/{fx.ProjectId}/comments/mentionable-users"))
            .Content.ReadFromJsonAsync<List<MentionableUserDto>>(JsonOptions))!;
        Assert.Contains(mentionables, u => u.Email == "ea.lead@example.com");
        Assert.Contains(mentionables, u => u.Email == "sales.ed@example.com");
        Assert.Contains(mentionables, u => u.Email == "it.ed@example.com");
        Assert.DoesNotContain(mentionables, u => u.Email == "audit.ed@example.com");

        // Shared department editor cannot delete project or manage shares (403)
        var deleteProjResp = await fx.SalesEditor.DeleteAsync($"/api/projects/{fx.ProjectId}");
        Assert.Equal(HttpStatusCode.Forbidden, deleteProjResp.StatusCode);

        var shareAttempt = await fx.SalesEditor.PutAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/shares/{fx.OutsiderTeamId}",
            new UpsertProjectTeamShareRequest(TeamRoles.Viewer));
        Assert.Equal(HttpStatusCode.Forbidden, shareAttempt.StatusCode);

        // Removing share revokes access back to 404
        var removeShareResp = await fx.EaEditor.DeleteAsync($"/api/projects/{fx.ProjectId}/shares/{fx.AuditTeamId}");
        Assert.Equal(HttpStatusCode.NoContent, removeShareResp.StatusCode);

        var auditAfterRemove = await fx.AuditEditor.GetAsync($"/api/projects/{fx.ProjectId}/workspace");
        Assert.Equal(HttpStatusCode.NotFound, auditAfterRemove.StatusCode);
    }

    [Fact]
    public async Task PackageOwnership_Inheritance_And_CrossDepartmentReuse_WorkCorrectly()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupDepartmentsAsync(factory);

        // EA creates departmental top-level packages + 1 open package
        var salesPkg = (await (await fx.EaEditor.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/packages",
            new CreatePackageRequest(fx.ModelRootId, null, "01 Vertrieb", OwnerTeamId: fx.SalesTeamId)))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var itPkg = (await (await fx.EaEditor.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/packages",
            new CreatePackageRequest(fx.ModelRootId, null, "02 IT-Systeme", OwnerTeamId: fx.ItTeamId)))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var openPkg = (await (await fx.EaEditor.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/packages",
            new CreatePackageRequest(fx.ModelRootId, null, "99 Offen")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        // Sales cannot create top-level package (403), but CAN create sub-package inside 01 Vertrieb (inherits Sales ownership)
        var topPkgAttempt = await fx.SalesEditor.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/packages",
            new CreatePackageRequest(fx.ModelRootId, null, "Eigenmächtiger Root"));
        Assert.Equal(HttpStatusCode.Forbidden, topPkgAttempt.StatusCode);

        var salesSubPkgResp = await fx.SalesEditor.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/packages",
            new CreatePackageRequest(fx.ModelRootId, salesPkg.Id, "Auftragsabwicklung"));
        Assert.Equal(HttpStatusCode.Created, salesSubPkgResp.StatusCode);
        var salesSubPkg = (await salesSubPkgResp.Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        // IT creates SAP ERP + an IT element + IT view in 02 IT-Systeme
        var sapEl = (await (await fx.ItEditor.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/elements",
            new CreateElementRequest(itPkg.Id, ElementTypes.ArchiMateApplicationComponent, "SAP ERP")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        var crmEl = (await (await fx.ItEditor.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/elements",
            new CreateElementRequest(itPkg.Id, ElementTypes.ArchiMateApplicationComponent, "CRM Cloud")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        // Sales creates own process element & view in inherited sub-package
        var orderProc = (await (await fx.SalesEditor.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/elements",
            new CreateElementRequest(salesSubPkg.Id, ElementTypes.ArchiMateBusinessProcess, "Auftragsprüfung")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        var salesView = (await (await fx.SalesEditor.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/views",
            new CreateViewRequest(salesSubPkg.Id, "Vertriebsprozess", ViewTypes.ArchiMateLayered)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        // Sales CAN edit inside open package
        var openElResp = await fx.SalesEditor.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/elements",
            new CreateElementRequest(openPkg.Id, ElementTypes.ArchiMateBusinessRole, "Gemeinsame Rolle"));
        Assert.Equal(HttpStatusCode.Created, openElResp.StatusCode);

        // Sales CANNOT edit or delete IT's element (403)
        var editItElResp = await fx.SalesEditor.PatchAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/elements/{sapEl.Id}",
            new { title = "SAP gehackt" });
        Assert.Equal(HttpStatusCode.Forbidden, editItElResp.StatusCode);

        var deleteItElResp = await fx.SalesEditor.DeleteAsync($"/api/projects/{fx.ProjectId}/elements/{sapEl.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, deleteItElResp.StatusCode);

        // Sales CAN place IT's SAP ERP onto Sales' own diagram & connect it with a Serving relationship
        var placeProcNode = (await (await fx.SalesEditor.PostAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/views/{salesView.Id}/nodes",
            new AddViewNodeRequest(orderProc.Id, 100, 100)))
            .Content.ReadFromJsonAsync<AddViewNodeResponse>(JsonOptions))!;
        var placeSapResp = await fx.SalesEditor.PostAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/views/{salesView.Id}/nodes",
            new AddViewNodeRequest(sapEl.Id, 100, 260));
        Assert.Equal(HttpStatusCode.Created, placeSapResp.StatusCode);
        var placeSapNode = (await placeSapResp.Content.ReadFromJsonAsync<AddViewNodeResponse>(JsonOptions))!;

        var crossRelResp = await fx.SalesEditor.PostAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/relationships",
            new CreateRelationshipRequest(
                sapEl.Id,
                orderProc.Id,
                RelationshipTypes.Serving,
                "unterstützt",
                ViewId: salesView.Id,
                SourceNodeId: placeSapNode.Node.Id,
                TargetNodeId: placeProcNode.Node.Id));
        Assert.Equal(HttpStatusCode.Created, crossRelResp.StatusCode);

        // Sales CANNOT create a relationship between two purely foreign IT elements (403)
        var foreignRelResp = await fx.SalesEditor.PostAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/relationships",
            new CreateRelationshipRequest(sapEl.Id, crmEl.Id, RelationshipTypes.Flow, "Sync"));
        Assert.Equal(HttpStatusCode.Forbidden, foreignRelResp.StatusCode);

        // Once Sales approves its view, IT cannot silently delete SAP ERP (409 Conflict)
        var approveResp = await fx.SalesEditor.PatchAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/views/{salesView.Id}",
            new PatchViewRequest(Status: ViewStatuses.Approved));
        Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);

        var itDeleteProtectedResp = await fx.ItEditor.DeleteAsync($"/api/projects/{fx.ProjectId}/elements/{sapEl.Id}");
        Assert.Equal(HttpStatusCode.Conflict, itDeleteProtectedResp.StatusCode);
    }

    [Fact]
    public async Task DiagramView_Status_WriteLock_And_JsonRoundTrip_WorkCorrectly()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupDepartmentsAsync(factory);

        var salesPkg = (await (await fx.EaEditor.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/packages",
            new CreatePackageRequest(fx.ModelRootId, null, "Vertrieb", OwnerTeamId: fx.SalesTeamId)))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var el = (await (await fx.SalesEditor.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/elements",
            new CreateElementRequest(salesPkg.Id, ElementTypes.ArchiMateBusinessProcess, "Angebot erstellen")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        var view = (await (await fx.SalesEditor.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/views",
            new CreateViewRequest(salesPkg.Id, "Angebotsprozess", ViewTypes.ArchiMateBusiness)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        Assert.Equal(ViewStatuses.Draft, view.Status);
        Assert.False(view.IsLocked);

        var placed = (await (await fx.SalesEditor.PostAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/views/{view.Id}/nodes",
            new AddViewNodeRequest(el.Id, 120, 120)))
            .Content.ReadFromJsonAsync<AddViewNodeResponse>(JsonOptions))!;

        // Set Approved + Lock
        var lockResp = await fx.SalesEditor.PatchAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/views/{view.Id}",
            new PatchViewRequest(Status: ViewStatuses.Approved, IsLocked: true));
        Assert.Equal(HttpStatusCode.OK, lockResp.StatusCode);
        var lockedView = (await lockResp.Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        Assert.Equal(ViewStatuses.Approved, lockedView.Status);
        Assert.True(lockedView.IsLocked);
        Assert.Equal("Sven Vertrieb", lockedView.UpdatedByDisplayName);

        // Mutations while locked return 409 Conflict
        var moveLockedResp = await fx.SalesEditor.PatchAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/views/{view.Id}/nodes/{placed.Node.Id}/position",
            new { x = 300, y = 200 });
        Assert.Equal(HttpStatusCode.Conflict, moveLockedResp.StatusCode);

        var renameLockedResp = await fx.SalesEditor.PatchAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/views/{view.Id}",
            new PatchViewRequest(Name: "Gesperrter Name"));
        Assert.Equal(HttpStatusCode.Conflict, renameLockedResp.StatusCode);

        var deleteLockedResp = await fx.SalesEditor.DeleteAsync($"/api/projects/{fx.ProjectId}/views/{view.Id}");
        Assert.Equal(HttpStatusCode.Conflict, deleteLockedResp.StatusCode);

        // JSON Export -> Import round-trip preserves Status & IsLocked
        var exportResp = await fx.EaEditor.GetAsync($"/api/projects/{fx.ProjectId}/export");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);
        var exportJson = await exportResp.Content.ReadAsStringAsync();
        Assert.Contains("\"status\": \"Approved\"", exportJson);
        Assert.Contains("\"isLocked\": true", exportJson);

        var targetProj = (await (await fx.EaEditor.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Roundtrip Ziel", "Test", fx.EaTeamId)))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var importResp = await fx.EaEditor.PostAsync(
            $"/api/projects/{targetProj.Id}/import",
            new StringContent(exportJson, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, importResp.StatusCode);

        var importedWs = (await (await fx.EaEditor.GetAsync($"/api/projects/{targetProj.Id}/workspace"))
            .Content.ReadFromJsonAsync<ProjectWorkspaceDto>(JsonOptions))!;
        var importedView = Assert.Single(importedWs.Views);
        Assert.Equal(ViewStatuses.Approved, importedView.Status);
        Assert.True(importedView.IsLocked);

        // Unlocking works and re-enables node moves
        var unlockResp = await fx.SalesEditor.PatchAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/views/{view.Id}",
            new PatchViewRequest(IsLocked: false));
        Assert.Equal(HttpStatusCode.OK, unlockResp.StatusCode);

        var moveUnlockedResp = await fx.SalesEditor.PatchAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/views/{view.Id}/nodes/{placed.Node.Id}/position",
            new { x = 300, y = 200 });
        Assert.Equal(HttpStatusCode.OK, moveUnlockedResp.StatusCode);
    }
}
