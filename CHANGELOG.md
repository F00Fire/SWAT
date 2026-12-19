# S.W.A.T. change log

Version format: `YYYY.MM.DD.N` (build date plus same-day revision). The version is set once in `Directory.Build.props`.

## 2026.12.13.4
- **My Preferences > Windows appearance: Never group files in folders** (`EXP.GROUPING`, best effort). Turns grouping off in saved folder views that group and sets a no-grouping default for the main folder types; exact undo; on-screen check after applying (a "No" undoes it). 6 new tests (5 logic, 1 read-only check of this PC's folder views).

## 2026.12.13.3 - Full scope (spec v1.4)
Same four screens; every new feature has one location (`docs/UI_ACTION_MAP.md`).
- **Clean & Fix:** browser cache per installed browser (cache only, skipped while open); "Review large and duplicate files" (SHA-256 duplicates, one copy always kept, moved to Recycle Bin); all-users broken listings can now be undone through the admin helper.
- **My Preferences:** taskbar search, Task view button, colour mode, recently opened files, Start recommendations, power plan, scheduled startup tasks; named profiles with Privacy/Gaming/Workstation presets.
- **Tools:** real app uninstall (each app's own uninstaller, verified); remove preinstalled apps (allow-list, current user); rebuild icons; reset network settings; services, app permissions, resource snapshot, website/port check; opt-in monthly reminder; links for Windows Update troubleshooter and DNS servers.
- **About:** offline Help.
- **Engine:** PowerShell only via encoded SWAT-built scripts; validated payloads for the admin helper; Recycle Bin mover; log/export path redaction; settings schema 3 with migration (`PRIV.ADS_ID` → `PRIV.AD_ID`).
- 151 automated tests (was 124), including 6 read-only checks against real Windows.

## 2026.12.13.2 - Simplicity-first UI (spec v1.3)

### Interface
- Replaced the dashboard, feature cards, operation queue, search and filters with four places: **My Preferences** (default), **Clean & Fix**, **Tools**, **About**. Each function has one location and one action (see `docs/STATUS.md`). Old UI kept, uncompiled, in `archive/ui-v1.0/`.
- My Preferences: plain switches and choices grouped as Windows appearance, File Explorer, Privacy, Startup apps, Browser. Saved choices persist and are compared with Windows on every launch. **Apply My Preferences** applies in one click and shows applied / already correct / need your help, one Restart File Explorer button, Done, Details and Undo changes.
- Clean & Fix: read-only scan starts automatically; one **Clean Selected** with one confirmation; remembers deliberately ticked categories (never the Recycle Bin).
- Tools: one batch of selected repairs; app updates; uninstall via Windows; read-only information.
- Export/Import My Preferences (ids and options only; import previews and never applies).
- Themed drop-downs and links; destructive confirmations focus Cancel.

### New V1 features
- `APP.BROKEN_SCAN` / `APP.BROKEN_REMOVE`: find and remove broken Installed Apps listings (listing only; exact undo; all-users entries via one UAC prompt, re-verified by the helper).
- `EXP.CLASSIC_CONTEXT`: classic right-click menu switch with a one-time "did it work?" check per Windows build.
- `APP.UPGRADE`: update only the apps you tick, one WinGet call each.

### Engine
- Preferences model (`IPreference`) on top of the existing engine; settings can now be applied in both directions.
- Picked items are passed to the administrator helper as validated, size-limited choices.
- History can undo any registry-backed change from its saved snapshot.
- 124 automated tests (was 104).

## 2026.12.13.1 - Milestone 3

### Testing feedback fixed
- Window background now follows the theme (was white because the window style did not apply to derived windows). Cards are a slightly lighter grey than the window.
- Card checkboxes now read "Select" with a tooltip. The Review window explains why the confirmation box must be ticked.
- Temp cleanup reports **Failed** ("Nothing was deleted") instead of Partial when every eligible file was locked.

### Engine
- Administrator actions: one UAC prompt per approved batch starts a short-lived hidden helper (`SWAT.exe --worker`). Allow-listed ids only, `NeedsAdmin` features only, validated arguments, per-run pipe restricted to the user and Administrators. Declined prompt = Skipped, nothing changed.
- Restore point stage before system-altering admin batches (on by default; batch stops if it fails unless the user chooses to continue).
- Live tool output in the Run window; honest cancel ("Cannot safely interrupt" for SFC/DISM repair).
- User-confirmed "Restart Explorer..." button when a change needs it.
- Choice lists inside cards (used by startup toggle).
- Save/Load selection (CONFIG.EXPORT / CONFIG.IMPORT).
- "Scan this PC" no longer runs network checks.

### New features
`SYS.HEALTH`, `SYS.RESTORE_STATUS`, `SYS.RESTORE_CREATE`, `CLEAN.RECYCLE`, `CLEAN.THUMBNAILS`, `CLEAN.WINUPDATE` (Settings link), `CLEAN.SCAN`, `APP.INVENTORY`, `APP.UPDATES`, `EXP.HOME`, `EXP.START_TASKBAR` (taskbar alignment), `PRIV.ADS_ID`, `PRIV.SUGGESTIONS`, `PRIV.DIAGNOSTICS` / `PRIV.SEARCH_WEB` / `PRIV.ACTIVITY` (Settings links), `START.TOGGLE`, `REPAIR.SFC`, `REPAIR.DISM_CHECK`, `REPAIR.DISM_RESTORE`, `NET.DIAGNOSTICS`, `NET.FLUSHDNS`, `DEFAULT.CHROME` and `DEFAULT.APPEARANCE` (Settings links).

### Not done in this milestone
`APP.UNINSTALL`, `APP.UPGRADE` (Settings link instead). `START.IMPACT` (no credible data source). See `docs/FEATURE_MATRIX.md`.

### Tests
104 automated tests (was 56): elevation protocol over a real named pipe (refusals, not elevated, bad ids), restore-point stop/continue, SFC/DISM classification and no-kill rule, Recycle Bin, thumbnail safety, app inventory filtering, WinGet parsing, privacy switch presence rule, startup toggle exact restore, profile validation, catalog completeness, plus read-only checks of the new Windows adapters on the real PC.

## 2026.12.12.1 - first working build (Milestones 1 and 2)

### Foundation (Milestone 1)
- Solution `SWAT.sln`: `SWAT.Core`, `SWAT.Windows`, `SWAT.Operations`, `SWAT.App` (WPF), `SWAT.Tests`. .NET Framework 4.8.1, x64, portable single EXE (assemblies embedded at build time with Costura.Fody).
- Typed feature contract: metadata, `Detect`, `Preview`, `Apply`, `Verify`, `PreviewRevert`, `Revert`. UI is generated from feature metadata. No executable commands in metadata.
- Operation engine: detect, capture exact before-state, apply, capture after-state, verify, journal. One mutating batch at a time. Journal written before and after each step; unfinished operations are marked `Interrupted` on the next start.
- Local data under `%LOCALAPPDATA%\SWAT\` (logs, backups/journals, settings) with restricted permissions. Nothing is written next to the EXE.
- Support evaluation: Windows 11 build, edition (Home/Pro), architecture, elevation. Per-feature build and edition gates. Policy-managed settings are left alone.
- WPF shell: sidebar, global search, risk and state filters, feature cards (risk, scope, reversibility, restart, state), operation queue with review, confirmation, progress, cancel and results, History & Restore, About.
- Light, dark and high-contrast themes (follows Windows). Per-monitor DPI aware. Keyboard navigation and automation names.
- About: date-format version, build date, compatibility, privacy, limitations, **Check for Updates** (opens https://andrewcheyne.com/downloads/ only when clicked).
- Rolling log files (30 days, 2 MB/day cap), Open Logs, Clear SWAT Logs, history export.
- Runs as the current user (`asInvoker`). No elevation at launch. No telemetry, ads, network calls or background service.

### Features (Milestone 2 vertical slice)
| ID | What it does |
|---|---|
| `SYS.INFO` | Read-only Windows and hardware summary |
| `SYS.DRIVES` | Read-only drive usage (network drives listed, not scanned) |
| `EXP.EXTENSIONS` | Show file name extensions. Exact restore. |
| `EXP.HIDDENFILES` | Show hidden files and folders. Exact restore. |
| `CLEAN.TEMP` | Delete old files from the user temp folder. Per-file, skips recent/in-use/system files and links. Irreversible. |
| `START.INVENTORY` | Read-only list of startup apps (Run keys, Startup folders) with enabled state and signer |
| `HISTORY.LOG` | History & Restore page, log export |
| `HISTORY.ROLLBACK` | Exact restore of supported settings, with external-change warning |

### Tests
- 56 automated tests (xUnit): engine, exact rollback (absent values, types, external change), idempotence, access failure, cancelled batch, interrupted journal, one-batch-at-a-time, temp-cleanup safety (junctions, locked files, Unicode, root protection, cancellation), support evaluation, startup parsing, manifest serialisation, and the real registry adapter against a scratch key.
