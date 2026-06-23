using System.Text.RegularExpressions;

namespace GustavosCompanion.App.Helpers;

/// A single visual segment inside an assistant message.
public record MessageSegment(
    string Text,
    bool IsCode,
    bool IsAction          = false,
    string Language        = "",
    bool IsHeader1         = false,
    bool IsHeader2         = false,
    bool IsListItem        = false,
    bool IsBold            = false,
    bool IsInlineCode      = false,
    bool IsNumberedItem    = false,
    int  ListNumber        = 0)
{
    public bool IsPlainText =>
        !IsCode && !IsAction && !IsHeader1 && !IsHeader2 &&
        !IsListItem && !IsBold && !IsInlineCode && !IsNumberedItem;
}

/// Parses markdown-style formatting into visual segments for WPF rendering.
public static class MessageFormatter
{
    // **bold** (double star, not single)
    private static readonly Regex BoldRx =
        new(@"\*\*([^*\n]{1,200})\*\*", RegexOptions.Compiled);

    // `inline code`
    private static readonly Regex InlineCodeRx =
        new(@"`([^`\n]{1,200})`", RegexOptions.Compiled);

    // *action* gestures (single star)
    private static readonly Regex ActionRx =
        new(@"\*([^*\n]{1,100})\*", RegexOptions.Compiled);

    // 1. numbered list items
    private static readonly Regex NumberedListRx =
        new(@"^(\d{1,3})\.\s+(.+)$", RegexOptions.Compiled);

    public static IReadOnlyList<MessageSegment> Parse(string text)
    {
        if (string.IsNullOrEmpty(text)) return [];

        // Phase 1: split into code blocks vs prose blocks
        var codeChunks = text.Split("```");
        var result     = new List<MessageSegment>(codeChunks.Length * 4);

        for (int i = 0; i < codeChunks.Length; i++)
        {
            var chunk = codeChunks[i];
            if (string.IsNullOrEmpty(chunk)) continue;

            if (i % 2 == 1)
            {
                // Code block
                string lang        = "";
                var firstNewline   = chunk.IndexOf('\n');
                if (firstNewline >= 0 && firstNewline <= 20)
                {
                    lang  = chunk[..firstNewline].Trim();
                    chunk = chunk[(firstNewline + 1)..];
                }
                result.Add(new MessageSegment(chunk.TrimEnd(), IsCode: true, Language: lang));
            }
            else
            {
                // Prose — parse line by line for block-level elements
                ParseProse(chunk, result);
            }
        }

        return result;
    }

