# Frontend rules — poe-chat-macro / poe-craft

## Why this exists

Every screen in these apps was laid out from scratch, by hand, with raw numbers. One tab advances `y` by
eleven different amounts, each page has nine different left edges, four font sizes are in play and the accent
colour is painted on four unrelated things at once. Nothing is wrong with the tokens in `src/Theme.cs` — the
colours and fonts there are fine and Program.cs never writes a literal colour. The failure is at the call
sites: there are no layout rules, so each screen invents its own.

This document is the rules. **It is arithmetically closed**: every number a screen needs is either in a table
below or comes out of a formula below. If you find yourself inventing a number, that is a bug in this
document — report it, do not guess. (The first draft failed exactly that test: a reviewer had to invent
eleven numbers to lay out one tab and overflowed the window by 268 px. §1–§2 were rewritten to close it, and
§5 is the proof.)

Stack reminder: C# 5 / .NET Framework 4.x WinForms, in-box csc.exe, no third-party libraries, no XAML.
Controls are hand-drawn in `src/Controls.cs`, tokens live in `src/Theme.cs`, pages are built in
`src/Program.cs` with absolute `Location`/`Size`.

---

## 0. The coordinate space and the height budget

Read this before any number below. Getting the frame wrong makes every other number wrong.

| Fact | Value | Where it comes from |
|---|---|---|
| Window client size, as shipped | 681 × 1012 | `cfg.WindowWidth/Height`; both screenshots are 681×1012 at 100 DPI |
| Title bar + tab strip band | 104 | every page panel is `Location = new Point(0, 104)` (`Program.cs:915`) |
| **`ContentBudget`** | `ClientSize.Height - 104` = **908** | page panels are `Size = (ClientSize.Width, PageHeight - 104)` |
| Page coordinate origin | the page `Panel`, not the form | all `y` in this document is relative to that panel |
| `y` start | 16 (`= PageX`) | the page gutter is the same on all four sides |

**Every page coordinate in a `Build*` method is relative to its own page panel.** `y = 16` means 16 px below
the tab strip, not 16 px below the title bar.

### When a page does not fit in 908 px

Not a style question — answer it before you start laying out.

| Page kind | Over budget → do this |
|---|---|
| A page with a **primary action or a live status line** (Basic, Macros) | **Must fit.** Trim or move a section. Scrolling a page whose Save button or status card can slide out of view is a defect. |
| A page that is **only a list of independent settings groups** (Advanced, Invites) | `AutoScroll = true` is allowed. `ContentW` then loses `ScrollbarW` (20). Never put the primary action below the first screenful. |
| Either kind, over ~1.6 × budget | Split into two tabs. Ask first. |

One pane per page may be a **fill pane**: its height is `ContentBudget - Gap16 - y`, rounded down to a
multiple of 4. That is how a page ends exactly at the budget instead of overflowing it. A page has at most
one, and it is the last control on the page.

---

## 1. The scales

### Spacing (4 px grid, five values, nothing else)

Add to `Theme.cs`. Every vertical advance and every horizontal gap is one of these.

| Token | px | What it is for |
|---|---|---|
| `Gap4`  | 4  | Caption → its hairline; a label → the description line under it; chip → chip. |
| `Gap8`  | 8  | Label → its control; checkbox box → its caption; help badge → the caption it follows. |
| `Gap12` | 12 | Between two buttons in one row; padding inside a `ShadCard`. |
| `Gap16` | 16 | Page gutter; **the trailing gap of every row**; gutter between two columns. |
| `Gap32` | 32 | Air around a section break. The only large gap allowed. |

A gap larger than 32 px is a bug unless it is a sized pane (message pool, log, screen preview).

### Horizontal origins

At the shipped 681 px client width these evaluate to the numbers in the right-hand column. **Compute them,
never type them.**

| Token | Formula | @681 | What it is for |
|---|---|---|---|
| `PageX` | 16 | 16 | The one left edge. Every label, control, checkbox, hairline and left button starts here. |
| `IndentX` | `PageX + 24` | 40 | Only for a control subordinate to the checkbox directly above it. |
| `ScrollbarW` | 20 | 20 | Subtracted from `ContentW` on a scrolling page only. |
| `ContentW` | `ClientSize.Width - 2*PageX` (`- ScrollbarW` if scrolling) | 649 / 629 | Width of a full-bleed control. |
| `ColW` | `((ContentW - Gap16) / 2) / 4 * 4` — integer maths, rounds **down** to the 4 px grid | 316 | Width of the **left** column. |
| `ColRightX` | `PageX + ColW + Gap16` | 348 | Left edge of the right column. |
| `ColRightW` | `ContentW - Gap16 - ColW` — the right column absorbs the remainder | 317 | Width of the right column. |

