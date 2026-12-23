// The top of the overlay is his to-do list: the personal whispers nobody has answered yet, pinned
// above the feed, emptying itself as the program works. Contract:
// docs/superpowers/specs/2026-12-23-active-messages-design.md, his own words - «сообщения личные на
// которые нету ответа их прикреплять к верху оверлея чата и там уже по сути если на него ответил сам
// скрипт оно от туда пропадает».
//
// A whisper to him is therefore in TWO places at once: the scrolling feed, exactly as before - the
// feed is history, in the order things happened, and nothing is ever taken out of it because it was
// answered - and pinned at the top as a thing still waiting for an answer.
//
// Nothing here knows a font, a colour or a window: it is a value and three pure functions, so the
// suite proves every rule of the list without a window on his screen while he is selling.
//
// Seven of his decisions live in this file (2026-12-23, each confirmed in his own «да»; the last
// 2026-12-24):
//   * ANSWERED is any of: a reply he typed, a reply the program sent itself, an invite (his or
//     automatic), or his own [x]. If the program invited the man, the deal is done.
//   * ANSWERING CLEARS THE MAN, NOT THE LINE. Two whispers from one player and one reply: both
//     leave. «Отвечаешь человеку, а не строчке» - so what is remembered here is a NAME.
//   * ONE ROW PER MAN, not per whisper - the same rule, carried through to the display. A man who
//     wrote three times takes ONE of the five slots and his row says he wrote three times. Pinning
//     each LINE was the first build of this and he corrected it: one talkative buyer would take
//     three slots of five and the other four people would not be seen at all.
//   * AT MOST FIVE MEN at a time, the oldest at the bottom. Past five the rest WAIT rather than
//     being thrown away, and appear as the top empties - a strip that ate the feed would be worse
//     than no list at all, because he sells by reading the feed.
//   * PERSONAL WHISPERS ONLY. Global and trade never reach the top, even when they carry his
//     character name: the strip must never show a line he did not personally receive.
//   * THE TOP IGNORES THE FEED FILTER. He can untick «@вх» to quiet the feed and the to-do list
//     stays: the top is a to-do list, not a view of the feed, and a to-do list that empties itself
//     because of a tick box is the worse failure.
//   * UNDER QUESTION IS ONE CONDITION, serving both the pinned strip and the row's own
//     [+] [↩] [↩+] [x]: «эти сообщения нужны только на те сообщения которые под вопросом - те на
//     которые нету ответа», and for a man already in the party «никакие очевидно». IsWaiting below
//     is that one condition, and the CAP is deliberately not part of it.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace PoeChatMacro
{
    /// <summary>One man waiting at the top: his NEWEST unanswered whisper, which is the thing he
    /// most recently wants, and how many unanswered whispers he has in the feed. Count is at least
    /// 1 and is what the row shows when he wrote more than once.</summary>
    internal struct ActiveMan
    {
        public readonly FeedLine Line;
        public readonly int Count;

        public ActiveMan(FeedLine line, int count)
        {
            Line = line;
            Count = count;
        }

        /// <summary>The same man with one more whisper counted. A new value: nothing here is ever
        /// written over in place.</summary>
        public ActiveMan Again()
        {
            return new ActiveMan(Line, Count + 1);
        }
    }

    /// <summary>Who has already been answered, and - with a feed snapshot - what is still waiting.
    /// Immutable, like every other model in this program: an answer makes a new value, so a paint
    /// half done never sees the list change under its hands.</summary>
    internal sealed class ActiveMessages
    {
        /// <summary>At most five pinned rows. His number, and a named constant rather than a literal
        /// at the use site: the window enforces it a second time, because this cap is the only thing
        /// standing between the to-do list and the feed it would otherwise cover.</summary>
        public const int Cap = 5;

        /// <summary>How much of the whisper is pinned. The whole line is in the feed below, uncut;
        /// the pinned copy only has to be enough to recognise the man and what he wants, and a row
        /// that ran past the window's right edge would be read as a broken strip.</summary>
        public const int TextCap = 48;

        /// <summary>The strip item's key. Deliberately NOT one of OverlayModel.StripOrder: these
        /// rows are not one of the eleven ticks, so the gear never offers a chip for them and
        /// StripChecks is never asked about this key.</summary>
        public const string Key = "Active";

        // How many answered men are remembered. The feed is a ring of 500 lines, so a name this far
        // back has no line left to pin anyway; the only cost of forgetting one too early is that his
        // row comes back to the top, which is the safe direction to be wrong in.
        public const int Remember = 1000;

        public static readonly ActiveMessages Empty = new ActiveMessages(new string[0]);

        private readonly string[] _answered;        // the MEN, oldest first

        private ActiveMessages(string[] answered)
        {
            _answered = answered;
        }

        /// <summary>How many men are remembered as answered.</summary>
        public int Count { get { return _answered.Length; } }

        /// <summary>Has this man been answered? The game is not case sensitive about a nick typed
        /// back at it, so neither is this.</summary>
        public bool IsAnswered(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            for (int i = 0; i < _answered.Length; i++)
                if (string.Equals(_answered[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>The man was answered. A new value; the same one back when there is nothing to
        /// change, so a caller can tell a real change from a repeat.</summary>
        public ActiveMessages WithAnswered(string name)
        {
            if (string.IsNullOrEmpty(name)) return this;
            if (IsAnswered(name)) return this;
            var next = new List<string>(_answered);
            next.Add(name);
            if (next.Count > Remember) next.RemoveRange(0, next.Count - Remember);
            return new ActiveMessages(next.ToArray());
        }

        /// <summary>THE ONE DECIDER. Is this whisper still UNDER QUESTION - still waiting for an
        /// answer? Being pinned at the top and carrying the row's own [+] [↩] [↩+] [x] are the same
        /// question asked in two places, so they are the same CALL and cannot drift apart. His rule,
        /// 2026-12-24: «эти сообщения нужны только на те сообщения которые под вопросом - те на
        /// которые нету ответа». Asked which buttons a man already IN the party should get, his
        /// answer was «никакие очевидно».
        ///
        /// The CAP is deliberately NOT part of this. Five is how many rows the strip may cover the
        /// feed with - a display limit on the strip and nothing else. A sixth waiting man is not
        /// pinned, but his whisper is exactly as unanswered as the five above him and his row keeps
        /// its buttons: the thing he must never be unable to do is answer a man.</summary>
        public static bool IsWaiting(bool personal, string name, ActiveMessages answered)
        {
            // Personal whispers only. A global line carrying his character name is still not a line
            // he was written, and the trade channel asks him nothing.
            if (!personal) return false;
            return !(answered ?? Empty).IsAnswered(name);
        }

        /// <summary>The same question asked of a feed line.</summary>
        public static bool IsWaiting(FeedLine line, ActiveMessages answered)
        {
            if (line == null) return false;
            return IsWaiting(line.Channel == FeedChannel.WhisperIn, line.Name, answered);
        }

        /// <summary>The MEN still waiting for an answer, NEWEST FIRST and at most Cap of them, off a
        /// feed snapshot (which is oldest first). One entry per man, carrying his newest whisper and
        /// how many he has waiting. The men past the cap wait: they are not dropped, and the next
        /// call hands one of them over as soon as a man above is answered.
        ///
        /// The whole snapshot is walked even once the cap is reached - a sixth man is skipped, but a
        /// second whisper from a man already on the list still has to be COUNTED, and his older lines
        /// are further back.</summary>
        public static List<ActiveMan> Pick(FeedLine[] snapshot, ActiveMessages answered)
        {
            var picked = new List<ActiveMan>();
            if (snapshot == null) return picked;
            ActiveMessages done = answered ?? Empty;
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                FeedLine line = snapshot[i];
                if (line == null) continue;
                // The one decider, the same call the row's buttons are lit by: a personal whisper
                // nobody has answered. Nothing about who is pinned is decided anywhere else.
                if (!IsWaiting(line, done)) continue;

                int at = IndexOfMan(picked, line.Name);
                if (at >= 0) { picked[at] = picked[at].Again(); continue; }
                // One row per man: a sixth MAN waits his turn, however talkative anybody above is.
                if (picked.Count >= Cap) continue;
                picked.Add(new ActiveMan(line, 1));
            }
            return picked;
        }

        private static int IndexOfMan(List<ActiveMan> men, string name)
        {
            for (int i = 0; i < men.Count; i++)
                if (string.Equals(men[i].Line.Name, name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>The strip's second payload: one item per waiting MAN, newest first.</summary>
        public static List<StripItem> Items(FeedLine[] snapshot, ActiveMessages answered)
        {
            List<ActiveMan> picked = Pick(snapshot, answered);
            var items = new List<StripItem>(picked.Count);
            for (int i = 0; i < picked.Count; i++) items.Add(ItemOf(picked[i]));
            return items;
        }

        /// <summary>One pinned row, in the overlay's existing grammar: the Await role is what the
        /// strip already uses for a thing waiting on him («вопросы 3»), the nick is inked and what he
        /// said is dimmed behind it. He asked for no particular look, so nothing new is invented.
        ///
        /// A man who wrote more than once has the count after his message, in the strip's own
        /// «dm» vocabulary - «3 dm», his own word for a whisper everywhere else in this window. A man
        /// who wrote ONCE gets no number at all: «1 dm» on every row is clutter he did not ask for.
        /// </summary>
        public static StripItem ItemOf(ActiveMan man)
        {
            if (man.Line == null) throw new ArgumentException("an active man has a line", "man");
            var runs = new List<Run>();
            runs.Add(new Run("!", RunRole.Await));
            runs.Add(new Run(man.Line.Name, RunRole.Ink));
            string said = Short(man.Line.Text);
            if (said.Length > 0) runs.Add(new Run(said, RunRole.Dim));
            if (man.Count > 1)
            {
                runs.Add(new Run(man.Count.ToString(CultureInfo.InvariantCulture), RunRole.Ledger));
                runs.Add(new Run("dm", RunRole.Dim));
            }
            return new StripItem(Key, runs.ToArray());
        }

        /// <summary>What he said, on one line and short enough for a pinned row. Never null.</summary>
        public static string Short(string text)
        {
            string s = (text == null ? "" : text).Replace("\r", " ").Replace("\n", " ").Trim();
            if (s.Length <= TextCap) return s;
            return s.Substring(0, TextCap) + "...";
        }
    }
}
