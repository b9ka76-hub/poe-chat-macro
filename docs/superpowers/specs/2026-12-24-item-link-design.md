# Linking an item into chat (short design, 2026-12-24)

## Intent

The owner sells carries. He wants the program able to put an ITEM into chat -
the real link, with the item's name and icon, as the game draws it - alongside
an ordinary written line. His words: «это надо как факт», and the use is his
business, not the program's.

In the game this is one gesture: hold Ctrl+Alt and LEFT-click the item. The game
opens the chat line itself if it was closed and puts the link where the cursor
is. It works from the inventory and from the stash. (Left, not right: sources
agree, one Steam thread dissents, and the owner settles it on his own screen in
the first run. Right-click was my own invented worry and is struck.)

## Goals

- One remembered item goes into a chat line together with ordinary text.
- The owner sets which line carries it, and which item, and can switch it off.
- The program always knows how far its own sent-message window has moved -
  his own request, and the groundwork for the arrow-key history later.

## Non-goals

- The arrow-key history itself. Not this piece.
- Choosing the item per buyer, or reading what the item is. The item does not
  change: «он не меняется вообще».

## Anti-goals

- Clicking blind. If the cell is empty or the link did not land, the line goes
  out as plain text and the journal says why. The program never re-clicks into
  the game hoping it works the second time.
- Linking something other than the item the owner pointed at.

## Constraints

- C# 5 / .NET Framework 4.x, csc, no third-party libraries.
- No keystroke or click in the live game without the owner watching and
  allowing that particular run.
- The overlay must not blink: no new grabs on a timer.

## Approaches

- **A, re-link before every send (CHOSEN).** Hover the remembered cell,
  Ctrl+Alt+left-click, write the rest, Enter. Depends on nothing unverified.
- **B, link once by hand and recall it with the Up arrow.** No clicks into the
  game at all, but rests on an unmeasured claim - that a line recalled from the
  game's history still carries a LIVE link rather than plain text.
- **C, link once per round, repeat within the round with the arrow.** Carries
  B's unmeasured claim for a smaller saving.

A is chosen because the owner said re-linking each time costs him nothing
(«в худшем случае мы можем просто каждый раз долинковывать… возможно так даже
легче»), and it buys certainty for that nothing.

## What the owner decided

1. The item is fixed. It changes only if he decides to change it.
2. The link goes out together with an ordinary written line, not alone.
3. The program keeps its own count of how far the game's sent-message window
   has moved - «по сути это очень легко делается».
4. **How the program knows the link landed: it reads the chat line and sees the
   item there - its name and its icon.** His answer, and it is what makes the
   send verifiable instead of hopeful.

## The shape

- The cell is set once, the way the party panel is calibrated: «ткни в предмет».
  The inventory is open while he points, and open when the line is sent.
- Sending: hover the cell -> Ctrl+Alt+left-click -> the game opens chat and
  inserts the link -> write the rest of the line -> Enter.
- Before Enter the program reads the chat line. Item name and icon present:
  send. Absent: send the written line alone and journal the reason.
- The sent-line counter lives on its own and is written to the journal, so the
  arrow-key work later starts from a measured number rather than a guess.

## Left to the builder

- Where the chat line sits on screen and how the icon is told from the name.
  The reader stack (GameEyes, Stencil, ScreenGrab) already serves the party
  panel and the trade window; this is one more region, calibrated the same way.
- How long to wait for the game to open chat before reading. Wait on the
  condition - the line being there - never on a fixed sleep.
