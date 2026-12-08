using System.ComponentModel;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using EaTool.Api.Services.Analysis;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Ai;

public sealed partial class AiModelChatTools
{
    private ModelAnalysisService ResolveAnalysisService() =>
        _analysisService ?? new ModelAnalysisService(_db, _timeProvider);

    private InformationFlowService ResolveInformationFlowService() =>
        new InformationFlowService(_db, ResolveAccessService(), _notifier, _timeProvider);

    private async Task<object> AnalyzeElementImpactAsync(
        [Description("UUID, exakter Titel oder Alias (z. B. 'T-03', 'A-01') des Start-Elements für die Auswirkungs- oder Abhängigkeitsanalyse.")] string elementIdOrTitle,
        [Description("Richtung der Analyse: 'downstream' (Standard: Wirkungsbereich / Ausfall- & Änderungswirkung), 'upstream' (Abhängigkeiten) oder 'both' (beide Richtungen).")] string? direction = ImpactAnalysisDirections.Downstream,
        [Description("Optional: UUID, Titel oder Alias eines konkreten Ziel-Elements, um gezielt die Wirkungskette Start → … → Ziel (Pfad-Fokus) zu berechnen.")] string? targetElementIdOrTitle = null,
        [Description("Optionale maximale Hop-Tiefe (1–15, Standard: 10).")] int maxDepth = 10,
        [Description("Optional: true um ArchiMate-Influence-Beziehungen einzubeziehen (Standard: false).")] bool includeInfluence = false,
        [Description("Optional: true um Association-Beziehungen einzubeziehen (Standard: false, damit ungerichtete Referenzen keinen Ausfall-Wirkungsbereich verfälschen).")] bool includeAssociations = false,
        [Description("Optional: true um geplante (Planned) oder stillgelegte (Retired) Applikationen aus dem operativen Ausfall-Wirkungsbereich auszublenden (Standard: false).")] bool onlyActiveLifecycle = false,
        [Description("Optionale Wirkungspfade über Katalogreferenzen in lesbare Workspaces desselben Mandanten.")] bool includeLinkedWorkspaces = false,
        CancellationToken ct = default)
    {
        if (includeLinkedWorkspaces && _projectPinned)
            return ToolError("analyze_element_impact", "read", "Für verknüpfte Workspaces ist ein workspaceübergreifender MCP-Zugang erforderlich.");

        var result = await ResolveAnalysisService().AnalyzeImpactAsync(
            _projectId,
            elementIdOrTitle,
            direction,
            targetElementIdOrTitle,
            maxDepth,
            includeInfluence,
            includeAssociations,
            onlyActiveLifecycle,
            ct,
            includeLinkedWorkspaces ? _userId : null);

        if (!result.IsSuccess || result.Value is null)
        {
            return ToolError("analyze_element_impact", "read", result.ErrorMessage ?? "Auswirkung konnte nicht berechnet werden.");
        }

        var data = result.Value;
        var dirLabel = data.Direction switch
        {
            ImpactAnalysisDirections.Upstream => "Abhängigkeiten",
            ImpactAnalysisDirections.Both => "Wirkungsbereich und Abhängigkeiten",
            _ => "Wirkungsbereich",
        };
        RecordCall(
            "analyze_element_impact",
            "read",
            $"{dirLabel} ab „{data.RootElement.Title}“: {data.Summary.TotalAffectedElements} betroffene Elemente ({data.Summary.AffectedApplicationsCount}/{data.Summary.TotalApplicationsPopulationCount} Applikationen)",
            true,
            targetType: "Element",
            targetId: data.RootElement.ElementId,
            targetLabel: data.RootElement.Title);

        return data;
    }

    private async Task<object> CheckModelConsistencyAsync(
        [Description("Optionale Package-UUID zur Eingrenzung des Konsistenz-Checks auf ein Teil-Package (inkl. Unterpackages).")] string? packageId = null,
        [Description("Optionale View-UUID zur Eingrenzung des Konsistenz-Checks auf die Elemente einer einzelnen View.")] string? viewId = null,
        CancellationToken ct = default)
    {
        Guid? parsedPkgId = null;
        if (!string.IsNullOrWhiteSpace(packageId))
        {
            if (!Guid.TryParse(packageId.Trim(), out var pid))
            {
                return ToolError("check_model_consistency", "read", $"Ungültige packageId '{packageId}'.");
            }
            parsedPkgId = pid;
        }

        Guid? parsedViewId = null;
        if (!string.IsNullOrWhiteSpace(viewId))
        {
            if (!Guid.TryParse(viewId.Trim(), out var vid))
            {
                return ToolError("check_model_consistency", "read", $"Ungültige viewId '{viewId}'.");
            }
            parsedViewId = vid;
        }

        var result = await ResolveAnalysisService().CheckConsistencyAsync(_projectId, parsedPkgId, parsedViewId, ct);
        if (!result.IsSuccess || result.Value is null)
        {
            return ToolError("check_model_consistency", "read", result.ErrorMessage ?? "Konsistenz-Check fehlgeschlagen.");
        }

        var data = result.Value;
        RecordCall(
            "check_model_consistency",
            "read",
            $"Konsistenz-Check ({data.Summary.OverallStatus}): {data.Summary.PassedCount}/{data.Summary.TotalChecks} bestanden, {data.Summary.Metrics.SemanticOrphanCount} Waisen",
            true);

        return data;
    }

