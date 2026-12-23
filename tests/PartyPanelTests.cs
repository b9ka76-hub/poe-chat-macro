using System;
using System.Collections.Generic;

namespace PoeChatMacro
{
    // Reading the party panel, without a screen. Every frame here is built in
    // code: a bright-bordered square on a dark, slightly noisy background is
    // all the signal the real panel gives us either.
    internal static class PartyPanelTests
    {
        private const int W = 320;
        private const int H = 1000;

        // The owner's own screen, measured: 1920x1080, windowed fullscreen.
        private const int MeasuredY0 = 204;
        private const int MeasuredPitch = 70;
        private const int MeasuredX0 = 8;
        private const int MeasuredX1 = 72;

        public static void RunAll()
        {
            Edges();
            Counting();
            Holes();
            Blindness();
            Calibration();
            MeasuredFrame();
            Drift();
            LiveThresholds();
            SmallPartyBeatsADecoy();
            CalibrationStopsWhereTheCounterStops();
            DescribesWhatItSaw();
            NoPartyIsRefused();
            FourManBothZones();
            DesktopIsNotAParty();
            TheSameReadingIsNotNews();
            TheRefillStopsOnceThePartyHasBeenFull();
            ThePollerHandsEveryReadingOver();
        }

        // The four frames that decided the rule, all measured off the owner's
        // own screen. The two real parties are the SAME four people - once in a
        // different zone (grey portraits, no health bars) and once in his own
        // (coloured, with bars) - and the gate that shipped read the first as 4
        // and the second as 2.
        //
        // The numbers below are the edge profile of the portrait band, read off
        // his captures: rows at y 200/271/341/411, pitch 71.
        //
        //   out of zone  6758 / 6723 / 6756 / 6757, band max 6758 at y=200
        //   in zone      6449 / 6400 / 6446 / 6451, band max 7533 at y=782
        //
        // Three of the four out-of-zone numbers and the Edge they produce are
        // his Describe line verbatim ("max6758 ... ink 6758/6757/6756 ...
        // edge3716"), which is how this reconstruction was checked: the fixture
        // reproduces that 3716 exactly. The second row is the one his line does
        // not name, so it is the ratio measured off the capture, 99.5%.
        //
        // In zone the same holds for max7533 and the 6446 at y=341. The 6400 at
        // y=271 is the one value chosen rather than read: the capture puts it at
        // 85.1% of the band maximum and the gate sat at 85.0%, so the two are
        // within measurement error of each other and only the outcome he saw -
        // two rows at pitch 135 - says which side it fell on. It is set to the
        // low side, because that is the frame that has to stay fixed.
        //
        // y=782 is nowhere near the panel - it is the bottom third of the
        // screen - and it is what broke the count: against it the four
        // identical rows measure 85.6/84.9/85.5/85.6 per cent and straddle an
        // 85% gate, so every second row failed and the search locked 135.
        // Against the loudest line inside the panel's own span they measure
        // 99.9/99.2/99.9/100 per cent, which is what identical stone frames
        // look like.
        private const int FourTop = 200;
        private const int FourPitch = 71;

        private static byte[] FourManFrame(bool inZone)
        {
            byte[] g = ExactFrame(FrameW, FrameH, FrameBg);
            int[] tops = inZone ? new int[] { 6449, 6400, 6446, 6451 }
                                : new int[] { 6758, 6723, 6756, 6757 };
            for (int i = 0; i < 4; i++)
                ExactLine(g, FrameW, FrameH, FourTop + FourPitch * i,
                          MeasuredX0, MeasuredX1, FrameBg, tops[i]);

            // the buff-icon strip, on both frames
            ExactLine(g, FrameW, FrameH, 14, MeasuredX0, MeasuredX1, FrameBg,
                      inZone ? 6598 : 6599);

            if (inZone)
            {
                // The line that set the band maximum and broke the gate, far
                // below the panel, plus the health bars inside the stack - the
                // loudest of them is 5099, well under the portrait frames.
                ExactLine(g, FrameW, FrameH, 782, MeasuredX0, MeasuredX1, FrameBg, 7533);
                ExactLine(g, FrameW, FrameH, 261, MeasuredX0, MeasuredX1, FrameBg, 3500);
                ExactLine(g, FrameW, FrameH, 314, MeasuredX0, MeasuredX1, FrameBg, 5080);
                ExactLine(g, FrameW, FrameH, 332, MeasuredX0, MeasuredX1, FrameBg, 3500);
                ExactLine(g, FrameW, FrameH, 384, MeasuredX0, MeasuredX1, FrameBg, 5099);
                ExactLine(g, FrameW, FrameH, 402, MeasuredX0, MeasuredX1, FrameBg, 4318);
                ExactLine(g, FrameW, FrameH, 476, MeasuredX0, MeasuredX1, FrameBg, 5065);
                ExactLine(g, FrameW, FrameH, 853, MeasuredX0, MeasuredX1, FrameBg, 3810);
            }
            else
            {
                ExactLine(g, FrameW, FrameH, 16, MeasuredX0, MeasuredX1, FrameBg, 2673);
                ExactLine(g, FrameW, FrameH, 48, MeasuredX0, MeasuredX1, FrameBg, 3772);
                ExactLine(g, FrameW, FrameH, 258, MeasuredX0, MeasuredX1, FrameBg, 3084);
                ExactLine(g, FrameW, FrameH, 332, MeasuredX0, MeasuredX1, FrameBg, 2900);
                ExactLine(g, FrameW, FrameH, 388, MeasuredX0, MeasuredX1, FrameBg, 3079);
                ExactLine(g, FrameW, FrameH, 402, MeasuredX0, MeasuredX1, FrameBg, 2900);
                ExactLine(g, FrameW, FrameH, 476, MeasuredX0, MeasuredX1, FrameBg, 4525);
                ExactLine(g, FrameW, FrameH, 853, MeasuredX0, MeasuredX1, FrameBg, 3957);
            }
            return g;
        }

