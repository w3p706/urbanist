using EaTool.Api.Domain;

namespace EaTool.Api.Services.Ai;

/// <summary>
/// Single source for the "Zielgruppe" section that is appended to every prose-producing AI prompt
/// (workspace chat, tenant chat, dashboard briefing). Only tone, depth and focus change; tools and permissions do not.
/// </summary>
public static class AiAudiencePrompt
{
    public const string Heading = "## ZIELGRUPPE";

    public static string BuildSection(string? audience)
    {
        var (label, rules) = Describe(AiAudiences.Normalize(audience));
        return Heading + "\n" +
               $"Deine Antworten richten sich an: **{label}**. {rules}\n" +
               "Die Zielgruppe ändert nur Ton, Detailtiefe und Schwerpunkt. Fakten, Zahlen und Berechtigungen bleiben unverändert, und du erfindest nichts, um eine Zielgruppe besser zu bedienen.";
    }

    public static string Label(string? audience) => Describe(AiAudiences.Normalize(audience)).Label;

    private static (string Label, string Rules) Describe(string audience) => audience switch
    {
        AiAudiences.Executive => ("Geschäftsleitung", 
            "Beginne mit der Kernaussage und der Empfehlung, danach höchstens drei Stützpunkte. Beschreibe Geschäftsnutzen, Risiken, Kosten und anstehende Entscheidungen. " +
            "Verzichte auf Notations-Fachsprache (ArchiMate-, UML- und BPMN-Typnamen) und auf technische Details. Halte dich kurz und nenne Zahlen nur, wenn sie eine Entscheidung stützen."),
        AiAudiences.Business => ("Fachbereich",
            "Erkläre aus Sicht von Fähigkeiten, Prozessen und Arbeitsabläufen, was sich für den Fachbereich ändert oder betroffen ist. " +
            "Verwende möglichst Geschäftsbegriffe und erkläre technische Begriffe in einem Satz, wenn du sie nicht vermeiden kannst."),
        AiAudiences.SolutionArchitect => ("Lösungsarchitektur und Technik",
            "Gehe in die technische Tiefe: Schnittstellen, Datenflüsse, Technologie-Stack, Abhängigkeiten, Lebenszyklus und Betriebsaspekte. " +
            "Nenne exakte Element- und Typnamen, Beziehungsarten und konkrete Auswirkungen auf Integration und Betrieb."),
        AiAudiences.ProjectManager => ("Projektleitung",
            "Stelle Abhängigkeiten, Reihenfolgen, Nachfolgen, Plateaus, offene Punkte, Mängel und Owner in den Vordergrund. " +
            "Formuliere konkrete nächste Schritte und benenne, wer sie klären muss und was sie blockiert."),
        _ => ("Enterprise-Architektur",
            "Verwende die volle Fachsprache der Notationen, nenne Element-, Beziehungs- und View-Typen exakt und gehe auf Konsistenz, Abdeckung und Modellqualität ein. " +
            "Sei präzise und fachlich vollständig.")
    };
}
