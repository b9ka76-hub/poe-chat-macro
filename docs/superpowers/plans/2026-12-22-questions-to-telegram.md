# Questions to Telegram — implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: use superpowers:subagent-driven-development
> or superpowers:executing-plans to implement this plan task-by-task.

**Goal:** a whisper classified as a question with no auto-answer arrives on the
owner's phone as one Telegram message with three buttons — answer and invite,
invite, ignore — and leaves the chat as soon as it is handled or after five
minutes.

**Architecture:** a new `src/Questions.cs` holds the pending questions, the
callback encoding and every timing rule as pure, testable logic. `src/Telegram.cs`
gains the inline keyboard, the callback acknowledgement, and an offset-keeping
`getUpdates`. `src/Program.cs` runs one poller thread — the single owner of
getUpdates — and turns a press into the existing say-and-invite path.

**Spec:** `docs/superpowers/specs/2026-12-20-questions-to-telegram-design.md`

## Global Constraints

- C# 5 / .NET Framework 4.x, in-box csc.exe, no third-party libraries, no
  async/await, no interpolated strings, no `nameof`.
- UTF-8 **with BOM**, **CRLF**, in every source and test file.
- `DataContractJsonSerializer` does not run field initialisers: a new setting
  must read as `false`/`0`/`""` out of an old profile, so the feature is off
  until he switches it on.
- **One getUpdates in flight, ever.** See the design's decision of 2026-12-22.
  The poller owns it, keeps the offset, and no other code may call it while the
  poller runs.
- Every button press must be acknowledged with `answerCallbackQuery`, or the
  phone spins on that button for ever.
- Nothing may touch a control or the clipboard off the UI thread; nothing may
  throw into the watcher or the poller.
- The bot token and the gateway key never reach a committed file, the journal,
  or a Telegram message.
- Build and suite: the `csc` lines in `tests/run-tests.cmd`. Run the suite with
  `powershell -NoProfile -Command "& cmd.exe /c '<repo>\tests\run-tests.cmd'"` —
  never `cmd /c` from the Bash tool, it hangs.

## Review Focus

- The same press delivered twice by Telegram, or a press on a message whose
  question was already handled: the player must not be invited twice.
- A press that arrives after the party filled: the design says answer «пати уже
  полная» instead of inviting a sixth.
- An answer typed when the game window is gone: the owner is told in the chat,
  and the invite is left undone rather than faked.
- A delete that fails because the message is older than the 48 hours a bot may
  reach back: reported, not swallowed.
- Two questions pending at once, and a typed reply arriving for the newer: the
  reply must reach the question he pressed, not the oldest one.

---

### Task 1: the pending questions

**Files:**
- Create: `src/Questions.cs`, `tests/QuestionsTests.cs`
- Modify: `tests/run-tests.cmd`, `tests/TestMain.cs`

**Interfaces:**
- Produces: `internal sealed class Questions` holding `Pending` records of
  `{ string Id, Name, Text; DateTime AskedAt; bool Waiting; DateTime WaitingSince; int MessageId; }`
  with `string Add(string name, string text, DateTime now)` returning the id;
  `Pending Find(string id)`; `bool Remove(string id)`;
  `Pending[] Expired(DateTime now)`; `Pending WaitingOne()`;
  `void BeginWaiting(string id, DateTime now)`;
  plus `const double LifeSeconds = 300.0` and the callback encoding
  `string CallbackFor(string id, char action)` / `bool ParseCallback(string data, out string id, out char action)`
  with the actions `a` answer-and-invite, `i` invite, `x` ignore.

- [ ] **Step 1: write the failing tests.** Ids are unique and short enough for
  Telegram's 64-byte callback limit; `Expired` returns a question five minutes
  old and not one at four; **a question whose `Waiting` is set is counted from
  `WaitingSince`, not from `AskedAt`** — the design's rule that the message must
  not vanish under his thumb; `WaitingOne` returns the question he pressed when
  two are pending; `ParseCallback` round-trips every action and refuses
  malformed data without throwing; `Remove` of an unknown id returns false.
