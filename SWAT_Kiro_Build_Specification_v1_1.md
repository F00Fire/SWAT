# S.W.A.T. — Product Requirements & Technical Build Specification

**Product:** Simple Windows Administration Toolkit (S.W.A.T.)  
**Status:** Approved direction for Kiro implementation; simplicity-first UX amendment incorporated; implementation details to validate on actual supported builds  
**Specification date:** 12 December 2026  
**Revision:** 1.1 — simplicity-first UX and saved preferences  
**Initial version format:** `2026.12.12.1` (update build date and increment revision for each release)  
**Owner/project website:** Andrew Cheyne — `https://andrewcheyne.com/downloads/`

## 0. Instructions to Kiro — start building

Build the **first working Windows 11 desktop application**, not merely a concept or mock-up. Follow the requirements below, in the order shown. Implement a working, compiled vertical slice early, then grow it into the V1 release. Where an operation is unsafe, undocumented, edition-restricted, or impossible to verify on the test machine, **show it as Unsupported / Requires manual action / Deferred**, not a fake working toggle. Do not silently substitute risky registry hacks for supported Windows APIs.

**Deliverables:** working Visual Studio solution and source; build/run README; portable release EXE; feature registry with real detection and execution handlers; operational logs/backups/rollback; automated tests for handlers; manually verified test checklist; documented limitations. Keep a change log of every functional addition.

No account, ads, SWAT telemetry, background agent or installer required for V1. Do **not** start deleting files or modifying Windows when the application opens; scans are read-only, and changes require explicit user actions.

## 1. Product objective and non-negotiables

A small, easy-to-use Windows 11 utility that lets people **set up Windows according to their preferences in a few clicks**. Cleanup, diagnostics and repairs support this goal but must not dominate the experience. Users must never need to learn PowerShell, registry editing, operation queues or multiple utilities.

1. **Simple above all:** choose preferences once, press **Apply My Preferences**, receive a short result. Plain-English labels and sensible defaults; advanced details are optional. No command-line expertise.
2. **Transparent:** report current state, proposed action, risk, estimated impact, required privileges and any restart.
3. **Safe by default:** do not choose Moderate or Advanced changes on a new install on the user’s behalf; user-saved preferences may be displayed as selected but never auto-execute. Never delete personal data without clear confirmation.
4. **Verifiable:** inspect state before and after an operation; distinguish complete, partial and failed outcomes.
5. **Reversible where feasible:** preserve exact prior settings, not just a generic “Windows defaults” guess.
6. **Quiet:** no autostart, always-on service, notifications or internet calls unless the user explicitly requests them.
7. **Extendable:** UI is generated from feature metadata, while execution uses allow-listed, strongly typed code handlers. Architectural sophistication must stay hidden from ordinary users.

**Out of scope:** registry cleaner/scoring, fake RAM boosting, permanently disabling Windows security or Windows Update, automatic removal of essential services, forced default-browser changes, guaranteed anonymity, and blind deletion of files outside explicitly supported cleanup targets.

## 2. Decisions fixed for the initial build

| Area | V1 decision |
|---|---|
| Platform | Windows 11 **Home and Pro, 25H2 and 26H2**, x64; detect and gracefully report other versions/architectures; 24H2/26H1 may be additionally tested but not promised. |
| UI | **C# WPF**, Windows 11-inspired styling, simple preference-first main screen and minimal navigation. |
| Framework | **.NET Framework 4.8.1**, already present on supported Windows 11 builds; avoid requiring another runtime installer. |
| Distribution | **Portable executable** with embedded assets and minimal dependencies; target one EXE where technically feasible, but correctness/security take precedence over arbitrary file-size goals. |
| Elevation | Normal user **asInvoker** at launch. Elevate only an explicitly selected operation or approved batch requiring administrator rights. |
| Local data | `%LOCALAPPDATA%\SWAT\` for settings/logs/backups; do not write next to the portable EXE. |
| Remote access | None. Offline by default. Network only when deliberately checking updates, running WinGet, or using a repair that needs downloads. |
| Updating SWAT | About > **Check for Updates** opens `https://andrewcheyne.com/downloads/` in the default browser; do not scrape/infer versions unless a versioned update feed is later supplied. |
| Default browser | If Chrome is installed, open the appropriate Windows default-apps UI for the user; never silently change user associations. |
| Locale | English UI for V1; all displayed sizes, dates and errors formatted according to the current Windows locale. |
| ARM64 | Detect and show unsupported for any untested native/interop operations; plan formal support later. |
| Code signing | Can be omitted for private test builds. Before public distribution, code-sign the EXE and verify provenance; do not bypass SmartScreen. |

