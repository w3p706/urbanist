using System.ComponentModel;
using EaTool.Api.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Ai;

/// <summary>One entity the assistant wants to present as a card.</summary>
public sealed record EntityCardInput(
    [property: Description("UUID des Elements bzw. der View.")] string EntityId,
    [property: Description("'Element' (Standard) oder 'View'.")] string? EntityKind = null,
    [property: Description("Kurze Begründung (ein Satz), warum diese Entität relevant ist.")] string? Reason = null);

public sealed partial class AiModelChatTools
{
    public const int MaxEntityCards = 12;

    internal const string ShowEntityCardsDescription =
        "Zeigt konkrete Elemente oder Views als Karten mit Live-Daten (Qualität, Owner, Review) und Aktionen unter der Antwort an (höchstens 12). " +
        "Nutze es, sobald du konkrete Entitäten empfiehlst. Die Karte zeigt Zahlen selbst, wiederhole sie nicht im Text. Reine Darstellung, ändert nichts.";

    private readonly List<AiChatCardRefDto> _presentedCards = new();

    public IReadOnlyList<AiChatCardRefDto> PresentedCards => _presentedCards;

    public async Task<object> ShowEntityCardsAsync(
        [Description("Die darzustellenden Entitäten (höchstens 12).")] IReadOnlyList<EntityCardInput>? items,
        CancellationToken ct = default)
    {
        if (items is null || items.Count == 0)
        {
            return ToolError("show_entity_cards", "read", "items darf nicht leer sein.");
        }

        var accepted = new List<object>();
        var rejected = new List<string>();
        foreach (var item in items)
        {
            if (_presentedCards.Count >= MaxEntityCards)
            {
                rejected.Add($"{item.EntityId}: Maximal {MaxEntityCards} Karten pro Antwort.");
                continue;
            }

            if (!Guid.TryParse(item.EntityId?.Trim(), out var entityId))
            {
                rejected.Add($"{item.EntityId}: Ungültige UUID.");
                continue;
            }

            var kind = string.Equals(item.EntityKind?.Trim(), "View", StringComparison.OrdinalIgnoreCase)
                ? "View"
                : "Element";

            string? label;
            if (kind == "View")
            {
                label = await _db.DiagramViews.AsNoTracking()
                    .Where(v => v.Id == entityId && v.ProjectId == _projectId)
                    .Select(v => v.Name)
                    .SingleOrDefaultAsync(ct);
            }
            else
            {
                label = await _db.ModelElements.AsNoTracking()
                    .Where(e => e.Id == entityId && e.ProjectId == _projectId)
                    .Select(e => e.Title)
                    .SingleOrDefaultAsync(ct);
            }

            if (label is null)
            {
                rejected.Add($"{entityId:D}: {kind} nicht im Workspace gefunden.");
                continue;
            }

            if (_presentedCards.Any(c => c.EntityId == entityId && c.EntityKind == kind))
            {
                continue;
            }

            var reason = string.IsNullOrWhiteSpace(item.Reason)
                ? null
                : (item.Reason.Trim().Length <= 300 ? item.Reason.Trim() : item.Reason.Trim()[..300]);
            var card = new AiChatCardRefDto(_projectId, kind, entityId, reason);
            _presentedCards.Add(card);
            _onCardPresented?.Invoke(card);
            accepted.Add(new { entityId, entityKind = kind, label });
        }

        RecordCall(
            "show_entity_cards",
            "read",
            $"Karten angezeigt: {accepted.Count}" + (rejected.Count > 0 ? $" ({rejected.Count} abgelehnt)" : string.Empty),
            success: accepted.Count > 0 || rejected.Count == 0,
            error: rejected.Count > 0 && accepted.Count == 0 ? string.Join("; ", rejected) : null);

        return new { shown = accepted, rejected };
    }
}
