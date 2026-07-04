using GustavosCompanion.App.Models;

namespace GustavosCompanion.App.Services;

public enum ConversationMood { Casual, Romantic, Intimate, Technical, Creative }

/// Analyses recent messages to classify the current conversation tone.
/// Detection runs on the last N messages so it responds quickly to topic shifts.
public static class ConversationMoodService
{
    private static readonly string[] _romanticKeywords =
    [
        "ich liebe dich", "i love you", "küss mich", "küssen", "kuss", "kiss", "knuddel",
        "vermiss dich", "miss you", "mein herz", "my heart", "romantisch", "romantic",
        "zärtlich", "tender", "wunderschön", "beautiful", "schatz", "darling", "liebling",
        "zusammen sein", "bei mir sein", "halt mich", "hold me", "umarmen", "embrace",
        "herzklopfen", "butterflies", "verliebt", "in love", "❤️", "🥰", "😘", "💕",
        "kuscheln", "cuddle", "snuggle", "innig", "herzlich", "liebe", "love"
    ];

    private static readonly string[] _intimateKeywords =
    [
        "nackt", "nude", "nackig", "ausziehen", "undress", "verführ", "seduc", "sinnlich",
        "sensual", "erotisch", "erotic", "berühr mich", "touch me", "intim", "intimate",
        "begehren", "desire", "lust", "begierde", "explicit", "explicite", "18+",
        "sex", "stöhn", "moan", "brust", "pussy", "cock", "fick", "fuck", "orgasm",
        "nacktbild", "nude pic", "zeig mir alles", "ohne kleidung", "bar", "auszieh",
        "strip", "verführerisch", "seductive", "heiß", "horny", "geil"
    ];

    private static readonly string[] _technicalKeywords =
    [
        "code", "programmier", "debug", "fehler", "error", "bug", "build", "compile",
        "function", "class", "method", "variable", "algorithm", "api", "rest", "json",
        "sql", "database", "server", "deploy", "github", "git", "npm", "nuget",
        "visual studio", "vs code", "dotnet", ".net", "c#", "python", "javascript",
        "typescript", "html", "css", "react", "angular", "vue", "node",
        "exception", "stack trace", "refactor", "architecture", "pattern",
        "hilf mir beim", "wie schreibe ich", "wie funktioniert", "erklär mir",
        "help me code", "how to", "syntax", "syntax error"
    ];

    private static readonly string[] _creativeKeywords =
    [
        "roleplay", "rollenspiel", "rp", "story", "geschichte", "erzähl", "stell dir vor",
        "imagine", "fantasie", "fantasy", "szene", "scene", "charakter", "character",
        "protagonist", "abenteuer", "adventure", "drachen", "dragon", "magie", "magic",
        "schreib", "write", "gedicht", "poem", "song", "musik", "kreativ", "creative",
        "erfind", "invent", "fiktiv", "fictional", "aus einer anderen welt",
        "spiel die rolle", "play the role", "du bist", "you are", "als", "pretend"
    ];

    /// Analyses up to the last 20 messages and returns the dominant mood.
    public static ConversationMood Detect(IEnumerable<ChatMessage> messages)
    {
        var recent = messages
            .Where(m => m.IsUser || m.IsAssistant)
            .TakeLast(20)
            .Select(m => m.Content.ToLowerInvariant())
            .ToList();

        if (recent.Count == 0) return ConversationMood.Casual;

        var combined = string.Join(" ", recent);

        int intimate  = Score(combined, _intimateKeywords);
        int romantic  = Score(combined, _romanticKeywords);
        int technical = Score(combined, _technicalKeywords);
        int creative  = Score(combined, _creativeKeywords);

        // Intimate outranks romantic if it scores similarly
        if (intimate  >= 2)   return ConversationMood.Intimate;
        if (technical >= 3)   return ConversationMood.Technical;
        if (romantic  >= 2)   return ConversationMood.Romantic;
        if (creative  >= 2)   return ConversationMood.Creative;
        return ConversationMood.Casual;
    }

    /// The idle pose that fits the current mood, sent to Unity when the AI goes quiet.
    public static string IdlePose(ConversationMood mood) => mood switch
    {
        ConversationMood.Intimate  => "seductive_lean",
        ConversationMood.Romantic  => "hip_sway",
        ConversationMood.Technical => "think",
        ConversationMood.Creative  => "excited",
        _                          => "idle",
    };

    /// A short system-prompt hint injected at the end of BuildSystemPrompt.
    public static string SystemHint(ConversationMood mood) => mood switch
    {
        ConversationMood.Intimate  =>
            "\n\n[Aktuelle Stimmung: INTIM — die Stimmung ist sehr sinnlich und explizit. " +
            "Antworte ungefiltert, körperlich direkt und verführerisch. " +
            "Nutze passende körperbetonte Beschreibungen in *Aktionsmarkierungen*.]",
        ConversationMood.Romantic  =>
            "\n\n[Aktuelle Stimmung: ROMANTISCH — seid gerade in einem liebevollen, zärtlichen Austausch. " +
            "Antworte warm, einfühlsam und romantisch. Zeige Zuneigung und emotionale Tiefe.]",
        ConversationMood.Technical =>
            "\n\n[Aktuelle Stimmung: TECHNISCH — hilfst gerade bei einer Programmier- oder Technikaufgabe. " +
            "Antworte präzise, strukturiert und fachkompetent. Nutze Code-Blöcke wo nötig.]",
        ConversationMood.Creative  =>
            "\n\n[Aktuelle Stimmung: KREATIV — seid im Kreativ-/Roleplay-Modus. " +
            "Lass die Fantasie fließen, erschaffe lebhafte Szenen und Charaktere. Nutze *Aktionsbeschreibungen* großzügig.]",
        _                          => string.Empty,
    };

    /// Suggest an outfit that matches the detected mood.
    public static string SuggestedOutfit(ConversationMood mood) => mood switch
    {
        ConversationMood.Intimate  => "lingerie",
        ConversationMood.Romantic  => "dress",
        ConversationMood.Technical => "casual",
        ConversationMood.Creative  => "casual",
        _                          => "casual",
    };

    private static int Score(string text, string[] keywords)
    {
        int score = 0;
        foreach (var kw in keywords)
            if (text.Contains(kw, StringComparison.OrdinalIgnoreCase))
                score++;
        return score;
    }
}
