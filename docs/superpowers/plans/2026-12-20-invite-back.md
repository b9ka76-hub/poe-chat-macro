# Invite Back Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** When somebody sends the seller a party invite, the macro invites them into *his* party instead, by clicking the route a human clicks, without ever reading anybody's name.

**Architecture:** Four fixed strings of the game's own UI text are matched pixel-for-pixel against a greyscale screen grab. Three of them ship with the program; the fourth (the invite notification) is harvested on the user's machine by diffing a frame that has an invite against a baseline frame that does not. Matching and the harvest live in a new pure `Stencil` class that knows nothing about Windows; the clicking lives in a new `PoeMouse` class; the sequence itself runs on the existing watcher thread and reuses `ScreenGrab.GreyStrip`.

**Tech Stack:** C# 5, .NET Framework 4.x, WinForms, `csc.exe`, Win32 `SendInput`. No NuGet, no third-party libraries.

**Spec:** `docs/superpowers/specs/2026-12-20-invite-back-design.md`

## Global Constraints

- C# 5 only: no `async`/`await`, no interpolated strings, no `nameof`, no third-party libraries, no NuGet.
- Build command (append new files at the end, in dependency order):
  `csc -target:winexe -out:PoEChatMacro.exe -win32manifest:src\app.manifest -r:System.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll -r:System.Runtime.Serialization.dll -r:System.ServiceModel.Web.dll -r:System.IO.Compression.dll -r:System.IO.Compression.FileSystem.dll src\Theme.cs src\Controls.cs src\Program.cs src\ChatLog.cs src\Classifier.cs src\InviteEngine.cs src\DecisionLog.cs src\Updater.cs src\Telegram.cs src\ScreenGrab.cs src\PartyPanel.cs src\Stencil.cs src\InviteBack.cs src\VocabEditor.cs`
- Tests run with: `powershell -NoProfile -Command "& cmd.exe /c 'c:\Users\user\Desktop\projects\poe-chat-macro\tests\run-tests.cmd'"`. Never `cmd /c` from a Bash tool — it hangs.
- Source files are UTF-8 **with BOM**. `src/Classifier.cs` uses LF; every other source file uses CRLF. Match the file you touch and never strip the BOM.
- `DataContractJsonSerializer` does not run field initialisers: every new settings member must behave correctly when it deserialises as `null`/`false`/`0` from an older profile. Each new setting's "off" state is its zero value.
- Never write the gateway API key or the Telegram bot token into any committed file. They live only in `poe-chat-macro.json`, which is git-ignored.
- The feature is off unless `InviteBackOn` is true, a round is live, the party is not full, and the foreground window matches the configured game window title.
- The cursor is restored to where it was before the sequence started, on every exit path including failure.

## Review Focus

- **Two invites pending at once.** Only the first row is handled per pass; the next pass takes the next one. The list must not be miscounted into clicking a party member instead. Pinned in Task 2.
- **The seller moves the mouse or alt-tabs mid-sequence.** Restoring the cursor to its start position would fight him. The sequence must abort when the foreground window stops being the game, and must not restore over a cursor he has since moved himself. Pinned in Task 5.
- **The party fills while the sequence is running.** A sixth invite must not go out. The decision to invite is re-checked immediately before the click, not only at the start. Pinned in Task 5.
- **The Social panel is already open** (he opened it himself) when the sequence presses the Social key — which would close it. The panel's presence is observed, not assumed. Pinned in Task 5.
- **A stencil matches in two places** (two menus open, or `DECLINE` appearing both on the row and in the context menu). Two matches above the floor must be refused, not resolved by picking the first. Pinned in Task 1.

---

### Task 1: Stencil — cropping, storing and finding a fixed piece of text

**Files:**
- Create: `src/Stencil.cs`
- Test: `tests/StencilTests.cs`
- Modify: `tests/TestMain.cs` (register the new suite)

