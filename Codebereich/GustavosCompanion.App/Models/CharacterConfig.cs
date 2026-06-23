using System.Collections.Generic;

namespace GustavosCompanion.App.Models;

public class CharacterConfig
{
    public string VrmPath { get; set; } = string.Empty;

    /// <summary>VRM expression names → 0..1 values</summary>
    public Dictionary<string, float> Morphs { get; set; } = [];

    /// <summary>Semantic color keys → hex strings (#RRGGBB)</summary>
    public Dictionary<string, string> Materials { get; set; } = new()
    {
        ["skin"]   = "#E9C8B0",
        ["lip"]    = "#E8707A",
        ["blush"]  = "#FFB3BA",
        ["hair"]   = "#4C1D95",
        ["hairTip"] = "#A78BFA",
        ["eye"]    = "#7C3AED",
        ["brow"]   = "#2D1B4E",
        ["clothA"] = "#1E1B4B",
        ["clothB"] = "#A78BFA",
    };

    /// <summary>Modular part selections (index into discovered GLB list, -1 = none)</summary>
    public Dictionary<string, int> Parts { get; set; } = new()
    {
        ["hairStyle"] = -1,
        ["top"]       = -1,
        ["bottom"]    = -1,
    };
}
