# S.W.A.T. - Simple Windows Administration Toolkit

A small, portable Windows 10 and 11 utility to inspect, clean and customise a PC safely. One EXE, no installer, no account, no ads, no telemetry.

- Website / downloads: https://andrewcheyne.com/downloads/
- Version: the app shows `v1.0 (build)`, for example `v1.0 (2026.12.28.7)`. `1.0` is the public version (`ReleaseName` in `Directory.Build.props`). The build (`Version`, format `YYYY.MM.DD.N`) also names the release tag.
- Changes: [CHANGELOG.md](CHANGELOG.md).
- Licence: [MIT](LICENSE).

## Download

- [Latest release](https://github.com/F00Fire/SWAT/releases/latest)
- [Direct download of the latest zip](https://github.com/F00Fire/SWAT/releases/latest/download/SWAT-latest.zip)

Unzip it and run `SWAT.exe`. There is no installer.

**Windows may warn you the first time.** S.W.A.T. is not code-signed, so SmartScreen shows "Windows protected your PC". Click **More info**, then **Run anyway**. Only do this for a copy you downloaded from the links above or the website. To check the file, run `Get-FileHash .\SWAT.exe` in PowerShell and compare the result with the SHA256 file on the release page. On Windows 11 PCs with Smart App Control turned on, Windows may block unsigned apps with no "Run anyway" option.

## Requirements

| To run | To build |
|---|---|
| Windows 11, or Windows 10 version 22H2. Home or Pro, 64-bit (x64). .NET Framework 4.8 is already part of both. | .NET SDK 8 or newer (`dotnet --version`). Internet access on first build to restore NuGet packages (Costura.Fody, xUnit). Visual Studio 2022 is optional. |

## What it does

| Screen | What you do there |
|---|---|
| My Preferences (opens first) | Choose switches for appearance, File Explorer, privacy, startup apps and scheduled tasks, power plan and Chrome as default; click **Apply My Preferences**. Save profiles, export and import them, and undo. |
| Clean & Fix | The scan runs by itself. Tick what to delete and click **Clean Selected** (temporary files, picture previews, browser caches, Recycle Bin). Remove broken Installed Apps listings and review large or duplicate files. |
| Tools | **Fix Windows:** check and repair system files, fix icons, clear the DNS cache, reset the network, create a restore point. **Apps:** update, uninstall, remove preinstalled apps. **Network:** Bluetooth devices, saved network logins, mapped drives, connection checks, LAN speed test. **Information:** PC details, startup list, installed apps, services, app permissions, monthly reminder. |
| About | Version, Check for Updates, this PC, privacy, Help, and Advanced (history and undo, logs). |

More detail: [feature status](docs/FEATURE_STATUS.md), [known limitations](docs/LIMITATIONS.md), [where each function lives](docs/UI_ACTION_MAP.md), [manual test plan](docs/TEST_PLAN.md).

## How safety works

1. Opening the app never changes anything. Scans and checks only read. Clean & Fix scans by itself when you open it.
2. Lists of things to delete, remove or repair start with nothing ticked. The one exception: Clean & Fix ticks the categories you ticked last time (never the Recycle Bin). Ticking something doesn't run it.
3. Deleting, uninstalling, removing and repairing ask you to confirm first. For deletions and high-risk tools, focus starts on Cancel, so pressing Enter doesn't confirm.
4. **Apply My Preferences** applies your switches without a second prompt, then offers Undo.
5. Before each registry change SWAT stores the exact previous value, including "it did not exist", in `%LOCALAPPDATA%\SWAT\backups\<batch>\manifest.json`.
6. After each change SWAT checks the result. A failed check is reported as Failed, never as success.
7. Undo puts the exact previous value back. If something else changed it since, you must confirm again.
8. Things SWAT can't undo (deleted files, removed devices and logins, uninstalled apps) say so before you confirm.
9. Administrator rights are never requested at launch. When a run includes administrator actions, Windows asks once; a short-lived hidden helper (`SWAT.exe --worker`) runs only those allow-listed actions and exits. Declining the prompt skips those actions.
10. Before repairs that change Windows, SWAT asks for a restore point and stops if one can't be made, unless you untick that option. If Windows already made one in the last 24 hours, SWAT uses that one.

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

Most tests use fakes for the registry, OS and files. `WindowsIntegrationTests` and the other `*WindowsTests` classes use the real Windows adapters, so they depend on the PC they run on. The tests write only to a scratch key `HKCU\Software\SWAT.Tests\<guid>` and to folders under your temp directory, and delete them afterwards. No test changes a real Windows setting.

## Create the release package

```powershell
.\build-release.ps1
```

Builds in Release, runs the tests, and writes `dist\SWAT-<version>\` (`SWAT.exe`, `SHA256.txt`, `RELEASE-NOTES.md`, `LICENSE.txt`), `dist\SWAT-<version>.zip` and a source zip. This only creates files on your PC. Publishing happens when you push to `main`.

## Automatic releases (GitHub)

Every push to `main` runs `.github/workflows/release.yml` on a Windows runner: build, tests, `build-release.ps1`, then it publishes a GitHub Release titled `S.W.A.T. v1.0 (<build>)`, tagged `v<build>`, with these files:

- `SWAT-<version>.zip` - the portable download (SWAT.exe, SHA256.txt, release notes, licence)
- `SWAT-latest.zip` - the same file under a fixed name, for the website
- `SWAT-<version>-SHA256.txt` - checksum of SWAT.exe

Only the newest release is kept: once it is published, the workflow deletes older releases and their tags. Bump `<Version>` in `Directory.Build.props` and add a `CHANGELOG.md` section before pushing a new release. Pushing the same version again replaces that release's files. To push without publishing, such as a documentation change, include `[skip ci]` in the commit message.

Tests that read the real PC (Store apps, WMI, registry, Bluetooth, network) are skipped in the cloud run; run `dotnet test` locally for those.

## Project layout

```
SWAT.sln
  SWAT.Core/        contracts, models, engine, journal, rollback, logging, support evaluation
  SWAT.Windows/     registry, OS info, native calls, shell notification, file inspection, network drives
  SWAT.Operations/  feature handlers and catalog, network tools, LAN speed test
  SWAT.App/         WPF UI (view-models, windows, themes, templates)
  SWAT.Tests/       xUnit tests
  docs/             feature status, limitations, UI map, manual test plan
  .github/          release workflow
```

To add a feature: create a class deriving from `FeatureBase` (or `DwordToggleFeature` for a single registry DWORD), give it a `FeatureMetadata`, implement `Detect`/`Apply`/`Verify`, and register it in `FeatureCatalog.CreateDefault`. Then add it to its screen, because screens don't pick up new features by themselves. Preferences are listed in `PreferenceCatalog`, tools in `ToolsViewModel` (a repair also needs a place in `RepairTools.RunOrder`), and cleanup rows in `CleanFixViewModel`.

## Local data

`%LOCALAPPDATA%\SWAT\` holds `settings.json` (your preference choices and profiles, the cleanup categories you ticked, window size and last page), `logs\` (30 days, capped) and `backups\` (history and undo records, newest 200 kept). About > Advanced has **Open logs folder** and **Clear S.W.A.T. logs**. Deleting the folder is safe: you lose your saved choices, history and the ability to undo.

## Licence

[MIT](LICENSE). You may use, copy, change and share the code, including commercially, as long as you keep the copyright and licence notice. It comes with no warranty. `SWAT.exe` embeds its own libraries with [Costura.Fody](https://github.com/Fody/Costura) (MIT).
