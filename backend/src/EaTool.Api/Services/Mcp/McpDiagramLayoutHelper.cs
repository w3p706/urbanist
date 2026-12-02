using System.ComponentModel;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;

namespace EaTool.Api.Services.Mcp;

public sealed class McpDiagramNodeInput
{
    [Description("Eindeutige lokale Referenz-ID innerhalb dieses Aufrufs, z. B. 'n1', 'app-erp'.")]
    public string RefId { get; set; } = string.Empty;

    [Description("Optional: UUID eines bereits bestehenden Modellelements, das wiederverwendet werden soll.")]
    public string? ExistingElementId { get; set; }

    [Description("ElementType für neue Elemente, z. B. ArchiMate_ApplicationComponent, UML_Class, BPMN_ServiceTask.")]
    public string? ElementType { get; set; }

    [Description("Titel des neuen Elements (erforderlich, wenn existingElementId nicht gesetzt ist).")]
    public string? Title { get; set; }

    [Description("Optionaler Alias / Kürzel.")]
    public string? Alias { get; set; }

    [Description("Optionale Beschreibung.")]
    public string? Description { get; set; }

    [Description("Optionale Package-UUID für neue Elemente (Standard: Ziel-Package der View).")]
    public string? PackageId { get; set; }

    [Description("Optionale RefId eines Container-Knotens (z. B. BPMN_Pool, BPMN_Lane, ArchiMate_Grouping).")]
    public string? ParentRefId { get; set; }

    [Description("Optionaler Stereotyp (z. B. 'service').")]
    public string? Stereotype { get; set; }

    [Description("Optionale UML-Attributzeilen.")]
    public List<string>? Attributes { get; set; }

    [Description("Optionale UML-Operationszeilen.")]
    public List<string>? Operations { get; set; }

    [Description("Optionale BPMN Event-Definition (None, Message, Timer, Error, ...).")]
    public string? BpmnEventDefinition { get; set; }

    [Description("Optionales BPMN Interrupting-Flag.")]
    public bool? BpmnIsInterrupting { get; set; }

    [Description("Optionale BPMN Loop-Charakteristik.")]
    public string? BpmnLoopCharacteristic { get; set; }

    [Description("Optionales BPMN Compensation-Flag.")]
    public bool? BpmnIsForCompensation { get; set; }

    [Description("Optionales BPMN Ad-hoc-Flag.")]
    public bool? BpmnIsAdHoc { get; set; }

    [Description("Optionales BPMN Expanded-Flag.")]
    public bool? BpmnIsExpanded { get; set; }

    [Description("Optionales BPMN Collection-Flag.")]
    public bool? BpmnIsCollection { get; set; }

    [Description("Optionaler BPMN DataState.")]
    public string? BpmnDataState { get; set; }

    [Description("Optionale logische Rasterzeile (0-basiert, für sauberes automatisches Grid-Layout).")]
    public int? Row { get; set; }

    [Description("Optionale logische Rasterspalte (0-basiert).")]
    public int? Col { get; set; }

    [Description("Optionale Spaltenbreite im Raster (Standard: 1).")]
    public int? ColSpan { get; set; }

    [Description("Optionale explizite X-Koordinate in Pixeln.")]
    public double? X { get; set; }

    [Description("Optionale explizite Y-Koordinate in Pixeln.")]
    public double? Y { get; set; }

    [Description("Optionale Knotenbreite in Pixeln.")]
    public double? Width { get; set; }

    [Description("Optionale Knotenhöhe in Pixeln.")]
    public double? Height { get; set; }
}

public sealed class McpDiagramEdgeInput
{
    [Description("RefId des Quell-Knotens aus der nodes-Liste (oder RefId eines bereits auf der View vorhandenen Knotens).")]
    public string SourceRefId { get; set; } = string.Empty;

    [Description("RefId des Ziel-Knotens aus der nodes-Liste.")]
    public string TargetRefId { get; set; } = string.Empty;

