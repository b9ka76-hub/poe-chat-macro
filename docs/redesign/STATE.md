# Redesign — state

Branch `feat/poe-redesign`, worktree `C:\Users\user\Desktop\projects-redesign`, forked from `c4bf699`
(`feat/remote-pc-s1`). The 2026-12-23 sprint ran in ten worktrees `C:\Users\user\Desktop\rd\<name>`
(branches `rd/<name>`, all from `rd/base` `e1ac436`) and was integrated on `rd/int`
(`C:\Users\user\Desktop\rd\int`). Contract: `docs/REDESIGN.md`. Approved mockup: `docs/redesign/mock/`.
Research that stays OUTSIDE the repo (too big to mirror): `C:\Users\user\Desktop\projects\poe-redesign\facts\`
(`ui-inventory.md` - every control; `live-state.md` - what the engine knows at runtime;
`test-blast-radius.md` - what each test pins), fonts in `...\poe-redesign\fonts\`.

## Phases

| Phase | State | Verified how |
|---|---|---|
| A - tools, baseline, hardened test lookups | done: tools `7858bd8`..`63ecf49`, baseline `73a80a4`, the suite pointed at the new window `b8dfa27` (rd/tests) | probe exit 0; two green quiet runs at `63ecf49`, see Baseline |
| B - tokens, fonts, repainted kit, KIT.md | done: `6c7f2f6` (IBM Plex Sans + Martian Mono, one palette), `83640f9` (kit + `KIT.md`), `db4eaf9` (rail, status bar, chrome, tabs painted) | font tests and the role table in the suite |
| C0 - skeleton: window, chrome, rail, status bar, collapse | done: `c4f979d` | quiet suite; renders |
| C1 - Session page | done: `1481bba`; the decision feed `9ab3e69` | quiet suite; render next to `mock/1-session-running.png`, `2-session-idle.png` |
| C2 - Messages page | done: `820bff0` | render next to `mock/3-messages.png` |
| C3 - Settings page | done: `8258f41`, `031d854` | render next to `mock/4-settings.png` |
| D - integration, legacy removal, tests, docs | done on `rd/int`: merges `35a5c1e`..`7512c18`, `bdfdde1`, `3f4a63d`; legacy builders removed `7e29634`; `3dfa054` + `86c86d7` (no lit version chip); `f1dd4bd` (source-shape tests read the whole form); docs (this commit) | quiet run and renders below |

## Phase D (rd/int, 2026-12-23)

**What changed.** BuildUi no longer runs the four legacy builders into hidden "parked" pages: `BuildShell` builds
the whole window, and BuildBasic / BuildAdvanced / BuildMacros / BuildInvites are deleted with every helper only
they used (BasicSection, MonoLine, PackNameRow, MonoWidth, ReadOnlyPane, MonoPane, AddRow, AddCheck, the grips,
the Fit / Elastic registry, LayoutBasic / LayoutAdvanced / LayoutElastic, the legacy tab strip and page panels,
the parking loop, FormatSpan, the dead layout constants): -1936 lines of `Program.cs` and friends.

Every field a legacy builder assigned was checked against the new code (`git show 7e29634`, the removed
lines' `field =` assignments against the assignments in `Shell.cs` / `Page.*.cs`): each is assigned by a
page builder or the shell, except

- `lblState`, `lblParty`, `lblFill`, `lblDetail`, `lblHealth`, `inpDecisions` - the engine writes them
  (UpdateStatus, RefreshDecisionPane), the rail, the status bar and the feed read them back, the suites read
  them (WiringTests, ThemeTests) and so does the shots harness (`lblDetail`). `Shell.BuildStatusFields`
  makes them before the pages, as objects never added to a container;
- `lblCounters`, `lblTiming` - their only uses were one write each (the counters card's sentence, the old
  `Total delay` read-out); the writes are gone, the Session tally and the Messages estimate carry the numbers;
- `statusCard`, `lblMaxCap` / `lblStartCap`, `pageBasic` / `pageAdvanced` / `pageMacros` / `pageInvites`,
  `advScroll` / `invScroll`, the four grips - nothing uses them.

The declarations of the last two groups stay (REDESIGN.md section 3), wrapped in `#pragma warning disable 169`.
Side effects the legacy builders had are kept: `if (inviteOn) StartWatcher()` (BuildInvites) moved to BuildUi,
after the pages, because a new engine is made from `CaptureSettings`, which reads every page;
RememberWantedTitle, RefreshTiming, FitScreenNote, RefreshVocabLine, RefreshInvitePanes and
RefreshVariantButtons were already called by the new builders. `RefreshVariantButtons` set the active
RU / EN version `Primary` (the lit lever); it is `Secondary` now, with a test that was red before the fix.
The source-shape tests (`WiringTests.Src("Program.cs")`, `PromoteTests.NoFieldListensToThePanel`) read
every `src\*.cs` that declares `partial class MainForm`.

**Verified.** `cmd /c tools\build.cmd`: app and both suites compile; the only warning is the pre-existing
CS0649 on `tgTypeProbe` (Telegram code, not ours). `tools\quiet\quiet.ps1 -TimeoutSec 800`, run
`run-20261223-004109-9712`: guards passed, the owner's clipboard unchanged, exit 0 -

| suite | passed | failed | skipped |
|---|---|---|---|
| macro | 7 | 0 | 0 |
| invite | 3668 | 0 | 2 |

The two skips are the absent `samples/seller-session.txt` fixture, as in the baseline. Against the last green
run before the change (`run-20261223-002823-39620`, invite 3663) the masked verdicts are identical except
the five added checks and the five status-label lines, which now say "found in no parent at all" instead of
"in a ShadCard". `tools\shots\shots.ps1 -Label pre-d` before the change and `-Label phase-d` after: all three
tabs pixel-identical (0 differing pixels of 560 x 518 each), and looked at next to `mock/2-session-idle.png`,
`3-messages.png`, `4-settings.png`: same anatomy; the differences are data (the harness has no engine, a
10-channel range, other numbers).

