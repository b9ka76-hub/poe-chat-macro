# Inviting back the people who invite you

2026-12-20. Supersedes the glyph-template (OCR) design written earlier the same
day under this filename; that plan is dropped.

## Why

While the macro spams trade chat, some buyers do not whisper. They send a party
invite straight to the seller. Those people are lost today: the macro never sees
them, and the seller is AFK on his phone. Each one is a paying customer who
walked away.

Accepting their invite is the wrong move — it would put the seller inside *their*
party and he would stop being the leader. The right move is to invite them back
into his own party, where the slot count, the ignore list and the party-full rule
already apply.

## What the log cannot tell us

`Client.txt` does not record an incoming party invite at all: not the event, not
the name. The only party-invitation-looking line,
`InstanceClientSetSelfPartyInvitationSecurityCode = 0`, fires on every zone load
right after `Joined guild` (43 occurrences in a 477 KB seller log, one per load).
So `/invite <name>` cannot be driven from the log, and the name has to come from
the screen or not at all.

## Approaches

**A. Read the name off the screen (OCR) and send `/invite <name>`.** Needs glyph
templates for the whole character set, harvested from the party panel where names
are known from the log, then a greedy decode. A name that fails to decode cannot
be invited. Roughly a week of work, and names are the single most varied thing on
the screen — Cyrillic, Latin, homoglyphs, 18 glyphs in 125 px with the letters
touching. Rejected: it makes the hardest possible thing (arbitrary text) the load-
bearing part.

**B. Click the path a human clicks.** The game already has a menu item that does
exactly this. The seller verified the route by hand:
`J` → the **Create Party** tab → right-click the person in the
*Invitation Received* list → **INVITE TO PARTY**. The only things the program has
to recognise on this path are three *constant* strings in the game's own UI font.
Nobody's name is ever read. Chosen.

**C. Click **ACCEPT** on the notification.** One click, no recognition at all, and
wrong: it joins their party instead of filling ours.

## How it works

Four fixed-text templates, matched pixel-for-pixel. No letter recognition, no
per-character work, nothing that depends on who the player is.

| template | where | what it gives us |
|---|---|---|
| the invite notification strip | right-hand band | an invite is pending |
| `Invitation Received` | Social panel | the first invite row, however many party members sit above it |
| `INVITE TO PARTY` | the context menu | where to click, wherever the menu opened |
| `DECLINE` | the invite row | where to clear the handled invite |

The first three are enough to act; `DECLINE` clears up afterwards.

`Invitation Received`, `INVITE TO PARTY` and `DECLINE` ship with the program,
cropped from real 1920×1080 frames. The notification strip cannot ship — it sits
among other notices that stack above it — so the program harvests it itself:
it keeps a baseline grab of the right-hand band from a moment with no invite, and
when the seller presses **Калибровать приглашения** with an invite on screen it
diffs the two. The region that changed *is* the notification; the strip is cropped
from it and stored. No frame from the author is needed, at any resolution.

Matching is scale-tolerant (the UI scales with resolution and with the game's own
UI-scale setting), so a template found at one size still matches at another. If
nothing matches, the feature says so in the decision feed and stays off. It never
guesses a click.

### The sequence

When an invite is detected, the round is running, the foreground window is the
game and the party is not full:

1. remember where the cursor is
2. press the Social key (`J` by default, configurable)
3. wait until the Social panel is actually on screen — observed, not slept for
4. click the **Create Party** tab
5. find `Invitation Received`; the first invite row sits at a fixed offset below it
6. right-click that row
7. find `INVITE TO PARTY` anywhere in the frame; left-click it
8. find `DECLINE` on that row; click it, so the handled invite leaves the list
9. close the panel
10. put the cursor back

The invite goes through the ordinary invite path, so it counts against the slots,
respects the ignore list, and stops at a full party like any other.

At every step, if the expected thing is not on screen within a short timeout, the
program stops, closes the panel, restores the cursor and writes what it did not
find into the decision feed. A missed invite is cheap; a click in the wrong place
is not.

## Goals

- Invite back a person who invites us, without reading anyone's name.
- Never accept somebody else's party.
- Never leave the cursor somewhere the seller did not put it.
- Work on a machine other than the author's, at another resolution.

## Non-goals

- Reading character names off the screen. Explicitly out.
- Acting while the macro is idle. Only during a live round, like the party counter.
- Handling more than one pending invite per pass. The next pass takes the next one.

## Anti-goals

Things that would make this a failure even if it technically worked:

- Clicking at a guessed position when a template was not found.
- Moving the mouse during a fight: the program has never moved the mouse before.
  It is off by default, it only runs while the seller is recruiting, and the cursor
  goes back every time.
- Pressing ACCEPT by accident.

## Decisions

- **Off by default**, enabled by a checkbox in Advanced. The setting deserialises
  as `false` from older profiles, which is its off state — the same rule every
  other setting here follows.
- **DECLINE after our invite**, not instead of it. The seller never accepts these
  invites anyway, and leaving them to pile up moves every row below them.
- **Only while a round is live**, gated exactly like the on-screen party count.
- **The Social key is a setting**, defaulting to `J`, because it can be rebound.

## Left to the builder

- How the notification band is sampled: it should reuse `ScreenGrab`'s grey strip
  rather than grow a second capture path.
- Where the templates live in the settings file (base64, as the screen calibration
  already does).
- How "the panel is on screen" is observed in step 3.
