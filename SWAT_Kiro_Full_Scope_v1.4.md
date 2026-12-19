# S.W.A.T. — Complete Product Requirements & Implementation Specification

**Name:** S.W.A.T. — Simple Windows Administration Toolkit  
**Specification version:** **1.4 (FULL SCOPE / CONSOLIDATED)**  
**Date:** 13 December 2026  
**Project website / manual updates:** https://andrewcheyne.com/downloads/  
**Primary platform:** Windows 11 Home and Pro, 25H2 and 26H2, x64  
**Intended audience:** Kiro, implementing against the existing S.W.A.T. project  
**Status:** Requirements, **not** evidence that the software is already implemented

> **IMPORTANT FOR KIRO:** v1.3 has ALREADY been submitted. This document **supersedes v1.3 as the complete, authoritative target specification**. The current code may still be based on the initial v1.1 iteration. **Do not restart the project.** Inspect the current repository, keep working features, implement any missing requirements from this complete v1.4 scope, and validate them. Do not treat submission of a requirement as proof of implementation. Do not create a separate duplicate CR-001 for changes already incorporated here.

---

## 0. Mission and non-negotiable product rule

**Build a real, ready-to-use, lightweight Windows 11 utility that makes Windows match the user's preferences and carries out routine cleanup/fixes in as few clicks as safely possible.** SWAT is not a dashboard, a registry editor, or an IT administration suite. The complex engineering is behind the scenes.

**User promise:** *Open it. Choose what you want. Apply it. Done.*

### Non-negotiable UX rules

1. **Simple and clean first.** No complex navigation trees, dashboards, scorecards, duplicate features, unnecessary prompts, marketing elements, adverts, or technical jargon on the main screens.
2. **One authoritative location per action.** Each preference/operation has **one control and one primary way to execute it**. Read-only links may navigate to that control, never operate it elsewhere.
3. **Minimum clicks.** Once preferences are saved, returning users can apply them with **one application click** when no elevated permission or exceptional consent is required. Entering Clean & Fix automatically starts its read-only scan, followed by one primary cleanup action.
4. **No hidden automatic mutations.** Opening SWAT, scanning, importing preferences, or checking status NEVER silently changes Windows or deletes files.
5. **Clear, safe defaults.** Do not preselect optional moderate/advanced changes. Never auto-select Recycle Bin, browser profile/session deletion, app uninstall, orphan uninstall entries, network resets, or other destructive operations.
6. **Accurate outcomes.** Never mark a tweak successful just because a process exited or a registry key was written; verify the real observable result where possible. Say *Unavailable*, *Needs your action*, *Partial*, or *Failed* if appropriate.
7. **Reversible where realistically possible.** Save the exact original settings before changing them. File deletion, app uninstall, Windows servicing repairs, and network resets are NOT fully reversible; state that plainly.
8. **No SWAT telemetry or accounts.** No ads, background agent, always-running process, forced online check, permanent service, or autostart.
9. **Native Windows security must remain intact.** Do not disable Defender, Firewall, SmartScreen, Windows Update, system protections or security services as a performance shortcut.
10. **Portable and dependable beats tiny at all costs.** Keep dependencies small; never sacrifice correct operation or security to claim a single-file distribution.

### Explicitly out of scope

- Fake RAM boosters, broad registry cleaning, invented “PC health” percentages, unverifiable speed gains, driver-updater services, permanent Windows Update disabling, security bypasses, covert tracking or “anonymity guarantees”.
- Arbitrary user-supplied scripts, remote code execution, injection into Explorer, shell DLL patching, force-deleting locked files, clearing personal Documents/Downloads/Pictures folders, and unprotected registry mass deletion.
- A separate “Clean up right-click menu extensions” feature unless specifically requested in a future change. **Classic right-click menu toggle is required; context-menu extension cleanup is not a core requirement.**

---

## 1. Development interpretation and authority

**This is the final TARGET SCOPE, not a claim that every feature can be supported on every Windows build.** Kiro should work toward the complete target now instead of ending after the former v1.1 phases. The sections below distinguish:

- **Core** — must ship in the completed implementation, unless a documented OS limitation blocks it.
- **Extended** — part of the full target scope; implement after the core has passed tests, with identical UX/safety standards.
- **Conditional** — implement a functional toggle/action **only if the tested build supports a reliable verified mechanism**. Otherwise provide a single concise manual Settings route or mark unavailable. An honest unavailable result is better than an ineffective control.
- **Experimental** — research/test in isolation, and keep out of default UI until proven. Never implement fragile workarounds merely to tick a box.

Work in **internal engineering milestones** to preserve quality, but do not artificially postpone Extended scope simply because it appeared as “V1.1” or “V2” in old documents. If the environment cannot validate an action on supported Windows builds, it remains **Unverified/Blocked**, not Done. Do not report a complete public release until the completion criteria in §12 are met.

### Changes incorporated since v1.3

- v1.4 is a **full consolidated replacement**, not a delta or a separate change request.
- Reclassifies formerly postponed features into the full target scope (Extended/Conditional/Experimental), with implementation contracts and safe display rules.
- Adds one canonical feature-to-screen map, specific minimal-click targets, definitive completion criteria, tests, and mandatory proof-of-work reporting.
- Preserves all prior critical requests: **orphaned Installed Apps listing cleanup**, **classic Windows right-click menu**, saved preferences, transparent cleanup, backups and rollback, manual Chrome default setup, privacy/AI controls, diagnostics, repairs and application management.
- Emphasises: **never multiply menus, buttons, scan paths or confirmation dialogs** to accommodate added capabilities.

---

## 2. Fixed technical decisions (do not ask again)

