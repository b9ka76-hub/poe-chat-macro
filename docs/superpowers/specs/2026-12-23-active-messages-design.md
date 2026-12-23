# Active messages, pinned to the top of the overlay — design

Owner's words, 2026-12-23: «добавить функции чтоб сообщения личные на которые нету
ответа их прикреплять к верху оверлея чата и там уже по сути если на него ответил
сам скрипт оно от туда пропадает то есть это сообщение продублируется оно будет
идти в самом чате оверлея и появится еще сверху как активное сообщение на которое
надо ответить».

## Why

Two whispers look identical in the feed while one has already been handled by the
program and the other is waiting for him. He cannot tell them apart by eye, so he
either answers twice or misses a buyer. He is selling while he reads this; the
answer has to be visible without scrolling or remembering.

## Intent

The top of the overlay is his to-do list: the personal whispers nobody has answered
yet. It empties itself as the program works. The feed below is unchanged history.

## Goals

- A whisper to him appears in two places at once: the scrolling feed, as now, and
  pinned at the top as active.
- It leaves the top the moment it is answered — by him or by the program — with no
  gesture required from him.
- `[x]` is his own way to take one off the top when he does not intend to answer.

## Non-goals

- No new window, no second overlay. The pinned strip above the feed already exists
  (`stripLines`, `StripHeight`, `PaintStrip` in `src/OverlayHost.cs`); this changes
  what is fed into it, not how the overlay is built.
- The feed keeps every line regardless. Nothing is ever removed from the feed
  because it was answered.

## Anti-goals

- The strip must never grow until the feed is unreadable. He sells by reading the
  feed; a to-do list that hides it is worse than no list.
- The strip must never show a line he did not personally receive.

## Decisions he made (2026-12-23, each confirmed in his own «да»)

1. **What counts as answered** — any of: a reply typed by hand, a reply sent
   automatically by the program, an invite (his or automatic), or `[x]`.
   His reasoning: if the program invited the man, the deal is done and there is
   nothing left to answer.
2. **At most five** pinned at a time, oldest at the bottom of the list.
3. **Personal whispers only.** Global and trade never reach the top, even when
   they contain his character name.
4. **Answering clears the man, not the line.** Two whispers from one player and one
   reply: both leave the top. «Отвечаешь человеку, а не строчке.»
5. **One pinned row per man, not per whisper** (2026-12-23, «мы это обсуждали что
   одна строчка на человека» → «да»). A man who wrote three times takes ONE of the
   five slots, and his row says he wrote three times; the row carries his newest
   whisper. This is decision 4 carried through to the display — if an answer clears
   the man, the thing being listed is the man. The first build pinned each LINE and
   he corrected it: one talkative buyer would take three slots of five and the other
   four people would not be seen at all. The cap therefore counts MEN: five
   different people, however talkative.
6. **The top ignores the feed filter** (2026-12-23, «Второе. Верхний список не
   подчиняется фильтру ленты» → «да»). He can untick «@вх» to quiet the feed and the
   to-do list stays. The top is a to-do list, not a view of the feed, and a to-do
   list that empties itself because of a tick box is the worse failure — he would
   not know it had.
7. **The row's buttons belong to an unanswered whisper and to no other row**
   (2026-12-24): «эти сообщения нужны только на те сообщения которые под вопросом -
   те на которые нету ответа». Asked which buttons a man already IN the party should
   get — not merely invited, but actually in — his answer was «никакие очевидно».
   He reported the bug himself: `[+] [↩] [↩+] [x]` lit on every whisper to him
   forever, so `[+]` offered to invite men the program had already invited.
   This unifies the strip and the row buttons: **pinned at the top ⟺ buttons lit**,
   one condition rather than two that can drift, and both are now the same call —
   `ActiveMessages.IsWaiting`. The five-man cap stays out of that condition: it is a
   display limit on the strip alone, so a sixth waiting man is not pinned but his row
   keeps its buttons — he must never be unable to answer a man.

## Constraints

- C# 5 / .NET 4.x / WinForms, in-box `csc.exe`, no third-party libraries. No C# 6+
  syntax anywhere in this change.
- UTF-8 with BOM, CRLF, as every other source in `src/`.
- Never a real player name in a test, a fixture or a commit — invented names only.
- The strip's payload is decided where the overlay's view is built, so the suite can
  assert on it without a window on his screen.

## Approaches considered

- **Chosen: a second payload for the existing strip.** `SetStrip` already takes a
  list and paints it above the feed; `StripHeight` already accounts for its rows.
  Active messages become items in that list, above the status facts. No new paint
  path, no new window, and the existing clipping tests keep covering it.
- **A separate pinned pane with its own window.** Rejected: a second layered window
  costs a second focus-and-shield problem, which is the hardest part of the overlay
  and is already solved once.
- **Re-order the feed so unanswered lines float to the top.** Rejected: it breaks
  the feed's one invariant — it is history, in the order things happened. He reads
  it as a log.

## The how, as decided

- **Entry:** a feed line is a candidate when its channel is `WhisperIn`. That state
  is already stamped at ingest (`src/ChatFeed.cs:120-122` marks a whisper to him
  `FeedVerdict.Pending`), so no new flag is invented.
- **Exit:** one place decides a man is answered, and both the manual path
  (`OverlayHost.OverlayDid`) and the automatic one (`ApplyInviteAction`, cases
  `Invite` and `Say`) go through it. A single seam, so a third caller added later
  cannot forget.
- **The cap:** five MEN (decision 5), newest first; the rest wait their turn and
  appear as the top empties. The number is a named constant, not a literal at the
  use site, and it is held twice — in the model and again in the window — because it
  is the only thing between the to-do list and the feed it would otherwise cover.
- **Also in this change, same cause:** the automatic invite must write the row note
  the manual one writes. Today `ApplyInviteAction` journals, calls `PayInvited` and
  posts the line, but leaves the feed row unmarked — the gap he found. The note the
  program writes reads the same as his own: `позван 3/5`, and for a haggler
  `позван 3/5 за 3д`. To put it on the right row the line id travels with the
  action (a field on `InviteAction`) rather than being guessed from the name, so a
  player who wrote twice gets the note on the message that actually caused the
  invite.

## Left to the builder

- Where in the strip the active lines sit relative to the status facts, and how a
  pinned line is drawn differently from an ordinary one (he has not asked for a
  particular look; follow the overlay's existing grammar).
  _Built as:_ above the status facts, one row each, `! <ник> <сообщение>` with the
  nick inked, the message dimmed and the `!` in the Await role the strip already
  uses for a thing waiting on him.
- Whether the cap drops the oldest or queues it — queueing is the reading of
  «самые старые внизу списка» taken literally, and is preferred.
  _Built as:_ queued.
- How a repeat is worded on a man's one row (decision 5). _Built as:_ `3 dm` after
  the message, in his own word for a whisper, and nothing at all when he wrote
  once — «1 dm» on every row is clutter he did not ask for.
- The tests. Each one is watched failing first, with the production hook disabled,
  and the failure is quoted. At minimum: a whisper appears in both places; the
  program's own reply takes it off the top; an automatic invite takes it off the
  top AND leaves the note on the row; two whispers from one player both leave on
  one answer; a sixth whisper does not push the strip over five rows; a global line
  containing his name never reaches the top.
