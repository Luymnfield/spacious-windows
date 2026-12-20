# Spacious for Windows

https://toolula.com/

A safe, fast cleaner for Windows (WPF, .NET 10, Windows 10 / 11).
It ships as a single `Spacious.exe` (x64, self-contained, nothing to install): it runs directly on regular PCs, and Windows 11 on ARM (Snapdragon etc.) runs it through the built-in x64 emulation.
It matches the Mac version of Spacious: it scans first and shows you everything; nothing is removed until you confirm. Items go to the Recycle Bin by default and every clean-up can be undone.

## Install

1. Download `Spacious.exe` from [Releases](../../releases/latest). There is nothing to install.
2. Double-click it. The file isn't code-signed yet, so Windows SmartScreen may warn you the first time: click **More info**, then **Run anyway**.

The SHA-256 checksum of each release is listed on [toolula.com/apps/spacious](https://toolula.com/apps/spacious#download).

## Screenshots

| Overview | Clean |
|---|---|
| ![Overview: what you can free up, split into safe, review first and your own files](docs/screenshots/home.png) | ![Clean: System Data item by item, with what you lose by removing each one](docs/screenshots/clean.png) |

| Uninstall | Monitor |
|---|---|
| ![Uninstall: the program plus the settings and data it leaves behind](docs/screenshots/uninstall.png) | ![Monitor: CPU, disk, network, GPU, AI coding assistant usage and the apps using the most](docs/screenshots/monitor.png) |

| Space map | Maintenance |
|---|---|
| ![Space map: your home folder as blocks sized by what they take](docs/screenshots/space.png) | ![Maintenance: Windows' own commands, each shown before it runs](docs/screenshots/maintenance.png) |

| Recover | Tray panel |
|---|---|
| ![Recover: everything in the Recycle Bin and the Safety Vault, searchable, put back without overwriting](docs/screenshots/recovery.png) | ![Tray panel: disk, memory, CPU, network and quick actions, with adjustable transparency](docs/screenshots/tray.png) |

| Tools | Dark mode |
|---|---|
| ![Tools: Keep Awake, Presentation, Clean Screen and Screen off](docs/screenshots/utilities.png) | ![Overview in dark mode](docs/screenshots/home-dark.png) |

Screenshots are taken on Windows by CI with sample files: `Spacious.exe --screenshots <folder> [language]`.

## Features

- **Clean**: app caches (including temporary files and GPU shader caches), logs and crash reports, developer caches (npm / pip / NuGet / Gradle / Go…), dev project junk (`node_modules`, `.venv`, `bin/obj`, `target`…), browser caches (Chrome / Edge / Brave / Vivaldi / Opera / Firefox), old files in Downloads, Recycle Bin, large files
- **Uninstall programs**: runs the program's own uninstaller, then moves what it left behind in AppData / ProgramData / the Start menu / the desktop to the Recycle Bin
- **Startup items**: programs that run at sign-in (registry Run keys and the Startup folder), with an on/off switch (the same switch Task Manager uses); items whose program no longer exists can be removed
- **Duplicate files**: searches your user folder and other internal drives; compares size first, then the beginning and end, then the full content (SHA-256); at least one copy per group is always kept; files inside dev projects are unchecked by default
- **Space map**: a treemap of your user folder or any drive; click into folders level by level. The home page lists every drive, and clicking one opens its map
- **Memory**: memory usage, the last 2 minutes of history, and the programs using the most (can be closed or ended); "Tidy up memory" asks background apps to hand back memory they are not using (nothing is closed)
- **Floating widget**: a slim, dark, translucent strip showing memory, network speed and how much can be cleaned; click the memory ring to tidy up memory. Always on top without stealing focus, hidden while an app is fullscreen, snaps to the screen edge (Settings → "Show floating widget")
- **Overview (new in 1.5)**: how much you can free, split into "safe to delete", "take a look first" and "your own files"; "Free up space…" picks the cheapest set for 5–100 GB; growth since last week
- **System data & installers (new in 1.5)**: AI models (Hugging Face, LM Studio, Ollama, Chrome/Edge on-device models), iPhone backups, virtual machines, Android emulators, old toolchains (nvm, rustup, pyenv, uv…), Docker/Ollama via their own commands; leftover installers (.msi, .iso, setup .exe)
- **Compress (new in 1.5)**: NTFS transparent compression for idle projects and dev tools: nothing is deleted, it just takes less space
- **Leftovers & installed twice (new in 1.5)**: folders left by removed apps, broken shortcuts, and apps that appear twice in the installed list
- **Maintenance (new in 1.5)**: flush DNS, clear ARP, reset Store cache, refresh icon/thumbnail caches, restart Explorer; every command is shown before it runs
- **Monitor (new in 1.5)**: CPU, disk and network activity, GPU, battery health, CPU speed limit, microphone/camera in use, disk health, AI coding assistant usage (Claude Code, Codex, Gemini, read locally)
- **Utilities (new in 1.5)**: Keep Awake, Clean Screen, Presentation Mode (hides desktop icons), Screen Off
- **Notification area icon (new in 1.5)**: quick panel, low-space and weekly summary notifications
- **Command line (new in 1.5)**: `Spacious.exe status | scan | clean [--yes] | maintenance [<id> --yes] [--json]`; previews by default
- **New look (new in 1.7)**: a dark ink sidebar in both modes, champagne accents, and a softer, warmer dark mode that is easy on the eyes; the title bar follows the theme on Windows 11
- **Recover (new in 1.7)**: one page for everything you deleted recently: the Recycle Bin (items Spacious cleaned are marked) and the Safety Vault, searchable by name or location; put an item back where it was, or into a folder you choose. Nothing is ever overwritten. Links to File History / Previous Versions and to the OneDrive, Dropbox, Google Drive and iCloud Drive web recycle bins that are set up on this PC
- **Safety Vault (new in 1.7)**: when you empty the Recycle Bin in Spacious, items on the system drive are kept for 7 days before they are really deleted (on by default; "Empty Now" in the Recover page)
- **Background mode (new in 1.7)**: closing the window keeps the tray icon and panel; the window is released so Spacious uses very little memory. Quit from the tray panel or menu to exit completely (Settings → "Keep Running After Closing the Window", on by default). Opening Spacious again brings back the running copy instead of starting a second one
- **Open at Windows sign-in (new in 1.7)**: starts in the background with just the tray icon (Settings; uses your own Run registry key, no administrator rights)
- **Automatic updates (new in 1.7)**: checks GitHub once a day; the update information must carry a valid signature and the downloaded `Spacious.exe` must match its size and SHA-256 before it replaces the running copy and reopens (Settings → "Automatic Update Check", "Check for Updates…"). If the folder is not writable, Spacious opens the download page instead
- **Tray panel (updated in 1.7)**: Windows 11's own flyout look (system rounded corners, border, shadow and acrylic background), adjustable transparency from opaque to 90% with a live slider (Settings → "Tray Panel Transparency…"), and a Quit button
- **Undo**: every clean-up, leftover removal and startup-item removal can be put back (restored from the Recycle Bin to its original location)
- **10 languages**: follows the system language or choose one in Settings; light and dark mode

## Safety

- Runs with normal (non-administrator) rights and only touches allowed locations in your user folder; never system folders or Program Files (uninstalling is done by the program's own uninstaller)
- Your own files on other internal drives (D:, E:…) can be moved to the Recycle Bin from the space map, large files and duplicates. Windows, Program Files, ProgramData, WindowsApps, folders starting with `$`, system files and folders with the System attribute are never touched; USB sticks and external drives are view-only
- Every item's location is checked again right before it is removed; symbolic links and junctions are never followed
- OneDrive files that exist only in the cloud are never read (so they are not downloaded)
- Caches of running programs are unchecked automatically; Downloads, large files and duplicates are only ever moved to the Recycle Bin

## Build and test

Requires the .NET 10 SDK. On Windows:

```powershell
dotnet build Spacious.slnx -c Release
dotnet test tests/Tidy.Core.Tests
src/Tidy.App/bin/Release/net10.0-windows/Spacious.exe --smoke-test smoke.txt   # smoke test: every page, every language
```

It also builds on macOS / Linux (`EnableWindowsTargeting`), where the platform-independent unit tests can run too.

On every push, GitHub Actions builds the app on Windows, runs all tests and the smoke test, and produces the single-file
`Spacious.exe` that you can download from the Artifacts section of the Actions page. Releases are on the Releases page.

For manual testing you can use a fake user folder so your real files are never touched:

```powershell
Spacious.exe --fake-home %TEMP%\tidy-test
```

## Release

```bash
./scripts/release.sh 1.2.0
```

Cross-compiles on a Mac with the .NET 10 SDK: runs the unit tests and the translation check, publishes the single-file `Spacious.exe` (x64), tags the release and publishes it on GitHub. Each release also carries `update.json` (version, download link, size, SHA-256) and its ECDSA P-256 signature `update.json.sig`, which the app checks with the public key built into it before updating itself; the private key stays in the publisher's login keychain ("Spacious Windows update signing key") and is used through `tools/UpdateKey`. It then updates the download data (version, size, SHA-256, link) of toolula.com/apps/spacious in the website repository, the same way Toolula PDF does; the website also syncs once a day. Tests marked `[WindowsFact]` and the smoke test only run on Windows. Add `--notes "…"` for your own release notes or `--no-site` to leave the website alone.

## Translations

UI text is written in the code as `L("<source text>")` (in XAML: `{local:T <source text>}`). The source text (Simplified Chinese) is used as the key, and translations into the other languages live in `Localization/translations.json`.
`python Localization/extract.py --check` reports missing translations.

## License

Spacious for Windows is licensed under the [Apache License 2.0](LICENSE). The Toolula name, logos and app icons are not covered by the license; see [NOTICE](NOTICE).
