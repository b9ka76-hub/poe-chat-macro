# Redesign - hand-off

Written 2026-12-23 by the redesign window when the sprint was done. The redesign itself is finished and
handed to the integrator (the release window) for merging into `feat/remote-pc-s1`.

## Branches and worktrees

| Worktree | Branch | Commit | What is there | State |
|---|---|---|---|---|
| `C:\Users\user\Desktop\projects-redesign` | `feat/poe-redesign` | see `git log -1` (the commit carrying this file) | the finished redesign, merged with `feat/remote-pc-s1` @ e88f84e | **ready to merge** |
| `C:\Users\user\Desktop\rd\int` | `rd/int` | 35c597a | the integration branch the redesign was assembled on; `feat/poe-redesign` was fast-forwarded to it | done, superseded |
| `C:\Users\user\Desktop\rd\base` | `rd/base` | e1ac436 | the sprint foundation: frozen API, stub pages | done, history only |
| `C:\Users\user\Desktop\rd\{theme,kit,bands,feed,shell,session,messages,settings-a,settings-b,tests}` | `rd/<name>` | each agent's one commit | the ten sprint agents' work, all merged into `rd/int` | done, history only |

All worktrees are clean. None may be deleted without the owner's word; the `rd/*` ones can go once
`feat/poe-redesign` is merged.

## What is done

- Window 560 x 518 (was 681 x 1012), collapsed 560 x 96. Tabs Session / Messages / Settings; Settings is a
  section list with seven sections. A rail under the title row with Start / Stop, the state word, the party and
  the channel sweep; a status bar at the bottom.
- Fonts IBM Plex Sans + Martian Mono (Inter, Geist, JetBrains Mono removed), one palette from PoE's own colours,
  the colour law of `docs/REDESIGN.md` 4.2, the kit repainted (`docs/redesign/KIT.md`).
- The decision feed is an owner-drawn list with columns and Russian actions; `DecisionLog` keeps structured
  entries next to its byte-identical lines.
- The legacy builders are deleted (phase D). Field names never changed. Unused field declarations remain under
  `#pragma warning disable 169`, to be deleted at the final merge.
- Bugs fixed on the way: Lock during a run re-enabled Start; "no admin" painted like "admin"; the Invites heading
  covered by its own badge; the counters label too narrow; the active macro version painted as the lit lever.
- Proof: both suites green through `tools\quiet` after merging `feat/remote-pc-s1` @ e88f84e
  (macro 7/0/0, invite 4728/0/2, skips = the absent `samples\seller-hansken.txt` fixture, as in the baseline);
  renders of the real form in `C:\Users\user\Desktop\projects\poe-redesign\after\`.

### Why the invite suite has fewer checks than before

Removed with the features they tested, replaced by fewer checks of the fixed window:
`Nothing clips at any width` 1821 (a sweep over window widths 674 / 681 / 900 that a fixed-size window no
longer has; replaced by `Nothing clips the window`, 45), `Basic is built to the layout scale` 43 (replaced by
`The pages are built to the scale`), `The party counter on Basic` 17 (replaced by rail and status-bar checks),
`Scrolling pages measure their own content` 6 (replaced by the section version). Added: Feed (91), collapse,
"nothing is lit while stopped", the macro-version lever. Nothing dropped out of `TestMain.cs` or `run-tests.cmd`.

## In progress

Nothing. Not verified, because the harness cannot do it: the rail while the sender runs or fails, collapse by a
click (only "opens collapsed" was rendered), the help bubbles and the select popups. Nothing was tried with the
game or the bot.

## Owner's decisions (verbatim)

- On the mockup: «конфетка бро прям сладость делай как считаешь нужным»; three tabs: «сам реши»;
  Lock becomes collapse: «да»; the light theme goes: «да».
- On the whisper word: «dm есть такое слово» - a whisper is «dm» everywhere.
- Standing rule (`docs/FRONTEND.md`, 2c3e7a8): control captions English, prose Russian.

## Agreements

- With the integrator: the redesign never edits `WorkerLoop`, `ServeInbox`, `DrainInbox`, `HandOver*`,
  `LoadEyes`, `AfterSwitchToGame`, `PollInvites*`, `PollPanel`, `Calibrate*` or the vision files. The integrator
  will expose one read-only snapshot of the writer (waiting for the game window, what runs, next send not before,
  lines waiting, last typed line, typing held and why); the rail's marked `HOOK`s in `src\Shell.cs` read it.
  The integrator owns the source-reading test helpers (all files of `partial class MainForm`).
- Merge order: overlay phase 1 and the integrator's automation -> the redesign -> the overlay's drawn parts.
- With the overlay (now the integrator's): `SettingsLoaded` on the form; `Widgets` as a fourth page, one line in
  `RegisterPages`, laid out like Settings; its read-out words in `docs/REDESIGN.md` section 11.
- Release: the archive must carry `fonts\IBMPlexSans-*.ttf`, `MartianMono-CnRg/CnMd/CnBd/NrBd.ttf` and the two OFL
  texts; a saved window size and theme are no longer honoured.

## Open

- The rail's four `HOOK` states wait for the writer snapshot.
- Done: the Telegram day summary says «dm: N» where it said «Шёпотов» (`src\Journal.cs`); the owner chose «dm».
- The Messages preview shows `$$WTS` with tag `$` and a text that starts with `$` - it is what the program types;
  the owner was told.
- Delete the `#pragma`'d field declarations at the final merge.

## How to continue

Build: `cmd /c tools\build.cmd` (compile only). Tests: `powershell -NoProfile -ExecutionPolicy Bypass -File
tools\quiet\quiet.ps1` - never `tests\run-tests.cmd` directly. Pictures: `tools\shots\shots.ps1 -Label <name>`.
Contract: `docs/REDESIGN.md`; kit: `docs/redesign/KIT.md`; state: `docs/redesign/STATE.md`.

## Running processes

None. No workflow, agent or tool of the redesign window is running.
