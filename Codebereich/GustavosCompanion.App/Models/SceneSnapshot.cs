using System.Text.Json.Serialization;

namespace GustavosCompanion.App.Models;

public class SceneSnapshot
{
    [JsonPropertyName("name")]   public string Name        { get; set; } = "";
    [JsonPropertyName("outfit")] public string OutfitState { get; set; } = "clothed";
    [JsonPropertyName("bg")]     public string Background  { get; set; } = "studio";
    [JsonPropertyName("bgType")] public string BgType      { get; set; } = "preset";
    [JsonPropertyName("morphs")] public Dictionary<string, float> Morphs { get; set; } = new();
    [JsonPropertyName("mats")]   public Dictionary<string, string> Materials { get; set; } = new();
    [JsonPropertyName("saved")]  public DateTime SavedAt   { get; set; } = DateTime.UtcNow;
}
