using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Email;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class CommentsTests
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

    private sealed record SeededProjectFixture(
        Guid TeamId,
        Guid ProjectId,
        Guid ModelRootId,
        Guid PackageId,
        Guid ViewId,
        Guid SourceElementId,
        Guid TargetElementId,
        Guid RelationshipId,
        HttpClient EditorClient,
        AuthResponse EditorAuth,
        HttpClient CommenterClient,
        AuthResponse CommenterAuth,
        HttpClient ViewerClient,
        AuthResponse ViewerAuth,
        HttpClient OutsiderClient,
        HttpClient AdminClient);

    private static async Task<SeededProjectFixture> SetupFixtureAsync(TestWebApplicationFactory factory)
    {
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var teamA = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Comments Team A", "Hauptteam"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamB = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Comments Team B", "Fremdteam"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("c.editor@example.com", "Eva Editor", "Password123!", false, teamA.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("c.commenter@example.com", "Carl Commenter", "Password123!", false, teamA.Id, TeamRoles.Commenter));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("c.viewer@example.com", "Vera Viewer", "Password123!", false, teamA.Id, TeamRoles.Viewer));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("c.outsider@example.com", "Otto Outsider", "Password123!", false, teamB.Id, TeamRoles.Editor));

        var (editor, editorAuth) = await LoginAsync(factory, "c.editor@example.com", "Password123!");
        var (commenter, commenterAuth) = await LoginAsync(factory, "c.commenter@example.com", "Password123!");
        var (viewer, viewerAuth) = await LoginAsync(factory, "c.viewer@example.com", "Password123!");
        var (outsider, _) = await LoginAsync(factory, "c.outsider@example.com", "Password123!");

        var project = (await (await editor.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Kommentar-Projekt", "Testprojekt", teamA.Id))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await editor.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await editor.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Core"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var view = (await (await editor.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg.Id, "Anwendungssicht", ViewTypes.ArchiMateApplication))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        var elA = (await (await editor.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "Order Service"))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        var elB = (await (await editor.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "Billing Service"))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        var relResp = (await (await editor.PostAsJsonAsync($"/api/projects/{project.Id}/relationships",
            new CreateRelationshipRequest(elA.Id, elB.Id, RelationshipTypes.Serving, "rechnet ab"))).Content.ReadFromJsonAsync<CreateRelationshipResponse>(JsonOptions))!;

        return new SeededProjectFixture(
            teamA.Id,
            project.Id,
            root.Id,
            pkg.Id,
            view.Id,
            elA.Id,
            elB.Id,
            relResp.Relationship.Id,
            editor,
            editorAuth,
            commenter,
            commenterAuth,
            viewer,
            viewerAuth,
            outsider,
            admin);
    }

    [Fact]
    public async Task Comments_Crud_Threads_ResolveReopen_And_Filtering_WorkAcrossAllThreeTargetTypes()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupFixtureAsync(factory);

        // 1. Create comments on View, Element, and Relationship
        var viewCommentResp = await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, fx.ViewId, "Bitte Layout dieser Sicht prüfen."));
        Assert.Equal(HttpStatusCode.Created, viewCommentResp.StatusCode);
        var viewComment = (await viewCommentResp.Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;
        Assert.Equal("Eva Editor", viewComment.AuthorDisplayName);
        Assert.Null(viewComment.ParentCommentId);
        Assert.False(viewComment.IsResolved);

        var elCommentResp = await fx.CommenterClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.Element, fx.SourceElementId, "Sollte **Order Service** nicht eine Schnittstelle haben?"));
        Assert.Equal(HttpStatusCode.Created, elCommentResp.StatusCode);
        var elComment = (await elCommentResp.Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;
        Assert.Equal("Carl Commenter", elComment.AuthorDisplayName);

        var relCommentResp = await fx.CommenterClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.Relationship, fx.RelationshipId, "Ist das Serving oder Flow?"));
        Assert.Equal(HttpStatusCode.Created, relCommentResp.StatusCode);
        var relComment = (await relCommentResp.Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;

        // 2. Reply to root comment
        var replyResp = await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.Element, fx.SourceElementId, "Guter Punkt, ergänzen wir im nächsten Sprint.", elComment.Id));
        Assert.Equal(HttpStatusCode.Created, replyResp.StatusCode);
        var reply = (await replyResp.Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;
        Assert.Equal(elComment.Id, reply.ParentCommentId);

        // 3. Nested reply-to-reply is rejected (400)
        var nestedReplyResp = await fx.CommenterClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.Element, fx.SourceElementId, "Verschachtelte Antwort", reply.Id));
        Assert.Equal(HttpStatusCode.BadRequest, nestedReplyResp.StatusCode);

        // 4. Reply with mismatched target is rejected (400)
        var mismatchReplyResp = await fx.CommenterClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, fx.ViewId, "Falsches Ziel", elComment.Id));
        Assert.Equal(HttpStatusCode.BadRequest, mismatchReplyResp.StatusCode);

        // 5. Non-existent target is rejected (404)
        var missingTargetResp = await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.Element, Guid.NewGuid(), "Kein Ziel"));
        Assert.Equal(HttpStatusCode.NotFound, missingTargetResp.StatusCode);

        // 6. Author edits own comment
        var editResp = await fx.CommenterClient.PatchAsJsonAsync($"/api/projects/{fx.ProjectId}/comments/{elComment.Id}",
            new UpdateCommentRequest("Sollte **Order Service** eine REST-Schnittstelle exponieren?"));
        Assert.Equal(HttpStatusCode.OK, editResp.StatusCode);
        var edited = (await editResp.Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;
        Assert.Contains("REST-Schnittstelle", edited.Body);
        Assert.NotNull(edited.UpdatedAt);

        // 7. Resolve & Reopen root thread; resolving a reply fails (400)
        var resolveReplyResp = await fx.EditorClient.PatchAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/comments/{reply.Id}/resolve",
            new ResolveCommentRequest(true));
        Assert.Equal(HttpStatusCode.BadRequest, resolveReplyResp.StatusCode);

        var resolveResp = await fx.EditorClient.PatchAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/comments/{elComment.Id}/resolve",
            new ResolveCommentRequest(true));
        Assert.Equal(HttpStatusCode.OK, resolveResp.StatusCode);
        var resolved = (await resolveResp.Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;
        Assert.True(resolved.IsResolved);
        Assert.NotNull(resolved.ResolvedAt);
        Assert.Equal(fx.EditorAuth.User.Id, resolved.ResolvedByUserId);
        Assert.Equal("Eva Editor", resolved.ResolvedByDisplayName);

        // Filter includeResolved=false excludes resolved root AND its replies
        var openOnly = (await fx.EditorClient.GetFromJsonAsync<List<CommentDto>>(
            $"/api/projects/{fx.ProjectId}/comments?includeResolved=false", JsonOptions))!;
        Assert.Equal(2, openOnly.Count);
        Assert.DoesNotContain(openOnly, c => c.Id == elComment.Id || c.Id == reply.Id);

        // Filter by targetType & targetId
        var relOnly = (await fx.CommenterClient.GetFromJsonAsync<List<CommentDto>>(
            $"/api/projects/{fx.ProjectId}/comments?targetType=Relationship&targetId={fx.RelationshipId}", JsonOptions))!;
        Assert.Single(relOnly);
        Assert.Equal(relComment.Id, relOnly[0].Id);

        // Reopen thread
        var reopenResp = await fx.CommenterClient.PatchAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/comments/{elComment.Id}/resolve",
            new ResolveCommentRequest(false));
        Assert.Equal(HttpStatusCode.OK, reopenResp.StatusCode);
        var reopened = (await reopenResp.Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;
        Assert.False(reopened.IsResolved);
        Assert.Null(reopened.ResolvedAt);
        Assert.Null(reopened.ResolvedByUserId);

        // Workspace includes all 4 comments for Editor and Commenter
        var wsEditor = (await fx.EditorClient.GetFromJsonAsync<ProjectWorkspaceDto>(
            $"/api/projects/{fx.ProjectId}/workspace", JsonOptions))!;
        Assert.NotNull(wsEditor.Comments);
        Assert.Equal(4, wsEditor.Comments!.Count);
    }

    [Fact]
    public async Task Comments_Rbac_ViewerCannotSeeOrWrite_CommenterCannotModerateOthers_EditorCanDeleteOthers_OutsiderGets404()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupFixtureAsync(factory);

        var editorComment = (await (await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, fx.ViewId, "Interner Review-Kommentar"))).Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;

        var commenterComment = (await (await fx.CommenterClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.Element, fx.SourceElementId, "Kommentar von Carl"))).Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;

        // Viewer gets EMPTY comments in workspace and 403 on every comment endpoint (including GET!)
        var wsViewer = (await fx.ViewerClient.GetFromJsonAsync<ProjectWorkspaceDto>(
            $"/api/projects/{fx.ProjectId}/workspace", JsonOptions))!;
        Assert.NotNull(wsViewer.Comments);
        Assert.Empty(wsViewer.Comments!);

        Assert.Equal(HttpStatusCode.Forbidden, (await fx.ViewerClient.GetAsync($"/api/projects/{fx.ProjectId}/comments")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.ViewerClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, fx.ViewId, "Verboten"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.ViewerClient.PatchAsJsonAsync($"/api/projects/{fx.ProjectId}/comments/{editorComment.Id}",
            new UpdateCommentRequest("Verboten"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.ViewerClient.PatchAsJsonAsync($"/api/projects/{fx.ProjectId}/comments/{editorComment.Id}/resolve",
            new ResolveCommentRequest(true))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.ViewerClient.DeleteAsync($"/api/projects/{fx.ProjectId}/comments/{editorComment.Id}")).StatusCode);

        // Outsider (different team) gets 404 (never 403)
        Assert.Equal(HttpStatusCode.NotFound, (await fx.OutsiderClient.GetAsync($"/api/projects/{fx.ProjectId}/comments")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fx.OutsiderClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, fx.ViewId, "Cross-tenant"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await fx.OutsiderClient.DeleteAsync($"/api/projects/{fx.ProjectId}/comments/{editorComment.Id}")).StatusCode);

        // Commenter cannot edit or delete Editor's comment (403)
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.CommenterClient.PatchAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/comments/{editorComment.Id}",
            new UpdateCommentRequest("Fremd-Edit"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.CommenterClient.DeleteAsync(
            $"/api/projects/{fx.ProjectId}/comments/{editorComment.Id}")).StatusCode);

        // Editor cannot edit Commenter's comment text (403), but CAN delete it (moderation, 204)
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.EditorClient.PatchAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/comments/{commenterComment.Id}",
            new UpdateCommentRequest("Editor-Edit auf Fremdkommentar"))).StatusCode);

        // Add a reply under Carl's comment first to verify root delete also cascades to replies
        var replyUnderCarl = (await (await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.Element, fx.SourceElementId, "Antwort", commenterComment.Id))).Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;

        var modDeleteResp = await fx.EditorClient.DeleteAsync($"/api/projects/{fx.ProjectId}/comments/{commenterComment.Id}");
        Assert.Equal(HttpStatusCode.NoContent, modDeleteResp.StatusCode);

        var remaining = (await fx.EditorClient.GetFromJsonAsync<List<CommentDto>>(
            $"/api/projects/{fx.ProjectId}/comments", JsonOptions))!;
        Assert.Single(remaining);
        Assert.Equal(editorComment.Id, remaining[0].Id);
        Assert.DoesNotContain(remaining, c => c.Id == replyUnderCarl.Id);

        // Commenter still cannot mutate model elements (403)
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.CommenterClient.PatchAsJsonAsync(
            $"/api/projects/{fx.ProjectId}/elements/{fx.SourceElementId}",
            new PatchElementRequest(Title: "Darf nicht"))).StatusCode);
    }

    [Fact]
    public async Task Comments_CascadeCleanup_WhenDeletingTargetsAndContainers()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupFixtureAsync(factory);

        // Seed comments + replies on View, Element, and Relationship
        var viewRoot = (await (await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, fx.ViewId, "View Root"))).Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;
        await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, fx.ViewId, "View Reply", viewRoot.Id));

        var relRoot = (await (await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.Relationship, fx.RelationshipId, "Rel Root"))).Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;
        await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.Relationship, fx.RelationshipId, "Rel Reply", relRoot.Id));

        var elRoot = (await (await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.Element, fx.SourceElementId, "El Root"))).Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;
        await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.Element, fx.SourceElementId, "El Reply", elRoot.Id));

        // 1. Deleting View removes its comments + replies
        Assert.Equal(HttpStatusCode.NoContent, (await fx.EditorClient.DeleteAsync($"/api/projects/{fx.ProjectId}/views/{fx.ViewId}")).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
            Assert.Equal(0, await db.ModelComments.CountAsync(c => c.TargetType == CommentTargetTypes.View));
            Assert.Equal(4, await db.ModelComments.CountAsync(c => c.ProjectId == fx.ProjectId));
        }

        // 2. Deleting SourceElement removes BOTH its Element comments AND its incident Relationship comments
        Assert.Equal(HttpStatusCode.NoContent, (await fx.EditorClient.DeleteAsync($"/api/projects/{fx.ProjectId}/elements/{fx.SourceElementId}")).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
            Assert.Equal(0, await db.ModelComments.CountAsync(c => c.ProjectId == fx.ProjectId));
        }

        // 3. Deleting Package / Project removes remaining comments cleanly
        await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.Element, fx.TargetElementId, "Target El Comment"));
        Assert.Equal(HttpStatusCode.NoContent, (await fx.EditorClient.DeleteAsync($"/api/projects/{fx.ProjectId}/packages/{fx.PackageId}")).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
            Assert.Equal(0, await db.ModelComments.CountAsync(c => c.ProjectId == fx.ProjectId));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await fx.EditorClient.DeleteAsync($"/api/projects/{fx.ProjectId}")).StatusCode);
    }

    [Fact]
    public async Task Comments_SignalR_BroadcastsToEditorAndCommenter_NeverToViewer()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupFixtureAsync(factory);

        var serverHandler = factory.Server.CreateHandler();

        HubConnection BuildHub(string token) =>
            new HubConnectionBuilder()
                .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/collaboration"), options =>
                {
                    options.HttpMessageHandlerFactory = _ => serverHandler;
                    options.AccessTokenProvider = () => Task.FromResult<string?>(token);
                })
                .Build();

        await using var commenterHub = BuildHub(fx.CommenterAuth.Token);
        await using var viewerHub = BuildHub(fx.ViewerAuth.Token);

        var commenterCreatedTcs = new TaskCompletionSource<CommentDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var commenterUpdatedTcs = new TaskCompletionSource<CommentDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var commenterDeletedTcs = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);

        var viewerReceivedAnyCommentEvent = false;
        var viewerElementUpdateTcs = new TaskCompletionSource<ModelElementDto>(TaskCreationOptions.RunContinuationsAsynchronously);

        commenterHub.On<CommentDto>("CommentCreated", c => commenterCreatedTcs.TrySetResult(c));
        commenterHub.On<CommentDto>("CommentUpdated", c => commenterUpdatedTcs.TrySetResult(c));
        commenterHub.On<JsonElement>("CommentDeleted", payload =>
        {
            if (payload.TryGetProperty("id", out var idProp) && Guid.TryParse(idProp.GetString(), out var id))
            {
                commenterDeletedTcs.TrySetResult(id);
            }
        });

        viewerHub.On<CommentDto>("CommentCreated", _ => viewerReceivedAnyCommentEvent = true);
        viewerHub.On<CommentDto>("CommentUpdated", _ => viewerReceivedAnyCommentEvent = true);
        viewerHub.On<JsonElement>("CommentDeleted", _ => viewerReceivedAnyCommentEvent = true);
        viewerHub.On<ModelElementDto>("ElementUpdated", el => viewerElementUpdateTcs.TrySetResult(el));

        await commenterHub.StartAsync();
        await viewerHub.StartAsync();
        await commenterHub.InvokeAsync("JoinProject", fx.ProjectId.ToString("D"));
        await viewerHub.InvokeAsync("JoinProject", fx.ProjectId.ToString("D"));

        // Editor creates, updates, and deletes a comment
        var created = (await (await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, fx.ViewId, "Live SignalR Test"))).Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;

        var receivedCreated = await commenterCreatedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(created.Id, receivedCreated.Id);

        await fx.EditorClient.PatchAsJsonAsync($"/api/projects/{fx.ProjectId}/comments/{created.Id}/resolve",
            new ResolveCommentRequest(true));
        var receivedUpdated = await commenterUpdatedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(receivedUpdated.IsResolved);

        await fx.EditorClient.DeleteAsync($"/api/projects/{fx.ProjectId}/comments/{created.Id}");
        var receivedDeletedId = await commenterDeletedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(created.Id, receivedDeletedId);

        // Trigger a normal model update to confirm Viewer's SignalR connection is live & synced,
        // while still having received ZERO comment events.
        await fx.EditorClient.PatchAsJsonAsync($"/api/projects/{fx.ProjectId}/elements/{fx.SourceElementId}",
            new PatchElementRequest(Title: "Order Service v2"));
        var viewerEl = await viewerElementUpdateTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Order Service v2", viewerEl.Title);
        Assert.False(viewerReceivedAnyCommentEvent);
    }

    [Fact]
    public async Task LiveRoleChange_PushesAccessToOpenSessions_AlignsCommentsGroup_AndRefreshesMentions()
    {
        using var factory = new TestWebApplicationFactory();
        var fx = await SetupFixtureAsync(factory);
        var serverHandler = factory.Server.CreateHandler();
        var projectKey = fx.ProjectId.ToString("D");

        HubConnection BuildHub(string token) =>
            new HubConnectionBuilder()
                .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/collaboration"), options =>
                {
                    options.HttpMessageHandlerFactory = _ => serverHandler;
                    options.AccessTokenProvider = () => Task.FromResult<string?>(token);
                })
                .Build();

        await using var commenterHub = BuildHub(fx.CommenterAuth.Token);
        await using var editorHub = BuildHub(fx.EditorAuth.Token);

        var accessChanges = System.Threading.Channels.Channel.CreateUnbounded<ProjectAccessChangedEventDto>();
        var mentionsChanged = System.Threading.Channels.Channel.CreateUnbounded<JsonElement>();
        var commenterComments = System.Threading.Channels.Channel.CreateUnbounded<CommentDto>();
        var commenterElements = System.Threading.Channels.Channel.CreateUnbounded<ModelElementDto>();
        var accessRevoked = false;

        commenterHub.On<ProjectAccessChangedEventDto>("ProjectAccessChanged", e => accessChanges.Writer.TryWrite(e));
        commenterHub.On<CommentDto>("CommentCreated", c => commenterComments.Writer.TryWrite(c));
        commenterHub.On<ModelElementDto>("ElementUpdated", el => commenterElements.Writer.TryWrite(el));
        commenterHub.On<JsonElement>("AccessRevoked", _ => accessRevoked = true);
        editorHub.On<JsonElement>("MentionableUsersChanged", p => mentionsChanged.Writer.TryWrite(p));

        await commenterHub.StartAsync();
        await editorHub.StartAsync();
        await commenterHub.InvokeAsync("JoinProject", projectKey);
        await editorHub.InvokeAsync("JoinProject", projectKey);

        var commenterId = fx.CommenterAuth.User.Id;
        var timeout = TimeSpan.FromSeconds(5);

        // --- Downgrade Commenter -> Viewer -------------------------------------------------------
        (await fx.AdminClient.PutAsJsonAsync($"/api/admin/teams/{fx.TeamId}/members/{commenterId}",
            new UpsertTeamMemberRequest(TeamRoles.Viewer))).EnsureSuccessStatusCode();

        var downgrade = await accessChanges.Reader.ReadAsync().AsTask().WaitAsync(timeout);
        Assert.Equal(fx.ProjectId, downgrade.ProjectId);
        Assert.Equal(TeamRoles.Viewer, downgrade.Role);

        var mentionEvt = await mentionsChanged.Reader.ReadAsync().AsTask().WaitAsync(timeout);
        Assert.Equal(projectKey, mentionEvt.GetProperty("projectId").GetString());

        // Server refuses further comment access, the access snapshot carries no comment data
        Assert.Equal(HttpStatusCode.Forbidden,
            (await fx.CommenterClient.GetAsync($"/api/projects/{fx.ProjectId}/comments")).StatusCode);
        var viewerSnapshot = (await fx.CommenterClient.GetFromJsonAsync<ProjectAccessSnapshotDto>(
            $"/api/projects/{fx.ProjectId}/access", JsonOptions))!;
        Assert.Equal(TeamRoles.Viewer, viewerSnapshot.CurrentUserRole);
        Assert.Empty(viewerSnapshot.Comments);
        Assert.Empty(viewerSnapshot.MentionableUsers);
        Assert.Empty(viewerSnapshot.AssignableOwners);

        // Downgraded user disappears from @mention suggestions
        var mentionable = (await fx.EditorClient.GetFromJsonAsync<List<MentionableUserDto>>(
            $"/api/projects/{fx.ProjectId}/comments/mentionable-users", JsonOptions))!;
        Assert.DoesNotContain(mentionable, u => u.Id == commenterId);

        // Connection was removed from the comments group but stays in the workspace group
        await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, fx.ViewId, "Nach Herabstufung"));
        await fx.EditorClient.PatchAsJsonAsync($"/api/projects/{fx.ProjectId}/elements/{fx.SourceElementId}",
            new PatchElementRequest(Title: "Barrier 1"));
        Assert.Equal("Barrier 1", (await commenterElements.Reader.ReadAsync().AsTask().WaitAsync(timeout)).Title);
        Assert.False(commenterComments.Reader.TryRead(out _));

        // --- Upgrade Viewer -> Editor ------------------------------------------------------------
        (await fx.AdminClient.PutAsJsonAsync($"/api/admin/teams/{fx.TeamId}/members/{commenterId}",
            new UpsertTeamMemberRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();

        var upgrade = await accessChanges.Reader.ReadAsync().AsTask().WaitAsync(timeout);
        Assert.Equal(TeamRoles.Editor, upgrade.Role);

        var editorSnapshot = (await fx.CommenterClient.GetFromJsonAsync<ProjectAccessSnapshotDto>(
            $"/api/projects/{fx.ProjectId}/access", JsonOptions))!;
        Assert.Equal(TeamRoles.Editor, editorSnapshot.CurrentUserRole);
        Assert.Single(editorSnapshot.Comments);
        Assert.NotEmpty(editorSnapshot.AssignableOwners);

        // Same open connection is back in the comments group without re-joining
        var live = (await (await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, fx.ViewId, "Nach Höherstufung"))).Content
            .ReadFromJsonAsync<CommentDto>(JsonOptions))!;
        Assert.Equal(live.Id, (await commenterComments.Reader.ReadAsync().AsTask().WaitAsync(timeout)).Id);

        // Newly granted edit rights work immediately
        Assert.True((await fx.CommenterClient.PatchAsJsonAsync($"/api/projects/{fx.ProjectId}/elements/{fx.SourceElementId}",
            new PatchElementRequest(Title: "Vom Ex-Viewer bearbeitet"))).IsSuccessStatusCode);

        Assert.False(accessRevoked);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public ManualTimeProvider(DateTimeOffset startUtc)
        {
            _utcNow = startUtc;
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    [Fact]
    public async Task CommentNotifications_MentionsAndThreadReplies_Delay5Minutes_BundleIntoDigest_AndExcludeViewers()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        using var factory = new TestWebApplicationFactory(timeProviderOverride: clock);
        var fx = await SetupFixtureAsync(factory);

        // Add a 3rd eligible user (Diana Editor 2) to test multi-participant threads
        await fx.AdminClient.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("c.diana@example.com", "Diana Design", "Password123!", false, fx.TeamId, TeamRoles.Editor));
        var (dianaClient, _) = await LoginAsync(factory, "c.diana@example.com", "Password123!");

        // 1. Mentionable users list includes Editor + Commenter + Diana, NEVER Viewer or Outsider
        var mentionable = (await fx.EditorClient.GetFromJsonAsync<List<MentionableUserDto>>(
            $"/api/projects/{fx.ProjectId}/comments/mentionable-users", JsonOptions))!;
        Assert.Equal(3, mentionable.Count);
        Assert.Contains(mentionable, u => u.Email == "c.editor@example.com");
        Assert.Contains(mentionable, u => u.Email == "c.commenter@example.com");
        Assert.Contains(mentionable, u => u.Email == "c.diana@example.com");
        Assert.DoesNotContain(mentionable, u => u.Email == "c.viewer@example.com");
        Assert.DoesNotContain(mentionable, u => u.Email == "c.outsider@example.com");

        // Viewer gets 403 on mentionable-users and empty list in workspace
        Assert.Equal(HttpStatusCode.Forbidden, (await fx.ViewerClient.GetAsync($"/api/projects/{fx.ProjectId}/comments/mentionable-users")).StatusCode);
        var wsViewer = (await fx.ViewerClient.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{fx.ProjectId}/workspace", JsonOptions))!;
        Assert.Empty(wsViewer.MentionableUsers ?? []);

        // 2. At t=0:00 Eva creates a comment mentioning @Carl Commenter AND @Vera Viewer (Viewer must be ignored!)
        var rootOnEl = (await (await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.Element, fx.SourceElementId,
                "Hallo @Carl Commenter und @Vera Viewer, bitte einmal prüfen!"))).Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;

        // 3. At t=2:00 Diana replies to Eva's thread -> Eva (root author) gets ThreadReply; Carl gets another mention via email
        clock.Advance(TimeSpan.FromMinutes(2));
        await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, fx.ViewId,
                "Zweiter Hinweis an @c.commenter@example.com auf der View."));

        await dianaClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.Element, fx.SourceElementId,
                "Ich stimme zu, @Carl Commenter übernimmt die Prüfung.", rootOnEl.Id));

        // 4. At t=4:59 (1 second before 5-minute delay expires): NO digest emails may be enqueued yet!
        clock.Advance(TimeSpan.FromSeconds(179)); // total = 4m 59s since t=0:00
        using (var scope = factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<CommentNotificationService>();
            var enqueued = await svc.ProcessDueDigestsAsync();
            Assert.Equal(0, enqueued);
        }

        // 5. At t=5:01 (5-minute window elapsed for Carl's first mention at t=0:00; Diana's reply at t=2:00 is bundled into Carl's email!):
        // Note: Eva's first notification was at t=2:00 (due at t=7:00), so at t=5:01 ONLY Carl's bucket is due and bundles ALL 3 of Carl's notifications!
        clock.Advance(TimeSpan.FromSeconds(2)); // total = 5m 01s
        using (var scope = factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<CommentNotificationService>();
            var processor = scope.ServiceProvider.GetRequiredService<EmailOutboxProcessor>();
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();

            await svc.ProcessDueDigestsAsync();
            await processor.ProcessBatchAsync();

            // Wait briefly if background EmailOutboxWorker claimed the outbox row concurrently
            for (var attempt = 0; attempt < 20; attempt++)
            {
                var status = await db.EmailOutboxMessages
                    .AsNoTracking()
                    .Where(m => m.ToEmail == "c.commenter@example.com")
                    .Select(m => m.Status)
                    .SingleOrDefaultAsync();
                if (status == EmailOutboxStatuses.Sent) break;
                await Task.Delay(50);
            }

            var carlMessages = await db.EmailOutboxMessages
                .AsNoTracking()
                .Where(m => m.ToEmail == "c.commenter@example.com")
                .ToListAsync();
            Assert.Single(carlMessages);
            Assert.Equal(EmailOutboxStatuses.Sent, carlMessages[0].Status);
            Assert.Contains("3 neue Kommentar-Benachrichtigungen", carlMessages[0].Subject);
            Assert.Contains("Order Service", carlMessages[0].TextBody);
            Assert.Contains("Anwendungssicht", carlMessages[0].TextBody);
            Assert.Contains("Diana Design", carlMessages[0].TextBody);
            Assert.Contains("commentTargetType=Element", carlMessages[0].TextBody);

            // Eva's bucket is NOT due yet at t=5:01 (scheduled for t=7:00)
            Assert.Equal(0, await db.EmailOutboxMessages.CountAsync(m => m.ToEmail == "c.editor@example.com"));
            // Viewer NEVER receives any email
            Assert.Equal(0, await db.EmailOutboxMessages.CountAsync(m => m.ToEmail == "c.viewer@example.com"));
        }

        // 6. Carl replies at t=5:10 to the thread -> ALL prior participants (Eva + Diana) get notified, Carl (self) does NOT!
        clock.Advance(TimeSpan.FromSeconds(9)); // t=5:10
        await fx.CommenterClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.Element, fx.SourceElementId,
                "Erledigt! @Eva Editor zur Info.", rootOnEl.Id));

        // Advance to t=10:15 so both Eva's bucket (due at t=7:00, bundling Diana's reply + Carl's mention) and Diana's bucket (due at t=10:10) flush!
        clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(5));
        using (var scope = factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<CommentNotificationService>();
            var processor = scope.ServiceProvider.GetRequiredService<EmailOutboxProcessor>();
            var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();

            await svc.ProcessDueDigestsAsync();
            await processor.ProcessBatchAsync();

            var evaMail = await db.EmailOutboxMessages.AsNoTracking()
                .SingleAsync(m => m.ToEmail == "c.editor@example.com");
            Assert.Contains("2 neue Kommentar-Benachrichtigungen", evaMail.Subject);
            Assert.Contains("Diana Design", evaMail.TextBody);
            Assert.Contains("Carl Commenter", evaMail.TextBody);

            var dianaMail = await db.EmailOutboxMessages.AsNoTracking()
                .SingleAsync(m => m.ToEmail == "c.diana@example.com");
            Assert.Contains("Neue Antwort von Carl Commenter", dianaMail.Subject);
            Assert.Contains("Erledigt!", dianaMail.TextBody);

            // Carl (self) received no new email for his own reply
            Assert.Equal(1, await db.EmailOutboxMessages.CountAsync(m => m.ToEmail == "c.commenter@example.com"));
            // Still zero emails for Viewer
            Assert.Equal(0, await db.EmailOutboxMessages.CountAsync(m => m.ToEmail == "c.viewer@example.com"));
        }
    }

    [Fact]
    public async Task CommentNotifications_DeletedCommentOrDowngradedToViewer_SendsNoEmail()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 11, 25, 14, 0, 0, TimeSpan.Zero));
        using var factory = new TestWebApplicationFactory(timeProviderOverride: clock);
        var fx = await SetupFixtureAsync(factory);

        // 1. Eva mentions Carl, then deletes the comment before 5 minutes elapse -> 0 emails
        var deletedComment = (await (await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, fx.ViewId, "Versehentlicher Kommentar @Carl Commenter"))).Content.ReadFromJsonAsync<CommentDto>(JsonOptions))!;

        Assert.Equal(HttpStatusCode.NoContent, (await fx.EditorClient.DeleteAsync($"/api/projects/{fx.ProjectId}/comments/{deletedComment.Id}")).StatusCode);

        // 2. Eva creates a second comment mentioning Carl, then Admin downgrades Carl to Viewer during the 5-minute window -> 0 emails!
        await fx.EditorClient.PostAsJsonAsync($"/api/projects/{fx.ProjectId}/comments",
            new CreateCommentRequest(CommentTargetTypes.View, fx.ViewId, "Vertraulich für @Carl Commenter"));

        var downgradeResp = await fx.AdminClient.PutAsJsonAsync(
            $"/api/admin/teams/{fx.TeamId}/members/{fx.CommenterAuth.User.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Viewer));
        Assert.Equal(HttpStatusCode.OK, downgradeResp.StatusCode);

        // Advance past 5 minutes and flush digests
        clock.Advance(TimeSpan.FromMinutes(6));
        using var scope = factory.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<CommentNotificationService>();
        var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();

        var enqueued = await svc.ProcessDueDigestsAsync();
        Assert.Equal(0, enqueued);
        Assert.Equal(0, await db.EmailOutboxMessages.CountAsync(m => m.ToEmail == "c.commenter@example.com"));
    }
}
