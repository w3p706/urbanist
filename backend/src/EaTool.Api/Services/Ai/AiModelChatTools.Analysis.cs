using System.ComponentModel;
using EaTool.Api.Contracts;
using EaTool.Api.Services.Analysis;

namespace EaTool.Api.Services.Ai;

public sealed partial class AiModelChatTools
{
    private ModelAnalysisService ResolveAnalysisService() =>
        _analysisService ?? new ModelAnalysisService(_db, _timeProvider);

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
}
