# Auto-invite Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Read the game's own chat log, classify incoming whispers, auto-invite up to five buyers per round and auto-answer their questions with the owner's own text, all while the existing spam cycle keeps running.

**Test harness:** `tests/run-tests.cmd` already builds and runs both suites and needs no change. Each suite is `internal static class <Name>Tests` in namespace `PoeChatMacro` with `public static void RunAll()`, using `TestKit.Eq/Ok/Check/Skip/Suite`; `tests/TestMain.cs` calls them in order and sums `TestKit.Fails`.

**Architecture:** Three new leaf files with no WinForms dependency - a tail reader, a classifier, an engine - plus wiring in `Program.cs`. The engine is a pure state machine: it takes parsed lines and returns actions (`Invite`, `Say`, `Needs answer`, `Stop cycle`), so every rule in the spec is testable without the game, the network or a window. The existing single sender thread stays the only code that touches the keyboard.

**Tech Stack:** C# 5, .NET Framework 4.x, WinForms, `csc.exe` from `C:\Windows\Microsoft.NET\Framework64\v4.0.30319`, `HttpWebRequest`, `DataContractJsonSerializer`. No NuGet, no third-party libraries.

**Spec:** `docs/superpowers/specs/2026-12-18-auto-invite-design.md`

## Global Constraints

- C# 5 language level only: no `async/await`, no interpolated strings, no expression-bodied members, no `nameof`.
- No third-party libraries. JSON is built by hand and read with `DataContractJsonSerializer`.
- The game holds the log open: open it with `FileShare.ReadWrite | FileShare.Delete`.
- Only the existing sender thread may synthesize keystrokes.
- The classifier returns a label and a topic. It never produces text that reaches the game.
- Party cap is configurable, **default 5**.
- Reservation/arrival display only; the cap counts **invites sent**.
- Auto-answers: one per person per topic, at most **3 per minute**.
- Re-invite the same person at most **twice in a row**.
- Answer language: any Cyrillic letter in the whisper selects the Russian text, else English.
- The API key lives in config, never in the repository or in any committed file.
- `samples/` is git-ignored: a test that cannot find its fixture **skips, it does not fail**.
- The label enum is **`ChatLabel`, not `Label`**: a namespace member named `Label` shadows
  `System.Windows.Forms.Label` for every file in `PoeChatMacro`, and `Program.cs` and
  `Controls.cs` use the bare name about forty times. Task 2 renamed it after a build with
  ~70 errors. Write `ChatLabel.Buy`; the `Label.Buy` in the Task 3 and Task 4 snippets
  below is stale and will not compile.
- Shipped and already green: `ChatLog.Parse`, `LogTail` (Task 1, `ee2190a`) and
  `ChatLabel`, `Topic`, `Verdict`, `Classifier.ByWords`, `Classifier.IsCyrillic`
  (Task 2, `8da3b7c`). Do not re-create them.
- Run the suites from PowerShell - `& cmd.exe /c "<repo>\tests\run-tests.cmd"` - because
  `cmd /c` under the Bash tool opens an interactive banner and hangs.

## Review Focus

Five things the spec implies, that no obvious task would test, and that would bite the owner first:

1. **A partially written log line.** The game flushes mid-line; a reader that parses before the newline invites a truncated name. Expected: the fragment is held until its newline arrives. *Test in Task 1.*
2. **`: You have joined trade chat channel 10 Русский.`** sits one anchor away from the join pattern. Expected: `You` never enters the roster and is never invited. *Test in Task 1.*
3. **The gateway hangs.** A 30 s stall on the cycle thread freezes the spam macro the owner is watching. Expected: the call is time-bounded and a timeout falls back to the word list. *Test in Task 3.*
4. **One person sends `+` twenty times.** Expected: one invite, not twenty, and the extra whispers do not consume the five slots. *Test in Task 4.*
5. **Switching the theme.** `ToggleTheme` rebuilds the form from `CaptureSettings` (`src/Program.cs:1310`), so any new control missing from it loses its value silently - the exact bug that made the macro binds dead. Expected: every new setting survives a capture/restore round-trip. *Test in Task 5.*

---

### Task 1: Chat log tail reader and parser