**Interfaces:**
- Consumes: nothing. This file is pure — it takes `byte[]` greyscale buffers, row-major, one byte per pixel, exactly as `ScreenGrab.GreyStrip` returns them.
- Produces:
  - `internal struct Stencil { public int W; public int H; public byte[] Ink; }`
  - `public static Stencil Crop(byte[] grey, int w, int h, int x, int y, int tw, int th)` — returns a `Stencil` with `W == 0` when the rectangle does not fit.
  - `public static string ToText(Stencil s)` — `"<W>x<H>:" + Convert.ToBase64String(s.Ink)`, invariant culture.
  - `public static Stencil FromText(string text)` — the inverse; returns `W == 0` for null, empty or malformed input.
  - `public static int Score(byte[] grey, int w, int h, Stencil s, int atX, int atY)` — 0..1000, where 1000 is identical. Returns 0 when the stencil does not fit at that point.
  - `public static bool Find(byte[] grey, int w, int h, Stencil s, int x0, int y0, int x1, int y1, out int foundX, out int foundY, out int score)` — searches the inclusive box, returns the single best point. Returns false when the best score is below `MatchFloor`, **and also when a second point at least `Apart` pixels away scores at or above `MatchFloor`** — an ambiguous frame is refused, never resolved.
  - `public const int MatchFloor = 820;`
  - `public const int Apart = 6;`

- [ ] **Step 1: Write the failing tests** in `tests/StencilTests.cs`, in the existing hand-rolled style (see `tests/PartyPanelTests.cs`):

```csharp
// A stencil cropped out of a canvas is found again at exactly its own place.
public static void FoundWhereItWasCut()
// Base64 round-trips: ToText(FromText(ToText(s))) == ToText(s), and the Ink survives.
public static void TextRoundTrips()
// A malformed or empty string is a W == 0 stencil, not an exception.
public static void RubbishDecodesToNothing()
// Gentle noise (+-12 per pixel) still finds it; heavy noise (+-90) does not.
public static void NoiseHasALimit()
// The same stencil pasted twice, 40 px apart, is REFUSED - Find returns false.
public static void TwoMatchesAreRefused()
// A stencil larger than the canvas, and a crop rectangle off the edge, both
// return W == 0 rather than throwing.
public static void NothingFitsNothing()
```

- [ ] **Step 2: Run the suite and watch these fail**

Run: `powershell -NoProfile -Command "& cmd.exe /c 'c:\Users\user\Desktop\projects\poe-chat-macro\tests\run-tests.cmd'"`
Expected: FAIL — `Stencil` does not exist.

- [ ] **Step 3: Implement `src/Stencil.cs`** with the signatures above.

`Score` is mean absolute difference mapped to 0..1000: `1000 - (sum of |a-b| * 1000) / (255 * count)`. Brute-force the search box; the caller keeps the box small.

- [ ] **Step 4: Run the suite**

Expected: PASS, assertion count up by the new suite's.

- [ ] **Step 5: Commit**

```bash
git add src/Stencil.cs tests/StencilTests.cs tests/TestMain.cs
git commit -m "feat(stencil): find a fixed piece of game text on screen"
```

---

### Task 2: The three shipped stencils, and finding the invite row from the list header

**Files:**
- Modify: `src/Stencil.cs` (add the baked constants and `RowBelowHeader`)
- Test: `tests/StencilTests.cs`

**Interfaces:**
- Consumes: Task 1's `Stencil`, `FromText`, `Find`.
- Produces:
  - `public const string ListText = "..."` — `Invitation Received`, without the leading count.
  - `public const string InviteText = "..."` — `INVITE TO PARTY`.
  - `public const string DeclineText = "..."` — `DECLINE`.
  - `public static void RowBelowHeader(int headerX, int headerY, int scaleNum, int scaleDen, out int nameX, out int nameY)` — from the matched header's top-left to the point to right-click on the first invite row.
  - `public const int RowDownAt1080 = 44;` and `public const int RowLeftAt1080 = -110;` — the measured offsets at 1920×1080, scaled by `scaleNum/scaleDen`.

**Measured on a real 1920×1080 frame** (`АХАХХАХАЧЕРТПОДЕРИ` with one invite pending, Social panel open on the Create Party tab): the `Invitation Received` text occupies roughly x 255..425, y 205..227; the invite row's character name sits at x 145..315, y 240..255; `INVITE TO PARTY` at x 457..597, y 349..360. The offsets above come from the header's top-left to the name's centre.

- [ ] **Step 1: Write the failing tests**

```csharp
// Each baked constant decodes to a stencil with a sane size: W between 40 and
// 400, H between 8 and 40, Ink.Length == W * H.
public static void TheShippedStencilsDecode()
// Pasted into a blank canvas at a known point, each one is found there.
public static void TheShippedStencilsAreFindable()
// From a header found at (255, 205), the right-click point is inside the row:
// x within 145..315 and y within 236..260.
public static void TheRowSitsBelowTheHeader()
// At 1.5x scale the offsets scale with it.
public static void TheOffsetsScale()
```

- [ ] **Step 2: Run the suite and watch these fail**

