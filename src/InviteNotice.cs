// InviteNotice.cs - who is inviting us, read off the notice itself.
//
// When somebody invites the owner to their party the game puts a plate at the
// right edge of the screen: "<Account#1234>  SENT A PARTY INVITE", the
// inviter's character on the next line, ACCEPT and DECLINE under it. Accepting
// would put the owner in THEIR party, so the answer is to invite them into
// ours - and the game has a chat command for that. So nothing is clicked here
// at all: the plate is found by its caption, the character's name is read,
// and the caller types "/invite <name>" through the ordinary chat queue.
//
// This replaces the click sequence in InviteBack (open the social panel,
// right-click the row, INVITE TO PARTY, DECLINE), which was measured broken in
// four separate ways and needed a calibration nobody could keep stable.
//
// Measured on the owner's frame
// poe-craft\ocr-handoff\frames\social-panel-friends-tab-and-invite-notice-1919x1079.png.
// The plate is anchored to the right edge, so its x is fixed; notices stack,
// so its y is not, and the caption is hunted down the whole band.

using System;
using System.Collections.Generic;

namespace PoeChatMacro
{
    internal static class InviteNotice
    {
        public const string Caption = "SENT A PARTY INVITE";

        // The band the plate can be in.
        public const int BandX0 = 1530;
        public const int BandX1 = 1919;
        public const int ScanY0 = 300;
        public const int ScanY1 = 800;

        public const int RowH = 25;

        // ---- the text decides, not the brightness -------------------------
        //
        // Measured on two 1920x1080 screenshots of the SAME plate: on the
        // owner's screen the caption is one run of ink 126 px wide peaking at
        // 107, and on another player's screen the very same caption peaks at
        // 76-84 and, at the absolute threshold Promote.Ink (70), falls apart
        // into runs of 26, 1, 1, 4 and 57 px. The old code only handed a row
        // to the reader when it held one continuous run 126 px wide, so on his
        // screen the plate was rejected without ever being read - his journal
        // has no invite line in the whole life of 1.19.0.
        //
        // So the ink is now a HINT for WHERE the lines are and nothing else.
        // Each candidate strip is READ, and the caption is looked for in what
        // came back.
        //
        // The match is a bounded edit distance: at most MaxEdits insertions,
        // deletions or substitutions between the caption and the best-matching
        // stretch of the line. One bad glyph out of nineteen is an ordinary
        // reading of this plate, not a different plate. It is bounded at 2
        // because the nearest OTHER caption in this band, "SENT A TRADE
        // REQUEST", is far further away than that (the test prints the
        // number), so there is a wide gap to spend the tolerance in.
        public const int MaxEdits = 2;

        // How many strips of the band are read per poll, and the reason there
        // is a cap at all. MEASURED on this machine, 2026-12-25, against the
        // owner's own frames:
        //
        //   one ReadLine of a 389x25 strip   20 - 272 ms, and it is the TEXT
        //                                    in the strip that decides: 46 ms
        //                                    mean over 40 mostly-empty strips,
        //                                    272 ms for the plate's own line,
        //                                    which carries the account AND the
        //                                    caption;
        //   the ink hint offers              up to 11 rows when the chat is
        //                                    open across the band;
        //   one whole Find, end to end       308 - 493 ms with this cap, and
        //                                    324 ms on the faint frame whose
        //                                    plate the old code never found.
        //
        // So the band is read from the BOTTOM up, where the newest notice is,
        // and the reading stops after this many strips. Even so a poll is up
        // to half a second of reading: a second between polls is the floor,
        // not a number with room under it (InviteBack.InviteBackEverySeconds).
        public const int MaxReads = 6;

        // The character's name: 40 px under the caption's centre, starting
        // right of the little status icon, which ends at x 1566.
        public const int NameBelow = 40;
        public const int NameX0 = 1574;
        public const int NamePadLeft = 4;

        public const int MinNameLen = 3;
        public const int MaxNameLen = 23;

        // How long one name is left alone after it was invited back: the plate
        // stays up for a while, and inviting the same player every second is
        // how a buyer gets annoyed.
        public const double RepeatSeconds = 120.0;

        // The centres of the text lines in a band: runs of rows that hold ink,
        // tall enough to be glyphs and not so tall as to be a picture.
        public static List<int> TextRows(byte[] band, int bw, int bh)
        {
            List<int> rows = new List<int>();
            if (band == null || bw <= 0 || bh <= 0 || band.Length < bw * bh) return rows;

            int start = -1;
            for (int y = 0; y <= bh; y++)
            {
                int ink = 0;
                if (y < bh)
                {
                    int o = y * bw;
                    for (int x = 0; x < bw; x++) if (band[o + x] > Promote.Ink) ink++;
                }
                bool text = ink >= 4;
                if (text && start < 0) start = y;
                if (!text && start >= 0)
                {
                    int height = y - start;
                    if (height >= 6 && height <= 20) rows.Add(start + height / 2);
                    start = -1;
                }
            }
            return rows;
        }