## Baseline (quiet runner, commit `63ecf49`)

`src\` and `tests\` at `63ecf49` are byte-identical to `c4bf699` (`git diff --stat c4bf699 63ecf49 -- src tests`
is empty), so this is the baseline of the pristine code. Working tree clean, runner at normal priority,
2026-12-23.

Isolation probe first (`tools\quiet\quiet.ps1 -ProbeOnly`): exit 0, all guards passed - in the station
RegisterHotKey refused with 1459, SendInput refused with 5, no foreground window, a clipboard write counted in
the station (426 -> 435) and not on the owner's desktop (9451 -> 9451).

Two full runs, back to back (artefacts in `tools\quiet\out\a1-base-1-try2\` and `a1-base-2-try1\`, git-ignored):

| suite | passed | failed | skipped |
|---|---|---|---|
| macro | 7 | 0 | 0 |
| invite | 5182 | 0 | 2 |

Both runs gave exactly this; script exit code 0 both times.

- Skipped (both runs): `invite / ChatLog: replay samples/seller-session.txt` and
  `invite / Engine: replay samples/seller-session.txt` - the fixture is absent, `samples\` is git-ignored.
- Failed: none.
- Wall clock for the script: 56.4 s (builds 1.4, macro 0.9, invite 54.1; machine 99 % busy, a foreign test
  run overlapped) and 32.6 s (builds 0.8, macro 0.6, invite 31.2; machine 69 % busy). The time is set by the
  machine's load, not by the code.
- A first attempt before these two ended in exit 95 (port clash: listeners 8785 and 8787 taken by a test run
  another session started outside the runner, `PoEChatMacro-invite-tests-4615`); it is not a result and was
  re-run as the runner says.

**Fingerprints differ, verdicts do not.** The runner's fingerprints were `9642a437cd21e552` and
`11fea022e6364660`: not the same. `git diff --no-index` of the two `results.txt` shows that the only differing
lines are PASS lines whose NAME carries a measurement or a random value - `Ten buyers at once` (ms),
`Rows do not cross over` (two lines, wall-clock time of day), `Telegram: a document over the wire`
(multipart boundary), `Promote` (`и ожидание кончилось вовремя (N мс)`). Every check has the same verdict in
both runs. With every hex/digit run masked the files are identical, and identical to the three earlier green
runs on this tree (`first-1`, `baseline-1`, `ab-normal-1`): masked fingerprint `8be37a73e5135bb2` for all five:

```
sed -E 's/[0-9a-fA-F]*[0-9][0-9a-fA-F]*/#/g' tools/quiet/out/<run>/results.txt | sha256sum | cut -c1-16
```

So the runner's own fingerprint will never match between two runs of this suite; compare runs with the
masked one (or the diff) until the runner masks those names itself.

**Checks that are wrong only because of the isolation.** None fails. Two pass without proving anything, both
in `tests\MacroTests.cs`:

- `F7 is held by the app (a second window cannot take it)` (line 81-83) and
- `an empty slot's bind is registered too (no silent dead key)` (line 118-120).

Both assert that the test's own second `RegisterHotKey` is refused. In the non-interactive station every
`RegisterHotKey` is refused with 1459 - the probe shows it for plain F7, which nobody there holds - so they
pass whether or not the application registered its key. Their claim is unproven under the runner, not false.
No other check in either suite calls `RegisterHotKey` (`grep -rln RegisterHotKey tests/` lists only
`MacroTests.cs`); every clipboard write of the script (66 per run) landed in the station.

## Log

- 2026-12-22: contract written, mockup approved by the owner, worktree created. "Before" renders of the real
  form at the owner's geometry are in `docs/redesign/before/`.
- 2026-12-23: phase A tools committed (`7858bd8`, `e611dcc`, `2be9d6c`, `63ecf49` - the runner reports per-suite
  time and machine load and runs at normal priority unless `-BelowNormal`); probe and baseline recorded.

- 2026-12-23: the sprint (rd/kit, bands, feed, shell, session, messages, settings-a/-b, tests) merged and
  integrated on `rd/int`; phase D removed the legacy builders (see Phase D).

## Open

- The rail's HOOKs wait for the integrator's writer snapshot (REDESIGN.md section 3): `Ждёт окно игры`, the
  next-send time, the last typed line for the collapsed note, "the last send failed". Until then a running
  loop always reads `Работает` and the collapsed note shows `pendingStatus`.
- The declarations kept under `#pragma warning disable 169` (status card, page panels, scrollbars, grips,
  `lblCounters`, `lblTiming`) go at the final merge.
- `Theme.cs` still maps the shadcn-era names (Background, Primary, Success, FontMono, ...) and `Controls.cs`
  still holds the legacy `Ui.*` layout helpers; pages use only `Ui.Scroll`. Not audited for dead members:
  `Controls.cs`' tail is shared with the overlay work.
- The shots harness still logs `pageBasic` ... `pageInvites` ("no such field") and, by default, paints the
  subtitle `admin` in `Fault` - written for the old chrome; the elevated app shows nothing there (5.1). Pass
  `-Subtitle keep` for the real non-elevated text, or change the harness default to "".
- Messages -> Pool's preview reads `$$WTS ...` with the built-in defaults (tag `$` and a message that starts
  with `$`); the mock shows `$WTS`. Whether the defaults or the preview are wrong is not checked.
- The overlay's `Widgets` page and its drawn parts are the integrator's now (REDESIGN.md section 3).
- The day summary's «Шёпотов» against the window's «лички»: the owner decides.
