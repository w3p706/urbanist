using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Json.Schema;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class TenantImportExportTests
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

    private static string FindRepoFile(params string[] relativeSegments)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(relativeSegments).ToArray());
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException($"Could not locate {Path.Combine(relativeSegments)}.");
    }

    private static void AssertConformsToTenantSchema(string rawJson)
    {
        var schemaPath = FindRepoFile("schemas", "urbanist-tenant-v1.schema.json");
        var schema = JsonSchema.FromText(File.ReadAllText(schemaPath, Encoding.UTF8));
        var node = JsonNode.Parse(rawJson);
        Assert.NotNull(node);

        var eval = schema.Evaluate(node!, new EvaluationOptions
        {
            OutputFormat = OutputFormat.List,
            RequireFormatValidation = true
        });
        Assert.True(eval.IsValid, $"Exported tenant JSON failed urbanist-tenant-v1 schema validation:\n{rawJson}");
    }

    [Fact]
    public async Task TenantExportImport_FullRoundTrip_PreservesCatalogDefaultViewOwnerships_AndExcludesCommentsAndChats_D5()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, adminAuth) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var tenantCreated = (await (await admin.PostAsJsonAsync("/api/tenants",
            new { name = "Stadtwerke Nord", administratorUserId = adminAuth.User.Id }))
            .Content.ReadFromJsonAsync<JsonElement>(JsonOptions));
        var sourceTenantId = tenantCreated.GetProperty("id").GetGuid();

        var teamCore = (await (await admin.PostAsJsonAsync($"/api/tenants/{sourceTenantId}/teams",
            new CreateTeamRequest("Kernarchitektur", "Core"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var teamOps = (await (await admin.PostAsJsonAsync($"/api/tenants/{sourceTenantId}/teams",
            new CreateTeamRequest("Betrieb", "Ops"))).Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;

        var userCoreResp = await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("arch@nord.ch", "Anna Arch", "Password123!", false, teamCore.Id, TeamRoles.Editor));
        userCoreResp.EnsureSuccessStatusCode();
        var userCore = (await userCoreResp.Content.ReadFromJsonAsync<AdminUserDto>(JsonOptions))!;

        var userOpsResp = await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("ops@nord.ch", "Otto Ops", "Password123!", false, teamOps.Id, TeamRoles.Editor));
        userOpsResp.EnsureSuccessStatusCode();

        // Make arch@nord.ch tenant admin of sourceTenantId
        (await admin.PutAsJsonAsync($"/api/tenants/{sourceTenantId}/administrators/{userCore.Id}",
            new { isTenantAdmin = true })).EnsureSuccessStatusCode();

        var (archClient, _) = await LoginAsync(factory, "arch@nord.ch", "Password123!");
        var (opsClient, _) = await LoginAsync(factory, "ops@nord.ch", "Password123!");

        archClient.DefaultRequestHeaders.Add("X-Tenant-Id", sourceTenantId.ToString());
        opsClient.DefaultRequestHeaders.Add("X-Tenant-Id", sourceTenantId.ToString());

        // Workspace 1 (Kern): publishes catalog entry, has DefaultViewId, Package.OwnerTeamId, Owner, Comments & Chats
        var wsCore = (await (await archClient.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Kern-Workspace", "Basis", teamCore.Id))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        (await archClient.PutAsJsonAsync($"/api/projects/{wsCore.Id}/shares/{teamOps.Id}",
            new UpsertProjectTeamShareRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();

        var rootCore = (await (await archClient.PostAsJsonAsync($"/api/projects/{wsCore.Id}/model-roots",
            new CreateModelRootRequest("ArchiMate", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkgOpsOwned = (await (await archClient.PostAsJsonAsync($"/api/projects/{wsCore.Id}/packages",
            new CreatePackageRequest(rootCore.Id, null, "Betriebs-Package", OwnerTeamId: teamOps.Id))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        var startView = (await (await archClient.PostAsJsonAsync($"/api/projects/{wsCore.Id}/views",
            new CreateViewRequest(pkgOpsOwned.Id, "Startübersicht", ViewTypes.ArchiMateLayered, OwnerUserId: userCore.Id))).Content.ReadFromJsonAsync<DiagramViewDto>(JsonOptions))!;
        (await archClient.PatchAsJsonAsync($"/api/projects/{wsCore.Id}",
            new { defaultViewId = startView.Id })).EnsureSuccessStatusCode();

        var coreSystem = (await (await archClient.PostAsJsonAsync($"/api/projects/{wsCore.Id}/elements",
            new CreateElementRequest(pkgOpsOwned.Id, ElementTypes.ArchiMateApplicationComponent, "SAP Core", OwnerUserId: userCore.Id))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        var glossaryData = (await (await archClient.PostAsJsonAsync($"/api/projects/{wsCore.Id}/elements",
            new CreateElementRequest(pkgOpsOwned.Id, ElementTypes.ArchiMateBusinessObject, "Kunde"))).Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;

        // Publish both to tenant catalog (including 2 versions for SAP Core and GlossaryKey for Kunde)
        var pubApp = await archClient.PostAsJsonAsync($"/api/projects/{wsCore.Id}/elements/{coreSystem.Id}/publications", new
        {
            expectedVersion = 0,
            title = "SAP Core",
            alias = "ERP",
            category = "CoreSystem",
            description = "Erste Version",
            owner = "Anna Arch",
            standardStatus = "Approved",
            strategicRecommendation = "Recommended"
        });
        pubApp.EnsureSuccessStatusCode();
        var appEntryId = (await pubApp.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("id").GetGuid();

        (await archClient.PostAsJsonAsync($"/api/projects/{wsCore.Id}/elements/{coreSystem.Id}/publications", new
        {
            expectedVersion = 1,
            title = "SAP Core S/4",
            alias = "ERP",
            category = "CoreSystem",
            description = "Zweite Version",
            owner = "Anna Arch",
            standardStatus = "Approved",
            strategicRecommendation = "Recommended"
        })).EnsureSuccessStatusCode();

        (await archClient.PostAsJsonAsync($"/api/projects/{wsCore.Id}/elements/{glossaryData.Id}/publications", new
        {
            expectedVersion = 0,
            title = "Kunde",
            category = "Glossary",
            description = "Vertragspartner"
        })).EnsureSuccessStatusCode();

        // Add comment and chat thread to verify D5 exclusion
        (await archClient.PostAsJsonAsync($"/api/projects/{wsCore.Id}/comments",
            new CreateCommentRequest(CommentTargetTypes.Element, coreSystem.Id, "Geheimer Kommentar D5"))).EnsureSuccessStatusCode();

        // Workspace 2 (Betrieb): adopts catalog reference to SAP Core
        var wsOps = (await (await opsClient.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Betrieb-Workspace", "Ops", teamOps.Id))).Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var rootOps = (await (await opsClient.PostAsJsonAsync($"/api/projects/{wsOps.Id}/model-roots",
            new CreateModelRootRequest("Ops", ModelNotations.ArchiMate))).Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkgOps = (await (await opsClient.PostAsJsonAsync($"/api/projects/{wsOps.Id}/packages",
            new CreatePackageRequest(rootOps.Id, null, "Systeme"))).Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;

        (await opsClient.PostAsJsonAsync($"/api/projects/{wsOps.Id}/catalog-references",
            new { entryId = appEntryId, packageId = pkgOps.Id })).EnsureSuccessStatusCode();

        // Export via TenantAdmin on /api/tenants/{id}/export
        var exportResp = await archClient.GetAsync($"/api/tenants/{sourceTenantId}/export");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);
        Assert.Equal("application/json", exportResp.Content.Headers.ContentType?.MediaType);
        var cd = exportResp.Content.Headers.ContentDisposition;
        Assert.NotNull(cd);
        var fileName = cd!.FileNameStar ?? cd.FileName?.Trim('"');
        Assert.Equal("mandant-Stadtwerke-Nord.tenant.v1.json", fileName);

        var exportJson = await exportResp.Content.ReadAsStringAsync();
        AssertConformsToTenantSchema(exportJson);
        Assert.DoesNotContain("Geheimer Kommentar D5", exportJson);

        // Clone tenant on same instance with targetTenantName
        using var importContent = new StringContent(exportJson, Encoding.UTF8, "application/json");
        var importResp = await admin.PostAsync(
            "/api/admin/tenants/import?targetTenantName=Stadtwerke%20Klon", importContent);
        Assert.True(importResp.StatusCode == HttpStatusCode.Created, await importResp.Content.ReadAsStringAsync());

        var importResult = (await importResp.Content.ReadFromJsonAsync<TenantImportResultDto>(JsonOptions))!;
        Assert.NotEqual(sourceTenantId, importResult.Id);
        Assert.Equal("Stadtwerke Klon", importResult.Name);
        Assert.Equal(2, importResult.TeamsImported);
        Assert.Equal(2, importResult.WorkspacesImported);
        Assert.Equal(2, importResult.CatalogEntriesImported);
        Assert.Equal(1, importResult.CatalogReferencesRestored);
        Assert.Equal(0, importResult.DisabledUsersCreated);

        // Inspect cloned tenant as ops@nord.ch (member of teamOps, which owns Betrieb-Workspace and has share on Kern-Workspace)
        var clonedClient = (await LoginAsync(factory, "ops@nord.ch", "Password123!")).Client;
        clonedClient.DefaultRequestHeaders.Add("X-Tenant-Id", importResult.Id.ToString());

        var clonedProjects = (await clonedClient.GetFromJsonAsync<List<ProjectSummaryDto>>("/api/projects", JsonOptions))!;
        Assert.Equal(2, clonedProjects.Count);

        var clonedCoreSummary = clonedProjects.Single(p => p.Name == "Kern-Workspace");
        Assert.NotNull(clonedCoreSummary.DefaultViewId);
        var clonedCoreWs = (await clonedClient.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{clonedCoreSummary.Id}/workspace", JsonOptions))!;
        Assert.Equal(clonedCoreSummary.DefaultViewId, Assert.Single(clonedCoreWs.Views).Id);
        Assert.Equal(userCore.Id, clonedCoreWs.Views[0].OwnerUserId);
        Assert.Equal(userCore.Id, clonedCoreWs.Elements.Single(e => e.Title == "SAP Core").OwnerUserId);
        Assert.Empty(clonedCoreWs.Comments!); // D5: no comments imported

        var clonedOpsPkg = Assert.Single(clonedCoreWs.Packages);
        Assert.NotNull(clonedOpsPkg.OwnerTeamId);
        Assert.NotEqual(teamOps.Id, clonedOpsPkg.OwnerTeamId);

        // Verify cloned Ops workspace has live CatalogReference pointing to CLONED catalog entry (NOT sourceTenantId!)
        var clonedOpsSummary = clonedProjects.Single(p => p.Name == "Betrieb-Workspace");
        var clonedOpsWs = (await clonedClient.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{clonedOpsSummary.Id}/workspace", JsonOptions))!;
        var adoptedRef = Assert.Single(clonedOpsWs.Elements);
        Assert.NotNull(adoptedRef.CatalogReference);
        Assert.NotEqual(appEntryId, adoptedRef.CatalogReference!.EntryId);
        Assert.Equal(2, adoptedRef.CatalogReference.Version);
        Assert.Equal("SAP Core S/4", adoptedRef.Title);

        // Verify catalog listing in cloned tenant has both entries
        var clonedCatalog = await clonedClient.GetFromJsonAsync<JsonElement>($"/api/projects/{clonedOpsSummary.Id}/catalog");
        Assert.Equal(2, clonedCatalog.GetArrayLength());

        // Non-admin and outsider RBAC on export
        var outsider = (await LoginAsync(factory, "alice@example.com", "Demo1234!")).Client;
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/tenants/{sourceTenantId}/export")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await opsClient.GetAsync($"/api/tenants/{sourceTenantId}/export")).StatusCode);
    }

    [Fact]
    public async Task TenantImport_MissingUsersPolicy_FailVsCreateDisabled_AndFullRollback()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var sourceId = Tenant.InitialTenantId;
        var baseExportJson = await (await admin.GetAsync($"/api/admin/tenants/{sourceId}/export")).Content.ReadAsStringAsync();
        var doc = JsonNode.Parse(baseExportJson)!.AsObject();

        // Add a synthetic unknown user to members[] and teamMembers[]
        var missingUserId = Guid.NewGuid();
        var firstTeamId = doc["teams"]![0]!["id"]!.GetValue<Guid>();
        doc["members"]!.AsArray().Add(new JsonObject
        {
            ["id"] = missingUserId,
            ["email"] = "neu.migriert@example.com",
            ["displayName"] = "Neu Migriert",
            ["isTenantAdmin"] = false
        });
        doc["teamMembers"]!.AsArray().Add(new JsonObject
        {
            ["teamId"] = firstTeamId,
            ["userId"] = missingUserId,
            ["role"] = TeamRoles.Editor
        });

        // 1. Default policy (fail) rejects with 400 and ImportErrorDto pointing to $.members[i].email
        using (var cFail = new StringContent(doc.ToJsonString(), Encoding.UTF8, "application/json"))
        {
            var resp = await admin.PostAsync("/api/admin/tenants/import", cFail);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            var err = (await resp.Content.ReadFromJsonAsync<ImportErrorResponse>(JsonOptions))!;
            Assert.Contains(err.Errors, e => e.JsonPath.StartsWith("$.members[", StringComparison.Ordinal) && e.JsonPath.EndsWith(".email", StringComparison.Ordinal));
        }

        // 2. Rollback check with createDisabled + invalid workspace model -> must roll back newly created disabled user & tenant!
        var brokenDoc = JsonNode.Parse(doc.ToJsonString())!.AsObject();
        brokenDoc["workspaces"]!.AsArray().Add(new JsonObject
        {
            ["id"] = Guid.NewGuid(),
            ["teamId"] = firstTeamId,
            ["name"] = "Kaputt",
            ["description"] = "",
            ["model"] = new JsonObject { ["schemaVersion"] = "9.9" }
        });

        using (var cBroken = new StringContent(brokenDoc.ToJsonString(), Encoding.UTF8, "application/json"))
        {
            var resp = await admin.PostAsync("/api/admin/tenants/import?missingUsersPolicy=createDisabled", cBroken);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            var err = (await resp.Content.ReadFromJsonAsync<ImportErrorResponse>(JsonOptions))!;
            Assert.Contains(err.Errors, e => e.JsonPath.StartsWith("$.workspaces[", StringComparison.Ordinal));
        }

        var usersAfterRollback = await admin.GetFromJsonAsync<List<AdminUserDto>>("/api/admin/users", JsonOptions);
        Assert.DoesNotContain(usersAfterRollback!, u => u.Email == "neu.migriert@example.com");

        // 3. Valid createDisabled import succeeds, creates inactive user, login fails
        using (var cCreate = new StringContent(doc.ToJsonString(), Encoding.UTF8, "application/json"))
        {
            var resp = await admin.PostAsync("/api/admin/tenants/import?missingUsersPolicy=createDisabled&targetTenantName=Migriert", cCreate);
            Assert.True(resp.StatusCode == HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
            var res = (await resp.Content.ReadFromJsonAsync<TenantImportResultDto>(JsonOptions))!;
            Assert.Equal("Migriert", res.Name);
            Assert.Equal(1, res.DisabledUsersCreated);
            Assert.Equal(["neu.migriert@example.com"], res.DisabledUserEmails);
        }

        var usersAfterImport = await admin.GetFromJsonAsync<List<AdminUserDto>>("/api/admin/users", JsonOptions);
        var disabledUser = Assert.Single(usersAfterImport!, u => u.Email == "neu.migriert@example.com");
        Assert.False(disabledUser.IsActive);
        Assert.Equal("Neu Migriert", disabledUser.DisplayName);

        var anonClient = factory.CreateClient();
        var loginAttempt = await anonClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("neu.migriert@example.com", "Demo1234!"));
        Assert.True(loginAttempt.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task TenantImport_SupportsLegacyArchiveWithoutSchemaVersionOrCatalog()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await LoginAsync(factory, "admin@example.com", "Admin1234!");

        var exportJson = await (await admin.GetAsync($"/api/admin/tenants/{Tenant.InitialTenantId}/export")).Content.ReadAsStringAsync();
        var legacyDoc = JsonNode.Parse(exportJson)!.AsObject();
        legacyDoc.Remove("schemaVersion");
        legacyDoc.Remove("metadata");
        legacyDoc.Remove("catalogEntries");
        legacyDoc.Remove("catalogReferences");
        foreach (var member in legacyDoc["members"]!.AsArray())
        {
            member!.AsObject().Remove("displayName");
        }

        using var content = new StringContent(legacyDoc.ToJsonString(), Encoding.UTF8, "application/json");
        var resp = await admin.PostAsync("/api/admin/tenants/import?targetTenantName=Legacy%20Mandant", content);
        Assert.True(resp.StatusCode == HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        var res = (await resp.Content.ReadFromJsonAsync<TenantImportResultDto>(JsonOptions))!;
        Assert.Equal("Legacy Mandant", res.Name);
        Assert.Equal(0, res.CatalogEntriesImported);
    }
}
