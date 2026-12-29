namespace MysticLite.Models;

/// <summary>Which hardware buses need to be written on an apply pass.</summary>
public readonly record struct ApplyTargets(bool Board, bool Ram, bool Gpu)
{
    public static ApplyTargets All => new(true, true, true);
    public bool Any => Board || Ram || Gpu;
}

/// <summary>Value-comparable snapshot of a single zone's effective output.</summary>
public readonly record struct ZoneSnapshot(LightingMode Mode, string ColorHex, int Brightness, int Speed)
{
    public static ZoneSnapshot From(ZoneConfig z) =>
        new(z.Mode, z.ColorHex.ToUpperInvariant(), z.Brightness, z.Speed);
}

/// <summary>
/// Tracks the last-applied effective state per bus (Board, RAM, GPU) so live edits to a single zone
/// do not rewrite unrelated buses (avoiding unnecessary SMBus scans and 200 ms GPU I2C sleeps).
/// </summary>
public sealed class ApplyStateTracker
{
    private (bool Flash, ZoneSnapshot Onboard, ZoneSnapshot JArgb1, ZoneSnapshot JArgb2, ZoneSnapshot JArgb3, ZoneSnapshot Jrgb1)? _lastBoard;
    private (bool Flash, ZoneSnapshot Ram)? _lastRam;
    private ZoneSnapshot? _lastGpu;

    public ApplyTargets ComputeTargets(AppConfig config, bool forceAll)
    {
        if (forceAll) return ApplyTargets.All;

        var board = BoardKey(config);
        var ram = RamKey(config);
        var gpu = GpuKey(config);

        return new ApplyTargets(
            Board: _lastBoard != board,
            Ram: _lastRam != ram,
            Gpu: _lastGpu != gpu);
    }

    public void RecordApplied(AppConfig config, bool boardOk, bool ramOk, bool gpuOk)
    {
        if (boardOk) _lastBoard = BoardKey(config);
        if (ramOk) _lastRam = RamKey(config);
        if (gpuOk) _lastGpu = GpuKey(config);
    }

    public void Invalidate()
    {
        _lastBoard = null;
        _lastRam = null;
        _lastGpu = null;
    }

    private static ZoneSnapshot Effective(AppConfig config, ZoneId zone)
    {
        ZoneConfig z = config.SyncAllZones
            ? config.Zones[ZoneId.Onboard]
            : config.Zones.TryGetValue(zone, out ZoneConfig? found) ? found : config.Zones[ZoneId.Onboard];
        return ZoneSnapshot.From(z);
    }

    private static (bool, ZoneSnapshot, ZoneSnapshot, ZoneSnapshot, ZoneSnapshot, ZoneSnapshot) BoardKey(AppConfig c) =>
        (c.PersistToFlash,
         Effective(c, ZoneId.Onboard),
         Effective(c, ZoneId.JArgb1),
         Effective(c, ZoneId.JArgb2),
         Effective(c, ZoneId.JArgb3),
         Effective(c, ZoneId.Jrgb1));

    private static (bool, ZoneSnapshot) RamKey(AppConfig c) =>
        (c.PersistToFlash, Effective(c, ZoneId.Ram));

    private static ZoneSnapshot GpuKey(AppConfig c) =>
        Effective(c, ZoneId.Gpu);
}
