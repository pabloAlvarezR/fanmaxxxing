# FanMaxxxing 🌀❄

[English](README.md) · [Español](README.es.md)

**A free, open-source post-gaming PC cooler for Windows 10/11.** When you finish playing, it runs your CPU and GPU fans at 100 % for a few minutes to get rid of residual heat, and can then shut down, hibernate or sleep the PC. Your hardware doesn't sit there cooking all night.

It's also a bit ridiculous on purpose: current memes (FAAAH, 6 7, aura, la peace, frame-mogging…), an animated 120 mm fan whose RGB ring follows your temperatures, snow and wind particles, achievements and ranks.

![Cooling](docs/cooling.png)

## Download and install

1. Go to **[Releases](https://github.com/pabloAlvarezR/fanmaxxxing/releases/latest)**.
2. Download the installer in your language: `FanMaxxxing-x.y.z-Setup-en.msi` (English) or `…-es.msi` (Spanish).
3. Double-click it. Nothing else is needed: .NET is bundled.

The installer:
- installs to `C:\Program Files\FanMaxxxing`;
- installs (or updates) the **PawnIO** fan driver it carries inside, silently: nothing else to download;
- adds Start menu shortcuts (*FanMaxxxing*, *Cool down and shut down*, *Cool down now*, *Simulation mode*, *README*) and two desktop shortcuts;
- can be removed from **Settings › Apps**. Uninstalling closes the app if it's running (restoring the fans first), removes its scheduled tasks and the keyboard shortcut watcher. Your settings stay in `%LOCALAPPDATA%\FanMaxxxing`.

The app **checks for updates at startup**. When a new release is published, a notice appears at the bottom with an **Update** button that downloads and installs the new MSI.

> The installer isn't code-signed, so Windows may show "Unknown publisher" or SmartScreen ("More info" → "Run anyway").

Silent install without desktop shortcuts:

```powershell
msiexec /i FanMaxxxing-1.5.0-Setup-en.msi /qb DESKTOPSHORTCUTS=0
```

## Usage

1. Open **FanMaxxxing**, or *Cool down and shut down* to start right away. It asks for administrator rights, because talking to the fans needs them. Enable "Open without UAC" in Settings to skip the prompt.
2. The first time, choose your **language**, whether you want **sound** and whether you want the **keyboard shortcut**.
3. Pick a **duration** (1, 2, 3 or 5 min, or **Custom** from 6 to 30 min) and what to do **when done**: nothing, shut down, hibernate or sleep.
4. Hit **MAXX IT**. Fans go to 100 %, Windows won't sleep in the middle, and everything returns to auto at the end.
5. If you chose to shut down, there's a cancellable countdown: 5 s by default, adjustable from 3 to 120 s in ⚙ Settings › Automatic shutdown.

> **First time on your gaming PC:** open ⚙ Settings and click **"🧪 Test for 10 seconds"**. If you hear the take-off, you're set.

Closing the window asks for confirmation and exits the app completely (no tray icon).

### Keyboard shortcut: cool down without opening anything

Press **Ctrl+Alt+F** anytime, even with FanMaxxxing closed: it opens and starts cooling with whatever you last chose (duration and what to do when done). If it's already open it starts right away; if it's already cooling it just comes to the front. A notice says it was the shortcut, in case you pressed it by accident.

- To listen while the app is closed, a tiny **watcher** (`FanMaxxxing.exe --hotkey-agent`) starts with Windows: no window and no tray icon, about 6 MB of RAM. You'll see it in **Task Manager › Startup**.
- A **⌨ Ctrl+Alt+F** badge in the title bar shows it's active (yellow if another app already uses that combo). Click it to change it.
- In **⚙ Settings › Keyboard shortcut** you can turn it off or record another combo. It rejects combos another app already uses, and Ctrl+Alt ones that would type a character on your keyboard with AltGr (Ctrl+Alt+E = € on many layouts).
- Pressing it twice in a row counts once.

**Languages:** English, Español, Français, Deutsch, Italiano, Português, 简体中文. Each one has its own memes, not literal translations.

## How it controls the fans

FanMaxxxing works on its own: no other fan program needed.

- **Motherboard and GPU fans** are driven with [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0, built in). It talks to the fan chip on the motherboard (ITE, Nuvoton, Fintek…) and to NVIDIA/AMD graphics cards.
- **The PawnIO driver** ([namazso/PawnIO](https://github.com/namazso/PawnIO), GPL-2.0) is what lets it reach the motherboard chip and read the CPU temperature. The official, signed installer ships inside FanMaxxxing: the MSI installs or updates it silently, and if it's missing the app offers to install it with one click (⚙ Settings › Fans). FanMaxxxing checks the installer's hash before running it. It stays installed if you uninstall FanMaxxxing, because other programs use it too. Details in [`third_party/PawnIO`](third_party/PawnIO/README.md).
- At the start it sets every fan to **100 %** (it re-applies every 10 s in case the BIOS takes them back) and at the end it **hands them back to the BIOS or graphics driver**.
- In Settings you can untick fans you don't want at max (e.g. a pump).
- If another fan program is open (FanControl, SpeedFan, Argus Monitor), it warns you to close it: both would fight over the same chip.

**Limits:** on most laptops and some branded PCs (Dell, HP, Lenovo…) the fans are managed by closed firmware (the embedded controller) that no generic tool can drive. There FanMaxxxing still reads temperatures and controls the graphics card fan, if it has one.

### Simulation

Fake temperatures to try the app without touching hardware: `FanMaxxxing.exe --sim`. Simulation **never** shuts down the PC.

## Reliability

- **Always returns to auto**: restoring happens in a `finally` block, so it runs on cancel, error or exit.
- **If the app dies mid-cooldown** (crash, killed process, power cut), a marker file lets it hand the fans back to the BIOS the next time it opens.
- **If Windows shuts down mid-cooldown**, it hands the fans back before exiting.
- **No memory leaks**: a single render loop that stops when the window is hidden or minimized, a fixed-size particle pool, frozen brushes, LibreHardwareMonitor history disabled, timers stopped and events unhooked on exit. Tested with 28 back-to-back cooldowns: flat managed memory (~3.8 MB) and stable handles and GDI/USER objects.
- Animations capped at 40 fps (24 in reduced mode), so the UI doesn't heat the GPU you're trying to cool.
- Rotating log (max 1 MB) in `%LOCALAPPDATA%\FanMaxxxing\log.txt`.

## Command line

```
FanMaxxxing.exe --start --minutes 5 --then shutdown
```

| Argument | What it does |
|---|---|
| `--start` | Start cooling right away |
| `--minutes N` | Duration (1-30) |
| `--then shutdown\|hibernate\|sleep\|nothing` | What to do when done |
| `--sim` | Simulation mode |
| `--no-elevate` | Don't ask for administrator rights |
| `--hotkey-agent` | Run the keyboard shortcut watcher (normally started by Windows) |

If the app is already open, the new instance forwards the command and exits.

## Fork it, mod it, translate it

FanMaxxxing is **MIT-licensed**: fork it and change whatever you want. Pull requests are welcome.

### Build

Requires the **.NET 8 SDK**. WiX 5 (MS-RL license) is pulled from NuGet automatically.

```powershell
powershell -ExecutionPolicy Bypass -File .\build-installer.ps1
```

This publishes a self-contained single-file exe to `publish\` and builds `dist\FanMaxxxing-<version>-Setup-en.msi` and `-es.msi`. Installers of older versions in `dist\` are moved to the Recycle Bin (add `-KeepOld` to keep them).

### Add or improve a language

1. Copy `src/FanMaxxxing/Strings/en.json` to `<code>.json`, for example `nl.json`.
2. Translate `strings`, and write your own `memes`, `tags` and `ranks`. Local memes beat literal translations.
3. Register the language in `Loc.Languages` (`src/FanMaxxxing/Core/Loc.cs`).

Missing keys fall back to English.

### Publish your own releases (and updates)

The update checker reads the **latest GitHub Release** of the repo set in `UpdateChecker.Repo` (`src/FanMaxxxing/Core/UpdateChecker.cs`). In a fork, change it to `your-user/your-repo`. Then for each version:

1. Bump `<Version>` in `src/FanMaxxxing/FanMaxxxing.csproj`.
2. Run `build-installer.ps1`.
3. Create a Release tagged `vX.Y.Z` and attach the `.msi` files. Keep the `-en.msi` / `-es.msi` suffix: the app picks the one matching its language and falls back to English.

The update check only works if the repository is **public**.

### Project layout

```
src/FanMaxxxing/
  Core/      fan engine (LibreHardwareMonitor + PawnIO) and simulation, cooldown, sensors, power, settings, updates, i18n
  UI/        animated fan, particles, meme text, temperature cards
  Strings/   language files (en, es, fr, de, it, pt, zh)
  MainWindow / SettingsWindow / FirstRunWindow / App / Program
installer/   WiX project for the MSI (en-US and es-ES)
third_party/ PawnIO driver installer (official, unmodified)
docs/        screenshots
```

Debug builds have extra testing options: `--debug-seconds N`, `--debug-loop` (memory/handle stress test) and `--snap file.png`.

## Known issues

- **"No controllable fans"**: check ⚙ Settings › Fans. If the driver is missing, install it there. If it's installed and still nothing shows up, your motherboard's fan chip isn't supported by LibreHardwareMonitor yet, or it's a laptop or branded PC whose firmware owns the fans. In some BIOSes, fans set to "Full speed" or a fixed mode ignore software control: set them to "Normal" or "Smart Fan".
- **The PC doesn't shut down**: an app with unsaved changes is blocking it. Enable "Force apps to close" in Settings (those changes will be lost).
- **CPU shows "--"**: CPU temperature needs administrator rights and the PawnIO driver (⚙ Settings › Fans › Install driver).

## License

[MIT](LICENSE). LibreHardwareMonitor is MPL-2.0. The bundled PawnIO installer is GPL-2.0 and redistributed unmodified (source: [namazso/PawnIO](https://github.com/namazso/PawnIO)). Full list of third-party components and their licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
