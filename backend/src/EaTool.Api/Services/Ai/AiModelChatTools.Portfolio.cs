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
}
