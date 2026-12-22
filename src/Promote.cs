// Promote.cs - handing the party over to the runner, by reading first.
//
// The business: the owner recruits four buyers, invites the runner as the
// fifth, makes the runner the party leader, says so in chat and leaves. This
// file decides WHERE to click, and it is written so that the one thing that
// must never happen cannot: KICK FROM PARTY sits 45 pixels below PROMOTE TO
// LEADER on the same plate, so a click from position alone would eventually
// throw a paying customer out of the party.
//
// Nothing here clicks. Aim() returns a point or a reason, and returns a point
// only when two independent readings agree: the caption on the plate says
// exactly PROMOTE TO LEADER, twice in a row, and the name in the menu's header
// is the runner the owner named.
//
// Geometry measured on two of the owner's own 1920x1080 frames: the handoff
// frame in poe-craft\ocr-handoff\frames, and the social-panel frame he sent on
// 2026-12-22. They disagree, and the disagreement is the whole reason this
// file looks the way it does - see "the plate is not a fixed size" below.

using System;
using System.Collections.Generic;

namespace PoeChatMacro
{
    // What Aim decided, in one place so the caller does not reconstruct it.
    internal sealed class PromoteAim
    {
        public bool Found;
        public int ClickX;
        public int ClickY;
        public int CentreY;        // the caption's centre, as found
        public int Dy;             // its offset below the right-click point
        public int BoxX;           // the rectangle the caption was read in
        public int BoxW;
        public string Who = "";    // the name read in the menu header
        public string Reason = "";
        public int Looks;          // how many rectangles were read getting here
    }

    internal static class Promote
    {
        // Fixed English strings in every client language, with no count or
        // name inside them.
        public const string LeaderCaption = "PROMOTE TO LEADER";
        public const string KickCaption = "KICK FROM PARTY";

        public const int RefW = 1920;
        public const int RefH = 1080;

        // ---- the plate is not a fixed size --------------------------------
        //
        // Measured on the two frames: the entries are CENTRED on the plate,
        // and the plate is as wide as its widest content - which includes the
        // member's display name in the header. One frame's plate is 218 px
        // wide, the other's 242, and the captions sit at different x in each.
        // A box of a fixed width anchored at a fixed offset therefore cuts the
        // caption on one of the two, and a cut caption is a refusal: the
        // handover would simply never find its button.
        //
        // So the box is built around the CAPTION's own ink instead. In a band
        // across the row, the columns holding ink are grouped into runs with
        // letter-sized gaps; the longest run is the caption, and the box is
        // that run plus a margin. Measured: this finds PROMOTE TO LEADER 169 px
        // wide on BOTH frames, and every other entry to within a pixel.
        public const int Ink = 70;          // a glyph against the plate's 16-27
        public const int LetterGap = 10;    // letters are 2-3 px apart; the gap
                                            // to the plate's chrome is 13 or more
        public const int Pad = 14;          // >= the 12 px of background the
                                            // reader's README asks for
        public const int MinRun = 60;       // shorter than any caption we hunt
        public const int MaxRuns = 3;       // the longest few runs are tried

        public const int ButtonH = 23;
        public const int ButtonHalf = 11;
        public const int RowPitch = 45;     // PROMOTE 335 / KICK 380, and
                                            // 539 / 584 on the other frame

        // WHO this menu belongs to is read from the header's SECOND line, the
        // account in brackets - not from the display name above it.
        //
        // Measured, and the reason is structural: the plate is as wide as its
        // widest content, and on both frames the widest content IS the display
        // name, so the name never has the 12 px of clean background to its
        // right that the reader needs. Every box tried around it on the social
        // frame was refused (confidence 0.36 to 0.59). The account line is
        // shorter, so it keeps its margin, and it reads at 0.99 and 0.91 on
        // the two frames. It is also the better key: display names change,
        // accounts do not.
        //
        // 52 px above the first caption's centre on one frame, 51.5 on the
        // other, so a 26 px box centred 52 above holds it on both.
        public const int AccountAbove = 52;
        public const int AccountH = 26;

