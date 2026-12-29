using System.IO;
using System.Text;
using MysticLite.Models;
using MysticLite.Services;

namespace MysticLite.Smbus;

/// <summary>
/// G.Skill Trident Z RGB (ENE controller) lighting over SMBus via PawnIO. Register map from OpenRGB's ENESMBusController.
/// Only touches the ENE LED registers (never SPD / EEPROM addresses). A failed write stops that controller immediately.
/// </summary>
public static class RamLighting
{
    private static readonly byte[] CandidateAddresses =
        [0x77, 0x70, 0x71, 0x72, 0x73, 0x74, 0x75, 0x76, 0x4F, 0x66, 0x67, 0x39, 0x3A, 0x3B, 0x3C, 0x3D];

    private const byte HyperXAddress = 0x27;

    private const ushort RegDeviceName = 0x1000;
    private const ushort RegConfigLedCount = 0x1C02;
    private const ushort RegDirect = 0x8020;
    private const ushort RegMode = 0x8021;
    private const ushort RegSpeed = 0x8022;
    private const ushort RegDirection = 0x8023;
    private const ushort RegApply = 0x80A0;
    private const byte ApplyValue = 0x01;
    private const byte SaveValue = 0xAA;

    public static bool Apply(AppConfig config, out string? error)
    {
        error = null;
        if (!config.Zones.TryGetValue(ZoneId.Ram, out ZoneConfig? zone)) return true;
        if (config.SyncAllZones) zone = config.Zones[ZoneId.Onboard];
        return ApplyZone(zone, config.PersistToFlash, mutexTimeout: null, out error);
    }

    /// <summary>Turns the RAM LEDs off without touching flash or config (used before S3 sleep).</summary>
    public static bool TurnOff(out string? error, TimeSpan? mutexTimeout = null)
    {
        var off = new ZoneConfig { Mode = LightingMode.Off, ColorHex = "#000000", Brightness = 0, Speed = 0 };
        return ApplyZone(off, save: false, mutexTimeout ?? TimeSpan.FromMilliseconds(500), out error);
    }

    private sealed record EneTarget(byte Address, ushort EffectReg, int LedCount);
    private sealed record CachedRamHardware(List<EneTarget> EneTargets, bool HasHyperX);

    private static CachedRamHardware? _cachedHardware;

    /// <summary>Clears cached SMBus RAM discovery so the next apply re-probes the bus.</summary>
    public static void InvalidateCache() => _cachedHardware = null;

    private static bool ApplyZone(ZoneConfig zone, bool save, TimeSpan? mutexTimeout, out string? error)
    {
        error = null;
        string modulesDir = Path.Combine(AppContext.BaseDirectory, "Modules");
        if (!Directory.Exists(modulesDir))
        {
            error = $"SMBus modules directory not found: {modulesDir}";
            AppLog.Warn("ram", error);
            return false;
        }

        try
        {
            using PawnIoSmbus smbus = PawnIoSmbus.OpenAny(modulesDir, out _, mutexTimeout);
            CachedRamHardware hw = _cachedHardware ?? ProbeHardware(smbus);
            if (hw.EneTargets.Count == 0 && !hw.HasHyperX)
            {
                error = "No supported RAM RGB controller found (ENE or HyperX 0x27).";
                AppLog.Warn("ram", error);
                return false;
            }

            foreach (EneTarget target in hw.EneTargets)
                WriteEne(smbus, target, zone, save);

            if (hw.EneTargets.Count == 0 && hw.HasHyperX)
                ApplyToHyperX(smbus, HyperXAddress, zone);

            _cachedHardware = hw;
            return true;
        }
        catch (Exception ex)
        {
            _cachedHardware = null;
            error = ex.Message.Contains("0x80070005")
                ? "RAM lighting needs administrator rights (PawnIO)."
                : ex.Message;
            AppLog.Warn("ram", ex);
            return false;
        }
    }

    private static CachedRamHardware ProbeHardware(PawnIoSmbus smbus)
    {
        var ene = new List<EneTarget>();
        foreach (byte addr in CandidateAddresses)
        {
            if (smbus.ReceiveByte(addr) is null || !smbus.LooksLikeEne(addr)) continue;
            var name = new StringBuilder();
            for (ushort i = 0; i < 16; i++)
            {
                byte c = smbus.EneRead(addr, (ushort)(RegDeviceName + i)) ?? 0;
                if (c == 0) break;
                name.Append((char)c);
            }

            if (EneEncoding.EffectRegister(name.ToString()) is not ushort effectReg)
            {
                AppLog.Warn("ram", $"0x{addr:X2}: unsupported ENE device '{name}', skipped.");
                continue;
            }

            int ledCount = Math.Clamp((int)(smbus.EneRead(addr, RegConfigLedCount) ?? 0), 1, 10);
            ene.Add(new EneTarget(addr, effectReg, ledCount));
        }

        bool hasHyperX = ene.Count == 0 && smbus.ReceiveByte(HyperXAddress) is not null;
        return new CachedRamHardware(ene, hasHyperX);
    }

