// TradeSight.cs - the eyes of the collecting loop: what the trade window shows.
//
// The owner overturned the design's staging on 2026-12-23: the PROGRAM presses
// ACCEPT, and it may press it only when it has SEEN what is in the partner's
// half. So this file answers six questions off one screen grab, and every
// answer below is MEASURED on his own frames, not guessed:
//
//   1 is a trade window open      2 is OUR half empty
//   3 which cells of THEIR half   4 where ACCEPT and CANCEL are
//     hold something              5 whose window it is
//   6 (apart) is there an incoming trade-request plate, and who sent it
//
// Nothing here clicks, types, hovers or holds a lock. It is a function of a
// grab, exactly like PartyRows, and for the same reason: a reading that
// surprises somebody has to be arguable from the journal afterwards.
//
// ---- WHICH WAY EACH TEST FAILS ---------------------------------------------
//
// The owner settled the cost of each mistake himself: «это самый не опасный
// клик мы не тратим на него ничего... мы не тратим свои деньги». Our half is
// empty because nobody ever fills it, so ACCEPT on it can only RECEIVE. The
// expensive mistake is the OPPOSITE one - cancelling a trade in which the
// buyer really did pay. That decides which way each test leans:
//
//   * WINDOW OPEN leans shut. No grid signature -> Closed, and the loop waits
//     or retries. A false "open" would send the cell hunt at whatever is on
//     the screen.
//   * A CELL leans FILLED. A false "filled" costs one hover and one Ctrl+C
//     that reads nothing; a false "empty" is a paid trade cancelled. The two
//     thresholds are therefore set generously, well under the weakest item
//     these frames hold.
//   * OUR SIDE EMPTY leans NOT EMPTY, and absolutely: see OurSideEmpty below.
//   * ACCEPT / CANCEL lean "not found": null, never a guessed offset. The
//     project learned that on the context menu - the plate is as wide as its
//     widest content, so an offset measured on one picture misses on the next
//     (Promote.TextRuns). Both buttons are found by their own ink here too.
//   * THE NAME leans null. A name is never guessed; an unread tab is null and
//     the loop falls back to what it last did (its own /tradewith target).
//
// ---- THE NUMBERS, AND THE FRAMES THEY CAME FROM ----------------------------
//
// Three 1920x1080 frames from the owner, 2026-12-23, plus the seven other
// saved 1920x1080 images as true negatives. Every threshold below is pinned
// from BOTH sides by tests\data\trade-sight-truth.tsv and
// TradeSightTests.TheSavedImagesSplitPerfectly: move one and that test names
// the image and the feature it broke.
//
// The rough geometry the owner eyeballed in OWNER-FRAMES.md was close but not
// usable as written; what it got wrong is noted at each constant.
using System;
using System.Collections.Generic;
using System.Text;

namespace PoeChatMacro
{
    internal enum TradeSeen
    {
        Closed,         // the screen reads, and there is no trade window on it
        Open,           // the window's own grid signature is there
        CannotSee       // blind eyes, no grab, a black frame, an unmeasured screen
    }

    /// <summary>A rectangle of the trade window in SCREEN pixels, both ends
    /// included. Cx/Cy are where a hover or a click goes.</summary>
    internal sealed class TradeCell
    {
        public int X0, Y0, X1, Y1;

        public int Cx { get { return (X0 + X1) / 2; } }
        public int Cy { get { return (Y0 + Y1) / 2; } }

        public static TradeCell Of(int x0, int y0, int x1, int y1)
        {
            TradeCell c = new TradeCell();
            c.X0 = x0; c.Y0 = y0; c.X1 = x1; c.Y1 = y1;
            return c;
        }
    }

    internal sealed class TradeView
    {
        public TradeSeen Seen;
        public string Why = "";         // why CannotSee, or what was seen; never a player's text
        public bool OurSideEmpty;       // true ONLY when the "place items here" placeholder is present
        public TradeCell[] TheirFilled = new TradeCell[0];   // never null when Open
        public TradeCell Accept, Cancel;                      // null when not found
        public string PartnerName;      // null when it could not be read - never guessed

        /// <summary>The game's own red line "Mouse over each item to enable
        /// accept" is on the screen, which is the game saying ACCEPT is still
        /// disabled. Measured: 688 ink pixels in that band on the frame where
        /// the line is there, 0 on the frame where it is gone and ACCEPT has
        /// turned gold. Not part of the agreed seam, so the loop may ignore
        /// it - but clicking ACCEPT while it is true does nothing at all.</summary>
        public bool AcceptLocked;
    }

    internal interface ITradeEyes
    {
        TradeView Look();
    }

    /// <summary>An incoming trade-request plate, bottom right. It carries the
    /// ACCOUNT on its first line and THAT ACCOUNT'S CHARACTER on the second -
    /// the owner corrected an earlier reading of this himself («да там ниже
    /// нахуй ник написан»), so the plate is the one place that joins an
    /// account to a character without guessing.</summary>
    internal sealed class TradeRequest
    {
        public bool Found;
        public string Why = "";
        public string Account;          // null when it could not be read
        public string Character;        // null when it could not be read
        public TradeCell AcceptAt, DeclineAt;
        public int CaptionY;            // where the caption row was found
    }

    internal static class TradeSight
    {
        public const int RefW = 1920, RefH = 1080;

