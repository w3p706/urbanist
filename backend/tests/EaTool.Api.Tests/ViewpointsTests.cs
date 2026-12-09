using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Xunit;

namespace EaTool.Api.Tests;

public sealed class ViewpointsTests
{
    [Fact]
    public void AppendixCExamplesHaveStableIdsAndValidTypes()
    {
        var examples = ArchiMateExampleViewpoints.All;
        Assert.Equal(25, examples.Count);
        Assert.Equal(25, examples.Select(v => v.Id).Distinct().Count());
        Assert.Equal(new[] { 13, 4, 5, 3 }, examples.GroupBy(v => v.Category).Select(g => g.Count()));
        Assert.All(examples, v =>
        {
            Assert.True(ViewTypes.IsArchiMate(v.SuggestedViewType));
            Assert.False(string.IsNullOrWhiteSpace(v.Stakeholders));
            Assert.False(string.IsNullOrWhiteSpace(v.Concerns));
            Assert.All(v.ElementTypes, t => Assert.True(ElementTypes.IsValid(t)));
            Assert.All(ArchiMateExampleViewpoints.CommonElementTypes, t => Assert.Contains(t, v.ElementTypes));
            Assert.Equal(11, v.RelationshipTypes.Distinct().Count());
        });
        var migration = ArchiMateExampleViewpoints.FindByName("migration")!;
        Assert.Equal(Guid.Parse("7f3a0c00-0000-4000-8000-000000000402"), migration.Id);
        Assert.Equal(new[]
        {
            ElementTypes.ArchiMatePlateau, ElementTypes.ArchiMateGap, ElementTypes.ArchiMateGrouping,
            ElementTypes.ArchiMateAndJunction, ElementTypes.ArchiMateOrJunction,
        }, migration.ElementTypes);
    }

    [Fact]
    public async Task CustomViewpointIsSharedWithinTenantAndDeletionPreservesLayout()
    {
        using var factory = new TestWebApplicationFactory();
        using var admin = factory.CreateClient();
        var login = await Post<AuthResponse>(admin, "/api/auth/login", new LoginRequest("admin@example.com", "Admin1234!"));
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);
        var tenant = await Post<JsonElement>(admin, "/api/tenants",
            new { name = "Viewpoint Test", administratorUserId = login.User.Id });
        var tenantId = tenant.GetProperty("id").GetGuid();
        var route = $"/api/tenants/{tenantId}/viewpoints";
        var team = await Post<AdminTeamDto>(admin, $"/api/tenants/{tenantId}/teams", new { name = "Architecture" });

        (await admin.PutAsJsonAsync($"/api/tenants/{tenantId}/teams/{team.Id}/members/{login.User.Id}",
            new UpsertTeamMemberRequest(TeamRoles.Editor))).EnsureSuccessStatusCode();
        admin.DefaultRequestHeaders.Add("X-Tenant-Id", tenantId.ToString());

        async Task<(string Path, Guid PackageId)> Workspace(string name)
        {
            var project = await Post<ProjectSummaryDto>(admin, "/api/projects", new CreateProjectRequest(name, "", team.Id));
            var path = $"/api/projects/{project.Id}";
            var root = await Post<ModelRootDto>(admin, path + "/model-roots", new { name, notation = "ArchiMate" });
            var package = await Post<PackageDto>(admin, path + "/packages", new { name, modelRootId = root.Id });
            return (path, package.Id);
        }

        var crm = await Workspace("CRM");
        var erp = await Workspace("ERP");
        var definition = await Post<ViewpointDto>(admin, route, new SaveViewpointRequest(
            Name: "Applikationsausfall", Stakeholders: "Betrieb", Concerns: "Abhängigkeiten",
            ElementTypes: [ElementTypes.ArchiMateApplicationComponent], RelationshipTypes: [RelationshipTypes.Flow]));

        var crmView = await Post<DiagramViewDto>(admin, crm.Path + "/views",
            new CreateViewRequest(crm.PackageId, "CRM-Ausfall", ViewTypes.ArchiMateApplication, ViewpointId: definition.Id));
        var erpView = await Post<DiagramViewDto>(admin, erp.Path + "/views",
            new CreateViewRequest(erp.PackageId, "ERP-Ausfall", ViewTypes.ArchiMateApplication));
        var erpViewPath = $"{erp.Path}/views/{erpView.Id}";
        (await admin.PatchAsJsonAsync(erpViewPath, new { viewpointId = definition.Id })).EnsureSuccessStatusCode();
        (await admin.PatchAsJsonAsync(erpViewPath, new { name = "ERP" })).EnsureSuccessStatusCode();

