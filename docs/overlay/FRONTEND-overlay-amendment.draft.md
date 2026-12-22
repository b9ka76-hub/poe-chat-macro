DRAFT 2 for owner approval (gate G3); written against docs/REDESIGN.md of the redesign branch; not part of any spec until approved.

# The overlay surfaces — contract, draft 2

Three windows over the game — the **chat overlay**, the **breakdown window**, the **party strip** — and the
**Widgets** page of the main window. Tokens are named as REDESIGN.md names them; a bare § points into it.
**(D n)** = the recommended answer to open decision n of `docs/FRONTEND-overlay-decisions.draft.md`, not settled
until the owner says yes. **(after KIT)** = waits for `docs/redesign/KIT.md`. **NEW** = a token this text adds.

```
┌────────────────────────────────────────────────────────────────────────────────────┐
│ [x] Mine  [x] Whispers out  [x] Whispers in  [x] Trade         Show all   Hide all │  filter bar
├──────────────────────────────────────────────────────────────────────────────┬─────┤
│ $ Seller: WTS divine orbs, any amount                                        │     │  plain row
│ @From Buyer: hi, is there still a spot?                     [+] [↩] [↩+] [≡] │  ▐  │  whisper, line 1
│     BUY  gw  приглашён 3/5                                                   │     │  its verdict line
└──────────────────────────────────────────────────────────────────────────────┴─────┘
```

## 1. Frame and tokens

| Fact or token | Value | Source |
|---|---|---|
| Chat overlay, default client bounds | x 0, y 560, 702 × 270 | the game's chat box, tabs and input line included; 1920×1080, 100% DPI |
| Control row, and every pressable cell | `Theme.ControlHeight` (28); the least hit target anywhere is `Kit.CheckH` (24) | §4.4; the redesign's author, 2026-12-23: least hit target 24, rows and buttons 28 |
| Feed viewport | under the filter bar: `W − Ui.ScrollbarW` × `H − ControlHeight` | 242 high by default; `ScrollbarW`'s value (after KIT) |
| Text column | `Gap8` → `W − Ui.ScrollbarW − Gap8` | |
| Minimum client size | the filter bar's packed width × `5 × ControlHeight` (140) | computed, never typed |
| Feed step `Small` | `Theme.FontXs` (8 pt), row `Ui.LineHXs` 16 | 15 whole rows in 242 px |
| Feed step `Medium` (default) | `Theme.FontSm` (9 pt), row 18 — the list line of §4.4 | 13 whole rows; the line's kit name (after KIT) |
| Feed step `Large` | `Theme.FontLg` (10.5 pt), row 20 — the head line of §4.4 | 12 whole rows; the line's kit name (after KIT) |
| **NEW** `Theme.FontLg` | IBM Plex Sans Regular 10.5 pt, cached | largest feed step; 10.5 pt exists only SemiBold |
| **NEW** `Ui.LineHXs` | 16 | line box of 8 pt feed text |
| **NEW** `Ui.BreakdownW` | 420 | same width as the help bubble |

## 2. The rules

**All three windows**
- O1. Borderless, `TopMost`, off the taskbar, never activated — `ShowWithoutActivation` plus `WS_EX_NOACTIVATE`,
  as the help bubble does (§9: its behaviour is unchanged). Nothing in them is a tab stop; no select, numeric or
  hotkey box appears in them. The reply field (O12) alone takes the keyboard, and only while it is open.
- O2. Surface: `Ground` fill, 1 px `Line` outline, square corners (§4.1). Text is `Ink`; marks and labels `Dim`,
  drawn Medium (§4.3); placeholders, empty states and disabled things `Faint`. Hover and press are a stroke or
  fill step, never a hue (§4.2.5). `Primary`, `Success` and `Destructive` appear nowhere (§4.2.6).
- O3. The palette never changes at run time, so nothing repaints for a theme. The windows re-read their settings
  on one event only: the form's `SettingsLoaded` (a profile load), which the redesign adds.
- O4 **(D6)**. Placement ban: none of the three may rest on an occupied party-panel row (`PanelShape`) or on the
  leader-notice stack (`Promote.LeaderNotices`). While a drag or resize overlaps one, the window's outline is
  `Fault`, not `Line` — the fault is current exactly that long (§4.2.4); on release the window returns to its
  last allowed bounds.

