# S.W.A.T. change log

Versions are shown as `v1.0 (YYYY.MM.DD.N)`: the public version, then the build number (build date plus same-day revision). Both are set in `Directory.Build.props`.

## v1.0 (2026.12.28.7)

S.W.A.T. is a small, portable admin tool for Windows 11 and Windows 10 22H2 (Home and Pro, 64-bit). One EXE, no installer.

- **My Preferences:** choose your appearance, File Explorer, privacy, startup and power settings, and apply them together.
- **Clean & Fix:** clear temporary files, browser caches and the Recycle Bin, and remove broken Installed Apps entries.
- **Tools:** check and repair Windows, manage apps, remove old Bluetooth devices and saved network logins, manage mapped drives and test LAN speed between two PCs.

The app has not changed since 2026.12.28.6. This release follows a tidy-up of the repository and documents, and GitHub now keeps only the newest release.

## v1.0 (2026.12.28.6)
Fixes to **Tools > Fix Windows**.

- When a check finds damage S.W.A.T. can repair, the result has a **Fix now** button that runs the repairs in the right order.
- The check now says **Problem found** instead of "Partly done".
- The Windows image is repaired before the system files, which is Microsoft's order.
- Results use the same names as the Tools page.
- A restore point already made that day no longer stops a second repair.

## v1.0 (2026.12.28.5)
First public release.

S.W.A.T. is a free, open source, portable tool for Windows 11 and Windows 10 22H2 (Home and Pro, 64-bit). One EXE, no installer, no account, no ads, no telemetry.

- **My Preferences:** set appearance, File Explorer, privacy, startup apps, power plan and default browser in one go, save them as profiles, and undo.
- **Clean & Fix:** temporary files, picture previews, browser caches, Recycle Bin, broken Installed Apps entries, large and duplicate files.
- **Tools:** Windows repairs, app updates and uninstalls, Bluetooth devices, saved network logins, mapped drives, LAN speed test and PC information.

Changes since 2026.12.28.4:
- The version is shown as v1.0 with the build number in brackets.
- MIT licence added. A copy is included in the download.

## 2026.12.28.4
- **Windows 10 22H2 is now a supported version.** It was tested on a real Windows 10 PC with no problems found, so the "support is new" notice is gone.
- **Fixed: hard-to-read blue buttons.** Button text was using the wrong colour. Contrast went from 1.8:1 to 8.7:1 in dark mode and from 2.7:1 to 6.3:1 in light mode.
- **Dark mode:** scrollbars, tick boxes and the Help/Advanced headers now match the theme.
- **My Preferences** is about a third shorter: one card per section, with an "i" button for more information. Startup apps show readable names (and are sorted by them), and scheduled tasks are labelled. Profile controls sit beside Apply.
- **Tools** has four tabs: Fix Windows, Apps, Network and Information.
- **Clean & Fix** lists items with nothing to clean on one line, and the button shows how much it will free.
- **LAN speed test** has two tabs: "Run a test" and "Let others test this PC". Fixed the cut-off outline around the selected server.
- **About** no longer lists existing features as "coming later", and Help describes the Tools tabs.

## 2026.12.28.3
- **Windows 10 support.** S.W.A.T. now runs on Windows 10 version 22H2 as well as Windows 11 (Home and Pro, 64-bit). It is one app and one download.
- On Windows 10, settings that only exist in Windows 11 are hidden: the classic right-click menu (Windows 10 already has it), taskbar alignment, Start recommendations and the Recall link. File Explorer's start page is called "Quick access", and "Change DNS servers" opens the network status page.
- Built for .NET Framework 4.8, which Windows 10 22H2 and every Windows 11 include (4.8.1 is not part of Windows 10). Still a single portable EXE.
- Until it has been tried on real PCs, Windows 10 shows a note that support is new. The "not tested on this version" notice on other Windows 11 releases has plainer wording.
- 9 new tests.

## 2026.12.28.2
First release published since 2026.12.13.4. It also includes everything listed below for 2026.12.19.1 to 2026.12.28.1: the LAN speed test, Bluetooth device cleanup and the mapped network drive tools.

- **Saved network logins** (`NET.LOGINS`, Tools > Network and connection tools). Lists every server or PC Windows has saved a username and password for, with the username, when it was saved, which mapped drives use it and whether it's connected. **Remove selected** removes only the ticked ones; **Remove all...** removes every listed one. Open connections to those servers are closed first; mapped drives stay mapped. Passwords are never read. This covers servers opened through File Explorer, which the mapped drives window can't show.
- **Fixed: Bluetooth devices could never be removed.** The connected state always read as "unknown", which SWAT treats as not removable.
- **Fixed: disconnecting a drive could close files that were open on it.** SWAT no longer forces a disconnect. It reports that files are open and changes nothing.
- **Fixed: Mapped network drives showed your Windows account as the username** for drives that actually use a saved login.