| Concern | Decision / acceptance rule |
|---|---|
| Language and UI | C#, **WPF**, modern restrained Windows 11-style interface, plain English. Keep existing functional WPF project. |
| Runtime | **.NET Framework 4.8.1**, already available on the primary target Windows 11 versions. Do not migrate to .NET 10 solely for visual styling or convenience. |
| Architecture | x64 first. Detect unsupported OS/CPU features rather than crashing. |
| Supported OS | Windows 11 **Home and Pro 25H2 / 26H2**; actual OS build/edition/policy detection required per feature. Windows 11 24H2 and 26H1 may be tested as additional targets, not assumed. Unsupported/older Windows handled gracefully. |
| Portable deployment | Deliver a portable release with a clear `SWAT.exe` entry point. Prefer minimal companion files; one EXE if reliable and maintainable with Framework 4.8.1, but not mandatory. No installer or permanent service required. |
| Permissions | Launch **asInvoker** (not elevated); elevate **only approved actions** that require admin. UAC only for the necessary elevated batch. Never pre-elevate simply because some Tools feature might need it. |
| Persistence | `%LOCALAPPDATA%\SWAT\` with safe permissions for normal user profile; protected machine-wide backups stored appropriately where elevated access is necessary. |
| Versioning | Date-based release version (example `2026.12.13.1`), actual build date and code revision recorded. Do not confuse specification 1.4 with executable build number. |
| Updates | About > **Check for Updates** opens `https://andrewcheyne.com/downloads/`; no fabricated version feed, remote execution, or background download. |
| Chrome default | Detect Chrome, open supported Windows Default Apps screen, user completes change. Do not forcibly change associations or claim done before verifying. |
| Connectivity | Offline by default. Explicit, user-initiated networking for WinGet, update page, and Windows repair sources when needed. |
| Code signing | Private/dev builds may be unsigned. For public distribution sign the executable with a trusted certificate; document if this is blocked. Never disable/bypass SmartScreen. |
| User interface | Four clear destinations maximum: **My Preferences**, **Clean & Fix**, **Tools**, **About**. Advanced information is progressive disclosure, not another main category. |
| Settings and profiles | Save current desired settings locally; export/import preferences without secrets. Additional named profiles are an Extended feature, accessible from the existing preferences screen. |

**Technical honesty:** WPF and .NET Framework are acceptable for a portable primary executable, but do not promise a few-megabyte one-file build if library dependencies make that impractical. Avoid self-modifying binaries, unsafe packers and embedding privileged PowerShell scripts in untrusted configuration.

---

## 3. Interface contract — simplest possible design

### 3.1 Navigation: only four destinations

**1. My Preferences (default home).** Plain-English, grouped switches for Explorer, Windows appearance, privacy, startup and selected browser/power preferences. The large primary button is **Apply My Preferences**. No duplicated settings in Tools. Retain the user's selections separately from the system's current values. Where Windows already matches, say *Already set* unobtrusively. Show unsupported/managed options only when useful, with one-line explanations.

**2. Clean & Fix.** On opening, automatically run **one read-only, cancellable scan** for supported cleanup opportunities and potential broken Installed Apps entries. Show reclaimable space as a measured/estimated value and short action rows. One main button **Clean Selected** for routine cleanups; the suspected orphaned-app list is an explicitly selected, separately confirmed action **Remove Selected Listings** on the SAME screen. No standalone wizard or separate “scan apps” sidebar.

**3. Tools.** Group infrequent operations in compact sections on one screen: application uninstall/updates, Windows repairs, network troubleshooting and system details. Let the user run multiple compatible user-approved repairs/updates as a batch; dangerous commands require an appropriate grouped confirmation. No duplicate buttons for features already on My Preferences or Clean & Fix.

**4. About.** Exact version/build, compatibility, project website, **Check for Updates**, licence/privacy note and access to brief detailed logs if needed. History/undo and import/export can be accessible from small relevant links or overflow within their canonical screen; do not make an extra main tab.

### 3.2 Screen behaviour

- Defaults to **My Preferences**. Primary action visible without scrolling at normal window sizes, using a pinned footer if appropriate.
- Design for **1280×720 at 150% scaling** and keyboard accessibility; readable text, generous spacing, restrained icons, light/dark system theme support where feasible, clear focus states and screen-reader labels.
- No animated health charts, fake grades, endless expandable settings cards, popups merely repeating content, nested tabs, or more than one primary CTA per screen.
- Avoid raw technical labels `HKCU`, `Appx`, `Shell Bags`, `DISM`, `WinGet` except in optional Details. Example: **Repair Windows files** (details: `sfc /scannow`).
- Every supported action has a short one-line description and optional **More info**; show side effects only where relevant.
- A read-only summary may link to a feature's single canonical location, but **never duplicate its action**.
- After actions, show `7 settings applied · 2 already set · 1 needs Windows Settings`; list concrete exceptions. Never show success for unsupported changes.
- Allow one combined **Restart Explorer / Sign out / Restart Windows** decision after a batch when necessary; never restart automatically. Do not claim that signing out/restoring Explorer is equivalent to a full reboot.
- Long-running Tools actions show genuine progress when available, current step, logs in collapsible Details, and a safe cancellation request (never hard-kill servicing mid-operation).

### 3.3 Canonical action map (no alternative execution paths)

| Feature / group | Screen | Only primary action |
|---|---|---|
| Explorer, UI, privacy, classic menu, saved startup/power choices | My Preferences | Apply My Preferences |
| Saved configuration import/export and named profiles | My Preferences (small option) | Import / Export / Choose Profile |
| Routine temp / thumbnail / Recycle Bin / browser cache / OS cleanup | Clean & Fix | Clean Selected |
| **Orphaned Windows Installed Apps listings** | **Clean & Fix** | **Remove Selected Listings** |
| App uninstall, updates, debloat | Tools > Applications | Uninstall Selected / Update Selected / Remove Selected Apps |
| SFC, DISM, update/network repairs, icon cache repair | Tools > Repairs | Run Selected Repairs |
| System info, drive health, network checks, diagnostics | Tools > System & Network | Check / View Results (read-only) |
| Windows Restore point, history, rollback | Relevant Tools/Settings details | Create Restore Point / Undo Supported Changes |
| Chrome default browser | My Preferences > Browser | Open Windows Default Apps (manual step) |
| Version and updates | About | Check for Updates |

**No right-click menu cleanup feature** should be confused with the **classic right-click menu preference**. No duplicate “Clean Now”, “Quick Scan”, or “Optimise” buttons elsewhere.

### 3.4 Click-count benchmarks

- Returning user applying supported saved preferences: open → **Apply My Preferences** → brief result (**one in-app action**, plus unavoidable UAC/restart request if applicable).
- Cleaning: open **Clean & Fix** (scan starts) → review preselected previously approved routine categories → **Clean Selected** → combined confirmation ONLY if needed for deletion → result.
- Broken Installed Apps: open **Clean & Fix** (scan starts) → select candidates → **Remove Selected Listings** → one confirmation per selected batch → result; not preselected or included in ordinary cleanup.
- Chrome default: one canonical control opens Windows settings; user completes the required Microsoft UI.
- No feature requires navigating to a second menu to perform a task discovered on its own screen.

---

## 4. Risk, consent, backups and execution safeguards

| Risk | Meaning | Selection / consent |
|---|---|---|
| Safe | Read-only operation or narrowly scoped low-risk action | Routine scanners run without changing state; file deletion still requires an understandable preview/confirmation. |
| Moderate | Reversible Windows preference, startup, power or cache setting with possible side effects | Never SWAT-selected by default; a user-saved choice remains visible. Batch execution after preview. |
| Advanced | Uninstall, broken-registry-listing removal, system repair/reset, system-wide policy, destructive operation | Manual selection plus explicit, concise confirmation listing targets/consequences. Not part of automatic quick cleaning. |

