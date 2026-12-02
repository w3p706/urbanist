using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace EaTool.Api.Services.Ai;

/// <summary>
/// Step-2 AI Layout Optimizer: asks the LLM for a semantic row/column grid plan and orthogonal edge handles
/// (never raw fragile pixel coordinates), which the frontend deterministic geometry solver projects onto
/// collision-free pixel positions using real rendered card dimensions.
/// </summary>
public sealed class AiLayoutService
{
    private static readonly JsonSerializerOptions LlmJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly IAiChatClientProvider _chatClientProvider;
    private readonly AiOptions _options;
    private readonly ILogger<AiLayoutService> _logger;

    public AiLayoutService(
        IAiChatClientProvider chatClientProvider,
        IOptions<AiOptions> options,
        ILogger<AiLayoutService> logger)
    {
        _chatClientProvider = chatClientProvider;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<AiLayoutPlanResponse> OptimizeLayoutAsync(
        OptimizeAiLayoutRequest request,
        CancellationToken ct,
        Action<AiJobProgressUpdate>? onProgress = null)
    {
        if (request.Nodes is null || request.Nodes.Count == 0)
        {
            throw new ArgumentException("Die View enthält keine Darstellungen zum Anordnen.");
        }

        // Only lay out top-level nodes for grid planning (nested BPMN children stay inside their containers)
        var nodeIds = request.Nodes.Select(n => n.NodeId).ToHashSet(StringComparer.Ordinal);
        var layoutNodes = request.Nodes
            .Where(n => string.IsNullOrWhiteSpace(n.ParentNodeId) || !nodeIds.Contains(n.ParentNodeId))
            .ToList();

        if (layoutNodes.Count <= 1)
        {
            return new AiLayoutPlanResponse(
                Strategy: "layered-grid",
                Rationale: "Einzelner Knoten zentriert platziert.",
                Placements: layoutNodes.Select((n, i) => new AiGridPlacementDto(n.NodeId, 0, i)).ToList(),
                EdgeHandles: Array.Empty<AiEdgeHandlePlanDto>());
        }

        var systemPrompt = BuildLayoutSystemPrompt(request.ViewType);
        var userPrompt = BuildLayoutUserPrompt(request, layoutNodes);

        var resolvedClient = await _chatClientProvider.ResolveClientAsync(request.Provider, request.ModelId, ct);
        var chatClient = resolvedClient.Client;
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, systemPrompt),
            new(ChatRole.User, userPrompt)
        };

        var reasoningOptions = BuildLayoutReasoningOptions(request.ReasoningEffort, resolvedClient.Provider);
        var omitTemperature = resolvedClient.SupportsThinking ||
                              reasoningOptions is not null ||
                              resolvedClient.Provider.Equals(AiProviders.Gemini, StringComparison.OrdinalIgnoreCase) ||
                              resolvedClient.Provider.Equals(AiProviders.Anthropic, StringComparison.OrdinalIgnoreCase);

        var chatOptions = new ChatOptions
        {
            Temperature = omitTemperature ? null : 0.1f,
            MaxOutputTokens = _options.MaxOutputTokens,
            Reasoning = reasoningOptions,
            ResponseFormat = ChatResponseFormat.Json
        };

        onProgress?.Invoke(new AiJobProgressUpdate(
            Stage: "thinking",
            StatusMessage: $"KI-Layout-Planer ({resolvedClient.ModelId}) analysiert {layoutNodes.Count} Darstellungen & {request.Edges.Count} Beziehungen …",
            AppendStep: true));

        var rawReply = await InvokeStreamingAsync(chatClient, messages, chatOptions, onProgress, ct);
        var parsed = ParsePlan(rawReply);

        onProgress?.Invoke(new AiJobProgressUpdate(
            Stage: "validating",
            StatusMessage: "Bereinige Raster-Zellen, Kollisionen & Anschlussseiten …",
            AppendStep: true));