    [Description("Normativer Beziehungstyp, z. B. Serving, Realization, Flow, Triggering, Association, SequenceFlow.")]
    public string RelationshipType { get; set; } = string.Empty;

    [Description("Optionale UUID einer bestehenden Beziehung zur Wiederverwendung.")]
    public string? ExistingRelationshipId { get; set; }

    [Description("Optionaler Beziehungsname / Beschriftung.")]
    public string? Name { get; set; }

    [Description("Optionale Beschreibung.")]
    public string? Description { get; set; }

    [Description("Optionaler Quell-Anschluss: top, right, bottom, left.")]
    public string? SourceHandle { get; set; }

    [Description("Optionaler Ziel-Anschluss: top, right, bottom, left.")]
    public string? TargetHandle { get; set; }

    [Description("Optionaler ArchiMate AccessType (Access, Read, Write, ReadWrite).")]
    public string? AccessType { get; set; }

    [Description("Optionaler ArchiMate InfluenceModifier (+, ++, -, --, +/-).")]
    public string? InfluenceModifier { get; set; }

    [Description("Optionales ArchiMate IsDirected-Flag (Association).")]
    public bool? IsDirected { get; set; }

    [Description("Optionale UML Quell-Multiplizität.")]
    public string? SourceMultiplicity { get; set; }

    [Description("Optionale UML Ziel-Multiplizität.")]
    public string? TargetMultiplicity { get; set; }

    [Description("Optionale UML Quell-Rolle.")]
    public string? SourceRole { get; set; }

    [Description("Optionale UML Ziel-Rolle.")]
    public string? TargetRole { get; set; }

    [Description("Optionaler Stereotyp.")]
    public string? Stereotype { get; set; }

    [Description("Optionales BPMN DefaultFlow-Flag (SequenceFlow).")]
    public bool? IsDefaultFlow { get; set; }

    [Description("Optionale BPMN ConditionExpression (SequenceFlow).")]
    public string? ConditionExpression { get; set; }
}

public static class McpDiagramLayoutHelper
{
    private const double CellStepX = 280;
    private const double CellStepY = 150;
    private const double MarginX = 80;
    private const double MarginY = 80;
    private const double DefaultNodeWidth = 220;
    private const double DefaultNodeHeight = 96;
    private const double ContainerPadX = 36;
    private const double ContainerPadTop = 52;
    private const double ContainerPadBottom = 32;
    private const int MaxColsPerRow = 4;

    public sealed record ComputedBox(double X, double Y, double Width, double Height);

    public static Dictionary<string, ComputedBox> ComputeLayout(
        IReadOnlyList<(McpDiagramNodeInput Input, string ResolvedElementType, bool AlreadyOnView, ComputedBox? ExistingBox)> nodes,
        double baseOffsetY)
    {
        var boxes = new Dictionary<string, ComputedBox>(StringComparer.Ordinal);
        var byRef = nodes.ToDictionary(n => n.Input.RefId, StringComparer.Ordinal);

        // Preserve existing nodes on extendView
        foreach (var item in nodes)
        {
            if (item.AlreadyOnView && item.ExistingBox is not null)
            {
                boxes[item.Input.RefId] = item.ExistingBox;
            }
        }

        // Group children by parentRefId (only valid containers in this batch)
        var childrenByParent = new Dictionary<string, List<(McpDiagramNodeInput Input, string ResolvedElementType)>>(StringComparer.Ordinal);
        var topLevel = new List<(McpDiagramNodeInput Input, string ResolvedElementType)>();

        foreach (var item in nodes)
        {
            if (boxes.ContainsKey(item.Input.RefId))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(item.Input.ParentRefId) &&
                byRef.ContainsKey(item.Input.ParentRefId) &&
                !string.Equals(item.Input.ParentRefId, item.Input.RefId, StringComparison.Ordinal))
            {
                if (!childrenByParent.TryGetValue(item.Input.ParentRefId, out var list))
                {
                    list = new List<(McpDiagramNodeInput, string)>();
                    childrenByParent[item.Input.ParentRefId] = list;
                }
                list.Add((item.Input, item.ResolvedElementType));
            }
            else
            {
                topLevel.Add((item.Input, item.ResolvedElementType));
            }
        }

