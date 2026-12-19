# Known limitations and decisions

Rule from the spec: say what SWAT can inspect, what it changed, what it could not change and what it can restore.

## Platform
- "Supported" = Windows 11 Home/Pro x64, builds 26200 (25H2) up to but not including 28000. The 26H2 build number is **not confirmed**; the range is an assumption. Other builds, editions and ARM64 are shown as Untested; Windows 10 as Unsupported.
- Development machine: Windows 11 Home, build 26300.10251, standard (non-admin) session.

## Elevation
- The elevated helper is the same `SWAT.exe` started with `--worker`. A portable EXE in a user-writable folder (for example Downloads) can in principle be replaced by other software running as you before you approve the UAC prompt. UAC shows the file's name and publisher; once the EXE is code-signed, the prompt shows your verified publisher name. Sign before public release.
- The UAC prompt for an unsigned file shows "Unknown publisher".
- End-to-end elevation (real UAC prompt, helper, pipe) has **not** been run on a real machine yet; the protocol and refusal rules are covered by automated tests over a real named pipe.
- If the helper is killed mid-run, its last journal entry may still read "Running"; it is marked Interrupted the next time SWAT checks history.

## Restore points
- Windows limits automatic restore points (normally one per 24 hours) and silently skips extra requests. SWAT reports that as Failed with an explanation, because no new point appeared.
- SWAT never turns System Restore on. If it is off, restore point creation fails and the batch stops unless you choose to continue without one.

## Repairs and tools
- SFC and DISM results are recognised from English output. On other display languages SWAT falls back to the exit code and says it could not read the result text.
- SFC and DISM RestoreHealth are never killed when you press Cancel. SWAT waits for them to finish, then stops the batch.
- Flush DNS runs elevated because its result is machine-wide; it can also work without admin, but SWAT keeps one consistent path.

## Settings changes
- Explorer, taskbar, advertising ID and suggestion switches are per-user registry values written, re-read and journaled. Already-open Explorer windows may need F5; taskbar alignment may need an Explorer restart (offered as a button).
- Policy detection covers `NoFolderOptions` (Explorer options) and `DisabledByGroupPolicy` (advertising ID). Other policies that lock these settings are not detected.
- Suggestions: only ContentDeliveryManager switches that already exist on the PC are changed. Windows updates can add or retire switches.
- Web results in Search, diagnostic data, activity history, Windows Update cleanup and Chrome as default browser are Settings links only. SWAT reports what it can read but makes no change.

## Startup
- Toggle covers the current user's Run list and Startup folder only. All-users items, scheduled tasks, services and Store-app startup tasks are listed (where applicable) but not changed.
- The change takes effect the next time you sign in. Running apps are not closed.

## Cleanup
- Temp: only `%TEMP%` inside `%LOCALAPPDATA%`, files older than 24 hours, no links, no system files. Irreversible.
- Thumbnail cache: Explorer usually holds these files open, so many are skipped while you are signed in.
- Recycle Bin: emptied for your account on all drives. Irreversible.
- Space preview sizes are estimates; after-run sizes are measured from what was actually removed.

## Apps
- Installed apps: desktop apps from Uninstall keys only; Microsoft Store apps are not listed.
- WinGet: read-only list. Columns are found from the header line; names and ids WinGet truncates with "…" are marked "package id unknown". Uninstall and upgrade are not implemented in this version.

## Data and packaging
- History keeps the newest 200 batches.
- Saved selections (`Save selection...`) contain feature ids only.
- The EXE is unsigned; SmartScreen will warn downloaders.
- Visual checks (scaling, dark/high contrast, keyboard, Narrator) are on the manual test plan and not yet done.

## Added in 2026.12.13.3 (spec v1.4)
- **Classic right-click menu:** uses the per-user override Windows 11 reads when File Explorer starts. Microsoft may stop honouring it; SWAT asks you to confirm the visible menu once per Windows build and marks it unavailable if you say it didn't work.
- **Never group files:** best effort. Explorer remembers grouping per folder (Shell Bags), so there is no global setting. SWAT turns grouping off in folders that have it and sets a default for the main folder types; a folder you later change with Group by will group again. Close extra Explorer windows before applying (they can write their old view back), then restart File Explorer. SWAT asks you to confirm on screen once per Windows build.
- **Recall:** not offered as a switch. Presence and snapshot control can only be verified on a Copilot+ PC; SWAT links to Windows Settings.
- **All-user (provisioned) app removal:** not offered until tested in a VM.
- **Repair Windows Update:** no reset sequence is run; SWAT links to Windows' troubleshooters.
- **Optional diagnostic data and DNS servers:** changed in Windows Settings only (machine-wide, policy-controlled settings).
- **Browser cache:** skipped while the browser is open (SWAT never closes it). Edge often keeps running in the background; close it from the system tray first.
- **Uninstall apps:** runs each app's own uninstaller and checks whether its listing disappears within 90 seconds. Uninstallers that need a restart or that you cancel are reported as not finished.
- **Startup tasks:** only non-Microsoft logon/boot tasks; changing them needs administrator permission; undo by switching back.
- **Power plan:** only shown when Windows offers two or more plans (many modern laptops have one plan and a power-mode slider, which SWAT doesn't change).
- **Drive health:** health and status only; temperature and wear counters aren't read.
- **Monthly reminder:** points at SWAT.exe's current location; turn it on again if you move the file.
- **Store app list and preinstalled apps** use Windows PowerShell with scripts built into SWAT (no user scripts).