**Supported OS targeting note:** do not equate marketing names with exact functionality. Check actual OS build, edition, availability and policies **per feature**. Features can be `Available`, `AlreadyConfigured`, `Unavailable`, `ManagedByOrganisation`, `NotApplicable` or `Unknown`.

## 3. UX and navigation — simplicity is the highest priority

**Non-negotiable product experience:** SWAT is primarily a **“make Windows how I like it”** application, NOT a dashboard-heavy system administrator console. The normal path is **Open -> Choose/Review preferences -> Apply My Preferences -> Done**. Aim for no more than three meaningful user actions after launch to apply previously configured settings. No setup wizard is required to use the app.

**Main screen (default): `My Preferences`.** A single, uncluttered, vertically scrolling screen of plain-English switches grouped under a few understandable headings: Windows appearance, Explorer, Privacy, Startup and Browser. Each switch shows the user's desired state and, when useful, whether Windows currently matches it. Do not expose registry paths, admin markers, technical statuses, risk terminology, logs or dependency graphs by default. Provide an unobtrusive `More info` affordance for explanations and limitations. Show only implemented, currently relevant controls; unsupported options are omitted from the main screen or indicated briefly as unavailable if necessary to explain a mismatch.

**Primary button: `Apply My Preferences`.** Enable when some selected preferences differ from verified Windows state. On click, show a **concise** review containing only real changes and any unavoidable side effects; then apply as one coherent batch. Do not force an additional review of every harmless operation. An operation requiring explicit confirmation (permanent deletion, uninstall, network reset, potentially harmful change) is separated from this convenience batch, clearly identified, and never silently included. Ask for UAC only if a selected change needs it.

**After applying:** Show an easy-to-read result: `X settings applied`, `Y already correct`, `Z need your help`, with a short list of anything requiring manual action or restart. Offer `Done` as the primary exit, plus small `Details` / `Undo changes` links where supported. Never show a fake success when Windows ignored the change. Preserve the specific previous values for real rollback.

**Preference persistence (required in V1, not a V1.1 feature):** Save the user's chosen preference values in `%LOCALAPPDATA%\SWAT\settings.json`, separately from measured Windows state. On reopening, show their saved preferences, compare to actual state, and offer `Apply My Preferences` again. Never automatically execute changes at launch. Include simple **Export My Preferences** and **Import My Preferences** options to reapply the same setup to another Windows PC. Imported selections are previewed and are not applied until the user clicks the primary button. Do not export secrets or device-specific data.

**Secondary navigation (keep minimal):** `My Preferences` (default), `Cleanup`, `Tools` (applications, repair, diagnostics and startup controls when not shown as preferences), and a small `Settings/About` area. Put History, backups, technical logs, operation queue, risk filters, compatibility detail and advanced features in an optional `Advanced` or `Details` view; do not give every engine category a permanent sidebar entry. If a separate full dashboard or a complex sidebar makes the core task harder, **do not build it**.

**Cleanup:** One clear `Scan` button, straightforward categories and actual measurable reclaimable sizes, then `Clean Selected` with a readable deletion confirmation. Keep Cleanup separate from applying user preferences, since deletion is not generally reversible. No personal-file or browser-session deletion by default.

**Power-user functionality:** Search, diagnostic output, advanced settings, detailed risk badges, per-operation results and rollback controls remain available as progressive disclosure. They are not first-run requirements. Technical implementation can still use the robust data-driven engine and operation queue internally.

**Language and feedback:** Avoid jargon like `HKCU`, `DISM`, `Appx`, `elevation` or `Shell Bags` on primary screens. Prefer `Show file extensions`, `Reduce Windows suggestions`, `Run Windows repair`, `Administrator permission needed`. Never show unverifiable PC-health scores, simulated performance gains or fabricated estimates. Keep the UI responsive while work is running. Offer a single combined restart prompt at the end if required; no automatic restart, sign-out or Explorer restart.

**Examples of preferences the product must make easy to express:** show file extensions, show hidden files, chosen File Explorer opening location, reduce suggestions/advertising ID where supported, startup application choices and Chrome default-browser instructions. **Do not assume these are all enabled by default**; let the user decide. Classic context menu and file-grouping options are experimental/deferred and only appear when actually implemented and tested.

