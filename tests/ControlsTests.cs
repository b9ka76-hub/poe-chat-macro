using System;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // The themed scrollbar's arithmetic. None of this needs a desktop: the thumb
    // geometry is pure static maths, which is the whole reason it was written
    // that way. The drawing itself is checked by looking at the running app.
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

    }
}
