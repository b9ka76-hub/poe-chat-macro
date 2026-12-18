# Auto-invite from the game chat log — design

Status: awaiting owner approval. Author: Claude. Date: 2026-12-18.

## Intent and why

The owner sells Trial of the Sekhemas carries in Path of Exile 2. The existing
`PoEChatMacro` already rotates trade channels and posts his sales ad. Buyers answer
that ad by whisper. Today he reads every whisper and types `/invite <name>` by hand,
while also running the spam cycle and the trial itself. The whole point of this
feature is to take the invite off his hands without taking the judgement off his hands.

It stays a macro, not an injector: the game itself writes every whisper to
`logs\Client.txt`, and the invite leaves as ordinary synthesized keystrokes through the
same send path the Basic tab already uses. Nothing reads or writes game memory.

## What the measurements established

All numbers below come from a seller's own `Client.txt` (about two hours of real
selling, 13:03-15:01, 477 KB, stored as `samples/seller-hansken.txt`, git-ignored). They are facts about
this workload, not assumptions, and the builder should not re-derive them.

- Whispers appear as `@From <name>: <text>`; Cyrillic survives intact. The name comes
  from the log line itself, so the invite can never be misspelled.
- 94 inbound whispers from 67 distinct people in one day.
- **Almost nobody who whispers a seller is junk.** Of 67 first messages, 5 were junk:
  idle chatter, a competing seller's insult, and people trying to sell him items.
  Everything else was a buyer or a buyer's question.
- How buyers actually write: `+` (most common by far), `++`, `го`, `инв`, `инвайт`,
  `пати`, `есть место?`, `места есть?`, `на сехем`, `+ на сахем`, `хочу купить`,
  `покупаю`, `я`, `ya gotov`, `сехем еще собираешь?`, and a bare item link such as
  `Divine Orb` (his ad asks buyers to link currency, so the link *is* the request).
- **The log never records joining a party.** The only party string in a whole day is
  `You are not in this party.` The sole usable signal is `: <name> has joined the area.`
- Party size is 6 including him, so 5 invites. Resetting the roster when he enters a
  new run (`Generating level 80 area "Sanctum_4_Foyer_N"`, 18 such lines) and counting
  `has joined the area` after that yields cohorts of **5, 1, 5, 3, 5, 2, 5, 5, 5, 5, 5,
  5, 4, 4** — never above 5 — across the 14 of those 18 entries where anyone arrived.
  Without that reset the count drifts to 14, because `has left the area` does not
  always fire.
- First whisper to first area join: **median 16 s, 90th percentile 66 s, max 299 s**
  (33 measured pairs).
- People who open with a question (`44 уровнем можно идти?`, `через сколько будет?`)
  are buyers: 4 of 4 joined, just slower (39-64 s), after he answered them.
- The trade channel throttles (`Please wait before sending another message in trade
  chat`); whispers do not, so invites and spam do not compete for that budget.

## Goals

- Watch the live `Client.txt` and invite buyers automatically while the spam cycle runs.
- Never exceed 5 people in the party.
- Queue the rest and invite them as places free up.
- Surface the whispers that need a human answer instead of silently inviting and
  leaving the person standing.
- Survive a 20 MB log and a restart without re-inviting a month of old whispers.

## Non-goals

- Replying to buyers, haggling, taking payment, or kicking anyone.
- Detecting scammers, or judging whether a buyer actually paid.
- Reading party state from anywhere but the log.
- PoE 1 support beyond pointing the watcher at the other `Client.txt`; the format is
  the same, so this falls out for free, but it is not verified here.

## Anti-goals (the ways this fails even if it works)

- Typing an invite into the middle of a `/trade 12 ру` line and breaking the spam cycle.
- Sending keystrokes while the game is not focused, so the invite lands in a browser.
- Inviting the same person twice on a repeated whisper.
- Inviting a friend or a guildmate who just said hello.
- Replaying the whole log on startup and whispering a hundred stale invites.

## Constraints

- C# 5 / .NET Framework 4.x, in-box `csc.exe`, WinForms, no third-party libraries.
- The app is elevated (`requireAdministrator`) because PoE runs at higher integrity.
- The game holds `Client.txt` open for writing: it must be opened with
  `FileShare.ReadWrite | FileShare.Delete` or the read fails.
- One sender thread already exists (STA, required for the clipboard). It must remain
  the only code that synthesizes keystrokes.
- Settings are persisted with `DataContractJsonSerializer` and travel in profiles.

## Approaches considered

