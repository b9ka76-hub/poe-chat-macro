// Promote.cs - handing the party over to the runner, by reading first.
//
// The business: the owner recruits four buyers, invites the runner as the
// fifth, makes the runner the party leader, says so in chat and leaves. This
// file is the part that decides WHERE to click, and it is written so that the
// one thing that must never happen cannot: KICK FROM PARTY sits 45 pixels
// below PROMOTE TO LEADER, so a click from position alone would eventually
// throw a paying customer out of the party.
//
// Nothing here clicks. Aim() returns a point or a reason, and it returns a
// point only when two independent readings agree: the caption on the plate
// says exactly PROMOTE TO LEADER, twice in a row, and the name in the menu's
// header is the runner the owner named. Every geometry number below is
// measured on the owner's own 1920x1080 frame
// (poe-craft\ocr-handoff\notes\member-context-menu.md, re-measured here).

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
        public int StripX0;        // what was found, so it can be remembered
        public int CentreY;
        public int Dx;             // the offset from the right-click point
        public int Dy;
        public string Who = "";    // the name read in the menu header
        public string Reason = ""; // why not, when Found is false
        public int Looks;          // how many rectangles were read getting here
    }

    internal static class Promote
    {
        // The two captions that matter. Fixed English strings in every
        // client language, with no count or name inside them.
        public const string LeaderCaption = "PROMOTE TO LEADER";
        public const string KickCaption = "KICK FROM PARTY";

        public const int RefW = 1920;
        public const int RefH = 1080;

        // ---- the plate, measured ------------------------------------------
        //
        // Button strip: x 100..291, which is the plate's interior. The caption
        // of the longest entry ends at x 279, leaving exactly the 12 px of
        // background to the right that the reader needs - with a wider box the
        // plate's own border gets into the picture and the reading is refused
        // (measured: the header name reads at 0.997 confidence in a 170 px box
        // and is refused at 0.55 in a 192 px one).
        public const int StripW = 192;
        public const int ButtonH = 23;
        public const int ButtonHalf = 11;      // box top = caption centre - 11
        public const int RowPitch = 45;        // PROMOTE 335, KICK 380

        // The header name, centred over the strip: x = strip centre - 85,
        // 170 wide, top 88 px above the PROMOTE caption's centre.
        public const int HeaderNameW = 170;
        public const int HeaderNameH = 26;
        public const int HeaderNameInset = 10; // 110 - 100
        public const int HeaderNameAbove = 88; // 335 - 247

        // ---- where the menu opens relative to the right-click -------------
        //
        // NOT measured: the frame does not record where the cursor was. The
        // menu is anchored at the cursor, so the offset is a constant - it is
        // simply a constant nobody has written down yet. Aim therefore tries a
        // bounded set of offsets and keeps the one that CONFIRMS, which is
        // safe: on the owner's frame the reader accepted each caption on its
        // own button 10 times out of 10 and accepted a wrong caption 0 times
        // out of 90, so a wrong offset can only produce a refusal, never a
        // click in the wrong place. The answer is then remembered and tried
        // first, and the search costs a handful of readings instead of ninety.
        public const int GuessDx = 12;         // plate's left edge at the cursor
        public const int GuessDy = 95;         // PROMOTE's centre below it
        public const int DyStep = 5;           // half the box's vertical slack
        public const int DySpread = 35;        // 60..130 around the guess
        public const int DxStep = 6;
        public const int DxSpread = 18;        // -6..30 around the guess

        // No remembered offset yet.
        public const int Unknown = int.MinValue;

        // How often the sequence may be attempted at all.
        public const double EverySeconds = 8.0;

        // ---- the gate ------------------------------------------------------
        //
        // Every reason not to touch the mouse, in one pure function, the same
        // shape as InviteBack.MayRun, because this is the decision that matters
        // and a decision spread over a sequence cannot be tested at all.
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
            // A clock that went backwards - he changed the time, or the machine
            // woke from sleep - must not lock the feature out for hours.
            if (since < 0) return true;
            return since >= everySeconds;
        }

        // ---- geometry -------------------------------------------------------

        public static int Scale(int value, int refSpan, int span)
        {
            if (refSpan <= 0 || span <= 0) return value;
            return (int)Math.Round((double)value * span / refSpan);
        }

        // The box to read a caption in: the plate's interior around one row.
        public static void ButtonRect(int stripX0, int centreY, int screenW, int screenH,
                                      out int x, out int y, out int w, out int h)
        {
            w = Scale(StripW, RefW, screenW);
            h = Scale(ButtonH, RefH, screenH);
            x = stripX0;
            y = centreY - Scale(ButtonHalf, RefH, screenH);
        }

        // The box the member's display name is in, two lines above the first
        // entry. Narrower than the strip and centred on it, because the full
        // width takes in the plate's border and the reading is then refused.
        public static void HeaderNameRect(int stripX0, int centreY, int screenW, int screenH,
                                          out int x, out int y, out int w, out int h)
        {
            w = Scale(HeaderNameW, RefW, screenW);
            h = Scale(HeaderNameH, RefH, screenH);
            x = stripX0 + Scale(HeaderNameInset, RefW, screenW);
            y = centreY - Scale(HeaderNameAbove, RefH, screenH);
        }

        // Where KICK FROM PARTY is, once PROMOTE is found: one row below.
        // Read only to be written into the journal - the reading that decides
        // the click is PROMOTE's own, and a KICK that fails to confirm is a
        // note, not a veto.
        public static int KickCentreY(int centreY, int screenH)
        {
            return centreY + Scale(RowPitch, RefH, screenH);
        }

        // The offsets to try, best guess first, then outwards. A remembered
        // offset, if there is one, goes at the very front.
        public static List<int[]> Candidates(int cursorX, int cursorY, int screenW, int screenH,
                                             int knownDx, int knownDy)
        {
            List<int[]> list = new List<int[]>();
            List<string> seen = new List<string>();

            if (knownDx != Unknown && knownDy != Unknown)
                Push(list, seen, cursorX, cursorY, knownDx, knownDy);

            // Both walk outwards from the guess - 12, 6, 18, 0, 24 ... and
            // 95, 90, 100, 85, 105 ... - so the first rectangle tried is the
            // one measured on the owner's frame, with its full 12 px of
            // background to the right of the text. The order is itself a
            // safety property: a box shifted 12 px left also confirms, but
            // with no margin at all, which is the condition under which the
            // reader is documented to drop a last character. The best box has
            // to win the race, not merely be somewhere in it.
            List<int> dxs = Outwards(GuessDx, DxStep, DxSpread);
            List<int> dys = Outwards(GuessDy, DyStep, DySpread);

            for (int i = 0; i < dxs.Count; i++)
                for (int j = 0; j < dys.Count; j++)
                    Push(list, seen, cursorX, cursorY,
                         Scale(dxs[i], RefW, screenW), Scale(dys[j], RefH, screenH));

            return list;
        }

        // guess, guess-step, guess+step, guess-2*step, ...
        public static List<int> Outwards(int guess, int step, int spread)
        {
            List<int> xs = new List<int>();
            xs.Add(guess);
            if (step <= 0) return xs;
            for (int s = step; s <= spread; s += step)
            {
                xs.Add(guess - s);
                xs.Add(guess + s);
            }
            return xs;
        }

        private static void Push(List<int[]> list, List<string> seen,
                                 int cursorX, int cursorY, int dx, int dy)
        {
            int x0 = cursorX + dx;
            int cy = cursorY + dy;
            string key = x0 + ":" + cy;
            if (seen.Contains(key)) return;
            seen.Add(key);
            list.Add(new int[] { x0, cy, dx, dy });
        }

        // ---- the decision ----------------------------------------------------
        //
        // Pure over IScreenText: give it eyes that read a saved frame and it
        // decides exactly as it would against the live screen. That is what
        // makes "never clicks on a refusal" a thing a test can prove.
        //
        // log is called with one line per interesting step and may be null.
        public static PromoteAim Aim(IScreenText eyes, int cursorX, int cursorY,
                                     int screenW, int screenH,
                                     int knownDx, int knownDy,
                                     string runner, Action<string> log)
        {
            PromoteAim aim = new PromoteAim();

            if (eyes == null) { aim.Reason = "глаз нет"; return aim; }
            string blind = eyes.Blind;
            if (!string.IsNullOrEmpty(blind)) { aim.Reason = blind; return aim; }
            if (string.IsNullOrEmpty(runner) || runner.Trim().Length == 0)
            {
                aim.Reason = "не указан ник бегуна";
                return aim;
            }

            string want = runner.Trim();
            List<int[]> tries = Candidates(cursorX, cursorY, screenW, screenH, knownDx, knownDy);
            List<string> reasons = new List<string>();

            for (int i = 0; i < tries.Count; i++)
            {
                int stripX0 = tries[i][0], centreY = tries[i][1];
                int x, y, w, h;
                ButtonRect(stripX0, centreY, screenW, screenH, out x, out y, out w, out h);

                string note;
                aim.Looks++;
                if (!eyes.Confirm(x, y, w, h, LeaderCaption, out note))
                {
                    Remember(reasons, note);
                    continue;
                }

                // Found it. Now the menu must have stopped moving: the same
                // rectangle has to confirm a second time. A menu caught
                // half-way through its animation reads once and then changes.
                aim.Looks++;
                string again;
                if (!eyes.Confirm(x, y, w, h, LeaderCaption, out again))
                {
                    aim.Reason = "меню ещё двигалось: второй кадр дал \"" + again + "\"";
                    return aim;
                }

                if (log != null)
                    log("\"" + LeaderCaption + "\" подтверждён дважды на x=" + x + " y=" + y
                        + " w=" + w + " h=" + h + " (смещение " + tries[i][2] + "," + tries[i][3]
                        + ", попыток " + aim.Looks + ")");

                // Who this menu belongs to. The display name sits two lines
                // above the first entry; it has to be the runner the owner
                // named, or this is somebody else's menu and nothing is
                // clicked. This is the check that makes a wrong row harmless
                // even if the panel's own calibration is off.
                int hx, hy, hw, hh;
                HeaderNameRect(stripX0, centreY, screenW, screenH, out hx, out hy, out hw, out hh);
                aim.Looks++;
                string nameNote;
                string who = eyes.ReadLine(hx, hy, hw, hh, out nameNote);
                if (who == null)
                {
                    aim.Reason = "не прочитал имя в шапке меню: " + nameNote;
                    return aim;
                }
                aim.Who = who;
                if (!SameName(who, want))
                {
                    aim.Reason = "в шапке меню другой игрок, не тот, кому передаём";
                    return aim;
                }

                // One more reading, for the journal only: the entry below
                // should be KICK FROM PARTY. It does not decide anything - the
                // caption we are about to click was read on its own - but if
                // it ever stops matching, the journal will have said so before
                // anybody has to guess why.
                int kx, ky, kw, kh;
                ButtonRect(stripX0, KickCentreY(centreY, screenH), screenW, screenH,
                           out kx, out ky, out kw, out kh);
                aim.Looks++;
                string kickNote;
                bool kick = eyes.Confirm(kx, ky, kw, kh, KickCaption, out kickNote);
                if (log != null)
                    log("строкой ниже " + (kick ? "действительно \"" + KickCaption + "\""
                                                : "НЕ \"" + KickCaption + "\": " + kickNote));

                aim.Found = true;
                aim.StripX0 = stripX0;
                aim.CentreY = centreY;
                aim.Dx = tries[i][2];
                aim.Dy = tries[i][3];
                aim.ClickX = x + w / 2;
                aim.ClickY = y + h / 2;
                return aim;
            }

            aim.Reason = "не нашёл \"" + LeaderCaption + "\" в меню: прочитано "
                       + aim.Looks + " прямоугольников, " + Sum(reasons);
            return aim;
        }

        // Names come back from the reader in the game's own case, except that
        // small caps are returned upper case, so the comparison ignores case.
        public static bool SameName(string read, string want)
        {
            if (read == null || want == null) return false;
            return string.Equals(read.Trim(), want.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        // The refusal reasons, de-duplicated: ninety readings of empty plate
        // must not become ninety journal lines.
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
