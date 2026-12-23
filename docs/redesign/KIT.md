# KIT.md - the page author's manual

The only API a page builder uses to put controls on a page. Contract: `docs/REDESIGN.md` sections 4 and 9.
Pixels: `tools/mock/Mock.cs`. Code: `src/Kit.cs` (helpers, labels, readout, segmented, nav, drawing
primitives) and `src/Controls.cs` (the `Shad*` controls).

Rules that hold for every page:

- Page code uses `Kit.*` to create controls, `Theme.P.<token>` for a colour and `Theme.Font<Role>` for a
  face. Never a literal `Color`, never `new Font`, never `Ui.*` or `Fits(...)`, never your own `OnPaint`.
- The window is a fixed 560 x 518; a page is 560 x 398 (`Kit.PageH`) and nothing scrolls or stretches.
  Coordinates are relative to the page panel. Content runs from `Kit.PadX` (16) to `Kit.PadX + Kit.ContentW`
  (544); the first row's top is `Kit.PadY` (12).
- Captions are English, read-outs and prose Russian (REDESIGN.md section 11). Every existing `?` text is kept
  verbatim.

## 1. The row rule

A row is `Kit.RowH` = 28 px tall and the `y` you pass is its TOP. Every helper centres what it draws in that
row, so a caption, a field, a check box and a button given the same `y` share one baseline. Text sits on the
mock's baseline - its cap height centred in the box (`Mock.cs Base()`): in a 28 px row the baseline is
`y + 18` for 9 pt and 8 pt text; on a 20 px head line it is `y + 14`. WinForms' own label centring reads
1-2 px high, which is why every kit label is a `KitLabel` (a `Label` subclass that paints on that baseline).

| Pitch | Value | Where |
|---|---|---|
| `Kit.FormPitch` | 36 (28 + 8) | rows of a form |
| `Kit.ListPitch` | 30 (28 + 2) | a long settings list |
| `Kit.HeadH` / `Kit.HeadStep` | 20 / 24 | a head's own line / head top to the first row under it |
| `Kit.LineH` / `Kit.MonoLineH` | 18 / 16 | one line of a list pane / of a mono pane |
| gaps | `Gap4`, `Gap8`, `Gap12`, `Gap16` | nothing else |

Labels sit LEFT of their control on the same row. Only a multi-line pane takes its label (a `Head`) above.
A helper sentence under a control does not exist: it goes into that control's `?` bubble.

Measuring: `Kit.TextW(s, font)` is the advance of `s` (where the next glyph starts), exactly `Mock.cs Wd()`.
So the mock's arithmetic carries over one to one: `x += Kit.TextW("Party slots", Theme.FontBodyMedium) + 8`.
`Kit.Right(c)`, `Kit.Bottom(c)` are a control's right and bottom edges; `Kit.InkRight(c)` is where its INK
ends (a check box's or label's caption) - use it, not `Right`, to put something after a caption.

## 2. Helpers

