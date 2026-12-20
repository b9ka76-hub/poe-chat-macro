using System;

namespace PoeChatMacro
{
    // Where the party panel sits on this particular screen. Nothing in here is
    // a constant: the owner's friends run other monitors and other UI scales,
    // so Calibrate fills this in from a frame that already shows a party.
    // Edge is the occupancy threshold for a row's TOP line; the frame's bottom
    // line is measured at roughly 60% of the top one, so half of Edge is the
    // bar it has to clear.
    internal struct PanelShape
    {
        public int Y0;      // screen y of the first row's top line
        public int Pitch;   // distance between two rows
        public int X0;      // portrait band, left edge (inclusive)
        public int X1;      // portrait band, right edge (exclusive)
        public int Edge;    // horizontal edge energy that means "occupied"
    }

    // How many people are in the owner's party, read off the screen.
    //
    // The panel is a vertical stack of square portraits in stone frames at the
    // top-left, filled top-down with no gaps, and the owner himself is not in
    // it - so a full six-man party is five rows. The only signal used is the
    // horizontal edge energy of each frame's top and bottom line, which
    // survives whatever the portrait art happens to be.
    //
    // Everything works on a plain 8-bit grayscale buffer, gray[y * w + x], so
    // the whole thing is testable without a screen and without System.Drawing.
    internal static class PartyPanel
    {
        public const int MinPitch = 40;        // no sane UI scale packs rows tighter
        public const int MaxPitch = 140;       // or spreads them further apart
        public const int BandWidth = 120;      // portraits live in the first columns
        public const int ScanHeight = 900;     // the panel is near the top of the screen
        public const int TopWindow = 4;        // a row's top line may sit +-4px off
        public const int BottomBack = 16;      // bottom line search, far end of the row
        public const int BottomFront = 4;      // bottom line search, near end
        // Of the median occupied top line. Four live frames at three party
        // sizes put occupied rows at 3997..5160 and the hottest empty row at
        // 1430, which leaves far more room than the first synthetic numbers
        // suggested - 45% sat barely 1% above an empty row.
        public const int EdgePercent = 55;
        public const int BlankMean = 2;        // below this the capture came back black
        public const int SampleStep = 7;       // every 7th pixel is enough to tell
        public const int MaxTaps = 8;          // rows a calibration pass looks at

        // Sum of the brightness step between row y and row y+1 across the band.
        // A stone frame line is a sharp horizontal step, so this is large on a
        // row that holds a portrait and small on an empty slot. Out-of-range
        // coordinates give 0 rather than an exception: the caller is scanning
        // blind by design and a shape can legitimately point past the bottom.
        public static int EdgeAt(byte[] gray, int w, int h, int y, int x0, int x1)
        {
            if (!Usable(gray, w, h)) return 0;
            if (y < 0 || y + 1 >= h) return 0;

            int a = x0 < 0 ? 0 : x0;
            int b = x1 > w ? w : x1;
            if (b <= a) return 0;

            int rowA = y * w;
            int rowB = rowA + w;
            int sum = 0;
            for (int x = a; x < b; x++)
            {
                int d = gray[rowA + x] - gray[rowB + x];
                sum += d < 0 ? -d : d;
            }
            return sum;
        }

        // An exclusive-fullscreen grab hands back a black rectangle. That is
        // not an empty party, it is no information at all, and the difference
        // matters: the caller must keep its previous count instead.
        public static bool IsBlank(byte[] gray, int w, int h)
        {
            if (!Usable(gray, w, h)) return true;

            long sum = 0;
            int n = 0;
            int total = w * h;
            for (int i = 0; i < total; i += SampleStep)
            {
                sum += gray[i];
                n++;
            }
            if (n == 0) return true;
            return sum < (long)BlankMean * n;
        }

        // The number of people in the party: the run of occupied rows starting
        // at the first one.
        //
        // Y0 is only a hint. The trial's own UI pushes the panel down by about
        // half a row compared with the hideout, and it can do that in the
        // middle of a round, long after calibration - a fixed anchor then
        // lands between two frames and the "bottom" window catches the NEXT
        // frame's top line (measured: 2863 over 4719, which is nonsense). So
        // the grid is re-locked against every frame; only the pitch, the band
        // and the threshold are taken as calibrated constants.
        //
        // readable is kept strictly for "I cannot tell": a blank capture, an
        // uncalibrated shape, or a hole inside the run. A panel that is simply
        // not on screen is nobody, readably - that is how the caller learns the
        // round can start.
        public static int Count(byte[] gray, int w, int h, PanelShape shape, int maxRows,
                                out bool readable)
        {
            int locked;
            return Count(gray, w, h, shape, maxRows, out readable, out locked);
        }

