using MysticLite.Models;

namespace MysticLite.Hid;

/// <summary>
/// Pure packet encoding for ASRock Polychrome USB controllers (VID 0x26CE, PID 0x01A2).
/// Matches OpenRGB's ASRockPolychromeUSBController 65-byte HID report layout.
/// </summary>
public static class AsrockPolychromeEncoder
{
    public const int ReportLength = 65;

    // ASRock Polychrome USB channel indices (from OpenRGB ASRockPolychromeUSBController.h)
    public const byte ChannelRgb1 = 0x00;
    public const byte ChannelRgb2 = 0x01;
    public const byte ChannelArgb1 = 0x02;
    public const byte ChannelArgb2 = 0x03;
    public const byte ChannelOnboard = 0x04; // PCH
    public const byte ChannelIoCover = 0x05;
    public const byte ChannelPcb = 0x06;
    public const byte ChannelAudio = 0x07;
    public const byte ChannelAll = 0xFF;

    // Commands
    private const byte CmdSetMode = 0x10;
    private const byte CmdSave = 0x13;

    // Modes (from OpenRGB ASRockPolychromeUSBController.h)
    public static byte Mode(LightingMode mode) => mode switch
    {
        LightingMode.Off => 0x00,
        LightingMode.Steady => 0x01,
        LightingMode.Breathing => 0x02,
        LightingMode.Rainbow => 0x0E, // POLYCHROME_USB_MODE_RAINBOW (0x0B was Scan)
        _ => 0x01
    };

    /// <summary>Maps config speed 0=slow..2=fast to Polychrome speed byte (0x80 seen as default in live dump).</summary>
    public static byte Speed(int speed) => (byte)(speed switch { <= 0 => 0xC0, 1 => 0x80, _ => 0x40 });

    /// <summary>Scales RGB by brightness 0-100%.</summary>
    public static (byte R, byte G, byte B) ScaledColor(string? hex, int brightnessPercent)
    {
        var (r, g, b) = ReportEncoder.ParseHexColor(hex);
        double scale = Math.Clamp(brightnessPercent, 0, 100) / 100.0;
        return ((byte)Math.Round(r * scale, MidpointRounding.AwayFromZero),
                (byte)Math.Round(g * scale, MidpointRounding.AwayFromZero),
                (byte)Math.Round(b * scale, MidpointRounding.AwayFromZero));
    }

    public static byte[] BuildSetModePacket(byte channel, ZoneConfig cfg)
    {
        byte[] buf = new byte[ReportLength];
        var (r, g, b) = ScaledColor(cfg.ColorHex, cfg.Brightness);

        buf[0] = 0x00; // Report ID
        buf[1] = CmdSetMode;
        buf[2] = 0x00;
        buf[3] = channel;
        buf[4] = Mode(cfg.Mode);
        buf[5] = r;
        buf[6] = g;
        buf[7] = b;
        buf[8] = Speed(cfg.Speed);
        buf[9] = 0xFF; // Brightness max (color is pre-scaled)
        return buf;
    }

    public static byte[] BuildSavePacket()
    {
        byte[] buf = new byte[ReportLength];
        buf[0] = 0x00;
        buf[1] = CmdSave;
        return buf;
    }
}