Right edge of everything full-bleed = `PageX + ContentW` (= 665). No other x value may appear in a `Build*`
method. `ColW` is deliberately **not** `(ContentW-16)/2` — that is 316.5 at 681, and half a pixel is a defect.

### Type (three sizes, two weights, one mono)

| Token | Size | Weight / colour | What it is for |
|---|---|---|---|
| `FontTitle` | 12pt | semibold, `Foreground` | Page or window title. Once per page. |
| `FontSm` | 10.5pt | regular, `Foreground` | Body: control labels, checkbox captions, values, button text. |
| `FontSmMedium` | 10.5pt | medium, `Foreground` | Button and tab text, selected states. Must fall back to **Bold** when the Geist/Inter medium face is missing (`bodyMedium == Body`) — otherwise the weight step silently vanishes. |
| `FontXs` | 9pt | regular, `MutedForeground` | Section captions (uppercase) and description lines under a setting. |
| `FontMono` | 9.5pt | regular | Diagnostics only: the status card, the timing line, the decisions log. Never a label, never a caption, never a field holding human prose. |

**One line box for all of them: `LineH = 20`.** 10.5pt Inter has a ~19 px line box and Cyrillic descenders
(`у р ц щ`) clip at 18. Every single-line text control is 20 px tall whatever its font size — that is what
makes the vertical arithmetic below close. `Ui.Small` must stop taking a height argument.

No fourth size. No `new Font(...)` outside `Theme.cs`.

### Colour roles

Tokens are already correct in `Theme.cs`; what follows is the usage rule.

| Role | Token (dark) | What it is for |
|---|---|---|
| Page surface | `Background` #0a0a0a | The page. Settings groups get no fill. |
| Input surface | `Input` #171717 | Anything that accepts typing or selection. |
| Raised / selected | `Secondary` #262626 | Selected tab, selected pool chip, raised row. |
| Hairline | `Border` #262626 | Section rules and control outlines. A hint, not a line. |
| Accent | `Primary` #6366f1 | **Exactly one filled control ≥ `ControlHeight` per visible page**: the primary action. A ≤16 px selection glyph (check tick, radio dot) may also be `Primary` — see rule 8. |
| Primary text | `Foreground` #fafafa | Labels, values, captions. |
| Secondary text | `MutedForeground` #a1a1a1 | Descriptions, section captions, placeholders. |
| Danger | `Destructive` | Стоп / Удалить / Сбросить only. Does not count as the accent. |

### Control sizes and vertical steps

Every row obeys one law: **a row advances by its own content height plus `Gap16`.** The named steps below
are that law pre-computed for the row shapes that exist. Nothing else is a row.

| Token | px | Decomposition | What it is for |
|---|---|---|---|
| `LineH` | 20 | — | Any single line of text: label, caption, description, status line. |
| `ControlHeight` | 32 | — | Every ShadInput / ShadSelect / ShadNumeric / ShadButton / chip. |
| `ControlHeightLg` | 36 | — | The single primary action button on a page. Nothing else. |
| `CheckH` | 24 | — | Hit height of a checkbox row (16 px box, centred). Minimum hit target anywhere. |
| `SectionHeadStep` | 40 | `LineH 20 + Gap4 + (1px hairline, inside the gap) + Gap16` | Caption → first row of the section. |
| `RowStep` | **76** | `LineH 20 + Gap8 + ControlHeight 32 + Gap16` | A label-above-control row. **This is the only `RowStep`.** |
| `ControlStep` | 48 | `ControlHeight 32 + Gap16` | A bare control row with no label of its own (chip row; the input+buttons line whose label was the line above). |
| `CheckStep` | 40 | `CheckH 24 + Gap16` | A one-line checkbox row. |
| `SettingStep` | 64 | `CheckH 24 + Gap4 + LineH 20 + Gap16` | A checkbox row that carries a description line. |
| `ButtonRowStep` | 52 | `ControlHeightLg 36 + Gap16` | A button row containing the primary action. |
| `SectionBreak` | 16 | `Gap16`, on top of the previous row's own `Gap16` → 32 px of air | Last row of a section → next section's caption. |
| `PaneSm` / `PaneMd` / `PaneLg` | 96 / 160 / 240 | — | A sized text pane or scroll region. A pane row advances by `pane.Height + Gap16`. |
| `CardPad` | 12 | `= Gap12` | Inset of content inside a `ShadCard`, all four sides. |
| `StatusCardH` | 68 | `CardPad 12 + LineH 20 + Gap4 + LineH 20 + CardPad 12` | The one status card, two mono lines. |
| `ChipH` | 32 | `= ControlHeight` | A pool/slot chip. |
| `ButtonMinW` | 96 | — | Floor for any button width. |

