# The reader (src\GameText.cs + model.bin)

The program reads the game's own on-screen text with a vendored copy of the
reader built in `poe-craft\ocr`. **The two files are a pair and are never
edited here.** Updating the reader is a replacement of both files and of the
hashes below - nothing else in this repository changes. `tests\GameEyesTests`
compares the files on disk with the hashes in this table, so a half-done
update fails the suite instead of quietly reading with the wrong model.

## The vendored pair

| file | sha256 | bytes | source |
|---|---|---|---|
| `src\GameText.cs` | `0467ff0163e8025bfe57e0bc6937bbf6acfbfa3245f70b1a0a509551181dfd24` | 62596 | `poe-craft\ocr\reader\GameText.cs` |
| `model.bin` | `9096f0b8f6647b6539e111c8cd042dbf2fdf598063588e7b829affb862050c81` | 2815729 | `poe-craft\ocr\reader\model.bin` (= `runs\r9\model.bin`) |

Release `2026-12-23 - third release: chat, names, italics, two new calls` (r9)
in `poe-craft\ocr\reader\RELEASES.md`. Both files moved: new weights, and an
engine that only adds calls (`ReadContaining`, `FindExpected`, `ReadName`,
...) to the frozen interface. The macro calls none of them. Of the calls it
does make, one behaves differently (the reader's code review,
`verify\code-review-third-release.md`): on a different caption
`ReadExpected` gives up after one pass instead of five - about 7 MB and
12 ms instead of 35 MB and 60 ms - and its `Reason` is then always "not the
expected text", which `GameEyes` only logs. The frozen interface is
`reader\CONTRACT.md`; the rules for choosing a rectangle are
`reader\README.md`.

Line ends: the released GameText.cs has LF line ends, and git stores it so.
A checkout with `core.autocrlf=true` (this PC's Git setting) writes the same
text with CRLF: 63958 bytes, sha256
`2ff2d0cca797eb44f0a1a7e038ff4fe07eb40ff04d69437cd689a246547cac24`. Both
are the released engine, so both hashes are listed and the suite accepts
either; any other hash is another engine.

Why the third release: on the owner's frames
(`poe-craft\ocr\verify\macro-frames-third-release.md`) r9 reads the join
notice at y 742, correctly, where r6 refused it, so that frame gives 5
notice lines instead of 4; notices lose the trailing ` (` that r6 read from
the dismiss cross; and the leader notice's gap drops from 0.459 to 0.288
(the limit is 0.50). What it does worse is in the known weaknesses below.
The second release had replaced the first for the leader notice: r5 read it
below the general floor and refused it, r6 at 0.966 (one variable: same
crop bytes, sha256 8DC8B134..., only model.bin swapped).

To check the vendored copy is the pair it claims to be:

```
certutil -hashfile src\GameText.cs SHA256
certutil -hashfile model.bin SHA256
```

## What it was measured at

By the reader project, single runs, r9 at 0.86 / 0.50 (files under
`poe-craft\ocr\results\r9final\` and `results\r9final\general\`). Every set
here was seen while r9 was made, and r9 was picked after r10 and r11 failed
the val check: these are regression numbers, not held-out evidence.

- strict `Read`: frozen val 65 regions, **61 correct / 0 wrong / 4 refused**;
  party menu 5/5
- general profile (0.70 / 0.50): val **62 / 0 / 3**
- `ReadExpected` on the member menu: own caption **10 of 10**, any other
  caption **0 of 90** (`results\r9final\general\menu_matrix.md`); three of
  the ten boxes (m06, m09, m12) were in r9's training
- the owner's four frames of 21:12 (`FREEZE-EXTRA4.md`): strict
  **118 / 0 / 14** of 132, general **124 / 0 / 8**

Re-measured here, in `tests\GameEyesTests.cs` and `tests\PromoteTests.cs`,
with the vendored pair on the owner's own frames: the ten menu captions 10 of
10 on their own buttons and 0 of 90 on another's; PROMOTE TO LEADER found by
reading on BOTH menu frames; the leader notice found on the frame that has it
and not found on the frame that does not.

Known weaknesses, from the reader's README and RELEASES and the third
release's checks (`poe-craft\ocr\verify\`):

- with little background to the right of the text a last character can be
  dropped;
- I and l are confusable in Fontin. The macro reads names in the general
  profile, where r9 refuses val s21 (an I read as l in its raw reading) only
  by confidence: 0.678, 0.022 under the floor of 0.70. r9's zero wrong on
  val rests on that margin (extra4 g100 is the same case, also refused);
- a line that starts with a full stop is accepted without it (extra2 r125,
  which also reads its last full stop as a comma; r212 does that too in the
  general profile);
- a doubled space is read as one (extra3t e096; e095, from the same line, is
  read wrong too in the general profile);
- the leader notice's line fails to read in 59 of 625 boxes shifted by up to
  2 px on every edge, where r6 failed in 50 (none is read wrong);
- the invite plate's account line is accepted at gap 0.500, exactly the
  limit; it only goes to the journal, and that crop (s31) was in r9's
  training;
- confidence is lower than r6's on the party-panel name (0.978 against
  0.992), the leader frame's join line (0.877 against 0.961) and the invite
  caption (0.945 against 0.970), all still accepted;
- italic text and characters outside the alphabet refuse or read wrong;
- only 1920x1080 at the owner's UI scale has been checked.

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
