# Redesign — state

Branch `feat/poe-redesign`, worktree `C:\Users\user\Desktop\projects-redesign`, forked from `c4bf699`
(`feat/remote-pc-s1`). Contract: `docs/REDESIGN.md`. Approved mockup: `docs/redesign/mock/`.
Research that stays OUTSIDE the repo (too big to mirror): `C:\Users\user\Desktop\projects\poe-redesign\facts\`
(`ui-inventory.md` - every control; `live-state.md` - what the engine knows at runtime;
`test-blast-radius.md` - what each test pins), fonts in `...\poe-redesign\fonts\`.

## Phases

| Phase | State | Verified how |
|---|---|---|
| A - tools, baseline, hardened test lookups | not started | - |
| B - tokens, fonts, repainted kit on the old layout, KIT.md | not started | - |
| C0 - skeleton: window, chrome, rail, status bar, collapse, empty pages | not started | - |
| C1 - Session page | not started | - |
| C2 - Messages page | not started | - |
| C3 - Settings page | not started | - |
| D - integration, feed, tests, FRONTEND.md | not started | - |

## Baseline (pristine `c4bf699`, quiet runner)

Not recorded yet.

## Log

- 2026-12-22: contract written, mockup approved by the owner, worktree created. "Before" renders of the real
  form at the owner's geometry are in `docs/redesign/before/`.

## Open

- Where `lblScreen`'s text shows when `Hand over the party` is pressed on Session: proposed = mirrored into
  the status bar while the work is in flight; to be agreed with the release window.
- The overlay window's `Widgets` page: contents and height not known yet.
- OFL licence texts for IBM Plex Sans and Martian Mono are not downloaded yet (needed before the fonts are
  committed).