**UX acceptance tests:** (a) a first-time user can choose and apply two supported Windows preferences without entering an advanced screen; (b) a returning user can reapply a stored preference in no more than three meaningful actions; (c) a user can understand incomplete/manual steps without reading logs; (d) with zero eligible changes, the interface simply says `You're all set` and doesn't encourage unrelated tweaks; (e) import/export retains choices but never silently runs them; (f) screen remains useful at 1280×720 and 150% scaling.

## 4. Risk and safety contracts

**Safe:** read-only operations, reliably scoped cleanup, or clearly reversible low-impact changes. Safe does not mean unconfirmed permanent deletion: every actual deletion needs a review screen.

**Moderate:** modifies UI/privacy/startup/power/network state. Never chosen by SWAT automatically on first run; a previously user-selected saved preference may remain selected on later runs, but is never applied automatically. Must preserve original state and verify the new one.

**Advanced:** app removal, Windows repair, update-component/network resets, system-wide policy or potentially disruptive changes. Requires a separate confirmation screen stating exact targets and consequences.

**Backups and rollback:**
- Before each mutating batch, capture **operation-specific** settings and registry values (including *absence* of the original key/value) to a timestamped, versioned, locally stored manifest. Secure backup folders against untrusted modification.
- On the first eligible system-altering session, attempt a Windows restore point if System Restore is enabled and the request is permitted. Windows can restrict restore point frequency, normally to one per 24 hours. **Do not report success without verifying creation.**
- Restore points are supplemental protection, **not** individual tweak rollback and not guaranteed available. Allow continuation after an explicit warning if a restore point cannot be created; preserve per-operation backups where supported.
- Never claim full rollback for permanent cache deletion, emptied Recycle Bin, software uninstall, DISM repair or network resets. Show `Not reversible` or `Manual recovery` where appropriate.
- Use exact before-state data when reverting, preserve data types, handle values that were absent, and verify the result. Detect external changes since the SWAT action and warn instead of overwriting them blindly.
- Record skipped items and access errors individually; **never silently fail**. Never follow directory junctions/reparse points outside an allowed target; do not clear user documents/downloads/photos or active application profiles.

## 5. Feature definition and execution model

Every feature must declare at least:

```text
Id, Category, Name, Description, HelpText, VersionIntroduced,
RiskTier, Scope (CurrentUser/Machine), SupportedEditions, Min/MaxBuild,
Prerequisites, Dependencies, Conflicts, NeedsAdmin, RestartType,
Reversibility (Full/Partial/None/Manual), DefaultSelected,
Detect(), Preview(), Apply(), Verify(), Revert() [when applicable]
```

**Technical rule:** metadata can be JSON, but it must not contain executable commands or user-editable PowerShell snippets. Handlers must be typed, allow-listed implementation classes. The UI and queue should work identically for built-in and future feature definitions. `Detect` must not change Windows state; `Verify` must independently confirm the intended result.

Use stable IDs like `CLEAN.TEMP`, `EXP.EXTENSIONS`, `PRIV.ADS_ID`. Operation objects must include targets, reason, requirements, before/after, bytes affected if measured, duration, status, stdout/stderr or diagnostic details, verification and recovery metadata.

## 6. V1 feature-by-feature acceptance contracts

Legend: **S** Safe, **M** Moderate, **A** Advanced; `U` current user; `E` elevated. Where an operation is marked `U/E`, detect its actual privilege need, elevate only when necessary. All operations require a supported OS/build check and independent verification.

### 6A. Cleanup

| ID | Feature | Risk / permission | Detect & preview | Apply & verify | Recovery / limits |
|---|---|---|---|---|---|
| `CLEAN.TEMP` | User temporary files | S / U | Enumerate only approved user temp roots; show count and estimated size; exclude files recently changed/in use and reparse points. | Delete approved files individually, skip locks and errors, rescan for bytes actually recovered. | File deletion irreversible. List skipped targets; never delete the temp root. |
| `CLEAN.RECYCLE` | Recycle Bin | S / U; explicit deletion confirmation | Read Windows Recycle Bin contents/size where available. | Invoke supported Shell operation and verify count/space best effort. | Irreversible; ask clear confirmation even when preselected. |
| `CLEAN.THUMBNAILS` | Thumbnail cache | M / U | Determine cache availability and size using approved user-scoped cache files. | Use supported cleanup method; close/refresh Explorer only with consent; verify cache reduction. | Cache rebuilds. Do not delete unrecognised Explorer databases. |
| `CLEAN.WINUPDATE` | Windows Update leftovers | M / U or E, method-dependent | Show whether Windows-supported cleanup is available; show size only if accurately measurable. | Launch Windows Storage/Temporary Files cleanup or supported servicing interface. Do **not** manually delete `SoftwareDistribution` during routine cleanup. | May be OS-managed or require restart; do not claim reclaimed bytes SWAT cannot verify. |
| `CLEAN.SCAN` | Cleanup space preview | S / U | Read-only scan across the approved cleanup categories, each size labelled estimated or unavailable. | No modification. | Unsupported categories remain visible as unavailable. |

