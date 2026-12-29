using MysticLite.Models;

namespace MysticLite.Hid;

/// <summary>
/// Pure byte-level encoding for the 761-byte MSI Feature Report 0x52 (no I/O, unit-testable).
/// Offsets and field layout were verified against live readbacks of the MS-7D91 and MS-7D98.
/// </summary>
public static class ReportEncoder
{
    public const int ReportLength = 761;
    public const int CommitByteIndex = 760;
    public const byte LedCountDefault = 0x1E;
    public const int DragonOffset = 0x4A;

    public readonly record struct ZoneDescriptor(int Offset, bool HasLedCountPrefix);

    private static readonly Dictionary<ZoneId, ZoneDescriptor[]> ZoneMap = new()
    {
        [ZoneId.Jrgb1]   = [new(0x01, false)],
        [ZoneId.Onboard] = [new(0x15, false), new(0x1F, false), new(DragonOffset, false)],
        [ZoneId.JArgb1]  = [new(0x29, true)],
        [ZoneId.JArgb2]  = [new(0x34, true)],
        [ZoneId.JArgb3]  = [new(0x3F, true)]
    };

    private static readonly ZoneDescriptor[] AllSyncZones =
    [
        new(0x01, false), new(0x0B, false), new(0x15, false), new(0x1F, false),
        new(0x29, true),  new(0x34, true),  new(0x3F, true),  new(DragonOffset, false),
        new(0x54, false), new(0x5E, false), new(0x68, false), new(0x72, false),
        new(0x7C, false), new(0x86, false), new(0x90, false), new(0x9A, false),
        new(0xA4, false), new(0xAE, false)
    ];

    public static void ApplyZones(byte[] buffer, AppConfig config) => ApplyZones(buffer, config, MsiBoard.Z790Edge);

    public static void ApplyZones(byte[] buffer, AppConfig config, MsiBoard board)
    {
        if (buffer.Length < ReportLength) throw new ArgumentException("Report buffer too short.", nameof(buffer));

        if (config.SyncAllZones)
        {
            ZoneConfig master = config.Zones[ZoneId.Onboard];
            foreach (ZoneDescriptor desc in AllSyncZones) WriteZoneRecord(buffer, desc, master, board.PreserveBoardFlags);
        }
        else
        {
            foreach (var (zoneId, descriptors) in ZoneMap)
            {
                if (!board.Zones.Any(z => z.Id == zoneId)) continue;
                if (!config.Zones.TryGetValue(zoneId, out ZoneConfig? zoneCfg)) continue;
                foreach (ZoneDescriptor desc in descriptors) WriteZoneRecord(buffer, desc, zoneCfg, board.PreserveBoardFlags);
            }
        }

        buffer[CommitByteIndex] = (byte)(config.PersistToFlash ? 1 : 0);
    }

    /// <summary>Brightness percentage to the board's 0..10 step. Any non-zero percentage stays lit.</summary>
    public static byte BrightnessStep(int percent)
    {
        int pct = Math.Clamp(percent, 0, 100);
        if (pct == 0) return 0;
        return (byte)Math.Max(1, (int)Math.Round(pct / 10.0, MidpointRounding.AwayFromZero));
    }

    public static void WriteZoneRecord(byte[] buffer, ZoneDescriptor desc, ZoneConfig cfg, bool preserveBoardFlags = false)
    {
        if (desc.HasLedCountPrefix && !preserveBoardFlags) buffer[desc.Offset] = LedCountDefault;

        int p = desc.Offset + (desc.HasLedCountPrefix ? 1 : 0);
        var (r, g, b) = ParseHexColor(cfg.ColorHex);
        byte speed = (byte)Math.Clamp(cfg.Speed, 0, 2);
        // The 2-bit speed field is not monotonic on this board: user-tested order is 0 < 1 < 3 < 2 (slowest to fastest).
        // "Fast" uses 3 so the fans are a little slower and closer to the RAM/GPU effects.
        if (speed == 2) speed = 3;
        byte level = (byte)((BrightnessStep(cfg.Brightness) << 2) | (speed & 0x03));
        bool dragon = desc.Offset == DragonOffset;

        buffer[p + 0] = (byte)cfg.Mode;
        buffer[p + 1] = r;
        buffer[p + 2] = g;
        buffer[p + 3] = b;
        buffer[p + 4] = dragon ? (byte)(0x80 | level) : level;
        buffer[p + 5] = r;
        buffer[p + 6] = g;
        buffer[p + 7] = b;

        if (preserveBoardFlags) return; // LED count and flag bytes stay exactly as the board reported them

        if (dragon)
        {
            buffer[p + 8] = 0x91;
            buffer[p + 9] = 0x00;
        }
        else if (desc.HasLedCountPrefix)
        {
            buffer[p + 8] = 0x80;
            buffer[p + 9] = 0x00;
        }
        else if (buffer[p + 8] == 0x00)
        {
            buffer[p + 8] = 0x80;
        }
    }

    public static (byte R, byte G, byte B) ParseHexColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return (0x63, 0x66, 0xF1);
        string clean = hex.Trim().TrimStart('#');
        if (clean.Length == 6 &&
            byte.TryParse(clean[0..2], System.Globalization.NumberStyles.HexNumber, null, out byte r) &&
            byte.TryParse(clean[2..4], System.Globalization.NumberStyles.HexNumber, null, out byte g) &&
            byte.TryParse(clean[4..6], System.Globalization.NumberStyles.HexNumber, null, out byte b))
        {
            return (r, g, b);
        }
        return (0x63, 0x66, 0xF1);
    }
}