**Widths that size to their text** (the only two; both round up to the 4 px grid):

| Thing | Width | Next sibling at |
|---|---|---|
| Button | `max(ButtonMinW, MeasureText(text, font).Width + 32)` → round up to ×4 | `prev.Right + Gap12` |
| Chip / tag | `MeasureText(text, font).Width + 24` → round up to ×4 | `prev.Right + Gap4` |

Chips never wrap. If a chip row would exceed `ContentW`, the text is too long or the count is wrong — fix
that, do not shrink the pitch.

---

## 2. The patterns

Assume `int y` is a single running accumulator per page, starting at `y = 16`.

### A settings page

```
y=16  ┌─ ОТПРАВКА ────────────────────────────────  (FontXs muted, caps, LineH)
      │  ─────────────────────────────────────────  1px Border, full ContentW
      │  <rows>                                     each row: content + Gap16
      │              ← SectionBreak (total air = 32)
      ├─ ОКНО И КЛАВИШИ ──────────────────────────
      │  <rows>
      └─  [ Сохранить ]            ← the one primary, ControlHeightLg, last
```
A page is a sequence of sections and nothing else. No free-floating row above the first section.
**There is no closing hairline.** A section break is `SectionBreak`, then the next caption with its own
hairline — one hairline per section, directly under its caption, never two rules in a row.

### A section head

```
y        ОТПРАВКА              Ui.Small(FontXs, MutedForeground, caps) at PageX, h=LineH
y+24     ─────────────────     1px Panel, x=PageX, w=ContentW, Border   (LineH + Gap4)
y+40     first row             ← SectionHeadStep
```
`Ui.Section(parent, "ОТПРАВКА", PageX, y, ContentW)` returns `y + SectionHeadStep`. A hairline with no
caption above it is a defect — not a style choice. A caption with no rows under it is a defect too.

**Section head with a trailing control** (the only thing allowed on a caption line):

```
y   РЕШЕНИЯ                                      [x] Автопрокрутка
    caption at PageX, LineH          one control, right edge flush to PageX+ContentW,
    ──────────────────────────────  vertically centred: y + (LineH - control.Height)/2
```
Exactly one control, it is a checkbox or a `Ghost` button, and the head still costs `SectionHeadStep`. This
is the legal home for the per-section switch (Автопрокрутка) that otherwise gets hand-pinned to a random x.
A control here is exempt from rule 1's two-x-values law and is the **only** exemption.

### A setting row (label above the control)

```
PageX
│ Задержка между сообщениями        FontSm, h=LineH (20)
│ ┌──────────────────────────────┐  control, h=ControlHeight, w=ContentW (or ColW)
│ └──────────────────────────────┘
                                    y += RowStep (76)
```
Label goes **above**, never to the left. Reason: a left label makes the control's x depend on the length of
a Russian string, which is exactly how we ended up with controls at x=232/248/360/438. Two-column variant:
same row drawn twice, at `PageX` (width `ColW`) and `ColRightX` (width `ColRightW`); one `RowStep` for both.

> **Advanced is the one documented exception to this.** See §7.1.

Checkbox row (the one place a caption sits to the right of its glyph):

```
[x] Через буфер обмена            16px box at PageX, caption at PageX+Ui.CheckTextStart,
                                  row height CheckH, hit area spans both
                                  y += CheckStep (40)
```

### A setting with a description

```
[x] Снова набирать выбывших              FontSm / Foreground, row height CheckH
    Проверяет состав пати каждые 5 с.    FontXs / MutedForeground, h=LineH,
                                         x = the caption's x, y = rowY + CheckH + Gap4
                                         y += SettingStep (64)
```
The description sits at the **caption's** x (`PageX + Ui.CheckTextStart` = 42), not at `PageX` — it belongs to
the caption, and aligning it under the glyph reads as a second setting. For a label-above row the
description goes under the control instead and the row becomes `RowStep + Gap4 + LineH`.

