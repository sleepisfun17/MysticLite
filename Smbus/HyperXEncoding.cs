using MysticLite.Hid;
using MysticLite.Models;

namespace MysticLite.Smbus;

/// <summary>
/// Pure register/value mapping for HyperX / Kingston Fury RGB DRAM controllers (SMBus 0x27).
/// Matches OpenRGB's HyperXDRAMController.h / .cpp exactly.
/// </summary>
public static class HyperXEncoding
{
    public const byte Address = 0x27;

    // Registers
    public const byte RegTimerMsb = 0xD1;
    public const byte RegTimerLsb = 0xD2;
    public const byte RegFadeInMsb = 0xD7;
    public const byte RegFadeInLsb = 0xD8;
    public const byte RegFadeOutMsb = 0xD9;
    public const byte RegFadeOutLsb = 0xDA;
    public const byte RegOffTimeMsb = 0xDB;
    public const byte RegOffTimeLsb = 0xDC;
    public const byte RegEffectBrightness = 0xDD;
    public const byte RegApply = 0xE1;
    public const byte RegModeRandom = 0xE3;
    public const byte RegModeCustom = 0xE4;
    public const byte RegEffectRed = 0xEC;
    public const byte RegEffectGreen = 0xED;
    public const byte RegEffectBlue = 0xEE;

    // Mode values
    public const byte Mode1Rainbow = 0x05;
    public const byte Mode2Breathing = 0x03;
    public const byte Mode2Static = 0x09;

    // Apply sequence values
    public const byte ApplyBegin = 0x01;
    public const byte ApplyCommit1 = 0x02;
    public const byte ApplyCommit2 = 0x03;

    /// <summary>Returns (modeRegister, modeValue) for the requested lighting mode. Off uses Static with 0 brightness/RGB.</summary>
    public static (byte Register, byte Value) ModeCommand(LightingMode mode) => mode switch
    {
        LightingMode.Rainbow => (RegModeRandom, Mode1Rainbow),
        LightingMode.Breathing => (RegModeCustom, Mode2Breathing),
        LightingMode.Off => (RegModeCustom, Mode2Static),
        _ => (RegModeCustom, Mode2Static)
    };

    /// <summary>Maps config speed 0=slow..2=fast to OpenRGB's 16-bit timer value (lower = faster).</summary>
    public static ushort SpeedTimer(int speed) => speed switch
    {
        <= 0 => 0x07D0, // 2000 (slow)
        1 => 0x03E8,    // 1000 (medium)
        _ => 0x0064     // 100  (fast)
    };

    public static (byte R, byte G, byte B, byte Brightness) EffectColor(ZoneConfig cfg)
    {
        if (cfg.Mode == LightingMode.Off || cfg.Brightness <= 0)
            return (0, 0, 0, 0);

        // Like OpenRGB, effects always run at full effect-brightness (0x64): breathing needs the whole range to be visible.
        // The user brightness dims the colour itself instead.
        var (r, g, b) = ReportEncoder.ParseHexColor(cfg.ColorHex);
        double scale = Math.Clamp(cfg.Brightness, 0, 100) / 100.0;
        byte S(byte v) => (byte)Math.Round(v * scale, MidpointRounding.AwayFromZero);
        return (S(r), S(g), S(b), 100);
    }
}
