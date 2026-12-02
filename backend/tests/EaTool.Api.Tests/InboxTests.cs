using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Inbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class InboxTests
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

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
        Guid TeamId,
        Guid TenantId,
        Guid ProjectId,
        Guid PackageId,
        Guid ElementId,
        Guid OtherElementId,
        HttpClient Editor,
        AuthResponse EditorAuth,
        HttpClient Commenter,
        AuthResponse CommenterAuth,
        HttpClient Viewer,
        AuthResponse ViewerAuth,
        HttpClient Outsider,
        HttpClient Admin);

    private static async Task<Fixture> SetupAsync(TestWebApplicationFactory factory)
    {
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");
        var teamA = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Inbox Team A", "Hauptteam"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamB = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Inbox Team B", "Fremdteam"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("i.editor@example.com", "Eva Editor", "Password123!", false, teamA.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("i.commenter@example.com", "Carl Commenter", "Password123!", false, teamA.Id, TeamRoles.Commenter));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("i.viewer@example.com", "Vera Viewer", "Password123!", false, teamA.Id, TeamRoles.Viewer));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("i.outsider@example.com", "Otto Outsider", "Password123!", false, teamB.Id, TeamRoles.Editor));

        var (editor, editorAuth) = await LoginAsync(factory, "i.editor@example.com", "Password123!");
        var (commenter, commenterAuth) = await LoginAsync(factory, "i.commenter@example.com", "Password123!");
        var (viewer, viewerAuth) = await LoginAsync(factory, "i.viewer@example.com", "Password123!");
        var (outsider, _) = await LoginAsync(factory, "i.outsider@example.com", "Password123!");

        var tenants = await editor.GetFromJsonAsync<JsonElement>("/api/tenants");
        var tenantId = tenants[0].GetProperty("id").GetGuid();

        var project = (await (await editor.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Eingang-Workspace", "Testworkspace", teamA.Id))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await editor.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await editor.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Core"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var el = await CreateElementAsync(editor, project.Id, pkg.Id, ElementTypes.ArchiMateApplicationComponent, "Order Service");
        var el2 = await CreateElementAsync(editor, project.Id, pkg.Id, ElementTypes.ArchiMateApplicationComponent, "Billing Service");

        return new Fixture(teamA.Id, tenantId, project.Id, pkg.Id, el.Id, el2.Id,
            editor, editorAuth, commenter, commenterAuth, viewer, viewerAuth, outsider, admin);
    }

    private static async Task<ModelElementDto> CreateElementAsync(HttpClient client, Guid projectId, Guid packageId, string type, string title)
    {
        var resp = await client.PostAsJsonAsync($"/api/projects/{projectId}/elements", new CreateElementRequest(packageId, type, title));
        Assert.True(resp.IsSuccessStatusCode, await resp.Content.ReadAsStringAsync());
        return (await resp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
    }

    private static async Task<CommentDto> CommentAsync(HttpClient client, Fixture fx, string body, Guid? parent = null, Guid? targetId = null)
    {
        var resp = await client.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.Element, targetId ?? fx.ElementId, body, parent));
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;
    }

    private static async Task<InboxSummaryDto> SummaryAsync(HttpClient client)
    {
        var resp = await client.GetAsync("/api/me/inbox/summary");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<InboxSummaryDto>(JsonOptions))!;
    }

    private static async Task<InboxPageDto> ListAsync(HttpClient client, Guid tenantId, string kind = "notifications", string? cursor = null)
    {
        var url = $"/api/me/inbox?tenantId={tenantId}&kind={kind}" + (cursor is null ? "" : $"&cursor={cursor}");
        var resp = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<InboxPageDto>(JsonOptions))!;
    }

    private static int Unread(InboxSummaryDto summary, Guid tenantId) =>
        summary.Tenants.Single(t => t.TenantId == tenantId).UnreadNotifications;

    [Fact]
    public async Task Mention_CreatesImmediateInboxEntry_WithPlainTextExcerpt_WithoutTouchingTheDigest()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        Assert.Equal(0, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));

        var comment = await CommentAsync(fx.Editor, fx,
            "Hallo @Carl Commenter, bitte **fett** prüfen: [Spezifikation](http://example.com/x) und `code`.");

        // Appears immediately (no 5-minute digest delay) for the mentioned person only
        var summary = await SummaryAsync(fx.Commenter);
        Assert.Equal(1, Unread(summary, fx.TenantId));
        Assert.Equal(0, Unread(await SummaryAsync(fx.Editor), fx.TenantId));

        var page = await ListAsync(fx.Commenter, fx.TenantId);
        var item = Assert.Single(page.Items);
        Assert.Equal(InboxKinds.Notification, item.Kind);
        Assert.Equal(CommentNotificationReasons.Mention, item.Type);
        Assert.Equal("Eva Editor", item.ActorDisplayName);
        Assert.Equal("Eingang-Workspace", item.ProjectName);
        Assert.Equal(CommentTargetTypes.Element, item.TargetType);
        Assert.Equal(fx.ElementId, item.TargetId);
        Assert.Equal("Order Service", item.TargetLabel);
        Assert.False(item.IsRead);
        // Markdown is stripped, not rendered
        Assert.Equal("Hallo @Carl Commenter, bitte fett prüfen: Spezifikation und code.", item.Excerpt);
        Assert.DoesNotContain("**", item.Excerpt);
        Assert.DoesNotContain("http", item.Excerpt);

        // Digest remains independent and unchanged: exactly one pending e-mail entry as before
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
        Assert.Equal(1, await db.PendingCommentNotifications.CountAsync(n => n.CommentId == comment.Id));
        Assert.Equal(1, await db.InboxNotifications.CountAsync(n => n.CommentId == comment.Id));
    }

    [Fact]
    public async Task OwnComments_AndRepliesByNonParticipants_DoNotCreateNotifications_ButThreadParticipantsAreNotified()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        // Eva starts a thread (no mention): nobody gets anything, not even herself
        var root = await CommentAsync(fx.Editor, fx, "Offene Frage zum Order Service");
        Assert.Equal(0, Unread(await SummaryAsync(fx.Editor), fx.TenantId));
        Assert.Equal(0, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));

        // Carl replies -> thread root author Eva is notified (ThreadReply); Carl himself is not
        await CommentAsync(fx.Commenter, fx, "Meine Antwort", root.Id);
        var evaPage = await ListAsync(fx.Editor, fx.TenantId);
        var reply = Assert.Single(evaPage.Items);
        Assert.Equal(CommentNotificationReasons.ThreadReply, reply.Type);
        Assert.Equal("Carl Commenter", reply.ActorDisplayName);
        Assert.Equal(0, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));

        // Eva answers -> Carl (participant) is notified. Vera only *reads* the thread -> no notification (decision: no)
        await CommentAsync(fx.Editor, fx, "Danke", root.Id);
        Assert.Equal(1, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));
        Assert.Equal(0, Unread(await SummaryAsync(fx.Viewer), fx.TenantId));
    }

    [Fact]
    public async Task MentionOnEdit_NotifiesNewlyMentionedPerson_ExactlyOnce()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        var comment = await CommentAsync(fx.Editor, fx, "Noch ohne Erwähnung");
        Assert.Equal(0, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));

        for (var i = 0; i < 2; i++)
        {
            var edit = await fx.Editor.PatchAsJsonAsync($"/api/projects/{fx.ProjectId}/comments/{comment.Id}",
                new UpdateCommentRequest("Jetzt mit @Carl Commenter dabei"));
            Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        }

        Assert.Equal(1, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));
    }

    [Fact]
    public async Task Viewers_NeverReceiveNotifications()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        await CommentAsync(fx.Editor, fx, "Hallo @Vera Viewer und @vera: bitte lesen");

        Assert.Equal(0, Unread(await SummaryAsync(fx.Viewer), fx.TenantId));
        Assert.Empty((await ListAsync(fx.Viewer, fx.TenantId)).Items);
    }

    [Fact]
    public async Task MarkRead_And_ReadAll_UpdateCounters_AndKeepReadItemsListed()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        await CommentAsync(fx.Editor, fx, "Erstens @Carl Commenter");
        await CommentAsync(fx.Editor, fx, "Zweitens @Carl Commenter", targetId: fx.OtherElementId);
        await CommentAsync(fx.Editor, fx, "Drittens @Carl Commenter", targetId: fx.OtherElementId);
        Assert.Equal(3, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));

        var items = (await ListAsync(fx.Commenter, fx.TenantId)).Items;
        Assert.Equal(3, items.Count);
        // newest first
        Assert.StartsWith("Drittens", items[0].Excerpt);

        var read = await fx.Commenter.PostAsync($"/api/me/inbox/{items[0].Id}/read", null);
        Assert.Equal(HttpStatusCode.NoContent, read.StatusCode);
        Assert.Equal(2, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));

        // idempotent
        Assert.Equal(HttpStatusCode.NoContent, (await fx.Commenter.PostAsync($"/api/me/inbox/{items[0].Id}/read", null)).StatusCode);
        Assert.Equal(2, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));

        var all = await fx.Commenter.PostAsync($"/api/me/inbox/read-all?tenantId={fx.TenantId}", null);
        Assert.Equal(HttpStatusCode.NoContent, all.StatusCode);
        Assert.Equal(0, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));

        var after = (await ListAsync(fx.Commenter, fx.TenantId)).Items;
        Assert.Equal(3, after.Count);
        Assert.All(after, i => Assert.True(i.IsRead));
    }

    [Fact]
    public async Task Pagination_ReturnsThirtyPerPage_WithCursor()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        for (var i = 0; i < 32; i++)
        {
            await CommentAsync(fx.Editor, fx, $"Eintrag {i} @Carl Commenter");
        }

        var first = await ListAsync(fx.Commenter, fx.TenantId);
        Assert.Equal(InboxService.PageSize, first.Items.Count);
        Assert.NotNull(first.NextCursor);

        var second = await ListAsync(fx.Commenter, fx.TenantId, cursor: first.NextCursor);
        Assert.Equal(2, second.Items.Count);
        Assert.Null(second.NextCursor);
        Assert.Empty(first.Items.Select(i => i.Id).Intersect(second.Items.Select(i => i.Id)));
    }

    [Fact]
    public async Task Downgrade_To_Viewer_HidesMentions_And_RestoresThemOnUpgrade()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        await CommentAsync(fx.Editor, fx, "Bitte prüfen @Carl Commenter");
        var item = Assert.Single((await ListAsync(fx.Commenter, fx.TenantId)).Items);
        Assert.Equal(1, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));

        var down = await fx.Admin.PutAsJsonAsync($"/api/admin/teams/{fx.TeamId}/members/{fx.CommenterAuth.User.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Viewer));
        Assert.True(down.IsSuccessStatusCode, await down.Content.ReadAsStringAsync());

        Assert.Equal(0, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));
        Assert.Empty((await ListAsync(fx.Commenter, fx.TenantId)).Items);
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Commenter.GetAsync($"/api/me/inbox/{item.Id}")).StatusCode);

        var up = await fx.Admin.PutAsJsonAsync($"/api/admin/teams/{fx.TeamId}/members/{fx.CommenterAuth.User.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Commenter));
        Assert.True(up.IsSuccessStatusCode, await up.Content.ReadAsStringAsync());

        Assert.Equal(1, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));
        Assert.Single((await ListAsync(fx.Commenter, fx.TenantId)).Items);
    }

    [Fact]
    public async Task DeletingTheComment_RemovesTheNotification()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        var comment = await CommentAsync(fx.Editor, fx, "Hallo @Carl Commenter");
        Assert.Equal(1, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));

        var del = await fx.Editor.DeleteAsync($"/api/projects/{fx.ProjectId}/comments/{comment.Id}");
        Assert.Equal(HttpStatusCode.NoContent, del.StatusCode);

        Assert.Equal(0, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));
        Assert.Empty((await ListAsync(fx.Commenter, fx.TenantId)).Items);
    }

    [Fact]
    public async Task DeletingTheTarget_RemovesNotifications_WithoutViolatingForeignKeys()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        await CommentAsync(fx.Editor, fx, "Hallo @Carl Commenter", targetId: fx.OtherElementId);
        Assert.Equal(1, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));

        var del = await fx.Editor.DeleteAsync($"/api/projects/{fx.ProjectId}/elements/{fx.OtherElementId}");
        Assert.True(del.IsSuccessStatusCode, await del.Content.ReadAsStringAsync());

        Assert.Equal(0, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));
    }

    [Fact]
    public async Task ForeignEntries_Return404_NeverForbidden()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        await CommentAsync(fx.Editor, fx, "Hallo @Carl Commenter");
        var item = Assert.Single((await ListAsync(fx.Commenter, fx.TenantId)).Items);

        // Not a member of the workspace's team
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Outsider.GetAsync($"/api/me/inbox/{item.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Outsider.PostAsync($"/api/me/inbox/{item.Id}/read", null)).StatusCode);
        // Member of the workspace, but not the recipient
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Editor.GetAsync($"/api/me/inbox/{item.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Editor.PostAsync($"/api/me/inbox/{item.Id}/read", null)).StatusCode);
        // Unknown id
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Commenter.GetAsync($"/api/me/inbox/{Guid.NewGuid()}")).StatusCode);
        // Foreign / unknown tenant
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Commenter.GetAsync($"/api/me/inbox?tenantId={Guid.NewGuid()}&kind=notifications")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Commenter.PostAsync($"/api/me/inbox/read-all?tenantId={Guid.NewGuid()}", null)).StatusCode);

        // Entry stays untouched
        Assert.Equal(1, Unread(await SummaryAsync(fx.Commenter), fx.TenantId));
        Assert.Equal(HttpStatusCode.OK, (await fx.Commenter.GetAsync($"/api/me/inbox/{item.Id}")).StatusCode);
    }

    [Fact]
    public async Task InvalidKind_IsRejected_AndUnauthenticatedIsUnauthorized()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await fx.Commenter.GetAsync($"/api/me/inbox?tenantId={fx.TenantId}&kind=bogus")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/me/inbox/summary")).StatusCode);
    }

    [Fact]
    public async Task Tasks_ListOpenAcceptanceCriteria_AndDisappearOnceConfirmed_ForEveryRole()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);
        var p = fx.ProjectId;

        var parallel = await CreateElementAsync(fx.Editor, p, fx.PackageId, ElementTypes.ArchiMatePlateau, "Parallelbetrieb");
        var neu = await CreateElementAsync(fx.Editor, p, fx.PackageId, ElementTypes.ArchiMatePlateau, "Neubetrieb");
        var evt = await CreateElementAsync(fx.Editor, p, fx.PackageId, ElementTypes.ArchiMateImplementationEvent, "CRM-Cutover");

        var url = $"/api/projects/{p}/elements/{evt.Id}/synchronization-point";
        var sp = await fx.Editor.PutAsJsonAsync(url,
            new UpsertSynchronizationPointRequest(parallel.Id, neu.Id, "2027-03-31", fx.EditorAuth.User.Id, null, null));
        Assert.True(sp.IsSuccessStatusCode, await sp.Content.ReadAsStringAsync());

        // Vera is only a Viewer: she still gets the task (R-02)
        var created = await fx.Editor.PostAsJsonAsync($"{url}/criteria",
            new CreateSynchronizationPointCriterionRequest("Betriebshandbuch abgenommen", null, fx.ViewerAuth.User.Id));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var criterionId = (await created.Content.ReadFromJsonAsync<SynchronizationPointDto>(JsonOptions))!.Criteria.Single().Id;
        // A criterion assigned to a team is not a personal task (decision: no)
        var teamCriterion = await fx.Editor.PostAsJsonAsync($"{url}/criteria",
            new CreateSynchronizationPointCriterionRequest("Teamkriterium", fx.TeamId));
        Assert.Equal(HttpStatusCode.Created, teamCriterion.StatusCode);

        var summary = await SummaryAsync(fx.Viewer);
        Assert.Equal(1, summary.Tenants.Single(t => t.TenantId == fx.TenantId).OpenTasks);

        var tasks = await ListAsync(fx.Viewer, fx.TenantId, "tasks");
        var task = Assert.Single(tasks.Items);
        Assert.Equal(InboxKinds.Task, task.Kind);
        Assert.Equal(InboxItemTypes.AcceptanceCriterion, task.Type);
        Assert.Equal(new DateOnly(2027, 3, 31), task.DueDate);
        Assert.Equal(evt.Id, task.TargetId);
        Assert.Equal("CRM-Cutover", task.TargetLabel);
        Assert.Equal("Betriebshandbuch abgenommen", task.Excerpt);
        Assert.Empty((await ListAsync(fx.Editor, fx.TenantId, "tasks")).Items);

        // Confirm (Editor) -> task disappears
        var confirm = await fx.Editor.PutAsJsonAsync($"{url}/criteria/{criterionId}/confirmation",
            new ConfirmSynchronizationPointCriterionRequest(true));
        Assert.True(confirm.IsSuccessStatusCode, await confirm.Content.ReadAsStringAsync());
        Assert.Empty((await ListAsync(fx.Viewer, fx.TenantId, "tasks")).Items);
        Assert.Equal(0, (await SummaryAsync(fx.Viewer)).Tenants.Single(t => t.TenantId == fx.TenantId).OpenTasks);
    }

    [Fact]
    public async Task Tasks_SummarizeOverdueReviews_AsOneEntryPerWorkspace_IgnoringNeverReviewed()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);
        var p = fx.ProjectId;

        var extra = new List<Guid> { fx.ElementId, fx.OtherElementId };
        for (var i = 0; i < 3; i++)
        {
            extra.Add((await CreateElementAsync(fx.Editor, p, fx.PackageId, ElementTypes.ArchiMateApplicationComponent, $"App {i}")).Id);
        }
        var neverReviewed = await CreateElementAsync(fx.Editor, p, fx.PackageId, ElementTypes.ArchiMateApplicationComponent, "Nie geprüft");
        var freshlyReviewed = await CreateElementAsync(fx.Editor, p, fx.PackageId, ElementTypes.ArchiMateApplicationComponent, "Frisch geprüft");

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            foreach (var id in extra)
            {
                var e = await db.ModelElements.SingleAsync(x => x.Id == id);
                e.OwnerUserId = fx.CommenterAuth.User.Id;
                e.LastReviewedAt = today.AddYears(-3);
            }
            var never = await db.ModelElements.SingleAsync(x => x.Id == neverReviewed.Id);
            never.OwnerUserId = fx.CommenterAuth.User.Id;
            var fresh = await db.ModelElements.SingleAsync(x => x.Id == freshlyReviewed.Id);
            fresh.OwnerUserId = fx.CommenterAuth.User.Id;
            fresh.LastReviewedAt = today.AddDays(-5);
            await db.SaveChangesAsync();
        }

        var tasks = await ListAsync(fx.Commenter, fx.TenantId, "tasks");
        var entry = Assert.Single(tasks.Items);
        Assert.Equal(InboxItemTypes.OverdueReviews, entry.Type);
        Assert.Equal(5, entry.Count);
        Assert.Equal("Eingang-Workspace", entry.ProjectName);
        Assert.Equal(1, (await SummaryAsync(fx.Commenter)).Tenants.Single(t => t.TenantId == fx.TenantId).OpenTasks);

        // Other people see nothing
        Assert.Empty((await ListAsync(fx.Editor, fx.TenantId, "tasks")).Items);
    }

    [Fact]
    public async Task Retention_PurgesReadEntriesOlderThanNinetyDays_ButKeepsUnreadOnes()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupAsync(factory);

        await CommentAsync(fx.Editor, fx, "Alt und gelesen @Carl Commenter");
        await CommentAsync(fx.Editor, fx, "Alt und ungelesen @Carl Commenter", targetId: fx.OtherElementId);
        var items = (await ListAsync(fx.Commenter, fx.TenantId)).Items;
        var readItem = items.Single(i => i.Excerpt!.Contains("gelesen @") && !i.Excerpt.Contains("ungelesen"));
        await fx.Commenter.PostAsync($"/api/me/inbox/{readItem.Id}/read", null);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
            var old = DateTime.UtcNow.AddDays(-InboxService.ReadRetentionDays - 5);
            await db.InboxNotifications.ExecuteUpdateAsync(s => s.SetProperty(n => n.CreatedAt, old));
            await db.InboxNotifications.Where(n => n.ReadAt != null).ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, old));
        }

        // Already invisible through the list filter ...
        var visible = (await ListAsync(fx.Commenter, fx.TenantId)).Items;
        Assert.Single(visible);
        Assert.False(visible[0].IsRead);

        // ... and physically removed by the retention job
        using (var scope = factory.Services.CreateScope())
        {
            var removed = await scope.ServiceProvider.GetRequiredService<InboxService>().PurgeReadAsync();
            Assert.Equal(1, removed);
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
            Assert.Equal(1, await db.InboxNotifications.CountAsync());
        }
    }

    [Theory]
    [InlineData("**fett** und _kursiv_", "fett und kursiv")]
    [InlineData("# Titel\n- Punkt eins\n- Punkt zwei", "Titel Punkt eins Punkt zwei")]
    [InlineData("[Link](http://x.example) und ![Bild](http://x/y.png)", "Link und Bild")]
    [InlineData("<script>alert(1)</script>Hallo", "alert(1)Hallo")]
    [InlineData("@[Carl Commenter] bitte", "@Carl Commenter bitte")]
    [InlineData("snake_case_name bleibt", "snake_case_name bleibt")]
    [InlineData("", "")]
    public void MarkdownExcerpt_StripsMarkdownAndHtml(string input, string expected) =>
        Assert.Equal(expected, MarkdownExcerpt.ToPlainText(input));

    [Fact]
    public void MarkdownExcerpt_TruncatesToOneHundredTwentyCharacters_WithEllipsis()
    {
        var result = MarkdownExcerpt.ToPlainText(new string('a', 300));
        Assert.Equal(121, result.Length);
        Assert.EndsWith("…", result);
    }
}