**Defer until V1.1:** browser caches (browser closed; never clear cookies/bookmarks/passwords by default); verified orphaned uninstall-list entries (distinct from uninstall); standalone icon cache rebuild. **V2:** duplicate/large file finder with manual review only.

### 6B. Applications

| ID | Feature | Risk / permission | Detect & preview | Apply & verify | Recovery / limits |
|---|---|---|---|---|---|
| `APP.INVENTORY` | Installed apps list | S / U | Enumerate `HKCU/HKLM` uninstall entries, correct 32/64-bit registry views, plus applicable Appx registrations; dedupe and show publisher/version/source where known. | Read-only. | Do not use `Win32_Product` (can trigger MSI repair). Never confuse missing display names with absent packages. |
| `APP.UNINSTALL` | Standard app uninstall | A / U or E | Show exact selected app, publisher, source and its known uninstall mechanism; warn if a package is shared or protected. | Invoke Windows/WinGet-approved uninstall workflow with confirmation; rescan presence. | Not guaranteed reversible; removal is never part of automated cleanup. |
| `APP.UPDATES` | Available WinGet updates | S / U | Detect WinGet/App Installer availability; list upgradeable packages and versions, mark unknown IDs. | Read-only scan by default. | Gracefully explain missing WinGet, sources requiring agreements or network errors. |
| `APP.UPGRADE` | User-selected application update | M / U or E | Preview app IDs, versions, download/permission implications. | Execute selected WinGet package upgrades; capture exit code/output; rescan versions. | Do not silently run `upgrade --all`; updates might be irreversible. |

**V1.1 Bloatware:** curated removable Appx **allow-list** scoped to the current user by default; list package description, publisher, user scope and dependencies; protected packages never selectable (Store, Shell Experience, Explorer dependencies, Edge/WebView2, frameworks/runtimes, security components). Use supported Appx mechanisms, not deleting `WindowsApps` files. Provisioned/all-user package removal is a separate Advanced capability requiring additional testing and confirmation, not implicit in current-user removal. Detect absence after removal, show reinstall route if known, do not promise automatic restoration.

### 6C. Explorer and UI

| ID | Feature | Risk / permission | Detect & preview | Apply & verify | Recovery / limits |
|---|---|---|---|---|---|
| `EXP.EXTENSIONS` | Show file name extensions | M / U | Read supported current-user Explorer setting and note if managed. | Set desired state, notify shell as appropriate, independently read back. | Restore captured exact value/absence. |
| `EXP.HIDDENFILES` | Show hidden files | M / U | Detect state; explain that this does not necessarily expose protected OS files. | Set, refresh shell as needed, read back. | Restore exact previous state. |
| `EXP.HOME` | File Explorer default opening page | M / U | Read supported current-user options offered by detected build. | Change only to a build-supported setting; verify it. | Restore original. |
| `EXP.START_TASKBAR` | Start/taskbar recommendations and available shortcuts | M / U where supported | Detect only **verified** build-specific settings; unavailable options open corresponding Windows Settings page. | Apply only known supported controls; otherwise manual Settings deep link. | Never advertise a toggle that is just an unverified registry guess. |

**V1.1:** experimental classic context menu (build-gated, reversible, explicit warning); per-folder grouping and Shell Bags (best effort, no guarantee of global persistence); context-menu extension inventory later. Explorer restart must be an explicit user-triggered action.

### 6D. Privacy and AI

| ID | Feature | Risk / permission | Detect & preview | Apply & verify | Recovery / limits |
|---|---|---|---|---|---|
| `PRIV.ADS_ID` | Windows advertising ID | M / U | Detect user setting using a validated method and edition/build checks. | Change setting and verify; provide Settings route if no reliable programmatic method exists. | Restore exact original state if SWAT changes it. |
| `PRIV.DIAGNOSTICS` | Optional diagnostic data | M / U/E depending on route | Detect whether user-editable, policy-managed or edition-limited; distinguish **Required** vs **Optional**. | Only use supported mechanisms; otherwise open Diagnostics & feedback settings. | Do not promise zero telemetry or override organisation policy. |
| `PRIV.SUGGESTIONS` | Tips, suggestions and personalised experiences | M / U | Separate independently supported switches; show original values. | Change only a verified switch; verify one by one. | Independent rollback per switch. |
| `PRIV.SEARCH_WEB` | Start/Search web results | M / U if verified | Check current build and documented mechanism before enabling direct switch. | If not verified for this build, offer Settings/manual guidance and state no change performed. | No blanket undocumented registry hacks. |
| `PRIV.ACTIVITY` | Activity history/privacy dashboard | S / U when launching Settings | Show relevant OS controls with detection where feasible. | Open official privacy Settings page; only classify as “changed” if SWAT actually applied/verified a change. | Never erase user history silently. |

