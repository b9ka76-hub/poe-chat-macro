# The reader (src\GameText.cs + model.bin)

The program reads the game's own on-screen text with a vendored copy of the
reader built in `poe-craft\ocr`. **The two files are a pair and are never
edited here.** Updating the reader is a replacement of both files and of the
hashes below - nothing else in this repository changes. `tests\GameEyesTests`
compares the files on disk with the hashes in this table, so a half-done
update fails the suite instead of quietly reading with the wrong model.

## The vendored pair

| file | sha256 | source |
|---|---|---|
| `src\GameText.cs` | `6e7b0bf14a98a402fbfaa5378867e66ef87e45cb88aac6fdd8df2392003ebd0e` | `poe-craft\ocr\reader\GameText.cs` |
| `model.bin` | `befea042352e29071316e27bb31d8794490f5a5beffa45e2d0ba3bd2403006b8` | `poe-craft\ocr\reader\model.bin` |

Release `2026-12-22 - second release: the right edge of a line` (r6) in
`poe-craft\ocr\reader\RELEASES.md`. GameText.cs is unchanged from the first
release; only the weights moved. The frozen interface is `reader\CONTRACT.md`;
the rules for choosing a rectangle are `reader\README.md`.

Why the second release and not the first: the game's party notice
"<name> has become a leader of your party." on the owner's frame is read
correctly by both models, but the first (r5) reads it BELOW the general
profile's confidence floor and so refuses it; r6 reads it at 0.966. Measured
2026-12-22 with one variable: same crop bytes (sha256 8DC8B134...), same
GameText.cs, only model.bin swapped.

To check the vendored copy is the pair it claims to be:

```
certutil -hashfile src\GameText.cs SHA256
certutil -hashfile model.bin SHA256
```

## What it was measured at

By the reader project, single runs, r6 at 0.86 / 0.50 (files under
`poe-craft\ocr\results\r6_at086\` and `results\r6\general\`):

- strict `Read`: frozen val 65 regions, **59 correct / 0 wrong / 6 refused**;
  party menu 5/5
- general profile (0.70 / 0.50): val **60 / 0 / 5**
- `ReadExpected` on the member menu: own caption **10 of 10**, any other
  caption **0 of 90** (`results\r6\general\menu_matrix.md`)
- the owner's four frames of 21:12 (`FREEZE-EXTRA4.md`): 118 / 0 / 14 of 132

Re-measured here, in `tests\GameEyesTests.cs` and `tests\PromoteTests.cs`,
with the vendored pair on the owner's own frames: the ten menu captions 10 of
10 on their own buttons and 0 of 90 on another's; PROMOTE TO LEADER found by
reading on BOTH menu frames; the leader notice found on the frame that has it
and not found on the frame that does not.

Known weaknesses, from the reader's README and RELEASES: with little
background to the right of the text a last character can be dropped; I and l
are confusable in Fontin (r6 reads `Trial of the Sekhemas` as `TriaI ...` and
then refuses it); italic Cyrillic and characters outside the alphabet refuse
or read wrong; only 1920x1080 at the owner's UI scale has been checked.

## Where it is used

- `src\GameEyes.cs` - loads `model.bin` once at start-up, never throws, and
  reports a heartbeat. No model file means the program says so on the screen
  line and carries on with its eyes shut.
- `src\Promote.cs` - decides whether PROMOTE TO LEADER is under a given point
  and whether the game then said the leader changed. It reads; it never clicks.
- `src\MainForm.ScreenParty.cs` - `HandOver` / `HandOverWorker` carry out a point that
  `Promote.Aim` returned, then `CheckHandover` reads the notices.

## Geometry, measured on the owner's own frames (1920x1080)

Two frames of the same member menu (`poe-craft\ocr-handoff\frames\`:
`party-member-context-menu-1920x1080.png` and
`party-member-context-menu-social-1920x1080.png`) disagree, and the
disagreement decides the design:

- **The plate is not a fixed size.** Entries are centred on a plate as wide as
  its widest content, which includes the member's display name: 218 px on one
  frame, 242 px on the other. A fixed box cuts the caption on one of them. So
  the box is built around the caption's own ink (`Promote.TextRuns`): PROMOTE
  TO LEADER is 169 px wide on both frames, and the box is that run + 14 px.
- **The menu is not always the same list.** Ten entries on one frame, eight on
  the other. Nothing depends on the list: only PROMOTE TO LEADER is hunted.
- **Rows:** caption glyphs 10 px tall, box 23 px, pitch 45 px to KICK FROM
  PARTY on both frames.
- **Who the menu belongs to** is read from the header's account line,
  `(Name#1234)`, 52 px above the first caption - not from the display name
  above it, which never has clean background to its right because the plate is
  sized to it (every box tried around it on the social frame was refused).
- **The menu's offset from the right-click point is NOT measured** - no frame
  records the cursor. `Promote.Aim` searches 15 vertical offsets and remembers
  the one that confirms.

Notices (`party-leader-notice-1920x1080.png`,
`party-join-notices-1920x1080.png`): right-aligned lines stacking upward from
a bottom line at y 796, pitch 27 px, text ending at x 1885 with the dismiss
cross from x 1894. The same band also holds the quest tracker and world
labels drawn over the notices, so a notice is never located by position:
every line in the band is read and the sentence is looked for.

## Shipping

`model.bin` is committed and mirrored - the owner allowed that on 2026-12-22 -
and it **must** also go into the release archive, next to `PoEChatMacro.exe`.
Without it the program starts with its eyes shut and says so on the screen
line, so a release that forgets the file is not a broken program, only a blind
one; it is still a release that has to be redone.