        // ---- where the menu opens relative to the right-click -------------
        //
        // NOT measured: neither frame records where the cursor was. The menu
        // is anchored at the cursor, so this is a constant nobody has written
        // down. Aim tries a bounded set of vertical offsets and keeps the one
        // that CONFIRMS, which is safe: on the owner's frames the reader
        // accepted each caption on its own button and accepted a wrong caption
        // 0 times out of 90 and 0 out of 42. A wrong offset can only produce a
        // refusal, never a click in the wrong place. The answer is remembered
        // and tried first.
        //
        // Only the vertical offset is searched. The horizontal position comes
        // from the caption's own ink, which is why the band below is wide.
        public const int GuessDy = 95;
        public const int DyStep = 5;        // half the box's vertical slack
        public const int DySpread = 35;     // 60..130 around the guess
        public const int BandLeft = 80;     // the band searched for the caption
        public const int BandRight = 460;

        public const int Unknown = int.MinValue;
        public const double EverySeconds = 8.0;

        // ---- the notices, measured on his two frames -----------------------
        //
        // The game stacks party notices upward from a fixed bottom line. They
        // are NOT read by position: the same band carries the quest tracker
        // and, on both frames, an NPC's name drawn straight over the notices.
        // Every line in the band is read and the sentence is looked for, so
        // whatever else is there simply does not match.
        public const int NoticeBottomY = 796;
        public const int NoticePitch = 27;
        public const int NoticeLines = 8;
        public const int NoticeX0 = 1330;
        public const int NoticeX1 = 1889;   // the dismiss cross starts at 1894
        public const int NoticeH = 25;
        public const string LeaderSentence = "has become a leader of your party";

        // ---- the gate ------------------------------------------------------
        public static bool MayRun(bool on, bool haveRunner, bool eyesOk, bool foreground,
                                  bool partyReady, DateTime now, DateTime lastTry,
                                  double everySeconds)
        {
            if (!on) return false;            // he has not asked for this
            if (!haveRunner) return false;    // nobody to hand the party to
            if (!eyesOk) return false;        // cannot read: must not click
            if (!foreground) return false;    // he is reading Telegram, not playing
            if (!partyReady) return false;    // the runner is not in the party yet

            if (everySeconds <= 0) return true;
            double since = (now - lastTry).TotalSeconds;
            if (since < 0) return true;       // the clock went backwards
            return since >= everySeconds;
        }

        public static int Scale(int value, int refSpan, int span)
        {
            if (refSpan <= 0 || span <= 0) return value;
            return (int)Math.Round((double)value * span / refSpan);
        }

        // ---- finding the text in a band -------------------------------------
        //
        // Pure, and the piece everything else rests on, so it is a function
        // over an array that a test can build by hand or load from a frame.
        // Returns the longest few runs of ink, longest first, in band
        // coordinates.
        public static List<int[]> TextRuns(byte[] band, int bw, int bh, int minRun)
        {
            List<int[]> picked = new List<int[]>();
            if (band == null || bw <= 0 || bh <= 0 || band.Length < bw * bh) return picked;

            int mid = bh / 2;
            int y0 = mid - 6, y1 = mid + 6;
            if (y0 < 0) y0 = 0;
            if (y1 > bh - 1) y1 = bh - 1;

            List<int[]> all = new List<int[]>();
            int start = -1, last = -1;
            for (int x = 0; x < bw; x++)
            {
                bool ink = false;
                for (int y = y0; y <= y1 && !ink; y++)
                    if (band[y * bw + x] > Ink) ink = true;
                if (!ink) continue;

                if (start < 0) { start = x; last = x; }
                else if (x - last <= LetterGap) { last = x; }
                else { all.Add(new int[] { start, last }); start = x; last = x; }
            }
            if (start >= 0) all.Add(new int[] { start, last });

            all.Sort(delegate(int[] a, int[] b) { return (b[1] - b[0]) - (a[1] - a[0]); });
            for (int i = 0; i < all.Count && picked.Count < MaxRuns; i++)
                if (all[i][1] - all[i][0] + 1 >= minRun) picked.Add(all[i]);
            return picked;
        }

