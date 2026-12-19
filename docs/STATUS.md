# Implementation status against spec v1.3 (section 13 audit)

Build `2026.12.13.2`. Evidence is from the code and from what was actually run. "Manual" means a person has not yet checked it on a real PC as `docs/TEST_PLAN.md` requires.
Test counts refer to `dotnet test SWAT.Tests` (124 passing).

Status key: **Done** = implemented, automated tests pass, and the screen or flow exists. **Partial** = works but has a known gap. **Missing** = not implemented. **Blocked** = can't be done truthfully with supported Windows mechanisms.

## New V1 additions

| Feature/ID | Status | Evidence (code path and actual behaviour) | Tests passed | Next action |
|---|---|---|---|---|
| `APP.BROKEN_SCAN` | Done (manual check pending) | `Operations/BrokenListings.cs` `BrokenListingScanner`. Reads HKLM 64/32 and HKCU Uninstall keys. "Likely broken" needs a missing uninstaller **plus** a second sign (missing folder or icon). MSI, `NoRemove`, Windows/driver/security/management, `SystemComponent`, updates, disconnected drives, unexpanded paths and entries with subkeys are never offered. Runs automatically on **Clean & Fix**. On the dev PC it listed 4 candidates (Vortex, Meta Horizon Link, 2 GOG games), none preselected. | 4 scanner tests (9a, 9b) | Manually confirm the 4 dev-PC candidates really are uninstalled. |
| `APP.BROKEN_REMOVE` | Partial | Same file, `BrokenListingRemoveFeature`. User picks entries → one confirmation → only the Uninstall registry entry is removed. The elevated helper re-scans and acts only on entries it independently confirms. Every value is saved; Undo restores it exactly. All-users entries go through one UAC prompt. **Gap:** undoing an all-users removal from a normal session fails with a clear message, because the undo isn't routed through the helper yet. No `.reg` file export; the exact backup is in the JSON manifest. | 3 tests (remove + verify + exact undo; refuses unconfirmed, cross-scope and path-like ids; admin flags) | Route all-users undo through the elevated helper. |
| `EXP.CLASSIC_CONTEXT` | Partial (by design until verified) | `Operations/ClassicMenuAndUpgrades.cs`. One switch in **My Preferences > Windows appearance**. Writes only `HKCU\Software\Classes\CLSID\{86ca1aa0-…}\InprocServer32` (default = empty string), backs up both keys and undoes to exact absence. A value set by another program is left alone. Because a registry write isn't proof, the first time on each Windows build the result asks "Do you see the full menu?". **Yes** records the build as verified; **No** undoes the change and marks it "Not available on this Windows version". | 3 tests (9c: on/undo incl. parent key, off/custom value untouched, failed-build and Win10 gating) | Visual check on 25H2/26H2 test machines; dev PC build 26300 not yet visually confirmed. |

## Other V1 features

