using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class ElementExternalUrlTests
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
    public async Task ElementCrudAndPartialPatch_HandleExternalUrlAndPreservation()
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Link CRUD Test")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Applikationen")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var view = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg.Id, "Übersicht", ViewTypes.ArchiMateApplication)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        // 1. Create element with trimmed http/https URL (preserving characters without re-encoding)
        var createdResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(
                pkg.Id,
                ElementTypes.ArchiMateApplicationComponent,
                "SAP S/4HANA",
                ExternalUrl: "  https://wiki.firma.ch/systems/sap-s4hana?tab=arch#section  "));
        Assert.Equal(HttpStatusCode.Created, createdResp.StatusCode);
        var created = (await createdResp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Equal("https://wiki.firma.ch/systems/sap-s4hana?tab=arch#section", created.ExternalUrl);

        // 2. Create element + node via ViewsController with http:// URL
        var createNodeResp = await alice.PostAsJsonAsync(
            $"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(
                pkg.Id,
                ElementTypes.ArchiMateApplicationComponent,
                "CRM",
                ExternalUrl: "http://intranet.firma.ch/crm"));
        Assert.Equal(HttpStatusCode.Created, createNodeResp.StatusCode);
        var createdNode = (await createNodeResp.Content.ReadFromJsonAsync<CreateElementAndNodeResponse>(JsonOptions))!;
        Assert.Equal("http://intranet.firma.ch/crm", createdNode.Element.ExternalUrl);

        // 3. Partial PATCH omitting externalUrl preserves existing link
        var patchOtherResp = await alice.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{created.Id}",
            new { alias = "ERP", description = "Kernsystem" });
        Assert.Equal(HttpStatusCode.OK, patchOtherResp.StatusCode);
        var patchedOther = (await patchOtherResp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Equal("ERP", patchedOther.Alias);
        Assert.Equal("https://wiki.firma.ch/systems/sap-s4hana?tab=arch#section", patchedOther.ExternalUrl);

        // 4. Partial PATCH setting new externalUrl keeps alias/description untouched
        var patchUrlResp = await alice.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{created.Id}",
            new { externalUrl = "https://cmdb.firma.ch/ci/42" });
        Assert.Equal(HttpStatusCode.OK, patchUrlResp.StatusCode);
        var patchedUrl = (await patchUrlResp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Equal("ERP", patchedUrl.Alias);
        Assert.Equal("Kernsystem", patchedUrl.Description);
        Assert.Equal("https://cmdb.firma.ch/ci/42", patchedUrl.ExternalUrl);

        // 5. Partial PATCH with explicit null clears externalUrl
        var clearNullResp = await alice.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{created.Id}",
            new { externalUrl = (string?)null });
        Assert.Equal(HttpStatusCode.OK, clearNullResp.StatusCode);
        var clearedNull = (await clearNullResp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Null(clearedNull.ExternalUrl);

        // 6. Set again, then clear with empty/whitespace string
        await alice.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{created.Id}",
            new { externalUrl = "https://jira.firma.ch/browse/EA-1" });
        var clearEmptyResp = await alice.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{created.Id}",
            new { externalUrl = "   " });
        Assert.Equal(HttpStatusCode.OK, clearEmptyResp.StatusCode);
        var clearedEmpty = (await clearEmptyResp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Null(clearedEmpty.ExternalUrl);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JAVASCRIPT:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("file:///etc/passwd")]
    [InlineData("ftp://files.firma.ch/export.zip")]
    [InlineData("not-a-valid-url")]
    [InlineData("https://")]
    [InlineData("http:///no-host")]
    public async Task UnsafeOrInvalidExternalUrls_AreRejectedWith400(string invalidUrl)
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Link Validation Test")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Pkg")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        var view = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/views",
            new CreateViewRequest(pkg.Id, "View", ViewTypes.ArchiMateApplication)))
            .Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;

        var createElResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "App", ExternalUrl: invalidUrl));
        Assert.Equal(HttpStatusCode.BadRequest, createElResp.StatusCode);

        var createNodeResp = await alice.PostAsJsonAsync(
            $"/api/projects/{project.Id}/views/{view.Id}/nodes/create-element",
            new CreateElementAndNodeRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "App2", ExternalUrl: invalidUrl));
        Assert.Equal(HttpStatusCode.BadRequest, createNodeResp.StatusCode);

        var validEl = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "Valid App", ExternalUrl: "https://wiki.firma.ch/valid")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        var patchResp = await alice.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{validEl.Id}",
            new { externalUrl = invalidUrl });
        Assert.Equal(HttpStatusCode.BadRequest, patchResp.StatusCode);

        // Existing valid URL remains untouched
        var ws = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{project.Id}/workspace", JsonOptions))!;
        Assert.Equal("https://wiki.firma.ch/valid", Assert.Single(ws.Elements).ExternalUrl);
    }

    [Fact]
    public async Task ExternalUrl_MaxLength2048_EnforcedOnCreateAndPatch()
    {
        using var factory = new TestWebApplicationFactory();
        var (alice, _) = await LoginAsync(factory, "alice@example.com", "Demo1234!");

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Link Length Test")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await alice.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "Pkg")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var prefix = "https://example.com/";
        var exact2048 = prefix + new string('a', 2048 - prefix.Length);
        var tooLong2049 = prefix + new string('a', 2049 - prefix.Length);

        var okResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "Exact2048", ExternalUrl: exact2048));
        Assert.Equal(HttpStatusCode.Created, okResp.StatusCode);
        var created = (await okResp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Equal(exact2048, created.ExternalUrl);

        var badCreateResp = await alice.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(pkg.Id, ElementTypes.ArchiMateApplicationComponent, "TooLong", ExternalUrl: tooLong2049));
        Assert.Equal(HttpStatusCode.BadRequest, badCreateResp.StatusCode);

        var badPatchResp = await alice.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{created.Id}",
            new { externalUrl = tooLong2049 });
        Assert.Equal(HttpStatusCode.BadRequest, badPatchResp.StatusCode);
    }

    [Fact]
    public async Task ExternalUrl_EnforcesRbacTenantIsolationAndPersonalOwnerPrivilege()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        async Task<Guid> CreateTeamAsync(string name) =>
            (await (await admin.PostAsJsonAsync("/api/admin/teams", new CreateTeamRequest(name, name)))
                .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!.Id;

        var eaTeam = await CreateTeamAsync("EA");
        var salesTeam = await CreateTeamAsync("Vertrieb");
        var itTeam = await CreateTeamAsync("IT");
        var viewerTeam = await CreateTeamAsync("Viewer");
        var commenterTeam = await CreateTeamAsync("Commenter");
        var outsiderTeam = await CreateTeamAsync("Extern");

        await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest("ea.link@example.com", "Elena EA", "Password123!", false, eaTeam, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest("sales.link@example.com", "Sven Vertrieb", "Password123!", false, salesTeam, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest("it.link@example.com", "Inga IT", "Password123!", false, itTeam, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest("viewer.link@example.com", "Vera Viewer", "Password123!", false, viewerTeam, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest("comm.link@example.com", "Carl Commenter", "Password123!", false, commenterTeam, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users", new CreateUserRequest("out.link@example.com", "Otto Extern", "Password123!", false, outsiderTeam, TeamRoles.Editor));

        var (ea, _) = await LoginAsync(factory, "ea.link@example.com", "Password123!");
        var (sales, salesAuth) = await LoginAsync(factory, "sales.link@example.com", "Password123!");
        var (it, _) = await LoginAsync(factory, "it.link@example.com", "Password123!");
        var (viewer, _) = await LoginAsync(factory, "viewer.link@example.com", "Password123!");
        var (commenter, _) = await LoginAsync(factory, "comm.link@example.com", "Password123!");
        var (outsider, _) = await LoginAsync(factory, "out.link@example.com", "Password123!");

        var project = (await (await ea.PostAsJsonAsync("/api/projects", new CreateProjectRequest("RBAC Link Test", null, eaTeam)))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await ea.PostAsJsonAsync($"/api/projects/{project.Id}/model-roots",
            new CreateModelRootRequest("Modell", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;

        await ea.PutAsJsonAsync($"/api/projects/{project.Id}/shares/{salesTeam}", new UpsertProjectTeamShareRequest(TeamRoles.Editor));
        await ea.PutAsJsonAsync($"/api/projects/{project.Id}/shares/{itTeam}", new UpsertProjectTeamShareRequest(TeamRoles.Editor));
        await ea.PutAsJsonAsync($"/api/projects/{project.Id}/shares/{viewerTeam}", new UpsertProjectTeamShareRequest(TeamRoles.Viewer));
        await ea.PutAsJsonAsync($"/api/projects/{project.Id}/shares/{commenterTeam}", new UpsertProjectTeamShareRequest(TeamRoles.Commenter));

        var itPkg = (await (await ea.PostAsJsonAsync($"/api/projects/{project.Id}/packages",
            new CreatePackageRequest(root.Id, null, "IT-Systeme", OwnerTeamId: itTeam)))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var sap = (await (await it.PostAsJsonAsync($"/api/projects/{project.Id}/elements",
            new CreateElementRequest(itPkg.Id, ElementTypes.ArchiMateApplicationComponent, "SAP ERP")))
            .Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        // Outsider (not a project member) receives 404 NotFound (anti-probing)
        Assert.Equal(HttpStatusCode.NotFound,
            (await outsider.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{sap.Id}",
                new { externalUrl = "https://wiki.firma.ch/sap" })).StatusCode);

        // Viewer & Commenter receive 403 Forbidden
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{sap.Id}",
                new { externalUrl = "https://wiki.firma.ch/sap" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await commenter.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{sap.Id}",
                new { externalUrl = "https://wiki.firma.ch/sap" })).StatusCode);

        // Foreign department editor without personal ownership receives 403 Forbidden
        Assert.Equal(HttpStatusCode.Forbidden,
            (await sales.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{sap.Id}",
                new { externalUrl = "https://wiki.firma.ch/sap" })).StatusCode);

        // Assign Sales user as personal Owner of the element in IT's package
        var assignResp = await it.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{sap.Id}",
            new { ownerUserId = salesAuth.User.Id });
        Assert.Equal(HttpStatusCode.OK, assignResp.StatusCode);

        // Personal Owner CAN set and clear externalUrl even in foreign department package
        var ownerPatchResp = await sales.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{sap.Id}",
            new { externalUrl = "https://wiki.firma.ch/systems/sap-erp" });
        Assert.Equal(HttpStatusCode.OK, ownerPatchResp.StatusCode);
        var ownerPatched = (await ownerPatchResp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Equal("https://wiki.firma.ch/systems/sap-erp", ownerPatched.ExternalUrl);

        var ownerClearResp = await sales.PatchAsJsonAsync($"/api/projects/{project.Id}/elements/{sap.Id}",
            new { externalUrl = (string?)null });
        Assert.Equal(HttpStatusCode.OK, ownerClearResp.StatusCode);
        var ownerCleared = (await ownerClearResp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
        Assert.Null(ownerCleared.ExternalUrl);
    }
}
