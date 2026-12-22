# Journal and telemetry — implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: use superpowers:subagent-driven-development
> or superpowers:executing-plans to implement this plan task-by-task.

**Goal:** record everything the program sees and decides into a per-day local
file, push a numbers-only day summary to the owner's Telegram bot, and upload
the raw journal (plus kept pictures) to that bot on a button press.

**Architecture:** one new file, `src/Journal.cs`, holding the appender, the
line format, the picture folder, and the summary parser. `src/Telegram.cs`
gains a `sendDocument` call. `src/Program.cs` gains the call sites, two
settings, a checkbox, and a button. The summary is derived by reading the
day's journal back, so there is no second source of truth.

**Spec:** `docs/superpowers/specs/2026-12-22-journal-and-telemetry-design.md`

## Global Constraints

- C# 5 / .NET Framework 4.x, in-box csc.exe, no third-party libraries, no
  async/await, no interpolated strings, no `nameof`.
- Source files are UTF-8 **with BOM**; every file here is **CRLF**.
- `DataContractJsonSerializer` does not run field initialisers: a new setting
  must read correctly as `false`/`0`/`""` out of an old profile, so "off" is
  its zero value.
- Nothing may throw out of a journal call. Every public entry point returns
  false on failure and swallows the exception, like `DecisionLog.Append`.
- Nothing may touch WinForms off the UI thread: post results back with
  `BeginInvoke`, the way `PostResume` does.
- `logs/` stays git-ignored and out of every release archive. No nickname,
  message text, gateway key, or bot token may reach a committed file.
- Build: the `csc` line in `tests/run-tests.cmd`; any new source file must be
  registered there (both suites) and new tests in `tests/TestMain.cs`.
- Suite: `powershell -NoProfile -Command "& cmd.exe /c '<repo>\tests\run-tests.cmd'"`.
  Never `cmd /c` from the Bash tool — it hangs.

## Review Focus

- A journal written while the folder is read-only or the disk is full: the
  round must continue, with no dialog and no stalled watcher.
- Two threads appending in the same millisecond: both lines must survive, as
  `DecisionLog.Append` already guarantees with its lock.
- A summary asked for a day whose file does not exist, is empty, or holds
  lines from an older format: it must produce a message, not an exception.
- A day that rolls over at midnight mid-round: the summary must go out once,
  for the finished day, and the journal must continue into the new file.
- An upload when the token is empty, the chat is unknown, or Telegram answers
  an error: the owner must be told which of those it was, in his own language.

---

### Task 1: the journal file

**Files:**
- Create: `src/Journal.cs`
- Create: `tests/JournalTests.cs`
- Modify: `tests/run-tests.cmd`, `tests/TestMain.cs`

**Interfaces:**
- Produces: `internal static class Journal` with
  `string FileFor(string dir, DateTime when)`,
  `string ShotDir(string dir)`,
  `string Line(DateTime when, string kind, string detail)`,
  `bool Append(string dir, DateTime when, string kind, string detail)`,
  and the kind constants `App, Cycle, Chat, Decide, Say, Invite, Party,
  Screen, Calib, Shot, Tg, Error` as `public const string`.

- [ ] **Step 1: write the failing tests** in `tests/JournalTests.cs` —
  `Line` pads the kind to a fixed width and renders
  `"HH:mm:ss.f KIND    | detail"`; a null or empty detail still produces a
  well-formed line; `FileFor` names `journal-2026-12-22.txt`; `Append` into a
  fresh temp folder creates the folder and the file and returns true; `Append`
  into a path that cannot be created returns false and does not throw; two
  hundred appends from four threads leave two hundred lines.
- [ ] **Step 2: run the suite and watch them fail** for the right reason
  (`Journal` does not exist).
- [ ] **Step 3: implement `src/Journal.cs`.** Model the appender on
  `src/DecisionLog.cs:218-252` — same lock, same `UTF8Encoding(false)`, same
  best-effort contract. Kind column width is the longest kind plus one.
