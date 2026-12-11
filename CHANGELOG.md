# Changelog

## v0.5.0 (2026-12-11)
### Changed
- Aligned CI with the application's supported .NET 10 LTS target.
- Repaired solution configuration whitespace so CI builds the application instead of silently skipping all projects.
- Replaced app and installer registry writes with a shared per-user Startup command file; no Installed Apps registration or automatic cleanup of legacy registry entries.
- Installer embeds the newly generated payload from intermediate output without overwriting the checked-in executable.
- CI creates a GitHub Release automatically when a new project version reaches `master`/`main`, publishing the installer, both executables with distinct versioned names, and SHA-256 checksums; release notes come from this changelog.

### Added
- Installer option "Start Teine64 after installation" (default on); reinstalling closes a running copy first instead of failing on the locked executable or starting a duplicate.
- Python tray functionality: default-on +1/-1 mouse movement every 45 seconds with a persisted tray toggle, alongside existing start/stop/exit and sleep prevention.

### Fixed
- Hibernate/sleep/lock no longer show "Windows could not send simulated input" or disable simulation; input pauses while the session is locked, disconnected, or suspended and resumes automatically.
- Kept execution-state ownership, simulated input, and timed resume on the window thread so pauses and exit release power requests reliably.
- Corrected the Win32 input union size for both keyboard and mouse simulation.

## v0.4.0 (2026-08-06)
### Changed
- Migrated from .NET 8 to .NET 10.

## v0.3.0 (2025-10-08)
### Added
- Optional SimKey mode: periodically sends Shift+F15 (~59s) as alternative keep-awake strategy.

### Changed
- Config persistence now always writes `active=1` so default startup is Running unless `--paused` is supplied.

### Fixed
- Cleaned and restored autostart logic after integration refactor.

### Notes
- SimKey state persisted via `simkey=1/0` in `%APPDATA%/Teine64/config.ini`.


## v0.2.0 (2025-10-03)
NativeAOT becomes the default build.

### Added
- NativeAOT self-contained win-x64 binary (single exe, no .NET runtime needed).
- Dual distribution: keeps an alternative ultra-small framework-dependent single-file (~160 KB) build artifact.
- Assembly/File versioning (0.2.0) embedded for About dialog and file properties.

### Changed
- Project file now enables `<PublishAot>true</PublishAot>` & size-focused settings (IlcOptimizationPreference=Size, InvariantGlobalization, stripped symbols) by default.
- GitHub Actions workflow publishes BOTH the NativeAOT binary and the tiny runtime-dependent single-file variant.

### Fixed
- Removed obsolete `PublishTrimmed` override that conflicted with NativeAOT (trimming is implied).

### Notes
- The NativeAOT executable is larger than the framework-dependent single-file build but starts instantly and needs no installed runtime.
- InformationalVersion now includes commit hash when built under CI for traceability.

## v0.1.0 (2025-10-03)
Initial public release.

### Features
- Prevents system & display sleep using SetThreadExecutionState.
- Tray-only UI (hidden window) with dynamic tea mug icons.
- Double-click toggle (Running/Paused).
- Timed pauses: 5 / 15 / 30 / 60 minutes with auto-resume + balloon notification.
- Tooltip shows current state and remaining pause countdown.
- About dialog with version.
- Autostart toggle (registry) + persisted state/config in %APPDATA%.
- Multi-size generated application icon (16–128px) via build-time generator.
- Framework-dependent single-file publish (~170 KB).

### Build / Dev
- Single source file core (`Program.cs`).
- Icon generator auxiliary project.
- Optional NativeAOT publish flag `/p:PublishNativeAot=true` (toolchain required).

### Removed
- Legacy WinForms implementation files (AwakeService, TrayApplicationContext).
