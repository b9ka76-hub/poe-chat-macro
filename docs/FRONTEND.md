# Frontend rules — poe-chat-macro

The window was redesigned on 2026-12-22/23. This page is the short version; the binding detail is elsewhere:

- `docs/REDESIGN.md` — the contract: tokens, the colour law, the window anatomy, where every control goes,
  what the tests pin. Where this page and the contract disagree, the contract wins.
- `docs/redesign/KIT.md` — the page author's manual: the row rule, every `Kit.*` helper, buttons, examples.
- `docs/redesign/mock/*.png` and `tools/mock/Mock.cs` — the approved pixels. Mock.cs wins on geometry and colour.

Stack: C# 5 / .NET Framework 4.x WinForms, in-box csc.exe, no third-party libraries. Controls are
hand-drawn; nothing uses the native look.

## The window

One fixed size: **560 x 518 client**, or **560 x 96** collapsed to the rail. It cannot be dragged to
another size and nothing in it stretches.

| Band | Height | What |
|---|---|---|
| Chrome | 36 | app name, the tabs **Session** / **Messages** / **Settings**, collapse (the old Lock), minimise, close |
| Rail | 60 | Start / Stop with the real hotkey names, the state word, questions, the party, the channel sweep, the round clock |
| Page | 398 | one page at a time; nothing scrolls the page |
| Status bar | 24 | the last message (screen notes pinned) and the gateway's health |

Collapse hides the tabs, the page and the status bar; Start and Stop stay in the rail and nothing is
disabled. A Settings section taller than its panel scrolls inside that panel with the themed bar.

## Where the code is

| File | Holds |
|---|---|
| `src/Shell.cs` | the window: the page table (`RegisterPages`, one line per page), chrome, rail model, collapse, status bar, and the engine's status fields that are never shown |
| `src/Page.Session.cs` | Session: auto-invite row, the decision feed, the queue, unanswered questions, hand-over |
| `src/Page.Messages.cs` | Messages: Pool and Macros in one rectangle, the typed preview, the round estimate |
| `src/Page.Settings.cs`, `src/Page.SettingsMore.cs` | Settings: the section list and its seven sections |
| `src/Bands.cs`, `src/FeedList.cs` | the rail and status bar painting; the decision feed |
| `src/Kit.cs`, `src/Controls.cs` | the helpers a page uses; the `Shad*` controls |
| `src/Theme.cs` | the one palette and the fonts — the only place a colour or a `Font` is made |
| `src/Program.cs` | `MainForm` itself: the window building, the constructor, `FitScreenNote` and `SayScreen` |
| `src/MainForm.*.cs` | the rest of `partial class MainForm`, split by theme: `.Typing`, `.LogEngine`, `.Telegram`, `.ScreenParty`, `.Settings` |

`lblState`, `lblParty`, `lblFill`, `lblDetail`, `lblHealth` and `inpDecisions` are written by the engine
and read by the rail, the status bar, the feed and the tests. They are not on screen: do not add them to a
page.

## Rules

1. A page uses `Kit.*` to make controls, `Theme.P.<token>` for a colour and `Theme.Font<Role>` for a face.
   Never a literal `Color`, never `new Font`, never its own `OnPaint`.
2. A row is 28 px and the `y` you pass is its top. Rows step by `Kit.FormPitch` (36) or, in a long settings
   list, `Kit.ListPitch` (30). Gaps are 4, 8, 12 or 16 and nothing else. Content runs from x 16 to x 544.
3. A label sits LEFT of its control, on the same row. Only a multi-line pane takes a head above it.
4. A head is sentence case, 9.5 pt SemiBold `Ink`, with no hairline. No ALL-CAPS captions.
5. No helper sentence under a control: it goes into that control's `?` bubble. Every existing bubble text is
   kept verbatim.
6. Type: IBM Plex Sans for text (9 pt body), Martian Mono for digits; both ship in `fonts/` with their OFL
   texts. Text in `Dim` or `Faint` is drawn Medium.
7. Colour reports state (REDESIGN.md 4.2). `Live` only while the sender runs (and `Пати полная`); stopped,
   the window holds no `Live` pixel. `Primary` is the lit Start and nothing else; an active chip or segment
   is `Secondary`. `Ledger` touches digits only. Hover is a stroke or text step, never a hue, never `Raised`.
8. A text input is named `inp*` and its handler hangs on `inp.Inner.TextChanged`, never `inp.TextChanged`.
9. A pane that can be empty shows an empty state in Russian, `Faint`.
10. A screen button that acts on the game goes through `AfterSwitchToGame` (REDESIGN.md section 3).

## Copy

- **A control caption is English** — tab names, buttons, check boxes, field labels, heads, placeholders.
  **The prose he reads is Russian** — status words and read-outs, the decision feed, empty states, help
  bubbles, Telegram messages. The owner decided this; do not translate a caption, do not "fix" the split.
  When Russian prose quotes a control, it quotes the English caption as drawn: `нажми "Find my chat"`.
- Sentence case everywhere. No exclamation marks, no emoji, no Title Case.
- A label names the thing in two to four words; units go in a unit label after the field.
- A button is a verb: `Save`, `Calibrate`, `Check for updates`.
- An empty slot chip reads as its number (`Slot 3`); a named slot shows its name.
- A state word is a state in sentence case: `Работает`, `Ожидание`, `По кнопке`, `Пати полная`.

## Before calling a UI change done

1. `cmd /c tools\build.cmd` — the app and both suites compile with no new warning.
2. `powershell -NoProfile -ExecutionPolicy Bypass -File tools\quiet\quiet.ps1` — both suites green on the
   private desktop. Never run `tests\run-tests.cmd` directly: it takes focus, F8/F9 and the clipboard.
3. `powershell -NoProfile -ExecutionPolicy Bypass -File tools\shots\shots.ps1 -Label <name>` — render every
   tab, then look at each PNG next to `docs/redesign/mock/`. Green tests say nothing about pixels.
4. `docs/redesign/STATE.md` says what changed, how it was verified, and what is open.

## Not covered

Animation, DPI above 100 %, icons beyond the button glyphs, and new kinds of control: ask before inventing
any of them.