Every parenthetical currently glued into a caption — `(нужно для кириллицы)`, `(оставить чат закрытым)` —
moves to this line. This is the pattern Discord uses for every explained setting; we had none.

### An input with trailing buttons

```
Название слота                                              label, LineH
┌───────────────────────┐ [Дублировать] [Копировать] [Очистить]
└───────────────────────┘                             y += RowStep
```
Buttons are sized from their text and **packed from the right edge**: the last one's right edge is
`PageX + ContentW`, each previous at `next.Left - Gap12`. The input then runs from `PageX` to
`firstButton.Left - Gap16`. Never size the input first.

### A row with a help badge

```
Токен бота  (?)                    badge via Ui.HelpAfter only
```
`Ui.HelpAfter(parent, row, textStart, bubbleWidth, help)` places it `Gap8` after the caption and vertically
centres it on the row. No hand-computed `badgeX`, no pinning to the right edge. A help badge is for an
aside longer than ~80 characters; anything shorter belongs in a description line, because a hover-only
explanation means the page explains nothing until you point at it.

### A mixed-height row

```
[Старт F8] [Стоп F9] [Сбросить счётчики]        [ Сохранить ]
 32          32        32                         36 (primary)
```
All controls in a row **share one vertical centre**: `top = rowY + (tallest - control.Height) / 2`. The row
advances by `tallest + Gap16` — `ButtonRowStep` (52) when the primary is in it, `ControlStep` (48) when it is
not. First button at `PageX`, each next at `prev.Right + Gap12`; the primary is last and may instead be
packed to the right edge.

### A button row's variants

All buttons in one row share one variant, except the single primary (and `Destructive` for Стоп). `Ghost` is
only for a button alone on its row or in the section-head trailing slot — a borderless button among outlined
ones reads as disabled. That is live in `ours-basic.png`: `Очистить` has no outline while its two siblings do.

### A primary action

One `Primary` button per page, placed last in its row, `ControlHeightLg`. Everything else is `Outline` or
`Ghost` at `ControlHeight`. If a page can change persisted settings it must have one, and it says
`Сохранить`.

### An empty state

```
┌─────────────────────────────────┐
│  Здесь появятся решения по      │  FontXs, MutedForeground, centred in the pane
│  входящим сообщениям после      │
│  запуска макроса.               │
└─────────────────────────────────┘
```
The empty state has **no height of its own** — it is drawn inside a pane that already has one (`PaneSm/Md/Lg`
or the fill pane), centred both ways by `Ui.Empty` / `SetPlaceholder`. Any pane taller than 80 px must have
one, with a sentence saying what will appear there and what to do now. An empty black box is not shippable.

### A long diagnostic line

```
ОЖИДАНИЕ · канал 1 · n 1 · циклов 0 · отправлено 0
горячие клавиши F8 / F9 · шлюз отвечает
```
`FontMono`, inside the single status `ShadCard` (`StatusCardH`, `CardPad`): line 1 `Foreground`, line 2
`MutedForeground`. One card per page for this, never nested in another card. **Two lines, no more** — a third
diagnostic goes in the log pane, not in the card. Separator between fields is ` · `.

---

## 3. The rules

Each one is checkable against a screenshot or a grep.

