# Feature matrix

Status key: **Working** = implemented and covered by automated tests. **Settings link** = SWAT shows state where it can and opens the Windows page; it changes nothing itself. **Not started / Deferred** = not in the UI as a control.

Automated tests fake Windows for most handlers. Adapters marked (real) were also exercised read-only on the development PC. Nothing below has been run end-to-end by a person yet; see `TEST_PLAN.md`.

| ID | Feature | Risk | Admin | Status | Notes |
|---|---|---|---|---|---|
| `SYS.INFO` | Windows and hardware summary | Safe | No | Working | |
| `SYS.DRIVES` | Drive usage | Safe | No | Working | Network drives listed, not scanned. |
| `SYS.HEALTH` | Drive health | Safe | No | Working (real) | Windows Storage `MSFT_PhysicalDisk`. "Not supported" when Windows does not report it. |
| `SYS.RESTORE_STATUS` | System Restore status | Safe | No | Working (real) | Lists points only when elevated; otherwise says so. |
| `SYS.RESTORE_CREATE` | Create restore point | Moderate | Yes | Working | WMI `SystemRestore.CreateRestorePoint`. Success only when a new point is listed afterwards. Also offered automatically before system-altering admin batches. |
| `CLEAN.TEMP` | User temp files | Safe | No | Working | Now reports **Failed** when nothing could be deleted. |
| `CLEAN.RECYCLE` | Recycle Bin | Safe | No | Working (query real) | `SHEmptyRecycleBin`. Measured and re-checked. Irreversible. |
| `CLEAN.THUMBNAILS` | Thumbnail cache | Moderate | No | Working | Only `thumbcache_*.db`. Files Explorer holds open are skipped and reported. Never restarts Explorer. |
| `CLEAN.WINUPDATE` | Windows Update leftovers | Safe | No | Settings link | Does not touch SoftwareDistribution; opens Storage settings. |
| `CLEAN.SCAN` | Cleanup space preview | Safe | No | Working | Unmeasurable categories shown as unavailable. |
| `APP.INVENTORY` | Installed apps | Safe | No | Working | Uninstall keys (64/32-bit, user). No `Win32_Product`. Store apps not listed. |
| `APP.UPDATES` | WinGet updates | Safe | No | Working | Network; only on request. Handles missing WinGet, source agreement, offline, truncated ids. |
| `APP.UNINSTALL`, `APP.UPGRADE` | Uninstall / upgrade | Advanced / Moderate | Varies | **Not started** | Needs per-app confirmation design and WinGet failure testing. Settings link offered instead. |
| `EXP.EXTENSIONS`, `EXP.HIDDENFILES` | Explorer options | Moderate | No | Working | Exact restore. |
| `EXP.HOME` | Open Explorer to This PC | Moderate | No | Working | `LaunchTo` = 1. Exact restore. |
| `EXP.START_TASKBAR` | Align taskbar left | Moderate | No | Working | `TaskbarAl` = 0. Offers user-confirmed Explorer restart. Other Start/taskbar options: not changed. |
| `PRIV.ADS_ID` | Advertising ID | Moderate | No | Working | Respects `DisabledByGroupPolicy`. |
| `PRIV.SUGGESTIONS` | Tips and suggestions | Moderate | No | Working | Changes only ContentDeliveryManager switches **already present** on the PC; each saved and verified. |
| `PRIV.DIAGNOSTICS` | Diagnostic data | Safe | No | Settings link | Shows policy state. No zero-telemetry claim. |
| `PRIV.SEARCH_WEB` | Web results in Search | Safe | No | Settings link | No verified cross-build switch. |
| `PRIV.ACTIVITY` | Activity history | Safe | No | Settings link | |
| `START.INVENTORY` | Startup apps | Safe | No | Working | |
| `START.TOGGLE` | Enable/disable startup apps | Moderate | No | Working | Current-user Run and Startup folder items only, via StartupApproved (Task Manager's mechanism). Never deletes entries. Exact restore. |
| `START.IMPACT` | Startup impact | Safe | No | **Not available** | Windows does not expose credible per-item data to SWAT. Stated on the startup card. |
| `REPAIR.SFC` | System File Checker | Advanced | Yes | Working (fake-tested) | Streams output. Not killed on cancel. English result text; other languages fall back to exit code. |
| `REPAIR.DISM_CHECK` | DISM CheckHealth | Safe | Yes | Working (fake-tested) | No restore point (read-only). |
| `REPAIR.DISM_RESTORE` | DISM RestoreHealth | Advanced | Yes | Working (fake-tested) | Not killed on cancel. May use network. |
| `NET.DIAGNOSTICS` | Network diagnostics | Safe | No | Working | Pings only your gateway and DNS servers, on request. No MAC/SSID. |
| `NET.FLUSHDNS` | Flush DNS | Moderate | Yes | Working (fake-tested) | `ipconfig /flushdns`. |
| `HISTORY.LOG`, `HISTORY.ROLLBACK` | History and restore | Safe / Moderate | No | Working | Admin actions are journaled in the normal user's history. |
| `DEFAULT.CHROME` | Chrome as default | Safe | No | Settings link | Detects Chrome and current default; opens Default apps for Chrome. Never claims success. |
| `DEFAULT.APPEARANCE` | Theme shortcuts | Safe | No | Settings link | Shows light/dark mode. |
| `CONFIG.EXPORT`, `CONFIG.IMPORT` | Save/load selection | Safe / Moderate | No | Working | Ids only. Import validates schema and ids, selects only available items, never runs. |
| `ABOUT.VERSION`, `ABOUT.UPDATE` | About, Check for Updates | Safe | No | Working | |

## Engine and UI (spec sections 3, 4, 7)

| Requirement | Status |
|---|---|
| Elevation only when needed | Done. One UAC prompt per approved batch launches `SWAT.exe --worker` (hidden, short-lived). It runs only registered features that declare `NeedsAdmin`, validates every argument, and reports over a per-run named pipe restricted to the current user and Administrators. Declining UAC records the actions as Skipped. |
| Restore point before system-altering batch | Done. On by default for batches with Advanced/admin/machine changes (not for read-only checks or DNS flush). If it fails, the batch stops unless the user ticked "continue without". |
| Streamed tool output, honest cancel | Done. Live output pane. SFC/DISM repair show "Cannot safely interrupt" and finish. No invented percentages. |
| Restart policy | Explorer restart offered as a button after a change that needs it, with confirmation. Never automatic. |
| Network only on request | Done. "Scan this PC" skips WinGet and network tests. |