        // ---- the one grab --------------------------------------------------
        //
        // One rectangle, one moment in time. Two grabs would let the window
        // close between them and hand the cell hunt a torn view; 681 x 721 is
        // a third of a megapixel, which is a quarter of what PartyRows' own
        // comment calls rude, and it is taken only while a trade is in flight.
        //
        // Measured outer frame of the window: the left border at x 288-290,
        // the right at 962-965, the top band at y 68-87 and the bottom at
        // 851-871. The grab starts at y 130 because nothing above the name tab
        // is used, and ends at 850 because the button row's last read row is
        // 846.
        public const int WinX0 = 288, WinY0 = 130, WinW = 681, WinH = 721;

        // ---- the grid ------------------------------------------------------
        //
        // TWELVE columns and five rows per half, not eleven: the eleven
        // interior separators measured at x 363, 415.5, 468, ... 888 put the
        // outer edges at 310.5 and 940.5. Pitch 52.5 both ways, carried as a
        // doubled integer the way PartyRows carries its slot pitch.
        //
        // Measured row lines, their half:  202.5 255.5 308 360.5 413 465.5
        // Measured row lines, our half:    533.5 586.5 639 691.5 744 796.5
        // The owner's eyeballed "x 310-950, y 200-480" and "y 530-810" were
        // out by up to 15 px at the bottom edge of each half.
        public const int GridX0 = 311, CellPitch2 = 105, Cols = 12, Rows = 5;
        public const int TheirY0 = 203, OurY0 = 534;

        // ---- 1. is a trade window open --------------------------------------
        //
        // The window is recognised by OUR half's grid - eleven interior column
        // lines and six row lines, all of them, at the measured pitch. Our
        // half and not theirs on purpose: on the hover frame the item tooltip
        // covers the title, the name tab and the top of THEIR grid, and a test
        // that leaned on any of those would call that frame shut.
        //
        // The strength of a line is the same horizontal/vertical edge sum
        // PartyPanel.EdgeAt uses for a portrait's frame, and the feature is
        // the MINIMUM over all the lines: every one of them has to be there.
        //
        // Measured over the ten saved 1920x1080 images (2 open, 8 shut):
        //   columns  2500: weakest open 8787 (+6287), strongest shut 751
        //                  (-1749, chat-open-min-height) - rejects all 8;
        //   rows     8000: weakest open 23251 (+15251), strongest shut 2964
        //                  (-5036, the same image) - rejects all 8.
        public const int ColsMin = 2500, RowsMin = 8000, LineSlack = 2;

        // ---- 2. is our half empty -------------------------------------------
        //
        // The italic line "Place items you want to trade here". Its ink is a
        // single run at x 495..760, y 657..675 on BOTH open frames - the owner
        // said "centred near x 625, y 665", and the centre really is 627/666.
        //
        // Anchored at both ends, not just long: the longest run anywhere in
        // that band on a NEGATIVE image is 216 px (the social context menu),
        // which a length test alone would come within 50 px of. No negative
        // image puts a run anywhere near x 495, so the anchor rejects all 8
        // with nothing to spare on either side.
        public const int PlaceX = 460, PlaceY = 655, PlaceW = 340, PlaceH = 23;
        public const int PlaceStartMin = 491, PlaceStartMax = 499;   // measured 495
        public const int PlaceEndMin = 756, PlaceEndMax = 764;       // measured 760
        public const int PlaceMinRun = 240;                          // measured 266

        // ---- 3. which of their cells hold something -------------------------
        //
        // TWO features, because one is not enough and that is measured, not
        // assumed. The strong one is the CORE: ink eroded by a 3x3 square, so
        // only a solid body survives. The weak one is the raw ink count.
        //
        // On the two open frames, all 120 cells of both halves:
        //   core  8: weakest full 26 (+18, the un-hovered item), strongest
        //            empty 0 (-8) - it rejects all 118 empty cells;
        //   ink  60: weakest full 357 (+297), strongest empty 175, which
        //            PASSES it by 115 - so on these images the ink count does
        //            NOT separate the classes. The placeholder line crosses
        //            six cells of our row 2 (93..175 ink), and the item
        //            tooltip bleeds 140 ink into their row 0 cell 1. Text over
        //            a grid is exactly what the raw count cannot tell from an
        //            item, and the core is what rejects it: every one of those
        //            seven text cells erodes to 0.
        //   The ink count is kept as a floor under the core, so a couple of
        //   stray bright pixels that happen to survive erosion cannot pass.
        //
        // Both numbers are deliberately far below the weakest item here: a
        // false "filled" costs a hover, a false "empty" can cost a payment.
        //
        // A CONSEQUENCE THE LOOP MUST HONOUR: the tooltip that appears while
        // the cursor rests on a cell is text drawn over the neighbouring
        // cells. The core rejects it on these frames, but the grid must be
        // re-read with the cursor OFF the grid before the filled set is
        // trusted as final.
        public const int CellInset = 6, CellCoreMin = 8, CellInkMin = 60;

        // ---- 4. where ACCEPT and CANCEL are ---------------------------------
        //
        // By their own ink, in two bands that cannot reach each other or the
        // red hint between them. Measured on both open frames, identically:
        // ACCEPT's glyphs at x 350..406, CANCEL's at 848..906, both centred on
        // y 834. The red hint runs 493..761, outside both bands.
        //
        // A run has to be button-sized: on a closed screen the left band is
        // one 181 px smear of chat window, which the maximum rejects.
        public const int BtnY = 823, BtnH = 23;
        // The three bands are DISJOINT by one column, and a named check pins
        // it: with AcceptX1 at 481 the accept band and the hint band shared
        // column 480, which is how a band that must never reach the red line
        // reached it. Measured with the band narrowed to x 300..479: ACCEPT is
        // still the 350..406 run, and a chat window still smears 180 px across
        // it, which BtnRunMax rejects.
        public const int AcceptX0 = 300, AcceptX1 = 480;
        public const int CancelX0 = 790, CancelX1 = 961;
        public const int BtnRunMin = 40, BtnRunMax = 90;     // measured 57 and 59
        public const int BtnPad = 14, BtnHalf = 11;