**Always:** Detect → preview actual changes → capture specific before-state → optional supported restore point when appropriate → request elevation only as needed → apply allow-listed handler → verify → persist structured result → offer valid rollback.

- Read-only scan and `Detect()` **must never mutate state** (including launching MSI inventory repair side effects).
- For registry changes, back up **exact key and values**, including the distinction between a missing value and a value set to zero, full registry view, data types and security context. Store backups with correct permissions.
- Capture per-change manifests. An OS restore point is supplemental; it may be disabled or throttled. Never assert success without checking it exists. If unavailable, allow safely reversible preference changes where the per-feature backup is sufficient; gate higher-risk actions as appropriate.
- Revert only SWAT-owned reversible changes; independently verify and warn when another app or Windows changed the setting since the last SWAT operation. Do not stomp external changes silently.
- Never mark cache deletion, empty Recycle Bin, app removal, SFC/DISM repairs or resets as fully reversible.
- Safe file deletion must be allow-listed, scoped, non-recursive beyond approved roots, reparse-point aware, skip active/in-use files and record partial failure. Do not follow junctions/symlinks outside roots. Do not assume admin rights fix unsafe deletion targets.
- Never automatically delete Downloads, Documents, Pictures, Downloads install archives, saved browser credentials, cookies, open tabs, browser profiles or unknown large files.
- Preserve Windows Defender, Windows Firewall, Microsoft Store, WebView2, Shell Experience, Windows Update, drivers and important runtimes/framework dependencies.
- Respect Group Policy and organisation-managed settings. Do not bypass policies or try repeated failed registry edits to override them.
- Do not silently execute third-party uninstall commands, download scripts, accept WinGet source agreements or restart apps/services without describing consequences.
- All errors, locked files, privilege failures, skipped items, unverified tweaks and cancellation statuses must be surfaced in the result summary and logs; no silent swallowing.
- All action history, preferences and exported files stay local. Sanitize log data to avoid passwords, auth tokens, sensitive URLs and unnecessary personally identifiable paths.

---

## 5. Feature engine contract and architecture

Every operation is identified by one stable feature ID and implemented with a trusted typed handler. Data-driven descriptors provide labels, support rules and UI composition; **JSON must not be an executable script mechanism**.

```text
FeatureDefinition:
  Id; Group; CanonicalScreen; UserLabel; Description; HelpText;
  ReleaseClass(Core|Extended|Conditional|Experimental); RiskTier;
  Scope(CurrentUser|Machine); SupportedEditions; BuildGates; Prerequisites;
  Dependencies; Conflicts; RequiresAdmin; RequiredRestart;
  Reversibility(Full|Partial|None|Manual);
  Detect(); Preview(); CaptureBeforeState(); Apply(); Verify(); Revert()?;
  ErrorCodes; ManualFallback?; EvidenceOfSupport;

OperationResult:
  Id; OSBuild; UserSelection; RequestedTargets; DetectedBefore; DetectedAfter;
  BytesEstimated?; BytesMeasured?; PrivilegeRequested; StartedAt; FinishedAt;
  Status(Success|AlreadySet|Partial|Failed|Skipped|Unavailable|Managed|
         NeedsManualAction|Unverified|Cancelled|RestartRequired);
  VerificationEvidence; Errors; SkippedItems; RestartType;
  BackupReference?; Reversible; LogReference;
```

- **Scan** operations can be cancelled and cannot acquire elevation or trigger a repair/uninstall unintentionally.
- **Preview** uses measured facts rather than guessed sizes/speed improvements; label sizes as *Estimated* where relevant.
- **Apply** is idempotent where possible; re-running the same preference should be *Already set*, not a repeated registry write.
- **Verify** is independent of the handler's success return. A registry read-back alone does NOT prove that the classic context menu changed on-screen.
- **Revert** restores exact previous values with conflict checks and post-verification; unavailable for inherently irreversible operations.
- **Dependencies/conflicts** are enforced before execution. Batch operations skip conflicting items and report why.
- **Admin helper** must take strictly validated, explicit allow-listed operation IDs/arguments; authenticate IPC, prevent command injection and cannot execute arbitrary text. The main UI remains non-elevated. Do not pass raw shell strings composed from user input.
- **PowerShell** is acceptable behind typed handlers for Windows features with reliable supported cmdlets. Prefer Windows APIs and documented CLI where appropriate; whitelist executable paths/arguments, capture process output and exit codes. Never expose script authoring in the ordinary interface.
- **Local state:** `%LOCALAPPDATA%\SWAT\settings.json`, `operations\`, `backups\`, `logs\` (exact folder layout can be adjusted). Machine-wide sensitive backups require protected access.
- **Preferences JSON:** versioned schema, atomic writes, safe defaults, validation and migration from v1.1/v1.3 storage if present. Current desired values are stored separately from detected Windows state.
- **Export/import:** export selected preferences and optional profile labels only; no credentials, machine-specific identifiers, logs or backup manifests. Import previews diffs and NEVER auto-applies.

### Suggested solution decomposition

```text
SWAT.sln
  SWAT.Desktop/             # WPF navigation, views, state and accessibility
  SWAT.Core/                # Feature registry, models, execution queue, safety rules
  SWAT.Windows/             # Windows APIs, registry, WinGet, DISM, Explorer, storage
  SWAT.Elevation/           # Validated per-operation admin helper
  SWAT.Tests/               # Unit and integration tests, mocked system interfaces
  docs/                     # Feature matrix, support gates, test results, release notes
  build/                    # Reproducible build scripts and portable output
