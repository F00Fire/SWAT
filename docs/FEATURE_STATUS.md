# Feature status (v1.0, build 2026.12.28.6)

Key: **Done** = real handler, support gating, UI in its one location, verification, error handling and automated tests. **Done (Settings route)** = SWAT shows state and opens the official Windows page because there is no verified supported method. **Partial**, **Missing**, **Blocked** and **Unverified** mark features that are not complete or not yet proven.

"Real PC" = exercised read-only on the development PC (Windows 11 Home, build 26300.10251, x64, standard user). No feature has been run on 25H2/26H2 Pro, in a VM, or as a different admin account. Everything that **changes** Windows is therefore **Unverified on the target matrix** even where marked Done; see `TEST_PLAN.md`. Windows 10 22H2 support (2026.12.28.3) is covered by tests with a simulated build. The owner then tested it on a real Windows 10 PC and found no problems.

Automated tests: `dotnet test SWAT.Tests` → 273 passed, 0 failed.

## 6A Cleanup (Clean & Fix)
| ID | Class | Status | Source | Evidence / next action |
|---|---|---|---|---|
| CLEAN.SCAN | C | Done | `App/ViewModels/CleanFixViewModel.cs` | Auto read-only scan on entry; real PC found 612 MB. |
| CLEAN.TEMP | C | Done | `Operations/TempCleanup.cs` | 13 tests (junctions, locks, Unicode, root). |
| CLEAN.RECYCLE | C | Done | `Operations/CleanupFeatures.cs` | Never pre-ticked or remembered. 2 tests. |
| CLEAN.THUMBNAILS | C | Done | same | 1 test. |
| CLEAN.WINUPDATE | C | Done (Settings route) | Clean & Fix link | No `SoftwareDistribution` deletion. |
| CLEAN.BROWSER | E | Done (manual check pending) | `Operations/V14Cleanup.cs` | Cache folders only for Edge, Chrome, Brave, Firefox; skipped while browser is open. Test proves cookies and Login Data untouched. Real PC: found Edge, Chrome, Firefox caches. |
| CLEAN.LARGE | E | Done (manual check pending) | same + `App/DialogsV14.cs` | Opt-in review of Desktop/Documents/Downloads/Pictures/Videos/Music; moves to Recycle Bin. |
| CLEAN.DUPLICATES | E | Done (manual check pending) | same | Size then full SHA-256; one copy always kept (UI and handler). 3 tests. |

## 6B Apps
| ID | Class | Status | Source | Evidence / next action |
|---|---|---|---|---|
| APP.INVENTORY | C | Done | `AppFeatures.cs` + Tools VM | Desktop apps (registry) plus Microsoft Store apps (real PC: 122 packages). No `Win32_Product`. WinGet-only inventory not added. |
| APP.BROKEN_SCAN | C | Done | `BrokenListings.cs` | 4 tests; real PC found 4 candidates. |
| APP.BROKEN_REMOVE | C | Done (manual check pending) | same + `V14Tools.cs` restore | All-users undo now goes through the admin helper with a validated payload (`BrokenListingRestoreFeature`, 2 tests). |
| APP.UNINSTALL | C | Done (manual check pending) | `V14Apps.cs` `AppUninstallFeature` | Runs the app's own registered uninstaller (msiexec `/x {GUID}` or the vendor EXE); refuses rundll32/cmd/scripts; success only if the listing disappears. 2 tests. |
| APP.UPDATES | C | Done | `AppFeatures.cs` | 3 tests. |
| APP.UPGRADE | C | Done (manual check pending) | `ClassicMenuAndUpgrades.cs` | One `winget upgrade --id X --exact` per ticked app. |
| APP.BLOAT_SCAN / APP.BLOAT_REMOVE | E | Done (manual check pending) | `V14Apps.cs` | 20-entry allow-list; protected prefixes (Store, Edge/WebView2, shell, frameworks, security) never offered; current user only; verified absent afterwards. Real PC: 13 removable found. 2 tests. |
| APP.BLOAT_PROVISIONED | X | Blocked | — | Needs VM testing of all-user/new-user effects; not in UI. |
| APP.INSTALL_PRESETS | E | Missing | — | Not started; would reuse WinGet with pinned IDs. |

