// PartyNotices.cs - what the party says about itself, and what the game says
// back to a command we typed.
//
// Two readings, one per source, and nothing else in here:
//
//   PartyNotices - the plates the game stacks in the lower right corner
//                  ("<name> has joined your party."). They are on the SCREEN
//                  only: the client does not write party notices to
//                  logs\Client.txt (one sample, and two public log parsers
//                  define no party event), so the handover has to read them.
//   GameReply    - the refusals the client DOES write to Client.txt as its own
//                  ": <sentence>" lines ("Failed to send invitation because
//                  your party is already full."), plus the echo of our own
//                  party line, which is how a "%..." we typed is confirmed to
//                  have reached party chat.
//
// The sentences are the exact 1.0.0.5.3 strings (ClientStrings.json for the
// eleven notices, BackendErrors.json for the refusals; all eleven notices are
// byte for byte the same in PoE1 3.29.3c and PoE2 0.1.1). Four things a matcher
// must not assume, and that the tests pin:
//   - joined says "your party", left and kicked say "the party";
//   - kicked is "WAS kicked", not "has been kicked";
//   - two more departure sentences end in "left the party" without "has";
//   - the leader sentence says "A leader", not "the leader".
//
// Both parses are anchored at BOTH ends: the sentence must END the line and
// what comes before it must be ONE name (InviteNotice.LooksLikeAName). That is
// what makes an overlap safe - when two notices are drawn over each other the
// reader either refuses the merged box (counted as an unreadable line) or
// returns both sentences fused into one string, and a fused string matches
// nothing. A wrong notice is the one outcome this file may never produce: the
// handover leaves a party on the strength of these readings.
//
// Geometry is Promote's, measured on the owner's two frames (bottom y 796,
// pitch 27, 8 lines, x 1330..1889, h 25) and already proven there by
// Promote.LeaderNotices. Nothing here grabs the screen, types or clicks: the
// eyes are injected, so a saved frame reads exactly as the live screen does.

using System;
using System.Collections.Generic;

namespace PoeChatMacro
{
    internal enum NoticeKind
    {
        Invited, Joined, Left, Kicked, TimedOut, ChangedCharacter, BecameLeader,
        YouJoined, YouLeft, YouWereKicked, Disbanded
    }

    // One notice as it was read. Name is "" for the four sentences the game
    // addresses to us, which carry nobody's name; Y is the screen y of the
    // stack line it was read on (0 from a bare Parse, which has no geometry).
    internal struct Notice
    {
        public NoticeKind Kind;
        public string Name;
        public int Y;
    }

    // One pass over the stack. Seen is false only when the band could not be
    // read at all - then Why says so and nothing is claimed. Lines counts the
    // stack lines that gave a reading (a notice or not), Unreadable the ones
    // that held ink the reader refused: an overlap lands there and is
    // journalled, never guessed at.
    internal sealed class NoticeReading
    {
        public bool Seen;
        public string Why = "";
        public List<Notice> Notices = new List<Notice>();
        public int Lines;
        public int Unreadable;
        public int Rows;                   // stack lines the geometry asked for (Promote.NoticeRows)
        public int Grabbed;                // of those, the ones that came back from the grab
        public DateTime At;

        /// <summary>Whether this reading may be the BASELINE a later count is measured against: every row
        /// of the stack came back, so a notice that is absent from it is absent from the STACK and not
        /// merely from the reading. Seen alone is not that - Read sets it as soon as ONE band of eight is
        /// grabbed, and a reading that missed the row holding a stale plate counts that plate as 0, exactly
        /// as a readable empty stack does. The promote click rests on such a delta, so the difference is the
        /// difference between confirming a promote and inventing one (I5).
        ///
        /// Unreadable is deliberately NOT part of this. Measured on the owner's own frames, through the
        /// real reader: party-join-notices-1920x1080.png reads 5 lines with 3 unreadable, and
        /// party-leader-notice-1920x1080.png 3 with 4 - the band also holds ink that is not a notice at
        /// all, so "nothing unreadable" is not a healthy screen, it is no screen. Requiring it would refuse
        /// every real promote. What a grabbed-but-unreadable row can still hide is said in the finding.</summary>
        public bool Whole { get { return Seen && Rows > 0 && Grabbed >= Rows; } }

        // How many notices of this kind name this player. name "" = anybody.
        // Case-blind: the reader returns small caps as upper case.
        public int Count(NoticeKind kind, string name)
        {
            bool anybody = string.IsNullOrEmpty(name);
            int n = 0;
            for (int i = 0; i < Notices.Count; i++)
            {
                if (Notices[i].Kind != kind) continue;
                if (!anybody && !Promote.SameName(Notices[i].Name, name)) continue;
                n++;
            }
            return n;
        }
    }

    internal static class PartyNotices
    {
        private struct Sentence
        {
            public string Text;
            public NoticeKind Kind;
            public Sentence(string text, NoticeKind kind) { Text = text; Kind = kind; }
        }

