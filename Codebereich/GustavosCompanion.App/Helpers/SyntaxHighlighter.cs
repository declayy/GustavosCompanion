using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace GustavosCompanion.App.Helpers;

public static class SyntaxHighlighter
{
    public record SyntaxSpan(string Text, string Color);

    const string ColDefault = "#A5C8F0";
    const string ColKeyword = "#569CD6";
    const string ColType    = "#4EC9B0";
    const string ColString  = "#CE9178";
    const string ColComment = "#6A9955";
    const string ColNumber  = "#B5CEA8";
    const string ColFunc    = "#DCDCAA";

    // C# / Java / C++ / Go keyword set (control flow + modifiers; built-in types separate)
    static readonly HashSet<string> _csKeywords = new(StringComparer.Ordinal)
    {
        "abstract","and","as","base","break","case","catch","checked","class","const","continue",
        "default","delegate","do","else","enum","event","explicit","extern","false",
        "finally","fixed","for","foreach","goto","if","implicit","in","interface","internal",
        "is","lock","namespace","new","not","null","operator","or","out","override","params",
        "partial","private","protected","public","readonly","record","ref","return","sealed",
        "static","struct","switch","this","throw","true","try","typeof","unchecked","unsafe",
        "using","virtual","volatile","while","async","await","yield","with","init","required",
        "where","when","from","select","let","join","group","into","orderby","ascending",
        "descending","global","nint","nuint","nameof","notnull","unmanaged"
    };

    // Built-in types get teal color (checked before keyword set)
    static readonly HashSet<string> _csTypes = new(StringComparer.Ordinal)
    {
        "bool","byte","char","decimal","double","float","int","long","object","sbyte","short",
        "string","uint","ulong","ushort","void","var",
        "Task","List","Dictionary","HashSet","Queue","Stack",
        "IEnumerable","IReadOnlyList","IList","ICollection","IDictionary",
        "Action","Func","Span","Memory","ReadOnlySpan","ReadOnlyMemory",
        "Exception","Type","DateTime","DateTimeOffset","TimeSpan","Guid","Uri",
        "StringBuilder","JsonNode","JsonObject","JsonArray","JsonElement",
        "CancellationToken","CancellationTokenSource","HttpClient","Stream"
    };

    static readonly HashSet<string> _pyKeywords = new(StringComparer.Ordinal)
    {
        "False","None","True","and","as","assert","async","await","break","class","continue",
        "def","del","elif","else","except","finally","for","from","global","if","import",
        "in","is","lambda","nonlocal","not","or","pass","raise","return","try","while","with","yield"
    };

    static readonly HashSet<string> _jsKeywords = new(StringComparer.Ordinal)
    {
        "abstract","arguments","await","break","case","catch","class","const","continue",
        "debugger","default","delete","do","else","enum","export","extends","false","finally",
        "for","function","goto","if","implements","import","in","instanceof","interface","let",
        "new","null","of","package","private","protected","public","return","static","super",
        "switch","this","throw","true","try","typeof","undefined","var","void","while","with",
        "yield","async","from","type","as","readonly","declare","namespace","module","override"
    };

    // C-style: block comment → line comment → string → number → identifier
    static readonly Regex _csRx = new(
        @"(?<bc>/\*[\s\S]*?\*/)|(?<lc>//[^\n]*)|(?<str>""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)*')|(?<num>\b\d+(?:\.\d+)?(?:[eE][+-]?\d+)?[uUlLfFdDmM]*\b)|(?<id>[A-Za-z_]\w*)",
        RegexOptions.Compiled | RegexOptions.Singleline);

    // Python: line comment → string → number → identifier
    static readonly Regex _pyRx = new(
        @"(?<lc>#[^\n]*)|(?<str>""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)*')|(?<num>\b\d+(?:\.\d+)?\b)|(?<id>[A-Za-z_]\w*)",
        RegexOptions.Compiled | RegexOptions.Singleline);

    public static IReadOnlyList<SyntaxSpan> Highlight(string code, string lang)
    {
        if (string.IsNullOrEmpty(code)) return [];

        var lo    = lang.ToLowerInvariant();
        bool isPy = lo is "python" or "py";
        bool isJs = lo is "javascript" or "js" or "typescript" or "ts" or "jsx" or "tsx";

        var rx       = isPy ? _pyRx : _csRx;
        var keywords = isPy ? _pyKeywords : isJs ? _jsKeywords : _csKeywords;
        var types    = isPy || isJs ? null : _csTypes;

        var result = new List<SyntaxSpan>(64);
        int pos    = 0;

        foreach (Match m in rx.Matches(code))
        {
            if (m.Index > pos)
                result.Add(new SyntaxSpan(code[pos..m.Index], ColDefault));

            string color;
            if (m.Groups["bc"].Success || m.Groups["lc"].Success)
                color = ColComment;
            else if (m.Groups["str"].Success)
                color = ColString;
            else if (m.Groups["num"].Success)
                color = ColNumber;
            else
            {
                var word = m.Value;
                if (types != null && types.Contains(word))
                    color = ColType;
                else if (keywords.Contains(word))
                    color = ColKeyword;
                else
                {
                    // Identifier followed by '(' → function/method call
                    int nxt = m.Index + m.Length;
                    while (nxt < code.Length && code[nxt] == ' ') nxt++;
                    color = nxt < code.Length && code[nxt] == '(' ? ColFunc : ColDefault;
                }
            }

            result.Add(new SyntaxSpan(m.Value, color));
            pos = m.Index + m.Length;
        }

        if (pos < code.Length)
            result.Add(new SyntaxSpan(code[pos..], ColDefault));

        return result;
    }
}