## 6C Explorer and appearance (My Preferences)
| ID | Class | Status | Source | Evidence / next action |
|---|---|---|---|---|
| EXP.EXTENSIONS / EXP.HIDDENFILES / EXP.HOME | C | Done | `PreferenceCatalog.cs` | Both directions, exact undo, policy lock. |
| EXP.CLASSIC_CONTEXT | C/X | Partial (Unverified visually) | `ClassicMenuAndUpgrades.cs` | Build-gated; user confirms on-screen once per build. The owner's PC shows it On; not yet confirmed via the in-app check. |
| EXP.START_TASKBAR | C/X | Done (manual check pending) | `PreferenceCatalog.cs`, `V14Prefs.cs` | Taskbar alignment, search box mode, Task view button. Widgets not offered (Windows blocks direct changes on recent builds). |
| EXP.THEME | C | Done | `V14Prefs.cs` `ThemePreference` | Light/Dark for apps and Windows; broadcasts `ImmersiveColorSet`. 1 test. |
| EXP.GROUPING | R | Partial (best effort, Unverified on screen) | `Operations/V14Grouping.cs` | One switch in Windows appearance. Switches grouping off in every saved folder view that has it (real PC: 260) and sets a "no grouping" default for the six main folder types. Explorer can group a folder again if you choose Group by later, so SWAT reports "Partly on" and offers Apply again. After applying, SWAT asks you to confirm on screen; "No" undoes it and marks it unavailable on that build. 5 tests. Next: confirm visually on this PC. |
| EXP.FILE_CONTEXT_EXT | not core | Not implemented by design | — | Deliberately left out. |

## 6D Privacy and AI
| ID | Class | Status | Evidence |
|---|---|---|---|
| PRIV.AD_ID | C | Done | Renamed from `PRIV.ADS_ID`; saved choices migrate. |
| PRIV.SUGGESTIONS | C | Done | Only switches present on the PC. |
| PRIV.DIAGNOSTICS | C/X | Done (Settings route) | The optional-data switch is machine-wide and policy-controlled; no verified safe per-user write. |
| PRIV.START_WEB | C/X | Done (Settings route) | Plus verified "Show tips, shortcuts and new apps in Start" switch (`PRIV.START_RECS`). |
| PRIV.ACTIVITY | C/X | Done (Settings route) | Plus verified "Show recently opened files" switch (`PRIV.RECENT_ITEMS`). |
| PRIV.PERMISSIONS | E | Done | Tools > Information read-only overview; real PC read camera/mic/location. |
| PRIV.RECALL | E/X | Blocked / Unverified | Needs a Copilot+ PC to verify presence and snapshot control. Settings link only. |
| PRIV.COPILOT | E/X | Partial | The Copilot app can be removed via preinstalled apps; integration settings route to Windows Settings. |

## 6E Startup and performance
| ID | Class | Status | Evidence |
|---|---|---|---|
| START.INVENTORY | C | Done | |
| START.TOGGLE | C | Done | Your Run/Startup-folder apps in My Preferences. |
| START.TASKS | E | Done (manual check pending) | Non-Microsoft logon/boot tasks as switches; one admin prompt; verified via Get-ScheduledTask. Undo = flip the switch back (Partial reversibility). Real PC: 4 ASUS tasks listed. 2 tests. |
| START.SERVICES | E | Done | Read-only; real PC: 38 third-party services. |
| START.IMPACT | — | Blocked | No credible data source. |
| PERF.POWER | E | Done (manual check pending) | Power plan choice (only shown with 2+ plans); exact undo. Real PC: Balanced/High performance/Power saver. 1 test with German output. |
| PERF.RESOURCE | E | Done | One-second snapshot (CPU via GetSystemTimes, RAM, network). |
| PERF.PROFILES / PREF.MULTI | E | Done | Named profiles in the My Preferences bottom bar; Privacy/Gaming/Workstation presets stage existing switches only. 2 tests. |

