using System.Globalization;

namespace Otag;

public static class Colors
{
    private static readonly Dictionary<string, uint> Named = new()
    {
        ["orange"] = 0xFF6A1F, ["red"] = 0xE5383B, ["green"] = 0x2FA84F, ["darkgreen"] = 0x1B7F3B, ["blue"] = 0x4A90D9, ["navy"] = 0x2F5FA8,
        ["yellow"] = 0xFFC83D, ["pink"] = 0xF06BA8, ["violet"] = 0x9B6BDF, ["brown"] = 0x9A5B34, ["white"] = 0xFFFFFF, ["black"] = 0x1A1714,
        ["gray"] = 0x9A948A, ["grey"] = 0x9A948A, ["skin"] = 0xF2C6A0, ["sky"] = 0x7CC8F2, ["gold"] = 0xE8A81C,
    };

    public const uint Orange = 0xFF6A1F;

    /// <summary>A colour by name or as #RRGGBB.</summary>
    public static uint? Of(string name)
    {
        if (Named.TryGetValue(name.ToLowerInvariant(), out var known)) return known;
        return name.Length == 7 && name[0] == '#' && uint.TryParse(name.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex) ? hex : null;
    }
}
