using System;

namespace PoeChatMacro
{
    // Cropping, storing and finding a fixed piece of the game's own UI text.
    // Nothing here touches a screen: every canvas is built in code, so the
    // whole matcher is exercised offline.
    internal static class StencilTests
    {
        private const int W = 240;
        private const int H = 120;

        public static void RunAll()
        {
            TestKit.Suite("Stencil");
            FoundWhereItWasCut();
            TextRoundTrips();
            RubbishDecodesToNothing();
            NoiseHasALimit();
            TwoMatchesAreRefused();
            NothingFitsNothing();
            AFlatDarkRegionIsNotAMatch();
            BrightnessAndContrastDoNotMatter();
            ADegenerateWindowScoresNothing();
            TheShippedStencilsDecode();
            TheShippedStencilsAreFindable();
            AnEmptyConstantIsNeverAvailable();
            TheRowSitsBelowTheHeader();
            TheOffsetsScale();
            DeclineIsRefusedWholeScreenAndFoundInTheRow();
        }

        // A deterministic, high-contrast background. Real UI text sits on
        // scenery, and scenery is the thing a wrong position has to score
        // badly against - a flat canvas would let any offset match.
        private static byte[] Canvas(int w, int h, int seed)
        {
            byte[] g = new byte[w * h];
            int s = seed;
            for (int i = 0; i < g.Length; i++)
            {
                s = unchecked(s * 1103515245 + 12345);
                g[i] = (byte)((s >> 16) & 0xFF);
            }
            return g;
        }

        // A block of "glyph" ink: bright strokes on a dark field, the way the
        // game draws its menu text. The stroke pattern is pseudo-random rather
        // than periodic on purpose: a repeating pattern would match itself a
        // few pixels off and every search would come back ambiguous.
        private static void Paste(byte[] g, int w, int h, int x, int y, int tw, int th)
        {
            int s = 2468013;
            for (int ty = 0; ty < th; ty++)
            {
                for (int tx = 0; tx < tw; tx++)
                {
                    s = unchecked(s * 1103515245 + 12345);
                    int px = x + tx, py = y + ty;
                    if (px < 0 || py < 0 || px >= w || py >= h) continue;
                    bool ink = ((s >> 20) & 1) != 0;
                    g[py * w + px] = ink ? (byte)230 : (byte)20;
                }
            }
        }

        // Cut a stencil out of a canvas and it is found again at exactly its
        // own place, with a perfect score.
        public static void FoundWhereItWasCut()
        {
            byte[] g = Canvas(W, H, 7);
            Paste(g, W, H, 50, 30, 60, 12);

            Stencil s = Stencil.Crop(g, W, H, 50, 30, 60, 12);
            TestKit.Eq(s.W, 60, "crop keeps the width");
            TestKit.Eq(s.H, 12, "crop keeps the height");
            TestKit.Eq(s.Ink == null ? -1 : s.Ink.Length, 60 * 12, "crop keeps every pixel");

            int fx, fy, sc;
            bool got = Stencil.Find(g, W, H, s, 0, 0, W - 1, H - 1, out fx, out fy, out sc);
            TestKit.Ok(got, "the cut stencil is found");
            TestKit.Eq(fx, 50, "found at its own x");
            TestKit.Eq(fy, 30, "found at its own y");
            TestKit.Eq(sc, 1000, "an identical match scores 1000");
        }

        // Base64 round-trips, and the ink survives it byte for byte.
        public static void TextRoundTrips()
        {
            byte[] g = Canvas(W, H, 11);
            Stencil s = Stencil.Crop(g, W, H, 10, 10, 24, 9);

            string once = Stencil.ToText(s);
            Stencil back = Stencil.FromText(once);
            TestKit.Eq(back.W, s.W, "width survives the round trip");
            TestKit.Eq(back.H, s.H, "height survives the round trip");
            TestKit.Eq(Stencil.ToText(back), once, "ToText(FromText(ToText(s))) == ToText(s)");

            bool same = back.Ink != null && back.Ink.Length == s.Ink.Length;
            for (int i = 0; same && i < s.Ink.Length; i++) if (back.Ink[i] != s.Ink[i]) same = false;
            TestKit.Ok(same, "every ink byte survives the round trip");
        }