```

If Kiro already has a sensible solution structure, **preserve it** rather than rename projects solely to match this example. Add classes and tests incrementally.

---

## 6. Complete feature catalogue and acceptance contracts

**Legend:** Core (`C`), Extended (`E`), Conditional (`X`), Experimental (`R`). Risk: Safe (`S`), Moderate (`M`), Advanced (`A`). **“Conditional” is not permission to show a fake working switch.** Every feature below must be mapped to exactly one screen from §3.3.

### 6A. Cleanup — Clean & Fix

| ID | Class / Risk | Required user-facing behaviour | Implementation / verification and limits |
|---|---|---|---|
| `CLEAN.SCAN` | C/S | Entering the page automatically displays estimated recoverable space by category. | Async, read-only, cancellable scan; no privilege escalation, destructive effects or second scan button. Actual bytes measured after cleanup. |
| `CLEAN.TEMP` | C/S | **Temporary files** with count and estimated size; selected only if user has opted in. | Approved user temp paths only. Avoid recent/in-use files; exclude junctions/symlinks. Delete individual eligible files, record skipped targets and rescan. Never delete root. |
| `CLEAN.RECYCLE` | C/A | **Empty Recycle Bin** separately selectable; clear deletion warning. | Use Shell API/official mechanism, respect each volume and permission; verify as feasible. Never default-select. Irreversible. |
| `CLEAN.THUMBNAILS` | C/M | **Clear thumbnail cache**; advise that thumbnails may be recreated. | Only verified Windows-managed thumbnail cache data; request Explorer restart only with consent. Skip unknown Explorer databases. |
| `CLEAN.WINUPDATE` | C/M | **Windows update leftovers** when supported, with honest space figure or “Size unavailable”. | Use documented Windows servicing/Storage cleanup, not manual removal of `SoftwareDistribution` or disabling Windows Update. Verify only observable effects. |
| `CLEAN.BROWSER` | E/M | **Clear browser cache** for detected supported browsers, selectable per browser. | Browser needs to be closed or operation clearly skipped; never delete passwords, bookmarks, cookies, history or active sessions by default. Validate paths/builds. No hard-kill of browsers. |
| `CLEAN.LARGE` | E/S scan; A deletion | **Find large files** with filters and sorting; manual file-by-file user selection. | No system-folder recursion by default, no auto-delete. Check file metadata, junctions and scope; use Recycle Bin where practical. Protect personal files. |
| `CLEAN.DUPLICATES` | E/S scan; A deletion | **Find duplicate files** with clear duplicate groups and preview. | Compare file size then full cryptographic hash before claiming exact duplicate; never auto-select the only copy or delete without reviewing paths. Symlink-safe; personal folders opt-in. |

**Clarification:** “Cleanup of the installed Windows apps list” is **NOT a filesystem cleanup** and is covered by `APP.BROKEN_*` below. It must never be silently included in `Clean Selected`.

### 6B. Installed Apps, orphaned entries, software management and debloat

| ID | Class / Risk | Required user-facing behaviour | Implementation / verification and limits |
|---|---|---|---|
| `APP.INVENTORY` | C/S | Show installed applications with friendly name, publisher, version and type. | Read both HKCU and HKLM uninstall keys in correct 32/64-bit registry views, supported package registrations and WinGet where available. Dedupe carefully. Never query `Win32_Product` because it may initiate MSI repair. |
| `APP.BROKEN_SCAN` | **C/S** | In Clean & Fix, show **Possibly broken Installed Apps listings** with reason/confidence; do not preselect. | Check stale Win32 uninstall-registration entries, missing uninstall targets and installation evidence. One missing file is NOT definitive evidence of uninstall. Exclude ambiguous MSI, Appx/MSIX, system/driver/security/management entries. Read-only. |
| `APP.BROKEN_REMOVE` | **C/A** | Select specific confirmed stale entries → **Remove Selected Listings** → one batch confirmation. Say **“Removes the listing only; does not uninstall the program.”** | Export exact selected uninstall registry subkey(s); verify eligibility and permissions; delete ONLY the orphaned **Win32 uninstall-list registration**, then rescan the Installed Apps list. Do NOT delete installer folders, app data, services, products, MSI database or package registrations. Offer exact-key restore where safe. |
| `APP.UNINSTALL` | C/A | Uninstall an actual selected application via its supported uninstall flow. | Call known Windows/WinGet approved uninstall handler, with confirmation, privilege management and rescan. This is distinct from removing a broken listing. No blanket uninstall. |
| `APP.UPDATES` | C/S | Show outdated apps where WinGet can identify reliable upgrades. | Detect WinGet availability; list source, current/new version, package identity and limitations. Read-only before approval. |
| `APP.UPGRADE` | C/M | **Update Selected** apps as one user-approved batch; one status summary. | WinGet package IDs/versions and explicit source agreements handled safely. Do not silently run `winget upgrade --all`, automatic source acceptance or restart. Capture results. |
| `APP.BLOAT_SCAN` | E/S | **Preinstalled apps** list, short description and conservative *Optional to remove* suggestions. | Curated allow-list only. Correct distinction between current-user packages and provisioned/all-user packages; show publisher and dependency warnings. Never list protected infrastructure as removable. |
| `APP.BLOAT_REMOVE` | E/A | Manually select removable apps → **Remove Selected Apps** → clear batch confirmation. | Use supported Appx/WinGet mechanisms and current-user scope by default. Never delete `WindowsApps` files or use arbitrary package-name wildcards. Verify absence and give documented reinstall path if possible. |
| `APP.BLOAT_PROVISIONED` | X/A | Separate advanced option for removing allowed provisioned apps for future users, ONLY if well tested. | Never piggyback on current-user removal. Explain all-user/new-user effects, test on VM, protect Microsoft Store, Edge/WebView2, shell packages, frameworks/runtimes, security, drivers and system services. Unavailable rather than unsafe. |
| `APP.INSTALL_PRESETS` | E/M | User-chosen **install favourite apps** list, optional new-PC setup action. | WinGet pinned package IDs with user confirmation. No bundled installers, remote scripts or silent credentials. Show partial results. |

#### Detailed broken Installed Apps definition — mandatory

The exact user problem is **programs listed in Windows Settings → Apps → Installed apps that no longer exist because their folders/uninstallers were manually deleted.** It is NOT “remove all apps that cannot be uninstalled”, not “clean all registry entries”, not “remove right-click extensions”.

**Detection evidence:** enumerate `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall`, `HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall` and 32-bit views as appropriate; use display name/publisher/uninstall string/InstallLocation/display icon as evidence, cross-check file existence and installer/package status. Handle quoted commands, environment variables and WindowsInstaller registrations cautiously. Treat absent folders or inaccessible paths as inconclusive if package/installer may still be valid. Show **Likely leftover / Needs review / Protected or cannot verify**; only first category with multiple trustworthy signals is eligible for direct removal. Others stay read-only or get manual Settings/repair guidance.

**Removal scope:** export only the exact qualified key, restore it when safe; no `msiexec /x` or uninstall command is run as part of “Remove listing”. No bulk wildcard key removal. Never delete MSI product registration or MSIX/Appx registrations by force. Guard against OS/shared components and UWP framework dependencies. After deletion, refresh app inventory and say if Windows Settings needs reopening to reflect it.

### 6C. Explorer, right-click menu, Start, taskbar and appearance

| ID | Class / Risk | Required user-facing behaviour | Implementation / verification and limits |
|---|---|---|---|
| `EXP.EXTENSIONS` | C/M | **Show file extensions** toggle. | Detect/change per-user Explorer option with exact-value backup; verify setting and refresh as needed. |
| `EXP.HIDDENFILES` | C/M | **Show hidden files** toggle. | Do not conflate with showing protected OS files; detect, change and restore exact preference. |
| `EXP.HOME` | C/M | **Open File Explorer to:** Home / This PC / supported options. | Offer only valid options on this build, detect and verify. |
| `EXP.CLASSIC_CONTEXT` | **C/X/M** | One preference: **Use classic right-click menu**; not a separate cleanup tool. | Test actual menu result on eligible OS build/patch before exposing functioning switch. Save original registry state, apply trusted per-user method if verified, offer optional Explorer restart, confirm actual behaviour when testable. If Windows ignores workaround, mark **Unavailable on this version**, never fake success. No DLL injection/third-party shell patch. |
| `EXP.GROUPING` | R/M | **Don't group files in folders** preference if a reliable build-specific method is demonstrated. | Shell Bags/per-folder history can defeat a global choice. Research and test new folders and existing folders across restart; if unreliable, keep out of default UI with a brief unsupported note. |
| `EXP.START_TASKBAR` | C/X/M | Available supported Start and taskbar preferences, e.g. hide recommendations/tips, search appearance. | Show only build-verified options; route to Windows Settings when controlled by OS. Do not expose unsupported direct toggles. |
| `EXP.THEME` | C/M | Appearance shortcuts or supported theme preference; no duplication. | Use supported OS settings/API where possible. Otherwise one Settings deep link. |
| `EXP.FILE_CONTEXT_EXT` | **Not core** | **Do not implement a separate “clean right-click menu” feature in this version.** | Can be proposed later as independent extension manager if requested; no phantom menu. |

### 6D. Windows privacy, optional AI and recommendations

| ID | Class / Risk | Required user-facing behaviour | Implementation / verification and limits |
|---|---|---|---|
| `PRIV.AD_ID` | C/M | **Allow apps to use my advertising ID** toggle. | Implement only validated per-user setting; exact backup/verify, otherwise direct Windows Settings link. |
| `PRIV.DIAGNOSTICS` | C/X/M | **Optional diagnostic data** preference, with accurate Required/Optional distinction. | Detect Home/Pro limitations and policies. No promise of zero telemetry. Do not override managed policy. |
| `PRIV.SUGGESTIONS` | C/M | Reduce tips, suggestions and personalised recommendations. | Separate internally where settings differ, but present a clear grouped control only when consistent. Verify each subsetting; per-item partial result if one blocked. |
| `PRIV.START_WEB` | C/X/M | Reduce web suggestions/search integration where verified. | Build-gated and clearly labelled. Route to Settings if no supported/verified change method. |
| `PRIV.ACTIVITY` | C/X/M | Activity history and related privacy settings. | Only programmatic when supported and validated; otherwise single official Settings route. Do not erase history silently. |
| `PRIV.PERMISSIONS` | E/S | Camera, microphone, location and app permission overview. | Use supported permission-status APIs where available, otherwise route to corresponding privacy pages; not a mass app-permission reset. |
| `PRIV.RECALL` | E/X/A | **Recall** detection and supported snapshot-disable preference on eligible hardware. | Distinguish feature presence, snapshot control and optional feature removal; removal may delete data. Never infer presence from one registry key or claim a toggle changed hardware/firmware support. |
| `PRIV.COPILOT` | E/X/M | Supported Windows Copilot app/integration controls. | Distinguish application from taskbar/Windows integration, account and policy. No blanket removal of AI runtimes/WebView2; unsupported controls link to official Settings. |

### 6E. Startup, services and performance

| ID | Class / Risk | Required user-facing behaviour | Implementation / verification and limits |
|---|---|---|---|
| `START.INVENTORY` | C/S | See programs that run at Windows startup, publisher and source. | Enumerate Run keys and user/common Startup folders safely; show enabled state and impact only when measured. Never execute startup commands as detection. |
| `START.TOGGLE` | C/M | Enable/disable a supported startup entry, reversible. | Preserve exact original entry/metadata and command, use documented/tested mechanism; verify. Avoid destructive deletion as a “disable” technique. |
| `START.TASKS` | E/M | Supported scheduled logon/startup tasks, identifiable separately. | Do not disable Windows/core/security/backup tasks. User-selected and reversible only. Not a blanket task cleaner. |
| `START.SERVICES` | E/S | Read-only list of relevant noncritical services with friendly description/status. | Any control beyond read-only needs a separately reviewed, allow-listed capability; do not implement arbitrary stop/disable toggles. |
| `PERF.POWER` | E/M | Supported Windows power-mode/power-plan selection. | Detect available modes by device, AC/battery state and policy. Changes are explicit and reversible; no unsafe hidden timer/CPU tweaks. |
| `PERF.RESOURCE` | E/S | Basic CPU, RAM, disk/network utilisation view only if useful in Tools. | Use Windows APIs/performance counters; avoid perpetual polling, scorecards and constant background monitoring. |
| `PERF.PROFILES` | E/M | Optional **Balanced / Gaming / Workstation / Privacy** presets, preferably implemented as named saved preferences. | Only include documented safe adjustments, show exact differences before applying, never disable security or core services. No duplicate toggle page; profiles are shortcuts to the same canonical settings. |

### 6F. Repairs and network (Tools)

| ID | Class / Risk | Required user-facing behaviour | Implementation / verification and limits |
|---|---|---|---|
| `REPAIR.SFC` | C/A | **Check and repair Windows system files**, live output and result. | User-approved `sfc /scannow`, elevated, capture real output/exit/parsed summary. Never run automatically. Not fully reversible. |
| `REPAIR.DISM_CHECK` | C/S diagnostic, elevated | **Check Windows image health**. | Use official DISM CheckHealth/ScanHealth where appropriate, stream output, show accurate classification. |
| `REPAIR.DISM_RESTORE` | C/A | **Repair Windows image** with download/restart/network caveats. | Explicit `DISM /Online /Cleanup-Image /RestoreHealth` operation, protected execution, accurate streamed result, no fabricated percentage. |
| `REPAIR.UPDATE` | E/A | **Repair Windows Update** only when selected, with preview and restart information. | Check service state and Windows servicing health; use validated supportable reset sequence only where necessary. Never routinely wipe `SoftwareDistribution`, disable update permanently or blindly reset cryptographic services. |
| `REPAIR.ICON` | E/M | **Rebuild icons** after display problems. | Approved cache repair, Explorer restart only with consent, verify as feasible. One location in Tools (not duplicate Clean & Fix). |
| `NET.DIAGNOSTICS` | C/S | Plain-English network connectivity, IP, DNS, adapters, latency. | Read-only; do not expose passwords, tokens or excessive network identifiers. Distinguish local vs Internet DNS failure. |
| `NET.FLUSHDNS` | C/M | **Clear DNS cache** on demand. | Use official Windows mechanism, verify process status, explain temporary reconnection; not presented as performance boost. |
| `NET.RESET` | E/A | **Reset network settings** with a strong explanation of disruption. | Explicitly selected, preview adapter/VPN/disconnection implications; support `winsock`/IP stack actions only if tested. User controls reboot; not reversible in one click. |
| `NET.DNS` | E/X/M | View/change DNS server settings only if safe supported route is built. | Do not alter network adapter settings silently; preserve adapter-specific previous values and DHCP state, confirm policy/managed adapters. Otherwise Settings deep link. |
| `NET.PORTCHECK` | E/S | Optional local connectivity and chosen port test. | No network scans of third-party hosts by default, no privileged packet capture; explicit user destination only. |

**Long-running repair policy:** Background worker, real output, request-to-cancel UI, no forced termination of active servicing commands that would risk Windows integrity. Separate **Cancel requested** from **Stopped** and **Completed**. Batch only independent compatible tasks and show one combined summary/restart request.

### 6G. Maintenance, drive health, restore and change history

| ID | Class / Risk | Required user-facing behaviour | Implementation / verification and limits |
|---|---|---|---|
| `SYS.INFO` | C/S | Windows edition/build, CPU, RAM, GPU and architecture. | Read-only, report unavailable metrics honestly. Avoid invented ratings. |
| `SYS.DRIVES` | C/S | Available drive storage / basic health overview. | Read true volume capacity/free space. Drive health is **not** derived from free space. |
| `SYS.SMART` | C/X/S | Storage health where exposed by documented storage APIs. | Report SMART/NVMe reliability/health only if accessible; distinguish Unknown/Unsupported from Good. |
| `SYS.RESTORE_STATUS` | C/S | View whether System Protection is enabled and whether creation is available. | Read-only. Do not silently enable protection. |
| `SYS.RESTORE_CREATE` | C/M | **Create Restore Point** explicitly. | Supported Windows API and successful result verification; Windows may throttle creations or have protection off. Never lie about restore point success. |
| `HISTORY.VIEW` | C/S | **What SWAT changed**, with concise time/result and optional Details. | Structured immutable operation journal; private paths sanitised. Keep out of main navigation. |
| `HISTORY.UNDO` | C/M | **Undo supported settings changes**. | Show original vs current and conflicts; selectively revert only restorable changes, verify after. Do not promise recovering deleted files or apps. |
| `SYS.COMPARE` | E/S | Compare saved SWAT preferences against actual Windows state. | This is the built-in status/difference view of My Preferences, not a second diagnostic workflow. |
| `SYS.SCHEDULE` | E/M | Optional **maintenance reminders** or OS-task scheduled read-only checks. | No default background service. Explicit opt-in; transparently list task/next run and offer removal. **Never schedule silent destructive cleanup**. |
| `SYS.EXPORT_REPORT` | E/S | Export diagnostic/change report on demand. | Redact private data, defaults to locally saved text/JSON, no unsolicited sharing. |

### 6H. Defaults, profile management, About and distribution

| ID | Class / Risk | Required user-facing behaviour | Implementation / verification and limits |
|---|---|---|---|
| `DEFAULT.CHROME` | C/S manual | **Use Chrome as my default browser** → open Windows Default Apps for Chrome. | Detect Chrome. Windows user completes the action; mark **Needs your action**, not Success, until actual association can be verified. |
| `PREF.SAVE` | C/S | Save user choices automatically for subsequent sessions. | Versioned local settings, atomic write, never auto-apply at launch. |
| `PREF.EXPORT` | C/S | **Export My Preferences** as portable profile JSON. | No passwords, registry backups, sensitive paths or machine-specific identifiers. |
| `PREF.IMPORT` | C/M | **Import My Preferences**, show compact diffs and choose desired values. | Validate schema, reject malicious/unknown handlers, never auto-run. Unsupported settings are skipped with explanation. |
| `PREF.MULTI` | E/M | Optional named profiles, e.g. My PC / Gaming / Work. | One small chooser in My Preferences; selecting a profile stages settings, **Apply My Preferences** remains the only apply action. |
| `ABOUT.VERSION` | C/S | Show precise SWAT release version/build date and compatibility. | Version reflects compiled app, not merely a static text string. |
| `ABOUT.UPDATE` | C/S | **Check for Updates** opens the official project download page. | `https://andrewcheyne.com/downloads/`; do not claim to check remote version unless a trustworthy signed feed exists. |
| `ABOUT.DOCS` | C/S | Quick help and plain-English support limitations. | Offline help for core operations; no intrusive onboarding wizard. |

