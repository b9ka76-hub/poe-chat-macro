// PartyRows.cs - who is on the party panel, read by measured geometry.
//
// The handover may not trust PartyPanel.Count: that counter is calibrated
// against whatever is on the screen when the owner presses the button, and on
// real panels the calibration anchored on the SECOND row in 14 of 24 tries,
// or onto the chat window, or onto the Social panel - live, a calibration on
// the chat reported five false "full" parties in one minute. A wrong count
// there is a round started on nobody.
//
// So this reads the panel with fixed 1920x1080 geometry and no calibration at
// all, and it asks for TWO features before it calls a slot a member:
//
//   the strong one, a NAME: a run of ink that STARTS at x 96..102 inside the
//   name box (the box begins at 95, so a run that starts at its very first
//   column came in from the left - a chat line - and is refused);
//
//   the weak one, a FRAMED PORTRAIT: the portrait's top line over x 0..88 at
//   the slot top, its bottom line 65 px lower and its right edge at x 84..88.
//
// The geometry is fixed ACROSS the panel, not fixed on the screen. The trial's
// own UI pushes the whole stack down - PartyPanel's own counter re-locks its
// grid on every frame for exactly that reason, and says so by Count - so the
// ROW the stack starts on is searched over half a pitch (LockDy) while the
// pitch, the windows and the three thresholds stay measured constants. The
// measured row keeps every tie, so a panel in its own place reads bit for bit
// as it did before the search existed; without the search a panel 3 px low
// answered None, "a readable panel with nobody on it", and the watch never
// armed.
//
// One of them is never enough, and that is measured, not assumed: on the saved
// frames three EMPTY slots carry a name run at x 96..102 (the Social panel's
// own rows, a trade window's caption) and a chat window's border reaches 2914
// on a slot's top line - more than a greyed member's own portrait. The two
// together separate them; either alone does not.
//
// TopMin, BottomMin and SideMin below are therefore NOT guesses. They are set
// from tests\data\party-rows-truth.tsv - every slot of every saved 1920x1080
// image, labelled member / greyed / empty by eye - and
// PartyRowsTests.TheSavedImagesSplitPerfectly demands a split with no error
// and pins each of the three from BOTH sides, per feature: the weakest member
// above it, and below it the strongest empty slot where these images can hold
// it (the top and the bottom line) or a synthetic row where they cannot (the
// side - see the note by the constants). Move one in either direction and the
// test names the image and the slot it broke.
//
// Nothing here clicks, types or holds a lock: it is a function of a grab.
using System;
using System.Collections.Generic;
using System.Text;

namespace PoeChatMacro
{
    internal enum RowsSeen
    {
        Rows,           // at least one member
        None,           // a readable panel with nobody on it
        CannotSee       // blind eyes, no capture, a black frame, an unmeasured screen
    }

    // One slot of the panel, with the evidence that decided it: a reading that
    // surprises somebody has to be arguable from the journal afterwards.
    internal sealed class PartyRow
    {
        public int Slot;                     // 0..4, top to bottom
        public int Top, Bottom, Side;        // the frame's three measured strengths
        public bool Framed;                  // all three at or over their minimum
        public bool NameRun;                 // a text run starts at x 96..102 in the name box
        public string Name;                  // as read; null = not read, or not a name
        public string Note;                  // the reader's note: confidence or reason
        public int NameX, NameY, NameW, NameH;   // the rectangle that was read
        public int ClickX, ClickY;               // the portrait's centre
        public bool Member;
    }

    internal sealed class RowsReading
    {
        public RowsSeen Seen;
        public string Why = "";
        public PartyRow[] Rows = new PartyRow[0];   // member slots only, top to bottom
        public int Members;
        public bool AllNamed;
        public DateTime At;
        /// <summary>How far BELOW its measured row the panel was found, in
        /// screen pixels: 0 is the hideout's own geometry. Kept on the reading
        /// so "the panel is not where I expect it" can be told from "nobody is
        /// in the party" by whoever reads the journal.</summary>
        public int LockedDy;

