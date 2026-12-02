using System.ComponentModel;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using EaTool.Api.Services.Governance;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Ai;

public sealed partial class AiModelChatTools
{
    private SynchronizationPointService ResolveSynchronizationPointService() =>
        new(_db, ResolveAccessService(), new OwnershipService(_db), _notifier, _timeProvider);

    private static object ToSynchronizationPointPayload(SynchronizationPointDto s) => new
    {
        s.Id,
        implementationEventId = s.ElementId,
        implementationEventTitle = s.ElementTitle,
        sourcePlateauElementId = s.SourcePlateauElementId,
        sourcePlateauTitle = s.SourcePlateauTitle,
        targetPlateauElementId = s.TargetPlateauElementId,
        targetPlateauTitle = s.TargetPlateauTitle,
        targetDate = s.TargetDate?.ToString("yyyy-MM-dd"),
        approver = s.ApproverUserDisplayName ?? (string.IsNullOrEmpty(s.ApproverName) ? null : s.ApproverName),
        s.ApproverUserId,
        fulfilledCriteria = s.Criteria.Count(c => c.IsFulfilled),
        totalCriteria = s.Criteria.Count,
        criteria = s.Criteria.Select(c => new
        {
            c.Id,
            c.Condition,
            responsible = c.ResponsibleTeamName ?? c.ResponsibleUserDisplayName ?? (string.IsNullOrEmpty(c.ResponsibleName) ? null : c.ResponsibleName),
            c.ResponsibleTeamId,
            c.ResponsibleUserId,
            c.DeliverableElementId,
            c.DeliverableTitle,
            c.AcceptanceNote,
            c.IsFulfilled,
            c.ConfirmedAt,
            c.ConfirmedByDisplayName
        }),
        s.UpdatedAt,
        s.UpdatedByDisplayName
    };

    /// <summary>Resolves an element by UUID or exact title/alias, restricted to <paramref name="elementType"/>.</summary>
    private async Task<(ModelElement? Element, string? Error)> ResolveTypedElementAsync(
        string? input,
        string elementType,
        string label,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return (null, $"{label} muss angegeben werden (UUID oder Titel).");
        }

        var trimmed = input.Trim();
        if (Guid.TryParse(trimmed, out var gid))
        {
            var byId = await _db.ModelElements.AsNoTracking()
                .SingleOrDefaultAsync(e => e.Id == gid && e.ProjectId == _projectId, ct);
            if (byId is null)
            {
                return (null, $"{label} '{trimmed}' wurde im Workspace nicht gefunden.");
            }
            return byId.ElementType == elementType
                ? (byId, null)
                : (null, $"„{byId.Title}“ ist kein {elementType}.");
        }

