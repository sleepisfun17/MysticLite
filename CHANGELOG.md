# Changelog

All notable changes to MysticLite are documented here.

## [1.0.2]

- MysticLite is now licensed under GPL-3.0-or-later.
- The download includes the license and the notices for HidSharp and the PawnIO modules. The app itself works the same as 1.0.1.

## [1.0.1]

- Fix startup crash (`TypeInitializationException` in `UpdateService` static field order); defer `HttpClient` creation until an update check runs.

## [1.0.0]

- Lightweight dark WPF + tray utility for MSI (MS-7D91 / MS-7D98) and ASRock B550 Steel Legend motherboards, ENE/HyperX RAM (via PawnIO SMBus), and PowerColor Red Devil RX 9070 XT GPU (via AMD ADL I2C).
- Modes: Steady, Breathing, Rainbow, Off, brightness (0–100%), speed, colour picker, presets, favourites, and named profiles.
- Automatic dark-state handling (lock, display off, Remote Desktop) and sleep/unlock re-apply in `--tray` mode.
- Performance pass: lazy `MainWindow` in `--tray` mode, Win32 tray icon (no WinForms/GDI+), cached hardware discovery, bus-level change skipping, and ReadyToRun publish.
- Built-in GitHub Releases updater with SHA-256 verification and automatic rollback.
