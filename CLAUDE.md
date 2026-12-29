# MysticLite

Zero-bloat WPF/.NET 10 tray utility that sets RGB on an MSI MPG Z790 EDGE WIFI DDR4 (MS-7D91): onboard LEDs, JARGB_V2 fans, JRGB1 over USB HID, G.Skill Trident Z RGB RAM over SMBus (PawnIO) and a PowerColor Red Devil RX 9070 XT over AMD ADL I2C. Also supports an MSI B760 GAMING PLUS WIFI DDR4 (MS-7D98, board only) and an ASRock B550 Steel Legend with HyperX RAM. No MSI Center, no services.

- Read [AGENTS.md](AGENTS.md) first (authoritative: verified byte offsets, commands, gotchas). Open work is in [docs/ROADMAP.md](docs/ROADMAP.md).
- Build/test: `dotnet test MysticLite.Tests` (pure logic, no hardware). Build+publish: `build.bat` (wraps `scripts\build_and_publish.bat`) to `Publish\`; install: `deploy.bat` (build, then copy to `C:\Program Files\MysticLite` and re-point the logon task); run: `run.bat` (prefers the installed copy). Config and log live in `%AppData%\MysticLite`, not next to the exe.
- Hard rules: never launch the app from an agent (it self-elevates and writes to real hardware); never write HID reports `0x80`/`0x81`/`0x82` or any SMBus address except RAM LED controller registers (ENE, HyperX 0x27); on the GPU write only registers 0x01/0x04/0x30/0x31 at I2C 0x22; build to a scratch dir (`dotnet build -o <dir>`) when a running copy locks `bin\`.
- Personal conventions: see the miruku-playbook skills (wpf-theming-and-ui-conventions, wpf-headless-verification, windows-elevated-publish, dotnet-pinvoke).