1. **Count the invites sent (chosen by the owner).** Stop inviting once 5 invites have
   gone out, and stop the spam cycle with them, leaving the rest to him. He reports that
   a whisper followed by an invite converts at 98-100%, which the log cannot confirm or
   deny: outgoing `/invite` is never written to disk, only the arrival is. His in-game
   experience outranks the log here, and the cost of being wrong is one short manual fix
   while he is already watching the screen.
2. **Roster from the log.** Count who actually entered the area, cap the roster at 5.
   More forgiving of a buyer who never accepts, but it needs a second sender thread to
   keep working while the spam cycle is stopped, and it keeps inviting into a run he has
   already started. Not chosen.
3. **Auto-start the spam cycle when invites are on.** Rejected outright: he silences the
   spam deliberately during a run, and the program must not undo that.

The owner's choice also dissolves the hardest engineering question. Because invites live
and die with the spam cycle, there is exactly one sender thread, exactly as today.

## Design decisions the builder did not get to make

These were settled during design review and are not open:

- The roster counts **only people we invited ourselves**, never every player who walks
  into the area; otherwise a passer-by in town fills a slot and the bot goes quiet.
- The slot count is configurable, default 5. The "never above 5" test covers the default.
- A restart is a clean slate: the watcher seeks to the end of the log, and no queue or
  roster is persisted.
- The same person may be invited again on a fresh whisper once he is out of the roster,
  but no more than twice in a row; after that he is parked in the "needs an answer" list.
- The classifier never writes chat text. It returns a label and, for questions, a topic;
  the app sends the owner's own pre-written answer for that topic, or stays silent.

## The design

### Reading the log

A background watcher opens the file shared, seeks to its **end** on start (so history is
never replayed), and polls for growth every 300 ms, reading only the new tail. It
re-seeks to 0 if the file shrinks, which is how the game rotates it. Partial trailing
lines are held until their newline arrives. Only three line shapes matter:

- `@From <name>: <text>` - a request.
- `: <name> has joined the area.` / `has left the area.` - roster changes.
- `Generating level 80 area "Sanctum_4_Foyer_N"` - his own run change, resets the roster.

### Deciding

In order, a whisper is skipped when the sender is on the ignore list, is already in the
roster, already holds a live reservation, or the text is pure thanks (`спс`, `спасибо`,
`ty`, `гг`). Otherwise it is a request. A request whose text carries no buying signal
but does carry a question mark is additionally flagged "needs an answer" - it is still
invited, because the measurements show those people do come.

The signal list is editable in the UI and ships seeded with the phrases measured above.
The ignore list ships empty.

### Classifying, with a small model

Each new whisper is sent to the owner's own LLM gateway (`api.aikeysforyou.com`, an
OpenAI-shaped `/v1/chat/completions`) and comes back as exactly one label: `BUY`,
`QUESTION`, `HAGGLE`, `THANKS` or `JUNK`. The system prompt carries the thirty real
example messages measured from the sample; this is not decoration, it is the whole
difference between working and not:

| prompt | model | correct |
|---|---|---|
| labels only | `deepseek-v4.1-flash-1214` | 21/37 |
| with the 30 examples | `deepseek-v4.1-flash-1214` | **35/37**, median 1.3 s |
| with the 30 examples | `deepseek-v4-pro-0813` | 35/37, median 1.7 s |

Without the examples the model fails on the *most common* messages of all - `++`, `го`,
`пати` - because it does not know the slang. With them, the cheap flash model matches
the expensive one, so flash is the default. Both remaining misses land in a
"do not invite" bucket either way.

`max_tokens` is 4 and the reply is matched against the five labels; anything else, a
timeout, or an HTTP error falls back to the word list, so the gateway going down
degrades the feature instead of stopping it. A whisper carrying instructions aimed at
the model itself is labelled `JUNK` - and even if it were not, the label-only contract
means no attacker-authored text can ever reach the game.

`BUY` is invited. `QUESTION` is answered, see below. `HAGGLE`, `THANKS` and `JUNK` get
no reply at all - haggling is the owner's money to argue about, not the program's.

### Answering questions

One canned reply per label is too coarse: `QUESTION` covers the level requirement, the
number of points, the price, the start time and the scam policy. So the classifier
returns a **topic**, and each topic carries text the owner wrote himself. The shipped
topics are the ones actually observed in the sample, with short default answers,
because short is how he answers by hand (`да`, `сразу после открытия`, `прям щас`):

| topic | observed questions | default answer |
|---|---|---|
| `LEVEL` | `44 уровнем можно идти?`, `на 21 лвл можно?` | `да, с любого уровня` |
| `POINTS` | `это же 3 вознесение получится?` | `4-е, все 8 очков` |
| `WHEN` | `через сколько будет?` | `прям щас` |
| `PRICE` | `не понимаю ты пройдешь испытание за 3 дивана ?` | `3 див, оплата после босса` |
| `REQS` | hp / gear requirements | `требований нет` |
| `TERMS` | `что значит скам гильд репорт?` | `кинешь - репорт всей гильдией` |