        /// <summary>The row of that character, by his WHOLE name, case ignored.
        /// Null when he is not there and null when his row is unread: a member
        /// nobody could name is somebody, and never the runner.</summary>
        public PartyRow Find(string character)
        {
            if (character == null) return null;
            string want = character.Trim();
            if (want.Length == 0) return null;
            for (int i = 0; i < Rows.Length; i++)
                if (Rows[i].Name != null
                    && string.Equals(Rows[i].Name, want, StringComparison.OrdinalIgnoreCase))
                    return Rows[i];
            return null;
        }

        /// <summary>Members who are not that character - unread rows counted,
        /// because an unread row is somebody else until it reads.</summary>
        public int Others(string character)
        {
            string want = character == null ? "" : character.Trim();
            int n = 0;
            for (int i = 0; i < Rows.Length; i++)
            {
                if (want.Length > 0 && Rows[i].Name != null
                    && string.Equals(Rows[i].Name, want, StringComparison.OrdinalIgnoreCase)) continue;
                n++;
            }
            return n;
        }
    }

    internal static class PartyRows
    {
        public const int RefW = 1920, RefH = 1080, SlotCount = 5, SlotTop0 = 200, SlotPitch2 = 141, TopWindow = 2,
                         PortraitX0 = 0, PortraitX1 = 88, PortraitBottomDy = 65, SideX0 = 84, SideX1 = 88,
                         SideDy0 = 10, SideDy1 = 55,
                         NameDy = 14, NameH = 23, NameX = 95, NameBandW = 330, NameStartMin = 96, NameStartMax = 102,
                         NameMinRun = 8, NamePadRight = 14, PortraitCx = 44, PortraitDy = 33;

        // How far DOWN the whole stack is looked for before a slot is called
        // empty: half a row, which is the move the program's own counter was
        // built for (PartyPanel, by Count - "the trial's own UI pushes the
        // panel down by about half a row compared with the hideout, and it can
        // do that in the middle of a round"). Half, and not a whole row, so a
        // slot's search can never reach the row under it.
        public const int SearchDown = SlotPitch2 / 4;       // 35 px at 1080

        // The one rectangle a reading grabs: the five slots and their name
        // boxes at EVERY offset the grid is searched over, and nothing else -
        // x 0..424 and y 198..585, both ends included, which is 425 x 388.
        //
        // Each end reaches one row or column past the geometry, and has to.
        // PartyPanel.EdgeAt measures the step BETWEEN row y and row y+1 and
        // answers 0 when y+1 is outside the band, so a band that ends on the
        // last row it looks at cannot measure that row's step at all - and the
        // last such row is slot 4's bottom line at the bottom of the search,
        // 482 + SearchDown + 65, plus the 2 px a frame line is allowed to move.
        // A band one row short there reads 0 on the bottom line of the lowest
        // slot of a pushed-down panel, and that slot is the one that decides
        // whether the party is full. The truth table measures those same slots
        // on the whole 1080-row frame, where every step reads, so a band that
        // cannot answered something other than the table the thresholds were
        // set from. The name box ends at x 424 (95 + 330 - 1) for the same
        // reason: in a band 424 wide its last column was always zero.
        public const int GrabX0 = 0, GrabY0 = 198, GrabW = 425, GrabH = 353 + SearchDown;

        // SET from tests\data\party-rows-truth.tsv, not chosen here. On that
        // table (50 slots of 10 images: 8 members, 42 empty) they split with
        // no error, and measured per feature and on BOTH sides:
        //   top     4200: weakest member 5154 (+954), strongest empty 3269
        //                 (-931) - it rejects all 42;
        //   bottom  3070: weakest member 3240 (+170), strongest empty 2910
        //                 (-160) - it rejects all 42;
        //   side     880: weakest member 1483 (+603), strongest empty 2787,
        //                 which PASSES it by 1907 - so on these images the
        //                 side does NOT separate the two classes, even though
        //                 it rejects 39 of the 42 (an empty slot usually has
        //                 no portrait at all). Asking per feature is what
        //                 showed it: a chat window's border carries a vertical
        //                 edge at x 84..88 stronger than a greyed portrait's.
        //                 The side is kept because text with no portrait under
        //                 it has no such edge, which is test 2 (f) - and that
        //                 synthetic row, not these images, is what holds
        //                 SideMin up from below.
        //
        // The thinnest is the bottom line, and the table has only ONE greyed
        // row, so these are provisional in one direction: design section 6
        // measures greyed members near 2628 on the top line, below TopMin.
        // Add the party-strips and logs\shots to the table and the test will
        // demand lower numbers - which is the point of keeping them there.
        public const int TopMin = 4200, BottomMin = 3070, SideMin = 880;

