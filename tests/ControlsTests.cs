using System;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // The kit's own arithmetic and the states of its controls. None of this needs
    // a desktop: the thumb geometry is pure static maths, which is the whole
    // reason it was written that way, and the three suites at the bottom build
    // one control each and never show it. What a running window LOOKS like is
    // still checked by looking at the running app.
    internal static class ControlsTests
    {
        public static void RunAll()
        {
            GrowingNoteStaysReachable();
            Hiding();
            ThumbGeometry();
            Clamping();
            ThumbToOffset();
            Steps();
            AnEmptiedNumberIsNotAValue();
            ANumericThatIsOffLooksOff();
            AKeyTheWindowHoldsItselfIsHisOwn();
        }

        // A scrollbar on a page that does not scroll is noise, so it has to be
        // gone - not greyed out, not a full-height thumb.
        private static void Hiding()
        {
            TestKit.Suite("Scrollbar: when it shows at all");

            TestKit.Ok(!ShadScroll.Needed(500, 908), "content shorter than the page: hidden");
            TestKit.Ok(!ShadScroll.Needed(908, 908), "content exactly the page height: hidden");
            TestKit.Ok(ShadScroll.Needed(909, 908), "one pixel longer: shown");
            TestKit.Ok(!ShadScroll.Needed(1136, 0), "a page with no height yet: hidden");

            TestKit.Eq(ShadScroll.ThumbHeight(ShadScroll.TrackHeight(908), 500, 908), 0,
                "and it draws no thumb when it is not needed");
            TestKit.Eq(ShadScroll.MaxOffset(908, 908), 0, "nothing to scroll past");
            TestKit.Eq(ShadScroll.MaxOffset(1136, 908), 228, "the real Advanced page scrolls 228 px");
        }

        private static void ThumbGeometry()
        {
            TestKit.Suite("Scrollbar: thumb size and position");

            int track = ShadScroll.TrackHeight(908);
            TestKit.Eq(track, 900, "the track is the bar minus its two pads");

            // Half the content visible -> half the track.
            TestKit.Eq(ShadScroll.ThumbHeight(900, 1816, 908), 450,
                "half the content visible gives half a track of thumb");

            // One pixel over: the thumb is nearly the whole track but not all of it,
            // otherwise there is nothing to tell the owner he can scroll.
            int almost = ShadScroll.ThumbHeight(900, 909, 908);
            TestKit.Ok(almost < 900 && almost >= 890,
                "one pixel of overflow gives a nearly-full thumb, got " + almost);

            // A huge page must not collapse the thumb to a sliver you cannot grab.
            TestKit.Eq(ShadScroll.ThumbHeight(900, 100000, 908), ShadScroll.ThumbMinH,
                "a huge page clamps the thumb to its minimum");
            TestKit.Ok(ShadScroll.ThumbMinH >= 24, "and that minimum is still grabbable");

            // Position: top, bottom, and the middle of the real Advanced page.
            TestKit.Eq(ShadScroll.ThumbTop(900, 1816, 908, 0), 0, "at the top the thumb is at the top");
            TestKit.Eq(ShadScroll.ThumbTop(900, 1816, 908, 908), 450,
                "at the bottom the thumb's bottom is the track's bottom");
            TestKit.Eq(ShadScroll.ThumbTop(900, 1816, 908, 454), 225,
                "half way down is half way down");
            TestKit.Eq(ShadScroll.ThumbTop(900, 500, 908, 0), 0,
                "a page that does not scroll pins the thumb at zero");
        }

        private static void Clamping()
        {
            TestKit.Suite("Scrollbar: clamping");

            TestKit.Eq(ShadScroll.ClampOffset(-50, 1136, 908), 0, "cannot scroll above the first row");
            TestKit.Eq(ShadScroll.ClampOffset(0, 1136, 908), 0, "the top is the top");
            TestKit.Eq(ShadScroll.ClampOffset(9999, 1136, 908), 228, "cannot scroll past the last row");
            TestKit.Eq(ShadScroll.ClampOffset(228, 1136, 908), 228, "the bottom is reachable exactly");
            TestKit.Eq(ShadScroll.ClampOffset(120, 500, 908), 0,
                "a shrunk page snaps back to the top");

            // Clamped at both ends, the thumb still lands inside the track.
            int top = ShadScroll.ThumbTop(900, 1136, 908, 9999);
            TestKit.Eq(top + ShadScroll.ThumbHeight(900, 1136, 908), 900,
                "fully scrolled, the thumb ends flush with the track");
        }

        // Dragging is the inverse of drawing; a mismatch makes the thumb run away
        // from the cursor.
        private static void ThumbToOffset()
        {
            TestKit.Suite("Scrollbar: dragging the thumb");

            int track = 900, content = 1816, view = 908;
            TestKit.Eq(ShadScroll.OffsetFromThumbTop(track, content, view, 0), 0,
                "dragged to the top: offset zero");
            TestKit.Eq(ShadScroll.OffsetFromThumbTop(track, content, view, 450), 908,
                "dragged to the bottom: the whole remainder");
            TestKit.Eq(ShadScroll.OffsetFromThumbTop(track, content, view, 9999), 908,
                "dragged past the bottom: still the remainder");
            TestKit.Eq(ShadScroll.OffsetFromThumbTop(track, content, view, -40), 0,
                "dragged above the top: still zero");

            // Round-trip on the page that actually ships.
            for (int o = 0; o <= 228; o += 19)
            {
                int back = ShadScroll.OffsetFromThumbTop(
                    900, 1136, 908, ShadScroll.ThumbTop(900, 1136, 908, o));
                TestKit.Ok(Math.Abs(back - o) <= 3,
                    "offset " + o + " survives a round trip through the thumb (integer track maths), got " + back);
            }
        }

        private static void Steps()
        {
            TestKit.Suite("Scrollbar: wheel and page steps");

            TestKit.Eq(ShadScroll.WheelStep, 48, "one wheel notch is a named, sane 48 px");
            TestKit.Eq(ShadScroll.WheelOffset(0, -120, 1136, 908), 48,
                "a notch towards the owner moves one step down");
            TestKit.Eq(ShadScroll.WheelOffset(100, 120, 1136, 908), 52,
                "a notch away moves one step up");
            TestKit.Eq(ShadScroll.WheelOffset(0, 120, 1136, 908), 0,
                "wheeling up at the top does nothing");
            TestKit.Eq(ShadScroll.WheelOffset(228, -120, 1136, 908), 228,
                "wheeling down at the bottom does nothing");
            TestKit.Eq(ShadScroll.WheelOffset(0, -360, 1136, 908), 144,
                "three notches in one message move three steps");

            TestKit.Eq(ShadScroll.PageStep(908), 876, "a page jump keeps one control of overlap");
            TestKit.Ok(ShadScroll.PageStep(40) >= ShadScroll.WheelStep,
                "and on a tiny page it is never smaller than a notch");

            TestKit.Eq(ShadScroll.ColumnW, 20,
                "the reserved column matches ScrollbarW from docs/FRONTEND.md");
        }
        // A note that grows must take the page's height with it. Before this,
        // FitScreenNote pushed the content down and left the scrollbar on the
        // old height, so the last pixels - exactly the ones the note had grown
        // into - could not be scrolled to. The owner saw a line that worked and
        // then stopped working.
        public static void GrowingNoteStaysReachable()
        {
            TestKit.Suite("Scroll: content that grows stays reachable");

            int view = 933;
            int was = ShadScroll.MaxOffset(950, view);
            int now = ShadScroll.MaxOffset(950 + 33, view);
            TestKit.Ok(now > was,
                "a taller page offers more to scroll: " + was + " -> " + now);
            TestKit.Eq(ShadScroll.ClampOffset(now, 950 + 33, view), now,
                "and the new bottom is actually reachable");
            TestKit.Ok(ShadScroll.ClampOffset(now, 950, view) < now,
                "while the stale height refuses it - this was the bug");
        }

        // ------------------------------------------------------------- numeric
        //
        // A number is RETYPED by selecting the digits and pressing Delete, and
        // the box is empty for as long as it takes him to type the new one. The
        // field used to report Minimum in that gap and commit it at once: one
        // Delete in "Party slots" told the engine Slots=1, and a screen read
        // landing there took the party for full - the advertising stopped, the
        // phone was told the party was full, and the latch kept the refill and
        // the invite-back dead for the rest of the round even after he typed 5
        // again. Worse with Start pressed in that gap: the handover armed on one
        // buyer. An empty box is not 1 and not 0 - it is nothing yet.
        private static void AnEmptiedNumberIsNotAValue()
        {
            TestKit.Suite("Numeric: an emptied box is not a value");

            ShadNumeric n = new ShadNumeric();
            n.Minimum = 1;
            n.Maximum = 20;
            n.Step = 1;
            n.Value = 5;                    // what a page builder does, before it subscribes
            int said = 0;
            n.ValueChanged += delegate { said++; };
            TextBox box = (TextBox)E2EHarness.F(n, "box");

            TestKit.Eq(n.Value, 5, "the field is worth what was put into it");
            TestKit.Eq(box.Text, "5", "and that is what stands in the box");

            box.Text = "";                  // select-all, Delete: the caret is still in the field
            TestKit.Eq(n.Value, 5, "an emptied box is still worth the last number, not Minimum");
            TestKit.Eq(said, 0, "and nothing is told a value nobody typed");

            box.Text = "-";                 // the one non-digit the field itself accepts (OnKeyPress)
            TestKit.Eq(n.Value, 5, "a lone minus is not a number either");
            TestKit.Eq(said, 0, "still nothing committed");

            box.Text = "4";
            TestKit.Eq(n.Value, 4, "the moment a digit is there, that is the value");
            TestKit.Eq(said, 1, "and it is said exactly once");

            // What LostFocus does when he leaves a box he emptied: the number the
            // program is really using goes back into it, so the field never lies.
            box.Text = "";
            n.Clamp();
            TestKit.Eq(box.Text, "4", "leaving an emptied box puts the number it is using back in it");
            TestKit.Eq(said, 1, "which is not a change, so nothing is said twice");

            box.Text = "99";
            TestKit.Eq(n.Value, 20, "over the maximum is still the maximum");
            box.Text = "0";
            TestKit.Eq(n.Value, 1, "and under the minimum is still the minimum");
            n.Dispose();
        }

        // The minutes box of a clear "Start the next round after leaving" - the
        // default on a fresh profile - painted exactly like a field he could type
        // in, down to the colour of the digits inside it: he clicked, no caret
        // came up, and the only thing on screen that said why was the clear check
        // box on the same row. Every other control in the kit dims explicitly.
        private static void ANumericThatIsOffLooksOff()
        {
            TestKit.Suite("Numeric: a box that is off looks off");

            TestKit.Ok(Theme.P.Faint.ToArgb() != Theme.P.Ledger.ToArgb(),
                "Faint and Ledger really are two different colours");

            ShadNumeric n = new ShadNumeric();
            TextBox box = (TextBox)E2EHarness.F(n, "box");
            TestKit.Eq(box.ForeColor, Theme.P.Ledger, "an enabled field writes its digits in Ledger");

            n.Enabled = false;
            TestKit.Eq(box.ForeColor, Theme.P.Faint,
                "a disabled one dims them to Faint, as ShadCheck and HotkeyBox already do");

            n.Enabled = true;
            TestKit.Eq(box.ForeColor, Theme.P.Ledger, "and back to Ledger when the box above it is ticked");
            n.Dispose();
        }

        // ------------------------------------------------------------- hotkeys
        //
        // RegisterHotKey refuses a combination THIS window already holds with the
        // same failure as one another program holds (error 1409), and every
        // refusal was counted as somebody else's: bind a macro to the Start key
        // and the line said "занято чужими: 1", put one key on Start and Stop and
        // both the status bar and the rail said it was taken by another program.
        // He changed the key, the new one worked, and he never learnt that the
        // conflict was his own two bindings.
        private static void AKeyTheWindowHoldsItselfIsHisOwn()
        {
            TestKit.Suite("Hotkeys: a key the window holds itself is his own, not another program's");

            TestKit.Eq(MainForm.HotkeyClash(Keys.F8, Keys.F9, new Keys[0]), "",
                "two different keys: nothing to say");
            TestKit.Eq(MainForm.HotkeyClash(Keys.None, Keys.None, new Keys[] { Keys.None, Keys.None }), "",
                "cleared keys are not bindings, however many of them there are");
            TestKit.Eq(MainForm.HotkeyClash(Keys.F8, Keys.F8, null),
                "F8 назначена дважды: Start и Stop",
                "one key on both levers is named as both");
            TestKit.Eq(MainForm.HotkeyClash(Keys.F8, Keys.F9, new Keys[] { Keys.None, Keys.F8 }),
                "F8 назначена дважды: Start и макрос 2",
                "a macro slot holding the Start key names that slot by its number");
            TestKit.Eq(MainForm.HotkeyClash(Keys.None, Keys.F9, new Keys[] { Keys.F7, Keys.F7 }),
                "F7 назначена дважды: макрос 1 и макрос 2",
                "and two macro slots on one key name each other");
            TestKit.Eq(MainForm.HotkeyClash(Keys.Control | Keys.Shift | Keys.F8,
                                            Keys.Control | Keys.Shift | Keys.F8, null),
                "Ctrl+Shift+F8 назначена дважды: Start и Stop",
                "a whole combination is named whole");
            TestKit.Eq(MainForm.HotkeyClash(Keys.F8, Keys.Shift | Keys.F8, null), "",
                "Shift+F8 is not F8: Windows holds the two apart and so does this");

            // The rail's fault word (Shell.cs HotkeyFault) and the status line are
            // the same sentence builder, so they cannot drift apart.
            TestKit.Eq(MainForm.HotkeyTaken(Keys.F8, true, Keys.F8, true),
                "F8 назначена дважды: Start и Stop",
                "the rail does not blame another program for his own two bindings");
            TestKit.Eq(MainForm.HotkeyLine(Keys.F8, true, Keys.F8, false, "",
                                           MainForm.HotkeyClash(Keys.F8, Keys.F8, null)),
                "F8 назначена дважды: Start и Stop — выбери другую клавишу: Settings -> Typing and window",
                "and the status line adds what to do about it");

            // Nothing else moved: a key another program really holds reads as before.
            TestKit.Eq(MainForm.HotkeyLine(Keys.F8, false, Keys.F9, false, ""),
                "F8 / F9 заняты другой программой — выбери другие клавиши: Settings -> Typing and window",
                "two different keys refused are still somebody else's doing");
            TestKit.Eq(MainForm.HotkeyTaken(Keys.F8, false, Keys.F8, false), "",
                "and one key on both levers that nothing refused is not a fault at all");
        }
    }
}
