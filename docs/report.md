# What still works on a locked Windows session: notes from building a small accessibility-based MCP server

Technical report, not peer reviewed. Author: shbshb99. December 2026.

Every number in this report comes from `bench/raw_ours.csv` and `bench/raw_ps.csv` through `docs/recompute.py`, or is quoted from a test output named in the text. Claims without a measurement are marked **not measured**. References are in `docs/refs.bib`.

## Abstract

Computer-use agents usually assume an unlocked, interactive desktop. We built ourdive, a single-file C# MCP server that drives Windows applications through UI Automation (UIA), and ran it with the session locked. On one Windows 11 PC, with the lock screen in front for the whole run, UIA tree reads, Invoke and SetValue succeeded in 50 of 50 attempts each on a local test page in Chrome and on Character Map (300 attempts, 0 failures). Median read time was 122 ms and 210 ms. Invoke and SetValue each took about 2 s, and that time is almost all inside the UIA call itself: the fastest SetValue was 2,011 ms. Real keyboard input did not reach the target window. In one early run it went into the Windows lock screen instead. On this PC the usual lock test, comparing the input desktop name, reported "Default" at the lock screen, so we added a foreground-window check. The comparison method is our own previous script, which started a new PowerShell process per call. It is not another product. All results come from one PC and the locked condition only.

## 1. Motivation

Computer-use agents operate graphical interfaces for a person [zhang2024guisurvey; xie2024osworld; bonatti2024waa]. On Windows, UIA exposes controls as a tree with patterns such as Invoke and Value [zhang2024ufo; zhang2025ufo2]. Hybrid interfaces combine code, accessibility and vision [wang2026hcu].