- [ ] **Step 2: run the suite and watch them fail.**
- [ ] **Step 3: implement `src/Questions.cs`.** All state behind one lock: the
  poller thread and the watcher both reach it.
- [ ] **Step 4: register** the source in both `csc` lines, the test file in the
  invite-suite line, and `QuestionsTests.RunAll()` in `tests/TestMain.cs`.
- [ ] **Step 5: run the suite** — ALL TESTS PASSED.
- [ ] **Step 6: commit** `feat(questions): the pending list and its clock`.

---

### Task 2: the Telegram side

**Files:**
- Modify: `src/Telegram.cs`, `tests/TelegramTests.cs`

**Interfaces:**
- Produces: `string Tg.Keyboard(string idA, string idI, string idX)` — the
  `reply_markup` JSON for the three buttons, two on the first row and the third
  below; `Tg.SendWithKeyboard(token, chat, text, keyboard, timeoutMs, out messageId, out error)`;
  `Tg.AnswerCallback(token, callbackId, text, timeoutMs, out error)`;
  `Tg.EditMarkup(token, chat, messageId, keyboard, timeoutMs, out error)`;
  `Tg.Poll(token, long offset, timeoutMs, out string raw, out error)` and the
  pure parser `TgUpdate[] Tg.ParseUpdates(string json, out long nextOffset)`,
  where `TgUpdate` carries `{ long UpdateId; string CallbackId, Data, Text, ChatId; }`.

- [ ] **Step 1: write the failing tests** against hand-written Telegram JSON:
  a callback_query update yields its id and data; a plain message update yields
  its text; a mixed batch yields both in order; `nextOffset` is the highest
  update id plus one; an empty `result` leaves the offset unchanged; malformed
  JSON returns an empty array and does not throw. `Keyboard` puts two buttons on
  the first row and one on the second, and its captions are «Ответить и
  позвать», «Позвать», «Игнор» exactly.
- [ ] **Step 2: run the suite and watch them fail.**
- [ ] **Step 3: implement**, matching the file's existing hand-rolled scanning
  and its Russian error vocabulary word for word.
- [ ] **Step 4: run the suite** — ALL TESTS PASSED.
- [ ] **Step 5: commit** `feat(telegram): buttons, presses and an offset`.

---

### Task 3: the poller and the wiring

**Files:**
- Modify: `src/Program.cs`
- Modify: `tests/WiringTests.cs`

**Interfaces:**
- Consumes: Tasks 1 and 2.
- Produces: settings `[DataMember] public bool TgQuestions;`, the poller thread,
  and the handling of each action.

- [ ] **Step 1: write the failing tests:** a press handled twice invites once;
  a press when the party is full answers «пати уже полная» and invites nobody;
  the expiry sweep deletes a five-minute-old question and leaves a waiting one.
- [ ] **Step 2: run the suite and watch them fail.**
- [ ] **Step 3: send the question.** Where the decision today ends in «нужен
  ответ», add it to `Questions` and send the message with the keyboard — only
  when `TgOn`, `TgQuestions`, and the macro is running, per the design's gate.
  Journal it as `TG`.
- [ ] **Step 4: run the poller.** One thread, the only caller of getUpdates,
  started and stopped with the macro, keeping the offset. Every press is
  acknowledged **first**, then acted on. `Позвать` re-checks the party at the
  moment of the press. `Ответить и позвать` replaces the buttons with a waiting
  line and takes his next plain message as the answer. The say and the invite go
  through the existing `ApplyInviteAction` path so slots, the ignore list and a
  full party still apply. If the game window is gone, say so in the chat and
  leave the invite undone.
- [ ] **Step 5: sweep.** On the existing timer, delete every expired question's
  message; a delete that fails because the message is too old is reported in the
  journal, not swallowed.
- [ ] **Step 6: the control.** A checkbox «Questions to Telegram» in the
  TELEGRAM section, following `docs/FRONTEND.md`, off at its zero value, with a
  help badge in Russian saying what arrives and that the macro must be running.
- [ ] **Step 7: run the suite**, then build to a scratch path — never the repo
  root exe.
- [ ] **Step 8: commit** `feat(questions): the phone asks, the macro answers`.