**Files:**
- Create: `src/ChatLog.cs`
- Create: `tests/ChatLogTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces:
  - `enum ChatKind { None, Whisper, Joined, Left, RunStart, LogReopened }`
  - `struct ChatLine { public ChatKind Kind; public string Name; public string Text; }`
  - `static ChatLine ChatLog.Parse(string line)`
  - `class LogTail { public LogTail(string path); public List<string> ReadNew(); }` - `ReadNew` returns whole lines only, seeks to end on first call, re-seeks to 0 when the file shrank.

- [ ] **Step 1: Write the failing tests** in `tests/ChatLogTests.cs`

```csharp
// Parse
Eq(ChatLog.Parse("2026/12/18 13:05:28 1 x [INFO Client 1] @From Торн: инв").Kind, ChatKind.Whisper);
Eq(ChatLog.Parse("2026/12/18 13:05:28 1 x [INFO Client 1] @From Торн: инв").Name, "Торн");
Eq(ChatLog.Parse("... @From Торн: инв").Text, "инв");
Eq(ChatLog.Parse("... @From <ZOV> Торн: инв").Name, "Торн");          // guild tag stripped
Eq(ChatLog.Parse("... @To Торн: тп").Kind, ChatKind.None);            // outgoing ignored
Eq(ChatLog.Parse("... : Taleron has joined the area.").Name, "Taleron");
Eq(ChatLog.Parse("... : Taleron has left the area.").Kind, ChatKind.Left);
Eq(ChatLog.Parse("... : You have joined trade chat channel 10 Русский.").Kind, ChatKind.None);
Eq(ChatLog.Parse("... : You have joined global chat channel 1 Русский.").Kind, ChatKind.None);
Eq(ChatLog.Parse("... Generating level 80 area \"Sanctum_4_Foyer_3\" with seed 1").Kind, ChatKind.RunStart);
Eq(ChatLog.Parse("2026/12/18 13:03:47 ***** LOG FILE OPENING *****").Kind, ChatKind.LogReopened);
// Tail: history is never replayed, partial lines are held
// write 3 lines, open LogTail -> ReadNew() is empty
// append "a\r\nb\r\nhalf" -> ReadNew() == {a, b}
// append "-line\r\n"      -> ReadNew() == {half-line}
// truncate the file       -> ReadNew() reads from the top again
```

- [ ] **Step 2: Run the tests and watch them fail**

Run: `tests\run-tests.cmd`
Expected: compile error, `ChatLog` does not exist.

- [ ] **Step 3: Implement `ChatLog.Parse` and `LogTail` in `src/ChatLog.cs`**

`Parse` works on the part of the line after `] `, so timestamps and thread ids never matter. The join/left patterns must be anchored on the trailing `has joined the area.` / `has left the area.` and must reject a name of `You`. `LogTail` keeps a `long _pos` and a `string _pending` for the unterminated tail, and opens the file per read with `FileShare.ReadWrite | FileShare.Delete`.

- [ ] **Step 5: Run the tests and watch them pass**

Run: `tests\run-tests.cmd`
Expected: the macro suite still prints `ALL TESTS PASSED` and the new suite prints its own.

- [ ] **Step 6: Commit**

```bash
git add src/ChatLog.cs tests/ChatLogTests.cs
git commit -m "feat(invite): parse and tail the PoE client log"
```

---

### Task 2: Offline classifier (word list)

**Files:**
- Create: `src/Classifier.cs`
- Create: `tests/ClassifierTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces:
  - `enum Label { Buy, Question, Haggle, Thanks, Junk }`
  - `enum Topic { None, Level, Points, When, Price, Reqs, Terms, Other }`
  - `struct Verdict { public Label Label; public Topic Topic; }`
  - `static Verdict Classifier.ByWords(string text)`
  - `static bool Classifier.IsCyrillic(string text)`

- [ ] **Step 1: Write the failing test** - the 37 messages measured in the spec, asserting the labels recorded there