        var candidates = await _db.ModelElements.AsNoTracking()
            .Where(e => e.ProjectId == _projectId && e.ElementType == elementType)
            .ToListAsync(ct);
        var matches = candidates.Where(e => string.Equals(e.Title, trimmed, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
        {
            matches = candidates.Where(e => !string.IsNullOrWhiteSpace(e.Alias) &&
                                            string.Equals(e.Alias, trimmed, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        return matches.Count switch
        {
            1 => (matches[0], null),
            0 => (null, $"{label} „{trimmed}“ ({elementType}) wurde im Workspace nicht gefunden."),
            _ => (null, $"{label} „{trimmed}“ ist mehrdeutig ({matches.Count} Treffer). Bitte die UUID verwenden.")
        };
    }

    private object SyncPointToolResult(string toolName, SyncPointResult result, string summary, ModelElement element)
    {
        if (!result.Success)
        {
            return ToolError(toolName, "edit", result.Error ?? "Aktion fehlgeschlagen.");
        }

        RecordCall(toolName, "edit", summary, true, targetType: "Element", targetId: element.Id, targetLabel: element.Title);
        return result.Value is null
            ? new { success = true, implementationEventId = element.Id, removed = true }
            : new { success = true, synchronizationPoint = ToSynchronizationPointPayload(result.Value) };
    }

    // =========================================================================
    // READ
    // =========================================================================

    private async Task<object> GetSynchronizationPointsAsync(
        [Description("Optional: Implementation Event (UUID, Titel oder Alias), um nur dessen Synchronisationspunkt zu laden.")] string? implementationEvent = null,
        [Description("Optional: Plateau (UUID, Titel oder Alias) – liefert nur Synchronisationspunkte mit diesem Ausgangs- oder Zielplateau.")] string? plateau = null,
        [Description("true, um nur Synchronisationspunkte mit mindestens einem offenen Abnahmekriterium zu liefern.")] bool onlyOpenCriteria = false,
        CancellationToken ct = default)
    {
        const string toolName = "get_synchronization_points";
        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        if (!access.CanRead)
        {
            return ToolError(toolName, "read", "Kein Lesezugriff auf den Workspace.");
        }

        var all = await ResolveSynchronizationPointService().GetForProjectAsync(_projectId, ct);
        IEnumerable<SynchronizationPointDto> items = all;

        if (!string.IsNullOrWhiteSpace(implementationEvent))
        {
            var (ev, error) = await ResolveTypedElementAsync(implementationEvent, ElementTypes.ArchiMateImplementationEvent, "Implementation Event", ct);
            if (ev is null)
            {
                return ToolError(toolName, "read", error!);
            }
            items = items.Where(s => s.ElementId == ev.Id);
        }

        if (!string.IsNullOrWhiteSpace(plateau))
        {
            var (pl, error) = await ResolveTypedElementAsync(plateau, ElementTypes.ArchiMatePlateau, "Plateau", ct);
            if (pl is null)
            {
                return ToolError(toolName, "read", error!);
            }
            items = items.Where(s => s.SourcePlateauElementId == pl.Id || s.TargetPlateauElementId == pl.Id);
        }

        if (onlyOpenCriteria)
        {
            items = items.Where(s => s.Criteria.Any(c => !c.IsFulfilled));
        }

        var list = items.ToList();
        var options = await _db.ModelElements.AsNoTracking()
            .Where(e => e.ProjectId == _projectId &&
                        (e.ElementType == ElementTypes.ArchiMatePlateau ||
                         e.ElementType == ElementTypes.ArchiMateDeliverable ||
                         e.ElementType == ElementTypes.ArchiMateImplementationEvent))
            .Select(e => new { e.Id, e.Title, e.ElementType })
            .ToListAsync(ct);
        var markedEventIds = all.Select(s => s.ElementId).ToHashSet();

        RecordCall(toolName, "read", $"Synchronisationspunkte geladen ({list.Count})", true);

        return new
        {
            synchronizationPoints = list.Select(ToSynchronizationPointPayload),
            availablePlateaus = options.Where(o => o.ElementType == ElementTypes.ArchiMatePlateau).OrderBy(o => o.Title).Select(o => new { o.Id, o.Title }),
            availableDeliverables = options.Where(o => o.ElementType == ElementTypes.ArchiMateDeliverable).OrderBy(o => o.Title).Select(o => new { o.Id, o.Title }),
            unmarkedImplementationEvents = options
                .Where(o => o.ElementType == ElementTypes.ArchiMateImplementationEvent && !markedEventIds.Contains(o.Id))
                .OrderBy(o => o.Title)
                .Select(o => new { o.Id, o.Title })
        };
    }

    // =========================================================================
    // WRITE
    // =========================================================================

    private async Task<object> UpsertSynchronizationPointAsync(
        [Description("Implementation Event (UUID, Titel oder Alias), das als Synchronisationspunkt gekennzeichnet bzw. aktualisiert wird.")] string implementationEvent,
        [Description("Ausgangsplateau (UUID, Titel oder Alias eines ArchiMate_Plateau). Pflicht beim erstmaligen Kennzeichnen, sonst optional.")] string? sourcePlateau = null,
        [Description("Zielplateau (UUID, Titel oder Alias eines ArchiMate_Plateau, ungleich Ausgangsplateau). Pflicht beim erstmaligen Kennzeichnen, sonst optional.")] string? targetPlateau = null,
        [Description("Optional: Solltermin im Format YYYY-MM-DD oder 'CLEAR' zum Entfernen.")] string? targetDate = null,
        [Description("Optional: abnahmeverantwortliche Person als aktives Workspace-Mitglied (UUID, E-Mail oder Anzeigename) oder 'CLEAR' zum Entfernen.")] string? approverUserId = null,
        [Description("Optional: abnahmeverantwortliche Person als Freitextname (ersetzt eine Mitglied-Zuordnung) oder 'CLEAR'.")] string? approverName = null,
        [Description("Optional: neuer Titel des Implementation Event.")] string? title = null,
        CancellationToken ct = default)
    {
        const string toolName = "upsert_synchronization_point";
        if (!_allowModelMutations)
        {
            return ToolError(toolName, "edit", "Synchronisationspunkte pflegen ist im aktuellen Modus oder für diese Rolle nicht erlaubt.");
        }

        var (ev, evError) = await ResolveTypedElementAsync(implementationEvent, ElementTypes.ArchiMateImplementationEvent, "Implementation Event", ct);
        if (ev is null)
        {
            return ToolError(toolName, "edit", evError!);
        }

        var service = ResolveSynchronizationPointService();
        var existing = await service.GetForElementAsync(_projectId, ev.Id, ct);

        Guid sourceId;
        if (!string.IsNullOrWhiteSpace(sourcePlateau))
        {
            var (pl, err) = await ResolveTypedElementAsync(sourcePlateau, ElementTypes.ArchiMatePlateau, "Ausgangsplateau", ct);
            if (pl is null) return ToolError(toolName, "edit", err!);
            sourceId = pl.Id;
        }
        else if (existing is not null)
        {
            sourceId = existing.SourcePlateauElementId;
        }
        else
        {
            return ToolError(toolName, "edit", "Beim erstmaligen Kennzeichnen ist das Ausgangsplateau (sourcePlateau) Pflicht.");
        }

        Guid targetId;
        if (!string.IsNullOrWhiteSpace(targetPlateau))
        {
            var (pl, err) = await ResolveTypedElementAsync(targetPlateau, ElementTypes.ArchiMatePlateau, "Zielplateau", ct);
            if (pl is null) return ToolError(toolName, "edit", err!);
            targetId = pl.Id;
        }
        else if (existing is not null)
        {
            targetId = existing.TargetPlateauElementId;
        }
        else
        {
            return ToolError(toolName, "edit", "Beim erstmaligen Kennzeichnen ist das Zielplateau (targetPlateau) Pflicht.");
        }

        string? newTargetDate = existing?.TargetDate?.ToString("yyyy-MM-dd");
        if (!string.IsNullOrWhiteSpace(targetDate))
        {
            newTargetDate = string.Equals(targetDate.Trim(), "CLEAR", StringComparison.OrdinalIgnoreCase) ? null : targetDate.Trim();
        }

        var newApproverUserId = existing?.ApproverUserId;
        var newApproverName = existing?.ApproverName;
        if (!string.IsNullOrWhiteSpace(approverUserId))
        {
            var (resolved, clear, error) = await ResolveOwnerInputAsync(approverUserId, ct);
            if (error is not null)
            {
                return ToolError(toolName, "edit", error.Replace("Owner", "abnahmeverantwortliche Person"));
            }
            newApproverUserId = clear ? null : resolved;
            newApproverName = null;
        }
        if (!string.IsNullOrWhiteSpace(approverName))
        {
            var clear = string.Equals(approverName.Trim(), "CLEAR", StringComparison.OrdinalIgnoreCase);
            newApproverName = clear ? null : approverName.Trim();
            newApproverUserId = null;
        }

        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var result = await service.UpsertAsync(
            _projectId,
            ev.Id,
            new UpsertSynchronizationPointRequest(sourceId, targetId, newTargetDate, newApproverUserId, newApproverName, title),
            access,
            ct);

        var summary = result.Value is null
            ? string.Empty
            : $"Synchronisationspunkt „{result.Value.ElementTitle}“ {(existing is null ? "gekennzeichnet" : "aktualisiert")} ({result.Value.SourcePlateauTitle} → {result.Value.TargetPlateauTitle})";
        return SyncPointToolResult(toolName, result, summary, ev);
    }

    private async Task<object> RemoveSynchronizationPointAsync(
        [Description("Implementation Event (UUID, Titel oder Alias), dessen Kennzeichnung als Synchronisationspunkt inkl. aller Abnahmekriterien aufgehoben wird. Das Element selbst bleibt erhalten.")] string implementationEvent,
        CancellationToken ct = default)
    {
        const string toolName = "remove_synchronization_point";
        if (!_allowModelMutations)
        {
            return ToolError(toolName, "edit", "Synchronisationspunkte pflegen ist im aktuellen Modus oder für diese Rolle nicht erlaubt.");
        }

        var (ev, evError) = await ResolveTypedElementAsync(implementationEvent, ElementTypes.ArchiMateImplementationEvent, "Implementation Event", ct);
        if (ev is null)
        {
            return ToolError(toolName, "edit", evError!);
        }

        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var result = await ResolveSynchronizationPointService().DeleteAsync(_projectId, ev.Id, access, ct);
        return SyncPointToolResult(toolName, result, $"Kennzeichnung als Synchronisationspunkt an „{ev.Title}“ aufgehoben", ev);
    }

    private async Task<object> ManageSynchronizationCriterionAsync(
        [Description("Implementation Event (UUID, Titel oder Alias) des Synchronisationspunkts.")] string implementationEvent,
        [Description("Aktion: 'create', 'update', 'confirm' (als erfüllt markieren), 'reopen' (wieder öffnen) oder 'delete'.")] string action,
        [Description("UUID des Abnahmekriteriums (Pflicht für update/confirm/reopen/delete).")] string? criterionId = null,
        [Description("Prüfbare Bedingung (Pflicht bei create).")] string? condition = null,
        [Description("Optional: zuständiges Team (UUID oder Name eines am Workspace beteiligten Teams) oder 'CLEAR'.")] string? responsibleTeam = null,
        [Description("Optional: zuständige Person als aktives Workspace-Mitglied (UUID, E-Mail oder Anzeigename) oder 'CLEAR'.")] string? responsibleUser = null,
        [Description("Optional: Verantwortung als Freitext oder 'CLEAR'.")] string? responsibleName = null,
        [Description("Optional: Verweis auf ein ArchiMate_Deliverable (UUID, Titel oder Alias) oder 'CLEAR'.")] string? deliverable = null,
        [Description("Optional: Abnahmenotiz (bei confirm wird sie mitgespeichert) oder 'CLEAR'.")] string? acceptanceNote = null,
        CancellationToken ct = default)
    {
        const string toolName = "manage_synchronization_criterion";
        if (!_allowModelMutations)
        {
            return ToolError(toolName, "edit", "Abnahmekriterien pflegen ist im aktuellen Modus oder für diese Rolle nicht erlaubt.");
        }

        var (ev, evError) = await ResolveTypedElementAsync(implementationEvent, ElementTypes.ArchiMateImplementationEvent, "Implementation Event", ct);
        if (ev is null)
        {
            return ToolError(toolName, "edit", evError!);
        }

        var normalizedAction = (action ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedAction is not ("create" or "update" or "confirm" or "reopen" or "delete"))
        {
            return ToolError(toolName, "edit", $"Ungültige Aktion '{action}'. Erlaubt: create, update, confirm, reopen, delete.");
        }

        Guid parsedCriterionId = Guid.Empty;
        if (normalizedAction != "create" && !Guid.TryParse(criterionId?.Trim(), out parsedCriterionId))
        {
            return ToolError(toolName, "edit", "Für diese Aktion ist eine gültige criterionId (UUID) erforderlich.");
        }

        static bool IsClear(string? v) => string.Equals(v?.Trim(), "CLEAR", StringComparison.OrdinalIgnoreCase);

        // Responsibility resolution (team, member or free text are mutually exclusive)
        var responsibilitySpecified = !string.IsNullOrWhiteSpace(responsibleTeam) ||
                                      !string.IsNullOrWhiteSpace(responsibleUser) ||
                                      !string.IsNullOrWhiteSpace(responsibleName);
        Guid? teamId = null;
        Guid? userId = null;
        string? freeText = null;
        if (!string.IsNullOrWhiteSpace(responsibleTeam) && !IsClear(responsibleTeam))
        {
            var teams = await ResolveParticipatingTeamsAsync(ct);
            var needle = responsibleTeam.Trim();
            var match = Guid.TryParse(needle, out var tg)
                ? teams.FirstOrDefault(t => t.Id == tg)
                : teams.FirstOrDefault(t => string.Equals(t.Name, needle, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                return ToolError(toolName, "edit", $"Team „{needle}“ ist nicht am Workspace beteiligt.");
            }
            teamId = match.Id;
        }
        if (!string.IsNullOrWhiteSpace(responsibleUser) && !IsClear(responsibleUser))
        {
            var (resolved, _, error) = await ResolveOwnerInputAsync(responsibleUser, ct);
            if (error is not null || !resolved.HasValue)
            {
                return ToolError(toolName, "edit", (error ?? "Person nicht gefunden.").Replace("Owner", "zuständige Person"));
            }
            userId = resolved;
        }
        if (!string.IsNullOrWhiteSpace(responsibleName) && !IsClear(responsibleName))
        {
            freeText = responsibleName.Trim();
        }

        Guid? deliverableId = null;
        var deliverableSpecified = !string.IsNullOrWhiteSpace(deliverable);
        if (deliverableSpecified && !IsClear(deliverable))
        {
            var (dl, err) = await ResolveTypedElementAsync(deliverable, ElementTypes.ArchiMateDeliverable, "Deliverable", ct);
            if (dl is null) return ToolError(toolName, "edit", err!);
            deliverableId = dl.Id;
        }

        string? note = acceptanceNote is null ? null : (IsClear(acceptanceNote) ? string.Empty : acceptanceNote);

        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var service = ResolveSynchronizationPointService();
        SyncPointResult result;
        string summary;
        switch (normalizedAction)
        {
            case "create":
                result = await service.AddCriterionAsync(
                    _projectId,
                    ev.Id,
                    new CreateSynchronizationPointCriterionRequest(condition ?? string.Empty, teamId, userId, freeText, deliverableId, note),
                    access,
                    ct);
                summary = $"Abnahmekriterium „{condition?.Trim()}“ an „{ev.Title}“ erfasst";
                break;
            case "update":
                var patch = new PatchSynchronizationPointCriterionRequest { Condition = condition };
                if (responsibilitySpecified)
                {
                    patch.ResponsibleTeamIdSpecified = true;
                    patch.ResponsibleTeamId = teamId;
                    patch.ResponsibleUserIdSpecified = true;
                    patch.ResponsibleUserId = userId;
                    patch.ResponsibleNameSpecified = true;
                    patch.ResponsibleName = freeText;
                }
                if (deliverableSpecified)
                {
                    patch.DeliverableElementIdSpecified = true;
                    patch.DeliverableElementId = deliverableId;
                }
                if (note is not null)
                {
                    patch.AcceptanceNoteSpecified = true;
                    patch.AcceptanceNote = note;
                }
                result = await service.PatchCriterionAsync(_projectId, ev.Id, parsedCriterionId, patch, access, ct);
                summary = $"Abnahmekriterium an „{ev.Title}“ aktualisiert";
                break;
            case "confirm":
            case "reopen":
                var fulfilled = normalizedAction == "confirm";
                result = await service.ConfirmCriterionAsync(
                    _projectId,
                    ev.Id,
                    parsedCriterionId,
                    new ConfirmSynchronizationPointCriterionRequest(fulfilled, note),
                    access,
                    ct);
                summary = fulfilled
                    ? $"Abnahmekriterium an „{ev.Title}“ als erfüllt bestätigt"
                    : $"Abnahmekriterium an „{ev.Title}“ wieder geöffnet";
                break;
            default:
                result = await service.DeleteCriterionAsync(_projectId, ev.Id, parsedCriterionId, access, ct);
                summary = $"Abnahmekriterium an „{ev.Title}“ entfernt";
                break;
        }

        return SyncPointToolResult(toolName, result, summary, ev);
    }

    private async Task<IReadOnlyList<ProjectTeamOptionDto>> ResolveParticipatingTeamsAsync(CancellationToken ct)
    {
        var teamIds = await ResolveAccessService().GetParticipatingTeamIdsAsync(_projectId, ct);
        return await _db.Teams.AsNoTracking()
            .Where(t => teamIds.Contains(t.Id))
            .Select(t => new ProjectTeamOptionDto(t.Id, t.Name))
            .ToListAsync(ct);
    }
}
