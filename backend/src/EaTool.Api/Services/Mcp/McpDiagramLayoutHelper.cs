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

    [Description("Optionale RefId eines Container-Knotens aus derselben nodes-Liste. Echte Verschachtelung nur für BPMN (Pool/Lane/SubProcess/BoundaryEvent) und UML-Lifeline → ExecutionSpecification (x/y relativ zum Container). Visuelle Einbettung (Kind liegt innerhalb des Container-Rahmens, keine Elternbeziehung; x/y relativ zum Container) für ArchiMate_Grouping, ArchiMate_Location, ArchiMate_Node, ArchiMate_Plateau sowie UML-Packages/-Frames. Bei anderen Eltern (z. B. ArchiMate_ValueStream) wird parentRefId ignoriert und eine Warnung zurückgegeben – bilde die Hierarchie dort mit einer Composition-/Aggregation-Beziehung ab.")]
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
    // All spacings are multiples of the 10px grid; free block shapes are sized in 20px steps
    // (NodeSizing) so node centres land on the grid and edges between them can run straight.
    private const double DefaultNodeWidth = 220;
    private const double DefaultNodeHeight = 100;
    private const double ContainerPadX = 40;
    private const double ContainerPadTop = 60;
    private const double ContainerPadBottom = 40;
    private const double ChildGapX = 40;
    private const double ChildGapY = 40;
    private const int MaxColsPerRow = 4;

    public sealed record ComputedBox(double X, double Y, double Width, double Height);

    /// <summary>
    /// Layout result. <see cref="Boxes"/> hold the coordinates exactly as they are persisted:
    /// parent-relative for <see cref="StructuralChildRefs"/> (real ParentNodeId), absolute for everything else
    /// (top-level nodes and visually enclosed children).
    /// </summary>
    public sealed record LayoutResult(
        Dictionary<string, ComputedBox> Boxes,
        HashSet<string> StructuralChildRefs,
        List<string> Warnings);

    private sealed record Child(McpDiagramNodeInput Input, string ElementType, ContainmentMode Mode);

    public static LayoutResult ComputeLayout(
        IReadOnlyList<(McpDiagramNodeInput Input, string ResolvedElementType, bool AlreadyOnView, ComputedBox? ExistingBox)> nodes,
        double baseOffsetY)
    {
        var warnings = new List<string>();
        var byRef = nodes.ToDictionary(n => n.Input.RefId, StringComparer.Ordinal);
        baseOffsetY = NodeSizing.SnapToGrid(baseOffsetY);
        string Label(string refId) => byRef.TryGetValue(refId, out var n) && !string.IsNullOrWhiteSpace(n.Input.Title)
            ? n.Input.Title!.Trim()
            : refId;

        // Persisted boxes are never moved or resized
        var fixedBoxes = new Dictionary<string, ComputedBox>(StringComparer.Ordinal);
        foreach (var item in nodes)
        {
            if (item.AlreadyOnView && item.ExistingBox is not null)
            {
                fixedBoxes[item.Input.RefId] = item.ExistingBox;
            }
        }

        // 1. Resolve valid parent links (single source of truth: DiagramContainment)
        var parentOf = new Dictionary<string, (string Parent, ContainmentMode Mode)>(StringComparer.Ordinal);
        foreach (var item in nodes)
        {
            var refId = item.Input.RefId;
            var parentRef = item.Input.ParentRefId?.Trim();
            if (fixedBoxes.ContainsKey(refId) || string.IsNullOrWhiteSpace(parentRef))
            {
                continue;
            }

            if (string.Equals(parentRef, refId, StringComparison.Ordinal))
            {
                warnings.Add($"Verschachtelung ignoriert („{Label(refId)}“ verweist auf sich selbst).");
                continue;
            }

            if (!byRef.TryGetValue(parentRef, out var parentNode))
            {
                warnings.Add($"Verschachtelung ignoriert („{Label(refId)}“): parentRefId „{parentRef}“ ist nicht Teil von nodes.");
                continue;
            }

            var mode = DiagramContainment.Resolve(parentNode.ResolvedElementType, item.ResolvedElementType, out _);
            if (mode == ContainmentMode.None)
            {
                warnings.Add(
                    $"Verschachtelung ignoriert („{Label(refId)}“ in „{Label(parentRef)}“): {parentNode.ResolvedElementType} kann {item.ResolvedElementType} nicht enthalten. " +
                    "Der Knoten wird eigenständig platziert; bilde die Zugehörigkeit mit einer Composition-/Aggregation-Beziehung ab oder verwende einen Container wie ArchiMate_Grouping.");
                continue;
            }

            parentOf[refId] = (parentRef, mode);
        }

        // Break cycles defensively so every node stays reachable from a top-level node
        foreach (var refId in parentOf.Keys.ToList())
        {
            var visited = new HashSet<string>(StringComparer.Ordinal) { refId };
            var cur = refId;
            while (parentOf.TryGetValue(cur, out var link))
            {
                if (!visited.Add(link.Parent))
                {
                    warnings.Add($"Verschachtelung ignoriert („{Label(refId)}“): zyklische parentRefId-Kette.");
                    parentOf.Remove(refId);
                    break;
                }
                cur = link.Parent;
            }
        }

        var childrenByParent = new Dictionary<string, List<Child>>(StringComparer.Ordinal);
        var topLevel = new List<(McpDiagramNodeInput Input, string ResolvedElementType)>();
        foreach (var item in nodes)
        {
            var refId = item.Input.RefId;
            if (fixedBoxes.ContainsKey(refId))
            {
                continue;
            }

            if (parentOf.TryGetValue(refId, out var link))
            {
                if (!childrenByParent.TryGetValue(link.Parent, out var list))
                {
                    list = new List<Child>();
                    childrenByParent[link.Parent] = list;
                }
                list.Add(new Child(item.Input, item.ResolvedElementType, link.Mode));
            }
            else
            {
                topLevel.Add((item.Input, item.ResolvedElementType));
            }
        }

        // 2. Lay out container contents (parent-relative), bottom-up so nested containers grow before their parents
        var sizes = new Dictionary<string, (double W, double H)>(StringComparer.Ordinal);
        foreach (var (refId, fb) in fixedBoxes)
        {
            sizes[refId] = (fb.Width, fb.Height);
        }

        var relBoxes = new Dictionary<string, ComputedBox>(StringComparer.Ordinal);
        var laidOut = new HashSet<string>(StringComparer.Ordinal);

        (double W, double H) SizeOf(string refId)
        {
            if (sizes.TryGetValue(refId, out var known))
            {
                return known;
            }

            var n = byRef[refId];
            return ResolveSize(n.Input, n.ResolvedElementType, ChildTuples(refId));
        }

        List<(McpDiagramNodeInput Input, string ResolvedElementType)>? ChildTuples(string refId) =>
            childrenByParent.TryGetValue(refId, out var cs) ? cs.Select(c => (c.Input, c.ElementType)).ToList() : null;

        void LayoutContainer(string parentRef)
        {
            if (!laidOut.Add(parentRef))
            {
                return;
            }

            var children = childrenByParent[parentRef];
            foreach (var c in children)
            {
                if (childrenByParent.ContainsKey(c.Input.RefId))
                {
                    LayoutContainer(c.Input.RefId);
                }
            }

            double cursorX = ContainerPadX;
            double cursorY = ContainerPadTop;
            double rowMaxH = 0;
            var col = 0;
            double maxRight = 0;
            double maxBottom = 0;

            foreach (var c in children)
            {
                var childRef = c.Input.RefId;
                var (cw, ch) = SizeOf(childRef);
                sizes[childRef] = (cw, ch);

                double cx;
                double cy;
                if (HasExplicitXY(c.Input))
                {
                    cx = NodeSizing.SnapToGrid(c.Input.X!.Value);
                    cy = NodeSizing.SnapToGrid(c.Input.Y!.Value);
                }
                else
                {
                    if (col >= MaxColsPerRow)
                    {
                        col = 0;
                        cursorX = ContainerPadX;
                        cursorY += rowMaxH + ChildGapY;
                        rowMaxH = 0;
                    }

                    cx = cursorX;
                    cy = cursorY;
                    cursorX += NodeSizing.CeilSize(null, Math.Max(cw, 180)) + ChildGapX;
                    rowMaxH = Math.Max(rowMaxH, NodeSizing.CeilSize(null, Math.Max(ch, 88)));
                    col++;
                }

                relBoxes[childRef] = new ComputedBox(cx, cy, cw, ch);
                maxRight = Math.Max(maxRight, cx + cw);
                maxBottom = Math.Max(maxBottom, cy + ch);
            }

            var current = SizeOf(parentRef);
            if (fixedBoxes.ContainsKey(parentRef))
            {
                if (maxRight + ContainerPadX > current.W + 0.5 || maxBottom + ContainerPadBottom > current.H + 0.5)
                {
                    warnings.Add($"Inhalte von „{Label(parentRef)}“ passen nicht vollständig in den bestehenden Container (Grösse bleibt unverändert).");
                }
                return;
            }

            var parentType = byRef.TryGetValue(parentRef, out var parentItem) ? parentItem.ResolvedElementType : null;
            sizes[parentRef] = (
                NodeSizing.CeilSize(parentType, Math.Max(current.W, maxRight + ContainerPadX)),
                NodeSizing.CeilSize(parentType, Math.Max(current.H, maxBottom + ContainerPadBottom)));
        }

        foreach (var parentRef in childrenByParent.Keys.ToList())
        {
            LayoutContainer(parentRef);
        }

        // 3. Place top-level nodes on the semantic grid; sized containers reserve all cells they cover
        var boxes = new Dictionary<string, ComputedBox>(StringComparer.Ordinal);
        foreach (var (refId, fb) in fixedBoxes)
        {
            boxes[refId] = fb;
        }

        var occupied = new HashSet<(int Row, int Col)>();
        var pendingAuto = new List<(McpDiagramNodeInput Input, string ElementType, int PreferredRow)>();

        foreach (var (input, elType) in topLevel)
        {
            var (baseW, baseH) = SizeOf(input.RefId);

            if (HasExplicitXY(input))
            {
                boxes[input.RefId] = new ComputedBox(NodeSizing.SnapToGrid(input.X!.Value), NodeSizing.SnapToGrid(input.Y!.Value), baseW, baseH);
                continue;
            }

            if (input.Row.HasValue && input.Col.HasValue)
            {
                var row = Math.Max(0, input.Row.Value);
                var col = Math.Max(0, input.Col.Value);
                var span = Math.Clamp(input.ColSpan ?? 1, 1, 6);
                var width = span > 1 ? NodeSizing.CeilSize(elType, Math.Max(baseW, span * CellStepX - 60)) : baseW;
                var colSpan = Math.Max(span, CellsCovered(width, CellStepX, 40));
                var rowSpan = CellsCovered(baseH, CellStepY, 30);
                while (!IsFree(occupied, row, col, colSpan, rowSpan))
                {
                    col++;
                }
                Mark(occupied, row, col, colSpan, rowSpan);
                boxes[input.RefId] = new ComputedBox(
                    Math.Round(MarginX + col * CellStepX),
                    Math.Round(MarginY + baseOffsetY + row * CellStepY),
                    width,
                    baseH);
                continue;
            }

            pendingAuto.Add((input, elType, GetSemanticLayerRank(elType)));
        }

        // Compact layer ranks into sequential rows (max 4 columns per row)
        var nextRow = occupied.Count > 0 ? occupied.Max(c => c.Row) + 1 : 0;
        foreach (var group in pendingAuto.GroupBy(p => p.PreferredRow).OrderBy(g => g.Key))
        {
            var groupStartRow = nextRow;
            var lastRowUsed = groupStartRow;
            foreach (var item in group)
            {
                var (w, h) = SizeOf(item.Input.RefId);
                var colSpan = Math.Min(MaxColsPerRow, CellsCovered(w, CellStepX, 40));
                var rowSpan = CellsCovered(h, CellStepY, 30);

                var row = groupStartRow;
                var col = 0;
                while (col + colSpan > MaxColsPerRow || !IsFree(occupied, row, col, colSpan, rowSpan))
                {
                    col++;
                    if (col + colSpan > MaxColsPerRow)
                    {
                        col = 0;
                        row++;
                    }
                }

                Mark(occupied, row, col, colSpan, rowSpan);
                lastRowUsed = Math.Max(lastRowUsed, row + rowSpan - 1);
                boxes[item.Input.RefId] = new ComputedBox(
                    Math.Round(MarginX + col * CellStepX),
                    Math.Round(MarginY + baseOffsetY + row * CellStepY),
                    w,
                    h);
            }

            nextRow = lastRowUsed + 1;
        }

        // 4. Convert container-relative boxes to persisted coordinates, top-down
        var structuralChildren = new HashSet<string>(StringComparer.Ordinal);
        var absOrigin = new Dictionary<string, (double X, double Y)>(StringComparer.Ordinal);
        foreach (var (refId, box) in boxes)
        {
            absOrigin[refId] = (box.X, box.Y);
        }

        void Resolve(string parentRef)
        {
            if (!childrenByParent.TryGetValue(parentRef, out var children))
            {
                return;
            }

            var parentAbs = absOrigin[parentRef];
            foreach (var c in children)
            {
                var rel = relBoxes[c.Input.RefId];
                absOrigin[c.Input.RefId] = (parentAbs.X + rel.X, parentAbs.Y + rel.Y);
                if (c.Mode == ContainmentMode.Structural)
                {
                    structuralChildren.Add(c.Input.RefId);
                    boxes[c.Input.RefId] = rel;
                }
                else
                {
                    boxes[c.Input.RefId] = new ComputedBox(parentAbs.X + rel.X, parentAbs.Y + rel.Y, rel.Width, rel.Height);
                }

                Resolve(c.Input.RefId);
            }
        }

        foreach (var parentRef in childrenByParent.Keys.Where(k => boxes.ContainsKey(k) && !parentOf.ContainsKey(k)).ToList())
        {
            Resolve(parentRef);
        }

        // Grown containers keep their size in the persisted box
        foreach (var parentRef in childrenByParent.Keys)
        {
            if (!fixedBoxes.ContainsKey(parentRef) && boxes.TryGetValue(parentRef, out var pb))
            {
                var (gw, gh) = sizes[parentRef];
                boxes[parentRef] = pb with { Width = gw, Height = gh };
            }
        }

        return new LayoutResult(boxes, structuralChildren, warnings);
    }

    private static bool HasExplicitXY(McpDiagramNodeInput input) =>
        input.X.HasValue && input.Y.HasValue && double.IsFinite(input.X.Value) && double.IsFinite(input.Y.Value);

    private static int CellsCovered(double size, double step, double gap) =>
        Math.Max(1, (int)Math.Ceiling((size + gap) / step));

    private static bool IsFree(HashSet<(int Row, int Col)> occupied, int row, int col, int colSpan, int rowSpan)
    {
        for (var r = 0; r < rowSpan; r++)
        {
            for (var c = 0; c < colSpan; c++)
            {
                if (occupied.Contains((row + r, col + c)))
                {
                    return false;
                }
            }
        }
        return true;
    }

    private static void Mark(HashSet<(int Row, int Col)> occupied, int row, int col, int colSpan, int rowSpan)
    {
        for (var r = 0; r < rowSpan; r++)
        {
            for (var c = 0; c < colSpan; c++)
            {
                occupied.Add((row + r, col + c));
            }
        }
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
        var (defaultW, defaultH) = ElementTypes.IsJunction(elementType) ? (20d, 20d)
            : BpmnRelationshipMatrix.IsBpmnElement(elementType)
            ? BpmnRelationshipMatrix.GetDefaultNodeSize(elementType)
            : (DefaultNodeWidth, DefaultNodeHeight);

        if (children is { Count: > 0 })
        {
            defaultW = Math.Max(defaultW, 480);
            defaultH = Math.Max(defaultH, 220);
        }

        var w = input.Width.HasValue && double.IsFinite(input.Width.Value) && input.Width.Value > 0
            ? input.Width.Value
            : defaultW;
        var h = input.Height.HasValue && double.IsFinite(input.Height.Value) && input.Height.Value > 0
            ? input.Height.Value
            : defaultH;
        // Free block shapes snap to 20px steps; fixed symbols (events, gateways, lifelines …) keep their size.
        return NodeSizing.UsesFreeShapeSizeStep(elementType)
            ? (NodeSizing.SnapSize(elementType, w), NodeSizing.SnapSize(elementType, h))
            : (Math.Round(w), Math.Round(h));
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