        // Same, and says which alignment it locked onto, so the owner can watch
        // the panel move instead of guessing why a count changed.
        public static int Count(byte[] gray, int w, int h, PanelShape shape, int maxRows,
                                out bool readable, out int lockedY0)
        {
            readable = false;
            lockedY0 = shape.Y0;
            if (!Usable(gray, w, h)) return 0;
            if (shape.Pitch <= 0 || shape.Edge <= 0) return 0;
            if (maxRows <= 0) return 0;
            if (IsBlank(gray, w, h)) return 0;

            // A row either side of the hint is as far as the panel ever moves,
            // and an absurd pitch must not turn this into a whole-screen scan.
            int span = shape.Pitch < MaxPitch ? shape.Pitch : MaxPitch;
            int from = shape.Y0 - span;
            int to = shape.Y0 + span;
            if (from < 0) from = 0;
            if (to > h - 2) to = h - 2;

            int bestRun = 0;
            long bestEnergy = 0;
            int bestY = -1;
            bool bestHole = false;
            for (int y = from; y <= to; y++)
            {
                long energy;
                bool afterHole;
                int run = RowsFrom(gray, w, h, shape, y, maxRows, out energy, out afterHole);
                if (run <= 0) continue;

                // How many rows an alignment explains comes first, and only
                // then how loud they are. One very bright edge that is not part
                // of the panel - a buff bar, a minimap corner - can be louder
                // than five portraits put together, and must not outvote them.
                // Equal on both counts, the topmost alignment wins, so a full
                // panel never locks onto its own second row.
                if (run > bestRun || (run == bestRun && energy > bestEnergy))
                {
                    bestRun = run;
                    bestEnergy = energy;
                    bestY = y;
                    bestHole = afterHole;
                }
            }

            if (bestY < 0)
            {
                // Nothing in the window looks like a row: the panel is not on
                // screen, which is a real answer and not a failure to read one.
                readable = true;
                return 0;
            }

            // Every alignment within the jitter window explains the same rows,
            // and the topmost of them is a few pixels above the real line. Report
            // the line itself, so a caller watching this number sees the panel
            // move and not the window's own width.
            lockedY0 = Sharpest(gray, w, h, bestY - TopWindow, bestY + TopWindow,
                                shape.X0, shape.X1);
            readable = !bestHole;
            return bestRun;
        }

        // The leading run of occupied rows at one candidate alignment, with the
        // top-edge energy it adds up to and whether anything is occupied after
        // a gap - a hole in a stack that fills top-down means a window is lying
        // over the panel, and the caller must keep its previous count.
        private static int RowsFrom(byte[] gray, int w, int h, PanelShape shape, int y0,
                                    int maxRows, out long energy, out bool afterHole)
        {
            energy = 0;
            afterHole = false;

            int run = 0;
            bool hole = false;
            for (int i = 0; i < maxRows; i++)
            {
                int topEdge;
                bool occupied = Occupied(gray, w, h, shape, y0 + shape.Pitch * i, out topEdge);
                if (occupied)
                {
                    if (hole) afterHole = true;
                    else
                    {
                        run++;
                        energy += topEdge;
                    }
                }
                else hole = true;
            }
            return run;
        }

        // A row's top line sits within a few pixels of top, and its bottom line
        // just short of the next row's top.
        private static bool Occupied(byte[] gray, int w, int h, PanelShape shape, int top,
                                     out int topEdge)
        {
            topEdge = 0;
            if (top < 0 || top + 1 >= h) return false;

            topEdge = Strongest(gray, w, h, top - TopWindow, top + TopWindow,
                                shape.X0, shape.X1);
            if (topEdge < shape.Edge) return false;

            int bottomEdge = Strongest(gray, w, h,
                                       top + shape.Pitch - BottomBack,
                                       top + shape.Pitch - BottomFront,
                                       shape.X0, shape.X1);
            return bottomEdge >= shape.Edge / 2;
        }

        // Where the strongest edge in a window is, rather than how strong it is.
        private static int Sharpest(byte[] gray, int w, int h, int yFrom, int yTo,
                                    int x0, int x1)
        {
            int best = -1;
            int at = yFrom;
            for (int y = yFrom; y <= yTo; y++)
            {
                int e = EdgeAt(gray, w, h, y, x0, x1);
                if (e > best) { best = e; at = y; }
            }
            return at;
        }

