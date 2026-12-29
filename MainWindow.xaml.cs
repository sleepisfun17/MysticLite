using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MysticLite.Hid;
using MysticLite.Models;
using MysticLite.Services;

namespace MysticLite;

public partial class MainWindow : Window
{
    private readonly AppHost _host;
    private readonly AppConfig _config;
    private readonly SolidColorBrush _previewBrush = new(Colors.Transparent);
    private readonly Dictionary<string, RadioButton> _zoneChips = new();
    private const string AllZonesKey = "All";

    private ZoneId _selectedZone = ZoneId.Onboard;
    private bool _isInitializing = true;
    private bool _isExiting;
    private bool _pickerDriving;

    public MainWindow(AppHost host)
    {
        _host = host;
        _config = host.Config;

        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height); // high display scaling: the tab scrolls instead
        PreviewBorder.Background = _previewBrush;

        Picker.ColorChanged += OnPickerColorChanged;
        _host.ConfigChanged += OnHostConfigChanged;
        _host.StatusChanged += SetStatus;
        _host.ExplicitApplyBusyChanged += OnExplicitApplyBusyChanged;
        _host.HardwareDetected += OnHardwareDetected;
        _host.UpdateAvailableChanged += OnUpdateAvailableChanged;

        VersionTextBlock.Text = UpdateService.CurrentVersionText;
        ApplyHardwareToUi(_host.Hardware);
        LoadConfigToUi();
        OnUpdateAvailableChanged(_host.AvailableUpdate);
        RebuildProfileUi();
        RebuildSavedColors();
        BuildPresets();
        LoadBuildColors();
        _ = UpdateSchedulerButtonAsync();
        _isInitializing = false;
    }

    public void ForceClose()
    {
        _isExiting = true;
        Close();
    }

    private void OnHardwareDetected(HardwareInfo info)
    {
        bool wasInit = _isInitializing;
        _isInitializing = true;
        ApplyHardwareToUi(info);
        if (!_zoneChips.ContainsKey(_selectedZone.ToString())) _selectedZone = ZoneId.Onboard;
        LoadConfigToUi();
        _isInitializing = wasInit;
    }

    private void ApplyHardwareToUi(HardwareInfo hw)
    {
        Title = $"MysticLite - {hw.ShortName}";
        BoardSubtitleText.Text = hw.DisplayName;

        var zones = hw.IsAsrock
            ? new (string Key, string Label)[]
            {
                (AllZonesKey, "All zones"),
                (nameof(ZoneId.Onboard), "Onboard"),
                (nameof(ZoneId.Jrgb1), "RGB 1"),
                (nameof(ZoneId.JArgb1), "ARGB 1"),
                (nameof(ZoneId.JArgb2), "ARGB 2"),
                (nameof(ZoneId.Ram), "RAM")
            }
            : (hw.MsiBoard ?? MsiBoard.Z790Edge).Zones
                .Select(z => (Key: z.Id.ToString(), z.Label))
                .Prepend((Key: AllZonesKey, Label: "All zones"))
                .ToArray();

        if (hw.HasGpu) zones = zones.Append((nameof(ZoneId.Gpu), "GPU")).ToArray();

        ZoneChipsPanel.Children.Clear();
        _zoneChips.Clear();
        foreach (var (key, label) in zones)
        {
            var chip = new RadioButton { Content = label, Tag = key, GroupName = "zone", Style = (Style)FindResource("Chip") };
            chip.Checked += OnZoneChipChecked;
            _zoneChips[key] = chip;
            ZoneChipsPanel.Children.Add(chip);
        }
    }

    private ZoneId SelectedZone => _selectedZone;

    private LightingMode SelectedMode =>
        ModeBreathing.IsChecked == true ? LightingMode.Breathing
        : ModeRainbow.IsChecked == true ? LightingMode.Rainbow
        : ModeOff.IsChecked == true ? LightingMode.Off
        : LightingMode.Steady;

    private void SetModeChecked(LightingMode mode)
    {
        ModeSteady.IsChecked = mode == LightingMode.Steady;
        ModeBreathing.IsChecked = mode == LightingMode.Breathing;
        ModeRainbow.IsChecked = mode == LightingMode.Rainbow;
        ModeOff.IsChecked = mode == LightingMode.Off;
    }

    private static string BrightnessText(int percent) => percent == 0 ? "Off" : $"{percent}%";

    private void UpdateApplyButton()
    {
        ApplyButton.Content = _config.PersistToFlash ? "Save to board memory" : "Re-apply";
        ApplyButton.ToolTip = _config.PersistToFlash
            ? "Apply and write the colours to the hardware so they survive power-off"
            : "Send the current settings to the hardware again";
    }

    private void OnHostConfigChanged()
    {
        LoadConfigToUi();
        RebuildProfileUi();
    }

    private void OnExplicitApplyBusyChanged(bool busy)
    {
        if (busy)
        {
            ApplyButton.IsEnabled = false;
            ApplyButton.Content = "Applying...";
        }
        else
        {
            UpdateApplyButton();
            ApplyButton.IsEnabled = true;
        }
    }

    private void LoadConfigToUi()
    {
        _isInitializing = true;
        PersistToFlashCheckBox.IsChecked = _config.PersistToFlash;
        ReapplyCheckBox.IsChecked = _config.ReapplyOnWake;
        OffOnLockCheckBox.IsChecked = _config.OffOnLock;
        CheckUpdatesCheckBox.IsChecked = _config.CheckForUpdates;
        // While synced the onboard zone is the master, so that is the one shown and edited.
        if (_config.SyncAllZones) _selectedZone = ZoneId.Onboard;
        string chipKey = _config.SyncAllZones ? AllZonesKey : _selectedZone.ToString();
        if (_zoneChips.TryGetValue(chipKey, out RadioButton? chip)) chip.IsChecked = true;

        ZoneConfig zoneCfg = _config.Zones[SelectedZone];
        SetModeChecked(zoneCfg.Mode);
        SpeedPanel.Visibility = zoneCfg.Mode is LightingMode.Breathing or LightingMode.Rainbow ? Visibility.Visible : Visibility.Collapsed;
        HexTextBox.Text = zoneCfg.ColorHex;
        BrightnessSlider.Value = zoneCfg.Brightness;
        BrightnessLabel.Text = BrightnessText(zoneCfg.Brightness);
        SpeedSlider.Value = zoneCfg.Speed;
        SpeedLabel.Text = zoneCfg.Speed switch { 0 => "Slow", 1 => "Medium", _ => "Fast" };
        UpdateColorPreview(zoneCfg.ColorHex);
        UpdateApplyButton();
        _isInitializing = false;
    }

    private void SaveUiToCurrentZone()
    {
        if (_isInitializing) return;

        _config.PersistToFlash = PersistToFlashCheckBox.IsChecked == true;
        UpdateApplyButton();

        ZoneConfig zoneCfg = _config.Zones[SelectedZone];
        zoneCfg.Mode = SelectedMode;
        if (IsLiveHex(HexTextBox.Text) && ColorMath.TryParse(HexTextBox.Text, out byte r, out byte g, out byte b))
            zoneCfg.ColorHex = ColorMath.ToHex(r, g, b);
        zoneCfg.Brightness = (int)Math.Round(BrightnessSlider.Value, MidpointRounding.AwayFromZero);
        zoneCfg.Speed = (int)Math.Round(SpeedSlider.Value, MidpointRounding.AwayFromZero);
    }

    private void OnZoneChipChecked(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || sender is not RadioButton { Tag: string key }) return;
        if (key == AllZonesKey)
        {
            _config.SyncAllZones = true;
            _selectedZone = ZoneId.Onboard;
        }
        else if (Enum.TryParse(key, out ZoneId zone))
        {
            _config.SyncAllZones = false;
            _selectedZone = zone;
        }
        LoadConfigToUi();
        _host.RestartDebounce();
    }

    private void OnModeChecked(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        SpeedPanel.Visibility = SelectedMode is LightingMode.Breathing or LightingMode.Rainbow ? Visibility.Visible : Visibility.Collapsed;
        SaveUiToCurrentZone();
        _host.RestartDebounce();
    }

    private void OnControlChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        SaveUiToCurrentZone();
        _host.RestartDebounce();
    }

    private void OnHexTextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateColorPreview(HexTextBox.Text);
        if (_isInitializing) return;
        if (!IsLiveHex(HexTextBox.Text)) return; // ignore half-typed colours (#RGB shorthand applies on Enter/blur)
        SaveUiToCurrentZone();
        _host.RestartDebounce();
    }

    private void OnSwatchClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string hex })
            HexTextBox.Text = hex;
    }

    private void OnBrightnessChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int val = (int)Math.Round(e.NewValue, MidpointRounding.AwayFromZero);
        if (BrightnessLabel is not null) BrightnessLabel.Text = BrightnessText(val);
        if (_isInitializing) return;
        SaveUiToCurrentZone();
        _host.RestartDebounce();
    }

    private void OnSpeedChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int val = (int)Math.Round(e.NewValue, MidpointRounding.AwayFromZero);
        if (SpeedLabel is not null) SpeedLabel.Text = val switch { 0 => "Slow", 1 => "Medium", _ => "Fast" };
        if (_isInitializing) return;
        SaveUiToCurrentZone();
        _host.RestartDebounce();
    }

    private void OnApplyNowClick(object sender, RoutedEventArgs e)
    {
        SaveUiToCurrentZone();
        _host.CancelDebounce();
        _ = _host.ApplyAsync(explicitApply: true);
    }

    private void SetStatus(string text, bool isError) => SetStatus(text, isError ? StatusKind.Error : StatusKind.Info);

    /// <summary>Shows the footer pill: muted for information, green for a confirmed apply, red for errors.</summary>
    private void SetStatus(string text, StatusKind kind)
    {
        StatusTextBlock.Text = text;
        string key = kind switch { StatusKind.Ok => "SuccessBrush", StatusKind.Error => "DangerBrush", _ => "MutedTextBrush" };
        StatusTextBlock.SetResourceReference(TextBlock.ForegroundProperty, key);
        if (kind == StatusKind.Info)
        {
            StatusPill.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            StatusPill.SetResourceReference(Border.BorderBrushProperty, "SurfaceBorderBrush");
            return;
        }
        Color c = ((SolidColorBrush)FindResource(key)).Color;
        var fill = new SolidColorBrush(Color.FromArgb(0x1E, c.R, c.G, c.B)); fill.Freeze();
        var line = new SolidColorBrush(Color.FromArgb(0x55, c.R, c.G, c.B)); line.Freeze();
        StatusPill.Background = fill;
        StatusPill.BorderBrush = line;
    }

    // schtasks.exe calls take a noticeable moment, so they run off the UI thread.
    private async void OnToggleSchedulerClick(object sender, RoutedEventArgs e)
    {
        SchedulerButton.IsEnabled = false;
        try
        {
            bool resident = _config.ReapplyOnWake;
            if (await Task.Run(TaskSchedulerService.IsRegistered))
            {
                (bool ok, string? err) = await Task.Run(() => (TaskSchedulerService.Unregister(out string? e1), e1));
                SetStatus(ok ? "Logon task unregistered." : $"Unregister failed: {err}", !ok);
            }
            else
            {
                _host.PersistConfigQuietly();
                (bool ok, string? err) = await Task.Run(() => (TaskSchedulerService.Register(resident, out string? e2), e2));
                if (ok)
                    SetStatus(resident
                        ? "Logon task registered (starts in the tray as administrator and re-applies after sleep/unlock)."
                        : "Logon task registered (applies once at logon as administrator, then exits).", false);
                else
                    SetStatus($"Register failed: {err}", true);
            }
            await UpdateSchedulerButtonAsync();
        }
        finally
        {
            SchedulerButton.IsEnabled = true;
        }
    }

    private async Task UpdateSchedulerButtonAsync()
    {
        bool registered = await Task.Run(TaskSchedulerService.IsRegistered);
        SchedulerButton.Content = registered ? "Unregister Logon Task" : "Register Logon Task";
    }

    private void UpdateColorPreview(string hex)
    {
        if (PreviewBorder is null || Picker is null) return; // fires during InitializeComponent
        var (r, g, b) = ReportEncoder.ParseHexColor(hex);
        _previewBrush.Color = Color.FromRgb(r, g, b);
        if (!_pickerDriving && ColorMath.TryParse(hex, out byte pr, out byte pg, out byte pb)) Picker.SetColor(pr, pg, pb);
    }

    private void OnOffOnLockChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _config.OffOnLock = OffOnLockCheckBox.IsChecked == true;
        _host.PersistConfigQuietly();
    }

    private void OnCheckUpdatesChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _config.CheckForUpdates = CheckUpdatesCheckBox.IsChecked == true;
        _host.PersistConfigQuietly();
    }

    private void OnUpdateAvailableChanged(UpdateRelease? release)
    {
        if (release is null)
        {
            InstallUpdateButton.Visibility = Visibility.Collapsed;
            return;
        }
        InstallUpdateButton.Content = _host.IsUpdating ? "Updating..." : $"Update to {release.Tag}";
        InstallUpdateButton.IsEnabled = !_host.IsUpdating;
        CheckUpdateButton.IsEnabled = !_host.IsUpdating;
        InstallUpdateButton.Visibility = Visibility.Visible;
    }

    private async void OnCheckUpdateClick(object sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        try { await _host.CheckForUpdatesAsync(userInitiated: true); }
        finally { CheckUpdateButton.IsEnabled = !_host.IsUpdating; }
    }

    private async void OnInstallUpdateClick(object sender, RoutedEventArgs e)
    {
        await _host.InstallAvailableUpdateAsync();
    }

    private async void OnReapplyChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        bool resident = ReapplyCheckBox.IsChecked == true;
        _config.ReapplyOnWake = resident;
        _host.PersistConfigQuietly();
        if (await Task.Run(TaskSchedulerService.IsRegistered))
        {
            (bool ok, string? err) = await Task.Run(() => (TaskSchedulerService.Register(resident, out string? e1), e1));
            if (ok)
                SetStatus(resident ? "Logon task updated: stays in the tray and re-applies after sleep/unlock." : "Logon task updated: applies once at logon and exits.", false);
            else
                SetStatus("Could not update the logon task: " + err, true);
        }
        else
        {
            SetStatus(_config.ReapplyOnWake ? "Will re-apply after sleep/unlock while MysticLite is open in the tray." : "Re-apply after sleep/unlock is off.", false);
        }
    }

    // ---- Colour input -------------------------------------------------------------------

    /// <summary>True when the text is complete enough to apply live: #RRGGBB / RRGGBB / rgb(r,g,b).</summary>
    private static bool IsLiveHex(string? text) =>
        AppConfig.IsValidHex(text) || (text is not null && text.TrimStart().StartsWith("rgb", StringComparison.OrdinalIgnoreCase) && ColorMath.TryParse(text, out _, out _, out _));

    private void OnHexCommit(object sender, RoutedEventArgs e)
    {
        if (ColorMath.TryParse(HexTextBox.Text, out byte r, out byte g, out byte b))
        {
            string hex = ColorMath.ToHex(r, g, b);
            if (HexTextBox.Text != hex) HexTextBox.Text = hex; // triggers the normal live apply
        }
        else
        {
            SetStatus("Not a colour. Use #RRGGBB, #RGB or rgb(r,g,b).", isError: true);
            LoadConfigToUi(); // restore the last good value
        }
    }

    private void OnHexKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnHexCommit(sender, e);
    }

    private void OnPickerColorChanged(byte r, byte g, byte b)
    {
        _pickerDriving = true;
        try { HexTextBox.Text = ColorMath.ToHex(r, g, b); }
        finally { _pickerDriving = false; }
    }

    private static SolidColorBrush FrozenBrushFor(string hex)
    {
        var (r, g, b) = ReportEncoder.ParseHexColor(hex);
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private Button MakeSwatch(string hex, string tooltip)
    {
        var btn = new Button
        {
            Style = (Style)FindResource("SwatchButton"),
            Background = FrozenBrushFor(hex),
            Tag = hex,
            ToolTip = tooltip
        };
        btn.Click += OnSwatchClick;
        return btn;
    }

    private void RebuildSavedColors()
    {
        SavedColorsPanel.Children.Clear();
        foreach (string hex in _config.SavedColors)
        {
            var btn = MakeSwatch(hex, hex + " (right-click to remove)");
            btn.MouseRightButtonUp += (_, _) =>
            {
                _config.RemoveSavedColor(hex);
                _host.PersistConfigQuietly();
                RebuildSavedColors();
            };
            SavedColorsPanel.Children.Add(btn);
        }

        if (_config.SavedColors.Count == 0)
        {
            var hint = new TextBlock { Text = "Pick a colour, then press Save current.", FontSize = 11 };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            SavedColorsPanel.Children.Add(hint);
        }
    }

    private void OnAddFavoriteClick(object sender, RoutedEventArgs e)
    {
        SaveUiToCurrentZone();
        if (_config.AddSavedColor(_config.Zones[SelectedZone].ColorHex)) { _host.PersistConfigQuietly(); RebuildSavedColors(); }
        else SetStatus("That colour is already a favourite.", isError: false);
    }

    private void BuildPresets()
    {
        PresetsPanel.Children.Clear();
        PresetsPanel.Children.Add(new TextBlock { Text = "PRESETS", Style = (Style)FindResource("Caption") });
        bool first = true;
        foreach (var (group, swatches) in ColorPalettes.Presets)
        {
            var row = new WrapPanel { Margin = new Thickness(6, 2, 0, 8), Visibility = first ? Visibility.Visible : Visibility.Collapsed };
            foreach (var s in swatches) row.Children.Add(MakeSwatch(s.Hex, $"{s.Name} {s.Hex}"));

            var header = new Button
            {
                Style = (Style)FindResource("GroupHeader"),
                Content = group,
                Tag = first ? "▴" : "▾"
            };
            header.Click += (_, _) =>
            {
                bool open = row.Visibility != Visibility.Visible;
                row.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                header.Tag = open ? "▴" : "▾";
            };
            PresetsPanel.Children.Add(header);
            PresetsPanel.Children.Add(row);
            first = false;
        }
    }

    private void LoadBuildColors()
    {
        bool wasInit = _isInitializing;
        _isInitializing = true;
        CaseComboBox.ItemsSource = ColorPalettes.BuildColors;
        PartsComboBox.ItemsSource = ColorPalettes.BuildColors;
        CaseComboBox.SelectedItem = _config.CaseColor;
        PartsComboBox.SelectedItem = _config.PartsColor;
        _isInitializing = wasInit;
        RebuildSuggestions();
    }

    private void OnBuildChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        _config.CaseColor = CaseComboBox.SelectedItem as string ?? "Black";
        _config.PartsColor = PartsComboBox.SelectedItem as string ?? "Black";
        _host.PersistConfigQuietly();
        RebuildSuggestions();
    }

    private void RebuildSuggestions()
    {
        SuggestionsPanel.Children.Clear();
        foreach (var s in ColorPalettes.Suggestions(_config.CaseColor, _config.PartsColor))
            SuggestionsPanel.Children.Add(MakeSwatch(s.Hex, $"{s.Name} {s.Hex}"));
    }

    // ---- Profiles -----------------------------------------------------------------------

    private void RebuildProfileUi()
    {
        bool wasInit = _isInitializing;
        _isInitializing = true;
        ProfileComboBox.ItemsSource = _config.Profiles.Select(p => p.Name).ToList();
        ProfileComboBox.SelectedItem = _config.ActiveProfile;
        ProfileNameBox.Text = _config.ActiveProfile ?? "";
        DeleteProfileButton.IsEnabled = _config.ActiveProfile is not null;
        _isInitializing = wasInit;
    }

    private void OnProfileSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || ProfileComboBox.SelectedItem is not string name) return;
        _host.ActivateProfile(name);
    }

    private void OnSaveProfileClick(object sender, RoutedEventArgs e)
    {
        string name = ProfileNameBox.Text.Trim();
        if (name.Length == 0) { SetStatus("Type a profile name first.", isError: true); return; }
        SaveUiToCurrentZone();
        Profile saved = _config.SaveProfile(name);
        _host.PersistConfigQuietly();
        RebuildProfileUi();
        _host.UpdateTrayIcon();
        SetStatus($"Profile '{saved.Name}' saved.", isError: false);
    }

    private void OnDeleteProfileClick(object sender, RoutedEventArgs e)
    {
        if (ProfileComboBox.SelectedItem is not string name) return;
        if (_config.DeleteProfile(name))
        {
            _host.PersistConfigQuietly();
            RebuildProfileUi();
            _host.UpdateTrayIcon();
            SetStatus($"Profile '{name}' deleted.", isError: false);
        }
    }

    // ---- Window chrome & lifecycle ------------------------------------------------------

    private void OnMinimiseClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close(); // hides to the tray

    protected override void OnStateChanged(EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            Hide();
            _host.ShowTrayHintOnce();
        }
        base.OnStateChanged(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isExiting)
        {
            e.Cancel = true;
            Hide();
            _host.ShowTrayHintOnce();
            return;
        }
        _host.ConfigChanged -= OnHostConfigChanged;
        _host.StatusChanged -= SetStatus;
        _host.ExplicitApplyBusyChanged -= OnExplicitApplyBusyChanged;
        _host.HardwareDetected -= OnHardwareDetected;
        _host.UpdateAvailableChanged -= OnUpdateAvailableChanged;
        base.OnClosing(e);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowCorners.Round(new WindowInteropHelper(this).Handle);
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true }) return; // Esc closes the dropdown first
        e.Handled = true;
        Close(); // hides to the tray
    }
}