**V1.1:** Recall presence and snapshot configuration only on eligible devices; separate snapshot disable from optional feature removal, which can delete stored data. Copilot detection must distinguish application, integration, and policy; no blanket uninstall of shared AI runtimes. App privacy permissions overview may route to Windows Settings where there is no supported API. Organisation-managed controls must appear locked rather than bypassed.

### 6E. Startup and performance

| ID | Feature | Risk / permission | Detect & preview | Apply & verify | Recovery / limits |
|---|---|---|---|---|---|
| `START.INVENTORY` | Startup inventory | S / U | Read current-user/machine registry Run entries in appropriate views and Startup folder shortcuts; show command, publisher/signature when available, source and enabled/unknown state. | Read-only. | Never run entries to inspect them. |
| `START.TOGGLE` | Disable/restore supported startup item | M / U/E | For each **supported** source, preview exact item and reversible disable strategy. | Disable **without deleting**, using a tested mechanism; verify Windows startup state. | Restore original item/metadata; if reliably reversible control is unavailable, show unsupported. |
| `START.IMPACT` | Startup impact | S / U | Display impact only if Windows exposes credible measurements; otherwise `Not available`, not invented speed estimates. | Read-only. | N/A. |

**V1.1:** Task Scheduler startup tasks, targeted service inventory (read-only initially), supported power settings. Never automatically disable security, backup, driver, audio or Windows Update services. **V2:** opt-in gaming/workstation profiles with measured effects, per-setting previews and rollback.

### 6F. Repairs and network

| ID | Feature | Risk / permission | Detect & preview | Apply & verify | Recovery / limits |
|---|---|---|---|---|---|
| `REPAIR.SFC` | System File Checker | A / E | Show command and possible duration, warn about system repair. | Run `sfc /scannow` on demand; capture streamed output and exit/result text; report completed/repaired/unresolved. | Cannot fully revert file repairs; never auto-run at startup. |
| `REPAIR.DISM_CHECK` | Component health check | S / E | Detect DISM availability, explain diagnostic nature. | Run `DISM /Online /Cleanup-Image /CheckHealth`, capture output and classify findings. | Read-only check. |
| `REPAIR.DISM_RESTORE` | Repair Windows image | A / E | Show prerequisites, possible Windows Update/network use and warning. | Run `DISM /Online /Cleanup-Image /RestoreHealth`; stream output and final status. | Repairs are not individually reversible. |
| `NET.DIAGNOSTICS` | Network diagnostics | S / U | Detect adapters, IP/DNS settings and network status without exposing secrets. | User-triggered local tests; show clear latency/failure results. | No modification. |
| `NET.FLUSHDNS` | Flush DNS cache | M / U/E as required | Explain temporary loss of cached DNS and need for network re-resolution. | Use Windows supported DNS flush command/API; verify exit status; never present it as an internet speed boost. | Cache rebuilds; cannot restore prior cache. |

**Cancellation:** permit cancellation request, but distinguish “requested” vs “terminated”; do not abruptly kill DISM/SFC in ways that can leave servicing incomplete. Show `Cannot safely interrupt at this stage` when applicable. Do not fabricate percent completion from console output. **V1.1:** Windows Update reset, winsock/network-stack reset, icon cache repair; show explicit restart and disconnection warnings.

### 6G. Maintenance and diagnostics

