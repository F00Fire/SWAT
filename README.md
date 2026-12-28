# S.W.A.T. - Simple Windows Administration Toolkit

A small, portable Windows 10 and 11 utility to inspect, clean and customise a PC safely. One EXE, no installer, no account, no ads, no telemetry.

- Website / downloads: https://andrewcheyne.com/downloads/
- Version: the app shows `v1.0 (2026.12.28.5)`. `1.0` is the public version (`ReleaseName` in `Directory.Build.props`). The number in brackets is the build (`Version`, format `YYYY.MM.DD.N`), which also names the release tag.
- Licence: [MIT](LICENSE).
- Spec: `SWAT_Kiro_Build_Specification_v1.md`. Status: `CHANGELOG.md`, `docs/FEATURE_STATUS.md`, `docs/LIMITATIONS.md`, `docs/TEST_PLAN.md`.

## Download

- [Latest release](https://github.com/F00Fire/SWAT/releases/latest)
- [Direct download of the latest zip](https://github.com/F00Fire/SWAT/releases/latest/download/SWAT-latest.zip)

Unzip it and run `SWAT.exe`. There is no installer.

**Windows may warn you the first time.** S.W.A.T. is not code-signed, so SmartScreen shows "Windows protected your PC". Click **More info**, then **Run anyway**. Only do this for a copy you downloaded from the links above or the website. To check the file, run `Get-FileHash .\SWAT.exe` in PowerShell and compare the result with the SHA256 file on the release page. On Windows 11 PCs with Smart App Control turned on, Windows may block unsigned apps with no "Run anyway" option.

## Requirements

| To run | To build |
|---|---|
| Windows 11, or Windows 10 version 22H2. Home or Pro, 64-bit (x64). .NET Framework 4.8 is already part of both. | .NET SDK 8 or newer (`dotnet --version`). Internet access on first build to restore NuGet packages (Costura.Fody, xUnit). Visual Studio 2022 is optional. |

## Build and run

```powershell
# from the repository root
dotnet build SWAT.sln -c Release
.\SWAT.App\bin\Release\net48\SWAT.exe
```

`SWAT.exe` is the whole application. The SWAT assemblies are embedded in it at build time, so you can copy that one file anywhere and run it. Visual Studio: open `SWAT.sln`, set `SWAT.App` as the startup project, press F5.

## Test

```powershell
dotnet test SWAT.Tests
```

266 tests. Most use fakes for the registry, OS and files. `WindowsIntegrationTests` use the real Windows adapters, writing only to a scratch key `HKCU\Software\SWAT.Tests\<guid>` that is deleted afterwards. The temp-cleanup tests create and delete folders under your temp directory. No test changes a real Windows setting.

## Create the release package

```powershell
.\build-release.ps1
```

Builds in Release, runs the tests, and writes `dist\SWAT-<version>\SWAT.exe`, `SHA256.txt`, `RELEASE-NOTES.md`, `LICENSE.txt`, `dist\SWAT-<version>.zip` and a source zip. To publish a new build, edit `<Version>` in `Directory.Build.props` (for example `2026.12.13.1`), add a changelog entry and run the script.

## What it does today

| Screen | What you do there |
|---|---|
| My Preferences (opens first) | Choose switches for appearance, File Explorer, privacy, startup apps and scheduled tasks, power plan and Chrome as default; click **Apply My Preferences**. Save profiles, export and import them, and undo. |
| Clean & Fix | The scan runs by itself. Tick what to delete and click **Clean Selected** (temporary files, picture previews, browser caches, Recycle Bin). Remove broken Installed Apps listings and review large or duplicate files. |
| Tools | **Fix Windows:** repairs and restore points. **Apps:** update, uninstall, remove preinstalled apps. **Network:** Bluetooth devices, saved network logins, mapped drives, connection checks, LAN speed test. **Information:** PC details, startup list, installed apps and more. |
| About | Version, Check for Updates, privacy, and Advanced (history and undo, logs). |

Status: `docs/FEATURE_STATUS.md`. One-location map: `docs/UI_ACTION_MAP.md`. Limits: `docs/LIMITATIONS.md`.

## How safety works

1. Opening the app never changes anything. Scans are read-only and started by you (a few cheap registry checks run at launch).
2. Nothing is pre-selected. Selecting is not running: you review a preview, then press Run.
3. Deletions and Advanced actions require an extra acknowledgement. The Run window is designed to start with focus on Cancel (manual check A7 still to do).
4. Before each change SWAT stores the exact previous registry value, including "it did not exist", in `%LOCALAPPDATA%\SWAT\backups\<batch>\manifest.json`.
5. After each change SWAT reads the value back (Verify). A failed verification is reported as Failed, never as success.
6. Restore puts the exact previous value back. If something else changed it since, you must confirm again.
7. Things that cannot be undone (deleted files) are labelled "Cannot be undone".
8. Administrator rights are never requested at launch. When a run includes administrator actions, Windows asks once; a short-lived hidden helper (`SWAT.exe --worker`) runs only those allow-listed actions and exits. Declining the prompt changes nothing.
9. Before system-altering administrator actions SWAT asks Windows for a restore point and stops if it cannot be created, unless you choose to continue.

## Project layout

```
SWAT.sln
  SWAT.Core/        contracts, models, engine, journal, rollback, logging, support evaluation
  SWAT.Windows/     registry, OS info, native calls, shell notification, file inspection
  SWAT.Operations/  feature handlers (one typed class per feature) + catalog
  SWAT.App/         WPF UI (view-models, themes, templates, run dialog)
  SWAT.Tests/       xUnit tests
  docs/             feature matrix, limitations, manual test plan
```

To add a feature: create a class deriving from `FeatureBase` (or `DwordToggleFeature` for a single registry DWORD), give it a `FeatureMetadata`, implement `Detect`/`Apply`/`Verify`, and register it in `FeatureCatalog.CreateDefault`. The UI picks it up automatically.

## Local data

`%LOCALAPPDATA%\SWAT\` holds `settings.json` (window size, last page; never selections), `logs\` (30 days, capped) and `backups\` (operation journals, newest 200 kept). About > Open logs folder and History > Clear SWAT logs manage them. Deleting the folder is safe: you lose history and restore ability only.


## Automatic releases (GitHub)

Every push to `main` runs `.github/workflows/release.yml` on a Windows runner: build, tests, `build-release.ps1`, then it publishes a GitHub Release titled `S.W.A.T. v1.0 (<build>)`, tagged `v<build>`, with these files:

- `SWAT-<version>.zip` - the portable download (SWAT.exe, SHA256.txt, release notes, licence)
- `SWAT-latest.zip` - the same file under a fixed name, for the website
- `SWAT-<version>-SHA256.txt` - checksum of SWAT.exe

Bump `<Version>` in `Directory.Build.props` and add a `CHANGELOG.md` section before pushing a new release. Pushing the same version again replaces that release's files. Tests that read the real PC (Store apps, WMI, registry, Bluetooth, network) are skipped in the cloud run; run `dotnet test` locally for those.

## Licence

[MIT](LICENSE). You may use, copy, change and share the code, including commercially, as long as you keep the copyright and licence notice. It comes with no warranty. `SWAT.exe` embeds its own libraries with [Costura.Fody](https://github.com/Fody/Costura) (MIT).