---

## 7. UI-to-feature compliance audit (mandatory)

Before finalising UI, produce an internal table:

`Feature ID | Exact screen | Exact control | Primary action | Implemented | Verified on build | Duplicated?`

**Acceptance:** every available feature has **one canonical control** and **no duplicate execution control anywhere else**. Built-in presets and actions must reuse these controls/handlers, not implement alternative setting paths. All features not working on the current build should either (a) show *Unavailable/Requires Windows Settings* in that canonical location or (b) be absent from the ordinary UI until proven. A future roadmap is documentation, never a collection of non-functional switches.

The full feature catalogue may be large **internally**. The visible app must remain small and clear: no permanent submenus for all catalogue groups, no Advanced banner taking over a screen, and no extra clicks to reach the simple everyday tasks.

---

## 8. User workflows and concrete acceptance criteria

### Flow A — set preferences once

1. Start portable SWAT normally without admin rights. My Preferences appears immediately.
2. Choose `Show file extensions` and another available preference; saved automatically.
3. Press **Apply My Preferences** once.
4. SWAT previews only actual changes when necessary, requests UAC only for elevated items, applies and verifies.
5. Show concise **Applied / Already set / Needs your help** result with a single combined restart choice.
6. On next launch, saved choices remain; current-state mismatch correctly detected; nothing auto-applies.