        // The offsets to try, best guess first and then outwards.
        public static List<int> Offsets(int screenH, int knownDy)
        {
            List<int> dys = new List<int>();
            if (knownDy != Unknown) dys.Add(knownDy);
            Add(dys, Scale(GuessDy, RefH, screenH));
            for (int step = DyStep; step <= DySpread; step += DyStep)
            {
                Add(dys, Scale(GuessDy - step, RefH, screenH));
                Add(dys, Scale(GuessDy + step, RefH, screenH));
            }
            return dys;
        }

        private static void Add(List<int> xs, int v) { if (!xs.Contains(v)) xs.Add(v); }

        // ---- the decision ----------------------------------------------------
        //
        // Pure over IScreenText: give it eyes that read a saved frame and it
        // decides exactly as it would against the live screen. That is what
        // makes "never clicks on a refusal" a thing a test can prove.
        public static PromoteAim Aim(IScreenText eyes, int cursorX, int cursorY,
                                     int screenW, int screenH, int knownDy,
                                     string runner, Action<string> log)
        {
            PromoteAim aim = new PromoteAim();

            if (eyes == null) { aim.Reason = "глаз нет"; return aim; }
            string blind = eyes.Blind;
            if (!string.IsNullOrEmpty(blind)) { aim.Reason = blind; return aim; }
            if (string.IsNullOrEmpty(runner) || runner.Trim().Length == 0)
            {
                aim.Reason = "не указан аккаунт бегуна";
                return aim;
            }

            string want = runner.Trim();
            int boxH = Scale(ButtonH, RefH, screenH);
            int half = Scale(ButtonHalf, RefH, screenH);
            int pad = Scale(Pad, RefW, screenW);
            int minRun = Scale(MinRun, RefW, screenW);
            int bandX = cursorX - Scale(BandLeft, RefW, screenW);
            int bandW = Scale(BandLeft + BandRight, RefW, screenW);
            if (bandX < 0) { bandW += bandX; bandX = 0; }

            List<int> dys = Offsets(screenH, knownDy);
            List<string> reasons = new List<string>();

            for (int i = 0; i < dys.Count; i++)
            {
                int centreY = cursorY + dys[i];
                int top = centreY - half;

                int gw, gh;
                string grabNote;
                byte[] band = eyes.Grab(bandX, top, bandW, boxH, out gw, out gh, out grabNote);
                if (band == null) { Remember(reasons, grabNote); continue; }

                List<int[]> runs = TextRuns(band, gw, gh, minRun);
                if (runs.Count == 0) { Remember(reasons, "в полосе нет текста"); continue; }

                for (int r = 0; r < runs.Count; r++)
                {
                    int x = bandX + runs[r][0] - pad;
                    int w = runs[r][1] - runs[r][0] + 1 + 2 * pad;
                    if (x < 0) { w += x; x = 0; }

                    string note;
                    aim.Looks++;
                    if (!eyes.Confirm(x, top, w, boxH, LeaderCaption, out note))
                    {
                        Remember(reasons, note);
                        continue;
                    }

                    // The menu must have stopped moving: the same rectangle has
                    // to confirm a second time. A menu caught half-way through
                    // its animation reads once and then changes.
                    aim.Looks++;
                    string again;
                    if (!eyes.Confirm(x, top, w, boxH, LeaderCaption, out again))
                    {
                        aim.Reason = "меню ещё двигалось: второй кадр дал \"" + again + "\"";
                        return aim;
                    }

                    if (log != null)
                        log("\"" + LeaderCaption + "\" подтверждён дважды на x=" + x + " y=" + top
                            + " w=" + w + " h=" + boxH + " (сдвиг вниз " + dys[i]
                            + ", прочитано " + aim.Looks + ")");

                    // Whose menu this is.
                    string account = HeaderAccount(eyes, bandX, bandW, centreY,
                                                   screenW, screenH, pad, minRun);
                    aim.Looks++;
                    if (account == null)
                    {
                        aim.Reason = "не прочитал аккаунт в шапке меню";
                        return aim;
                    }
                    aim.Who = Bare(account);
                    if (!SameAccount(aim.Who, want))
                    {
                        aim.Reason = "в шапке меню \"" + aim.Who + "\", а передаём \"" + want + "\"";
                        return aim;
                    }

                    if (log != null)
                    {
                        string kickNote;
                        bool kick = KickBelow(eyes, bandX, bandW, centreY, screenW, screenH,
                                              pad, minRun, out kickNote);
                        aim.Looks++;
                        log("строкой ниже " + (kick ? "действительно \"" + KickCaption + "\""
                                                   : "НЕ \"" + KickCaption + "\": " + kickNote));
                    }

                    aim.Found = true;
                    aim.CentreY = centreY;
                    aim.Dy = dys[i];
                    aim.BoxX = x;
                    aim.BoxW = w;
                    aim.ClickX = x + w / 2;
                    aim.ClickY = centreY;
                    return aim;
                }
            }

            aim.Reason = "не нашёл \"" + LeaderCaption + "\" в меню: прочитано "
                       + aim.Looks + " прямоугольников, " + Sum(reasons);
            return aim;
        }

