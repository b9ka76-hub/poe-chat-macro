# Journal and telemetry — design

**Date:** 2026-12-22
**Owner's ask:** full local logging of what the program sees and decides, a
day summary pushed to his own Telegram bot, and a button that uploads the raw
log to that bot as a file he can forward on.

## Intent and why

When something goes wrong the owner reports it from memory or by screenshot,
and every diagnosis this month cost a round trip of screenshots before the
mechanism was visible. A journal that records what the chat said, what the
classifier decided and why, what the engine did, and what the screen read turns
those round trips into one file. The day summary is the same evidence as
numbers: it is what tells us the program is drifting before he notices.

## Goals

- One line per event, in one file per day, covering: chat lines seen, the
  verdict and the rule behind it, answers sent, invites sent and refused,
  party counts from the log and from the screen, Telegram traffic, cycle
  start/stop, and every caught exception.
- A day summary of counts only — no nicknames, no message text — sent once
  per day to his bot.
- A button that sends today's journal to his bot as a document.
- The program never dies or stalls because logging failed.

## Non-goals

- Uploading anything to GitHub. The journal holds other players' nicknames
  and messages, and any uploader would need a write token inside a program
  that ships in a public repository. Ruled out on both counts; the owner
  agreed.
- A log viewer in the UI, and any picture of the whole screen. The decision feed on Basic already covers watching
  live; the journal is for after the fact.
- Rotation, compression, or a size budget beyond a refusal to upload an
  oversized file.

## Anti-goals

- A second source of truth for the counts. The summary is computed by reading
  the day's journal, never by maintaining counters alongside it.
- Logging on the UI thread, or any journal call that can throw into the
  watcher.

## Constraints

- C# 5 / .NET Framework 4.x, in-box `csc.exe`, no third-party libraries, no
  async/await, no interpolated strings.
- `DataContractJsonSerializer` does not run field initialisers: every new
  setting must read correctly as its zero value out of an old profile, so
  "off" must be `false`/`0`/`""`.
- `logs/` is git-ignored and goes into no release archive. It stays that way.
- Nothing in the journal, the summary, or any committed file may contain the
  gateway key or the bot token.

## Approaches considered

1. **Counters in memory, written to settings.** Rejected: a second source of
   truth that disagrees with the file after any crash, and it grows the
   settings file with data that is not settings.
2. **A structured format (JSON lines or CSV) for machine reading.** Rejected
   for now: the owner reads this file himself and forwards it as-is, and a
   fixed-column text line is both readable and parseable. If a tool ever needs
   it, the parser is already the summary's parser.
3. **Chosen: one plain-text line per event, and the summary derived by
   reading the day's file back.** One source of truth, the summary is a pure
   function of the file, and the whole thing is testable without a window.

## How it works

### The file

`logs/journal-YYYY-MM-DD.txt`, beside the exe, next to the existing
`decisions-*.txt`. UTF-8 without BOM, CRLF, appended under one lock, best
effort: a failure returns false and is never raised.

Line shape, fixed columns so both a person and the parser can read it:

    HH:mm:ss.f KIND    | detail

`KIND` is one of: `APP`, `CYCLE`, `CHAT`, `DECIDE`, `SAY`, `INVITE`, `PARTY`,
`SCREEN`, `CALIB`, `SHOT`, `TG`, `ERROR`. The detail is free text written by
the call site.

### The eyes: calibration and screen reading

The two things that lied to the owner this month were the calibration and the
party count read off the screen, and both are invisible after the fact. They
get the most detail of anything here:

- `CALIB` carries the whole of `PartyPanel.Describe` — the same diagnostic
  string the Калибровать button already prints — plus the result the
  calibration settled on, or the reason it refused.
- `SCREEN` carries each reading: the row, the pitch, the count it read, how
  old the reading was, and whether `ScreenFresh` accepted it. When the
  reading disagrees with the arrival count the line says so, because that
  disagreement is the bug class the owner reported twice.

### The summary

`Journal.Summarize(lines)` counts the kinds and the shapes inside them and
returns the owner's Russian text: whispers seen, by verdict; answers by
gateway versus word list, and the average seconds; invites sent and refused;
parties filled and the average fill time; how often the screen disagreed with
the arrival count; Telegram failures; errors. Names and message text are
never carried into it.

Sent once per day, silently. `TgSummaryDay` stores the last day whose summary
went out. On a tick with the feature on: if it is empty, it is set to today
and nothing is sent — a day already half over produces a misleading first
message. Otherwise, if it names a day before today, that day's file is
summarised, sent, and the field moves to today.

### The pictures

A number in a log cannot settle whether the panel was read correctly; the
strip itself can. So the band the reader captured — a 160-pixel-wide
greyscale strip, not the screen — is written to `logs/shots/` as a PNG, named
after the moment it was taken, and a `SHOT` line in the journal names the file
and says why it was kept.

It is kept on two occasions only: every press of Калибровать, and a screen
reading that disagrees with the arrival count, capped at 20 a day so a bad
evening cannot fill his disk. The cap is logged when it bites — a silent cap
reads as "nothing went wrong".

The strip is a slice of the game's own party panel and carries no personal
data, but it is still a picture of his screen: `logs/` stays git-ignored and
the pictures go nowhere but his own bot chat, like the journal.

### The upload

`Tg.SendDocument` posts `multipart/form-data` to the bot's `sendDocument`,
built by hand like the rest of this file. The button sends today's journal,
then, if the day kept any pictures, zips `logs/shots/` for that day into one
archive and sends that too, so the owner forwards two files rather than
twenty. Both refuse above 45 MB with a plain message. The whole thing runs off
the UI thread with its result posted back through `BeginInvoke`.

### What the owner sees

On Advanced, inside the existing TELEGRAM section: a checkbox «Сводка за день
в телеграм» and a button «Выгрузить лог». The help badge beside them says what
the file contains — other players' nicknames and their messages — and that it
goes only to his own bot chat.

## Left to the builder

- The exact wording of each journal detail, within the kinds above.
- Where in `Program.cs` each call site sits, as long as none runs on the UI
  thread and none can throw into the watcher.
