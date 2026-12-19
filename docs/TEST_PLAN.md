# Manual test plan

Automated: `dotnet test SWAT.Tests` (151 tests). Spec v1.3 adds the checks in section G below. This is the manual checklist from spec sections 8 and 9.
Result stays **Not run** until a person runs it on the stated machine.

Machines for release: Windows 11 Home and Pro, 25H2 and 26H2, standard and administrator account, System Restore on and off.

## A. Shell
| # | Check | Expected | Result |
|---|---|---|---|
| A1 | Launch from a standard account | No UAC prompt, Dashboard shown, nothing next to the EXE | Pass on dev PC (Win 11 Home 26300): starts, responds, log clean |
| A2 | Version | `2026.12.13.1` in sidebar and About | Not run |
| A3 | 100% and 150% scaling at 1280x720 | No clipped controls | Not run |
| A4 | Dark, light, high contrast | Readable, focus visible. Window background follows theme (fixed 2026.12.13.1) | Not run |
| A5 | Check for Updates | Opens site only on click | Not run |
| A6 | Search "dns", "startup", "chrome" | Results across categories | Not run |
| A7 | Keyboard only incl. Run window | Focus starts on Cancel | Not run |
| A8 | Narrator | Card names, Select checkboxes, choice items announced | Not run |
| A9 | Network disconnected | App works; WinGet and network test explain failure | Not run |
| A10 | Scan this PC | Read-only; WinGet/network tests skipped and noted | Not run |
| A11 | Save selection, Clear, Load selection | Same items reselected; nothing runs | Not run |

## B. Settings changes
| # | Check | Expected | Result |
|---|---|---|---|
| B1 | Show extensions / hidden files / Open to This PC | Success + Verified; Restore puts it back | Not run |
| B2 | Align taskbar left | Success; "Restart Explorer..." button; confirm dialog; taskbar moves | Not run |
| B3 | Advertising ID | Settings > Privacy > General shows it off; Restore turns it back | Not run |
| B4 | Tips and suggestions | Lists present switches only; Settings shows them off; Restore | Not run |
| B5 | External change then Restore | Second confirmation | Not run |

## C. Cleanup
| # | Check | Expected | Result |
|---|---|---|---|
| C1 | Temp files with some files locked | Partial with skipped list; all locked = Failed "Nothing was deleted" | Partial seen on dev PC before the fix; Failed case covered by test |
| C2 | Recycle Bin with items | Confirmation required; emptied; measured size | Not run |
| C3 | Thumbnail cache while signed in | Some skipped "in use"; nothing else in the folder deleted | Not run |
| C4 | Space preview | Each category shown; WU leftovers "Unavailable" | Not run |

## D. Administrator actions
| # | Check | Expected | Result |
|---|---|---|---|
| D1 | Select DISM CheckHealth, Run from standard account | One UAC prompt; output streams; result shown; History has the entry | Not run |
| D2 | Decline the UAC prompt | Actions shown Skipped "permission was declined"; nothing changed | Not run |
| D3 | SFC with restore point on, System Restore enabled | Restore point first, then SFC streams; Cancel shows "Cannot safely interrupt" | Not run |
| D4 | SFC with System Restore off | Restore point Failed; SFC Skipped; nothing changed | Not run |
| D5 | As D4 with "Continue without" ticked | SFC runs | Not run |
| D6 | Second restore point within 24 h | Reported as not created (Windows limit) | Not run |
| D7 | Flush DNS | Success; no restore point requested | Not run |
| D8 | Mixed batch (Flush DNS + Show extensions) | One UAC prompt; both results listed | Not run |
| D9 | Run SWAT as administrator | No UAC prompt; admin actions run in-process | Not run |
| D10 | Kill SWAT.exe helper in Task Manager mid-run | Parent reports helper ended; History shows Interrupted | Not run |

## E. Startup, apps, network, defaults
| # | Check | Expected | Result |
|---|---|---|---|
| E1 | Startup toggle: turn off one app, sign out/in | App does not start; Task Manager shows Disabled; Restore re-enables | Not run |
| E2 | Installed apps | Matches Settings > Installed apps (desktop apps) | Not run |
| E3 | WinGet updates (online / WinGet missing / first-run agreement) | List / NotInstalled / plain explanation | Not run |
| E4 | Network test | Gateway and DNS ping results | Not run |
| E5 | Chrome installed / not installed | Shows current default; opens Default apps / says not installed | Not run |
| E6 | Drive health | Lists disks or "Not supported" | Adapter returns data on dev PC (test) |

## F. History
| # | Check | Expected | Result |
|---|---|---|---|
| F1 | Kill SWAT mid-run, restart | Interrupted entry | Automated |
| F2 | Export history, Clear logs | Works; only `swat-*.log` removed | Not run |

## G. Spec v1.3 simplicity and new features
| # | Check | Expected | Result |
|---|---|---|---|
| G1 | First run: change two switches, Apply | One click; result shows "2 settings applied"; no advanced screen | Not run |
| G2 | Reopen after Windows differs | Headline "N settings need applying"; Apply is enabled; nothing ran at launch | Not run |
| G3 | Nothing differs | "You're all set." | Seen on dev PC before choices were saved: first-run headline shown instead (correct) |
| G4 | Open Clean & Fix | Scan starts by itself; total shown; nothing pre-ticked except categories you ticked before; Recycle Bin never pre-ticked | Pass on dev PC (612 MB found, nothing ticked) |
| G5 | Broken listings | Entries shown un-ticked; Remove asks once; entry gone from Settings > Installed apps; "Put the listings back" restores it; program files unchanged | Not run (4 candidates found on dev PC) |
| G6 | Classic right-click menu | Switch on, Apply, Restart File Explorer, right-click: full menu. "Yes" records it; "No" undoes and shows "Not available on this Windows version" | Not run |
| G7 | Tools batch | Tick DISM check + DNS cache → one UAC prompt → one combined result | Not run |
| G8 | App updates | Check → tick one → Update selected → one confirmation → only that app updated | Not run |
| G9 | Duplicate audit | Each function reachable in exactly one place (docs/STATUS.md table) | Reviewed in code; manual Not run |
## H. Spec v1.4 additions (all Not run unless noted)
| # | Check | Expected |
|---|---|---|
| H1 | Close Chrome, tick Chrome cache, Clean Selected | Cache cleared; still signed in to sites; passwords and history intact |
| H2 | Review large and duplicate files; tick every copy in a group | Last copy un-ticks itself; moved files are in the Recycle Bin |
| H3 | Uninstall one small app | Its uninstaller opens; result "Uninstalled 1 of 1" only after it's gone |
| H4 | Remove preinstalled apps: News | Gone from Start; reinstallable from Store |
| H5 | Startup task switch off, Apply | One UAC prompt; Task Scheduler shows Disabled |
| H6 | Power plan change, then Undo | Plan changes and comes back |
| H7 | New profile from Privacy preset | Switches staged; nothing changes until Apply |
| H8 | Remove an all-users broken listing, then Put the listings back | Two UAC prompts; listing returns |
| H9 | Reset network settings | Strong warning; Restart Windows requested; no automatic restart |
| H10 | Monthly reminder on, check Task Scheduler, off | Task created and removed |
Read-only adapter checks (Store apps, tasks, power plans, services, permissions, browsers, reminder status) passed on Windows 11 Home 26300 via `V14WindowsTests`.