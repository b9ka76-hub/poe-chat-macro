# Redesign — state

Branch `feat/poe-redesign`, worktree `C:\Users\user\Desktop\projects-redesign`, forked from `c4bf699`
(`feat/remote-pc-s1`). Contract: `docs/REDESIGN.md`. Approved mockup: `docs/redesign/mock/`.
Research that stays OUTSIDE the repo (too big to mirror): `C:\Users\user\Desktop\projects\poe-redesign\facts\`
(`ui-inventory.md` - every control; `live-state.md` - what the engine knows at runtime;
`test-blast-radius.md` - what each test pins), fonts in `...\poe-redesign\fonts\`.

## Phases

| Phase | State | Verified how |
|---|---|---|
| A - tools, baseline, hardened test lookups | tools and baseline done; test lookups are being migrated in the redesign sprint (branch rd/tests) | probe exit 0; two green quiet runs at `63ecf49`, see Baseline |
| B - tokens, fonts, repainted kit on the old layout, KIT.md | not started | - |
| C0 - skeleton: window, chrome, rail, status bar, collapse, empty pages | not started | - |
| C1 - Session page | not started | - |
| C2 - Messages page | not started | - |
| C3 - Settings page | not started | - |
| D - integration, feed, tests, FRONTEND.md | not started | - |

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

- Skipped (both runs): `invite / ChatLog: replay samples/seller-hansken.txt` and
  `invite / Engine: replay samples/seller-hansken.txt` - the fixture is absent, `samples\` is git-ignored.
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

## Open

- Where `lblScreen`'s text shows when `Hand over the party` is pressed on Session: proposed = mirrored into
  the status bar while the work is in flight; to be agreed with the release window.
- The overlay window's `Widgets` page: contents and height not known yet.
- OFL licence texts for IBM Plex Sans and Martian Mono are not downloaded yet (needed before the fonts are
  committed).
