using System.Data;
using EaTool.Api.Contracts;
using EaTool.Api.Controllers;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;
using static EaTool.Api.Services.CatalogResult;

namespace EaTool.Api.Services;

public sealed record CatalogResult(int Status, object? Value = null)
{
    internal static CatalogResult Ok(object value) => new(200, value);
    internal static CatalogResult NoContent() => new(204);
    internal static CatalogResult BadRequest(object value) => new(400, value);
    internal static CatalogResult Forbid() => new(403);
    internal static CatalogResult NotFound() => new(404);
    internal static CatalogResult Conflict(object? value = null) => new(409, value);
}

public sealed class WorkspaceCatalogService(EaToolDbContext db, ProjectAccessService permissions, CollaborationNotifier notifier)
{
    public sealed record Publication(
        string Title,
        string? Alias,
        string Description,
        string Category,
        int ExpectedVersion,
        string? Owner = null,
        string? StandardStatus = null,
        string? StrategicRecommendation = null,
        string? CapabilityDomainRole = null,
        string? CapabilityDifferentiation = null,
        int? CapabilityStrategicImportance = null,
        string? DataClassification = null,
        bool? DataContainsPersonalData = null,
        string? DataGranularity = null);
    public sealed record Adoption(Guid EntryId, Guid PackageId, Guid? ViewId = null, double X = 100, double Y = 100);
    public static readonly IReadOnlyList<string> Categories = ["Glossary", "Standard", "CoreSystem", "Service", "Data", "Capability", "ValueStream", "ValueStreamStage", "Goal", "Outcome"];
    private IQueryable<CatalogEntry> Entries(Guid tenantId) => db.CatalogEntries.Where(e => e.TenantId == tenantId);
    private IsolationLevel WriteIsolation => db.Database.IsNpgsql() ? IsolationLevel.ReadCommitted : IsolationLevel.Serializable;

    // Publication and adoption must read the same committed version before updating its local projections.
    private IQueryable<CatalogEntry> LockEntry(Guid tenantId, Guid key, bool bySource)
    {
        if (!db.Database.IsNpgsql())
            return Entries(tenantId).Where(e => bySource ? e.SourceElementId == key : e.Id == key);
        return bySource
            ? db.CatalogEntries.FromSqlInterpolated($"""SELECT * FROM "CatalogEntries" WHERE "TenantId" = {tenantId} AND "SourceElementId" = {key} FOR UPDATE""")
            : db.CatalogEntries.FromSqlInterpolated($"""SELECT * FROM "CatalogEntries" WHERE "TenantId" = {tenantId} AND "Id" = {key} FOR UPDATE""");
    }

    private IQueryable<CatalogItem> PublicItems(Guid tenantId, Guid? workspaceId = null, Guid? entryId = null) =>
        from entry in Entries(tenantId)
        from v in entry.Versions
        where v.Number == entry.Version && (entryId == null || entry.Id == entryId)
        select new CatalogItem(entry.Id, entry.Category, entry.ElementType, entry.Version, entry.Deprecated,
            v.Title, v.Alias, v.Description, v.Publisher, v.PublishedAt, entry.ProjectId == workspaceId,
            v.Owner, v.StandardStatus, v.StrategicRecommendation,
            v.CapabilityDomainRole, v.CapabilityDifferentiation, v.CapabilityStrategicImportance,
            v.DataClassification, v.DataContainsPersonalData, v.DataGranularity);

    public sealed record CatalogItem(Guid Id, string Category, string ElementType, int Version, bool Deprecated,
        string Title, string Alias, string Description, string Publisher, DateTime PublishedAt, bool IsSourceWorkspace,
        string? Owner, string? StandardStatus, string? StrategicRecommendation,
        string? CapabilityDomainRole = null, string? CapabilityDifferentiation = null, int? CapabilityStrategicImportance = null,
        string? DataClassification = null, bool? DataContainsPersonalData = null, string? DataGranularity = null);

    public async Task<CatalogResult> WorkspaceCatalog(Guid projectId, CancellationToken ct, string? query = null, string? category = null)
    {
        var tenant = await db.Projects.Where(p => p.Id == projectId).Select(p => p.TenantId).SingleAsync(ct);
        var items = await PublicItems(tenant, projectId).ToListAsync(ct);
        var term = query?.Trim();
        return Ok(items.Where(e => (category == null || e.Category == category) &&
            (string.IsNullOrEmpty(term) || e.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
             e.Alias.Contains(term, StringComparison.OrdinalIgnoreCase))).OrderBy(e => e.Title));
    }

