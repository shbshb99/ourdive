# ourdive: a desktop automation tool that keeps working on a locked Windows PC

shbshb99 · December 2026 · source https://github.com/shbshb99/ourdive

## Problem

I wanted an agent to take over routine desktop work on my own PC.
The open-source computer-use driver I looked at kept a journal on disk, and text the agent typed could end up in it, passwords included.

## What I decided

- No journal. Not a setting that turns logging off: no code that writes one.
- Runs only on my PC, under my Windows account.
- Publish it, offer a fix upstream, and write it up.
- Use it for my own automation.

The AI coordinating the work (Claude Code) added four conditions of its own: keep working while the screen is locked, take secrets by name only, check the result after each action, and measure. I read the results and accepted them.
## What was built

- One MCP server for Claude Code: a single C# file with eight tools.
- On a locked screen it reads windows, clicks, sets values and selects items through UI Automation.
- Real mouse and keyboard input returns "locked" instead of failing silently.
- Passwords are passed by name, read from a file, put in the field, and only the length comes back.
- The build embeds a machine and account hash, so the exe exits at once anywhere else.
- No code that writes files, opens sockets, writes the registry or writes the event log.

## Numbers

One PC, screen locked, 50 runs per operation. The baseline is not another product. It is our own previous method, which started a new PowerShell process for every call.

| Operation (Chrome test page) | ourdive median | previous method median |
|---|---|---|
| read window | 122 ms (50/50) | 8,011 ms (50/50) |
| click button | 2,243 ms (50/50) | 15,094 ms (49/50) |
| set text | 2,047 ms (50/50) | 12,841 ms (50/50) |

- 300 of 300 locked attempts succeeded across two applications.
- Disk check: a random marker was typed, then every changed file on C: was searched. Apart from one control file, 0 files held the marker, in 3 runs.
- The PC was busy with other work. The unlocked case and other PCs were not measured. The original driver was not run.

## What I learned

- The usual lock test (input desktop name) said "unlocked" at the lock screen on this PC. Test text once went into the sign-in box because of it, without Enter. Now the tool also checks whether the lock screen is the foreground window.
- On a locked screen one accessibility click or set took about 2 s. Most of that is Windows, so trimming our code would not change it much.
- The same button looked like a Button to one client and a Pane to another. That is why the previous method never clicked the Character Map button.
- Two methods that do different amounts of work cannot be compared as "N times faster". The numbers are given as a table only.

## Who did what

| Me | AI (Claude Code) |
|---|---|
| Decided: keep no records, my PC and my account only | Added: work on a locked screen, secrets by name, check every result, measure |
| Decided: publish, offer a fix upstream, write it up, use it for automation | Read the two upstream repositories, chose a rewrite over a rebuild |
| Read the results and accepted them | C# code, 37 tests, benchmark and disk-check scripts, recomputed numbers, README and report drafts, reference search |

Only code and text that the tests and raw data confirm were kept.