## 6F Repairs and network (Tools)
| ID | Class | Status | Evidence |
|---|---|---|---|
| REPAIR.SFC / DISM_CHECK / DISM_RESTORE | C | Done (repairs unverified on a real run) | Classification tests. The owner has run the damage check on a real PC; the two repairs haven't been run yet. |
| REPAIR.UPDATE | E | Blocked (Settings route) | No validated reset sequence; link to Windows troubleshooters. |
| REPAIR.ICON | E | Done (manual check pending) | `ie4uinit -show`. |
| NET.DIAGNOSTICS / NET.FLUSHDNS | C | Done | |
| NET.RESET | E | Done (Unverified) | `netsh winsock reset` + `netsh int ip reset`, admin, restart required; never auto-restarts. Not run on a real PC. |
| NET.DNS | E/X | Done (Settings route) | Link to advanced network settings. |
| NET.PORTCHECK | E | Done | One TCP connection to a user-typed host; input validated. |
| NET.BT_REMOVE | E | Done (Unverified removal) | `Operations/NetworkTools.cs`, `App/BluetoothWindow.xaml`. Listing read-only on the real PC (found one paired classic device, not connected). Removal uses Windows' DeviceInformation.Pairing.UnpairAsync and was not run on a real device; 10 tests with a scripted fake, plus 1 read-only check on the real PC. |
| NET.LOGINS | E | Done (removal not run on a real login) | `Operations/NetworkTools.cs`, `App/NetworkLoginsWindow.xaml`. Listing read-only on the real PC (5 saved logins shown). Remove tested with a fake drive layer. |
| NET.DRIVES | E | Done (Unverified changes) | `Windows/NetworkDriveApi.cs` (WNet + Credential Manager), `Operations/NetworkTools.cs`, `App/NetworkDrivesWindow.xaml`. Listing read-only on the real PC (no drives mapped there). Change login and Remove were not run against a real server; 14 tests with a fake drive layer, plus 1 read-only check on the real PC. |

## 6G Maintenance and history
| ID | Status | Evidence |
|---|---|---|
| SYS.INFO / SYS.DRIVES / SYS.RESTORE_STATUS / SYS.RESTORE_CREATE | Done | |
| SYS.SMART | Partial | Health and operational status only; reliability counters (temperature, wear) need administrator access and aren't read. |
| HISTORY.VIEW / HISTORY.UNDO | Done | Paths redacted in logs and exports. |
| SYS.COMPARE | Done | Built into My Preferences (differences shown inline). |
| SYS.SCHEDULE | Done (manual check pending) | Opt-in four-weekly reminder task that only opens SWAT at Clean & Fix. Status read on the real PC; turning it on was not tested. |
| SYS.EXPORT_REPORT | Partial | History export (redacted) exists; no combined system report. |

## Added later
| ID | Status | Evidence |
|---|---|---|
| NET.LANSPEED | Done; the owner ran it between two real PCs and reported it working | `Operations/LanSpeed.cs`, `LanDiscovery.cs`, `App/LanSpeedWindow.xaml`. 65 tests (real sockets, plus grading). Results open in a popup with a green/amber/red grade against the slower adapter; the two-PC run was on build 2026.12.27.1, before the popup was added, so the popup has only been checked by rendering it in the light and dark themes. Waiting line with three or more PCs, two servers at once and guest Wi-Fi have not been tried on real PCs. Single TCP stream, so very fast links (10 Gbit/s) may read low. |

## 6H Defaults, profiles, About
| ID | Status | Evidence |
|---|---|---|
| DEFAULT.CHROME | Done (manual route) | |
| PREF.SAVE / PREF.EXPORT / PREF.IMPORT | Done | Settings migrate from schema 1/2. |
| ABOUT.VERSION / ABOUT.UPDATE | Done | |
| ABOUT.DOCS | Done | About > Help. |
