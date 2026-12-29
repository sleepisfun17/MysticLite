# MysticLite - agent guide

## What it does
`MysticLite.exe` (no args) = dark WPF UI + tray; relaunches itself elevated (PawnIO needs admin). `--apply-and-exit` loads `config.json`, writes the board + RAM, exits (used by the logon task, `/RL HIGHEST`). `--register-task` (re)creates the logon task for this exe (no hardware access). `--dump-hid` and `--dump-smbus <file>` are read-only diagnostics.

## Commands
| Task | Command |
| --- | --- |
| Unit tests | `dotnet test MysticLite.Tests` |
| Dev build while a copy is running | `dotnet build -o <scratch dir>` (a running elevated copy locks `bin\`; agents cannot kill it) |
| Local publish | `scripts\build_and_publish.bat` (tests, stops only `Publish\MysticLite.exe`, publishes, validates, never launches) |
| Install | `deploy.bat`: build+publish, then `scripts\deploy.ps1` (elevates once, stops the app, mirrors `Publish\` to `C:\Program Files\MysticLite`, runs `MysticLite.exe --register-task` so the logon task points at the install). Program folder is admin-only write, so the elevated logon task cannot be hijacked by swapping the exe. |
| HID dump | `dotnet run -- --dump-hid` |
| SMBus dump (elevated) | `MysticLite.exe --dump-smbus <out.txt>` |

## Architecture
- `Hid/ReportEncoder.cs` - pure byte encoding of Feature Report `0x52` (761 bytes). `Hid/MysticLightHid.cs` - read-modify-write via `CreateFile` + `HidD_GetFeature/SetFeature`, then calls RAM.
- `Smbus/PawnIoSmbus.cs` - PawnIO `SmbusI801.bin` module (`Modules\`, from namazso/PawnIO.Modules 0.2.12) via `PawnIOLib.dll`; `SafeHandle`, every write checked. `Smbus/EneEncoding.cs` pure; `Smbus/RamLighting.cs` writes.
- `Smbus/PawnIoSmbus.cs` holds the shared cross-tool bus mutex `Global\Access_SMBUS.HTP.Method` (OpenRGB/HWiNFO convention) for the whole Open..Dispose session, 3 s timeout -> "SMBus is busy". Dispose on the opening thread.
- `Services/ConfigService.cs` lenient load + atomic save; `AppConfig.Normalize()` clamps. `Services/AppLog.cs` -> `mysticlite.log`. Both live in `%AppData%\MysticLite` (`Services/AppPaths.cs`) so the program folder can be admin-only; an old `config.json` next to the exe is copied over once.
- `Themes/Dark.xaml` semantic brushes; views use `DynamicResource`, no hardcoded hex.

## Verified hardware facts (MS-7D91, 2026-12-15, real board)
- HID VID `0x1462` PID `0x7D91`; declared Feature reports `0x52,0x53,0x80,0x81,0x82,0xA0-0xA2`, all 761 bytes. `0x50` is NOT declared (SetFeature fails, Win32 87). `0x53` reads back the same data as `0x52`.
- Report `0x52` is a packed table: 10-byte records at `0x01,0x0B,0x15,0x1F`, 11-byte JARGB_V2 records (byte +0 = LED count `0x1E`) at `0x29,0x34,0x3F`, Onboard Dragon 10 bytes at `0x4A`, then 10-byte records `0x54..0xAE`.
- Fan speed field (2 bits) is not monotonic: user-tested speed order 0 < 1 < 3 < 2; app maps Slow/Medium/Fast to 0/1/3 (`ReportEncoder`).
- Record: mode(`0`=off `1`=steady `2`=breathing `0x1A`=rainbow), R,G,B, level=`(step<<2)|speed` (step 0-10, speed 0-2), R,G,B, flags. Fans use flags `80 00` and plain level; only the Dragon uses level `0x80|...` and flags `91 00`. Commit byte index 760.
- **Brightness step 0 is off.** Any non-zero percent maps to step >= 1 (5% used to turn the fans off).
- `0x80/0x81/0x82` hold identical template-like data; not understood, **never written**.
- SMBus (i801): SPD at `0x51`,`0x53`; ENE controller `AUDA0-E6K5-0101` at `0x70` (LED count 8, effect colours `0x8160` in R,B,G order). Trident Z RGB forgets its colour at power-off, so the logon task re-applies it.

## Third PC: MSI B760 GAMING PLUS WIFI DDR4 (MS-7D98, 2026-12-23)
- HID `1462:7D98`, same 761-byte report `0x52` and record offsets as the Z790 (read-only readback; `0x53` mirrors it). Boards are data in `Hid/MsiBoard.cs`; unknown PIDs are refused.
- Differs in readback: ARGB LED count `0x14` (Z790 `0x1E`), `0x4A` flags `87 04` (Z790 `91 00`). `PreserveBoardFlags` keeps both; do not write the Z790 values here.
- User sees no onboard LEDs, only a fan lights up (not fully certain); the Onboard zone is still offered because it is the "All zones" master.
- Two JARGB_V2 headers and one JRGB (MSI spec page); record `0x3F` (JARGB 3) is not offered. User confirmed the app works on this board (2026-12-23); per-zone independence, LED count and speed order were not reported individually. The meaning of the `0x4A` flags is unknown.
- `HasRamLighting=false`: RAM is Panram W4U3200PS-16G without RGB (user-confirmed 2026-12-23), so there is no RAM zone and no SMBus access. GPU is a GTX 1050 (no RGB support).

## Second PC: ASRock B550 Steel Legend (2026-12-20)
- Board/fans: ASRock Polychrome USB (VID `0x26CE`, PID `0x01A2`, 65-byte reports) via `Hid/AsrockPolychrome*.cs` behind `IBoardController`; board is auto-detected. Steady, breathing, rainbow, off work.
- RAM: Kingston/HyperX Fury at SMBus `0x27` over PawnIO `SmbusPIIX4.bin` (`PawnIoSmbus.OpenAny` picks I801 or PIIX4). Code in `Smbus/HyperX*.cs` and `RamLighting.ApplyToHyperX`, modelled on OpenRGB's HyperXDRAMController.
- **Supported RAM mode on HyperX is Steady (and Off).** Breathing runs at a different speed from the fans; Rainbow does not work (shows pink). Cause not found (matches OpenRGB's write sequence; other RGB software ruled out as far as checked). Decided 2026-12-20 not to pursue further.
- `--dump-asrock <file>`, `--dump-smbus <file>` are read-only probes. `RgbConflicts` logs a WARN at startup if other RGB software is running.

## GPU: PowerColor Red Devil RX 9070 XT (2026-12-21, Z790 PC)
- Controller: Red Devil "V2" RGB chip on the GPU's I2C bus, address `0x22`, reached through AMD ADL (`atiadlxx.dll`, ships with the Radeon driver; no PawnIO). Code: `Gpu/AdlI2c.cs` (ADL wrapper), `Gpu/RedDevilEncoding.cs` (pure, tested), `Gpu/GpuLighting.cs` (apply). Layout follows OpenRGB's PowerColorRedDevilV2Controller.
- Identified by PCI subsystem `148C:2435` plus the magic register `0x82` = `01-32-00` (or `01-05-00`); no match means a silent no-op. `ZoneId.Gpu` and a GPU chip appear only when the card answers.
- Protocol: 3-byte block transfers, 50 ms after each. Reads: register passed as I2C offset (line 1, 100 kHz, address<<1). Writes: `[reg, d0, d1, d2]`. Sequence: sync off (`0x04`), mode `0x01 {mode, brightness, speed}`, then colour to `0x30` and `0x31` for Steady/Breathing.
- **Hard rule: on the GPU write only registers `0x01`, `0x04`, `0x30`, `0x31` at `0x22`** (enforced in `AdlI2c.WriteBlock`). Never anything else on the GPU's I2C bus (display/VRM chips).
- Modes used: Off `0x00`, Steady `0x01`, Breathing `0x02`, Rainbow = Color Shift `0x06`. Speed byte is inverted (Slow `0x64`, Medium `0x32`, Fast `0x10`; `0x00` is the card maximum and overshot the fans once the fan Fast was slowed).
- Known limits (user-tested): speed cannot match the fans; Color Shift changes the whole card colour (not a wave) and looks choppy at Slow/Medium, fine at Fast. Other firmware effects (Radiance `0x04`, Diffuse `0x05`, Meteor `0x07`, Ripple `0x08`, Secret Rainbow `0x03`, Rainbow `0x09` = jumps between colours) are untried or rejected.
- `--dump-gpu <file>` is a read-only probe (use `Start-Process -Wait`; the exe is a windowed app so `&` returns before the file is written). Keystone/PowerColor processes are in the `RgbConflicts` warning.

## Gotchas
- PawnIO error `0x80070005` = not elevated. The UI auto-relaunches elevated; declining UAC keeps board lighting working and shows the RAM error.
- Live preview never writes flash (HID commit byte 0, no ENE save); only **Apply now** honours "Keep after power-off".
- WPF + WinForms in one project removes the implicit `System.IO` using: add `using System.IO;`.
- `Math.Round` is banker's rounding; use `MidpointRounding.AwayFromZero` for UI percentages.
- Only one ENE controller answered at `0x70` though two sticks are installed (status: works, second stick unverified).

## Colour, profiles, icons
- `Models/ColorMath.cs` (pure, tested): `TryParse` accepts `#RGB`, `RGB`, `#RRGGBB`, `rgb(r,g,b)`; HSV conversion for the picker. Stored colours are always `#RRGGBB`.
- Config additions: `Profiles` (named snapshot of `SyncAllZones` + all zones; not `PersistToFlash`), `ActiveProfile`, `SavedColors` (max 16). All covered by `AppConfig.Normalize()`.
- CLI: `--apply-and-exit --profile "<name>"` loads a stored profile for that run only (exit 2 if missing); it does not change the saved config.
- Icons: `Assets/app.ico` is generated by `scripts/make-icon.ps1` (committed; used as exe + window icon). The tray icon is drawn at runtime by `Services/TrayIconFactory` and shows the current colour (hollow slashed ring when off).
- Gotcha: WPF + WinForms makes `Color`, `Point`, `UserControl`, `MouseEventArgs`, `Icon` ambiguous; `Window.Icon` shadows `System.Drawing.Icon` inside MainWindow, so qualify it.
- Gotcha: handlers fire during `InitializeComponent`, before later-declared named controls exist; null-guard controls used in `TextChanged`/`ValueChanged` handlers.

## Re-apply after sleep / unlock
- One rule (`Services/PresenceState`, pure, tested): lights are dark while the session is **locked**, the **display is off**, or the session is **remote (RDP)**; otherwise lit. `WakeWatcher.Dark` turns all zones off live (no flash, config untouched). Every wake event waits 3 s, then applies the colours or, if still dark, turns off again (devices can resume lit). Option `OffOnLock` (default on, needs `ReapplyOnWake` / the resident tray copy). Log: `dark: <reason>: lights turned off`, `wake: <reason>`.
- Display state comes from `PowerSettingRegisterNotification(GUID_CONSOLE_DISPLAY_STATE)` (callback, no window needed in tray mode). Gotcha: Windows reports an RDP sign-in as `SessionUnlock`, so check `WTSClientProtocolType` before lighting up. A manual colour change over RDP still applies.
- `Services/WakeWatcher` listens to `SystemEvents.PowerModeChanged` (Resume) and `SessionSwitch` (SessionLock, SessionUnlock, ConsoleConnect, RemoteConnect). `MainWindow` waits 3 s (bursts collapse), applies the in-memory config non-explicitly (never writes flash), and retries up to twice at +6 s if hardware is not back yet. Config flag: `ReapplyOnWake` (default true).
- `--tray`: start with no window, apply once, stay resident. The logon task runs `--tray` when `ReapplyOnWake` is on, otherwise `--apply-and-exit`. Toggling the checkbox re-registers an existing task.
- The task is registered from XML (`Services/TaskXml`) because `schtasks /SC ONLOGON` cannot clear the default 72 h execution limit or stop-on-battery, which would kill a resident copy. Keep `ExecutionTimeLimit PT0S`.
- Gotcha: tray mode must never `Show()` the window (no `StartupUri`; `Program` shows it only without `--tray`). Minimized + `ShowInTaskbar=false` leaves a small title bar above the taskbar.
- Single instance: named mutex `Local\MysticLite.Single`; a second launch signals event `Local\MysticLite.Show` to raise the first window. The elevation relaunch forwards its args (so `--tray` survives).
- Gotcha: setting a CheckBox in code fires its Checked handler; do it inside `LoadConfigToUi` (guarded by `_isInitializing`), not after it.

## Capturing MSI Center modes (read-only)
- `scripts\capture-modes.bat` runs `MysticLite.exe --capture-modes [seconds] [outfile]` (never writes; polls Feature Report 0x52 every 400 ms, debounces multi-step writes) and lets you type a label after each MSI Center change. It writes `capture-report-*.txt` with decoded before/after per record (`Hid/ReportAnalyzer`, pure, tested) and flags `NEW MODE VALUE 0x..` for mode bytes we do not know (known: 00 off, 01 steady, 02 breathing, 1A rainbow).
- The mode runs before the elevation check, so it needs no admin. Do not feed captured values into `ReportEncoder` until verified by writing them once to a single zone and watching the hardware.
- Open question the capture answers: whether MSI Center's writes show up in the 0x52 readback at all. If a change produces "0 change(s)", MSI Center uses another channel.

## UI
- Every control is restyled in `Themes/Dark.xaml` (toggle CheckBox, Slider, ComboBox, ScrollBar, ToolTip, ContextMenu/MenuItem, text-box menu, tabs, caption buttons). A new control type needs a style there; do not ship default WPF/WinForms chrome. The UAC prompt cannot be styled.
- The window is `WindowStyle=None` + `WindowChrome` with its own title bar; caption buttons need `WindowChrome.IsHitTestVisibleInChrome`.
- The tray menu is a WPF `ContextMenu` built on each right-click (`BuildTrayMenu`), with `SetForegroundWindow` so it closes on outside click. `NotifyIcon` is only used for the icon.
- Lighting tab (UI polish pass): zone chips (`Chip` RadioButtons, "All zones" = `SyncAllZones`), mode as a segmented control (`Segment`), brightness 0% shows "Off", speed slider only for Breathing/Rainbow, presets are collapsible (`GroupHeader`), footer status pill (`SetStatus(text, StatusKind)`), bottom button reads "Save to board memory" when `PersistToFlash` else "Re-apply". `ZoneComboBox`/`ModeComboBox`/`SyncAllCheckBox` no longer exist; `_selectedZone` + `SelectedMode` replace them.
- RAM breathing speed: ENE steps are 0 (fastest) to 4; Slow/Medium/Fast = 2/1/0 (`EneEncoding.Speed`). Even at step 0 the RAM breathes slower than the fans (user-tested 2026-12-17); there is no faster hardware step, so exact matching is not possible. Decision: leave it. Options if revisited: a 4th fan speed value, or software breathing (not advised).
- Rounded corners: `Services/WindowCorners` sets DWM corner preference (Win11); root Border has `CornerRadius=8`. Not visible in headless renders.
- First close to tray shows a one-time balloon (`AppConfig.TrayHintShown`). Esc hides the window. Every non-live apply (start, wake, manual, apply-and-exit) and every failure is logged in `%AppData%\MysticLite\mysticlite.log`.
- Preset and suggestion colours are data in `Models/ColorPalettes.cs` (tested). `CaseColor`/`PartsColor` in config only drive suggestions.
- Gotcha for PowerShell render harnesses: load `Dark.xaml` through its pack URI (`x:Shared` is compiled-only), and set properties on a ResourceDictionary via `.psbase`.