| ID | Feature | Risk / permission | Detect & preview | Apply & verify | Recovery / limits |
|---|---|---|---|---|---|
| `SYS.INFO` | Windows and hardware summary | S / U | Show Windows edition/build, CPU, installed RAM, architecture, GPU when available, boot uptime and privilege state. | Read-only. | Missing data shown as unavailable. |
| `SYS.DRIVES` | Drive usage | S / U | List volumes, total/free space, file system and drive type when exposed. | Read-only. | Never infer SMART health from free-space percentage. |
| `SYS.HEALTH` | Drive health | S / U/E if required | Query documented storage status/reliability data where supported; show `Not supported` when SMART/health is inaccessible. | Read-only. | No fabricated “good” health on unknown devices. |
| `SYS.RESTORE_STATUS` | System Restore status | S / U/E as required | Show protection enabled/disabled/unknown and restore point availability where obtainable. | Read-only. | If disabled, do not quietly enable protection. |
| `SYS.RESTORE_CREATE` | Create restore point | M / E | Preview scope; explain Windows throttling and enabled-protection requirement. | Use supported Windows restore point API, check real result, link to Windows recovery settings. | Creation may be skipped/blocked; never claim one exists without confirmation. |
| `HISTORY.LOG` | Operations history | S / U | List operations, timestamps, before/after, status, warnings and backup references. | Read-only, plus explicit manual log export. | Minimise personal data in logs and support clearing SWAT logs separately. |
| `HISTORY.ROLLBACK` | Restore supported settings | M / U/E as needed | Preview each targeted prior value, current conflicting changes and unavailable backups. | Revert only exact supported settings, verify and record as new history entry. | Warn about externally modified values; never advertise restoration of permanently deleted files/apps. |

**V1.1:** system resource monitors. **V2:** optional scheduled maintenance; no persistent process/service in initial releases.

### 6H. Defaults, personalisation and About

| ID | Feature | Risk / permission | Detect & preview | Apply & verify | Recovery / limits |
|---|---|---|---|---|---|
| `DEFAULT.CHROME` | Set Chrome as default browser | S / U (manual) | Detect Chrome installed; tell user Windows requires user interaction. | Open supported Windows Default Apps screen for Chrome; **do not claim completion until externally observable**. | SWAT does not silently change browser associations. |
| `DEFAULT.APPEARANCE` | Theme/personalisation shortcuts | S / U (manual) | Show current relevant theme mode where available. | Open Windows Personalisation Settings. | No unsupported tweaks. |
| `CONFIG.EXPORT` | Export SWAT configuration | S / U | Show export scope, exclude secrets, private paths and logs unless specifically chosen. | Write versioned JSON settings/profile metadata. | Does not export complete Windows state. |
| `CONFIG.IMPORT` | Import SWAT configuration | M / U | Parse, validate schema, show proposed diffs; do **not** auto-apply. | Populate the saved preferences after a concise difference summary; apply only after the user clicks `Apply My Preferences`. | Unsupported/conflicting items remain unselected. |
| `ABOUT.VERSION` | Version and About | S / U | Show exact release, build date, OS compatibility and project website. | No modification. | N/A. |
| `ABOUT.UPDATE` | Manual update check | S / U | User clicks Check for Updates. | Open `https://andrewcheyne.com/downloads/` using default browser; if a structured feed is added later, verify authenticity before consuming it. | Never download and run arbitrary binaries or claim an update exists without evidence. |

**V1 required:** save the individual selected settings locally between sessions; export/import those preferences for other PCs (simple JSON profile). **V1.1:** multiple named profiles and switching between them. **V2:** optional guided new-PC setup and app installation presets.

## 7. Engineering design

### 7.1 Proposed solution layout

```text
SWAT.sln
  SWAT.App/                 WPF UI, ViewModels, themes, icons, resources
  SWAT.Core/                Feature contracts, enums, queue, validators, models
  SWAT.Windows/             Win32/registry/filesystem/PowerShell/WinGet adapters
  SWAT.Operations/          Individual strongly typed feature handlers
  SWAT.Tests/               Unit and component tests with fake OS adapters
  docs/                     Build, feature matrix, limitations, test plans
```

Do not over-engineer the first vertical slice. The folder names are illustrative; maintain clean separation of UI from Windows modification code.

### 7.2 Execution flow

`Detect -> Preview -> Validate prerequisites/conflicts -> Capture before-state -> Confirm -> Elevate if needed -> Apply -> Verify -> Log -> Offer rollback/restart as appropriate.`

- Run scans and long operations asynchronously so the WPF interface stays responsive. Enforce one mutating batch at a time; independent read-only queries may be parallel with appropriate throttling.
- Never run user-supplied or feature-metadata PowerShell as unrestricted elevated input. Use typed operation IDs and validated parameters; do not expose a generic privileged “execute command” endpoint.
- Use least privilege. If elevation is required, start a **short-lived**, verified elevated worker for allow-listed actions. Protect any interprocess channel against arbitrary local callers; ensure a user-writable portable EXE/dependency is not silently trusted as a privileged plugin. If a secure helper is not yet implemented, fall back to tightly scoped explicit UAC per-operation workflows instead of building an unsafe privilege broker.
- Avoid invoking PowerShell when reliable Win32 APIs or supported Windows controls are available. If PowerShell is necessary, invoke built-in signed tools, enforce expected arguments and capture exit codes/output.
- Validate all paths; prevent traversal, junction/reparse point escape, accidental network-share processing and user-controlled path injection.
- Detect policy management, availability and edition restrictions before enabling any toggle.

