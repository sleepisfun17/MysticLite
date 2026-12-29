using MysticLite.Hid;
using MysticLite.Models;

namespace MysticLite.Smbus;

/// <summary>Pure value mapping for ENE DRAM controllers (unit-testable). Register map from OpenRGB.</summary>
public static class EneEncoding
{
    public static byte Mode(LightingMode mode) => mode switch
    {
        LightingMode.Off => 0,
        LightingMode.Steady => 1,
        LightingMode.Breathing => 2,
        LightingMode.Rainbow => 4, // spectrum cycle
        _ => 1
    };

    /// <summary>
    /// Config speed 0=slow..2=fast to ENE 0=fastest..4=slowest. Only the faster half of the ENE range is used: on this build
    /// the RAM breathed much slower than the fans at the same setting (user report), so Slow/Medium/Fast = ENE 2/1/0.
    /// </summary>
    public static byte Speed(int speed) => (byte)(speed switch { <= 0 => 2, 1 => 1, _ => 0 });

    /// <summary>ENE has no brightness register, so brightness scales the colour. Returns bytes in ENE register order (R, B, G).</summary>
    public static (byte R, byte B, byte G) ScaledColor(string? hex, int brightnessPercent)
    {
        var (r, g, b) = ReportEncoder.ParseHexColor(hex);
        double scale = Math.Clamp(brightnessPercent, 0, 100) / 100.0;
        return ((byte)Math.Round(r * scale), (byte)Math.Round(b * scale), (byte)Math.Round(g * scale));
    }

    /// <summary>Effect-colour register base for a known controller name, or null when unsupported.</summary>
    public static ushort? EffectRegister(string deviceName) => deviceName switch
    {
        "AUDA0-E6K5-0101" => 0x8160,
        "DIMM_LED-0102" or "DIMM_LED-0103" => 0x8010,
        _ => null
    };
}