        // The red "Mouse over each item to enable accept", measured between
        // the two buttons: 688 ink pixels with ACCEPT disabled, 0 with it
        // enabled. Only looked at once the window is open.
        public const int HintX0 = 480, HintX1 = 776, HintInkMin = 100;

        // ---- 5. whose window it is ------------------------------------------
        //
        // The name tab. Its ink is at x 306..406, y 134..156 on the frame
        // where it is visible, so the owner's "x 310-430, y 144" was right
        // about where to look.
        //
        // The run must START inside the tab's own left padding, which is the
        // lesson PartyRows wrote down: a run that begins at the band's very
        // first column came in from the left and is not a name. That is not
        // theoretical here - on the hover frame the item tooltip lies across
        // the tab and gives a 98 px run starting at the band's first column,
        // 292. It is refused, the name comes back null, and the loop falls
        // back to what it last did.
        public const int TabX = 292, TabY = 133, TabW = 268, TabH = 23;
        public const int TabStartMin = 302, TabStartMax = 316;   // measured 306
        public const int TabMinRun = 30;
        public const int TabBoxY = 131, TabBoxH = 26, TabPad = 14;

        // ---- 6. the incoming trade-request plate ----------------------------
        //
        // The plate sits bottom right and is as wide as its content, so its
        // left edge moves with the sender's name - the account text cannot be
        // cut at a fixed x any more than the context menu's captions could.
        //
        // It is found by a two-part geometric gate and then CONFIRMED by the
        // reader on its fixed English caption. The gate: a caption-sized ink
        // run in the right-hand band, and 117 px below it two button-sized
        // runs 190..220 apart. Measured over the ten images: 13 adjacent rows
        // on the plate frame and NOTHING on the other nine. (The separation
        // bound earns its keep - without it a party-join notice produces one
        // false row at y 436, separation 162.)
        //
        // WHAT THESE FRAMES CANNOT SETTLE: there is no image of two or three
        // plates stacked at once, which the owner says happens. So the y is
        // not fixed; the band is scanned and the gate is what finds the plate.
        // When several pass, they come back top to bottom.
        public const string PlateCaption = "SENT A TRADE REQUEST";
        // The scan stops where the grab does: the BUTTON row of the last
        // caption tried (yc + 117, plus half a line) still has to be inside
        // the 600-row band, so the last usable caption row is 751. Three
        // plates stacked upward from the measured 666 would put the topmost
        // caption near 330, which is why the band starts at 300.
        public const int PlateScanY0 = 300, PlateScanY1 = 752;
        public const int PlateRowGap = 20;        // rows this close are one plate
        // TEN, measured, and both too wide and too narrow were tried: at 16 the
        // window reaches the plate's own top border (its ink ends near y 653)
        // and drags the caption's centre from 667 down to 663, which put every
        // rectangle built from it three rows high - the ACCEPT the run first
        // answered was y 781 instead of the measured 784. At 10 the caption
        // comes back 667 from every seed in the cluster but its very first row,
        // and the button row comes back 784 from any seed between 778 and 785.
        public const int PlateCentreReach = 10;
        public const int PlateCapX0 = 1690, PlateCapX1 = 1920;
        public const int PlateCapMin = 120, PlateCapMax = 170;   // measured 141
        public const int PlateBtnDy = 117;
        public const int PlateBtnX0 = 1520, PlateBtnX1 = 1920;
        public const int PlateBtnMin = 40, PlateBtnMax = 90;     // measured 59 and 65
        public const int PlateBtnSplit = 1725;
        public const int PlateSepMin = 190, PlateSepMax = 220;   // measured 205
        public const int PlateCharDy = 41;        // caption row 667 -> character row 708
        public const int PlateNameX0 = 1500;
        public const int PlateNameGap = 5;        // the icon sits 9 px from the text,
                                                  // the letters 3 px from each other
        public const int PlateNameMinRun = 25;    // the chrome and the icon are 19
        public const int PlateLineH = 23, PlateNamePad = 14;
        // HALF a pad on the left, and it is not a style choice: the
        // sender's status icon ends 9 px to the left of the account text,
        // and with the icon in the picture the reader refuses. Measured on
        // the plate frame: a 14 px left pad reaches x 1551, takes the icon
        // in and is refused at confidence 0.468; a 7 px pad reads the same
        // line at 0.997, and the character line below it at 0.994. This is
        // the same pad/2 InviteNotice already uses on the party-invite
        // plate, for the same icon and the same reason.
        public const int PlateNamePadLeft = 7;
        public const int PlateGrabX0 = 1500, PlateGrabY0 = 280;
        // 620 rows, not 600: the BUTTON row of the LAST caption the scan tries
        // sits 117 px below it, and its centring window another 21, so the band
        // has to reach y 890. At 600 it reached 880 and the scan would have
        // read zeros over its own last rows - a named check in the tests says
        // so and is what caught it.
        public const int PlateGrabW = 420, PlateGrabH = 620;

        // Ink and letter gap: the same two numbers Promote measured for the
        // context menu's captions, against the same game's own font.
        public const int Ink = Promote.Ink;
        public const int LetterGap = Promote.LetterGap;

