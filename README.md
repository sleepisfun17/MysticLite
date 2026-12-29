# MysticLite

A small Windows app that controls the RGB lighting of a few specific motherboards, memory kits and one graphics card, without the vendor software. It sits in the tray, applies changes as you make them, and turns the lights off when you are away from the PC.

[**Download the latest release**](https://github.com/sleepisfun17/MysticLite/releases/latest) · [Changelog](CHANGELOG.md)

<img src="docs/images/lighting.png" alt="MysticLite Lighting tab with zone buttons, a color picker, modes, brightness, favorites and presets" width="620" />

*Shown with sample colors and profiles.*

> [!WARNING]
> MysticLite writes directly to lighting controllers over USB, SMBus and the graphics card's I2C bus. It has only been used on the hardware below. Use it at your own risk.

## Supported hardware

| Part | Model | What works |
| --- | --- | --- |
| Motherboard | MSI MPG Z790 EDGE WIFI DDR4 (MS-7D91) | All modes: onboard, JARGB 1–3 and JRGB 1 |
| Motherboard | MSI B760 GAMING PLUS WIFI DDR4 (MS-7D98) | Lighting control works; separate zones are not fully tested. No memory lighting |
| Motherboard | ASRock B550 Steel Legend | All modes: onboard, RGB 1 and ARGB 1–2 |
| Memory | G.Skill Trident Z RGB (ENE controller), on the Z790 board | All modes; Breathing runs slower than the fans |
| Memory | Kingston / HyperX Fury RGB, on the B550 board | Steady and Off only |
| Graphics card | PowerColor Red Devil RX 9070 XT | All modes; Rainbow changes the whole card at once, and speeds differ from the fans |

Other MSI boards are not supported, even if they use Mystic Light.

## Features

- **Modes:** Steady, Breathing, Rainbow and Off, with brightness and speed.
- **Zones:** one look for everything, or a different color for each header, the memory and the graphics card.
- **Colors:** a picker, hex or `rgb()` input, presets, up to 16 favorites, and suggestions for black or white builds.
- **Profiles:** save a complete setup under a name and switch to it from the window or the tray menu.
- **Dark when you are away:** lights go off when the PC is locked, the display turns off or you connect over Remote Desktop, then come back.
- **Start with Windows:** a logon task applies your colors and can restore them after sleep.

<img src="docs/images/profiles-settings.png" alt="MysticLite Profiles and settings tab with profile, power, lock and update options" width="620" />

## Install

You need 64-bit Windows 10 or 11 and the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Memory lighting also needs [PawnIO](https://pawnio.eu), and the graphics card needs the AMD Radeon driver.

1. Close other RGB software, such as MSI Center, Polychrome, OpenRGB or iCUE. It can overwrite MysticLite's colors.
2. Download `MysticLite-<version>-win-x64.zip` from the [latest release](https://github.com/sleepisfun17/MysticLite/releases/latest).
3. Extract it to `C:\Program Files\MysticLite`. Only administrators can change files there, which matters because the logon task runs as administrator.
4. Run `MysticLite.exe` and accept the administrator prompt. If you decline, motherboard lighting still works but memory lighting does not.
5. To start it with Windows, open **Profiles & settings** and choose **Register Logon Task**.

The app is unsigned, so Windows may show a SmartScreen warning. Each release includes `SHA256SUMS.txt` to check the download.

**Closing the window keeps MysticLite in the tray.** To quit, right-click the tray icon and choose **Exit**.

## Good to know

- **Board memory:** normal changes are not written to flash. **Keep after power-off** turns the bottom button into **Save to board memory**, which does write to it. Whether the colors survive a power-off has not been confirmed on every board, so the logon task is the safer choice.
- **Updates:** MysticLite checks GitHub once a day, which you can turn off. It installs only when you choose to, after checking the download's SHA-256, and restores the old files if copying fails.
- **Your data:** settings and the log are in `%AppData%\MysticLite`. The update check is the app's only network use.
- **To uninstall:** choose **Unregister Logon Task**, exit from the tray, then delete the program folder and `%AppData%\MysticLite`.

## Command line

| Command | What it does |
| --- | --- |
| `MysticLite.exe --tray` | Starts in the tray without a window |
| `MysticLite.exe --apply-and-exit` | Applies the saved lighting, then exits |
| `MysticLite.exe --apply-and-exit --profile "Evening"` | Applies a saved profile once, then exits |
| `MysticLite.exe --dump-hid` | Prints MSI controller details without changing anything |

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) or later.

```powershell
dotnet test MysticLite.Tests
.\build.bat    # tests and publishes to .\Publish, without starting the app
.\deploy.bat   # also installs to Program Files and registers the logon task
```

## Credits

- [OpenRGB](https://gitlab.com/CalcProgrammer1/OpenRGB) for the ASRock, ENE, HyperX and Red Devil protocol details.
- [PawnIO](https://pawnio.eu) for SMBus access. The files in `Modules` come from [PawnIO.Modules](https://github.com/namazso/PawnIO.Modules) (LGPL-2.1).
- [HidSharp](https://www.nuget.org/packages/HidSharp) for USB HID access.

MysticLite is a personal project and is not affiliated with MSI, ASRock, G.Skill, Kingston, HyperX, PowerColor or AMD.

## License

[GPL-3.0-or-later](LICENSE). Parts of the lighting code follow OpenRGB, which is GPL-2.0-or-later. HidSharp and the PawnIO modules keep their own licenses; see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