        // Malformed input is an empty stencil, never an exception.
        public static void RubbishDecodesToNothing()
        {
            TestKit.Eq(Stencil.FromText(null).W, 0, "null decodes to nothing");
            TestKit.Eq(Stencil.FromText("").W, 0, "empty decodes to nothing");
            TestKit.Eq(Stencil.FromText("not a stencil").W, 0, "prose decodes to nothing");
            TestKit.Eq(Stencil.FromText("12x:AAAA").W, 0, "a missing height decodes to nothing");
            TestKit.Eq(Stencil.FromText("4x4:!!!!").W, 0, "bad base64 decodes to nothing");
            TestKit.Eq(Stencil.FromText("4x4:AAAA").W, 0, "too few bytes decodes to nothing");
            TestKit.Eq(Stencil.FromText("0x0:").W, 0, "a zero-sized stencil decodes to nothing");
        }

        // The game's own text, closer to life than Paste: dim ink a few dozen
        // grey levels above a dark panel, and SPARSE - about one pixel in
        // eight, the way a line of thin UI glyphs actually covers its box.
        // Both of those matter. It is the combination that broke the
        // mean-absolute-difference score: a mostly-dark stencil over a dark
        // panel leaves that metric almost nothing to work with.
        private static void PasteDim(byte[] g, int w, int h, int x, int y, int tw, int th)
        {
            int s = 2468013;
            for (int ty = 0; ty < th; ty++)
            {
                for (int tx = 0; tx < tw; tx++)
                {
                    s = unchecked(s * 1103515245 + 12345);
                    int px = x + tx, py = y + ty;
                    if (px < 0 || py < 0 || px >= w || py >= h) continue;
                    bool ink = ((s >> 20) & 7) == 0;
                    g[py * w + px] = ink ? (byte)95 : (byte)35;
                }
            }
        }

        // Gentle wear still finds the text; a heavy beating does not. Wear is
        // per-pixel noise, deterministic, around the pixel's own value. It is
        // NOT a contrast change: the score is deliberately invariant to those
        // (see BrightnessAndContrastDoNotMatter), so a contrast change would
        // measure nothing here.
        private static void Wear(byte[] g, int amount, int seed)
        {
            int s = seed;
            for (int i = 0; i < g.Length; i++)
            {
                s = unchecked(s * 1103515245 + 12345);
                int step = ((s >> 16) & 0x7FFF) % (2 * amount + 1) - amount;
                int v = g[i] + step;
                if (v < 0) v = 0;
                if (v > 255) v = 255;
                g[i] = (byte)v;
            }
        }

        public static void NoiseHasALimit()
        {
            byte[] clean = Canvas(W, H, 13);
            Paste(clean, W, H, 80, 40, 60, 12);
            Stencil s = Stencil.Crop(clean, W, H, 80, 40, 60, 12);

            byte[] gentle = (byte[])clean.Clone();
            Wear(gentle, 12, 101);
            int fx, fy, sc;
            bool got = Stencil.Find(gentle, W, H, s, 60, 20, 100, 60, out fx, out fy, out sc);
            TestKit.Ok(got, "+-12 per pixel still finds it");
            TestKit.Eq(fx, 80, "gentle wear does not move it in x");
            TestKit.Eq(fy, 40, "gentle wear does not move it in y");
            TestKit.Ok(sc >= Stencil.MatchFloor, "gentle wear stays over the floor");

            byte[] heavy = (byte[])clean.Clone();
            Wear(heavy, 200, 103);
            bool got2 = Stencil.Find(heavy, W, H, s, 60, 20, 100, 60, out fx, out fy, out sc);
            TestKit.Ok(!got2, "+-200 per pixel does not find it");
            TestKit.Ok(sc < Stencil.MatchFloor, "the best heavy-wear score is under the floor");
        }

        // THE bug this metric was changed for. Dim text on a dark panel, and a
        // flat patch of that same panel somewhere else. Measured: under mean
        // absolute difference the flat patch scored 971 against the text - over
        // the old floor of 950 - purely by being dark, because the stencil is
        // mostly dark too, so a whole-panel search came back ambiguous and was
        // refused. Under a correlation the flat patch has no variance and so no
        // match at all. This test fails on the old metric and passes on the new
        // one; that is the whole point of it.
        public static void AFlatDarkRegionIsNotAMatch()
        {
            byte[] g = new byte[W * H];
            for (int i = 0; i < g.Length; i++) g[i] = 35;      // the panel
            PasteDim(g, W, H, 80, 40, 60, 12);                 // the text on it

            Stencil s = Stencil.Crop(g, W, H, 80, 40, 60, 12);
            TestKit.Eq(Stencil.Score(g, W, H, s, 80, 40), 1000, "the text matches itself");

            int flat = Stencil.Score(g, W, H, s, 10, 10);
            TestKit.Eq(flat, 0, "a flat patch of the same panel scores nothing");
            TestKit.Ok(flat < Stencil.MatchFloor, "and is nowhere near the floor");

            // and the search over the whole panel still lands on the text
            int fx, fy, sc;
            bool got = Stencil.Find(g, W, H, s, 0, 0, W - 1, H - 1, out fx, out fy, out sc);
            TestKit.Ok(got, "the text is found on a panel that is otherwise flat");
            TestKit.Eq(fx, 80, "at the text's x");
            TestKit.Eq(fy, 40, "at the text's y");
        }

