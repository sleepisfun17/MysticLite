using MysticLite.Hid;
using MysticLite.Models;

namespace MysticLite.Gpu;

/// <summary>Pure encoding for the PowerColor Red Devil "V2" RGB controller (I2C 0x22). Layout follows OpenRGB's PowerColorRedDevilV2Controller.</summary>
public static class RedDevilEncoding
{
    public const byte I2cAddress = 0x22;

    public const byte RegMode = 0x01;
    public const byte RegSync = 0x04;
    public const byte RegRgb1 = 0x30;
    public const byte RegRgb2 = 0x31;
    public const byte RegMagic = 0x82; // read only

    /// <summary>The only registers the app may ever write on the GPU's I2C bus.</summary>
    public static bool IsWritableRegister(byte reg) => reg is RegMode or RegSync or RegRgb1 or RegRgb2;

    public static bool IsMagic(byte[] d) =>
        d.Length >= 3 && d[0] == 0x01 && d[2] == 0x00 && (d[1] == 0x05 || d[1] == 0x32);

    public static byte ModeValue(LightingMode mode) => mode switch
    {
        LightingMode.Off => 0x00,
        LightingMode.Steady => 0x01,
        LightingMode.Breathing => 0x02,
        LightingMode.Rainbow => 0x06, // Color Shift (0x09 "Rainbow" jumps between colours; 0x03 Secret Rainbow untried)
        _ => 0x01
    };

    /// <summary>0..100 % to 0..255; any non-zero percentage stays lit.</summary>
    public static byte Brightness(int percent)
    {
        int pct = Math.Clamp(percent, 0, 100);
        if (pct == 0) return 0;
        return (byte)Math.Max(1, (int)Math.Round(pct * 255 / 100.0, MidpointRounding.AwayFromZero));
    }

    /// <summary>Slow/Medium/Fast (0/1/2) to the controller's inverted speed byte (0xFF slowest, 0x00 fastest).</summary>
    public static byte Speed(int speed) => speed switch
    {
        <= 0 => 0x64,
        1 => 0x32,
        _ => 0x10
    };

    public static (byte mode, byte brightness, byte speed) ModeBytes(ZoneConfig cfg)
    {
        if (cfg.Mode == LightingMode.Off || cfg.Brightness <= 0) return (0x00, 0x00, Speed(cfg.Speed));
        return (ModeValue(cfg.Mode), Brightness(cfg.Brightness), Speed(cfg.Speed));
    }

    public static bool UsesColor(ZoneConfig cfg) =>
        cfg.Mode is LightingMode.Steady or LightingMode.Breathing && cfg.Brightness > 0;

    public static (byte r, byte g, byte b) Color(ZoneConfig cfg) => ReportEncoder.ParseHexColor(cfg.ColorHex);
}
