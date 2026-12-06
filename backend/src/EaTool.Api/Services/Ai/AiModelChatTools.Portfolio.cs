using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using EaTool.Api.Services.Portfolio;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Ai;

public sealed partial class AiModelChatTools
{
    private static readonly JsonSerializerOptions PortfolioToolJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private ProjectAccessService ResolveAccessService() =>
        _accessService ?? new ProjectAccessService(_db);

    private PortfolioService ResolvePortfolioService() =>
        _portfolioService ?? new PortfolioService(_db, ResolveAccessService(), _notifier, _timeProvider);

    private async Task<string> ResolveCurrentUserDisplayNameAsync(CancellationToken ct) =>
        await _db.Users
            .AsNoTracking()
            .Where(u => u.Id == _userId)
            .Select(u => u.DisplayName)
            .SingleOrDefaultAsync(ct) ?? "Unbekannt";

    private static bool IsClearToken(string? value) =>
        value is not null && string.Equals(value.Trim(), "CLEAR", StringComparison.OrdinalIgnoreCase);

    private async Task<object> GetApplicationPortfolioAsync(
        [Description("Optionaler Suchbegriff zur Filterung nach Applikationstitel, Alias, Organisationseinheit, Kategorie oder Owner.")] string? query = null,
        [Description("Optionale Filterung nach effektiver Handlungsempfehlung: Invest, Migrate, Sustain, Retire oder Unclassified.")] string? recommendation = null,
        [Description("Optionale Filterung nach Geschäftskritikalität: VeryLow, Low, Medium, High oder VeryHigh.")] string? criticality = null,
        [Description("Optionale Filterung nach Lebenszyklusstatus: Planned, Introduction, Active, PhaseOut oder Retired.")] string? lifecycleStatus = null,
        [Description("Optionale Filterung nach Zielbildstatus im aktiven Plateau: InTarget, Transition, OutOfTarget oder Unassigned.")] string? targetStatus = null,
        [Description("Optional: true um nur Applikationen mit fälliger TIME-Überprüfung zurückzugeben.")] bool? onlyReviewDue = null,
        [Description("Optional: true um nur Applikationen mit fehlenden Angaben (Datenpflege) zurückzugeben.")] bool? onlyMissingData = null,
        [Description("Optional: true um nur Applikationen ohne direkte Capability-Realization zurückzugeben.")] bool? onlyMissingCapability = null,
        [Description("Optional: true um nur Applikationen mit offenen Architektur-Ausnahmen zurückzugeben.")] bool? onlyOpenExceptions = null,
        [Description("Optional: true (Standard) um auch Technologieliste & Capability-Abdeckung mitzuliefern.")] bool includeStewardshipContext = true,
        CancellationToken ct = default)
    {
        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var overview = await ResolvePortfolioService().GetOverviewAsync(_projectId, access, ct);

        IEnumerable<ApplicationPortfolioItemDto> filtered = overview.Items;

        if (!string.IsNullOrWhiteSpace(query))
        {
            var q = query.Trim();
            filtered = filtered.Where(i =>
                i.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.Alias.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.PackagePath.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.OrganizationalUnit.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.ApplicationCategory.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.Owner.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(recommendation))
        {
            var r = recommendation.Trim();
            filtered = filtered.Where(i =>
                string.Equals(i.EffectiveRecommendation, r, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(i.AutoRecommendation, r, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(criticality))
        {
            var c = criticality.Trim();
            filtered = filtered.Where(i => string.Equals(i.BusinessCriticality, c, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(lifecycleStatus))
        {
            var l = lifecycleStatus.Trim();
            filtered = filtered.Where(i => string.Equals(i.LifecycleStatus, l, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(targetStatus))
        {
            var t = targetStatus.Trim();
            filtered = string.Equals(t, "Unassigned", StringComparison.OrdinalIgnoreCase)
                ? filtered.Where(i => string.IsNullOrWhiteSpace(i.ActivePlateauTargetStatus))
                : filtered.Where(i => string.Equals(i.ActivePlateauTargetStatus, t, StringComparison.OrdinalIgnoreCase));
        }

        if (onlyReviewDue == true)
        {
            filtered = filtered.Where(i => i.IsReviewDue);
        }

        if (onlyMissingData == true)
        {
            filtered = filtered.Where(i => i.MissingFields is { Count: > 0 });
        }

        if (onlyMissingCapability == true)
        {
            filtered = filtered.Where(i => i.Capabilities is null || i.Capabilities.Count == 0);
        }

        if (onlyOpenExceptions == true)
        {
            filtered = filtered.Where(i => i.Exceptions is not null && i.Exceptions.Any(e => e.IsOpen));
        }

        var items = filtered.ToList();
        RecordCall(
            "get_application_portfolio",
            "read",
            $"Applikationsportfolio geladen ({items.Count} von {overview.Items.Count} Applikationen)",
            true);

        return new
        {
            overview.CanConfigure,
            overview.Summary,
            config = overview.Config,
            plateaus = overview.Plateaus ?? [],
            exceptionLinkTargets = overview.ExceptionLinkTargets ?? [],
            applications = items,
            technologies = includeStewardshipContext ? (overview.Technologies ?? []) : null,
            capabilityCoverage = includeStewardshipContext ? (overview.CapabilityCoverage ?? []) : null
        };
    }

    private async Task<object> GetTechnologyPortfolioAsync(
        [Description("Optionaler Suchbegriff zur Filterung nach Titel, Alias, Package oder verknüpften Applikationen.")] string? query = null,
        [Description("Optionaler Elementtyp-Filter: ArchiMate_SystemSoftware, ArchiMate_Node oder ArchiMate_TechnologyService.")] string? elementType = null,
        [Description("Optionaler Standardstatus-Filter: Approved, Trial, Restricted, Retired oder Unassigned.")] string? standardStatus = null,
        [Description("Optional: true um nur Technologien mit fehlenden Angaben (Supportende, Standardstatus oder Review) zurückzugeben.")] bool? onlyMissingData = null,
        [Description("Optionales Stichtagsdatum (YYYY-MM-DD): zeigt nur Technologien, deren Hersteller-Supportende an oder vor diesem Datum liegt.")] string? supportEndBefore = null,
        CancellationToken ct = default)
    {
        DateOnly? parsedCutoff = null;
        if (!string.IsNullOrWhiteSpace(supportEndBefore))
        {
            if (!PortfolioService.TryParseIsoDate(supportEndBefore, "supportEndBefore", out parsedCutoff, out var err))
            {
                RecordCall("get_technology_portfolio", "read", "Ungültiges supportEndBefore", false);
                return new { error = err };
            }
        }

        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var overview = await ResolvePortfolioService().GetOverviewAsync(_projectId, access, ct);
        var allTech = overview.Technologies ?? [];
        IEnumerable<TechnologyPortfolioItemDto> filtered = allTech;

        if (!string.IsNullOrWhiteSpace(query))
        {
            var q = query.Trim();
            filtered = filtered.Where(t =>
                t.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.Alias.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.PackagePath.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.LinkedApplications.Any(a => a.Title.Contains(q, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(elementType))
        {
            var et = elementType.Trim();
            filtered = filtered.Where(t => string.Equals(t.ElementType, et, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(standardStatus))
        {
            var st = standardStatus.Trim();
            filtered = string.Equals(st, "Unassigned", StringComparison.OrdinalIgnoreCase)
                ? filtered.Where(t => string.IsNullOrWhiteSpace(t.TechnologyStandardStatus))
                : filtered.Where(t => string.Equals(t.TechnologyStandardStatus, st, StringComparison.OrdinalIgnoreCase));
        }

        if (onlyMissingData == true)
        {
            filtered = filtered.Where(t => t.MissingFields.Count > 0);
        }

        if (parsedCutoff.HasValue)
        {
            filtered = filtered.Where(t => t.VendorSupportEndDate.HasValue && t.VendorSupportEndDate.Value <= parsedCutoff.Value);
        }

        var list = filtered.ToList();
        RecordCall(
            "get_technology_portfolio",
            "read",
            $"Technologie-Portfolio geladen ({list.Count} von {allTech.Count} Elementen)",
            true);

        return new
        {
            totalTechnologies = allTech.Count,
            matchedCount = list.Count,
            technologies = list
        };
    }

    private async Task<object> GetModelReviewStatusAsync(
        [Description("Optionaler Suchbegriff zur Filterung nach Elementtitel, Alias oder Package.")] string? query = null,
        [Description("Optionaler exakter Elementtyp-Filter, z. B. ArchiMate_ApplicationComponent oder ArchiMate_Capability.")] string? elementType = null,
        [Description("Optionale Package-UUID zur Einschränkung auf ein Package.")] string? packageId = null,
        [Description("Optional: true um nur noch nie geprüfte Elemente (lastReviewedAt == null) zurückzugeben.")] bool? onlyUnreviewed = null,
        [Description("Optionales Stichtagsdatum (YYYY-MM-DD): zeigt nur Elemente, die vor diesem Datum oder noch nie geprüft wurden.")] string? reviewedBefore = null,
        [Description("Maximale Anzahl zurückgegebener Einträge (Standard: 100, max. 500).")] int limit = 100,
        CancellationToken ct = default)
    {
        Guid? parsedPkgId = null;
        if (!string.IsNullOrWhiteSpace(packageId))
        {
            if (!Guid.TryParse(packageId.Trim(), out var pid))
            {
                RecordCall("get_model_review_status", "read", "Ungültige packageId", false);
                return new { error = $"Ungültige packageId '{packageId}'." };
            }
            parsedPkgId = pid;
        }

        DateOnly? parsedCutoff = null;
        if (!string.IsNullOrWhiteSpace(reviewedBefore))
        {
            if (!PortfolioService.TryParseIsoDate(reviewedBefore, "reviewedBefore", out parsedCutoff, out var err))
            {
                RecordCall("get_model_review_status", "read", "Ungültiges reviewedBefore", false);
                return new { error = err };
            }
        }

        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var overview = await ResolvePortfolioService().GetOverviewAsync(_projectId, access, ct);
        var allReviews = overview.ModelReviews ?? [];
        IEnumerable<ModelElementReviewItemDto> filtered = allReviews;

        if (!string.IsNullOrWhiteSpace(query))
        {
            var q = query.Trim();
            filtered = filtered.Where(r =>
                r.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Alias.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.PackagePath.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(elementType))
        {
            var et = elementType.Trim();
            filtered = filtered.Where(r => string.Equals(r.ElementType, et, StringComparison.OrdinalIgnoreCase));
        }

        if (parsedPkgId.HasValue)
        {
            filtered = filtered.Where(r => r.PackageId == parsedPkgId.Value);
        }

        if (onlyUnreviewed == true)
        {
            filtered = filtered.Where(r => !r.LastReviewedAt.HasValue);
        }

        if (parsedCutoff.HasValue)
        {
            filtered = filtered.Where(r => !r.LastReviewedAt.HasValue || r.LastReviewedAt.Value < parsedCutoff.Value);
        }

        var matched = filtered.ToList();
        var page = matched.Take(Math.Clamp(limit <= 0 ? 100 : limit, 1, 500)).ToList();

        RecordCall(
            "get_model_review_status",
            "read",
            $"Review-Status geladen ({matched.Count} von {allReviews.Count} Elementen)",
            true);

        return new
        {
            totalElements = allReviews.Count,
            reviewedCount = allReviews.Count(r => r.LastReviewedAt.HasValue),
            unreviewedCount = allReviews.Count(r => !r.LastReviewedAt.HasValue),
            matchedCount = matched.Count,
            returnedCount = page.Count,
            elements = page
        };
    }

    private async Task<object> GetApplicationPortfolioHistoryAsync(
        [Description("Optionale Element-UUID, um die Historie auf ein bestimmtes Element einzuschränken.")] string? elementId = null,
        [Description("Optionaler Änderungstyp: ScoresUpdated, ManualRecommendationUpdated, MetadataUpdated, ConfigurationUpdated, AutoReclassifiedByConfig, ActivePlateauUpdated, TargetStatusUpdated, ExceptionCreated, ExceptionUpdated, ExceptionClosed, ExceptionDeleted, TechnologyUpdated, ModelReviewUpdated oder Imported.")] string? changeType = null,
        [Description("Maximale Anzahl zurückgegebener Einträge (Standard: 50, max. 200).")] int limit = 50,
        CancellationToken ct = default)
    {
        Guid? parsedElementId = null;
        if (!string.IsNullOrWhiteSpace(elementId))
        {
            if (!Guid.TryParse(elementId.Trim(), out var parsed))
            {
                RecordCall("get_application_portfolio_history", "read", "Ungültige elementId", false);
                return new { error = $"Ungültige elementId '{elementId}'." };
            }
            parsedElementId = parsed;
        }

        var entries = await ResolvePortfolioService().GetHistoryAsync(
            _projectId,
            parsedElementId,
            changeType,
            Math.Clamp(limit, 1, 200),
            ct);

        RecordCall(
            "get_application_portfolio_history",
            "read",
            $"Portfolio-Historie geladen ({entries.Count} Einträge)",
            true,
            targetType: parsedElementId.HasValue ? "Element" : null,
            targetId: parsedElementId);

        return new
        {
            count = entries.Count,
            entries
        };
    }

    private sealed class PortfolioToolScoreEntry
    {
        public Guid? CriterionId { get; set; }
        public string? CriterionName { get; set; }
        public int? Score { get; set; }
    }

    private async Task<object> AssessApplicationPortfolioAsync(
        [Description("UUID der zu bewertenden Applikation (ArchiMate_ApplicationComponent).")] string elementId,
        [Description("Optionales JSON-Array mit Kriterienbewertungen, z. B. '[{\"criterionName\":\"Wartbarkeit\",\"score\":4},{\"criterionId\":\"...\",\"score\":null}]'. Skala 1..5 oder null (Nicht bewertet).")] string? scoresJson = null,
        [Description("Optionale manuelle Handlungsempfehlung: 'Invest', 'Migrate', 'Sustain', 'Retire' oder 'CLEAR' zum Aufheben einer manuellen Abweichung.")] string? manualRecommendation = null,
        [Description("Begründung (Pflicht bei manueller Handlungsempfehlung, optional bei Kriterien- oder Metadatenänderungen).")] string? justification = null,
        [Description("Optionale jährliche Betriebskosten (>= 0). Negativer Wert wird abgelehnt.")] double? annualOperatingCost = null,
        [Description("Optionale Geschäftskritikalität: VeryLow, Low, Medium, High, VeryHigh oder 'CLEAR'.")] string? businessCriticality = null,
        [Description("Optionaler Lebenszyklusstatus: Planned, Introduction, Active, PhaseOut, Retired oder 'CLEAR'.")] string? lifecycleStatus = null,
        [Description("Optionale Organisationseinheit.")] string? organizationalUnit = null,
        [Description("Optionale Applikationskategorie.")] string? applicationCategory = null,
        [Description("Optionaler Owner.")] string? owner = null,
        [Description("Optionales End-of-Life-Datum im Format YYYY-MM-DD oder 'CLEAR' zum Leeren.")] string? endOfLifeDate = null,
        [Description("Optionales tatsächliches Einführungsdatum im Format YYYY-MM-DD oder 'CLEAR' zum Leeren.")] string? actualIntroductionDate = null,
        [Description("Optionales tatsächliches Stilllegungsdatum im Format YYYY-MM-DD oder 'CLEAR' zum Leeren.")] string? actualRetirementDate = null,
        [Description("Optionaler geplanter Beginn der Einführung im Format YYYY-MM-DD oder 'CLEAR'. Die vier Plantermine müssen chronologisch sein (gleicher Tag erlaubt).")] string? plannedIntroductionStartDate = null,
        [Description("Optionaler geplanter Produktivstart im Format YYYY-MM-DD oder 'CLEAR'. Die vier Plantermine müssen chronologisch sein (gleicher Tag erlaubt).")] string? plannedGoLiveDate = null,
        [Description("Optionaler geplanter Beginn des Phase-outs im Format YYYY-MM-DD oder 'CLEAR'. Die vier Plantermine müssen chronologisch sein (gleicher Tag erlaubt).")] string? plannedPhaseOutStartDate = null,
        [Description("Optionaler geplante Stilllegung (Plantermin) im Format YYYY-MM-DD oder 'CLEAR'. Die vier Plantermine müssen chronologisch sein (gleicher Tag erlaubt).")] string? plannedRetirementDate = null,
        [Description("Optional: true = «Ersatzlose Stilllegung» (nur ohne zugeordnete Nachfolger), false = «Nachfolge offen».")] bool? retiredWithoutSuccessor = null,
        [Description("Optionaler Zielbildstatus im aktiven bzw. angegebenen Plateau: 'InTarget', 'Transition', 'OutOfTarget' oder 'CLEAR'.")] string? targetStatus = null,
        [Description("Optionale Plateau-UUID (ArchiMate_Plateau) für targetStatus; ohne Angabe wird das aktive Workspace-Plateau verwendet.")] string? plateauElementId = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            RecordCall("assess_application_portfolio", "write", "Keine Schreibberechtigung", false);
            return new { error = "Schreibzugriff ist für diese Sitzung nicht aktiviert." };
        }

        if (!Guid.TryParse(elementId?.Trim(), out var parsedElementId))
        {
            RecordCall("assess_application_portfolio", "write", "Ungültige elementId", false);
            return new { error = $"Ungültige elementId '{elementId}'." };
        }

        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var portfolioService = ResolvePortfolioService();
        var displayName = await ResolveCurrentUserDisplayNameAsync(ct);
        ApplicationPortfolioItemDto? latestItem = null;

        // 1. Optional criterion scores update
        if (!string.IsNullOrWhiteSpace(scoresJson))
        {
            List<PortfolioToolScoreEntry>? parsedEntries;
            try
            {
                parsedEntries = JsonSerializer.Deserialize<List<PortfolioToolScoreEntry>>(scoresJson, PortfolioToolJsonOptions);
            }
            catch (JsonException ex)
            {
                RecordCall("assess_application_portfolio", "write", "Ungültiges scoresJson", false);
                return new { error = $"Ungültiges JSON in scoresJson: {ex.Message}" };
            }

            if (parsedEntries is null || parsedEntries.Count == 0)
            {
                RecordCall("assess_application_portfolio", "write", "Leeres scoresJson", false);
                return new { error = "scoresJson muss mindestens einen Kriteriumseintrag enthalten." };
            }

            var (_, criteria) = await portfolioService.EnsureInitializedAsync(_projectId, ct);
            var inputs = new List<CriterionScoreInput>(parsedEntries.Count);

            foreach (var entry in parsedEntries)
            {
                PortfolioCriterion? matched = null;
                if (entry.CriterionId.HasValue)
                {
                    matched = criteria.FirstOrDefault(c => c.Id == entry.CriterionId.Value);
                }
                else if (!string.IsNullOrWhiteSpace(entry.CriterionName))
                {
                    var targetName = entry.CriterionName.Trim();
                    matched = criteria.FirstOrDefault(c => string.Equals(c.Name, targetName, StringComparison.OrdinalIgnoreCase))
                        ?? criteria.FirstOrDefault(c => c.Name.Contains(targetName, StringComparison.OrdinalIgnoreCase));
                }

                if (matched is null)
                {
                    var label = entry.CriterionId?.ToString("D") ?? entry.CriterionName ?? "(leer)";
                    RecordCall("assess_application_portfolio", "write", $"Unbekanntes Kriterium {label}", false);
                    return new { error = $"Bewertungskriterium '{label}' wurde nicht gefunden." };
                }

                inputs.Add(new CriterionScoreInput(matched.Id, entry.Score));
            }

            var scoreResult = await portfolioService.UpdateAssessmentScoresAsync(
                _projectId,
                parsedElementId,
                _userId,
                displayName,
                new UpdateApplicationAssessmentRequest(inputs, justification),
                access,
                ct);

            if (!scoreResult.IsSuccess)
            {
                RecordCall("assess_application_portfolio", "write", scoreResult.ErrorMessage ?? "Bewertung fehlgeschlagen", false);
                return new { error = scoreResult.ErrorMessage };
            }

            latestItem = scoreResult.Value;
        }

        // 2. Optional metadata update (incl. EoL, Introduction, Retirement dates)
        var hasMetadataChange = annualOperatingCost.HasValue ||
            businessCriticality is not null ||
            lifecycleStatus is not null ||
            organizationalUnit is not null ||
            applicationCategory is not null ||
            owner is not null ||
            endOfLifeDate is not null ||
            actualIntroductionDate is not null ||
            actualRetirementDate is not null ||
            plannedIntroductionStartDate is not null ||
            plannedGoLiveDate is not null ||
            plannedPhaseOutStartDate is not null ||
            plannedRetirementDate is not null ||
            retiredWithoutSuccessor.HasValue;

        if (hasMetadataChange)
        {
            var metaReq = new PatchPortfolioMetadataRequest { Justification = justification };
            if (annualOperatingCost.HasValue)
            {
                metaReq.AnnualOperatingCostSpecified = true;
                metaReq.AnnualOperatingCost = Convert.ToDecimal(annualOperatingCost.Value);
            }
            if (businessCriticality is not null)
            {
                metaReq.BusinessCriticalitySpecified = true;
                metaReq.BusinessCriticality = IsClearToken(businessCriticality) ? null : businessCriticality.Trim();
            }
            if (lifecycleStatus is not null)
            {
                metaReq.LifecycleStatusSpecified = true;
                metaReq.LifecycleStatus = IsClearToken(lifecycleStatus) ? null : lifecycleStatus.Trim();
            }
            if (organizationalUnit is not null)
            {
                metaReq.OrganizationalUnitSpecified = true;
                metaReq.OrganizationalUnit = organizationalUnit;
            }
            if (applicationCategory is not null)
            {
                metaReq.ApplicationCategorySpecified = true;
                metaReq.ApplicationCategory = applicationCategory;
            }
            if (owner is not null)
            {
                metaReq.OwnerSpecified = true;
                metaReq.Owner = owner;
            }
            if (endOfLifeDate is not null)
            {
                metaReq.EndOfLifeDateSpecified = true;
                metaReq.EndOfLifeDate = IsClearToken(endOfLifeDate) ? null : endOfLifeDate.Trim();
            }
            if (actualIntroductionDate is not null)
            {
                metaReq.ActualIntroductionDateSpecified = true;
                metaReq.ActualIntroductionDate = IsClearToken(actualIntroductionDate) ? null : actualIntroductionDate.Trim();
            }
            if (actualRetirementDate is not null)
            {
                metaReq.ActualRetirementDateSpecified = true;
                metaReq.ActualRetirementDate = IsClearToken(actualRetirementDate) ? null : actualRetirementDate.Trim();
            }
            if (plannedIntroductionStartDate is not null)
            {
                metaReq.PlannedIntroductionStartDateSpecified = true;
                metaReq.PlannedIntroductionStartDate = IsClearToken(plannedIntroductionStartDate) ? null : plannedIntroductionStartDate.Trim();
            }
            if (plannedGoLiveDate is not null)
            {
                metaReq.PlannedGoLiveDateSpecified = true;
                metaReq.PlannedGoLiveDate = IsClearToken(plannedGoLiveDate) ? null : plannedGoLiveDate.Trim();
            }
            if (plannedPhaseOutStartDate is not null)
            {
                metaReq.PlannedPhaseOutStartDateSpecified = true;
                metaReq.PlannedPhaseOutStartDate = IsClearToken(plannedPhaseOutStartDate) ? null : plannedPhaseOutStartDate.Trim();
            }
            if (plannedRetirementDate is not null)
            {
                metaReq.PlannedRetirementDateSpecified = true;
                metaReq.PlannedRetirementDate = IsClearToken(plannedRetirementDate) ? null : plannedRetirementDate.Trim();
            }
            if (retiredWithoutSuccessor.HasValue)
            {
                metaReq.RetiredWithoutSuccessorSpecified = true;
                metaReq.RetiredWithoutSuccessor = retiredWithoutSuccessor.Value;
            }

            var metaResult = await portfolioService.PatchMetadataAsync(
                _projectId,
                parsedElementId,
                _userId,
                displayName,
                metaReq,
                access,
                ct);

            if (!metaResult.IsSuccess)
            {
                RecordCall("assess_application_portfolio", "write", metaResult.ErrorMessage ?? "Metadaten-Update fehlgeschlagen", false);
                return new { error = metaResult.ErrorMessage };
            }

            latestItem = metaResult.Value;
        }

        // 3. Optional manual recommendation override / clear
        if (manualRecommendation is not null)
        {
            var clearOverride = IsClearToken(manualRecommendation) || string.IsNullOrWhiteSpace(manualRecommendation);
            var recResult = await portfolioService.UpdateManualRecommendationAsync(
                _projectId,
                parsedElementId,
                _userId,
                displayName,
                new UpdateManualRecommendationRequest(
                    clearOverride ? null : manualRecommendation.Trim(),
                    justification),
                access,
                ct);

            if (!recResult.IsSuccess)
            {
                RecordCall("assess_application_portfolio", "write", recResult.ErrorMessage ?? "Manuelle Empfehlung fehlgeschlagen", false);
                return new { error = recResult.ErrorMessage };
            }

            latestItem = recResult.Value;
        }

        // 4. Optional plateau target status
        if (targetStatus is not null)
        {
            Guid resolvedPlateauId;
            if (!string.IsNullOrWhiteSpace(plateauElementId))
            {
                if (!Guid.TryParse(plateauElementId.Trim(), out resolvedPlateauId))
                {
                    RecordCall("assess_application_portfolio", "write", "Ungültige plateauElementId", false);
                    return new { error = $"Ungültige plateauElementId '{plateauElementId}'." };
                }
            }
            else
            {
                var (cfg, _) = await portfolioService.EnsureInitializedAsync(_projectId, ct);
                if (!cfg.ActivePlateauElementId.HasValue)
                {
                    RecordCall("assess_application_portfolio", "write", "Kein aktives Plateau gewählt", false);
                    return new { error = "Es ist kein aktives Zielbild-Plateau gewählt. Gib plateauElementId an oder wähle zuerst ein aktives Plateau." };
                }
                resolvedPlateauId = cfg.ActivePlateauElementId.Value;
            }

            var targetResult = await portfolioService.SetApplicationPlateauStatusAsync(
                _projectId,
                parsedElementId,
                resolvedPlateauId,
                _userId,
                displayName,
                new SetApplicationPlateauStatusRequest(
                    IsClearToken(targetStatus) || string.IsNullOrWhiteSpace(targetStatus) ? null : targetStatus.Trim(),
                    justification),
                access,
                ct);

            if (!targetResult.IsSuccess)
            {
                RecordCall("assess_application_portfolio", "write", targetResult.ErrorMessage ?? "Zielbildstatus fehlgeschlagen", false);
                return new { error = targetResult.ErrorMessage };
            }

            latestItem = targetResult.Value;
        }

        if (latestItem is null)
        {
            RecordCall("assess_application_portfolio", "write", "Keine Änderungen angegeben", false);
            return new { error = "Bitte gib mindestens Bewertungen (scoresJson), Metadaten, manualRecommendation oder targetStatus an." };
        }

        RecordCall(
            "assess_application_portfolio",
            "write",
            $"Applikation „{latestItem.Title}“ aktualisiert ({latestItem.EffectiveRecommendation})",
            true,
            targetType: "Element",
            targetId: latestItem.ElementId,
            targetLabel: latestItem.Title);

        return latestItem;
    }

    private sealed class PortfolioToolCriterionInput
    {
        public Guid? Id { get; set; }
        public string? Dimension { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
        public decimal Weight { get; set; } = 1.0m;
        public int? SortOrder { get; set; }
    }

    private async Task<object> UpdateApplicationPortfolioConfigAsync(
        [Description("Optionaler neuer Schwellenwert für die fachliche Eignung (1,0 bis 5,0).")] double? businessThreshold = null,
        [Description("Optionaler neuer Schwellenwert für die technische Eignung (1,0 bis 5,0).")] double? technicalThreshold = null,
        [Description("Optionales neues Bewertungsintervall in Monaten (1 bis 60) oder 0 zum Deaktivieren.")] int? reviewIntervalMonths = null,
        [Description("Optionaler Währungscode für Betriebskosten (z. B. CHF oder EUR).")] string? currencyCode = null,
        [Description("Optionale neue Bezeichnung für Kategorie 'Invest' (Standard: Investieren).")] string? investLabel = null,
        [Description("Optionale neue Bezeichnung für Kategorie 'Migrate' (Standard: Migrieren).")] string? migrateLabel = null,
        [Description("Optionale neue Bezeichnung für Kategorie 'Sustain' (Standard: Weiterbetreiben).")] string? sustainLabel = null,
        [Description("Optionale neue Bezeichnung für Kategorie 'Retire' (Standard: Ausser Betrieb nehmen).")] string? retireLabel = null,
        [Description("Optionale UUID eines ArchiMate_Plateau als aktives Zielbild-Plateau im Workspace oder 'CLEAR' zum Zurücksetzen (nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten).")] string? activePlateauElementId = null,
        [Description("Optionales JSON-Array zum Ersetzen der vollständigen Kriterienliste, z. B. '[{\"id\":\"...\",\"dimension\":\"Business\",\"name\":\"...\",\"weight\":2.0}]'.")] string? criteriaJson = null,
        [Description("Optionale Begründung für die Konfigurationshistorie.")] string? justification = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            RecordCall("update_application_portfolio_config", "write", "Keine Schreibberechtigung", false);
            return new { error = "Schreibzugriff ist für diese Sitzung nicht aktiviert." };
        }

        Guid? parsedActivePlateau = null;
        var updateActivePlateau = false;
        if (activePlateauElementId is not null)
        {
            updateActivePlateau = true;
            if (!IsClearToken(activePlateauElementId) && !string.IsNullOrWhiteSpace(activePlateauElementId))
            {
                if (!Guid.TryParse(activePlateauElementId.Trim(), out var pid))
                {
                    RecordCall("update_application_portfolio_config", "write", "Ungültige activePlateauElementId", false);
                    return new { error = $"Ungültige activePlateauElementId '{activePlateauElementId}'." };
                }
                parsedActivePlateau = pid;
            }
        }

        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var portfolioService = ResolvePortfolioService();
        var displayName = await ResolveCurrentUserDisplayNameAsync(ct);

        var onlyActivePlateauChange =
            updateActivePlateau &&
            !businessThreshold.HasValue &&
            !technicalThreshold.HasValue &&
            !reviewIntervalMonths.HasValue &&
            currencyCode is null &&
            investLabel is null &&
            migrateLabel is null &&
            sustainLabel is null &&
            retireLabel is null &&
            criteriaJson is null;

        if (onlyActivePlateauChange)
        {
            var plateauResult = await portfolioService.UpdateActivePlateauAsync(
                _projectId,
                _userId,
                displayName,
                new UpdateActivePlateauRequest(parsedActivePlateau, justification),
                access,
                ct);

            if (!plateauResult.IsSuccess)
            {
                RecordCall("update_application_portfolio_config", "write", plateauResult.ErrorMessage ?? "Aktives Plateau fehlgeschlagen", false);
                return new { error = plateauResult.ErrorMessage };
            }

            RecordCall("update_application_portfolio_config", "write", "Aktives Zielbild-Plateau aktualisiert", true);
            return plateauResult.Value!;
        }

        var current = await portfolioService.GetOverviewAsync(_projectId, access, ct);
        var cfg = current.Config;

        List<UpsertPortfolioCriterionRequest> nextCriteria;
        if (!string.IsNullOrWhiteSpace(criteriaJson))
        {
            List<PortfolioToolCriterionInput>? parsedCriteria;
            try
            {
                parsedCriteria = JsonSerializer.Deserialize<List<PortfolioToolCriterionInput>>(criteriaJson, PortfolioToolJsonOptions);
            }
            catch (JsonException ex)
            {
                RecordCall("update_application_portfolio_config", "write", "Ungültiges criteriaJson", false);
                return new { error = $"Ungültiges JSON in criteriaJson: {ex.Message}" };
            }

            if (parsedCriteria is null)
            {
                return new { error = "criteriaJson darf nicht null sein." };
            }

            nextCriteria = parsedCriteria
                .Select((c, idx) => new UpsertPortfolioCriterionRequest(
                    c.Id,
                    c.Dimension ?? string.Empty,
                    c.Name ?? string.Empty,
                    c.Description ?? string.Empty,
                    c.Weight,
                    c.SortOrder ?? idx))
                .ToList();
        }
        else
        {
            nextCriteria = cfg.Criteria
                .Select(c => new UpsertPortfolioCriterionRequest(c.Id, c.Dimension, c.Name, c.Description, c.Weight, c.SortOrder))
                .ToList();
        }

        var nextInterval = reviewIntervalMonths.HasValue
            ? (reviewIntervalMonths.Value <= 0 ? (int?)null : reviewIntervalMonths.Value)
            : cfg.ReviewIntervalMonths;

        var updateRequest = new UpdatePortfolioConfigRequest(
            BusinessThreshold: businessThreshold.HasValue ? Convert.ToDecimal(businessThreshold.Value) : cfg.BusinessThreshold,
            TechnicalThreshold: technicalThreshold.HasValue ? Convert.ToDecimal(technicalThreshold.Value) : cfg.TechnicalThreshold,
            Invest: cfg.Invest with { Label = string.IsNullOrWhiteSpace(investLabel) ? cfg.Invest.Label : investLabel.Trim() },
            Migrate: cfg.Migrate with { Label = string.IsNullOrWhiteSpace(migrateLabel) ? cfg.Migrate.Label : migrateLabel.Trim() },
            Sustain: cfg.Sustain with { Label = string.IsNullOrWhiteSpace(sustainLabel) ? cfg.Sustain.Label : sustainLabel.Trim() },
            Retire: cfg.Retire with { Label = string.IsNullOrWhiteSpace(retireLabel) ? cfg.Retire.Label : retireLabel.Trim() },
            DefaultSizeProperty: cfg.DefaultSizeProperty,
            DefaultColorProperty: cfg.DefaultColorProperty,
            VisibleProperties: cfg.VisibleProperties,
            CurrencyCode: string.IsNullOrWhiteSpace(currencyCode) ? cfg.CurrencyCode : currencyCode.Trim(),
            ReviewIntervalMonths: nextInterval,
            Criteria: nextCriteria,
            Justification: justification,
            ActivePlateauElementId: parsedActivePlateau,
            UpdateActivePlateau: updateActivePlateau);

        var result = await portfolioService.UpdateConfigAsync(_projectId, _userId, displayName, updateRequest, access, ct);

        if (!result.IsSuccess)
        {
            RecordCall("update_application_portfolio_config", "write", result.ErrorMessage ?? "Konfiguration fehlgeschlagen", false);
            return new { error = result.ErrorMessage };
        }

        RecordCall("update_application_portfolio_config", "write", "Applikationsportfolio-Konfiguration aktualisiert", true);
        return result.Value!;
    }

    private async Task<object> SetApplicationTargetStatusAsync(
        [Description("UUID der Applikation (ArchiMate_ApplicationComponent).")] string elementId,
        [Description("Zielbildstatus: 'InTarget' (Im Zielbild), 'Transition' (Übergang), 'OutOfTarget' (Ausserhalb) oder 'CLEAR' zum Leeren.")] string targetStatus,
        [Description("Optionale Plateau-UUID (ArchiMate_Plateau). Ohne Angabe wird das aktive Zielbild-Plateau des Workspaces verwendet.")] string? plateauElementId = null,
        [Description("Optionale Begründung für die Historie.")] string? justification = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            RecordCall("set_application_target_status", "write", "Keine Schreibberechtigung", false);
            return new { error = "Schreibzugriff ist für diese Sitzung nicht aktiviert." };
        }

        if (!Guid.TryParse(elementId?.Trim(), out var parsedElementId))
        {
            RecordCall("set_application_target_status", "write", "Ungültige elementId", false);
            return new { error = $"Ungültige elementId '{elementId}'." };
        }

        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var portfolioService = ResolvePortfolioService();

        Guid resolvedPlateauId;
        if (!string.IsNullOrWhiteSpace(plateauElementId))
        {
            if (!Guid.TryParse(plateauElementId.Trim(), out resolvedPlateauId))
            {
                RecordCall("set_application_target_status", "write", "Ungültige plateauElementId", false);
                return new { error = $"Ungültige plateauElementId '{plateauElementId}'." };
            }
        }
        else
        {
            var (cfg, _) = await portfolioService.EnsureInitializedAsync(_projectId, ct);
            if (!cfg.ActivePlateauElementId.HasValue)
            {
                RecordCall("set_application_target_status", "write", "Kein aktives Plateau gewählt", false);
                return new { error = "Es ist kein aktives Zielbild-Plateau gewählt. Gib plateauElementId an oder wähle zuerst ein aktives Plateau." };
            }
            resolvedPlateauId = cfg.ActivePlateauElementId.Value;
        }

        var displayName = await ResolveCurrentUserDisplayNameAsync(ct);
        var normalizedStatus = IsClearToken(targetStatus) || string.IsNullOrWhiteSpace(targetStatus)
            ? null
            : targetStatus.Trim();

        var result = await portfolioService.SetApplicationPlateauStatusAsync(
            _projectId,
            parsedElementId,
            resolvedPlateauId,
            _userId,
            displayName,
            new SetApplicationPlateauStatusRequest(normalizedStatus, justification),
            access,
            ct);

        if (!result.IsSuccess)
        {
            RecordCall("set_application_target_status", "write", result.ErrorMessage ?? "Zielbildstatus fehlgeschlagen", false);
            return new { error = result.ErrorMessage };
        }

        var item = result.Value!;
        RecordCall(
            "set_application_target_status",
            "write",
            $"Zielbildstatus für „{item.Title}“ gesetzt ({PortfolioService.FormatTargetStatusLabel(normalizedStatus)})",
            true,
            targetType: "Element",
            targetId: item.ElementId,
            targetLabel: item.Title);

        return item;
    }

    private async Task<object> ManageApplicationExceptionAsync(
        [Description("Aktion: 'create' (neue Ausnahme erfassen), 'update' (bestehende ändern), 'close' (abschliessen und Abschlussdatum setzen) oder 'delete' (löschen).")] string action,
        [Description("UUID der Applikation (ArchiMate_ApplicationComponent).")] string elementId,
        [Description("UUID der Ausnahme (erforderlich bei 'update', 'close' und 'delete').")] string? exceptionId = null,
        [Description("Titel der Ausnahme (Pflicht bei 'create', optional bei 'update').")] string? title = null,
        [Description("Begründung der Ausnahme (Pflicht bei 'create', optional bei 'update').")] string? rationale = null,
        [Description("Optionales Ablaufdatum im Format YYYY-MM-DD (oder 'CLEAR' bei 'update').")] string? expiresAt = null,
        [Description("Optionale Element-UUID eines verknüpften ArchiMate_Constraint oder ArchiMate_Assessment (oder 'CLEAR' bei 'update').")] string? linkedElementId = null,
        [Description("Optionales Abschlussdatum im Format YYYY-MM-DD (bei 'close' standardmässig heute; 'CLEAR' bei 'update' öffnet wieder).")] string? closedAt = null,
        [Description("Optionale Änderungsnotiz für die Historie.")] string? justification = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            RecordCall("manage_application_exception", "write", "Keine Schreibberechtigung", false);
            return new { error = "Schreibzugriff ist für diese Sitzung nicht aktiviert." };
        }

        if (!Guid.TryParse(elementId?.Trim(), out var parsedElementId))
        {
            RecordCall("manage_application_exception", "write", "Ungültige elementId", false);
            return new { error = $"Ungültige elementId '{elementId}'." };
        }

        var normAction = (action ?? string.Empty).Trim().ToLowerInvariant();
        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var portfolioService = ResolvePortfolioService();
        var displayName = await ResolveCurrentUserDisplayNameAsync(ct);

        PortfolioServiceResult<ApplicationPortfolioItemDto> result;

        if (normAction == "create")
        {
            Guid? parsedLinkedId = null;
            if (!string.IsNullOrWhiteSpace(linkedElementId) && !IsClearToken(linkedElementId))
            {
                if (!Guid.TryParse(linkedElementId.Trim(), out var lid))
                {
                    RecordCall("manage_application_exception", "write", "Ungültige linkedElementId", false);
                    return new { error = $"Ungültige linkedElementId '{linkedElementId}'." };
                }
                parsedLinkedId = lid;
            }

            result = await portfolioService.CreateApplicationExceptionAsync(
                _projectId,
                parsedElementId,
                _userId,
                displayName,
                new CreateApplicationExceptionRequest(
                    Title: title ?? string.Empty,
                    Rationale: rationale ?? string.Empty,
                    ExpiresAt: IsClearToken(expiresAt) ? null : expiresAt,
                    LinkedElementId: parsedLinkedId,
                    ClosedAt: IsClearToken(closedAt) ? null : closedAt,
                    Justification: justification),
                access,
                ct);
        }
        else if (normAction is "update" or "close" or "delete")
        {
            if (string.IsNullOrWhiteSpace(exceptionId) || !Guid.TryParse(exceptionId.Trim(), out var parsedExceptionId))
            {
                RecordCall("manage_application_exception", "write", "Ungültige exceptionId", false);
                return new { error = $"Für Aktion '{normAction}' ist eine gültige exceptionId erforderlich." };
            }

            if (normAction == "close")
            {
                result = await portfolioService.CloseApplicationExceptionAsync(
                    _projectId,
                    parsedElementId,
                    parsedExceptionId,
                    _userId,
                    displayName,
                    new CloseApplicationExceptionRequest(
                        ClosedAt: IsClearToken(closedAt) ? null : closedAt,
                        Justification: justification),
                    access,
                    ct);
            }
            else if (normAction == "delete")
            {
                result = await portfolioService.DeleteApplicationExceptionAsync(
                    _projectId,
                    parsedElementId,
                    parsedExceptionId,
                    _userId,
                    displayName,
                    access,
                    ct);
            }
            else
            {
                var patch = new PatchApplicationExceptionRequest { Justification = justification };
                if (title is not null)
                {
                    patch.TitleSpecified = true;
                    patch.Title = title;
                }
                if (rationale is not null)
                {
                    patch.RationaleSpecified = true;
                    patch.Rationale = rationale;
                }
                if (expiresAt is not null)
                {
                    patch.ExpiresAtSpecified = true;
                    patch.ExpiresAt = IsClearToken(expiresAt) ? null : expiresAt.Trim();
                }
                if (linkedElementId is not null)
                {
                    patch.LinkedElementIdSpecified = true;
                    if (IsClearToken(linkedElementId) || string.IsNullOrWhiteSpace(linkedElementId))
                    {
                        patch.LinkedElementId = null;
                    }
                    else if (Guid.TryParse(linkedElementId.Trim(), out var lid))
                    {
                        patch.LinkedElementId = lid;
                    }
                    else
                    {
                        RecordCall("manage_application_exception", "write", "Ungültige linkedElementId", false);
                        return new { error = $"Ungültige linkedElementId '{linkedElementId}'." };
                    }
                }
                if (closedAt is not null)
                {
                    patch.ClosedAtSpecified = true;
                    patch.ClosedAt = IsClearToken(closedAt) ? null : closedAt.Trim();
                }

                result = await portfolioService.PatchApplicationExceptionAsync(
                    _projectId,
                    parsedElementId,
                    parsedExceptionId,
                    _userId,
                    displayName,
                    patch,
                    access,
                    ct);
            }
        }
        else
        {
            RecordCall("manage_application_exception", "write", $"Unbekannte Aktion {action}", false);
            return new { error = $"Unbekannte Aktion '{action}'. Erlaubt: create, update, close, delete." };
        }

        if (!result.IsSuccess)
        {
            RecordCall("manage_application_exception", "write", result.ErrorMessage ?? "Ausnahme fehlgeschlagen", false);
            return new { error = result.ErrorMessage };
        }

        var item = result.Value!;
        RecordCall(
            "manage_application_exception",
            "write",
            $"Ausnahme für „{item.Title}“ ({normAction})",
            true,
            targetType: "Element",
            targetId: item.ElementId,
            targetLabel: item.Title);

        return item;
    }

    private async Task<object> ManageApplicationSuccessionAsync(
        [Description("Aktion: 'create' (Nachfolger zuordnen), 'update' (Nachfolger oder Aufgabenbereich ändern) oder 'delete' (Zuordnung entfernen).")] string action,
        [Description("UUID der Vorgänger-Applikation (ArchiMate_ApplicationComponent), die abgelöst wird.")] string elementId,
        [Description("UUID der Nachfolgezuordnung (erforderlich bei 'update' und 'delete').")] string? successionId = null,
        [Description("UUID der Nachfolger-Applikation (Pflicht bei 'create', optional bei 'update').")] string? successorElementId = null,
        [Description("Optionaler übernommener Aufgabenbereich (max. 500 Zeichen; 'CLEAR' bei 'update' leert ihn).")] string? scope = null,
        [Description("Optionale Änderungsnotiz für die Historie.")] string? justification = null,
        CancellationToken ct = default)
    {
        const string toolName = "manage_application_succession";
        if (!_allowModelMutations)
        {
            RecordCall(toolName, "write", "Keine Schreibberechtigung", false);
            return new { error = "Schreibzugriff ist für diese Sitzung nicht aktiviert." };
        }

        if (!Guid.TryParse(elementId?.Trim(), out var parsedElementId))
        {
            RecordCall(toolName, "write", "Ungültige elementId", false);
            return new { error = $"Ungültige elementId '{elementId}'." };
        }

        Guid? parsedSuccessorId = null;
        if (!string.IsNullOrWhiteSpace(successorElementId))
        {
            if (!Guid.TryParse(successorElementId.Trim(), out var sid))
            {
                RecordCall(toolName, "write", "Ungültige successorElementId", false);
                return new { error = $"Ungültige successorElementId '{successorElementId}'." };
            }
            parsedSuccessorId = sid;
        }

        var normAction = (action ?? string.Empty).Trim().ToLowerInvariant();
        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var portfolioService = ResolvePortfolioService();
        var displayName = await ResolveCurrentUserDisplayNameAsync(ct);
        PortfolioServiceResult<ApplicationPortfolioItemDto> result;

        if (normAction == "create")
        {
            if (!parsedSuccessorId.HasValue)
            {
                RecordCall(toolName, "write", "successorElementId fehlt", false);
                return new { error = "Für 'create' ist eine successorElementId erforderlich." };
            }

            result = await portfolioService.CreateApplicationSuccessionAsync(
                _projectId,
                parsedElementId,
                _userId,
                displayName,
                new CreateApplicationSuccessionRequest(parsedSuccessorId.Value, IsClearToken(scope) ? null : scope, justification),
                access,
                ct);
        }
        else if (normAction is "update" or "delete")
        {
            if (string.IsNullOrWhiteSpace(successionId) || !Guid.TryParse(successionId.Trim(), out var parsedSuccessionId))
            {
                RecordCall(toolName, "write", "Ungültige successionId", false);
                return new { error = $"Für Aktion '{normAction}' ist eine gültige successionId erforderlich." };
            }

            if (normAction == "delete")
            {
                result = await portfolioService.DeleteApplicationSuccessionAsync(
                    _projectId, parsedElementId, parsedSuccessionId, _userId, displayName, justification, access, ct);
            }
            else
            {
                var patch = new PatchApplicationSuccessionRequest { Justification = justification };
                if (parsedSuccessorId.HasValue)
                {
                    patch.SuccessorElementIdSpecified = true;
                    patch.SuccessorElementId = parsedSuccessorId;
                }
                if (scope is not null)
                {
                    patch.ScopeSpecified = true;
                    patch.Scope = IsClearToken(scope) ? null : scope;
                }

                result = await portfolioService.PatchApplicationSuccessionAsync(
                    _projectId, parsedElementId, parsedSuccessionId, _userId, displayName, patch, access, ct);
            }
        }
        else
        {
            RecordCall(toolName, "write", $"Unbekannte Aktion {action}", false);
            return new { error = $"Unbekannte Aktion '{action}'. Erlaubt: create, update, delete." };
        }

        if (!result.IsSuccess)
        {
            RecordCall(toolName, "write", result.ErrorMessage ?? "Nachfolgezuordnung fehlgeschlagen", false);
            return new { error = result.ErrorMessage };
        }

        var item = result.Value!;
        RecordCall(
            toolName,
            "write",
            $"Nachfolge für „{item.Title}“ ({normAction})",
            true,
            targetType: "Element",
            targetId: item.ElementId,
            targetLabel: item.Title);

        return item;
    }

    private async Task<object> UpdateTechnologyGovernanceAsync(
        [Description("UUID des Technologieelements (ArchiMate_SystemSoftware, ArchiMate_Node oder ArchiMate_TechnologyService).")] string elementId,
        [Description("Optionales Hersteller-Supportende im Format YYYY-MM-DD oder 'CLEAR' zum Leeren.")] string? vendorSupportEndDate = null,
        [Description("Optionaler Standardstatus: 'Approved' (Freigegeben), 'Trial' (Erprobung), 'Restricted' (Eingeschränkt), 'Retired' (Ausgemustert) oder 'CLEAR'.")] string? technologyStandardStatus = null,
        [Description("Optionale jährliche Betriebskosten des Technologieelements als Zahl >= 0 in der Workspace-Währung (z. B. 1200 oder 1200.50) oder 'CLEAR' zum Leeren. Die Kosten werden gleichmässig auf die nutzenden, nicht ausgemusterten Applikationen umgelegt.")] string? technologyAnnualCost = null,
        [Description("Optionale Begründung für die Historie.")] string? justification = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            RecordCall("update_technology_governance", "write", "Keine Schreibberechtigung", false);
            return new { error = "Schreibzugriff ist für diese Sitzung nicht aktiviert." };
        }

        if (!Guid.TryParse(elementId?.Trim(), out var parsedElementId))
        {
            RecordCall("update_technology_governance", "write", "Ungültige elementId", false);
            return new { error = $"Ungültige elementId '{elementId}'." };
        }

        if (vendorSupportEndDate is null && technologyStandardStatus is null && technologyAnnualCost is null)
        {
            RecordCall("update_technology_governance", "write", "Keine Änderungen angegeben", false);
            return new { error = "Bitte gib mindestens vendorSupportEndDate, technologyStandardStatus oder technologyAnnualCost an." };
        }

        var patch = new PatchTechnologyGovernanceRequest { Justification = justification };
        if (vendorSupportEndDate is not null)
        {
            patch.VendorSupportEndDateSpecified = true;
            patch.VendorSupportEndDate = IsClearToken(vendorSupportEndDate) ? null : vendorSupportEndDate.Trim();
        }
        if (technologyStandardStatus is not null)
        {
            patch.TechnologyStandardStatusSpecified = true;
            patch.TechnologyStandardStatus = IsClearToken(technologyStandardStatus) ? null : technologyStandardStatus.Trim();
        }

        if (technologyAnnualCost is not null)
        {
            patch.TechnologyAnnualCostSpecified = true;
            if (IsClearToken(technologyAnnualCost))
            {
                patch.TechnologyAnnualCost = null;
            }
            else if (decimal.TryParse(technologyAnnualCost.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var parsedCost))
            {
                patch.TechnologyAnnualCost = parsedCost;
            }
            else
            {
                RecordCall("update_technology_governance", "write", "Ungültige technologyAnnualCost", false);
                return new { error = $"Ungültige technologyAnnualCost '{technologyAnnualCost}'. Erwartet wird eine Zahl >= 0 oder 'CLEAR'." };
            }
        }

        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var displayName = await ResolveCurrentUserDisplayNameAsync(ct);
        var result = await ResolvePortfolioService().PatchTechnologyGovernanceAsync(
            _projectId,
            parsedElementId,
            _userId,
            displayName,
            patch,
            access,
            ct);

        if (!result.IsSuccess)
        {
            RecordCall("update_technology_governance", "write", result.ErrorMessage ?? "Technologie-Update fehlgeschlagen", false);
            return new { error = result.ErrorMessage };
        }

        var item = result.Value!;
        RecordCall(
            "update_technology_governance",
            "write",
            $"Technologiedaten für „{item.Title}“ aktualisiert",
            true,
            targetType: "Element",
            targetId: item.ElementId,
            targetLabel: item.Title);

        return item;
    }

    private async Task<object> MarkElementReviewedAsync(
        [Description("UUID eines beliebigen semantischen Modellelements im Workspace.")] string elementId,
        [Description("Optionales Prüfdatum im Format YYYY-MM-DD. Ohne Angabe wird das heutige Datum gesetzt; 'CLEAR' entfernt das Prüfdatum.")] string? reviewedAt = null,
        [Description("Optionale Begründung / Notiz für die Historie.")] string? justification = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            RecordCall("mark_element_reviewed", "write", "Keine Schreibberechtigung", false);
            return new { error = "Schreibzugriff ist für diese Sitzung nicht aktiviert." };
        }

        if (!Guid.TryParse(elementId?.Trim(), out var parsedElementId))
        {
            RecordCall("mark_element_reviewed", "write", "Ungültige elementId", false);
            return new { error = $"Ungültige elementId '{elementId}'." };
        }

        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var displayName = await ResolveCurrentUserDisplayNameAsync(ct);
        var portfolioService = ResolvePortfolioService();

        PortfolioServiceResult<ModelElementReviewItemDto> result;
        if (IsClearToken(reviewedAt))
        {
            result = await portfolioService.PatchElementReviewAsync(
                _projectId,
                parsedElementId,
                _userId,
                displayName,
                new PatchElementReviewRequest
                {
                    LastReviewedAtSpecified = true,
                    LastReviewedAt = null,
                    Justification = justification
                },
                access,
                ct);
        }
        else
        {
            result = await portfolioService.ConfirmElementReviewAsync(
                _projectId,
                parsedElementId,
                _userId,
                displayName,
                new ConfirmElementReviewRequest(
                    ReviewedAt: string.IsNullOrWhiteSpace(reviewedAt) ? null : reviewedAt.Trim(),
                    Justification: justification),
                access,
                ct);
        }

        if (!result.IsSuccess)
        {
            RecordCall("mark_element_reviewed", "write", result.ErrorMessage ?? "Review fehlgeschlagen", false);
            return new { error = result.ErrorMessage };
        }

        var item = result.Value!;
        var dateLabel = item.LastReviewedAt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "entfernt";
        RecordCall(
            "mark_element_reviewed",
            "write",
            $"Review für „{item.Title}“ gesetzt ({dateLabel})",
            true,
            targetType: "Element",
            targetId: item.ElementId,
            targetLabel: item.Title);

        return item;
    }

    private async Task<object> GetCapabilityPortfolioAsync(
        [Description("Optionaler Suchbegriff zur Filterung nach Titel, Alias, Beschreibung, Package oder Owner.")] string? query = null,
        [Description("Optionale Hierarchie-Ebene: 1 (L1), 2 (L2) oder 3 (L3).")] int? level = null,
        [Description("Optionale Domänengruppe: Strategic, Core oder Supporting.")] string? domainRole = null,
        [Description("Optionale Differenzierung: Differentiating, Competitive oder Commodity.")] string? differentiation = null,
        [Description("Optionaler Abdeckungsstatus: WhiteSpot, Covered, Overlap oder Redundant.")] string? coverageStatus = null,
        [Description("Optionaler Steuerungsentscheid im aktiven Zielbild: Start, Improve, Keep oder Stop.")] string? plateauDecision = null,
        [Description("Optional: true um nur Capabilities mit offenem Pflegebedarf zurückzugeben.")] bool? onlyMissingData = null,
        CancellationToken ct = default)
    {
        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var overview = await ResolvePortfolioService().GetOverviewAsync(_projectId, access, ct);
        var allCaps = overview.Capabilities ?? [];
        IEnumerable<CapabilityPortfolioItemDto> filtered = allCaps;

        if (!string.IsNullOrWhiteSpace(query))
        {
            var q = query.Trim();
            filtered = filtered.Where(c =>
                c.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                c.Alias.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                c.Description.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                c.PackagePath.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (c.OwnerDisplayName?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        if (level.HasValue)
        {
            filtered = filtered.Where(c => c.Level == level.Value);
        }

        if (!string.IsNullOrWhiteSpace(domainRole))
        {
            var dr = domainRole.Trim();
            filtered = filtered.Where(c => string.Equals(c.EffectiveDomainRole, dr, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(differentiation))
        {
            var df = differentiation.Trim();
            filtered = filtered.Where(c => string.Equals(c.Differentiation, df, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(coverageStatus))
        {
            var cs = coverageStatus.Trim();
            filtered = filtered.Where(c => string.Equals(c.CoverageStatus, cs, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(plateauDecision))
        {
            var pd = plateauDecision.Trim();
            filtered = filtered.Where(c => string.Equals(c.ActivePlateauDecision, pd, StringComparison.OrdinalIgnoreCase));
        }

        if (onlyMissingData == true)
        {
            filtered = filtered.Where(c => c.MissingFields.Count > 0);
        }

        var items = filtered.ToList();
        RecordCall(
            "get_capability_portfolio",
            "read",
            $"Capability-Portfolio geladen ({items.Count} von {allCaps.Count} Capabilities)",
            true);

        return new
        {
            summary = overview.Summary,
            activePlateauElementId = overview.Config.ActivePlateauElementId,
            activePlateauTitle = overview.Config.ActivePlateauTitle,
            currencyCode = overview.Config.CurrencyCode,
            plateaus = overview.Plateaus ?? [],
            capabilities = items
        };
    }

    private async Task<object> CheckCapabilityDemandAsync(
        [Description("Fachlicher Bedarf oder Suchbegriff (z. B. 'Rechnungsstellung', 'Kundenonboarding', 'Vertragsmanagement').")] string demandQuery,
        [Description("Optionale UUID einer konkreten Capability im Workspace zur direkten Prüfung.")] string? capabilityElementId = null,
        CancellationToken ct = default)
    {
        var query = (demandQuery ?? string.Empty).Trim();
        Guid? targetCapId = null;
        if (!string.IsNullOrWhiteSpace(capabilityElementId))
        {
            if (!Guid.TryParse(capabilityElementId.Trim(), out var parsedCapId))
            {
                RecordCall("check_capability_demand", "read", "Ungültige capabilityElementId", false);
                return new { error = $"Ungültige capabilityElementId '{capabilityElementId}'." };
            }
            targetCapId = parsedCapId;
        }

        if (query.Length == 0 && !targetCapId.HasValue)
        {
            RecordCall("check_capability_demand", "read", "Suchbegriff fehlt", false);
            return new { error = "Bitte einen fachlichen Bedarf (demandQuery) oder eine capabilityElementId angeben." };
        }

        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var overview = await ResolvePortfolioService().GetOverviewAsync(_projectId, access, ct);
        var allCaps = overview.Capabilities ?? [];
        var appsById = overview.Items.ToDictionary(a => a.ElementId);

        var tokens = query.Split([' ', ',', ';', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length >= 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        bool Matches(string title, string alias, string desc)
        {
            if (tokens.Length == 0) return true;
            return tokens.Any(tok =>
                title.Contains(tok, StringComparison.OrdinalIgnoreCase) ||
                alias.Contains(tok, StringComparison.OrdinalIgnoreCase) ||
                desc.Contains(tok, StringComparison.OrdinalIgnoreCase));
        }

        var matchedCaps = (targetCapId.HasValue
            ? allCaps.Where(c => c.ElementId == targetCapId.Value)
            : allCaps.Where(c => Matches(c.Title, c.Alias, c.Description)))
            .OrderBy(c => c.Level)
            .ThenBy(c => c.Title, StringComparer.OrdinalIgnoreCase)
            .Take(15)
            .Select(c =>
            {
                var existingSolutions = c.RollupApplications.Select(a =>
                {
                    appsById.TryGetValue(a.ElementId, out var fullApp);
                    return new
                    {
                        a.ElementId,
                        a.Title,
                        a.EffectiveRecommendation,
                        a.LifecycleStatus,
                        a.ActivePlateauTargetStatus,
                        a.TotalAnnualCost,
                        successors = fullApp?.Successors?.Select(s => new { s.SuccessorElementId, s.SuccessorTitle, s.Scope }).ToList() ?? []
                    };
                }).ToList();

                var recommendation = c.ActiveApplicationCount switch
                {
                    0 => "White Spot – keine aktive Applikation gefunden. Prüfe eine fachliche Erweiterung bestehender Zielbild-Systeme vor einer Neuanschaffung.",
                    1 => $"Abgedeckt durch „{existingSolutions[0].Title}“ ({existingSolutions[0].EffectiveRecommendation}). Prüfe Wiederverwendung vor Doppelinvestition.",
                    _ => $"Achtung Redundanz ({c.ActiveApplicationCount} aktive Applikationen). Konsolidierung statt Neuinvestition empfohlen."
                };

                return new
                {
                    c.ElementId,
                    c.Title,
                    c.Level,
                    c.EffectiveDomainRole,
                    c.Differentiation,
                    c.StrategicImportance,
                    c.CoverageStatus,
                    c.ActivePlateauDecision,
                    c.IsCatalogReference,
                    c.CatalogPublisher,
                    guidance = recommendation,
                    existingApplications = existingSolutions,
                    workPackagesAndGaps = c.WorkPackagesAndGaps
                };
            })
            .ToList();

        // Also check shared tenant catalog entries of category Capability not yet adopted in this workspace
        var tenantId = await _db.Projects.AsNoTracking()
            .Where(p => p.Id == _projectId)
            .Select(p => p.TenantId)
            .SingleAsync(ct);

        var adoptedEntryIds = await _db.ModelElements.AsNoTracking()
            .Where(e => e.ProjectId == _projectId && e.CatalogEntryId != null)
            .Select(e => e.CatalogEntryId!.Value)
            .ToListAsync(ct);

        var catalogCapsRaw = await (
            from entry in _db.CatalogEntries.AsNoTracking()
            join v in _db.CatalogVersions.AsNoTracking() on new { EntryId = entry.Id, Number = entry.Version } equals new { v.EntryId, v.Number }
            where entry.TenantId == tenantId &&
                  !entry.Deprecated &&
                  entry.ProjectId != _projectId &&
                  entry.ElementType == ElementTypes.ArchiMateCapability &&
                  !adoptedEntryIds.Contains(entry.Id)
            select new
            {
                entry.Id,
                v.Title,
                v.Alias,
                v.Description,
                v.Publisher,
                v.CapabilityDomainRole,
                v.CapabilityDifferentiation,
                v.CapabilityStrategicImportance
            }).ToListAsync(ct);

        var matchingCatalogCaps = catalogCapsRaw
            .Where(c => Matches(c.Title, c.Alias, c.Description))
            .Take(10)
            .ToList();

        RecordCall(
            "check_capability_demand",
            "read",
            $"Bedarfsprüfung für „{query}“ ({matchedCaps.Count} Treffer im Workspace, {matchingCatalogCaps.Count} im Katalog)",
            true);

        return new
        {
            demandQuery = query,
            currencyCode = overview.Config.CurrencyCode,
            workspaceMatches = matchedCaps,
            tenantCatalogMatches = matchingCatalogCaps
        };
    }

    private async Task<object> AssessCapabilityPortfolioAsync(
        [Description("UUID der zu bewertenden ArchiMate_Capability.")] string elementId,
        [Description("Domänengruppe: Strategic, Core, Supporting oder 'CLEAR'.")] string? domainRole = null,
        [Description("Differenzierung: Differentiating, Competitive, Commodity oder 'CLEAR'.")] string? differentiation = null,
        [Description("Pace Layer: Innovation, Differentiation, SystemOfRecord oder 'CLEAR'.")] string? paceLayer = null,
        [Description("Sourcing-Ausrichtung: Inhouse, StrategicPartner, BuySaaS, Outsource oder 'CLEAR'.")] string? sourcingStrategy = null,
        [Description("Strategische Wichtigkeit (1–5 oder 0 zum Leeren).")] int? strategicImportance = null,
        [Description("Prozessreife Ist (1–5 oder 0 zum Leeren).")] int? processMaturity = null,
        [Description("Prozessreife Soll (1–5 oder 0 zum Leeren).")] int? targetProcessMaturity = null,
        [Description("Datenreife Ist (1–5 oder 0 zum Leeren).")] int? dataQualityMaturity = null,
        [Description("Datenreife Soll (1–5 oder 0 zum Leeren).")] int? targetDataQualityMaturity = null,
        [Description("Skills & Organisation Ist (1–5 oder 0 zum Leeren).")] int? skillsPeopleMaturity = null,
        [Description("Skills & Organisation Soll (1–5 oder 0 zum Leeren).")] int? targetSkillsPeopleMaturity = null,
        [Description("Automatisierung Ist (1–5 oder 0 zum Leeren).")] int? automationMaturity = null,
        [Description("Automatisierung Soll (1–5 oder 0 zum Leeren).")] int? targetAutomationMaturity = null,
        [Description("Steuerung & Messbarkeit Ist (1–5 oder 0 zum Leeren).")] int? measurabilityMaturity = null,
        [Description("Steuerung & Messbarkeit Soll (1–5 oder 0 zum Leeren).")] int? targetMeasurabilityMaturity = null,
        [Description("Optionales manuelles Überschreiben der Technologie-Gesundheit (1–5 oder 0 um auf automatische Ableitung zurückzusetzen).")] int? technologyMaturityOverride = null,
        [Description("Technologie-Gesundheit Soll (1–5 oder 0 zum Leeren).")] int? targetTechnologyMaturity = null,
        [Description("Optionale UUID des neuen Owners oder 'CLEAR' zum Entfernen.")] string? ownerUserId = null,
        [Description("Optionale Begründung für die Änderungshistorie.")] string? justification = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            RecordCall("assess_capability_portfolio", "write", "Keine Schreibberechtigung", false);
            return new { error = "Schreibzugriff ist für diese Sitzung nicht aktiviert." };
        }

        if (!Guid.TryParse(elementId?.Trim(), out var parsedElementId))
        {
            RecordCall("assess_capability_portfolio", "write", "Ungültige elementId", false);
            return new { error = $"Ungültige elementId '{elementId}'." };
        }

        var patch = new PatchCapabilityPortfolioRequest { Justification = justification };

        if (domainRole is not null)
        {
            patch.DomainRoleSpecified = true;
            patch.DomainRole = IsClearToken(domainRole) ? null : domainRole.Trim();
        }
        if (differentiation is not null)
        {
            patch.DifferentiationSpecified = true;
            patch.Differentiation = IsClearToken(differentiation) ? null : differentiation.Trim();
        }
        if (paceLayer is not null)
        {
            patch.PaceLayerSpecified = true;
            patch.PaceLayer = IsClearToken(paceLayer) ? null : paceLayer.Trim();
        }
        if (sourcingStrategy is not null)
        {
            patch.SourcingStrategySpecified = true;
            patch.SourcingStrategy = IsClearToken(sourcingStrategy) ? null : sourcingStrategy.Trim();
        }
        if (strategicImportance.HasValue)
        {
            patch.StrategicImportanceSpecified = true;
            patch.StrategicImportance = strategicImportance.Value == 0 ? null : strategicImportance.Value;
        }
        if (processMaturity.HasValue)
        {
            patch.ProcessMaturitySpecified = true;
            patch.ProcessMaturity = processMaturity.Value == 0 ? null : processMaturity.Value;
        }
        if (targetProcessMaturity.HasValue)
        {
            patch.TargetProcessMaturitySpecified = true;
            patch.TargetProcessMaturity = targetProcessMaturity.Value == 0 ? null : targetProcessMaturity.Value;
        }
        if (dataQualityMaturity.HasValue)
        {
            patch.DataQualityMaturitySpecified = true;
            patch.DataQualityMaturity = dataQualityMaturity.Value == 0 ? null : dataQualityMaturity.Value;
        }
        if (targetDataQualityMaturity.HasValue)
        {
            patch.TargetDataQualityMaturitySpecified = true;
            patch.TargetDataQualityMaturity = targetDataQualityMaturity.Value == 0 ? null : targetDataQualityMaturity.Value;
        }
        if (skillsPeopleMaturity.HasValue)
        {
            patch.SkillsPeopleMaturitySpecified = true;
            patch.SkillsPeopleMaturity = skillsPeopleMaturity.Value == 0 ? null : skillsPeopleMaturity.Value;
        }
        if (targetSkillsPeopleMaturity.HasValue)
        {
            patch.TargetSkillsPeopleMaturitySpecified = true;
            patch.TargetSkillsPeopleMaturity = targetSkillsPeopleMaturity.Value == 0 ? null : targetSkillsPeopleMaturity.Value;
        }
        if (automationMaturity.HasValue)
        {
            patch.AutomationMaturitySpecified = true;
            patch.AutomationMaturity = automationMaturity.Value == 0 ? null : automationMaturity.Value;
        }
        if (targetAutomationMaturity.HasValue)
        {
            patch.TargetAutomationMaturitySpecified = true;
            patch.TargetAutomationMaturity = targetAutomationMaturity.Value == 0 ? null : targetAutomationMaturity.Value;
        }
        if (measurabilityMaturity.HasValue)
        {
            patch.MeasurabilityMaturitySpecified = true;
            patch.MeasurabilityMaturity = measurabilityMaturity.Value == 0 ? null : measurabilityMaturity.Value;
        }
        if (targetMeasurabilityMaturity.HasValue)
        {
            patch.TargetMeasurabilityMaturitySpecified = true;
            patch.TargetMeasurabilityMaturity = targetMeasurabilityMaturity.Value == 0 ? null : targetMeasurabilityMaturity.Value;
        }
        if (technologyMaturityOverride.HasValue)
        {
            patch.TechnologyMaturityOverrideSpecified = true;
            patch.TechnologyMaturityOverride = technologyMaturityOverride.Value == 0 ? null : technologyMaturityOverride.Value;
        }
        if (targetTechnologyMaturity.HasValue)
        {
            patch.TargetTechnologyMaturitySpecified = true;
            patch.TargetTechnologyMaturity = targetTechnologyMaturity.Value == 0 ? null : targetTechnologyMaturity.Value;
        }
        if (ownerUserId is not null)
        {
            patch.OwnerUserIdSpecified = true;
            if (IsClearToken(ownerUserId))
            {
                patch.OwnerUserId = null;
            }
            else if (Guid.TryParse(ownerUserId.Trim(), out var parsedOwner))
            {
                patch.OwnerUserId = parsedOwner;
            }
            else
            {
                RecordCall("assess_capability_portfolio", "write", "Ungültige ownerUserId", false);
                return new { error = $"Ungültige ownerUserId '{ownerUserId}'." };
            }
        }

        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var displayName = await ResolveCurrentUserDisplayNameAsync(ct);
        var result = await ResolvePortfolioService().PatchCapabilityAssessmentAsync(
            _projectId,
            parsedElementId,
            _userId,
            displayName,
            patch,
            access,
            ct);

        if (!result.IsSuccess)
        {
            RecordCall("assess_capability_portfolio", "write", result.ErrorMessage ?? "Capability-Bewertung fehlgeschlagen", false);
            return new { error = result.ErrorMessage };
        }

        var item = result.Value!;
        RecordCall(
            "assess_capability_portfolio",
            "write",
            $"Capability „{item.Title}“ aktualisiert",
            true,
            targetType: "Element",
            targetId: item.ElementId,
            targetLabel: item.Title);

        return item;
    }

    private async Task<object> SetCapabilityPlateauDecisionAsync(
        [Description("UUID der ArchiMate_Capability.")] string elementId,
        [Description("Steuerungsentscheid: Start, Improve, Keep, Stop oder 'CLEAR'.")] string decision,
        [Description("Optionale UUID des Ziel-Plateaus; ohne Angabe wird das aktive Zielbild-Plateau verwendet.")] string? plateauElementId = null,
        [Description("Optionale Begründung des Steuerungsentscheids (z. B. warum Start/Stop).")] string? rationale = null,
        [Description("Optionale Notiz für die Historie.")] string? justification = null,
        CancellationToken ct = default)
    {
        if (!_allowModelMutations)
        {
            RecordCall("set_capability_plateau_decision", "write", "Keine Schreibberechtigung", false);
            return new { error = "Schreibzugriff ist für diese Sitzung nicht aktiviert." };
        }

        if (!Guid.TryParse(elementId?.Trim(), out var parsedElementId))
        {
            RecordCall("set_capability_plateau_decision", "write", "Ungültige elementId", false);
            return new { error = $"Ungültige elementId '{elementId}'." };
        }

        var access = await ResolveAccessService().GetProjectAccessAsync(_userId, _projectId, ct);
        var portfolioService = ResolvePortfolioService();

        Guid targetPlateauId;
        if (!string.IsNullOrWhiteSpace(plateauElementId))
        {
            if (!Guid.TryParse(plateauElementId.Trim(), out targetPlateauId))
            {
                RecordCall("set_capability_plateau_decision", "write", "Ungültige plateauElementId", false);
                return new { error = $"Ungültige plateauElementId '{plateauElementId}'." };
            }
        }
        else
        {
            var (config, _) = await portfolioService.EnsureInitializedAsync(_projectId, ct);
            if (!config.ActivePlateauElementId.HasValue)
            {
                RecordCall("set_capability_plateau_decision", "write", "Kein aktives Zielbild-Plateau", false);
                return new { error = "Kein aktives Zielbild-Plateau im Workspace festgelegt. Bitte plateauElementId angeben." };
            }
            targetPlateauId = config.ActivePlateauElementId.Value;
        }

        var displayName = await ResolveCurrentUserDisplayNameAsync(ct);
        var result = await portfolioService.SetCapabilityPlateauDecisionAsync(
            _projectId,
            parsedElementId,
            targetPlateauId,
            _userId,
            displayName,
            new SetCapabilityPlateauDecisionRequest(
                Decision: IsClearToken(decision) ? null : decision?.Trim(),
                Rationale: rationale,
                Justification: justification),
            access,
            ct);

        if (!result.IsSuccess)
        {
            RecordCall("set_capability_plateau_decision", "write", result.ErrorMessage ?? "Steuerungsentscheid fehlgeschlagen", false);
            return new { error = result.ErrorMessage };
        }

        var item = result.Value!;
        RecordCall(
            "set_capability_plateau_decision",
            "write",
            $"Steuerungsentscheid für „{item.Title}“ gesetzt",
            true,
            targetType: "Element",
            targetId: item.ElementId,
            targetLabel: item.Title);

        return item;
    }
}