        private static int Strongest(byte[] gray, int w, int h, int yFrom, int yTo,
                                     int x0, int x1)
        {
            int best = 0;
            for (int y = yFrom; y <= yTo; y++)
            {
                int e = EdgeAt(gray, w, h, y, x0, x1);
                if (e > best) best = e;
            }
            return best;
        }

        // Work out the shape from a frame that already shows at least two
        // people. The pitch comes from autocorrelation rather than from a
        // measurement of the owner's 1920x1080 screen, so another monitor or
        // another UI scale calibrates just as well.
        public static PanelShape Calibrate(byte[] gray, int w, int h, out string error)
        {
            error = null;
            PanelShape zero = new PanelShape();

            if (!Usable(gray, w, h) || IsBlank(gray, w, h))
            {
                error = "Кадр пустой - игра должна быть в безрамочном режиме, иначе снимок выходит чёрным.";
                return zero;
            }

            int x1 = w < BandWidth ? w : BandWidth;
            int yEnd = h < ScanHeight ? h : ScanHeight;
            if (x1 <= 0 || yEnd < MinPitch * 2) { error = NotEnoughRows(); return zero; }

            int[] energy = new int[yEnd];
            int max = 0;
            for (int y = 0; y < yEnd; y++)
            {
                energy[y] = EdgeAt(gray, w, h, y, 0, x1);
                if (energy[y] > max) max = energy[y];
            }
            if (max <= 0) { error = NotEnoughRows(); return zero; }

            // A line has to carry this much to count as a frame edge at all.
            // Every tap below the bar costs the candidate half of it, which is
            // what stops a half-pitch or a top-to-bottom-line spacing from
            // scoring as well as the real pitch.
            int bar = max * 2 / 5;
            int penalty = bar / 2;

            long bestScore = 0;
            int bestTop = -1;
            int bestPitch = 0;
            for (int top = 0; top < yEnd; top++)
            {
                if (energy[top] < bar) continue;
                for (int p = MinPitch; p <= MaxPitch; p++)
                {
                    // The anchor has to look like a row and not merely like a
                    // line: a frame's BOTTOM edge repeats at the same pitch as
                    // its top one and scores just as well, and a shape anchored
                    // there finds no bottom line at all once it is in use.
                    if (Strongest(gray, w, h, top + p - BottomBack, top + p - BottomFront,
                                  0, x1) < bar / 2) continue;

                    long score = 0;
                    int taps = 0;
                    for (int i = 0; i < MaxTaps; i++)
                    {
                        int y = top + p * i;
                        if (y >= yEnd) break;
                        score += energy[y] - penalty;
                        taps++;
                    }
                    // Two taps is the minimum that says anything about a pitch,
                    // and a strictly better score keeps the topmost candidate -
                    // the row's top line, not its bottom one.
                    if (taps >= 2 && score > bestScore)
                    {
                        bestScore = score;
                        bestTop = top;
                        bestPitch = p;
                    }
                }
            }
            if (bestTop < 0) { error = NotEnoughRows(); return zero; }

            // Count the rows that pitch actually found, and keep their top
            // energies so the threshold comes from this screen's own contrast.
            int[] tops = new int[MaxTaps];
            int rows = 0;
            for (int i = 0; i < MaxTaps; i++)
            {
                int top = bestTop + bestPitch * i;
                if (top + 1 >= h) break;

                int topEdge = Strongest(gray, w, h, top - TopWindow, top + TopWindow, 0, x1);
                if (topEdge < bar) break;
                int bottomEdge = Strongest(gray, w, h,
                                           top + bestPitch - BottomBack,
                                           top + bestPitch - BottomFront, 0, x1);
                if (bottomEdge < bar / 2) break;

                tops[rows] = topEdge;
                rows++;
            }
            if (rows < 2) { error = NotEnoughRows(); return zero; }

            PanelShape shape = new PanelShape();
            shape.Y0 = bestTop;
            shape.Pitch = bestPitch;
            shape.X0 = 0;
            shape.X1 = x1;
            shape.Edge = Median(tops, rows) * EdgePercent / 100;
            if (shape.Edge <= 0) { error = NotEnoughRows(); return zero; }
            return shape;
        }

        // The rest of the program talks to the owner in Russian; the code does not.
        private static string NotEnoughRows()
        {
            return "Вижу меньше двух строк в пати. Собери хотя бы двух человек и откалибруй заново.";
        }

        private static int Median(int[] xs, int n)
        {
            int[] copy = new int[n];
            Array.Copy(xs, copy, n);
            Array.Sort(copy);
            return copy[n / 2];
        }

        private static bool Usable(byte[] gray, int w, int h)
        {
            if (gray == null || w <= 0 || h <= 0) return false;
            return gray.Length >= w * h;
        }
    }
}