- [ ] **Step 4: register** the new source in both `csc` lines of
  `tests/run-tests.cmd`, the test file in the invite-suite line, and
  `JournalTests.RunAll()` in `tests/TestMain.cs`.
- [ ] **Step 5: run the suite** — expect ALL TESTS PASSED, exit 0.
- [ ] **Step 6: commit** `feat(journal): one line per event, one file per day`.

---

### Task 2: the day summary

**Files:**
- Modify: `src/Journal.cs`
- Modify: `tests/JournalTests.cs`

**Interfaces:**
- Consumes: Task 1's kinds and line format.
- Produces: `string Summarize(string[] lines)` and
  `string DueDay(string stored, DateTime todayLocal)` — returns the day whose
  summary is owed, or `""` when none is.

- [ ] **Step 1: write the failing tests.** `Summarize` over a handmade set of
  lines reports the whisper count, the count per verdict, gateway versus word
  list with the average seconds, invites sent and refused, parties filled with
  the average fill time, screen-versus-arrivals disagreements, Telegram
  failures and errors. `Summarize(new string[0])` returns a message saying the
  day was quiet, not an exception. `Summarize` over lines in an unknown shape
  does not throw. No nickname present in the input appears in the output —
  assert that with a line carrying a distinctive name.
  `DueDay("", today)` is `""`; `DueDay("2026-12-21", 2026-12-22)` is
  `"2026-12-21"`; `DueDay("2026-12-22", 2026-12-22)` is `""`; a stored value
  that is not a date is `""`.
- [ ] **Step 2: run the suite and watch them fail.**
- [ ] **Step 3: implement both** in `src/Journal.cs`. The summary's text is
  Russian, counts only; it must name every number the spec lists even when
  that number is zero, because a missing line reads as a missing feature.
- [ ] **Step 4: run the suite** — ALL TESTS PASSED.
- [ ] **Step 5: commit** `feat(journal): the day in numbers, read back off the file`.

---

### Task 3: uploading to the bot

**Files:**
- Modify: `src/Telegram.cs`
- Modify: `src/Journal.cs` (the zip helper)
- Modify: `tests/TelegramTests.cs`, `tests/JournalTests.cs`

**Interfaces:**
- Produces: `Tg.DocumentUrl(string token)`;
  `byte[] Tg.DocumentBody(string chat, string fileName, byte[] file, string caption, string boundary)`;
  `bool Tg.SendDocument(string token, string chat, string path, string caption, int timeoutMs, out string error)`;
  `Journal.MaxUploadBytes` (47185920);
  `string Journal.ZipShots(string dir, DateTime day, out string error)` — the
  archive's path, or `""` when the day kept no pictures.

- [ ] **Step 1: write the failing tests.** `DocumentBody` opens and closes with
  the boundary, carries `chat_id`, carries the file under the field name
  `document` with its filename, and ends with the closing delimiter; a null
  caption omits the caption part rather than sending an empty one.
  `SendDocument` with an empty token reports «не заполнен токен бота», with an
  empty chat reports the «Найти мой чат» message, and with a path that does not
  exist reports that there is nothing to send — each without a socket.
  `SendDocument` over a file larger than `MaxUploadBytes` refuses with a
  message naming the size. `ZipShots` on a day with no pictures returns `""`
  with no error; on a day with two returns an archive holding both.
- [ ] **Step 2: run the suite and watch them fail.**
- [ ] **Step 3: implement.** The multipart body is built by hand into a
  `MemoryStream`, like the rest of `Telegram.cs`; reuse `Ok`/`Description` for
  the answer and keep the existing error vocabulary word for word. The zip uses
  `System.IO.Compression.ZipFile`, already referenced in the build.
- [ ] **Step 4: run the suite** — ALL TESTS PASSED.
- [ ] **Step 5: commit** `feat(telegram): send a file, not just a line`.