    private static void ParseProse(string prose, List<MessageSegment> result)
    {
        var lines = prose.Split('\n');

        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd();

            // ── Block-level: headers ──────────────────────────────────────
            if (line.StartsWith("### "))
            {
                result.Add(new MessageSegment(line[4..].Trim(), false, IsHeader2: true));
                continue;
            }
            if (line.StartsWith("## "))
            {
                result.Add(new MessageSegment(line[3..].Trim(), false, IsHeader2: true));
                continue;
            }
            if (line.StartsWith("# "))
            {
                result.Add(new MessageSegment(line[2..].Trim(), false, IsHeader1: true));
                continue;
            }

            // ── Block-level: unordered list items ─────────────────────────
            if (line.StartsWith("- ") || line.StartsWith("• "))
            {
                ParseInline(line[2..], result, listItem: true);
                continue;
            }
            if (line.StartsWith("* ") && !line.StartsWith("**"))
            {
                ParseInline(line[2..], result, listItem: true);
                continue;
            }

            // ── Block-level: numbered list items ──────────────────────────
            {
                var nm = NumberedListRx.Match(line);
                if (nm.Success && int.TryParse(nm.Groups[1].Value, out int num))
                {
                    ParseInline(nm.Groups[2].Value, result, listItem: false, listNumber: num);
                    continue;
                }
            }

            // ── Inline-parsed text line ────────────────────────────────────
            if (string.IsNullOrWhiteSpace(line))
            {
                // Empty line = visual spacer (small margin via empty plain text)
                result.Add(new MessageSegment("", false));
                continue;
            }

            ParseInline(line, result, listItem: false);
        }
    }

    private static void ParseInline(string text, List<MessageSegment> result, bool listItem, int listNumber = 0)
    {
        int pos       = 0;
        bool isFirst  = true;

        while (pos < text.Length)
        {
            int boldIdx       = FindPattern(text, "**", pos);
            int inlineCodeIdx = FindChar(text, '`', pos);
            int actionIdx     = FindPattern(text, "*", pos, skipDouble: true);

            int minIdx = int.MaxValue;
            char kind  = ' ';

            if (boldIdx       >= 0 && boldIdx       < minIdx) { minIdx = boldIdx;       kind = 'B'; }
            if (inlineCodeIdx >= 0 && inlineCodeIdx < minIdx) { minIdx = inlineCodeIdx; kind = 'C'; }
            if (actionIdx     >= 0 && actionIdx     < minIdx) { minIdx = actionIdx;     kind = 'A'; }

            if (kind == ' ' || minIdx < 0)
            {
                var rest = text[pos..];
                if (!string.IsNullOrEmpty(rest))
                    result.Add(new MessageSegment(rest, false,
                        IsListItem: listItem && isFirst,
                        IsNumberedItem: listNumber > 0 && isFirst,
                        ListNumber: listNumber > 0 && isFirst ? listNumber : 0));
                return;
            }

            if (minIdx > pos)
            {
                var before = text[pos..minIdx];
                result.Add(new MessageSegment(before, false,
                    IsListItem: listItem && isFirst,
                    IsNumberedItem: listNumber > 0 && isFirst,
                    ListNumber: listNumber > 0 && isFirst ? listNumber : 0));
                isFirst = false;
            }

            if (kind == 'B')
            {
                var closeIdx = text.IndexOf("**", minIdx + 2, StringComparison.Ordinal);
                if (closeIdx < 0)
                {
                    result.Add(new MessageSegment(text[minIdx..], false,
                        IsListItem: listItem && isFirst,
                        IsNumberedItem: listNumber > 0 && isFirst,
                        ListNumber: listNumber > 0 && isFirst ? listNumber : 0));
                    return;
                }
                isFirst = false;
                result.Add(new MessageSegment(text[(minIdx + 2)..closeIdx], false, IsBold: true));
                pos = closeIdx + 2;
            }
            else if (kind == 'C')
            {
                var closeIdx = text.IndexOf('`', minIdx + 1);
                if (closeIdx < 0)
                {
                    result.Add(new MessageSegment(text[minIdx..], false,
                        IsListItem: listItem && isFirst,
                        IsNumberedItem: listNumber > 0 && isFirst,
                        ListNumber: listNumber > 0 && isFirst ? listNumber : 0));
                    return;
                }
                isFirst = false;
                result.Add(new MessageSegment(text[(minIdx + 1)..closeIdx], false, IsInlineCode: true));
                pos = closeIdx + 1;
            }
            else // kind == 'A'
            {
                var closeIdx = text.IndexOf('*', minIdx + 1);
                if (closeIdx < 0 || text[closeIdx - 1] == '*')
                {
                    result.Add(new MessageSegment(text[minIdx..], false,
                        IsListItem: listItem && isFirst,
                        IsNumberedItem: listNumber > 0 && isFirst,
                        ListNumber: listNumber > 0 && isFirst ? listNumber : 0));
                    return;
                }
                isFirst = false;
                result.Add(new MessageSegment(text[(minIdx + 1)..closeIdx], false, IsAction: true));
                pos = closeIdx + 1;
            }
        }
    }

    private static int FindPattern(string text, string pattern, int start, bool skipDouble = false)
    {
        int idx = text.IndexOf(pattern, start, StringComparison.Ordinal);
        if (idx < 0) return -1;
        if (skipDouble && pattern == "*")
        {
            // Single-star action: make sure it's not part of **
            while (idx >= 0)
            {
                bool prevStar = idx > 0 && text[idx - 1] == '*';
                bool nextStar = idx + 1 < text.Length && text[idx + 1] == '*';
                if (!prevStar && !nextStar) return idx;
                idx = text.IndexOf(pattern, idx + 1, StringComparison.Ordinal);
            }
            return -1;
        }
        return idx;
    }

    private static int FindChar(string text, char c, int start)
    {
        int idx = text.IndexOf(c, start);
        return idx;
    }
}
