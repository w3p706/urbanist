using System.Globalization;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Governance;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Portfolio;

public sealed record PortfolioServiceResult<T>(
    int StatusCode,
    T? Value,
    string? ErrorMessage)
{
    public bool IsSuccess => StatusCode >= 200 && StatusCode < 300;
    public static PortfolioServiceResult<T> Ok(T value) => new(StatusCodes.Status200OK, value, null);
    public static PortfolioServiceResult<T> Fail(int statusCode, string message) => new(statusCode, default, message);
}

public sealed partial class PortfolioService
{
    private static readonly JsonSerializerOptions SnapshotJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly EaToolDbContext _db;
    private readonly ProjectAccessService _accessService;
    private readonly CollaborationNotifier _notifier;
    private readonly TimeProvider _timeProvider;

    public PortfolioService(
        EaToolDbContext db,
        ProjectAccessService accessService,
        CollaborationNotifier notifier,
        TimeProvider timeProvider)
    {
        _db = db;
        _accessService = accessService;
        _notifier = notifier;
        _timeProvider = timeProvider;
    }

    public async Task<(PortfolioConfig Config, List<PortfolioCriterion> Criteria)> EnsureInitializedAsync(
        Guid projectId,
        CancellationToken ct = default)
    {
        var config = await _db.PortfolioConfigs
            .Include(c => c.UpdatedByUser)
            .Include(c => c.ActivePlateauElement)
            .SingleOrDefaultAsync(c => c.ProjectId == projectId, ct);

        var criteria = await _db.PortfolioCriteria
            .Where(c => c.ProjectId == projectId)
            .OrderBy(c => c.Dimension)
            .ThenBy(c => c.SortOrder)
            .ThenBy(c => c.Name)
            .ToListAsync(ct);

        if (config is not null)
        {
            return (config, criteria);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var newConfig = CreateDefaultConfig(projectId, now);
        _db.PortfolioConfigs.Add(newConfig);

        var addedCriteria = new List<PortfolioCriterion>();
        if (criteria.Count == 0)
        {
            foreach (var spec in PortfolioDefaults.Criteria)
            {
                addedCriteria.Add(new PortfolioCriterion
                {
                    Id = Guid.NewGuid(),
                    ProjectId = projectId,
                    Dimension = spec.Dimension,
                    Name = spec.Name,
                    Description = spec.Description,
                    Weight = spec.Weight,
                    SortOrder = spec.SortOrder
                });
            }

            _db.PortfolioCriteria.AddRange(addedCriteria);
        }

        try
        {
            await _db.SaveChangesAsync(ct);
            return (newConfig, criteria.Count > 0 ? criteria : addedCriteria);
        }
        catch (DbUpdateException)
        {
            // Concurrent initialization race: detach pending additions and reload existing rows
            _db.Entry(newConfig).State = EntityState.Detached;
            foreach (var c in addedCriteria)
            {
                _db.Entry(c).State = EntityState.Detached;
            }

            var reloadedConfig = await _db.PortfolioConfigs
                .Include(c => c.UpdatedByUser)
                .Include(c => c.ActivePlateauElement)
                .SingleAsync(c => c.ProjectId == projectId, ct);
            var reloadedCriteria = await _db.PortfolioCriteria
                .Where(c => c.ProjectId == projectId)
                .OrderBy(c => c.Dimension)
                .ThenBy(c => c.SortOrder)
                .ThenBy(c => c.Name)
                .ToListAsync(ct);

            return (reloadedConfig, reloadedCriteria);
        }
    }

    public static PortfolioConfig CreateDefaultConfig(Guid projectId, DateTime now) =>
        new()
        {
            ProjectId = projectId,
            BusinessThreshold = PortfolioDefaults.DefaultThreshold,
            TechnicalThreshold = PortfolioDefaults.DefaultThreshold,
            InvestLabel = PortfolioDefaults.InvestLabel,
            MigrateLabel = PortfolioDefaults.MigrateLabel,
            SustainLabel = PortfolioDefaults.SustainLabel,
            RetireLabel = PortfolioDefaults.RetireLabel,
            InvestBgColor = PortfolioDefaults.InvestBgColor,
            InvestPointColor = PortfolioDefaults.InvestPointColor,
            MigrateBgColor = PortfolioDefaults.MigrateBgColor,
            MigratePointColor = PortfolioDefaults.MigratePointColor,
            SustainBgColor = PortfolioDefaults.SustainBgColor,
            SustainPointColor = PortfolioDefaults.SustainPointColor,
            RetireBgColor = PortfolioDefaults.RetireBgColor,
            RetirePointColor = PortfolioDefaults.RetirePointColor,
            DefaultSizeProperty = PortfolioSizeProperties.None,
            DefaultColorProperty = PortfolioColorProperties.EffectiveRecommendation,
            VisiblePropertiesJson = JsonSerializer.Serialize(PortfolioOptionalProperties.All, SnapshotJsonOptions),
            CurrencyCode = PortfolioDefaults.DefaultCurrencyCode,
            ReviewIntervalMonths = PortfolioDefaults.DefaultReviewIntervalMonths,
            UpdatedAt = now
        };

    public async Task<PortfolioOverviewDto> GetOverviewAsync(
        Guid projectId,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
        return await BuildOverviewAsync(projectId, config, criteria, access, ct);
    }

    public async Task<PortfolioServiceResult<PortfolioOverviewDto>> UpdateConfigAsync(
        Guid projectId,
        Guid userId,
        string userDisplayName,
        UpdatePortfolioConfigRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        if (!access.IsProjectOwnerEditor)
        {
            return PortfolioServiceResult<PortfolioOverviewDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten dürfen die Bewertungskonfiguration ändern.");
        }

        if (!ValidateConfigRequest(request, out var validationError))
        {
            return PortfolioServiceResult<PortfolioOverviewDto>.Fail(StatusCodes.Status400BadRequest, validationError!);
        }

        if (request.UpdateActivePlateau && request.ActivePlateauElementId.HasValue)
        {
            var plateauError = await ValidatePlateauReferenceAsync(projectId, request.ActivePlateauElementId.Value, ct);
            if (plateauError is not null)
            {
                return PortfolioServiceResult<PortfolioOverviewDto>.Fail(StatusCodes.Status400BadRequest, plateauError);
            }
        }

        var (config, existingCriteria) = await EnsureInitializedAsync(projectId, ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var elements = await _db.AuthoredElements
            .AsNoTracking()
            .Where(e => e.ProjectId == projectId && e.ElementType == ElementTypes.ArchiMateApplicationComponent)
            .OrderBy(e => e.Title)
            .ThenBy(e => e.Id)
            .ToListAsync(ct);

        var assessments = await _db.ApplicationAssessments
            .AsNoTracking()
            .Include(a => a.CriterionScores)
            .Where(a => a.ProjectId == projectId)
            .ToListAsync(ct);
        var assessmentByElementId = assessments.ToDictionary(a => a.ElementId);

        // Snapshot previous state before modifying config/criteria
        var prevConfigSnapshot = BuildConfigSnapshot(config, existingCriteria);
        var prevCalcByElementId = new Dictionary<Guid, PortfolioDimensionCalculation>(elements.Count);
        foreach (var el in elements)
        {
            var scoreMap = assessmentByElementId.TryGetValue(el.Id, out var a)
                ? a.CriterionScores.ToDictionary(s => s.CriterionId, s => s.Score)
                : new Dictionary<Guid, int>();
            prevCalcByElementId[el.Id] = PortfolioCalculator.Calculate(
                existingCriteria,
                scoreMap,
                config.BusinessThreshold,
                config.TechnicalThreshold);
        }

        var normalizedVisible = NormalizeVisibleProperties(request.VisibleProperties);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        config.BusinessThreshold = request.BusinessThreshold;
        config.TechnicalThreshold = request.TechnicalThreshold;
        config.InvestLabel = request.Invest.Label.Trim();
        config.InvestBgColor = request.Invest.BgColor.Trim().ToLowerInvariant();
        config.InvestPointColor = request.Invest.PointColor.Trim().ToLowerInvariant();
        config.MigrateLabel = request.Migrate.Label.Trim();
        config.MigrateBgColor = request.Migrate.BgColor.Trim().ToLowerInvariant();
        config.MigratePointColor = request.Migrate.PointColor.Trim().ToLowerInvariant();
        config.SustainLabel = request.Sustain.Label.Trim();
        config.SustainBgColor = request.Sustain.BgColor.Trim().ToLowerInvariant();
        config.SustainPointColor = request.Sustain.PointColor.Trim().ToLowerInvariant();
        config.RetireLabel = request.Retire.Label.Trim();
        config.RetireBgColor = request.Retire.BgColor.Trim().ToLowerInvariant();
        config.RetirePointColor = request.Retire.PointColor.Trim().ToLowerInvariant();
        config.DefaultSizeProperty = request.DefaultSizeProperty;
        config.DefaultColorProperty = request.DefaultColorProperty;
        config.VisiblePropertiesJson = JsonSerializer.Serialize(normalizedVisible, SnapshotJsonOptions);
        config.CurrencyCode = request.CurrencyCode.Trim().ToUpperInvariant();
        config.ReviewIntervalMonths = request.ReviewIntervalMonths;
        if (request.UpdateActivePlateau)
        {
            config.ActivePlateauElementId = request.ActivePlateauElementId;
        }
        config.UpdatedAt = now;
        config.UpdatedByUserId = userId;

        var existingById = existingCriteria.ToDictionary(c => c.Id);
        var retainedIds = new HashSet<Guid>();
        var finalCriteria = new List<PortfolioCriterion>(request.Criteria.Count);

        foreach (var input in request.Criteria)
        {
            if (input.Id.HasValue && existingById.TryGetValue(input.Id.Value, out var existing))
            {
                existing.Dimension = input.Dimension;
                existing.Name = input.Name.Trim();
                existing.Description = (input.Description ?? string.Empty).Trim();
                existing.Weight = input.Weight;
                existing.SortOrder = input.SortOrder;
                retainedIds.Add(existing.Id);
                finalCriteria.Add(existing);
            }
            else
            {
                var created = new PortfolioCriterion
                {
                    Id = input.Id.HasValue && input.Id.Value != Guid.Empty && !existingById.ContainsKey(input.Id.Value)
                        ? input.Id.Value
                        : Guid.NewGuid(),
                    ProjectId = projectId,
                    Dimension = input.Dimension,
                    Name = input.Name.Trim(),
                    Description = (input.Description ?? string.Empty).Trim(),
                    Weight = input.Weight,
                    SortOrder = input.SortOrder
                };
                _db.PortfolioCriteria.Add(created);
                retainedIds.Add(created.Id);
                finalCriteria.Add(created);
            }
        }

        var removedCriteria = existingCriteria.Where(c => !retainedIds.Contains(c.Id)).ToList();
        if (removedCriteria.Count > 0)
        {
            _db.PortfolioCriteria.RemoveRange(removedCriteria);
        }

        var orderedFinalCriteria = finalCriteria
            .OrderBy(c => c.Dimension)
            .ThenBy(c => c.SortOrder)
            .ThenBy(c => c.Name)
            .ToList();

        var newConfigSnapshot = BuildConfigSnapshot(config, orderedFinalCriteria);
        var normalizedJustification = string.IsNullOrWhiteSpace(request.Justification) ? null : request.Justification.Trim();

        _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            ElementId = null,
            ElementTitleSnapshot = "Bewertungskonfiguration",
            ChangeType = PortfolioHistoryChangeTypes.ConfigurationUpdated,
            ChangedAt = now,
            ChangedByUserId = userId,
            ChangedByDisplayName = userDisplayName,
            Summary = BuildConfigChangeSummary(config, orderedFinalCriteria),
            PreviousValueJson = JsonSerializer.Serialize(prevConfigSnapshot, SnapshotJsonOptions),
            NewValueJson = JsonSerializer.Serialize(newConfigSnapshot, SnapshotJsonOptions),
            Justification = normalizedJustification
        });

        // Trace automatic reclassification impacts per application without touching manual recommendations
        var retainedCriteriaIds = orderedFinalCriteria.Select(c => c.Id).ToHashSet();
        foreach (var el in elements)
        {
            var prevCalc = prevCalcByElementId[el.Id];
            var manualRec = assessmentByElementId.TryGetValue(el.Id, out var a) ? a.ManualRecommendation : null;
            var filteredScores = a is not null
                ? a.CriterionScores
                    .Where(s => retainedCriteriaIds.Contains(s.CriterionId))
                    .ToDictionary(s => s.CriterionId, s => s.Score)
                : new Dictionary<Guid, int>();

            var newCalc = PortfolioCalculator.Calculate(
                orderedFinalCriteria,
                filteredScores,
                config.BusinessThreshold,
                config.TechnicalThreshold);

            if (prevCalc.BusinessScore != newCalc.BusinessScore ||
                prevCalc.TechnicalScore != newCalc.TechnicalScore ||
                !string.Equals(prevCalc.AutoRecommendation, newCalc.AutoRecommendation, StringComparison.Ordinal))
            {
                _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
                {
                    Id = Guid.NewGuid(),
                    ProjectId = projectId,
                    ElementId = el.Id,
                    ElementTitleSnapshot = el.Title,
                    ChangeType = PortfolioHistoryChangeTypes.AutoReclassifiedByConfig,
                    ChangedAt = now,
                    ChangedByUserId = userId,
                    ChangedByDisplayName = userDisplayName,
                    Summary = $"Automatische Neuberechnung nach Konfigurationsänderung: {FormatRecommendationLabel(prevCalc.AutoRecommendation, config)} -> {FormatRecommendationLabel(newCalc.AutoRecommendation, config)}",
                    PreviousValueJson = JsonSerializer.Serialize(new
                    {
                        businessScore = prevCalc.BusinessScore,
                        technicalScore = prevCalc.TechnicalScore,
                        autoRecommendation = prevCalc.AutoRecommendation,
                        manualRecommendation = manualRec
                    }, SnapshotJsonOptions),
                    NewValueJson = JsonSerializer.Serialize(new
                    {
                        businessScore = newCalc.BusinessScore,
                        technicalScore = newCalc.TechnicalScore,
                        autoRecommendation = newCalc.AutoRecommendation,
                        manualRecommendation = manualRec
                    }, SnapshotJsonOptions),
                    Justification = normalizedJustification
                });
            }
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var overview = await BuildOverviewAsync(projectId, config, orderedFinalCriteria, access, ct, userDisplayName);
        await _notifier.PortfolioConfigUpdatedAsync(
            projectId,
            new PortfolioConfigUpdatedEventDto(projectId, overview.Config),
            ct);

        return PortfolioServiceResult<PortfolioOverviewDto>.Ok(overview);
    }

