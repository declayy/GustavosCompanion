using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GustavosCompanion.App.Services;

/// <summary>
/// Imports SillyTavern / TavernAI Character Card V2 (PNG+JSON).
///
/// Format: PNG file with a base64-encoded JSON payload stored in the
/// "chara" tEXt chunk (PNG metadata). Thousands of free character cards
/// are available on chub.ai, character.ai exports, Rentry, etc.
///
/// V2 spec: https://github.com/malfoyslastname/character-card-spec-v2
/// </summary>
public sealed class CharacterCardService
{
    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>
    /// Attempt to load a Character Card V2 from a PNG file path.
    /// Returns null if the file is not a valid character card.
    /// </summary>
    public static CharacterCard? LoadFromPng(string pngPath)
    {
        if (!File.Exists(pngPath)) return null;

        try
        {
            var json = ExtractCharaChunk(File.ReadAllBytes(pngPath));
            if (json == null) return null;
            return ParseCard(json, pngPath);
        }
        catch (Exception ex)
        {
            AppLogger.ForLlm("card").Warning(ex, "CharacterCard: Failed to parse {Path}", pngPath);
            return null;
        }
    }

    /// <summary>
    /// Load from raw JSON string (exported .json card files).
    /// </summary>
    public static CharacterCard? LoadFromJson(string jsonPath)
    {
        if (!File.Exists(jsonPath)) return null;
        try
        {
            var json = File.ReadAllText(jsonPath, Encoding.UTF8);
            return ParseCard(json, jsonPath);
        }
        catch { return null; }
    }

    // ── PNG tEXt chunk extraction ─────────────────────────────────────────────

    /// Extract the base64 "chara" tEXt chunk from a PNG byte array.
    private static string? ExtractCharaChunk(byte[] png)
    {
        // PNG magic: 89 50 4E 47 0D 0A 1A 0A
        if (png.Length < 8) return null;
        if (png[0] != 0x89 || png[1] != 0x50 || png[2] != 0x4E || png[3] != 0x47)
            return null;

        int pos = 8; // skip PNG signature
        while (pos + 12 <= png.Length)
        {
            // Chunk: 4-byte length (big-endian) + 4-byte type + data + 4-byte CRC
            int length = (png[pos] << 24) | (png[pos+1] << 16) | (png[pos+2] << 8) | png[pos+3];
            string type = Encoding.ASCII.GetString(png, pos + 4, 4);

            if (type == "tEXt" && length > 5)
            {
                // tEXt: null-terminated keyword + text value
                int dataStart = pos + 8;
                int nullIdx   = Array.IndexOf(png, (byte)0, dataStart, length);
                if (nullIdx >= 0)
                {
                    string keyword = Encoding.Latin1.GetString(png, dataStart, nullIdx - dataStart);
                    if (keyword == "chara")
                    {
                        int valueStart = nullIdx + 1;
                        int valueLen   = (dataStart + length) - valueStart;
                        if (valueLen > 0)
                        {
                            string b64 = Encoding.Latin1.GetString(png, valueStart, valueLen);
                            var decoded = Convert.FromBase64String(b64.Trim());
                            return Encoding.UTF8.GetString(decoded);
                        }
                    }
                }
            }

            if (type == "IEND") break;
            pos += 12 + length; // length + type(4) + data(length) + CRC(4)
        }

        return null;
    }

    // ── JSON parsing ──────────────────────────────────────────────────────────

    private static CharacterCard? ParseCard(string json, string sourcePath)
    {
        var root = JsonNode.Parse(json);
        if (root == null) return null;

        // V2: root has "spec": "chara_card_v2", data is in root["data"]
        // V1: fields are directly in root
        JsonNode? data = root["spec"]?.GetValue<string>() == "chara_card_v2"
            ? root["data"] ?? root
            : root;

        if (data == null) return null;

        var card = new CharacterCard
        {
            SourcePath   = sourcePath,
            SpecVersion  = root["spec"]?.GetValue<string>() ?? "v1",
            Name         = data["name"]?.GetValue<string>()        ?? "",
            Description  = data["description"]?.GetValue<string>() ?? "",
            Personality  = data["personality"]?.GetValue<string>() ?? "",
            Scenario     = data["scenario"]?.GetValue<string>()    ?? "",
            FirstMessage = data["first_mes"]?.GetValue<string>()   ?? "",
            SystemPrompt = data["system_prompt"]?.GetValue<string>() ?? "",
            Creator      = data["creator"]?.GetValue<string>()     ?? "",
            Tags         = ParseStringArray(data["tags"]),
        };

        // Alternative greetings (V2)
        if (data["alternate_greetings"] is JsonArray greetings)
            foreach (var g in greetings)
                if (g?.GetValue<string>() is string s)
                    card.AlternateGreetings.Add(s);

        // Character book / Lorebook (V2)
        if (data["character_book"] is JsonObject book)
            card.LoreboookEntries = ParseLorebook(book);

        // Creator notes
        card.CreatorNotes = data["creator_notes"]?.GetValue<string>() ?? "";
        card.PostHistoryInstructions = data["post_history_instructions"]?.GetValue<string>() ?? "";

        return card;
    }