        var element = await Post<ModelElementDto>(admin, crm.Path + "/elements",
            new { packageId = crm.PackageId, title = "Geschäftsobjekt", elementType = ElementTypes.ArchiMateBusinessObject });
        await Post<ViewNodeDto>(admin, $"{crm.Path}/views/{crmView.Id}/nodes", new { elementId = element.Id, x = 130, y = 220 });

        var usage = (await admin.GetFromJsonAsync<ViewpointDto[]>(route))!.Single(v => v.Id == definition.Id);
        Assert.Equal(2, usage.ViewCount);
        Assert.Equal(2, usage.WorkspaceCount);
        (await admin.PatchAsJsonAsync($"{route}/{definition.Id}",
            new { elementTypes = new[] { ElementTypes.ArchiMateDataObject } })).EnsureSuccessStatusCode();

        foreach (var path in new[] { crm.Path, erp.Path })
        {
            var shared = (await admin.GetFromJsonAsync<ProjectWorkspaceDto>(path + "/workspace"))!;
            Assert.Equal(definition.Id, Assert.Single(shared.Views).ViewpointId);
            Assert.Equal(new[] { ElementTypes.ArchiMateDataObject },
                shared.Viewpoints!.Single(v => v.Id == definition.Id).ElementTypes);
        }

        var modelJson = await admin.GetFromJsonAsync<JsonElement>(crm.Path + "/export");
        var model = modelJson.Deserialize<ImportPayload>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(definition.Id, Assert.Single(model.Viewpoints!).Id);
        Assert.Equal(definition.Id, Assert.Single(model.Views).ViewpointId);

        var viewJson = (await admin.GetFromJsonAsync<ViewImportPayload>($"{crm.Path}/views/{crmView.Id}/export"))!;
        Assert.Equal(definition.Id, viewJson.View.ViewpointId);
        Assert.Equal(definition.Id, viewJson.View.Viewpoint!.Id);

        var xml = await admin.GetStringAsync($"{crm.Path}/views/{crmView.Id}/export/archimate");
        Assert.Contains("urbanist:viewpointId", xml);
        Assert.Contains(definition.Id.ToString("D"), xml);

        var imported = await Post<CreateProjectFromImportResultDto>(admin, "/api/projects/import", new
        {
            name = "CRM-Import", teamId = team.Id, model = modelJson,
        });
        var importedWorkspace = (await admin.GetFromJsonAsync<ProjectWorkspaceDto>(
            $"/api/projects/{imported.Project.Id}/workspace"))!;
        Assert.Equal(definition.Id, Assert.Single(importedWorkspace.Views).ViewpointId);

        var erpChanged = (await admin.PatchAsJsonAsync(erpViewPath, new
        {
            viewpointId = ArchiMateExampleViewpoints.FindByName("Organization")!.Id,
        }));
        erpChanged.EnsureSuccessStatusCode();
        Assert.Equal(ArchiMateExampleViewpoints.FindByName("Organization")!.Id,
            (await erpChanged.Content.ReadFromJsonAsync<DiagramViewDto>())!.ViewpointId);
        var cleared = await admin.PatchAsJsonAsync(erpViewPath, new { viewpointId = (Guid?)null });
        cleared.EnsureSuccessStatusCode();
        Assert.Null((await cleared.Content.ReadFromJsonAsync<DiagramViewDto>())!.ViewpointId);
        (await admin.PatchAsJsonAsync(erpViewPath, new { viewpointId = definition.Id })).EnsureSuccessStatusCode();

        using var outsider = factory.CreateClient();
        var outsiderLogin = await Post<AuthResponse>(outsider, "/api/auth/login", new LoginRequest("alice@example.com", "Demo1234!"));
        outsider.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", outsiderLogin.Token);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsJsonAsync(route, new { name = "Fremd" })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{route}/{definition.Id}")).StatusCode);
        var crmAfter = (await admin.GetFromJsonAsync<ProjectWorkspaceDto>(crm.Path + "/workspace"))!;
        Assert.Equal(element.Id, Assert.Single(crmAfter.Elements).Id);
        var crmViewAfter = Assert.Single(crmAfter.Views);
        Assert.Null(crmViewAfter.ViewpointId);
        var node = Assert.Single(crmViewAfter.Nodes);
        Assert.Equal(130, node.X);
        Assert.Equal(220, node.Y);
        var erpAfter = (await admin.GetFromJsonAsync<ProjectWorkspaceDto>(erp.Path + "/workspace"))!;
        Assert.Null(Assert.Single(erpAfter.Views).ViewpointId);
    }

    private static async Task<T> Post<T>(HttpClient client, string url, object payload)
    {
        using var response = await client.PostAsJsonAsync(url, payload);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
