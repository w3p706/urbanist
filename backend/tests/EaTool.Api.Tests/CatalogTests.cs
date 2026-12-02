using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class CatalogTests
{
    private static async Task<(HttpClient Client, UserDto User)> Login(TestWebApplicationFactory factory, string email, string password)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return (client, auth.User);
    }

    private static async Task<JsonElement> Post(HttpClient client, string url, object data)
    {
        var response = await client.PostAsJsonAsync(url, data);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<(string Path, Guid Package)> CreateWorkspace(HttpClient admin, HttpClient client, UserDto user, string name)
    {
        var team = (await Post(admin, "/api/admin/teams", new { name })).GetProperty("id").GetGuid();
        (await admin.PutAsJsonAsync($"/api/admin/teams/{team}/members/{user.Id}", new { role = "Editor" })).EnsureSuccessStatusCode();
        var project = await Post(client, "/api/projects", new { name, teamId = team });
        var path = $"/api/projects/{project.GetProperty("id").GetGuid()}";
        var root = await Post(client, path + "/model-roots", new { name, notation = "ArchiMate" });
        var package = await Post(client, path + "/packages", new { name, modelRootId = root.GetProperty("id").GetGuid() });
        return (path, package.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task GlossaryNamesAreUniqueAndViewerCannotPublishOrAdopt()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await Login(factory, "admin@example.com", "Admin1234!");
        var (editor, alice) = await Login(factory, "alice@example.com", "Demo1234!");
        var (reader, bob) = await Login(factory, "bob@example.com", "Demo1234!");
        var shared = await CreateWorkspace(admin, editor, alice, "Shared Core");
        var payload = new { packageId = shared.Package, title = "Kunde", elementType = ElementTypes.ArchiMateBusinessObject };
        var first = await Post(editor, shared.Path + "/elements", payload);
        var second = await Post(editor, shared.Path + "/elements", payload);
        var firstPath = $"{shared.Path}/elements/{first.GetProperty("id").GetGuid()}/publications";
        var secondPath = $"{shared.Path}/elements/{second.GetProperty("id").GetGuid()}/publications";
        var entry = await Post(editor, firstPath, new { expectedVersion = 0, title = "Kunde", category = "Glossary", description = "Vertragspartner" });
        Assert.Equal(HttpStatusCode.Conflict, (await editor.PostAsJsonAsync(secondPath,
            new { expectedVersion = 0, title = "KUNDE", category = "Glossary", description = "Zweite Definition" })).StatusCode);
        var teamId = bob.Memberships.Single().TeamId;
        (await editor.PutAsJsonAsync($"{shared.Path}/shares/{teamId}", new { role = "Viewer" })).EnsureSuccessStatusCode();
        Assert.Contains("Vertragspartner", await reader.GetStringAsync(shared.Path + "/catalog"));
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync(firstPath, new {
            expectedVersion = 1, title = "Kunde", category = "Glossary", description = "Änderung" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync(shared.Path + "/catalog-references", new {
            entryId = entry.GetProperty("id"), packageId = shared.Package })).StatusCode);
    }

    [Fact]
    public async Task ReferenceUsageListsOnlyReadableDiagramsWithMatchingNodes()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await Login(factory, "admin@example.com", "Admin1234!");
        var (producer, alice) = await Login(factory, "alice@example.com", "Demo1234!");
        var (reader, bob) = await Login(factory, "bob@example.com", "Demo1234!");
        var core = await CreateWorkspace(admin, producer, alice, "Kernprojekt");
        var department = await CreateWorkspace(admin, producer, alice, "Abteilung");
        var other = await CreateWorkspace(admin, reader, bob, "Weiterer Workspace");
        var viewerTeam = bob.Memberships.Single().TeamId;
        (await producer.PutAsJsonAsync($"{department.Path}/shares/{viewerTeam}", new { role = "Viewer" })).EnsureSuccessStatusCode();
        var source = await Post(producer, core.Path + "/elements", new { packageId = core.Package,
            title = "APP-07", elementType = ElementTypes.ArchiMateApplicationComponent });
        var sourceId = source.GetProperty("id").GetGuid();
        var entry = await Post(producer, $"{core.Path}/elements/{sourceId}/publications",
            new { title = "APP-07", category = "CoreSystem", description = "", expectedVersion = 0 });
        var entryId = entry.GetProperty("id").GetGuid();
        var copy = await Post(producer, department.Path + "/catalog-references", new { entryId, packageId = department.Package });
        var otherCopy = await Post(reader, other.Path + "/catalog-references", new { entryId, packageId = other.Package });
        var usage = $"{department.Path}/catalog-references/{copy.GetProperty("id").GetGuid()}/usage";
        async Task<JsonElement> View(HttpClient client, (string Path, Guid Package) workspace, string name, Guid? id)
        {
            var view = await Post(client, workspace.Path + "/views", new { packageId = workspace.Package, name, viewType = "ArchiMateLayered" });
            if (id.HasValue) await Post(client, $"{workspace.Path}/views/{view.GetProperty("id").GetGuid()}/nodes", new { elementId = id.Value, x = 0, y = 0 });
            return view;
        }
        var originalView = await View(producer, core, "Realisierung APP-07", sourceId);
        await View(producer, department, "Leeres Diagramm", null);
        Assert.Empty((await reader.GetFromJsonAsync<JsonElement>(usage)).EnumerateArray());
        await View(producer, department, "Lokale Nutzung", copy.GetProperty("id").GetGuid());
        await View(reader, other, "Weitere Nutzung", otherCopy.GetProperty("id").GetGuid());
        var groups = await reader.GetFromJsonAsync<JsonElement>(usage);
        Assert.Equal(new[] { "Abteilung", "Weiterer Workspace" }, groups.EnumerateArray().Select(g => g.GetProperty("name").GetString()));
        Assert.All(groups.EnumerateArray(), g => Assert.Single(g.GetProperty("views").EnumerateArray()));
        (await producer.PutAsJsonAsync($"{core.Path}/shares/{viewerTeam}", new { role = "Viewer" })).EnsureSuccessStatusCode();
        groups = await reader.GetFromJsonAsync<JsonElement>(usage);
        var diagrams = groups.EnumerateArray().Single(g => g.GetProperty("name").GetString() == "Kernprojekt").GetProperty("views");
        var code = Assert.Single(diagrams.EnumerateArray()).GetProperty("shortCode").GetString();
        Assert.Equal(originalView.GetProperty("shortCode").GetString(), code);
        (await reader.GetAsync("/api/views/by-code/" + code)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{department.Path}/catalog-references/{sourceId}/usage")).StatusCode);
    }

    [Fact]
    public async Task ApplicationProfileChangesOnlyOnPublicationAndCanBeCleared()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, _) = await Login(factory, "admin@example.com", "Admin1234!");
        var (producer, alice) = await Login(factory, "alice@example.com", "Demo1234!");
        var (consumer, bob) = await Login(factory, "bob@example.com", "Demo1234!");
        var source = await CreateWorkspace(admin, producer, alice, "Kernprojekt");
        var target = await CreateWorkspace(admin, consumer, bob, "Abteilung");
        var element = await Post(producer, source.Path + "/elements", new { packageId = source.Package,
            elementType = ElementTypes.ArchiMateApplicationComponent, title = "Fakturierung" });
        var path = $"{source.Path}/elements/{element.GetProperty("id").GetGuid()}/publications";
        var portfolio = $"{source.Path}/portfolio/elements/{element.GetProperty("id").GetGuid()}";
        (await producer.PutAsJsonAsync(portfolio + "/recommendation",
            new UpdateManualRecommendationRequest(PortfolioRecommendations.Invest, "Interne Migrationsplanung"))).EnsureSuccessStatusCode();
        (await producer.PatchAsJsonAsync(portfolio + "/metadata", new { annualOperatingCost = 948721 })).EnsureSuccessStatusCode();
        object Publication(int version, string? strategy) => new { expectedVersion = version, title = "Fakturierung",
            category = "CoreSystem", description = "Rechnungen erstellen", owner = "Finanzdienste",
            standardStatus = "Approved", strategicRecommendation = strategy };
        var entry = await Post(producer, path, Publication(0, null));
        var adopted = await Post(consumer, target.Path + "/catalog-references", new {
            entryId = entry.GetProperty("id"), packageId = target.Package });
        Assert.Null(adopted.GetProperty("catalogReference").GetProperty("strategicRecommendation").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await producer.PostAsJsonAsync(path, Publication(1, "Retire"))).StatusCode);
        foreach (var (version, strategy) in new[] { (1, (string?)"ReplacementPlanned"), (2, (string?)null) })
        {
            Assert.Equal(version + 1, (await Post(producer, path, Publication(version, strategy))).GetProperty("version").GetInt32());
            var items = await consumer.GetFromJsonAsync<JsonElement>(target.Path + "/catalog");
            var published = items.EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == entry.GetProperty("id").GetGuid());
            var workspace = await consumer.GetFromJsonAsync<ProjectWorkspaceDto>(target.Path + "/workspace");
            var copy = workspace!.Elements.Single(e => e.Id == adopted.GetProperty("id").GetGuid());
            var export = await consumer.GetStringAsync(target.Path + "/export");
            foreach (var response in new[] { published.GetRawText(), adopted.GetRawText(), export })
            {
                Assert.DoesNotContain("Interne Migrationsplanung", response);
                Assert.DoesNotContain("948721", response);
            }
            Assert.Equal("Finanzdienste", published.GetProperty("owner").GetString());
            Assert.Equal("Approved", published.GetProperty("standardStatus").GetString());
            Assert.Equal(strategy, published.GetProperty("strategicRecommendation").GetString());
            Assert.Equal("Finanzdienste", copy.CatalogReference!.Owner);
            Assert.Equal("Approved", copy.CatalogReference.StandardStatus);
            Assert.Equal(strategy, copy.CatalogReference.StrategicRecommendation);
        }
    }

    [Fact]
    public async Task PublishedReferencePreservesPrivacyIdentityAndPortableExport()
    {
        using var factory = new TestWebApplicationFactory();
        var (admin, adminUser) = await Login(factory, "admin@example.com", "Admin1234!");
        var (producer, alice) = await Login(factory, "alice@example.com", "Demo1234!");
        var (consumer, bob) = await Login(factory, "bob@example.com", "Demo1234!");
        var source = await CreateWorkspace(admin, producer, alice, "Produktion");
        var target = await CreateWorkspace(admin, consumer, bob, "Vertrieb");
        var element = await Post(producer, source.Path + "/elements", new { packageId = source.Package,
            elementType = ElementTypes.ArchiMateApplicationService, title = "Interner Dienst", notes = "Private Betriebsnotiz" });
        var sourceId = element.GetProperty("id").GetGuid();
        var path = $"{source.Path}/elements/{sourceId}";
        object Publication(int version, string description) => new { title = "Bestandsauskunft", alias = "Bestand", category = "Service",
            expectedVersion = version, description };
        var entry = await Post(producer, path + "/publications", Publication(0, "Stand eins"));
        var entryId = entry.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await consumer.GetAsync(source.Path + "/workspace")).StatusCode);
        var catalog = await consumer.GetStringAsync(target.Path + "/catalog");
        Assert.Contains("Bestandsauskunft", catalog);
        Assert.DoesNotContain("Private Betriebsnotiz", catalog);
        Assert.DoesNotContain(sourceId.ToString(), catalog);
        var foreign = (await Post(admin, "/api/tenants", new { name = "Anderer Kunde", administratorUserId = adminUser.Id })).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/tenants/{foreign}/catalog/{entryId}")).StatusCode);
        var adoption = new { entryId, packageId = target.Package };
        var copy = await Post(consumer, target.Path + "/catalog-references", adoption);
        var id = copy.GetProperty("id").GetGuid();
        Assert.Equal(id, (await Post(consumer, target.Path + "/catalog-references", adoption)).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await consumer.PatchAsJsonAsync($"{target.Path}/elements/{id}", new { title = "Fremdänderung" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await producer.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await producer.DeleteAsync(source.Path + "/packages/" + source.Package)).StatusCode);
        (await producer.PatchAsJsonAsync(path, new { description = "Privater Entwurf" })).EnsureSuccessStatusCode();
        Assert.DoesNotContain("Privater Entwurf", await consumer.GetStringAsync(target.Path + "/catalog"));

        var local = await Post(consumer, target.Path + "/elements", new { packageId = target.Package, title = "Auftrag prüfen", elementType = ElementTypes.ArchiMateBusinessProcess });
        var rel = await Post(consumer, target.Path + "/relationships", new { sourceElementId = id,
            targetElementId = local.GetProperty("id"), relationshipType = "Serving" });
        var view = await Post(consumer, target.Path + "/views", new { packageId = target.Package, name = "Auftrag", viewType = "ArchiMateLayered" });
        var viewPath = $"{target.Path}/views/{view.GetProperty("id").GetGuid()}";
        var node = await Post(consumer, viewPath + "/nodes", new { elementId = id, x = 45, y = 80 });
        Assert.Equal(HttpStatusCode.Conflict, (await consumer.DeleteAsync(target.Path + "/catalog-references/" + id)).StatusCode);
        var uses = await producer.GetFromJsonAsync<JsonElement>(path + "/publication");
        Assert.Equal(1, uses.GetProperty("workspaceCount").GetInt32());
        Assert.Empty(uses.GetProperty("visibleWorkspaces").EnumerateArray());
        var impactUrl = $"{source.Path}/analysis/impact?elementId={sourceId}";
        var linkedUrl = impactUrl + "&includeLinkedWorkspaces=true";
        var restricted = await producer.GetFromJsonAsync<ImpactAnalysisResponseDto>(linkedUrl);
        Assert.Empty(restricted!.LinkedWorkspacePaths!);
        (await consumer.PutAsJsonAsync($"{target.Path}/shares/{alice.Memberships.First().TeamId}",
            new { role = "Viewer" })).EnsureSuccessStatusCode();
        var localOnly = await producer.GetFromJsonAsync<ImpactAnalysisResponseDto>(impactUrl);
        Assert.Null(localOnly!.LinkedWorkspacePaths);
        var linked = await producer.GetFromJsonAsync<ImpactAnalysisResponseDto>(linkedUrl);
        var processPath = Assert.Single(linked!.LinkedWorkspacePaths!, p => p.Steps.Last().ElementId == local.GetProperty("id").GetGuid());
        Assert.Equal(new string?[] { null, "CatalogReference", "Serving" }, processPath.Steps.Select(s => s.Via));
        Assert.Equal("Vertrieb", processPath.Steps.Last().Workspace);

        Assert.Equal(2, (await Post(producer, path + "/publications", Publication(1, "Stand zwei"))).GetProperty("version").GetInt32());
        Assert.Equal(2, (await Post(producer, path + "/publications", Publication(2, "Stand zwei"))).GetProperty("version").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await producer.PostAsJsonAsync(path + "/publications", Publication(1, "Veraltet"))).StatusCode);

        var graph = await consumer.GetFromJsonAsync<ProjectWorkspaceDto>(target.Path + "/workspace");
        var updated = graph!.Elements.Single(e => e.Id == id);
        Assert.Equal(2, updated.CatalogReference!.Version);
        Assert.Equal("Stand zwei", updated.Description);
        Assert.Equal(45, graph.Views.Single().Nodes.Single().X);
        var portable = await consumer.GetStringAsync(target.Path + "/export");
        Assert.DoesNotContain(entryId.ToString(), portable);
        Assert.DoesNotContain("Private Betriebsnotiz", portable);
        admin.DefaultRequestHeaders.Add("X-Tenant-Id", foreign.ToString());
        var foreignTeam = (await Post(admin, $"/api/tenants/{foreign}/teams", new { name = "Kunde" })).GetProperty("id").GetGuid();
        (await admin.PutAsJsonAsync($"/api/tenants/{foreign}/teams/{foreignTeam}/members/{adminUser.Id}", new { role = "Editor" })).EnsureSuccessStatusCode();
        var destination = await Post(admin, "/api/projects", new { name = "Import", teamId = foreignTeam });
        var destPath = "/api/projects/" + destination.GetProperty("id").GetGuid();
        (await admin.PostAsync(destPath + "/import", new StringContent(portable, Encoding.UTF8, "application/json"))).EnsureSuccessStatusCode();
        var imported = await admin.GetFromJsonAsync<ProjectWorkspaceDto>(destPath + "/workspace");
        Assert.Null(imported!.Elements.Single(e => e.Title == "Bestandsauskunft").CatalogReference);
        Assert.Single(imported.Relationships);
        Assert.Single(imported.Views.Single().Nodes);

        (await producer.PostAsync(path + "/publication/deprecate", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await producer.DeleteAsync(path + "/publication")).StatusCode);
        (await consumer.DeleteAsync(viewPath + "/nodes/" + node.GetProperty("node").GetProperty("id").GetGuid())).EnsureSuccessStatusCode();
        (await consumer.DeleteAsync(target.Path + "/relationships/" + rel.GetProperty("relationship").GetProperty("id").GetGuid())).EnsureSuccessStatusCode();
        (await consumer.DeleteAsync(target.Path + "/catalog-references/" + id)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await consumer.PostAsJsonAsync(target.Path + "/catalog-references", adoption)).StatusCode);
        (await producer.DeleteAsync(path + "/publication")).EnsureSuccessStatusCode();
        (await producer.DeleteAsync(path)).EnsureSuccessStatusCode();
    }
}