    public async Task<CatalogResult> List(Guid tenantId, CancellationToken ct)
    {
        return Ok((await PublicItems(tenantId).ToListAsync(ct)).OrderBy(e => e.Title));
    }

    public async Task<CatalogResult> Get(Guid tenantId, Guid entryId, CancellationToken ct)
    {
        var item = await PublicItems(tenantId, entryId: entryId).SingleOrDefaultAsync(ct);
        return item == null ? NotFound() : Ok(item);
    }

    public async Task<CatalogResult> ReferenceUsage(Guid projectId, Guid referenceId, Guid userId, CancellationToken ct)
    {
        var entry = await (from reference in db.ModelElements
            join publication in db.CatalogEntries on reference.CatalogEntryId equals publication.Id
            where reference.ProjectId == projectId && reference.Id == referenceId &&
                publication.TenantId == db.ActiveTenantId
            select new { publication.Id, publication.SourceElementId, publication.TenantId }).SingleOrDefaultAsync(ct);
        if (entry == null) return NotFound();

        var occurrences = db.DiagramViews.Where(v => v.Project!.TenantId == entry.TenantId &&
            v.Nodes.Any(n => n.ElementId == entry.SourceElementId || n.Element!.CatalogEntryId == entry.Id));
        var candidates = await occurrences.Select(v => v.ProjectId).Distinct().ToListAsync(ct);
        var readable = new List<Guid>();
        foreach (var id in candidates)
            if ((await permissions.GetProjectAccessAsync(userId, id, ct)).CanRead)
                readable.Add(id);

        var views = await occurrences.Where(v => readable.Contains(v.ProjectId))
            .OrderBy(v => v.Project!.Name).ThenBy(v => v.ProjectId).ThenBy(v => v.Name).ThenBy(v => v.ShortCode)
            .Select(v => new { v.ProjectId, Workspace = v.Project!.Name, v.Name, v.ShortCode }).ToListAsync(ct);
        return Ok(views.GroupBy(v => new { v.ProjectId, v.Workspace })
            .Select(g => new { g.Key.ProjectId, name = g.Key.Workspace, views = g.Select(v => new { v.Name, v.ShortCode }) }));
    }

    public async Task<CatalogResult> Source(Guid projectId, Guid elementId, ProjectAccessResult access, Guid userId, CancellationToken ct)
    {
        var source = await db.ModelElements.SingleOrDefaultAsync(e => e.Id == elementId && e.ProjectId == projectId, ct);
        if (source == null) return NotFound();
        if (!await permissions.CanEditPackageAsync(access, projectId, source.PackageId, ct)) return Forbid();
        var entry = await db.CatalogEntries.Include(e => e.Versions).SingleOrDefaultAsync(e => e.SourceElementId == elementId, ct);
        if (entry == null) return NoContent();
        var uses = await db.ModelElements.Where(e => e.CatalogEntryId == entry.Id)
            .Select(e => new { e.ProjectId, e.Project!.Name }).ToListAsync(ct);
        var visible = new List<object>();
        foreach (var use in uses)
            if ((await permissions.GetProjectAccessAsync(userId, use.ProjectId, ct)).CanRead)
            {
                var views = await db.DiagramViews.Where(v => v.ProjectId == use.ProjectId &&
                    v.Nodes.Any(n => n.Element!.CatalogEntryId == entry.Id)).Select(v => new { v.Name, v.ShortCode }).ToListAsync(ct);
                visible.Add(new { use.Name, views });
            }
        return Ok(new { entry.Id, entry.Version, entry.Category, entry.Deprecated, current = entry.Versions.Single(v => v.Number == entry.Version),
            workspaceCount = uses.Count, visibleWorkspaces = visible });
    }

