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
## I. LAN speed test (needs two PCs on one network)
| # | Check | Expected |
|---|---|---|
| I1 | PC A: Tools > Network > Test LAN speed > "Let others test this PC" > Wait for a test | Windows may show a firewall prompt (Allow on Private); a 4-number PIN appears |
| I2 | PC B: on "Run a test", type the PIN, Run speed test | Finds PC A by itself; about 15 s; both PCs show the same speeds and delay |
| I3 | PC B: type a wrong PIN | Clear message; PC A still waits; after 3 wrong PINs PC A stops |
| I4 | Don't connect for 3 minutes | PC A stops waiting by itself |
| I5 | Close the window while waiting | Listening stops (no S.W.A.T. port open afterwards) |
| I6 | Wired gigabit link | Roughly 900+ Mbit/s each way |
| I7 | Guest Wi-Fi / isolated network | Plain "couldn't find / couldn't reach" message, no crash |
| I8 | PC A: on "Let others test this PC", tick "Stay on as a test server (no PIN)" | Status "Ready"; stays on until unticked or the window closes |
| I9 | PCs B and C: open the LAN window | Both list PC A by name; B and C run tests at the same time | B tests first; C shows "You're next" then tests by itself; A lists both results |
| I10 | Two dedicated servers on one network | Both listed; picking either works |
| I11 | PC B closes its window while waiting in line | It leaves the line; the next PC still tests |
| I12 | Finish a test between two cabled 1 Gbit/s PCs | A result window opens on both PCs with the same grade (expected Good), three coloured rows and a Close button; the LAN window shows a one-line summary and Show result reopens it |
| I13 | Repeat with one PC on Wi-Fi, or with a large download running | Grade drops to Fair or Poor with reasons listed; both PCs agree |

## J. Network tools (2026.12.28.1)
| # | Check | Expected |
|---|---|---|
| J1 | Tools > Network > Bluetooth devices > Open... | Lists every paired device with "Not connected" or "Connected now"; connected ones can't be ticked. Read-only until you click Remove |
| J2 | Tick a device you no longer use, Remove selected | Confirmation says it can't be undone and how to pair again; device disappears from the list and from Settings > Bluetooth & devices |
| J3 | Remove all not connected | Only devices that aren't connected are offered; a connected keyboard or mouse stays |
| J4 | Turn a device on between listing and removing | Reported as "connected right now", not removed |
| J5 | Mapped network drives > Open... | Lists each drive letter, path, connected state and username; no password is shown anywhere |
| J6 | Change the password on the NAS, then Change login... with the new password | Drive reconnects; after a restart it reconnects by itself without asking |
| J7 | Change login... with a wrong password | "Username or password is wrong"; the drive is still listed (not connected) and the old saved login is unchanged |
| J9 | Saved network logins > Open... | Lists every server with a saved Windows login, its username and date; no password shown |
| J10 | Tick one server, Remove selected | Only that login goes; other servers stay connected; opening that server asks for the password again |
| J11 | Same with a file open on that server | The file is not closed; the message says it's still connected |
| J8 | Remove... a drive | Confirmation shows the path; the drive leaves File Explorer and doesn't come back after a restart; saved login deleted only if no other drive uses that server |

## K. Windows 10 22H2 (Home or Pro PC)
Tested by the owner on a Windows 10 PC on 2026-12-28: no problems found.
| # | Check | Expected |
|---|---|---|
| K1 | Run SWAT.exe | Starts without asking to install .NET; no warning banner |
| K2 | My Preferences | No classic right-click menu, taskbar icons or Start recommendations rows; no Recall link; "File Explorer opens to" offers Quick access |
| K3 | Change Show file extensions and Colour mode, then Apply My Preferences | Both change; History can undo them |
| K4 | Change Search on the taskbar and Task view, then Apply | The taskbar changes (restart File Explorer if it does not) |
| K5 | Never group files in folders, Apply, restart File Explorer | Folders stop grouping; answer "No, undo it" if not |
| K6 | Clean & Fix: clean temporary files and a browser cache | Sizes are shown, then cleared |
| K7 | Tools > Fix Windows: Clear the DNS cache and Create a restore point | One administrator prompt; each succeeds or explains why not |
| K8 | Tools > Network: Bluetooth, Saved network logins, Mapped network drives | Each lists what Windows has |
| K9 | LAN speed test with a Windows 11 PC | Finds the other PC; both show the same grade |
| K10 | Tools > Fix Windows > Change DNS servers | The network status page opens |

## L. Layout and appearance (2026.12.28.4)
| # | Check | Expected |
|---|---|---|
| L1 | Open each page in light and in dark mode | Text on blue buttons is easy to read; scrollbars and tick boxes match the theme |
| L2 | Make the window as small as it goes | Tabs and profile controls wrap; nothing is cut off |
| L3 | Tools: pick a tab, visit another page, come back | The same tab is still selected |
| L4 | Keyboard only: reach the tabs, switches, tick boxes and "i" buttons | Each can be reached and used |
| L5 | Turn on a Windows contrast theme | All text and controls are visible |
| L6 | Narrator on My Preferences | Each switch and "i" button is read with the setting's name |

## M. Fix Windows results (v1.0)
| # | Check | Expected |
|---|---|---|
| M1 | Check Windows for damage on a PC with a repairable image | "Problem found", with a Fix now button |
| M2 | Click Fix now | Confirmation lists the image repair, then the system file repair; both run |
| M3 | Run a second repair the same day | Restore point shows "Already have one" and the repair runs |