        /// <summary>1920x1080 only: it is the only size any of this was
        /// measured at, and a guess at another one is a click on ACCEPT in the
        /// wrong place.</summary>
        public static bool Supported(int screenW, int screenH, out string why)
        {
            if (screenW == RefW && screenH == RefH) { why = ""; return true; }
            why = "окно трейда измерено только на " + RefW + "x" + RefH
                + ", а экран " + screenW + "x" + screenH;
            return false;
        }

        // ---- pure geometry --------------------------------------------------

        /// <summary>The left edge of column k, k = 0..Cols: 311, 364, 416 ... 941.</summary>
        public static int ColX(int k) { return GridX0 + (CellPitch2 * k + 1) / 2; }

        /// <summary>The top edge of row k of a half, k = 0..Rows.</summary>
        public static int RowY(int y0, int k) { return y0 + (CellPitch2 * k + 1) / 2; }

        /// <summary>The cell at (row, col) of a half, in screen pixels.</summary>
        public static TradeCell CellAt(int halfY0, int row, int col)
        {
            return TradeCell.Of(ColX(col), RowY(halfY0, row),
                                ColX(col + 1) - 1, RowY(halfY0, row + 1) - 1);
        }

        // ---- pure measurement over a band -----------------------------------

        /// <summary>Every run of ink in a band, left to right, with a gap of
        /// the caller's choosing. Promote.TextRuns answers the same question
        /// with its gap pinned at 10 and only its three longest runs; the
        /// plate needs a tighter gap (to cut the sender's icon off the text)
        /// and needs them in order, and Promote's numbers belong to the
        /// handover and may not be moved to suit this.</summary>
        public static List<int[]> InkRuns(byte[] band, int bw, int bh, int gap, int minRun)
        {
            List<int[]> runs = new List<int[]>();
            if (band == null || bw <= 0 || bh <= 0 || band.Length < bw * bh) return runs;

            int mid = bh / 2;
            int y0 = mid - 6, y1 = mid + 6;
            if (y0 < 0) y0 = 0;
            if (y1 > bh - 1) y1 = bh - 1;

            int start = -1, last = -1;
            for (int x = 0; x < bw; x++)
            {
                bool ink = false;
                for (int y = y0; y <= y1 && !ink; y++)
                    if (band[y * bw + x] > Ink) ink = true;
                if (!ink) continue;

                if (start < 0) { start = x; last = x; }
                else if (x - last <= gap) { last = x; }
                else { Keep(runs, start, last, minRun); start = x; last = x; }
            }
            Keep(runs, start, last, minRun);
            return runs;
        }

        private static void Keep(List<int[]> runs, int start, int last, int minRun)
        {
            if (start < 0) return;
            if (last - start + 1 < minRun) return;
            runs.Add(new int[] { start, last });
        }

        /// <summary>The longest run of a band, or null.</summary>
        public static int[] LongestRun(byte[] band, int bw, int bh, int gap, int minRun)
        {
            List<int[]> runs = InkRuns(band, bw, bh, gap, minRun);
            int[] best = null;
            for (int i = 0; i < runs.Count; i++)
                if (best == null || runs[i][1] - runs[i][0] > best[1] - best[0]) best = runs[i];
            return best;
        }

        /// <summary>The strongest horizontal frame line within LineSlack of y,
        /// over [x0, x1), in band coordinates.</summary>
        public static int RowLine(byte[] band, int bw, int bh, int y, int x0, int x1)
        {
            int best = 0;
            for (int d = -LineSlack; d <= LineSlack; d++)
            {
                int v = PartyPanel.EdgeAt(band, bw, bh, y + d, x0, x1);
                if (v > best) best = v;
            }
            return best;
        }

        /// <summary>The vertical twin of RowLine: the strongest column edge
        /// within LineSlack of x, over the rows [y0, y1).</summary>
        public static int ColLine(byte[] band, int bw, int bh, int x, int y0, int y1)
        {
            if (band == null || bw <= 0 || bh <= 0 || band.Length < bw * bh) return 0;
            int a = y0 < 0 ? 0 : y0;
            int b = y1 > bh ? bh : y1;
            if (b <= a) return 0;

            int best = 0;
            for (int d = -LineSlack; d <= LineSlack; d++)
            {
                int cx = x + d;
                if (cx < 0 || cx + 1 >= bw) continue;
                int sum = 0;
                for (int y = a; y < b; y++)
                {
                    int diff = band[y * bw + cx] - band[y * bw + cx + 1];
                    sum += diff < 0 ? -diff : diff;
                }
                if (sum > best) best = sum;
            }
            return best;
        }

        /// <summary>The window's two signature strengths, measured on a grab
        /// that starts at (WinX0, WinY0): the weakest of our half's eleven
        /// interior column lines and the weakest of its six row lines.</summary>
        public static void Signature(byte[] win, int bw, int bh, out int cols, out int rows)
        {
            cols = int.MaxValue;
            rows = int.MaxValue;

            int cy0 = OurY0 + 6 - WinY0, cy1 = OurY0 + 257 - WinY0;
            for (int k = 1; k < Cols; k++)
            {
                int v = ColLine(win, bw, bh, ColX(k) - WinX0, cy0, cy1);
                if (v < cols) cols = v;
            }

            int rx0 = GridX0 + 6 - WinX0, rx1 = GridX0 + 624 - WinX0;
            for (int k = 0; k <= Rows; k++)
            {
                int v = RowLine(win, bw, bh, RowY(OurY0, k) - WinY0, rx0, rx1);
                if (v < rows) rows = v;
            }

            if (cols == int.MaxValue) cols = 0;
            if (rows == int.MaxValue) rows = 0;
        }