        // The account line in the menu's header, as read (brackets included),
        // or null when it cannot be read.
        public static string HeaderAccount(IScreenText eyes, int bandX, int bandW, int centreY,
                                           int screenW, int screenH, int pad, int minRun)
        {
            int h = Scale(AccountH, RefH, screenH);
            int top = centreY - Scale(AccountAbove, RefH, screenH) - h / 2;

            int gw, gh;
            string note;
            byte[] band = eyes.Grab(bandX, top, bandW, h, out gw, out gh, out note);
            if (band == null) return null;

            List<int[]> runs = TextRuns(band, gw, gh, minRun);
            for (int r = 0; r < runs.Count; r++)
            {
                int x = bandX + runs[r][0] - pad;
                int w = runs[r][1] - runs[r][0] + 1 + 2 * pad;
                if (x < 0) { w += x; x = 0; }
                string read = eyes.ReadLine(x, top, w, h, out note);
                if (read != null && read.Trim().Length > 0) return read.Trim();
            }
            return null;
        }

        // For the journal only: the entry below should be KICK FROM PARTY. It
        // decides nothing - the caption that gets clicked was read on its own -
        // but if this ever stops matching, the journal will have said so before
        // anybody has to guess why.
        public static bool KickBelow(IScreenText eyes, int bandX, int bandW, int centreY,
                                     int screenW, int screenH, int pad, int minRun,
                                     out string note)
        {
            note = "";
            int boxH = Scale(ButtonH, RefH, screenH);
            int top = centreY + Scale(RowPitch, RefH, screenH) - Scale(ButtonHalf, RefH, screenH);

            int gw, gh;
            byte[] band = eyes.Grab(bandX, top, bandW, boxH, out gw, out gh, out note);
            if (band == null) return false;

            List<int[]> runs = TextRuns(band, gw, gh, minRun);
            for (int r = 0; r < runs.Count; r++)
            {
                int x = bandX + runs[r][0] - pad;
                int w = runs[r][1] - runs[r][0] + 1 + 2 * pad;
                if (x < 0) { w += x; x = 0; }
                if (eyes.Confirm(x, top, w, boxH, KickCaption, out note)) return true;
            }
            if (note.Length == 0) note = "в полосе нет текста";
            return false;
        }

        // ---- did it work ------------------------------------------------------
        //
        // "<name> has become a leader of your party." The name is whatever the
        // runner is called, so the sentence is looked for inside the line, and
        // the first word is then checked against the runner.
        public static bool SaysLeader(string line, string runner)
        {
            if (line == null) return false;
            if (line.IndexOf(LeaderSentence, StringComparison.OrdinalIgnoreCase) < 0) return false;
            if (string.IsNullOrEmpty(runner) || runner.Trim().Length == 0) return true;

            string s = line.Trim();
            int at = s.IndexOf(' ');
            if (at <= 0) return false;
            return SameName(s.Substring(0, at), runner);
        }