        // Assign semantic rows & cols for top-level nodes that don't have explicit X/Y
        var occupied = new HashSet<(int Row, int Col)>();
        var pendingAuto = new List<(McpDiagramNodeInput Input, string ElementType, int PreferredRow)>();

        foreach (var (input, elType) in topLevel)
        {
            if (input.X.HasValue && input.Y.HasValue && double.IsFinite(input.X.Value) && double.IsFinite(input.Y.Value))
            {
                var (w, h) = ResolveSize(input, elType, childrenByParent.GetValueOrDefault(input.RefId));
                boxes[input.RefId] = new ComputedBox(Math.Round(input.X.Value), Math.Round(input.Y.Value), w, h);
                continue;
            }

            if (input.Row.HasValue && input.Col.HasValue)
            {
                var row = Math.Max(0, input.Row.Value);
                var col = Math.Max(0, input.Col.Value);
                var span = Math.Clamp(input.ColSpan ?? 1, 1, 6);
                while (IsOccupied(occupied, row, col, span))
                {
                    col++;
                }
                MarkOccupied(occupied, row, col, span);
                var (baseW, baseH) = ResolveSize(input, elType, childrenByParent.GetValueOrDefault(input.RefId));
                var width = span > 1 ? Math.Max(baseW, span * CellStepX - 60) : baseW;
                boxes[input.RefId] = new ComputedBox(
                    Math.Round(MarginX + col * CellStepX),
                    Math.Round(MarginY + baseOffsetY + row * CellStepY),
                    width,
                    baseH);
                continue;
            }

            pendingAuto.Add((input, elType, GetSemanticLayerRank(elType)));
        }

        // Compact layer ranks into sequential rows (max 4 items per row)
        var nextRow = occupied.Count > 0 ? occupied.Max(c => c.Row) + 1 : 0;
        foreach (var group in pendingAuto.GroupBy(p => p.PreferredRow).OrderBy(g => g.Key))
        {
            var col = 0;
            foreach (var item in group)
            {
                if (col >= MaxColsPerRow)
                {
                    nextRow++;
                    col = 0;
                }

                while (occupied.Contains((nextRow, col)))
                {
                    col++;
                    if (col >= MaxColsPerRow)
                    {
                        nextRow++;
                        col = 0;
                    }
                }

                occupied.Add((nextRow, col));
                var (w, h) = ResolveSize(item.Input, item.ElementType, childrenByParent.GetValueOrDefault(item.Input.RefId));
                boxes[item.Input.RefId] = new ComputedBox(
                    Math.Round(MarginX + col * CellStepX),
                    Math.Round(MarginY + baseOffsetY + nextRow * CellStepY),
                    w,
                    h);
                col++;
            }

            nextRow++;
        }