**Pass:** saved routine settings reapply in one in-app click absent exceptional consent; no forced wizard or extra Scan button; no duplicate toggle.

### Flow B — clean with minimal clicks

1. Enter Clean & Fix; read-only scan starts automatically (no delete, registry mutation or admin prompt).
2. Show per-category estimated space, safe category selections and exceptions.
3. Press **Clean Selected** once; one appropriate deletion confirmation if required.
4. Perform targeted deletions; skip locked files; remeasure; show actual recovered space where measurable and skipped issues.

**Pass:** no Recycle Bin, personal data, browser cookies/passwords or orphaned uninstall entries are silently selected/deleted; no repeated cleanup wizard.

### Flow C — remove an app listing left behind after manual deletion

1. Clean & Fix detects potential orphaned Installed Apps entry, but doesn't preselect it.
2. Show evidence/confidence. Ambiguous MSI/Appx/system items are excluded from direct action.
3. User selects `Example App` → **Remove Selected Listings** → one concise confirmation explaining **listing only**.
4. Export exactly that registry subkey, remove it if confirmed eligible, rescan, and show result.
5. Support safe Undo from backup where appropriate.

**Pass:** installed apps registry listing changes without deleting software files, MSI registration or packages. Protected/uncertain entries do not offer unsafe force removal.

