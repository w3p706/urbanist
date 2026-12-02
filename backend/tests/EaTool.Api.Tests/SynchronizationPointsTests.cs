using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using EaTool.Api.Services.Mcp;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class SynchronizationPointsTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public MutableTimeProvider(DateTimeOffset initialUtcNow) => _utcNow = initialUtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private static MutableTimeProvider CreateClock()
    {
        var now = DateTimeOffset.UtcNow;
        return new MutableTimeProvider(new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second, TimeSpan.Zero));
    }

    private static async Task<(HttpClient Client, AuthResponse Auth)> LoginAsync(
        TestWebApplicationFactory factory,
        string email,
        string password)
    {
        using var bootstrap = factory.CreateClient();
        var resp = await bootstrap.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        resp.EnsureSuccessStatusCode();
        var auth = (await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions))!;
        var client = factory.CreateDefaultClient(new AutoRefreshBearerHandler(factory, auth));
        return (client, auth);
    }

    private sealed class AutoRefreshBearerHandler(TestWebApplicationFactory factory, AuthResponse initialAuth) : DelegatingHandler
    {
        private string _token = initialAuth.Token;
        private string? _refreshToken = initialAuth.RefreshToken;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            var response = await base.SendAsync(request, cancellationToken);
            if (response.StatusCode != HttpStatusCode.Unauthorized || string.IsNullOrWhiteSpace(_refreshToken))
            {
                return response;
            }

            using var refreshClient = factory.CreateClient();
            var refreshResp = await refreshClient.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(_refreshToken), cancellationToken);
            if (!refreshResp.IsSuccessStatusCode)
            {
                return response;
            }

            var refreshed = (await refreshResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions, cancellationToken))!;
            _token = refreshed.Token;
            _refreshToken = refreshed.RefreshToken;

            response.Dispose();
            using var retry = new HttpRequestMessage(request.Method, request.RequestUri);
            if (request.Content is not null)
            {
                var bytes = await request.Content.ReadAsByteArrayAsync(cancellationToken);
                retry.Content = new ByteArrayContent(bytes);
                foreach (var header in request.Content.Headers)
                {
                    retry.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }
            foreach (var header in request.Headers)
            {
                if (!string.Equals(header.Key, "Authorization", StringComparison.OrdinalIgnoreCase))
                {
                    retry.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }
            retry.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            return await base.SendAsync(retry, cancellationToken);
        }
    }

    private sealed record Fixture(
        Guid ProjectId,
        Guid ModelRootId,
        Guid OpenPackageId,
        Guid ItPackageId,
        Guid ItTeamId,
        HttpClient Ea,
        AuthResponse EaAuth,
        HttpClient Sales,
        AuthResponse SalesAuth,
        HttpClient It,
        HttpClient Viewer,
        HttpClient Commenter,
        HttpClient Outsider,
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
        await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest("comm@example.com", "Carla Kommentar", "Password123!", false, eaTeam, TeamRoles.Commenter));
        await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest("sales@example.com", "Sven Vertrieb", "Password123!", false, salesTeam, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest("it@example.com", "Inga IT", "Password123!", false, itTeam, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest("audit@example.com", "Arne Revision", "Password123!", false, auditTeam, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest("out@example.com", "Otto Extern", "Password123!", false, outsiderTeam, TeamRoles.Editor));

        var (ea, eaAuth) = await LoginAsync(factory, "ea@example.com", "Password123!");
        var (commenter, _) = await LoginAsync(factory, "comm@example.com", "Password123!");
        var (sales, salesAuth) = await LoginAsync(factory, "sales@example.com", "Password123!");
        var (it, _) = await LoginAsync(factory, "it@example.com", "Password123!");
        var (viewer, _) = await LoginAsync(factory, "audit@example.com", "Password123!");
        var (outsider, outsiderAuth) = await LoginAsync(factory, "out@example.com", "Password123!");

        var project = (await (await ea.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Cutover-Projekt", null, eaTeam)))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await ea.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
                new CreateModelRootRequest("Transformation", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        await ea.PutAsJsonAsync($"/api/projects/{project.Id}/shares/{salesTeam}", new UpsertProjectTeamShareRequest(TeamRoles.Editor));
        await ea.PutAsJsonAsync($"/api/projects/{project.Id}/shares/{itTeam}", new UpsertProjectTeamShareRequest(TeamRoles.Editor));
        await ea.PutAsJsonAsync($"/api/projects/{project.Id}/shares/{auditTeam}", new UpsertProjectTeamShareRequest(TeamRoles.Viewer));

        var openPkg = (await (await ea.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
                new CreatePackageRequest(root.Id, null, "Roadmap")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var itPkg = (await (await ea.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
                new CreatePackageRequest(root.Id, null, "IT-Migration", OwnerTeamId: itTeam)))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        return new Fixture(project.Id, root.Id, openPkg.Id, itPkg.Id, itTeam, ea, eaAuth, sales, salesAuth, it, viewer,
            commenter, outsider, outsiderAuth.User.Id);
    }

    private static async Task<ModelElementDto> CreateElementAsync(HttpClient client, Guid projectId, Guid packageId, string type, string title)
    {
        var resp = await client.PostAsJsonAsync($"/api/projects/{projectId}/elements", new CreateElementRequest(packageId, type, title));
        Assert.True(resp.IsSuccessStatusCode, await resp.Content.ReadAsStringAsync());
        return (await resp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
    }

    private static string SpUrl(Guid projectId, Guid elementId) =>
        $"/api/projects/{projectId}/elements/{elementId}/synchronization-point";

    private static async Task<SynchronizationPointDto> ReadSpAsync(HttpResponseMessage resp, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode == expected, $"Expected {expected} but got {resp.StatusCode}: {body}");
        return JsonSerializer.Deserialize<SynchronizationPointDto>(body, JsonOptions)!;
    }

    private sealed record CutoverModel(ModelElementDto Parallel, ModelElementDto Neu, ModelElementDto Handbuch, ModelElementDto Event);

    private static async Task<CutoverModel> CreateCutoverModelAsync(HttpClient client, Guid projectId, Guid packageId, Guid? eventPackageId = null) =>
        new(
            await CreateElementAsync(client, projectId, packageId, ElementTypes.ArchiMatePlateau, "Parallelbetrieb"),
            await CreateElementAsync(client, projectId, packageId, ElementTypes.ArchiMatePlateau, "Neubetrieb"),
            await CreateElementAsync(client, projectId, packageId, ElementTypes.ArchiMateDeliverable, "Betriebshandbuch"),
            await CreateElementAsync(client, projectId, eventPackageId ?? packageId, ElementTypes.ArchiMateImplementationEvent, "CRM-Cutover"));

    [Fact]
    public async Task AcceptanceScenario_CrmCutover_Confirm_Reopen_And_MultiViewVisibility()
    {
        var clock = CreateClock();
        using var factory = new TestWebApplicationFactory(timeProviderOverride: clock);
        var fx = await SetupAsync(factory);
        var p = fx.ProjectId;
        var m = await CreateCutoverModelAsync(fx.Ea, p, fx.OpenPackageId);

        var view1 = (await (await fx.Ea.PostAsJsonAsync($"/api/projects/{p}/views",
            new CreateViewRequest(fx.OpenPackageId, "Sicht 1", ViewTypes.ArchiMateImplementationMigration)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        Assert.True((await fx.Ea.PostAsJsonAsync($"/api/projects/{p}/views/{view1.Id}/nodes",
            new AddViewNodeRequest(m.Event.Id, 100, 100))).IsSuccessStatusCode);

        // 1. Mark as synchronization point without criteria (incl. simultaneous title change)
        var created = await ReadSpAsync(await fx.Ea.PutAsJsonAsync(SpUrl(p, m.Event.Id),
            new UpsertSynchronizationPointRequest(m.Parallel.Id, m.Neu.Id, "2027-03-31", fx.EaAuth.User.Id, null, "CRM-Cutover Go-Live")));
        Assert.Equal(m.Parallel.Id, created.SourcePlateauElementId);
        Assert.Equal("Parallelbetrieb", created.SourcePlateauTitle);
        Assert.Equal("Neubetrieb", created.TargetPlateauTitle);
        Assert.Equal(new DateOnly(2027, 3, 31), created.TargetDate);
        Assert.Equal("Elena Architekt", created.ApproverUserDisplayName);
        Assert.Equal("CRM-Cutover Go-Live", created.ElementTitle);
        Assert.Empty(created.Criteria);

        // 2. Add criterion with deliverable and responsible team
        var withCriterion = await ReadSpAsync(await fx.Ea.PostAsJsonAsync($"{SpUrl(p, m.Event.Id)}/criteria",
            new CreateSynchronizationPointCriterionRequest("Betriebsübernahme bestätigt", fx.ItTeamId, null, null, m.Handbuch.Id, "Übergabe im Change Board")),
            HttpStatusCode.Created);
        var criterion = Assert.Single(withCriterion.Criteria);
        Assert.Equal("IT", criterion.ResponsibleTeamName);
        Assert.Equal("Betriebshandbuch", criterion.DeliverableTitle);
        Assert.False(criterion.IsFulfilled);
        Assert.Null(criterion.ConfirmedAt);

        // 3. Confirm -> person + exact timestamp stored automatically
        clock.Advance(TimeSpan.FromHours(2));
        var confirmedAt = clock.GetUtcNow().UtcDateTime;
        var confirmed = await ReadSpAsync(await fx.Ea.PutAsJsonAsync($"{SpUrl(p, m.Event.Id)}/criteria/{criterion.Id}/confirmation",
            new ConfirmSynchronizationPointCriterionRequest(true)));
        var c1 = Assert.Single(confirmed.Criteria);
        Assert.True(c1.IsFulfilled);
        Assert.Equal(confirmedAt, c1.ConfirmedAt);
        Assert.Equal(fx.EaAuth.User.Id, c1.ConfirmedByUserId);
        Assert.Equal("Elena Architekt", c1.ConfirmedByDisplayName);

        // 4. Reopen clears confirmation
        var reopened = await ReadSpAsync(await fx.Ea.PutAsJsonAsync($"{SpUrl(p, m.Event.Id)}/criteria/{criterion.Id}/confirmation",
            new ConfirmSynchronizationPointCriterionRequest(false)));
        var c2 = Assert.Single(reopened.Criteria);
        Assert.False(c2.IsFulfilled);
        Assert.Null(c2.ConfirmedAt);
        Assert.Null(c2.ConfirmedByUserId);
        Assert.Null(c2.ConfirmedByDisplayName);

        // 5. Confirm again by a different editor at a later time
        clock.Advance(TimeSpan.FromDays(1));
        var secondConfirmAt = clock.GetUtcNow().UtcDateTime;
        var reconfirmed = await ReadSpAsync(await fx.Sales.PutAsJsonAsync($"{SpUrl(p, m.Event.Id)}/criteria/{criterion.Id}/confirmation",
            new ConfirmSynchronizationPointCriterionRequest(true, "Abgenommen im Cutover-Meeting")));
        var c3 = Assert.Single(reconfirmed.Criteria);
        Assert.Equal(secondConfirmAt, c3.ConfirmedAt);
        Assert.Equal("Sven Vertrieb", c3.ConfirmedByDisplayName);
        Assert.Equal("Abgenommen im Cutover-Meeting", c3.AcceptanceNote);

        // 6. Second view: same element shows identical synchronization point
        var view2 = (await (await fx.Ea.PostAsJsonAsync($"/api/projects/{p}/views",
            new CreateViewRequest(fx.OpenPackageId, "Sicht 2", ViewTypes.ArchiMateImplementationMigration)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        Assert.True((await fx.Ea.PostAsJsonAsync($"/api/projects/{p}/views/{view2.Id}/nodes",
            new AddViewNodeRequest(m.Event.Id, 50, 50))).IsSuccessStatusCode);

        var ws = (await fx.Commenter.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{p}/workspace", JsonOptions))!;
        var wsSp = Assert.Single(ws.SynchronizationPoints!);
        Assert.Equal(m.Event.Id, wsSp.ElementId);
        Assert.Equal("CRM-Cutover Go-Live", ws.Elements.Single(e => e.Id == m.Event.Id).Title);
        Assert.Equal(c3.ConfirmedAt, Assert.Single(wsSp.Criteria).ConfirmedAt);

        var single = await ReadSpAsync(await fx.Viewer.GetAsync(SpUrl(p, m.Event.Id)));
        Assert.Equal(wsSp.Id, single.Id);
        Assert.Single((await fx.Viewer.GetFromJsonAsync<List<SynchronizationPointDto>>($"/api/projects/{p}/synchronization-points", JsonOptions))!);

        // 7. Remove marking keeps the element
        Assert.Equal(HttpStatusCode.NoContent, (await fx.Ea.DeleteAsync(SpUrl(p, m.Event.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Ea.GetAsync(SpUrl(p, m.Event.Id))).StatusCode);
        var wsAfter = (await fx.Ea.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{p}/workspace", JsonOptions))!;
        Assert.Contains(wsAfter.Elements, e => e.Id == m.Event.Id);
        Assert.Empty(wsAfter.SynchronizationPoints!);
    }

    [Fact]
    public async Task Validation_And_HybridResponsibilities()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);
        var p = fx.ProjectId;
        var m = await CreateCutoverModelAsync(fx.Ea, p, fx.OpenPackageId);

        // Wrong element type
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Ea.PutAsJsonAsync(SpUrl(p, m.Parallel.Id),
            new UpsertSynchronizationPointRequest(m.Parallel.Id, m.Neu.Id))).StatusCode);
        // Identical plateaus
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Ea.PutAsJsonAsync(SpUrl(p, m.Event.Id),
            new UpsertSynchronizationPointRequest(m.Parallel.Id, m.Parallel.Id))).StatusCode);
        // Non-plateau as target
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Ea.PutAsJsonAsync(SpUrl(p, m.Event.Id),
            new UpsertSynchronizationPointRequest(m.Parallel.Id, m.Handbuch.Id))).StatusCode);

        // Plateau from a foreign project
        var other = (await (await fx.Ea.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Anderes Projekt")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var otherRoot = (await (await fx.Ea.PostAsJsonAsync($"/api/projects/{other.Id}/model-roots",
            new CreateModelRootRequest("M", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var otherPkg = (await (await fx.Ea.PostAsJsonAsync($"/api/projects/{other.Id}/packages",
            new CreatePackageRequest(otherRoot.Id, null, "P"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var foreignPlateau = await CreateElementAsync(fx.Ea, other.Id, otherPkg.Id, ElementTypes.ArchiMatePlateau, "Fremd");
        var foreignDeliverable = await CreateElementAsync(fx.Ea, other.Id, otherPkg.Id, ElementTypes.ArchiMateDeliverable, "Fremd-Doku");
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Ea.PutAsJsonAsync(SpUrl(p, m.Event.Id),
            new UpsertSynchronizationPointRequest(m.Parallel.Id, foreignPlateau.Id))).StatusCode);

        // Invalid date, conflicting approver fields, non-member approver
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Ea.PutAsJsonAsync(SpUrl(p, m.Event.Id),
            new UpsertSynchronizationPointRequest(m.Parallel.Id, m.Neu.Id, "31.03.2027"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Ea.PutAsJsonAsync(SpUrl(p, m.Event.Id),
            new UpsertSynchronizationPointRequest(m.Parallel.Id, m.Neu.Id, null, fx.EaAuth.User.Id, "Frau Muster"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Ea.PutAsJsonAsync(SpUrl(p, m.Event.Id),
            new UpsertSynchronizationPointRequest(m.Parallel.Id, m.Neu.Id, null, fx.OutsiderUserId))).StatusCode);

        // Criteria require an existing synchronization point
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Ea.PostAsJsonAsync($"{SpUrl(p, m.Event.Id)}/criteria",
            new CreateSynchronizationPointCriterionRequest("x"))).StatusCode);

        // Free-text approver
        var sp = await ReadSpAsync(await fx.Ea.PutAsJsonAsync(SpUrl(p, m.Event.Id),
            new UpsertSynchronizationPointRequest(m.Parallel.Id, m.Neu.Id, null, null, "  Frau Muster (Lenkungsausschuss) ")));
        Assert.Null(sp.ApproverUserId);
        Assert.Equal("Frau Muster (Lenkungsausschuss)", sp.ApproverName);

        var criteriaUrl = $"{SpUrl(p, m.Event.Id)}/criteria";
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Ea.PostAsJsonAsync(criteriaUrl,
            new CreateSynchronizationPointCriterionRequest("   "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Ea.PostAsJsonAsync(criteriaUrl,
            new CreateSynchronizationPointCriterionRequest("Doppelt", fx.ItTeamId, null, "Freitext"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Ea.PostAsJsonAsync(criteriaUrl,
            new CreateSynchronizationPointCriterionRequest("Kein Deliverable", DeliverableElementId: m.Neu.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Ea.PostAsJsonAsync(criteriaUrl,
            new CreateSynchronizationPointCriterionRequest("Fremdes Deliverable", DeliverableElementId: foreignDeliverable.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Ea.PostAsJsonAsync(criteriaUrl,
            new CreateSynchronizationPointCriterionRequest("Fremde Person", ResponsibleUserId: fx.OutsiderUserId))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Ea.PostAsJsonAsync(criteriaUrl,
            new CreateSynchronizationPointCriterionRequest("Fremdes Team", ResponsibleTeamId: Guid.NewGuid()))).StatusCode);

        // Responsible user, then switch to free text via PATCH (other fields cleared)
        var withUser = await ReadSpAsync(await fx.Ea.PostAsJsonAsync(criteriaUrl,
            new CreateSynchronizationPointCriterionRequest("Schulung durchgeführt", ResponsibleUserId: fx.SalesAuth.User.Id)), HttpStatusCode.Created);
        var crit = Assert.Single(withUser.Criteria);
        Assert.Equal("Sven Vertrieb", crit.ResponsibleUserDisplayName);

        var patched = await ReadSpAsync(await fx.Ea.PatchAsJsonAsync($"{criteriaUrl}/{crit.Id}",
            new { responsibleName = "Key-User-Gruppe", deliverableElementId = m.Handbuch.Id }));
        var pc = Assert.Single(patched.Criteria);
        Assert.Null(pc.ResponsibleUserId);
        Assert.Null(pc.ResponsibleTeamId);
        Assert.Equal("Key-User-Gruppe", pc.ResponsibleName);
        Assert.Equal(m.Handbuch.Id, pc.DeliverableElementId);
        Assert.Equal("Schulung durchgeführt", pc.Condition);

        // Explicit null clears the deliverable; omitted fields are kept
        var cleared = await ReadSpAsync(await fx.Ea.PatchAsJsonAsync($"{criteriaUrl}/{crit.Id}", new { deliverableElementId = (Guid?)null }));
        Assert.Null(Assert.Single(cleared.Criteria).DeliverableElementId);
        Assert.Equal("Key-User-Gruppe", cleared.Criteria[0].ResponsibleName);

        // Update keeps criteria; delete criterion
        var updated = await ReadSpAsync(await fx.Ea.PutAsJsonAsync(SpUrl(p, m.Event.Id),
            new UpsertSynchronizationPointRequest(m.Neu.Id, m.Parallel.Id, "2027-01-15", fx.SalesAuth.User.Id)));
        Assert.Single(updated.Criteria);
        Assert.Equal(string.Empty, updated.ApproverName);
        Assert.Equal("Sven Vertrieb", updated.ApproverUserDisplayName);

        var afterDelete = await ReadSpAsync(await fx.Ea.DeleteAsync($"{criteriaUrl}/{crit.Id}"));
        Assert.Empty(afterDelete.Criteria);
    }

    [Fact]
    public async Task Rbac_AntiProbing_And_DepartmentPackageAuthority()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);
        var p = fx.ProjectId;
        // Plateaus in the open package, event in the IT department package
        var m = await CreateCutoverModelAsync(fx.Ea, p, fx.OpenPackageId, fx.ItPackageId);
        var upsert = new UpsertSynchronizationPointRequest(m.Parallel.Id, m.Neu.Id);

        // Outsider: 404 for read and write (anti-probing)
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Outsider.GetAsync($"/api/projects/{p}/synchronization-points")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Outsider.PutAsJsonAsync(SpUrl(p, m.Event.Id), upsert)).StatusCode);

        // Viewer & Commenter: no write access
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.Viewer.PutAsJsonAsync(SpUrl(p, m.Event.Id), upsert)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.Commenter.PutAsJsonAsync(SpUrl(p, m.Event.Id), upsert)).StatusCode);

        // Sales (foreign department editor) cannot mark the IT event ...
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.Sales.PutAsJsonAsync(SpUrl(p, m.Event.Id), upsert)).StatusCode);
        // ... but IT can
        await ReadSpAsync(await fx.It.PutAsJsonAsync(SpUrl(p, m.Event.Id), upsert));

        // Read access for Viewer & Commenter
        Assert.Equal(HttpStatusCode.OK, (await fx.Viewer.GetAsync(SpUrl(p, m.Event.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fx.Commenter.GetAsync(SpUrl(p, m.Event.Id))).StatusCode);
        var viewerWs = (await fx.Viewer.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{p}/workspace", JsonOptions))!;
        Assert.Single(viewerWs.SynchronizationPoints!);

        // Sales may not change master data or remove the marking ...
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.Sales.PutAsJsonAsync(SpUrl(p, m.Event.Id),
            new UpsertSynchronizationPointRequest(m.Neu.Id, m.Parallel.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.Sales.DeleteAsync(SpUrl(p, m.Event.Id))).StatusCode);

        // ... but may add and confirm acceptance criteria (cross-team cutover acceptance)
        var added = await ReadSpAsync(await fx.Sales.PostAsJsonAsync($"{SpUrl(p, m.Event.Id)}/criteria",
            new CreateSynchronizationPointCriterionRequest("Vertrieb geschult")), HttpStatusCode.Created);
        var crit = Assert.Single(added.Criteria);
        var confirmed = await ReadSpAsync(await fx.Sales.PutAsJsonAsync($"{SpUrl(p, m.Event.Id)}/criteria/{crit.Id}/confirmation",
            new ConfirmSynchronizationPointCriterionRequest(true)));
        Assert.True(confirmed.Criteria[0].IsFulfilled);

        // Viewer / Commenter / Outsider cannot touch criteria
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.Viewer.PostAsJsonAsync($"{SpUrl(p, m.Event.Id)}/criteria",
            new CreateSynchronizationPointCriterionRequest("x"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.Commenter.PutAsJsonAsync($"{SpUrl(p, m.Event.Id)}/criteria/{crit.Id}/confirmation",
            new ConfirmSynchronizationPointCriterionRequest(false))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Outsider.DeleteAsync($"{SpUrl(p, m.Event.Id)}/criteria/{crit.Id}")).StatusCode);

        // IT may remove the marking
        Assert.Equal(HttpStatusCode.NoContent, (await fx.It.DeleteAsync(SpUrl(p, m.Event.Id))).StatusCode);
    }

    [Fact]
    public async Task ReferenceProtection_DeleteAndTypeChange()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);
        var p = fx.ProjectId;
        var m = await CreateCutoverModelAsync(fx.Ea, p, fx.OpenPackageId);
        await ReadSpAsync(await fx.Ea.PutAsJsonAsync(SpUrl(p, m.Event.Id), new UpsertSynchronizationPointRequest(m.Parallel.Id, m.Neu.Id)));
        await ReadSpAsync(await fx.Ea.PostAsJsonAsync($"{SpUrl(p, m.Event.Id)}/criteria",
            new CreateSynchronizationPointCriterionRequest("Doku übergeben", DeliverableElementId: m.Handbuch.Id)), HttpStatusCode.Created);

        // Plateau in use -> 409
        Assert.Equal(HttpStatusCode.Conflict, (await fx.Ea.DeleteAsync($"/api/projects/{p}/elements/{m.Parallel.Id}")).StatusCode);

        // Type changes away from referenced types -> 400
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Ea.PatchAsJsonAsync($"/api/projects/{p}/elements/{m.Neu.Id}",
            new { elementType = ElementTypes.ArchiMateWorkPackage })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Ea.PatchAsJsonAsync($"/api/projects/{p}/elements/{m.Event.Id}",
            new { elementType = ElementTypes.ArchiMateWorkPackage })).StatusCode);

        // Deleting the deliverable clears the reference
        Assert.Equal(HttpStatusCode.NoContent, (await fx.Ea.DeleteAsync($"/api/projects/{p}/elements/{m.Handbuch.Id}")).StatusCode);
        var sp = await ReadSpAsync(await fx.Ea.GetAsync(SpUrl(p, m.Event.Id)));
        Assert.Null(Assert.Single(sp.Criteria).DeliverableElementId);

        // Changing a referenced deliverable's type clears the reference as well
        var doc2 = await CreateElementAsync(fx.Ea, p, fx.OpenPackageId, ElementTypes.ArchiMateDeliverable, "Runbook");
        await ReadSpAsync(await fx.Ea.PatchAsJsonAsync($"{SpUrl(p, m.Event.Id)}/criteria/{sp.Criteria[0].Id}",
            new { deliverableElementId = doc2.Id }));
        Assert.Equal(HttpStatusCode.OK, (await fx.Ea.PatchAsJsonAsync($"/api/projects/{p}/elements/{doc2.Id}",
            new { elementType = ElementTypes.ArchiMateWorkPackage })).StatusCode);
        Assert.Null((await ReadSpAsync(await fx.Ea.GetAsync(SpUrl(p, m.Event.Id)))).Criteria[0].DeliverableElementId);

        // Package containing a plateau referenced from another package -> 409
        var otherPkg = (await (await fx.Ea.PostAsJsonAsync($"/api/projects/{p}/packages",
            new CreatePackageRequest(fx.ModelRootId, null, "Events"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        Assert.Equal(HttpStatusCode.OK, (await fx.Ea.PatchAsJsonAsync($"/api/projects/{p}/elements/{m.Event.Id}",
            new { packageId = otherPkg.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await fx.Ea.DeleteAsync($"/api/projects/{p}/packages/{fx.OpenPackageId}")).StatusCode);

        // Deleting the event removes the synchronization point (incl. criteria); plateaus become deletable
        Assert.Equal(HttpStatusCode.NoContent, (await fx.Ea.DeleteAsync($"/api/projects/{p}/elements/{m.Event.Id}")).StatusCode);
        Assert.Empty((await fx.Ea.GetFromJsonAsync<List<SynchronizationPointDto>>($"/api/projects/{p}/synchronization-points", JsonOptions))!);
        Assert.Equal(HttpStatusCode.NoContent, (await fx.Ea.DeleteAsync($"/api/projects/{p}/elements/{m.Parallel.Id}")).StatusCode);

        // Package containing both event and plateaus can be deleted in one go
        var m2 = await CreateCutoverModelAsync(fx.Ea, p, otherPkg.Id);
        await ReadSpAsync(await fx.Ea.PutAsJsonAsync(SpUrl(p, m2.Event.Id), new UpsertSynchronizationPointRequest(m2.Parallel.Id, m2.Neu.Id)));
        await ReadSpAsync(await fx.Ea.PostAsJsonAsync($"{SpUrl(p, m2.Event.Id)}/criteria",
            new CreateSynchronizationPointCriterionRequest("Go", DeliverableElementId: m2.Handbuch.Id)), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.NoContent, (await fx.Ea.DeleteAsync($"/api/projects/{p}/packages/{otherPkg.Id}")).StatusCode);
        Assert.Empty((await fx.Ea.GetFromJsonAsync<List<SynchronizationPointDto>>($"/api/projects/{p}/synchronization-points", JsonOptions))!);

        // Project deletion with remaining synchronization points succeeds
        var m3 = await CreateCutoverModelAsync(fx.Ea, p, fx.OpenPackageId);
        await ReadSpAsync(await fx.Ea.PutAsJsonAsync(SpUrl(p, m3.Event.Id), new UpsertSynchronizationPointRequest(m3.Parallel.Id, m3.Neu.Id)));
        Assert.Equal(HttpStatusCode.NoContent, (await fx.Ea.DeleteAsync($"/api/projects/{p}")).StatusCode);
    }

    [Fact]
    public async Task JsonExportImport_RoundTrip_WithRemapping()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);
        var p = fx.ProjectId;
        var m = await CreateCutoverModelAsync(fx.Ea, p, fx.OpenPackageId);
        await ReadSpAsync(await fx.Ea.PutAsJsonAsync(SpUrl(p, m.Event.Id),
            new UpsertSynchronizationPointRequest(m.Parallel.Id, m.Neu.Id, "2027-03-31", fx.EaAuth.User.Id)));
        var withCrit = await ReadSpAsync(await fx.Ea.PostAsJsonAsync($"{SpUrl(p, m.Event.Id)}/criteria",
            new CreateSynchronizationPointCriterionRequest("Betriebsübernahme bestätigt", fx.ItTeamId, null, null, m.Handbuch.Id, "Notiz")),
            HttpStatusCode.Created);
        await ReadSpAsync(await fx.Ea.PostAsJsonAsync($"{SpUrl(p, m.Event.Id)}/criteria",
            new CreateSynchronizationPointCriterionRequest("Hypercare beendet", ResponsibleName: "Service Desk")), HttpStatusCode.Created);
        var confirmed = await ReadSpAsync(await fx.Ea.PutAsJsonAsync($"{SpUrl(p, m.Event.Id)}/criteria/{withCrit.Criteria[0].Id}/confirmation",
            new ConfirmSynchronizationPointCriterionRequest(true)));

        var exportResp = await fx.Ea.GetAsync($"/api/projects/{p}/export");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);
        var exportedJson = await exportResp.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(exportedJson))
        {
            var sps = doc.RootElement.GetProperty("synchronizationPoints");
            Assert.Equal(1, sps.GetArrayLength());
            var sp = sps[0];
            Assert.Equal("2027-03-31", sp.GetProperty("targetDate").GetString());
            Assert.Equal("Elena Architekt", sp.GetProperty("approver").GetString());
            var crits = sp.GetProperty("criteria");
            Assert.Equal(2, crits.GetArrayLength());
            Assert.Equal("IT", crits[0].GetProperty("responsible").GetString());
            Assert.True(crits[0].GetProperty("isFulfilled").GetBoolean());
            Assert.Equal("Elena Architekt", crits[0].GetProperty("confirmedByDisplayName").GetString());
            Assert.Equal("Service Desk", crits[1].GetProperty("responsible").GetString());
        }

        // Re-import into an empty project of the same database -> UUID collision -> consistent remapping
        var target = (await (await fx.Ea.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Re-Import")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        using (var content = new StringContent(exportedJson, Encoding.UTF8, "application/json"))
        {
            var importResp = await fx.Ea.PostAsync($"/api/projects/{target.Id}/import", content);
            Assert.True(importResp.StatusCode == HttpStatusCode.OK, await importResp.Content.ReadAsStringAsync());
        }

        var ws = (await fx.Ea.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{target.Id}/workspace", JsonOptions))!;
        var imported = Assert.Single(ws.SynchronizationPoints!);
        Assert.NotEqual(confirmed.Id, imported.Id);
        Assert.NotEqual(m.Event.Id, imported.ElementId);
        Assert.Equal("CRM-Cutover", ws.Elements.Single(e => e.Id == imported.ElementId).Title);
        Assert.Equal("Parallelbetrieb", imported.SourcePlateauTitle);
        Assert.Equal("Neubetrieb", imported.TargetPlateauTitle);
        Assert.Equal(new DateOnly(2027, 3, 31), imported.TargetDate);
        Assert.Equal(fx.EaAuth.User.Id, imported.ApproverUserId);
        Assert.Equal(2, imported.Criteria.Count);
        var ic = imported.Criteria[0];
        Assert.Equal("Betriebsübernahme bestätigt", ic.Condition);
        Assert.True(ic.IsFulfilled);
        // Export uses second precision (ISO 8601 "yyyy-MM-ddTHH:mm:ssZ")
        var original = confirmed.Criteria[0].ConfirmedAt!.Value;
        Assert.Equal(original.AddTicks(-(original.Ticks % TimeSpan.TicksPerSecond)), ic.ConfirmedAt);
        Assert.Equal("Elena Architekt", ic.ConfirmedByDisplayName);
        Assert.Equal("Betriebshandbuch", ic.DeliverableTitle);
        Assert.Contains(ws.Elements, e => e.Id == ic.DeliverableElementId);
        // IT team is not participating in the target project -> preserved as free text
        Assert.Null(ic.ResponsibleTeamId);
        Assert.Equal("IT", ic.ResponsibleName);
        Assert.Equal("Service Desk", imported.Criteria[1].ResponsibleName);

        // Semantic validation: synchronization point on a non-event element is rejected
        var broken = exportedJson.Replace(
            $"\"elementId\": \"{m.Event.Id}\"",
            $"\"elementId\": \"{m.Handbuch.Id}\"");
        var target2 = (await (await fx.Ea.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Kaputt")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        using (var content = new StringContent(broken, Encoding.UTF8, "application/json"))
        {
            var resp = await fx.Ea.PostAsync($"/api/projects/{target2.Id}/import", content);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            Assert.Contains("ArchiMate_ImplementationEvent", await resp.Content.ReadAsStringAsync());
        }
    }

    // ---------------------------------------------------------------------
    // MCP / AI chat tools (shared AiModelChatTools implementation)
    // ---------------------------------------------------------------------

    private static async Task<(bool IsError, JsonDocument Payload)> CallMcpToolAsync(HttpClient client, string toolName, object arguments)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/mcp")
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = Guid.NewGuid().ToString("N"),
                method = "tools/call",
                @params = new { name = toolName, arguments }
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

    private static async Task<HttpClient> CreateMcpClientAsync(TestWebApplicationFactory factory, HttpClient user, params string[] scopes)
    {
        var created = (await (await user.PostAsJsonAsync("/api/mcp/tokens",
                new CreatePersonalAccessTokenRequest("Test", scopes)))
            .Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", created.RawToken);
        return client;
    }

    [Fact]
    public async Task McpTools_Get_Upsert_ManageCriteria_And_Remove()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);
        var p = fx.ProjectId;
        var m = await CreateCutoverModelAsync(fx.Ea, p, fx.OpenPackageId, fx.ItPackageId);

        var eaMcp = await CreateMcpClientAsync(factory, fx.Ea, McpScopes.Read, McpScopes.Write);
        var salesMcp = await CreateMcpClientAsync(factory, fx.Sales, McpScopes.Read, McpScopes.Write);
        var viewerMcp = await CreateMcpClientAsync(factory, fx.Viewer, McpScopes.Read);

        // Initial read lists the unmarked event and the available plateaus
        var (readErr, readDoc) = await CallMcpToolAsync(viewerMcp, "get_synchronization_points", new { projectId = p });
        using (readDoc)
        {
            Assert.False(readErr);
            Assert.Equal(0, readDoc.RootElement.GetProperty("synchronizationPoints").GetArrayLength());
            Assert.Equal(2, readDoc.RootElement.GetProperty("availablePlateaus").GetArrayLength());
            Assert.Equal(1, readDoc.RootElement.GetProperty("unmarkedImplementationEvents").GetArrayLength());
        }

        // Sales lacks package authority over the IT event
        var (salesUpsertErr, salesUpsertDoc) = await CallMcpToolAsync(salesMcp, "upsert_synchronization_point",
            new { projectId = p, implementationEvent = "CRM-Cutover", sourcePlateau = "Parallelbetrieb", targetPlateau = "Neubetrieb" });
        salesUpsertDoc.Dispose();
        Assert.True(salesUpsertErr);

        // Project-owner editor marks the event by titles
        var (upErr, upDoc) = await CallMcpToolAsync(eaMcp, "upsert_synchronization_point",
            new { projectId = p, implementationEvent = "CRM-Cutover", sourcePlateau = "Parallelbetrieb", targetPlateau = "Neubetrieb", targetDate = "2027-03-31", approverName = "Lenkungsausschuss" });
        using (upDoc)
        {
            Assert.False(upErr, upDoc.RootElement.ToString());
            var sp = upDoc.RootElement.GetProperty("synchronizationPoint");
            Assert.Equal("2027-03-31", sp.GetProperty("targetDate").GetString());
            Assert.Equal("Lenkungsausschuss", sp.GetProperty("approver").GetString());
        }

        // Partial update keeps plateaus, clears the target date
        var (up2Err, up2Doc) = await CallMcpToolAsync(eaMcp, "upsert_synchronization_point",
            new { projectId = p, implementationEvent = m.Event.Id.ToString(), targetDate = "CLEAR" });
        using (up2Doc)
        {
            Assert.False(up2Err, up2Doc.RootElement.ToString());
            var sp = up2Doc.RootElement.GetProperty("synchronizationPoint");
            Assert.True(!sp.TryGetProperty("targetDate", out var td) || td.ValueKind == JsonValueKind.Null);
            Assert.Equal("Parallelbetrieb", sp.GetProperty("sourcePlateauTitle").GetString());
        }

        // Sales (any project editor) creates and confirms a criterion
        var (createErr, createDoc) = await CallMcpToolAsync(salesMcp, "manage_synchronization_criterion",
            new { projectId = p, implementationEvent = "CRM-Cutover", action = "create", condition = "Betriebsübernahme bestätigt", responsibleTeam = "IT", deliverable = "Betriebshandbuch" });
        string criterionId;
        using (createDoc)
        {
            Assert.False(createErr, createDoc.RootElement.ToString());
            var crit = createDoc.RootElement.GetProperty("synchronizationPoint").GetProperty("criteria")[0];
            Assert.Equal("IT", crit.GetProperty("responsible").GetString());
            Assert.Equal("Betriebshandbuch", crit.GetProperty("deliverableTitle").GetString());
            criterionId = crit.GetProperty("id").GetString()!;
        }

        var (confirmErr, confirmDoc) = await CallMcpToolAsync(salesMcp, "manage_synchronization_criterion",
            new { projectId = p, implementationEvent = "CRM-Cutover", action = "confirm", criterionId });
        using (confirmDoc)
        {
            Assert.False(confirmErr, confirmDoc.RootElement.ToString());
            var crit = confirmDoc.RootElement.GetProperty("synchronizationPoint").GetProperty("criteria")[0];
            Assert.True(crit.GetProperty("isFulfilled").GetBoolean());
            Assert.Equal("Sven Vertrieb", crit.GetProperty("confirmedByDisplayName").GetString());
        }

        // Viewer cannot call write tools
        var (viewerWriteErr, viewerWriteDoc) = await CallMcpToolAsync(viewerMcp, "manage_synchronization_criterion",
            new { projectId = p, implementationEvent = "CRM-Cutover", action = "reopen", criterionId });
        viewerWriteDoc.Dispose();
        Assert.True(viewerWriteErr);

        // get_element_details includes the synchronization point; filter for open criteria returns nothing
        var (detailErr, detailDoc) = await CallMcpToolAsync(viewerMcp, "get_element_details",
            new { projectId = p, elementIdOrTitle = "CRM-Cutover" });
        using (detailDoc)
        {
            Assert.False(detailErr);
            Assert.Equal(1, detailDoc.RootElement.GetProperty("synchronizationPoint").GetProperty("fulfilledCriteria").GetInt32());
        }

        var (openErr, openDoc) = await CallMcpToolAsync(viewerMcp, "get_synchronization_points",
            new { projectId = p, onlyOpenCriteria = true });
        using (openDoc)
        {
            Assert.False(openErr);
            Assert.Equal(0, openDoc.RootElement.GetProperty("synchronizationPoints").GetArrayLength());
        }

        // Remove marking
        var (removeErr, removeDoc) = await CallMcpToolAsync(eaMcp, "remove_synchronization_point",
            new { projectId = p, implementationEvent = "CRM-Cutover" });
        removeDoc.Dispose();
        Assert.False(removeErr);
        Assert.Empty((await fx.Ea.GetFromJsonAsync<List<SynchronizationPointDto>>($"/api/projects/{p}/synchronization-points", JsonOptions))!);
    }
}
