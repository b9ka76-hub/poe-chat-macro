using System;

namespace PoeChatMacro
{
    // The clicking half of inviting back. Only the pure arithmetic can run
    // without a desktop - SendInput and the real cursor cannot - so that
    // arithmetic is tested hard, because it is what decides WHERE the program
    // clicks on somebody's screen.
    internal static class InviteBackTests
    {
        public static void RunAll()
        {
            TestKit.Suite("InviteBack");
            AbsoluteSpansTheScreen();
            AbsoluteClamps();
        }

        // 0 is the left edge, the last pixel is the right edge, and the
        // middle lands in the middle. SendInput's absolute range is 0..65535
        // across the whole screen, so an off-by-one here is an off-by-a-
        // -pixel click on every monitor size.
        public static void AbsoluteSpansTheScreen()
        {
            TestKit.Eq(PoeMouse.ToAbsolute(0, 1920), 0, "the left edge is 0");
            TestKit.Eq(PoeMouse.ToAbsolute(1919, 1920), 65535, "the right edge is 65535");
            TestKit.Eq(PoeMouse.ToAbsolute(0, 1080), 0, "the top edge is 0");
            TestKit.Eq(PoeMouse.ToAbsolute(1079, 1080), 65535, "the bottom edge is 65535");

            int mid = PoeMouse.ToAbsolute(960, 1920);
            TestKit.Ok(mid > 32000 && mid < 33600, "the middle is about half");

            // the formula itself, spelled out, at a size nobody has
            TestKit.Eq(PoeMouse.ToAbsolute(1, 3), 32767, "pixel 1 of 3 is the middle");
            TestKit.Eq(PoeMouse.ToAbsolute(2, 3), 65535, "pixel 2 of 3 is the edge");

            // monotonic: a click further right never maps further left
            bool up = true;
            int last = -1;
            for (int x = 0; x < 1920; x++)
            {
                int a = PoeMouse.ToAbsolute(x, 1920);
                if (a < last) up = false;
                last = a;
            }
            TestKit.Ok(up, "the mapping never goes backwards");
        }

        // Nothing here throws and nothing divides by zero: a bad screen size
        // or a pixel off the edge clamps into range.
        public static void AbsoluteClamps()
        {
            TestKit.Eq(PoeMouse.ToAbsolute(-50, 1920), 0, "a pixel left of the screen clamps to 0");
            TestKit.Eq(PoeMouse.ToAbsolute(99999, 1920), 65535, "a pixel past the right clamps");
            TestKit.Eq(PoeMouse.ToAbsolute(10, 0), 0, "a zero-wide screen is 0, not a crash");
            TestKit.Eq(PoeMouse.ToAbsolute(10, 1), 0, "a one-pixel screen is 0, not a divide by zero");
            TestKit.Eq(PoeMouse.ToAbsolute(10, -4), 0, "a negative screen is 0");
            TestKit.Eq(PoeMouse.ToAbsolute(0, 1), 0, "and its only pixel is 0 too");
        }
    }
}