A question that fits no topic returns `OTHER`. The program then **says nothing** and
lists the raw whisper for the owner, next to a button that turns that real question into
a new topic for him to write an answer for. The topic list therefore grows out of real
traffic, but **every word that reaches the game chat was typed by the owner**. The model
is never asked to compose a reply, only to pick a topic - a model that invents free text
is a model a buyer can talk into promising a free carry.

Answer language is decided by the message, not by the model: any Cyrillic letter in the
whisper selects the Russian text, otherwise the English one. Deterministic and free.

**A question is answered but not invited.** Earlier in this design it was invited, on the
measurement that 4 of 4 question-askers eventually joined. The owner's choice to cap on
*invites sent* rather than arrivals reverses that: with only five invites to spend, one
must not go to somebody still deciding. The log shows the intended flow - he answers,
the buyer replies `тогда +`, and that `+` is what triggers the invite. Answering is how
a question becomes a request, not a courtesy.

Two safeguards: the same topic is answered to the same person only once, and no more
than three auto-answers go out per minute, so nobody can make the program type without
stopping.

**The API key is a plain config field, not a compile-time constant.** The owner has
chosen to ship his key inside the archive he gives his friend; it is his key and his
balance, and he was told once that it cannot be revoked per-recipient. Keeping it in
config means he can replace it in one line without a rebuild. It must never be written
into the repository or into `README`-style files.

### Inviting

Requests enter a FIFO queue. While fewer than 5 invites have gone out this round, the
head of the queue is handed to the existing sender as a single chat line, `/invite
<name>`, built directly rather than through `Expand()`, so a buyer's name can never be
substituted into a placeholder. On the fifth invite the spam cycle stops itself and says
so; the counter resets when he presses Start again.

Arrivals are still read from the log, but only to show him the truth next to the
counter - "invited 5, arrived 4" - never to gate anything.

### What the owner sees

A new tab: the queue, the current roster with its 5 slots, the live reservations with
their countdown, the whispers flagged as needing an answer, and a log of what was
invited and when. An on/off switch for the watcher, the two editable lists, the game
path, and the slot count, all saved in profiles.

## Left to the builder

- Whether the watcher is a `System.Threading.Timer` or its own loop thread (it blocks
  on file reads, so a loop thread is the safer default).
- Exact tab layout within the existing shadcn controls.
- Where to put the game-path auto-detection (Steam library scan vs. a plain text box
  with a browse button); both are acceptable, the box is the floor.
- Field names in `Settings`, as long as old profiles still load.

## Plumbing the builder must not miss

The existing UI is hand-wired and will punish a new tab that ignores it:

- `ShadTabs` is built from a literal three-label list (`src/Program.cs:549`) and pages
  toggle by index (`src/Program.cs:609`); each tab has its own hardcoded height
  (`src/Program.cs:431`).
- `LayoutPages` (`src/Program.cs:1378`) and `ApplyLock` (`src/Program.cs:1608`) enumerate
  exactly those three panels.
- `ToggleTheme` rebuilds the whole form from `CaptureSettings` (`src/Program.cs:1310`),
  so **any new control whose value is not captured there is silently lost on a theme
  switch** - the same class of bug as the macro text box that wrote to a dead field.
- `README.md` still describes the old PowerShell script and needs the C# build command.
- The log file is held open by the game: `FileShare.ReadWrite | FileShare.Delete`.
- The roster is a set, not a list: the sample has `lowuszka has joined the area` twice
  with no `left` between them.
- The join pattern must be anchored on `has joined the area.`, or it also matches
  `: You have joined trade chat channel 10 Русский.`; `You` must never enter the roster.
- Whispers can carry a guild tag (`@From <TAG> Name: text`); strip it and keep the name.
- A `/invite` that fails - not the leader, party full, already invited - produces no log
  line at all. Nothing can detect it; the arrival counter is the only hint.
- A `***** LOG FILE OPENING *****` line mid-session means the game restarted: treat it
  like a shrink and re-seek.

## Verification

Tests must not need the game. Replay `samples/seller-hansken.txt` through the parser and
the decision engine and assert against the facts above: 67 distinct senders, the 5 junk
messages skipped, cohorts never above 5, and the queue draining in order as slots free.
A growth test writes lines to a temp file while the watcher runs and asserts it sees only
the new ones. The keyboard path is covered by the existing send tests. `samples/` is
git-ignored, so a test that cannot find the fixture must **skip, not fail**. The
classifier is tested against a recorded set of labels, never against the live gateway.
