using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MysticLite.Hid;
using MysticLite.Models;

namespace MysticLite.Services;

public sealed record HardwareInfo(MsiBoard? MsiBoard, bool IsAsrock, bool HasGpu)
{
    public string ShortName => IsAsrock ? "B550 Steel Legend" : (MsiBoard ?? MsiBoard.Z790Edge).ShortName;
    public string DisplayName => IsAsrock ? "ASRock B550 Steel Legend (Polychrome USB)" : (MsiBoard ?? MsiBoard.Z790Edge).DisplayName;
    public bool HasRamLighting => IsAsrock || (MsiBoard?.HasRamLighting ?? true);
}

public enum StatusKind { Info, Ok, Error }

/// <summary>
/// Resident tray/hardware host. Owns the tray icon, WakeWatcher, hardware locking, apply debouncing,
/// and config persistence. MainWindow is created lazily only when opened, so --tray mode never allocates
/// the WPF visual tree or GPU surfaces.
/// </summary>
public sealed class AppHost : IDisposable
{
    public AppConfig Config { get; }
    public HardwareInfo Hardware { get; private set; } = new(null, false, false);
    public bool HardwareReady { get; private set; }
    public UpdateRelease? AvailableUpdate { get; private set; }
    public bool IsUpdating { get; private set; }

    public event Action? ConfigChanged;
    public event Action<string, StatusKind>? StatusChanged;
    public event Action<bool>? ExplicitApplyBusyChanged;
    public event Action<HardwareInfo>? HardwareDetected;
    public event Action<UpdateRelease?>? UpdateAvailableChanged;

    private readonly Dispatcher _dispatcher;
    private readonly Win32TrayIcon _trayIcon;
    private readonly WakeWatcher _wakeWatcher = new();
    private readonly SemaphoreSlim _hardwareLock = new(1, 1);
    private readonly ApplyStateTracker _applyTracker = new();
    private readonly DispatcherTimer _debounce;
    private readonly DispatcherTimer _configSaveTimer;
    private readonly DispatcherTimer _wakeTimer;

    private MainWindow? _window;
    private ContextMenu? _trayMenu;
    private Dictionary<ZoneId, LightingMode>? _modesBeforeOff;
    private (byte R, byte G, byte B, bool Off)? _lastIconKey;
    private int _generation;
    private int _wakeRetriesLeft;
    private bool _configDirty;
    private bool _isExiting;