## 2026.12.28.1
- **New group: Tools > Network and connection tools.** Test my connection, Check a website or port and Test LAN speed moved here from Information, next to the two new tools, so every network tool is in one place.
- **Bluetooth devices** (`NET.BT_REMOVE`). Lists every device paired with this PC (classic and Bluetooth LE) and whether it's connected. Tick old devices and click **Remove selected**, or **Remove all not connected**. Devices that are connected (or whose state Windows doesn't report) can't be ticked, and each device is checked again just before removal. Uses Windows' own pairing API, the same as Settings; no administrator rights needed. The confirmation says removal can't be undone and how to pair again. Afterwards S.W.A.T. checks the devices are really gone.
- **Mapped network drives.** Lists each drive letter, path, whether it's connected, and the username it uses (from the mapping or the saved Windows login). Windows doesn't let apps read saved passwords, so none are shown.
  - **Change login...** for when a password changed and Windows only says there's a problem: closes every open connection to that server (including the hidden one behind "multiple connections to a server... are not allowed"), reconnects the drive with the username and password you type, and saves that login for next sign-in. If the new login is refused, the drive mapping is put back and the old saved login is left alone.
  - **Remove...** disconnects the drive and stops Windows reconnecting it, and optionally deletes the saved login for that server (kept if another drive still uses it). The path is shown so the drive can be mapped again, and both actions are written to the S.W.A.T. log without the password.
  - The password is only passed to Windows. S.W.A.T. never logs, stores or shows it.
- Password boxes now match the app's text box style.
- 26 new tests (drive login order, wrong-password rollback, other servers untouched, saved login kept while shared, error wording, password never logged; Bluetooth ID validation, connected devices never removed, re-check before removal, verify after removal). Read-only checks against the real Bluetooth and drive lists are skipped on the CI build machine.

## 2026.12.27.2
- **LAN speed test results open in their own window** instead of below the controls, where they could fall outside the window. The LAN window keeps a one-line summary with a **Show result** link.
- **Green / amber / red grade.** The result is compared with the slower of the two PCs' network adapters (each PC now tells the other what speed its adapter reports, so both PCs show the same grade). **Good** (green): on a cable at least 70% of the adapter speed and under 2 ms delay; on Wi-Fi at least 45% and under 10 ms, because Wi-Fi reports its best possible rate. **Fair** (amber): 40-70% on a cable (20-45% on Wi-Fi) or a higher delay; the window says this is often other traffic on the network and to try again. **Poor** (red): below that, a long delay, or a cable connection running under 1 Gbit/s (a common sign of a damaged cable, loose plug or old port). Each number has its own coloured dot, word and bar, and the window lists what to check. A test against this same PC is not graded.
- Dedicated servers show the grade word in their recent-tests list.
- Both PCs need this version: the test now exchanges adapter speeds, which older versions don't understand.
- 18 new tests (grading thresholds for cable and Wi-Fi, dropped 100 Mbit/s link, unknown adapter speeds, same PC, same grade on both PCs, adapter-speed encoding).

## 2026.12.27.1
- **LAN speed test: dedicated test server.** A tick box, "Make this PC a dedicated test server", turns the PC into a host anyone on the local network can test against with no PIN. One test runs at a time; other PCs wait in line in arrival order, see "You're next" / "N tests ahead", and their test starts by itself. A PC that gives up or disappears leaves the line. The server keeps running (and lists recent results) until you untick it or close the window.
- **Choosing a server.** The testing PC lists every dedicated server on the network by name, address and state (free / busy, N waiting) and you pick one; with exactly one it is pre-selected. A Refresh link searches again. If two PCs happen to wait with the same PIN, both are listed so you can choose.
- The PIN host is unchanged and still available. A PC can be a PIN host or a dedicated server, not both at once.
- Limits: up to 20 PCs waiting, 2 per PC; 10-minute maximum wait; local-network addresses only; names cleaned before they're shown; discovery answers rate-limited.
- Fixes from an on-screen check: a server reachable through two network adapters (for example Ethernet and WSL) is listed once; a test against this same PC says the data never left the PC instead of reporting it as network speed; the tester section is hidden while this PC is a server.
- CI release build now skips the grouping and LAN adapter tests that read the real machine.
- 13 new tests (duplicate server listing, queue order and messages, leaving the line, full line, per-PC limit, outside-network and wrong-host refusal, stopping with people waiting, listing one/several servers with state, malformed answers, same-PIN choice, name cleaning).

## 2026.12.19.1
- **Tools > Information > Test LAN speed between two PCs** (`NET.LANSPEED`). Run S.W.A.T. on two PCs on the same network: the first clicks **Wait for a test** and shows a **4-number PIN**; the second types the PIN and clicks **Run speed test**. The second PC finds the first automatically (UDP broadcast on the local network); typing `192.168.1.20-4821` works if the network blocks that. About 15 seconds: delay, speed to the other PC, speed from the other PC. Both PCs show the same numbers.
- Safety: listens only while you've clicked Wait (3 minutes, one test, then stops); only accepts connections from private/link-local addresses; stops after 3 wrong PINs; the PIN is proven with an HMAC challenge and never sent; only random test data is sent; no firewall changes are made.
- 31 new tests using real sockets (wrong PIN, lock-out, outside-network refusal, garbage and oversized frames, impostor server, discovery with right/wrong PIN, timeout, stop).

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
- Replaced the dashboard, feature cards, operation queue, search and filters with four places: **My Preferences** (default), **Clean & Fix**, **Tools**, **About**. Each function has one location and one action (see `docs/UI_ACTION_MAP.md`). The old UI is no longer built.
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
`APP.UNINSTALL`, `APP.UPGRADE` (Settings link instead). `START.IMPACT` (no credible data source). See `docs/FEATURE_STATUS.md`.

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