**The chat overlay**
- O5. Opaque. It opens at the default bounds and remembers where it was left. Move: drag any point that is not
  clickable. Resize: drag an edge or corner (a `Gap8` band, no drawn grip), never below the minimum size;
  resizing never changes the font.
- O6 **(D7)**. Filter bar: one row high, its bottom edge a 1 px `Line`. Four kit checks (§9) — `Mine` (my own
  lines), `Whispers out`, `Whispers in`, and the selected channel's name, `Trade` or `Global` (everyone else's
  lines) — from `Gap8`, `Gap12` apart. Two text buttons (§9), `Show all` and `Hide all`, packed right to
  `W − Gap8`. A change is live and is not saved here; the defaults live on the Widgets page. The packed bar must
  fit 702 px — measure it (after KIT).
- O7 **(D2)**. The feed font is one of the three steps of §1, a saved setting chosen on the Widgets page; no free
  scaling. The 16 and 20 px rows ship only after a screenshot shows `у р ц щ` unclipped in them; a step that
  clips is dropped, not squeezed.
- O8 **(D4)**. The feed is one owner-drawn surface: a row is an object, not a child control. It is bottom-anchored
  — a partly visible row is clipped at the top only. A row reads `mark name: text`, with the game's own mark (`#`
  global, `$` trade, `@From` / `@To` whisper): mark `Dim`, name and text `Ink`. An incoming whisper row is drawn
  in `Hi`, the row that wants a second look (§4.1), and has no fill. Text wraps inside the text column and is
  never cut with `…`; continuation lines start at `Gap8 + Gap16`. Row height = lines × the step's row.
- O9. One wheel notch scrolls `ShadScroll.WheelStep`. At its end the feed follows new rows; scrolled up, it holds
  its place. Empty state, centred, `Faint`: `Здесь появятся сообщения чата, как только игра их покажет.` With
  every filter off: `Все фильтры выключены. Нажми "Show all".`
- O10 **(D1)**. Line 1 of an incoming whisper row is `ControlHeight` tall and carries four glyph cells, flush
  right to the text column's edge, `Gap4` apart — a block `4 × ControlHeight + 3 × Gap4` = 124 wide; the
  message's text ends `Gap8` before it on every line. The cells are the chrome's (§5.1): `ControlHeight` square,
  glyphs drawn as 1.3 px `Dim` lines, never typed (§4.3); hover: an outlined cell's outline steps `Line` →
  `LineHi`, a text-only cell's glyph steps `Dim` → `Ink` — `Raised` never marks hover; open — `Raised` +
  `LineHi`; disabled — `Faint`. `+` invites; `↩` opens the reply bar; `↩+` opens it, and sending also invites;
  `≡` opens the breakdown window. English tooltips in the help bubble's look, each the caption moved off its
  button: `Invite`, `Reply`, `Reply and invite`, `Breakdown`.
- O11 **(D3)**. The verdict line is the last line of an incoming whisper row: at `Gap8 + Gap16`, one row high,
  blank until the verdict arrives. Three separately drawn runs, `Gap8` apart: the label as
  `DecisionLog.LabelText` prints it, `Dim`; the source, `gw` or `wl`, `Faint`; the action through the decision
  feed's display mapper, drawn as that feed draws it (§10) — `Ink`, its digits mono `Ledger`, `нужен ответ`
  SemiBold `Hi`, `пропущен` `Faint`. No hue ever marks a verdict: `Await` is banned from rows, which outlive the
  truth (§4.2.3), and `Live` belongs to the sender (§4.2.2).
- O12 **(D5)**. The reply bar: `↩` or `↩+` opens it along the bottom edge of the window, one row high, and the
  feed viewport gives up that height. `@Name` in `Dim`, left of a kit field (§9: `Well`, 1 px `Line`, focus
  `LineHi`) that runs to `W − Gap8`; placeholder `Enter to send, Esc to cancel`. For a `QUESTION` with a topic
  it opens holding the topic's ready answer, caret at the end. Enter sends, Esc cancels; both close the bar and
  hand the keyboard back to the game. Opening another reply replaces it.