Our use case was plain: keep routine desktop work going after the person locks the screen and leaves. The driver we started from, openJiuwen computer-use [openjiuwen_cu] as used by openSkydive [openskydive], refuses observation and input when the desktop is not interactive. We wanted to know which operations actually need the interactive desktop. We also offered that driver a fix that lets a host turn its session journal off (https://github.com/openJiuwen-ai/computer-use/pull/178, not merged at the time of writing).

A second concern was what the agent leaves on disk. That driver writes a session journal, and downstream users have reported that typed text ends up there in plain text [openskydive_issue43; openskydive_pr280]. Prior work studies privacy in agent transcripts and exported traces [xia2026slotguard; xu2026evidence; anne2026redaction] and leakage through MCP servers [yan2026mcpleak]. Our case is narrower: a local file on the user's own disk.

## 2. Related work

- Benchmarks and systems: OSWorld [xie2024osworld], Windows Agent Arena [bonatti2024waa], OSWorld-MCP [jia2025osworldmcp], UFO and UFO2 [zhang2024ufo; zhang2025ufo2], hybrid computer use [wang2026hcu], NOCA [li2026noca].
- Accessibility and agents: the accessibility gap between agents and assistive-technology users [mohanbabu2026a11ycua].
- Security and privacy: vulnerabilities in computer-use agents [jones2025sok], threat survey [chen2025jarvis], contextual integrity [goel2026careless], privacy-preserving GUI agents [wang2026guiguard].
- Locked sessions: UFO2 runs the agent in a separate virtual desktop so it does not interfere with the user [zhang2025ufo2]. The driver we studied offers an isolated session. We did not find prior work that measures agent operation on the user's own locked session. That search covered arXiv only, on 2026-12-23. Semantic Scholar was rate-limited and not searched. Crossref keyword search returned nothing relevant.

## 3. System

ourdive is one C# file built with the `csc.exe` that ships with .NET Framework 4. It speaks MCP over stdio and offers nine tools: `windows`, `read`, `click`, `set_value`, `select`, `put_secret`, `real_click`, `real_type`, `key`.

- Reads and actions use managed UIA (UIAutomationClient).
- `click` compares window state before and after and returns what changed. `set_value` and `select` read the value back.
- `real_click` and `real_type` use real input and run only when the session is not locked and the target window is in front.
- `key` posts WM_KEYDOWN and WM_KEYUP for one of seven named keys (no characters) to the last window read, after moving focus to a given element. It is not real input, so it is not refused while locked.
- `read` retries the tree scan up to 5 times on COMException.
- Lock test: the input desktop must be named "Default", and the foreground window must not belong to LockApp or LogonUI.
- The source has no code that writes files, opens sockets, writes the registry or writes the event log. The only file read is the secret file in `put_secret`.
- The exe is bound at build time to a hash of the machine GUID and the account SID.
- `put_secret` takes a secret name. The secret file names where the value may go on its second line (`host: <address>` or `exe: <program>`). For `host`, the address bar is found in the browser frame outside the page document, and the field's documents must be https on that host (http only for localhost). Once put, the value is replaced by `[masked]` in every tool result, before any truncation.

## 4. Method

- One PC: AMD Ryzen 5 5625U, 16 GB RAM, Windows 11 Pro build 26300.10253. These were read from the same PC after the runs, not logged with them.
- The PC was running other work during the runs. Load was not controlled or recorded.
- Locked condition only. The lock screen (LockApp) was in front for the whole run, and `ourdive.exe --check` reported `locked=True`. The unlocked condition could not be measured because the session was not unlocked during the work.
- Targets: a local HTML test page in Chrome started with `--force-renderer-accessibility` and a separate profile, and Windows Character Map. Notepad was dropped: on launch it restored an unsaved document from earlier use, so the test left it untouched and closed only the process it had started.
- Operations: read the window tree, click one button, set one text field. 50 repetitions each.
- Two methods:
  - **ourdive**: one long-running process, called over stdio. Success means the tool's own check passed (window changed after click, value read back after set).
  - **old method**: our previous script, which started a new Windows PowerShell process for every call and used the same UIA patterns. Success means exit code 0. It did not read anything back.
- Timing: wall clock around each call, measured by the calling script.
- Summary statistics: median of 50 (mean of the two middle values), p95 by nearest rank.
- Table 1 was measured before a hardening pass (secret binding and masking, the click retry change below). The hardened build was measured again with 10 runs per row, locked, 60 of 60 successful; medians stayed close to Table 1 (for example Chrome read 133 ms, Chrome click 2,243 ms, Character Map click 4,503 ms). Those 10-run rows are not in the raw files.

## 5. Results

### 5.1 Operations on a locked session

Table 1. Success and latency, locked session, n = 50 per row.

| Target | Operation | Method | Success | Median ms | p25 ms | p75 ms | p95 ms | Min ms | Max ms |
|---|---|---|---|---|---|---|---|---|---|
| Chrome test page | read | ourdive | 50 | 122 | 112 | 138 | 188 | 100 | 231 |
| Chrome test page | read | old | 50 | 8,011 | 4,468 | 10,619 | 17,712 | 2,505 | 24,429 |
| Chrome test page | click | ourdive | 50 | 2,243 | 2,214 | 2,292 | 2,424 | 2,174 | 2,574 |
| Chrome test page | click | old | 49 | 15,094 | 11,995 | 21,116 | 27,238 | 6,998 | 29,040 |
| Chrome test page | set | ourdive | 50 | 2,047 | 2,043 | 2,051 | 2,062 | 2,038 | 2,138 |
| Chrome test page | set | old | 50 | 12,841 | 9,765 | 17,363 | 24,178 | 6,923 | 29,356 |
| Character Map | read | ourdive | 50 | 210 | 190 | 239 | 386 | 159 | 429 |
| Character Map | read | old | 49 | 5,926 | 4,999 | 7,740 | 14,114 | 1,967 | 24,901 |
| Character Map | click | ourdive | 50 | 4,581 | 4,388 | 4,878 | 5,273 | 2,333 | 5,467 |
| Character Map | click | old | 0 | 3,020 | 2,816 | 3,347 | 3,722 | 2,430 | 4,188 |
| Character Map | set | ourdive | 50 | 2,022 | 2,018 | 2,029 | 2,048 | 2,011 | 2,064 |
| Character Map | set | old | 50 | 5,278 | 4,934 | 6,177 | 9,458 | 4,190 | 10,937 |

What the table supports:

1. **UIA read, Invoke and SetValue work on a locked session.** ourdive succeeded in 300 of 300 attempts across two applications.
2. **Invoke and SetValue cost about 2 s each while locked.** The ourdive set rows sit in a narrow band (2,011 to 2,138 ms) and the fastest click was 2,174 ms on Chrome. The read rows, which make no pattern call, have medians of 122 and 210 ms. So most of a locked click or set is the pattern call. We also saw about 2 s for the same call made directly from PowerShell, but that check was not logged. **Raw data not kept.**
3. **Character Map clicks take about twice as long (median 4,581 ms).** We did not analyse why. **Not measured.**
4. **The old method's spread is wide** (Chrome read 2,505 to 24,429 ms). Starting a new process per call on a busy PC is the likely cause, but we did not separate process start-up from the UIA work. **Not measured.**
5. **Control type depends on the client.** The old method failed all 50 Character Map clicks because Windows PowerShell saw that button as a Pane without Invoke. ourdive, a .NET Framework 4 exe, saw it as a Button and clicked it. We did not find out which part of the stack causes the difference.

Ratios between the two methods are left out on purpose. The methods do different amounts of work (ourdive confirms each action, the old method does not), and the old method was never meant as a benchmark baseline.

### 5.2 What does not work, or needs care, on a locked session

| Item | Observation | Evidence |
|---|---|---|
| Real keyboard input (SendInput) | Does not reach the target window. In an early build that missed the lock screen, `real_type` typed 5 test characters, and in a later run one test marker, into the Windows sign-in box. No Enter was sent | One observed incident during development; not counted as a trial |
| Real mouse input | Refused by design while locked; behaviour without the refusal **not measured** | Source |
| Lock test by input desktop name | Returned "Default" (unlocked) while the lock screen was in front, on this PC | Observed during development; other PCs **not measured** |
| Classic Win32 button via managed UIA | Invoke sometimes threw Win32Exception 1409 while locked (1 to 10 of 50 calls in early runs). Sending `BM_CLICK` to the button window in that case gave 50/50. The error can also come after the press landed, so ourdive now waits 1 s for a change and sends `BM_CLICK` only if nothing changed. If the first press lands more than 1 s late, the button can still be pressed twice | Development runs; the counts before the fix were not logged as a table. Both error timings were simulated in the test suite and pressed once |
| Chrome tree after a click | Chrome rebuilt the tree right after a click, so the read-back threw COMException in 4 of 15 calls although the click had happened. Retrying the read up to 5 times gave 0 failures in 60 | Development runs |
| Classic Win32 ComboBox select | Failed occasionally while locked (1 failure in 1 of 4 full test runs), reported as failure | Self-test runs |
| Screen capture while locked | **Not measured** | none |
| Posted key messages (PostMessage) | **Not measured** | none |
| Unlocked baseline for any operation | **Not measured** | none |

### 5.3 What the process left on disk

We typed a random 33-character marker into the Chrome test field and the Character Map field, clicked and read back, all while locked. A FileSystemWatcher collected every changed path on drive C:, and every changed file that still existed was searched for the marker in UTF-8 and UTF-16. The marker was never printed, so it could not end up in the agent transcript. One control file was written on purpose to show that the search finds it.

| Area | Changed paths | Files still present | Files with marker |
|---|---|---|---|
| Temp folder | 326 | 78 | 1 (the control file) |
| Test Chrome profile | 160 | 85 | 0 |
| Working folder | 0 | 0 | 0 |
| User folder, other | 28 | 13 | 0 |
| C:\Windows\Temp | 0 | 0 | 0 |
| Rest of C: | 64 | 34 | 0 |

Watcher overflows: 0. Marker in the Application and System event logs: 0. Open connections or ports of the ourdive process: 0. The same result came out in 3 runs.

Limits: only drive C: was watched. Files that were created and deleted during the run (for example 248 of the 326 temp paths) could not be read, so for those the claim rests on the source code having no write path. A crash that kills the process was not tested.

We did not run the original driver, so we have no measured count for it. From its source, its MCP session journal (`interface_adapter/mcp/diagnostics.py`, `session.py`) records each step's code, which contains typed text. We expect at least one journal file to hold the marker, but that is a reading of the code, not a measurement. **Not measured.**

### 5.4 Use in a daily task

ourdive took over list reading in a daily automation that checks a booking site. On the same screen, the previous script and ourdive alternated, 10 reads each. All 10 pairs matched. Median time went from 19.2 s to 12.2 s. Reading a table on the same site was slower with ourdive (median 16.0 s to 26.3 s): it reads the whole window each time the table changes, while the previous script looks up one field. Table reading stays on the previous script. During these runs `read` failed twice with COMException while Chrome redrew the table, which led to the retry in Section 3. These were 10 alternating runs on one site. The screen lock state during these runs was not recorded.

### 5.5 Test suite on an unlocked screen

The test suite also passed on an unlocked screen: 36 checks before `key` was added, 41 after (the 42nd runs only at the lock screen). That run found a weak spot. Chrome adds buttons to its frame by itself (for example a media control), and `click` counted one as a change, so a press that did nothing was reported as done. When the window has a web page, `click` now leaves browser-frame buttons out of the before/after comparison. The suite does not cover `real_click` or `real_type` succeeding on an unlocked screen, and no timing in this report was taken unlocked.

## 6. Discussion

**Which refusals are needed.** On this PC, while locked, UIA reads and the Invoke and Value patterns worked, and real keyboard input went to the lock screen. A driver could refuse only the real-input and capture routes instead of every operation. Capture was not measured, so it stays on the refuse side for now.

**Risk.** An agent that acts on a locked machine acts without anyone watching. The lock screen keeps people away from the keyboard, but it does not limit the agent. ourdive keeps no journal, which also means there is no local record of what the agent did beyond the Claude Code transcript. This report does not resolve that trade-off.

**Lock detection.** The real-input incident in 5.2 happened because the desktop-name test said "unlocked". A foreground-window check fixed it on this PC. Other Windows builds and configurations may behave differently.

## 7. Limits

- One PC, one OS install, two applications. Timings in the locked condition only; the test suite also ran unlocked (5.5).
- The PC was busy with other work; load was not controlled.
- No unlocked baseline, so we cannot say how much of the 2 s pattern-call time comes from the lock.
- Background load not recorded; hardware and OS build were noted after the runs.
- The original driver was not run.
- Development observations in 5.2 are single incidents or small counts, not designed trials.

## 8. What a venue would need

| Missing measurement | Why it matters | Status |
|---|---|---|
| Unlocked condition, same tasks | Shows whether a locked failure or delay is caused by the lock | Not measured |
| More PCs and Windows builds | The desktop-name result and the 2 s call time may be machine-specific | One PC |
| Background load, logged with each run | Reproducibility | Not recorded |
| More application types (WinUI, WPF, Win32, Electron, Office) | Two apps cannot support a general claim | 2 apps |
| Screen capture and posted messages while locked | Completes the route split in Section 6 | Not measured |
| The original driver, run with and without the lock | Turns the source reading into a measured comparison | Not run |
| Journal marker count for the original driver | Confirms the disk finding on Windows | Not measured |
| Separate process start-up from UIA time in the old method | Explains the old method's spread | Not measured |
| Designed trials for the incidents in 5.2 | Turns anecdotes into rates | Not done |

## Availability

Source, raw data and `docs/recompute.py`: https://github.com/shbshb99/ourdive.
