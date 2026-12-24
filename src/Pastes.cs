// The two pastes the partner asked for (docs/superpowers/specs/2026-12-24-backlog-from-the-field.md,
// items 1 and 2), and the owner's rows for them.
//
// Both are the same shape: a block of text the owner writes, cut into SEVERAL chat lines and posted
// one after another. His words on why it may not be one message: "желательно чтобы паста спамилась
// не 1 сообщением ... каждое предложение отдельно так же и паста". So the cutting is the feature,
// not a detail of it - one wall of text is the thing he asked us not to send.
//
// Nothing here types anything. Every line goes to PostChatLine, which is the ONE sender's inbox, the
// same way an /invite does; the sender thread stays the only code that synthesizes keys.
//
// WHEN each fires:
//   * the briefing, on ActionKind.PartyFilled - the signal the automatic handover already runs on.
//     The engine raises it exactly ONCE a round (InviteEngine.cs:862), so nothing here counts.
//   * the boss paste, on a line of the game's own log matching one of the owner's trigger phrases.
//
// The boss triggers SHIP EMPTY, and that is deliberate. The partner says Zarokh speaks one of five
// fixed lines as he dies; the datamined voice-line dump for the NPC (poedb.tw NPCTextAudio) has no
// death group at all - anomaly, rescue, emerge, skills and godvoice barks, and nothing else. Rather
// than compile in five invented strings that would silently never match, the list is the owner's to
// fill from one real Client.txt around a kill. With it empty the feature does nothing at all.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PoeChatMacro
{
    // The cutting and the matching, with no form and no log behind them, so both can be read in a
    // test without a window.
    internal static class Pastes
    {
        /// <summary>What the briefing says until the owner writes his own. One sentence a line,
        /// because that is how it is sent.</summary>
        internal const string PartyFullDefault =
            "Пати собрана, погнали!\r\n"
            + "Новичкам: от вас ничего не требуется, просто идите за мной и не умирайте.\r\n"
            + "Если умрёте - ждите у входа, заберу.\r\n"
            + "Оплата после захода, цену вы уже знаете.";

        /// <summary>What is said once the boss is down.</summary>
        internal const string BossDeadDefault =
            "Босс упал, можно заходить!\r\n"
            + "Заходите по одному, не толпитесь.\r\n"
            + "Жду всех внутри.";

        /// <summary>The trigger list ships EMPTY: see the header. "" is "never fire".</summary>
        internal const string BossLinesDefault = "";

        /// <summary>At most this many chat lines out of one paste. A paste is a greeting, not a
        /// flood: the chat box takes them one at a time and the game rate-limits, so a block pasted
        /// in by accident must not hold the sender for a minute. Anything past this is dropped and
        /// said in the journal.</summary>
        internal const int MaxLines = 10;

        /// <summary>The channel markers the game itself takes. A line that already carries one is
        /// the owner saying where it goes, and is left exactly as he wrote it.</summary>
        private const string ChannelMarkers = "%$#&@/";

        /// <summary>The owner's stored text, or the built-in one. null is "never set" - the
        /// serializer skips field initialisers, so that is what an old profile reads as. "" is his
        /// own "say nothing" and is kept.</summary>
        internal static string TextOr(string stored, string fallback)
        {
            return stored == null ? fallback : stored;
        }

        /// <summary>A block of the owner's text cut into the messages it will be sent as.
        ///
        /// A newline is a hard break: one line in, one message out. Inside a line, a full stop, a
        /// question mark or an exclamation mark that ends a sentence breaks it too - that is the
        /// "каждое предложение отдельно" half, so a block pasted in as one paragraph still arrives
        /// as sentences.
        ///
        /// A stop is only an end of sentence when what follows it is whitespace or nothing AND the
        /// next thing is not a digit: "3.5 div" and "4. 5 дивов" are one message, not two. Runs
        /// ("!!!", "...") break once, not three times.</summary>
        internal static List<string> Sentences(string text)
        {
            List<string> outp = new List<string>();
            if (string.IsNullOrEmpty(text)) return outp;

            StringBuilder cur = new StringBuilder();
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\r') continue;
                if (c == '\n') { Flush(outp, cur); continue; }

                cur.Append(c);
                if (!IsStop(c)) continue;

                // Swallow a run of stops into the sentence that ends on it.
                while (i + 1 < text.Length && IsStop(text[i + 1])) { cur.Append(text[i + 1]); i++; }
                if (EndsASentence(text, i, cur)) Flush(outp, cur);
            }
            Flush(outp, cur);
            return outp;
        }

        private static bool IsStop(char c) { return c == '.' || c == '!' || c == '?'; }

        // At i stands the last stop of a run. It ends the sentence when the rest of the line is
        // blank, or when what comes after the blank is not a digit - and never when the sentence so
        // far is too short to be one ("4." on its own is a number).
        private static bool EndsASentence(string text, int i, StringBuilder cur)
        {
            if (Letters(cur) < 2) return false;

            int j = i + 1;
            while (j < text.Length && (text[j] == ' ' || text[j] == '\t')) j++;
            if (j >= text.Length) return true;
            if (text[j] == '\r' || text[j] == '\n') return true;
            if (j == i + 1) return false;                    // "end.Next" - no space, one word
            return !char.IsDigit(text[j]);
        }

        private static int Letters(StringBuilder b)
        {
            int n = 0;
            for (int i = 0; i < b.Length; i++)
                if (char.IsLetter(b[i])) n++;
            return n;
        }

        private static void Flush(List<string> outp, StringBuilder cur)
        {
            string s = cur.ToString().Trim();
            cur.Length = 0;
            if (s.Length == 0) return;
            if (Letters(new StringBuilder(s)) == 0 && !HasDigit(s)) return;
            outp.Add(s);
        }

        private static bool HasDigit(string s)
        {
            for (int i = 0; i < s.Length; i++)
                if (char.IsDigit(s[i])) return true;
            return false;
        }

        /// <summary>The paste as the chat lines it will be posted as: every sentence in the party
        /// channel, capped at MaxLines. `dropped` is how many the cap threw away, so the caller can
        /// say so in the journal instead of losing them quietly.</summary>
        internal static List<string> PartyLines(string text, out int dropped)
        {
            List<string> said = Sentences(text);
            dropped = said.Count > MaxLines ? said.Count - MaxLines : 0;

            List<string> outp = new List<string>();
            for (int i = 0; i < said.Count && i < MaxLines; i++)
                outp.Add(InParty(said[i]));
            return outp;
        }

        /// <summary>One sentence, addressed to the party channel. A sentence that already begins
        /// with a channel marker is his own and is not touched - the handover's line is stored that
        /// way ("%лидер пати теперь ..."), so a profile written by hand reads the same here.</summary>
        internal static string InParty(string sentence)
        {
            if (string.IsNullOrEmpty(sentence)) return sentence;
            return ChannelMarkers.IndexOf(sentence[0]) >= 0 ? sentence : "%" + sentence;
        }

        // ---- the boss's lines ------------------------------------------------

        /// <summary>The owner's trigger list, one phrase a line, ready to match with. Empty lines
        /// are skipped: a blank line in the box must not become a phrase that matches everything.</summary>
        internal static List<string> Triggers(string text)
        {
            List<string> outp = new List<string>();
            if (string.IsNullOrEmpty(text)) return outp;
            string[] raw = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < raw.Length; i++)
            {
                string one = Normalise(raw[i]);
                if (one.Length > 0) outp.Add(one);
            }
            return outp;
        }

        /// <summary>Both sides of a match are put through this first.
        ///
        /// Lower case, because the client's own capitals are not the owner's. "ё" becomes "е" and
        /// every kind of dash becomes "-", because the Russian client writes these lines with a real
        /// "ё" and an en dash ("Смерть – как дверь"), and nobody retyping one into the box will get
        /// those two right. Runs of blanks collapse, so a double space costs nothing.</summary>
        internal static string Normalise(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string low = s.ToLowerInvariant();
            StringBuilder b = new StringBuilder(low.Length);
            bool blank = false;
            for (int i = 0; i < low.Length; i++)
            {
                char c = low[i];
                if (c == 'ё') c = 'е';
                else if (c == '\u2010' || c == '\u2011' || c == '\u2012' || c == '\u2013'
                         || c == '\u2014' || c == '\u2015' || c == '\u2212') c = '-';
                else if (c == '\u00A0') c = ' ';

                if (c == ' ' || c == '\t')
                {
                    if (b.Length == 0) continue;             // nothing to separate yet
                    if (blank) continue;
                    blank = true;
                    b.Append(' ');
                    continue;
                }
                blank = false;
                b.Append(c);
            }
            return b.ToString().TrimEnd();
        }

        /// <summary>Does what the game said carry one of the owner's phrases? Substring, not whole
        /// line: the log wraps a bark in a speaker name and a timestamp, and which of those the
        /// client writes has never been read off a real kill here.</summary>
        internal static bool Hits(string said, List<string> triggers)
        {
            if (triggers == null || triggers.Count == 0) return false;
            string hay = Normalise(said);
            if (hay.Length == 0) return false;
            for (int i = 0; i < triggers.Count; i++)
                if (hay.IndexOf(triggers[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        /// <summary>Which channel a line has to be on for a boss bark to be believed.
        ///
        /// The same rule ChatLog.Trusted holds the game's own notices to: the client talking to its
        /// own log (None) or the game writing in the chat box (System). A PLAYER always lands in
        /// Trade, Global, Party, Guild, Local or a whisper, so this is what stops somebody typing
        /// "Death is but a door" in global chat and having the program announce the boss dead.</summary>
        internal static bool CouldBeTheGame(FeedChannel channel)
        {
            return channel == FeedChannel.None || channel == FeedChannel.System;
        }

        /// <summary>What the journal is told about a paste: our own words and counts, never a word
        /// of what was said - the trigger phrases are the game's, but the briefing is the owner's
        /// and the log file is not where his sales copy belongs.</summary>
        internal static string Detail(string which, int lines, int dropped)
        {
            string s = "paste " + which + " lines=" + lines.ToString(CultureInfo.InvariantCulture);
            if (dropped > 0) s += " dropped=" + dropped.ToString(CultureInfo.InvariantCulture);
            return s;
        }
    }

    internal sealed partial class MainForm
    {
        // The owner's two pastes. Off and null on every profile that predates them, which is the
        // safe answer: the program has never written in his party chat unasked before.
        private bool pastePartyFullOn;
        private string pastePartyFullText;      // null = the built-in briefing, "" = say nothing
        private bool pasteBossDeadOn;
        private string pasteBossDeadText;       // null = the built-in line, "" = say nothing
        private string bossLinesText;           // "" = no trigger known, so nothing ever fires

        // Their rows, built by BuildSettingsPastes in Page.SettingsPastes.cs.
        private ShadCheck chkPastePartyFull, chkPasteBossDead;
        private ShadInput panePastePartyFull, panePasteBossDead, paneBossLines;

        /// <summary>A bark heard twice inside this is one death. The log tail re-reads its last
        /// block after the file is reopened, and the boss may repeat a line; neither is a second
        /// kill. Minutes, because a trial run is longer than that.</summary>
        private const int BossPasteQuietMs = 120000;

        // Watcher thread only, like distrustSaid above it.
        private DateTime bossPasteSaid = DateTime.MinValue;

        /// <summary>The party filled. Called from ApplyInviteAction, on the watcher's path, beside
        /// AnnouncePartyFull - the engine raises PartyFilled once a round, so this counts nothing of
        /// its own.</summary>
        private void SayPartyFullPaste()
        {
            if (!pastePartyFullOn) return;
            SayPaste("party full", Pastes.TextOr(pastePartyFullText, Pastes.PartyFullDefault));
        }

        /// <summary>One line of the game's log, asked whether the boss has just died. Returns true
        /// when it fired, which is what the suite reads. Watcher thread.</summary>
        internal bool HearBossLine(string raw, FeedChannel channel, string headerLevel, DateTime now)
        {
            if (!pasteBossDeadOn) return false;
            // Somebody speaking is never the boss dying, whatever he typed.
            if (!Pastes.CouldBeTheGame(channel)) return false;
            // Under the client's own header, like every other line believed by shape alone.
            if (headerLevel != "INFO") return false;
            if (!Pastes.Hits(raw, Pastes.Triggers(bossLinesText))) return false;

            double since = (now - bossPasteSaid).TotalMilliseconds;
            if (since >= 0 && since < BossPasteQuietMs) return false;
            bossPasteSaid = now;

            SayPaste("boss dead", Pastes.TextOr(pasteBossDeadText, Pastes.BossDeadDefault));
            return true;
        }

        // The one road both pastes take: cut, journal, and into the sender's inbox in order.
        private void SayPaste(string which, string text)
        {
            int dropped;
            List<string> lines = Pastes.PartyLines(text, out dropped);
            if (lines.Count == 0) return;                   // "" is his own "say nothing"
            J(Journal.Say, Pastes.Detail(which, lines.Count, dropped));
            for (int i = 0; i < lines.Count; i++) PostChatLine(lines[i]);
        }
    }
}
