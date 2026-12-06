namespace EaTool.Api.Domain;

public enum ContainmentMode
{
    /// <summary>Real parent/child (ViewNode.ParentNodeId set, child coordinates relative to the parent).</summary>
    Structural,

    /// <summary>Purely visual enclosure: child is a top-level node whose absolute box lies inside the container's box.</summary>
    Visual,

    /// <summary>Parent cannot contain the child; the child is laid out as a plain top-level node.</summary>
    None
}

/// <summary>
/// Single source of truth for which parentRefId pairs the AI/MCP draft path accepts.
/// The visual container set mirrors <c>isPotentialContainerElement</c> in
/// <c>frontend/src/components/DiagramCanvas.vue</c>; keep both lists in sync.
/// </summary>
public static class DiagramContainment
{
    private static readonly HashSet<string> VisualContainerTypes = new(StringComparer.Ordinal)
    {
        // isDedicatedContainerElement
        ElementTypes.ArchiMateGrouping,
        ElementTypes.UmlPackage,
        ElementTypes.UmlModel,
        ElementTypes.UmlProfile,
        ElementTypes.UmlStereotype,
        ElementTypes.UmlMetaclass,
        ElementTypes.UmlSystemBoundary,
        ElementTypes.UmlActivity,
        ElementTypes.UmlActivityPartition,
        ElementTypes.UmlStateMachine,
        ElementTypes.UmlInteraction,
        ElementTypes.UmlCombinedFragment,
        ElementTypes.UmlInteractionUse,
        // isExpandableContainerElement
        ElementTypes.ArchiMateLocation,
        ElementTypes.ArchiMateNode,
        ElementTypes.ArchiMatePlateau,
        ElementTypes.UmlNode,
        ElementTypes.UmlDevice,
        ElementTypes.UmlExecutionEnvironment,
        ElementTypes.UmlComponent,
        ElementTypes.UmlState
    };

    public static bool IsVisualContainer(string elementType) => VisualContainerTypes.Contains(elementType);

    public static ContainmentMode Resolve(string parentElementType, string childElementType, out string? error)
    {
        error = null;

        if (parentElementType == ElementTypes.UmlLifeline &&
            childElementType == ElementTypes.UmlExecutionSpecification)
        {
            return ContainmentMode.Structural;
        }

        var parentIsBpmn = BpmnRelationshipMatrix.IsBpmnElement(parentElementType);
        var childIsBpmn = BpmnRelationshipMatrix.IsBpmnElement(childElementType);

        if (parentIsBpmn && childIsBpmn)
        {
            return BpmnRelationshipMatrix.IsValidParentChild(parentElementType, childElementType, out error)
                ? ContainmentMode.Structural
                : ContainmentMode.None;
        }

        if (!parentIsBpmn && !childIsBpmn && IsVisualContainer(parentElementType))
        {
            return ContainmentMode.Visual;
        }

        error = "Verschachtelte Container (parentRefId) werden nur innerhalb von BPMN-Containern, für UML-Aktivierungsbalken auf Lifelines sowie visuell in Containern wie ArchiMate_Grouping, ArchiMate_Location, ArchiMate_Node, ArchiMate_Plateau oder UML-Packages/-Frames unterstützt.";
        return ContainmentMode.None;
    }
}