        /// <summary>1920x1080 only: it is the only size these numbers were
        /// measured at, and a guess at another one is a right-click on
        /// somebody else's portrait.</summary>
        public static bool Supported(int screenW, int screenH, out string why)
        {
            if (screenW == RefW && screenH == RefH) { why = ""; return true; }
            why = "панель пати измерена только на " + RefW + "x" + RefH
                + ", а экран " + screenW + "x" + screenH;
            return false;
        }

        /// <summary>The top of a slot: 200, 271, 341, 412, 482 at 1080 (pitch 70.5).</summary>
        public static int SlotTop(int slot, int screenH)
        {
            return Promote.Scale(SlotTop0 + (SlotPitch2 * slot + 1) / 2, RefH, screenH);
        }

        /// <summary>The portrait's three strengths at a slot, in band coordinates:
        /// the top line, the bottom line 65 px below it, and the right edge.
        /// A line may sit +-2 px off; more than that and it belongs to the row
        /// above, whose bottom line is 5-6 px higher than this slot's top.</summary>
        public static void Frame(byte[] band, int bw, int bh, int topInBand,
                                 out int top, out int bottom, out int side)
        {
            top = Strongest(band, bw, bh, topInBand);
            bottom = Strongest(band, bw, bh, topInBand + PortraitBottomDy);
            side = SideEdge(band, bw, bh, topInBand + SideDy0, topInBand + SideDy1);
        }

        private static int Strongest(byte[] band, int bw, int bh, int y)
        {
            int best = 0;
            for (int dy = -TopWindow; dy <= TopWindow; dy++)
            {
                int v = PartyPanel.EdgeAt(band, bw, bh, y + dy, PortraitX0, PortraitX1);
                if (v > best) best = v;
            }
            return best;
        }

        /// <summary>Where the panel's frames really are: how far BELOW the
        /// measured row the whole stack sits, 0..SearchDown, with run set to
        /// how many slots from the top that offset explains.
        ///
        /// The offset is one for the WHOLE panel, never one per slot: a shift
        /// moves every row by the same amount, and asking each slot on its own
        /// would let a piece of window furniture three rows down invent a
        /// member. The MEASURED row keeps every tie, so a panel in its own
        /// place is read exactly as it was before this search existed - which
        /// is what keeps the truth table's thresholds measuring the same thing.
        /// Among shifted offsets that explain as much, the sharpest first top
        /// line wins, because the name box and the right-click go with the
        /// grid and the frame window either side of a line is only +-2 px.</summary>
        public static int LockDy(byte[] band, int bw, int bh, int screenH, out int run)
        {
            int down = Promote.Scale(SearchDown, RefH, screenH);

            int home = FramedRun(band, bw, bh, 0, screenH);
            int best = home;
            for (int dy = 1; dy <= down; dy++)
            {
                int n = FramedRun(band, bw, bh, dy, screenH);
                if (n > best) best = n;
            }
            run = best;
            if (best == home) return 0;

            int at = 0, sharp = -1;
            for (int dy = 1; dy <= down; dy++)
            {
                if (FramedRun(band, bw, bh, dy, screenH) != best) continue;
                int e = PartyPanel.EdgeAt(band, bw, bh, SlotTop(0, screenH) + dy - GrabY0,
                                          PortraitX0, PortraitX1);
                if (e > sharp) { sharp = e; at = dy; }
            }
            return at;
        }

