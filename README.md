# Teine64

[![Build](https://github.com/eagleeyetom/teine64/actions/workflows/build.yml/badge.svg)](https://github.com/eagleeyetom/teine64/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/eagleeyetom/teine64?sort=semver)](https://github.com/eagleeyetom/teine64/releases)
[![Downloads](https://img.shields.io/github/downloads/eagleeyetom/teine64/total)](https://github.com/eagleeyetom/teine64/releases)
[![License](https://img.shields.io/github/license/eagleeyetom/teine64)](LICENSE)

Ultra-light, zero-window Windows tray utility ("caffeine" style) built on .NET 10 LTS + raw Win32 to keep your system & display awake. Single source file core, instant startup, no dependencies (NativeAOT default).

Default artifact: NativeAOT self-contained executable. Alternate artifact: tiny framework-dependent single-file (~160 KB) if you already have the .NET 10 runtime.

---
## Features
* Tray-only (no taskbar window) — double‑click toggles Running / Paused
* Timed pauses: 5 / 15 / 30 / 60 minutes (auto‑resume + balloon notice)
* Tooltip always shows live state & remaining pause countdown
* Runtime‑generated tea mug icons (no static assets)
* Registry-free settings and optional autostart via the current user's Startup folder
* Mouse micro-movement (+1/-1) every 45 seconds, enabled by default with a tray toggle
* Optional `--paused` start flag; starts Running otherwise
* Single source file core (`Program.cs`), minimal Win32 P/Invoke surface
* NativeAOT default build (fast cold start, no installed runtime required)

---
## How it Works
Creates a hidden window + message loop and registers a tray icon using `Shell_NotifyIcon`. While active it periodically calls:

```
SetThreadExecutionState(ES_CONTINUOUS | ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED)
```

By default it also sends a relative +1/-1 mouse movement immediately and every 45 seconds. This can be disabled using "Simulate mouse movement (45 seconds)". Application presence indicators (including Teams) are not guaranteed.

Simulated input (mouse and Shift+F15) automatically stops while the session is locked or disconnected and while the PC sleeps or hibernates, because Windows rejects input on the lock screen. It resumes immediately after unlock/reconnect/resume; the tooltip shows "Input waiting" meanwhile. A rejected input attempt is silently retried on the next interval and never disables the setting.

When paused (manual or timed), it stops simulated input and reverts to:

```
SetThreadExecutionState(ES_CONTINUOUS)
```

Power requests, timed pauses, and simulated input are handled on the window thread so Start/Stop/Exit reliably release sleep prevention. Icons are 16×16 ARGB bitmaps created with a DIB section and converted via `CreateIconIndirect`.

---
## Download
Grab the latest release from: https://github.com/eagleeyetom/teine64/releases

Artifacts:
* `Teine64Installer-vX.Y.Z-win-x64.exe` — GUI installer (embeds the NativeAOT app)
* `Teine64-vX.Y.Z-win-x64.exe` (NativeAOT) — standalone
* `Teine64-vX.Y.Z-win-x64-framework-dependent.exe` — ultra-small, needs the .NET 10 runtime
* `SHA256SUMS.txt` — checksums for the executables

## Build
Requires the .NET 10 SDK, matching CI. .NET 10 LTS is supported through November 14, 2028; keep the SDK/runtime patched. (NativeAOT also needs the Visual C++ build tools on Windows.)

```powershell
dotnet build .\src\Teine64\Teine64.csproj -c Release
```
## Run (debug)
```powershell
dotnet run --project .\src\Teine64\Teine64.csproj -- --paused
```

## Publish (NativeAOT default)
Produces a single self-contained native executable (no runtime dependency):

```powershell
dotnet publish .\src\Teine64\Teine64.csproj -c Release -r win-x64
```

Result: `src/Teine64/bin/Release/net10.0/win-x64/publish/Teine64.exe`

### Alternate: framework-dependent ultra-small single file (~160 KB)
Optional additional mode (menu: "Simulate Shift+F15") sends Shift+F15 every ~59 seconds. Sleep prevention remains enabled alongside either input simulation mode.
```powershell
dotnet publish .\src\Teine64\Teine64.csproj -c Release -r win-x64 --self-contained false -p:PublishAot=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false -p:StripSymbols=true
```

* Tooltip shows "SimKey Mode" when key simulation mode is active
### Alternate: self-contained managed single file (non-AOT)
```powershell
dotnet publish .\src\Teine64\Teine64.csproj -c Release -r win-x64 --self-contained true -p:PublishAot=false -p:PublishSingleFile=true -p:PublishTrimmed=true
```

### Approximate Sizes
* Framework-dependent single-file: ~160 KB (needs .NET 10 runtime)
* NativeAOT: larger (MBs) — zero dependencies & fastest startup
* Self-contained managed single-file: between the two

---
## Usage
Launch `Teine64.exe` (it appears in tray only). Only one Teine64 instance runs per Windows session, regardless of where its executable is located.

Arguments:
* `--paused` start in paused state.

State indicators:
* Filled mug = Paused (per latest icon inversion requirement)
* Empty mug = Running (preventing sleep)

Tooltip examples:
* `Teine64 - Running`
* `Teine64 - Paused 3m12s`

### Settings, autostart, and installation
Settings are stored in `%APPDATA%\Teine64\config.ini` (`simkey=0/1`, `mouse=0/1`). Existing settings without `mouse` enable mouse movement by default.

"Start with Windows" creates/removes `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\Teine64.cmd` (or Windows' configured per-user Startup folder). The command file launches the current executable; it may briefly show a console at sign-in. Moving the executable requires turning autostart off and on again.

Neither the application nor the GUI installer creates, updates, or deletes registry entries. The installer uses the same Startup-folder mechanism and no longer registers an entry in Windows Installed Apps. "Start Teine64 after installation" (checked by default) launches the app when installation finishes; any running copy is closed before files are replaced. Use the GUI installer again to uninstall, or remove the executable, Startup file, and Start Menu shortcut manually. Old versions' registry entries are deliberately left untouched; remove those manually if migrating from registry-based autostart to avoid launching twice.

The GUI installer creates a Teine64 shortcut in the current user's Start Menu when installing and removes it when uninstalling. It always embeds a freshly published NativeAOT executable from its intermediate build directory, not the legacy checked-in payload.

### Regression checks
Run the dependency-free Windows regression harness:
```powershell
dotnet run --project .\tests\Teine64.Tests\Teine64.Tests.csproj -c Release
```
It checks Startup command quoting/launching, single-instance locking, Start Menu shortcut creation/removal, native input layout, the 45-second mouse interval, and pause/resume behavior without changing registry entries or sending simulated user input.
On an interactive Windows desktop, append `-- --tray` to also verify that Windows actually registers and removes the tray icon.

---
## Cleaning
Intermediate build artifacts live under `src/Teine64/bin` and `src/Teine64/obj`.
You can safely remove them:
```powershell
Remove-Item -Recurse -Force .\src\Teine64\bin, .\src\Teine64\obj
```
The distributable is only the file in `publish/`.

---
## Versioning
Semantic versioning (MAJOR.MINOR.PATCH). Current: see `CHANGELOG.md`.
Builds on CI embed file/product version info; InformationalVersion may append commit SHA for traceability.

### Releasing
1. Bump `<Version>` (and the file/assembly versions) in `src/Teine64/Teine64.csproj`.
2. Add a matching `## vX.Y.Z (date)` section to `CHANGELOG.md`; it becomes the release notes.
3. Push to `master`/`main`. After the build and tests pass, CI creates tag `vX.Y.Z` and a GitHub Release with the installer, both executables, and checksums. Versions that already have a release are skipped.

Pushing a `vX.Y.Z` tag manually also works; the tag must match the project version, and re-running it refreshes that release's assets and notes.

---
## License
MIT
