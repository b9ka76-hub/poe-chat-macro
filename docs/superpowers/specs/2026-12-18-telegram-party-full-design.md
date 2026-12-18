# Telegram notice when the party is full - short design

Approved in chat on 2026-12-18.

## Intent

The owner is AFK with his phone while the macro spams trade chat. He wants one
Telegram message when the party is full, saying how long it took, and nothing
else. He explicitly ruled out the invited names in that message.

## Goals

- One message per round, at the moment the party fills: `Пати собрана за 1:12`.
- Works with the phone, with the PC's Telegram client closed.
- Setting it up must not require him to hunt for a numeric chat id.
- A failure to send is visible, not silent.

## Non-goals

- No control from the chat (no start/stop), no other events (questions,
  gateway errors, start/stop of the cycle).
- No message with the invited names in it: he said no.
- No second message if the game repeats its refusal.

## Constraints

- C# 5 / .NET Framework 4.x, in-box csc, no third-party libraries.
- `ServicePointManager` must be put on TLS 1.2 explicitly, as for the gateway.
- The bot token is a secret: it lives in `poe-chat-macro.json`, which is
  git-ignored and absent from every release archive. It is never committed.
- The send happens on the watcher's path, so it must not block it.

## Approaches

1. **Bot API over HTTPS (chosen).** One `sendMessage` POST to
   `api.telegram.org`, the same shape of call the gateway already uses.
   Measured from the owner's machine on 2026-12-18: `401` in 0.37 s on a bad
   token, so the host is reachable with no VPN and no proxy. Works with the
   desktop client closed; the phone gets the push. Costs him one bot from
   @BotFather.
2. **Drive the local Telegram Desktop client.** Rejected: it needs the client
   open and logged in, there is no supported automation surface, and any
   client update breaks it.
3. **A separate helper process / existing bridge on this PC.** Rejected: it
   would not travel with the release to a friend's machine, which every other
   feature does.

## How it works

- `src/Telegram.cs`: `Tg.Send(token, chat, text, timeoutMs, out error)`,
  `Tg.FindChat(token, timeoutMs, out error)` (reads the last chat id out of
  `getUpdates`, so he only has to write to his bot once) and
  `Tg.Filled(seconds)` for the message text.
- `InviteEngine` gains `ActionKind.PartyFilled`, emitted once by the same
  `StopClock` that freezes the run clock - so it fires both when the slot
  count fills the party and when the game refuses an invite, and never twice.
  The engine says "the party filled", not "send a telegram".
- `MainForm.ApplyInviteAction` handles `PartyFilled`: writes a line into the
  decision feed and, if the switch is on, sends on a background thread with a
  timeout. A send error goes into the feed as well.
- Advanced tab: a switch "Telegram when the party is full", a token box, and a
  **Find my chat** button that fills the chat id and sends a test message.
- New settings: `TgOn`, `TgToken`, `TgChat`, all defaulting to off/empty, so an
  old profile loads with the feature off.

## Left to the builder

Exact wording of the status labels and help bubble, and the JSON scan used to
pull the chat id out of `getUpdates`.
