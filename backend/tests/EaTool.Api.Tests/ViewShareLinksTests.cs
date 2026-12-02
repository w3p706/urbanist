using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class ViewShareLinksTests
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
    public async Task ViewShortCodes_AreCompactUnique_AndEnforceViewerMinimumPermissionsAndTenantIsolation()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var teamA = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Team Share A", "Team A"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamB = (await (await admin.PostAsJsonAsync("/api/admin/teams",
            new CreateTeamRequest("Team Share B", "Team B"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("share.editor@example.com", "Ed Editor", "Password123!", false, teamA.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("share.commenter@example.com", "Co Commenter", "Password123!", false, teamA.Id, TeamRoles.Commenter));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("share.viewer@example.com", "Vi Viewer", "Password123!", false, teamA.Id, TeamRoles.Viewer));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("share.outsider@example.com", "Ou Outsider", "Password123!", false, teamB.Id, TeamRoles.Editor));

        var (editorClient, _) = await LoginAsync(factory, "share.editor@example.com", "Password123!");
        var (commenterClient, _) = await LoginAsync(factory, "share.commenter@example.com", "Password123!");
        var (viewerClient, _) = await LoginAsync(factory, "share.viewer@example.com", "Password123!");
        var (outsiderClient, _) = await LoginAsync(factory, "share.outsider@example.com", "Password123!");
        var anonClient = factory.CreateClient();

        // Create project + model root + package + 2 views
        var proj = (await (await editorClient.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Share Test Projekt", "Desc", teamA.Id))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await editorClient.PostAsJsonAsync($"/api/projects/{proj.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await editorClient.PostAsJsonAsync($"/api/projects/{proj.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Views"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var view1 = (await (await editorClient.PostAsJsonAsync($"/api/projects/{proj.Id}/views",
            new CreateViewRequest(pkg.Id, "Anwendungslandschaft", ViewTypes.ArchiMateApplication))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        var view2 = (await (await editorClient.PostAsJsonAsync($"/api/projects/{proj.Id}/views",
            new CreateViewRequest(pkg.Id, "Technologielandschaft", ViewTypes.ArchiMateTechnology))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        // Short codes are compact (8 chars), lowercase alphanumeric, and unique
        Assert.Matches(new Regex("^[a-z0-9]{8}$"), view1.ShortCode);
        Assert.Matches(new Regex("^[a-z0-9]{8}$"), view2.ShortCode);
        Assert.NotEqual(view1.ShortCode, view2.ShortCode);

        // Workspace DTO also returns ShortCode on views
        var ws = (await viewerClient.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{proj.Id}/workspace", JsonOptions))!;
        Assert.Contains(ws.Views, v => v.Id == view1.Id && v.ShortCode == view1.ShortCode);
        Assert.Contains(ws.Views, v => v.Id == view2.Id && v.ShortCode == view2.ShortCode);

        // 1) Unauthenticated request -> 401 Unauthorized
        var anonResp = await anonClient.GetAsync($"/api/views/by-code/{view1.ShortCode}");
        Assert.Equal(HttpStatusCode.Unauthorized, anonResp.StatusCode);

        // 2) Viewer, Commenter, and Editor in Team A can resolve the short link (case-insensitive)
        foreach (var (client, codeToQuery) in new[]
        {
            (viewerClient, view1.ShortCode),
            (viewerClient, view1.ShortCode.ToUpperInvariant()),
            (commenterClient, view1.ShortCode),
            (editorClient, view1.ShortCode)
        })
        {
            var resp = await client.GetAsync($"/api/views/by-code/{codeToQuery}");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var resolved = (await resp.Content.ReadFromJsonAsync<ResolvedViewLinkDto>(JsonOptions))!;
            Assert.Equal(proj.Id, resolved.ProjectId);
            Assert.Equal(view1.Id, resolved.ViewId);
            Assert.Equal(view1.ShortCode, resolved.ShortCode);
            Assert.Equal("Anwendungslandschaft", resolved.ViewName);
            Assert.Equal("Share Test Projekt", resolved.ProjectName);
        }

        // 3) Outsider from Team B gets 404 (never 403, prevents cross-tenant probing)
        var outsiderResp = await outsiderClient.GetAsync($"/api/views/by-code/{view1.ShortCode}");
        Assert.Equal(HttpStatusCode.NotFound, outsiderResp.StatusCode);

        // 4) SuperAdmin without explicit membership in Team A also gets 404 (least privilege)
        var adminResp = await admin.GetAsync($"/api/views/by-code/{view1.ShortCode}");
        Assert.Equal(HttpStatusCode.NotFound, adminResp.StatusCode);

        // 5) Unknown or malformed short codes -> 404
        Assert.Equal(HttpStatusCode.NotFound, (await viewerClient.GetAsync("/api/views/by-code/zzzzzzzz")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await viewerClient.GetAsync("/api/views/by-code/x")).StatusCode);

        // 6) Renaming a view preserves its shortCode
        var patchResp = await editorClient.PatchAsJsonAsync($"/api/projects/{proj.Id}/views/{view1.Id}",
            new PatchViewRequest(Name: "Umbenannte Sicht"));
        patchResp.EnsureSuccessStatusCode();
        var patched = (await patchResp.Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        Assert.Equal(view1.ShortCode, patched.ShortCode);

        var afterRename = (await viewerClient.GetFromJsonAsync<ResolvedViewLinkDto>($"/api/views/by-code/{view1.ShortCode}", JsonOptions))!;
        Assert.Equal("Umbenannte Sicht", afterRename.ViewName);

        // 7) Deleting a view invalidates its short link
        var delResp = await editorClient.DeleteAsync($"/api/projects/{proj.Id}/views/{view1.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delResp.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await viewerClient.GetAsync($"/api/views/by-code/{view1.ShortCode}")).StatusCode);
    }

    [Fact]
    public async Task ImportedViews_ReceiveUniqueShortCodes_ResolvableByViewer()
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var proj = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Import ShortCode Projekt"))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;

        var rootId = Guid.NewGuid();
        var pkgId = Guid.NewGuid();
        var viewId = Guid.NewGuid();
        var importJson = $$"""
            {
              "schemaVersion": "1.0",
              "modelRoots": [
                { "id": "{{rootId}}", "name": "ArchiMate", "notation": "ArchiMate", "sortOrder": 0 }
              ],
              "packages": [
                { "id": "{{pkgId}}", "modelRootId": "{{rootId}}", "parentPackageId": null, "name": "Core", "description": "", "sortOrder": 0 }
              ],
              "elements": [],
              "relationships": [],
              "views": [
                {
                  "id": "{{viewId}}",
                  "packageId": "{{pkgId}}",
                  "name": "Importierte Sicht",
                  "viewType": "ArchiMateApplication",
                  "description": "",
                  "nodes": [],
                  "edges": []
                }
              ]
            }
            """;

        var importResp = await alice.PostAsync(
            $"/api/projects/{proj.Id}/import",
            new StringContent(importJson, Encoding.UTF8, "application/json"));
        importResp.EnsureSuccessStatusCode();

        var ws = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{proj.Id}/workspace", JsonOptions))!;
        var importedView = Assert.Single(ws.Views);
        Assert.Matches(new Regex("^[a-z0-9]{8}$"), importedView.ShortCode);

        var resolved = (await alice.GetFromJsonAsync<ResolvedViewLinkDto>($"/api/views/by-code/{importedView.ShortCode}", JsonOptions))!;
        Assert.Equal(proj.Id, resolved.ProjectId);
        Assert.Equal(importedView.Id, resolved.ViewId);
        Assert.Equal("Importierte Sicht", resolved.ViewName);
    }
}
