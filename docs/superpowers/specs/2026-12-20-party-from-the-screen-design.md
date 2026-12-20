# Counting the party from the screen - short design

Measured and agreed in chat on 2026-12-20.

## Intent

The program decides a round is over from the log: who it invited, who joined,
and the game's refusal. Two things it cannot see there - a player the owner
invited by hand, and a player who leaves the party mid-round. The party panel
on screen knows both, exactly, at every moment.

His words: no injection, no memory reads, no model. A screenshot and some
arithmetic.

## What was measured (his machine, 1920x1080, Windowed Fullscreen)

- The capture works: three frames, mean brightness 30-38, foreground window
  `Path of Exile 2`. In exclusive fullscreen it would typically come back
  black, which is why he switched to Windowed Fullscreen.
- Panel geometry: first row top `y = 204`, row pitch exactly `70`, portrait
  band `x = 8..72`.
- Occupancy, by the horizontal edges of the portrait frame, over three frames
  of a full party:

  | row | top edge | bottom edge | |
  |-----|---------:|------------:|---|
  | 1-5 | 4250-5160 | 2831-3505 | occupied |
  | 6   | 1887      | 711       | empty |

  Better than a 2x margin, identical answer on all three frames.
- The panel lists the OTHER members: the owner is not in it. A full six-man
  party is five rows, which is exactly his `Slots = 5`. Rows fill top-down with
  no gaps.

## Goals

- Know how many people are in the party right now, not how many were invited.
- Work on another monitor and another UI scale without hand-tuned numbers.
- Never make things worse: when the panel cannot be read, the program falls
  back to what it does today instead of guessing.

## Non-goals

- No reading of anything else on screen: no names, no health, no chat. Only
  how many rows are occupied.
- No OCR, no model, no injection, no memory access.
- No new notification. The round ends and the Telegram push goes out exactly
  as it does now.

## Decided behaviour

- **Full is still full.** The round ends when the panel shows as many people as
  `Slots`, the spam stops and the push goes out - the same ending as today,
  reached sooner and more honestly.
- **Somebody leaving does not restart it**, by default: his call. A new switch
  on Advanced, **"Снова набирать, если кто-то вышел"**, off by default, makes
  the round re-open when the count drops below `Slots` after it was full.
- `Slots` above 5 can never be reached on screen, since the panel holds five
  rows at most. The program then says so and leaves the decision to the log
  signals rather than silently never firing.

## Approaches

1. **Count the portrait frames (chosen).** Deterministic, cheap, and it needs
   no understanding of what is in the portraits. Measured margin above.
2. Read the member names with OCR. Rejected: it buys nothing - the count is
   the whole question - and brings a font, a language and a library.
3. Keep to the log alone. Rejected by the two blind spots above, both of which
   he has hit in a real evening.

## How it works

- A strip of about 90 x 500 pixels is captured every 2 s while the watcher
  runs - not the whole screen, and only while a round is on.
- **Calibrate** (a button on Advanced): with a party of two or more on screen,
  the program finds the row tops by the same edge autocorrelation used in the
  measurement above, and stores the first row, the pitch, the band and the
  occupancy threshold it measured there. Nothing is hardcoded to 1920x1080.
- The count is the longest run of occupied rows starting at row 1.
- It is not updated, and the last count is kept, when the frame is black (an
  exclusive-fullscreen capture), or when a later row is occupied while an
  earlier one is not - that gap means a window is covering the panel.
- New settings: `ScreenOn`, `ScreenY0`, `ScreenPitch`, `ScreenX0`, `ScreenX1`,
  `ScreenEdge`, `ResumeOnLeave`. All off or zero on an old profile, which means
  "not set up" and changes nothing.

## Left to the builder

The capture call, the exact strip bounds, how often to retry a black frame
before saying so in the decision feed, and the wording of the Advanced row.
