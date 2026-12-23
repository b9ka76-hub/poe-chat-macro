# Overlay — handoff from the overlay window to the assembler

Written 2026-12-22/23 by the Claude Code window that built the overlay on branch `feat/poe-overlay`
(worktree `c:\Users\user\Desktop\projects-overlay`). From here the assembler window (branch
`feat/remote-pc-s1`, main checkout) carries phases Ф1–Ф4 of `handoff/OVERLAY-BRIEF.md` (git-ignored, main
checkout). This file is the whole state: nothing below needs this window's memory.

Rules that still hold for whoever continues: never open `poe-chat-macro.json` or `profiles/*.json` (gateway
key, bot token); never copy or quote player names from `logs/`, `Client.txt` or the frames; tests in this
tree must not type, move the mouse, click, grab more than the one 2×2 pixel test, show a window, create a
form handle, or run a real watcher thread with the auto-invite on — the owner plays on this machine.

## 1. What is on the branch

`feat/poe-overlay` forked from `feat/remote-pc-s1` at `c431fca`, merged it again at `c4bf699`
(`869a84f`). Newer assembler commits (`30f4ea4`, `ed9b84a` = 1.14.1) are deliberately NOT merged here:
the assembler merges.

| Commit | What | Checks added |
|---|---|---|
| `1e15705` | Seam: `ScreenGrab.GrabHook` around the one `CopyFromScreen`, `PoeMouse.SendHook` around the whole of `Send`; added lines only in the other branch's two files | SeamTests |
| `97f15cb` | `ChatLog.ParseFeed` (every channel, beside `Parse`), `ChatFeed` ring of 500 immutable `FeedLine`s | ChatLogTests +86, ChatFeedTests 193 |
| `daad176` | One log tail, two readers: `SetFeedWanted`; engine and screen polls only with the auto-invite; watcher generation (no second thread on one `LogTail`); `Settings.CharacterName`; `NoteTyped` memory | OverlayFeedTests 113 |
| `fcee456` | Live feed: every line into `ChatFeed`, verdict written into the whisper's own line (`LogDecision` → `Decide`), `Drop` reasons, `PostFeed`, name from the echo | OverlayFeedTests +190 |
| `869a84f` | Merge of `feat/remote-pc-s1` at `c4bf699`, no conflicts | — |
| `6a6ed3a` | `ChatLog.Trusted` + `MainForm.HearLine`: the engine hears only what the game itself wrote | ChatLogTests +209, OverlayFeedTests +87 |
| `08b979d` | Comment: a feed event is news; the window asks `Find(id)` | — |
| `1e5735e` | Guild tag read off local lines (`SplitTag`); parser comments narrowed; four Parse/feed disagreements pinned | ChatLogTests +71 |
| `2063052` | SeamTests: no real `PoeMouse` call unless the source proves the off-screen refusal comes before `SendInput` along the whole path; one screen grab instead of three | Seam 63 → 94 |
| `4fa963e` | Watcher review fixes: `UpdateWouldInterrupt`; a live tail moves to a new log path; a dead tail revived for the overlay; the catch clears the flag first; a profile with the auto-invite off stops the watcher; tests gated and wrapped in `Run()` | OverlayFeedTests 434 checks |
| `e96f7c1` | Core: `InviteEngine.InviteByHand` + `HandText` (gates of a buy whisper, no synthetic "+", no Pending; full party is a plain no — nothing invites from the queue) | EngineTests +11 tests |
| `0df9c14` | Core: `Classifier.Explain` (rule, list, entry — Core goes through the same path) and `Taught.cs` (entries, match, add/move/remove, preview, conflicts, journal corpus) | TaughtTests (commit body's "+1449 / −27" is wrong: real +1432 / −29) |
| `e4e07bf` | Core: `OverlayModel.cs` — feed filter, row view, follow state, party strip items and wrapping, whisper counts | OverlayModelTests |
| `92ea483` | Core: `OverlayForm` (non-activating, hit zones, placement ban) and `OverlayShield` (hide around the program's own grabs and clicks) | OverlayWindowTests |

**Ф1 is complete at `4fa963e`**: full run green, 6,238 PASS / 0 FAIL / 2 SKIP (the two SKIPs are the
replay of `samples/seller-session.txt`, absent in a worktree), on top of `feat/remote-pc-s1` at `c4bf699`.
The four cores are pure code with tests, NOT wired into `MainForm`. Last full run at `92ea483`: 6,775
PASS / 0 FAIL / 2 SKIP; the run before it failed twice in a Telegram test on a busy local port
(127.0.0.1:8784 / 8786 — another window's tests in parallel); the rerun was green.

## 2. What changes for users with the overlay closed (release notes)

1. **Forged lines no longer reach the engine** (`6a6ed3a`). Before: `ChatLog.Parse` found its phrases
   anywhere in a line, so a stranger's message in global or trade carrying ` @From Name: +` made the bot
   invite Name, `X has joined the area.` counted an arrival, `Generating level … area "…"` or the log banner
   reset the round context, and the party-full sentence stopped the cycle. Now each kind is taken only in
   the shape the game writes it (whisper: a line that starts with `@From`; arrival/departure: the game's own
   system line, word for word; level load: body starts with `Generating level`; banner: the bare banner
   line; party full: `Failed to send invitation` at the start). Checked on the owner's live log (172,130
   lines, counts only): all 3,053 real events read as before; no forgery found; **the party-full refusal
   does not occur in that log at all**, so its shape is unconfirmed and two plausible forms are accepted.
   Visible in the journal as one `APP` line when Parse and the guard disagree:
   `distrust parse=Whisper engine=None channel=Global header=INFO skipped=0` — kind, channel and header
   level only, no name, no words; at most one per 10 s, the next one carries the number skipped. `APP` is
   not counted as an error by the day's summary.
2. **The watcher** keeps reading only while the auto-invite is on (unless the overlay is open, which no
   released UI can do yet). A Stop followed at once by a Start (Browse for a new log) no longer leaves two
   threads reading one log. The screen polls (party count, invite back, day summary) run only with the
   auto-invite on — as before, when the watcher did not run at all without it.
3. **Memory**: the last 500 chat lines are kept in RAM (`ChatFeed`) whenever the log is read. Nothing of it
   is written to disk or to the journal.
4. **Character name** may be learned from the game's echo of a line this program typed (only once the send
   path calls `NoteTyped`, which is not wired yet) and is saved with the next ordinary save.
5. Loading a profile whose auto-invite is off now stops the watcher (before: the thread went on, and
   before this branch the engine even went on inviting with the box unticked). The update button no
   longer refuses because of the overlay's tail alone.

## 3. In flight at handoff

Nothing. Everything that was running when the handoff was asked for was finished and committed (§1).
What the cores still need before they do anything for the owner:
- `InviteByHand`: the `[+]` handler under `engineLock`, applying the returned actions in order, row text
  from `HandText`. Open: the re-invite cap also stops the owner's own click — kept as the brief said.
- Taught layer: `TryMatch` before the model in `ClassifyWhisper`; storage as `TaughtRecord[]` in Settings
  (new field; normalise null); publish by copy; third source `taught` in `Reading`, `DecideDetail`,
  `DecisionLog` column, `Journal.Summarize`; the breakdown window. `TaughtEntry.Make` refuses a fragment
  containing characters the tokeniser drops ("'s" etc.) — the UI must say "select letters".
- `OverlayModel`: the Today item's words (see the commit body) must be settled against the strip
  vocabulary (§6) when it is drawn.
- `OverlayShield` / `OverlayForm`: creation and `Register` from `MainForm`, `Start()` once, close with the
  app; `LandMs` = 1000 bounds the wait for a show that has not landed.

## 4. The owner's words (verbatim)

Said to this window, in order:
- «используй агентов для задания оркестрируй их используй максимум агентов не 2-3 штуки скорость тоже
  важна» — with the instruction to read and execute `handoff/OVERLAY-BRIEF.md`, starting with §0/§0.1.
- Brief revision 2 pasted mid-run; asked «что из уже сделанного расходится с новой редакцией» — answered:
  nothing had been changed in the main checkout; the reader agents' briefs predated the new Ф2 text and
  were re-run.
- «так все ноом если что уже можешь продолжать»
- On closing forged lines in the watcher without touching `Parse`: «хорошо сделай плохо не делай».
- The party strip (with a screenshot of the in-game party panel): «вот сюда сверху хочу чтоб писалось доп
  оверллем как наш чат сколько людей в пати и сколько уже идет набор поиск пати … пусть там будет просто это
  все будет галочками контролировать большой функционал и не обязательно только там чтоб оверлей можно было
  переносить куда угодно и чтоб сохранения профиля это все тоже сохраняло ну то есть минимум сколько людей в
  пати сколько идет по времени набор ну и добавь от себя еще хоть не знаю список из 10 что тут еще может
  быть это я думаю уже мини апдейт относительно того что есть»
- «ок давай все 10 галочками, продолжай»
- «эм а давай ты сам как то договаривайся с другими окнами без меня просто делай хорошо» — taken as: settle
  with the other windows directly and take the recommended answers of the open gates (announced to him,
  no objection).
- «и как будет работать оверлей кстати я все еще не знаю как работа в нем не будет сворачивать игру как эта
  проблема решена» — answered with the mechanism in §7.
- «продолжи» (after interrupting a test run).

Relayed by the assembler (not heard by this window): «да делай автоматику, свою печать сейчас» (the
assembler builds the idle writer, G2); «да хочу» (after F9 the bot keeps inviting and answering, by a new
setting); the decision that this window stops and the assembler continues the overlay.

The owner's words inside the brief (Ф2, G6) stand as written there: the overlay lies on the game's chat
box, covers all of it (x 0–701, y 560–829 at 1920×1080 with Chat Box Height at minimum and Chat Font Size =
Small), can be moved, resized, scaled and scrolled, shows its scrollbar only under the cursor; the hint
about the game's chat settings goes on the Widgets tab, in README and READ-ME-FIRST; answers and invites
from the overlay do not stop the spam; the program proposes the answer text.

One departure from «covers all of it», made 2026-12-23 and not to be undone silently: the window OPENS at
x 160–701 (`OverlayChatWindow.Default`), not x 0–701. The first 160 columns of the screen are the band the
party count is grabbed from (`MainForm.ScreenBandW` × `ScreenBandH` = 160 × 900) and his measured panel's
rows reach y 589 inside the chat box, so a window starting at x 0 is hidden by the shield on every party
read — it would blink twice a second — and at a wider calibration it would blind the count. Dragging it
left is still his to do; only the default moved. The check box's bubble says so, and
`OverlayHostTests.TheDefaultPlaceIsOutsideTheReadBands` holds it against his measured panel.

## 5. Gates

| Gate | State | What was taken |
|---|---|---|
| G1 learning under a live gateway | decided (recommendation A) | A separate "taught" layer checked before the model in `ClassifyWhisper`, overriding it; the six old lists stay the fallback; inside the layer red beats green; the layer starts empty. C (examples in the prompt) later, compatible. |
| G2 who types when the cycle stands | the assembler's | Idle writer as a `MainForm` facility; `PostDirect` for the overlay's lines (printed even with the cycle stopped); `HoldTyping(reason)` / `ReleaseTyping()` with a counter (returns only when no line is being typed; no synchronous UI `Invoke` under the typing lock; while held every writer is silent, even with `OnlyFocused` off); `typedHook` after each line actually sent (also on the `sendSink` path). The engine's lines keep printing after F9 only by the owner's new setting. |
| G3 UI contract | draft 2 written against the redesign's `docs/REDESIGN.md` | `docs/overlay/FRONTEND-overlay-amendment.draft.md` (180 lines) and the owner's decision table `docs/overlay/FRONTEND-overlay-decisions.draft.md` (10 rows, Russian). Not yet shown to the owner as a short list. Many points wait on the redesign's KIT.md — marked "(after KIT)". |
| G4 reply | decided (R2) | The reply field is the only thing that takes the keyboard. Remember the game's HWND at the click (the game is in front then); Enter puts `@nick text` into the inbox through `PostDirect`, closes the field, `SetForegroundWindow(game)`, and printing waits until the game is in front again (observable wait). While the field is open: `HoldTyping`. Because the overlay covers the game's own input line, the reply bar also serves as plain chat input (recommendation, not explicitly confirmed). `[↩+]` when the invite is refused: the answer still goes, the reason shows on the row. |
| G5 extra ideas | not done (no yes) | Highlight trade/global lines matching the green list; filter "needs an answer"; mute a nick. |
| G6 who answers | decided | The field opens with the topic's ready answer (`InviteConfig.Answer(topic, russian)` — the same text the auto-answer uses); no model-written answers for questions outside the topics for now. Note: the Telegram "Ответить и позвать" button sends the text the owner typed, not the topic answer (the brief assumed otherwise). |

## 6. Agreements with the other windows

With the assembler (`feat/remote-pc-s1`):
- Merge by phases; the assembler merges `feat/poe-overlay` by hash; the overlay never commits to or merges
  into `feat/remote-pc-s1`.
- Seam: kept as is in his rewrites of `GreyStrip` / `Send` (`TellGrab`/`TellSend` pairs around
  `CopyFromScreen` / `SendInput`, pinned by SeamTests by source shape). The overlay's listener returns at
  once when the rectangle/point does not touch an overlay window — no waiting, no UI thread.
- `if (inviteOn) { … }` around the three polls in `WatcherLoop` (the three lines keep their old indent).
- `Settings.CharacterName` — exact lines and places (after `GameLogPath` in Settings, normalisation,
  field, `AdoptInviteSettings`, `CaptureSettings`); meaning: the character as the log spells it, "" =
  unknown.
- `NoteTyped(text, now)` is to be called from the send path once `typedHook` lands (one line).
- `InviteEngine.InviteByHand` at the end of the class (his `SeeParty` overload goes right after the
  existing `SeeParty`). His `Journal.cs` addition sits next to `ZipShots`; `DecisionLog.cs` is free for a
  third verdict source (`taught`).
- After the Ф1 fixes `Program.cs` is not touched again by the overlay: he splits `MainForm` into partial
  files by member names.
- The party strip's Handover item is his (states and where to read them go into his automation).

With the redesign window (`feat/poe-redesign`, worktree `c:\Users\user\Desktop\projects-redesign`,
contract `docs/REDESIGN.md` there):
- Order: his tokens + `docs/redesign/KIT.md` first, then the shell; the overlay's drawn parts come after
  KIT. Foundation to build on: branch `rd/base` at `e1ac436` (shell 560×518, tokens `Theme.P.*`, font roles
  `Theme.Font*`, the `Kit` API, the page table `RegisterPages` in `src/Shell.cs`, the `SettingsLoaded`
  event); its token and font VALUES are still provisional — the real ones come with KIT.md and a hash from
  him. Do not draw pixels before that.
- Widgets is the 4th tab (Session / Messages / Settings / Widgets): one more line in `RegisterPages`. Laid
  out like Settings (`src/Page.Settings.cs`): section list `Kit.Nav` on the left, one section on the right in
  (`Kit.SectionX`, 0, `Kit.SectionW`, `Kit.PageH`); each section fits 398 px or scrolls inside itself; the
  page never scrolls whole. Rows 28, labels left of the control.
- Least hit target 24 px (`Kit.CheckH`); rows and buttons 28. In the overlay's compact feed rows (16–20 px)
  a clickable thing's hit zone spans the full row height and is never under 24 px — an overlay-only rule.
- Hover: an outlined control's outline steps `Line` → `LineHi`; a text button's text steps `Dim` → `Ink`;
  `Raised` never marks hover.
- One palette, no theme switch: overlay windows refresh only on `internal event EventHandler
  SettingsLoaded;` raised at the end of a profile load.
- New tokens allowed: `Theme.FontLg` (via the shared family resolver), `Ui.LineHXs` = 16,
  `Ui.BreakdownW` = 420 (the breakdown window's width); new control classes at the end of `Controls.cs`.
- Colour law (§4.2): Ledger only digits; Live only "happening right now" — no Live pixel in a window while
  sending stands AND the party is not full (`RailModel.IsLive` = Running || PartyFull); Await only "a
  person waits for an answer", allowed in any live state readout (rail, party strip), never in a list or
  feed row; colour never means "clickable". No Primary / Success / Destructive in new code. He writes the
  widened §4.2.2 and §4.2.3 into REDESIGN.md when the branches meet.
- Language: control captions English; states, readouts and prose Russian. On screen a whisper is «личка»
  (the decision feed already says so); «Шёпотов:» in the phone day summary stays for now — he records the
  divergence for the owner. Today in the strip: «сегодня: групп N» (the summary's «Групп собрано»).
- Accepted by him as overlay-window rules (his §3): the windows resize; the feed font has three steps
  8 / 9 / 10.5 pt with rows 16 / 18 / 20 px; `Theme.FontLg` = 10.5 pt Regular through the shared family
  resolver; rows more compact than 28; the scrollbar shows only under the cursor. The main window stays
  fixed. The G3 draft in `docs/overlay/` already follows all of this.

## 7. How the overlay keeps the game in front (the owner's question)

- Every overlay window is created with `WS_EX_NOACTIVATE` and `ShowWithoutActivation`, answers
  `WM_MOUSEACTIVATE` with `MA_NOACTIVATE`, and is `WS_EX_TOOLWINDOW`, top-most, not owned by the main
  window. A click reaches the overlay, but the game stays the foreground window: the keyboard still goes to
  the game, it is not minimised, and the program's own test "the foreground title contains Path of Exile"
  stays true — the spam, the screen reading and the invites go on. `[+]`, filters, scrolling and dragging
  never touch the focus.
- The one exception is the reply field (G4): typing needs the keyboard. Click `[↩]` → the program holds
  all typing (`HoldTyping`), the field takes the focus; Enter or Esc → the field closes, the program brings
  the game back to the front itself (`SetForegroundWindow` on the game window remembered at the click),
  waits until the game is in front, and only then types.
- Needs the borderless-windowed mode the owner uses; nothing can draw over exclusive full screen.
- The other way round — the overlay must not spoil the program's own screen reading and clicks: the seam
  tells the overlay before every grab and click; the overlay hides itself from the grab rectangle or the
  click point (asynchronous `SetWindowPos`, waits until hidden, `DwmFlush`) and comes back after a quiet
  period. `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` is an experiment: kept only if a live grab
  shows it really excludes the window from `CopyFromScreen`.
- Not yet verified live anywhere in this project: clicks, wheel and dragging in a non-activating window.
  First live check of Ф2: click `[+]` with the game in front → the journal shows the game still in front.

### 7.1 The live acceptance of §6 pp. 5–7, written out (2026-12-23)

Still UNVERIFIED — nothing below has been run. No agent may run it: it needs his game in front, his mouse
and his eyes. It is written out so that the whole thing is ten minutes of his time and not an afternoon of
ours, and so that a failure says which layer failed instead of "the overlay does not work".

Before anything: a test instance, never the released one — build it from the branch, give it **other
Start/Stop keys** (F10/F11, so the live run's F8/F9 stay his), leave Telegram off, leave the auto-invite
off, and open it in his **borderless-windowed** game (exclusive full screen cannot be drawn over, §7). He
runs each step in the hideout, with nobody in the party.

| # | §6 | What he does | The pass, observable | If it fails |
|---|---|---|---|---|
| 5 | p. 5 | With the game in front, click `[+]` on a whisper row | The row's own text changes to the invite's and the journal line for the click is followed by `still the game` — the game is NOT minimised and the next spam line still goes out | The non-activating window takes the focus: the whole remote is dead (`WS_EX_NOACTIVATE` / `MA_NOACTIVATE`, `src/OverlayHost.cs`), and nothing else in Ф3 is worth building until it is fixed |
| 6 | p. 6 | Click `[↩]`, type one word, press Enter | The field takes the keyboard, the line is printed in the game's chat AFTER the game comes back to the front, and the journal shows the hold and the release paired | Keyboard reached the game instead of the field (the field is the one thing that may take focus, G4), or printing started before the game was in front |
| 7 | p. 7 | While the overlay sits over the chat, press Calibrate (a party read) | Two things at once: the overlay blinks out of the grab and back (the shield, `src/OverlayShield.cs`), and the read still finds the party rows it found with the overlay closed | The window is in its own picture: the count goes wrong exactly while the overlay is open — the shield's wait or the capture exclusion is not working |

The positive control for step 7, which is what makes it a measurement and not a look: run the SAME
calibration twice, once with the overlay closed and once with it open over the chat, and compare the two
readings. Equal readings with the overlay open prove the shield; a difference names it. Without the closed
reading beside it, "the count looks right" proves nothing.

What an agent may do instead, and what it cannot: the window's own refusals, its placement ban and the
shield's bookkeeping are pinned offline (`OverlayHostTests`, `OverlayWindowTests`, `SeamTests`). Whether a
click, a wheel notch or a drag really lands in a non-activating window over HIS game cannot be learnt from
this machine without his session — that is the one thing on this list that is his to press.

## 8. The party strip, complete

A second overlay window above the party list. The owner's minimum: how many are in the party and how long
the round has been running; ten more items proposed and accepted as checks («ок давай все 10 галочками»).
Movable anywhere; place and checks saved with settings and profiles; the placement ban covers only the
occupied party rows and the leader-notice stack, not the whole 160×900 band.

| # | Check (Widgets caption) | Shown as (Russian, colours by the redesign's law) | Read from |
|---|---|---|---|
| 1 | Party | «пати 3/5» — word Dim, fraction Ledger, the whole fraction Live when full; drawn like the redesign's rail (dots + fraction) | `screenSeen` (screen count, −1 unknown; updated by `PollPanel` only in a round with the game in front) or `engine.Arrived`; slots `engine.Config.Slots` |
| 2 | Round | «идёт 4:12» / «остановлен» / «пати за 3:10» — words Dim, time Ledger (m:ss) | `engine.Elapsed(now)`, `engine.ClockRunning`, `engine.FillSeconds` (as the Basic status card reads them) |
| 3 | Invited | «позвано 7», «зашло 5» | `engine.InvitesSent`, `engine.Arrived` |
| 4 | Queue | «очередь 3» | `engine.Queue.Count` |
| 5 | To answer | «вопросы 1» — Await only while a question is open; at 0 Dim/Ledger | open questions (`Questions` pending; `engine.Pending`) |
| 6 | Spam | «Работает» (Live, only while sending) / «Ждёт окно игры» / «По кнопке» / «Ожидание» (Ink) / «Пати полная» (Live) | the same sources as the redesign's rail state (worker running, game in front, manual cycle, party full) |
| 7 | Whispers | «dm 12 за 5 мин», «последнее 40 с назад» — his own word for a whisper (REDESIGN.md §11) | `ChatFeed` snapshot: inbound whispers in the last 5 min (`FeedLine.Time` is local) |
| 8 | Gateway | «шлюз отвечает» / «шлюз выключен» (Dim) / «шлюз не отвечает» (Fault) | `model == null` → off; recent `Reading.Failed` / `DecisionLog.Health` → down |
| 9 | Today | «сегодня: групп 6, позвано 28, в среднем 3:05» — nouns from the day summary (`Journal.cs`: «Групп собрано:») | `Journal.Summarize` of today's journal (`PollDaySummary`) |
| 10 | Last event | «зашёл <ник> 12 с назад» / «вышел <ник> 12 с назад» | needs a field set in `HearLine` for `Joined`/`Left` — not written (Program.cs is frozen for the split) |
| 11 | Handover | words and states are the assembler's | his automation |

`Party` and `Round` are on by default; with no check on, the strip is hidden. Nothing of the strip is drawn
yet; the model (items, words, roles, wrapping) is the `OverlayModel` core (§3). Default place: left edge
at x 0, bottom edge 8 px above the first party row — it lies inside the band `PollPanel` grabs every ~2 s
(x 0–159, y 0–899), so the shield (or the capture exclusion) must keep it out of that grab.

**One optical size on the strip (2026-12-23).** Shown the first render, the owner said the line read as
noise: «я про верхнюю полоску цифры сильно больше букв». Measured, not guessed: at 96 dpi a `FontDigits`
figure inks 10 px where a `FontBodyMedium` capital inks 8 — the kit paired the two faces at the same 9 pt,
and the mono face stands a quarter taller there. `OverlayChatWindow.FaceOf` now draws the `Ledger` runs in
`Theme.FontStripDigits` (8 pt mono): 9 px of ink, within 1 px of the letters, and the same 7 px figure
advance as before, so no item wraps that did not wrap before and the colour law is untouched
(«вопросы 1» stays `Await`, «Работает» stays `Live`). Pinned by OverlayHostTests "the party strip is one
optical size", which carries its own control and fails on the old pairing by 2 px.

## 8.1 The Widgets page, as it stands after 2026-12-23

- **The feed size is three steps, not a percent** (O7/O22, D2). `Small` / `Medium` / `Large` =
  8 / 9 / 10.5 pt, stored as the percent that lands on each point size (89 / 100 / 117) because the window
  scales one number. A profile written against the old free 70–200 % box snaps onto the nearest step, so no
  saved value is thrown away. **The Large ROW comes out 21 px, not the amendment's 20**: one percent drives
  the face and the row together, and the face is what O7 is about. The 20 px row needs
  `OverlayWindow.SetScale` to take a STEP instead of a percent — that file is another agent's this sprint.
  The clipping the amendment forbids is measured, not eyeballed: `WidgetsPageTests` measures the face's own
  ascender + descender box at each step against that step's row, with the same ink against a one-pixel
  shorter row as the control.
- **`Learned`** (O23) is on the page: a `Well` pane of four visible rows, each the taught word, its side in
  his words, and an `Undo` text button that removes exactly that row in ONE click. Its empty state is the
  amendment's sentence. The layer lives on the form (`TaughtLayerNow`, `TeachWord`, `UntaughtWord`) and is
  what Ф4 is to check before the model.
- **The page has a scrollbar.** It grew past its 398 px when the filters landed: everything under them —
  the channel, the window's own settings, the name, `Reset position` — was drawn where no bar could reach
  it. One `Ui.Scroll(page)`, the same bar every long section uses.
- Still open here: a taught word survives a profile load but NOT a save — `Settings` has no `Taught` field
  and `CaptureSettings` no line for it (both outside the Widgets agent's files; the exact lines are in that
  agent's `needs`). Until they land a taught word lives for the session.

## 9. Open questions

- **The same face mismatch is still in the main window — not touched in the strip's pass.** The strip was
  fixed alone, by instruction. The same ink measurement, run on every mixed-face pair the program draws
  (96 dpi, through `Kit.DrawAt`), says where else it lives. A gap of +1 px is inside the strip's new rule;
  +2 px and up is what the owner saw:
  | Where | Words | Digits | Gap |
  |---|---|---|---|
  | `Bands.cs:139,150` — the rail's «вопросы N» | `FontBodySemi` 9, cap 8 px | `FontDigitsBold` 9, 10 px | **+2** |
  | `FeedList.cs:527` — a feed row's digits | `FontBody` 9, cap 8 px | `FontDigits` 9, 10 px | **+2** |
  | `Kit.cs:591,606` — `ReadoutView`, "words and digits on one line", wherever it is used | `FontBodyMedium` 9, cap 8 px | `FontDigits` 9, 10 px | **+2** |
  | `Theme.FontParty` beside `FontState` — the rail's party fraction | `FontState` 10.5, cap 10 px | `FontParty` 12, 13 px | **+3** (may be deliberate: it is the rail's display number) |
  | `Bands.cs:179` — the rail's second row | `FontSmall` 8, cap 8 px | `FontDigitsSmall` 8, 9 px | +1 (already inside the rule) |
  Ask him before changing any of these: the rail is the thing he looks at all day, and the party fraction's
  size may be the one place a size difference is the point.
- Party-full refusal: its real log shape is unconfirmed (never seen in 7.5 months). The distrust note in the
  journal will show it the first time it appears.
- G3 decision table (10 rows) to be shown to the owner after the redesign's KIT lands.
- Is the reply bar also plain chat input (G4)? Recommended yes, not confirmed.
- Echo learning: a typed line that never echoes leaves a 15 s window in which someone repeating the same
  words in the same channel would be taken for the owner. Accepted as low risk.
- Brief §7 defects left as they were (not ours to fix silently): `ModelClassifier.LastError` shared by ten
  classifier threads (gw/wl can be mixed up between rows); README 118–121 implies list edits reach the
  prompt (only topics do); the prompt hard-codes «3 divine» while the word check uses the live
  `AskPriceDiv`; `VocabEditor.Lines` trims before `Vocabulary.Clean` (« hp» → «hp», «'s » → «'s»).
- The three clipboard tests that once failed and then passed: hypothesis (not measured) — parallel full
  runs from several windows and the live program race for the clipboard.

## 10. How to continue

- Tests: `set POE_FRAMES=c:\Users\user\Desktop\projects\poe-craft\ocr-handoff\frames` then
  `poe-chat-macro\tests\run-tests.cmd` in the worktree. The full run writes the clipboard and raises global
  hotkeys for seconds; while the owner plays, iterate with a solo runner (compile like the second exe of
  run-tests.cmd plus a private `Main` that calls only the needed `RunAll`s) and do one full run at the end.
- Registration of overlay files: a separate `set NEW=%NEW% "%~dp0..\src\X.cs"` line after the
  `ChatFeed.cs` line in `tests\run-tests.cmd`; overlay test files on the line with `SeamTests.cs`; in
  `tests\TestMain.cs` overlay suites sit away from the assembler's last line; README csc: the
  `src\ChatFeed.cs ^` line.
- Next, in order: Ф1 — done (`4fa963e`), merge it. Ф2 — wire `OverlayShield` and
  `OverlayForm` into `MainForm` (open/close with the app, `SetFeedWanted`, `SettingsLoaded`), draw the feed
  and the strip with the redesign's KIT, Widgets tab, placement ban, the live checks of §6 pp. 5–7 of the
  brief (ask the owner first; give the test instance other Start/Stop keys; no Telegram in it). Ф3 — buttons
  on `InviteByHand` + `PostDirect` + `HoldTyping`. Ф4 — the taught layer in `ClassifyWhisper`, storage in
  Settings (`TaughtRecord`), the breakdown window, preview over `ReadCorpus` + the feed, the third verdict
  source `taught` in `DecideDetail`, `Journal.Summarize`, the DECISIONS column.
- Measuring against the live log without reading it: compile a tiny console tool against `src\ChatLog.cs`
  that prints only counts and letter-masked shapes (every run of letters → `W`, digits → `9`). That is how
  the guard was checked; the tool itself lived in the session scratchpad and is not kept.

## 11. Processes

None. No agent, workflow, test run or program instance of this window is running; none was ever started
from the main checkout. The private sandbox copies used during the work (session scratchpad,
`…\scratchpad\sb\*`) hold nothing that is not on the branch and may be deleted.