| Helper | Draws | Notes |
|---|---|---|
| `Kit.Head(page, text, x, y)` | 9.5 pt SemiBold `Ink` on a 20 px line | sentence case, no hairline |
| `Kit.Caption(page, text, x, y)` | 9 pt Medium `Dim`, 28 px row | the label left of a control; width = its text + 2 |
| `Kit.Unit(page, text, x, y)` | same as Caption | `div`, `to`, `ms` after a control |
| `Kit.Value(page, text, x, y, w)` | 9 pt Regular `Ink`, fixed width w | cut with `...` when too long (a path, a version) |
| `Kit.Note(page, text, x, y, w, h)` | 9 pt Medium `Dim`, wraps in w | prose the program writes (`lblScreen`); first line on the row baseline when there is room; `Kit.NoteHeight(text, w)` says how tall it must be |
| `Kit.Readout(page, x, y, h, parts...)` | words Medium `Dim`, digits mono `Ledger` | parts alternate word, digits, word, digits; 5 px word -> digits, 12 px digits -> word; resizes its width; update with `SetParts(...)` |
| `Kit.Input(page, x, y, w, placeholder)` | `Well`, 1 px `Line`, radius 3; text 9 pt `Ink` 8 px in | placeholder `Faint` Medium; hover / focus stroke `LineHi`. Name it `inp*`; listen to `inp.Inner.TextChanged`, never `inp.TextChanged` |
| `Kit.Pane(page, x, y, w, h, mono, readOnly)` | `Well`, radius 3; stroke `Line` unless read-only | text 10 px in, first line 6 px down (8 for a 9.5 pt face); mono = `FontStamp` (templates, step lists); `pane.SetPlaceholder("Никто не ждёт")` gives an EMPTY STATE (Faint, works on panes) |
| `Kit.Numeric(page, x, y, w, min, max, step)` | `Well` field, digits mono `Ledger` right-aligned 20 px from the right edge, two `Faint` spinner triangles | wheel and the triangles step by `step` |
| `Kit.Select(page, x, y, w, placeholder)` | `Well` field, value 9 pt `Ink` 8 px in, a 1.3 px `Dim` chevron 13 px from the right | placeholder `Faint` Medium; the popup is `Well` + `LineHi`, chosen row `Raised` + `LineHi` SemiBold |
| `Kit.Check(page, caption, x, y)` | 14 px box radius 2, caption 8 px after it in 9 pt `Ink` | off `Well` + `Line`; on `Raised` + `LineHi` + `Ink` tick; a 24 px hit target sized to the caption; disabled = `Faint` |
| `Kit.Button(page, caption, kind, x, y, w)` | see section 3 | `w <= 0` sizes it to the caption: `Kit.ButtonW(caption, kind)` = text + 24 |
| `Kit.Hotkey(page, x, y, w)` | a field: the combination 9 pt `Ink` 8 px in | `None` in `Faint`; `Press a key...` in `Dim` while capturing |
| `Kit.Help(page, after, help, bubbleW)` | 14 px circle, 1 px `LineHi`, a `Dim` `?` (`Ink` on hover) | after a check box: circle 6 px after its caption; after a caption or head: 8 px; centred on `after`; a 24 px hit target. The bubble: `Well` + `LineHi`, the text 9 pt `Ink` |
| `Kit.Segmented(page, items, x, y)` | `Well` track + `Line`; active item `Raised` + `LineHi` SemiBold `Ink`; others Medium `Dim` | each item = its caption + 32; `SelectedIndex`, `SelectedChanged` |
| `Kit.Nav(page, items, x, y, w)` | 28 px rows; active SemiBold `Ink` + a 2 x 16 `Ink` bar at the left; others Medium `Dim` | text 12 px in; `SelectedIndex`, `SelectedChanged` |

Constants a builder may need: `Kit.CheckGlyphW` (22: box + gap), `Kit.CheckH` (24), `Kit.TextButtonInset`
(12), `Kit.FieldW` (96: a numeric or short field), `Kit.NavX` / `Kit.NavW` / `Kit.SectionX` / `Kit.SectionW`
(the Settings columns), `HelpBadge.Circle` (14), `HelpBadge.HitSize` (24).

## 3. Buttons

| Kind | `ShadVariant` | Look |
|---|---|---|
| `KitButton.Quiet` (default) | `Outline` | no fill, 1 px `LineHi`, `Ink` Medium |
| `KitButton.Text` | `Ghost` | no box, `Dim` Medium; `Ink` under the cursor |
| `KitButton.Lever` | `Secondary` | `Raised` fill + `LineHi`, `Ink` SemiBold - Start, and the active chip |
| (lit lever) | `Primary` | `Live` fill, `OnLive` Medium (dark text on Live drops a weight). Only `btnStart` while the sender runs |
| (any, disabled) | | 1 px `Line` (no box for Text), `Faint`. A lit lever stays lit when disabled: Start is disabled exactly while it runs |

`Destructive` is quiet: there is no red. Never use `Primary` for anything that is not the running Start: it is
the only `Live` fill there is, and the window must hold zero `Live` pixels while the sender is stopped. The
active chip / variant button is `Secondary`, never `Primary`.

Fields on `ShadButton` (set after `Kit.Button`):

- `Glyph` (`ButtonGlyph.None / Play / Stop / ChevronUp / ChevronDown`): drawn before the caption, 8 px wide,
  8 px before the caption; alone and centred when the caption is "". Play is a filled triangle, Stop a filled
  8 px square, the chevrons 1.3 px strokes. A Play or Stop glyph makes the caption SemiBold (the rail's
  transport buttons, Mock.cs Rail()).
- `Hint`: a hotkey name drawn 8 px after the caption in `Theme.FontSmall` - `Dim`; `Faint` when disabled;
  an `OnLive`/`Live` mix on the lit lever. Pass the REAL key name (`HotkeyBox.KeyName(key)`), never "F8".
- `HintColor`: overrides the hint colour, e.g. `Theme.P.Fault` while that hotkey could not be registered.
- `TextColor`: overrides the caption colour. On a Text button a `Dim` or `Faint` colour still steps to `Ink`
  under the cursor; use it for pool chips: filled = `Theme.P.Ink`, empty = `Theme.P.Faint`.
- `Radius` is capped at 3. Height is whatever you give it; the kit gives 28.

A text button's caption sits `Kit.TextButtonInset` (12) inside its box. To line a text button's CAPTION up
with the content edge (the mock does, for `Reset counters` and `Clear slot`), put its box 12 px past it:
`x = Kit.PadX + Kit.ContentW + Kit.TextButtonInset - Kit.ButtonW(caption, KitButton.Text)`.

