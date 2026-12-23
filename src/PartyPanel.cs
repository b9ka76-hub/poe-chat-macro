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
        // EVERY row of the panel is one of the loudest lines NEAR IT, not just
        // the best of them. The frames are identical stone squares, so their
        // top lines come out within a per cent of each other and nothing inside
        // the stack beats them. Measured on the owner's four-man party: out of
        // zone, grey portraits, rows 6758/6723/6756/6757 - the weakest is 99.5%
        // of the loudest line anywhere between the first row and the last; in
        // zone, the same four with health bars, 6449/6400/6446/6451, weakest at
        // 99.2% of the loudest line in that span (the bars themselves top out
        // at 5099).
        //
        // The span is what matters, and getting it wrong is what shipped the
        // bug: measured against the whole 900-row strip, the in-zone frame is
        // only 84.9%, because an unrelated line at y=782 - the bottom third of
        // the screen - carried 7533 and set the maximum. Four identical rows
        // then straddled an 85% gate, a row failed it, and the search locked
        // pitch 135 onto every second row and reported 2 of 4.
        //
        // Scenery does not agree with its own neighbourhood: the owner's empty
        // hideout locked two lines of 2976 forty pixels apart with a 3960 line
        // at y=853 sitting between them - 75.2%, refused. Gating on the BEST
        // row instead of the weakest does not work either: a run only has to
        // swallow one loud line to pass.
        public const int PanelPercent = 85;
        // And a floor against the whole band, kept much lower than the span
        // gate because an unrelated bright line is allowed to exist. It is the
        // cruder of the two rules and carries the three measured no-party
        // frames whose weakest row was 46%, 55% and 64% of the band maximum,
        // against 85% and 99% for the two real parties.
        public const int PanelFloorPercent = 75;
        public const int BlankMean = 2;        // below this the capture came back black
        public const int SampleStep = 7;       // every 7th pixel is enough to tell
        public const int MaxTaps = 8;          // rows a calibration pass looks at
        // How many portraits the panel can hold: a six-man party minus the
        // owner, who is not in it. It is the cap the counter is called with
        // (MainForm.PanelRows), and a calibration has to produce a geometry
        // that can carry all of them - see Unusable.
        public const int Slots = 5;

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
            int bar = max * 2 / 5;
            // And a run's weakest row has to clear this much of the whole band
            // before its rows are even compared with each other. See
            // PanelFloorPercent.
            int floorBar = max * PanelFloorPercent / 100;
            bool sawFaintRun = false;

            // Candidates are ranked by the RUN of occupied rows they explain,
            // exactly the way Count/RowsFrom reads the panel, and only then by
            // how loud that run is.
            //
            // The earlier version scored a fixed eight taps and charged every
            // dead tap half the bar. That punished SMALL parties for rows that
            // do not exist: measured on a real two-man frame, the true
            // candidate (top 200, pitch 71) carried the two loudest lines on
            // the whole strip, 6763 and 6714, and still lost 4275 to 6258 to
            // the buff-icon strip in the top-left corner, which at pitch 43
            // aliases onto the second portrait. Calibrate then re-counted rows
            // at the decoy and found one, so it refused a panel it had never
            // looked at - and the fewer people in the party, the worse it got.
            // A run stops at the first row that is not there, so a decoy that
            // explains one row scores one row.
            int bestRun = 0;
            long bestEnergy = 0;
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

                    long en;
                    int trough;
                    int run = RunAt(gray, w, h, top, p, bar, x1, out en, out trough);
                    // Two rows is the minimum that says anything about a pitch,
                    // and a strictly better candidate keeps the topmost one -
                    // the row's top line, not its bottom one.
                    if (run < 2) continue;
                    // Two rows of scenery forty pixels apart are still two rows.
                    // Every row of the panel agrees with the loudest line
                    // between the first row and the last; scenery does not.
                    if (trough < floorBar
                        || trough < SpanMax(energy, yEnd, top, p, run) * PanelPercent / 100)
                    { sawFaintRun = true; continue; }
                    if (run > bestRun || (run == bestRun && en > bestEnergy))
                    {
                        bestRun = run;
                        bestEnergy = en;
                        bestTop = top;
                        bestPitch = p;
                    }
                }
            }
            if (bestTop < 0)
            {
                error = sawFaintRun ? NoPanel() : NotEnoughRows();
                return zero;
            }

            // Half that pitch, if it explains as many rows, is the real one.
            bestPitch = Unskip(gray, w, h, bestTop, bestPitch, bar, x1, ref bestRun,
                               ref bestEnergy);

            // The coarse pitch is only accurate to +-TopWindow per row, because
            // the top-line window forgives that much: on the two-man frame the
            // run-based winner locks pitch 68 while the lines really sit 71
            // apart, since 199+68 still catches the line at 271. Over five rows
            // that error compounds past the window and miscounts a full party.
            // So the pitch is re-picked from the taps themselves, with no
            // window at all, and only kept if it still explains as many rows.
            int firstY = Sharpest(gray, w, h, bestTop - TopWindow, bestTop + TopWindow, 0, x1);
            int refined = RefinePitch(gray, w, h, firstY, bestPitch, bestRun, x1);
            long after;
            if (RunAt(gray, w, h, firstY, refined, bar, x1, out after) >= bestRun)
            {
                bestTop = firstY;
                bestPitch = refined;
            }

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

            // A calibration exists to hand the COUNTER a geometry, so it stops
            // where the counter stops: a shape the counter cannot use on the
            // very pixels it was measured on is not saved.
            if (Unusable(gray, w, h, shape).Length > 0) { error = NotThePanel(); return zero; }
            return shape;
        }

        // "" when the counter can use this shape on these very pixels, else the
        // short word that says why not. Two ways it cannot, both measured on
        // the owner's own 1920x1080 frames:
        //
        //   offstrip  a full panel at this pitch runs off the bottom of the
        //             strip the grab hands back, so the counter could never
        //             read a whole party by it. party-member-context-menu-
        //             social: with the social panel open over the portrait
        //             band, the search locks onto the panel's OWN boxes - row
        //             399, pitch 120 - and the fifth row's bottom line would
        //             sit at y 995 of a 900-row strip. The real panel on the
        //             same screen is row 200, pitch 71: its fifth row ends at
        //             551, with 349 rows to spare.
        //   covered   the counter, given this shape and this frame, refuses
        //             them outright: a hole inside the run means a window is
        //             lying over the panel, which is the one frame a
        //             calibration must not be taken on - it would save a
        //             geometry measured through the gaps of another window.
        private static string Unusable(byte[] gray, int w, int h, PanelShape shape)
        {
            if (shape.Pitch <= 0) return "nopitch";

            // The last row the counter would read, bottom line included: the
            // same arithmetic Occupied uses, so the two cannot drift apart.
            int lastTop = shape.Y0 + shape.Pitch * (Slots - 1);
            if (lastTop + shape.Pitch - BottomFront + 1 >= h) return "offstrip";

            bool readable;
            int count = Count(gray, w, h, shape, Slots, out readable);
            if (!readable) return "covered";
            if (count < 2) return "thin";
            return "";
        }

        // The rest of the program talks to the owner in Russian; the code does not.
        private static string NotEnoughRows()
        {
            return "Вижу меньше двух строк в пати. Собери хотя бы двух человек и откалибруй заново.";
        }

        // Rows were found, but they are the game world, not the panel: the
        // owner is looking at a screen with nobody in his party.
        private static string NoPanel()
        {
            return "Не вижу панели пати - собери хотя бы двух человек и откалибруй заново.";
        }

        // A stack of rows was found and measured, and the counter cannot read
        // the party by it: whatever it is, it is not the panel. The owner sees
        // this sentence with Describe's own numbers after it, so "why=offstrip"
        // or "why=covered" says which of the two it was.
        private static string NotThePanel()
        {
            return "Нашёл строки, но это не панель пати - закрой окна и меню поверх неё и откалибруй заново.";
        }

        // The loudest line anywhere between a run's first row and its last, the
        // jitter window included at both ends. This is the yardstick a run is
        // measured against: the panel is the loudest thing inside its own
        // stack, while a bright line somewhere else on the screen has nothing
        // to do with it - that was the whole bug.
        private static int SpanMax(int[] energy, int yEnd, int top0, int pitch, int run)
        {
            int from = top0 - TopWindow;
            if (from < 0) from = 0;
            int to = top0 + pitch * (run - 1) + TopWindow;
            if (to >= yEnd) to = yEnd - 1;

            int max = 0;
            for (int y = from; y <= to; y++)
                if (energy[y] > max) max = energy[y];
            return max;
        }

        // Locking onto every SECOND row doubles the pitch and halves the count,
        // and a party of four read as two is worse than no reading at all. It
        // must not be reachable by any threshold accident, so the winner is
        // asked the question outright: does half this pitch explain at least as
        // many rows? If it does, the panel was being read every other row. The
        // half is searched over the jitter window, because half of a coarse
        // pitch is itself only coarse - measured in zone, the search came away
        // with 135 and the rows really sit 71 apart, which is 67.5 halved.
        private static int Unskip(byte[] gray, int w, int h, int top0, int pitch,
                                  int bar, int x1, ref int run, ref long energy)
        {
            // Four times over is two halvings; beyond that the pitch would be
            // below MinPitch anyway and the loop ends on its own.
            while (true)
            {
                int half = pitch / 2;
                if (half < MinPitch) return pitch;

                int pickPitch = 0;
                int pickRun = 0;
                long pickEnergy = 0;
                for (int p = half - TopWindow; p <= half + TopWindow; p++)
                {
                    if (p < MinPitch || p > MaxPitch) continue;

                    long en;
                    int found = RunAt(gray, w, h, top0, p, bar, x1, out en);
                    if (found < 2) continue;
                    if (found > pickRun || (found == pickRun && en > pickEnergy))
                    {
                        pickRun = found;
                        pickEnergy = en;
                        pickPitch = p;
                    }
                }
                if (pickPitch == 0 || pickRun < run) return pitch;

                pitch = pickPitch;
                run = pickRun;
                energy = pickEnergy;
            }
        }

        // The pitch the run's own lines sit at, rather than the one the search
        // settled for. Every tap is read exactly where it lands and the window
        // is deliberately not used: the right pitch is the one whose taps all
        // fall ON the lines, while a pitch a few pixels short still clears the
        // window on every row and drifts off the panel over five of them.
        private static int RefinePitch(byte[] gray, int w, int h, int top0, int pitch,
                                       int run, int x1)
        {
            int from = pitch - TopWindow;
            if (from < MinPitch) from = MinPitch;
            int to = pitch + TopWindow;
            if (to > MaxPitch) to = MaxPitch;

            int best = pitch;
            long bestSum = -1;
            for (int p = from; p <= to; p++)
            {
                long sum = 0;
                for (int i = 0; i < run; i++)
                    sum += EdgeAt(gray, w, h, top0 + p * i, 0, x1);
                if (sum > bestSum) { bestSum = sum; best = p; }
            }
            return best;
        }

        // The leading run of rows at one candidate alignment, by the same two
        // gates Occupied applies - a top line within the jitter window, and a
        // bottom line just short of the next row - stopping at the first row
        // that is not there. The energy is the run's top lines added up, which
        // is only ever a tie-break between runs of equal length.
        private static int RunAt(byte[] gray, int w, int h, int top0, int pitch,
                                 int bar, int x1, out long energy)
        {
            int trough;
            return RunAt(gray, w, h, top0, pitch, bar, x1, out energy, out trough);
        }

        // Same, and says how loud the run's WEAKEST row was, which is what
        // tells a panel apart from scenery that merely clears the bar.
        private static int RunAt(byte[] gray, int w, int h, int top0, int pitch,
                                 int bar, int x1, out long energy, out int trough)
        {
            energy = 0;
            trough = 0;
            if (pitch <= 0) return 0;

            int run = 0;
            for (int i = 0; i < MaxTaps; i++)
            {
                int top = top0 + pitch * i;
                if (top < 0 || top + 1 >= h) break;

                int topEdge = Strongest(gray, w, h, top - TopWindow, top + TopWindow, 0, x1);
                if (topEdge < bar) break;
                if (Strongest(gray, w, h, top + pitch - BottomBack,
                              top + pitch - BottomFront, 0, x1) < bar / 2) break;

                energy += topEdge;
                if (run == 0 || topEdge < trough) trough = topEdge;
                run++;
            }
            return run;
        }

        // What the detector actually measured on ONE frame, as a single short
        // line that fits a UI label and can be pasted into a chat. It repeats
        // Calibrate's scan without changing anything, so a refusal can be
        // explained instead of merely reported: the strip size, the loudest
        // rows and their ink, the loudest row that fell UNDER the bar, how many
        // anchors cleared the bar and how many of those found a bottom line at
        // all, the pitch that won and the pitch refinement moved it to, and the
        // reason Calibrate would have refused. Never throws - a null or short
        // buffer comes back as a reason.
        public const int DescribeBudget = 200;
        public const int DescribeKeep = 3;      // rows named in the line

        public static string Describe(byte[] gray, int w, int h)
        {
            if (gray == null) return "нет кадра (буфер null)";
            if (w <= 0 || h <= 0) return "пустой размер " + w + "x" + h;
            if (gray.Length < (long)w * h)
                return "буфер " + gray.Length + " меньше " + w + "x" + h;

            string size = w + "x" + h;
            if (IsBlank(gray, w, h)) return size + " BLANK чёрный снимок";

            int x1 = w < BandWidth ? w : BandWidth;
            int yEnd = h < ScanHeight ? h : ScanHeight;
            if (x1 <= 0 || yEnd < MinPitch * 2) return size + " полоса мала why=tiny";

            int[] energy = new int[yEnd];
            int max = 0;
            for (int y = 0; y < yEnd; y++)
            {
                energy[y] = EdgeAt(gray, w, h, y, 0, x1);
                if (energy[y] > max) max = energy[y];
            }
            if (max <= 0) return size + " max0 why=flat";
            int bar = max * 2 / 5;
            int floorBar = max * PanelFloorPercent / 100;
            bool sawFaintRun = false;

            // The loudest rows, one per frame line rather than one per pixel: a
            // line's energy bleeds a few rows either side, so a row already
            // named blocks its neighbours out of the next pick.
            int[] py = new int[DescribeKeep];
            int[] pe = new int[DescribeKeep];
            int found = 0;
            for (int k = 0; k < DescribeKeep; k++)
            {
                int at = Pick(energy, yEnd, py, found, bar, true);
                if (at < 0) break;
                py[found] = at;
                pe[found] = energy[at];
                found++;
            }
            int rejY = Pick(energy, yEnd, py, found, bar, false);

            // Calibrate's own search, plus a tally of how the anchors died.
            int anchors = 0;
            int withBottom = 0;
            int bestRun = 0;
            long bestEnergy = 0;
            int bestTop = -1;
            int bestPitch = 0;
            int bestTrough = 0;
            int bestSpan = 0;
            for (int top = 0; top < yEnd; top++)
            {
                if (energy[top] < bar) continue;
                anchors++;
                bool any = false;
                for (int p = MinPitch; p <= MaxPitch; p++)
                {
                    if (Strongest(gray, w, h, top + p - BottomBack, top + p - BottomFront,
                                  0, x1) < bar / 2) continue;
                    any = true;

                    long en;
                    int trough;
                    int run = RunAt(gray, w, h, top, p, bar, x1, out en, out trough);
                    if (run < 2) continue;
                    int span = SpanMax(energy, yEnd, top, p, run);
                    if (trough < floorBar || trough < span * PanelPercent / 100)
                    { sawFaintRun = true; continue; }
                    if (run > bestRun || (run == bestRun && en > bestEnergy))
                    {
                        bestRun = run;
                        bestEnergy = en;
                        bestTop = top;
                        bestPitch = p;
                        bestTrough = trough;
                        bestSpan = span;
                    }
                }
                if (any) withBottom++;
            }

            string line = size + " max" + max + " bar" + bar;
            if (found > 0)
            {
                line += " rows@";
                for (int i = 0; i < found; i++) line += (i > 0 ? "/" : "") + py[i];
                line += " ink";
                for (int i = 0; i < found; i++) line += (i > 0 ? "/" : " ") + pe[i];
            }
            else line += " rows@нет";
            if (rejY >= 0) line += " rej" + rejY + ":" + energy[rejY];
            line += " anch" + anchors + "/" + withBottom;

            if (bestTop < 0)
            {
                line += " pitch- why="
                    + (sawFaintRun ? "faint"
                       : (anchors == 0 ? "noanchor" : (withBottom == 0 ? "nobottom" : "run<2")));
            }
            else
            {
                int coarse = bestPitch;
                bestPitch = Unskip(gray, w, h, bestTop, bestPitch, bar, x1, ref bestRun,
                                   ref bestEnergy);
                int firstY = Sharpest(gray, w, h, bestTop - TopWindow, bestTop + TopWindow, 0, x1);
                int refined = RefinePitch(gray, w, h, firstY, bestPitch, bestRun, x1);
                long after;
                if (RunAt(gray, w, h, firstY, refined, bar, x1, out after) >= bestRun)
                {
                    bestTop = firstY;
                    bestPitch = refined;
                }

                long ignore;
                int rows = RunAt(gray, w, h, bestTop, bestPitch, bar, x1, out ignore);
                line += " pitch" + coarse + (bestPitch != coarse ? ">" + bestPitch : "")
                    + " y" + bestTop + " n" + rows
                    // How well the run agreed with the loudest line inside its
                    // own span, which is the gate that decides party or scenery.
                    + " sp" + (bestSpan > 0 ? bestTrough * 100 / bestSpan : 0);
                if (rows < 2) line += " why=rows<2";
                else
                {
                    int edge = EdgeFrom(gray, w, h, bestTop, bestPitch, x1, rows);
                    line += " edge" + edge;
                    if (edge <= 0) line += " why=edge0";
                    else
                    {
                        // The same last question Calibrate asks, so "ok" keeps
                        // meaning "it would have calibrated".
                        PanelShape would = new PanelShape();
                        would.Y0 = bestTop;
                        would.Pitch = bestPitch;
                        would.X0 = 0;
                        would.X1 = x1;
                        would.Edge = edge;
                        string cannot = Unusable(gray, w, h, would);
                        line += cannot.Length > 0 ? " why=" + cannot : " ok";
                    }
                }
            }

            if (line.Length > DescribeBudget) line = line.Substring(0, DescribeBudget);
            return line;
        }

        // The loudest row at or above the bar (want = true), or the loudest one
        // below it (want = false), skipping anything already named and its
        // immediate neighbourhood. -1 when there is nothing left to name.
        private static int Pick(int[] energy, int yEnd, int[] taken, int nTaken,
                                int bar, bool want)
        {
            int at = -1;
            int best = -1;
            for (int y = 0; y < yEnd; y++)
            {
                if ((energy[y] >= bar) != want) continue;
                bool near = false;
                for (int i = 0; i < nTaken; i++)
                {
                    int d = y - taken[i];
                    if (d < 0) d = -d;
                    if (d <= TopWindow * 2) { near = true; break; }
                }
                if (near) continue;
                if (energy[y] > best) { best = energy[y]; at = y; }
            }
            return at;
        }

        // The Edge threshold Calibrate would come out with at this alignment.
        private static int EdgeFrom(byte[] gray, int w, int h, int top0, int pitch,
                                    int x1, int rows)
        {
            int[] tops = new int[rows];
            for (int i = 0; i < rows; i++)
                tops[i] = Strongest(gray, w, h, top0 + pitch * i - TopWindow,
                                    top0 + pitch * i + TopWindow, 0, x1);
            return Median(tops, rows) * EdgePercent / 100;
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