- O13 **(D9)**. The scrollbar column, `Ui.ScrollbarW` wide, is always reserved, so text never reflows. Nothing is
  painted while the cursor is outside the overlay window or the content fits. Cursor over the window: thumb
  `Line`; over the column, or dragging: thumb `LineHi` — a stroke step, no hue (§4.2.5), and instant. Thumb
  geometry is the kit's `ShadScroll` (after KIT).

**The breakdown window**
- O14. Opened by `≡`, one at a time, closed only by `Save` or `Cancel`. Width `Ui.BreakdownW`, content inset
  `Gap12`, height from the content. It sits `Gap8` right of the overlay (left of it if that leaves the screen),
  its top at the row's top, kept inside the work area.
- O15. Rows, top to bottom, `Gap12` apart: the whisper in full, `Ink`, wrapped, on 18 px lines; `Words` — label
  above (a multi-line pane, §4.4), one chip per word, wrapping; `Side` — label left, chips (O16); `Match` —
  label left, the kit's segmented control (§9), `Whole word` | `Fragment`, `Whole word` first; the preview
  (O17); `Cancel` and `Save`, both quiet buttons — there is no primary (§9) — packed right. `Save` is disabled
  until a word and a side are chosen.
- O16 **(D8)**. Chips look as the Pool chips do (§8): the selected one is the only box, `Raised` + `LineHi`; the
  rest are plain `Ink` text; `ControlHeight` high, `Gap4` apart. A word chip that would pass the content's right
  edge starts a new row. Select one word or two adjacent words; a click on any other word starts over. The
  palette has no hue for "invite" and "do not invite" (§4.2.6), so `Side` is two captioned groups: `Invite` —
  `Buy`; `Do not invite` — `Junk`, `Thanks`, `Selling to me`. One chip of the four is selected.
- O17. Preview, four 18 px lines, always: line 1 `Ловит 12 из 340.` — words `Dim`, digits mono `Ledger`; lines
  2–4, `Ink`: up to three caught phrases, one line each, ellipsised. Before a word is chosen line 1 reads
  `Выбери слово или два соседних.` in `Faint`.

**The party strip**
- O18 **(D10)**. Text and digits only — no button, no input, no scrollbar: the rail's read-outs (§6) as a window,
  repainted as the rail is — only when its snapshot changed. Shown while `Show party strip` and at least one
  item are checked (O22). Items stand in the order of O19 on one line, `Gap16` apart, no middle dots (§4.3); an
  item that would pass 702 px starts the next line and is never split. Lines are 20 px (the head line of §4.4),
  `Gap4` apart, inset `Gap12` left and right and `Gap8` top and bottom; the window sizes itself. Drag it by any
  point. Default place: left edge x 0, bottom edge `Gap8` above the first party-panel row (x 0, y 0 until the
  panel is calibrated). Place and checks are saved with the settings and the profile.
- O19. The items — the check's caption on the Widgets page, and what the strip shows:

  | Check | Read-out |
  |---|---|
  | `Party` | the rail's party (§6): the fraction, the pips, `пати` |
  | `Round` | the rail's clock (§6): `идёт 4:12` / `остановлен 4:12` / `пати за 3:10` |
  | `Invited` | the Session tally (§8): `позвано 4/5` `зашло 3` |
  | `Queue` | `очередь 3` |
  | `To answer` | `вопросы 1`, only while a question is open (§6) |
  | `Spam` | the rail's state word (§6): `Работает` / `Ждёт окно игры` / `По кнопке` / `Ожидание` / `Пати полная` |
  | `Whispers` | `лички 12 за 5 мин` `последняя 40 с назад` |
  | `Gateway` | `шлюз отвечает` / `шлюз выключен` / `шлюз не отвечает` |
  | `Today` | `сегодня: групп 6` `позвано 28` `в среднем 3:05` — "групп" as in `src/Journal.cs:210` |
  | `Last event` | `зашёл Ник 12 с назад` / `вышел Ник 12 с назад` |
  | `Handover` | words not defined yet — waits for the neighbour window (after KIT) |

