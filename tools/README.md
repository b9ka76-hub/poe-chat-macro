# tools

Three tools for the redesign (`docs/REDESIGN.md`, section 16). None of them shows a window on the owner's
desktop, takes the focus, registers a hotkey he could press, sends input or touches his clipboard.
Each writes into its own `bin\` and `out\` folders, which `tools\.gitignore` keeps out of git.

All command lines are run from the `poe-chat-macro` folder, in Windows PowerShell 5.1 or Git Bash
(in Git Bash write the script path with forward slashes: `tools/quiet/quiet.ps1`).

## quiet - run the test suites without the owner noticing

`tests\run-tests.cmd` run directly shows the form, takes the focus, registers the real F8 / F9 / F7 / F6 and
overwrites the clipboard. **Never run it, or either test exe, directly.** Run it through this:

```
powershell -NoProfile -ExecutionPolicy Bypass -File tools\quiet\quiet.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\quiet\quiet.ps1 -ProbeOnly
powershell -NoProfile -ExecutionPolicy Bypass -File tools\quiet\quiet.ps1 -ShowLog -TimeoutSec 600
```

The script itself is not modified: `cmd.exe` runs it, with its two csc builds, inside the logon session's
non-interactive window station (own clipboard, no hotkeys, no input, nothing on a screen), in a
kill-on-close job at normal priority (`-BelowNormal` lowers it; see the script's header), with a `TEMP` of
its own and `POE_FRAMES` pointing at the main working tree's frames.
`-ProbeOnly` proves that isolation in about two seconds and runs nothing.

Every run prints, and saves in a new `tools\quiet\out\run-<time>-<pid>\` folder:

- `quiet-report.txt` - the guards, what was measured on the owner's desktop during the run (foreground
  window and our windows every 100 ms, clipboard sequence number, a held hotkey, his `PoEChatMacro.exe`),
  each with its control, then per suite: passed / failed / skipped and the name of every failed or skipped check;
- `run-tests.log` - the whole console output of the script, UTF-8;
- `results.txt` - one line per check (suite, group, verdict, name). Its fingerprint is in the report: two
  runs with the same fingerprint gave the same verdict for every check. To see what changed:
  `git diff --no-index <old>\results.txt <new>\results.txt`.

Exit code: the script's own (0 green, 1 red), or `93` a guard failed and nothing was run, `94` gave up
waiting for another test run, `95` a loopback port (8781-8794) was taken - a clash with another run, not a
test failure, run it again - `97` isolation breach seen, `98` timeout, `90` / `99` bad arguments / internal.

Runs are serialised by a machine-wide mutex, and a run waits for a test run that somebody started outside
this tool to end. What the isolation costs: **no hotkey can be registered there** (win32 error 1459), so the
application under test always sees its hotkeys refused, and the two macro-suite checks that only assert "a
second window could not take the key" pass without proving anything. The baseline and its artefacts are in
`docs\redesign\STATE.md`.

## shots - render every tab of the real form to PNG

```
powershell -NoProfile -ExecutionPolicy Bypass -File tools\shots\shots.ps1 -Label after
powershell -NoProfile -ExecutionPolicy Bypass -File tools\shots\shots.ps1 -Label before -Client 681x1012
powershell -NoProfile -ExecutionPolicy Bypass -File tools\shots\shots.ps1 -Src C:\other\worktree\poe-chat-macro -Label other
```

Compiles `src\*.cs` of the tree (default: the one this tool lives in) together with `ShotHarness.cs` into
`tools\shots\bin\<Label>\`, builds the real `MainForm` from built-in defaults on a private desktop that is
never switched to, and saves `tab-<n>-<name>.png` (plus `-part-NN` and `-full` for a page that scrolls) into
`tools\shots\out\<Label>\`, or `...\<Label>\client-<WxH>\` with `-Client`. `harness-log.txt` beside them
lists every guard and every frame's cross-check. Exit code: `0` ok, `3` a guard refused, `8` a frame could
not be confirmed, `9` the cross-check failed its own control, `98` timeout.

A UI change is not done until its PNG has been looked at next to `docs\redesign\mock\`.

## mock - paint the approved mockup

`Mock.cs` draws the mockup with the application's own text pipeline. The fonts are not in the repository yet
(see `STATE.md`, Open), so the font folder is named on the command line:

```
New-Item -ItemType Directory -Force tools\mock\bin | Out-Null
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe -nologo -target:exe -platform:x64 -out:tools\mock\bin\mock.exe -r:System.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll tools\mock\Mock.cs
tools\mock\bin\mock.exe C:\Users\user\Desktop\projects\poe-redesign\fonts tools\mock\out docs\redesign\before\tab-0-basic.png plex martian
```

`plex martian` is the approved pair: with it the seven PNGs come out byte-identical to `docs\redesign\mock\`.
The program's own default body face (`plexm`) is not what was approved. Arguments: font folder, output
folder, the "before" PNG for `0-compare.png` (or `-`), body face, mono face.

## split - MainForm in partial files, by theme

Not a redesign tool: the scripts that moved `MainForm`'s members out of `src\Program.cs` into
`src\MainForm.<Theme>.cs` (Typing, LogEngine, Telegram, ScreenParty, Settings), text byte for byte, and that
carry a branch cut before the split across it. Python 3, standard library only; nothing is compiled or run.

```
python -B -X utf8 tools\split\members.py src\Program.cs <out folder>
python -B -X utf8 tools\split\make_map.py src\Program.cs <out folder>\members.tsv tools\split\mainform-map.tsv
python -B -X utf8 tools\split\split_mainform.py . --dry-run
python -B -X utf8 tools\split\check_split.py <Program.cs before the split> .
```

`members.py` reads `Program.cs` into members and proves the reading (they rebuild the file byte for byte, no
code lies outside a member, each member parses alone); `themes.py` gives each a theme. `make_map.py` writes
`mainform-map.tsv` by the rules in its header: `handoff\SPLIT-KEEP.md`, control fields, the leading layout
constants, the constructor, Core and Window stay, and a field moves only when every reference to it - from
`Shell.cs` and `Page.*.cs` too - is in the file it moves to. `split_mainform.py` moves what the map names; a
member it does not name stays, so on an old branch: run it there, then merge. `check_split.py` proves a split
moved code only. `ilcompare.ps1` and `ilshape.cs` compare two release builds by metadata and IL, never running
either. The suites that pin `MainForm`'s wiring in its source read every file of the form
(`TestKit.FormFiles`, `TestKit.FormSource`).