        private static void FourManBothZones()
        {
            TestKit.Suite("Party: the same four people, in zone and out of it");

            for (int k = 0; k < 2; k++)
            {
                bool inZone = k == 1;
                string where = inZone ? "in his own zone, with health bars"
                                      : "in another zone, grey portraits";
                byte[] g = FourManFrame(inZone);

                string error;
                PanelShape s = PartyPanel.Calibrate(g, FrameW, FrameH, out error);
                TestKit.Ok(error == null, "four people calibrate, " + where
                    + "   [" + PartyPanel.Describe(g, FrameW, FrameH) + "]");
                TestKit.Eq(s.Pitch, FourPitch,
                    "at the pitch the portraits really sit apart, " + where);
                TestKit.Ok(Math.Abs(s.Y0 - FourTop) <= PartyPanel.TopWindow,
                    "anchored on the first portrait, " + where);

                bool readable;
                TestKit.Eq(PartyPanel.Count(g, FrameW, FrameH, s, 5, out readable), 4,
                    "and four people are counted as four, " + where);
                TestKit.Ok(readable, "cleanly, " + where);
            }

            // The exact regression: the in-zone frame used to lock twice the
            // pitch and report half the party, because it was reading every
            // second row. Both numbers are pinned, not just the count.
            string said = PartyPanel.Describe(FourManFrame(true), FrameW, FrameH);
            TestKit.Ok(said.IndexOf("71 y200 n4") >= 0,
                "the in-zone frame reads 4 rows at pitch 71, not 2 at 135   [" + said + "]");
            TestKit.Ok(said.IndexOf("max7533") >= 0,
                "with the band maximum still set by the line at y=782, as measured");

            // And the margins, as numbers, so a later tweak to PanelPercent has
            // to argue with them. Against the whole band the in-zone party is
            // 85% - on the gate - and against its own span it is 99%.
            TestKit.Eq(6400 * 100 / 7533, 84,
                "measured: the in-zone party sits ON the old band-maximum gate");
            TestKit.Eq(6400 * 100 / 6451, 99,
                "and 99% of the loudest line inside the panel's own span");
            TestKit.Eq(6723 * 100 / 6758, 99,
                "the out-of-zone party likewise");
            TestKit.Eq(2976 * 100 / 3960, 75,
                "while the empty hideout's phantom run is 75% of its own span");
            TestKit.Ok(99 - PartyPanel.PanelPercent >= 10
                    && PartyPanel.PanelPercent - 75 >= 10,
                "which leaves at least 10 points of headroom on both sides of the gate");
        }

        // Two further captures of the owner's plain Windows desktop, no game on
        // screen. Their winning phantom runs measured 54.6% and 63.8% of the
        // band maximum at the weakest row; against their own span they could be
        // anything, so they are built here at the worst case - rows identical
        // to each other, which the span gate cannot tell from a panel. They are
        // what the band floor is for, and the only thing it is for.
        private static byte[] DesktopFrame(int rowInk)
        {
            byte[] g = ExactFrame(FrameW, FrameH, FrameBg);
            ExactLine(g, FrameW, FrameH, 60, MeasuredX0, MeasuredX1, FrameBg, 6000);
            ExactLine(g, FrameW, FrameH, 500, MeasuredX0, MeasuredX1, FrameBg, rowInk);
            ExactLine(g, FrameW, FrameH, 548, MeasuredX0, MeasuredX1, FrameBg, 1500);
            ExactLine(g, FrameW, FrameH, 560, MeasuredX0, MeasuredX1, FrameBg, rowInk);
            ExactLine(g, FrameW, FrameH, 608, MeasuredX0, MeasuredX1, FrameBg, 1500);
            return g;
        }

        private static void DesktopIsNotAParty()
        {
            TestKit.Suite("Party: a desktop with no game on it is not a party");

            int[] inks = new int[] { 3276, 3828 };      // 54.6% and 63.8% of 6000
            for (int i = 0; i < inks.Length; i++)
            {
                byte[] g = DesktopFrame(inks[i]);
                string error;
                PanelShape s = PartyPanel.Calibrate(g, FrameW, FrameH, out error);
                TestKit.Ok(error != null, "a desktop capture at " + inks[i]
                    + " is refused   [" + PartyPanel.Describe(g, FrameW, FrameH) + "]");
                TestKit.Ok(error != null && error.IndexOf("панел") >= 0,
                    "and says the panel is not there, got '" + error + "'");
                TestKit.Eq(s.Pitch, 0, "and comes back zeroed");
                TestKit.Ok(inks[i] * 100 / 6000 < PartyPanel.PanelFloorPercent,
                    "because its loudest phantom row is under the band floor");
            }

            // The floor must not be reachable by the real parties: the weakest
            // row of the dimmer one is 85% of its band maximum.
            TestKit.Ok(6400 * 100 / 7533 > PartyPanel.PanelFloorPercent,
                "while the in-zone party clears the floor with room to spare");
        }

        // The frame the owner photographed while ALONE in his hideout, read off
        // his own screen: 160x900, max 6530 at y=11 and 4522 at y=57 (the buff
        // icon strip), 3960 at y=853, and the loudest row under the bar at
        // y=34 with 2574. There is no party panel on it at all.
        //
        // Calibrate used to answer "готово ... pitch40 y831 n2 ... ok": two
        // rows of ordinary game scenery in the lower half of the band, forty
        // pixels apart, each barely over a bar that is itself only 40% of a
        // buff icon. Count then reported «сейчас в пати 2» for an empty party,
        // and that number goes straight into a live round.
        private const int EmptyTop = 831;      // where the phantom locked
        private const int EmptyPitch = 40;     // at the smallest pitch allowed

        private static byte[] EmptyHideoutFrame()
        {
            byte[] g = ExactFrame(FrameW, FrameH, FrameBg);

            // the buff-icon strip at the top, which sets max and therefore bar
            ExactLine(g, FrameW, FrameH, 11, MeasuredX0, MeasuredX1, FrameBg, 6530);
            ExactLine(g, FrameW, FrameH, 57, MeasuredX0, MeasuredX1, FrameBg, 4522);
            ExactLine(g, FrameW, FrameH, 34, MeasuredX0, MeasuredX1, FrameBg, 2574);

            // scenery in the lower part of the band: two lines just over the
            // bar, each with a faint line in the next row's bottom window
            ExactLine(g, FrameW, FrameH, EmptyTop, MeasuredX0, MeasuredX1, FrameBg, 2976);
            ExactLine(g, FrameW, FrameH, EmptyTop + EmptyPitch - 10, MeasuredX0, MeasuredX1,
                      FrameBg, 1400);
            ExactLine(g, FrameW, FrameH, EmptyTop + EmptyPitch, MeasuredX0, MeasuredX1,
                      FrameBg, 2976);
            ExactLine(g, FrameW, FrameH, EmptyTop + EmptyPitch * 2 - 15, MeasuredX0,
                      MeasuredX1, FrameBg, 1400);
            ExactLine(g, FrameW, FrameH, 853, MeasuredX0, MeasuredX1, FrameBg, 3960);
            return g;
        }

        private static void NoPartyIsRefused()
        {
            TestKit.Suite("Party: an empty hideout is not a party of two");

            string error;
            PanelShape s = PartyPanel.Calibrate(EmptyHideoutFrame(), FrameW, FrameH, out error);
            TestKit.Ok(error != null,
                "no panel on screen is refused, not calibrated   ["
                    + PartyPanel.Describe(EmptyHideoutFrame(), FrameW, FrameH) + "]");
            TestKit.Eq(s.Pitch, 0, "and comes back zeroed");
            TestKit.Ok(error != null && error.IndexOf("панел") >= 0,
                "and says the panel is not there, got '" + error + "'");

            // The refusal must not come from the scenery being quiet: it is
            // loud enough to clear the bar. It is the gap between it and the
            // panel's own contrast that tells them apart.
            bool readable;
            TestKit.Eq(PartyPanel.Count(EmptyHideoutFrame(), FrameW, FrameH, s, 5,
                out readable), 0, "an uncalibrated shape counts nobody");
        }