        // "<name> " + Text. Order does not matter: no tail is a suffix of
        // another one (the three that end in "left the party" differ in the
        // words before it, and all three are checked whole).
        private static readonly Sentence[] About = new Sentence[]
        {
            new Sentence("has been invited to your party", NoticeKind.Invited),
            new Sentence("has joined your party", NoticeKind.Joined),
            new Sentence("has left the party", NoticeKind.Left),
            new Sentence("was kicked from the party", NoticeKind.Kicked),
            new Sentence("timed out and left the party", NoticeKind.TimedOut),
            new Sentence("changed character and left the party", NoticeKind.ChangedCharacter),
            new Sentence("has become a leader of your party", NoticeKind.BecameLeader)
        };

        // The whole line, with no name anywhere in it. Checked first, so a
        // "You ..." sentence can never be read as a player called "You".
        private static readonly Sentence[] Alone = new Sentence[]
        {
            new Sentence("You have joined a party", NoticeKind.YouJoined),
            new Sentence("You have left the party", NoticeKind.YouLeft),
            new Sentence("You were kicked from the party", NoticeKind.YouWereKicked),
            new Sentence("The party was disbanded", NoticeKind.Disbanded)
        };

        // One read line -> one notice, or nothing. Case-blind, the final period
        // optional (the reader drops a thin trailing glyph often enough), the
        // line's own leading and trailing space ignored.
        public static bool Parse(string line, out Notice n)
        {
            n = new Notice();
            n.Name = "";
            string s = Bare(line);
            if (s.Length == 0) return false;

            for (int i = 0; i < Alone.Length; i++)
                if (string.Equals(s, Alone[i].Text, StringComparison.OrdinalIgnoreCase))
                {
                    n.Kind = Alone[i].Kind;
                    return true;
                }

            for (int i = 0; i < About.Length; i++)
            {
                string name = NameBefore(s, About[i].Text);
                if (name == null) continue;
                n.Kind = About[i].Kind;
                n.Name = name;
                return true;
            }
            return false;
        }

        // The whole lower-right stack, every line once, top of the band to the
        // bottom in the stack's own order (newest first, as Promote.NoticeRows
        // gives it).
        public static NoticeReading Read(IScreenText eyes, int screenW, int screenH, DateTime now)
        {
            NoticeReading r = new NoticeReading();
            r.At = now;

            if (eyes == null) { r.Why = "глаз нет"; return r; }
            string blind = eyes.Blind;
            if (!string.IsNullOrEmpty(blind)) { r.Why = blind; return r; }

            int x0 = Promote.Scale(Promote.NoticeX0, Promote.RefW, screenW);
            int x1 = Promote.Scale(Promote.NoticeX1, Promote.RefW, screenW);
            int h = Promote.Scale(Promote.NoticeH, Promote.RefH, screenH);
            int pad = Promote.Scale(Promote.Pad, Promote.RefW, screenW);
            int minRun = Promote.Scale(Promote.MinRun, Promote.RefW, screenW);
            if (x1 >= screenW) x1 = screenW - 1;
            int bw = x1 - x0 + 1;
            if (bw <= 0 || h <= 0)
            {
                r.Why = "полоса оповещений не помещается в экран " + screenW + "x" + screenH;
                return r;
            }

            string why = "";
            int grabbed = 0;
            List<int> rows = Promote.NoticeRows(screenH);
            r.Rows = rows.Count;
            for (int i = 0; i < rows.Count; i++)
            {
                int top = rows[i] - h / 2;
                int gw, gh;
                string note;
                byte[] band = eyes.Grab(x0, top, bw, h, out gw, out gh, out note);
                if (band == null)
                {
                    if (why.Length == 0) why = Promote.Head(note);
                    continue;
                }
                grabbed++;

                List<int[]> runs = Promote.TextRuns(band, gw, gh, minRun);
                if (runs.Count == 0) continue;      // an empty line, not a refused one

                bool read = false;
                bool found = false;
                for (int k = 0; k < runs.Count && !found; k++)
                {
                    int x = x0 + runs[k][0] - pad;
                    int w = runs[k][1] - runs[k][0] + 1 + 2 * pad;
                    if (x < 0) { w += x; x = 0; }

                    string text = eyes.ReadLine(x, top, w, h, out note);
                    if (text == null || text.Trim().Length == 0) continue;
                    read = true;

                    Notice one;
                    if (!Parse(text, out one)) continue;   // the quest tracker lives here too
                    one.Y = rows[i];
                    r.Notices.Add(one);
                    found = true;
                }
                if (read) r.Lines++;
                else r.Unreadable++;                 // ink nobody could read: an overlap
            }

            r.Grabbed = grabbed;
            if (grabbed == 0)
            {
                r.Why = why.Length > 0 ? why : "полосу оповещений не снять";
                return r;
            }
            // Grabbed is set above even when the reading is Seen, and that is the point: a band that was
            // refused is otherwise invisible in the reading - it increments neither Lines nor Unreadable -
            // so a caller measuring a count against this reading has no other way to learn that a row of
            // the stack was never looked at. Why is left alone: Seen still means "something was read".
            r.Seen = true;
            return r;
        }