    public async Task<CatalogResult> Publish(Guid projectId, Guid elementId, Publication request, ProjectAccessResult access, Guid userId, CancellationToken ct)
    {
        var title = request.Title?.Trim() ?? string.Empty;
        var alias = request.Alias?.Trim() ?? string.Empty;
        var description = request.Description?.Trim() ?? string.Empty;
        if (title.Length is 0 or > 300 || alias.Length > 150 || !Categories.Contains(request.Category))
            return BadRequest(new { message = "Name, Alias oder Kategorie ungültig." });
        await using var tx = await db.Database.BeginTransactionAsync(WriteIsolation, ct);
        var source = await db.ModelElements.Include(e => e.Project).SingleOrDefaultAsync(e => e.ProjectId == projectId && e.Id == elementId, ct);
        if (source == null) return NotFound();
        if (source.CatalogEntryId.HasValue || !await permissions.CanEditPackageAsync(access, projectId, source.PackageId, ct)) return Forbid();
        if (ElementTypes.IsJunction(source.ElementType))
            return BadRequest(new { message = "Beziehungskonnektoren können nicht im Mandantenkatalog veröffentlicht werden." });
        var owner = string.IsNullOrWhiteSpace(request.Owner) ? null : request.Owner.Trim();
        var capDomainRole = string.IsNullOrWhiteSpace(request.CapabilityDomainRole) ? null : request.CapabilityDomainRole.Trim();
        var capDifferentiation = string.IsNullOrWhiteSpace(request.CapabilityDifferentiation) ? null : request.CapabilityDifferentiation.Trim();
        var capImportance = request.CapabilityStrategicImportance;
        var isApp = source.ElementType == ElementTypes.ArchiMateApplicationComponent;
        var isCap = source.ElementType == ElementTypes.ArchiMateCapability;
        var isData = DataGovernanceElementTypes.IsSupported(source.ElementType);
        var dataClassification = string.IsNullOrWhiteSpace(request.DataClassification) ? null : request.DataClassification.Trim();
        var dataGranularity = string.IsNullOrWhiteSpace(request.DataGranularity) ? null : request.DataGranularity.Trim();
        var dataPersonal = request.DataContainsPersonalData;
        if ((dataClassification != null && !DataClassifications.IsValid(dataClassification)) ||
            (dataGranularity != null && !DataGranularities.IsValid(dataGranularity)) ||
            (!isData && (dataClassification != null || dataGranularity != null || dataPersonal.HasValue)))
            return BadRequest(new { message = "Ungültige öffentliche Datenangaben." });
        if (owner?.Length > 300 || request.StandardStatus is not (null or "Approved" or "Evaluating" or "PhasingOut") ||
            request.StrategicRecommendation is not (null or "Recommended" or "ExistingUse" or "ReplacementPlanned") ||
            (!isApp && (request.StandardStatus != null || request.StrategicRecommendation != null)) ||
            (!isApp && !isCap && owner != null) ||
            (capDomainRole != null && !CapabilityDomainRoles.IsValid(capDomainRole)) ||
            (capDifferentiation != null && !CapabilityDifferentiations.IsValid(capDifferentiation)) ||
            (capImportance.HasValue && (capImportance.Value < 1 || capImportance.Value > 5)) ||
            (!isCap && (capDomainRole != null || capDifferentiation != null || capImportance.HasValue)))
            return BadRequest(new { message = "Ungültige öffentliche Portfolioangaben." });
        var entry = await LockEntry(source.Project!.TenantId, elementId, true).SingleOrDefaultAsync(ct);
        if (entry != null) await db.Entry(entry).Collection(e => e.Versions).LoadAsync(ct);
        if (request.ExpectedVersion != (entry?.Version ?? 0) || entry?.Deprecated == true)
            return Conflict(new { message = "Der Stand der Veröffentlichung hat sich geändert. Bitte neu laden." });
        if (entry == null)
        {
            entry = new CatalogEntry { Id = Guid.NewGuid(), TenantId = source.Project!.TenantId, ProjectId = projectId,
                SourceElementId = elementId, ElementType = source.ElementType, Category = request.Category };
            db.CatalogEntries.Add(entry);
        }
        if (entry.Category != request.Category || entry.ElementType != source.ElementType) return Conflict();
        var publisher = source.Project!.Name;
        var prior = entry.Versions.SingleOrDefault(v => v.Number == entry.Version);
        if (prior != null && prior.Title == title && prior.Alias == alias && prior.Description == description && prior.Publisher == publisher &&
            prior.Owner == owner && prior.StandardStatus == request.StandardStatus && prior.StrategicRecommendation == request.StrategicRecommendation &&
            prior.CapabilityDomainRole == capDomainRole && prior.CapabilityDifferentiation == capDifferentiation && prior.CapabilityStrategicImportance == capImportance &&
            prior.DataClassification == dataClassification && prior.DataContainsPersonalData == dataPersonal && prior.DataGranularity == dataGranularity)
            return Ok(new { entry.Id, entry.Version });
        entry.GlossaryKey = entry.Category == "Glossary" ? title.ToUpperInvariant() : null;
        if (entry.GlossaryKey != null && await Entries(entry.TenantId).AnyAsync(e => e.Id != entry.Id && e.GlossaryKey == entry.GlossaryKey, ct))
            return Conflict(new { message = "Dieser Glossarbegriff ist bereits veröffentlicht." });
        var version = new CatalogVersion { EntryId = entry.Id, Number = ++entry.Version, Title = title, Alias = alias,
            Owner = owner, StandardStatus = request.StandardStatus, StrategicRecommendation = request.StrategicRecommendation,
            CapabilityDomainRole = capDomainRole, CapabilityDifferentiation = capDifferentiation, CapabilityStrategicImportance = capImportance,
            DataClassification = dataClassification, DataContainsPersonalData = dataPersonal, DataGranularity = dataGranularity,
            Description = description, PublishedBy = userId, PublishedAt = DateTime.UtcNow, Publisher = publisher };
        entry.Versions.Add(version);
        var copies = await db.ModelElements.Where(e => e.CatalogEntryId == entry.Id).ToListAsync(ct);
        foreach (var copy in copies) Apply(copy, entry, version);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await NotifyCatalogAsync(entry.TenantId, ct);
        foreach (var copy in copies) await notifier.ElementUpdatedAsync(copy.ProjectId, copy.ToDto(), ct);
        return Ok(new { entry.Id, entry.Version });
    }