        /// <summary>How many slots from the TOP are framed at one offset. The
        /// panel fills top-down with no gaps, so a LEADING run is what a panel
        /// looks like and a bright line on its own is not.</summary>
        private static int FramedRun(byte[] band, int bw, int bh, int dy, int screenH)
        {
            int n = 0;
            for (int k = 0; k < SlotCount; k++)
            {
                int top, bottom, side;
                Frame(band, bw, bh, SlotTop(k, screenH) + dy - GrabY0, out top, out bottom, out side);
                if (top < TopMin || bottom < BottomMin || side < SideMin) break;
                n++;
            }
            return n;
        }

        private static int SideEdge(byte[] band, int bw, int bh, int y0, int y1)
        {
            if (band == null || bw <= 0 || bh <= 0 || band.Length < bw * bh) return 0;
            int a = y0 < 0 ? 0 : y0;
            int b = y1 > bh ? bh : y1;
            if (b <= a) return 0;

            int best = 0;
            for (int x = SideX0; x <= SideX1 && x + 1 < bw; x++)
            {
                int sum = 0;
                for (int y = a; y < b; y++)
                {
                    int d = band[y * bw + x] - band[y * bw + x + 1];
                    sum += d < 0 ? -d : d;
                }
                if (sum > best) best = sum;
            }
            return best;
        }

        /// <summary>The rectangle to read a name out of, given the name box cut
        /// from the grab (bandX, bandY are where that box sits on the screen).
        /// False when no run starts at x 96..102 - a run that starts at the
        /// box's own first column came in from the left and is not a name.
        /// The rectangle keeps the box's left edge and pads 14 px to the right,
        /// which is the geometry the reader was measured with.</summary>
        public static bool NameRect(byte[] band, int bw, int bh, int bandX, int bandY,
                                    out int x, out int y, out int w, out int h)
        {
            x = 0; y = 0; w = 0; h = 0;
            List<int[]> runs = Promote.TextRuns(band, bw, bh, NameMinRun);
            for (int i = 0; i < runs.Count; i++)
            {
                int start = bandX + runs[i][0];
                if (start < NameStartMin || start > NameStartMax) continue;
                x = bandX;
                y = bandY;
                h = bh;
                w = bandX + runs[i][1] + NamePadRight - bandX + 1;
                return true;
            }
            return false;
        }

        /// <summary>The panel, in one grab. readNames false is the cheap watch:
        /// it finds the rows but reads no name, which costs nothing and still
        /// notices a party emptying. Never throws - this runs on the watcher
        /// thread - and holds no lock.</summary>
        public static RowsReading Read(IScreenText eyes, int screenW, int screenH, bool readNames, DateTime now)
        {
            RowsReading r = new RowsReading();
            r.At = now;
            try
            {
                if (eyes == null) return Cannot(r, "глаз нет");

                string blind = eyes.Blind;
                if (!string.IsNullOrEmpty(blind)) return Cannot(r, blind);

                string why;
                if (!Supported(screenW, screenH, out why)) return Cannot(r, why);

                int gw, gh;
                string note;
                byte[] band = eyes.Grab(GrabX0, GrabY0, GrabW, GrabH, out gw, out gh, out note);
                if (band == null)
                    return Cannot(r, note != null && note.Length > 0 ? note : "экран не снялся");
                if (PartyPanel.IsBlank(band, gw, gh))
                    return Cannot(r, "кадр чёрный - игра в эксклюзивном полноэкранном режиме");

                // Where the stack starts on THIS frame. The trial's own UI
                // pushes the panel down, and a fixed grid answers None - "a
                // readable panel with nobody on it" - at 3 px out, so the
                // watch never arms where the owner actually works.
                int run;
                int dy = LockDy(band, gw, gh, screenH, out run);
                r.LockedDy = dy;

                List<PartyRow> members = new List<PartyRow>();
                bool allNamed = true;
                for (int k = 0; k < SlotCount; k++)
                {
                    PartyRow row = Slot(eyes, band, gw, gh, k, screenW, screenH, readNames, dy);
                    if (!row.Member) continue;
                    members.Add(row);
                    if (row.Name == null) allNamed = false;
                }

                r.Rows = members.ToArray();
                r.Members = members.Count;
                r.AllNamed = allNamed;
                r.Seen = members.Count > 0 ? RowsSeen.Rows : RowsSeen.None;
                r.Why = (members.Count > 0
                    ? "на панели " + members.Count + (allNamed ? ", все названы" : ", есть непрочитанные")
                    : "панель читается, участников нет")
                    + (dy != 0 ? "; панель ниже измеренной строки на " + dy + " px, по "
                                 + run + " рамкам" : "");
                return r;
            }
            catch (Exception ex)
            {
                return Cannot(r, "чтение панели сорвалось: " + ex.Message);
            }
        }

