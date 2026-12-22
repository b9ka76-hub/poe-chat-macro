# The reader (src\GameText.cs + model.bin)

The program reads the game's own on-screen text with a vendored copy of the
reader built in `poe-craft\ocr`. **The two files are a pair and are never
edited here.** Updating the reader is a replacement of both files and of the
hashes below - nothing else in this repository changes.

## The vendored pair

| file | sha256 | source |
|---|---|---|
| `src\GameText.cs` | `6e7b0bf14a98a402fbfaa5378867e66ef87e45cb88aac6fdd8df2392003ebd0e` | `poe-craft\ocr\reader\GameText.cs` |
| `model.bin` | `c315b51bb21f618f3481a5c020358b83f4c8abae5b442adf3b46c40cf92008bb` | `poe-craft\ocr\reader\model.bin` |

Release `2026-12-22 - first release` in `poe-craft\ocr\reader\RELEASES.md`.
The frozen interface is `reader\CONTRACT.md`; the rules for choosing a
rectangle are `reader\README.md`.

To check the vendored copy is the pair it claims to be:

```
certutil -hashfile src\GameText.cs SHA256
certutil -hashfile model.bin SHA256
```

## What it was measured at

Single runs, by the reader project, on a frozen validation split; the files
are under `poe-craft\ocr\results\`:

- strict `Read`: 65 regions, **56 correct / 0 wrong / 9 refused**; all five
  party-menu captions correct (`results\report_val.md`, independently
  re-computed in `verify\independent-check.md`)
- general profile (0.70 / 0.50): **61 / 0 / 4** (`results\general\report_val.md`)
- `ReadExpected` on the member menu: 10 buttons x 10 captions, own caption
  accepted **10 of 10**, any other caption **0 of 90**
  (`results\general\menu_matrix.md`)
- about 40-55 ms per line with 16 threads, about 150 ms with one

Re-measured here, in `tests\GameEyesTests.cs`, against the same frame and the
same model.bin: 10 of 10 own captions confirmed, 0 of 90 wrong captions
accepted. That is the property the handover rests on.

Known weaknesses, from the reader's README: with less than about 12 px of
background to the right of the text the last character can be dropped; I and l
are confusable in Fontin; italic Cyrillic and characters outside the alphabet
(guillemets, circled letters) refuse or read wrong; only 1920x1080 at the
owner's UI scale has been checked.

## Where it is used

- `src\GameEyes.cs` - loads `model.bin` once at start-up, never throws, and
  reports a heartbeat. No model file means the program says so on the screen
  line and carries on with its eyes shut.
- `src\Promote.cs` - decides whether PROMOTE TO LEADER is under a given point.
  It reads; it never clicks.
- `src\Program.cs` - `HandOver` / `HandOverWorker` carry out a point that
  `Promote.Aim` returned, and nothing else.

## Rectangles measured on the owner's own frame

`poe-craft\ocr-handoff\frames\party-member-context-menu-1920x1080.png`, 1920x1080:

| what | rectangle |
|---|---|
| a menu entry | x 100, width 192, height 23, top = caption centre - 11 |
| row pitch | 45 px (PROMOTE 335, KICK 380) |
| the member's name in the header | x 110, y 247, width 170, height 26 |

The caption of the longest entry ends at x 279, so the 192 px box leaves
exactly the 12 px of background the reader asks for. A wider box takes in the
plate's own border: the header name reads at confidence 0.997 in a 170 px box
and is **refused at 0.55** in a 192 px one. Width is not a free parameter.

## Shipping

`model.bin` is committed and mirrored - the owner allowed that on 2026-12-22 -
and it **must** also go into the release archive, next to `PoEChatMacro.exe`.
Without it the program starts with its eyes shut and says so on the screen
line, so a release that forgets the file is not a broken program, only a blind
one; it is still a release that has to be redone.