    public async Task<PortfolioServiceResult<ApplicationPortfolioItemDto>> UpdateAssessmentScoresAsync(
        Guid projectId,
        Guid elementId,
        Guid userId,
        string userDisplayName,
        UpdateApplicationAssessmentRequest request,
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
                "Nur Elemente vom Typ ArchiMate Application Component können im Applikationsportfolio bewertet werden.");
        }

        if (!await _accessService.CanEditEntityContentAsync(access, projectId, element.PackageId, element.OwnerUserId, ct))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Keine Schreibberechtigung für das Abteilungs-Package dieser Applikation.");
        }

        if (request.Scores is null)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Bewertungsliste darf nicht leer sein.");
        }

        if (request.Justification is { Length: > 2000 })
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Begründung darf maximal 2000 Zeichen lang sein.");
        }

        var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
        var criteriaById = criteria.ToDictionary(c => c.Id);

        var seenIds = new HashSet<Guid>();
        foreach (var item in request.Scores)
        {
            if (!seenIds.Add(item.CriterionId))
            {
                return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    $"Doppelter Eintrag für Kriterium '{item.CriterionId:D}'.");
            }

            if (!criteriaById.ContainsKey(item.CriterionId))
            {
                return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    $"Bewertungskriterium '{item.CriterionId:D}' existiert in diesem Workspace nicht.");
            }

            if (item.Score.HasValue && (item.Score.Value < 1 || item.Score.Value > 5))
            {
                return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    "Bewertungswerte müssen zwischen 1 (Sehr gering) und 5 (Sehr hoch) oder leer (Nicht bewertet) sein.");
            }
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var assessment = await _db.ApplicationAssessments
            .Include(a => a.CriterionScores)
            .Include(a => a.ManualUpdatedByUser)
            .Include(a => a.LastAssessedByUser)
            .SingleOrDefaultAsync(a => a.ProjectId == projectId && a.ElementId == elementId, ct);

        var prevScoreMap = assessment is not null
            ? assessment.CriterionScores.ToDictionary(s => s.CriterionId, s => s.Score)
            : new Dictionary<Guid, int>();

        var prevCalc = PortfolioCalculator.Calculate(
            criteria,
            prevScoreMap,
            config.BusinessThreshold,
            config.TechnicalThreshold);

        if (assessment is null)
        {
            assessment = new ApplicationAssessment
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = elementId,
                UpdatedAt = now
            };
            _db.ApplicationAssessments.Add(assessment);
        }

        var existingScoreRows = assessment.CriterionScores.ToDictionary(s => s.CriterionId);
        foreach (var input in request.Scores)
        {
            if (input.Score.HasValue)
            {
                if (existingScoreRows.TryGetValue(input.CriterionId, out var row))
                {
                    row.Score = input.Score.Value;
                }
                else
                {
                    var newRow = new ApplicationCriterionScore
                    {
                        Id = Guid.NewGuid(),
                        AssessmentId = assessment.Id,
                        CriterionId = input.CriterionId,
                        Score = input.Score.Value
                    };
                    assessment.CriterionScores.Add(newRow);
                    _db.ApplicationCriterionScores.Add(newRow);
                }
            }
            else if (existingScoreRows.TryGetValue(input.CriterionId, out var rowToDelete))
            {
                assessment.CriterionScores.Remove(rowToDelete);
                _db.ApplicationCriterionScores.Remove(rowToDelete);
            }
        }

        assessment.LastAssessedAt = now;
        assessment.LastAssessedByUserId = userId;
        assessment.UpdatedAt = now;

        var newScoreMap = assessment.CriterionScores.ToDictionary(s => s.CriterionId, s => s.Score);
        var newCalc = PortfolioCalculator.Calculate(
            criteria,
            newScoreMap,
            config.BusinessThreshold,
            config.TechnicalThreshold);

        var prevSnapshot = BuildAssessmentScoreSnapshot(criteria, prevScoreMap, prevCalc, assessment.ManualRecommendation);
        var newSnapshot = BuildAssessmentScoreSnapshot(criteria, newScoreMap, newCalc, assessment.ManualRecommendation);

        var normalizedJustification = string.IsNullOrWhiteSpace(request.Justification) ? null : request.Justification.Trim();
        _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            ElementId = elementId,
            ElementTitleSnapshot = element.Title,
            ChangeType = PortfolioHistoryChangeTypes.ScoresUpdated,
            ChangedAt = now,
            ChangedByUserId = userId,
            ChangedByDisplayName = userDisplayName,
            Summary = BuildScoreChangeSummary(prevCalc, newCalc, config),
            PreviousValueJson = JsonSerializer.Serialize(prevSnapshot, SnapshotJsonOptions),
            NewValueJson = JsonSerializer.Serialize(newSnapshot, SnapshotJsonOptions),
            Justification = normalizedJustification
        });

        await _db.SaveChangesAsync(ct);

        var itemDto = await BuildSingleItemAsync(projectId, element, assessment, config, criteria, access, userDisplayName, ct);
        await _notifier.PortfolioAssessmentUpdatedAsync(
            projectId,
            new PortfolioAssessmentUpdatedEventDto(projectId, itemDto),
            ct);

        return PortfolioServiceResult<ApplicationPortfolioItemDto>.Ok(itemDto);
    }

    public async Task<PortfolioServiceResult<ApplicationPortfolioItemDto>> UpdateManualRecommendationAsync(
        Guid projectId,
        Guid elementId,
        Guid userId,
        string userDisplayName,
        UpdateManualRecommendationRequest request,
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
                "Nur Elemente vom Typ ArchiMate Application Component können im Applikationsportfolio klassifiziert werden.");
        }

        if (!await _accessService.CanEditEntityContentAsync(access, projectId, element.PackageId, element.OwnerUserId, ct))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Keine Schreibberechtigung für das Abteilungs-Package dieser Applikation.");
        }

        var normalizedRecommendation = string.IsNullOrWhiteSpace(request.ManualRecommendation)
            ? null
            : request.ManualRecommendation.Trim();

        if (normalizedRecommendation is not null && !PortfolioRecommendations.IsAssignable(normalizedRecommendation))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                $"Ungültige Handlungsempfehlung '{normalizedRecommendation}'. Erlaubt: Invest, Migrate, Sustain, Retire.");
        }

        var normalizedJustification = (request.Justification ?? string.Empty).Trim();
        if (normalizedJustification.Length > 2000)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Begründung darf maximal 2000 Zeichen lang sein.");
        }

        if (normalizedRecommendation is not null && string.IsNullOrWhiteSpace(normalizedJustification))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Für eine manuelle Handlungsempfehlung ist eine Begründung erforderlich.");
        }

        var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var assessment = await _db.ApplicationAssessments
            .Include(a => a.CriterionScores)
            .Include(a => a.ManualUpdatedByUser)
            .Include(a => a.LastAssessedByUser)
            .SingleOrDefaultAsync(a => a.ProjectId == projectId && a.ElementId == elementId, ct);

        if (assessment is null)
        {
            assessment = new ApplicationAssessment
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = elementId,
                UpdatedAt = now
            };
            _db.ApplicationAssessments.Add(assessment);
        }

        var scoreMap = assessment.CriterionScores.ToDictionary(s => s.CriterionId, s => s.Score);
        var calc = PortfolioCalculator.Calculate(criteria, scoreMap, config.BusinessThreshold, config.TechnicalThreshold);

        var prevManual = assessment.ManualRecommendation;
        var prevJustification = assessment.ManualJustification;

        assessment.ManualRecommendation = normalizedRecommendation;
        assessment.ManualJustification = normalizedRecommendation is not null ? normalizedJustification : string.Empty;
        assessment.ManualUpdatedAt = now;
        assessment.ManualUpdatedByUserId = userId;
        assessment.UpdatedAt = now;

        var prevLabel = prevManual is not null
            ? FormatRecommendationLabel(prevManual, config)
            : $"Automatisch ({FormatRecommendationLabel(calc.AutoRecommendation, config)})";
        var newLabel = normalizedRecommendation is not null
            ? FormatRecommendationLabel(normalizedRecommendation, config)
            : $"Automatisch ({FormatRecommendationLabel(calc.AutoRecommendation, config)})";

        _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            ElementId = elementId,
            ElementTitleSnapshot = element.Title,
            ChangeType = PortfolioHistoryChangeTypes.ManualRecommendationUpdated,
            ChangedAt = now,
            ChangedByUserId = userId,
            ChangedByDisplayName = userDisplayName,
            Summary = normalizedRecommendation is not null
                ? $"Manuelle Handlungsempfehlung gesetzt: {prevLabel} -> {newLabel}"
                : $"Manuelle Handlungsempfehlung aufgehoben: {prevLabel} -> {newLabel}",
            PreviousValueJson = JsonSerializer.Serialize(new
            {
                manualRecommendation = prevManual,
                manualJustification = prevJustification,
                autoRecommendation = calc.AutoRecommendation,
                businessScore = calc.BusinessScore,
                technicalScore = calc.TechnicalScore
            }, SnapshotJsonOptions),
            NewValueJson = JsonSerializer.Serialize(new
            {
                manualRecommendation = normalizedRecommendation,
                manualJustification = assessment.ManualJustification,
                autoRecommendation = calc.AutoRecommendation,
                businessScore = calc.BusinessScore,
                technicalScore = calc.TechnicalScore
            }, SnapshotJsonOptions),
            Justification = string.IsNullOrWhiteSpace(normalizedJustification) ? null : normalizedJustification
        });

        await _db.SaveChangesAsync(ct);

        var itemDto = await BuildSingleItemAsync(projectId, element, assessment, config, criteria, access, userDisplayName, ct);
        await _notifier.PortfolioAssessmentUpdatedAsync(
            projectId,
            new PortfolioAssessmentUpdatedEventDto(projectId, itemDto),
            ct);

        return PortfolioServiceResult<ApplicationPortfolioItemDto>.Ok(itemDto);
    }

    public async Task<PortfolioServiceResult<ApplicationPortfolioItemDto>> PatchMetadataAsync(
        Guid projectId,
        Guid elementId,
        Guid userId,
        string userDisplayName,
        PatchPortfolioMetadataRequest request,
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
                "Nur Elemente vom Typ ArchiMate Application Component verfügen über Applikationsportfolio-Eigenschaften.");
        }

        if (!await _accessService.CanEditEntityContentAsync(access, projectId, element.PackageId, element.OwnerUserId, ct))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Keine Schreibberechtigung für das Abteilungs-Package dieser Applikation.");
        }

        if (request.AnnualOperatingCostSpecified && request.AnnualOperatingCost.HasValue && request.AnnualOperatingCost.Value < 0m)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Jährliche Betriebskosten dürfen nicht negativ sein.");
        }

        string? normalizedCriticality = null;
        if (request.BusinessCriticalitySpecified && !string.IsNullOrWhiteSpace(request.BusinessCriticality))
        {
            normalizedCriticality = request.BusinessCriticality.Trim();
            if (!PortfolioCriticalities.IsValid(normalizedCriticality))
            {
                return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    $"Ungültige Geschäftskritikalität '{normalizedCriticality}'.");
            }
        }

        string? normalizedLifecycle = null;
        if (request.LifecycleStatusSpecified && !string.IsNullOrWhiteSpace(request.LifecycleStatus))
        {
            normalizedLifecycle = request.LifecycleStatus.Trim();
            if (!PortfolioLifecycleStatuses.IsValid(normalizedLifecycle))
            {
                return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    $"Ungültiger Lebenszyklusstatus '{normalizedLifecycle}'.");
            }
        }

        var normalizedOrgUnit = request.OrganizationalUnitSpecified ? (request.OrganizationalUnit ?? string.Empty).Trim() : null;
        var normalizedCategory = request.ApplicationCategorySpecified ? (request.ApplicationCategory ?? string.Empty).Trim() : null;

        if ((normalizedOrgUnit is { Length: > 200 }) ||
            (normalizedCategory is { Length: > 200 }))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Organisationseinheit und Applikationskategorie dürfen jeweils maximal 200 Zeichen lang sein.");
        }

        // Owner consolidation: ModelElement.OwnerUserId is the single source of truth.
        // Legacy free-text "owner" values are resolved to exactly one active project member (e-mail / display name).
        var ownerChangeRequested = false;
        string? legacyOwnerText = null; // set => write legacy free-text column
        Guid? requestedOwnerUserId = element.OwnerUserId;
        IReadOnlyList<AssignableOwnerDto>? projectMembers = null;
        if (request.OwnerUserIdSpecified || request.OwnerSpecified)
        {
            var ownership = new OwnershipService(_db);
            projectMembers = await ownership.GetAssignableOwnersAsync(projectId, ct);

            if (request.OwnerUserIdSpecified)
            {
                requestedOwnerUserId = request.OwnerUserId;
                legacyOwnerText = string.Empty;
            }
            else
            {
                var ownerText = (request.Owner ?? string.Empty).Trim();
                if (ownerText.Length > 200)
                {
                    return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                        StatusCodes.Status400BadRequest,
                        "Der Owner darf maximal 200 Zeichen lang sein.");
                }

                legacyOwnerText = string.Empty;
                if (ownerText.Length == 0)
                {
                    requestedOwnerUserId = null;
                }
                else
                {
                    var matches = projectMembers
                        .Where(m => string.Equals(m.Email, ownerText, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(m.DisplayName, ownerText, StringComparison.OrdinalIgnoreCase))
                        .Select(m => m.UserId)
                        .Distinct()
                        .ToList();
                    if (matches.Count == 1)
                    {
                        requestedOwnerUserId = matches[0];
                    }
                    else
                    {
                        // Not resolvable to a project member: keep as legacy free-text hint, no personal owner.
                        requestedOwnerUserId = null;
                        legacyOwnerText = ownerText;
                    }
                }
            }

            ownerChangeRequested = requestedOwnerUserId != element.OwnerUserId;
            if (ownerChangeRequested)
            {
                var pkgOwners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
                if (!access.CanAssignOwner(pkgOwners.GetValueOrDefault(element.PackageId)))
                {
                    return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                        StatusCodes.Status403Forbidden,
                        "Den Owner dürfen nur Mitglieder der zuständigen Abteilung mit der Rolle Bearbeiten neu vergeben.");
                }

                if (requestedOwnerUserId.HasValue && projectMembers.All(m => m.UserId != requestedOwnerUserId.Value))
                {
                    return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                        StatusCodes.Status400BadRequest,
                        "Als Owner können nur aktive Benutzer mit Zugriff auf diesen Workspace eingetragen werden.");
                }
            }
        }

        var previousOwnerName = element.OwnerUserId.HasValue
            ? await _db.Users.AsNoTracking().Where(u => u.Id == element.OwnerUserId.Value).Select(u => u.DisplayName).SingleOrDefaultAsync(ct)
            : null;
        var newOwnerName = ownerChangeRequested
            ? (requestedOwnerUserId.HasValue ? projectMembers!.First(m => m.UserId == requestedOwnerUserId.Value).DisplayName : null)
            : previousOwnerName;

        DateOnly? parsedEol = null;
        if (request.EndOfLifeDateSpecified &&
            !TryParseIsoDate(request.EndOfLifeDate, "EoL-Datum", out parsedEol, out var eolError))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, eolError!);
        }

        DateOnly? parsedIntro = null;
        if (request.ActualIntroductionDateSpecified &&
            !TryParseIsoDate(request.ActualIntroductionDate, "Tatsächliches Einführungsdatum", out parsedIntro, out var introError))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, introError!);
        }

        DateOnly? parsedRetire = null;
        if (request.ActualRetirementDateSpecified &&
            !TryParseIsoDate(request.ActualRetirementDate, "Tatsächliches Stilllegungsdatum", out parsedRetire, out var retireError))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, retireError!);
        }

        var plannedInputs = new (bool Specified, string? Raw, string Label)[]
        {
            (request.PlannedIntroductionStartDateSpecified, request.PlannedIntroductionStartDate, PlannedDateLabels[0]),
            (request.PlannedGoLiveDateSpecified, request.PlannedGoLiveDate, PlannedDateLabels[1]),
            (request.PlannedPhaseOutStartDateSpecified, request.PlannedPhaseOutStartDate, PlannedDateLabels[2]),
            (request.PlannedRetirementDateSpecified, request.PlannedRetirementDate, PlannedDateLabels[3])
        };
        var parsedPlanned = new DateOnly?[4];
        for (var i = 0; i < plannedInputs.Length; i++)
        {
            if (plannedInputs[i].Specified &&
                !TryParseIsoDate(plannedInputs[i].Raw, plannedInputs[i].Label, out parsedPlanned[i], out var plannedError))
            {
                return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, plannedError!);
            }
        }

        if (request.Justification is { Length: > 2000 })
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Begründung darf maximal 2000 Zeichen lang sein.");
        }

        var requestedRetiredWithoutSuccessor = request.RetiredWithoutSuccessorSpecified
            ? request.RetiredWithoutSuccessor ?? false
            : (bool?)null;
        if (requestedRetiredWithoutSuccessor == true &&
            await _db.ApplicationSuccessions.AnyAsync(s => s.ProjectId == projectId && s.PredecessorElementId == elementId, ct))
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "«Ersatzlose Stilllegung» ist nicht möglich, solange Nachfolger zugeordnet sind. Entferne zuerst alle Zuordnungen unter «Wird abgelöst durch».");
        }

        var (config, criteria) = await EnsureInitializedAsync(projectId, ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var assessment = await _db.ApplicationAssessments
            .Include(a => a.CriterionScores)
            .Include(a => a.ManualUpdatedByUser)
            .Include(a => a.LastAssessedByUser)
            .SingleOrDefaultAsync(a => a.ProjectId == projectId && a.ElementId == elementId, ct);

        if (assessment is null)
        {
            assessment = new ApplicationAssessment
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = elementId,
                UpdatedAt = now
            };
            _db.ApplicationAssessments.Add(assessment);
        }

        var effectivePlanned = new[]
        {
            request.PlannedIntroductionStartDateSpecified ? parsedPlanned[0] : assessment.PlannedIntroductionStartDate,
            request.PlannedGoLiveDateSpecified ? parsedPlanned[1] : assessment.PlannedGoLiveDate,
            request.PlannedPhaseOutStartDateSpecified ? parsedPlanned[2] : assessment.PlannedPhaseOutStartDate,
            request.PlannedRetirementDateSpecified ? parsedPlanned[3] : assessment.PlannedRetirementDate
        };
        var orderError = ValidatePlannedDatesOrder(effectivePlanned);
        if (orderError is not null)
        {
            return PortfolioServiceResult<ApplicationPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, orderError);
        }

        var prevMeta = new
        {
            annualOperatingCost = assessment.AnnualOperatingCost,
            businessCriticality = assessment.BusinessCriticality,
            lifecycleStatus = assessment.LifecycleStatus,
            organizationalUnit = assessment.OrganizationalUnit,
            applicationCategory = assessment.ApplicationCategory,
            owner = previousOwnerName ?? assessment.Owner,
            endOfLifeDate = assessment.EndOfLifeDate,
            actualIntroductionDate = assessment.ActualIntroductionDate,
            actualRetirementDate = assessment.ActualRetirementDate,
            plannedIntroductionStartDate = assessment.PlannedIntroductionStartDate,
            plannedGoLiveDate = assessment.PlannedGoLiveDate,
            plannedPhaseOutStartDate = assessment.PlannedPhaseOutStartDate,
            plannedRetirementDate = assessment.PlannedRetirementDate,
            retiredWithoutSuccessor = assessment.RetiredWithoutSuccessor
        };

        var changedFields = new List<string>();
        if (request.AnnualOperatingCostSpecified && assessment.AnnualOperatingCost != request.AnnualOperatingCost)
        {
            assessment.AnnualOperatingCost = request.AnnualOperatingCost;
            changedFields.Add("Jährliche Betriebskosten");
        }
        if (request.BusinessCriticalitySpecified && assessment.BusinessCriticality != normalizedCriticality)
        {
            assessment.BusinessCriticality = normalizedCriticality;
            changedFields.Add("Geschäftskritikalität");
        }
        if (request.LifecycleStatusSpecified && assessment.LifecycleStatus != normalizedLifecycle)
        {
            assessment.LifecycleStatus = normalizedLifecycle;
            changedFields.Add("Lebenszyklusstatus");
        }
        if (request.OrganizationalUnitSpecified && assessment.OrganizationalUnit != normalizedOrgUnit!)
        {
            assessment.OrganizationalUnit = normalizedOrgUnit!;
            changedFields.Add("Organisationseinheit");
        }
        if (request.ApplicationCategorySpecified && assessment.ApplicationCategory != normalizedCategory!)
        {
            assessment.ApplicationCategory = normalizedCategory!;
            changedFields.Add("Applikationskategorie");
        }
        if (ownerChangeRequested)
        {
            changedFields.Add("Owner");
        }
        if (legacyOwnerText is not null && assessment.Owner != legacyOwnerText)
        {
            assessment.Owner = legacyOwnerText;
            if (!ownerChangeRequested) changedFields.Add("Owner");
        }
        if (request.EndOfLifeDateSpecified && assessment.EndOfLifeDate != parsedEol)
        {
            assessment.EndOfLifeDate = parsedEol;
            changedFields.Add("EoL-Datum");
        }
        if (request.ActualIntroductionDateSpecified && assessment.ActualIntroductionDate != parsedIntro)
        {
            assessment.ActualIntroductionDate = parsedIntro;
            changedFields.Add("Einführungsdatum");
        }
        if (request.ActualRetirementDateSpecified && assessment.ActualRetirementDate != parsedRetire)
        {
            assessment.ActualRetirementDate = parsedRetire;
            changedFields.Add("Stilllegungsdatum");
        }
        if (request.PlannedIntroductionStartDateSpecified && assessment.PlannedIntroductionStartDate != parsedPlanned[0])
        {
            assessment.PlannedIntroductionStartDate = parsedPlanned[0];
            changedFields.Add("Geplanter Beginn der Einführung");
        }
        if (request.PlannedGoLiveDateSpecified && assessment.PlannedGoLiveDate != parsedPlanned[1])
        {
            assessment.PlannedGoLiveDate = parsedPlanned[1];
            changedFields.Add("Geplanter Produktivstart");
        }
        if (request.PlannedPhaseOutStartDateSpecified && assessment.PlannedPhaseOutStartDate != parsedPlanned[2])
        {
            assessment.PlannedPhaseOutStartDate = parsedPlanned[2];
            changedFields.Add("Geplanter Beginn des Phase-outs");
        }
        if (request.PlannedRetirementDateSpecified && assessment.PlannedRetirementDate != parsedPlanned[3])
        {
            assessment.PlannedRetirementDate = parsedPlanned[3];
            changedFields.Add("Geplante Stilllegung");
        }
        if (requestedRetiredWithoutSuccessor.HasValue && assessment.RetiredWithoutSuccessor != requestedRetiredWithoutSuccessor.Value)
        {
            assessment.RetiredWithoutSuccessor = requestedRetiredWithoutSuccessor.Value;
            changedFields.Add("Ersatzlose Stilllegung");
        }

        assessment.UpdatedAt = now;

        if (changedFields.Count > 0)
        {
            var newMeta = new
            {
                annualOperatingCost = assessment.AnnualOperatingCost,
                businessCriticality = assessment.BusinessCriticality,
                lifecycleStatus = assessment.LifecycleStatus,
                organizationalUnit = assessment.OrganizationalUnit,
                applicationCategory = assessment.ApplicationCategory,
                owner = newOwnerName ?? assessment.Owner,
                endOfLifeDate = assessment.EndOfLifeDate,
                actualIntroductionDate = assessment.ActualIntroductionDate,
                actualRetirementDate = assessment.ActualRetirementDate,
                plannedIntroductionStartDate = assessment.PlannedIntroductionStartDate,
                plannedGoLiveDate = assessment.PlannedGoLiveDate,
                plannedPhaseOutStartDate = assessment.PlannedPhaseOutStartDate,
                plannedRetirementDate = assessment.PlannedRetirementDate,
                retiredWithoutSuccessor = assessment.RetiredWithoutSuccessor
            };

            _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = elementId,
                ElementTitleSnapshot = element.Title,
                ChangeType = PortfolioHistoryChangeTypes.MetadataUpdated,
                ChangedAt = now,
                ChangedByUserId = userId,
                ChangedByDisplayName = userDisplayName,
                Summary = $"Applikationseigenschaften aktualisiert: {string.Join(", ", changedFields)}",
                PreviousValueJson = JsonSerializer.Serialize(prevMeta, SnapshotJsonOptions),
                NewValueJson = JsonSerializer.Serialize(newMeta, SnapshotJsonOptions),
                Justification = string.IsNullOrWhiteSpace(request.Justification) ? null : request.Justification.Trim()
            });
        }

        await _db.SaveChangesAsync(ct);

        if (ownerChangeRequested)
        {
            await _db.AuthoredElements
                .Where(e => e.Id == elementId && e.ProjectId == projectId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(e => e.OwnerUserId, requestedOwnerUserId)
                    .SetProperty(e => e.UpdatedAt, now), ct);

            var refreshed = await _db.AuthoredElements
                .AsNoTracking()
                .Include(e => e.Tags)
                .Include(e => e.LastReviewedByUser)
                .Include(e => e.OwnerUser)
                .SingleAsync(e => e.Id == elementId && e.ProjectId == projectId, ct);
            element = refreshed;
            await _notifier.ElementUpdatedAsync(projectId, refreshed.ToDto(), ct);
        }

        var itemDto = await BuildSingleItemAsync(projectId, element, assessment, config, criteria, access, userDisplayName, ct);
        await _notifier.PortfolioAssessmentUpdatedAsync(
            projectId,
            new PortfolioAssessmentUpdatedEventDto(projectId, itemDto),
            ct);

        return PortfolioServiceResult<ApplicationPortfolioItemDto>.Ok(itemDto);
    }

    public async Task<IReadOnlyList<PortfolioHistoryEntryDto>> GetHistoryAsync(
        Guid projectId,
        Guid? elementId,
        string? changeType,
        int limit,
        CancellationToken ct = default)
    {
        var clampedLimit = Math.Clamp(limit <= 0 ? 100 : limit, 1, 500);
        var query = _db.PortfolioHistoryEntries
            .AsNoTracking()
            .Where(h => h.ProjectId == projectId);

        if (elementId.HasValue)
        {
            query = query.Where(h => h.ElementId == elementId.Value);
        }

        if (!string.IsNullOrWhiteSpace(changeType) && PortfolioHistoryChangeTypes.IsValid(changeType.Trim()))
        {
            var normalized = changeType.Trim();
            query = query.Where(h => h.ChangeType == normalized);
        }

        var entries = await query
            .OrderByDescending(h => h.ChangedAt)
            .ThenByDescending(h => h.Id)
            .Take(clampedLimit)
            .ToListAsync(ct);

        return entries.Select(h => new PortfolioHistoryEntryDto(
            h.Id,
            h.ProjectId,
            h.ElementId,
            h.ElementTitleSnapshot,
            h.ChangeType,
            h.ChangedAt,
            h.ChangedByUserId,
            h.ChangedByDisplayName,
            h.Summary,
            h.PreviousValueJson,
            h.NewValueJson,
            h.Justification)).ToList();
    }

    // =========================================================================
    // Helpers & Projections
    // =========================================================================

    private async Task<PortfolioOverviewDto> BuildOverviewAsync(
        Guid projectId,
        PortfolioConfig config,
        IReadOnlyList<PortfolioCriterion> criteria,
        ProjectAccessResult access,
        CancellationToken ct,
        string? updatedByDisplayNameOverride = null)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);
        var projectElements = await _db.ModelElements
            .AsNoTracking()
            .Include(e => e.LastReviewedByUser)
            .Include(e => e.OwnerUser)
            .Where(e => e.ProjectId == projectId)
            .OrderBy(e => e.Title)
            .ThenBy(e => e.Id)
            .ToListAsync(ct);

        var allElements = projectElements
            .Where(e => e.CatalogEntryId == null)
            .ToList();

        var allRelationships = await _db.ModelRelationships.ElementToElement()
            .AsNoTracking()
            .Where(r => r.ProjectId == projectId)
            .ToListAsync(ct);

        var assessments = await _db.ApplicationAssessments
            .AsNoTracking()
            .Include(a => a.CriterionScores)
            .Include(a => a.ManualUpdatedByUser)
            .Include(a => a.LastAssessedByUser)
            .Where(a => a.ProjectId == projectId)
            .ToListAsync(ct);
        var assessmentByElementId = assessments.ToDictionary(a => a.ElementId);

        var capAssessments = await _db.CapabilityAssessments
            .AsNoTracking()
            .Include(a => a.LastAssessedByUser)
            .Where(a => a.ProjectId == projectId)
            .ToListAsync(ct);
        var capAssessmentsById = capAssessments.ToDictionary(a => a.ElementId);

        var capDecisions = await _db.CapabilityPlateauDecisions
            .AsNoTracking()
            .Include(d => d.PlateauElement)
            .Include(d => d.UpdatedByUser)
            .Where(d => d.ProjectId == projectId)
            .ToListAsync(ct);
        var capDecisionsByCapId = capDecisions
            .GroupBy(d => d.ElementId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var plateauStatuses = await _db.ApplicationPlateauStatuses
            .AsNoTracking()
            .Include(s => s.PlateauElement)
            .Include(s => s.UpdatedByUser)
            .Where(s => s.ProjectId == projectId)
            .ToListAsync(ct);
        var plateauStatusesByAppId = plateauStatuses
            .GroupBy(s => s.ElementId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var exceptions = await _db.ApplicationExceptions
            .AsNoTracking()
            .Include(ex => ex.LinkedElement)
            .Include(ex => ex.UpdatedByUser)
            .Where(ex => ex.ProjectId == projectId)
            .OrderBy(ex => ex.ClosedAt.HasValue)
            .ThenBy(ex => ex.ExpiresAt)
            .ThenByDescending(ex => ex.CreatedAt)
            .ToListAsync(ct);
        var exceptionsByAppId = exceptions
            .GroupBy(ex => ex.ElementId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var packagePaths = await BuildPackagePathMapAsync(projectId, ct);
        var packageOwners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
        var graph = BuildStewardshipGraph(projectElements, allRelationships, packagePaths);
        var successionLookup = await LoadSuccessionLookupAsync(projectId, allElements, packagePaths, null, ct);
        var retiredAppIds = assessments
            .Where(a => a.LifecycleStatus == PortfolioLifecycleStatuses.Retired)
            .Select(a => a.ElementId)
            .ToHashSet();
        var costAllocation = ComputeCostAllocation(graph, allElements, retiredAppIds);

        var appElements = allElements
            .Where(e => string.Equals(e.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal))
            .ToList();

        var items = new List<ApplicationPortfolioItemDto>(appElements.Count);
        foreach (var el in appElements)
        {
            assessmentByElementId.TryGetValue(el.Id, out var assessment);
            var canEdit = access.CanEditEntityContent(packageOwners.GetValueOrDefault(el.PackageId), el.OwnerUserId);
            var pkgPath = packagePaths.GetValueOrDefault(el.PackageId, string.Empty);
            plateauStatusesByAppId.TryGetValue(el.Id, out var appPlateaus);
            exceptionsByAppId.TryGetValue(el.Id, out var appExceptions);
            items.Add(ProjectItem(
                el,
                assessment,
                config,
                criteria,
                pkgPath,
                canEdit,
                now,
                appPlateaus,
                appExceptions,
                graph,
                successors: successionLookup.SuccessorsOf(el.Id),
                predecessors: successionLookup.PredecessorsOf(el.Id),
                costAllocation: costAllocation));
        }

        var technologies = allElements
            .Where(e => TechnologyElementTypes.IsSupported(e.ElementType))
            .Select(el => ProjectTechnologyItem(
                el,
                packagePaths.GetValueOrDefault(el.PackageId, string.Empty),
                access.CanEditEntityContent(packageOwners.GetValueOrDefault(el.PackageId), el.OwnerUserId),
                graph,
                allocation: costAllocation))
            .ToList();

        var plateaus = allElements
            .Where(e => string.Equals(e.ElementType, ElementTypes.ArchiMatePlateau, StringComparison.Ordinal))
            .Select(e => new PlateauOptionDto(e.Id, e.Title, packagePaths.GetValueOrDefault(e.PackageId, string.Empty)))
            .ToList();

        var exceptionLinkTargets = allElements
            .Where(e => ExceptionLinkElementTypes.IsAllowed(e.ElementType))
            .Select(e => new ExceptionLinkTargetOptionDto(e.Id, e.Title, e.ElementType, packagePaths.GetValueOrDefault(e.PackageId, string.Empty)))
            .ToList();

        var capabilityCoverage = projectElements
            .Where(e => string.Equals(e.ElementType, ElementTypes.ArchiMateCapability, StringComparison.Ordinal))
            .Select(cap =>
            {
                var apps = graph.ApplicationsByCapabilityId.GetValueOrDefault(cap.Id) ?? [];
                return new CapabilityCoverageItemDto(
                    ElementId: cap.Id,
                    Title: cap.Title,
                    PackagePath: packagePaths.GetValueOrDefault(cap.PackageId, string.Empty),
                    RealizingApplications: apps,
                    IsRedundant: apps.Count > 1,
                    IsUncovered: apps.Count == 0);
            })
            .ToList();

        var appItemsById = items.ToDictionary(i => i.ElementId);
        var capabilities = BuildCapabilityPortfolioItems(
            projectElements,
            allRelationships,
            appItemsById,
            config,
            capAssessmentsById,
            capDecisionsByCapId,
            graph,
            packagePaths,
            packageOwners,
            access,
            today);

        var modelReviews = allElements
            .Select(el => new ModelElementReviewItemDto(
                ElementId: el.Id,
                PackageId: el.PackageId,
                PackagePath: packagePaths.GetValueOrDefault(el.PackageId, string.Empty),
                ElementType: el.ElementType,
                Title: el.Title,
                Alias: el.Alias,
                LastReviewedAt: el.LastReviewedAt,
                LastReviewedByDisplayName: el.LastReviewedByUser?.DisplayName,
                UpdatedAt: el.UpdatedAt,
                CanEdit: access.CanEditEntityContent(packageOwners.GetValueOrDefault(el.PackageId), el.OwnerUserId)))
            .ToList();

        var configUpdatedByName = updatedByDisplayNameOverride ?? config.UpdatedByUser?.DisplayName;
        if (configUpdatedByName is null && config.UpdatedByUserId.HasValue)
        {
            configUpdatedByName = await _db.Users
                .AsNoTracking()
                .Where(u => u.Id == config.UpdatedByUserId.Value)
                .Select(u => u.DisplayName)
                .SingleOrDefaultAsync(ct);
        }

        var activePlateauTitle = config.ActivePlateauElementId.HasValue
            ? plateaus.FirstOrDefault(p => p.ElementId == config.ActivePlateauElementId.Value)?.Title
            : null;

        var configDto = ToConfigDto(config, criteria, configUpdatedByName, activePlateauTitle);
        var summary = ComputeSummary(items, technologies, modelReviews, capabilities);

        return new PortfolioOverviewDto(
            Config: configDto,
            Items: items,
            Summary: summary,
            CanConfigure: access.IsProjectOwnerEditor,
            Plateaus: plateaus,
            ExceptionLinkTargets: exceptionLinkTargets,
            Technologies: technologies,
            CapabilityCoverage: capabilityCoverage,
            ModelReviews: modelReviews,
            Capabilities: capabilities);
    }

    private async Task<ApplicationPortfolioItemDto> BuildSingleItemAsync(
        Guid projectId,
        ModelElement element,
        ApplicationAssessment? assessment,
        PortfolioConfig config,
        IReadOnlyList<PortfolioCriterion> criteria,
        ProjectAccessResult access,
        string actingUserDisplayName,
        CancellationToken ct)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var packagePaths = await BuildPackagePathMapAsync(projectId, ct);
        var packageOwners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
        var canEdit = access.CanEditEntityContent(packageOwners.GetValueOrDefault(element.PackageId), element.OwnerUserId);
        var pkgPath = packagePaths.GetValueOrDefault(element.PackageId, string.Empty);

        var loadedElement = await _db.AuthoredElements
            .AsNoTracking()
            .Include(e => e.LastReviewedByUser)
            .Include(e => e.OwnerUser)
            .SingleOrDefaultAsync(e => e.Id == element.Id && e.ProjectId == projectId, ct) ?? element;

        var projectElements = await _db.ModelElements
            .AsNoTracking()
            .Where(e => e.ProjectId == projectId)
            .ToListAsync(ct);
        var allElements = projectElements.Where(e => e.CatalogEntryId == null).ToList();
        var allRelationships = await _db.ModelRelationships.ElementToElement()
            .AsNoTracking()
            .Where(r => r.ProjectId == projectId)
            .ToListAsync(ct);
        var graph = BuildStewardshipGraph(projectElements, allRelationships, packagePaths);
        var successionLookup = await LoadSuccessionLookupAsync(projectId, allElements, packagePaths, element.Id, ct);
        var costAllocation = ComputeCostAllocation(graph, allElements, await LoadRetiredApplicationIdsAsync(projectId, ct));

        var appPlateaus = await _db.ApplicationPlateauStatuses
            .AsNoTracking()
            .Include(s => s.PlateauElement)
            .Include(s => s.UpdatedByUser)
            .Where(s => s.ProjectId == projectId && s.ElementId == element.Id)
            .ToListAsync(ct);

        var appExceptions = await _db.ApplicationExceptions
            .AsNoTracking()
            .Include(ex => ex.LinkedElement)
            .Include(ex => ex.UpdatedByUser)
            .Where(ex => ex.ProjectId == projectId && ex.ElementId == element.Id)
            .OrderBy(ex => ex.ClosedAt.HasValue)
            .ThenBy(ex => ex.ExpiresAt)
            .ThenByDescending(ex => ex.CreatedAt)
            .ToListAsync(ct);

        var manualByName = assessment?.ManualUpdatedByUser?.DisplayName;
        if (manualByName is null && assessment?.ManualUpdatedByUserId.HasValue == true)
        {
            manualByName = assessment.ManualUpdatedByUserId == assessment.LastAssessedByUserId
                ? actingUserDisplayName
                : await _db.Users.AsNoTracking()
                    .Where(u => u.Id == assessment.ManualUpdatedByUserId.Value)
                    .Select(u => u.DisplayName)
                    .SingleOrDefaultAsync(ct);
        }

        var lastByName = assessment?.LastAssessedByUser?.DisplayName;
        if (lastByName is null && assessment?.LastAssessedByUserId.HasValue == true)
        {
            lastByName = await _db.Users.AsNoTracking()
                .Where(u => u.Id == assessment.LastAssessedByUserId.Value)
                .Select(u => u.DisplayName)
                .SingleOrDefaultAsync(ct) ?? actingUserDisplayName;
        }

        return ProjectItem(
            loadedElement,
            assessment,
            config,
            criteria,
            pkgPath,
            canEdit,
            now,
            appPlateaus,
            appExceptions,
            graph,
            manualByName,
            lastByName,
            successionLookup.SuccessorsOf(element.Id),
            successionLookup.PredecessorsOf(element.Id),
            costAllocation);
    }

    private static ApplicationPortfolioItemDto ProjectItem(
        ModelElement element,
        ApplicationAssessment? assessment,
        PortfolioConfig config,
        IReadOnlyList<PortfolioCriterion> criteria,
        string packagePath,
        bool canEdit,
        DateTime utcNow,
        IReadOnlyList<ApplicationPlateauStatus>? plateauStatuses,
        IReadOnlyList<ApplicationExceptionRecord>? exceptions,
        StewardshipGraph graph,
        string? manualByNameOverride = null,
        string? lastByNameOverride = null,
        IReadOnlyList<ApplicationSuccessionDto>? successors = null,
        IReadOnlyList<ApplicationSuccessionDto>? predecessors = null,
        CostAllocation? costAllocation = null)
    {
        var costShares = costAllocation?.SharesByAppId.GetValueOrDefault(element.Id) ?? [];
        decimal? allocatedCost = costShares.Count > 0 ? costShares.Sum(s => s.Share) : null;
        decimal? totalCost = assessment?.AnnualOperatingCost is null && allocatedCost is null
            ? null
            : (assessment?.AnnualOperatingCost ?? 0m) + (allocatedCost ?? 0m);
        var validCriteriaIds = criteria.Select(c => c.Id).ToHashSet();
        var scoreList = assessment?.CriterionScores
            .Where(s => validCriteriaIds.Contains(s.CriterionId))
            .OrderBy(s => s.CriterionId)
            .Select(s => new ApplicationCriterionScoreDto(s.CriterionId, s.Score))
            .ToList() ?? [];

        var scoreMap = scoreList.ToDictionary(s => s.CriterionId, s => s.Score);
        var calc = PortfolioCalculator.Calculate(criteria, scoreMap, config.BusinessThreshold, config.TechnicalThreshold);
        var manualRec = string.IsNullOrWhiteSpace(assessment?.ManualRecommendation) ? null : assessment!.ManualRecommendation;
        var effectiveRec = manualRec ?? calc.AutoRecommendation;
        var (nextDue, isDue) = PortfolioCalculator.ComputeReviewStatus(
            assessment?.LastAssessedAt,
            config.ReviewIntervalMonths,
            utcNow);

        var plateauDtos = (plateauStatuses ?? [])
            .OrderBy(p => p.PlateauElement?.Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Select(p => new ApplicationPlateauStatusDto(
                PlateauElementId: p.PlateauElementId,
                PlateauTitle: p.PlateauElement?.Title ?? string.Empty,
                TargetStatus: p.TargetStatus,
                UpdatedAt: p.UpdatedAt,
                UpdatedByDisplayName: p.UpdatedByUser?.DisplayName))
            .ToList();

        var activePlateauStatus = config.ActivePlateauElementId.HasValue
            ? plateauDtos.FirstOrDefault(p => p.PlateauElementId == config.ActivePlateauElementId.Value)?.TargetStatus
            : null;

        var exceptionDtos = (exceptions ?? [])
            .Select(ex => new ApplicationExceptionDto(
                Id: ex.Id,
                ElementId: ex.ElementId,
                Title: ex.Title,
                Rationale: ex.Rationale,
                ExpiresAt: ex.ExpiresAt,
                LinkedElementId: ex.LinkedElementId,
                LinkedElementTitle: ex.LinkedElement?.Title,
                LinkedElementType: ex.LinkedElement?.ElementType,
                ClosedAt: ex.ClosedAt,
                IsOpen: !ex.ClosedAt.HasValue,
                CreatedAt: ex.CreatedAt,
                UpdatedAt: ex.UpdatedAt,
                UpdatedByDisplayName: ex.UpdatedByUser?.DisplayName))
            .ToList();

        var capabilities = graph.CapabilitiesByAppId.GetValueOrDefault(element.Id) ?? [];
        var technologies = graph.TechnologiesByAppId.GetValueOrDefault(element.Id) ?? [];
        var interfaces = graph.InterfacesByAppId.GetValueOrDefault(element.Id) ?? [];
        var flows = graph.FlowsByAppId.GetValueOrDefault(element.Id) ?? [];

        var missingFields = ComputeApplicationMissingFields(
            assessment,
            element,
            config.ActivePlateauElementId,
            activePlateauStatus,
            capabilities.Count);

        return new ApplicationPortfolioItemDto(
            ElementId: element.Id,
            PackageId: element.PackageId,
            PackagePath: packagePath,
            Title: element.Title,
            Alias: element.Alias,
            Description: element.Description,
            BusinessScore: calc.BusinessScore,
            TechnicalScore: calc.TechnicalScore,
            RatedBusinessCriteriaCount: calc.RatedBusinessCount,
            TotalBusinessCriteriaCount: calc.TotalBusinessCount,
            RatedTechnicalCriteriaCount: calc.RatedTechnicalCount,
            TotalTechnicalCriteriaCount: calc.TotalTechnicalCount,
            AutoRecommendation: calc.AutoRecommendation,
            ManualRecommendation: manualRec,
            ManualJustification: assessment?.ManualJustification ?? string.Empty,
            ManualUpdatedAt: assessment?.ManualUpdatedAt,
            ManualUpdatedByDisplayName: manualByNameOverride ?? assessment?.ManualUpdatedByUser?.DisplayName,
            EffectiveRecommendation: effectiveRec,
            HasManualOverride: manualRec is not null,
            AnnualOperatingCost: assessment?.AnnualOperatingCost,
            BusinessCriticality: assessment?.BusinessCriticality,
            LifecycleStatus: assessment?.LifecycleStatus,
            OrganizationalUnit: assessment?.OrganizationalUnit ?? string.Empty,
            ApplicationCategory: assessment?.ApplicationCategory ?? string.Empty,
            Owner: element.OwnerUserId.HasValue
                ? element.OwnerUser?.DisplayName ?? string.Empty
                : assessment?.Owner ?? string.Empty,
            LastAssessedAt: assessment?.LastAssessedAt,
            LastAssessedByDisplayName: lastByNameOverride ?? assessment?.LastAssessedByUser?.DisplayName,
            NextReviewDueAt: nextDue,
            IsReviewDue: isDue,
            CanEdit: canEdit,
            Scores: scoreList,
            EndOfLifeDate: assessment?.EndOfLifeDate,
            ActualIntroductionDate: assessment?.ActualIntroductionDate,
            ActualRetirementDate: assessment?.ActualRetirementDate,
            LastReviewedAt: element.LastReviewedAt,
            LastReviewedByDisplayName: element.LastReviewedByUser?.DisplayName,
            ActivePlateauTargetStatus: activePlateauStatus,
            PlateauStatuses: plateauDtos,
            Exceptions: exceptionDtos,
            Capabilities: capabilities,
            Technologies: technologies,
            ApplicationInterfaces: interfaces,
            Flows: flows,
            MissingFields: missingFields,
            OwnerUserId: element.OwnerUserId,
            LegacyOwner: !element.OwnerUserId.HasValue && !string.IsNullOrWhiteSpace(assessment?.Owner) ? assessment!.Owner : null,
            PlannedIntroductionStartDate: assessment?.PlannedIntroductionStartDate,
            PlannedGoLiveDate: assessment?.PlannedGoLiveDate,
            PlannedPhaseOutStartDate: assessment?.PlannedPhaseOutStartDate,
            PlannedRetirementDate: assessment?.PlannedRetirementDate,
            RetiredWithoutSuccessor: assessment?.RetiredWithoutSuccessor ?? false,
            Successors: successors ?? [],
            Predecessors: predecessors ?? [],
            AllocatedTechnologyCost: allocatedCost,
            TotalAnnualCost: totalCost,
            TechnologyCostShares: costShares);
    }

    public static PortfolioConfigDto ToConfigDto(
        PortfolioConfig config,
        IReadOnlyList<PortfolioCriterion> criteria,
        string? updatedByDisplayName = null,
        string? activePlateauTitle = null)
    {
        var visibleProps = DeserializeVisibleProperties(config.VisiblePropertiesJson);
        return new PortfolioConfigDto(
            ProjectId: config.ProjectId,
            BusinessThreshold: config.BusinessThreshold,
            TechnicalThreshold: config.TechnicalThreshold,
            Invest: new PortfolioCategoryStyleDto(config.InvestLabel, config.InvestBgColor, config.InvestPointColor),
            Migrate: new PortfolioCategoryStyleDto(config.MigrateLabel, config.MigrateBgColor, config.MigratePointColor),
            Sustain: new PortfolioCategoryStyleDto(config.SustainLabel, config.SustainBgColor, config.SustainPointColor),
            Retire: new PortfolioCategoryStyleDto(config.RetireLabel, config.RetireBgColor, config.RetirePointColor),
            DefaultSizeProperty: config.DefaultSizeProperty,
            DefaultColorProperty: config.DefaultColorProperty,
            VisibleProperties: visibleProps,
            CurrencyCode: config.CurrencyCode,
            ReviewIntervalMonths: config.ReviewIntervalMonths,
            Criteria: criteria
                .OrderBy(c => c.Dimension)
                .ThenBy(c => c.SortOrder)
                .ThenBy(c => c.Name)
                .Select(c => new PortfolioCriterionDto(c.Id, c.Dimension, c.Name, c.Description, c.Weight, c.SortOrder))
                .ToList(),
            UpdatedAt: config.UpdatedAt,
            UpdatedByUserId: config.UpdatedByUserId,
            UpdatedByDisplayName: updatedByDisplayName ?? config.UpdatedByUser?.DisplayName,
            ActivePlateauElementId: config.ActivePlateauElementId,
            ActivePlateauTitle: activePlateauTitle ?? config.ActivePlateauElement?.Title);
    }

    private static PortfolioSummaryCountsDto ComputeSummary(
        IReadOnlyList<ApplicationPortfolioItemDto> items,
        IReadOnlyList<TechnologyPortfolioItemDto> technologies,
        IReadOnlyList<ModelElementReviewItemDto> modelReviews,
        IReadOnlyList<CapabilityPortfolioItemDto> capabilities)
    {
        var classified = 0;
        var unclassified = 0;
        var invest = 0;
        var migrate = 0;
        var sustain = 0;
        var retire = 0;
        var manualOverrides = 0;
        var reviewDue = 0;
        var missingAppData = 0;
        var missingCapability = 0;
        var openExceptions = 0;

        foreach (var item in items)
        {
            if (item.BusinessScore.HasValue && item.TechnicalScore.HasValue)
            {
                classified++;
            }
            else
            {
                unclassified++;
            }

            if (item.HasManualOverride)
            {
                manualOverrides++;
            }

            if (item.IsReviewDue)
            {
                reviewDue++;
            }

            if (item.MissingFields is { Count: > 0 })
            {
                missingAppData++;
            }

            if (item.Capabilities is null || item.Capabilities.Count == 0)
            {
                missingCapability++;
            }

            if (item.Exceptions is not null)
            {
                openExceptions += item.Exceptions.Count(e => e.IsOpen);
            }

            switch (item.EffectiveRecommendation)
            {
                case PortfolioRecommendations.Invest: invest++; break;
                case PortfolioRecommendations.Migrate: migrate++; break;
                case PortfolioRecommendations.Sustain: sustain++; break;
                case PortfolioRecommendations.Retire: retire++; break;
            }
        }

        var missingTechData = technologies.Count(t => t.MissingFields.Count > 0);
        var reviewedCount = modelReviews.Count(m => m.LastReviewedAt.HasValue);
        var uncoveredCaps = capabilities.Count(c => c.CoverageStatus == "WhiteSpot");
        var redundantCaps = capabilities.Count(c => c.CoverageStatus is "Overlap" or "Redundant");
        var missingCapData = capabilities.Count(c => c.MissingFields.Count > 0);

        return new PortfolioSummaryCountsDto(
            TotalApplications: items.Count,
            ClassifiedCount: classified,
            UnclassifiedCount: unclassified,
            InvestCount: invest,
            MigrateCount: migrate,
            SustainCount: sustain,
            RetireCount: retire,
            ManualOverrideCount: manualOverrides,
            ReviewDueCount: reviewDue,
            MissingApplicationDataCount: missingAppData,
            MissingCapabilityCount: missingCapability,
            OpenExceptionsCount: openExceptions,
            TechnologiesCount: technologies.Count,
            MissingTechnologyDataCount: missingTechData,
            TotalModelElementsCount: modelReviews.Count,
            ReviewedModelElementsCount: reviewedCount,
            UnreviewedModelElementsCount: modelReviews.Count - reviewedCount,
            TotalCapabilities: capabilities.Count,
            UncoveredCapabilitiesCount: uncoveredCaps,
            RedundantCapabilitiesCount: redundantCaps,
            MissingCapabilityPortfolioDataCount: missingCapData);
    }

    private async Task<Dictionary<Guid, string>> BuildPackagePathMapAsync(Guid projectId, CancellationToken ct)
    {
        var pkgs = await _db.Packages
            .AsNoTracking()
            .Where(p => p.ProjectId == projectId)
            .Select(p => new { p.Id, p.ParentPackageId, p.Name })
            .ToListAsync(ct);

        var byId = pkgs.ToDictionary(p => p.Id);
        var paths = new Dictionary<Guid, string>(pkgs.Count);

        string Resolve(Guid id, HashSet<Guid> visiting)
        {
            if (paths.TryGetValue(id, out var cached)) return cached;
            if (!byId.TryGetValue(id, out var pkg) || !visiting.Add(id)) return string.Empty;
            var parentPath = pkg.ParentPackageId.HasValue ? Resolve(pkg.ParentPackageId.Value, visiting) : string.Empty;
            var full = string.IsNullOrEmpty(parentPath) ? pkg.Name : $"{parentPath} / {pkg.Name}";
            paths[id] = full;
            return full;
        }

        foreach (var pkg in pkgs)
        {
            Resolve(pkg.Id, new HashSet<Guid>());
        }

        return paths;
    }

    public static bool ValidateConfigRequest(UpdatePortfolioConfigRequest request, out string? error)
    {
        if (request.BusinessThreshold < PortfolioDefaults.MinScore || request.BusinessThreshold > PortfolioDefaults.MaxScore)
        {
            error = "Der Schwellenwert für die fachliche Eignung muss zwischen 1,0 und 5,0 liegen.";
            return false;
        }

        if (request.TechnicalThreshold < PortfolioDefaults.MinScore || request.TechnicalThreshold > PortfolioDefaults.MaxScore)
        {
            error = "Der Schwellenwert für die technische Eignung muss zwischen 1,0 und 5,0 liegen.";
            return false;
        }

        if (!ValidateCategoryStyle(request.Invest, "Investieren", out error) ||
            !ValidateCategoryStyle(request.Migrate, "Migrieren", out error) ||
            !ValidateCategoryStyle(request.Sustain, "Weiterbetreiben", out error) ||
            !ValidateCategoryStyle(request.Retire, "Ausser Betrieb nehmen", out error))
        {
            return false;
        }

        if (!PortfolioSizeProperties.IsValid(request.DefaultSizeProperty))
        {
            error = $"Ungültige Standard-Grösseneigenschaft '{request.DefaultSizeProperty}'.";
            return false;
        }

        if (!PortfolioColorProperties.IsValid(request.DefaultColorProperty))
        {
            error = $"Ungültige Standard-Farbeigenschaft '{request.DefaultColorProperty}'.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.CurrencyCode) || request.CurrencyCode.Trim().Length > 10)
        {
            error = "Der Währungscode darf nicht leer sein und maximal 10 Zeichen umfassen.";
            return false;
        }

        if (request.ReviewIntervalMonths.HasValue && (request.ReviewIntervalMonths.Value < 1 || request.ReviewIntervalMonths.Value > 60))
        {
            error = "Das Bewertungsintervall muss zwischen 1 und 60 Monaten liegen oder leer sein.";
            return false;
        }

        if (request.Justification is { Length: > 2000 })
        {
            error = "Die Begründung darf maximal 2000 Zeichen lang sein.";
            return false;
        }

        if (request.Criteria is null)
        {
            error = "Die Kriterienliste darf nicht fehlen.";
            return false;
        }

        if (request.Criteria.Count > 100)
        {
            error = "Maximal 100 Bewertungskriterien pro Workspace sind zulässig.";
            return false;
        }

        var seenIds = new HashSet<Guid>();
        foreach (var c in request.Criteria)
        {
            if (c.Id.HasValue && c.Id.Value != Guid.Empty && !seenIds.Add(c.Id.Value))
            {
                error = $"Doppelte Kriteriums-ID '{c.Id.Value:D}'.";
                return false;
            }

            if (!PortfolioDimensions.IsValid(c.Dimension))
            {
                error = $"Ungültige Bewertungsdimension '{c.Dimension}'. Erlaubt: Business, Technical.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(c.Name) || c.Name.Trim().Length > 200)
            {
                error = "Jedes Bewertungskriterium benötigt eine Bezeichnung (1–200 Zeichen).";
                return false;
            }

            if (c.Description is { Length: > 1000 })
            {
                error = "Die Kriteriumsbeschreibung darf maximal 1000 Zeichen lang sein.";
                return false;
            }

            if (c.Weight < 0m)
            {
                error = $"Die Gewichtung für Kriterium '{c.Name.Trim()}' darf nicht negativ sein.";
                return false;
            }
        }

        error = null;
        return true;
    }

    private static bool ValidateCategoryStyle(PortfolioCategoryStyleDto? style, string name, out string? error)
    {
        if (style is null || string.IsNullOrWhiteSpace(style.Label) || style.Label.Trim().Length > 80)
        {
            error = $"Bezeichnung für Kategorie '{name}' muss zwischen 1 und 80 Zeichen lang sein.";
            return false;
        }

        if (!PortfolioCalculator.IsValidHexColor(style.BgColor) || !PortfolioCalculator.IsValidHexColor(style.PointColor))
        {
            error = $"Farben für Kategorie '{name}' müssen gültige Hex-Farbcodes (#RRGGBB) sein.";
            return false;
        }

        error = null;
        return true;
    }

    public static IReadOnlyList<string> DeserializeVisibleProperties(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return PortfolioOptionalProperties.All;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<List<string>>(json, SnapshotJsonOptions);
            if (parsed is null)
            {
                return PortfolioOptionalProperties.All;
            }

            return parsed.Where(PortfolioOptionalProperties.IsValid).Distinct(StringComparer.Ordinal).ToList();
        }
        catch (JsonException)
        {
            return PortfolioOptionalProperties.All;
        }
    }

    public static IReadOnlyList<string> NormalizeVisibleProperties(IReadOnlyList<string>? props)
    {
        if (props is null)
        {
            return PortfolioOptionalProperties.All;
        }

        return props.Where(PortfolioOptionalProperties.IsValid).Distinct(StringComparer.Ordinal).ToList();
    }

    private static object BuildConfigSnapshot(PortfolioConfig config, IReadOnlyList<PortfolioCriterion> criteria) =>
        new
        {
            businessThreshold = config.BusinessThreshold,
            technicalThreshold = config.TechnicalThreshold,
            invest = new { label = config.InvestLabel, bgColor = config.InvestBgColor, pointColor = config.InvestPointColor },
            migrate = new { label = config.MigrateLabel, bgColor = config.MigrateBgColor, pointColor = config.MigratePointColor },
            sustain = new { label = config.SustainLabel, bgColor = config.SustainBgColor, pointColor = config.SustainPointColor },
            retire = new { label = config.RetireLabel, bgColor = config.RetireBgColor, pointColor = config.RetirePointColor },
            defaultSizeProperty = config.DefaultSizeProperty,
            defaultColorProperty = config.DefaultColorProperty,
            visibleProperties = DeserializeVisibleProperties(config.VisiblePropertiesJson),
            currencyCode = config.CurrencyCode,
            reviewIntervalMonths = config.ReviewIntervalMonths,
            activePlateauElementId = config.ActivePlateauElementId,
            criteria = criteria
                .OrderBy(c => c.Dimension)
                .ThenBy(c => c.SortOrder)
                .ThenBy(c => c.Name)
                .Select(c => new
                {
                    id = c.Id,
                    dimension = c.Dimension,
                    name = c.Name,
                    weight = c.Weight
                })
                .ToList()
        };

    private static object BuildAssessmentScoreSnapshot(
        IReadOnlyList<PortfolioCriterion> criteria,
        IReadOnlyDictionary<Guid, int> scoreMap,
        PortfolioDimensionCalculation calc,
        string? manualRecommendation) =>
        new
        {
            businessScore = calc.BusinessScore,
            technicalScore = calc.TechnicalScore,
            autoRecommendation = calc.AutoRecommendation,
            manualRecommendation,
            scores = criteria
                .OrderBy(c => c.Dimension)
                .ThenBy(c => c.SortOrder)
                .Where(c => scoreMap.ContainsKey(c.Id))
                .Select(c => new
                {
                    criterionId = c.Id,
                    dimension = c.Dimension,
                    criterionName = c.Name,
                    weight = c.Weight,
                    score = scoreMap[c.Id]
                })
                .ToList()
        };

    private static string BuildScoreChangeSummary(
        PortfolioDimensionCalculation prev,
        PortfolioDimensionCalculation next,
        PortfolioConfig config)
    {
        var bPrev = FormatScore(prev.BusinessScore);
        var bNext = FormatScore(next.BusinessScore);
        var tPrev = FormatScore(prev.TechnicalScore);
        var tNext = FormatScore(next.TechnicalScore);
        var recNext = FormatRecommendationLabel(next.AutoRecommendation, config);
        return $"Bewertung aktualisiert (Fachlich {bPrev} -> {bNext}, Technisch {tPrev} -> {tNext}, Empfehlung: {recNext})";
    }

    private static string BuildConfigChangeSummary(PortfolioConfig config, IReadOnlyList<PortfolioCriterion> criteria)
    {
        var bizCount = criteria.Count(c => c.Dimension == PortfolioDimensions.Business);
        var techCount = criteria.Count(c => c.Dimension == PortfolioDimensions.Technical);
        return $"Konfiguration gespeichert (Schwellenwerte {config.BusinessThreshold.ToString("0.##", CultureInfo.GetCultureInfo("de-CH"))} / {config.TechnicalThreshold.ToString("0.##", CultureInfo.GetCultureInfo("de-CH"))}, {bizCount} fachliche & {techCount} technische Kriterien)";
    }

    private static string FormatScore(decimal? value) =>
        value.HasValue ? value.Value.ToString("0.00", CultureInfo.GetCultureInfo("de-CH")) : "–";

    public static string FormatRecommendationLabel(string recommendation, PortfolioConfig config) =>
        recommendation switch
        {
            PortfolioRecommendations.Invest => config.InvestLabel,
            PortfolioRecommendations.Migrate => config.MigrateLabel,
            PortfolioRecommendations.Sustain => config.SustainLabel,
            PortfolioRecommendations.Retire => config.RetireLabel,
            _ => "Nicht klassifiziert"
        };
}
