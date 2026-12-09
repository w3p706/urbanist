namespace EaTool.Api.Domain;

/// <summary>
/// Shared diagram geometry rules. Mirrors <c>frontend/src/utils/nodeSizing.ts</c>; keep both in sync.
/// Node positions (top-left) live on a 10px grid. Freely resizable block shapes use 20px size steps so
/// their centre, and therefore every side-midpoint edge handle, also lands on the 10px grid and edges
/// between differently sized shapes can run straight.
/// </summary>
public static class NodeSizing
{
    public const double GridStep = 10;
    public const double FreeShapeSizeStep = 20;

    private static readonly HashSet<string> FixedUmlTypes = new(StringComparer.Ordinal)
    {
        // Compact notation symbols
        ElementTypes.UmlInitialNode,
        ElementTypes.UmlActivityFinalNode,
        ElementTypes.UmlFlowFinalNode,
        ElementTypes.UmlDecisionMergeNode,
        ElementTypes.UmlForkJoinNode,
        ElementTypes.UmlInitialPseudostate,
        ElementTypes.UmlFinalState,
        ElementTypes.UmlChoicePseudostate,
        ElementTypes.UmlHistoryPseudostate,
        ElementTypes.UmlActor,
        ElementTypes.UmlPort,
        // Sequence / interaction diagrams are laid out against lifelines
        ElementTypes.UmlInteraction,
        ElementTypes.UmlLifeline,
        ElementTypes.UmlExecutionSpecification,
        ElementTypes.UmlCombinedFragment,
        ElementTypes.UmlInteractionUse,
        ElementTypes.UmlStateInvariant,
        ElementTypes.UmlDurationConstraint,
    };

    private static readonly HashSet<string> FreeBpmnTypes = new(StringComparer.Ordinal)
    {
        ElementTypes.BpmnTask,
        ElementTypes.BpmnUserTask,
        ElementTypes.BpmnServiceTask,
        ElementTypes.BpmnScriptTask,
        ElementTypes.BpmnSendTask,
        ElementTypes.BpmnReceiveTask,
        ElementTypes.BpmnManualTask,
        ElementTypes.BpmnBusinessRuleTask,
        ElementTypes.BpmnSubProcess,
        ElementTypes.BpmnEventSubProcess,
        ElementTypes.BpmnTransaction,
        ElementTypes.BpmnCallActivity,
        ElementTypes.BpmnTextAnnotation,
        ElementTypes.BpmnGroup,
    };

    /// <summary>
    /// True for block shapes the user can size freely (all ArchiMate elements, UML boxes except compact
    /// symbols and sequence/interaction elements, resizable BPMN activities/artifacts except pools and lanes).
    /// </summary>
    public static bool UsesFreeShapeSizeStep(string? elementType)
    {
        if (string.IsNullOrWhiteSpace(elementType))
        {
            return false;
        }

        if (ArchiMateRelationshipMatrix.IsArchiMateElement(elementType))
        {
            return !ElementTypes.IsJunction(elementType);
        }

        if (UmlRelationshipMatrix.IsUmlElement(elementType))
        {
            return !FixedUmlTypes.Contains(elementType);
        }

        return FreeBpmnTypes.Contains(elementType);
    }

    public static double SizeStepFor(string? elementType) =>
        UsesFreeShapeSizeStep(elementType) ? FreeShapeSizeStep : GridStep;

    /// <summary>Rounds a coordinate to the 10px grid.</summary>
    public static double SnapToGrid(double value) => Math.Round(value / GridStep, MidpointRounding.AwayFromZero) * GridStep;

    /// <summary>Rounds a size to the element type's step (never below one step).</summary>
    public static double SnapSize(string? elementType, double value)
    {
        var step = SizeStepFor(elementType);
        return Math.Max(step, Math.Round(value / step, MidpointRounding.AwayFromZero) * step);
    }

    /// <summary>Rounds a size up to the element type's step, so content that must fit still fits.</summary>
    public static double CeilSize(string? elementType, double value)
    {
        var step = SizeStepFor(elementType);
        return Math.Max(step, Math.Ceiling(value / step) * step);
    }
}