---

### Task 4: the call sites and the pictures

**Files:**
- Modify: `src/Program.cs`
- Modify: `tests/WiringTests.cs`

**Interfaces:**
- Consumes: Task 1's `Journal.Append` and kinds, Task 3's `ZipShots`.
- Produces: `MainForm.JournalDir`, and `bool KeepShot(string why)` returning
  whether the picture was kept.

- [ ] **Step 1: write the failing tests** in `tests/WiringTests.cs`: the cap
  keeps the first twenty pictures of a day and refuses the twenty-first,
  reporting the refusal rather than failing silently; the counter resets on a
  new day.
- [ ] **Step 2: run the suite and watch them fail.**
- [ ] **Step 3: add the call sites.** `APP` on start and exit with the version;
  `CYCLE` on start, stop and resume with the reason; `CHAT` for every parsed
  whisper with the sender and the text; `DECIDE` next to the existing
  `decisions.Add` calls (`src/Program.cs:3086` and `:3103`) with the verdict,
  the matched rule, gateway-or-word-list and the seconds; `SAY` and `INVITE`
  from `ApplyInviteAction`; `PARTY` on every arrival and departure with both
  counts; `SCREEN` on every reading with row, pitch, count, age and whether
  `ScreenFresh` accepted it, saying so when it disagrees with the arrivals;
  `CALIB` in `CalibratePanel` with the whole of `PartyPanel.Describe` and the
  outcome; `TG` on every send, edit and delete with the outcome; `ERROR` in
  every existing catch that currently swallows.
- [ ] **Step 4: keep the pictures.** Write the captured band to
  `Journal.ShotDir` as a PNG on every Калибровать press and on a screen
  reading that disagrees with the arrivals, capped at twenty a day, with a
  `SHOT` line naming the file and the reason — and a line when the cap bites.
- [ ] **Step 5: run the suite** — ALL TESTS PASSED.
- [ ] **Step 6: build the exe** with the project's `csc` line and confirm it
  compiles.
- [ ] **Step 7: commit** `feat(journal): the program says what it saw and what it did`.

---

### Task 5: the owner's two controls

**Files:**
- Modify: `src/Program.cs`
- Modify: `src/Telegram.cs` (the `Howto` text)
- Modify: `READ-ME-FIRST.txt`
- Modify: `tests/TelegramTests.cs`

**Interfaces:**
- Consumes: Tasks 2 and 3.
- Produces: settings `[DataMember] public bool TgDaily;` and
  `[DataMember] public string TgSummaryDay = "";` — both off at their zero
  value.

- [ ] **Step 1: write the failing test:** the existing `Howto` test holds the
  memo to naming every step; extend it to require the summary and the upload.
- [ ] **Step 2: run the suite and watch it fail.**
- [ ] **Step 3: add the controls** to the TELEGRAM section on Advanced,
  following `docs/FRONTEND.md`: a checkbox «Сводка за день в телеграм» and a
  button «Выгрузить лог», with a help badge saying the file holds other
  players' nicknames and messages and goes only to his own bot chat.
- [ ] **Step 4: wire the button:** read today's journal, send it, then send
  the day's pictures as one archive if there are any — all on a background
  thread, every outcome reported through `BeginInvoke` into the status line.
- [ ] **Step 5: wire the summary:** on the watcher tick, when `TgOn` and
  `TgDaily`, ask `Journal.DueDay`; when it names a day, summarise that day's
  file, send it silently, and store today.
- [ ] **Step 6: update the memo and the guide** — `Tg.Howto` and
  `READ-ME-FIRST.txt` both gain a section on the journal, the summary, and the
  upload, in the owner's Russian.
- [ ] **Step 7: run the suite** — ALL TESTS PASSED — and build the exe.
- [ ] **Step 8: commit** `feat(ui): a checkbox for the day's numbers, a button for the log`.