1. Every left edge on a page is `PageX` (16) or `ColRightX`. The only third is `IndentX` (40) for a control owned by the checkbox above it. The one exemption is the section-head trailing control, flush right to `PageX + ContentW`.
2. A `Build*` method contains no literal number inside `new Point(...)` or `new Size(...)`. Every coordinate is a token, a §1 formula, or `prev.Right + Gap12`.
3. Vertical position comes from one running `int y` per page, advanced only by a named step from the §1 table or by `control.Height + Gap16`. No `y += <literal>`. No absolute y.
4. Every step and every width is a multiple of 4. Text-derived widths round **up** to ×4, `ColW` rounds **down**.
5. No vertical gap exceeds 32 px unless it is a sized pane. A section that looks empty is fixed with content, never with air.
6. Every group between two hairlines has a visible `Ui.Section` caption, and no two hairlines are adjacent.
7. Labels sit above their control. Only a checkbox caption sits beside its box. (Advanced: §7.1.)
8. Exactly one `ShadVariant.Primary` filled control **≥ `ControlHeight`** is visible per page, and it is the primary action. Tabs and pool chips select with `Secondary` fill + `Foreground` text. A selection glyph of ≤16 px — a check tick, a radio dot — may be `Primary`; the reference does exactly that (blurple appears on the Mic Test button *and* on the selected radio dot).
9. One control height: 32. One exception: 36, for that single primary button.
10. Mono is a property of content, not of the control. `ShadInput` gets a `Mono` flag defaulting to false; `multiline` must not imply mono. The message pool holds human text → `FontSm`.
11. Every clickable control has height ≥ `CheckH` (24) and a hit area spanning glyph + caption.
12. No label carries its own `+4/+5/+6/+8/-2` nudge. Vertical centring is `rowY + (ControlHeight - LineH) / 2` = 6, computed once in `Ui.RowLabel`.
13. No control's width is derived from `ClientSize` at build time. Anything width-dependent is recomputed in `LayoutBasic`/`LayoutAdvanced`. Checkboxes are sized with `Ui.FitCheck`.
14. `Card` + border is used only for the status card and for a scrollable content region, maximum two per tab. Settings groups get no fill and no border. A card is never nested in a card.
15. A chip or tag sizes to its text (§1 width table), next at `prev.Right + Gap4`. No fixed 60/66 pitch that clips names.
16. Every owner-drawn control paints a disabled state (`Muted` fill, `MutedForeground` text). Locking is a property (`Ui.SetLocked(page, bool)`), never `if (c is ShadCard)` type-sniffing in Program.cs.
17. `Theme.Font*` hand out cached instances and are never constructed inside `OnPaint`. (Measured: this is not a GDI handle leak — handle counts end identical over 200,000 repaints — but it was five finalizable objects per repaint and 44% more gen-0 collections. The cache owns them for the life of the process and nothing disposes them.)
18. Never write a literal colour or `new Font(...)` outside `Theme.cs`. (Already true — keep it true.)
19. A page's final `y` lands at or under `ContentBudget`. Check it before you build, not after (§0).

**Before building a new screen**, these must exist in `Ui`: `Row(parent, label, control, ref y)`,
`SettingRow(parent, label, description, control, ref y)`, `CheckRow(...)`, `RowLabel(...)`,
`ButtonRow(parent, ref y, params ShadButton[])`, `Empty(parent, text, x, y, w)`, `FillPaneHeight(y)`.
Without them the rules above are not enforceable and the screen will drift again.

---

## 4. Copy rules

- **Two languages, split by what the string is. The owner decided this, after a translation he never asked for put the whole interface into Russian.** A **control caption is English**: tab names, buttons, checkbox and radio captions, field labels, section captions, placeholders. The **prose he reads is Russian**: help-badge bubbles, the one-line descriptions under a setting, empty states, the decision feed and its log lines, status notes («Экран: ...», «Пати собрана за ...») and the Telegram messages. The line is the control versus the sentence: if he clicks it or it names a box, it is English; if he reads it to understand something, it is Russian. When Russian prose quotes a control, it quotes the English caption as drawn: `нажми "Find my chat"`.
- Sentence case everywhere except section captions, which are UPPERCASE in `FontXs` muted. No Title Case.
- No exclamation marks. No emoji.
- **A label names the thing**, in two to four words, no parenthetical: `Delay between messages`, not `Delay between messages (ms, random jitter)`. Units go in the control's suffix or the description.
- **A description says what it does to the user**, one line, ends with a full stop: `Проверяет состав пати каждые 5 секунд и приглашает выбывших.` It must fit one line at `ContentW` in `FontXs`; if it does not, it is a help badge instead.
- **A help badge carries the aside that does not fit** — a caveat, a cost, a reason: `Нужно для кириллицы: PoE не принимает её посимвольным вводом.`
- **An empty state says what will appear and what to do now**, one or two sentences: `Здесь появятся решения по входящим сообщениям, когда макрос запустится.` / `Напиши сюда сообщение. {t} — номер торгового канала, {n} — счётчик.`
- **An empty slot chip reads as its number**: `Slot 3`, never `—` or a blank. A named slot shows its name.
- **A button is a verb**: `Save`, `Calibrate`, `Check for updates`. Not `Calibration`.
- **A status line is a state, not a sentence**: `ОЖИДАНИЕ`, `РАБОТАЕТ`, `ОСТАНОВЛЕН`.

