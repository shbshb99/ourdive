# ourdive

[한국어](README.ko.md)

ourdive is a small Windows MCP server for Claude Code. It reads and operates desktop windows through UI Automation (the Windows accessibility API), and it keeps working while the screen is locked.

It is one C# file, one exe, and nine tools. It writes nothing to files or to the event log.

![How ourdive works](docs/how-it-works.svg)

## Why

I wanted an agent to take over routine desktop work on my own PC, with nothing kept on disk. The AI coordinating the build added a second goal: keep working after the screen is locked (Win+L). The drivers I looked at fell short on both:

- The open-source computer-use drivers I looked at refuse to act when the session is locked.
- They keep local journals, and those journals can hold what the agent typed, passwords included.

ourdive does the opposite on both points. UI Automation reads and control-pattern actions (Invoke, Value, Toggle, SelectionItem, ExpandCollapse) still work on a locked session, so ourdive uses them. Real keystrokes went to the Windows sign-in box instead of the target window, and real mouse clicks were not tried on a locked screen, so those two tools refuse and say why. Passwords go in through `put_secret`, which takes only the name of a secret, so the value never reaches the model or the conversation transcript.

## Try it in two minutes

You need Windows 10 or 11, Git and Claude Code. Nothing else to install: the build uses `csc.exe` from the .NET Framework 4 that ships with Windows.

```powershell
git clone https://github.com/shbshb99/ourdive.git
cd ourdive
powershell -ExecutionPolicy Bypass -File .\build.ps1   # makes bin\ourdive.exe
.\bin\ourdive.exe --check         # prints: owner ok, locked=False
claude mcp add --scope user ourdive -- "$PWD\bin\ourdive.exe"
```

Then open Character Map (`charmap`), start a new Claude Code session in any folder and ask:

> Character Map is open. Use ourdive to read that window, put hello in its text box, and tell me what the box says now.

By default Windows refuses to run `.\build.ps1` directly. `-ExecutionPolicy Bypass` allows it for this one run and changes no setting.

`build.ps1` writes a hash of this machine (MachineGuid) and your Windows account (SID) into the exe. The exe exits with code 3 on any other machine or account. Build it on the machine and account where it will run.

Secrets for `put_secret` live in `%LOCALAPPDATA%\ourdive\secrets` unless `OURDIVE_SECRET_DIR` is set (`claude mcp add --scope user ourdive -e OURDIVE_SECRET_DIR=C:\path\to\secrets -- ...`). If ourdive is already added, run `claude mcp remove ourdive` first.