### Flow D — use classic right-click menu

1. In My Preferences > Windows Appearance, select **Use classic right-click menu** if supported.
2. Apply in normal saved preference batch; store original state.
3. Prompt once for Explorer restart/sign-out only if required and approved.
4. Independently verify actual context menu behaviour on supported test Windows build. If the OS ignores the override, show failure/unavailable, not success.
5. Turning off/Undo restores exact previous state.

**Pass:** one switch, one place, build-gated and verified; no additional context-menu cleaning tool.

### Flow E — app updates / repairs

1. Tools shows known apps/updates and repair choices without duplicate entry points.
2. User selects legitimate target(s) and approves one batch with relevant warnings.
3. Show real progress, errors, permissions and one combined result; no forced reboot or browser close.
4. On unsupported tools/missing WinGet, provide one-line remedy rather than fake success.

**Pass:** no false completed states and no automatic risky actions at startup.

---

## 9. Build order — proceed to finished application without repeatedly asking for design choices

**Engineering phases are internal ordering, not separate user-authorised versions.** Kiro should execute successive phases against the existing repository and report completion/blockers. If work cannot be verified in the available environment, mark it clearly; do not fake passing tests. Do not discard working code simply to satisfy an example architecture.

1. **Audit current repo (first):** inspect actual code, compile existing solution, take inventory against every feature ID; record Done / Partial / Missing / Blocked / Unverified plus evidence. Identify existing tests, build warnings, UX duplicates and compatibility issues. This is a required engineering step, **not** a new user-facing feature.
2. **Stabilise foundation:** compile cleanly, migration and settings persistence, one canonical navigation per feature, typed engine, no side-effect scans, safe elevation helper, backups/manifest, logs, result states, feature gating, accessible clean UI.
3. **Complete core preferences:** Explorer, classic context menu on compatible builds, appearance, privacy, startup, Chrome default route, save/export/import and minimal-click apply flow. Implement genuinely testable vertical slices.
4. **Complete core cleanup/apps:** temp, thumbnail, supported update cache, Recycle Bin with confirmation, combined scan; installed app list, **orphaned listing removal**, normal app uninstall and WinGet update workflows.
5. **Complete core repairs/maintenance:** SFC/DISM, DNS/network diagnostics, drive/OS info, restore point, history/rollback; verify real outputs and no false confirmations.
6. **Add extended features** while maintaining the *same four-destination UI*: safe preinstalled Appx debloat, browser cache, tasks/services read-only, Recall/Copilot supported controls, icon cache, power, resource view, profile management, app installation presets, large/duplicate file review, optional network tools and opt-in maintenance reminders.
7. **Research conditional/experimental features:** classic menu newer builds, Explorer grouping persistence, provisioned Appx removal, policy-limited privacy switches, optional advanced network repair. Only expose as functional when verified; document unsupported cases.
8. **Release hardening:** test multiple Windows configurations, update documentation and version, package portable deliverable, audit UI duplicate map, security review, complete test matrix, produce final implementation ledger.

**Implementation discretion:** use simple, supported methods and make engineering trade-offs without repeatedly asking the user. If a particular feature is blocked by Windows policy, build support, missing certificate, tooling, or a test OS that isn't available, keep moving on unrelated features. Never silently weaken safety requirements just to make a feature appear complete.

---

## 10. Required test plan

Automate logic and handler tests with mockable interfaces. Run Windows integration tests in **safe test environments / VMs**. Destructive app-removal, cache-cleaning, reset and registry-manipulation tests require controlled fixture machines, not production developer/user machines by default.

| Test | Expected evidence |
|---|---|
| T01 First launch no admin | UI starts normally, no unnecessary UAC, no mutation on open. |
| T02 Preferences persistence | Set two preferences, save, restart app, original choices remain, actual Windows state independently checked. |
| T03 Single-click reapply | Returning user changes Windows setting externally and applies saved preference via one SWAT button. |
| T04 No UI duplicates | Each operational feature has one screen/control/action; no second quick action elsewhere. |
| T05 Backup/Undo | Change real test registry value, preserve exact original type or absent value, revert correctly; detect external conflicts. |
| T06 System Restore not available | SWAT reports unavailable honestly; does not fabricate success or crash. |
| T07 Standard user elevation | Only elevated selected feature prompts UAC; non-admin flows remain usable. |
| T08 Temp scan safe | No deletion during scan, no junction traversal, locks skipped, measured vs estimated bytes distinguished. |
| T09 Recycle Bin consent | Recycle Bin not preselected, deletion warns clearly and cannot silently empty. |
| T10 Update cleanup | No direct routine `SoftwareDistribution` deletion; legitimate Windows cleanup if available; honest unsupported route. |
| T11 Broken uninstall entries | Fixture with stale HKCU/HKLM Win32 record detected; exact key backed up and listing removed after confirmation, application files unaffected. |
| T12 Protected apps | MSI product, Appx package, driver/security app and uncertain uninstall entry not force-deleted. |
| T13 Classic menu supported | On confirmed supported build actual context menu changes and restores, not just registry state. |
| T14 Classic menu unsupported | Updated Windows build ignores method; user sees Unavailable/Failed, not Done. |
| T15 WinGet missing/offline | Graceful diagnosis, no broken UI, no false update success. |
| T16 SFC/DISM | Real live progress/output, exit and servicing result correctly classified; cancellation is safe and honest. |
| T17 Profile import | Invalid/untrusted schema rejected, known choices staged, nothing changes automatically. |
| T18 Browser cache | Browser open or protected data: skip/ask, never remove passwords/cookies/history/bookmarks by default. |
| T19 Debloat | Only curated removable package selectable; core Store/WebView2/shell/framework packages protected. |
| T20 Startup restore | Disabling a supported item reversible with original command/meta; critical system tasks excluded. |
| T21 Offline operation | Core preferences/cleanup work offline, network only on requested WinGet/update/repair. |
| T22 UI scaling | 1280×720 at 150%; keyboard, screen reader accessible focus and primary actions remain visible. |
| T23 Batch error isolation | One failed target does not hide successes or cause unrelated actions to run unsafely. |
| T24 Logging/data privacy | Sanitised logs, local storage, correct ACLs, no telemetry or undisclosed transfer. |
| T25 Mixed build/edition | Home/Pro and 25H2/26H2 compatibility gates give correct feature-specific results; missing actual test coverage reported Unverified. |
| T26 Portability | Portable artifact starts on clean supported machine with no developer-only runtime, no installer and no autostart. |