---

## 5. Worked example — the Basic tab, every number traced

This is the acceptance test for this document: a whole tab laid out with **zero invented numbers**. Every
value cites the token it came from. Reproduce it before changing §1.

Frame: client 681×1012 → `ContentBudget` 908, `PageX` 16, `ContentW` 649 (Basic does not scroll),
`ColW` 316, `ColRightX` 348, `ColRightW` 317, right edge 665.

| y | Control | x | w | h | Advance |
|---|---|---|---|---|---|
| 16 | `ПУЛ СООБЩЕНИЙ` caption | 16 | 649 | 20 | |
| 40 | hairline | 16 | 649 | 1 | `SectionHeadStep` 40 |
| 56 | 5 slot chips, text-sized, next at `prev.Right + Gap4` | 16 | ≤649 | 32 | `ControlStep` 48 |
| 104 | label `Название слота` | 16 | 649 | 20 | |
| 132 | input, `PageX` → `firstButton.Left - Gap16` | 16 | 313 | 32 | |
| 132 | `[Дублировать][Копировать][Очистить]`, packed right to 665 | 345 | 320 | 32 | `RowStep` 76 |
| 180 | message pool pane (`PaneSm`) + placeholder | 16 | 649 | 96 | `96 + Gap16` = 112 |
| 292 | *(`SectionBreak` → 32 px of air in total)* | | | | 16 |
| 308 | `ОТПРАВКА` caption; hairline at 332 | 16 | 649 | 20 | `SectionHeadStep` 40 |
| 348 | `[x] Ротация пула` | 16 | fit | 24 | |
| 376 | desc `На каждом канале берёт следующий заполненный слот.` | 42 | 623 | 20 | `SettingStep` 64 |
| 412 | labels `Макс. номер канала` / `Начальный канал` | 16 / 348 | 316 / 317 | 20 | |
| 440 | two `ShadNumeric` | 16 / 348 | 316 / 317 | 32 | `RowStep` 76 |
| 488 | `[x] Ручной режим` | 16 | fit | 24 | |
| 516 | desc `F8 отправляет один цикл и переходит к следующему каналу.` | 42 | 623 | 20 | `SettingStep` 64 |
| 552 | *(`SectionBreak`)* | | | | 16 |
| 568 | `УПРАВЛЕНИЕ` caption; hairline at 592 | 16 | 649 | 20 | `SectionHeadStep` 40 |
| 608 | `[Старт F8][Стоп F9][Сбросить счётчики]` at 32 h, shared centre; `[Сохранить]` 36 h packed right to 665 | 16 … 665 | text-sized | 36 | `ButtonRowStep` 52 |
| 660 | status `ShadCard`, two `FontMono` lines inset by `CardPad` | 16 | 649 | 68 | `68 + Gap16` = 84 |
| 744 | *(`SectionBreak`)* | | | | 16 |
| 760 | `РЕШЕНИЯ` caption; trailing `[x] Автопрокрутка` flush right to 665, centred at `760 + (20-24)/2` | 16 / right | 649 | 20 | |
| 784 | hairline | 16 | 649 | 1 | `SectionHeadStep` 40 |
| 800 | decisions log — **fill pane**: `908 - Gap16 - 800 = 92` | 16 | 649 | 92 | `92 + Gap16` = 108 |
| **908** | **page bottom** | | | | |

**Invented numbers: 0.** **Total height 908 against `ContentBudget` 908 — fits, 0 px slack.**

Two things the table makes visible:
- The old `Ui.Small("Decisions - " + Health(), …)` line has no row of its own any more. Gateway health is the
  status card's second mono line — that is what the card is for, and it is on screen whichever section you
  are looking at.
- 0 px of slack means the fill pane is doing its job, not that the page got lucky. Add a row to Basic and the
  fill pane shrinks by that row; push it below `PaneSm` (96) and the page must drop something instead (§0).
  The pane is the shock absorber; the budget is not negotiable.

---

## 6. Checklist — run before calling a screen done

Open the screen, screenshot it, and answer yes to all twelve.

