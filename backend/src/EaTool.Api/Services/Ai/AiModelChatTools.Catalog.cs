using System.Text.Json;
using EaTool.Api.Filters;

namespace EaTool.Api.Services.Ai;

public sealed partial class AiModelChatTools
{
    private Task<object> SearchCatalogAsync(string? query = null, string? category = null, CancellationToken ct = default) =>
        RunCatalogAsync("search_catalog", false, (catalog, _) => catalog.WorkspaceCatalog(_projectId, ct, query, category), ct);

    private Task<object> PublishCatalogAsync(Guid elementId, string title, string category, int expectedVersion,
        string description = "", string? alias = null, string? owner = null, string? standardStatus = null,
        string? strategicRecommendation = null, string? capabilityDomainRole = null,
        string? capabilityDifferentiation = null, int? capabilityStrategicImportance = null,
        string? dataClassification = null, bool? dataContainsPersonalData = null, string? dataGranularity = null, CancellationToken ct = default) =>
        RunCatalogAsync("publish_catalog_entry", true, (catalog, access) => catalog.Publish(_projectId, elementId,
            new(title, alias, description, category, expectedVersion, owner, standardStatus, strategicRecommendation,
                capabilityDomainRole, capabilityDifferentiation, capabilityStrategicImportance,
                dataClassification, dataContainsPersonalData, dataGranularity), access, _userId, ct), ct);

    private Task<object> AdoptCatalogAsync(Guid entryId, Guid packageId, Guid? viewId = null, double x = 100,
        double y = 100, CancellationToken ct = default) =>
        RunCatalogAsync("adopt_catalog_reference", true, (catalog, access) => catalog.Adopt(_projectId,
            new(entryId, packageId, viewId, x, y), access, _userId, ct), ct);

    private Task<object> ReleaseCatalogAsync(Guid referenceId, CancellationToken ct = default) =>
        RunCatalogAsync("release_catalog_reference", true, (catalog, access) =>
            catalog.Release(_projectId, referenceId, access, ct), ct);

    private async Task<object> RunCatalogAsync(string name, bool write,
        Func<WorkspaceCatalogService, ProjectAccessResult, Task<CatalogResult>> operation, CancellationToken ct)
    {
        var permissions = ResolveAccessService();
        var access = await permissions.GetProjectAccessAsync(_userId, _projectId, ct);
        var scope = write ? "write" : "read";
        if (!access.CanRead) return ToolError(name, scope, "Workspace nicht gefunden.");
        if (write && (!_allowModelMutations || !access.CanEdit)) return ToolError(name, scope, "Keine Schreibberechtigung.");
        CatalogResult result;
        try
        {
            result = await operation(new WorkspaceCatalogService(_db, permissions, _notifier), access);
        }
        catch (Exception ex) when (CatalogConflictAttribute.IsConflict(ex))
        {
            return ToolError(name, scope, CatalogConflictAttribute.Message);
        }
        if (result.Status >= 400)
        {
            var message = result.Value != null ? JsonSerializer.SerializeToElement(result.Value).GetProperty("message").GetString() :
                result.Status switch { 403 => "Keine Schreibberechtigung.", 404 => "Nicht gefunden.", _ => "Katalogkonflikt." };
            return ToolError(name, scope, message!);
        }
        RecordCall(name, scope, "Katalogoperation erfolgreich.", true);
        return result.Value ?? new { ok = true };
    }
}
