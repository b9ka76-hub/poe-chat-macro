# Redesign contract — poe-chat-macro main window

Status: **binding**. Every agent and every commit on `feat/poe-redesign` follows this file. If you find
yourself inventing a colour, a size, a caption or a behaviour that is not here, stop and report it: that is
a hole in the contract, not a licence to guess. Progress lives in `docs/redesign/STATE.md`.

Reference pixels: `tools/mock/Mock.cs` paints the approved mockup with the app's own text pipeline, and
`docs/redesign/mock/*.png` is what the owner approved on 2026-12-22 ("конфетка"). Where this text and
`Mock.cs` disagree, **Mock.cs wins on geometry and colour, this text wins on behaviour and wiring.**

---

## 1. Why

The owner called the shipped UI "ии слоп" and said the window is far too big. Both are measurable:

- 9 of the 10 dark-theme colours were verbatim Tailwind swatches (neutral-950/50/800/500, indigo-500/600,
  green-500), four of them shadcn/ui's own `.dark` values; the body face was Inter; the controls are named
  `Shad*`. Nothing on screen was a decision.
- The window was a fixed 681 x 1012 with one height budget (908) shared by four tabs: Macros ended at 362
  (546 dead px), Invites at 622 (286 dead px), Advanced ran to 1714 and scrolled. `FRONTEND.md` mandated a
  "fill pane" that turned leftover height into a visible empty box.

Target: **560 x 518 client (-58 % area), 560 x 96 collapsed (-92 %)**, a palette and type that come from the
subject (Path of Exile trading), and one loud element instead of an accent sprinkled on four unrelated things.

## 2. Decisions

Approved by the owner (2026-12-22):

| # | Decision |
|---|---|
| D1 | Three tabs, cut by *when you look at it*: **Session** (live), **Messages** (what gets typed), **Settings** (rare). The old Basic / Advanced / Macros / Invites cut is gone. |
| D2 | The Lock button becomes **collapse to the rail**: one click hides everything except the title row and the rail. |
| D3 | The light theme is removed, with its toggle. |
| D4 | Body text is 9 pt = 12 px (the Windows desktop size), not 10.5 pt = 14 px. |
| D5 | Typefaces: **IBM Plex Sans** for text, **Martian Mono** for digits. Chosen by rendering candidates through the app's own GDI path, not by reputation (measurements: `poe-redesign/font-specimen/measurements.txt`). |

Standing owner rule that predates this work and is NOT up for change (`FRONTEND.md` §4, commit `2c3e7a8`):

> **A control caption is English**: tab names, buttons, checkbox captions, field labels, section heads,
> placeholders. **The prose he reads is Russian**: status words and read-outs, the decision feed, empty
> states, help bubbles, Telegram messages.

He rejected an unrequested all-Russian translation two days before this work started. Do not translate a
caption. Do not "fix" the split.

## 3. Constraints from the other windows (requirements, not advice)

Two other Claude sessions work on this code base at the same time.

- **Where you work.** Only in the worktree `C:\Users\user\Desktop\projects-redesign` (branch
  `feat/poe-redesign`). The main folder `C:\Users\user\Desktop\projects\poe-chat-macro` belongs to the
  release window and is where the owner runs the live program: never write, build or run there. No push, no
  subtree. Pull their work with `git merge feat/remote-pc-s1`; never commit to their branch.
- **Secrets.** Never open, read, grep or copy `poe-chat-macro.json` or `profiles\*.json` anywhere on this
  machine (gateway key and bot token). The worktree has neither; keep it that way.
- **Shared places: ADD lines only, never reorder or delete neighbours** — class `Settings`,
  `CaptureSettings` and its mirror load, `OnShown`, the control field declarations, `tests/run-tests.cmd`,
  `tests/TestMain.cs`, `tests/WiringTests.cs` (`CaptureRoundTrip`), the csc command in `README.md`.
  A field this redesign stops using stays declared until the final merge.
- **Encoding.** `.cmd` and `.md` files are saved without a BOM - except `README.md`, which has carried a
  UTF-8 BOM since e88f84e and keeps it (GitHub and Notepad read its Russian quotes right that way).
- **Not ours to edit** (call, never change): `src/GameText.cs`, `model.bin`, `src/GameEyes.cs`,
  `src/Promote.cs`, `src/InviteNotice.cs`, `src/InviteBack.cs`, `src/Stencil.cs`, `src/PartyPanel.cs`,
  `src/ScreenGrab.cs`, `docs/READER.md`, and - since the split - in `src/MainForm.ScreenParty.cs` the
  blocks `HandOver*`, `LoadEyes`, `AfterSwitchToGame`, `Calibrate*`, and in `src/MainForm.LogEngine.cs`
  `PollInvites*` and `PollPanel`.
