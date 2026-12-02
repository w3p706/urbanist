using System.Text.RegularExpressions;

namespace EaTool.Api.Services.Inbox;

/// <summary>Turns a Markdown comment body into a short plain-text excerpt (never rendered as HTML).</summary>
public static partial class MarkdownExcerpt
{
    public const int DefaultMaxLength = 120;

    public static string ToPlainText(string? markdown, int maxLength = DefaultMaxLength)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return string.Empty;
        }

        var text = markdown;
        text = FencedCodeFence().Replace(text, " ");
        text = Image().Replace(text, "$1");
        text = Link().Replace(text, "$1");
        text = HtmlTag().Replace(text, string.Empty);
        text = MentionBracket().Replace(text, "@$1");
        text = LinePrefix().Replace(text, string.Empty);
        text = Emphasis().Replace(text, string.Empty);
        text = Whitespace().Replace(text, " ").Trim();

        if (text.Length <= maxLength)
        {
            return text;
        }

        // Cut on a text-element boundary so surrogate pairs are never split.
        var cut = maxLength;
        if (char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return text[..cut].TrimEnd() + "…";
    }

    [GeneratedRegex(@"```[a-zA-Z0-9_-]*")]
    private static partial Regex FencedCodeFence();

    [GeneratedRegex(@"!\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Image();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]*\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTag();

    [GeneratedRegex(@"@\[([^\]]+)\]")]
    private static partial Regex MentionBracket();

    [GeneratedRegex(@"(?m)^\s{0,3}(?:#{1,6}\s+|>\s?|[-*+]\s+|\d+\.\s+)")]
    private static partial Regex LinePrefix();

    [GeneratedRegex(@"[*~`]+|(?<![\p{L}\p{N}])_+|_+(?![\p{L}\p{N}])")]
    private static partial Regex Emphasis();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