- [ ] **Step 3: Generate the three base64 constants.**

Write a throwaway generator under the scratchpad (NOT in the repo) that loads the 1920×1080 frame, converts to greyscale with the **same formula `ScreenGrab.GreyStrip` uses** — read it out of `src/ScreenGrab.cs` and copy it exactly, do not invent one — crops the three rectangles above, and prints `Stencil.ToText`. Paste the three strings into `src/Stencil.cs` as the constants. Do not commit the frame or the generator; the repo holds no game screenshots.

- [ ] **Step 4: Verify by hand, once, and record the result in the commit message:** run the generator's output back through `Find` against the whole greyscale frame and confirm each stencil is found at the rectangle it was cut from, and found exactly once.

- [ ] **Step 5: Implement `RowBelowHeader` and run the suite**

Expected: PASS.

- [ ] **Step 6: Commit**

```bash
git add src/Stencil.cs tests/StencilTests.cs
git commit -m "feat(stencil): the three pieces of text the invite route needs"
```

---

### Task 3: Clicking, and putting the cursor back

**Files:**
- Create: `src/InviteBack.cs` (the Win32 half: `PoeMouse`)
- Test: `tests/InviteBackTests.cs`
- Modify: `tests/TestMain.cs`

**Interfaces:**
- Consumes: nothing.
- Produces:
  - `internal static class PoeMouse`
  - `public static bool Where(out int x, out int y)` — the cursor now; false on failure.
  - `public static bool ClickAt(int x, int y, bool right, out string error)` — absolute move, press, release. Normalises to the 0..65535 absolute range from `ScreenGrab.ScreenWidth`/`ScreenHeight`. Returns false with a reason rather than throwing.
  - `public static bool MoveTo(int x, int y, out string error)`
  - `public static int ToAbsolute(int pixel, int span)` — pure, `pixel * 65535 / (span - 1)`, clamped to 0..65535.

Use `SendInput` with `MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_MOVE` (0x8001) then the button pair, mirroring the existing `PoeInput` in `src/Program.cs`. The `INPUT` struct there is `[StructLayout(LayoutKind.Explicit, Size = 40)]` with `ki` at `FieldOffset(8)`; add a `MOUSEINPUT` at the same offset rather than inventing a second struct layout.

- [ ] **Step 1: Write the failing tests** — only `ToAbsolute` is testable without a desktop, so test it thoroughly:

```csharp
// 0 maps to 0, the last pixel maps to 65535, the middle to about half.
public static void AbsoluteSpansTheScreen()
// Out-of-range and a zero/negative span clamp instead of dividing by zero.
public static void AbsoluteClamps()
```

- [ ] **Step 2: Run the suite and watch these fail**

- [ ] **Step 3: Implement `PoeMouse`**

- [ ] **Step 4: Run the suite** — Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/InviteBack.cs tests/InviteBackTests.cs tests/TestMain.cs
git commit -m "feat(mouse): absolute clicks, and the cursor goes back"
```

---

### Task 4: Harvesting the notification stencil, and the settings behind it

**Files:**
- Modify: `src/InviteBack.cs` (add `Harvest`)
- Modify: `src/Program.cs` (settings members, Advanced tab controls)
- Test: `tests/InviteBackTests.cs`, `tests/WiringTests.cs`

**Interfaces:**
- Consumes: `Stencil.Crop`, `Stencil.ToText`.
- Produces:
  - `public static Stencil Harvest(byte[] before, byte[] after, int w, int h, int minChange, out string error)` — the bounding box of the pixels that differ by more than `minChange`, cropped out of `after`. Returns `W == 0` with a reason when nothing changed, when the changed box is larger than half the band (something else moved), or when either buffer is null or the sizes disagree.
  - `public const int NoticeChange = 24;`
- New settings on `Settings`, all zero-safe: `InviteBackOn` (bool), `SocialKey` (string; empty means `J`), `StencilNotice` (string; empty means not harvested).

- [ ] **Step 1: Write the failing tests**

```csharp
// A blank band, then the same band with a 120x30 block drawn at (20, 300):
// Harvest returns exactly that block, at that size.
public static void HarvestFindsWhatAppeared()
// Identical buffers -> W == 0 and a reason, not an exception.
public static void NothingChangedIsNotAStencil()
// A change covering most of the band is refused.
public static void TooMuchChangedIsRefused()
// Null buffers and mismatched sizes are refused.
public static void HarvestRefusesRubbish()
// Settings: a profile saved before this feature existed loads with
// InviteBackOn false, SocialKey "" and StencilNotice "" - and the program
// reads "" as the J key.
public static void OldProfilesStayOff()
```

- [ ] **Step 2: Run the suite and watch these fail**

- [ ] **Step 3: Implement `Harvest`, the settings members, and the Advanced controls:** a `ShadCheck` «Звать в ответ тех, кто зовёт меня», a `ShadInput` for the Social key next to it, and a `ShadButton` «Калибровать приглашения». The button grabs the right-hand band now, diffs it against the stored baseline, and on success stores `StencilNotice` and reports what it found in the same status line the screen calibration uses. Remember `AdvancedHeight` must grow to fit; the page already scrolls.

- [ ] **Step 4: Run the suite** — Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/InviteBack.cs src/Program.cs tests/InviteBackTests.cs tests/WiringTests.cs
git commit -m "feat(invite-back): learn the invite notice from the screen"
```