1. Are all left edges `PageX` / `ColRightX` (plus at most one 40 px indent and one right-flush section-head control)?
2. Does every section have a visible uppercase caption above its hairline, with no two hairlines adjacent?
3. Is every label directly above its control, `Gap8` away?
4. Is there exactly one accent-filled control ≥ 32 px, and is it the primary action?
5. Are all controls 32 px tall, except the single 36 px primary?
6. Is there no blank vertical gap bigger than 32 px outside a sized pane?
7. Is every explained setting explained on the page (description line), not only on hover?
8. Does every pane taller than 80 px show placeholder text when empty?
9. Is every visible string Russian, sentence case, no exclamation marks?
10. Is monospace used only in the status card and the log?
11. Does the diff contain zero literal numbers in `new Point`/`new Size` and zero `y += <literal>`?
12. Does the page's final `y` land at or under `ContentBudget` (908)? Put the number in the commit message.

---

## 7. Decisions the owner asked about — settled here

### 7.1 Label above, not label-left. Advanced is a named exception with a costed retrofit.

**The rule is label-above** (§2). It is the single change that makes one left edge possible, which was the
original complaint; it is what the reference does; and a fixed label column (`AdvColX = 360`) spends over half
of a 681 px window on labels while still leaving the control x hostage to the longest Russian caption.

**But Advanced ships label-left today** (commit `a893b95`, `AdvColX = 360`), and it is correct and consistent
*within itself*. So:

> Advanced keeps label-left until it is retrofitted. It is the **only** page allowed to. A new page, and any
> page touched after this document landed, is label-above. Do not half-convert Advanced.

Retrofit cost, so the owner can schedule it rather than discover it:

| Item | Size |
|---|---|
| Placement helpers to rewrite | 2 (`AddRow`, `AddCheck`, `Program.cs:3162-3190`) |
| Call sites they cover | 12 |
| Rows placed by hand that must also move | ~8 (`Program.cs:1269-1318`) |
| Height change | each labelled row goes 36 → 76, so ~12 rows × 40 = **+480 px**; `AdvancedHeight` 1032 → ~1512 |
| Does it still fit? | No — and it does not need to. Advanced already has `AutoScroll = true` and is a pure settings list, which §0 permits. |
| Effort | One session. No engine change, no new control. |

### 7.2 What happens to `AdvRowStep` / `AdvCheckStep` / `AdvSectionGap` / `AdvColX`

They stay in the code and keep working — deleting them now would mean rebuilding Advanced a second time in
one day. They are **frozen**: no new call site may use them, and they are marked in the source as the
Advanced-only legacy scale.

| Legacy const | Value | Fate at retrofit |
|---|---|---|
| `AdvPadX` | 16 | → `PageX` (same value; a pure rename — do it now) |
| `AdvRowStep` | 36 | → `RowStep` 76 (the label moves above the control) |
| `AdvCheckStep` | 30 | → `CheckStep` 40, or `SettingStep` 64 where a description is added |
| `AdvSectionGap` | 22 | → `SectionBreak` 16 on top of the row's own `Gap16` = 32 |
| `AdvColX` | 360 | **Deleted.** No control column survives label-above. |
| `AdvancedHeight` | 1032 | → recomputed from the row steps; the page scrolls either way |

`AdvPadX → PageX` is worth doing immediately and on its own: 33 call sites, identical value, zero visual
change, and it removes one of the two competing names for the one left edge.

---

## 8. What this document does NOT cover

Silence here is not permission — ask before inventing.

- **Animation, transitions, hover choreography.** None exist; do not add any.
- **Deriving page height from content, or replacing absolute positioning with a layout container.** §0 gives a fixed budget and a fill pane instead, which is enough to build a screen. A real layout engine is a rewrite — do not start it opportunistically.
- **Light theme.** Tokens exist, the screens are only checked in dark.
- **DPI scaling above 100%.** Untested; all pixel values here assume 100% at the 681×1012 client size.
- **Dialogs, modals, toasts, context menus, tooltips** other than the existing `HelpBadge` bubble.
- **Tables, lists, trees, progress bars, sliders, radio groups.** No control exists for these; adding one means designing it, which means asking first.
- **Icons.** There are none and none are specified.
- **The window chrome (`ShadTitleBar`) and the tab strip.** Out of scope on purpose: two controls built once, not a surface that drifts per screen, and they sit outside the page panel (the 104 px band in §0). Revisit only if the tab strip gains a fifth tab or the Lock/Light pair grows.
- **poe-craft specifics.** This document is the shared frontend contract; anything craft-specific belongs in that repo's own doc and must not contradict this one.
