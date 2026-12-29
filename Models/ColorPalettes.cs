namespace MysticLite.Models;

/// <summary>Built-in preset colours and build-colour suggestions (pure data).</summary>
public static class ColorPalettes
{
    public readonly record struct Swatch(string Name, string Hex);

    public static readonly string[] BuildColors = ["Black", "White"];

    public static readonly (string Group, Swatch[] Colors)[] Presets =
    [
        ("VIVID", [new("Red", "#FF0000"), new("Orange", "#FF6A00"), new("Yellow", "#FFD500"), new("Lime", "#7CFF00"),
                   new("Green", "#00FF3C"), new("Cyan", "#00E5FF"), new("Blue", "#0047FF"), new("Magenta", "#FF00C8")]),
        ("SOFT",  [new("Blush", "#FF9EBB"), new("Peach", "#FFB38A"), new("Butter", "#FFE7A0"), new("Mint", "#9CFFC8"),
                   new("Aqua", "#9AF0F0"), new("Sky", "#9CCBFF"), new("Lavender", "#B9A0FF"), new("Lilac", "#E3A6FF")]),
        ("WARM",  [new("Ember", "#FF2A00"), new("Sunset", "#FF4D2E"), new("Amber", "#FF8C00"), new("Gold", "#FFB000"),
                   new("Warm white", "#FFD7A8"), new("Coral", "#FF5E62"), new("Rose", "#FF2D6F"), new("Crimson", "#C4001A")]),
        ("COOL",  [new("White", "#FFFFFF"), new("Ice", "#BFE9FF"), new("Ice blue", "#00B7FF"), new("Royal blue", "#2F5BFF"),
                   new("Indigo", "#6366F1"), new("Purple", "#8B2CFF"), new("Teal", "#00B8A0"), new("Emerald", "#10D978")])
    ];

    /// <summary>Starting points for a case/component colour combination. Unknown values count as Black.</summary>
    public static Swatch[] Suggestions(string caseColor, string partsColor)
    {
        bool whiteCase = string.Equals(caseColor, "White", StringComparison.OrdinalIgnoreCase);
        bool whiteParts = string.Equals(partsColor, "White", StringComparison.OrdinalIgnoreCase);
        return (whiteCase, whiteParts) switch
        {
            (false, false) => [new("Ice blue", "#00B7FF"), new("Red", "#FF1A1A"), new("Purple", "#8B2CFF"),
                               new("Amber", "#FF8C00"), new("Emerald", "#10D978"), new("White", "#FFFFFF")],
            (true, true) => [new("White", "#FFFFFF"), new("Ice", "#BFE9FF"), new("Pink", "#FF7EC8"),
                             new("Lavender", "#B9A0FF"), new("Sky", "#9CCBFF"), new("Mint", "#9CFFC8")],
            (false, true) => [new("Cyan", "#00E5FF"), new("White", "#FFFFFF"), new("Magenta", "#FF2BD6"),
                              new("Ice", "#BFE9FF"), new("Royal blue", "#2F5BFF"), new("Lilac", "#E3A6FF")],
            (true, false) => [new("Royal blue", "#2F5BFF"), new("Orange", "#FF6A00"), new("Mint", "#3DFFB0"),
                              new("Rose", "#FF2D6F"), new("Ice blue", "#00B7FF"), new("Gold", "#FFB000")]
        };
    }
}
