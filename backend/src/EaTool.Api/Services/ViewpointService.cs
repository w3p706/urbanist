using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public sealed class ViewpointService(EaToolDbContext db)
{
    public async Task<IReadOnlyList<ViewpointDto>> ListAsync(Guid tenantId, bool includeUsage, CancellationToken ct)
    {
        var examples = ArchiMateExampleViewpoints.All.Select(v => new ViewpointDto(
            v.Id, v.Name, v.Stakeholders, v.Concerns, v.Description, v.ElementTypes,
            v.RelationshipTypes, true, v.Category, v.Section, v.Scope, v.Purposes,
            v.Contents, v.SuggestedViewType));
        var custom = await db.Viewpoints.AsNoTracking().Where(v => v.TenantId == tenantId).ToListAsync(ct);
        var definitions = examples.Concat(custom.OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(ToDto)).ToArray();

        if (!includeUsage) return definitions;

        var usage = await db.DiagramViews.AsNoTracking()
            .Where(v => v.ViewpointId != null && v.Project!.TenantId == tenantId)
            .Select(v => new { Id = v.ViewpointId!.Value, v.ProjectId }).ToListAsync(ct);
        var byId = usage.ToLookup(v => v.Id);
        return definitions.Select(v => v with
        {
            ViewCount = byId[v.Id].Count(),
            WorkspaceCount = byId[v.Id].Select(x => x.ProjectId).Distinct().Count(),
        }).ToArray();
    }

    public async Task<ViewpointDto?> FindForWorkspaceAsync(Guid projectId, Guid? id, CancellationToken ct)
    {
        if (!id.HasValue) return null;
        var definitions = await ListAsync(await GetTenantIdAsync(projectId, ct), false, ct);
        return definitions.FirstOrDefault(v => v.Id == id);
    }

    public static string PromptContext(ViewpointDto viewpoint) =>
        $"Viewpoint „{viewpoint.Name}“. Vorgesehene Elementtypen: {string.Join(", ", viewpoint.ElementTypes)}. " +
        $"Vorgesehene Beziehungstypen: {string.Join(", ", viewpoint.RelationshipTypes)}. " +
        "Schlage für diese View die vorgesehenen Typen vor und weise auf Abweichungen hin.";

    // The optional view reference also supports built-in IDs, so the database cannot use a foreign key.
    // Serialize changes to custom definitions and their assignments within the tenant.
    internal Task LockTenantAsync(Guid tenantId, CancellationToken ct) =>
        db.Database.IsNpgsql() && db.Database.CurrentTransaction is not null
            ? db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({tenantId.ToString("D")}, 68433))", ct)
            : Task.CompletedTask;

    internal async Task LockWorkspaceTenantAsync(Guid projectId, CancellationToken ct)
    {
        await LockTenantAsync(await GetTenantIdAsync(projectId, ct), ct);
    }

    public Task<Guid> GetTenantIdAsync(Guid projectId, CancellationToken ct) =>
        db.Projects.Where(p => p.Id == projectId).Select(p => p.TenantId).SingleAsync(ct);

    public async Task<string?> ValidateAssignmentAsync(Guid projectId, Guid? viewpointId, string viewType, CancellationToken ct)
    {
        if (!viewpointId.HasValue) return null;
        if (!ViewTypes.IsArchiMate(viewType)) return "Viewpoints sind nur für ArchiMate-Views verfügbar.";
        if (ArchiMateExampleViewpoints.ById.ContainsKey(viewpointId.Value)) return null;

        var tenantId = await GetTenantIdAsync(projectId, ct);
        return await db.Viewpoints.AnyAsync(v => v.Id == viewpointId && v.TenantId == tenantId, ct)
            ? null : "Der Viewpoint wurde in diesem Mandanten nicht gefunden.";
    }

    public static ViewpointDto ToDto(Viewpoint v) => new(
        v.Id, v.Name, v.Stakeholders, v.Concerns, v.Description,
        ReadList(v.ElementTypesJson), ReadList(v.RelationshipTypesJson), false, "Custom",
        Purposes: ReadList(v.PurposesJson), Contents: ReadList(v.ContentsJson));

    public async Task NotifyChangedAsync(Guid tenantId, CollaborationNotifier notifier, CancellationToken ct)
    {
        var workspaceIds = await db.Projects.Where(p => p.TenantId == tenantId).Select(p => p.Id).ToListAsync(ct);
        await notifier.ViewpointsChangedAsync(workspaceIds, ct);
    }

    public static ImportViewpoint ToExport(Viewpoint v) => new()
    {
        Id = v.Id, Name = v.Name, Stakeholders = v.Stakeholders, Concerns = v.Concerns,
        Description = v.Description, Purposes = ReadList(v.PurposesJson).ToList(),
        Contents = ReadList(v.ContentsJson).ToList(), ElementTypes = ReadList(v.ElementTypesJson).ToList(),
        RelationshipTypes = ReadList(v.RelationshipTypesJson).ToList(),
    };

    public static string? ValidateDefinition(ImportViewpoint v)
    {
        var name = v.Name.Trim();
        if (name.Length is 0 or > 200) return "Der Name muss zwischen 1 und 200 Zeichen lang sein.";
        if (ArchiMateExampleViewpoints.FindByName(name) is not null)
            return "Wähle einen Namen, der von keinem Beispiel-Viewpoint verwendet wird.";
        if (v.Stakeholders?.Length > 1000 || v.Concerns?.Length > 2000 || v.Description?.Length > 4000)
            return "Die Zielgruppe darf höchstens 1000, das Anliegen 2000 und die Beschreibung 4000 Zeichen umfassen.";
        if (v.ElementTypes.Count == 0) return "Wähle mindestens einen Elementtyp.";
        if (v.ElementTypes.Any(t => !ElementTypes.IsValid(t) || !ArchiMateRelationshipMatrix.IsArchiMateElement(t)))
            return "Wähle gültige ArchiMate-Elementtypen.";
        if (v.RelationshipTypes.Any(t => !ArchiMateExampleViewpoints.ArchiMateRelationshipTypes.Contains(t)))
            return "Wähle gültige ArchiMate-Beziehungstypen.";
        if (v.Purposes?.Any(p => p is not ("Designing" or "Deciding" or "Informing")) == true ||
            v.Contents?.Any(c => c is not ("Details" or "Coherence" or "Overview")) == true)
            return "Wähle gültige Zwecke und Inhaltsebenen.";
        return null;
    }

    public static void ApplyDefinition(Viewpoint entity, ImportViewpoint source, Guid? userId)
    {
        entity.Name = source.Name.Trim();
        entity.NormalizedName = entity.Name.ToUpperInvariant();
        entity.Stakeholders = source.Stakeholders?.Trim() ?? "";
        entity.Concerns = source.Concerns?.Trim() ?? "";
        entity.Description = source.Description?.Trim() ?? "";
        entity.ElementTypesJson = JsonSerializer.Serialize(source.ElementTypes.Distinct());
        entity.RelationshipTypesJson = JsonSerializer.Serialize(source.RelationshipTypes.Distinct());
        entity.PurposesJson = JsonSerializer.Serialize((source.Purposes ?? []).Distinct());
        entity.ContentsJson = JsonSerializer.Serialize((source.Contents ?? []).Distinct());
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedByUserId = userId;
    }

    public async Task<bool> CanManageAsync(Guid tenantId, Guid? userId, bool platformAdmin, CancellationToken ct) =>
        platformAdmin || (userId.HasValue && await db.ActiveTenantMemberships.AnyAsync(
            entry => entry.TenantId == tenantId && entry.UserId == userId && entry.IsTenantAdmin, ct));

    internal async Task<(Guid? Id, bool Created)> ResolveImportedAsync(
        Guid tenantId, Guid id, ImportViewpoint? source, bool canManage, Guid? userId,
        List<string> warnings, CancellationToken ct)
    {
        if (ArchiMateExampleViewpoints.ById.ContainsKey(id)) return (id, false);

        var definitions = await db.Viewpoints.Where(v => v.TenantId == tenantId).ToListAsync(ct);
        definitions.AddRange(db.Viewpoints.Local.Where(v => v.TenantId == tenantId && db.Entry(v).State == EntityState.Added));
        if (definitions.Any(v => v.Id == id)) return (id, false);

        if (source is null || source.Id != id || ValidateDefinition(source) is not null)
        {
            warnings.Add("Der Viewpoint wurde nicht gefunden oder ist ungültig. Die View wurde ohne Viewpoint importiert.");
            return (null, false);
        }

        var candidate = new Viewpoint { Id = Guid.NewGuid(), TenantId = tenantId };
        ApplyDefinition(candidate, source, userId);
        var sameName = definitions.FirstOrDefault(v => v.NormalizedName == candidate.NormalizedName);
        if (sameName is not null && SameTypes(sameName, candidate))
            return (sameName.Id, false);

        if (!canManage)
        {
            warnings.Add($"Der Viewpoint „{candidate.Name}“ konnte im Zielmandanten nicht angelegt werden.");
            return (null, false);
        }

        if (sameName is not null)
        {
            var baseName = candidate.Name;
            for (var n = 1; definitions.Any(v => v.NormalizedName == candidate.NormalizedName); n++)
            {
                var suffix = n == 1 ? " (Import)" : $" (Import {n})";
                candidate.Name = baseName[..Math.Min(baseName.Length, 200 - suffix.Length)].TrimEnd() + suffix;
                candidate.NormalizedName = candidate.Name.ToUpperInvariant();
            }
        }

        db.Viewpoints.Add(candidate);
        warnings.Add($"Viewpoint „{candidate.Name}“ wurde im Mandanten neu angelegt.");
        return (candidate.Id, true);
    }

    private static bool SameTypes(Viewpoint current, Viewpoint incoming) =>
        ReadList(current.ElementTypesJson).ToHashSet().SetEquals(ReadList(incoming.ElementTypesJson)) &&
        ReadList(current.RelationshipTypesJson).ToHashSet().SetEquals(ReadList(incoming.RelationshipTypesJson));

    private static string[] ReadList(string json) => JsonSerializer.Deserialize<string[]>(json) ?? [];
}