        // Position nested children inside their parent containers (relative coordinates in Vue Flow!)
        foreach (var (parentRef, children) in childrenByParent)
        {
            var childCol = 0;
            var childRow = 0;
            double maxRight = 0;
            double maxBottom = 0;

            foreach (var (childInput, childType) in children)
            {
                var (cw, ch) = ResolveSize(childInput, childType, childrenByParent.GetValueOrDefault(childInput.RefId));
                double cx;
                double cy;

                if (childInput.X.HasValue && childInput.Y.HasValue && double.IsFinite(childInput.X.Value) && double.IsFinite(childInput.Y.Value))
                {
                    cx = Math.Round(childInput.X.Value);
                    cy = Math.Round(childInput.Y.Value);
                }
                else
                {
                    cx = Math.Round(ContainerPadX + childCol * (Math.Max(cw, 180) + 48));
                    cy = Math.Round(ContainerPadTop + childRow * (Math.Max(ch, 88) + 40));
                    childCol++;
                    if (childCol >= MaxColsPerRow)
                    {
                        childCol = 0;
                        childRow++;
                    }
                }

                boxes[childInput.RefId] = new ComputedBox(cx, cy, cw, ch);
                maxRight = Math.Max(maxRight, cx + cw);
                maxBottom = Math.Max(maxBottom, cy + ch);
            }

            // Ensure parent container is large enough to hold its children
            if (boxes.TryGetValue(parentRef, out var parentBox))
            {
                var neededW = Math.Max(parentBox.Width, maxRight + ContainerPadX);
                var neededH = Math.Max(parentBox.Height, maxBottom + ContainerPadBottom);
                boxes[parentRef] = parentBox with { Width = Math.Round(neededW), Height = Math.Round(neededH) };
            }
        }