        // Where to try a reading, the LOWEST first: the newest notice is the
        // lowest one. The ink hint comes first, and when it finds nothing -
        // which is what a screen dimmer still than the one measured would do
        // to it - the bottom of the band is covered by fixed overlapping
        // strips instead, so a faint plate is read rather than refused
        // without a reading.
        public static List<int> CandidateRows(byte[] band, int bw, int bh, int rowH)
        {
            List<int> rows = TextRows(band, bw, bh);
            if (rows.Count > 0) { rows.Reverse(); return rows; }
            if (rowH <= 1 || bh < rowH) return rows;
            int half = rowH / 2;
            if (half < 1) half = 1;
            for (int y = bh - half - 1; y > half; y -= half) rows.Add(y);
            return rows;
        }

        // Upper case, and every stretch of anything that is not a letter or a
        // digit collapses to one space: the caption is drawn in small caps and
        // the reader is free to disagree about the spacing around them.
        public static string Normalise(string s)
        {
            if (s == null) return "";
            System.Text.StringBuilder b = new System.Text.StringBuilder();
            bool gap = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsLetterOrDigit(c))
                {
                    if (gap && b.Length > 0) b.Append(' ');
                    gap = false;
                    b.Append(char.ToUpperInvariant(c));
                }
                else gap = true;
            }
            return b.ToString();
        }

        // The fewest edits between pattern and ANY stretch of text: the usual
        // edit-distance table with a free start and a free end in text, so
        // whatever the reader puts before or after the caption - the inviter's
        // account sits right in front of it - costs nothing.
        public static int Edits(string pattern, string text)
        {
            if (pattern == null || text == null) return int.MaxValue;
            int n = pattern.Length, m = text.Length;
            if (n == 0) return 0;
            int[] prev = new int[m + 1];
            int[] cur = new int[m + 1];
            for (int j = 0; j <= m; j++) prev[j] = 0;          // a free start
            for (int i = 1; i <= n; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= m; j++)
                {
                    int cost = pattern[i - 1] == text[j - 1] ? 0 : 1;
                    int best = prev[j - 1] + cost;
                    if (prev[j] + 1 < best) best = prev[j] + 1;
                    if (cur[j - 1] + 1 < best) best = cur[j - 1] + 1;
                    cur[j] = best;
                }
                int[] swap = prev; prev = cur; cur = swap;
            }
            int min = int.MaxValue;
            for (int j = 0; j <= m; j++) if (prev[j] < min) min = prev[j];   // a free end
            return min;
        }

        // Does this reading say somebody invited us to their party?
        public static bool SaysInvite(string line)
        {
            if (string.IsNullOrEmpty(line)) return false;
            return Edits(Caption, Normalise(line)) <= MaxEdits;
        }

        // "Testy_Buyer Level 95, Acolyte" -> "Testy_Buyer".
        public static string FirstWord(string read)
        {
            if (read == null) return null;
            string t = read.Trim();
            int at = t.IndexOf(' ');
            return at > 0 ? t.Substring(0, at) : t;
        }

        // A character's name as the game would accept it after "/invite ".
        public static bool LooksLikeAName(string s)
        {
            if (s == null) return false;
            string t = s.Trim();
            if (t.Length < MinNameLen || t.Length > MaxNameLen) return false;
            for (int i = 0; i < t.Length; i++)
                if (!char.IsLetterOrDigit(t[i]) && t[i] != '_') return false;
            return true;
        }

        // May this name be invited back now? Pure: the caller keeps the map.
        public static bool MayRepeat(Dictionary<string, DateTime> seen, string name, DateTime now)
        {
            if (seen == null || name == null) return true;
            DateTime at;
            if (!seen.TryGetValue(name.ToLowerInvariant(), out at)) return true;
            double since = (now - at).TotalSeconds;
            return since < 0 || since >= RepeatSeconds;
        }

        // The inviter's character name, or null. account gets the account from
        // the plate's first line when it could be read, for the journal.
        //
        // The caption's line and the account in front of it are ONE reading:
        // the strip is the whole width of the band, so the account comes out
        // of the same ReadLine that finds the caption and costs nothing extra.
        public static string Find(IScreenText eyes, int screenW, int screenH,
                                  out string account, Action<string> log)
        {
            account = "";
            if (eyes == null || !string.IsNullOrEmpty(eyes.Blind)) return null;

            int x0 = Promote.Scale(BandX0, Promote.RefW, screenW);
            int x1 = Promote.Scale(BandX1, Promote.RefW, screenW);
            int y0 = Promote.Scale(ScanY0, Promote.RefH, screenH);
            int y1 = Promote.Scale(ScanY1, Promote.RefH, screenH);
            int rowH = Promote.Scale(RowH, Promote.RefH, screenH);
            int pad = Promote.Scale(Promote.Pad, Promote.RefW, screenW);
            if (x1 >= screenW) x1 = screenW - 1;
            int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
            if (bw <= 0 || bh <= 0 || rowH <= 0) return null;

            int gw, gh;
            string note;
            byte[] band = eyes.Grab(x0, y0, bw, bh, out gw, out gh, out note);
            if (band == null) return null;

            List<int> rows = CandidateRows(band, gw, gh, rowH);
            int read = 0;
            for (int i = 0; i < rows.Count && read < MaxReads; i++)
            {
                int top = rows[i] - rowH / 2;
                if (top < 0 || top + rowH > gh) continue;
                read++;

                // Read EVEN WHEN the reader refuses. Measured on another
                // player's real frame: his caption came back as "SENT A
                // PARTYINVITE" - one missing space - and was then thrown away
                // as "low confidence", so the plate was never found however
                // generous the matching here was. Six of that frame's ten
                // rows were refused the same way on plainly correct readings.
                // The phrase is known in advance and MaxEdits below is the
                // confidence test; the NAME, which is acted on as typed, is
                // still read the strict way in ReadName.
                string line = eyes.ReadLineEvenIfUnsure(x0, y0 + top, gw, rowH, out note);
                if (line == null || !SaysInvite(line)) continue;

                if (log != null) log("\"" + Caption + "\" на y=" + (y0 + rows[i])
                                     + " (прочитано: \"" + line.Trim() + "\")");
                account = TakeAccount(line);
                return ReadName(eyes, y0 + rows[i], screenW, screenH, rowH, pad, log);
            }
            if (log != null && read > 0)
                log("в полосе прочитано строк: " + read + " из " + rows.Count + ", приглашения нет");
            return null;
        }

        // "<icon noise> Name#1234" -> "Name#1234": the last token with a hash.
        public static string TakeAccount(string read)
        {
            if (read == null) return "";
            string[] parts = read.Trim().Split(' ');
            for (int i = parts.Length - 1; i >= 0; i--)
                if (parts[i].IndexOf('#') > 0) return parts[i];
            return "";
        }

        private static string ReadName(IScreenText eyes, int captionY, int screenW, int screenH,
                                       int rowH, int pad, Action<string> log)
        {
            int nx0 = Promote.Scale(NameX0, Promote.RefW, screenW);
            int top = captionY + Promote.Scale(NameBelow, Promote.RefH, screenH) - rowH / 2;
            int nw = screenW - nx0;
            if (nw <= 0 || top < 0) return null;

            int gw, gh;
            string note = "";
            string name = null;
            bool tried = false;

            // The ink is a hint here too. On a bright screen the name is the
            // LEFTMOST run and a box around it alone reads best, because the
            // reader is given the name and nothing else.
            byte[] strip = eyes.Grab(nx0, top, nw, rowH, out gw, out gh, out note);
            if (strip != null)
            {
                List<int[]> runs = Promote.TextRuns(strip, gw, gh, Promote.Scale(20, Promote.RefW, screenW));
                int best = -1;
                for (int r = 0; r < runs.Count; r++)
                    if (best < 0 || runs[r][0] < runs[best][0]) best = r;
                if (best >= 0)
                {
                    int left = Promote.Scale(NamePadLeft, Promote.RefW, screenW);
                    int x = nx0 + runs[best][0] - left;
                    int w = runs[best][1] - runs[best][0] + 1 + left + pad;
                    name = eyes.ReadLine(x, top, w, rowH, out note);
                    tried = name != null;
                }
            }

            // No run at all, or the reading was refused: read the WHOLE strip
            // and take the first word. The name is anchored at the left edge
            // of the line and "Level 95, ..." follows it, so the first word is
            // the name whatever the ink did. This is the faint screen's path.
            //
            // It is only taken when the run path gave back NOTHING. A reading
            // that came back and does not look like a name is a refusal on
            // purpose: taking the first word of "two words" would type
            // /invite two, and a wrong /invite is worse than none.
            if (!tried)
            {
                string wide = eyes.ReadLine(nx0, top, nw, rowH, out note);
                name = FirstWord(wide);
            }

            if (name == null)
            {
                if (log != null) log("нашёл приглашение, но ник не читается: "
                                     + GameEyes.Short(Promote.Head(note)));
                return null;
            }
            name = name.Trim();
            if (!LooksLikeAName(name))
            {
                if (log != null) log("нашёл приглашение, но прочитанное не похоже на ник ("
                                     + name.Length + " симв.)");
                return null;
            }
            return name;
        }
    }
}
