using System.Text;
using System.Text.RegularExpressions;

namespace GustavosCompanion.BrainServer;

/// Parses inline directive markers out of the LLM's streamed reply and turns them into
/// structured commands the body (UE5) can act on, while emitting clean visible text.
///
/// Markers the model may emit:
///   [EMOTION: happy]              → {type:"emotion", value:"happy"}
///   [MOTION: she sits down ...]   → {type:"motion",  text:"she sits down ..."}   (generative text-to-motion)
///   [POSE: wave]                  → {type:"pose",    value:"wave"}                (named/library pose)
///   [OUTFIT: nude]                → {type:"outfit",  value:"nude"}
///   [MORPH: breasts=0.7, hips=.3] → {type:"morph",   values:{breasts:0.7,hips:0.3}}
///   [IMAGE: a sunset over ...]    → {type:"image",   prompt:"a sunset over ..."}
///   [BACKGROUND: bedroom]         → {type:"background", value:"bedroom"}
public sealed class DirectiveParser
{
    private static readonly Regex Marker = new(
        @"\[(EMOTION|MOTION|POSE|OUTFIT|MORPH|IMAGE|BACKGROUND)\s*:\s*([^\]]*)\]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly StringBuilder _buf = new();

    /// Feed a streamed token. Returns clean text to show + any complete directives found.
    public (string clean, List<object> directives) Push(string token)
    {
        _buf.Append(token);
        var directives = ExtractMarkers();

        // Emit clean text only up to a potential partial marker (an unclosed '[').
        var s = _buf.ToString();
        int cut = s.IndexOf('[');
        string clean;
        if (cut < 0) { clean = s; _buf.Clear(); }
        else         { clean = s[..cut]; _buf.Remove(0, cut); }
        return (clean, directives);
    }

    /// Call after the stream ends — flushes any held-back text + trailing markers.
    public (string clean, List<object> directives) Flush()
    {
        var directives = ExtractMarkers();
        var clean = _buf.ToString();
        _buf.Clear();
        return (clean, directives);
    }

    private List<object> ExtractMarkers()
    {
        var list = new List<object>();
        while (true)
        {
            var m = Marker.Match(_buf.ToString());
            if (!m.Success) break;
            list.Add(MakeDirective(m.Groups[1].Value, m.Groups[2].Value.Trim()));
            _buf.Remove(m.Index, m.Length);
        }
        return list;
    }

    private static object MakeDirective(string type, string payload) => type.ToUpperInvariant() switch
    {
        "EMOTION"    => new { type = "emotion",    value  = payload },
        "MOTION"     => new { type = "motion",     text   = payload },
        "POSE"       => new { type = "pose",       value  = payload },
        "OUTFIT"     => new { type = "outfit",     value  = payload },
        "IMAGE"      => new { type = "image",      prompt = payload },
        "BACKGROUND" => new { type = "background", value  = payload },
        "MORPH"      => new { type = "morph",      values = ParseMorphs(payload) },
        _            => new { type = "unknown",    value  = payload },
    };

    private static Dictionary<string, double> ParseMorphs(string payload)
    {
        var dict = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in payload.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = pair.Split('=', 2);
            if (kv.Length == 2 &&
                double.TryParse(kv[1].Trim(), System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var v))
                dict[kv[0].Trim()] = v;
        }
        return dict;
    }
}
