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

        // The caption's own ink is 126 px wide; a run much narrower or wider
        // is some other text in the band (the quest tracker lives there too)
        // and is not worth a reading.
        public const int CaptionW = 126;
        public const int CaptionSlack = 22;

        public const int RowH = 25;
        public const int MaxRows = 16;

        // The character's name: 40 px under the caption's centre, starting
        // right of the little status icon, which ends at x 1566.
        public const int NameBelow = 40;
        public const int NameX0 = 1574;
        public const int NamePadLeft = 4;

        public const int MinNameLen = 3;
        public const int MaxNameLen = 23;

        // How long one name is left alone after it was invited back: the plate
        // stays up for a while, and inviting the same player every four
        // seconds is how a buyer gets annoyed.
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
            int wantW = Promote.Scale(CaptionW, Promote.RefW, screenW);
            int slack = Promote.Scale(CaptionSlack, Promote.RefW, screenW);
            if (x1 >= screenW) x1 = screenW - 1;
            int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
            if (bw <= 0 || bh <= 0) return null;

            int gw, gh;
            string note;
            byte[] band = eyes.Grab(x0, y0, bw, bh, out gw, out gh, out note);
            if (band == null) return null;

            List<int> rows = TextRows(band, gw, gh);
            int looked = 0;
            // The newest notice is the lowest one: bottom up.
            for (int i = rows.Count - 1; i >= 0 && looked < MaxRows; i--, looked++)
            {
                int top = rows[i] - rowH / 2;
                if (top < 0 || top + rowH > gh) continue;
                byte[] strip = new byte[gw * rowH];
                Array.Copy(band, top * gw, strip, 0, gw * rowH);

                List<int[]> runs = Promote.TextRuns(strip, gw, rowH, wantW - slack);
                for (int r = 0; r < runs.Count; r++)
                {
                    int rw = runs[r][1] - runs[r][0] + 1;
                    if (rw < wantW - slack || rw > wantW + slack) continue;

                    int cx = x0 + runs[r][0] - pad;
                    int cw = rw + 2 * pad;
                    if (cx + cw > screenW) cw = screenW - cx;
                    int cy = y0 + top;
                    if (!eyes.Confirm(cx, cy, cw, rowH, Caption, out note)) continue;

                    if (log != null) log("\"" + Caption + "\" на y=" + (y0 + rows[i]));

                    // The account is whatever sits left of the caption.
                    // Its box is built from its own ink too: the whole strip
                    // up to the caption also holds the status icon, and with
                    // the icon in the picture the reading is refused.
                    int left = -1;
                    for (int k = 0; k < runs.Count; k++)
                        if (runs[k][1] < runs[r][0] && (left < 0 || runs[k][1] > runs[left][1])) left = k;
                    if (left >= 0)
                    {
                        // half a pad on the left: the icon ends 10 px before it
                        int ax = x0 + runs[left][0] - pad / 2;
                        int aw = runs[left][1] - runs[left][0] + 1 + pad / 2 + pad;
                        if (ax + aw > x0 + runs[r][0]) aw = x0 + runs[r][0] - ax;
                        string a = eyes.ReadLine(ax, cy, aw, rowH, out note);
                        if (a != null) account = TakeAccount(a);
                    }

                    return ReadName(eyes, y0 + rows[i], screenW, screenH, rowH, pad, log);
                }
            }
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
            if (nw <= 0) return null;

            int gw, gh;
            string note;
            byte[] strip = eyes.Grab(nx0, top, nw, rowH, out gw, out gh, out note);
            if (strip == null) return null;

            // The name is the LEFTMOST run; "Level 95, ..." follows it.
            List<int[]> runs = Promote.TextRuns(strip, gw, gh, Promote.Scale(20, Promote.RefW, screenW));
            int best = -1;
            for (int r = 0; r < runs.Count; r++)
                if (best < 0 || runs[r][0] < runs[best][0]) best = r;
            if (best < 0) { if (log != null) log("под надписью нет строки с ником"); return null; }

            int left = Promote.Scale(NamePadLeft, Promote.RefW, screenW);
            int x = nx0 + runs[best][0] - left;
            int w = runs[best][1] - runs[best][0] + 1 + left + pad;
            string name = eyes.ReadLine(x, top, w, rowH, out note);
            if (name == null)
            {
                if (log != null) log("ник не прочитался: " + GameEyes.Short(Promote.Head(note)));
                return null;
            }
            name = name.Trim();
            if (!LooksLikeAName(name))
            {
                if (log != null) log("прочитанное не похоже на ник (" + name.Length + " симв.)");
                return null;
            }
            return name;
        }
    }
}
