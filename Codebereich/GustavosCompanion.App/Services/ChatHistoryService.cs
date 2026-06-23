using GustavosCompanion.App.Models;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GustavosCompanion.App.Services;

// Minimal serializable snapshot — avoids serializing generated INotifyPropertyChanged plumbing
file record MessageSnapshot(
    [property: JsonPropertyName("r")] string   Role,
    [property: JsonPropertyName("c")] string   Content,
    [property: JsonPropertyName("t")] DateTime Timestamp,
    [property: JsonPropertyName("n")] string?  ToolName,
    [property: JsonPropertyName("i")] string?  ImagePath,
    [property: JsonPropertyName("p")] string?  ImagePrompt,
    [property: JsonPropertyName("e")] bool     IsError,
    [property: JsonPropertyName("x")] string?  Reaction = null);

public class ChatHistoryService
{
    private readonly string _path;
    private static readonly JsonSerializerOptions _opts = new()
    {
        WriteIndented              = false,
        DefaultIgnoreCondition     = JsonIgnoreCondition.WhenWritingDefault
    };

    public ChatHistoryService()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GustavosCompanion");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "chat_history.json");
    }

    public bool HasHistory => File.Exists(_path);

    public void Save(IEnumerable<ChatMessage> messages)
    {
        try
        {
            var snapshots = messages
                .Where(m => !m.IsStreaming && (m.IsUser || m.IsAssistant || m.IsImage))
                .TakeLast(500)
                .Select(m => new MessageSnapshot(
                    m.Role, m.Content, m.Timestamp,
                    m.ToolName, m.ImagePath, m.ImagePrompt, m.IsError, m.Reaction))
                .ToList();

            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(snapshots, _opts));
            File.Move(tmp, _path, overwrite: true);
        }
        catch { }
    }

    public List<ChatMessage> Load()
    {
        try
        {
            if (!File.Exists(_path)) return [];
            var snapshots = JsonSerializer.Deserialize<List<MessageSnapshot>>(
                File.ReadAllText(_path), _opts);
            if (snapshots == null) return [];

            return snapshots.Select(s => new ChatMessage
            {
                Role        = s.Role,
                Content     = s.Content,
                Timestamp   = s.Timestamp,
                ToolName    = s.ToolName,
                ImagePath   = s.ImagePath,
                ImagePrompt = s.ImagePrompt,
                IsError     = s.IsError,
                Reaction    = s.Reaction,
            }).ToList();
        }
        catch { return []; }
    }

    public void Delete()
    {
        try { if (File.Exists(_path)) File.Delete(_path); }
        catch { }
    }
}