## 4. Colour and type, by job

| Job | Token | Face |
|---|---|---|
| a field label, a unit | `Dim` | `FontBodyMedium` |
| text he typed, a value | `Ink` | `FontBody` |
| a placeholder, an empty state | `Faint` | `FontBodyMedium` |
| a section head | `Ink` | `FontHead` |
| digits (counts, prices, channels) | `Ledger` | `FontDigits` (`FontDigitsSmall` at 8 pt) |
| time stamps, chat templates | `Ink` / `Faint` | `FontStamp` |
| a fault, while it is current | `Fault` | the face of the text it replaces |

Any text in `Dim` or `Faint` is drawn in a Medium face (Regular is too faint there). `Ledger` touches digits
only. `Live` only while the sender runs; `Await` only in the rail. Hover is a step, never a hue: a stroke goes
`Line` -> `LineHi`, a text button `Dim` -> `Ink`; `Raised` is never a hover colour.

**A point size is not an optical size.** Measured on 2026-12-23 at 96 dpi, by rendering through `Kit.DrawAt`:
a `FontDigits` figure inks **10 px** where a `FontBodyMedium` capital inks **8** — the mono face stands a
quarter taller at the very same 9 pt. On a row that puts words and digits on ONE line, the mono face has to
step down a size or the numbers shout and the line reads as noise (the owner, of the overlay strip:
«цифры сильно больше букв»). The overlay strip steps down, with `Theme.FontStripDigits` (8 pt mono: 9 px of
ink, and the body face's own 7 px figure advance, so nothing reflows). Emphasis on such a row is colour and
weight, never size. The main window's own rows still pair the two at 9 pt — listed, with the measurements,
in `docs/overlay/HANDOFF.md` §9.

## 5. Examples

A label-left numeric row (Session row 1, Mock.cs PageSession(): caption, 8 px, a 52 px field):

```csharp
int x = Kit.PadX, y = Kit.PadY;
Label cap = Kit.Caption(page, "Party slots", x, y);
numSlots = Kit.Numeric(page, Kit.InkRight(cap) + 8, y, 52, 1, 20, 1);
numSlots.Value = inviteSlots;                        // the same read the legacy builder makes
numSlots.ValueChanged += delegate { /* the legacy handler, copied */ };
x = Kit.Right(numSlots) + 20;                        // the next caption; a unit goes 6 px after its field
```

A check box with its help, then the next row (Messages, `Rotate the pool`):

```csharp
chkRotate = Kit.Check(page, "Rotate the pool", x, y);
chkRotate.Checked = shellCfg.RotatePool;             // the legacy builder read cfg.RotatePool
chkRotate.CheckedChanged += delegate { /* the legacy handler, copied */ };
Kit.Help(page, chkRotate, RotateHelp, 420);          // the existing bubble text, verbatim
y += Kit.FormPitch;
```

A head with a read-out after it and a control right-aligned on the same line (Session, `Decisions`):

```csharp
Label head = Kit.Head(page, "Decisions", Kit.PadX, y);
tally = Kit.Readout(page, Kit.InkRight(head) + 18, y, Kit.HeadH, "позвано", "3/5", "зашло", "2");
int right = Kit.PadX + Kit.ContentW;
int w = Kit.CheckGlyphW + Kit.TextW("Auto-scroll", Theme.FontBody);
chkFollow = Kit.Check(page, "Auto-scroll", right - w, y - 4);   // the 28 px row centred on the 20 px head
chkFollow.Checked = followDecisions;
y += Kit.HeadStep;
```

## 6. Drawing primitives (for the bands and the feed, not for pages)

`Kit.Baseline(top, h, font)`, `Kit.DrawAt(g, s, font, color, x, baseline)`, `Kit.DrawRight(...)`,
`Kit.Fit(s, font, max)` (cut with `...`), `Kit.Ascent`, `Kit.Cap`, `Kit.Px`, `Kit.FillRect`, `Kit.FillRound`,
`Kit.StrokeRound` (1 px, inside the rectangle, on one row of pixels), `Kit.Seg` (round-capped strokes),
`Kit.Poly`, `Kit.Dot`, `Kit.Ring`, `Kit.Mix(a, b, t)` (between two tokens only), `Kit.DrawGlyph`. They are
`Mock.cs`'s own `T`, `TR`, `Base`, `Fit`, `Fill`, `Round`, `Stroke`, `LineSeg`, `Poly`, `Dot` and `Mix`, so a
paint written with them lands on the approved pixels. `Theme.DrawRound` strokes on integer coordinates and
smears a 1 px line over two rows: do not use it in new paint code.
