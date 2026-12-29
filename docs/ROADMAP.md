# Roadmap / open checks

## Needs a human with the real hardware
- [~] After a **full shutdown**, does the logon task restore board + RAM colours? User reports it appeared to work (2026-12-17) but did not watch closely; confirm via the log once apply logging exists.
- [x] Second RAM stick follows the first (user confirmed both same colour).
- [x] 5% brightness keeps the fans lit (user confirmed; 0% is off, 1% is on).
- [ ] Colour picker popup, saved colours, profile switching (UI + tray submenu) and the live tray icon colour clicked through on the real app (rendered headlessly only; not interacted with).
- [x] `deploy.bat` run: installed to Program Files, config migrated, logon task points at the Program Files exe (--tray).
- [ ] Sleep/unlock re-apply: put the PC to sleep and wake it (and lock/unlock): do board + RAM colours return within ~10 s? Check `%AppData%\MysticLite\mysticlite.log` for "wake" lines. Click "Register Logon Task" again once so the task becomes `--tray` (resident).
- [ ] Resident copy after a reboot: tray icon only, no window, colours applied; launching the exe again shows the existing window instead of a second copy.
- [ ] `MysticLite.exe --apply-and-exit --profile <name>` restores a profile at logon (task still runs the saved config).
- [ ] New dark UI visually checked after the theme refactor (compiles, tests pass; not run by an agent).
- [ ] "Keep after power-off" actually persists on this board (HID commit byte 760 / ENE save `0xAA`).

- [x] Redesigned UI works (user confirmed). Follow-up: window corners are not rounded; UX polish wanted (see ideas).
- [x] Preset/suggestion colours checked on the real build (user: working).

## B760 (MS-7D98)
- [x] App runs and controls the lights on the real board (user-confirmed 2026-12-23, no per-item detail).
- [ ] All zones: Steady red, green and blue show correctly on every connected device; Breathing, Rainbow, Off work.
- [ ] Per zone: with Onboard and JARGB 1 set to different colours, does each keep its own? If ARGB follows Onboard, suspect the `0x4A` flags (`87 04`).
- [ ] Are all LEDs on the ARGB devices lit? If the tail is dark or wrong, suspect the preserved LED count (20).
- [ ] Fan speed order (Slow/Medium/Fast) matches the Z790.

## B550 / HyperX (second PC)
- [x] ASRock board + fans: steady, breathing, rainbow, off work (user-confirmed).
- [x] HyperX RAM Steady works.
- [ ] (parked) HyperX RAM Breathing speed differs from fans; Rainbow does not work. User chose to use Steady only (2026-12-20). Optional: make the HyperX path write only Steady/Off to the RAM so the UI can't select a broken mode.
- [ ] Re-check on the Z790 that the MSI path still works after the B550 changes (steady on fans + RAM).

- [x] Lock turns the lights off and unlock restores them (user-confirmed 2026-12-21).
- [x] (log-confirmed 2026-12-23) Display timeout (no lock) turns the lights off; moving the mouse restores them ~3 s later. Log: `dark: display off`, `wake: display on`.
- [ ] RDP into the locked PC: lights stay off; unlocking at the PC restores them. Log: `dark: remote session`.

## GPU (Red Devil)
- [x] Probe, Steady, Breathing, Off/brightness 0 work on the real card (user-confirmed 2026-12-21).
- [ ] Rainbow (Color Shift) is not a wave and not smooth at Slow/Medium; try Radiance/Diffuse if wanted. Speed cannot match the fans.
- [ ] Does the GPU keep its colour after a reboot / after sleep and lock? (wake re-apply and lock-off include the GPU.)
- [ ] Z790 check after deploy: GPU chip shows only on this PC; B550 PC (no Red Devil) must show no GPU chip and no errors.

## Ideas
- UI polish built 2026-12-17 (layout B): needs a human check on the real window: corners rounded, chips/segments/collapsible presets, status pill, tray balloon on first close, Esc. Drag-to-reorder favourites not done.
- (done) Apply logging: grep the log for "apply:" and "start:" lines after a few days.
- Understand reports `0x80-0x82` (per-header LED data) before ever writing them.
- Per-zone LED count setting for JARGB_V2 (currently fixed `0x1E`).
- Headless render harness lives only in the scratchpad (loads MainWindow in an STA pwsh, renders to PNG; no hardware writes). Promote to scripts/ if wanted.
- Installer/GitHub release (playbook: dotnet-github-release) - deliberately out of scope for now.
