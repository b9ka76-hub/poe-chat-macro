using System;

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
    }
}