    private async Task<object> AnalyzeInformationFlowAsync(
        [Description("Optionale UUID, Titel oder Alias einer Applikation zur Eingrenzung auf deren Ego-Netzwerk.")] string? focusElementIdOrTitle = null,
        [Description("Optional: CRUD-abgeleitete Datenflüsse aus Business/Data Objects einbeziehen (Standard: true).")] bool includeCrudDerived = true,
        [Description("Optional: Schnittstellen- und Service-vermittelte Flüsse (Application Interface / Service) einbeziehen (Standard: true).")] bool includeInterfacesAndServices = true,
        [Description("Optional: true, um gezielt nur versteckte Hubs, fragile Punkt-zu-Punkt-Kopplungen und betroffene Flüsse zurückzugeben (Standard: false).")] bool onlyProblems = false,
        [Description("Optional: Partnerapplikationen aus lesbaren verknüpften Workspaces über Katalogreferenzen einbeziehen (Standard: false).")] bool includeLinkedWorkspaces = false,
        [Description("Optional: Mindestanzahl eindeutiger Partner für die Hub-Erkennung (2–20, Standard: 4).")] int minHubPartners = 4,
        [Description("Maximale Anzahl zurückgegebener Flüsse (1–200, Standard: 50).")] int limit = 50,
        CancellationToken ct = default)
    {
        if (includeLinkedWorkspaces && _projectPinned)
        {
            return ToolError("analyze_information_flow", "read", "Für verknüpfte Workspaces ist ein workspaceübergreifender MCP-Zugang erforderlich.");
        }

        Guid? focusElementId = null;
        if (!string.IsNullOrWhiteSpace(focusElementIdOrTitle))
        {
            var needle = focusElementIdOrTitle.Trim();
            if (Guid.TryParse(needle, out var parsedId))
            {
                var exists = await _db.ModelElements
                    .AsNoTracking()
                    .AnyAsync(e => e.Id == parsedId && e.ProjectId == _projectId, ct);
                if (!exists)
                {
                    return ToolError("analyze_information_flow", "read", $"Element '{focusElementIdOrTitle}' wurde im Workspace nicht gefunden.");
                }
                focusElementId = parsedId;
            }
            else
            {
                var apps = await _db.ModelElements
                    .AsNoTracking()
                    .Where(e => e.ProjectId == _projectId &&
                                (e.ElementType == ElementTypes.ArchiMateApplicationComponent ||
                                 e.ElementType == ElementTypes.ArchiMateApplicationCollaboration))
                    .Select(e => new { e.Id, e.Title, e.Alias })
                    .ToListAsync(ct);

                var match = apps.FirstOrDefault(e => string.Equals(e.Alias, needle, StringComparison.OrdinalIgnoreCase))
                            ?? apps.FirstOrDefault(e => string.Equals(e.Title, needle, StringComparison.OrdinalIgnoreCase))
                            ?? apps.FirstOrDefault(e => e.Title.Contains(needle, StringComparison.OrdinalIgnoreCase));

                if (match is null)
                {
                    return ToolError("analyze_information_flow", "read", $"Applikation '{focusElementIdOrTitle}' wurde im Workspace nicht gefunden.");
                }
                focusElementId = match.Id;
            }
        }

        var options = new InformationFlowOptions(
            IncludeFlow: true,
            IncludeInterfacesAndServices: includeInterfacesAndServices,
            IncludeCrudDerived: includeCrudDerived,
            IncludeCollaborations: true,
            OnlyActiveLifecycle: false,
            IncludeLinkedWorkspaces: includeLinkedWorkspaces,
            MinHubPartners: minHubPartners,
            FocusElementId: focusElementId,
            Hops: 1);

        var result = await ResolveInformationFlowService().AnalyzeAsync(
            _projectId,
            options,
            includeLinkedWorkspaces ? _userId : null,
            ct);

        if (!result.IsSuccess || result.Value is null)
        {
            return ToolError("analyze_information_flow", "read", result.ErrorMessage ?? "Informationsfluss konnte nicht analysiert werden.");
        }

        var data = result.Value;
        var nodeById = data.Nodes.ToDictionary(n => n.ElementId);
        var hiddenHubIds = data.Nodes
            .Where(n => n.HubClassification == InformationFlowHubClassifications.HiddenHub)
            .Select(n => n.ElementId)
            .ToHashSet();

        var filteredEdges = onlyProblems
            ? data.Edges.Where(e =>
                e.IsFragileP2p ||
                hiddenHubIds.Contains(e.SourceElementId) ||
                hiddenHubIds.Contains(e.TargetElementId)).ToList()
            : data.Edges.ToList();

        var take = Math.Clamp(limit <= 0 ? 50 : limit, 1, 200);
        var focusSuffix = focusElementId.HasValue ? $"&focus={focusElementId.Value:D}" : string.Empty;
        var studioUrl = string.IsNullOrWhiteSpace(_publicBaseUrl)
            ? $"/projects/{_projectId}/portfolio/data?dview=flow{focusSuffix}"
            : $"{_publicBaseUrl}/projects/{_projectId}/portfolio/data?dview=flow{focusSuffix}";

        RecordCall(
            "analyze_information_flow",
            "read",
            $"Informationsfluss analysiert: {data.Summary.ApplicationCount} Applikationen, {data.Summary.EdgeCount} Flüsse, {data.Summary.HiddenHubCount} versteckte Hubs, {data.Summary.FragileP2pCount} fragile Punkt-zu-Punkt-Kopplungen",
            true);

        return new
        {
            summary = data.Summary,
            hiddenHubs = data.Nodes
                .Where(n => n.HubClassification == InformationFlowHubClassifications.HiddenHub)
                .OrderByDescending(n => n.DistinctPartnerCount)
                .ThenBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
                .Select(n => new
                {
                    n.ElementId,
                    n.Title,
                    n.Alias,
                    n.HubSeverity,
                    n.DistinctPartnerCount,
                    n.IncomingFlowCount,
                    n.OutgoingFlowCount,
                    n.BetweennessCentrality,
                    n.EffectiveRecommendation,
                    n.BusinessCriticality,
                    n.EndOfLifeDate,
                    n.ApplicationCategory,
                    n.HubReasons
                }),
            declaredHubs = data.Nodes
                .Where(n => n.HubClassification == InformationFlowHubClassifications.DeclaredHub)
                .Select(n => new
                {
                    n.ElementId,
                    n.Title,
                    n.Alias,
                    n.DistinctPartnerCount,
                    n.ApplicationCategory,
                    n.HubSeverity
                }),
            fragileP2pEdges = data.Edges
                .Where(e => e.IsFragileP2p)
                .OrderByDescending(e => InformationFlowSeverities.Rank(e.P2pSeverity))
                .Take(take)
                .Select(e => new
                {
                    source = new { elementId = e.SourceElementId, title = nodeById[e.SourceElementId].Title },
                    target = new { elementId = e.TargetElementId, title = nodeById[e.TargetElementId].Title },
                    e.CouplingType,
                    e.Sources,
                    e.IsBidirectional,
                    e.P2pSeverity,
                    e.P2pReasons,
                    exchangedObjects = e.ExchangedObjects.Select(o => new
                    {
                        o.ElementId,
                        o.Title,
                        o.ElementType,
                        o.Classification,
                        o.ContainsPersonalData,
                        o.SystemOfRecordTitle,
                        o.HasConflicts,
                        o.DerivationKind
                    })
                }),
            flows = filteredEdges.Take(take).Select(e => new
            {
                source = new
                {
                    elementId = e.SourceElementId,
                    title = nodeById[e.SourceElementId].Title,
                    hubClassification = nodeById[e.SourceElementId].HubClassification,
                    isExternalWorkspace = nodeById[e.SourceElementId].IsExternalWorkspace,
                    workspaceName = nodeById[e.SourceElementId].WorkspaceName
                },
                target = new
                {
                    elementId = e.TargetElementId,
                    title = nodeById[e.TargetElementId].Title,
                    hubClassification = nodeById[e.TargetElementId].HubClassification,
                    isExternalWorkspace = nodeById[e.TargetElementId].IsExternalWorkspace,
                    workspaceName = nodeById[e.TargetElementId].WorkspaceName
                },
                e.CouplingType,
                e.Sources,
                e.IsBidirectional,
                e.IsFragileP2p,
                e.P2pSeverity,
                e.P2pReasons,
                mediatedVia = e.MediatedVia.Select(m => new { m.ElementId, m.Title, m.ElementType }),
                exchangedObjects = e.ExchangedObjects.Select(o => new
                {
                    o.ElementId,
                    o.Title,
                    o.ElementType,
                    o.Classification,
                    o.ContainsPersonalData,
                    o.SystemOfRecordTitle,
                    o.HasConflicts,
                    o.DerivationKind
                })
            }),
            truncated = filteredEdges.Count > take,
            findings = onlyProblems
                ? data.Findings.Where(f => f.Severity != InformationFlowSeverities.Info)
                : data.Findings,
            studioUrl
        };
    }
}
