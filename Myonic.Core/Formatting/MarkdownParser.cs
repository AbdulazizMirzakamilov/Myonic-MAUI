using System.Text;
using System.Text.RegularExpressions;

namespace Myonic.Core.Formatting;

public enum MarkdownBlockKind
{
    Heading1,
    Heading2,
    Heading3,
    Paragraph,
    BulletItem,
    NumberedItem,
    Quote,
    CodeBlock,
    Divider
}

public sealed record MarkdownSpan(
    string Text,
    bool IsBold = false,
    bool IsItalic = false,
    bool IsCode = false);

public sealed record MarkdownBlock(
    MarkdownBlockKind Kind,
    IReadOnlyList<MarkdownSpan> Spans,
    int IndentLevel = 0,
    string? Prefix = null);

/// <summary>
/// Лёгкий парсер Markdown (заголовки, списки с вложенностью, жирный/курсив/код, цитаты, разделители)
/// для нативного отображения ответов ИИ без WebView и внешних зависимостей.
/// </summary>
public static partial class MarkdownParser
{
    [GeneratedRegex(@"^(#{1,6})\s+(.+?)\s*#*$")]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"^(\s*)([-*+•])\s+(.+)$")]
    private static partial Regex BulletRegex();

    [GeneratedRegex(@"^(\s*)(\d+[.)])\s+(.+)$")]
    private static partial Regex NumberedRegex();

    [GeneratedRegex(@"^(\s*)([-*_]){3,}\s*$")]
    private static partial Regex DividerRegex();

    public static IReadOnlyList<MarkdownBlock> Parse(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
            return [];

        var blocks = new List<MarkdownBlock>();
        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var paragraphLines = new List<string>();
        bool inCodeBlock = false;
        var codeBuilder = new StringBuilder();

        void FlushParagraph()
        {
            if (paragraphLines.Count == 0) return;
            var text = string.Join(" ", paragraphLines).Trim();
            paragraphLines.Clear();
            if (!string.IsNullOrEmpty(text))
            {
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Paragraph, ParseInline(text)));
            }
        }

        foreach (var rawLine in lines)
        {
            var trimmed = rawLine.Trim();

            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                FlushParagraph();
                if (inCodeBlock)
                {
                    var code = codeBuilder.ToString().TrimEnd('\r', '\n');
                    codeBuilder.Clear();
                    inCodeBlock = false;
                    if (!string.IsNullOrEmpty(code))
                    {
                        blocks.Add(new MarkdownBlock(
                            MarkdownBlockKind.CodeBlock,
                            [new MarkdownSpan(code, IsCode: true)]));
                    }
                }
                else
                {
                    inCodeBlock = true;
                }
                continue;
            }

            if (inCodeBlock)
            {
                codeBuilder.AppendLine(rawLine);
                continue;
            }

            if (string.IsNullOrWhiteSpace(trimmed))
            {
                FlushParagraph();
                continue;
            }

            if (DividerRegex().IsMatch(trimmed))
            {
                FlushParagraph();
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Divider, []));
                continue;
            }

            var headingMatch = HeadingRegex().Match(trimmed);
            if (headingMatch.Success)
            {
                FlushParagraph();
                var level = headingMatch.Groups[1].Value.Length;
                var kind = level switch
                {
                    1 => MarkdownBlockKind.Heading1,
                    2 => MarkdownBlockKind.Heading2,
                    _ => MarkdownBlockKind.Heading3
                };
                blocks.Add(new MarkdownBlock(kind, ParseInline(headingMatch.Groups[2].Value.Trim())));
                continue;
            }

            var bulletMatch = BulletRegex().Match(rawLine);
            if (bulletMatch.Success)
            {
                FlushParagraph();
                var spaces = CountIndentSpaces(bulletMatch.Groups[1].Value);
                var indentLevel = Math.Clamp(spaces / 2, 0, 3);
                var content = bulletMatch.Groups[3].Value.Trim();
                blocks.Add(new MarkdownBlock(
                    MarkdownBlockKind.BulletItem,
                    ParseInline(content),
                    IndentLevel: indentLevel,
                    Prefix: indentLevel == 0 ? "•" : "◦"));
                continue;
            }

            var numberedMatch = NumberedRegex().Match(rawLine);
            if (numberedMatch.Success)
            {
                FlushParagraph();
                var spaces = CountIndentSpaces(numberedMatch.Groups[1].Value);
                var indentLevel = Math.Clamp(spaces / 2, 0, 3);
                blocks.Add(new MarkdownBlock(
                    MarkdownBlockKind.NumberedItem,
                    ParseInline(numberedMatch.Groups[3].Value.Trim()),
                    IndentLevel: indentLevel,
                    Prefix: numberedMatch.Groups[2].Value));
                continue;
            }

            if (trimmed.StartsWith('>'))
            {
                FlushParagraph();
                var quoteText = trimmed.TrimStart('>').Trim();
                if (!string.IsNullOrEmpty(quoteText))
                {
                    blocks.Add(new MarkdownBlock(MarkdownBlockKind.Quote, ParseInline(quoteText)));
                }
                continue;
            }

            paragraphLines.Add(trimmed);
        }

        FlushParagraph();

        if (inCodeBlock && codeBuilder.Length > 0)
        {
            blocks.Add(new MarkdownBlock(
                MarkdownBlockKind.CodeBlock,
                [new MarkdownSpan(codeBuilder.ToString().TrimEnd('\r', '\n'), IsCode: true)]));
        }

        return blocks;
    }

    public static IReadOnlyList<MarkdownSpan> ParseInline(string input)
    {
        if (string.IsNullOrEmpty(input))
            return [];

        var spans = new List<MarkdownSpan>();
        ParseInlineCore(input, isBold: false, isItalic: false, spans);
        return MergeAdjacentPlainSpans(spans);
    }

    private static void ParseInlineCore(string text, bool isBold, bool isItalic, List<MarkdownSpan> output)
    {
        var buffer = new StringBuilder();
        int i = 0;

        void FlushBuffer()
        {
            if (buffer.Length == 0) return;
            output.Add(new MarkdownSpan(buffer.ToString(), isBold, isItalic, IsCode: false));
            buffer.Clear();
        }

        while (i < text.Length)
        {
            char ch = text[i];

            // Inline code: `...`
            if (ch == '`')
            {
                int close = text.IndexOf('`', i + 1);
                if (close > i + 1)
                {
                    FlushBuffer();
                    output.Add(new MarkdownSpan(text[(i + 1)..close], isBold, isItalic, IsCode: true));
                    i = close + 1;
                    continue;
                }
            }

            // Bold + italic: ***...*** or ___...___
            if ((ch == '*' || ch == '_') &&
                i + 2 < text.Length && text[i + 1] == ch && text[i + 2] == ch)
            {
                var marker = new string(ch, 3);
                int close = text.IndexOf(marker, i + 3, StringComparison.Ordinal);
                if (close > i + 3)
                {
                    FlushBuffer();
                    ParseInlineCore(text[(i + 3)..close], isBold: true, isItalic: true, output);
                    i = close + 3;
                    continue;
                }
            }

            // Bold: **...** or __...__
            if ((ch == '*' || ch == '_') &&
                i + 1 < text.Length && text[i + 1] == ch)
            {
                var marker = new string(ch, 2);
                int close = text.IndexOf(marker, i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    FlushBuffer();
                    ParseInlineCore(text[(i + 2)..close], isBold: true, isItalic: isItalic, output);
                    i = close + 2;
                    continue;
                }
            }

            // Italic: *...* (avoid splitting bare multiplication like "5 * 3") or _..._ (avoid snake_case)
            if (ch == '*' || ch == '_')
            {
                bool prevIsWord = i > 0 && char.IsLetterOrDigit(text[i - 1]);
                bool nextIsSpace = i + 1 >= text.Length || char.IsWhiteSpace(text[i + 1]);
                bool allowOpen = !nextIsSpace && (ch == '*' || !prevIsWord);

                if (allowOpen)
                {
                    int close = FindSingleClosingMarker(text, i + 1, ch);
                    if (close > i + 1)
                    {
                        FlushBuffer();
                        ParseInlineCore(text[(i + 1)..close], isBold: isBold, isItalic: true, output);
                        i = close + 1;
                        continue;
                    }
                }
            }

            buffer.Append(ch);
            i++;
        }

        FlushBuffer();
    }

    private static int FindSingleClosingMarker(string text, int startIndex, char marker)
    {
        for (int j = startIndex; j < text.Length; j++)
        {
            if (text[j] != marker) continue;
            // Must not be preceded by whitespace
            if (char.IsWhiteSpace(text[j - 1])) continue;
            // Skip double marker (handled as bold)
            if (j + 1 < text.Length && text[j + 1] == marker) { j++; continue; }
            // Avoid closing underscore inside word_like_identifier
            if (marker == '_' && j + 1 < text.Length && char.IsLetterOrDigit(text[j + 1])) continue;
            return j;
        }
        return -1;
    }

    private static int CountIndentSpaces(string whitespace)
    {
        int total = 0;
        foreach (char c in whitespace)
        {
            total += c == '\t' ? 2 : 1;
        }
        return total;
    }

    private static List<MarkdownSpan> MergeAdjacentPlainSpans(List<MarkdownSpan> spans)
    {
        if (spans.Count <= 1) return spans;
        var merged = new List<MarkdownSpan>(spans.Count);
        foreach (var s in spans)
        {
            if (merged.Count > 0 &&
                merged[^1].IsBold == s.IsBold &&
                merged[^1].IsItalic == s.IsItalic &&
                merged[^1].IsCode == s.IsCode)
            {
                merged[^1] = merged[^1] with { Text = merged[^1].Text + s.Text };
            }
            else
            {
                merged.Add(s);
            }
        }
        return merged;
    }
}
