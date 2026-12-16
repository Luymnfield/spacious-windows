# Spacious for Windows

https://toolula.com/

A safe, fast cleaner for Windows (WPF, .NET 10, Windows 10 / 11).
It ships as a single `Spacious.exe` (x64, self-contained, nothing to install): it runs directly on regular PCs, and Windows 11 on ARM (Snapdragon etc.) runs it through the built-in x64 emulation.
It matches the Mac version of Spacious: it scans first and shows you everything; nothing is removed until you confirm. Items go to the Recycle Bin by default and every clean-up can be undone.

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

Cross-compiles on a Mac with the .NET 10 SDK: runs the unit tests and the translation check, publishes the single-file `Spacious.exe` (x64), tags the release and publishes it on GitHub. It then updates the download data (version, size, SHA-256, link) of toolula.com/apps/trim in the website repository, the same way Toolula PDF does; the website also syncs once a day. Tests marked `[WindowsFact]` and the smoke test only run on Windows. Add `--notes "…"` for your own release notes or `--no-site` to leave the website alone.

## Translations

UI text is written in the code as `L("<source text>")` (in XAML: `{local:T <source text>}`). The source text (Simplified Chinese) is used as the key, and translations into the other languages live in `Localization/translations.json`.
`python Localization/extract.py --check` reports missing translations.

## License

Spacious for Windows is licensed under the [Apache License 2.0](LICENSE). The Toolula name, logos and app icons are not covered by the license; see [NOTICE](NOTICE).
