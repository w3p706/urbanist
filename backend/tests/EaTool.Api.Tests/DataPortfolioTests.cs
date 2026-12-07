using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Xunit;

namespace EaTool.Api.Tests;

/// <summary>Data architecture (Portfolio › Daten): governance fields, CRUD matrix, conflicts, RBAC, import/export, MCP.</summary>
public sealed class DataPortfolioTests : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly TestWebApplicationFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private async Task<HttpClient> LoginAsync(string email, string password)
    {
        var client = _factory.CreateClient();
        var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);
        return client;
    }

    private static async Task<(Guid ProjectId, Guid PackageId)> CreateProjectAsync(HttpClient client, Guid? teamId = null)
    {
        var project = (await (await client.PostAsJsonAsync(
            "/api/projects", new CreateProjectRequest($"Data-{Guid.NewGuid():N}", "Datenportfolio", teamId)))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        var root = (await (await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/model-roots", new CreateModelRootRequest("EA", ModelNotations.ArchiMate)))
            .Content.ReadFromJsonAsync<ModelRootDto>(JsonOptions))!;
        var pkg = (await (await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/packages", new CreatePackageRequest(root.Id, null, "Daten")))
            .Content.ReadFromJsonAsync<PackageDto>(JsonOptions))!;
        return (project.Id, pkg.Id);
    }

    private static async Task<ModelElementDto> CreateElementAsync(
        HttpClient client, Guid projectId, Guid packageId, string type, string title)
    {
        var resp = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/elements", new CreateElementRequest(packageId, type, title, "", ""));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<ModelElementDto>(JsonOptions))!;
    }

    private static async Task<ModelRelationshipDto> CreateRelAsync(
        HttpClient client, Guid projectId, Guid source, Guid target, string type,
        string? accessType = null, string? crudFlags = null, bool? isSystemOfRecord = null)
    {
        var resp = await client.PostAsJsonAsync($"/api/projects/{projectId}/relationships", new
        {
            sourceElementId = source,
            targetElementId = target,
            relationshipType = type,
            accessType,
            crudFlags,
            isSystemOfRecord,
        });
        resp.EnsureSuccessStatusCode();
        var created = (await resp.Content.ReadFromJsonAsync<CreateRelationshipResponse>(JsonOptions))!;
        return created.Relationship;
    }

    private static Task<DataPortfolioDto> GetDataAsync(HttpClient client, Guid projectId, string axis = "applications") =>
        client.GetFromJsonAsync<DataPortfolioDto>($"/api/projects/{projectId}/portfolio/data?axis={axis}", JsonOptions)!;

    private static async Task<DataObjectPortfolioItemDto> ItemAsync(HttpClient client, Guid projectId, Guid elementId) =>
        Assert.Single((await GetDataAsync(client, projectId)).Items, i => i.ElementId == elementId);

    [Fact]
    public async Task Patch_OmittedKeepsValue_ExplicitNullClears_AndValidates()
    {
        using var alice = await LoginAsync("alice@example.com", "Demo1234!");
        var (projectId, pkgId) = await CreateProjectAsync(alice);
        var data = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateDataObject, "Kundendaten");
        var app = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "CRM");

        var first = await alice.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/data/{data.Id}", new
        {
            classification = DataClassifications.Confidential,
            containsPersonalData = true,
            retentionMonths = 120,
            residency = DataResidencies.EuEea,
            confidentiality = ProtectionLevels.High,
            integrity = ProtectionLevels.Normal,
        });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // Omitted properties keep their value ...
        var second = await alice.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/data/{data.Id}", new
        {
            legalBasis = DataLegalBases.Contract,
        });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var item = await ItemAsync(alice, projectId, data.Id);
        Assert.Equal(DataClassifications.Confidential, item.Classification);
        Assert.Equal(DataLegalBases.Contract, item.LegalBasis);
        Assert.Equal(120, item.RetentionMonths);
        Assert.Equal(ProtectionLevels.High, item.ProtectionLevel);

        // ... an explicit null clears it
        var third = await alice.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/data/{data.Id}", new
        {
            classification = (string?)null,
            retentionMonths = (int?)null,
        });
        Assert.Equal(HttpStatusCode.OK, third.StatusCode);
        item = await ItemAsync(alice, projectId, data.Id);
        Assert.Null(item.Classification);
        Assert.Null(item.RetentionMonths);
        Assert.Equal(DataLegalBases.Contract, item.LegalBasis);

        // The semantic element carries the same data (workspace DTO)
        var ws = (await alice.GetFromJsonAsync<ProjectWorkspaceDto>($"/api/projects/{projectId}/workspace", JsonOptions))!;
        var wsElement = ws.Elements.Single(e => e.Id == data.Id);
        Assert.NotNull(wsElement.DataGovernance);
        Assert.Equal(DataLegalBases.Contract, wsElement.DataGovernance!.LegalBasis);

        // Validation: invalid enum, retention out of range, unsupported element type, system of record must be an application
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/data/{data.Id}", new { classification = "TopSecretest" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/data/{data.Id}", new { retentionMonths = 5000 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/data/{app.Id}", new { classification = DataClassifications.Internal })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/data/{data.Id}", new { systemOfRecordElementId = data.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/data/{data.Id}", new { systemOfRecordElementId = app.Id })).StatusCode);

        // Invalid axis
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.GetAsync($"/api/projects/{projectId}/portfolio/data?axis=nonsense")).StatusCode);
    }

    [Fact]
    public async Task CrudMatrix_DerivesFromAccessType_ExplicitWins_AndBusinessObjectAggregatesRealizingDataObjects()
    {
        using var alice = await LoginAsync("alice@example.com", "Demo1234!");
        var (projectId, pkgId) = await CreateProjectAsync(alice);
        var bo = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateBusinessObject, "Kunde");
        var dobj = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateDataObject, "Kundenstamm");
        var reader = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Reporting");
        var writer = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "CRM");
        var explicitApp = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Archiv");

        await CreateRelAsync(alice, projectId, dobj.Id, bo.Id, RelationshipTypes.Realization);
        var readRel = await CreateRelAsync(alice, projectId, reader.Id, dobj.Id, RelationshipTypes.Access, accessType: AccessTypes.Read);
        await CreateRelAsync(alice, projectId, writer.Id, dobj.Id, RelationshipTypes.Access, accessType: AccessTypes.Write);
        await CreateRelAsync(alice, projectId, explicitApp.Id, dobj.Id, RelationshipTypes.Access,
            accessType: AccessTypes.Read, crudFlags: "RD");

        Assert.Equal("R", readRel.CrudFlags is null ? CrudFlags.Derive(AccessTypes.Read) : readRel.CrudFlags);

        var portfolio = await GetDataAsync(alice, projectId);
        CrudCellDto Cell(Guid row, Guid col) => Assert.Single(portfolio.Cells, c => c.RowId == row && c.ColumnId == col);

        var readCell = Cell(dobj.Id, reader.Id);
        Assert.Equal("R", readCell.EffectiveFlags);
        Assert.False(readCell.IsDerived); // direct access, flags come from the access direction
        Assert.False(readCell.IsExplicit);

        Assert.Equal("CU", Cell(dobj.Id, writer.Id).EffectiveFlags);

        var explicitCell = Cell(dobj.Id, explicitApp.Id);
        Assert.Equal("RD", explicitCell.EffectiveFlags);
        Assert.True(explicitCell.IsExplicit);

        // The business object aggregates the accesses of its realizing data objects as derived cells
        var boCell = Cell(bo.Id, writer.Id);
        Assert.Equal("CU", boCell.EffectiveFlags);
        Assert.True(boCell.IsDerived);

        var item = await ItemAsync(alice, projectId, dobj.Id);
        Assert.Equal(1, item.WriterCount);
        Assert.Equal(3, item.Applications.Count);
        Assert.Contains(item.RealizedBusinessObjects, r => r.ElementId == bo.Id);

        // crudFlags are only valid on Access relationships
        var bad = await alice.PostAsJsonAsync($"/api/projects/{projectId}/relationships", new
        {
            sourceElementId = dobj.Id,
            targetElementId = bo.Id,
            relationshipType = RelationshipTypes.Realization,
            crudFlags = "CRUD",
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Conflicts_MasterConflict_SystemOfRecordRetiring_And_QualityIssues()
    {
        using var alice = await LoginAsync("alice@example.com", "Demo1234!");
        var (projectId, pkgId) = await CreateProjectAsync(alice);
        var dobj = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateDataObject, "Vertragsdaten");
        var orphan = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateBusinessObject, "Verwaist");
        var appA = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Vertrag A");
        var appB = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Vertrag B");
        await CreateRelAsync(alice, projectId, appA.Id, dobj.Id, RelationshipTypes.Access, accessType: AccessTypes.Write);
        await CreateRelAsync(alice, projectId, appB.Id, dobj.Id, RelationshipTypes.Access, accessType: AccessTypes.ReadWrite);

        var item = await ItemAsync(alice, projectId, dobj.Id);
        Assert.Contains(DataConflictCodes.MasterConflict, item.ConflictCodes);
        Assert.Contains(item.QualityIssues, q => q.Code == "CLASSIFICATION_MISSING");
        Assert.Contains(item.QualityIssues, q => q.Code == "MULTIPLE_WRITERS_CONFLICT");
        Assert.Contains("Classification", item.MissingFields);

        var orphanItem = await ItemAsync(alice, projectId, orphan.Id);
        Assert.Contains(orphanItem.QualityIssues, q => q.Code == "ORPHAN_DATA_OBJECT");

        // Naming a system of record resolves the master conflict
        Assert.Equal(HttpStatusCode.OK, (await alice.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/data/{dobj.Id}", new { systemOfRecordElementId = appA.Id })).StatusCode);
        item = await ItemAsync(alice, projectId, dobj.Id);
        Assert.DoesNotContain(DataConflictCodes.MasterConflict, item.ConflictCodes);
        Assert.Equal(appA.Id, item.SystemOfRecordElementId);
        Assert.True(item.SystemOfRecordIsExplicit);

        // A system of record that reaches its end of life within twelve months is flagged
        var endOfLife = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(90).ToString("yyyy-MM-dd");
        (await alice.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/elements/{appA.Id}/metadata", new
        {
            lifecycleStatus = PortfolioLifecycleStatuses.Active,
            endOfLifeDate = endOfLife,
        })).EnsureSuccessStatusCode();

        var portfolio = await GetDataAsync(alice, projectId);
        item = Assert.Single(portfolio.Items, i => i.ElementId == dobj.Id);
        Assert.Contains(DataConflictCodes.SystemOfRecordRetiring, item.ConflictCodes);
        Assert.Contains(portfolio.Conflicts, c => c.ElementId == dobj.Id && c.Code == DataConflictCodes.SystemOfRecordRetiring);
        Assert.True(Assert.Single(portfolio.Columns, c => c.ElementId == appA.Id).IsRetiring);
        Assert.True(portfolio.Summary.ConflictCount >= 1);

        // The history records the change
        var history = await alice.GetStringAsync($"/api/projects/{projectId}/portfolio/history?elementId={dobj.Id}");
        Assert.Contains(PortfolioHistoryChangeTypes.DataGovernanceUpdated, history);
    }

    [Fact]
    public async Task Rbac_ViewerAndCommenterCannotWrite_ForeignTenantGets404_StewardNeedsOwnerPrivilege()
    {
        var admin = await LoginAsync("admin@example.com", "Admin1234!");
        var team = (await (await admin.PostAsJsonAsync("/api/admin/teams", new CreateTeamRequest("Daten Team")))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        var otherTeam = (await (await admin.PostAsJsonAsync("/api/admin/teams", new CreateTeamRequest("Fremdes Team")))
            .Content.ReadFromJsonAsync<AdminTeamDto>(JsonOptions))!;
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("data.editor@example.com", "Dana Editor", "Password123!", false, team.Id, TeamRoles.Editor));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("data.viewer@example.com", "Vera Viewer", "Password123!", false, team.Id, TeamRoles.Viewer));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("data.commenter@example.com", "Carl Commenter", "Password123!", false, team.Id, TeamRoles.Commenter));
        await admin.PostAsJsonAsync("/api/admin/users",
            new CreateUserRequest("data.stranger@example.com", "Sam Stranger", "Password123!", false, otherTeam.Id, TeamRoles.Editor));

        var editor = await LoginAsync("data.editor@example.com", "Password123!");
        var viewer = await LoginAsync("data.viewer@example.com", "Password123!");
        var commenter = await LoginAsync("data.commenter@example.com", "Password123!");
        var stranger = await LoginAsync("data.stranger@example.com", "Password123!");

        var (projectId, pkgId) = await CreateProjectAsync(editor, team.Id);
        var data = await CreateElementAsync(editor, projectId, pkgId, ElementTypes.ArchiMateDataObject, "Patientendaten");

        // Editor writes
        Assert.Equal(HttpStatusCode.OK, (await editor.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/data/{data.Id}", new { classification = DataClassifications.Secret })).StatusCode);

        // Viewer and commenter may read but not write (member without permission → 403)
        foreach (var readOnly in new[] { viewer, commenter })
        {
            var read = await GetDataAsync(readOnly, projectId);
            var item = Assert.Single(read.Items, i => i.ElementId == data.Id);
            Assert.False(item.CanEdit);
            Assert.Equal(HttpStatusCode.Forbidden, (await readOnly.PatchAsJsonAsync(
                $"/api/projects/{projectId}/portfolio/data/{data.Id}", new { classification = DataClassifications.Public })).StatusCode);
        }

        // Not a member of the tenant → 404 instead of 403 (no probing)
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/projects/{projectId}/portfolio/data")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/data/{data.Id}", new { classification = DataClassifications.Public })).StatusCode);

        // A foreign user ID is rejected as steward (not a member of the tenant)
        var users = await admin.GetFromJsonAsync<List<AdminUserDto>>("/api/admin/users", JsonOptions);
        var strangerId = users!.Single(u => u.Email == "data.stranger@example.com").Id;
        Assert.Equal(HttpStatusCode.BadRequest, (await editor.PatchAsJsonAsync(
            $"/api/projects/{projectId}/portfolio/data/{data.Id}", new { stewardUserId = strangerId })).StatusCode);
    }

    [Fact]
    public async Task JsonExportImport_RoundTripsDataGovernanceAndCrudSemantics()
    {
        using var alice = await LoginAsync("alice@example.com", "Demo1234!");
        var (projectId, pkgId) = await CreateProjectAsync(alice);
        var dobj = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateDataObject, "Rechnungsdaten");
        var app = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "ERP");
        await CreateRelAsync(alice, projectId, app.Id, dobj.Id, RelationshipTypes.Access,
            accessType: AccessTypes.Write, crudFlags: "CRUD", isSystemOfRecord: true);
        (await alice.PatchAsJsonAsync($"/api/projects/{projectId}/portfolio/data/{dobj.Id}", new
        {
            granularity = DataGranularities.InformationObject,
            classification = DataClassifications.Confidential,
            containsPersonalData = true,
            isSensitive = false,
            legalBasis = DataLegalBases.LegalObligation,
            retentionMonths = 120,
            retentionTrigger = "Rechnungsdatum",
            deletionMechanism = "Nächtlicher Löschjob",
            residency = DataResidencies.CH,
            confidentiality = ProtectionLevels.High,
            systemOfRecordElementId = app.Id,
        })).EnsureSuccessStatusCode();

        var exported = await (await alice.GetAsync($"/api/projects/{projectId}/export")).Content.ReadAsStringAsync();
        Assert.Contains("dataGovernance", exported);
        Assert.Contains("crudFlags", exported);

        var target = (await (await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Datenimport")))
            .Content.ReadFromJsonAsync<ProjectSummaryDto>(JsonOptions))!;
        using var content = new StringContent(exported, Encoding.UTF8, "application/json");
        var import = await alice.PostAsync($"/api/projects/{target.Id}/import", content);
        Assert.Equal(HttpStatusCode.OK, import.StatusCode);

        var portfolio = await GetDataAsync(alice, target.Id);
        var item = Assert.Single(portfolio.Items, i => i.Title == "Rechnungsdaten");
        Assert.Equal(DataClassifications.Confidential, item.Classification);
        Assert.Equal(true, item.ContainsPersonalData);
        Assert.Equal(DataLegalBases.LegalObligation, item.LegalBasis);
        Assert.Equal(120, item.RetentionMonths);
        Assert.Equal("Rechnungsdatum", item.RetentionTrigger);
        Assert.Equal(DataResidencies.CH, item.Residency);
        Assert.Equal("ERP", item.SystemOfRecordTitle);
        Assert.True(item.SystemOfRecordIsExplicit);
        var cell = Assert.Single(portfolio.Cells, c => c.RowId == item.ElementId);
        Assert.Equal("CRUD", cell.EffectiveFlags);
        Assert.True(cell.IsSystemOfRecord);
    }

    [Fact]
    public async Task Mcp_DataTools_AreListedByScope_AndRoundTrip()
    {
        using var alice = await LoginAsync("alice@example.com", "Demo1234!");
        var (projectId, pkgId) = await CreateProjectAsync(alice);
        var dobj = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateDataObject, "Lieferantendaten");
        var app = await CreateElementAsync(alice, projectId, pkgId, ElementTypes.ArchiMateApplicationComponent, "Einkauf");
        await CreateRelAsync(alice, projectId, app.Id, dobj.Id, RelationshipTypes.Access, accessType: AccessTypes.Write);

        var readPat = (await (await alice.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Read-Data", [McpScopes.Read], projectId, 7)))
            .Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        using var readMcp = _factory.CreateClient();
        readMcp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", readPat.RawToken);
        var list = await readMcp.PostAsJsonAsync($"/api/projects/{projectId}/mcp", new { jsonrpc = "2.0", id = 1, method = "tools/list" });
        list.EnsureSuccessStatusCode();
        using (var doc = JsonDocument.Parse(await list.Content.ReadAsStringAsync()))
        {
            var names = doc.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
                .Select(t => t.GetProperty("name").GetString()!).ToHashSet();
            Assert.Contains("get_data_portfolio", names);
            Assert.Contains("get_crud_matrix", names);
            Assert.DoesNotContain("update_data_governance", names);
        }

        var writePat = (await (await alice.PostAsJsonAsync("/api/mcp/tokens",
            new CreatePersonalAccessTokenRequest("Write-Data", [McpScopes.Read, McpScopes.Write], projectId, 7)))
            .Content.ReadFromJsonAsync<CreatePersonalAccessTokenResponse>(JsonOptions))!;
        using var mcp = _factory.CreateClient();
        mcp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", writePat.RawToken);

        async Task<JsonDocument> CallAsync(string name, object args)
        {
            var resp = await mcp.PostAsJsonAsync($"/api/projects/{projectId}/mcp", new
            {
                jsonrpc = "2.0",
                id = Guid.NewGuid().ToString("N"),
                method = "tools/call",
                @params = new { name, arguments = args }
            });
            resp.EnsureSuccessStatusCode();
            using var envelope = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var result = envelope.RootElement.GetProperty("result");
            Assert.False(result.GetProperty("isError").GetBoolean(),
                $"MCP tool {name} returned an error: {result.GetProperty("content")[0].GetProperty("text").GetString()}");
            return JsonDocument.Parse(result.GetProperty("content")[0].GetProperty("text").GetString()!);
        }

        using (await CallAsync("update_data_governance", new
        {
            elementId = dobj.Id.ToString("D"),
            classification = DataClassifications.Internal,
            containsPersonalData = "true",
            retentionMonths = "24",
            systemOfRecordElementId = app.Id.ToString("D"),
            justification = "MCP",
        })) { }

        var item = await ItemAsync(alice, projectId, dobj.Id);
        Assert.Equal(DataClassifications.Internal, item.Classification);
        Assert.Equal(true, item.ContainsPersonalData);
        Assert.Equal(24, item.RetentionMonths);
        Assert.Equal(app.Id, item.SystemOfRecordElementId);

        using (var doc = await CallAsync("get_data_portfolio", new { containsPersonalData = true }))
        {
            Assert.Contains("Lieferantendaten", doc.RootElement.GetRawText());
        }

        using (var doc = await CallAsync("get_crud_matrix", new { axis = "applications" }))
        {
            Assert.Contains("Einkauf", doc.RootElement.GetRawText());
        }

        // CLEAR token empties a field
        using (await CallAsync("update_data_governance", new { elementId = dobj.Id.ToString("D"), classification = "CLEAR" })) { }
        Assert.Null((await ItemAsync(alice, projectId, dobj.Id)).Classification);
    }
}
