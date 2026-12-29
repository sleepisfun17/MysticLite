using MysticLite.Models;
using MysticLite.Services;

namespace MysticLite.Gpu;

/// <summary>Applies a zone to the PowerColor Red Devil GPU over AMD ADL I2C. Silent no-op when no such card is present.</summary>
public static class GpuLighting
{
    private static int _adapterIndex = -1;
    private static bool _checked;

    /// <summary>True if the Red Devil controller answers with its magic ID. Cached after the first positive or negative check.</summary>
    public static bool IsPresent()
    {
        if (_checked) return _adapterIndex >= 0;
        try
        {
            using AdlI2c? adl = AdlI2c.Open(out _);
            if (adl is null)
            {
                _checked = true;
                _adapterIndex = -1;
                return false;
            }
            return FindAdapter(adl) >= 0;
        }
        catch { return false; }
    }

    private static int FindAdapter(AdlI2c adl)
    {
        if (_checked) return _adapterIndex;
        foreach (var a in adl.GetAdapters())
        {
            if (!a.Pnp.Contains("VEN_1002", StringComparison.OrdinalIgnoreCase)) continue;
            if (a.SubsystemVendor != 0x148C) continue; // PowerColor only
            var d = new byte[3];
            if (adl.ReadBlock(a.Index, RedDevilEncoding.I2cAddress, RedDevilEncoding.RegMagic, d) == 0 && RedDevilEncoding.IsMagic(d))
            {
                _adapterIndex = a.Index;
                _checked = true;
                return _adapterIndex;
            }
            Thread.Sleep(50);
        }
        _checked = true;
        _adapterIndex = -1;
        return -1;
    }

    public static bool Apply(AppConfig config, out string? error)
    {
        error = null;
        if (!config.Zones.TryGetValue(ZoneId.Gpu, out ZoneConfig? zone)) return true;
        if (config.SyncAllZones) zone = config.Zones[ZoneId.Onboard];
        try
        {
            using AdlI2c? adl = AdlI2c.Open(out string? openError);
            if (adl is null) return true; // no AMD driver: nothing to do
            int index = FindAdapter(adl);
            if (index < 0) return true;   // no Red Devil

            var (mode, bri, speed) = RedDevilEncoding.ModeBytes(zone);
            // Same order as OpenRGB: sync off, mode, then colour (both colour registers).
            Write(adl, index, RedDevilEncoding.RegSync, 0, 0, 0);
            Write(adl, index, RedDevilEncoding.RegMode, mode, bri, speed);
            if (RedDevilEncoding.UsesColor(zone))
            {
                var (r, g, b) = RedDevilEncoding.Color(zone);
                Write(adl, index, RedDevilEncoding.RegRgb1, r, g, b);
                Write(adl, index, RedDevilEncoding.RegRgb2, r, g, b);
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            _checked = false; // re-detect next time
            AppLog.Warn("gpu", ex);
            return false;
        }
    }

    private static void Write(AdlI2c adl, int index, byte reg, byte a, byte b, byte c)
    {
        int rc = adl.WriteBlock(index, RedDevilEncoding.I2cAddress, reg, new[] { a, b, c });
        if (rc != 0) throw new InvalidOperationException($"GPU I2C write reg 0x{reg:X2} failed (ADL {rc}).");
        Thread.Sleep(50);
    }
}
