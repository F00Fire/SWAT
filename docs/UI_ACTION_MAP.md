# UI action map (one location, one action per feature)

| Feature ID | Screen | Control | Primary action | Duplicated? |
|---|---|---|---|---|
| EXP.START_TASKBAR, EXP.TASKBAR_SEARCH, EXP.TASKVIEW, EXP.CLASSIC_CONTEXT, EXP.GROUPING, EXP.THEME | My Preferences > Windows appearance | Switch / drop-down | Apply My Preferences | No |
| EXP.EXTENSIONS, EXP.HIDDENFILES, EXP.HOME | My Preferences > File Explorer | Switch / drop-down | Apply My Preferences | No |
| PRIV.AD_ID, PRIV.SUGGESTIONS, PRIV.RECENT_ITEMS, PRIV.START_RECS | My Preferences > Privacy | Switch | Apply My Preferences | No |
| PRIV.DIAGNOSTICS, PRIV.START_WEB, PRIV.ACTIVITY, PRIV.RECALL route | My Preferences > Privacy | Settings links | Opens Windows Settings | No |
| START.TOGGLE, START.TASKS | My Preferences > Startup apps | Switch per item | Apply My Preferences | No |
| PERF.POWER | My Preferences > Power | Drop-down | Apply My Preferences | No |
| DEFAULT.CHROME | My Preferences > Browser | Switch + "Open Windows Default apps" | Manual step in Windows | No |
| PREF.MULTI / PERF.PROFILES / PREF.EXPORT / PREF.IMPORT | My Preferences bottom bar, beside Apply | Profile drop-down, links | Stage only; Apply My Preferences applies | No |
| CLEAN.SCAN | Clean & Fix | Automatic on entry, Refresh link | Read-only | No |
| CLEAN.TEMP, CLEAN.THUMBNAILS, CLEAN.BROWSER_*, CLEAN.RECYCLE | Clean & Fix > Files | Tick box | Clean Selected | No |
| CLEAN.WINUPDATE | Clean & Fix | Link | Opens Storage settings | No |
| CLEAN.LARGE, CLEAN.DUPLICATES | Clean & Fix > "Review large and duplicate files..." window | Tick box | Move selected to Recycle Bin | No |
| APP.BROKEN_SCAN / APP.BROKEN_REMOVE | Clean & Fix > Broken Installed Apps entries | Tick box | Remove selected listings (Undo link after) | No |
| REPAIR.*, NET.FLUSHDNS, NET.RESET, SYS.RESTORE_CREATE | Tools > Fix Windows | Tick box | Run selected | Only "Fix now" in a result window, which runs the repair for what a check found |
| REPAIR.UPDATE route, NET.DNS route | Tools > Fix Windows | Links | Opens Windows Settings | No |
| APP.UPDATES / APP.UPGRADE | Tools > Apps > App updates | Check for updates, tick boxes | Update selected | No |
| APP.UNINSTALL | Tools > Apps > Uninstall apps | Choose apps... picker | Uninstall selected | No |
| APP.BLOAT_SCAN / APP.BLOAT_REMOVE | Tools > Apps > Remove preinstalled apps | Choose apps... picker | Remove selected apps | No |
| SYS.INFO, SYS.DRIVES, SYS.SMART, SYS.RESTORE_STATUS | Tools > Information > PC details | Show | Read-only | No |
| NET.BT_REMOVE | Tools > Network > Bluetooth devices | Open... (one window): tick list, Remove selected / Remove all not connected | Confirm, then remove | No |
| NET.LOGINS | Tools > Network > Saved network logins | Open... (one window): tick list, Remove selected / Remove all... | Confirm, then remove | No |
| NET.DRIVES | Tools > Network > Mapped network drives | Open... (one window): per drive Change login... / Remove... | Save and reconnect / Remove drive | No |
| NET.DIAGNOSTICS, NET.PORTCHECK | Tools > Network | Test / Check | Read-only | No |
| START.INVENTORY, APP.INVENTORY, START.SERVICES, PRIV.PERMISSIONS, PERF.RESOURCE | Tools > Information | Show / Test / Check | Read-only | No |
| NET.LANSPEED | Tools > Network > Test LAN speed between two PCs | Open... (one window, two tabs). "Run a test": pick a server or type a PIN. "Let others test this PC": "Stay on as a test server (no PIN)" tick box, or Wait for a test (PIN) | Tick box / Wait for a test / Run speed test | No |
| SYS.SCHEDULE | Tools > Information > Monthly check-up reminder | Turn on / Turn off | Single toggle button | No |
| HISTORY.VIEW / HISTORY.UNDO, logs | About > Advanced | History and undo... | Undo selected | No (results screens offer Undo only for the batch just run) |
| ABOUT.VERSION, ABOUT.UPDATE, ABOUT.DOCS | About | Check for Updates, Help | | No |

`START.INVENTORY` (Tools) is read-only and lists all-users items; the switches for your own items are only in My Preferences.
