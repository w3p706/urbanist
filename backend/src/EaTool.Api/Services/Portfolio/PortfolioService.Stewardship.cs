using System.Globalization;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using EaTool.Api.Services.Analysis;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Portfolio;

public sealed partial class PortfolioService
{
    public static bool TryParseIsoDate(string? raw, string fieldLabel, out DateOnly? parsed, out string? error)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            parsed = null;
            error = null;
            return true;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length == 10 &&
            DateOnly.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
        {
            parsed = value;
            error = null;
            return true;
        }

        parsed = null;
        error = $"{fieldLabel} muss im Format YYYY-MM-DD angegeben werden (z. B. 2027-12-31).";
        return false;
    }

    public static string FormatTechnologyStandardStatusLabel(string? status) =>
        status switch
        {
            TechnologyStandardStatuses.Approved => "Freigegeben",
            TechnologyStandardStatuses.Trial => "Erprobung",
            TechnologyStandardStatuses.Restricted => "Eingeschränkt",
            TechnologyStandardStatuses.Retired => "Ausgemustert",
            _ => "Unbekannt"
        };

    public static string FormatTargetStatusLabel(string? status) =>
        status switch
        {
            PortfolioTargetStatuses.InTarget => "Im Zielbild",
            PortfolioTargetStatuses.Transition => "Übergang",
            PortfolioTargetStatuses.OutOfTarget => "Ausserhalb",
            _ => "Nicht zugeordnet"
        };

    public async Task<PortfolioServiceResult<PortfolioOverviewDto>> UpdateActivePlateauAsync(
        Guid projectId,
        Guid userId,
        string userDisplayName,
        UpdateActivePlateauRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        if (!access.IsProjectOwnerEditor)
        {
            return PortfolioServiceResult<PortfolioOverviewDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten dürfen das aktive Zielbild-Plateau wählen.");
        }

        if (request.Justification is { Length: > 2000 })
        {
            return PortfolioServiceResult<PortfolioOverviewDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Begründung darf maximal 2000 Zeichen lang sein.");
        }

        string? nextPlateauTitle = null;
        if (request.PlateauElementId.HasValue)
        {
            var err = await ValidatePlateauReferenceAsync(projectId, request.PlateauElementId.Value, ct);
            if (err is not null)
            {
                return PortfolioServiceResult<PortfolioOverviewDto>.Fail(StatusCodes.Status400BadRequest, err);
            }

            nextPlateauTitle = await _db.AuthoredElements
                .AsNoTracking()
                .Where(e => e.Id == request.PlateauElementId.Value && e.ProjectId == projectId)
                .Select(e => e.Title)
                .SingleOrDefaultAsync(ct);
        }

        var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
        var prevPlateauId = config.ActivePlateauElementId;
        var prevPlateauTitle = prevPlateauId.HasValue
            ? (config.ActivePlateauElement?.Title ?? await _db.AuthoredElements
                .AsNoTracking()
                .Where(e => e.Id == prevPlateauId.Value && e.ProjectId == projectId)
                .Select(e => e.Title)
                .SingleOrDefaultAsync(ct))
            : null;

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        config.ActivePlateauElementId = request.PlateauElementId;
        config.UpdatedAt = now;
        config.UpdatedByUserId = userId;

        if (prevPlateauId != request.PlateauElementId)
        {
            var prevLabel = string.IsNullOrWhiteSpace(prevPlateauTitle) ? "Kein Plateau" : prevPlateauTitle;
            var nextLabel = string.IsNullOrWhiteSpace(nextPlateauTitle) ? "Kein Plateau" : nextPlateauTitle;

            _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = request.PlateauElementId,
                ElementTitleSnapshot = "Aktives Zielbild-Plateau",
                ChangeType = PortfolioHistoryChangeTypes.ActivePlateauUpdated,
                ChangedAt = now,
                ChangedByUserId = userId,
                ChangedByDisplayName = userDisplayName,
                Summary = $"Aktives Zielbild-Plateau geändert: {prevLabel} -> {nextLabel}",
                PreviousValueJson = JsonSerializer.Serialize(new
                {
                    activePlateauElementId = prevPlateauId,
                    activePlateauTitle = prevPlateauTitle
                }, SnapshotJsonOptions),
                NewValueJson = JsonSerializer.Serialize(new
                {
                    activePlateauElementId = request.PlateauElementId,
                    activePlateauTitle = nextPlateauTitle
                }, SnapshotJsonOptions),
                Justification = string.IsNullOrWhiteSpace(request.Justification) ? null : request.Justification.Trim()
            });
        }

        await _db.SaveChangesAsync(ct);

        var overview = await BuildOverviewAsync(projectId, config, criteria, access, ct, userDisplayName);
        await _notifier.PortfolioConfigUpdatedAsync(
            projectId,
            new PortfolioConfigUpdatedEventDto(projectId, overview.Config),
            ct);

        return PortfolioServiceResult<PortfolioOverviewDto>.Ok(overview);
    }

    public async Task<PortfolioServiceResult<ApplicationPortfolioItemDto>> SetApplicationPlateauStatusAsync(
        Guid projectId,
        Guid elementId,
        Guid plateauElementId,
        Guid userId,
        string userDisplayName,
        SetApplicationPlateauStatusRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var element = await _db.AuthoredElements
            .AsNoTracking()
            .SingleOrDefaultAsync(e => e.Id == elementId && e.ProjectId == projectId, ct);

        if (element is null)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status404NotFound,
                "Applikation wurde im Workspace nicht gefunden.");
        }

        if (!string.Equals(element.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Zielbildstatus kann nur für Elemente vom Typ ArchiMate Application Component gepflegt werden.");
        }

        if (!await _accessService.CanEditEntityContentAsync(access, projectId, element.PackageId, element.OwnerUserId, ct))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Keine Schreibberechtigung für das Abteilungs-Package dieser Applikation.");
        }

        var plateau = await _db.AuthoredElements
            .AsNoTracking()
            .SingleOrDefaultAsync(e => e.Id == plateauElementId && e.ProjectId == projectId, ct);

        if (plateau is null)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Das gewählte Plateau wurde in diesem Workspace nicht gefunden.");
        }

        if (!string.Equals(plateau.ElementType, ElementTypes.ArchiMatePlateau, StringComparison.Ordinal))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Zielbildstatus darf nur auf ein Element vom Typ ArchiMate Plateau verweisen.");
        }

        string? normalizedStatus = string.IsNullOrWhiteSpace(request.TargetStatus)
            ? null
            : request.TargetStatus.Trim();

        if (normalizedStatus is not null && !PortfolioTargetStatuses.IsValid(normalizedStatus))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                $"Ungültiger Zielbildstatus '{normalizedStatus}'. Erlaubt: InTarget, Transition, OutOfTarget.");
        }

        if (request.Justification is { Length: > 2000 })
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Begründung darf maximal 2000 Zeichen lang sein.");
        }

        var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var existing = await _db.ApplicationPlateauStatuses
            .SingleOrDefaultAsync(
                s => s.ProjectId == projectId && s.ElementId == elementId && s.PlateauElementId == plateauElementId,
                ct);

        var prevStatus = existing?.TargetStatus;

        if (normalizedStatus is null)
        {
            if (existing is not null)
            {
                _db.ApplicationPlateauStatuses.Remove(existing);
            }
        }
        else if (existing is null)
        {
            _db.ApplicationPlateauStatuses.Add(new ApplicationPlateauStatus
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = elementId,
                PlateauElementId = plateauElementId,
                TargetStatus = normalizedStatus,
                UpdatedAt = now,
                UpdatedByUserId = userId
            });
        }
        else
        {
            existing.TargetStatus = normalizedStatus;
            existing.UpdatedAt = now;
            existing.UpdatedByUserId = userId;
        }

        if (!string.Equals(prevStatus, normalizedStatus, StringComparison.Ordinal))
        {
            _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = elementId,
                ElementTitleSnapshot = element.Title,
                ChangeType = PortfolioHistoryChangeTypes.TargetStatusUpdated,
                ChangedAt = now,
                ChangedByUserId = userId,
                ChangedByDisplayName = userDisplayName,
                Summary = $"Zielbildstatus ({plateau.Title}): {FormatTargetStatusLabel(prevStatus)} -> {FormatTargetStatusLabel(normalizedStatus)}",
                PreviousValueJson = JsonSerializer.Serialize(new
                {
                    plateauElementId,
                    plateauTitle = plateau.Title,
                    targetStatus = prevStatus
                }, SnapshotJsonOptions),
                NewValueJson = JsonSerializer.Serialize(new
                {
                    plateauElementId,
                    plateauTitle = plateau.Title,
                    targetStatus = normalizedStatus
                }, SnapshotJsonOptions),
                Justification = string.IsNullOrWhiteSpace(request.Justification) ? null : request.Justification.Trim()
            });
        }

        await _db.SaveChangesAsync(ct);

        var assessment = await LoadAssessmentAsync(projectId, elementId, ct);
        var itemDto = await BuildSingleItemAsync(projectId, element, assessment, config, criteria, access, userDisplayName, ct);
        await _notifier.PortfolioAssessmentUpdatedAsync(
            projectId,
            new PortfolioAssessmentUpdatedEventDto(projectId, itemDto),
            ct);

        return PortfolioServiceResult<ApplicationPortfolioItemDto>.Ok(itemDto);
    }

    public async Task<PortfolioServiceResult<ApplicationPortfolioItemDto>> CreateApplicationExceptionAsync(
        Guid projectId,
        Guid elementId,
        Guid userId,
        string userDisplayName,
        CreateApplicationExceptionRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var element = await _db.AuthoredElements
            .AsNoTracking()
            .SingleOrDefaultAsync(e => e.Id == elementId && e.ProjectId == projectId, ct);

        if (element is null)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status404NotFound,
                "Applikation wurde im Workspace nicht gefunden.");
        }

        if (!string.Equals(element.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Ausnahmen können nur für Elemente vom Typ ArchiMate Application Component erfasst werden.");
        }

        if (!await _accessService.CanEditEntityContentAsync(access, projectId, element.PackageId, element.OwnerUserId, ct))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Keine Schreibberechtigung für das Abteilungs-Package dieser Applikation.");
        }

        var title = (request.Title ?? string.Empty).Trim();
        if (title.Length == 0 || title.Length > 200)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Der Titel der Ausnahme muss zwischen 1 und 200 Zeichen lang sein.");
        }

        var rationale = (request.Rationale ?? string.Empty).Trim();
        if (rationale.Length == 0 || rationale.Length > 2000)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Begründung der Ausnahme muss zwischen 1 und 2000 Zeichen lang sein.");
        }

        if (!TryParseIsoDate(request.ExpiresAt, "Ablaufdatum", out var parsedExpires, out var expError))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, expError!);
        }

        if (!TryParseIsoDate(request.ClosedAt, "Abschlussdatum", out var parsedClosed, out var closedError))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, closedError!);
        }

        if (request.Justification is { Length: > 2000 })
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Änderungsnotiz darf maximal 2000 Zeichen lang sein.");
        }

        string? linkedTitle = null;
        if (request.LinkedElementId.HasValue)
        {
            var (linkErr, resolvedTitle) = await ValidateExceptionLinkedElementAsync(projectId, request.LinkedElementId.Value, ct);
            if (linkErr is not null)
            {
                return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, linkErr);
            }
            linkedTitle = resolvedTitle;
        }

        var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var record = new ApplicationExceptionRecord
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            ElementId = elementId,
            Title = title,
            Rationale = rationale,
            ExpiresAt = parsedExpires,
            LinkedElementId = request.LinkedElementId,
            ClosedAt = parsedClosed,
            CreatedAt = now,
            CreatedByUserId = userId,
            UpdatedAt = now,
            UpdatedByUserId = userId
        };

        _db.ApplicationExceptions.Add(record);
        _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            ElementId = elementId,
            ElementTitleSnapshot = element.Title,
            ChangeType = PortfolioHistoryChangeTypes.ExceptionCreated,
            ChangedAt = now,
            ChangedByUserId = userId,
            ChangedByDisplayName = userDisplayName,
            Summary = $"Ausnahme erfasst: «{title}»",
            PreviousValueJson = "{}",
            NewValueJson = JsonSerializer.Serialize(new
            {
                exceptionId = record.Id,
                title = record.Title,
                rationale = record.Rationale,
                expiresAt = record.ExpiresAt,
                linkedElementId = record.LinkedElementId,
                linkedElementTitle = linkedTitle,
                closedAt = record.ClosedAt
            }, SnapshotJsonOptions),
            Justification = string.IsNullOrWhiteSpace(request.Justification) ? rationale : request.Justification.Trim()
        });

        await _db.SaveChangesAsync(ct);

        var assessment = await LoadAssessmentAsync(projectId, elementId, ct);
        var itemDto = await BuildSingleItemAsync(projectId, element, assessment, config, criteria, access, userDisplayName, ct);
        await _notifier.PortfolioAssessmentUpdatedAsync(
            projectId,
            new PortfolioAssessmentUpdatedEventDto(projectId, itemDto),
            ct);

        return PortfolioServiceResult<ApplicationPortfolioItemDto>.Ok(itemDto);
    }

    public async Task<PortfolioServiceResult<ApplicationPortfolioItemDto>> PatchApplicationExceptionAsync(
        Guid projectId,
        Guid elementId,
        Guid exceptionId,
        Guid userId,
        string userDisplayName,
        PatchApplicationExceptionRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var element = await _db.AuthoredElements
            .AsNoTracking()
            .SingleOrDefaultAsync(e => e.Id == elementId && e.ProjectId == projectId, ct);

        if (element is null)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status404NotFound,
                "Applikation wurde im Workspace nicht gefunden.");
        }

        if (!string.Equals(element.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Ausnahmen gehören ausschliesslich zu Elementen vom Typ ArchiMate Application Component.");
        }

        if (!await _accessService.CanEditEntityContentAsync(access, projectId, element.PackageId, element.OwnerUserId, ct))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Keine Schreibberechtigung für das Abteilungs-Package dieser Applikation.");
        }

        var record = await _db.ApplicationExceptions
            .Include(ex => ex.LinkedElement)
            .SingleOrDefaultAsync(
                ex => ex.Id == exceptionId && ex.ProjectId == projectId && ex.ElementId == elementId,
                ct);

        if (record is null)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status404NotFound,
                "Ausnahme wurde für diese Applikation nicht gefunden.");
        }

        var nextTitle = record.Title;
        if (request.TitleSpecified)
        {
            nextTitle = (request.Title ?? string.Empty).Trim();
            if (nextTitle.Length == 0 || nextTitle.Length > 200)
            {
                return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    "Der Titel der Ausnahme muss zwischen 1 und 200 Zeichen lang sein.");
            }
        }

        var nextRationale = record.Rationale;
        if (request.RationaleSpecified)
        {
            nextRationale = (request.Rationale ?? string.Empty).Trim();
            if (nextRationale.Length == 0 || nextRationale.Length > 2000)
            {
                return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    "Die Begründung der Ausnahme muss zwischen 1 und 2000 Zeichen lang sein.");
            }
        }

        var nextExpires = record.ExpiresAt;
        if (request.ExpiresAtSpecified &&
            !TryParseIsoDate(request.ExpiresAt, "Ablaufdatum", out nextExpires, out var expError))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, expError!);
        }

        var nextClosed = record.ClosedAt;
        if (request.ClosedAtSpecified &&
            !TryParseIsoDate(request.ClosedAt, "Abschlussdatum", out nextClosed, out var closedError))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, closedError!);
        }

        var nextLinkedId = record.LinkedElementId;
        var nextLinkedTitle = record.LinkedElement?.Title;
        if (request.LinkedElementIdSpecified)
        {
            nextLinkedId = request.LinkedElementId;
            if (nextLinkedId.HasValue)
            {
                var (linkErr, resolvedTitle) = await ValidateExceptionLinkedElementAsync(projectId, nextLinkedId.Value, ct);
                if (linkErr is not null)
                {
                    return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, linkErr);
                }
                nextLinkedTitle = resolvedTitle;
            }
            else
            {
                nextLinkedTitle = null;
            }
        }

        if (request.Justification is { Length: > 2000 })
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Änderungsnotiz darf maximal 2000 Zeichen lang sein.");
        }

        var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var prevSnapshot = new
        {
            exceptionId = record.Id,
            title = record.Title,
            rationale = record.Rationale,
            expiresAt = record.ExpiresAt,
            linkedElementId = record.LinkedElementId,
            linkedElementTitle = record.LinkedElement?.Title,
            closedAt = record.ClosedAt
        };

        var wasOpen = !record.ClosedAt.HasValue;
        var changed =
            record.Title != nextTitle ||
            record.Rationale != nextRationale ||
            record.ExpiresAt != nextExpires ||
            record.LinkedElementId != nextLinkedId ||
            record.ClosedAt != nextClosed;

        record.Title = nextTitle;
        record.Rationale = nextRationale;
        record.ExpiresAt = nextExpires;
        record.LinkedElementId = nextLinkedId;
        record.ClosedAt = nextClosed;
        record.UpdatedAt = now;
        record.UpdatedByUserId = userId;

        if (changed)
        {
            var becameClosed = wasOpen && record.ClosedAt.HasValue;
            _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = elementId,
                ElementTitleSnapshot = element.Title,
                ChangeType = becameClosed
                    ? PortfolioHistoryChangeTypes.ExceptionClosed
                    : PortfolioHistoryChangeTypes.ExceptionUpdated,
                ChangedAt = now,
                ChangedByUserId = userId,
                ChangedByDisplayName = userDisplayName,
                Summary = becameClosed
                    ? $"Ausnahme abgeschlossen: «{record.Title}» ({record.ClosedAt:yyyy-MM-dd})"
                    : $"Ausnahme aktualisiert: «{record.Title}»",
                PreviousValueJson = JsonSerializer.Serialize(prevSnapshot, SnapshotJsonOptions),
                NewValueJson = JsonSerializer.Serialize(new
                {
                    exceptionId = record.Id,
                    title = record.Title,
                    rationale = record.Rationale,
                    expiresAt = record.ExpiresAt,
                    linkedElementId = record.LinkedElementId,
                    linkedElementTitle = nextLinkedTitle,
                    closedAt = record.ClosedAt
                }, SnapshotJsonOptions),
                Justification = string.IsNullOrWhiteSpace(request.Justification) ? null : request.Justification.Trim()
            });
        }

        await _db.SaveChangesAsync(ct);

        var assessment = await LoadAssessmentAsync(projectId, elementId, ct);
        var itemDto = await BuildSingleItemAsync(projectId, element, assessment, config, criteria, access, userDisplayName, ct);
        await _notifier.PortfolioAssessmentUpdatedAsync(
            projectId,
            new PortfolioAssessmentUpdatedEventDto(projectId, itemDto),
            ct);

        return PortfolioServiceResult<ApplicationPortfolioItemDto>.Ok(itemDto);
    }

    public async Task<PortfolioServiceResult<ApplicationPortfolioItemDto>> CloseApplicationExceptionAsync(
        Guid projectId,
        Guid elementId,
        Guid exceptionId,
        Guid userId,
        string userDisplayName,
        CloseApplicationExceptionRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        var closedAtStr = string.IsNullOrWhiteSpace(request.ClosedAt)
            ? today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : request.ClosedAt.Trim();

        var patch = new PatchApplicationExceptionRequest
        {
            ClosedAtSpecified = true,
            ClosedAt = closedAtStr,
            Justification = request.Justification
        };

        return await PatchApplicationExceptionAsync(
            projectId,
            elementId,
            exceptionId,
            userId,
            userDisplayName,
            patch,
            access,
            ct);
    }

    public async Task<PortfolioServiceResult<ApplicationPortfolioItemDto>> DeleteApplicationExceptionAsync(
        Guid projectId,
        Guid elementId,
        Guid exceptionId,
        Guid userId,
        string userDisplayName,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var element = await _db.AuthoredElements
            .AsNoTracking()
            .SingleOrDefaultAsync(e => e.Id == elementId && e.ProjectId == projectId, ct);

        if (element is null)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status404NotFound,
                "Applikation wurde im Workspace nicht gefunden.");
        }

        if (!string.Equals(element.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Ausnahmen gehören ausschliesslich zu Elementen vom Typ ArchiMate Application Component.");
        }

        if (!await _accessService.CanEditEntityContentAsync(access, projectId, element.PackageId, element.OwnerUserId, ct))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Keine Schreibberechtigung für das Abteilungs-Package dieser Applikation.");
        }

        var record = await _db.ApplicationExceptions
            .Include(ex => ex.LinkedElement)
            .SingleOrDefaultAsync(
                ex => ex.Id == exceptionId && ex.ProjectId == projectId && ex.ElementId == elementId,
                ct);

        if (record is null)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status404NotFound,
                "Ausnahme wurde für diese Applikation nicht gefunden.");
        }

        var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        _db.ApplicationExceptions.Remove(record);
        _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            ElementId = elementId,
            ElementTitleSnapshot = element.Title,
            ChangeType = PortfolioHistoryChangeTypes.ExceptionDeleted,
            ChangedAt = now,
            ChangedByUserId = userId,
            ChangedByDisplayName = userDisplayName,
            Summary = $"Ausnahme gelöscht: «{record.Title}»",
            PreviousValueJson = JsonSerializer.Serialize(new
            {
                exceptionId = record.Id,
                title = record.Title,
                rationale = record.Rationale,
                expiresAt = record.ExpiresAt,
                linkedElementId = record.LinkedElementId,
                linkedElementTitle = record.LinkedElement?.Title,
                closedAt = record.ClosedAt
            }, SnapshotJsonOptions),
            NewValueJson = "{}",
            Justification = null
        });

        await _db.SaveChangesAsync(ct);

        var assessment = await LoadAssessmentAsync(projectId, elementId, ct);
        var itemDto = await BuildSingleItemAsync(projectId, element, assessment, config, criteria, access, userDisplayName, ct);
        await _notifier.PortfolioAssessmentUpdatedAsync(
            projectId,
            new PortfolioAssessmentUpdatedEventDto(projectId, itemDto),
            ct);

        return PortfolioServiceResult<ApplicationPortfolioItemDto>.Ok(itemDto);
    }

    public async Task<PortfolioServiceResult<TechnologyPortfolioItemDto>> PatchTechnologyGovernanceAsync(
        Guid projectId,
        Guid elementId,
        Guid userId,
        string userDisplayName,
        PatchTechnologyGovernanceRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var element = await _db.AuthoredElements
            .Include(e => e.Tags)
            .Include(e => e.LastReviewedByUser)
            .Include(e => e.OwnerUser)
            .SingleOrDefaultAsync(e => e.Id == elementId && e.ProjectId == projectId, ct);

        if (element is null)
        {
            return PortfolioServiceResult<TechnologyPortfolioItemDto>.Fail(
                StatusCodes.Status404NotFound,
                "Technologieelement wurde im Workspace nicht gefunden.");
        }

        if (!TechnologyElementTypes.IsSupported(element.ElementType))
        {
            return PortfolioServiceResult<TechnologyPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Hersteller-Supportende, Standardstatus und Jahreskosten können nur auf System Software, Node und Technology Service gepflegt werden.");
        }

        if (!await _accessService.CanEditEntityContentAsync(access, projectId, element.PackageId, element.OwnerUserId, ct))
        {
            return PortfolioServiceResult<TechnologyPortfolioItemDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Keine Schreibberechtigung für das Abteilungs-Package dieses Technologieelements.");
        }

        DateOnly? parsedSupportEnd = element.VendorSupportEndDate;
        if (request.VendorSupportEndDateSpecified &&
            !TryParseIsoDate(request.VendorSupportEndDate, "Hersteller-Supportende", out parsedSupportEnd, out var dateError))
        {
            return PortfolioServiceResult<TechnologyPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, dateError!);
        }

        var parsedCost = element.TechnologyAnnualCost;
        if (request.TechnologyAnnualCostSpecified)
        {
            if (request.TechnologyAnnualCost is < 0m)
            {
                return PortfolioServiceResult<TechnologyPortfolioItemDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    "Die jährlichen Kosten müssen eine nicht-negative Zahl sein.");
            }
            parsedCost = request.TechnologyAnnualCost.HasValue ? decimal.Round(request.TechnologyAnnualCost.Value, 2) : null;
        }

        var normalizedStatus = element.TechnologyStandardStatus;
        if (request.TechnologyStandardStatusSpecified)
        {
            if (string.IsNullOrWhiteSpace(request.TechnologyStandardStatus))
            {
                normalizedStatus = null;
            }
            else
            {
                normalizedStatus = request.TechnologyStandardStatus.Trim();
                if (!TechnologyStandardStatuses.IsValid(normalizedStatus))
                {
                    return PortfolioServiceResult<TechnologyPortfolioItemDto>.Fail(
                        StatusCodes.Status400BadRequest,
                        $"Ungültiger Standardstatus '{normalizedStatus}'. Erlaubt: Approved, Trial, Restricted, Retired.");
                }
            }
        }

        if (request.Justification is { Length: > 2000 })
        {
            return PortfolioServiceResult<TechnologyPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Begründung darf maximal 2000 Zeichen lang sein.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var prevSnapshot = new
        {
            vendorSupportEndDate = element.VendorSupportEndDate,
            technologyStandardStatus = element.TechnologyStandardStatus,
            technologyAnnualCost = element.TechnologyAnnualCost
        };

        var changedFields = new List<string>();
        if (request.VendorSupportEndDateSpecified && element.VendorSupportEndDate != parsedSupportEnd)
        {
            element.VendorSupportEndDate = parsedSupportEnd;
            changedFields.Add("Hersteller-Supportende");
        }
        if (request.TechnologyStandardStatusSpecified && !string.Equals(element.TechnologyStandardStatus, normalizedStatus, StringComparison.Ordinal))
        {
            element.TechnologyStandardStatus = normalizedStatus;
            changedFields.Add("Standardstatus");
        }
        if (request.TechnologyAnnualCostSpecified && element.TechnologyAnnualCost != parsedCost)
        {
            element.TechnologyAnnualCost = parsedCost;
            changedFields.Add("Jahreskosten");
        }

        if (changedFields.Count > 0)
        {
            _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = elementId,
                ElementTitleSnapshot = element.Title,
                ChangeType = PortfolioHistoryChangeTypes.TechnologyUpdated,
                ChangedAt = now,
                ChangedByUserId = userId,
                ChangedByDisplayName = userDisplayName,
                Summary = $"Technologiedaten aktualisiert: {string.Join(", ", changedFields)}",
                PreviousValueJson = JsonSerializer.Serialize(prevSnapshot, SnapshotJsonOptions),
                NewValueJson = JsonSerializer.Serialize(new
                {
                    vendorSupportEndDate = element.VendorSupportEndDate,
                    technologyStandardStatus = element.TechnologyStandardStatus,
                    technologyAnnualCost = element.TechnologyAnnualCost
                }, SnapshotJsonOptions),
                Justification = string.IsNullOrWhiteSpace(request.Justification) ? null : request.Justification.Trim()
            });
        }

        await _db.SaveChangesAsync(ct);

        var elementDto = element.ToDto();
        await _notifier.ElementUpdatedAsync(projectId, elementDto, ct);

        var techItem = await BuildSingleTechnologyItemAsync(projectId, element, access, ct);
        await _notifier.PortfolioTechnologyUpdatedAsync(
            projectId,
            new PortfolioTechnologyUpdatedEventDto(projectId, techItem),
            ct);

        return PortfolioServiceResult<TechnologyPortfolioItemDto>.Ok(techItem);
    }

    public async Task<PortfolioServiceResult<ModelElementReviewItemDto>> ConfirmElementReviewAsync(
        Guid projectId,
        Guid elementId,
        Guid userId,
        string userDisplayName,
        ConfirmElementReviewRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        var reviewedAtStr = string.IsNullOrWhiteSpace(request.ReviewedAt)
            ? today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : request.ReviewedAt.Trim();

        return await PatchElementReviewAsync(
            projectId,
            elementId,
            userId,
            userDisplayName,
            new PatchElementReviewRequest
            {
                LastReviewedAtSpecified = true,
                LastReviewedAt = reviewedAtStr,
                Justification = request.Justification
            },
            access,
            ct);
    }

    public async Task<PortfolioServiceResult<ModelElementReviewItemDto>> PatchElementReviewAsync(
        Guid projectId,
        Guid elementId,
        Guid userId,
        string userDisplayName,
        PatchElementReviewRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var element = await _db.AuthoredElements
            .Include(e => e.Tags)
            .Include(e => e.LastReviewedByUser)
            .Include(e => e.OwnerUser)
            .SingleOrDefaultAsync(e => e.Id == elementId && e.ProjectId == projectId, ct);

        if (element is null)
        {
            return PortfolioServiceResult<ModelElementReviewItemDto>.Fail(
                StatusCodes.Status404NotFound,
                "Modellelement wurde im Workspace nicht gefunden.");
        }

        if (!await _accessService.CanEditEntityContentAsync(access, projectId, element.PackageId, element.OwnerUserId, ct))
        {
            return PortfolioServiceResult<ModelElementReviewItemDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Keine Schreibberechtigung für das Abteilungs-Package dieses Modellelements.");
        }

        DateOnly? parsedDate = element.LastReviewedAt;
        if (request.LastReviewedAtSpecified &&
            !TryParseIsoDate(request.LastReviewedAt, "Prüfdatum", out parsedDate, out var dateError))
        {
            return PortfolioServiceResult<ModelElementReviewItemDto>.Fail(StatusCodes.Status400BadRequest, dateError!);
        }

        if (request.Justification is { Length: > 2000 })
        {
            return PortfolioServiceResult<ModelElementReviewItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Begründung darf maximal 2000 Zeichen lang sein.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var prevDate = element.LastReviewedAt;
        var prevReviewer = element.LastReviewedByUser?.DisplayName;

        // Explicitly separate ModelReview from normal element edits (UpdatedAt) and TIME assessments (LastAssessedAt).
        if (request.LastReviewedAtSpecified)
        {
            element.LastReviewedAt = parsedDate;
            element.LastReviewedByUserId = parsedDate.HasValue ? userId : null;
        }

        var newReviewer = element.LastReviewedAt.HasValue ? userDisplayName : null;

        if (request.LastReviewedAtSpecified && prevDate != element.LastReviewedAt)
        {
            var prevText = prevDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "Nicht geprüft";
            var nextText = element.LastReviewedAt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "Nicht geprüft";
            _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = elementId,
                ElementTitleSnapshot = element.Title,
                ChangeType = PortfolioHistoryChangeTypes.ModelReviewUpdated,
                ChangedAt = now,
                ChangedByUserId = userId,
                ChangedByDisplayName = userDisplayName,
                Summary = $"Review aktualisiert: {prevText} -> {nextText}",
                PreviousValueJson = JsonSerializer.Serialize(new
                {
                    lastReviewedAt = prevDate,
                    lastReviewedByDisplayName = prevReviewer
                }, SnapshotJsonOptions),
                NewValueJson = JsonSerializer.Serialize(new
                {
                    lastReviewedAt = element.LastReviewedAt,
                    lastReviewedByDisplayName = newReviewer
                }, SnapshotJsonOptions),
                Justification = string.IsNullOrWhiteSpace(request.Justification) ? null : request.Justification.Trim()
            });
        }

        await _db.SaveChangesAsync(ct);

        var packagePaths = await BuildPackagePathMapAsync(projectId, ct);
        var packageOwners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
        var canEdit = access.CanEditEntityContent(packageOwners.GetValueOrDefault(element.PackageId), element.OwnerUserId);
        var pkgPath = packagePaths.GetValueOrDefault(element.PackageId, string.Empty);

        var elementDto = element.ToDto() with { LastReviewedByDisplayName = newReviewer };
        await _notifier.ElementUpdatedAsync(projectId, elementDto, ct);

        var reviewItem = new ModelElementReviewItemDto(
            ElementId: element.Id,
            PackageId: element.PackageId,
            PackagePath: pkgPath,
            ElementType: element.ElementType,
            Title: element.Title,
            Alias: element.Alias,
            LastReviewedAt: element.LastReviewedAt,
            LastReviewedByDisplayName: newReviewer,
            UpdatedAt: element.UpdatedAt,
            CanEdit: canEdit);

        await _notifier.PortfolioElementReviewUpdatedAsync(
            projectId,
            new PortfolioElementReviewUpdatedEventDto(projectId, reviewItem),
            ct);

        if (string.Equals(element.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal))
        {
            var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
            var assessment = await LoadAssessmentAsync(projectId, elementId, ct);
            var appDto = await BuildSingleItemAsync(projectId, element, assessment, config, criteria, access, userDisplayName, ct);
            await _notifier.PortfolioAssessmentUpdatedAsync(
                projectId,
                new PortfolioAssessmentUpdatedEventDto(projectId, appDto),
                ct);
        }
        else if (TechnologyElementTypes.IsSupported(element.ElementType))
        {
            var techDto = await BuildSingleTechnologyItemAsync(projectId, element, access, ct, newReviewer);
            await _notifier.PortfolioTechnologyUpdatedAsync(
                projectId,
                new PortfolioTechnologyUpdatedEventDto(projectId, techDto),
                ct);
        }
        else if (string.Equals(element.ElementType, ElementTypes.ArchiMateCapability, StringComparison.Ordinal))
        {
            var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
            var overview = await BuildOverviewAsync(projectId, config, criteria, access, ct, userDisplayName);
            await _notifier.PortfolioCapabilityUpdatedAsync(
                projectId,
                new PortfolioCapabilityUpdatedEventDto(
                    projectId,
                    overview.Capabilities ?? [],
                    overview.CapabilityCoverage ?? [],
                    overview.Summary),
                ct);
        }

        return PortfolioServiceResult<ModelElementReviewItemDto>.Ok(reviewItem);
    }

    // =========================================================================
    // Validation & Relationship Graph Helpers
    // =========================================================================

    private async Task<string?> ValidatePlateauReferenceAsync(Guid projectId, Guid plateauElementId, CancellationToken ct)
    {
        var el = await _db.AuthoredElements
            .AsNoTracking()
            .Where(e => e.Id == plateauElementId && e.ProjectId == projectId)
            .Select(e => new { e.Id, e.ElementType })
            .SingleOrDefaultAsync(ct);

        if (el is null)
        {
            return "Das gewählte Plateau wurde in diesem Workspace nicht gefunden.";
        }

        if (!string.Equals(el.ElementType, ElementTypes.ArchiMatePlateau, StringComparison.Ordinal))
        {
            return "Als aktives Zielbild-Plateau darf nur ein Element vom Typ ArchiMate Plateau gewählt werden.";
        }

        return null;
    }

    private async Task<(string? Error, string? Title)> ValidateExceptionLinkedElementAsync(
        Guid projectId,
        Guid linkedElementId,
        CancellationToken ct)
    {
        var el = await _db.AuthoredElements
            .AsNoTracking()
            .Where(e => e.Id == linkedElementId && e.ProjectId == projectId)
            .Select(e => new { e.Id, e.Title, e.ElementType })
            .SingleOrDefaultAsync(ct);

        if (el is null)
        {
            return ("Das verknüpfte Element wurde in diesem Workspace nicht gefunden.", null);
        }

        if (!ExceptionLinkElementTypes.IsAllowed(el.ElementType))
        {
            return ("Mit einer Ausnahme darf nur ein ArchiMate Constraint oder ArchiMate Assessment verknüpft werden.", null);
        }

        return (null, el.Title);
    }

    private Task<ApplicationAssessment?> LoadAssessmentAsync(Guid projectId, Guid elementId, CancellationToken ct) =>
        _db.ApplicationAssessments
            .AsNoTracking()
            .Include(a => a.CriterionScores)
            .Include(a => a.ManualUpdatedByUser)
            .Include(a => a.LastAssessedByUser)
            .SingleOrDefaultAsync(a => a.ProjectId == projectId && a.ElementId == elementId, ct);

    /// <summary>Operating cost allocation of technology elements to applications (see <see cref="ComputeCostAllocation"/>).</summary>
    private sealed class CostAllocation
    {
        public Dictionary<Guid, IReadOnlyList<TechnologyCostShareDto>> SharesByAppId { get; } = new();
        public Dictionary<Guid, int> SharingAppsByTechId { get; } = new();
    }

    private async Task<HashSet<Guid>> LoadRetiredApplicationIdsAsync(Guid projectId, CancellationToken ct) =>
        (await _db.ApplicationAssessments.AsNoTracking()
            .Where(a => a.ProjectId == projectId && a.LifecycleStatus == PortfolioLifecycleStatuses.Retired)
            .Select(a => a.ElementId)
            .ToListAsync(ct)).ToHashSet();

    /// <summary>
    /// Distributes the annual cost of every technology element equally across the applications that use it.
    /// The usage relation is the one of the stewardship graph (DirectServing, ViaTechnologyService, Derived), which is
    /// already de-duplicated per (application, technology): a cost source counts once per application however many
    /// paths reach it. Retired applications get no share; their share goes to the remaining applications.
    /// </summary>
    private static CostAllocation ComputeCostAllocation(
        StewardshipGraph graph,
        IReadOnlyList<ModelElement> allElements,
        IReadOnlySet<Guid> retiredAppIds)
    {
        var result = new CostAllocation();
        var sharesByApp = new Dictionary<Guid, List<TechnologyCostShareDto>>();

        foreach (var tech in allElements)
        {
            if (!TechnologyElementTypes.IsSupported(tech.ElementType) || !(tech.TechnologyAnnualCost > 0m)) continue;

            var apps = (graph.ApplicationsByTechnologyId.GetValueOrDefault(tech.Id) ?? [])
                .Where(a => !retiredAppIds.Contains(a.ElementId))
                .ToList();
            result.SharingAppsByTechId[tech.Id] = apps.Count;
            if (apps.Count == 0) continue;

            var share = tech.TechnologyAnnualCost!.Value / apps.Count;
            foreach (var app in apps)
            {
                if (!sharesByApp.TryGetValue(app.ElementId, out var list))
                {
                    list = new List<TechnologyCostShareDto>();
                    sharesByApp[app.ElementId] = list;
                }
                list.Add(new TechnologyCostShareDto(
                    tech.Id, tech.Title, tech.ElementType, app.LinkKind,
                    tech.TechnologyAnnualCost.Value, apps.Count, share));
            }
        }

        foreach (var (appId, list) in sharesByApp)
        {
            result.SharesByAppId[appId] = list
                .OrderByDescending(s => s.Share)
                .ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        return result;
    }

    private async Task<TechnologyPortfolioItemDto> BuildSingleTechnologyItemAsync(
        Guid projectId,
        ModelElement element,
        ProjectAccessResult access,
        CancellationToken ct,
        string? lastReviewedByOverride = null)
    {
        var packagePaths = await BuildPackagePathMapAsync(projectId, ct);
        var packageOwners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
        var projectElements = await _db.ModelElements.AsNoTracking().Where(e => e.ProjectId == projectId).ToListAsync(ct);
        var allElements = projectElements.Where(e => e.CatalogEntryId == null).ToList();
        var allRelationships = await _db.ModelRelationships.ElementToElement().AsNoTracking().Where(r => r.ProjectId == projectId).ToListAsync(ct);
        var graph = BuildStewardshipGraph(projectElements, allRelationships, packagePaths);
        var allocation = ComputeCostAllocation(graph, allElements, await LoadRetiredApplicationIdsAsync(projectId, ct));

        return ProjectTechnologyItem(
            element,
            packagePaths.GetValueOrDefault(element.PackageId, string.Empty),
            access.CanEditEntityContent(packageOwners.GetValueOrDefault(element.PackageId), element.OwnerUserId),
            graph,
            lastReviewedByOverride,
            allocation);
    }

    private static TechnologyPortfolioItemDto ProjectTechnologyItem(
        ModelElement element,
        string packagePath,
        bool canEdit,
        StewardshipGraph graph,
        string? lastReviewedByOverride = null,
        CostAllocation? allocation = null)
    {
        var linkedApps = graph.ApplicationsByTechnologyId.GetValueOrDefault(element.Id) ?? [];
        var missing = ComputeTechnologyMissingFields(element);

        return new TechnologyPortfolioItemDto(
            ElementId: element.Id,
            PackageId: element.PackageId,
            PackagePath: packagePath,
            ElementType: element.ElementType,
            Title: element.Title,
            Alias: element.Alias,
            Description: element.Description,
            VendorSupportEndDate: element.VendorSupportEndDate,
            TechnologyStandardStatus: element.TechnologyStandardStatus,
            LastReviewedAt: element.LastReviewedAt,
            LastReviewedByDisplayName: lastReviewedByOverride ?? element.LastReviewedByUser?.DisplayName,
            UpdatedAt: element.UpdatedAt,
            CanEdit: canEdit,
            LinkedApplications: linkedApps,
            MissingFields: missing,
            OwnerUserId: element.OwnerUserId,
            OwnerDisplayName: element.OwnerUserId.HasValue ? element.OwnerUser?.DisplayName : null,
            TechnologyAnnualCost: element.TechnologyAnnualCost,
            CostSharingApplications: allocation?.SharingAppsByTechId.GetValueOrDefault(element.Id) ?? 0);
    }

    public static IReadOnlyList<string> ComputeApplicationMissingFields(
        ApplicationAssessment? assessment,
        ModelElement element,
        Guid? activePlateauElementId,
        string? activePlateauTargetStatus,
        int capabilityCount)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(assessment?.BusinessCriticality)) missing.Add("BusinessCriticality");
        if (string.IsNullOrWhiteSpace(assessment?.LifecycleStatus)) missing.Add("LifecycleStatus");
        if (!element.OwnerUserId.HasValue) missing.Add("Owner");
        if (!assessment?.AnnualOperatingCost.HasValue ?? true) missing.Add("AnnualOperatingCost");
        if (!assessment?.EndOfLifeDate.HasValue ?? true) missing.Add("EndOfLifeDate");
        if (capabilityCount == 0) missing.Add("Capability");
        if (activePlateauElementId.HasValue && string.IsNullOrWhiteSpace(activePlateauTargetStatus)) missing.Add("TargetStatus");
        if (!element.LastReviewedAt.HasValue) missing.Add("ModelReview");
        return missing;
    }

    public static IReadOnlyList<string> ComputeTechnologyMissingFields(ModelElement element)
    {
        var missing = new List<string>();
        if (!element.VendorSupportEndDate.HasValue) missing.Add("VendorSupportEndDate");
        if (string.IsNullOrWhiteSpace(element.TechnologyStandardStatus)) missing.Add("TechnologyStandardStatus");
        if (!element.LastReviewedAt.HasValue) missing.Add("ModelReview");
        return missing;
    }

    private sealed class StewardshipGraph
    {
        public Dictionary<Guid, IReadOnlyList<LinkedModelElementRefDto>> CapabilitiesByAppId { get; } = new();
        public Dictionary<Guid, IReadOnlyList<LinkedModelElementRefDto>> ApplicationsByCapabilityId { get; } = new();
        public Dictionary<Guid, IReadOnlyList<LinkedTechnologyRefDto>> TechnologiesByAppId { get; } = new();
        public Dictionary<Guid, IReadOnlyList<TechnologyLinkedApplicationDto>> ApplicationsByTechnologyId { get; } = new();
        public Dictionary<Guid, IReadOnlyList<LinkedModelElementRefDto>> InterfacesByAppId { get; } = new();
        public Dictionary<Guid, IReadOnlyList<LinkedFlowRefDto>> FlowsByAppId { get; } = new();
    }

    private static StewardshipGraph BuildStewardshipGraph(
        IReadOnlyList<ModelElement> allElements,
        IReadOnlyList<ModelRelationship> allRelationships,
        IReadOnlyDictionary<Guid, string> packagePaths)
    {
        var graph = new StewardshipGraph();
        var elementsById = allElements.ToDictionary(e => e.Id);

        var capByApp = new Dictionary<Guid, Dictionary<Guid, LinkedModelElementRefDto>>();
        var appByCap = new Dictionary<Guid, Dictionary<Guid, LinkedModelElementRefDto>>();
        var ifaceByApp = new Dictionary<Guid, Dictionary<Guid, LinkedModelElementRefDto>>();
        var flowsByApp = new Dictionary<Guid, List<LinkedFlowRefDto>>();

        // Derive Capabilities per ApplicationComponent (direct Realization + ArchiMate 3.2 multi-hop via Services/Processes)
        var derivedCapsByApp = ModelAnalysisService.DeriveApplicationCapabilitiesMap(allElements, allRelationships);
        foreach (var (appId, capIds) in derivedCapsByApp)
        {
            if (!elementsById.TryGetValue(appId, out var appEl)) continue;
            if (!capByApp.TryGetValue(appId, out var capMap))
            {
                capMap = new Dictionary<Guid, LinkedModelElementRefDto>();
                capByApp[appId] = capMap;
            }

            foreach (var capId in capIds)
            {
                if (!elementsById.TryGetValue(capId, out var capEl)) continue;
                capMap.TryAdd(capId, new LinkedModelElementRefDto(
                    capEl.Id, capEl.Title, capEl.ElementType, packagePaths.GetValueOrDefault(capEl.PackageId, string.Empty)));

                if (!appByCap.TryGetValue(capId, out var appMap))
                {
                    appMap = new Dictionary<Guid, LinkedModelElementRefDto>();
                    appByCap[capId] = appMap;
                }
                appMap.TryAdd(appId, new LinkedModelElementRefDto(
                    appEl.Id, appEl.Title, appEl.ElementType, packagePaths.GetValueOrDefault(appEl.PackageId, string.Empty)));
            }
        }

        // Precompute technologies realizing each TechnologyService & structural technology parents (e.g. Node -> SystemSoftware)
        var techRealizingService = new Dictionary<Guid, List<ModelElement>>();
        var techParentsByChild = new Dictionary<Guid, List<ModelElement>>();
        var techServingSourcesByTarget = new Dictionary<Guid, List<ModelElement>>();
        foreach (var rel in allRelationships)
        {
            if (!elementsById.TryGetValue(rel.SourceElementId!.Value, out var src) ||
                !elementsById.TryGetValue(rel.TargetElementId!.Value, out var tgt))
            {
                continue;
            }

            // Realization: Technology -> TechnologyService
            if (string.Equals(rel.RelationshipType, RelationshipTypes.Realization, StringComparison.Ordinal) &&
                TechnologyElementTypes.IsSupported(src.ElementType) &&
                string.Equals(tgt.ElementType, ElementTypes.ArchiMateTechnologyService, StringComparison.Ordinal))
            {
                if (!techRealizingService.TryGetValue(tgt.Id, out var list))
                {
                    list = new List<ModelElement>();
                    techRealizingService[tgt.Id] = list;
                }
                if (list.All(x => x.Id != src.Id))
                {
                    list.Add(src);
                }
            }

            // Structural technology parent: Node/SystemSoftware --(Composition|Aggregation|Assignment|Realization)--> Technology
            if (rel.RelationshipType is RelationshipTypes.Composition or RelationshipTypes.Aggregation or RelationshipTypes.Assignment or RelationshipTypes.Realization &&
                TechnologyElementTypes.IsSupported(src.ElementType) &&
                TechnologyElementTypes.IsSupported(tgt.ElementType) &&
                src.Id != tgt.Id)
            {
                if (!techParentsByChild.TryGetValue(tgt.Id, out var pList))
                {
                    pList = new List<ModelElement>();
                    techParentsByChild[tgt.Id] = pList;
                }
                if (pList.All(x => x.Id != src.Id))
                {
                    pList.Add(src);
                }
            }

            // Platform dependency: Technology --Serving--> hosting element (Node/Device/SystemSoftware, e.g. "Debian 12" serves "docker-1").
            // Service-to-service chains (e.g. domain registration -> DNS) are intentionally not followed.
            if (string.Equals(rel.RelationshipType, RelationshipTypes.Serving, StringComparison.Ordinal) &&
                TechnologyElementTypes.IsSupported(src.ElementType) &&
                TechnologyElementTypes.IsSupported(tgt.ElementType) &&
                !string.Equals(tgt.ElementType, ElementTypes.ArchiMateTechnologyService, StringComparison.Ordinal) &&
                src.Id != tgt.Id)
            {
                if (!techServingSourcesByTarget.TryGetValue(tgt.Id, out var sList))
                {
                    sList = new List<ModelElement>();
                    techServingSourcesByTarget[tgt.Id] = sList;
                }
                if (sList.All(x => x.Id != src.Id))
                {
                    sList.Add(src);
                }
            }
        }

        // Technologies serving ApplicationComponents (+ realizing technologies of served TechnologyServices + structural hosting parents)
        var techByApp = new Dictionary<Guid, Dictionary<Guid, LinkedTechnologyRefDto>>();
        var appByTech = new Dictionary<Guid, Dictionary<Guid, TechnologyLinkedApplicationDto>>();

        static int GetTechLinkPriority(string linkKind) => linkKind switch
        {
            "DirectServing" => 3,
            "ViaTechnologyService" => 2,
            _ => 1
        };

        void AddTechLink(
            ModelElement app,
            ModelElement tech,
            string linkKind,
            ModelElement? viaService)
        {
            if (!techByApp.TryGetValue(app.Id, out var tMap))
            {
                tMap = new Dictionary<Guid, LinkedTechnologyRefDto>();
                techByApp[app.Id] = tMap;
            }

            // Prefer DirectServing > ViaTechnologyService > Derived
            if (!tMap.TryGetValue(tech.Id, out var existingTech) ||
                GetTechLinkPriority(linkKind) > GetTechLinkPriority(existingTech.LinkKind))
            {
                tMap[tech.Id] = new LinkedTechnologyRefDto(
                    ElementId: tech.Id,
                    Title: tech.Title,
                    ElementType: tech.ElementType,
                    VendorSupportEndDate: tech.VendorSupportEndDate,
                    TechnologyStandardStatus: tech.TechnologyStandardStatus,
                    LinkKind: linkKind,
                    ViaTechnologyServiceId: viaService?.Id,
                    ViaTechnologyServiceTitle: viaService?.Title,
                    TechnologyAnnualCost: tech.TechnologyAnnualCost);
            }

            if (!appByTech.TryGetValue(tech.Id, out var aMap))
            {
                aMap = new Dictionary<Guid, TechnologyLinkedApplicationDto>();
                appByTech[tech.Id] = aMap;
            }

            if (!aMap.TryGetValue(app.Id, out var existingApp) ||
                GetTechLinkPriority(linkKind) > GetTechLinkPriority(existingApp.LinkKind))
            {
                aMap[app.Id] = new TechnologyLinkedApplicationDto(
                    ElementId: app.Id,
                    Title: app.Title,
                    PackagePath: packagePaths.GetValueOrDefault(app.PackageId, string.Empty),
                    LinkKind: linkKind,
                    ViaTechnologyServiceId: viaService?.Id,
                    ViaTechnologyServiceTitle: viaService?.Title);
            }
        }

        // Technologies reached directly (DirectServing / ViaTechnologyService) per application; structural ancestors are derived from them afterwards.
        var techSeedsByApp = new Dictionary<Guid, (ModelElement App, List<(ModelElement Tech, ModelElement? Via)> Seeds)>();

        void AddTechSeed(ModelElement app, ModelElement tech, string linkKind, ModelElement? viaService)
        {
            AddTechLink(app, tech, linkKind, viaService);
            if (!techSeedsByApp.TryGetValue(app.Id, out var entry))
            {
                entry = (app, new List<(ModelElement Tech, ModelElement? Via)>());
                techSeedsByApp[app.Id] = entry;
            }
            if (entry.Seeds.All(s => s.Tech.Id != tech.Id))
            {
                entry.Seeds.Add((tech, viaService));
            }
        }

        const int maxStructuralDepth = 4;
        var ancestorsOrSelfCache = new Dictionary<Guid, HashSet<Guid>>();

        // All structural ancestors of a technology (including itself), regardless of fan-out.
        HashSet<Guid> GetStructuralAncestorsOrSelf(Guid techId)
        {
            if (ancestorsOrSelfCache.TryGetValue(techId, out var cached)) return cached;
            var result = new HashSet<Guid> { techId };
            var queue = new Queue<(Guid Id, int Depth)>();
            queue.Enqueue((techId, 0));
            while (queue.Count > 0)
            {
                var (curId, depth) = queue.Dequeue();
                if (depth >= maxStructuralDepth || !techParentsByChild.TryGetValue(curId, out var parents)) continue;
                foreach (var parent in parents)
                {
                    if (result.Add(parent.Id)) queue.Enqueue((parent.Id, depth + 1));
                }
            }
            ancestorsOrSelfCache[techId] = result;
            return result;
        }

        // Combined limit for structural hops and platform-serving hops (Container -> Docker Engine -> Node <- OS ...).
        const int maxDerivationDepth = 6;

        // Derives hosting ancestors (e.g. Container -> Docker Engine -> Node) as "Derived" technologies,
        // plus technologies serving a reached hosting element (e.g. the operating system serving that Node).
        // A technology with several structural parents (e.g. one shared "Ubuntu 20.04" aggregated by many Nodes)
        // does not fan out to all of them: only parents the application reaches on another path are kept
        // (they are reached by that path anyway), plus the ancestors common to all parents (e.g. the shared hoster).
        void AddDerivedStructuralAncestors(ModelElement app, List<(ModelElement Tech, ModelElement? Via)> seeds)
        {
            var reached = new HashSet<Guid>(seeds.Select(s => s.Tech.Id));
            var queue = new Queue<(ModelElement Tech, int Depth, ModelElement? Via)>();
            foreach (var (tech, via) in seeds) queue.Enqueue((tech, 0, via));

            void Reach(ModelElement tech, int depth, ModelElement? via)
            {
                if (!reached.Add(tech.Id)) return;
                AddTechLink(app, tech, "Derived", via);
                queue.Enqueue((tech, depth, via));
            }

            while (queue.Count > 0)
            {
                var (cur, depth, via) = queue.Dequeue();
                if (depth >= maxDerivationDepth) continue;

                // Platform dependencies serving the reached element (only incoming: a shared OS never fans out to other hosts)
                if (techServingSourcesByTarget.TryGetValue(cur.Id, out var servingSources))
                {
                    foreach (var source in servingSources) Reach(source, depth + 1, via);
                }

                if (!techParentsByChild.TryGetValue(cur.Id, out var parents)) continue;

                if (parents.Count == 1)
                {
                    Reach(parents[0], depth + 1, via);
                    continue;
                }

                // Ambiguous fan-out: keep only ancestors shared by every parent, and walk on from the lowest of them.
                HashSet<Guid>? common = null;
                foreach (var parent in parents)
                {
                    var ancestors = GetStructuralAncestorsOrSelf(parent.Id);
                    if (common is null) common = new HashSet<Guid>(ancestors);
                    else common.IntersectWith(ancestors);
                }
                if (common is null || common.Count == 0) continue;

                foreach (var candidateId in common)
                {
                    var isLowest = common.All(otherId =>
                        otherId == candidateId || !GetStructuralAncestorsOrSelf(otherId).Contains(candidateId));
                    if (isLowest && elementsById.TryGetValue(candidateId, out var candidate))
                    {
                        Reach(candidate, depth + 1, via);
                    }
                }
            }
        }

        foreach (var rel in allRelationships)
        {
            if (!elementsById.TryGetValue(rel.SourceElementId!.Value, out var src) ||
                !elementsById.TryGetValue(rel.TargetElementId!.Value, out var tgt))
            {
                continue;
            }

            // Direct Serving: Technology -> ApplicationComponent
            if (string.Equals(rel.RelationshipType, RelationshipTypes.Serving, StringComparison.Ordinal) &&
                TechnologyElementTypes.IsSupported(src.ElementType) &&
                string.Equals(tgt.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal))
            {
                AddTechSeed(tgt, src, "DirectServing", null);

                // If the serving technology is a TechnologyService, also include technologies realizing it (and their hosting Nodes)
                if (string.Equals(src.ElementType, ElementTypes.ArchiMateTechnologyService, StringComparison.Ordinal) &&
                    techRealizingService.TryGetValue(src.Id, out var realizers))
                {
                    foreach (var realizer in realizers)
                    {
                        if (realizer.Id != src.Id)
                        {
                            AddTechSeed(tgt, realizer, "ViaTechnologyService", src);
                        }
                    }
                }
            }

            // Flows (kept separate from ApplicationInterfaces)
            if (string.Equals(rel.RelationshipType, RelationshipTypes.Flow, StringComparison.Ordinal))
            {
                if (string.Equals(src.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal))
                {
                    if (!flowsByApp.TryGetValue(src.Id, out var fl))
                    {
                        fl = new List<LinkedFlowRefDto>();
                        flowsByApp[src.Id] = fl;
                    }
                    fl.Add(new LinkedFlowRefDto(rel.Id, "Outgoing", rel.Name, tgt.Id, tgt.Title, tgt.ElementType));
                }

                if (string.Equals(tgt.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal) &&
                    tgt.Id != src.Id)
                {
                    if (!flowsByApp.TryGetValue(tgt.Id, out var fl))
                    {
                        fl = new List<LinkedFlowRefDto>();
                        flowsByApp[tgt.Id] = fl;
                    }
                    fl.Add(new LinkedFlowRefDto(rel.Id, "Incoming", rel.Name, src.Id, src.Title, src.ElementType));
                }
            }

            // Application Interfaces connected to ApplicationComponents (kept separate from Flows)
            if (string.Equals(src.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal) &&
                string.Equals(tgt.ElementType, ElementTypes.ArchiMateApplicationInterface, StringComparison.Ordinal))
            {
                if (!ifaceByApp.TryGetValue(src.Id, out var iMap))
                {
                    iMap = new Dictionary<Guid, LinkedModelElementRefDto>();
                    ifaceByApp[src.Id] = iMap;
                }
                iMap.TryAdd(tgt.Id, new LinkedModelElementRefDto(
                    tgt.Id, tgt.Title, tgt.ElementType, packagePaths.GetValueOrDefault(tgt.PackageId, string.Empty)));
            }
            else if (string.Equals(tgt.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal) &&
                     string.Equals(src.ElementType, ElementTypes.ArchiMateApplicationInterface, StringComparison.Ordinal))
            {
                if (!ifaceByApp.TryGetValue(tgt.Id, out var iMap))
                {
                    iMap = new Dictionary<Guid, LinkedModelElementRefDto>();
                    ifaceByApp[tgt.Id] = iMap;
                }
                iMap.TryAdd(src.Id, new LinkedModelElementRefDto(
                    src.Id, src.Title, src.ElementType, packagePaths.GetValueOrDefault(src.PackageId, string.Empty)));
            }
        }

        foreach (var (app, seeds) in techSeedsByApp.Values)
        {
            AddDerivedStructuralAncestors(app, seeds);
        }

        foreach (var (k, v) in capByApp)
        {
            graph.CapabilitiesByAppId[k] = v.Values.OrderBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ToList();
        }
        foreach (var (k, v) in appByCap)
        {
            graph.ApplicationsByCapabilityId[k] = v.Values.OrderBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ToList();
        }
        foreach (var (k, v) in techByApp)
        {
            graph.TechnologiesByAppId[k] = v.Values.OrderBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ToList();
        }
        foreach (var (k, v) in appByTech)
        {
            graph.ApplicationsByTechnologyId[k] = v.Values.OrderBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ToList();
        }
        foreach (var (k, v) in ifaceByApp)
        {
            graph.InterfacesByAppId[k] = v.Values.OrderBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ToList();
        }
        foreach (var (k, v) in flowsByApp)
        {
            graph.FlowsByAppId[k] = v
                .OrderBy(x => x.Direction, StringComparer.Ordinal)
                .ThenBy(x => x.OtherElementTitle, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return graph;
    }
}
