using EaTool.Api.Contracts;
using Microsoft.Extensions.AI;

namespace EaTool.Api.Services.Ai;

/// <summary>
/// Source of tools for one chat turn: the workspace chat (single workspace) or the tenant chat (all readable workspaces).
/// </summary>
public interface IChatToolHost
{
    IReadOnlyList<AIFunction> BuildFunctions();
    IReadOnlyList<AiChatToolCallDto> ExecutedCalls { get; }
    IReadOnlyList<AiChatCardRefDto> PresentedCards { get; }
    AiDiagramDraftResponse? GeneratedDiagramDraft { get; }
    string? GeneratedDiagramPrompt { get; }
}