        // The other side of the same coin: because each window is measured
        // against its own mean and spread, the same text drawn dimmer, brighter
        // or at lower contrast is still the same text. A dimmed UI, or a
        // different gamma, does not stop the sequence.
        public static void BrightnessAndContrastDoNotMatter()
        {
            byte[] clean = Canvas(W, H, 53);
            PasteDim(clean, W, H, 80, 40, 60, 12);
            Stencil s = Stencil.Crop(clean, W, H, 80, 40, 60, 12);

            // half the contrast, lifted 40 levels - a different-looking screen
            byte[] dim = new byte[W * H];
            for (int i = 0; i < clean.Length; i++) dim[i] = (byte)(clean[i] / 2 + 40);

            TestKit.Eq(Stencil.Score(dim, W, H, s, 80, 40), 1000,
                       "half contrast, lifted 40, is still a perfect match");

            int fx, fy, sc;
            bool got = Stencil.Find(dim, W, H, s, 60, 20, 100, 60, out fx, out fy, out sc);
            TestKit.Ok(got, "and it is still found");
            TestKit.Eq(fx, 80, "at the same x");
            TestKit.Eq(fy, 40, "at the same y");
        }

        // A window with no variance at all - every pixel the same value - is
        // where a correlation divides by zero. It must be 0: not NaN, which
        // compares false against the floor only by accident, and not 1000,
        // which would click on a blank screen.
        public static void ADegenerateWindowScoresNothing()
        {
            byte[] g = Canvas(W, H, 59);
            PasteDim(g, W, H, 80, 40, 60, 12);
            Stencil text = Stencil.Crop(g, W, H, 80, 40, 60, 12);

            byte[] flat = new byte[W * H];
            for (int i = 0; i < flat.Length; i++) flat[i] = 77;
            Stencil flatInk = Stencil.Crop(flat, W, H, 0, 0, 60, 12);

            TestKit.Eq(Stencil.Score(flat, W, H, text, 20, 20), 0,
                       "a real stencil on a one-value window scores 0");
            TestKit.Eq(Stencil.Score(g, W, H, flatInk, 80, 40), 0,
                       "a one-value stencil on a real window scores 0");
            TestKit.Eq(Stencil.Score(flat, W, H, flatInk, 20, 20), 0,
                       "one value against one value scores 0, not 1000");

            // black, which is the buffer a failed grab leaves behind
            byte[] black = new byte[W * H];
            TestKit.Eq(Stencil.Score(black, W, H, text, 20, 20), 0, "an all-black grab scores 0");

            int fx, fy, sc;
            TestKit.Ok(!Stencil.Find(flat, W, H, text, 0, 0, W - 1, H - 1, out fx, out fy, out sc),
                       "and nothing is found on a one-value screen");
            TestKit.Eq(sc, 0, "with no score");
            TestKit.Ok(!Stencil.Find(g, W, H, flatInk, 0, 0, W - 1, H - 1, out fx, out fy, out sc),
                       "a one-value stencil finds nothing on a real screen");

            // the degenerate stencil must not match the degenerate screen either
            TestKit.Ok(!Stencil.Find(flat, W, H, flatInk, 0, 0, W - 1, H - 1, out fx, out fy, out sc),
                       "nor on a one-value screen");
        }

        // The same text in two places is an ambiguous frame: refused, never
        // resolved by taking the first.
        public static void TwoMatchesAreRefused()
        {
            // 40 px apart and not overlapping, so both copies are whole -
            // an overlapping second paste would damage the first and the
            // refusal would be measuring the wrong thing.
            byte[] g = Canvas(W, H, 17);
            Paste(g, W, H, 40, 30, 60, 12);
            Paste(g, W, H, 40, 70, 60, 12);

            Stencil s = Stencil.Crop(g, W, H, 40, 30, 60, 12);
            TestKit.Eq(Stencil.Score(g, W, H, s, 40, 70), 1000, "the second copy is identical");

            int fx, fy, sc;
            bool got = Stencil.Find(g, W, H, s, 0, 0, W - 1, H - 1, out fx, out fy, out sc);
            TestKit.Ok(!got, "two matches 40 px apart are refused");

            // and the same stencil, with only one of them in the search box,
            // is found - so the refusal is the second match, not the stencil.
            bool one = Stencil.Find(g, W, H, s, 30, 25, 50, 35, out fx, out fy, out sc);
            TestKit.Ok(one, "with one match in the box it is found again");
            TestKit.Eq(fx, 40, "and at the first paste's x");
            TestKit.Eq(fy, 30, "and at the first paste's y");
        }