    public AppHost(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        Config = ConfigService.Load();

        _debounce = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = TimeSpan.FromMilliseconds(180) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); _ = ApplyAsync(explicitApply: false); };

        _configSaveTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        _configSaveTimer.Tick += (_, _) => { _configSaveTimer.Stop(); FlushConfigSave(); };

        _wakeTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = TimeSpan.FromSeconds(3) };
        _wakeTimer.Tick += async (_, _) => await WakeReapplyTick();

        var (r, g, b, off) = CurrentIconSpec();
        _lastIconKey = (r, g, b, off);
        _trayIcon = new Win32TrayIcon(TrayIconFactory.CreateHandle(r, g, b, off), BuildTooltip());
        _trayIcon.DoubleClick += ShowWindow;
        _trayIcon.RightClick += ShowTrayMenu;

        _wakeWatcher.Suspend += OnSystemSuspend;
        _wakeWatcher.Dark += OnDark;
        _wakeWatcher.Wake += reason => _dispatcher.BeginInvoke(() => ScheduleWakeReapply(reason));
        _wakeWatcher.Start();

        StartShowListener();
        AppLog.Info("start", $"MysticLite started ({(Program.StartInTray ? "tray" : "window")} mode), config {ConfigService.ConfigPath}");
        _ = Task.Run(RgbConflicts.LogAtStartup);
        _ = DetectHardwareAsync();
        _ = AutoCheckForUpdatesAsync();

        if (Program.StartInTray)
        {
            _dispatcher.BeginInvoke(async () =>
            {
                if (DarkReason is { } dark) await Task.Run(() => TurnLightsOff(dark));
                else await ApplyAsync(explicitApply: false, trigger: "start", forceAll: true);
            });
        }
    }

    private async Task DetectHardwareAsync()
    {
        HardwareInfo info = await Task.Run(() =>
        {
            MsiBoard? msi = MysticLightHid.DetectBoard();
            bool isAsrock = msi is null && AsrockPolychromeUsbController.IsPresent();
            bool hasGpu = Gpu.GpuLighting.IsPresent();
            return new HardwareInfo(msi, isAsrock, hasGpu);
        });

        _ = _dispatcher.BeginInvoke(() =>
        {
            Hardware = info;
            HardwareReady = true;
            _trayIcon.SetTooltip(BuildTooltip());
            HardwareDetected?.Invoke(info);
        });
    }

    public void ShowWindow()
    {
        if (_isExiting) return;
        if (_window is null)
        {
            _window = new MainWindow(this);
            Application.Current.MainWindow = _window;
        }
        _window.Show();
        _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    public void ShowTrayHintOnce()
    {
        if (Config.TrayHintShown) return;
        Config.TrayHintShown = true;
        PersistConfigQuietly();
        _trayIcon.ShowBalloon("MysticLite is still running",
            "Right-click the tray icon for quick colours. Double-click it to open the window. Exit is in the tray menu.");
    }

    public void RestartDebounce()
    {
        _debounce.Stop();
        _debounce.Start();
    }

    public void CancelDebounce() => _debounce.Stop();

    public void ScheduleConfigSave()
    {
        _configDirty = true;
        _configSaveTimer.Stop();
        _configSaveTimer.Start();
    }

    public void PersistConfigQuietly()
    {
        _configDirty = false;
        _configSaveTimer.Stop();
        try { ConfigService.Save(Config); }
        catch (Exception ex) { AppLog.Warn("config", ex); StatusChanged?.Invoke("Saving config.json failed: " + ex.Message, StatusKind.Error); }
    }

    private void FlushConfigSave()
    {
        if (!_configDirty) return;
        PersistConfigQuietly();
    }

    public void UpdateTrayIcon()
    {
        var spec = CurrentIconSpec();
        if (_lastIconKey != spec)
        {
            _lastIconKey = spec;
            _trayIcon.SetIcon(TrayIconFactory.CreateHandle(spec.R, spec.G, spec.B, spec.Off));
        }
        _trayIcon.SetTooltip(BuildTooltip());
    }

    private (byte R, byte G, byte B, bool Off) CurrentIconSpec()
    {
        ZoneConfig zc = Config.Zones[ZoneId.Onboard];
        ColorMath.TryParse(zc.ColorHex, out byte r, out byte g, out byte b);
        bool off = zc.Mode == LightingMode.Off || zc.Brightness == 0;
        return (r, g, b, off);
    }

    private string BuildTooltip()
    {
        string label = Config.ActiveProfile is { } p ? $"MysticLite - {p}" : $"MysticLite ({Hardware.ShortName})";
        return label.Length <= 63 ? label : label[..63];
    }

    /// <param name="trigger">Why this apply runs ("live", "manual", "start", "wake"); logged so a few days of use can be reviewed.</param>
    public async Task<bool> ApplyAsync(bool explicitApply, string? trigger = null, bool forceAll = false)
    {
        trigger ??= explicitApply ? "manual" : "live";
        bool success = false;
        UpdateTrayIcon();

        try
        {
            AppConfig snapshot = Config.Clone();
            // Live preview never writes flash (wear); only an explicit apply honours the persist option.
            if (!explicitApply) snapshot.PersistToFlash = false;
            int generation = ++_generation;

            if (explicitApply) ExplicitApplyBusyChanged?.Invoke(true);
            var minBusy = explicitApply ? Task.Delay(400) : Task.CompletedTask;

            await _hardwareLock.WaitAsync();
            (bool ok, string? error, bool board, bool ram, bool gpu, ApplyTargets targets) result;
            try
            {
                if (!explicitApply && generation != _generation) return true; // superseded by a newer change

                ApplyTargets targets = _applyTracker.ComputeTargets(snapshot, forceAll || explicitApply);
                if (!targets.Any)
                {
                    result = (true, null, false, false, false, targets);
                }
                else
                {
                    result = await Task.Run(() =>
                    {
                        bool ok = MysticLightHid.ApplyConfig(snapshot, targets, out string? err, out bool b, out bool r, out bool g);
                        return (ok, err, b, r, g, targets);
                    });

                    if (result.ok)
                        _applyTracker.RecordApplied(snapshot, targets.Board, targets.Ram, targets.Gpu);
                    else
                        _applyTracker.RecordApplied(snapshot, result.board, result.ram, result.gpu);
                }
            }
            finally
            {
                _hardwareLock.Release();
            }

            await minBusy;
            if (result.ok)
            {
                if (trigger != "live") AppLog.Info("apply", $"{trigger}: ok (flash={snapshot.PersistToFlash})");
                if (explicitApply)
                {
                    PersistConfigQuietly();
                }
                else
                {
                    ScheduleConfigSave();
                }
                string time = DateTime.Now.ToString("HH:mm");
                StatusChanged?.Invoke(explicitApply && snapshot.PersistToFlash ? $"Saved to board memory · {time}" : $"Live · saved {time}", StatusKind.Ok);
                success = true;
            }
            else
            {
                AppLog.Warn("apply", $"{trigger}: failed (board applied={result.board}): {result.error}");
                if (result.board) ScheduleConfigSave();
                StatusChanged?.Invoke(result.error ?? "Failed to apply.", StatusKind.Error);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("apply", ex);
            StatusChanged?.Invoke("Apply failed: " + ex.Message, StatusKind.Error);
        }
        finally
        {
            if (explicitApply) ExplicitApplyBusyChanged?.Invoke(false);
        }
        return success;
    }

    // ---- Re-apply after sleep / unlock --------------------------------------------------

    private string? DarkReason => Config.OffOnLock && Config.ReapplyOnWake ? _wakeWatcher.Presence.DarkReason : null;

    private void OnSystemSuspend()
    {
        if (!Config.ReapplyOnWake || !Hardware.HasRamLighting) return;
        _dispatcher.BeginInvoke(() => { _debounce.Stop(); _wakeTimer.Stop(); });

        if (!_hardwareLock.Wait(TimeSpan.FromMilliseconds(500)))
        {
            AppLog.Warn("sleep", "RAM turn-off skipped: hardware busy");
            return;
        }
        try
        {
            _applyTracker.Invalidate();
            if (Smbus.RamLighting.TurnOff(out string? error, TimeSpan.FromMilliseconds(500)))
                AppLog.Info("sleep", "RAM turned off before sleep");
            else
                AppLog.Warn("sleep", $"RAM turn-off failed: {error}");
        }
        finally
        {
            _hardwareLock.Release();
        }
    }

    private void OnDark(string reason)
    {
        if (!Config.OffOnLock || !Config.ReapplyOnWake) return;
        _dispatcher.BeginInvoke(() => { _debounce.Stop(); _wakeTimer.Stop(); _generation++; });
        TurnLightsOff(reason);
    }

    private bool TurnLightsOff(string reason)
    {
        if (!_hardwareLock.Wait(TimeSpan.FromSeconds(2)))
        {
            AppLog.Warn("dark", $"{reason}: turn-off skipped: hardware busy");
            return false;
        }
        try
        {
            _applyTracker.Invalidate();
            AppConfig off = Config.Clone();
            off.PersistToFlash = false;
            foreach (ZoneConfig z in off.Zones.Values) z.Mode = LightingMode.Off;
            bool ok = MysticLightHid.ApplyConfig(off, out string? err, out _);
            if (ok) AppLog.Info("dark", $"{reason}: lights turned off");
            else AppLog.Warn("dark", $"{reason}: turn-off failed: {err}");
            return ok;
        }
        catch (Exception ex) { AppLog.Warn("dark", ex); return false; }
        finally { _hardwareLock.Release(); }
    }

    private void ScheduleWakeReapply(string reason)
    {
        if (!Config.ReapplyOnWake) return;
        AppLog.Info("wake", $"{reason}: re-apply scheduled");
        _wakeRetriesLeft = 2;
        _wakeTimer.Stop();
        _wakeTimer.Interval = TimeSpan.FromSeconds(3);
        _wakeTimer.Start();
    }

    private async Task WakeReapplyTick()
    {
        _wakeTimer.Stop();
        string? dark = DarkReason;
        bool ok = dark is not null
            ? await Task.Run(() => TurnLightsOff(dark))
            : await ApplyAsync(explicitApply: false, trigger: "wake", forceAll: true);
        if (ok)
        {
            if (dark is not null) return;
            StatusChanged?.Invoke($"Colours re-applied after sleep/unlock · {DateTime.Now:HH:mm}", StatusKind.Ok);
            return;
        }
        if (_wakeRetriesLeft-- > 0)
        {
            _wakeTimer.Interval = TimeSpan.FromSeconds(6);
            _wakeTimer.Start();
        }
    }

    private void StartShowListener()
    {
        EventWaitHandle? handle = Program.ShowRequested;
        if (handle is null) return;
        var thread = new Thread(() =>
        {
            while (handle.WaitOne())
            {
                try { _dispatcher.Invoke(ShowWindow); }
                catch { return; }
            }
        }) { IsBackground = true, Name = "ShowListener" };
        thread.Start();
    }

    // ---- Tray menu ----------------------------------------------------------------------

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    private void ShowTrayMenu()
    {
        if (_trayMenu is not null) _trayMenu.IsOpen = false;
        _trayMenu = BuildTrayMenu();
        _trayMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        _trayMenu.IsOpen = true;
        if (PresentationSource.FromVisual(_trayMenu) is HwndSource source) SetForegroundWindow(source.Handle);
    }

    private static MenuItem Item(string header, Action? click = null, object? icon = null, bool isChecked = false)
    {
        var item = new MenuItem { Header = header, Icon = icon, IsChecked = isChecked };
        if (click is not null) item.Click += (_, _) => click();
        return item;
    }

    private static Ellipse Dot(string hex)
    {
        var (r, g, b) = ReportEncoder.ParseHexColor(hex);
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return new Ellipse { Width = 12, Height = 12, Fill = brush };
    }

    private bool AllOff => Config.Zones.Values.All(z => z.Mode == LightingMode.Off);

    private ContextMenu BuildTrayMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item("Open MysticLite", ShowWindow));
        if (AvailableUpdate is { } upd && !IsUpdating)
            menu.Items.Add(Item($"Update to {upd.Tag}", () => _ = InstallAvailableUpdateAsync()));
        menu.Items.Add(new Separator());

        foreach (string hex in Config.SavedColors.TakeLast(8))
            menu.Items.Add(Item(hex, () => ApplyQuickColor(hex), Dot(hex)));

        var colours = Item("Colours");
        foreach (var s in ColorPalettes.Presets[0].Colors.Append(new ColorPalettes.Swatch("White", "#FFFFFF")))
            colours.Items.Add(Item(s.Name, () => ApplyQuickColor(s.Hex), Dot(s.Hex)));
        menu.Items.Add(colours);

        var profiles = Item("Profiles");
        foreach (Profile p in Config.Profiles)
        {
            string name = p.Name;
            profiles.Items.Add(Item(name, () => ActivateProfile(name), isChecked: string.Equals(name, Config.ActiveProfile, StringComparison.OrdinalIgnoreCase)));
        }
        profiles.IsEnabled = Config.Profiles.Count > 0;
        menu.Items.Add(profiles);

        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Lights off", ToggleLights, isChecked: AllOff));
        menu.Items.Add(Item("Apply saved config", () => _ = ApplyAsync(explicitApply: true)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Exit", ExitApplication));
        return menu;
    }

    public void ActivateProfile(string name)
    {
        if (!Config.LoadProfile(name))
        {
            StatusChanged?.Invoke($"Profile '{name}' not found.", StatusKind.Error);
            return;
        }
        ConfigChanged?.Invoke();
        UpdateTrayIcon();
        StatusChanged?.Invoke($"Profile '{name}' loaded.", StatusKind.Info);
        RestartDebounce();
    }

    private void ApplyQuickColor(string hex)
    {
        ZoneConfig zone = Config.Zones[ZoneId.Onboard];
        zone.ColorHex = hex;
        if (zone.Mode is LightingMode.Off or LightingMode.Rainbow) zone.Mode = LightingMode.Steady;
        ConfigChanged?.Invoke();
        UpdateTrayIcon();
        RestartDebounce();
    }

    private void ToggleLights()
    {
        if (AllOff)
        {
            foreach (var (id, zone) in Config.Zones)
                zone.Mode = _modesBeforeOff is not null && _modesBeforeOff.TryGetValue(id, out LightingMode m) && m != LightingMode.Off ? m : LightingMode.Steady;
        }
        else
        {
            _modesBeforeOff = Config.Zones.ToDictionary(kv => kv.Key, kv => kv.Value.Mode);
            foreach (ZoneConfig zone in Config.Zones.Values) zone.Mode = LightingMode.Off;
        }
        ConfigChanged?.Invoke();
        UpdateTrayIcon();
        RestartDebounce();
    }

    // ---- Updates ------------------------------------------------------------------------

    private async Task AutoCheckForUpdatesAsync()
    {
        if (!UpdatePolicy.ShouldAutoCheck(DateTime.UtcNow, Config.LastUpdateCheckUtc, Config.CheckForUpdates)) return;
        try { await Task.Delay(TimeSpan.FromSeconds(15)); }
        catch { return; }
        if (_isExiting || !Config.CheckForUpdates) return;
        await CheckForUpdatesAsync(userInitiated: false);
    }

    public async Task<UpdateService.CheckResult> CheckForUpdatesAsync(bool userInitiated)
    {
        if (userInitiated) StatusChanged?.Invoke("Checking for updates...", StatusKind.Info);
        UpdateService.CheckResult result = await UpdateService.CheckForUpdateAsync();
        Config.LastUpdateCheckUtc = DateTime.UtcNow;
        ScheduleConfigSave();

        if (result.Error is not null)
        {
            if (userInitiated) StatusChanged?.Invoke("Update check failed: " + result.Error, StatusKind.Error);
            return result;
        }

        AvailableUpdate = result.Release;
        UpdateAvailableChanged?.Invoke(AvailableUpdate);

        if (AvailableUpdate is { } rel)
        {
            AppLog.Info("update", $"update available: {rel.Tag} (current {UpdateService.CurrentVersionText})");
            StatusChanged?.Invoke($"Update {rel.Tag} is available.", StatusKind.Ok);
            if (!userInitiated)
            {
                _trayIcon.ShowBalloon("MysticLite update available",
                    $"{rel.Tag} is ready. Right-click the tray icon or open Settings to install.");
            }
        }
        else if (userInitiated)
        {
            StatusChanged?.Invoke($"MysticLite {UpdateService.CurrentVersionText} is up to date.", StatusKind.Ok);
        }

        return result;
    }

    public async Task InstallAvailableUpdateAsync()
    {
        if (IsUpdating || AvailableUpdate is not { } release) return;
        IsUpdating = true;
        UpdateAvailableChanged?.Invoke(AvailableUpdate);
        try
        {
            var progress = new Progress<string>(msg => StatusChanged?.Invoke(msg, StatusKind.Info));
            var (launched, error) = await UpdateService.DownloadAndLaunchInstallerAsync(release, progress);
            if (launched)
            {
                ExitApplication();
                return;
            }
            StatusChanged?.Invoke("Update failed: " + (error ?? "unknown error"), StatusKind.Error);
        }
        finally
        {
            IsUpdating = false;
            UpdateAvailableChanged?.Invoke(AvailableUpdate);
        }
    }

    public void ExitApplication()
    {
        if (_isExiting) return;
        _isExiting = true;
        FlushConfigSave();
        Dispose();
        if (_window is not null)
        {
            _window.ForceClose();
            _window = null;
        }
        Application.Current.Shutdown();
    }

    public void Dispose()
    {
        _debounce.Stop();
        _configSaveTimer.Stop();
        _wakeTimer.Stop();
        _wakeWatcher.Dispose();
        _trayIcon.Dispose();
    }
}
