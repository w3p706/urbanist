using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Data;

/// <summary>
/// Reference protection and cleanup for synchronization points when model elements are deleted or change type.
/// Plateau FKs are <c>Restrict</c>, so callers must check <see cref="FindBlockingPlateauReferenceAsync"/> first and
/// call <see cref="CleanupForDeletedElementsAsync"/> inside their transaction before deleting <c>ModelElements</c>.
/// </summary>
public static class SynchronizationPointCleanupHelper
{
    /// <summary>
    /// Returns a German conflict message if any of <paramref name="elementIds"/> is used as source/target plateau
    /// by a synchronization point whose Implementation Event is NOT deleted in the same operation, otherwise null.
    /// </summary>
    public static async Task<string?> FindBlockingPlateauReferenceAsync(
        EaToolDbContext db,
        Guid projectId,
        IReadOnlyCollection<Guid> elementIds,
        CancellationToken ct)
    {
        if (elementIds.Count == 0)
        {
            return null;
        }

        var blocking = await db.SynchronizationPoints
            .AsNoTracking()
            .Where(s => s.ProjectId == projectId &&
                        !elementIds.Contains(s.ElementId) &&
                        (elementIds.Contains(s.SourcePlateauElementId) || elementIds.Contains(s.TargetPlateauElementId)))
            .Select(s => s.Element!.Title)
            .Take(5)
            .ToListAsync(ct);

        return blocking.Count == 0
            ? null
            : $"Das Plateau wird von Synchronisationspunkten als Ausgangs- oder Zielplateau verwendet ({string.Join(", ", blocking.Select(t => $"„{t}“"))}) und kann daher nicht gelöscht werden. Bitte zuerst den Plateauwechsel anpassen oder die Kennzeichnung aufheben.";
    }

    /// <summary>
    /// Clears deliverable references and removes synchronization points (incl. criteria) owned by or pointing at the deleted elements.
    /// Returns the element IDs of Implementation Events whose synchronization point was removed.
    /// </summary>
    public static async Task<IReadOnlyList<(Guid Id, Guid ElementId)>> CleanupForDeletedElementsAsync(
        EaToolDbContext db,
        Guid projectId,
        IReadOnlyCollection<Guid> elementIds,
        CancellationToken ct)
    {
        if (elementIds.Count == 0)
        {
            return Array.Empty<(Guid, Guid)>();
        }

        await db.SynchronizationPointCriteria
            .Where(c => c.ProjectId == projectId &&
                        c.DeliverableElementId != null &&
                        elementIds.Contains(c.DeliverableElementId.Value))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.DeliverableElementId, (Guid?)null), ct);

        var removed = await db.SynchronizationPoints
            .Where(s => s.ProjectId == projectId &&
                        (elementIds.Contains(s.ElementId) ||
                         elementIds.Contains(s.SourcePlateauElementId) ||
                         elementIds.Contains(s.TargetPlateauElementId)))
            .Select(s => new { s.Id, s.ElementId })
            .ToListAsync(ct);

        if (removed.Count > 0)
        {
            var ids = removed.Select(r => r.Id).ToList();
            await db.SynchronizationPointCriteria.Where(c => ids.Contains(c.SynchronizationPointId)).ExecuteDeleteAsync(ct);
            await db.SynchronizationPoints.Where(s => ids.Contains(s.Id)).ExecuteDeleteAsync(ct);
        }

        return removed.Select(r => (r.Id, r.ElementId)).ToList();
    }

    public static async Task DeleteForProjectAsync(EaToolDbContext db, Guid projectId, CancellationToken ct)
    {
        await db.SynchronizationPointCriteria.Where(c => c.ProjectId == projectId).ExecuteDeleteAsync(ct);
        await db.SynchronizationPoints.Where(s => s.ProjectId == projectId).ExecuteDeleteAsync(ct);
    }

    /// <summary>
    /// Validates an element type change. Returns a German error message when the change would break a synchronization point reference.
    /// </summary>
    public static async Task<string?> ValidateTypeChangeAsync(
        EaToolDbContext db,
        Guid projectId,
        Guid elementId,
        string currentType,
        string newType,
        CancellationToken ct)
    {
        if (string.Equals(currentType, newType, StringComparison.Ordinal))
        {
            return null;
        }

        if (currentType == ElementTypes.ArchiMateImplementationEvent &&
            await db.SynchronizationPoints.AnyAsync(s => s.ProjectId == projectId && s.ElementId == elementId, ct))
        {
            return "Der Elementtyp kann nicht geändert werden, solange an diesem Implementation Event ein Synchronisationspunkt erfasst ist. Bitte zuerst die Kennzeichnung aufheben.";
        }

        if (currentType == ElementTypes.ArchiMatePlateau &&
            await db.SynchronizationPoints.AnyAsync(s => s.ProjectId == projectId &&
                                                         (s.SourcePlateauElementId == elementId || s.TargetPlateauElementId == elementId), ct))
        {
            return "Der Elementtyp kann nicht geändert werden, solange dieses Plateau als Ausgangs- oder Zielplateau eines Synchronisationspunkts verwendet wird.";
        }

        return null;
    }

    /// <summary>Clears deliverable references after a Deliverable changed its type. Returns the affected synchronization point element IDs.</summary>
    public static async Task<IReadOnlyList<Guid>> ClearDeliverableReferencesAsync(
        EaToolDbContext db,
        Guid projectId,
        Guid deliverableElementId,
        CancellationToken ct)
    {
        var affected = await db.SynchronizationPointCriteria
            .Where(c => c.ProjectId == projectId && c.DeliverableElementId == deliverableElementId)
            .Select(c => c.SynchronizationPoint!.ElementId)
            .Distinct()
            .ToListAsync(ct);

        if (affected.Count > 0)
        {
            await db.SynchronizationPointCriteria
                .Where(c => c.ProjectId == projectId && c.DeliverableElementId == deliverableElementId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.DeliverableElementId, (Guid?)null), ct);
        }

        return affected;
    }
}