### 7.3 Local storage and privacy

```text
%LOCALAPPDATA%\SWAT\
  settings.json
  logs\swat-YYYY-MM-DD.log
  backups\<timestamp>\manifest.json
  exports\ (only when user chooses this location)
```

Use ACLs appropriate for the logged-in user and secure handling for any elevated-only backup data. Store operation metadata and limited diagnostic output, not browser history, credentials, telemetry exports, documents or tokens. Provide a simple **Open Logs** and **Clear SWAT Logs** control. If errors contain file paths/usernames, avoid transmitting or sharing them automatically. Set a bounded retention/size policy.

### 7.4 Feature lifecycle states

`Unknown, Scanning, Available, AlreadyConfigured, UnsupportedBuild, UnsupportedEdition, NotInstalled, ManagedByPolicy, RequiresAdmin, PreviewReady, Running, Success, Partial, Failed, Skipped, CancelRequested, Cancelled, RestartRequired`.

Clearly separate **availability** from **execution status**; one feature might be available and have last run failed. Every failure must give a useful, nontechnical message plus optional technical details.

## 8. Milestones and definition of done

### Milestone 1 — executable foundation

- WPF window launches on a non-admin Windows 11 account, looks coherent at 100%/150% scaling and remains usable at a 1280x720 display.
- Minimal `My Preferences`, `Cleanup`, `Tools` and `Settings/About` navigation works. The initial screen is a real, uncluttered preferences view, **not** a dashboard of health scores, placeholder feature cards or an operation queue.
- Version format and project URL are correct; `Check for Updates` opens the site only after being clicked.
- Supported OS/edition/build and current elevation state display correctly.
- Real feature contract, detection and example dry-run/verify operation are wired end-to-end. **Not a fake demo.** The UI and internal execution engine remain separated.
- Saved preferences persist between launches; the user can see which desired values differ from current Windows state. The primary `Apply My Preferences` action invokes real operations.
- Log creation and error reporting work; app neither modifies settings nor scans with destructive actions at startup.

### Milestone 2 — genuine V1 vertical slice

Implement and test these **first**: `SYS.INFO`, `SYS.DRIVES`, `EXP.EXTENSIONS`, `EXP.HIDDENFILES`, `CLEAN.TEMP`, `START.INVENTORY`, `HISTORY.LOG`, `HISTORY.ROLLBACK` for supported settings, plus preference save/load and the real primary **Apply My Preferences** action. Validate the full cycle: detect -> preview -> backup -> apply -> verify -> restore -> verify.

### Milestone 3 — V1 feature completion

Implement remaining V1 rows from §6, subject to per-build testing. For unsupported mechanisms, ship a truthful Settings shortcut or mark as deferred. Add all confirmations, batch execution, WinGet failure handling, repair progress and a full help/limitations page.

### Milestone 4 — release readiness

- Clean build using documented toolchain; create portable x64 EXE, release notes and source archive.
- Unit tests pass for feature engine, input validation, backup serialization, rollback and operation state transitions.
- Manual matrix tested on Windows 11 Home/Pro 25H2/26H2, non-admin/admin, with System Restore disabled/enabled, network absent, WinGet absent, browser open and locked files.
- No unhandled crashes, no silent failures, no accidental UAC at launch, no automatic destructive action, no phantom success or misleading “reversible” label.
- No unsupported claim that every Windows configuration or third-party application is covered.

## 9. Test scenarios Kiro must cover