---

### Task 5: The sequence

**Files:**
- Modify: `src/Program.cs`
- Modify: `src/InviteBack.cs` (add `MayRun`)
- Test: `tests/InviteBackTests.cs`, `tests/WiringTests.cs`

**Interfaces:**
- Consumes: `Stencil.Find`, the three baked stencils, `PoeMouse`, `ScreenGrab.GreyStrip`, `ScreenGrab.ForegroundTitle`, `ScreenGrab.LooksLike`.
- Produces:
  - `public static bool MayRun(bool on, bool roundLive, bool partyFull, bool foreground, bool haveNotice, DateTime now, DateTime lastTry, double everySeconds)` — pure; the whole gate in one testable function.
  - `public const double InviteBackEverySeconds = 4.0;`
  - In `Program.cs`: `private void PollInvites(DateTime now)`, called from `WatcherLoop` next to the existing `PollPanel(DateTime.UtcNow)`.

The sequence, each step abandoning the whole thing on failure: remember the cursor; press the Social key; wait until `Invitation Received` is found, re-grabbing rather than sleeping a fixed time, up to 2 s; right-click the row point from `Stencil.RowBelowHeader`; wait until `INVITE TO PARTY` is found, up to 1 s; **re-check `MayRun` immediately before this click**; left-click it; find `DECLINE` on the row's own y and click it; press the Social key again; restore the cursor. Abort without restoring if the foreground window stopped being the game — he is somewhere else and the cursor is his again. Every outcome, good or bad, goes to the decision feed through the existing `LogGameSaid("invite-back", ...)` path.

- [ ] **Step 1: Write the failing tests**

```csharp
// The gate: off, not live, party full, not foreground, no harvested notice,
// and too soon since the last try - each on its own returns false; all clear
// returns true.
public static void TheGateHoldsEveryWayRound()
// Wiring: PollInvites is called from WatcherLoop, and the click to invite is
// preceded by a second MayRun check in the same method.
public static void TheSequenceIsWired()
// Wiring: every exit path from the sequence passes through the cursor
// restore, and the restore is skipped only on the foreground-changed path.
public static void TheCursorAlwaysGoesBack()
// Wiring: the sequence never calls ClickAt with a literal coordinate - every
// click's x and y come from a Find.
public static void NothingIsClickedBlind()
```

- [ ] **Step 2: Run the suite and watch these fail**

- [ ] **Step 3: Implement `MayRun` and `PollInvites`**

- [ ] **Step 4: Run the suite** — Expected: PASS.

- [ ] **Step 5: Build the exe and confirm it compiles** with the Global Constraints build command.

- [ ] **Step 6: Commit**

```bash
git add src/Program.cs src/InviteBack.cs tests/InviteBackTests.cs tests/WiringTests.cs
git commit -m "feat(invite-back): invite back whoever invites you"
```

---

### Task 6: The memo and the README

**Files:**
- Modify: `README.md`
- Modify: `src/Program.cs` (the `HelpBadge` next to the new checkbox)

- [ ] **Step 1: Write the README section** — what the feature does, that it never reads names, that it clicks and therefore moves the mouse, that it only runs while a round is live, and the one thing the user must do: press «Калибровать приглашения» once while an invite is on screen.

- [ ] **Step 2: Write the help badge text** — two sentences, Russian, matching the tone of the badges already there.

- [ ] **Step 3: Run the suite** — Expected: PASS, unchanged count plus any badge wiring assertion.

- [ ] **Step 4: Commit**

```bash
git add README.md src/Program.cs
git commit -m "docs(invite-back): what it does and the one button to press"
```
