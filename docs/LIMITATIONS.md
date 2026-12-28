# Known limitations and decisions

Rule: say what SWAT can inspect, what it changed, what it could not change and what it can restore.

## Platform
- "Supported" = Home/Pro x64 on Windows 11 builds 26200 (25H2) up to but not including 28000, and on Windows 10 22H2 (see below). The 26H2 build number is **not confirmed**; the range is an assumption. Other Windows 11 builds, other editions and ARM64 are shown as not tested. Windows 10 releases before 22H2 are unsupported.
- Development machine: Windows 11 Home, build 26300.10251, standard (non-admin) session.

## Elevation
- The elevated helper is the same `SWAT.exe` started with `--worker`. A portable EXE in a user-writable folder (for example Downloads) can in principle be replaced by other software running as you before you approve the UAC prompt.
- The EXE is not code-signed, so the UAC prompt shows "Unknown publisher".
- The real UAC prompt and elevated helper have had little hands-on testing; the protocol and refusal rules are covered by automated tests over a real named pipe.
- If the helper is killed mid-run, its last journal entry may still read "Running"; it is marked Interrupted the next time SWAT checks history.

## Restore points
- Windows normally allows one restore point per 24 hours and silently skips extra requests. If one was made in the last 24 hours, SWAT says "Already have one" and carries on.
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
- App switches cover the current user's Run list and Startup folder. Non-Microsoft logon and startup tasks can also be switched off (needs administrator permission). All-users items, services and Store-app startup tasks are listed (where applicable) but not changed.
- The change takes effect the next time you sign in. Running apps are not closed.

## Cleanup
- Temp: only `%TEMP%` inside `%LOCALAPPDATA%`, files older than 24 hours, no links, no system files. Irreversible.
- Thumbnail cache: Explorer usually holds these files open, so many are skipped while you are signed in.
- Recycle Bin: emptied for your account on all drives. Irreversible.
- Space preview sizes are estimates; after-run sizes are measured from what was actually removed.

## Apps
- Installed apps: desktop apps come from the Uninstall registry keys, and Microsoft Store apps are read separately from Windows.
- WinGet: columns are found from the header line. Apps whose id WinGet truncates with "…" are marked "package id unknown" in the list and aren't offered for update.

## Data and packaging
- History keeps the newest 200 batches.
- **Export My Preferences** saves preference ids and chosen options only: no paths, secrets or logs.
- The EXE is unsigned, so SmartScreen warns downloaders, and each new build starts with no reputation. Windows 11 PCs with Smart App Control turned on may block it with no "Run anyway" option. Signing would not remove the warning at once; reputation builds up over time.
- Visual checks (scaling, dark/high contrast, keyboard, Narrator) are on the manual test plan and not yet done.

## Added in 2026.12.13.3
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
## LAN speed test (2026.12.19.1)
- Needs S.W.A.T. on both PCs, on the same network, IPv4 only. It refuses anything that isn't a private or link-local address, so it never tests across the internet.
- The first time a PC waits, Windows Firewall may ask to allow S.W.A.T. (choose Private networks, then Allow); on a standard account that needs an administrator. SWAT never changes firewall rules itself.
- The 4-number PIN only pairs the two PCs. It is short on purpose, so someone on the same network could in theory guess it; that is why the wait ends after 3 wrong PINs, stops after one test or 3 minutes, and carries only random test data. Nothing is encrypted and nothing but test data is sent.
- Finding by PIN uses a UDP broadcast. Some routers (guest Wi-Fi, "AP isolation") and VLANs block it or block PC-to-PC traffic altogether; then typing the address shown on the waiting PC may also fail, and the result will say it couldn't reach the PC.
- One TCP stream for 5 seconds each way. That fills a 1 Gbit/s link but can read low on 10 Gbit/s links. Wi-Fi results vary a lot from second to second.
- If this PC has several adapters (for example WSL or VPN), the one that reaches your router is used for the address shown.
- **Dedicated test server:** open to any PC on the local network with no PIN, so anyone on that network can run a test against it while it's ticked. It stays on only while the LAN window is open and ticked. Up to 20 PCs can wait (2 per PC); each waits at most 10 minutes. It only sends random test data.
- The server list comes from a broadcast, so servers behind other routers, VLANs or "AP isolation" won't appear.

## Network and connection tools (2026.12.28.1)
- **Bluetooth:** only paired devices are listed. Leftover hidden entries that Device Manager keeps for devices removed long ago aren't shown; they can't connect to the PC. Removal can't be undone; pair the device again to use it.
- **Bluetooth:** a device whose connected state Windows doesn't report is treated as connected and can't be removed here. Use Settings > Bluetooth & devices for it.
- **Network drives:** Windows doesn't let any app read a saved Windows login's password, so S.W.A.T. shows the username only. Change login replaces the saved login; the old one can't be brought back.
- **Network drives:** Change login closes every open connection to that server so the new login can be used. Other drives on the same server show as disconnected until they're opened again. Files open on the server from this PC may need saving first.
- **Network drives:** only drives mapped for the signed-in user are listed. Drives mapped from an administrator window, or by a login script for all users, may not appear.
- **Network drives:** the saved login is written for the server name exactly as it appears in the drive path. A login saved under another name for the same server (for example its IP address) is left alone.
- **Saved logins:** only Windows logins for servers and PCs are listed (the "Windows credentials" in Credential Manager). Website and app sign-ins are left alone.
- **Saved logins:** after one is removed, Windows first tries your own sign-in on that server. If the server refuses it, the password box can say "incorrect" before you type anything. Type that server's username and password and tick "Remember my credentials".
- **Saved logins:** if Windows keeps using the old login after removal, sign out and back in.

## Windows 10 (2026.12.28.3)
- Supported: Windows 10 version 22H2, Home and Pro, 64-bit. Older releases are reported as not supported. The app is x64, so it cannot run on 32-bit Windows 10 or Windows 10 on ARM.
- Microsoft ended normal support for Windows 10 on 14 October 2025. Home users can get security updates until 12 October 2027.
- Taskbar search and Task view changes may need File Explorer restarted, or a sign-out.
- The list of optional preinstalled apps is the same as on Windows 11, so Windows 10-only extras such as Paint 3D are not offered.