1. **Idempotence:** applying an already-enabled tweak does not create repeated or contradictory modifications.
2. **Exact rollback:** original registry value absent/present and value types are restored correctly.
3. **Concurrent external change:** changed by another application after SWAT applied -> rollback warns and requires re-confirmation.
4. **Access failure:** permission denied, locked file, blocked service, missing registry key, policy-managed key -> clear skipped/failed status; continue safe batch entries.
5. **Cancelled UAC:** operation remains unapplied; batch and UI recover gracefully.
6. **Interrupted execution:** abrupt closure, restart or process exit leaves a readable journal and supports recovery/rescan, not an “all succeeded” claim.
7. **Restart behaviour:** Windows/Explorer restart never occurs without consent and the queue has clear pending-restart state.
8. **File safety:** malformed names, long paths, Unicode paths, junctions, symlinks and temp file in use; no escaping approved cleanup roots.
9. **Uninstall safety:** protected/core package missing from selectable removal list; user-scope/all-user distinction is clear.
10. **OS and edition:** a tweak available on one build/edition is not incorrectly offered on unsupported versions.
11. **WinGet:** not installed, offline, multiple package sources, source agreement required, ambiguous package ID, failed upgrade, correct exit/reporting.
12. **Privacy:** no claim that diagnostic data can be fully disabled on every edition; managed-by-policy is respected.
13. **Restore points:** disabled, throttled or failed creation is reported accurately.
14. **Accessibility:** tab navigation, high-contrast, readable scaling, accessible labels, keyboard operations and explicit confirmation focus.
15. **No false claims:** no fabricated drive health, startup impact, estimated storage recovered or repair percentage.
16. **Simplicity first run:** change two supported preferences and apply them without using an advanced screen, logs, PowerShell or multi-page settings wizard.
17. **Simplicity repeat run:** reopen SWAT and detect that Windows differs from saved preferences; apply saved preferences in no more than three meaningful actions, without auto-execution.
18. **Simple end state:** when preferences already match, show `You're all set`; when some changes are blocked, show simple explanations and manual next steps.
19. **Portable preferences:** export/import preserves deliberate user choices on another PC, skips unsupported tweaks and never silently applies changes.

## 10. Work explicitly deferred after V1

**V1.1:** multiple named saved profiles, curated Appx bloatware removal with strong core-package blocklist, batch uninstall, browser caches, uninstall-list repair, optional Recall/Copilot controls, classic menu experiment, file grouping research, scheduled task startup management, update component reset, network stack reset, service inspection, limited power controls, resource monitoring.

**V2:** large/duplicate file finder, app-install presets, new PC wizard, profile comparisons (Gaming/Work/Privacy/Balanced), measured performance reporting, opt-in scheduled maintenance, context menu extension management, advanced networking and diagnostic exports.

**Important:** deferred means **not presented as functional** in V1. It may be labelled `Coming later` in the roadmap/About area, but not as a working selectable operation.

## 11. Handoff instructions and acceptance response

**Kiro: Begin implementation now.** The simplicity-first requirements in §3 override older proposals for dashboard-heavy navigation, technical feature cards or an exposed operation queue. Do not ask for choices already fixed in §2. Implement Milestone 1, then a working Milestone 2 vertical slice. After each milestone report:

1. Files/projects created and how to compile/run them.
2. Functionality that genuinely works, with any build/edition restrictions.
3. Automated and manual tests executed, including results.
4. Outstanding issues, blocked APIs, risky operations and features deferred with reasons.
5. Exact next milestone tasks.

When any instruction conflicts with Windows security or supported APIs, prioritise a truthful, non-destructive implementation and document the exception. **Never implement simulated functionality with success messages in place of real system changes.**

## 12. Microsoft references reviewed for this specification

- Windows 11 version/release lifecycle: https://learn.microsoft.com/en-us/windows/release-health/supported-versions-windows-client
- .NET Framework versions included with Windows: https://learn.microsoft.com/en-us/dotnet/framework/install/on-windows-and-server
- Windows UAC and least privilege: https://learn.microsoft.com/en-us/windows/win32/secbp/running-with-administrator-privileges/
- WinGet overview and operations: https://learn.microsoft.com/en-us/windows/package-manager/winget/
- Windows Storage Sense: https://learn.microsoft.com/en-us/windows/configuration/storage/storage-sense
- DISM servicing and supported repair options: https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/repair-a-windows-image
- SFC: https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/sfc
- System Restore creation and frequency: https://learn.microsoft.com/en-us/windows/win32/sr/using-system-restore
- Privacy and diagnostic data: https://learn.microsoft.com/en-us/windows/privacy/windows-privacy-compliance-guide
- Recall administration: https://learn.microsoft.com/en-us/windows/client-management/manage-recall
- Appx current-user removal: https://learn.microsoft.com/en-us/powershell/module/appx/remove-appxpackage?view=windows-11

---

**Product rule to preserve throughout development:** *Make Windows match my preferences, simply and safely.* **Engineering rule:** *Every SWAT operation must tell the truth about what it can inspect, what it changed, what it couldn't change, and what it can restore.*
