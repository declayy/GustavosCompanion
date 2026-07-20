using Microsoft.Data.Sqlite;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GustavosCompanion.App.Services;

/// <summary>
/// Tracks the evolving relationship between user and companion.
/// Records shared events, intimacy level, trust, inside jokes, and
/// named milestones ("first kiss", "first night together") — injected
/// into context so the AI remembers the relationship history.
///
/// Persists to %AppData%\GustavosCompanion\relationship.json (JSON, simple read/write).
/// </summary>
public sealed class RelationshipService
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "relationship.json");

    // ── Data model ────────────────────────────────────────────────────────────

    public RelationshipData Data { get; private set; } = new();

    public sealed class RelationshipData
    {
        [JsonPropertyName("intimacy")]      public float   Intimacy      { get; set; } = 0f;   // 0-100
        [JsonPropertyName("trust")]         public float   Trust         { get; set; } = 50f;  // 0-100
        [JsonPropertyName("affection")]     public float   Affection     { get; set; } = 30f;  // 0-100
        [JsonPropertyName("mood")]          public string  Mood          { get; set; } = "neutral";
        [JsonPropertyName("milestones")]    public List<Milestone> Milestones { get; set; } = [];
        [JsonPropertyName("insideJokes")]   public List<string>   InsideJokes { get; set; } = [];
        [JsonPropertyName("sharedMemories")]public List<string>   SharedMemories { get; set; } = [];
        [JsonPropertyName("meetingCount")]  public int     MeetingCount  { get; set; } = 0;
        [JsonPropertyName("totalMessages")] public int     TotalMessages { get; set; } = 0;
        [JsonPropertyName("firstMet")]      public string  FirstMet      { get; set; } = DateTime.UtcNow.ToString("O");
        [JsonPropertyName("lastSeen")]      public string  LastSeen      { get; set; } = DateTime.UtcNow.ToString("O");
        [JsonPropertyName("petName")]       public string  PetName       { get; set; } = "";   // user's nickname for companion
        [JsonPropertyName("userName")]      public string  UserName      { get; set; } = "";
        [JsonPropertyName("companionName")] public string  CompanionName { get; set; } = "Yuki";
    }

    public sealed class Milestone
    {
        [JsonPropertyName("name")]  public string Name  { get; set; } = "";
        [JsonPropertyName("when")]  public string When  { get; set; } = DateTime.UtcNow.ToString("O");
        [JsonPropertyName("desc")]  public string Desc  { get; set; } = "";
    }

    // ── Init / Persist ────────────────────────────────────────────────────────

    public void Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                Data = JsonSerializer.Deserialize<RelationshipData>(json) ?? new();
            }
        }
        catch { Data = new(); }
        Data.MeetingCount++;
        Data.LastSeen = DateTime.UtcNow.ToString("O");
        Save();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath,
                JsonSerializer.Serialize(Data, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    // ── Update from conversation ───────────────────────────────────────────────

    /// Called after each message pair. Adjusts relationship metrics based on content.
    public void OnTurn(string userMsg, string assistantMsg, ConversationMood mood)
    {
        Data.TotalMessages++;

        // Adjust metrics by mood
        var rng = Random.Shared;
        // Check for negative language (insults, frustration, dismissiveness)
        bool hasNegative = HasNegativeTone(userMsg + " " + assistantMsg);

        float intimacyDelta = mood switch
        {
            ConversationMood.Intimate  => (float)(0.3 + rng.NextDouble() * 0.9),
            ConversationMood.Romantic  => (float)(0.1 + rng.NextDouble() * 0.4),
            ConversationMood.Creative  => 0.05f,
            _                          => 0f,
        };
        float trustDelta = mood switch
        {
            ConversationMood.Technical => 0.3f,  // helping = trust building
            ConversationMood.Romantic  => 0.2f,
            ConversationMood.Intimate  => 0.1f,
            _                                 => 0.05f,
        };
        float affectionDelta = mood switch
        {
            ConversationMood.Romantic  => 0.4f,
            ConversationMood.Intimate  => 0.3f,
            ConversationMood.Creative  => 0.15f,
            _                                 => 0.05f,
        };

        // Negative tone reduces trust and affection — makes relationship feel real
        if (hasNegative)
        {
            intimacyDelta   -= (float)(0.2 + rng.NextDouble() * 0.3);
            trustDelta      -= (float)(0.3 + rng.NextDouble() * 0.4);
            affectionDelta  -= (float)(0.2 + rng.NextDouble() * 0.3);
        }

        Data.Intimacy  = Math.Clamp(Data.Intimacy  + intimacyDelta,  0f, 100f);
        Data.Trust     = Math.Clamp(Data.Trust     + trustDelta,     0f, 100f);
        Data.Affection = Math.Clamp(Data.Affection + affectionDelta, 0f, 100f);
        Data.Mood      = mood.ToString().ToLowerInvariant();

        // Auto-detect milestone triggers in conversation
        CheckMilestones(userMsg, assistantMsg);

        if (Data.TotalMessages % 20 == 0) Save(); // auto-save every 20 messages
    }

    private void CheckMilestones(string user, string assistant)
    {
        var combined = (user + " " + assistant).ToLowerInvariant();

        // First kiss
        if (!HasMilestone("Erster Kuss") &&
            (combined.Contains("kuss") || combined.Contains("küss") || combined.Contains("kiss")))
            AddMilestone("Erster Kuss", "Unser erster Kuss.");

        // First night
        if (!HasMilestone("Erste Nacht") && Data.Intimacy > 60 &&
            (combined.Contains("bett") || combined.Contains("nacht") || combined.Contains("schlafen") ||
             combined.Contains("bed")  || combined.Contains("night") || combined.Contains("sleep together")))
            AddMilestone("Erste Nacht", "Die erste gemeinsame Nacht.");

        // Deep trust
        if (!HasMilestone("Tiefstes Vertrauen") && Data.Trust >= 90)
            AddMilestone("Tiefstes Vertrauen", "Das Vertrauen ist auf einem Höchststand.");

        // Love confession
        if (!HasMilestone("Liebesgeständnis") &&
            (combined.Contains("ich liebe dich") || combined.Contains("i love you")))
            AddMilestone("Liebesgeständnis", "Das erste Liebesgeständnis.");
    }

    private static readonly string[] _negativeTokens =
    [
        "idiot", "dumm", "blöd", "scheiß", "hasse", "hass", "hate", "stupid", "dumb", "fuck you",
        "lass mich in ruhe", "leave me alone", "nerve", "nervt", "ärger", "angry at you",
        "du bist nutzlos", "useless", "verschwinde", "go away", "shut up", "halt die klappe",
        "enttäuscht", "disappointed in you", "schlecht", "bad at this"
    ];

    private static bool HasNegativeTone(string text) =>
        _negativeTokens.Any(t => text.Contains(t, StringComparison.OrdinalIgnoreCase));

    bool HasMilestone(string name) =>
        Data.Milestones.Any(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    void AddMilestone(string name, string desc)
    {
        Data.Milestones.Add(new Milestone { Name = name, Desc = desc });
        AppLogger.ForLlm("rel").Information("Milestone: {Name}", name);
    }

    /// Add a shared memory (user or AI triggered).
    public void AddSharedMemory(string memory)
    {
        if (string.IsNullOrWhiteSpace(memory)) return;
        if (Data.SharedMemories.Count >= 50)
            Data.SharedMemories.RemoveAt(0); // keep last 50
        Data.SharedMemories.Add(memory);
    }

    // ── Context injection ─────────────────────────────────────────────────────

    /// Build a context block injected into the system prompt.
    public string BuildContextBlock()
    {
        if (Data.TotalMessages == 0) return string.Empty;

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("## BEZIEHUNGSSTATUS");
        sb.AppendLine($"Intimität: {Data.Intimacy:F0}/100 | Vertrauen: {Data.Trust:F0}/100 | Zuneigung: {Data.Affection:F0}/100");
        sb.AppendLine($"Gesamt-Nachrichten: {Data.TotalMessages} | Treffen: {Data.MeetingCount}");
        sb.AppendLine($"Aktuelle Stimmung: {Data.Mood}");

        if (!string.IsNullOrEmpty(Data.UserName))
            sb.AppendLine($"Nutzername: {Data.UserName}");
        if (!string.IsNullOrEmpty(Data.PetName))
            sb.AppendLine($"Kosenamen: {Data.PetName}");

        if (Data.Milestones.Count > 0)
        {
            sb.AppendLine("Gemeinsame Meilensteine:");
            foreach (var m in Data.Milestones.TakeLast(5))
                sb.AppendLine($"  • {m.Name}: {m.Desc}");
        }

        if (Data.SharedMemories.Count > 0)
        {
            sb.AppendLine("Geteilte Erinnerungen:");
            foreach (var mem in Data.SharedMemories.TakeLast(3))
                sb.AppendLine($"  • {mem}");
        }

        return sb.ToString().Trim();
    }

    /// Return relationship depth label for UI display.
    public string DepthLabel =>
        Data.Intimacy >= 80 ? "Liebhaber" :
        Data.Intimacy >= 50 ? "Vertraut" :
        Data.Intimacy >= 20 ? "Freund" : "Bekannte";
}
