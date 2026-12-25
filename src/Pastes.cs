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
// The boss triggers now SHIP FILLED, with FRAGMENTS of Zarokh's own death lines - the group
// `ZarokhBoss_Death` off poe2db, six lines and not five (the sixth, `_Sorc`, is spoken to one class
// only, so a single kill writes ONE of the six into the log, never all six). They are still only
// DEFAULTS: the owner's box overrides them and "" in it is his own "never fire", so he can add what
// a real kill actually wrote.
//
// Why fragments and not the whole sentences, from that same table:
//   1. One comma out of place in a whole sentence and the trigger never fires. GGG's own "forseen",
//      with one "e", is how easily that happens - we keep the typo in the fragment and keep the
//      fragment short.
//   2. THE REASON THE LIST IS PICKED THIS WAY: Zarokh also speaks from the decorative hourglass in
//      the HIDEOUT - the group `ZarokhHourglassHideout` repeats "The hour grows late.", "Eternity
//      awaits you.", "Time distorts.", "Your fate binds you." A careless fragment would post the
//      briefing into the party while the owner is standing in his hideout. The death group does not
//      overlap the hideout group, so every fragment below is taken ONLY from the death group and
//      only where it is unique to it. A bare "Ugh" is NOT taken: `ZarokhBoss_Knockdown` opens with
//      "Ugh... a temporary setback!" and the boss is not dead there.
// Each fragment is also CONTIGUOUS - the list matches one phrase at a time (Hits/Triggers, an OR of
// substrings), so "sand" and "runs out" cannot be asked for as a pair; "my sand" carries that line
// on its own and "sands shift" the next, without the ellipses nobody retypes correctly.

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

        /// <summary>The fragments of Zarokh's death lines, one a line: the owner's DEFAULT list, not
        /// a constant behind his back - the box overrides it and his own "" is "never fire". English
        /// first (the client the lines were datamined from), then the Russian ones.
        ///
        /// BOTH sixes are verbatim (2026-12-24): the owner supplied poe2db's own table in English
        /// and then in Russian, and all six Russian fragments turned out to match the client's real
        /// strings word for word - they were written from a retelling and the retelling was right.
        /// The English six keep GGG's own typo, "forseen". The owner's own client is ENGLISH; the
        /// Russian six are carried for whoever plays on a Russian one.
        ///
        /// Every one of them is unique to `ZarokhBoss_Death` - none is in `ZarokhHourglassHideout`
        /// or in `ZarokhBoss_Knockdown` (see the header).</summary>
        internal const string BossLinesDefault =
            "overthrow your fate\r\n"
            + "had forseen\r\n"
            + "it is not my time\r\n"
            + "my sand\r\n"
            + "sands shift\r\n"
            + "would have made a worthy\r\n"
            + "бросать вызов судьбе\r\n"
            + "предначертано иное\r\n"
            + "час ещё не настал\r\n"
            + "крупицы моего песка\r\n"
            + "пески приходят в движение\r\n"
            + "вышла достойная";

        /// <summary>How long the briefing waits after the party fills, in seconds, until the owner
        /// says otherwise. His own order: the spam stops first, the paste follows a moment later.
        /// Not zero by default: the stop reason has to be read before a block of sales copy starts
        /// typing over it.</summary>
        internal const int PartyFullDelayDefault = 3;

        /// <summary>The bounds of that field. 0 is "right after the stop" and never before it - the
        /// stop is applied on the action, the paste on a later pass (MainForm PollPartyFullPaste).
        /// The cap is a minute: past that the newcomers have stopped reading.</summary>
        internal const int PartyFullDelayMin = 0;
        internal const int PartyFullDelayMax = 60;

        /// <summary>The owner's number, held inside the bounds. A profile written by hand cannot
        /// arm a briefing for an hour.</summary>
        internal static int ClampDelay(int seconds)
        {
            if (seconds < PartyFullDelayMin) return PartyFullDelayMin;
            if (seconds > PartyFullDelayMax) return PartyFullDelayMax;
            return seconds;
        }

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
            return HitOrNull(said, triggers) != null;
        }

        /// <summary>The same question, answered with WHICH phrase matched, or null for none.
        /// The journal names it: with a dozen fragments in the box, "the boss paste went out"
        /// does not say whether the right one fired or a careless one caught a passing line.</summary>
        internal static string HitOrNull(string said, List<string> triggers)
        {
            if (triggers == null || triggers.Count == 0) return null;
            string hay = Normalise(said);
            if (hay.Length == 0) return null;
            for (int i = 0; i < triggers.Count; i++)
                if (hay.IndexOf(triggers[i], StringComparison.Ordinal) >= 0) return triggers[i];
            return null;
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
        internal static string ArmedDetail(int seconds)
        {
            return "paste party full armed in="
                + seconds.ToString(CultureInfo.InvariantCulture) + "s";
        }

        /// <summary>What the journal is told about a paste: our own words and counts.</summary>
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
        private string bossLinesText;           // null = the built-in fragments; "" = never fires

        // How long the briefing waits after the party fills: the owner's field, the mirror of
        // RunCfg.PastePartyFullDelaySec, held inside Pastes.ClampDelay at every seam.
        private int pastePartyFullDelaySec = Pastes.PartyFullDelayDefault;

        // The ONE briefing a round may have waiting, as the UTC moment it is due; DateTime.MinValue
        // is "nothing pending". Written by the watcher (armed on PartyFilled, fired on a later pass)
        // and by the UI thread (Stop, Start and closing drop it), so it is only ever touched inside
        // pastePendingGate - a briefing fired into the NEXT round is the one outcome worse than no
        // briefing at all.
        private readonly object pastePendingGate = new object();
        private DateTime pastePartyFullDueAt = DateTime.MinValue;

        // Their rows, built by BuildSettingsPastes in Page.SettingsPastes.cs.
        private ShadCheck chkPastePartyFull, chkPasteBossDead;
        private HotkeyBox hkPasteFull, hkPasteBoss;
        private ShadInput panePastePartyFull, panePasteBossDead, paneBossLines;
        private ShadNumeric numPastePartyFullDelay;

        /// <summary>The party filled: note WHEN the briefing is due, and return. Called from
        /// ApplyInviteAction, which has applied the engine's StopCycle first - so the stop stands in
        /// the status line before this is called at all, and nothing here types, waits or sleeps on
        /// the watcher's thread. With the box clear nothing is armed.</summary>
        private void ArmPartyFullPaste(DateTime now)
        {
            if (!pastePartyFullOn) return;
            int wait = Pastes.ClampDelay(pastePartyFullDelaySec);
            lock (pastePendingGate) { pastePartyFullDueAt = now.AddSeconds(wait); }
            J(Journal.Say, Pastes.ArmedDetail(wait));
        }

        /// <summary>Forget a briefing that has not been said yet: the owner's Stop, a new round, and
        /// the window closing. Not hung on StopMacro - the engine's own stop at the full party goes
        /// through StopMacro too (MainForm.Sender.cs ShowStop), and that is the very briefing this
        /// guards.</summary>
        private void DropPartyFullPaste(string why)
        {
            bool had;
            lock (pastePendingGate)
            {
                had = pastePartyFullDueAt != DateTime.MinValue;
                pastePartyFullDueAt = DateTime.MinValue;
            }
            if (had) J(Journal.Say, "paste party full dropped: " + why);
        }

        /// <summary>Is the briefing due? Asked on the watcher's own pass, beside PollPanel, so the
        /// wait costs no thread and no timer of its own. A delay of 0 is due on the NEXT pass and
        /// never on the action itself - which is what keeps the stop in front of it.</summary>
        private void PollPartyFullPaste(DateTime now)
        {
            lock (pastePendingGate)
            {
                if (pastePartyFullDueAt == DateTime.MinValue) return;
                if (now < pastePartyFullDueAt) return;
                pastePartyFullDueAt = DateTime.MinValue;
            }
            SayPartyFullPaste();
        }

        /// <summary>A bark heard twice inside this is one death. The log tail re-reads its last
        /// block after the file is reopened, and the boss may repeat a line; neither is a second
        /// kill. Minutes, because a trial run is longer than that.</summary>
        private const int BossPasteQuietMs = 120000;

        // Watcher thread only, like distrustSaid above it.
        private DateTime bossPasteSaid = DateTime.MinValue;

        /// <summary>The party filled. Called from ApplyInviteAction, on the watcher's path, beside
        /// AnnouncePartyFull - the engine raises PartyFilled once a round, so this counts nothing of
        /// its own.</summary>
        /// A press is NOT one press. Windows repeats a global hotkey while the key is held, and a
        /// paste is six messages, so the first release of this bind sent them in a flood: 35 presses
        /// in three minutes, some 0.2 s apart, the queue going stale behind them (the owner, 2026-12-25).
        /// So a paste said by hand holds its own key quiet for a while afterwards. Shorter than the
        /// boss bark's two minutes, because a second DELIBERATE press is a thing he may really want -
        /// but long enough that a held key, a double tap or a stuck key cannot reach the party.
        private const int ByHandQuietMs = 15000;
        private DateTime fullSaidByHand = DateTime.MinValue;
        private DateTime bossSaidByHand = DateTime.MinValue;

        /// <summary>A bind was pressed. The automatic switch is NOT consulted: it says whether the
        /// program speaks by itself, not whether the owner may. Everything else is the ordinary road:
        /// an empty box still says so in the journal, and the strict window test still refuses to
        /// type into anything that is not the game.</summary>
        private void SayPasteByHand(string which)
        {
            bool boss = which == "boss dead";
            DateTime now = DateTime.UtcNow;
            DateTime last = boss ? bossSaidByHand : fullSaidByHand;
            double since = (now - last).TotalMilliseconds;
            if (last != DateTime.MinValue && since >= 0 && since < ByHandQuietMs)
            {
                // Said out loud, because a key that does nothing is the other half of this defect:
                // he has to be able to see WHY the paste did not go out.
                J(Journal.Say, "paste " + which + " by the bind held back: "
                    + ((int)(since / 1000.0)).ToString(CultureInfo.InvariantCulture)
                    + " s since the last one, the key stays quiet for "
                    + (ByHandQuietMs / 1000).ToString(CultureInfo.InvariantCulture) + " s");
                return;
            }
            if (boss) bossSaidByHand = now; else fullSaidByHand = now;

            J(Journal.Say, "paste " + which + " asked for by the bind");
            if (boss)
            {
                bossPasteSaid = DateTime.UtcNow;
                SayPaste("boss dead", Pastes.TextOr(pasteBossDeadText, Pastes.BossDeadDefault));
            }
            else
            {
                // A briefing said by hand also cancels one that was waiting, or the party would
                // hear it twice - once now and once when the delay runs out.
                DropPartyFullPaste("said by the bind");
                SayPaste("party full", Pastes.TextOr(pastePartyFullText, Pastes.PartyFullDefault));
            }
        }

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
            string fired = Pastes.HitOrNull(raw, Pastes.Triggers(bossLinesText));
            if (fired == null) return false;

            // A second kill inside the quiet window says so. Silence here reads exactly like a
            // trigger that never matched, which is the wrong half-hour to spend looking.
            double since = (now - bossPasteSaid).TotalMilliseconds;
            if (since >= 0 && since < BossPasteQuietMs)
            {
                J(Journal.Say, "paste boss dead held back: \"" + fired + "\" fired again "
                    + ((int)(since / 1000.0)).ToString(CultureInfo.InvariantCulture)
                    + " s after the last one");
                return false;
            }
            bossPasteSaid = now;

            J(Journal.Say, "paste boss dead: the phrase \"" + fired + "\" matched");

            SayPaste("boss dead", Pastes.TextOr(pasteBossDeadText, Pastes.BossDeadDefault));
            return true;
        }

        // The one road both pastes take: cut, journal, and into the sender's inbox in order.
        private void SayPaste(string which, string text)
        {
            int dropped;
            List<string> lines = Pastes.PartyLines(text, out dropped);
            if (lines.Count == 0)
            {
                // "" is his own "say nothing" - and the journal has to SAY that is what happened.
                // A paste that goes missing without a word reads exactly like one a bug dropped,
                // which is the half-hour the owner would spend looking for the bug.
                J(Journal.Say, "paste " + which + " not said: the box is empty");
                return;
            }
            J(Journal.Say, Pastes.Detail(which, lines.Count, dropped));
            // Direct, not Engine. Both pastes are said AFTER the thing that stopped the cycle - the
            // briefing after the full-party stop, the boss line after the run - and an Engine line
            // queued with no job desired is only served while "type when stopped" is ticked
            // (ChatSender.ServableLocked). These are the owner's own party lines, like the
            // overlay's, so they are typed whatever the cycle is doing.
            for (int i = 0; i < lines.Count; i++) PostPasteLine(lines[i]);
        }
    }
}
