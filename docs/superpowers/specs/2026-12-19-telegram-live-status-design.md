# Telegram: a live round status, two messages at most - short design

Approved in chat on 2026-12-19, building on
`2026-12-18-telegram-party-full-design.md`.

## Intent

He is AFK with his phone. The bot chat must hold at most two messages and read
like a dashboard, not a log:

1. **The round.** One message, created once and edited in place for ever. It
   shows the running round and resets to the new one on START. No notification:
   he pressed START himself and does not need telling (his words).
2. **The party.** Sent when the party fills - this is the one push per round -
   and deleted when the next round starts.

## Goals

- Never more than two messages from the bot in that chat.
- The round message is silent; only the full-party message makes his phone buzz.
- The counts must not read as broken when invites exceed the slot count, which
  they legitimately do with "Full party = only the game says so" on.
- Surviving a restart: the program must still know which messages to edit.

## Non-goals

- No control from the chat. No per-whisper traffic, no questions, no errors,
  no names (settled on 2026-12-18).
- No notification on START, and no second push of any kind.
- No history: the round message is overwritten, not accompanied by a new one.

## Constraints

- A bot may delete its own message only within 48 hours. Only the full-party
  message is ever deleted, and it is deleted on the next START; a gap of more
  than two days leaves it behind. That is not treated as an error.
- Telegram tolerates about one request per second per chat and answers 429
  beyond it. There is no documented limit for edits specifically, so the edit
  is throttled to one every 15 seconds and only when the text has changed.
- C# 5 / .NET 4.x, in-box csc, no libraries. The send already runs off the
  watcher's thread and must stay off it.

## Approaches

1. **Edit one message, push only on full (chosen).** Matches what he asked for
   to the letter, keeps the chat at two messages, and the only push is the one
   he is waiting for. It costs an edit call every 15 s while a round runs.
2. **Delete and re-send the round message each START.** Rejected by him in
   conversation: it pushes on every START, and "зачем человеку знать что он
   начал поиск пати".
3. **A new message per event.** Rejected: that is the log he explicitly does
   not want.

## How it works

- `Tg` gains `Edit`, `Delete` and a `Send` that reports the new message id, plus
  `IdFrom` to read `message_id` out of a reply, and `Status(...)` to build the
  round text.
- New settings `TgStatusId` and `TgFullId` (0 = none) keep the two ids in
  `poe-chat-macro.json`, so a restart mid-evening still edits the right message.
- The round text:

  ```
  Круг идёт 4:12
  Позвано: 3 из 5, в пати: 2
  ```

  With "Full party = only the game says so" on, the slot count means nothing and
  the line reads `Позвано: 6, в пати: 4` - no "из 5" to look wrong. When the
  round is over the first line becomes `Пати собрана за 1:12` or
  `Круг остановлен, шёл 4:12`.
- The 500 ms clock ticker already on the form drives the edit: at most one every
  15 s, only when the text changed, always on a background thread.
- START: reset the counts, delete the full-party message if there is one, and
  edit the round message at once. Full party: edit the round message to its
  final state and send the push. STOP: one last edit.
- If an edit comes back "message to edit not found" - he deleted it by hand -
  the program sends a new round message and keeps the new id.

## Left to the builder

Exact wording, the throttle constant, and how a 429 is backed off.