        // How many lines in the stack say that somebody became the leader.
        //
        // The handover is confirmed by this number going UP across the click,
        // not by the name in the notice: the notice names the CHARACTER, while
        // the menu is matched on the ACCOUNT (see AccountAbove), and the two
        // cannot be compared. Counting also survives a stale notice from an
        // earlier handover - even one naming the same runner - still sitting
        // in the stack: it was there before the click, so it is not counted
        // as new. log receives each such line and may be null.
        public static int LeaderNotices(IScreenText eyes, int screenW, int screenH, Action<string> log)
        {
            if (eyes == null || !string.IsNullOrEmpty(eyes.Blind)) return 0;

            int x0 = Scale(NoticeX0, RefW, screenW);
            int x1 = Scale(NoticeX1, RefW, screenW);
            int h = Scale(NoticeH, RefH, screenH);
            int pad = Scale(Pad, RefW, screenW);
            int minRun = Scale(MinRun, RefW, screenW);
            int bw = x1 - x0 + 1;
            if (bw <= 0 || h <= 0) return 0;

            int found = 0;
            List<int> rows = NoticeRows(screenH);
            for (int i = 0; i < rows.Count; i++)
            {
                int top = rows[i] - h / 2;
                int gw, gh;
                string note;
                byte[] band = eyes.Grab(x0, top, bw, h, out gw, out gh, out note);
                if (band == null) continue;

                List<int[]> runs = TextRuns(band, gw, gh, minRun);
                for (int r = 0; r < runs.Count; r++)
                {
                    int x = x0 + runs[r][0] - pad;
                    int w = runs[r][1] - runs[r][0] + 1 + 2 * pad;
                    if (x < 0) { w += x; x = 0; }

                    string line = eyes.ReadLine(x, top, w, h, out note);
                    if (line == null || !SaysLeader(line, "")) continue;
                    found++;
                    if (log != null) log("y=" + rows[i] + ": \"" + line.Trim() + "\"");
                    break;      // one notice per row
                }
            }
            return found;
        }

        // The y of each notice line, the lowest first, since the newest notice
        // is at the bottom and the stack grows upward.
        public static List<int> NoticeRows(int screenH)
        {
            List<int> ys = new List<int>();
            int bottom = Scale(NoticeBottomY, RefH, screenH);
            int pitch = Scale(NoticePitch, RefH, screenH);
            for (int i = 0; i < NoticeLines; i++)
            {
                int y = bottom - i * pitch;
                if (y > 0) ys.Add(y);
            }
            return ys;
        }

        // Names come back in the game's own case, except that small caps are
        // returned upper case, so the comparison ignores case.
        public static bool SameName(string read, string want)
        {
            if (read == null || want == null) return false;
            return string.Equals(read.Trim(), want.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        // "(Hansken1#7674)" -> "Hansken1#7674".
        public static string Bare(string account)
        {
            if (account == null) return null;
            string s = account.Trim();
            if (s.StartsWith("(", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.EndsWith(")", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 1);
            return s.Trim();
        }

        // He may type the whole account, "Hansken1#7674", or just the part in
        // front of the hash, which is what the friends list shows him.
        public static bool SameAccount(string bare, string want)
        {
            if (bare == null || want == null) return false;
            if (SameName(bare, want)) return true;
            int hash = bare.IndexOf('#');
            return hash > 0 && SameName(bare.Substring(0, hash), want);
        }

        private static void Remember(List<string> reasons, string note)
        {
            string head = Head(note);
            if (head.Length == 0) return;
            for (int i = 0; i < reasons.Count; i++)
                if (reasons[i] == head) return;
            if (reasons.Count < 4) reasons.Add(head);
        }

        private static string Head(string note)
        {
            if (string.IsNullOrEmpty(note)) return "";
            int at = note.IndexOf(" (", StringComparison.Ordinal);
            return at > 0 ? note.Substring(0, at) : note;
        }

        private static string Sum(List<string> reasons)
        {
            if (reasons.Count == 0) return "без единой причины";
            return "причины: " + string.Join("; ", reasons.ToArray());
        }
    }
}
