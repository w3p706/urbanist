using EaTool.Api.Domain;

namespace EaTool.Api.Services.Layout;

/// <summary>
/// Deterministic "Zeilen ausrichten" layout. Port of <c>computeRowAlignedLayout</c> in
/// <c>frontend/src/utils/diagramAutoLayout.ts</c>; keep both in sync (same defaults, same rounding).
/// Groups nodes into rows by Y proximity, sorts each row left-to-right, normalises gaps, centres
/// narrower rows, puts every node centre on the 10px grid and picks orthogonal edge handles.
/// </summary>
public static class RowAlignedLayout
{
    public sealed record NodeInput(Guid NodeId, double X, double Y, double Width, double Height);

    public sealed record EdgeInput(Guid EdgeId, Guid SourceNodeId, Guid TargetNodeId);

    public sealed record SolvedNode(Guid NodeId, double X, double Y, double Width, double Height);

    public sealed record SolvedEdge(Guid EdgeId, string SourceHandle, string TargetHandle);

    public sealed record Result(int RowCount, IReadOnlyList<SolvedNode> Nodes, IReadOnlyList<SolvedEdge> Edges);

    public const double ColGap = 90;
    public const double RowGap = 130;
    public const double MarginX = 40;
    public const double MarginY = 40;
    public const double RowThreshold = 40;

    public static Result Compute(IReadOnlyList<NodeInput> nodes, IReadOnlyList<EdgeInput> edges)
    {
        if (nodes.Count == 0)
        {
            return new Result(0, [], []);
        }

        static (double W, double H) SizeOf(NodeInput n) => (
            double.IsFinite(n.Width) && n.Width > 0 ? RoundJs(n.Width) : 220,
            double.IsFinite(n.Height) && n.Height > 0 ? RoundJs(n.Height) : 100);

        var sorted = nodes
            .OrderBy(n => n.Y)
            .ThenBy(n => n.X)
            .ThenBy(n => n.NodeId.ToString(), StringComparer.Ordinal)
            .ToList();

        var rows = new List<List<NodeInput>>();
        foreach (var n in sorted)
        {
            var lastRow = rows.Count > 0 ? rows[^1] : null;
            if (lastRow is not null && Math.Abs(lastRow[0].Y - n.Y) < RowThreshold)
            {
                lastRow.Add(n);
            }
            else
            {
                rows.Add([n]);
            }
        }

        for (var i = 0; i < rows.Count; i++)
        {
            rows[i] = rows[i]
                .OrderBy(n => n.X)
                .ThenBy(n => n.NodeId.ToString(), StringComparer.Ordinal)
                .ToList();
        }

        var rowWidths = rows
            .Select(row => row.Sum(n => SizeOf(n).W) + Math.Max(0, row.Count - 1) * ColGap)
            .ToList();
        var rowHeights = rows.Select(row => row.Max(n => SizeOf(n).H)).ToList();
        var widestRowWidth = rowWidths.Max();

        var posByNode = new Dictionary<Guid, (double X, double Y, int Row)>();
        var solvedNodes = new List<SolvedNode>(nodes.Count);

        var cursorY = MarginY;
        for (var ri = 0; ri < rows.Count; ri++)
        {
            var offX = (widestRowWidth - rowWidths[ri]) / 2;
            var cursorX = MarginX + offX;
            var rowCenterY = Snap(cursorY + rowHeights[ri] / 2);
            foreach (var n in rows[ri])
            {
                var (w, h) = SizeOf(n);
                var x = RoundJs(Snap(cursorX + w / 2) - w / 2);
                var y = RoundJs(rowCenterY - h / 2);
                posByNode[n.NodeId] = (x, y, ri);
                solvedNodes.Add(new SolvedNode(n.NodeId, x, y, w, h));
                cursorX += w + ColGap;
            }
            cursorY += rowHeights[ri] + RowGap;
        }

        var solvedEdges = new List<SolvedEdge>();
        foreach (var edge in edges)
        {
            if (edge.SourceNodeId == edge.TargetNodeId) continue;
            if (!posByNode.TryGetValue(edge.SourceNodeId, out var src)) continue;
            if (!posByNode.TryGetValue(edge.TargetNodeId, out var tgt)) continue;

            string sourceHandle;
            string targetHandle;
            if (src.Row == tgt.Row)
            {
                (sourceHandle, targetHandle) = src.X < tgt.X
                    ? (EdgeHandles.Right, EdgeHandles.Left)
                    : (EdgeHandles.Left, EdgeHandles.Right);
            }
            else if (src.Row > tgt.Row)
            {
                (sourceHandle, targetHandle) = (EdgeHandles.Top, EdgeHandles.Bottom);
            }
            else
            {
                (sourceHandle, targetHandle) = (EdgeHandles.Bottom, EdgeHandles.Top);
            }

            solvedEdges.Add(new SolvedEdge(edge.EdgeId, sourceHandle, targetHandle));
        }

        return new Result(rows.Count, solvedNodes, solvedEdges);
    }

    // JavaScript Math.round semantics (half rounds towards +infinity) so results match the frontend exactly.
    private static double RoundJs(double value) => Math.Floor(value + 0.5);

    private static double Snap(double value) => RoundJs(value / NodeSizing.GridStep) * NodeSizing.GridStep;
}