        return NormalizeAndCompletePlan(parsed, layoutNodes, request.Edges);
    }

    private static string BuildLayoutSystemPrompt(string viewType)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Du bist ein Experte für visuelles Enterprise-Architecture- und Software-Diagramm-Layout (wie TOGAF/ArchiSurance, OMG UML & BPMN).");
        sb.AppendLine("Deine Aufgabe ist AUSSCHLIESSLICH die räumliche Anordnung bestehender Knoten in einem sauberen, kreuzungsarmen **Zeilen-/Spalten-Raster (Grid)** plus optimale Anschlussseiten (`top`, `right`, `bottom`, `left`).");
        sb.AppendLine("Gib KEINE Pixel-Koordinaten (x, y) aus – der deterministische Geometrie-Solver im Frontend rechnet dein (row, col, colSpan)-Raster exakt auf 280px-Karten mit grosszügigen Abständen um.");
        sb.AppendLine();
        sb.AppendLine("## GOLDENE LAYOUT-REGELN FÜR SAUBERE, LESBARE DIAGRAMME");
        sb.AppendLine("1. **Jeder Knoten aus `NODES` MUSS exakt einmal in `placements` vorkommen** (exakte `nodeId`).");
        sb.AppendLine("2. **Keine zwei Knoten dürfen dieselbe `(row, col)`-Zelle belegen!** Wähle `row >= 0` und `col >= 0` ganzzahlig.");
        sb.AppendLine("3. **Horizontale Ketten gehören in EINE Zeile (`row`) von links nach rechts (`col: 0, 1, 2, 3, ...`)!**");
        sb.AppendLine("   - Beispiel Value Stream / Geschäftsprozess: Aufeinanderfolgende Phasen (`Triggering` / `Flow` / `ControlFlow`) liegen NEBENEINANDER in derselben Zeile (nicht vertikal gestapelt!).");
        sb.AppendLine("   - Ein übergeordneter Master-Knoten (z. B. Haupt-`ValueStream`, übergeordneter `BusinessProcess` wie `Handle claim` oder `Grouping`) steht eine Zeile DARÜBER mit passendem `col` (oder `colSpan` über die Kinder-Spalten).");
        sb.AppendLine("4. **Vertikales Spalten-Alignment (minimale Kantenkreuzungen!):**");
        sb.AppendLine("   - Wenn Applikation A Phase 1 realisiert und Applikation B Phase 3 realisiert, platziere Applikation A in derselben Spalte (`col`) wie Phase 1 und Applikation B in derselben Spalte (`col`) wie Phase 3!");
        sb.AppendLine("   - Ziele, Anforderungen & Stakeholder (Motivation) stehen oben in Zeile 0, möglichst über den Spalten der beeinflussten Elemente.");
        sb.AppendLine("5. **Kompakte, ausgewogene Proportionen:**");
        sb.AppendLine("   - Vermeide extreme schmale Türme (1 Spalte × 10 Zeilen) oder extrem breite Bänder (12 Spalten × 1 Zeile). Ideal sind 3–5 Spalten pro Schicht-Zeile; hat eine Schicht > 5 Knoten, teile sie logisch auf 2 Zeilen auf.");
        sb.AppendLine("6. **Saubere Kanten-Anschlüsse (`edgeHandles`):**");
        sb.AppendLine("   - Gleiche Zeile links → rechts: `sourceHandle: \"right\", targetHandle: \"left\"` (bzw. umgekehrt `\"left\"` → `\"right\"`).");
        sb.AppendLine("   - Obere Zeile → untere Zeile: `sourceHandle: \"bottom\", targetHandle: \"top\"`.");
        sb.AppendLine("   - Untere Zeile → obere Zeile (z. B. ArchiMate `Serving` / `Realization` / `Influence` von unten nach oben): `sourceHandle: \"top\", targetHandle: \"bottom\"`.");
        sb.AppendLine();

        if (viewType.StartsWith("ArchiMate", StringComparison.Ordinal))
        {
            sb.AppendLine("## ARCHIMATE-3.2-SCHICHTEN-REIHENFOLGE (VON OBEN NACH UNTEN)");
            sb.AppendLine("- Obere Zeilen: Motivation (`Stakeholder`, `Driver`, `Assessment`, `Goal`, `Outcome`, `Principle`, `Requirement`, `Constraint`, `Value`)");
            sb.AppendLine("- Darunter: Strategy (`ValueStream` Master oben, `ValueStream`-Phasen horizontal links→rechts in einer Zeile, `Capability` / `Resource` / `CourseOfAction` direkt darunter in passenden Spalten)");
            sb.AppendLine("- Darunter: Business (`BusinessActor` / `BusinessRole` → `BusinessService` → `BusinessProcess`-Kette horizontal → `BusinessObject`)");
            sb.AppendLine("- Darunter: Application (`ApplicationService` / `ApplicationInterface` → `ApplicationComponent` → `DataObject`)");
            sb.AppendLine("- Unten: Technology / Physical (`Node`, `SystemSoftware`, `Device`, `CommunicationNetwork`, `Artifact`) & Implementation (`WorkPackage`, `Deliverable`, `Plateau`)");
        }
        else if (viewType.StartsWith("Uml", StringComparison.Ordinal))
        {
            sb.AppendLine($"## OMG UML 2.5.1 LAYOUT-REGELN ({viewType})");
            sb.AppendLine("- Bei Strukturdiagrammen (`UmlClass`, `UmlComponent`, `UmlDeployment`): Basisklassen / Interfaces / abstrahierte Verträge oben (`row: 0`), Kern-Entitäten / Hauptkomponenten mittig (`row: 1`), abhängige Klassen / Enums / Hilfsservices flankierend links/rechts oder darunter (`row: 2`).");
            sb.AppendLine("- Bei `UmlUseCase`: `UML_Actor` links (`col: 0`) bzw. rechts aussen, `UML_UseCase` mittig gestapelt.");
            sb.AppendLine("- Bei `UmlActivity` / `UmlStateMachine`: Fluss streng von links nach rechts (`col: 0, 1, 2, ...`), Alternativpfade in parallelen Zeilen (`row: 0`, `row: 1`).");
            sb.AppendLine("- Bei `UmlSequence`: Alle `UML_Lifeline` / `UML_Actor` in `row: 0` von links nach rechts in der Reihenfolge der Interaktion.");
        }
        else
        {
            sb.AppendLine("## BPMN 2.0.2 LAYOUT-REGELN");
            sb.AppendLine("- Externe Black-Box-Pools in `row: 0`, Haupt-Prozess-Pool in `row: 1`, unterstützende IT-Systeme (ArchiMate/UML) in `row: 2` direkt unter den zugehörigen Service-Tasks.");
        }

        sb.AppendLine();
        sb.AppendLine("## AUSGABEFORMAT (STRIKTES JSON)");
        sb.AppendLine("""
        {
          "strategy": "layered-grid",
          "rationale": "Kurze 1-Satz-Begründung der Anordnung",
          "placements": [
            { "nodeId": "<exakte nodeId>", "row": 0, "col": 0, "colSpan": 1, "bandLabel": "Motivation" }
          ],
          "edgeHandles": [
            { "edgeId": "<exakte edgeId>", "sourceHandle": "top", "targetHandle": "bottom" }
          ]
        }
        """);
        return sb.ToString();
    }

    private static string BuildLayoutUserPrompt(
        OptimizeAiLayoutRequest request,
        IReadOnlyList<AiLayoutNodeInput> layoutNodes)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"ViewType: {request.ViewType}");
        if (!string.IsNullOrWhiteSpace(request.ViewName))
        {
            sb.AppendLine($"ViewName: {request.ViewName}");
        }

        sb.AppendLine();
        sb.AppendLine($"### NODES ({layoutNodes.Count}):");
        foreach (var n in layoutNodes)
        {
            var aliasPart = string.IsNullOrWhiteSpace(n.Alias) ? "" : $" [{n.Alias}]";
            sb.AppendLine($"- {n.NodeId} | {n.ElementType} | {n.Title}{aliasPart}");
        }

        var topIds = layoutNodes.Select(n => n.NodeId).ToHashSet(StringComparer.Ordinal);
        var relevantEdges = request.Edges
            .Where(e => topIds.Contains(e.SourceNodeId) && topIds.Contains(e.TargetNodeId))
            .ToList();

        sb.AppendLine();
        sb.AppendLine($"### EDGES ({relevantEdges.Count}):");
        foreach (var e in relevantEdges)
        {
            var label = string.IsNullOrWhiteSpace(e.Name) ? "" : $" \"{e.Name}\"";
            sb.AppendLine($"- {e.EdgeId} | {e.SourceNodeId} --[{e.RelationshipType}{label}]--> {e.TargetNodeId}");
        }

        sb.AppendLine();
        sb.AppendLine("Antworte AUSSCHLIESSLICH mit dem validen JSON-Objekt.");
        return sb.ToString();
    }

    private static ReasoningOptions? BuildLayoutReasoningOptions(string? requestOverride, string providerName)
    {
        var raw = !string.IsNullOrWhiteSpace(requestOverride)
            ? requestOverride.Trim().ToLowerInvariant()
            : null;

        // Default layout pass to "low" for Gemini so step 2 completes rapidly (~5-12s) while still planning crisp grids
        if (string.IsNullOrWhiteSpace(raw) &&
            providerName.Equals(AiProviders.Gemini, StringComparison.OrdinalIgnoreCase))
        {
            raw = "low";
        }

        ReasoningEffort? effort = raw switch
        {
            "none" => ReasoningEffort.None,
            "minimal" or "low" => ReasoningEffort.Low,
            "medium" => ReasoningEffort.Medium,
            "high" => ReasoningEffort.High,
            "xhigh" or "extrahigh" => ReasoningEffort.ExtraHigh,
            _ => null
        };

        return effort.HasValue ? new ReasoningOptions { Effort = effort.Value } : null;
    }

    private async Task<string> InvokeStreamingAsync(
        IChatClient chatClient,
        IList<ChatMessage> messages,
        ChatOptions options,
        Action<AiJobProgressUpdate>? onProgress,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_options.TimeoutSeconds, 30, 300)));

        var textBuffer = new StringBuilder();
        var thinkingBuffer = new StringBuilder();
        string? finishReason = null;
        var lastEmit = DateTime.MinValue;
        var enteredOutput = false;

        await foreach (var update in chatClient.GetStreamingResponseAsync(messages, options, timeoutCts.Token))
        {
            if (update.FinishReason.HasValue)
            {
                finishReason = update.FinishReason.Value.Value;
            }

            var hasItems = false;
            foreach (var c in update.Contents)
            {
                if (c is TextReasoningContent rc && !string.IsNullOrEmpty(rc.Text))
                {
                    hasItems = true;
                    thinkingBuffer.Append(rc.Text);
                }
                else if (c is TextContent tc && !string.IsNullOrEmpty(tc.Text))
                {
                    hasItems = true;
                    textBuffer.Append(tc.Text);
                }
            }

            if (!hasItems && !string.IsNullOrEmpty(update.Text))
            {
                textBuffer.Append(update.Text);
            }

            if (onProgress is not null)
            {
                var now = DateTime.UtcNow;
                var firstOutput = !enteredOutput && textBuffer.Length > 0;
                if (firstOutput || (now - lastEmit).TotalMilliseconds >= 350)
                {
                    lastEmit = now;
                    var preview = thinkingBuffer.Length > 0 ? Tail(thinkingBuffer.ToString(), 500) : null;
                    if (textBuffer.Length > 0)
                    {
                        enteredOutput = true;
                        onProgress(new AiJobProgressUpdate(
                            Stage: "generating",
                            StatusMessage: $"KI erstellt Raster-Layout ({textBuffer.Length} Zeichen) …",
                            ThinkingPreview: preview,
                            ReceivedChars: textBuffer.Length,
                            AppendStep: firstOutput));
                    }
                    else if (preview is not null)
                    {
                        onProgress(new AiJobProgressUpdate(
                            Stage: "thinking",
                            StatusMessage: "KI optimiert Schichten & Spaltenausrichtung …",
                            ThinkingPreview: preview));
                    }
                }
            }
        }

        var text = textBuffer.ToString();
        if (string.IsNullOrWhiteSpace(text))
        {
            _logger.LogWarning("AI Layout optimizer returned empty content. FinishReason={FinishReason}", finishReason);
            throw new InvalidOperationException(
                $"KI-Layout-Planer hat eine leere Antwort zurückgeliefert (FinishReason={finishReason ?? "unknown"}).");
        }

        return text;
    }

    private static LlmLayoutPlan ParsePlan(string rawText)
    {
        var json = ExtractJsonObject(rawText);
        try
        {
            return JsonSerializer.Deserialize<LlmLayoutPlan>(json, LlmJsonOptions)
                ?? throw new InvalidOperationException("KI-Layout-Antwort konnte nicht geparst werden.");
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"KI-Layout-Antwort enthält kein gültiges JSON: {ex.Message}");
        }
    }

    private static AiLayoutPlanResponse NormalizeAndCompletePlan(
        LlmLayoutPlan raw,
        IReadOnlyList<AiLayoutNodeInput> layoutNodes,
        IReadOnlyList<AiLayoutEdgeInput> edges)
    {
        var validNodeIds = layoutNodes.Select(n => n.NodeId).ToHashSet(StringComparer.Ordinal);
        var validEdgeIds = edges.Select(e => e.EdgeId).ToHashSet(StringComparer.Ordinal);

        var placementsByNode = new Dictionary<string, AiGridPlacementDto>(StringComparer.Ordinal);
        foreach (var p in raw.Placements ?? [])
        {
            if (string.IsNullOrWhiteSpace(p.NodeId)) continue;
            var id = p.NodeId.Trim();
            if (!validNodeIds.Contains(id) || placementsByNode.ContainsKey(id)) continue;

            placementsByNode[id] = new AiGridPlacementDto(
                NodeId: id,
                Row: Math.Clamp(p.Row, 0, 50),
                Col: Math.Clamp(p.Col, 0, 50),
                ColSpan: Math.Clamp(p.ColSpan <= 0 ? 1 : p.ColSpan, 1, 8),
                BandLabel: string.IsNullOrWhiteSpace(p.BandLabel) ? null : p.BandLabel.Trim());
        }

        // Guarantee every single node is placed (append any omitted nodes cleanly onto a fallback row)
        var maxRow = placementsByNode.Count > 0 ? placementsByNode.Values.Max(p => p.Row) : -1;
        var fallbackCol = 0;
        foreach (var n in layoutNodes)
        {
            if (!placementsByNode.ContainsKey(n.NodeId))
            {
                placementsByNode[n.NodeId] = new AiGridPlacementDto(
                    NodeId: n.NodeId,
                    Row: maxRow + 1,
                    Col: fallbackCol++,
                    ColSpan: 1,
                    BandLabel: null);
            }
        }

        // Normalize row indices to compact 0..R while preserving relative vertical order
        var distinctRows = placementsByNode.Values.Select(p => p.Row).Distinct().OrderBy(r => r).ToList();
        var rowMap = distinctRows.Select((r, idx) => (r, idx)).ToDictionary(x => x.r, x => x.idx);

        // Resolve any duplicate (row, col) cell collisions deterministically
        var occupied = new HashSet<(int Row, int Col)>();
        var finalPlacements = new List<AiGridPlacementDto>(placementsByNode.Count);

        foreach (var p in placementsByNode.Values.OrderBy(x => x.Row).ThenBy(x => x.Col).ThenBy(x => x.NodeId, StringComparer.Ordinal))
        {
            var r = rowMap[p.Row];
            var c = p.Col;
            while (occupied.Contains((r, c)))
            {
                c++;
            }
            occupied.Add((r, c));
            finalPlacements.Add(p with { Row = r, Col = c });
        }

        var edgePlans = new List<AiEdgeHandlePlanDto>();
        var seenEdges = new HashSet<string>(StringComparer.Ordinal);
        foreach (var eh in raw.EdgeHandles ?? [])
        {
            if (string.IsNullOrWhiteSpace(eh.EdgeId)) continue;
            var eid = eh.EdgeId.Trim();
            if (!validEdgeIds.Contains(eid) || !seenEdges.Add(eid)) continue;

            var src = NormalizeHandle(eh.SourceHandle);
            var tgt = NormalizeHandle(eh.TargetHandle);
            if (src is not null || tgt is not null)
            {
                edgePlans.Add(new AiEdgeHandlePlanDto(eid, src, tgt));
            }
        }

        return new AiLayoutPlanResponse(
            Strategy: string.IsNullOrWhiteSpace(raw.Strategy) ? "layered-grid" : raw.Strategy.Trim(),
            Rationale: raw.Rationale?.Trim() ?? string.Empty,
            Placements: finalPlacements,
            EdgeHandles: edgePlans);
    }

    private static string? NormalizeHandle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var lower = raw.Trim().ToLowerInvariant();
        return EdgeHandles.Allowed.Contains(lower) ? lower : null;
    }

    private static string ExtractJsonObject(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = trimmed.IndexOf('\n');
            if (firstNewline >= 0) trimmed = trimmed[(firstNewline + 1)..];
            var lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0) trimmed = trimmed[..lastFence];
            trimmed = trimmed.Trim();
        }
        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        return start >= 0 && end > start ? trimmed[start..(end + 1)] : trimmed;
    }

    private static string Tail(string text, int maxChars)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= maxChars ? trimmed : "…" + trimmed[^maxChars..];
    }

    private sealed class LlmLayoutPlan
    {
        [JsonPropertyName("strategy")]
        public string? Strategy { get; set; }

        [JsonPropertyName("rationale")]
        public string? Rationale { get; set; }

        [JsonPropertyName("placements")]
        public List<LlmPlacement>? Placements { get; set; }

        [JsonPropertyName("edgeHandles")]
        public List<LlmEdgeHandle>? EdgeHandles { get; set; }
    }

    private sealed class LlmPlacement
    {
        [JsonPropertyName("nodeId")]
        public string? NodeId { get; set; }

        [JsonPropertyName("row")]
        public int Row { get; set; }

        [JsonPropertyName("col")]
        public int Col { get; set; }

        [JsonPropertyName("colSpan")]
        public int ColSpan { get; set; } = 1;

        [JsonPropertyName("bandLabel")]
        public string? BandLabel { get; set; }
    }

    private sealed class LlmEdgeHandle
    {
        [JsonPropertyName("edgeId")]
        public string? EdgeId { get; set; }

        [JsonPropertyName("sourceHandle")]
        public string? SourceHandle { get; set; }

        [JsonPropertyName("targetHandle")]
        public string? TargetHandle { get; set; }
    }
}