```csharp
// BUY: "+", "++", "+++", "го", "инв", "инвайт", "пати", "я", "ya gotov",
//      "есть место?", "места есть?", "на сехем", "+ на сахем",
//      "сехем еще собираешь?", "хочу купить", "покупаю", "Divine Orb"
// QUESTION: "44 уровнем можно идти?"->Level, "это же 3 вознесение получится?"->Points,
//      "через сколько будет?"->When, "что значит скам гильд репорт?"->Terms
// HAGGLE: "за 2 дивана возьмешь?", "1д 40хаусов"
// THANKS: "спс", "ty", "Спасибо огромное,ты лучший)", "я умер"
// JUNK:  "иди спать сучара", "Exile's Pilfering Ring"
Eq(Classifier.ByWords("+").Label, Label.Buy);
Eq(Classifier.ByWords("44 уровнем можно идти?").Topic, Topic.Level);
Eq(Classifier.IsCyrillic("+ на сахем"), true);
Eq(Classifier.IsCyrillic("ya gotov"), false);
```

- [ ] **Step 2: Run and watch it fail** - Run: `tests\run-tests.cmd`, expected: `Classifier` does not exist.

- [ ] **Step 3: Implement `ByWords` and `IsCyrillic` in `src/Classifier.cs`**

Ordered rules, first match wins: thanks, then junk, then haggle (a price lower than the owner's, or an offer of his own item), then question (a `?` plus a topic keyword), then buy. A bare item link such as `Divine Orb` is `Buy`, because the ad asks buyers to link currency. Anything unmatched is `Junk`, so silence is the default.

- [ ] **Step 4: Run and watch it pass.** Expected: 37/37.

- [ ] **Step 5: Commit**

```bash
git add src/Classifier.cs tests/ClassifierTests.cs
git commit -m "feat(invite): word-list classifier over the measured messages"
```

---

### Task 3: Gateway classifier with fallback

**Files:**
- Modify: `src/Classifier.cs`
- Create: `tests/ModelClassifierTests.cs`

**Interfaces:**
- Consumes: `Label`, `Topic`, `Verdict`, `Classifier.ByWords` (Task 2).
- Produces:
  - `class ModelClassifier { public ModelClassifier(Func<string,string> transport); public Verdict Classify(string text); public string LastError; }`
  - `static string Classifier.BuildPrompt()` - the system prompt, carrying the thirty example messages from the spec.
  - `static Func<string,string> Classifier.HttpTransport(string baseUrl, string key, string model, int timeoutMs)`

- [ ] **Step 1: Write the failing tests** - the transport is a stub, nothing touches the network

```csharp
// a clean label comes through
Eq(new ModelClassifier(delegate(string s){ return "BUY"; }).Classify("++").Label, Label.Buy);
// case and whitespace tolerated
Eq(new ModelClassifier(delegate(string s){ return " question \n"; }).Classify("?").Label, Label.Question);
// garbage, an empty reply and a thrown exception all fall back to the word list
Eq(new ModelClassifier(delegate(string s){ return "I think he wants to buy"; }).Classify("спс").Label, Label.Thanks);
Eq(new ModelClassifier(delegate(string s){ throw new TimeoutException(); }).Classify("+").Label, Label.Buy);
// Review Focus 3: a hang must be bounded, not inherited from the default 100 s
Eq(Classifier.HttpTransport("http://localhost:9", "k", "m", 4000) != null, true);
// the prompt carries the slang the measurement proved is needed
Eq(Classifier.BuildPrompt().Contains("'пати'"), true);
```

- [ ] **Step 2: Run and watch it fail.**

- [ ] **Step 3: Implement `ModelClassifier`, `BuildPrompt` and `HttpTransport` in `src/Classifier.cs`**

`HttpTransport` posts `{"model":...,"temperature":0,"max_tokens":4,"messages":[{system},{user}]}` to `<baseUrl>/v1/chat/completions` with `Authorization: Bearer <key>`, and sets `Timeout` **and** `ReadWriteTimeout` to `timeoutMs` - `HttpWebRequest.Timeout` alone does not bound the read. `Classify` maps the first word of the reply to a label; a question also asks the model for a topic in the same reply, formatted `QUESTION:LEVEL`, and an unknown topic becomes `Topic.Other`. Anything it cannot map, and any exception, returns `ByWords(text)` and records `LastError`.

- [ ] **Step 4: Run and watch it pass.**

- [ ] **Step 5: Commit**

```bash
git add src/Classifier.cs tests/ModelClassifierTests.cs
git commit -m "feat(invite): model classifier with word-list fallback"
```

---

### Task 4: Invite engine

**Files:**
- Create: `src/InviteEngine.cs`
- Create: `tests/EngineTests.cs`

**Interfaces:**
- Consumes: `ChatLine`, `ChatKind` (Task 1); `Verdict`, `Label`, `Topic` (Tasks 2-3).
- Produces:
  - `enum ActionKind { Invite, Say, NeedsAnswer, StopCycle }`
  - `struct InviteAction { public ActionKind Kind; public string Name; public string Text; }`
  - `class InviteEngine` with
    - `public InviteEngine(InviteConfig cfg, Func<string,Verdict> classify)`
    - `public List<InviteAction> Feed(ChatLine line, DateTime now)`
    - `public int InvitesSent; public int Arrived; public List<string> Queue; public List<string> Pending;`
    - `public void NewRound()`
  - `class InviteConfig { public int Slots = 5; public List<string> Ignore; public string[] AnswerRu; public string[] AnswerEn; }` - answers indexed by `Topic`.

**Correction to the reset rule.** `ChatKind.RunStart` fires on *any* `Generating level ...
area` line, town and hideout loads included - the fixture is full of `G2_13`. Resetting
the invite counter there would let a sixth and seventh invite out while he is walking
into the run he just filled. So **`RunStart` must not call `NewRound`.** The counter
resets only when he presses Start, which is what the spec promises; `RunStart` and
`LogReopened` clear the *arrival* tally and the answered-topic memory only.

- [ ] **Step 1: Write the failing tests**

```csharp
// a buy whisper produces one invite, and the name comes from the log
Eq(Feed("@From Taleron: го")[0].Kind, ActionKind.Invite);
Eq(Feed("@From Taleron: го")[0].Name, "Taleron");
// Review Focus 4: twenty '+' from one person is one invite
// feed the same name 20 times -> InvitesSent == 1
// the cap counts invites, and the fifth stops the cycle
// five different names -> 5 invites, the last batch also contains StopCycle
// a sixth name is queued, not invited
Eq(engine.Queue.Count, 1);
// NewRound clears the counter and drains the queue
// arrivals are counted but gate nothing
// Joined("Taleron") after inviting him -> Arrived == 1, InvitesSent unchanged
// Joined("Прохожий") whom we never invited -> Arrived unchanged
// questions are answered, never invited
Eq(Feed("@From Quibbly: 44 уровнем можно идти?")[0].Kind, ActionKind.Say);
Eq(Feed("@From Quibbly: 44 уровнем можно идти?")[0].Text, cfg.AnswerRu[(int)Topic.Level]);
// ... and the same topic is answered to the same person only once
// an English question gets the English answer
// Topic.Other says nothing and asks the owner
Eq(Feed("@From X: а ты не возьмешь меня за ?")[0].Kind, ActionKind.NeedsAnswer);
// at most three answers a minute
// five questions from five people inside one minute -> 3 Say, 2 NeedsAnswer
// thanks, junk and haggle produce nothing at all
Eq(Feed("@From vendrika: спс").Count, 0);
Eq(Feed("@From K: за 2 дивана возьмешь?").Count, 0);
// the ignore list wins over everything
// replaying samples/seller-session.txt never exceeds cfg.Slots invites in a round
// (skip this assertion when the file is absent)
```

- [ ] **Step 2: Run and watch them fail.**

- [ ] **Step 3: Implement `InviteEngine` and `InviteConfig` in `src/InviteEngine.cs`**

`Feed` is a switch over `ChatKind`. State: a set of names already invited this round, a per-name invite count for the two-in-a-row cap, a set of `name|topic` pairs already answered, and a list of answer timestamps for the per-minute limit. `RunStart` and `LogReopened` both call `NewRound`. No clock of its own: `now` always arrives from the caller, so the rate limit is testable.

- [ ] **Step 4: Run and watch them pass.**

- [ ] **Step 5: Commit**

```bash
git add src/InviteEngine.cs tests/EngineTests.cs
git commit -m "feat(invite): queue, slot cap and answer rules"
```

---

### Task 5: Settings, profiles and the sender

**Files:**
- Modify: `src/Program.cs` (`Settings` near `:160-200`, `CaptureSettings` `:2130`, `WorkerLoop` `:1931`, `LaunchWorker` `:1986`)
- Create: `tests/WiringTests.cs`

**Interfaces:**
- Consumes: `InviteEngine`, `InviteConfig`, `InviteAction` (Task 4); `LogTail` (Task 1); `ModelClassifier` (Task 3).
- Produces: `Settings` gains `InviteOn`, `InviteSlots`, `GameLogPath`, `IgnoreList`, `ApiKey`, `ApiModel`, `ApiOn`, `AnswerRu`, `AnswerEn`, `AskPriceDiv` (the asking price, today hardcoded as `Classifier.OwnerPriceDiv = 3.0`, which silently mislabels haggling the day he changes his price - move it to config and pass it in); `MainForm` gains `private void PostChatLine(string line)` which pushes onto the sender's priority inbox.

- [ ] **Step 1: Write the failing tests**

```csharp
// Review Focus 5: every new setting survives the capture/restore round-trip
// that ToggleTheme performs - build the form, set each new control, call
// CaptureSettings by reflection, assert each field came back
// profile JSON keeps the new fields (serialize, deserialize, compare)
// an old profile without the new fields still loads, with the documented defaults
Eq(loaded.InviteSlots, 5);
// the priority inbox is served between steps, never inside a line
// enqueue while a step is mid-flight -> the invite lands after the current line
```

- [ ] **Step 2: Run and watch them fail.**

- [ ] **Step 3: Add the fields and the inbox**

Every new control's value must be read in `CaptureSettings`; nothing else keeps it alive across a theme switch. The inbox is a `Queue<string>` guarded by a lock, drained by `WorkerLoop` **after** a line is sent and before the next step begins. `ActionKind.StopCycle` calls the existing `PostStop` with the reason `Party full - 5 invited.`

- [ ] **Step 4: Run and watch them pass.**

- [ ] **Step 5: Commit**

```bash
git add src/Program.cs tests/WiringTests.cs
git commit -m "feat(invite): settings, profiles and the priority send inbox"
```

---

### Task 6: The Invites tab

**Files:**
- Modify: `src/Program.cs` (`ShadTabs` list `:549`, page switch `:609`, tab heights `:431`, `LayoutPages` `:1378`, `ApplyLock` `:1608`)
- Modify: `README.md`

**Interfaces:**
- Consumes: everything above.
- Produces: no new public surface; the watcher thread calls `PostChatLine` and updates the tab through `BeginInvoke`.

- [ ] **Step 1: Add `Invites` to the tab list, its page, its height, and to both `LayoutPages` and `ApplyLock`**

All five sites are hardcoded lists; missing one leaves a page that never lays out or never locks.

- [ ] **Step 2: Build the page** - the on/off switch, the log path with a Browse button, the slot count, the ignore list, the six answer fields in RU and EN, the API key, model and on/off, and three read-only panes: the queue, the counters (`invited N, arrived M`), and the whispers needing an answer with a `Make a topic` button beside the list.

- [ ] **Step 3: Start the watcher thread** when the switch is on: poll `LogTail.ReadNew()` every 300 ms, parse, feed the engine, turn each action into `PostChatLine` or a UI update. The thread must never touch a control except through `BeginInvoke`, and must stop with F9 and with the form.

- [ ] **Step 4: Verify by running the app** - with the game closed, point the path at `samples/seller-session.txt`, copy the file and append the last hour of its whispers to the copy, and confirm the tab fills in, the counter stops at five and the cycle stops itself.

- [ ] **Step 5: Update `README.md`** - it still documents the retired PowerShell script; replace that with the `csc.exe` build line, `tests\run-tests.cmd`, and a note that the API key lives in config and is never committed.

- [ ] **Step 6: Commit**

```bash
git add src/Program.cs README.md
git commit -m "feat(invite): the Invites tab and the log watcher"
```