    private async Task NotifyCatalogAsync(Guid tenantId, CancellationToken ct)
    {
        var ids = await db.Projects.Where(p => p.TenantId == tenantId).Select(p => p.Id).ToListAsync(ct);
        await notifier.CatalogChangedAsync(ids, ct);
    }

    private static void Apply(ModelElement copy, CatalogEntry entry, CatalogVersion v)
    {
        copy.CatalogOwner = v.Owner;
        copy.CatalogStandardStatus = v.StandardStatus;
        copy.CatalogStrategicRecommendation = v.StrategicRecommendation;
        copy.CatalogCapabilityDomainRole = v.CapabilityDomainRole;
        copy.CatalogCapabilityDifferentiation = v.CapabilityDifferentiation;
        copy.CatalogCapabilityStrategicImportance = v.CapabilityStrategicImportance;
        copy.CatalogDataClassification = v.DataClassification;
        copy.CatalogDataContainsPersonalData = v.DataContainsPersonalData;
        copy.CatalogDataGranularity = v.DataGranularity;
        copy.Title = v.Title;
        copy.Alias = v.Alias;
        copy.Description = v.Description;
        copy.CatalogPublisher = v.Publisher;
        copy.CatalogVersion = v.Number;
        copy.CatalogDeprecated = entry.Deprecated;
        copy.UpdatedAt = DateTime.UtcNow;
    }