        // ------------------------------------------------------------ frames

        // Dark but not black: a real capture of the game is never a flat zero,
        // and IsBlank must not mistake a dim corner of the UI for a dead grab.
        private static byte[] NewFrame(int w, int h)
        {
            byte[] g = new byte[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    g[y * w + x] = (byte)(18 + ((x * 31 + y * 17) % 7));
            return g;
        }

        // One occupied slot: a bright line where the frame's top is, another
        // where its bottom is. A single bright row leaves a sharp step both
        // above and below it, which is exactly what the stone frame does.
        private static void DrawRow(byte[] g, int w, int h, int top, int height,
                                    int x0, int x1)
        {
            Line(g, w, h, top + 1, x0, x1, 255);
            Line(g, w, h, top + height + 1, x0, x1, 255);
        }

        private static void Line(byte[] g, int w, int h, int y, int x0, int x1, byte v)
        {
            if (y < 0 || y >= h) return;
            for (int x = x0; x < x1 && x < w; x++) g[y * w + x] = v;
        }

        // A frame whose rows carry an exact edge energy, so a test can speak in
        // the numbers that were measured on the real panel instead of in
        // "bright" and "dark".
        private static byte[] ExactFrame(int w, int h, byte bg)
        {
            byte[] g = new byte[w * h];
            for (int i = 0; i < g.Length; i++) g[i] = bg;
            return g;
        }

        private static void ExactLine(byte[] g, int w, int h, int y, int x0, int x1,
                                      byte bg, int total)
        {
            if (y + 1 < 0 || y + 1 >= h) return;
            int n = x1 - x0;
            int step = total / n;
            int rest = total % n;
            for (int x = x0; x < x1; x++)
            {
                int d = step + (x - x0 < rest ? 1 : 0);
                g[(y + 1) * w + x] = (byte)(bg + d);
            }
        }

        private static void ExactRow(byte[] g, int w, int h, int top, int height,
                                     byte bg, int topEnergy, int bottomEnergy)
        {
            ExactLine(g, w, h, top, MeasuredX0, MeasuredX1, bg, topEnergy);
            ExactLine(g, w, h, top + height, MeasuredX0, MeasuredX1, bg, bottomEnergy);
        }

        private static PanelShape Measured()
        {
            PanelShape s = new PanelShape();
            s.Y0 = MeasuredY0;
            s.Pitch = MeasuredPitch;
            s.X0 = MeasuredX0;
            s.X1 = MeasuredX1;
            s.Edge = 1900;     // ~45% of the measured occupied median
            return s;
        }

        private static byte[] Party(int people)
        {
            byte[] g = NewFrame(W, H);
            for (int i = 0; i < people; i++)
                DrawRow(g, W, H, MeasuredY0 + MeasuredPitch * i, MeasuredPitch - 8,
                        MeasuredX0, MeasuredX1);
            return g;
        }

        private static int Read(byte[] g, out bool readable)
        {
            return PartyPanel.Count(g, W, H, Measured(), 5, out readable);
        }

        // ------------------------------------------------------------- tests

        private static void Edges()
        {
            TestKit.Suite("Party: edge energy");

            byte[] g = Party(1);
            TestKit.Ok(PartyPanel.EdgeAt(g, W, H, MeasuredY0, MeasuredX0, MeasuredX1) > 10000,
                "a frame's top line is a loud horizontal step");
            TestKit.Ok(PartyPanel.EdgeAt(g, W, H, MeasuredY0 + 30, MeasuredX0, MeasuredX1) < 1000,
                "the middle of a portrait is not");
            TestKit.Eq(PartyPanel.EdgeAt(g, W, H, H - 1, MeasuredX0, MeasuredX1), 0,
                "the last row has nothing below it to compare with");
            TestKit.Eq(PartyPanel.EdgeAt(g, W, H, -5, MeasuredX0, MeasuredX1), 0,
                "a negative row reads as no energy, not as a crash");
            TestKit.Eq(PartyPanel.EdgeAt(null, W, H, 10, 0, 10), 0,
                "no buffer reads as no energy");
        }

        private static void Counting()
        {
            TestKit.Suite("Party: how many people are in it");

            bool readable;
            TestKit.Eq(Read(Party(0), out readable), 0, "an empty panel is nobody");
            TestKit.Ok(readable, "and an empty panel is still a readable answer");

            TestKit.Eq(Read(Party(1), out readable), 1, "one row is one party member");
            TestKit.Ok(readable, "one row reads cleanly");

            TestKit.Eq(Read(Party(3), out readable), 3, "three rows are three members");
            TestKit.Ok(readable, "three rows read cleanly");

            // The owner is not in the panel, so five rows is a full six-man party.
            TestKit.Eq(Read(Party(5), out readable), 5, "five rows are a full party");
            TestKit.Ok(readable, "a full party reads cleanly");

            byte[] six = Party(6);
            TestKit.Eq(PartyPanel.Count(six, W, H, Measured(), 5, out readable), 5,
                "the scan stops at the row cap the caller passes");
        }

        private static void Holes()
        {
            TestKit.Suite("Party: when the panel cannot be trusted");

            // Rows fill top-down with no gaps, so a hole is not a party of one -
            // it is a window laid over the second slot, and the caller must keep
            // whatever it counted last.
            byte[] g = NewFrame(W, H);
            DrawRow(g, W, H, MeasuredY0, MeasuredPitch - 8, MeasuredX0, MeasuredX1);
            DrawRow(g, W, H, MeasuredY0 + MeasuredPitch * 2, MeasuredPitch - 8,
                    MeasuredX0, MeasuredX1);

            bool readable;
            PartyPanel.Count(g, W, H, Measured(), 5, out readable);
            TestKit.Ok(!readable, "a gap in the stack means something is covering the panel");
        }

        private static void Blindness()
        {
            TestKit.Suite("Party: captures that say nothing");

            byte[] black = new byte[W * H];
            TestKit.Ok(PartyPanel.IsBlank(black, W, H),
                "an all-black grab is blank, which is what exclusive fullscreen gives");
            TestKit.Ok(!PartyPanel.IsBlank(Party(5), W, H),
                "a real frame of the game is not blank");

            bool readable;
            TestKit.Eq(PartyPanel.Count(black, W, H, Measured(), 5, out readable), 0,
                "a black frame counts nobody");
            TestKit.Ok(!readable, "and says so instead of reporting an empty party");

            // An uncalibrated shape is the same kind of "no information".
            PartyPanel.Count(Party(5), W, H, new PanelShape(), 5, out readable);
            TestKit.Ok(!readable, "an uncalibrated shape is never a trustworthy count");

            // A shape that points off the bottom of the buffer must read as
            // empty, not walk past the end of the array.
            PanelShape far = Measured();
            far.Y0 = H - 3;
            TestKit.Eq(PartyPanel.Count(Party(5), W, H, far, 5, out readable), 0,
                "a shape pointing past the bottom reads nothing and stays in bounds");

            PanelShape huge = Measured();
            huge.Pitch = 100000;
            TestKit.Eq(PartyPanel.Count(Party(5), W, H, huge, 5, out readable), 0,
                "an absurd pitch stays in bounds too");
        }

        private static void Calibration()
        {
            TestKit.Suite("Party: calibrating on an unknown screen");

            // Deliberately NOT the owner's geometry: this is the test that
            // proves no monitor size is baked in anywhere.
            const int y0 = 311;
            const int pitch = 104;
            const int x0 = 12;
            const int x1 = 96;

            byte[] g = NewFrame(W, H);
            for (int i = 0; i < 4; i++)
                DrawRow(g, W, H, y0 + pitch * i, pitch - 8, x0, x1);

            string error;
            PanelShape s = PartyPanel.Calibrate(g, W, H, out error);
            TestKit.Ok(error == null, "a frame with four rows calibrates");
            TestKit.Eq(s.Pitch, pitch, "the row pitch comes back from the frame itself");
            TestKit.Ok(Math.Abs(s.Y0 - y0) <= 1, "and so does the first row's top");
            TestKit.Ok(s.Edge > 0, "with a threshold taken from this screen's contrast");

            bool readable;
            TestKit.Eq(PartyPanel.Count(g, W, H, s, 5, out readable), 4,
                "and the recovered shape counts the right number of people");
            TestKit.Ok(readable, "on a geometry nobody hardcoded");

            // One row says nothing about a pitch, and guessing one would send
            // the engine inviting into a party that is already full.
            byte[] one = NewFrame(W, H);
            DrawRow(one, W, H, y0, pitch - 8, x0, x1);
            PanelShape bad = PartyPanel.Calibrate(one, W, H, out error);
            TestKit.Ok(error != null, "a single row is refused, not guessed at");
            TestKit.Eq(bad.Pitch, 0, "and the shape comes back zeroed");
            TestKit.Eq(bad.Edge, 0, "so no caller can mistake it for calibrated");

            PartyPanel.Calibrate(ExactFrame(W, H, 20), W, H, out error);
            TestKit.Ok(error != null, "a frame with no rows at all is refused as well");

            PartyPanel.Calibrate(new byte[W * H], W, H, out error);
            TestKit.Ok(error != null, "and so is a black grab");
        }

        // The panel is not nailed to one y. In the Trial of the Sekhemas its
        // own UI pushes the stack down by about half a row, and it can do that
        // in the middle of a round - which is exactly when a fixed anchor read
        // a top of 2863 over a bottom of 4719 on the live screen, having caught
        // the next frame's top line through the bottom window.
        private static void Drift()
        {
            TestKit.Suite("Party: the panel moves between scenes");

            const int drift = 35;      // half a row, as the trial moved it
            byte[] g = NewFrame(W, H);
            for (int i = 0; i < 5; i++)
                DrawRow(g, W, H, MeasuredY0 + drift + MeasuredPitch * i, MeasuredPitch - 8,
                        MeasuredX0, MeasuredX1);

            bool readable;
            int locked;
            TestKit.Eq(PartyPanel.Count(g, W, H, Measured(), 5, out readable, out locked), 5,
                "a panel pushed down half a row is still a full party");
            TestKit.Ok(readable, "and reads cleanly, not as a hole");
            TestKit.Ok(Math.Abs(locked - (MeasuredY0 + drift)) <= 1,
                "the alignment it locked onto is the one the panel actually sits at");

            // Upwards too, and the hint itself must not be what gets reported.
            byte[] up = NewFrame(W, H);
            for (int i = 0; i < 3; i++)
                DrawRow(up, W, H, MeasuredY0 - 40 + MeasuredPitch * i, MeasuredPitch - 8,
                        MeasuredX0, MeasuredX1);
            TestKit.Eq(PartyPanel.Count(up, W, H, Measured(), 5, out readable, out locked), 3,
                "a panel pulled up is counted at its new place");
            TestKit.Ok(Math.Abs(locked - (MeasuredY0 - 40)) <= 1, "and locks there, not at the hint");

            // A panel that is nowhere on screen is nobody - readably. The caller
            // starts the round on that answer, so it must not arrive as "unknown".
            TestKit.Eq(PartyPanel.Count(NewFrame(W, H), W, H, Measured(), 5,
                                        out readable, out locked), 0,
                "no panel at all is an empty party");
            TestKit.Ok(readable, "and an empty party is a usable answer, not a failure to read");

            // One very loud edge is not a party. A full-width bright line placed
            // so that a real row's top falls into its bottom window makes a
            // single-row alignment that outshines the whole panel; counting rows
            // before weighing energy is what keeps the panel winning.
            byte[] loud = NewFrame(W, H);
            for (int i = 0; i < 5; i++)
                DrawRow(loud, W, H, MeasuredY0 + MeasuredPitch * i, MeasuredPitch - 8,
                        MeasuredX0, MeasuredX1);
            Line(loud, W, H, MeasuredY0 - 60 + 1, 0, 120, 255);
            TestKit.Eq(PartyPanel.Count(loud, W, H, Measured(), 5, out readable, out locked), 5,
                "a loud edge outside the panel does not outvote five real rows");
            TestKit.Ok(Math.Abs(locked - MeasuredY0) <= 1, "and the lock stays on the panel");
        }

        // Four live frames, three party sizes, scene brightness from 23 to 57:
        // occupied rows ran 3997..5160 on the top line, and the hottest empty
        // row seen was 1430. 55% of the occupied median has to sit between them
        // with room to spare on both sides.
        private static void LiveThresholds()
        {
            TestKit.Suite("Party: the thresholds the live screen gives");

            const byte bg = 10;
            byte[] g = ExactFrame(W, H, bg);
            for (int i = 0; i < 4; i++)
                ExactRow(g, W, H, MeasuredY0 + MeasuredPitch * i, MeasuredPitch - 8,
                         bg, 3997, 2831);
            ExactRow(g, W, H, MeasuredY0 + MeasuredPitch * 4, MeasuredPitch - 8,
                     bg, 1430, 711);

            string error;
            PanelShape s = PartyPanel.Calibrate(g, W, H, out error);
            TestKit.Ok(error == null, "a frame at the dimmest measured contrast still calibrates");
            TestKit.Ok(s.Edge > 1430, "the threshold clears the hottest empty row ever measured");
            TestKit.Ok(s.Edge <= 3997, "and still lets the faintest occupied row through");

            bool readable;
            TestKit.Eq(PartyPanel.Count(g, W, H, s, 5, out readable), 4,
                "so four faint rows count as four, and the empty fifth as nothing");
            TestKit.Ok(readable, "cleanly");

            // The same two numbers against the shape the owner's screen produced,
            // to pin that the bar is a property of the panel and not of one frame.
            PanelShape fixedShape = Measured();
            fixedShape.Edge = 4250 * PartyPanel.EdgePercent / 100;
            TestKit.Ok(3997 >= fixedShape.Edge,
                "an occupied row at the measured floor of 3997 is occupied");
            TestKit.Ok(1430 < fixedShape.Edge,
                "an empty row at the measured ceiling of 1430 is not");
        }

        // The frame the owner could not calibrate: 1919x1079, two party members
        // visible, both out of zone and neither carrying a health bar. Measured
        // on it, the two portrait top lines were the two loudest lines on the
        // whole 900-row strip (6763 at y=200, 6714 at y=271, 71 apart) - and
        // Calibrate still refused, because it scored eight fixed taps and
        // charged every dead tap half the bar. The buff-icon strip in the
        // top-left corner, at pitch 43, aliases onto the second portrait on its
        // seventh tap and won 6258 to 4275; the row re-count at the decoy's
        // alignment then found one row and refused the panel it had never
        // looked at. Scoring the RUN instead is what fixes it - a decoy that
        // explains one row scores one row.
        private const int FrameW = 160;     // what ScreenGrab.GreyStrip hands back
        private const int FrameH = 900;
        private const byte FrameBg = 10;
        private const int TwoManTop = 200;
        private const int TwoManPitch = 71;

        // The bottom lines sit in the MIDDLE of the bottom window on purpose:
        // on the real frame several pitches cleared that gate, which is how the
        // coarse search came away with 68 for lines that are really 71 apart.
        private static byte[] TwoManFrame(bool withDecoy)
        {
            byte[] g = ExactFrame(FrameW, FrameH, FrameBg);
            ExactLine(g, FrameW, FrameH, TwoManTop, MeasuredX0, MeasuredX1, FrameBg, 6763);
            ExactLine(g, FrameW, FrameH, TwoManTop + 61, MeasuredX0, MeasuredX1, FrameBg, 2500);
            ExactLine(g, FrameW, FrameH, TwoManTop + TwoManPitch, MeasuredX0, MeasuredX1,
                      FrameBg, 6714);
            ExactLine(g, FrameW, FrameH, TwoManTop + TwoManPitch + 61, MeasuredX0, MeasuredX1,
                      FrameBg, 2500);
            if (withDecoy)
            {
                ExactLine(g, FrameW, FrameH, 13, MeasuredX0, MeasuredX1, FrameBg, 6000);
                ExactLine(g, FrameW, FrameH, 48, MeasuredX0, MeasuredX1, FrameBg, 2000);
                ExactLine(g, FrameW, FrameH, 56, MeasuredX0, MeasuredX1, FrameBg, 2499);
            }
            return g;
        }

        private static byte[] FullPartyFrame(int people, int pitch)
        {
            byte[] g = ExactFrame(FrameW, FrameH, FrameBg);
            for (int i = 0; i < people; i++)
            {
                int top = TwoManTop + pitch * i;
                ExactLine(g, FrameW, FrameH, top, MeasuredX0, MeasuredX1, FrameBg, 6700);
                ExactLine(g, FrameW, FrameH, top + 61, MeasuredX0, MeasuredX1, FrameBg, 3500);
            }
            return g;
        }

        private static void SmallPartyBeatsADecoy()
        {
            TestKit.Suite("Party: a two-man party is not outscored by a decoy");

            string error;
            PanelShape s = PartyPanel.Calibrate(TwoManFrame(true), FrameW, FrameH, out error);
            TestKit.Ok(error == null, "the frame he could not calibrate now calibrates");
            TestKit.Eq(s.Pitch, TwoManPitch, "at the pitch the two portraits really sit apart");
            TestKit.Ok(Math.Abs(s.Y0 - TwoManTop) <= PartyPanel.TopWindow,
                "anchored on the first portrait, not on the buff strip at y=13");
            TestKit.Ok(s.Edge > 0, "with a usable threshold");

            // Two rows is still the floor. The decoy explains exactly one row,
            // so a frame that holds nothing but the decoy is refused - run
            // scoring does not start counting rows that are not there.
            byte[] decoyOnly = ExactFrame(FrameW, FrameH, FrameBg);
            ExactLine(decoyOnly, FrameW, FrameH, 13, MeasuredX0, MeasuredX1, FrameBg, 6000);
            ExactLine(decoyOnly, FrameW, FrameH, 48, MeasuredX0, MeasuredX1, FrameBg, 2000);
            ExactLine(decoyOnly, FrameW, FrameH, 56, MeasuredX0, MeasuredX1, FrameBg, 2499);
            PanelShape none = PartyPanel.Calibrate(decoyOnly, FrameW, FrameH, out error);
            TestKit.Ok(error != null, "a decoy on its own is still not a party");
            TestKit.Eq(none.Pitch, 0, "and comes back zeroed");

            // The same two rows without the decoy, which is the plain case.
            PanelShape clean = PartyPanel.Calibrate(TwoManFrame(false), FrameW, FrameH, out error);
            TestKit.Ok(error == null, "two portraits and nothing else calibrate as well");
            TestKit.Eq(clean.Pitch, TwoManPitch, "to the same pitch");

            // The refinement, and why it is not cosmetic. The coarse search
            // settles for 68 because TopWindow forgives 3px a row; over five
            // rows that drifts 12px, past the window, and a full party would be
            // miscounted from a shape calibrated on two people.
            bool readable;
            byte[] full = FullPartyFrame(5, TwoManPitch);
            TestKit.Eq(PartyPanel.Count(full, FrameW, FrameH, s, 5, out readable), 5,
                "a shape calibrated on two people counts a full party of five");
            TestKit.Ok(readable, "cleanly");

            PanelShape coarse = s;
            coarse.Pitch = 68;
            TestKit.Ok(PartyPanel.Count(full, FrameW, FrameH, coarse, 5, out readable) < 5,
                "and the unrefined pitch of 68 would not have - which is why it is refined");
        }

        // The two frames the owner's own captures turned into numbers, and the
        // reason a calibration has to ask the counter before it saves anything.
        // A calibration exists to hand the counter a geometry to count the
        // round by, so a geometry the counter cannot use is worse than a
        // refusal: the window says "откалибровано, 2 в пати" and every
        // two-second poll from then on counts people by a grid that is not the
        // panel.
        //
        // Both fixtures are built with rows of EQUAL ink, so every contrast
        // gate in Calibrate sails through them (Describe reads sp100) and the
        // only thing left to refuse them is the question this test is about.
        private const int LowTop = 399;         // where the social panel's own boxes locked
        private const int LowPitch = 120;       // and how far apart they sit

        // party-member-context-menu-social-1920x1080, as measured: with the
        // social panel open over the portrait band, the search locks onto that
        // panel's own boxes - row 399, 120 apart, ink 5927 and 6917, the two
        // loudest lines on the strip - and Calibrate answered "row=399
        // pitch=120" and "2 in the party" on pixels whose party panel is not
        // visible at all.
        private static byte[] OffStripFrame()
        {
            byte[] g = ExactFrame(FrameW, FrameH, FrameBg);
            for (int i = 0; i < 2; i++)
            {
                int top = LowTop + LowPitch * i;
                ExactLine(g, FrameW, FrameH, top, MeasuredX0, MeasuredX1, FrameBg, 6900);
                ExactLine(g, FrameW, FrameH, top + LowPitch - 5, MeasuredX0, MeasuredX1,
                          FrameBg, 3500);
            }
            return g;
        }

        // The same defect from the other side, at the panel's own geometry: the
        // owner's two-man panel with the THIRD slot covered by something. The
        // stack fills top-down, so an occupied row after a gap is a window
        // lying over the panel - which is what Count answers readable=false to,
        // and what a calibration was happy to measure through.
        private static byte[] CoveredSlotFrame(bool covered)
        {
            byte[] g = ExactFrame(FrameW, FrameH, FrameBg);
            int[] at = { TwoManTop, TwoManTop + TwoManPitch, TwoManTop + TwoManPitch * 3 };
            int rows = covered ? 3 : 2;
            for (int i = 0; i < rows; i++)
            {
                ExactLine(g, FrameW, FrameH, at[i], MeasuredX0, MeasuredX1, FrameBg, 6700);
                ExactLine(g, FrameW, FrameH, at[i] + 60, MeasuredX0, MeasuredX1, FrameBg, 2400);
            }
            return g;
        }

        private static void CalibrationStopsWhereTheCounterStops()
        {
            TestKit.Suite("Party: a calibration stops where the counter stops");

            // ---- it does not fit the strip the counter reads
            string error;
            byte[] low = OffStripFrame();
            PanelShape bad = PartyPanel.Calibrate(low, FrameW, FrameH, out error);
            TestKit.Ok(error != null, "a stack too low and too far apart is refused   ["
                + PartyPanel.Describe(low, FrameW, FrameH) + "]");
            TestKit.Eq(bad.Pitch, 0, "and comes back zeroed, so no press can save it");
            TestKit.Eq(bad.Edge, 0, "threshold and all");
            TestKit.Ok(error != null && error.IndexOf("панел") >= 0,
                "and tells him it is not the panel, got '" + error + "'");
            TestKit.Ok(PartyPanel.Describe(low, FrameW, FrameH).IndexOf("why=offstrip") >= 0,
                "with the reading under it saying which of the two refusals it was");

            // Why, in the counter's own arithmetic: at that pitch the fifth row
            // of a full party - the panel holds PartyPanel.Slots - has its
            // bottom line past the end of the strip the grab hands back, so it
            // could never be read, and a full party would read as four.
            TestKit.Ok(LowTop + LowPitch * (PartyPanel.Slots - 1) + LowPitch
                    - PartyPanel.BottomFront >= FrameH,
                "because a full party at row 399, pitch 120 runs off a 900-row strip");
            TestKit.Ok(TwoManTop + TwoManPitch * (PartyPanel.Slots - 1) + TwoManPitch
                    - PartyPanel.BottomFront < FrameH,
                "while the real panel on that very screen - row 200, pitch 71 - fits with room to spare");

            // ---- the counter refuses the frame outright
            byte[] covered = CoveredSlotFrame(true);
            PanelShape hole = PartyPanel.Calibrate(covered, FrameW, FrameH, out error);
            TestKit.Ok(error != null, "a panel with a hole in the stack is refused too   ["
                + PartyPanel.Describe(covered, FrameW, FrameH) + "]");
            TestKit.Eq(hole.Pitch, 0, "and comes back zeroed as well");
            TestKit.Ok(PartyPanel.Describe(covered, FrameW, FrameH).IndexOf("why=covered") >= 0,
                "naming the hole rather than the pitch");

            // The counter's verdict on the very shape the calibration would
            // have handed it. This is the disagreement the fix is about: the
            // two now say the same thing about one frame.
            PanelShape would = new PanelShape();
            would.Y0 = TwoManTop;
            would.Pitch = TwoManPitch;
            would.X0 = 0;
            would.X1 = PartyPanel.BandWidth;
            would.Edge = 6700 * PartyPanel.EdgePercent / 100;
            bool readable;
            PartyPanel.Count(covered, FrameW, FrameH, would, PartyPanel.Slots, out readable);
            TestKit.Ok(!readable, "which is what the counter already said about that frame");

            // ---- the control: the refusal is about the geometry, not about a
            // small party. The same two rows with nothing over them calibrate.
            byte[] clean = CoveredSlotFrame(false);
            PanelShape ok = PartyPanel.Calibrate(clean, FrameW, FrameH, out error);
            TestKit.Ok(error == null, "the same two rows with no hole still calibrate   ["
                + PartyPanel.Describe(clean, FrameW, FrameH) + "]");
            TestKit.Eq(ok.Pitch, TwoManPitch, "at the pitch they really sit apart");
            TestKit.Eq(PartyPanel.Count(clean, FrameW, FrameH, ok, PartyPanel.Slots, out readable), 2,
                "and the counter reads two people by it");
            TestKit.Ok(readable, "cleanly");

            // And the number the two of them share is one number.
            TestKit.Eq(PartyPanel.Slots, 5, "the panel holds five: a six-man party minus the owner");
        }

        private static void DescribesWhatItSaw()
        {
            TestKit.Suite("Party: what the detector says it measured");

            // Three rows at a known pitch, with the bottom lines deliberately
            // under the bar so the loudest rows are the three portrait tops.
            byte[] g = ExactFrame(W, H, FrameBg);
            for (int i = 0; i < 3; i++)
                ExactRow(g, W, H, MeasuredY0 + MeasuredPitch * i, MeasuredPitch - 8,
                         FrameBg, 5000, 1800);

            string said = PartyPanel.Describe(g, W, H);
            TestKit.Ok(said.IndexOf("rows@204/274/344") >= 0,
                "it names the three rows it scored, loudest first   [" + said + "]");
            TestKit.Ok(said.IndexOf("ink 5000") >= 0, "with the ink it measured on them");
            TestKit.Ok(said.IndexOf("1800") >= 0,
                "and the loudest row that fell under the bar, so we can see by how much");
            TestKit.Ok(said.IndexOf("70 y204 n3") >= 0,
                "and the pitch it settled on   [" + said + "]");
            TestKit.Ok(said.IndexOf("ok") >= 0, "and that it would have calibrated");

            // The refusal it has to explain, on the frame that produced it.
            string refused = PartyPanel.Describe(TwoManFrame(true), FrameW, FrameH);
            TestKit.Ok(refused.IndexOf("160x900") >= 0, "the strip size it actually captured");
            TestKit.Ok(refused.IndexOf("6763") >= 0, "the loudest line on the strip");
            TestKit.Ok(refused.IndexOf("71 y200 n2") >= 0,
                "and where it ends up after refinement   [" + refused + "]");

            // A black grab is not an empty party and must not read as one.
            string blank = PartyPanel.Describe(new byte[W * H], W, H);
            TestKit.Ok(blank.IndexOf("BLANK") >= 0,
                "a black grab says so   [" + blank + "]");
            TestKit.Ok(blank.IndexOf("rows@") < 0, "instead of inventing rows");

            // Nothing here may ever throw: it runs on whatever the grab handed
            // back, and it is the only thing he can read when that goes wrong.
            TestKit.Ok(PartyPanel.Describe(null, W, H).Length > 0,
                "no buffer comes back as a reason, not as an exception");
            TestKit.Ok(PartyPanel.Describe(new byte[0], 0, 0).Length > 0,
                "a zero-size strip comes back as a reason");
            TestKit.Ok(PartyPanel.Describe(new byte[100], W, H).Length > 0,
                "and so does a buffer that disagrees with the size it was given");
            TestKit.Ok(PartyPanel.Describe(new byte[100], W, H).IndexOf("rows@") < 0,
                "and none of those pretend to have measured anything");

            // It has to fit a label and a chat message. A full strip with a
            // full party on it is the longest line it ever produces.
            string longest = PartyPanel.Describe(FullPartyFrame(5, TwoManPitch),
                                                 FrameW, FrameH);
            TestKit.Ok(longest.Length <= PartyPanel.DescribeBudget,
                "a full 160x900 strip still fits the budget   [" + longest.Length + " chars]");
        }

        private static void MeasuredFrame()
        {
            TestKit.Suite("Party: the energies measured on the owner's screen");

            // Three frames of a full party on 1920x1080 gave occupied rows a
            // top edge of 4250..5160 and a bottom of 2831..3505, while the
            // first empty row sat at 1887 / 711.
            const byte bg = 10;
            byte[] g = ExactFrame(W, H, bg);
            for (int i = 0; i < 5; i++)
                ExactRow(g, W, H, MeasuredY0 + MeasuredPitch * i, MeasuredPitch - 8,
                         bg, 4250, 2831);
            ExactRow(g, W, H, MeasuredY0 + MeasuredPitch * 5, MeasuredPitch - 8,
                     bg, 1887, 711);

            TestKit.Eq(PartyPanel.EdgeAt(g, W, H, MeasuredY0, MeasuredX0, MeasuredX1), 4250,
                "the frame carries the measured top energy exactly");

            string error;
            PanelShape s = PartyPanel.Calibrate(g, W, H, out error);
            TestKit.Ok(error == null, "the measured frame calibrates");
            TestKit.Eq(s.Pitch, MeasuredPitch, "to the measured pitch of 70");
            TestKit.Ok(Math.Abs(s.Y0 - MeasuredY0) <= 1, "and the measured first row of 204");
            TestKit.Ok(s.Edge > 1887 && s.Edge < 2831,
                "with a threshold above the empty row and below the occupied one");

            bool readable;
            TestKit.Eq(PartyPanel.Count(g, W, H, s, 5, out readable), 5,
                "and counts the full party as five");
            TestKit.Ok(readable, "cleanly, with the sixth slot left out of it");
        }

        // The poller reads the panel every two seconds and hands the engine
        // every reading, not only a changed one - that is what keeps the
        // screen the party's witness while nothing moves. The same reading
        // again is not news, though. The screen said three before the game
        // refused an invite, so three after the refusal proves nobody left;
        // re-opening the round on it, with Refill on, was a loop: resume,
        // invite, "party is already full", resume again on the next poll.
        private static void TheSameReadingIsNotNews()
        {
            TestKit.Suite("Party: the same reading again is not news");

            InviteConfig cfg = new InviteConfig();
            cfg.Slots = 5;
            cfg.ResumeOnLeave = true;
            cfg.OnlyGameFull = true;
            Vocabulary v = cfg.Voc;
            InviteEngine e = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            DateTime t0 = new DateTime(2026, 12, 23, 20, 0, 0);
            e.NewRound(t0);

            // A minute of the poller seeing the same three, every two seconds.
            int acted = 0;
            for (int s = 2; s <= 60; s += 2)
                acted += e.SeeParty(3, t0.AddSeconds(s)).Count;
            TestKit.Eq(acted, 0, "a minute of the same three asks for nothing");
            TestKit.Eq(e.Seen, 3, "and the count is still believed");
            TestKit.Ok(e.ScreenFresh(t0.AddSeconds(61)),
                "and the screen is still the witness, 59 s after its first reading");

            // The game refuses an invite: by its own count the party is full.
            List<InviteAction> refused = e.Feed(ChatLog.Parse(
                "[INFO Client 1] : Failed to send invitation because your party is already full."),
                t0.AddSeconds(61));
            TestKit.Eq(Kinds(refused, ActionKind.StopCycle), 1, "the game's refusal stops the round");
            TestKit.Ok(e.PartyFull, "and calls the party full");

            // The screen keeps saying three.
            int resumed = 0, after = 0;
            for (int s = 62; s <= 70; s += 2)
            {
                List<InviteAction> acts = e.SeeParty(3, t0.AddSeconds(s));
                resumed += Kinds(acts, ActionKind.ResumeCycle);
                after += acts.Count;
            }
            TestKit.Eq(resumed, 0, "three again does not re-open a round the game called full");
            TestKit.Eq(after, 0, "nor does anything else");
            TestKit.Ok(e.PartyFull, "the party stays full");

            // Somebody really leaves: the reading changes, and that is news.
            List<InviteAction> left = e.SeeParty(2, t0.AddSeconds(72));
            TestKit.Eq(Kinds(left, ActionKind.ResumeCycle), 1, "two is news: the round re-opens, once");
            TestKit.Ok(!e.PartyFull, "and the party is not called full any more");

            // It fills again, so the last reading of this round is five.
            List<InviteAction> full = e.SeeParty(5, t0.AddSeconds(90));
            TestKit.Eq(Kinds(full, ActionKind.StopCycle), 1, "five on screen stops it again");

            // A new round forgets what the screen said: its first reading is
            // news even when it is the same five the last round ended on.
            e.NewRound(t0.AddSeconds(120));
            List<InviteAction> first = e.SeeParty(5, t0.AddSeconds(122));
            TestKit.Eq(Kinds(first, ActionKind.StopCycle), 1,
                "the first five of a new round stops the spam");
            TestKit.Ok(e.PartyFull, "and the new round is full");
        }

        // Once the party has been full in this round, the refill is done for
        // good. His rule, 2026-12-23, out of his own journal of 1.15.0: the
        // panel read five at 01:53:53 and the cycle stopped itself ("Party
        // full - 5 on screen."); he never pressed Stop, so the round stayed
        // open and he went off to carry the party. At 01:55:41, nearly two
        // minutes later, one of them stepped out of the area, the panel read
        // four, and the refill put the spam back on in the middle of the carry
        // ("resume: resume - 4 of 5 on screen.") - five seconds before he
        // stopped it by hand. The same again at 02:06:54. The 1.14.1 runOn
        // gate is not at fault: his run WAS on. The feature was: «больше не
        // добирать» - another man costs him a press of Start.
        //
        // What a round counted full is: the panel reading the slots, or that
        // many walking in. The game's own refusal is not - it can land on a
        // party of three (see the suite above), and the refill while he is
        // still recruiting is the one thing that must keep working.
        private static void TheRefillStopsOnceThePartyHasBeenFull()
        {
            TestKit.Suite("Party: the refill stops for good once the party has been full");

            InviteConfig cfg = new InviteConfig();
            cfg.Slots = 5;
            cfg.ResumeOnLeave = true;
            cfg.OnlyGameFull = true;
            Vocabulary v = cfg.Voc;
            InviteEngine e = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            DateTime t0 = new DateTime(2026, 12, 23, 1, 51, 30);
            e.NewRound(t0);

            // 01:53:53 - five on the panel: the cycle stops, the round stays open.
            List<InviteAction> full = e.SeeParty(5, t0.AddSeconds(143), true);
            TestKit.Eq(Kinds(full, ActionKind.StopCycle), 1, "five on screen stops the spam");
            TestKit.Ok(e.WasFull, "and the round remembers it has been full");

            // 01:55:41 - he is carrying; one of them steps out of the area.
            List<InviteAction> left = e.SeeParty(4, t0.AddSeconds(251), true);
            TestKit.Eq(Kinds(left, ActionKind.ResumeCycle), 0,
                "nobody re-opens the round behind him in the middle of a carry");
            TestKit.Eq(left.Count, 0, "and nothing else is asked for either");
            TestKit.Ok(e.PartyFull, "the party stays full");

            // However the party empties after that, it stays quiet.
            int[] counts = { 3, 2, 1, 0, 1, 2, 3, 4 };
            int more = 0;
            for (int i = 0; i < counts.Length; i++)
                more += e.SeeParty(counts[i], t0.AddSeconds(253 + i * 2), true).Count;
            TestKit.Eq(more, 0, "nor on any reading after it");

            // Start again. A fresh round forgets the fill, and the refill is
            // back - for the recruiting half of a round, which is what it is for.
            e.NewRound(t0.AddSeconds(600));
            TestKit.Ok(!e.WasFull, "Start forgets it");
            List<InviteAction> refused = e.Feed(ChatLog.Parse(
                "[INFO Client 1] : Failed to send invitation because your party is already full."),
                t0.AddSeconds(610));
            TestKit.Eq(Kinds(refused, ActionKind.StopCycle), 1, "the game's refusal still stops the round");
            TestKit.Ok(!e.WasFull, "and is not a party anybody counted full");
            TestKit.Eq(Kinds(e.SeeParty(3, t0.AddSeconds(620), true), ActionKind.ResumeCycle), 1,
                "so a slot coming free while he recruits still puts it back to work");

            // And the fill that follows closes the refill for this round as well.
            e.SeeParty(5, t0.AddSeconds(640), true);
            TestKit.Ok(e.WasFull, "the fill that follows closes it again");
            TestKit.Eq(Kinds(e.SeeParty(4, t0.AddSeconds(660), true), ActionKind.ResumeCycle), 0,
                "and from there on the refill is done for this round");
        }

        // The engine half above only helps if the poller actually hands it
        // every frame. PollPanel used to leave before the engine call when the
        // count had not moved, so a party that nobody joins or leaves stopped
        // refreshing the screen's timestamp: fifteen seconds after the last
        // CHANGE the screen was no longer the party's witness although it was
        // being read every two seconds. The journal still writes on a change
        // only - a line every two seconds would bury everything else.
        private static void ThePollerHandsEveryReadingOver()
        {
            TestKit.Suite("Party: the poller hands over every reading");

            string src = TestKit.FormSource();
            if (src == null) { TestKit.Skip("the form's source", "no source tree beside the tests"); return; }
            string poll = Body(src, "private void PollPanel(");
            TestKit.Ok(poll != null, "PollPanel is in the form's source");
            if (poll == null) return;

            TestKit.Ok(poll.IndexOf("if (count == screenSeen) return;", StringComparison.Ordinal) < 0,
                "the poller no longer leaves before the engine on an unchanged count");
            TestKit.Ok(poll.IndexOf("count == screenSeen", StringComparison.Ordinal) >= 0,
                "it still knows whether the count changed");
            TestKit.Ok(poll.IndexOf("engine.SeeParty(count, now, runOn)", StringComparison.Ordinal) >= 0,
                "and still tells the engine what it read");

            int same = poll.IndexOf("count == screenSeen", StringComparison.Ordinal);
            int see = poll.IndexOf("engine.SeeParty(count, now, runOn)", StringComparison.Ordinal);
            int journal = poll.IndexOf("J(Journal.Screen, ScreenDetail(", StringComparison.Ordinal);
            TestKit.Ok(same < see, "the change is worked out before the engine is told");
            TestKit.Ok(journal > see, "and the journal line comes after the engine call");
            TestKit.Ok(poll.IndexOf("if (!same)", StringComparison.Ordinal) >= 0
                && poll.IndexOf("if (!same)", StringComparison.Ordinal) < journal,
                "the journal and the kept picture are guarded by the change");
        }

        // The text of one method body, from its signature to the brace that
        // closes it. No method of the form nests a type, so brace counting is
        // enough here.
        private static string Body(string src, string signature)
        {
            int at = src.IndexOf(signature, StringComparison.Ordinal);
            if (at < 0) return null;
            int open = src.IndexOf('{', at);
            if (open < 0) return null;
            int depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}')
                {
                    depth--;
                    if (depth == 0) return src.Substring(open, i - open + 1);
                }
            }
            return null;
        }

        private static int Kinds(List<InviteAction> acts, ActionKind kind)
        {
            int n = 0;
            for (int i = 0; i < acts.Count; i++) if (acts[i].Kind == kind) n++;
            return n;
        }
    }
}