Optional self-test. It needs PowerShell 7 (`pwsh`), Python on PATH and Chrome in its default folder. It opens Chrome with its own profile in the temp folder, Character Map and a Python http server on 127.0.0.1:8734, and closes only those at the end. Test 1 needs a build made for someone else:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Hash ('0' * 64) -Out ourdive_wrong.exe
.\bin\ourdive.exe --selftest       # prints: selftest ok 17
pwsh -NoProfile -File .\test\test.ps1
```

The suite has 42 checks and ends with `failed 0`. One of them runs only while the lock screen is in front, so an unlocked run shows 41.

## Tools

| Tool | What it does | Locked screen |
|---|---|---|
| `windows` | List visible windows: hwnd, pid, class, title. `filter` is a title regex | works |
| `read` | List the elements in a window. Each line starts with a ref such as `e12`. Password fields are never read | works |
| `click` | Press through UIA (Invoke, Toggle, Select, Expand). Compares window state before and after and reports what changed | works |
| `set_value` | Put text in a field, read it back, fail if it differs | works |
| `select` | Pick an option in a list by name and read it back | works |
| `put_secret` | Take a secret name, read `<name>.txt` from the secret folder, put it in a field. Returns only the length | works |
| `real_click` | Real mouse click, only if the window under the point is the one that was read | refuses: "locked: cannot do this" |
| `real_type` | Real keystrokes, only if the foreground window is the one that was read | refuses: "locked: cannot do this" |
| `key` | Send one key (Enter, Home, End, Up, Down, Tab, Esc) to the last window read, as window messages (PostMessage). No characters. With `ref`, focus moves there first, and nothing is sent if it cannot. It only sends, so `read` again to see the result | not refused; tested only with a simulated lock |

Secret files hold the value on the first line and, on the second line, where it may be used: `host: example.org` or `exe: program.exe`. Without that second line the secret is not put. For `host`, ourdive finds the address bar in the browser frame, outside the page, so a page cannot fake it, and the field's page must be https on that host or a subdomain (http only for localhost). For `exe`, the field must belong to that program. Secrets shorter than 4 characters are refused. Once a secret has been put, every later tool result shows it as `[masked]`.

## Measured numbers

These numbers compare ourdive with **our own previous method**: a script that started a new Windows PowerShell process for every call. They are not a comparison with any other product.

Each operation ran 50 times, on one PC, with the screen locked for the whole run. Raw data is in `bench/`. `python docs/recompute.py` rebuilds this table.

| Target | Operation | Method | Success | Median ms | p95 ms |
|---|---|---|---|---|---|
| local test page in Chrome | read window | ourdive | 50/50 | 122 | 188 |
| | | old PowerShell method | 50/50 | 8,011 | 17,712 |
| | click button | ourdive | 50/50 | 2,243 | 2,424 |
| | | old PowerShell method | 49/50 | 15,094 | 27,238 |
| | set text | ourdive | 50/50 | 2,047 | 2,062 |
| | | old PowerShell method | 50/50 | 12,841 | 24,178 |
| Character Map | read window | ourdive | 50/50 | 210 | 386 |
| | | old PowerShell method | 49/50 | 5,926 | 14,114 |
| | click button | ourdive | 50/50 | 4,581 | 5,273 |
| | | old PowerShell method | 0/50 | 3,020 | 3,722 |
| | set text | ourdive | 50/50 | 2,022 | 2,048 |
| | | old PowerShell method | 50/50 | 5,278 | 9,458 |

Read these numbers with the limits in mind:

- One PC only. It was doing other work during the runs, so the old method's times spread widely (Chrome read: 2.5 s to 24.4 s).
- Locked screen only. The unlocked case was not measured.
- The two methods do not do the same amount of work. ourdive reads the window again after each click or set to confirm it. The old method only checks its own exit code.
- On this PC a single UIA Invoke or SetValue call took about 2 s while locked. The fastest ourdive set was 2,011 ms. Most of a click or set is that wait, not ourdive.
- The old method failed every Character Map click because Windows PowerShell saw the button as a Pane with no Invoke pattern. ourdive saw the same button as a Button.
- The original driver that ourdive is modeled on was not run on this PC. Nothing here measures it.
- This table was measured before a hardening pass. The hardened build was measured again with 10 runs per operation; the medians were close to the ones above.

## Real use

I gave ourdive the list reading in a daily automation that checks a booking site. On the same screen, my old script and ourdive took turns, 10 reads each, and all 10 pairs matched. The median time went from 19.2 s to 12.2 s. Reading a table on the same site got slower (median 16.0 s to 26.3 s), because ourdive reads the whole window each time the table changes while the old script looks up one field. That part stays on the old script.

During those runs `read` failed twice with a COMException while Chrome was redrawing the table. `read` now tries again, up to 5 times.

## Safety

ourdive lets an agent act on a machine that nobody is watching. That is why it exists, and it is also the main risk.

- Run it only on your own PC, under your own Windows account. The build lock enforces this weakly; see Limits.
- A locked screen keeps people away from the keyboard. It does not stop the agent. Anything the agent can click, it can click while you are away.
- Do not use it to get past a lock screen, sign-in or security prompt. It does not try to, and real input refuses while locked.
- Do not point it at sites or programs whose terms forbid automation.
- Do not let it make payments or send messages for you unless you check the result afterwards.
- Never pass a password through `set_value` or `real_type`. Tool arguments and results stay in the Claude Code transcript (`~/.claude/projects`). Use `put_secret`.

An early build did not notice the lock screen. `real_type` sent test text into the Windows sign-in box (no Enter, so nothing was submitted). ourdive now treats a foreground LockApp or LogonUI window as locked.

## Limits

- The machine/account lock stops accidental runs elsewhere. Anyone with the source can remove it and rebuild.
- While `put_secret` runs, the secret sits in this process's memory. .NET strings cannot be wiped.
- Masking works only when the secret appears as is. If an app changes it (case, spaces, part of it), it is not masked. A new ourdive process does not know earlier secrets.
- The `host` check is built around Chrome's window layout. With two edit boxes in the browser frame (for example the find bar open) it refuses. Edge and Firefox were not tested.
- `click` judges success by whether the window changed. A window with a ticking clock can look "changed" when nothing was pressed. Check the reported change.
- When a locked session makes a classic Win32 button throw, ourdive waits 1 s for the window to change and, only if nothing changed, sends `BM_CLICK` to that button. If the first press lands more than 1 s late, the button is pressed twice. The tool result says when `BM_CLICK` was sent.
- Choosing an item in a classic Win32 ComboBox sometimes fails while locked. ourdive reports it as a failure.
- Apps that do not expose accessibility (games, some canvas apps) cannot be read. Start Chrome with `--force-renderer-accessibility`.
- The test suite has also passed on an unlocked screen: 36 checks before `key` was added, 41 after. That run found a weak spot. Chrome adds buttons to its frame by itself (a media control, for example), and `click` counted such a button as a change, so a press that did nothing looked successful. When the window has a web page, `click` now ignores buttons in the browser frame.
- `real_click` and `real_type` succeeding on an unlocked screen is not covered. The suite checks only that they refuse while locked. The timings in the table were taken only on a locked screen; whether the screen was locked was not recorded for the ones under Real use.
- `key` works only when the window passes the key on to the focused element, as Chrome does. `read` again to see whether it landed.
- "No files written" was checked by watching drive C: during a test run and searching every changed file for a random marker: 0 files held it, apart from one control file written on purpose. Files created and deleted during the run could not be inspected, so that part rests on the source code, which has no file, socket, registry-write or event-log code.

## Relation to the original

ourdive copies no code. It reimplements, in one C# file of a few hundred lines, the approach of the Windows part of:

- openJiuwen-ai/computer-use, commit a42ba92, Apache-2.0
- ThinkFlowLab/openSkydive, commit f2e35cd, Apache-2.0 (the app that exposes that driver over MCP)

What is different:

1. No journal. The original writes session logs under `~/.computer-use/logs/`, including each step's code and so the text it typed.
2. Locked session. The original refuses reads and input when the desktop is locked. ourdive does UIA reads and pattern actions, and refuses only real input.
3. Lock detection. The original checks the input desktop name. On the test PC that check said "Default" (unlocked) at the lock screen, so ourdive also treats a foreground LockApp or LogonUI window as locked.
4. Build lock to one machine and one account.
5. `put_secret`.
6. Removed: screenshots, code execution, the app, model calls, update checks, auto-start.

I offered the original a fix that lets a host turn the session journal off: https://github.com/openJiuwen-ai/computer-use/pull/178 (not merged yet).

See `NOTICE`.

## License

Apache License 2.0. See `LICENSE` and `NOTICE`.

Author: shbshb99