        // A line trimmed and stripped of its one optional final period.
        internal static string Bare(string line)
        {
            if (line == null) return "";
            string s = line.Trim();
            if (s.Length > 0 && s[s.Length - 1] == '.') s = s.Substring(0, s.Length - 1).TrimEnd();
            return s;
        }

        // "<name> <tail>" -> the name, or null when the line does not end in
        // exactly that tail behind exactly one name.
        internal static string NameBefore(string bare, string tail)
        {
            int cut = bare.Length - tail.Length - 1;        // the space before the tail
            if (cut <= 0) return null;
            if (bare[cut] != ' ') return null;
            if (string.Compare(bare, cut + 1, tail, 0, tail.Length, StringComparison.OrdinalIgnoreCase) != 0)
                return null;
            string name = bare.Substring(0, cut);
            return InviteNotice.LooksLikeAName(name) ? name : null;
        }
    }

    internal enum ReplyKind
    {
        None, PartyFull, AlreadyInParty, NotOnline, NoSuchCharacter, NoCharacterGiven,
        Ignored, CrossplayBlocked, RateLimited, NotInParty, NotLeader
    }

    internal static class GameReply
    {
        private struct Refusal
        {
            public string Text;
            public ReplyKind Kind;
            public Refusal(string text, ReplyKind kind) { Text = text; Kind = kind; }
        }

        // Every refusal that can answer an /invite, a /kick or a promotion,
        // matched whole: "Your party is already full of people who like you."
        // must not be one, and neither must the sibling sentence that really is
        // in the measured log ("Failed to join requested chat channel because
        // it is full.").
        private static readonly Refusal[] Replies = new Refusal[]
        {
            new Refusal("Failed to send invitation because your party is already full", ReplyKind.PartyFull),
            new Refusal("Party invite failed. That character is already in a party", ReplyKind.AlreadyInParty),
            new Refusal("That character is not online", ReplyKind.NotOnline),
            new Refusal("The specified character does not exist", ReplyKind.NoSuchCharacter),
            new Refusal("Please specify a character name", ReplyKind.NoCharacterGiven),
            new Refusal("You have been ignored by the target player", ReplyKind.Ignored),
            new Refusal("Request rejected due to your cross platform limitations", ReplyKind.CrossplayBlocked),
            new Refusal("Failed to send Party Invite due to cross platform permissions", ReplyKind.CrossplayBlocked),
            new Refusal("Please wait before sending another chat message", ReplyKind.RateLimited),
            new Refusal("Please wait before sending another message in trade chat", ReplyKind.RateLimited),
            new Refusal("Requested failed because you have made too many requests in a short time", ReplyKind.RateLimited),
            new Refusal("You have been kicked for performing too many actions too fast", ReplyKind.RateLimited),
            new Refusal("You are not in this party", ReplyKind.NotInParty),
            new Refusal("You cannot perform this operation because you are not the party leader", ReplyKind.NotLeader)
        };

        // The one refusal the game writes with a name in it.
        private const string NotOnlineTail = "is not online";

        // Only the client's own line counts. A buyer can type any of these
        // sentences at us in any channel, and ChatLog already tells the two
        // apart: a System line is a ": <sentence>" under the client's own INFO
        // header and nothing else.
        public static ReplyKind Classify(FeedParse line)
        {
            if (line.Channel != FeedChannel.System) return ReplyKind.None;
            string s = PartyNotices.Bare(line.Text);
            if (s.Length == 0) return ReplyKind.None;

            for (int i = 0; i < Replies.Length; i++)
                if (string.Equals(s, Replies[i].Text, StringComparison.OrdinalIgnoreCase))
                    return Replies[i].Kind;

            return PartyNotices.NameBefore(s, NotOnlineTail) != null ? ReplyKind.NotOnline : ReplyKind.None;
        }

        // Did the game put the line we typed into party chat? That is the only
        // confirmation a "%..." has; a ticket says it was typed, not that it
        // arrived. Our own character is checked when it is known - a buyer
        // repeating our words verbatim must not confirm anything.
        public static bool IsEcho(FeedParse line, string sayText, string ownCharacter)
        {
            if (line.Channel != FeedChannel.Party) return false;
            if (sayText == null) return false;
            string want = sayText.Trim();
            if (want.Length == 0) return false;
            string said = line.Text == null ? "" : line.Text.Trim();
            if (!string.Equals(said, want, StringComparison.Ordinal)) return false;
            if (ownCharacter == null || ownCharacter.Trim().Length == 0) return true;
            return Promote.SameName(line.Name, ownCharacter);
        }
    }
}