        // Nothing that does not fit throws: it comes back as a W == 0 stencil
        // or a zero score.
        public static void NothingFitsNothing()
        {
            byte[] g = Canvas(W, H, 19);
            TestKit.Eq(Stencil.Crop(g, W, H, -4, 10, 20, 10).W, 0, "a crop off the left is nothing");
            TestKit.Eq(Stencil.Crop(g, W, H, 10, -4, 20, 10).W, 0, "a crop off the top is nothing");
            TestKit.Eq(Stencil.Crop(g, W, H, W - 5, 10, 20, 10).W, 0, "a crop off the right is nothing");
            TestKit.Eq(Stencil.Crop(g, W, H, 10, H - 5, 20, 10).W, 0, "a crop off the bottom is nothing");
            TestKit.Eq(Stencil.Crop(g, W, H, 10, 10, 0, 10).W, 0, "a zero-wide crop is nothing");
            TestKit.Eq(Stencil.Crop(null, W, H, 10, 10, 20, 10).W, 0, "a crop of no canvas is nothing");

            // a stencil bigger than the canvas it is searched in
            byte[] big = Canvas(400, 400, 23);
            Stencil huge = Stencil.Crop(big, 400, 400, 0, 0, 300, 200);
            int fx, fy, sc;
            bool got = Stencil.Find(g, W, H, huge, 0, 0, W - 1, H - 1, out fx, out fy, out sc);
            TestKit.Ok(!got, "a stencil larger than the canvas is not found");
            TestKit.Eq(sc, 0, "and scores nothing");
            TestKit.Eq(Stencil.Score(g, W, H, huge, 0, 0), 0, "Score of an oversized stencil is 0");
            TestKit.Eq(Stencil.Score(g, W, H, Stencil.FromText(""), 0, 0), 0, "Score of nothing is 0");
        }

        // ---- the shipped stencils -------------------------------------

        private static string[] Shipped()
        {
            return new string[] { Stencil.ListText, Stencil.InviteText,
                                  Stencil.DeclineText, Stencil.NoticeText };
        }

        private static string[] ShippedNames()
        {
            return new string[] { "ListText", "InviteText", "DeclineText", "NoticeText" };
        }

        // Each baked constant decodes to a stencil of a sane size.
        public static void TheShippedStencilsDecode()
        {
            string[] all = Shipped();
            string[] names = ShippedNames();
            for (int i = 0; i < all.Length; i++)
            {
                Stencil s = Stencil.FromText(all[i]);
                TestKit.Ok(s.W >= 40 && s.W <= 400, names[i] + " is 40..400 wide");
                TestKit.Ok(s.H >= 8 && s.H <= 40, names[i] + " is 8..40 tall");
                TestKit.Eq(s.Ink == null ? -1 : s.Ink.Length, s.W * s.H,
                           names[i] + " carries W * H bytes");
            }
        }

        // Pasted into a canvas at a known point, each one is found there -
        // and nowhere else, so none of them is ambiguous against itself.
        public static void TheShippedStencilsAreFindable()
        {
            string[] all = Shipped();
            string[] names = ShippedNames();
            for (int i = 0; i < all.Length; i++)
            {
                Stencil s = Stencil.FromText(all[i]);
                int cw = s.W + 120, ch = s.H + 80;
                byte[] g = Canvas(cw, ch, 31 + i);
                for (int y = 0; y < s.H; y++)
                    Array.Copy(s.Ink, y * s.W, g, (40 + y) * cw + 60, s.W);

                int fx, fy, sc;
                bool got = Stencil.Find(g, cw, ch, s, 0, 0, cw - 1, ch - 1, out fx, out fy, out sc);
                TestKit.Ok(got, names[i] + " is found where it was pasted");
                TestKit.Eq(fx, 60, names[i] + " at the pasted x");
                TestKit.Eq(fy, 40, names[i] + " at the pasted y");
            }
        }

