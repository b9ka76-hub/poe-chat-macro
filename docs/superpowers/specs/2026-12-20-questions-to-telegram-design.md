# Questions go to the phone

2026-12-20.

## Why

The macro answers what it can. A whisper it classifies as a question with no
answer in the word list is logged as «нужен ответ» and then nothing happens —
the seller is lying on his phone and does not see it. Measured on his own log
for 2026-11-26..12-20: **192 questions**, against 863 straight buys. Each one is
a person with money who asked something and got silence.

This puts those questions on his phone, with the two things he would do about
them as buttons.

## What happens

A question with no auto-answer becomes one Telegram message:

    За 3 дива сделаешь?

    [ Ответить и позвать ]  [ Позвать ]
    [          Игнор          ]

- **Ответить и позвать** — the bot asks for the text, he types it on his phone,
  the macro whispers it to the player and then invites him.
- **Позвать** — invite now, no answer.
- **Игнор** — nothing happens.

The message is **deleted** as soon as a button is pressed, and deleted anyway if
no button is pressed within five minutes. His standing rule is that the bot chat
stays short; a question that has gone stale is noise.

**While he is typing the answer the timer does not run.** Pressing «Ответить и
позвать» replaces the buttons with a line saying the bot is waiting, and gives
him five minutes from that moment. Otherwise the message would vanish under his
thumb mid-sentence.

## How it reaches the program

The program asks Telegram what is new, on its own, the way the «Найти мой чат»
button already does. There is no server, no webhook and no tunnel.

A webhook is the other way the Bot API offers, and it does not fit: it requires
Telegram to be able to reach this machine from the internet, and this is a home
PC behind a router. Nothing is going to be port-forwarded for a trade macro.

The one real alternative considered: keep **one** rolling message and rewrite it
with the next pending question, so the chat never grows. Rejected — when two
questions arrive together he would only see one of them, and the five-minute
rule becomes ambiguous about which question it is counting. Deleting a handled
message keeps the chat just as short.

## Goals

- A question he would have answered reaches him within seconds, wherever he is.
- Answering costs one tap, or one tap and a short line of text.
- The bot chat does not accumulate. Every question message leaves, handled or not.
- The invite goes through the ordinary path, so slots, the ignore list and a full
  party all still apply.

## Non-goals

- Canned answers. He was asked and said not yet. The design must not make them
  awkward to add later, and that is all.
- Answering from the phone when the macro is not running — see the anti-goals.
- Forwarding anything but questions. Buys are already handled; junk stays junk.

## Anti-goals

Things that would make this a failure even if it technically worked:

- A message that vanishes while he is writing the reply to it.
- A sixth invite because the party filled while the question sat there.
- An answer that is silently dropped because the game was not there to type into.
  If the whisper cannot be sent, he is told, in the same chat, in words.
- A button that appears to do something and does not, because the program did not
  tell Telegram it had handled the press.

## Decisions

- **No nickname in the message.** He asked for that in the party-full push and
  the reason holds here: he is deciding whether to answer a question, not who to
  be polite to, and the program knows who asked. My call; one line to change if
  he wants the name.
- **The question text is sent as he received it**, trimmed to a length that fits
  a phone notification. The whole point is recognising the question at a glance.
- **Deleted on press, and after five minutes.** Both his words.
- **The reply window is five minutes from the press, not from the question.**
- **«Позвать» re-checks the party before inviting** and answers «пати уже полная»
  instead of inviting a sixth. The check is at the moment of the press, not when
  the message was sent.
- **If the game window is not there, the answer is not dropped.** The macro types
  into Path of Exile; with no such window there is nothing to type into. The bot
  says so and leaves the invite undone rather than pretending.
- **Questions queue, they do not merge.** Two questions are two messages.
- **Nothing happens while the macro is stopped.** No round, no questions on the
  phone — the same gate the party counter and the auto-invite use.

- **Both messages go, and one line says what happened.** When he types the
  answer, the bot deletes its own question message *and his typed reply* — the
  Bot API allows a bot to delete incoming messages in a private chat — so the
  chat returns to empty, which is his standing rule. Deleting everything in
  silence would leave him unable to tell whether the whisper reached the game,
  so one short line follows: «Ответил и позвал <ник>», and that line deletes
  itself after a minute. A failure — no game window, party already full — does
  **not** self-delete and stays until he deals with it. My call, asked for by
  him on 2026-12-22 in the same breath as the deletion.

- **One owner of getUpdates, and only one.** Telegram allows a bot a single
  getUpdates in flight and kills the loser with "Conflict: terminated by other
  getUpdates request". On 2026-12-22 the owner's own journal caught exactly
  that, from this program racing itself: the «Найти мой чат» button started a
  thread per press. The poller introduced here makes that collision continuous
  rather than occasional, so: the poller is the only caller of getUpdates while
  it runs, it keeps the update offset so nothing is read twice, and «Найти мой
  чат» either waits for it or borrows its result. A press that comes back twice
  would invite the same player twice.

## Constraints

- C# 5, .NET Framework 4.x, WinForms, in-box `csc.exe`, no third-party libraries.
- The bot token lives only in `poe-chat-macro.json`, which is git-ignored and is
  in no release archive. It is never written into the repository.
- TLS 1.2 must be set explicitly, and `DefaultConnectionLimit` is already raised;
  the poller is one more caller on the same host.
- A bot may delete its own message for 48 hours. Past that, deletion fails and
  the failure is reported, not swallowed.
- Every button press must be acknowledged to Telegram, or the client shows a
  spinner on the button for ever.
- New settings members deserialise as null/false/0 from an older profile, so the
  feature is off until switched on.

## Left to the builder

- How the pending questions are held: a small list keyed by a short id that goes
  into the button's callback data and comes back with the press.
- Where the poller lives — the existing Telegram worker, or its own thread. It
  must not block the UI and must not stall the watcher.
- How the typed answer is matched to its question: a forced reply, or simply the
  next message from that chat while one question is waiting. The second is
  simpler and he is the only person in the chat.
- Whether the five-minute sweeps ride on the existing 500 ms clock timer.