        /// <summary>A cell's two strengths: the eroded core and the raw ink
        /// count inside it, both over the cell shrunk by CellInset so the grid
        /// lines themselves are never counted.</summary>
        public static void CellInk(byte[] win, int bw, int bh, TradeCell cell,
                                   out int core, out int ink)
        {
            core = 0;
            ink = 0;
            if (win == null || cell == null) return;

            int x0 = cell.X0 + CellInset - WinX0, x1 = cell.X1 - CellInset - WinX0;
            int y0 = cell.Y0 + CellInset - WinY0, y1 = cell.Y1 - CellInset - WinY0;
            if (x0 < 1 || y0 < 1 || x1 >= bw - 1 || y1 >= bh - 1) return;

            int w = x1 - x0 + 1, h = y1 - y0 + 1;
            if (w < 3 || h < 3) return;

            bool[] hot = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool on = win[(y0 + y) * bw + x0 + x] > Ink;
                    hot[y * w + x] = on;
                    if (on) ink++;
                }

            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    if (!hot[y * w + x]) continue;
                    if (hot[(y - 1) * w + x - 1] && hot[(y - 1) * w + x] && hot[(y - 1) * w + x + 1]
                     && hot[y * w + x - 1] && hot[y * w + x + 1]
                     && hot[(y + 1) * w + x - 1] && hot[(y + 1) * w + x] && hot[(y + 1) * w + x + 1])
                        core++;
                }
        }

        public static bool CellFilled(byte[] win, int bw, int bh, TradeCell cell)
        {
            int core, ink;
            CellInk(win, bw, bh, cell, out core, out ink);
            return core >= CellCoreMin && ink >= CellInkMin;
        }

        /// <summary>The placeholder line, anchored at both ends. Returns the
        /// run it found so a test can print the margin.
        ///
        /// THE RULE IS ABSOLUTE AND ONE-SIDED, and it has to be said here
        /// because no saved frame can hold the other class: there is no image
        /// of our half with anything in it. The placeholder being THERE is the
        /// only proof we have that our half is empty. Placeholder present ->
        /// empty. Placeholder absent, unreadable, or covered by anything at
        /// all -> NOT empty, and a loop that is about to press ACCEPT on that
        /// reading must refuse instead. The absence of the positive signal is
        /// never permission.</summary>
        public static bool Placeholder(byte[] win, int bw, int bh, out int[] run)
        {
            run = null;
            byte[] band = Cut(win, bw, bh, PlaceX - WinX0, PlaceY - WinY0, PlaceW, PlaceH);
            List<int[]> runs = InkRuns(band, PlaceW, PlaceH, LetterGap, 0);
            for (int i = 0; i < runs.Count; i++)
            {
                int a = PlaceX + runs[i][0], b = PlaceX + runs[i][1];
                if (b - a + 1 < PlaceMinRun) continue;
                if (a < PlaceStartMin || a > PlaceStartMax) continue;
                if (b < PlaceEndMin || b > PlaceEndMax) continue;
                run = new int[] { a, b };
                return true;
            }
            for (int i = 0; i < runs.Count; i++)      // the best near-miss, for the journal
                if (run == null || runs[i][1] - runs[i][0] > run[1] - run[0])
                    run = new int[] { PlaceX + runs[i][0], PlaceX + runs[i][1] };
            return false;
        }

        /// <summary>A button of the window, by its own ink inside one band.
        /// Null when nothing button-sized is there.</summary>
        public static TradeCell Button(byte[] win, int bw, int bh, int x0, int x1)
        {
            int w = x1 - x0;
            byte[] band = Cut(win, bw, bh, x0 - WinX0, BtnY - WinY0, w, BtnH);
            int[] best = LongestRun(band, w, BtnH, LetterGap, BtnRunMin);
            if (best == null) return null;
            if (best[1] - best[0] + 1 > BtnRunMax) return null;

            int cy = BtnY + BtnH / 2;
            return TradeCell.Of(x0 + best[0] - BtnPad, cy - BtnHalf,
                                x0 + best[1] + BtnPad, cy + BtnHalf);
        }

        /// <summary>The ink of the red "Mouse over each item to enable accept"
        /// between the buttons.</summary>
        public static int HintInk(byte[] win, int bw, int bh)
        {
            int w = HintX1 - HintX0;
            byte[] band = Cut(win, bw, bh, HintX0 - WinX0, BtnY - WinY0, w, BtnH);
            int n = 0;
            for (int i = 0; i < band.Length; i++) if (band[i] > Ink) n++;
            return n;
        }

        /// <summary>The rectangle the partner's name should be read out of, or
        /// false when no run starts inside the tab's own left padding.</summary>
        public static bool NameRect(byte[] win, int bw, int bh,
                                    out int x, out int y, out int w, out int h)
        {
            x = 0; y = 0; w = 0; h = 0;
            byte[] band = Cut(win, bw, bh, TabX - WinX0, TabY - WinY0, TabW, TabH);
            List<int[]> runs = InkRuns(band, TabW, TabH, LetterGap, TabMinRun);
            for (int i = 0; i < runs.Count; i++)
            {
                int a = TabX + runs[i][0], b = TabX + runs[i][1];
                if (a < TabStartMin || a > TabStartMax) continue;
                x = a - TabPad;
                y = TabBoxY;
                w = b - a + 1 + 2 * TabPad;
                h = TabBoxH;
                return true;
            }
            return false;
        }

        // ---- the reading -----------------------------------------------------

        /// <summary>The trade window, in one grab. Never throws - this runs on
        /// the collector's own thread - and holds no lock.</summary>
        public static TradeView Read(IScreenText eyes, int screenW, int screenH)
        {
            TradeView v = new TradeView();
            try
            {
                if (eyes == null) return Cannot(v, "глаз нет");

                string blind = eyes.Blind;
                if (!string.IsNullOrEmpty(blind)) return Cannot(v, blind);

                string why;
                if (!Supported(screenW, screenH, out why)) return Cannot(v, why);

                int gw, gh;
                string note;
                byte[] win = eyes.Grab(WinX0, WinY0, WinW, WinH, out gw, out gh, out note);
                if (win == null)
                    return Cannot(v, note != null && note.Length > 0 ? note : "экран не снялся");
                if (gw != WinW || gh != WinH)
                    return Cannot(v, "окно трейда не поместилось в кадр " + gw + "x" + gh);
                if (PartyPanel.IsBlank(win, gw, gh))
                    return Cannot(v, "кадр чёрный - игра в эксклюзивном полноэкранном режиме");

                int cols, rows;
                Signature(win, gw, gh, out cols, out rows);
                if (cols < ColsMin || rows < RowsMin)
                {
                    v.Seen = TradeSeen.Closed;
                    v.Why = "окна трейда нет (решётка " + cols + "/" + ColsMin
                          + " и " + rows + "/" + RowsMin + ")";
                    return v;
                }

                v.Seen = TradeSeen.Open;

                int[] place;
                v.OurSideEmpty = Placeholder(win, gw, gh, out place);

                List<TradeCell> filled = new List<TradeCell>();
                for (int r = 0; r < Rows; r++)
                    for (int c = 0; c < Cols; c++)
                    {
                        TradeCell cell = CellAt(TheirY0, r, c);
                        if (CellFilled(win, gw, gh, cell)) filled.Add(cell);
                    }
                v.TheirFilled = filled.ToArray();

                v.Accept = Button(win, gw, gh, AcceptX0, AcceptX1);
                v.Cancel = Button(win, gw, gh, CancelX0, CancelX1);
                v.AcceptLocked = HintInk(win, gw, gh) >= HintInkMin;

                string tabNote = "";
                int nx, ny, nw, nh;
                if (NameRect(win, gw, gh, out nx, out ny, out nw, out nh))
                {
                    string read = eyes.ReadLine(nx, ny, nw, nh, out tabNote);
                    tabNote = Redact(tabNote);
                    if (read != null)
                    {
                        string name = read.Trim();
                        if (InviteNotice.LooksLikeAName(name)) v.PartnerName = name;
                        else tabNote = "прочитано, но это не ник (" + name.Length + " симв.)";
                    }
                }
                else tabNote = "вкладка с именем не найдена";

                v.Why = "окно трейда открыто: занятых ячеек " + v.TheirFilled.Length
                      + (v.OurSideEmpty ? ", наша половина пуста" : ", НАША ПОЛОВИНА НЕ ПОДТВЕРЖДЕНА ПУСТОЙ")
                      + (v.Accept == null ? ", ACCEPT не найден" : "")
                      + (v.Cancel == null ? ", CANCEL не найден" : "")
                      + (v.AcceptLocked ? ", ACCEPT ещё заблокирован игрой" : "")
                      + (v.PartnerName == null ? ", имя не прочитано: " + tabNote : ", имя прочитано");
                return v;
            }
            catch (Exception ex)
            {
                return Cannot(v, "чтение окна трейда сорвалось: " + ex.Message);
            }
        }

        private static TradeView Cannot(TradeView v, string why)
        {
            v.Seen = TradeSeen.CannotSee;
            v.Why = why == null || why.Length == 0 ? "окно трейда не прочиталось" : why;
            v.OurSideEmpty = false;
            v.TheirFilled = new TradeCell[0];
            v.Accept = null;
            v.Cancel = null;
            v.PartnerName = null;
            v.AcceptLocked = false;
            return v;
        }

        // ---- the incoming request plate ---------------------------------------

        /// <summary>Every row of the notice band whose geometry matches a
        /// request plate, top to bottom. Pure: a test can run it over a saved
        /// frame without the reader.</summary>
        public static List<int> PlateRows(byte[] band, int bw, int bh)
        {
            List<int> rows = new List<int>();
            if (band == null) return rows;

            // A plate answers over a dozen adjacent rows - the caption and the
            // buttons are both taller than one pixel. Taking the FIRST of them
            // would put every rectangle built from it 8-9 px high; the middle
            // of the cluster is the seed, and the ink's own centre refines it.
            List<int> hits = new List<int>();
            for (int yc = PlateScanY0; yc < PlateScanY1; yc++)
            {
                int[] cap = CapRun(band, bw, bh, yc);
                if (cap == null) continue;

                int[] left, right;
                if (!PlateButtons(band, bw, bh, yc + PlateBtnDy, out left, out right)) continue;
                hits.Add(yc);
            }

            int first = -1;
            for (int i = 0; i < hits.Count; i++)
            {
                if (first < 0) first = i;
                bool last = i + 1 >= hits.Count || hits[i + 1] - hits[i] > PlateRowGap;
                if (!last) continue;

                int seed = (hits[first] + hits[i]) / 2;
                int[] cap = CapRun(band, bw, bh, seed);
                if (cap != null)
                    for (int pass = 0; pass < 2; pass++)      // it converges on the first
                        seed = InkCentre(band, bw, bh, seed, cap[0] - PlateGrabX0,
                                         cap[1] - PlateGrabX0, PlateCentreReach);
                rows.Add(seed);
                first = -1;
            }
            return rows;
        }

        /// <summary>The ink's own vertical centre near a row, over the columns
        /// [x0, x1] of the band. The gate finds a plate within a dozen rows;
        /// this is what puts a read rectangle on the glyphs rather than on
        /// their top edge, and it is measured: seeded at the middle of the
        /// cluster the caption's centre comes back 666, and the ACCEPT row
        /// refined the same way comes back 784 - the two rows the plate was
        /// measured at.</summary>
        public static int InkCentre(byte[] band, int bw, int bh, int yc, int x0, int x1, int reach)
        {
            if (band == null || bw <= 0 || bh <= 0) return yc;
            long sum = 0, weight = 0;
            for (int y = yc - reach; y <= yc + reach; y++)
            {
                if (y < 0 || y >= bh) continue;
                int n = 0;
                for (int x = x0; x <= x1; x++)
                    if (x >= 0 && x < bw && band[y * bw + x] > Ink) n++;
                sum += (long)n * y;
                weight += n;
            }
            return weight == 0 ? yc : (int)((sum + weight / 2) / weight);
        }

        private static int[] CapRun(byte[] band, int bw, int bh, int yc)
        {
            int w = PlateCapX1 - PlateCapX0;
            byte[] line = Cut(band, bw, bh, PlateCapX0 - PlateGrabX0,
                              yc - PlateLineH / 2 - PlateGrabY0, w, PlateLineH);
            int[] best = LongestRun(line, w, PlateLineH, LetterGap, PlateCapMin);
            if (best == null) return null;
            if (best[1] - best[0] + 1 > PlateCapMax) return null;
            return new int[] { PlateCapX0 + best[0], PlateCapX0 + best[1] };
        }

        private static bool PlateButtons(byte[] band, int bw, int bh, int yc,
                                         out int[] left, out int[] right)
        {
            left = null;
            right = null;
            int w = PlateBtnX1 - PlateBtnX0;
            byte[] line = Cut(band, bw, bh, PlateBtnX0 - PlateGrabX0,
                              yc - PlateLineH / 2 - PlateGrabY0, w, PlateLineH);
            List<int[]> runs = InkRuns(line, w, PlateLineH, LetterGap, PlateBtnMin);
            for (int i = 0; i < runs.Count; i++)
            {
                int a = PlateBtnX0 + runs[i][0], b = PlateBtnX0 + runs[i][1];
                if (b - a + 1 > PlateBtnMax) continue;
                if (b < PlateBtnSplit) { if (left == null || b - a > left[1] - left[0]) left = new int[] { a, b }; }
                else if (a > PlateBtnSplit) { if (right == null || b - a > right[1] - right[0]) right = new int[] { a, b }; }
            }
            if (left == null || right == null) return false;

            int sep = (right[0] + right[1]) / 2 - (left[0] + left[1]) / 2;
            if (sep < PlateSepMin || sep > PlateSepMax) { left = null; right = null; return false; }
            return true;
        }

        /// <summary>The name on one line of the plate: the leftmost run wide
        /// enough to be text once the plate's chrome (19 px) and the sender's
        /// icon (19 px) are split off by the tighter gap. Bounded on the right
        /// by the caption, so a very short name cannot be mistaken for the
        /// caption's first word.</summary>
        public static bool PlateNameRect(byte[] band, int bw, int bh, int yc, int capX0,
                                         out int x, out int y, out int w, out int h)
        {
            x = 0; y = 0; w = 0; h = 0;
            int bandW = capX0 - 6 - PlateNameX0;
            if (bandW < PlateNameMinRun) return false;

            byte[] line = Cut(band, bw, bh, PlateNameX0 - PlateGrabX0,
                              yc - PlateLineH / 2 - PlateGrabY0, bandW, PlateLineH);
            List<int[]> runs = InkRuns(line, bandW, PlateLineH, PlateNameGap, PlateNameMinRun);
            if (runs.Count == 0) return false;

            int a = PlateNameX0 + runs[0][0], b = PlateNameX0 + runs[0][1];
            x = a - PlateNamePadLeft;
            y = yc - PlateLineH / 2 - 2;
            w = b - a + 1 + PlateNamePadLeft + PlateNamePad;
            h = PlateLineH + 4;
            return true;
        }

        /// <summary>The topmost incoming trade-request plate, or Found = false.
        /// The account and the character each come back null unless the reader
        /// read them and they look like names: the plate is the ledger's join
        /// between an account and a character, and a guessed half of that pair
        /// is worse than none.</summary>
        public static TradeRequest ReadRequest(IScreenText eyes, int screenW, int screenH)
        {
            TradeRequest q = new TradeRequest();
            try
            {
                if (eyes == null) { q.Why = "глаз нет"; return q; }
                string blind = eyes.Blind;
                if (!string.IsNullOrEmpty(blind)) { q.Why = blind; return q; }

                string why;
                if (!Supported(screenW, screenH, out why)) { q.Why = why; return q; }

                int gw, gh;
                string note;
                byte[] band = eyes.Grab(PlateGrabX0, PlateGrabY0, PlateGrabW, PlateGrabH,
                                        out gw, out gh, out note);
                if (band == null)
                {
                    q.Why = note != null && note.Length > 0 ? note : "экран не снялся";
                    return q;
                }
                if (gw != PlateGrabW || gh != PlateGrabH)
                {
                    q.Why = "полоса оповещений не поместилась в кадр " + gw + "x" + gh;
                    return q;
                }

                List<int> rows = PlateRows(band, gw, gh);
                if (rows.Count == 0) { q.Why = "плашки трейда нет"; return q; }

                for (int i = 0; i < rows.Count; i++)
                {
                    int yc = rows[i];
                    int[] cap = CapRun(band, gw, gh, yc);
                    if (cap == null) continue;

                    string capNote;
                    if (!eyes.Confirm(cap[0] - PlateNamePad, yc - PlateLineH / 2 - 2,
                                      cap[1] - cap[0] + 1 + 2 * PlateNamePad, PlateLineH + 4,
                                      PlateCaption, out capNote))
                    {
                        q.Why = "подпись плашки не подтвердилась: " + Redact(capNote);
                        continue;
                    }

                    int[] left, right;
                    PlateButtons(band, gw, gh, yc + PlateBtnDy, out left, out right);
                    if (left == null || right == null) continue;

                    q.Found = true;
                    q.CaptionY = yc;
                    // ACCEPT's own glyphs, not the whole button row: between
                    // the two buttons sits the plate's chrome, and its ink
                    // pulled the centre off by a row.
                    int by = InkCentre(band, gw, gh, yc + PlateBtnDy,
                                       left[0] - PlateGrabX0, left[1] - PlateGrabX0,
                                       PlateCentreReach);
                    q.AcceptAt = TradeCell.Of(left[0] - BtnPad, by - BtnHalf,
                                              left[1] + BtnPad, by + BtnHalf);
                    q.DeclineAt = TradeCell.Of(right[0] - BtnPad, by - BtnHalf,
                                               right[1] + BtnPad, by + BtnHalf);
                    q.Account = PlateName(eyes, band, gw, gh, yc, cap[0], true);
                    q.Character = PlateName(eyes, band, gw, gh, yc + PlateCharDy, cap[0], false);
                    q.Why = "плашка найдена на y " + yc
                          + (q.Account == null ? ", аккаунт не прочитан" : ", аккаунт прочитан")
                          + (q.Character == null ? ", персонаж не прочитан" : ", персонаж прочитан");
                    return q;
                }

                if (q.Why.Length == 0) q.Why = "геометрия плашки есть, подпись не подтвердилась";
                return q;
            }
            catch (Exception ex)
            {
                q.Found = false;
                q.Why = "чтение плашки сорвалось: " + ex.Message;
                return q;
            }
        }

        // The two lines take two different validators, and both are the ones
        // the party-invite plate already uses on the same shape of notice:
        // an ACCOUNT is the last token carrying a '#' (InviteNotice.TakeAccount),
        // a CHARACTER is letters, digits and underscores only
        // (InviteNotice.LooksLikeAName, which a '#' would fail). Either way a
        // reading that does not pass its own validator comes back null, never
        // half-read and never guessed.
        private static string PlateName(IScreenText eyes, byte[] band, int bw, int bh,
                                        int yc, int capX0, bool wantAccount)
        {
            int x, y, w, h;
            if (!PlateNameRect(band, bw, bh, yc, capX0, out x, out y, out w, out h)) return null;
            string note;
            string read = eyes.ReadLine(x, y, w, h, out note);
            if (read == null) return null;
            if (wantAccount)
            {
                string account = InviteNotice.TakeAccount(read);
                return account.Length > 0 ? account : null;
            }
            string name = read.Trim();
            return InviteNotice.LooksLikeAName(name) ? name : null;
        }

        // ---- the two chores ---------------------------------------------------

        /// <summary>The reader's own note, with every quoted run replaced by
        /// its length. A refusal note is the reason plus the text that was
        /// refused - and that text is a real player's name or a tooltip on its
        /// way into the journal. The reason is what the note is for.</summary>
        public static string Redact(string note)
        {
            if (string.IsNullOrEmpty(note)) return "";
            if (note.IndexOf('"') < 0) return note;

            StringBuilder clean = new StringBuilder(note.Length);
            int i = 0;
            while (i < note.Length)
            {
                if (note[i] != '"') { clean.Append(note[i]); i++; continue; }
                int end = note.IndexOf('"', i + 1);
                int stop = end < 0 ? note.Length : end;
                clean.Append("<").Append(stop - i - 1).Append(" симв.>");
                i = end < 0 ? note.Length : end + 1;
            }
            return clean.ToString();
        }

        public static byte[] Cut(byte[] src, int sw, int sh, int x, int y, int w, int h)
        {
            byte[] c = new byte[w * h];
            if (src == null) return c;
            for (int ry = 0; ry < h; ry++)
            {
                int sy = y + ry;
                if (sy < 0 || sy >= sh) continue;
                for (int rx = 0; rx < w; rx++)
                {
                    int sx = x + rx;
                    if (sx < 0 || sx >= sw) continue;
                    int at = sy * sw + sx;
                    if (at < src.Length) c[ry * w + rx] = src[at];
                }
            }
            return c;
        }
    }

    /// <summary>The live eyes of the collecting loop, over the same
    /// IScreenText everything else reads through. Holds nothing but the three
    /// things a grab needs, so the collector can be tested against saved
    /// frames with no desktop and no game running.</summary>
    internal sealed class TradeEyes : ITradeEyes
    {
        private readonly IScreenText eyes;
        private readonly int screenW, screenH;

        public TradeEyes(IScreenText screen, int w, int h)
        {
            eyes = screen;
            screenW = w;
            screenH = h;
        }

        public TradeView Look() { return TradeSight.Read(eyes, screenW, screenH); }

        public TradeRequest LookForRequest() { return TradeSight.ReadRequest(eyes, screenW, screenH); }
    }
}