- O20. Colour, by §4.2 as its author applies it to a live read-out. Words beside digits: `Dim`, Medium. Digits:
  mono, `Ledger`; the party fraction turns all `Live` once the party is full. `Работает` — `Live`, only while
  sending really runs — and `Пати полная` — `Live`; the other state words `Ink`. `вопросы N`: `Await`, only
  while a question is open. `шлюз не отвечает`: `Fault`; any other gateway state `Dim`. A nick: `Ink`. Faces and
  sizes are the rail's (§6); their token names: (after KIT).

**The Widgets page**
- O21. `Widgets` is the fourth tab: one more line in `RegisterPages` (`src/Shell.cs` on `rd/base`), with its
  own `BuildWidgets` in its own file. It is laid out as the Settings page is (`src/Page.Settings.cs`): the
  section list `Kit.Nav` on the left, ONE section on the right in (`Kit.SectionX`, 0, `Kit.SectionW`,
  `Kit.PageH`); a section that does not fit 398 px scrolls inside itself — the page never scrolls whole and the
  window never grows (§5). Rows are `ControlHeight` high at the long-list pitch, 28 + 2; labels sit left of
  their control; no helper sentence under a control — it goes into the `?` bubble. Helper calls: (after KIT).
- O22. Sections, in this order. `Overlay`: check `Show overlay`, its `?` bubble holding the owner's hint whole —
  `Чтобы оверлей лёг ровно на чат, в настройках интерфейса игры поставь Chat Box Height в минимум и Chat Font
  Size = Small.`; `Channel` (select); `Character name` (field); `Feed size` (segmented: `Small` | `Medium` |
  `Large`); `Reset position` (text button). `Default filters`: the four checks of O6, in two columns.
  `Party strip`: check `Show party strip`; the eleven checks of O19 in two columns, `Party` and `Round` on by
  default; `Reset position` (text button). `Learned`: O23.
- O23. The learned list is a `Well` pane, radius 3 (§9), of rows `ControlHeight` high: the learned word or pair
  and its side in `Ink`, a text button `Undo` at the right. At least four rows are visible at once. Empty state,
  `Faint`: `Здесь появятся слова, которым ты научил разбор в оверлее.` `Learned` is its own section, so the
  list is the only thing in it that scrolls. The page's settings go through the same global `Save` as §8.

## 3. What these windows override in REDESIGN.md, and why

1. §4.4 "client size fixed", §5 "nothing stretches" — the chat overlay is resizable and its feed fills it; the
   party strip sizes itself. The owner wants the chat covered at 702 × 270 and the window enlarged or reduced.
2. §4.4 "list line 18 px" and the size table of §4.3 — the feed adds a 16 px row at 8 pt and a 20 px row at
   10.5 pt regular (`Theme.FontLg`): the owner's three-step font scale.
3. §4.4 "row height 28 for every single-line control" — a feed row is a list line (16 / 18 / 20), not a control;
   only its glyph cells are 28. Wherever something in a compact row is clickable, its hit zone spans the
   row's full height and is never under 24 px (`Kit.CheckH`) — a rule of the overlay windows only.
4. §9 "help badge: behaviour unchanged" — the same bubble also carries a glyph cell's English caption, and four
   glyphs are drawn beyond the chrome's three (§5.1).
5. §4.2.3 as worded ("only in the rail") — the party strip shows `вопросы N` in `Await`. The redesign's author
   (2026-12-23) widens §4.2.3 to "any live state read-out, never a list or feed row", and §4.2.2 to "no `Live`
   pixel while sending stands AND the party is not full" (`RailModel.IsLive` = Running || PartyFull). Both
   go into REDESIGN.md when the branches meet; the author also records these overrides as overlay rules in §3.

## 4. New Russian strings — they extend the "complete list" of §11

The two empty states of O9; `Ловит N из M.` and `Выбери слово или два соседних.` (O17); the hint of O22; the
empty state of O23; and in the strip: `очередь`, `лички N за 5 мин`, `последняя N с назад`, `шлюз отвечает`,
`шлюз выключен`, `шлюз не отвечает`, `сегодня: групп N`, `в среднем`, `зашёл`, `вышел`, `назад`. Every other
word is the rail's, the Session tally's or the decision feed's own (§6, §8, §10, §11).