- **Three buttons must go through `AfterSwitchToGame`**, never call the work directly — a click activates
  OUR window and the work has to wait for the game to come to the front:
  `Calibrate` -> `AfterSwitchToGame("калибровка", CalibratePanel)`;
  `Calibrate invites` -> `AfterSwitchToGame("калибровка приглашений", CalibrateInvites)`;
  `Hand over the party` -> `AfterSwitchToGame("передача лидерства", HandOver)`.
  Pinned by `WiringTests.ScreenButtonsWaitForTheGame`, which finds the buttons BY CAPTION. Keep those three
  captions exactly; do not touch that test's assertions.
- **`lblScreen`** ("Экран: ...") carries every vision and hand-over message. It stays next to the Calibrate
  buttons and must be able to grow to 2-3 lines without sliding out of view (today: `FitScreenNote` +
  the Party and screen section's own scrollbar, `partyScroll`). Preserve the behaviour.
- **Text inputs.** Subscribe to `inpX.Inner.TextChanged`, never to `inpX.TextChanged` (the outer event does
  not fire on typing — that was a shipped bug). `PromoteTests.NoFieldListensToThePanel` scans every
  `src\*.cs` that declares `partial class MainForm` for `inpX.TextChanged +=`. Name every text-input field
  with the `inp` prefix.
- **Telegram.** One `getUpdates` per bot: a second program instance with the owner's token breaks his live
  bot. Nothing in this work runs with a token.
- **The overlay window** (`feat/poe-overlay`, `C:\Users\user\Desktop\projects-overlay`) appends a fourth
  tab, `Widgets`, with its own `BuildWidgets` in its own file, after our skeleton lands. Pages are therefore
  registered in ONE table (`Shell.cs RegisterPages`: caption, builder) so that adding a page is one line. It
  also adds `Theme.FontLg` (10.5 pt Regular, through the shared family resolver), `Ui.LineHXs = 16`,
  `Ui.BreakdownW = 420` and new control classes at the END of `Controls.cs`: leave room, never reorder those
  files' tails. Its rules: `Widgets` is a section list like Settings, scrolls inside the page, shows a
  "learned words" list of at least 4 rows; every hit target is at least 24 px; its three overlay windows
  are resizable (feed rows 16 / 18 / 20 at 8 / 9 / 10.5 pt, compact rows, a scrollbar shown on hover). It
  uses this palette, `KIT.md` and the read-out words of §11, never values of its own. On 2026-12-23 the
  overlay window handed its work to the integrator (owner's decision): its drawn parts are built by the
  integrator from `docs\overlay\HANDOFF.md` on `feat/poe-overlay`.
- **`SettingsLoaded`.** The form raises `internal event EventHandler SettingsLoaded` at the end of a profile
  load, after the pages are rebuilt (`Shell.cs`). Windows outside the form refresh from it instead of patching
  `LoadProfile`. The palette never changes at runtime.
- **Merge order** (agreed with both windows): the overlay's phase 1 and pixel-free cores and the integrator's
  automation (any time) -> this redesign (after it has merged `feat/remote-pc-s1` and placed their new
  controls) -> the overlay's drawn parts and `Widgets` (last, on this skeleton).
- **The typing path belongs to the integrator.** This work does not edit `WorkerLoop`, `ServeInbox` or
  `DrainInbox`. The integrator exposes ONE form method returning a snapshot struct - callable from the UI
  thread any number of times, no side effects, its names in the integrator's commit subject: waits for the
  game window; what runs (channel loop / one manual lap / one-shot macro / idle writer / nothing); "next
  send not before" (a time or empty); lines waiting to be typed (its own counter, not `InboxCount()`); the
  last typed line and when; typing held (`HoldTyping`) and why. The rail and the collapsed note read that
  snapshot; until it lands they read `running` and `pendingStatus` (the HOOKs in `Shell.cs`). It does not
  touch the tail of `PackStatusCard`: the `RailChanged()` call there is ours.
- **Running things.** `tests\run-tests.cmd` shows a window, takes focus, registers the real F8/F9 and
  overwrites the clipboard. Never run it directly. Use `tools\quiet\` (isolated desktop) and
  `tools\shots\` (screenshots) — §16.

## 4. Tokens

### 4.1 Colour (one palette; `Theme.cs` holds every value, nothing else writes a literal colour)

| Token | Hex | Is | Is NOT |
|---|---|---|---|
| `Ground` | `#0C0B0A` | the only background: window, pages, rail | a text colour |
| `Well` | `#131110` | recessed: things you type into, list panes | a card behind a group |
| `Raised` | `#1A1713` | the armed lever, the active segment / chip, a ticked box | a hover state |
| `Line` | `#26221C` | 1 px strokes and dividers | text |
| `LineHi` | `#3D362C` | the stroke of something you can press | text |
| `Ink` | `#C8C8C8` | text. PoE's own Normal-item colour. Pure white never appears | a state |
| `Hi` | `#E4E1DA` | the one row in a list that wants a second look | a state colour |
| `Dim` | `#857F74` | labels, units, the past | anything the eye must find first |
| `Faint` | `#5C574F` | disabled, placeholders, time stamps | body text |
| `Ledger` | `#AA9E82` | **digits only.** PoE currency tan | a label, a border, a fill |
| `LedgerLo` | `#87785A` | channels already visited in the sweep (bottom of the currency ramp) | text |
| `Live` | `#F0C896` | **happening right now** (top of the currency ramp): the lit Start, the state word while sending, the current channel | decoration; anything while stopped |
| `Await` | `#FFFF77` | **a person is waiting for you** (PoE Rare yellow) | a warning, a highlight, a row in a list |
| `Fault` | `#D2693C` | broken: hotkey taken, not elevated, send failed, gateway dead | a destructive button fill |
| `OnLive` | `#1B1611` | text on the lit lever | — |

### 4.2 The colour law

Colour reports state. It never says "this is clickable".

1. `Ledger` may touch only glyphs that are digits (and the `/` or `:` between them).
2. `Live` may appear only while the sender is actually running, with one exception: `Пати полная` (the
   state word and the party block of the rail) is `Live` while the engine says the party is full - that is
   the round's result, happening now. **Stopped, with no full party, the window contains zero `Live`
   pixels.** `Primary` is the lit Start and nothing else; an active chip or segment is `Secondary`.
3. `Await` may appear in a live status read-out - the rail, the overlay's party strip - only while a
   question is actually open, and never in a list or feed row (a row stays on screen long after it stopped
   being true).
4. `Fault` appears only while the fault is current.
5. Hover and focus are a stroke step (`Line` -> `LineHi`) or, on a text button, a text step (`Dim` ->
   `Ink`). Never a hue, and never `Raised`: `Raised` means armed or active, not "under the cursor".
6. There is no accent and no "primary" fill. The old `Primary` (indigo), `Success` (green) and
   `Destructive` (red) are deleted, not re-tinted.

### 4.3 Type

Files go in `fonts/` with their OFL texts. The loader already registers each file both ways
(`AddFontResourceExW` for GDI, `PrivateFontCollection` for GDI+); keep that mechanism.

| Role | File | Family name as it registers | Note |
|---|---|---|---|
| body | `IBMPlexSans-Regular.ttf` | `IBM Plex Sans` | text in `Ink` |
| body medium | `IBMPlexSans-Medium.ttf` | **`IBM Plex Sans Medm`** | labels; **all text in `Dim` / `Faint`** |
| body semibold | `IBMPlexSans-SemiBold.ttf` | **`IBM Plex Sans SmBld`** | heads, active tab, state word |
| mono | `MartianMono-CnRg.ttf` | `Martian Mono Cn Rg` | time stamps, chat templates |
| mono medium | `MartianMono-CnMd.ttf` | `Martian Mono Cn Md` | digits |
| mono bold | `MartianMono-CnBd.ttf` | `Martian Mono Cn Rg` + `FontStyle.Bold` | style-linked: asking for it as Regular silently draws the Regular file |
| mono wide bold | `MartianMono-NrBd.ttf` | `Martian Mono Nr Rg` + `FontStyle.Bold` | the party fraction only |

Traps found by measurement — handle all of them:

- The Plex weight names are abbreviated (`Medm`, `SmBld`). A lookup for "IBM Plex Sans Medium" misses and
  the existing resolver then synthesises a bold from Regular.
- `Theme.FontDir` finds `fonts\` by probing for `Inter-Regular.ttf`. Change the sentinel in the same commit
  that adds the new files, or every face silently falls back to Segoe UI.
- **Plex Regular is too faint in `Dim`**: any text in `Dim` or `Faint` is drawn in Medium.
- **Dark text on `Live` gets fatter under GDI ClearType**: on the lit Start the caption drops one weight
  (Medium, not SemiBold).
- `✕` is not in the body face; draw window glyphs as lines.
- No weight below Regular anywhere.

Mono is for digits, time stamps and literal chat templates. It is never used on a label for flavour.

| Size | px | Use |
|---|---|---|
| 8 pt | 11 | time stamps, key hints, the status bar, the rail's second row |
| 9 pt | 12 | body: labels, values, captions, list rows |
| 9.5 pt | 13 | tabs, section heads, the app name, the advert editor |
| 10.5 pt | 14 | the state word |
| 12 pt | 16 | the party fraction |

Sentence case everywhere. No ALL-CAPS section captions, no hairline under a head, no middle-dot strings.

### 4.4 Metrics

| Token | Value |
|---|---|
| Client size | 560 x 518, fixed. Collapsed 560 x 96 |
| Page padding | 16 left and right (content 528 wide), 12 top and bottom |
| Row height | 28 for every single-line control |
| Radius | 3 (2 for a check box, 1 for sequencer ticks) |
| Gaps | 4 / 8 / 12 / 16, nothing else |
| Row pitch | 28 + 8 in a form; 28 + 2 in a long settings list |
| Head | 20 px line, 24 px to the first row under it |
| List line | 18 px in the feed and the two queues, 16 px in a mono pane |

Labels sit **left** of their control on the same baseline. Only a multi-line pane takes its label above.
A helper sentence under a control does not exist: it goes into that control's `?` bubble.

## 5. Window anatomy

```
y   0 ┌──────────────────────────────────────────────────────────────┐
      │ PoE Chat Macro   Session  Messages  Settings        ^  –  x  │  chrome   36
   36 ├──────────────────────────────────────────────────────────────┤
      │ [> Start F8] [# Stop F9]  Работает  вопросы 1    пати ooo.. 3/5│  rail     60
      │ ▮▮▮▮▮▮▮▯▯▯▯▯▯▯▯▯▯▯▯▯▯▯▯▯▯                 идёт 4:12  канал 7/25 │
   96 ├──────────────────────────────────────────────────────────────┤
      │                                                              │
      │  page (one of three)                                         │  page    398
      │                                                              │
  494 ├──────────────────────────────────────────────────────────────┤
      │ last message                                   gateway health│  status   24
  518 └──────────────────────────────────────────────────────────────┘
```

The chrome, the rail and the status bar are siblings of the pages, not children of one: they are the same
on every tab. Collapsed = chrome + rail only.

**No page may exceed 398 px.** If content does not fit, tighten along the scales in §4.4 or move something
to another Settings section. The window never grows and nothing stretches to fill leftover height: the
"fill pane" rule is deleted. A Settings section that genuinely cannot fit scrolls inside the detail
column, never the whole page.

### 5.1 Chrome (36)

- `PoE Chat Macro`, 9.5 pt SemiBold, `Dim`, at x 16. The decorative accent dot is gone.
- Tab captions come from the page table (three today: `Session`, `Messages`, `Settings`; `Widgets` will be
  appended by the overlay window). Widths are measured from the caption, never a fixed strip width.
- Tabs follow 24 px after the name, 22 px apart: 9.5 pt, active = SemiBold `Ink` with a 2 px `Ink`
  underline on the row's bottom edge, inactive = Medium `Dim`. The strip stays a `ShadTabs` and a direct
  child of the form (tests select it that way).
- Right: three 28 px cells — collapse (a chevron; it is `btnLock`), minimise, close. Glyphs are 1.3 px
  `Dim` strokes.
- Elevation: when the process is elevated, show nothing. When it is not, show
  `no admin - keys may not reach PoE` in `Fault` after the tabs. Today the warning is painted exactly like
  the harmless word "admin".
- The whole row drags the window except where a control sits.

### 5.2 Status bar (24)

1 px `Line` on top. Left: the last status message (today's `lblDetail` / `pendingStatus`), 8 pt Medium
`Dim`, ellipsised. Right: gateway health (today's `lblHealth`), 8 pt Medium `Faint`. Also mirror the latest
`lblScreen` text here while a screen button's work is in flight, so the feedback is visible from Session.

## 6. The rail (60) — the one loud thing

Row A, y 42-70. Row B, y 76-90. Bottom edge: 1 px `Line`.

| Element | Geometry | Rule |
|---|---|---|
| Start | x 16, 92 x 28 | `btnStart`. Icon: a right-pointing triangle. Caption `Start` + the REAL Start hotkey name (not a hardcoded F8). Idle: fill `Raised`, stroke `LineHi`, `Ink` SemiBold. **Running: fill `Live`, text `OnLive` Medium** — it is lit like a transport button. |
| Stop | x 114, 84 x 28 | `btnStop`. Icon: a square. Caption `Stop` + the real Stop hotkey name. Enabled only while something runs: stroke `LineHi` / `Ink`; otherwise stroke `Line` / `Faint`. |
| State word | x 214, 10.5 pt SemiBold | see the state table |
| Questions | 14 px after the word | `вопросы N`, 9 pt SemiBold, `Await`. Shown only while N > 0. N = questions open on the phone right now. |
| Party | right-aligned at x 544 | fraction `N/M` in mono-wide-bold 12 pt, then pips (8 px, 4 px apart, filled = seated) when M <= 8, then the word `пати` in `Dim`. The word is dropped first when row A is short of room. `Ledger`; all of it turns `Live` when the party is full. Hidden when nothing is known. |
| Sequencer | row B, x 16 .. 376 (fixed) | one 6 px tick per channel from `Start at channel` to `Max trade channel`. Visited = `LedgerLo`, the pointer = `Live`, ahead = `Line`. Stopped: visited = a `Line`/`LedgerLo` mix, pointer = `Dim`, no `Live`. **More than 60 channels: a continuous 4 px bar with a 3 px pointer instead of ticks** (the range allows 1..999). |
| Round clock | row B, right | `идёт m:ss` / `остановлен m:ss` / `пати за m:ss` exactly as the engine words it today; label 8 pt Medium `Dim`, digits mono `Ledger`. |
| Channel | row B, far right | `канал` + `N/M`, same treatment. |

State word:

| Word | Colour | When |
|---|---|---|
| `Работает` | `Live` | the loop is running and sending |
| `Ждёт окно игры` | `Ink` | the loop is running but blocked at the focus gate (from the integrator's writer snapshot, §3, §14) |
| `По кнопке` | `Ink` | idle, Manual mode on |
| `Ожидание` | `Ink` | idle |
| `Пати полная` | `Live` | the engine declared the party full |
| a fault sentence | `Fault` | Start/Stop hotkey could not be registered; the last send failed |

Data sources (all existing fields; read engine fields under `engineLock` the way `RefreshDecisionPane`
does): `running`, `chkManual.Checked`, `tradeNum`, `numTradeStart.Value`, `numMaxTrade.Value`,
`engine.Seen` / `ScreenFresh` / `Arrived` / `PartyFull` / `Config.Slots`, `engine.Elapsed` /
`ClockRunning` / `FillSeconds`, and the open-question count from `questions`. Truth notes: `tradeNum` is
the NEXT channel once a round's last step is done; `engine` does not exist until auto-invite was switched
on once — then the party and the clock are simply absent.

Repaint: `Invalidate` the rail only, never the form. Two triggers — a `RailChanged()` call at the common
tail `PackStatusCard`, and one always-on UI timer (500 ms) that re-reads the snapshot and invalidates only
when it changed. The existing 500 ms `clockTimer` runs only during a Start-initiated cycle and is not
enough.

`lblState`, `lblParty`, `lblFill`, `lblDetail`, `lblHealth` stay as fields that the engine keeps writing
exactly as today (tests read them); the rail and the status bar paint from the model and from those texts.
They are no longer visible labels: `Shell.cs BuildStatusFields` makes them, with `inpDecisions` (the whole
decision log as text), as objects that are never added to a container.

## 7. Collapse (the old Lock)

`btnLock` toggles `uiLocked`. Locked = the client becomes 560 x 96 and the pages and status bar are hidden.
The window's top-left corner does not move. In the chrome the tabs are replaced by the last typed line in
8 pt mono `Faint`.

This replaces `ApplyLock` / `LockPage`'s enable-juggling: hidden controls cannot be mis-clicked, so nothing
needs disabling. It also removes two shipped defects — locked on a non-Basic tab left no Start/Stop on
screen, and **toggling Lock during a run re-enabled Start, whose click then reset the round**. Start and
Stop enablement derives from `running` alone, in one place. Global hotkeys keep working as today.
Not persisted: the program opens expanded.

## 8. Where every control goes

Field names never change. `(new)` = a control that did not exist.

### Session — what he watches while selling

| Row | Controls |
|---|---|
| 1 | `chkInvite` captioned **`Auto-invite`** (its old sentence "Watch the game log and invite buyers" opens its help bubble) · `Party slots` `numSlots` · `Asking price` `inpAskPrice` + unit `div` · right: `Reset counters` `btnReset` (text button) |
| head | **`Decisions`** + `helpDecisions` · the round tally `позвано N/M` `зашло N` (from `lblCounters`' numbers) · right: `chkFollow` `Auto-scroll` |
| feed | the decision feed, 9 lines (§10) |
| heads | **`Waiting for a slot`** + `helpQueue` (left, 196 wide) · **`Needs an answer`** + `helpPending` (right) |
| panes | `inpQueue` · `inpPending`, 3 lines each. Empty state in Russian, `Faint` |
| last | `btnPromote` **`Hand over the party`** (left, 196 wide) · `selTopic` (placeholder `topic`) · `btnMake` **`Make a topic`** |

`lblCardNote`'s sentence moves into a help bubble. The counters card is gone; "PARTY FULL" is the rail's job.

### Messages — what gets typed

A two-item segmented control, **`Pool`** | **`Macros`**, switches two panels in the same rectangle.
`btnSave` **`Save`** sits right of it on both.

Pool:

| Row | Controls |
|---|---|
| chips | `chips[0..4]`: the active one is the only box (`Raised` + `LineHi`), filled ones `Ink`, empty ones `Faint` |
| 1 | `Slot name` `inpName` · right: `btnDup` `Duplicate`, `btnCopy` `Copy`, `btnClear` `Clear slot` as text buttons |
| 2 | `Channel command` `inpCommand` · `Chat language` `inpLang` — both belong to the ACTIVE SLOT and used to sit on another tab |
| editor | `inpMessage`, 3 lines |
| 3 | `Trade channels` `numTradeStart` `to` `numMaxTrade` · `chkRotate` `Rotate the pool` + `?` · `chkManual` `Manual mode` + `?` (their old description lines become those bubbles) |
| head | **`Typed into chat each round`** (new) |
| preview | (new) the round's steps expanded for the next channel and the active slot, exactly as they will be typed, in the BODY face — the game's chat is proportional |
| estimate | `круг N с` · `все M каналов N мин N с` from `RefreshTiming`'s arithmetic, recomputed on every relevant edit. The `Total delay` button (`btnTiming`) is removed |

Macros: `macroChips[0..4]` · `inpMacroName` (placeholder `macro name`) · `Bind` `hkMacro` · `btnRun`
`Run now` · `btnClearMacro` `Clear` · `Lines to send (text|delay in ms)` + `?` · `inpMacroSteps` ·
`btnTemplate` `Base template` · `variantButtons` `RU` / `EN`.

### Settings — a section list on the left (132 wide), one section on the right

One `Save` (the same global save) at the bottom of the list column.

| Section | Controls |
|---|---|
| `Profile` | `selProfile` · `inpProfileName` · `Save as` · `Delete` |
| `Chat and timing` | `Message tag` `inpTag` · the seven numerics with their existing captions (`numCycle`, `numOpenDelay`, `numPreSend`, `numJitter`, `numCharDelay`, `numCounter`, `numCounterStep`) · `Delay between steps (text|ms)` `inpSteps` |
| `Typing and window` | `chkClipboard` · `chkClear` · `chkClose` · `chkFocus` + `inpWindow` · `Start` `hkStart` · `Stop` `hkStop` · `chkTop` |
| `Party and screen` | `chkGameFull` · `chkScreen` · `btnCal` `Calibrate` · `lblScreen` · `chkResume` · `chkInviteBack` · `Social panel key` `inpSocialKey` · `btnCalInv` `Calibrate invites` · `chkPromote` · `inpRunner` |
| `Auto-invite` | `Game log` `inpLogPath` + `Browse` · `Classifier model` `selModel` · `API key` `inpApiKey` + `Show` · `chkApi` · `Never invite these` `inpIgnore` · the vocabulary line `lblVocab` + `btnVocab` `Edit topics and words` + `helpAnswers` |
| `Telegram` | `chkTg` · `Bot token` `inpTgToken` · `Find my chat` · `How to set up` · `chkTgDaily` · `chkTgQuestions` · `Upload log` + its `?` · `lblTg` |
| `Updates` | the version + its `?` · `btnUpdate` `Check for updates` · `lblUpdate` |

Numerics and short fields line up on the right edge of the detail column (96 wide). Long parenthetical
captions keep their words but lose the parenthesis into the bubble where a bubble exists
(e.g. `API key (stored in the config file, never in the repo)` -> caption `API key`, sentence in the bubble).

Every existing `?` bubble text is kept verbatim.

### Removed

`btnTheme`, the light palette and `ToggleTheme`; `btnTiming`; `statusCard` as a visible card; the counters
card; every ALL-CAPS section caption and its hairline; the helper lines under controls; the fill pane;
`BuildGrips` / `LayoutGrips` / `MakeGrip` and the other dead layout code.

## 9. Controls kit

Existing classes keep their names (`ShadButton`, `ShadInput`, `ShadNumeric`, `ShadCheck`, `ShadSelect`,
`ShadTabs`, `ShadScroll`, `HelpBadge`, `HotkeyBox`, `ShadCard`, `ShadTitleBar`) — tests compile against
them — and are repainted to §4. The phase that repaints them also publishes `docs/redesign/KIT.md`: the
exact helper API page authors may call. Page authors use that API and nothing else.

| Control | Look |
|---|---|
| Field (input, numeric, select, pane) | fill `Well`, 1 px `Line`, radius 3; focus = `LineHi` |
| Numeric | digits right-aligned, mono medium, `Ledger`; two small `Faint` spinner triangles |
| Select | value left, a 1.3 px `Dim` chevron right |
| Check | 14 px box, radius 2; off = `Well` + `Line`; on = `Raised` + `LineHi` with an `Ink` tick. Caption 8 px after |
| Button, quiet | no fill, 1 px `LineHi`, `Ink` Medium — the default |
| Button, text | no box, `Dim` Medium — low-stakes actions in a row (Duplicate, Copy, Reset counters) |
| Button, lever | fill `Raised` + `LineHi`; **lit** = fill `Live`. Start only |
| Button, disabled | 1 px `Line`, `Faint` |
| Tabs (chrome) | text with an underline, §5.1 |
| Segmented | a `Well` track; the active item `Raised` + `LineHi`, SemiBold |
| Help badge | 14 px circle, 1 px `LineHi`, a `Dim` `?`; behaviour unchanged |
| Pane | fill `Well`, radius 3, no stroke when read-only |

The old variants map: `Outline` -> quiet, `Ghost` -> text, `Primary` -> quiet (there is no accent),
`Destructive` -> quiet. A new variant is added for the lever.

## 10. The decision feed

Today it is a TextBox holding fixed-width lines of ~86 characters in a pane that shows ~79: by arithmetic
the tail — *what the program did* — is cut off. At 560 px it would be worse.

- `DecisionLog` keeps, next to each formatted line, the fields `Add` already receives (time, label, name,
  whisper, action, gateway/word-list). **The formatted line, the file log and every test that compares it
  stay byte-identical.**
- A new owner-drawn list paints one 18 px row per entry in four columns: time (8 pt mono `Faint`) ·
  who (9 pt Medium `Ink`; game events show `игра` in `Dim`) · the whisper in guillemets (9 pt Medium
  `Dim`, ellipsised) · what was done (9 pt `Ink`, its digits in mono `Ledger`).
- "What was done" is shown in Russian through a display-only mapper next to `RuHealth` — the engine's
  strings do not change: `invite N/M` -> `приглашён N/M`, `answer ru` -> `ответил, ru`,
  `needs answer` -> `нужен ответ` (drawn SemiBold `Hi`), `queued` -> `в очередь`,
  `ignore` -> `пропущен` (drawn `Faint`), `stop - party full` -> `стоп, пати полная`. An action the mapper
  does not know is shown as it is.
- Wheel scroll, `Auto-scroll`, click selects a row, Ctrl+C copies the selected rows as their original
  formatted lines, double-click copies one.
- `inpDecisions` stays as a hidden TextBox that keeps receiving the full text exactly as today, so the
  tests that read it are untouched.

## 11. Language

Captions: the exact English strings in §8. Read-outs and prose: Russian. New Russian strings introduced by
this redesign, complete list: `Работает`, `Ждёт окно игры`, `По кнопке`, `Ожидание`, `Пати полная`,
`вопросы`, `пати`, `канал`, `позвано`, `зашло`, `круг`, `все N каналов`, `с`, `мин`, `игра`,
`Никто не ждёт`, and the feed actions in §10. Nothing else is translated in either direction.

Shared with the overlay window (its read-outs use these words and colours, never its own). Colours: the
state word `Работает` is `Live` only while really sending, every other state word `Ink`; `Пати полная` is
`Live`; `вопросы N` is `Await` in any live status read-out and never in a list or feed row; digits are
`Ledger` mono and the words beside them `Dim` Medium; `шлюз не отвечает` is `Fault`.

| Word | Use |
|---|---|
| `очередь N` | the queue size |
| `dm N за 5 мин`, `последнее 40 с назад` | whispers: the owner's word for a whisper is «dm» (decided 2026-12-23) |
| `шлюз отвечает` / `шлюз выключен` / `шлюз не отвечает` | the gateway: the heads of the existing health phrases |
| `зашёл <ник> 12 с назад` / `вышел <ник> 12 с назад` | the last party event |
| `сегодня: групп N` | Today. Not «кругов»: a «круг» is one pass over a channel |

Decided by the owner (2026-12-23): a whisper is «dm» everywhere - the window, the overlay strip and the
Telegram day summary (which still says «Шёпотов» in Journal.cs: the integrator changes it). The hand-over
words are to come from the integrator.

## 12. What the mockup shows that is not free

| Thing | Needs |
|---|---|
| `вопросы N` | a side-effect-free count over `questions` (the value exists; it is shown nowhere on the PC today) |
| `Ждёт окно игры` | the integrator's writer snapshot (§3): "waits for the game window" |
| the feed columns | §10 |
| a fault on the Start lever | store the four results `RebindHotkeys` already computes |

## 13. Bugs this redesign fixes on the way (each gets a test)

1. Lock toggled during a run re-enables Start; a click resets the round (§7).
2. `РАБОТАЕТ` stays green while the worker is blocked waiting for the game window (§6).
3. The decision line's tail is cut off (§10).
4. The Invites heading is covered by its own help badge (a literal x inside a caption that outgrew it).
5. `PARTY FULL, press START for the next one` needs 437 px in a 298 px label.
6. "no admin" is painted like "admin" (§5.1).

Found but NOT ours: `inpSocialKey` / `inpRunner` deaf to typing — already fixed upstream in `c4bf699`.

## 14. Engine edits this redesign may make

Only these, each as small as it can be: the structured entries in `DecisionLog`; the `RailChanged()` call
at the tail of `PackStatusCard`; a read-only question count; storing `RebindHotkeys`' results. No edit to
`WorkerLoop`, `ServeInbox` or `DrainInbox`: what the typing path is doing is read from the integrator's
writer snapshot (§3). Anything else in the engine is out of scope — report it instead.

## 15. Tests

The suite reaches controls by private field name, class and method name — not by caption or position — so
wiring tests survive if names survive. Migrate in this order and keep the suite green between steps:

1. **Harden lookups on the OLD UI first** (one commit, no production change): "is a descendant of this
   page" instead of a direct-child `Contains`; the tab strip by field instead of a type walk; a help badge
   by ownership instead of position; a "this walk saw at least N controls" guard on every child loop.
   Without the guard, the edge / clip / chrome loops go green while checking nothing once controls are
   nested.
2. Fonts: update the name table; the four conditional font tests are the acceptance test for the new
   families — make them pass honestly (the `Medm` / `SmBld` names need the weight rule widened, with the
   reason in a comment).
3. Chrome + rail + `Ui.ContentBudget` together.
4. One page per commit.

Keep these RULES and re-point their inputs: nothing clips at any width; scrolling areas measure their own
content; no native `AutoScroll`; placeholders on panes taller than 80 px; a page stays within its budget;
`CaptureSettings` -> `BuildUi` round-trips; every font rule except the name table; the scrollbar maths; the
seven source-shape pins. The source-shape tests read every `src\*.cs` that declares `partial class
MainForm` (`WiringTests.Src` / `FormSrc`), not `Program.cs` alone. Traps: never name anything `panel` in a
file of the form (`ThePanelShapeIsOnlyReadUnderItsLock`); the literal `inpWindow.Inner.TextChanged` must
survive (it lives in `Page.Settings.cs`).

Add: zero `Live` pixels when stopped (render the form through the harness and count); the six fixes in §13.

## 16. Building, running, proving

- Build: the csc line in `README.md`. New source files are ADDED to that line, to `tests/run-tests.cmd` and
  to any other list, never reordered.
- Tests: `tools\quiet\` runs the suites on a private desktop with no focus, hotkeys or clipboard reaching
  the owner. A red test on pristine code under that runner is an isolation artefact: record it in
  `STATE.md`, do not "fix" the test.
- Pictures: `tools\shots\shots.ps1 -Src <tree> -Out <dir> -Label <name>` renders every tab of the real form
  to PNG without showing anything. **A UI change is not done until its PNG has been looked at next to the
  mockup.** Green tests are not evidence about pixels.
- Fonts ship as files: `fonts\*.ttf` and their OFL texts go into the release archive by an explicit list
  (the integrator adds ours), and the self-updater copies everything in the archive over the folder, so a
  self-update must deliver `fonts\*.ttf` too.
- Hand-off to the integrator: branch + hash; "full tests green after merging `feat/remote-pc-s1` at
  <their hash>", the PASS count and every SKIP; the list of controls that moved or changed caption; the
  real-window screenshots shown to the owner (paths); what was verified live and what was not.
- Done, for any phase: builds with zero warnings from our files; the quiet suite is no redder than the
  baseline in `STATE.md`; fresh PNGs exist and have been compared with `docs/redesign/mock/`; `STATE.md`
  says what changed, what was verified and how, and what is still open.

## 17. Phases

| Phase | Deliverable | Owner |
|---|---|---|
| A | tools in place (`tools/quiet`, `tools/shots`, `tools/mock`), baseline recorded, test lookups hardened | one agent, then one agent |
| B | tokens, fonts, repainted kit on the OLD layout + `KIT.md` — a valid, shippable intermediate | one agent |
| C0 | skeleton: 560 x 518, chrome, rail, status bar, collapse, three empty pages, old builders parked as reference | one agent |
| C1-3 | Session / Messages / Settings, each in its own file and its own branch | three agents in parallel, disjoint files |
| D | integration, the feed, tests, `FRONTEND.md` rewritten to match | one agent, then review |

Between phases the coordinator looks at the pictures and decides. No phase starts on an unverified one.