    public async Task<CatalogResult> Adopt(Guid projectId, Adoption request, ProjectAccessResult access, Guid userId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(WriteIsolation, ct);
        var package = await db.Packages.Include(p => p.Project).SingleOrDefaultAsync(p => p.ProjectId == projectId && p.Id == request.PackageId, ct);
        if (package == null) return NotFound();
        if (!await permissions.CanEditPackageAsync(access, projectId, package.Id, ct)) return Forbid();
        var entry = await LockEntry(package.Project!.TenantId, request.EntryId, false).SingleOrDefaultAsync(ct);
        if (entry == null) return NotFound();
        var copy = await db.ModelElements.SingleOrDefaultAsync(e => e.ProjectId == projectId && e.CatalogEntryId == entry.Id, ct);
        var created = copy == null;
        if (copy == null)
        {
            if (entry.Deprecated || entry.ProjectId == projectId)
                return Conflict(new { message = "Für diesen Workspace ist keine neue Übernahme möglich." });
            copy = new ModelElement { Id = Guid.NewGuid(), ProjectId = projectId, PackageId = package.Id,
                CatalogTenantId = entry.TenantId, CatalogEntryId = entry.Id, ElementType = entry.ElementType };
            var version = await db.CatalogVersions.SingleAsync(v => v.EntryId == entry.Id && v.Number == entry.Version, ct);
            Apply(copy, entry, version);
            db.ModelElements.Add(copy);
        }
        ViewNode? node = null;
        var addedNode = false;
        if (request.ViewId is Guid viewId)
        {
            var view = await db.DiagramViews.SingleOrDefaultAsync(v => v.ProjectId == projectId && v.Id == viewId, ct);
            if (view == null) return NotFound();
            if (!await permissions.CanEditEntityContentAsync(access, projectId, view.PackageId, view.OwnerUserId, ct)) return Forbid();
            if (view.IsLocked) return Conflict(new { message = "Die View ist schreibgeschützt." });
            node = await db.ViewNodes.Where(n => n.ViewId == viewId && n.ElementId == copy.Id).OrderBy(n => n.Id).FirstOrDefaultAsync(ct);
            if (node == null)
            {
                var (width, height) = ViewsController.GetDefaultSizeForElementType(copy.ElementType);
                node = new ViewNode { Id = Guid.NewGuid(), ViewId = viewId, ElementId = copy.Id, X = request.X, Y = request.Y, Width = width, Height = height };
                db.ViewNodes.Add(node);
                view.UpdatedAt = DateTime.UtcNow;
                view.UpdatedByUserId = userId;
                addedNode = true;
            }
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (created)
        {
            await notifier.ElementCreatedAsync(projectId, copy.ToDto(), ct);
            await notifier.CatalogChangedAsync([entry.ProjectId], ct);
        }
        if (addedNode) await notifier.ViewNodeAddedAsync(projectId, node!.ToDto(), ct);
        if (node != null) return Ok(new { element = copy.ToDto(), node = node.ToDto() });
        return Ok(copy.ToDto());
    }

    public async Task<CatalogResult> Retire(Guid projectId, Guid elementId, ProjectAccessResult access, bool withdraw, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(WriteIsolation, ct);
        var entry = await LockEntry(db.ActiveTenantId!.Value, elementId, true).SingleOrDefaultAsync(e => e.ProjectId == projectId, ct);
        if (entry == null) return NotFound();
        var package = await db.ModelElements.Where(e => e.Id == elementId).Select(e => e.PackageId).SingleAsync(ct);
        if (!await permissions.CanEditPackageAsync(access, projectId, package, ct)) return Forbid();
        var copies = await db.ModelElements.Where(e => e.CatalogEntryId == entry.Id).ToListAsync(ct);
        if (withdraw)
        {
            if (copies.Count > 0) return Conflict(new { message = "Die Veröffentlichung wird noch verwendet." });
            db.CatalogEntries.Remove(entry);
        }
        else
        {
            entry.Deprecated = true;
            foreach (var copy in copies) copy.CatalogDeprecated = true;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await NotifyCatalogAsync(entry.TenantId, ct);
        foreach (var copy in copies) await notifier.ElementUpdatedAsync(copy.ProjectId, copy.ToDto(), ct);
        return NoContent();
    }

    public async Task<CatalogResult> Release(Guid projectId, Guid referenceId, ProjectAccessResult access, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(WriteIsolation, ct);
        var copy = await db.ModelElements.SingleOrDefaultAsync(e => e.ProjectId == projectId && e.Id == referenceId && e.CatalogEntryId != null, ct);
        if (copy == null) return NotFound();
        if (!await permissions.CanEditPackageAsync(access, projectId, copy.PackageId, ct)) return Forbid();
        var nodes = await db.ViewNodes.CountAsync(n => n.ElementId == referenceId, ct);
        var relationships = await db.ModelRelationships.CountAsync(r => r.SourceElementId == referenceId || r.TargetElementId == referenceId, ct);
        if (nodes + relationships > 0)
            return Conflict(new { message = $"Die Referenz wird verwendet. Darstellungen: {nodes}, Beziehungen: {relationships}.", nodes, relationships });
        await CommentCleanupHelper.DeleteForTargetsAsync(db, projectId, CommentTargetTypes.Element, [referenceId], ct);
        var publisherId = await db.CatalogEntries.Where(e => e.Id == copy.CatalogEntryId).Select(e => e.ProjectId).SingleAsync(ct);
        db.ModelElements.Remove(copy);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await notifier.ElementDeletedAsync(projectId, referenceId, ct);
        await notifier.CatalogChangedAsync([publisherId], ct);
        return NoContent();
    }
}
