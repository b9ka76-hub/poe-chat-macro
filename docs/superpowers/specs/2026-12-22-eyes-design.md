> **STATUS: FAILED ITS KILL TEST, 2026-12-22. Do not build from this document.**
> Re-typeset captions scored under the 708 floor on 7 of 10 menu entries; LEAVE PARTY
> beat the best wrong caption by 13 points and inverted under a 1 px shift; the best
> GDI+ renderer reached 614 on its own calibration caption. An independent agent
> confirmed the failure is real. The task was handed to a fresh session with the full
> evidence at `poe-craft/ocr-handoff/`. Kept as the record of what was tried.

# Eyes: reading the game's interface

2026-12-22.

## Intent, and the why

The program already has hands. It can press keys and move the mouse, with
guards that stop it clicking blind. What it does not have is sight: it knows
four pictures of four phrases, cut out of one frame of the owner's screen a
month ago, and nothing else. Every new button is a round trip - he takes a
screenshot, I crop it, a constant goes into the source.

That is why the invite-back feature has never worked. Measured on his own
frame on 2026-12-22, four separate reasons, every one of them the same
disease: the header it hunts for has moved 400 px down the panel, the caption
has changed its wording from "Invitation Received" to "Invitations Received"
because the count is no longer one, the notice it watches for is 340 px below
the band it looks in, and the "is this an invite?" test refuses the real
notification for being too big.

His business needs more than four phrases. He recruits a party of four buyers
and hands the party to a runner by passing party leadership - lead generation,
with the handover as the moment of sale. That handover lives in a context menu
whose first entry is PROMOTE TO LEADER and whose second, 45 px below it, is
KICK FROM PARTY. One row of error throws out a paying customer.

So: eyes that read the interface by name, build a map of what they read, and
refuse to touch anything they cannot name.

## Goals

- Read the fixed captions of the game's interface as text, not as pictures
  cut from one frame, so a new button needs no new constant.
- Tell which row of the party panel belongs to which player, well enough to
  right-click a named person.
- Confirm that an action did what it was asked to do.
- Record everything read, and everything refused, into a map that a person can
  read and a program can act on.
- Refuse, loudly, rather than guess. A refusal costs a round trip; a confident
  misread costs a customer.

## Non-goals

- Reading arbitrary text. See the decision below: the vocabulary is either
  baked in or built from the log, never open-ended.
- Any resolution but 1920x1080 in the first version. The design must not make
  other scales hard to add, and that is all.
- Reading the game's memory, or anything but the pixels it draws.
- Replacing the party-panel counter, which already works by a different and
  cheaper method (edge energy, no text).

## Anti-goals - a failure even if everything else works

- A click on KICK FROM PARTY because the menu was one row off.
- A caption read confidently and wrongly. This is not hypothetical: a reviewer
  took the real DECLINE pixels, segmented them into letters honestly, and the
  per-glyph reader returned "?11IL1LI1I1I" with an average score of 793 out of
  1000 - above this project's production floor of 708. A letter-by-letter
  reader would have invented a word next to a Kick button.
- A click on a greyed-out entry. Measured by a reviewer: a dimmed caption
  scores the same as a live one, so "disabled" and "clickable" look identical
  unless something else is checked.
- A silent stop. Eyes that quietly stop seeing are worse than no eyes.

## Constraints

- C# 5, .NET Framework 4.x, WinForms, in-box csc.exe. No third-party
  libraries: no Tesseract, no OpenCV, no ML runtime, no NuGet. Everything is
  hand-written over System.Drawing.
- It runs while the game runs, on his PC, and must not cost him frames. The
  party strip costs about 14 ms every 2 s today; the eyes run on demand, not
  every frame.
- Testable without a window: pure functions over byte arrays, like the rest of
  this project's screen code.
