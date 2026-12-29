using MysticLite.Models;
using Xunit;

namespace MysticLite.Tests;

public class ApplyStateTrackerTests
{
    private static AppConfig MakeConfig(bool syncAll = false)
    {
        var c = new AppConfig { SyncAllZones = syncAll };
        c.Normalize();
        return c;
    }

    [Fact]
    public void FirstApply_TargetsAllBuses()
    {
        var tracker = new ApplyStateTracker();
        var cfg = MakeConfig();

        Assert.Equal(ApplyTargets.All, tracker.ComputeTargets(cfg, forceAll: false));
    }

    [Fact]
    public void UnchangedConfig_SkipsAllBuses_UnlessForced()
    {
        var tracker = new ApplyStateTracker();
        var cfg = MakeConfig();
        tracker.RecordApplied(cfg, boardOk: true, ramOk: true, gpuOk: true);

        Assert.Equal(new ApplyTargets(false, false, false), tracker.ComputeTargets(cfg, forceAll: false));
        Assert.Equal(ApplyTargets.All, tracker.ComputeTargets(cfg, forceAll: true));
    }

    [Fact]
    public void SingleZoneEdits_OnlyTargetAffectedBus()
    {
        var tracker = new ApplyStateTracker();
        var cfg = MakeConfig(syncAll: false);
        tracker.RecordApplied(cfg, boardOk: true, ramOk: true, gpuOk: true);

        // Fan zone change -> Board only
        cfg.Zones[ZoneId.JArgb1].ColorHex = "#FF0000";
        Assert.Equal(new ApplyTargets(true, false, false), tracker.ComputeTargets(cfg, forceAll: false));
        tracker.RecordApplied(cfg, boardOk: true, ramOk: false, gpuOk: false);

        // RAM zone change -> RAM only
        cfg.Zones[ZoneId.Ram].ColorHex = "#00FF00";
        Assert.Equal(new ApplyTargets(false, true, false), tracker.ComputeTargets(cfg, forceAll: false));
        tracker.RecordApplied(cfg, boardOk: false, ramOk: true, gpuOk: false);

        // GPU zone change -> GPU only
        cfg.Zones[ZoneId.Gpu].ColorHex = "#0000FF";
        Assert.Equal(new ApplyTargets(false, false, true), tracker.ComputeTargets(cfg, forceAll: false));
    }

    [Fact]
    public void SyncAllZones_ChangeTargetsAllBuses()
    {
        var tracker = new ApplyStateTracker();
        var cfg = MakeConfig(syncAll: true);
        tracker.RecordApplied(cfg, boardOk: true, ramOk: true, gpuOk: true);

        cfg.Zones[ZoneId.Onboard].ColorHex = "#123456";
        Assert.Equal(ApplyTargets.All, tracker.ComputeTargets(cfg, forceAll: false));
    }

    [Fact]
    public void FailedBus_IsRetriedOnNextApply()
    {
        var tracker = new ApplyStateTracker();
        var cfg = MakeConfig(syncAll: true);
        // Board succeeded, RAM failed, GPU skipped
        tracker.RecordApplied(cfg, boardOk: true, ramOk: false, gpuOk: false);

        Assert.Equal(new ApplyTargets(false, true, true), tracker.ComputeTargets(cfg, forceAll: false));
    }

    [Fact]
    public void Invalidate_ForcesAllBusesAgain()
    {
        var tracker = new ApplyStateTracker();
        var cfg = MakeConfig();
        tracker.RecordApplied(cfg, boardOk: true, ramOk: true, gpuOk: true);

        tracker.Invalidate();
        Assert.Equal(ApplyTargets.All, tracker.ComputeTargets(cfg, forceAll: false));
    }
}