    private static void WriteEne(PawnIoSmbus smbus, EneTarget target, ZoneConfig cfg, bool save)
    {
        var (r, b, g) = EneEncoding.ScaledColor(cfg.ColorHex, cfg.Brightness);

        // Any failed write throws SmbusException and aborts, so a half-written colour is never "applied".
        smbus.EneWrite(target.Address, RegDirect, 0x00);
        for (int led = 0; led < target.LedCount; led++)
        {
            smbus.EneWrite(target.Address, (ushort)(target.EffectReg + led * 3 + 0), r);
            smbus.EneWrite(target.Address, (ushort)(target.EffectReg + led * 3 + 1), b);
            smbus.EneWrite(target.Address, (ushort)(target.EffectReg + led * 3 + 2), g);
        }
        smbus.EneWrite(target.Address, RegMode, EneEncoding.Mode(cfg.Mode));
        smbus.EneWrite(target.Address, RegSpeed, EneEncoding.Speed(cfg.Speed));
        smbus.EneWrite(target.Address, RegDirection, 0x00);
        smbus.EneWrite(target.Address, RegApply, ApplyValue);
        if (save) smbus.EneWrite(target.Address, RegApply, SaveValue);
    }

    private static void ApplyToHyperX(PawnIoSmbus smbus, byte addr, ZoneConfig cfg)
    {
        var (modeReg, modeVal) = HyperXEncoding.ModeCommand(cfg.Mode);
        ushort timer = HyperXEncoding.SpeedTimer(cfg.Speed);
        var (r, g, b, bri) = HyperXEncoding.EffectColor(cfg);

        // OpenRGB HyperXDRAMController (0x27) uses two separate 0xE1 transactions:
        // 1) SetMode
        smbus.WriteByteData(addr, HyperXEncoding.RegApply, HyperXEncoding.ApplyBegin);
        smbus.WriteByteData(addr, modeReg, modeVal);

        if (cfg.Mode == LightingMode.Rainbow)
        {
            smbus.WriteByteData(addr, HyperXEncoding.RegTimerMsb, (byte)(timer >> 8));
            smbus.WriteByteData(addr, HyperXEncoding.RegTimerLsb, (byte)(timer & 0xFF));
        }
        else if (cfg.Mode == LightingMode.Breathing)
        {
            smbus.WriteByteData(addr, HyperXEncoding.RegFadeInMsb, (byte)(timer >> 8));
            smbus.WriteByteData(addr, HyperXEncoding.RegFadeInLsb, (byte)(timer & 0xFF));
            smbus.WriteByteData(addr, HyperXEncoding.RegFadeOutMsb, (byte)(timer >> 8));
            smbus.WriteByteData(addr, HyperXEncoding.RegFadeOutLsb, (byte)(timer & 0xFF));
            smbus.WriteByteData(addr, HyperXEncoding.RegOffTimeMsb, 0x00);
            smbus.WriteByteData(addr, HyperXEncoding.RegOffTimeLsb, 0x00);
        }

        smbus.WriteByteData(addr, HyperXEncoding.RegApply, HyperXEncoding.ApplyCommit1);
        smbus.WriteByteData(addr, HyperXEncoding.RegApply, HyperXEncoding.ApplyCommit2);

        // Give the MCU time to commit SetMode before starting the SetEffectColor transaction.
        Thread.Sleep(20);

        // 2) SetEffectColor (only for modes that use a custom color — not Rainbow).
        // For Rainbow, still write RegEffectBrightness (0xDD) so coming from Off (0) doesn't leave Rainbow dark.
        if (cfg.Mode != LightingMode.Rainbow)
        {
            smbus.WriteByteData(addr, HyperXEncoding.RegApply, HyperXEncoding.ApplyBegin);
            smbus.WriteByteData(addr, HyperXEncoding.RegEffectRed, r);
            smbus.WriteByteData(addr, HyperXEncoding.RegEffectGreen, g);
            smbus.WriteByteData(addr, HyperXEncoding.RegEffectBlue, b);
            smbus.WriteByteData(addr, HyperXEncoding.RegEffectBrightness, bri);
            smbus.WriteByteData(addr, HyperXEncoding.RegApply, HyperXEncoding.ApplyCommit1);
            smbus.WriteByteData(addr, HyperXEncoding.RegApply, HyperXEncoding.ApplyCommit2);
        }
        else
        {
            smbus.WriteByteData(addr, HyperXEncoding.RegApply, HyperXEncoding.ApplyBegin);
            smbus.WriteByteData(addr, HyperXEncoding.RegEffectBrightness, bri);
            smbus.WriteByteData(addr, HyperXEncoding.RegApply, HyperXEncoding.ApplyCommit1);
            smbus.WriteByteData(addr, HyperXEncoding.RegApply, HyperXEncoding.ApplyCommit2);
        }

        AppLog.Info("ram", $"HyperX 0x{addr:X2}: applied reg=0x{modeReg:X2} mode=0x{modeVal:X2} rgb=({r},{g},{b}) bri={bri}% timer={timer}");
    }
}