- The game's own fonts are extracted and on disk, git-ignored, at
  `c:\Users\user\Desktop\projects\poe-craft\fonts\game\poe2\` - NOT in this
  repository, which holds only the UI fonts. Fontin for Latin,
  FrizQuadrataITC for Cyrillic, which the game's own
  `metadata/ui/uisettings.xml` names as the Cyrillic fallback. They are GGG's
  property: never committed, never shipped, and when they are absent the eyes
  must fall back to the four baked stencils rather than fail. A Russian
  nickname with Latin letters in it is therefore drawn in two faces at once.
- Nothing from `logs/` or `fonts/` is ever committed or shipped.

## Approaches considered

Three were designed independently and each judged by three reviewers on
whether it can be built with no libraries, where it fails silently, and
whether it answers the owner's actual question.

**Lattice** - recognise elements structurally (plate edges, row pitch, colour
signatures) and never read letters at all. Rejected: its vocabulary of states
has to be invented, it cannot say that a caption changed its wording, and its
judged identification margin was measured NEGATIVE on real menu entries - two
different entries were closer to each other than the threshold allowed.

**Atlas** - segment the ink first, identify the pieces second. Rejected: every
identity depends on normalising an ink box to a fixed height, and the measured
box height is not stable frame to frame, so the normalisation that everything
rests on wobbles.

**Phrasebook - chosen.** Re-typeset the expected caption in the game's own
font and match it as a whole phrase. It cannot read a word it was not given,
which is exactly the property that stops it inventing one. Measured against
the real pixels already in this repository: "Invitation Received" 887 out of
1000, "DECLINE" 777, "SENT A PARTY INVITE" 772, with clean negative controls.

## How it works

### Typesetting

Load the game's TTF with `PrivateFontCollection.AddFontFile`, render a caption
with `Graphics.DrawString` character by character - accumulating the advance
plus a tracking term, because the game letter-spaces its menu text and one
`DrawString` call cannot reproduce it - then read the bitmap back with
`LockBits` and grey it the same way `ScreenGrab` does, so the result drops
straight into the existing `Stencil` struct.

One calibration per UI scale: sweep the em size, the tracking and a sub-pixel
origin, and keep whatever best matches a known anchor caption. Store it beside
the existing panel calibration. Everything downstream is then scale-free.

**A trap, measured:** `MeasureString(" ")` returns 0.0 px with the default
format, because GDI+ trims trailing spaces - this sank one of the four test
captions. It is not a font problem and the fix is not necessarily manual
advance: `StringFormat.GenericTypographic` with `MeasurableCharacterRanges`
reports the space honestly. Either way the typesetter must prove it can place
a space before anything else is believed.

### Finding the text

A caption is hunted inside a box the caller names, never on the whole screen.
Rows of text are found first by a cheap contrast profile - glyph rows spike,
stone texture does not - which turns a blind scan into a few dozen candidate
positions. Keyword underlines, which the game draws as their own 1 px row a
few px under the text, are rejected by shape before grouping.

### Deciding

A row reads as caption C only when C clears the floor AND beats the
best-scoring OTHER caption by a margin. This is new logic: `Stencil.Find`
today rejects a second match only by distance (`Apart = 6`), never by how well
a different phrase scored at the same place. Anything else is `unknown`, and the hands do not move.
KICK FROM PARTY and LEAVE PARTY are deliberately IN the vocabulary so they can
be positively recognised and avoided, not merely missed.

The match box keeps its background. Measured: masking to ink alone nudges the
true match up by 2 points and lets a masked DECLINE score 915 inside a
completely different caption - the background is the evidence that stops false
positives.

**Enabled, not just present.** A greyed-out entry matches as well as a live
one, so a separate check decides whether it can be clicked - the entry's own
contrast against its plate, calibrated once per state the same way the type
scale is.

### What is read, and what is known for free

This is the decision that keeps the work finite, and it is the owner's.

- **Who is in the party** comes from the game's log, which already records
  "has joined/left the area". The program reads it today.
- **Which row is which player** needs the screen - but never open-ended
  reading. The candidate set is the last N invited plus everyone known to be
  in the party, each name typeset and matched like any other caption. The
  question is "which of these known names is this", never "what does this
  say".
- **Whether we are the leader** has a free check nobody had noticed: a
  non-leader's context menu on a party member does not offer PROMOTE TO
  LEADER at all. So the menu itself answers the question, with no marker to
  find and no extra click.
- **Who is the leader** is never read. The program knows, because it did the
  promoting: the leader is whoever it last promoted, and the owner before
  that. Verified on his 21 MB log: the game writes NO line for a leadership
  change, so there is nothing to read even if we wanted to. When the tracked
  leader's "has left the party" appears, the knowledge is stale and the
  program stops asserting it rather than guessing.
- **An incoming party invite** is in no log line - confirmed by grepping a
  477 KB seller log earlier and the 21 MB live one now. It is screen-only.

### The map

One append-only record per read AND per refusal, with the evidence crop
beside it. Each record carries: the UI state as a dotted path
(`social.createparty.party3.member2.contextmenu`), the element kind, the
caption as read, the box in screen pixels, **what the box is anchored to and
its offset from that anchor**, the type scale used, the best score with its
runner-up, the verdict (`read` / `ambiguous` / `absent` / `unknown`), and the
evidence file.

Two fields exist because reviewers found them missing from all three designs:

- **whose.** A menu entry belongs to a person, not to a screen. Passing
  leadership is a per-person act, so a record that cannot say which party
  member a row belongs to cannot drive it.
- **confirmed_by.** What would prove the action worked. For the handover:
  the party panel's leader marker moving, or the promoted name no longer
  offering PROMOTE TO LEADER in its menu. An action with no confirmation is
  an action we cannot report on.

The anchor field is what makes an entry reusable at another party size or
panel offset; the absolute box is only the evidence for it.

## The known vocabulary, measured

The party-member context menu, right-clicked on a member, 1920x1080, from the
owner's own frame of 2026-12-22. Menu box x 88..305, entries ~44-45 px apart,
anchored at the cursor:

PROMOTE TO LEADER, KICK FROM PARTY, (gap), WHISPER THIS PLAYER, TRADE,
VISIT HIDEOUT, ADD AS FRIEND, IGNORE, REPORT, (gap), INVITE TO GUILD, (gap),
LEAVE PARTY.

All ten are fixed English strings with no count or name inside them, so unlike
"0 Invitations Received" they cannot change wording with state. The header
above them carries the member's name and account tag, and is the natural place
to confirm WHOSE menu this is before clicking anything in it.

## Gates the eyes must keep

Named here because a reviewer found all four missing: the game must be the
foreground window before a grab; an all-black frame means exclusive
fullscreen and is refused, not read; a menu that is still animating in is
refused until two consecutive grabs agree; and the eyes report a heartbeat, so
that eyes which have quietly stopped seeing are visible as such.

Evidence crops carry other players' names, so they live beside the journal in
git-ignored `logs/` under the same rule, and go nowhere else.

The four baked stencils stay as a fallback until the phrasebook has beaten
them on real frames. Nothing is deleted on the strength of this document.

## What is left to the builder

- The exact contrast measure for row-finding, and its threshold.
- How the type-scale sweep is stored and when it is re-run.
- Whether the enabled check is contrast, colour, or both.
- The order in which a state's vocabulary is tried.

## What this does not answer

- Any resolution other than 1920x1080.
- The item tooltip in `poe-craft`, which is a different surface and gets its
  own vocabulary later.
- Whether the Social panel's party tab is where invitations live in every
  state; the owner's frame shows them under Friends, the earlier plan assumed
  Create Party, and nobody has photographed both.