**Quality gates:** compile passes; unit tests pass; real Windows integration results are attached where executed; **no critical security/data-loss defects**; no bogus working toggles, duplicate user workflows or unintended auto-deletions; fixed risk behaviours confirmed. Tests unavailable due to environment remain **Unverified**, not “Passed”.

---

## 11. Release, repository and deliverables

Kiro must deliver or update within the existing repository:

- [ ] Working **Visual Studio solution**, source code, project references, no mock-only buttons.
- [ ] Portable build output and repeatable build instructions; exact executable file(s), version, runtime prerequisites and tested OS.
- [ ] Unit tests and test execution instructions; integration/manual test evidence by Windows build and edition.
- [ ] Implemented feature registry with status, support gates, risk, ownership, detect/apply/verify/revert coverage.
- [ ] Local settings migration from prior releases, safe import/export, history/backup controls.
- [ ] Plain-English README and quick-start: **Open → Choose → Apply**, **Clean & Fix**, **Tools**, **Undo**.
- [ ] Changelog from existing v1.1 code / v1.3 submitted scope to completed v1.4 implementation.
- [ ] `FEATURE_STATUS.md` covering every feature ID in §6: **Done / Partial / Missing / Blocked / Unverified**, source path, test evidence, next action, and support build matrix.
- [ ] `LIMITATIONS.md` describing Windows restrictions and manual-only routes, especially classic context menu, per-folder grouping, privacy policy limitations, Windows Restore, and managed devices.
- [ ] `UI_ACTION_MAP.md` showing **one canonical location** and primary action per feature, confirming no duplicates.
- [ ] No unimplemented future feature is masquerading as an active switch.

### Final report format (mandatory)

```
SWAT v1.4 IMPLEMENTATION REPORT
Existing repository/revision: ...
Portable artifact(s): ...
Build result: Pass/Fail + command
Unit tests: ... passed / ... failed
Windows integration testing: builds/editions tested / not tested
UI flow verification: Preferences / Clean & Fix / Tools / About
Core features: Done / Partial / Missing / Blocked / Unverified
Extended features: Done / Partial / Missing / Blocked / Unverified
Conditional/experimental: Tested and working / Unavailable / Unverified
Security/safety exceptions: ...
Major remaining issues: ...
Exact next action if any: ...
```

A feature is **Done** only when real handler, support gating, user experience, verification, error behaviour and relevant testing exist. A toggle or a button with a mock operation is **not Done**. A feature that cannot work on a particular supported Windows build may still be considered **correctly build-gated** if it transparently reports its limitation; record platform-specific support separately.

---

## 12. Definition of “final version” / completion contract

The requested complete target is considered release-ready only when:

1. The **four-destination simple interface** is operational, uncluttered and contains **no duplicate actions**.
2. Saved Windows preferences work end-to-end; normal reapplication is **one application click** without unnecessary confirmation.
3. Clean & Fix scans automatically (read-only) and approved routine cleanups execute together with accurate outcomes.
4. The user-requested **broken Installed Apps entry cleanup** works on safely qualified Win32 orphan cases with exact backup, manual selection and optional restore.
5. The **classic right-click menu** is functional and reversible on **verified supported builds**, with honest unavailable behaviour on unsupported builds.
6. All **Core** features are actually implemented and tested, or have a documented platform-specific unsupported route consistent with this specification.
7. **Extended** features have been implemented and validated to the fullest safe extent possible; remaining items are individually identified as Blocked/Unverified and not shown as fake functional UI.
8. System-critical and personal user data remain protected; no silent removal, unsafe service disabling or fabricated repair/cleanup successes.
9. Portable application builds reproducibly and runs on the tested target Windows 11 configurations; private-code-signing exception documented, if applicable.
10. Kiro produces complete source, build artefacts, tests, feature ledger, OS support matrix and honest report of outstanding issues.

**Do not claim absolute universal compatibility** with Windows 11 because Microsoft changes builds, policies and shell behaviour. **Do not tell the user “everything is done” when only the UI or mocks exist.** Deliver the maximum actually safe/tested functionality with a precise remaining list.

---

## 13. Official reference starting points for implementation

Use current Microsoft guidance and verify again at implementation time; references are background and not proof that undocumented tweaks are supported.

- Windows 11 supported versions: https://learn.microsoft.com/en-us/windows/release-health/supported-versions-windows-client
- Windows 11 release information: https://learn.microsoft.com/en-us/windows/release-health/windows11-release-information
- .NET Framework included in Windows: https://learn.microsoft.com/en-us/dotnet/framework/install/on-windows-and-server
- WinGet: https://learn.microsoft.com/en-us/windows/package-manager/winget/
- Uninstall registry entries: https://learn.microsoft.com/en-us/windows/win32/msi/uninstall-registry-key
- Windows Storage Sense: https://learn.microsoft.com/en-us/windows/configuration/storage/storage-sense
- Windows image repair (DISM): https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/repair-a-windows-image
- SFC: https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/sfc
- Windows System Restore: https://learn.microsoft.com/en-us/windows/win32/sr/using-system-restore
- Appx removal: https://learn.microsoft.com/en-us/powershell/module/appx/remove-appxpackage?view=windows-11
- Windows privacy: https://learn.microsoft.com/en-us/windows/privacy/windows-privacy-compliance-guide
- Manage Recall: https://learn.microsoft.com/en-us/windows/client-management/manage-recall
- Classic context menu limitation discussion (non-authoritative Q&A; verify test behaviour): https://learn.microsoft.com/en-us/answers/questions/6057141/how-to-make-legacy-context-menu-the-default-with-t

---

## 14. Start-work instructions for Kiro (part of this specification)

1. Treat **this v1.4 file** as the authoritative full target. v1.3 was submitted previously; code may still reflect v1.1. Audit and build what exists **before editing**, preserve good implementations, and do not blindly repeat completed work.
2. **Work forward through the full scope** in §9; don't stop at an earlier phase or ask for design decisions already fixed here. Keep the main UI *extremely simple*. Implement engineering complexity invisibly.
3. **Start with a working build**, then add real features, validation and automated tests. Do not prioritise cosmetic mockups ahead of working operations.
4. Prioritise the two explicit user concerns: **clean stale Installed Apps entries** and **classic right-click menu**, plus minimal-click saved preferences and batch cleaning. Implement them safely, not through aggressive hacks.
5. Do not add multiple ways to complete the same task. Before release produce the one-feature/one-control UI action map.
6. If unsupported, blocked by policy/build or untested, record it clearly and continue other independent work. Never fabricate success. Avoid asking the user to approve every coding decision.
7. Produce the actual portable build, the feature status ledger, OS compatibility/testing evidence, unresolved items, and a concise plain-English implementation summary.

**Final product principle:** *Set Windows to my preferences. Clean and fix what I approve. Make the entire experience simple, quick, safe and honest.*