        return boxes;
    }

    public static (string? SourceHandle, string? TargetHandle) ResolveEdgeHandles(
        ComputedBox? source,
        ComputedBox? target,
        string? explicitSourceHandle,
        string? explicitTargetHandle)
    {
        var src = EdgeHandles.IsValidOrNull(explicitSourceHandle) && !string.IsNullOrWhiteSpace(explicitSourceHandle)
            ? explicitSourceHandle.Trim().ToLowerInvariant()
            : null;
        var tgt = EdgeHandles.IsValidOrNull(explicitTargetHandle) && !string.IsNullOrWhiteSpace(explicitTargetHandle)
            ? explicitTargetHandle.Trim().ToLowerInvariant()
            : null;

        if (src is not null && tgt is not null)
        {
            return (src, tgt);
        }

        if (source is null || target is null)
        {
            return (src, tgt);
        }

        var dx = (target.X + target.Width / 2.0) - (source.X + source.Width / 2.0);
        var dy = (target.Y + target.Height / 2.0) - (source.Y + source.Height / 2.0);

        if (Math.Abs(dx) >= Math.Abs(dy))
        {
            return dx >= 0
                ? (src ?? EdgeHandles.Right, tgt ?? EdgeHandles.Left)
                : (src ?? EdgeHandles.Left, tgt ?? EdgeHandles.Right);
        }

        return dy >= 0
            ? (src ?? EdgeHandles.Bottom, tgt ?? EdgeHandles.Top)
            : (src ?? EdgeHandles.Top, tgt ?? EdgeHandles.Bottom);
    }

    private static (double Width, double Height) ResolveSize(
        McpDiagramNodeInput input,
        string elementType,
        List<(McpDiagramNodeInput Input, string ResolvedElementType)>? children)
    {
        var (defaultW, defaultH) = BpmnRelationshipMatrix.IsBpmnElement(elementType)
            ? BpmnRelationshipMatrix.GetDefaultNodeSize(elementType)
            : (DefaultNodeWidth, DefaultNodeHeight);

        if (children is { Count: > 0 })
        {
            defaultW = Math.Max(defaultW, 480);
            defaultH = Math.Max(defaultH, 220);
        }

        var w = input.Width.HasValue && double.IsFinite(input.Width.Value) && input.Width.Value > 0
            ? Math.Round(input.Width.Value)
            : defaultW;
        var h = input.Height.HasValue && double.IsFinite(input.Height.Value) && input.Height.Value > 0
            ? Math.Round(input.Height.Value)
            : defaultH;
        return (w, h);
    }

    private static bool IsOccupied(HashSet<(int Row, int Col)> occupied, int row, int col, int span)
    {
        for (var i = 0; i < span; i++)
        {
            if (occupied.Contains((row, col + i)))
            {
                return true;
            }
        }
        return false;
    }

    private static void MarkOccupied(HashSet<(int Row, int Col)> occupied, int row, int col, int span)
    {
        for (var i = 0; i < span; i++)
        {
            occupied.Add((row, col + i));
        }
    }

    private static int GetSemanticLayerRank(string elementType)
    {
        // ArchiMate layered top-to-bottom order
        if (elementType is ElementTypes.ArchiMateStakeholder or ElementTypes.ArchiMateDriver
            or ElementTypes.ArchiMateAssessment or ElementTypes.ArchiMateGoal or ElementTypes.ArchiMateOutcome
            or ElementTypes.ArchiMatePrinciple or ElementTypes.ArchiMateRequirement or ElementTypes.ArchiMateConstraint
            or ElementTypes.ArchiMateMeaning or ElementTypes.ArchiMateValue)
            return 0;

        if (elementType is ElementTypes.ArchiMateResource or ElementTypes.ArchiMateCapability
            or ElementTypes.ArchiMateValueStream or ElementTypes.ArchiMateCourseOfAction)
            return 1;

        if (elementType is ElementTypes.ArchiMateBusinessActor or ElementTypes.ArchiMateBusinessRole
            or ElementTypes.ArchiMateBusinessCollaboration or ElementTypes.ArchiMateBusinessInterface
            or ElementTypes.ArchiMateBusinessProcess or ElementTypes.ArchiMateBusinessFunction
            or ElementTypes.ArchiMateBusinessInteraction or ElementTypes.ArchiMateBusinessEvent
            or ElementTypes.ArchiMateBusinessService or ElementTypes.ArchiMateBusinessObject
            or ElementTypes.ArchiMateContract or ElementTypes.ArchiMateRepresentation or ElementTypes.ArchiMateProduct)
            return 2;

        if (elementType is ElementTypes.ArchiMateApplicationComponent or ElementTypes.ArchiMateApplicationCollaboration
            or ElementTypes.ArchiMateApplicationInterface or ElementTypes.ArchiMateApplicationFunction
            or ElementTypes.ArchiMateApplicationInteraction or ElementTypes.ArchiMateApplicationProcess
            or ElementTypes.ArchiMateApplicationEvent or ElementTypes.ArchiMateApplicationService
            or ElementTypes.ArchiMateDataObject)
            return 3;

        if (elementType is ElementTypes.ArchiMateNode or ElementTypes.ArchiMateDevice
            or ElementTypes.ArchiMateSystemSoftware or ElementTypes.ArchiMateTechnologyCollaboration
            or ElementTypes.ArchiMateTechnologyInterface or ElementTypes.ArchiMatePath
            or ElementTypes.ArchiMateCommunicationNetwork or ElementTypes.ArchiMateTechnologyFunction
            or ElementTypes.ArchiMateTechnologyProcess or ElementTypes.ArchiMateTechnologyInteraction
            or ElementTypes.ArchiMateTechnologyEvent or ElementTypes.ArchiMateTechnologyService
            or ElementTypes.ArchiMateArtifact or ElementTypes.ArchiMateEquipment or ElementTypes.ArchiMateFacility
            or ElementTypes.ArchiMateDistributionNetwork or ElementTypes.ArchiMateMaterial)
            return 4;

        if (elementType is ElementTypes.ArchiMateWorkPackage or ElementTypes.ArchiMateDeliverable
            or ElementTypes.ArchiMateImplementationEvent or ElementTypes.ArchiMatePlateau or ElementTypes.ArchiMateGap)
            return 5;

        // BPMN / UML default order
        if (elementType is ElementTypes.BpmnPool or ElementTypes.UmlActor or ElementTypes.UmlInterface)
            return 0;

        if (elementType is ElementTypes.BpmnDataObject or ElementTypes.BpmnDataStore or ElementTypes.BpmnTextAnnotation or ElementTypes.UmlNote)
            return 2;

        return 1;
    }
}