        // A constant that has not been filled in yet is "not available": it
        // decodes to nothing, scores nothing and matches nothing, rather than
        // matching everywhere. Every stencil the program ships through has to
        // survive being absent - the harvested notice starts out exactly so.
        public static void AnEmptyConstantIsNeverAvailable()
        {
            Stencil none = Stencil.FromText("");
            TestKit.Eq(none.W, 0, "an empty constant is a W == 0 stencil");
            TestKit.Eq(none.H, 0, "and has no height");
            TestKit.Ok(none.Ink == null, "and no ink");
            TestKit.Eq(Stencil.ToText(none), "", "and writes itself back as empty");

            byte[] g = Canvas(W, H, 37);
            TestKit.Eq(Stencil.Score(g, W, H, none, 0, 0), 0, "an empty stencil scores 0");
            int fx, fy, sc;
            bool got = Stencil.Find(g, W, H, none, 0, 0, W - 1, H - 1, out fx, out fy, out sc);
            TestKit.Ok(!got, "an empty stencil is never found");
            TestKit.Eq(fx, -1, "and reports no x");
            TestKit.Eq(sc, 0, "and no score");

            // the same, on a blank canvas, where "matches everything" would
            // be the easy mistake
            byte[] flat = new byte[W * H];
            TestKit.Ok(!Stencil.Find(flat, W, H, none, 0, 0, W - 1, H - 1, out fx, out fy, out sc),
                       "an empty stencil does not match a blank screen either");
        }

        // From a header found at (255, 205) on a 1920x1080 frame, the point to
        // right-click is inside the first invite row.
        public static void TheRowSitsBelowTheHeader()
        {
            int nx, ny;
            Stencil.RowBelowHeader(255, 205, 1, 1, out nx, out ny);
            TestKit.Ok(nx >= 145 && nx <= 315, "the right-click x is on the row");
            TestKit.Ok(ny >= 236 && ny <= 260, "the right-click y is on the row");
        }

        // At 1.5x the offsets scale with the UI, and a nonsense scale falls
        // back to 1:1 rather than dividing by zero.
        public static void TheOffsetsScale()
        {
            int nx, ny, bx, by;
            Stencil.RowBelowHeader(0, 0, 1, 1, out bx, out by);
            Stencil.RowBelowHeader(0, 0, 3, 2, out nx, out ny);
            TestKit.Eq(nx, bx * 3 / 2, "the x offset scales by 1.5");
            TestKit.Eq(ny, by * 3 / 2, "the y offset scales by 1.5");

            Stencil.RowBelowHeader(100, 100, 0, 0, out nx, out ny);
            TestKit.Eq(nx, 100 + bx, "a zero scale is read as 1:1 in x");
            TestKit.Eq(ny, 100 + by, "a zero scale is read as 1:1 in y");

            Stencil.RowBelowHeader(10, 20, 2, 1, out nx, out ny);
            TestKit.Eq(nx, 10 + bx * 2, "the header's own x is not scaled");
            TestKit.Eq(ny, 20 + by * 2, "the header's own y is not scaled");
        }

        // DECLINE is on screen TWICE while the sequence runs: once on the
        // Social panel's invite row and once on the top-right notification.
        // Measured on a real 1920x1080 frame: the panel's at (404, 329), the
        // notification's at (1796, 779), and the two score 1000 and 994
        // against the same stencil. A whole-screen search must therefore
        // refuse; the row's own box must find the one that matters.
        public static void DeclineIsRefusedWholeScreenAndFoundInTheRow()
        {
            Stencil s = Stencil.FromText(Stencil.DeclineText);
            TestKit.Ok(s.W > 0, "DECLINE decodes");

            const int FW = 1920, FH = 1080;
            byte[] g = Canvas(FW, FH, 41);
            for (int y = 0; y < s.H; y++)
            {
                Array.Copy(s.Ink, y * s.W, g, (329 + y) * FW + 404, s.W);
                Array.Copy(s.Ink, y * s.W, g, (779 + y) * FW + 1796, s.W);
            }

            int fx, fy, sc;
            bool whole = Stencil.Find(g, FW, FH, s, 0, 300, FW - 1, 800, out fx, out fy, out sc);
            TestKit.Ok(!whole, "DECLINE in two places is refused across the screen");

            bool row = Stencil.Find(g, FW, FH, s, 140, 300, 620, 370, out fx, out fy, out sc);
            TestKit.Ok(row, "and found inside the invite row's own box");
            TestKit.Eq(fx, 404, "at the panel's DECLINE x");
            TestKit.Eq(fy, 329, "at the panel's DECLINE y");
        }
    }
}