    private static List<string> ParseStringArray(JsonNode? node)
    {
        var result = new List<string>();
        if (node is JsonArray arr)
            foreach (var item in arr)
                if (item?.GetValue<string>() is string s)
                    result.Add(s);
        return result;
    }

    private static List<CharacterLoreEntry> ParseLorebook(JsonObject book)
    {
        var entries = new List<CharacterLoreEntry>();
        if (book["entries"] is not JsonArray arr) return entries;

        foreach (var item in arr)
        {
            if (item is not JsonObject e) continue;
            entries.Add(new CharacterLoreEntry
            {
                Keys    = ParseStringArray(e["keys"]),
                Content = e["content"]?.GetValue<string>() ?? "",
                Enabled = e["enabled"]?.GetValue<bool>() ?? true,
                Priority = e["priority"]?.GetValue<int>() ?? 0,
                Position = e["position"]?.GetValue<string>() ?? "before_char",
            });
        }
        return entries;
    }

    // ── Apply card to CompanionSettings ──────────────────────────────────────

    /// Apply a loaded character card to the given settings object.
    /// Returns a summary of what was applied.
    public static string ApplyToSettings(CharacterCard card, Models.CompanionSettings settings,
        LoreboookService? lorebook = null)
    {
        var applied = new List<string>();

        if (!string.IsNullOrWhiteSpace(card.Name))
        {
            settings.CompanionName = card.Name;
            applied.Add($"Name: {card.Name}");
        }

        // Build system prompt from card fields
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(card.SystemPrompt))
        {
            sb.AppendLine(card.SystemPrompt);
        }
        else
        {
            // Compose from description + personality + scenario (V1 style)
            if (!string.IsNullOrWhiteSpace(card.Description))
                sb.AppendLine(card.Description);
            if (!string.IsNullOrWhiteSpace(card.Personality))
                sb.AppendLine($"\nPersönlichkeit:\n{card.Personality}");
            if (!string.IsNullOrWhiteSpace(card.Scenario))
                sb.AppendLine($"\nSzenario:\n{card.Scenario}");
        }
        if (sb.Length > 0)
        {
            settings.SystemPrompt = sb.ToString().Trim();
            applied.Add("System-Prompt gesetzt");
        }

        // Author's notes from post_history_instructions
        if (!string.IsNullOrWhiteSpace(card.PostHistoryInstructions))
        {
            settings.AuthorNotes = card.PostHistoryInstructions;
            applied.Add("Author's Notes gesetzt");
        }

        // First message → not stored in settings but returned for use
        if (!string.IsNullOrWhiteSpace(card.FirstMessage))
            applied.Add($"Erste Nachricht: \"{card.FirstMessage[..Math.Min(50, card.FirstMessage.Length)]}...\"");

        // Import lorebook entries
        if (lorebook != null && card.LoreboookEntries.Count > 0)
        {
            foreach (var entry in card.LoreboookEntries)
            {
                if (string.IsNullOrWhiteSpace(entry.Content)) continue;
                var loreEntry = new LoreboookService.LoreEntry
                {
                    Id      = Guid.NewGuid().ToString("N")[..8],
                    Name    = string.Join(", ", entry.Keys.Take(2)),
                    Content = entry.Content,
                    Keys    = entry.Keys,
                    Enabled = entry.Enabled,
                    Priority = entry.Priority,
                    Position = entry.Position,
                    Match   = "keyword",
                };
                lorebook.AddOrUpdate(loreEntry);
            }
            applied.Add($"Lorebook: {card.LoreboookEntries.Count} Einträge importiert");
            settings.LoreboookEnabled = true;
        }

        return string.Join(" · ", applied);
    }
}

// ── Data models ───────────────────────────────────────────────────────────────

public sealed class CharacterCard
{
    public string SourcePath   { get; set; } = "";
    public string SpecVersion  { get; set; } = "v1";
    public string Name         { get; set; } = "";
    public string Description  { get; set; } = "";
    public string Personality  { get; set; } = "";
    public string Scenario     { get; set; } = "";
    public string FirstMessage { get; set; } = "";
    public string SystemPrompt { get; set; } = "";
    public string CreatorNotes { get; set; } = "";
    public string Creator      { get; set; } = "";
    public string PostHistoryInstructions { get; set; } = "";
    public List<string>          Tags               { get; set; } = [];
    public List<string>          AlternateGreetings { get; set; } = [];
    public List<CharacterLoreEntry> LoreboookEntries { get; set; } = [];
}

public sealed class CharacterLoreEntry
{
    public List<string> Keys     { get; set; } = [];
    public string       Content  { get; set; } = "";
    public bool         Enabled  { get; set; } = true;
    public int          Priority { get; set; } = 0;
    public string       Position { get; set; } = "before_char";
}