| Feature/ID | Status | Evidence | Tests passed | Next action |
|---|---|---|---|---|
| UI: 4 places, one location per function | Done (manual check pending) | `App/ViewModels/MainViewModel.cs`: My Preferences, Clean & Fix, Tools, About. Function map below. Old card/dashboard/queue UI moved to `archive/ui-v1.0/` (not compiled). Preferences and Clean & Fix screenshots taken on the dev PC at 150% scaling; Tools rendered; About not captured. | n/a (UI) | Run manual A-series checks (scaling, keyboard, Narrator, high contrast). |
| One-click apply of saved preferences | Done | `PreferencesViewModel.ApplyAsync`: no extra review for routine changes; differences are shown inline. Result shows applied / already correct / need your help, single Restart File Explorer button, Done, Details, Undo changes. | 6 preference tests | Manual tests 16–18. |
| Saved preferences, export/import | Done | `Core/Preferences.cs` `PreferenceStore`, `settings.json`. Export holds ids and options only. Import validates, previews in one dialog, never applies. | 3 tests (persistence, corrupted file, v2 file validation) | Manual test 19 on a second PC. |
| Engine: detect, backups, verify, journal, undo, elevation | Done | `Core/OperationEngine.cs`, `HistoryService.cs`, `Operations/Elevation.cs`, `BatchExecutor`. Picked items now pass to the helper as validated, size-limited choices. | 30+ engine, rollback, journal and helper tests | First real UAC run (test plan D1). |
| `CLEAN.TEMP` | Done | Clean & Fix. Measured, verified, locked files reported. | 12 | — |
| `CLEAN.RECYCLE` | Done | Clean & Fix. Never pre-ticked or remembered. | 2 | — |
| `CLEAN.THUMBNAILS` | Done | Clean & Fix. Only `thumbcache_*.db`. | 1 | — |
| `CLEAN.WINUPDATE` | Done (Settings route) | Clean & Fix link to Storage settings; no size claimed. | 1 | — |
| `CLEAN.SCAN` | Done | Clean & Fix runs one combined read-only scan on entry, with a total and a Refresh link. | via above | — |
| `APP.INVENTORY` | Done | Tools > Information > Installed apps. Desktop apps only (no Appx). | 1 | Add Store apps list (spec mentions Appx registrations). |
| `APP.UNINSTALL` | Partial | Tools > Uninstall an app opens Windows Installed apps (Windows' own uninstall). No in-app uninstall. | — | Decide whether WinGet uninstall is wanted in V1. |
| `APP.UPDATES` | Done | Tools > App updates > Check for updates. | 3 | — |
| `APP.UPGRADE` | Done (manual check pending) | Same card: tick apps → Update selected → one confirmation → one `winget upgrade --id X --exact` per app; never `--all`. Verify re-lists. | 1 | Real WinGet test (offline, agreements, failure). |
| `EXP.EXTENSIONS`, `EXP.HIDDENFILES`, `EXP.HOME` | Done | My Preferences, both directions, exact undo, policy lock. | 4 | — |
| `EXP.START_TASKBAR` | Partial | Taskbar alignment only. Other Start/taskbar options aren't changed (no verified per-build mechanism). | 1 | Add only verified switches. |
| `PRIV.ADS_ID`, `PRIV.SUGGESTIONS` | Done | My Preferences > Privacy. Suggestions only changes switches present on the PC. | 4 | — |
| `PRIV.DIAGNOSTICS`, `PRIV.SEARCH_WEB`, `PRIV.ACTIVITY` | Done (Settings route) | My Preferences > Privacy > "In Windows Settings" links. | 1 | — |
| `START.INVENTORY` | Done | Tools > Information > Everything that starts with Windows. | 3 | — |
| `START.TOGGLE` | Done | My Preferences > Startup apps (your own apps, on/off). | 3 | Manual E1 (sign out/in). |
| `START.IMPACT` | Blocked | Windows doesn't expose credible per-item impact data to SWAT; not shown. | — | None unless a reliable source appears. |
| `REPAIR.SFC`, `REPAIR.DISM_CHECK`, `REPAIR.DISM_RESTORE`, `NET.FLUSHDNS` | Done (manual check pending) | Tools > Fix Windows: tick several, Run selected once; restore point attempted first for repairs; live output; SFC/DISM repair not killed on cancel. | 8 | Real runs D1–D8. |
| `NET.DIAGNOSTICS` | Done | Tools > Information > Test my connection. | 1 | — |
| `SYS.INFO`, `SYS.DRIVES`, `SYS.HEALTH`, `SYS.RESTORE_STATUS` | Done | Tools > Information > PC details (one combined view). | 5 | — |
| `SYS.RESTORE_CREATE` | Done | Tools > Fix Windows item, and automatic before repairs. Success only if Windows lists a new point. | 4 | Manual D3–D6. |
| `HISTORY.LOG`, `HISTORY.ROLLBACK` | Done | About > Advanced > History and undo. Results screens also have Undo for the batch just run. | 6 | — |
| `DEFAULT.CHROME` | Done (Settings route) | My Preferences > Browser. Counts as "needs your help" with an Open Default apps button; never claims success. | 1 | — |
| `DEFAULT.APPEARANCE` | Done (Settings route) | My Preferences > Windows appearance > Theme and colours link. | — | — |
| `ABOUT.VERSION`, `ABOUT.UPDATE` | Done | About. | 1 | — |
| `CONFIG.EXPORT`, `CONFIG.IMPORT` | Done | My Preferences footer links. | 1 | — |

## One function → one screen → one action

| Function | Screen | Action |
|---|---|---|
| Explorer, taskbar, classic menu, privacy, startup apps, Chrome | My Preferences | Switch + **Apply My Preferences** |
| Export / import preferences | My Preferences | Footer links |
| Temp files, thumbnails, Recycle Bin | Clean & Fix | **Clean Selected** |
| Broken Installed Apps entries | Clean & Fix | Remove selected listings |
| Windows Update leftovers | Clean & Fix | Open Storage settings link |
| Repairs, DNS cache, restore point | Tools | Run selected |
| App updates | Tools | Check for updates → Update selected |
| Uninstall | Tools | Open Installed apps |
| PC details, network test, startup list, installed apps | Tools | Show / Test (read-only) |
| Version, updates, history, logs | About | Check for Updates; Advanced |

Earlier duplicates removed: the separate startup inventory and toggle pages, per-card Scan buttons, the operation queue bar, search/filter chips, the dashboard Scan button, and the standalone settings-link cards for Chrome and diagnostics.

## Deferred (not shown as working controls)
V1.1: Appx debloat, batch uninstall, browser caches, icon cache, file grouping, Recall/Copilot, scheduled tasks, services, power options, Windows Update reset, network stack reset, resource monitors, named profiles. V2: as spec section 10.