        private static RowsReading Cannot(RowsReading r, string why)
        {
            r.Seen = RowsSeen.CannotSee;
            r.Why = why == null || why.Length == 0 ? "панель не прочиталась" : why;
            r.Rows = new PartyRow[0];
            r.Members = 0;
            r.AllNamed = false;
            return r;
        }

        // dy is the offset LockDy settled on: the name box and the portrait's
        // centre go with the grid, or a panel read half a row low would be
        // right-clicked half a row high.
        private static PartyRow Slot(IScreenText eyes, byte[] band, int bw, int bh,
                                     int slot, int screenW, int screenH, bool readNames, int dy)
        {
            PartyRow row = new PartyRow();
            row.Slot = slot;
            row.Note = "";

            int slotTop = SlotTop(slot, screenH) + dy;
            row.ClickX = Promote.Scale(PortraitCx, RefW, screenW);
            row.ClickY = slotTop + Promote.Scale(PortraitDy, RefH, screenH);

            Frame(band, bw, bh, slotTop - GrabY0, out row.Top, out row.Bottom, out row.Side);
            row.Framed = row.Top >= TopMin && row.Bottom >= BottomMin && row.Side >= SideMin;

            int boxY = slotTop + NameDy;
            byte[] box = Cut(band, bw, bh, NameX - GrabX0, boxY - GrabY0, NameBandW, NameH);
            row.NameRun = NameRect(box, NameBandW, NameH, NameX, boxY,
                                   out row.NameX, out row.NameY, out row.NameW, out row.NameH);

            if (row.NameRun && readNames)
            {
                string note;
                string read = eyes.ReadLine(row.NameX, row.NameY, row.NameW, row.NameH, out note);
                row.Note = Redact(note);
                if (read != null)
                {
                    string name = read.Trim();
                    if (InviteNotice.LooksLikeAName(name)) row.Name = name;
                    else row.Note = "прочитано, но это не ник (" + name.Length + " симв.)";
                }
            }

            // A framed portrait is a member even when nobody can name him (a
            // greyed row). A name is a member only with the frame's top line
            // under it, and - when names are being read - only if it really
            // read: a menu caption and the overlay's own strip both put a run
            // in that column. A doubtful row can delay a handover, never start
            // one, so the doubt always counts as one more member.
            row.Member = row.Framed
                || (row.NameRun && row.Top >= TopMin && (!readNames || row.Name != null));
            return row;
        }

        /// <summary>The reader's own note, with every quoted run replaced by
        /// its length. A refusal note from GameEyes.ReadLine is the reason
        /// plus ' (прочитано "&lt;text&gt;")', and that text is the row it was
        /// pointed at - a real player's name, on its way into the journal and
        /// into anything that quotes the journal. The reason is what the note
        /// is for; the characters are counted instead, the way the "not a
        /// nick" branch above already counts them.</summary>
        private static string Redact(string note)
        {
            if (string.IsNullOrEmpty(note)) return "";
            if (note.IndexOf('"') < 0) return note;

            StringBuilder clean = new StringBuilder(note.Length);
            int i = 0;
            while (i < note.Length)
            {
                if (note[i] != '"') { clean.Append(note[i]); i++; continue; }
                int end = note.IndexOf('"', i + 1);
                int stop = end < 0 ? note.Length : end;      // an unclosed quote: to the end
                clean.Append("<").Append(stop - i - 1).Append(" симв.>");
                i = end < 0 ? note.Length : end + 1;
            }
            return clean.ToString();
        }

        private static byte[] Cut(byte[] src, int sw, int sh, int x, int y, int w, int h)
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
}
