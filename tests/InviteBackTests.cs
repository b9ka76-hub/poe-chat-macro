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
            HarvestFindsWhatAppeared();
            NothingChangedIsNotAStencil();
            TooMuchChangedIsRefused();
            HarvestRefusesRubbish();
            SocialKeyIsAScancode();
            TheGateHoldsEveryWayRound();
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
    

        // ---- the harvest ------------------------------------------------
        //
        // The invite notification cannot ship with the program: it stacks
        // among other notices whose height nobody can predict. So the program
        // learns it on the owner's own screen, by diffing a frame that has an
        // invite against one that does not. Everything below is the arithmetic
        // of that diff, which is the part that decides WHAT the program will
        // later look for - a wrong box here means it hunts for the wrong thing
        // for ever.

        private static byte[] Flat(int w, int h, byte v)
        {
            byte[] b = new byte[w * h];
            for (int i = 0; i < b.Length; i++) b[i] = v;
            return b;
        }

        private static void Block(byte[] b, int w, int x, int y, int bw, int bh, byte v)
        {
            for (int ry = 0; ry < bh; ry++)
                for (int rx = 0; rx < bw; rx++)
                    b[(y + ry) * w + (x + rx)] = v;
        }

        // A block that appeared where there was nothing is exactly what the
        // harvest returns: that box, at that size, cut out of the AFTER frame.
        public static void HarvestFindsWhatAppeared()
        {
            const int w = 200, h = 400;
            byte[] before = Flat(w, h, 30);
            byte[] after = Flat(w, h, 30);
            Block(after, w, 20, 300, 120, 30, 200);

            string error;
            Stencil s = InviteBack.Harvest(before, after, w, h, InviteBack.NoticeChange, out error);
            TestKit.Eq(s.W, 120, "the harvest is as wide as what appeared: " + error);
            TestKit.Eq(s.H, 30, "and as tall");
            TestKit.Eq(s.Ink == null ? -1 : s.Ink.Length, 120 * 30, "the ink is the whole box");
            TestKit.Eq(error, "", "and nothing went wrong");

            // It is cut out of AFTER, not BEFORE: every pixel is the block.
            bool allBlock = s.Ink != null;
            if (s.Ink != null)
                for (int i = 0; i < s.Ink.Length; i++) if (s.Ink[i] != 200) allBlock = false;
            TestKit.Ok(allBlock, "and it is the new pixels, not the old ones");

            // A change smaller than the floor is not a change at all.
            byte[] faint = Flat(w, h, 30);
            Block(faint, w, 20, 300, 120, 30, 40);      // +10, under NoticeChange
            Stencil none = InviteBack.Harvest(before, faint, w, h, InviteBack.NoticeChange, out error);
            TestKit.Eq(none.W, 0, "a faint change is below the floor");
        }

        // Two identical frames mean he pressed the button with no invite on
        // screen. That is a sentence in the status line, not an exception and
        // not an empty stencil that would later match everything.
        public static void NothingChangedIsNotAStencil()
        {
            const int w = 120, h = 200;
            byte[] same = Flat(w, h, 77);
            string error;
            Stencil s = InviteBack.Harvest(same, (byte[])same.Clone(), w, h,
                InviteBack.NoticeChange, out error);
            TestKit.Eq(s.W, 0, "nothing changed, so there is nothing to keep");
            TestKit.Ok(error.Length > 0, "and it says so: " + error);
        }

        // Half the band moving is the game doing something else - a zone load,
        // a flask bar, a weather change. Keeping that as the notification
        // would make the program click on the slightest flicker.
        public static void TooMuchChangedIsRefused()
        {
            const int w = 100, h = 200;
            byte[] before = Flat(w, h, 10);
            byte[] after = Flat(w, h, 10);
            Block(after, w, 0, 0, 100, 150, 220);      // three quarters of the band
            string error;
            Stencil s = InviteBack.Harvest(before, after, w, h, InviteBack.NoticeChange, out error);
            TestKit.Eq(s.W, 0, "a change that big is not a notification");
            TestKit.Ok(error.Length > 0, "and it says why: " + error);

            // A strip is still accepted, so the refusal has a real edge rather
            // than refusing everything that ever changes.
            byte[] ok = Flat(w, h, 10);
            Block(ok, w, 0, 0, 100, 40, 220);
            Stencil kept = InviteBack.Harvest(before, ok, w, h, InviteBack.NoticeChange, out error);
            TestKit.Eq(kept.H, 40, "a strip is fine: " + error);
        }

        // Null buffers and sizes that disagree come from a failed grab, which
        // happens the moment the owner alt-tabs mid-press.
        public static void HarvestRefusesRubbish()
        {
            string error;
            byte[] good = Flat(50, 50, 5);

            TestKit.Eq(InviteBack.Harvest(null, good, 50, 50, 24, out error).W, 0, "a null baseline");
            TestKit.Ok(error.Length > 0, "says why: " + error);
            TestKit.Eq(InviteBack.Harvest(good, null, 50, 50, 24, out error).W, 0, "a null frame");
            TestKit.Eq(InviteBack.Harvest(good, Flat(60, 60, 5), 50, 50, 24, out error).W, 0,
                "two frames of different sizes");
            TestKit.Ok(error.Length > 0, "says why: " + error);
            TestKit.Eq(InviteBack.Harvest(good, good, 0, 0, 24, out error).W, 0, "a zero-sized band");
            TestKit.Eq(InviteBack.Harvest(good, good, 50, 50, 24, out error).W, 0,
                "and the same buffer twice is still nothing");
        }

        // The Social key is typed by the owner as a letter and sent as a set-1
        // scancode, because PoE reads scancodes and he may be on a Russian
        // layout. An unknown key is 0 - the sequence refuses to run rather
        // than tapping something random in the middle of a fight.
        public static void SocialKeyIsAScancode()
        {
            TestKit.Eq(InviteBack.ScanForKey(""), 0x24, "empty means J, the game's default");
            TestKit.Eq(InviteBack.ScanForKey(null), 0x24, "and so does nothing at all");
            TestKit.Eq(InviteBack.ScanForKey("j"), 0x24, "lower case j is J");
            TestKit.Eq(InviteBack.ScanForKey("J"), 0x24, "and so is upper case");
            TestKit.Eq(InviteBack.ScanForKey(" s "), 0x1F, "spaces around it do not matter");
            TestKit.Eq(InviteBack.ScanForKey("q"), 0x10, "Q is the top-left letter");
            TestKit.Eq(InviteBack.ScanForKey("m"), 0x32, "M is the bottom-right one");
            TestKit.Eq(InviteBack.ScanForKey("7"), 0, "a digit is not a letter we know");
            TestKit.Eq(InviteBack.ScanForKey("\u0436"), 0, "and neither is a Cyrillic one");
            TestKit.Eq(InviteBack.ScanForKey("jk"), 0, "two letters are not a key");
        }
    

        // ---- the gate ---------------------------------------------------
        //
        // Six conditions, every one of them a way this feature could move the
        // mouse when it must not. They are one pure function precisely so the
        // whole thing can be stated here instead of being read out of a
        // sequence that needs the game running.
        public static void TheGateHoldsEveryWayRound()
        {
            DateTime now = new DateTime(2026, 12, 20, 18, 0, 0, DateTimeKind.Utc);
            DateTime old = now.AddSeconds(-30);
            double every = InviteBack.InviteBackEverySeconds;

            TestKit.Ok(InviteBack.MayRun(true, true, false, true, true, now, old, every),
                "everything clear and it may run");

            TestKit.Ok(!InviteBack.MayRun(false, true, false, true, true, now, old, every),
                "the switch is off");
            TestKit.Ok(!InviteBack.MayRun(true, false, false, true, true, now, old, every),
                "no round is live - he is not recruiting");
            TestKit.Ok(!InviteBack.MayRun(true, true, true, true, true, now, old, every),
                "the party is full: a sixth invite must not go out");
            TestKit.Ok(!InviteBack.MayRun(true, true, false, false, true, now, old, every),
                "the game is not in front - he alt-tabbed");
            TestKit.Ok(!InviteBack.MayRun(true, true, false, true, false, now, old, every),
                "there is no notice to look for");

            // Too soon. A step that fails sets lastTry, so this is also what
            // keeps a broken sequence from running flat out.
            TestKit.Ok(!InviteBack.MayRun(true, true, false, true, true,
                now, now.AddSeconds(-1), every), "one second after the last try is too soon");
            TestKit.Ok(!InviteBack.MayRun(true, true, false, true, true,
                now, now.AddSeconds(-(every - 0.5)), every), "and so is half a second short");
            TestKit.Ok(InviteBack.MayRun(true, true, false, true, true,
                now, now.AddSeconds(-every), every), "exactly the interval is long enough");

            // A never-run feature has lastTry at its zero value, and that must
            // not read as "just tried".
            TestKit.Ok(InviteBack.MayRun(true, true, false, true, true,
                now, DateTime.MinValue, every), "the very first pass may run");

            // A clock that went backwards (he changed the time, or the machine
            // resumed) must not lock the feature out for hours.
            TestKit.Ok(InviteBack.MayRun(true, true, false, true, true,
                now, now.AddHours(3), every), "a last try in the future is not a lock-out");

            // And the interval itself is sane: often enough to catch an invite
            // before the buyer gives up, rare enough not to grab the screen
            // every frame.
            TestKit.Ok(every >= 2.0 && every <= 10.0,
                "the retry interval is between 2 and 10 seconds: " + every);
        }
    }
}
