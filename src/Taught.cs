using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Security;
using System.Text;

namespace PoeChatMacro
{
    // The owner's corrections, taught from the overlay one word or one pair of
    // words at a time. The layer is read BEFORE the model and the six word
    // lists, and beats both. Buy is the green side; the rest are red.
    internal enum TaughtSide { Buy, Junk, Thanks, SellingToMe }

    internal enum TaughtAdd { Added, AlreadyThere, OtherSide }

    // One correction. Immutable: an edit to the layer builds new entries, so a
    // layer already published to the classifying threads never changes under
    // them.
    internal sealed class TaughtEntry
    {
        private readonly string _words;
        private readonly TaughtSide _side;
        private readonly bool _fragment;
        private readonly DateTime _at;
        private readonly string _example;

        private TaughtEntry(string words, TaughtSide side, bool fragment, DateTime at, string example)
        {
            _words = words;
            _side = side;
            _fragment = fragment;
            _at = Storable(at);
            _example = example == null ? "" : example;
        }

        // The time as the JSON date in Settings holds it: whole milliseconds,
        // so a live entry and its reloaded copy are Same. A time within a day
        // of MinValue (a record with no At) is pinned to MinValue in UTC:
        // anything else east of UTC cannot be written back and throws.
        private static DateTime Storable(DateTime at)
        {
            if (at.Kind != DateTimeKind.Utc && at.Ticks < TimeSpan.TicksPerDay)
                return DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
            return new DateTime(at.Ticks - at.Ticks % TimeSpan.TicksPerMillisecond, at.Kind);
        }

        // Lower case, one or two tokens by Classifier.Words, one space apart.
        public string Words { get { return _words; } }
        public TaughtSide Side { get { return _side; } }
        // True: matched anywhere inside the message; false: whole words only.
        public bool Fragment { get { return _fragment; } }
        public DateTime At { get { return _at; } }
        // The message he taught it from, for the list and for undo.
        public string Example { get { return _example; } }

        public bool IsRed { get { return _side != TaughtSide.Buy; } }

        // Null when the selection holds no token or more than two: a longer
        // phrase is a sentence, not a rule, and would never match again.
        // A fragment is also null when the tokeniser would drop a character
        // of it: "'s" would become "s" and catch every "yes" and "pls".
        public static TaughtEntry Make(string selected, TaughtSide side, bool fragment, DateTime at, string example)
        {
            if (selected == null) return null;
            if (side < TaughtSide.Buy || side > TaughtSide.SellingToMe) return null;
            string low = selected.Trim().ToLowerInvariant();
            List<string> tokens = Classifier.Words(low);
            if (tokens.Count == 0 || tokens.Count > 2) return null;
            string words = string.Join(" ", tokens.ToArray());
            if (fragment && words != string.Join(" ", low.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)))
                return null;
            return new TaughtEntry(words, side, fragment, at, example);
        }

        public TaughtEntry WithSide(TaughtSide side)
        {
            return new TaughtEntry(_words, side, _fragment, _at, _example);
        }
    }

    // How an entry is stored in Settings. DataContractJsonSerializer runs no
    // field initialisers, so anything here may arrive null or zero from an
    // older or hand-edited file; ToEntry turns whatever is not a valid entry
    // into null instead of an exception.
    [DataContract]
    internal sealed class TaughtRecord
    {
        [DataMember] public string Words;
        [DataMember] public int Side;
        [DataMember] public bool Fragment;
        [DataMember] public DateTime At;
        [DataMember] public string Example;

        public TaughtEntry ToEntry()
        {
            return TaughtEntry.Make(Words, (TaughtSide)Side, Fragment, At, Example);
        }

        public static TaughtRecord FromEntry(TaughtEntry e)
        {
            if (e == null) return null;
            TaughtRecord r = new TaughtRecord();
            r.Words = e.Words;
            r.Side = (int)e.Side;
            r.Fragment = e.Fragment;
            r.At = e.At;
            r.Example = e.Example;
            return r;
        }
    }

    // What the overlay shows before he confirms a correction: how many of
    // the recent whispers it catches, and which verdicts it would flip.
    internal sealed class TaughtPreview
    {
        public int Total;                              // M: messages looked at
        public int Caught;                             // N: messages the candidate matches
        public string[] Examples = new string[0];      // up to MaxExamples of those
        public int Changed;                            // verdicts that would differ
        public Dictionary<string, int> Flips = new Dictionary<string, int>();   // "JUNK→BUY" -> count
    }

    internal static class Taught
    {
        public const int MaxExamples = 5;

        // A fragment this short sits inside too many words: "го" as a
        // fragment catches "город" and "много".
        public const int ShortFragmentLength = 4;

        // ------------------------------------------------ matching

        // Red beats green whatever their age; among the matches of the
        // winning side the latest correction decides. Only the message itself
        // is read - the layer is about these words, not the conversation.
        public static bool TryMatch(IList<TaughtEntry> layer, string text, out Verdict verdict, out TaughtEntry hit)
        {
            verdict = new Verdict(ChatLabel.Junk, TopicId.None);
            hit = null;
            if (layer == null || layer.Count == 0 || text == null) return false;

            List<string> tokens = Classifier.Words(text.Trim().ToLowerInvariant());
            string joined = string.Join(" ", tokens.ToArray());
            TaughtEntry red = null;
            TaughtEntry green = null;
            for (int i = 0; i < layer.Count; i++)
            {
                TaughtEntry e = layer[i];
                if (e == null || !Matches(e, tokens, joined)) continue;
                if (e.IsRed) red = Later(red, e);
                else green = Later(green, e);
            }
            hit = red != null ? red : green;
            if (hit == null) return false;
            verdict = new Verdict(LabelOf(hit.Side), TopicId.None);
            return true;
        }

        // Selling to me reads as Junk, as its list does in Classifier.Core.
        public static ChatLabel LabelOf(TaughtSide side)
        {
            switch (side)
            {
                case TaughtSide.Buy: return ChatLabel.Buy;
                case TaughtSide.Thanks: return ChatLabel.Thanks;
                default: return ChatLabel.Junk;
            }
        }

        // On equal times the one further down the layer wins: it was added later.
        private static TaughtEntry Later(TaughtEntry best, TaughtEntry e)
        {
            return best == null || e.At >= best.At ? e : best;
        }

        // A fragment is looked for in the message's tokens joined by single
        // spaces: the same cut the entry was made with, so a two-token
        // fragment taught from "есть, место" finds "есть место" again.
        private static bool Matches(TaughtEntry e, List<string> tokens, string joined)
        {
            if (string.IsNullOrEmpty(e.Words)) return false;
            if (e.Fragment) return joined.IndexOf(e.Words, StringComparison.Ordinal) >= 0;

            int gap = e.Words.IndexOf(' ');
            if (gap < 0) return tokens.Contains(e.Words);
            string a = e.Words.Substring(0, gap);
            string b = e.Words.Substring(gap + 1);
            for (int i = 0; i + 1 < tokens.Count; i++)
                if (tokens[i] == a && tokens[i + 1] == b) return true;
            return false;
        }

        private static bool Matches(TaughtEntry e, string text)
        {
            List<string> tokens = Classifier.Words((text == null ? "" : text).Trim().ToLowerInvariant());
            return Matches(e, tokens, string.Join(" ", tokens.ToArray()));
        }

        // ------------------------------------------------ edits (always a new array)

        public static TaughtEntry[] Add(IList<TaughtEntry> layer, TaughtEntry entry, out TaughtAdd outcome)
        {
            TaughtEntry[] copy = Copy(layer);
            outcome = TaughtAdd.AlreadyThere;
            if (entry == null) return copy;
            for (int i = 0; i < copy.Length; i++)
            {
                TaughtEntry e = copy[i];
                if (e != null && e.Words == entry.Words && e.Side == entry.Side && e.Fragment == entry.Fragment)
                    return copy;
            }
            if (OtherSideOf(copy, entry) != null)
            {
                outcome = TaughtAdd.OtherSide;
                return copy;
            }
            outcome = TaughtAdd.Added;
            TaughtEntry[] grown = new TaughtEntry[copy.Length + 1];
            Array.Copy(copy, grown, copy.Length);
            grown[copy.Length] = entry;
            return grown;
        }

        // The entry with the same words on another side - the one the
        // interface offers to move when Add answers OtherSide.
        public static TaughtEntry OtherSideOf(IList<TaughtEntry> layer, TaughtEntry entry)
        {
            if (layer == null || entry == null) return null;
            for (int i = 0; i < layer.Count; i++)
            {
                TaughtEntry e = layer[i];
                if (e != null && e.Words == entry.Words && e.Side != entry.Side) return e;
            }
            return null;
        }

        // The time stays: a move corrects the side, not when it was taught.
        public static TaughtEntry[] Move(IList<TaughtEntry> layer, TaughtEntry entry, TaughtSide side)
        {
            TaughtEntry[] copy = Copy(layer);
            for (int i = 0; i < copy.Length; i++)
                if (Same(copy[i], entry)) copy[i] = copy[i].WithSide(side);
            return copy;
        }

        public static TaughtEntry[] Remove(IList<TaughtEntry> layer, TaughtEntry entry)
        {
            List<TaughtEntry> keep = new List<TaughtEntry>();
            if (layer != null)
                for (int i = 0; i < layer.Count; i++)
                    if (!Same(layer[i], entry)) keep.Add(layer[i]);
            return keep.ToArray();
        }

        // By value, so an entry from a reloaded layer is the same correction.
        public static bool Same(TaughtEntry a, TaughtEntry b)
        {
            if (a == null || b == null) return false;
            return a.Words == b.Words && a.Side == b.Side && a.Fragment == b.Fragment
                && a.At == b.At && a.Example == b.Example;
        }

        public static bool ShortFragment(TaughtEntry e)
        {
            return e != null && e.Fragment && e.Words.Length < ShortFragmentLength;
        }

        private static TaughtEntry[] Copy(IList<TaughtEntry> layer)
        {
            if (layer == null) return new TaughtEntry[0];
            TaughtEntry[] copy = new TaughtEntry[layer.Count];
            layer.CopyTo(copy, 0);
            return copy;
        }

        // ------------------------------------------------ storage

        public static TaughtRecord[] Save(IList<TaughtEntry> layer)
        {
            List<TaughtRecord> rs = new List<TaughtRecord>();
            if (layer != null)
                for (int i = 0; i < layer.Count; i++)
                    if (layer[i] != null) rs.Add(TaughtRecord.FromEntry(layer[i]));
            return rs.ToArray();
        }

        // Whatever does not make a valid entry is dropped, never thrown on.
        public static TaughtEntry[] Load(TaughtRecord[] records)
        {
            List<TaughtEntry> es = new List<TaughtEntry>();
            if (records != null)
                for (int i = 0; i < records.Length; i++)
                {
                    if (records[i] == null) continue;
                    TaughtEntry e = records[i].ToEntry();
                    if (e != null) es.Add(e);
                }
            return es.ToArray();
        }

        // ------------------------------------------------ preview and conflict

        // after(msg) is the layer with the candidate in it where that layer
        // matches, and today's verdict everywhere else. "before" must be the
        // program's verdict as it stands, existing layer included.
        public static TaughtPreview Preview(IList<TaughtEntry> layer, TaughtEntry candidate,
            IList<string> corpus, Func<string, Verdict> before)
        {
            if (candidate == null) throw new ArgumentNullException("candidate");
            if (before == null) throw new ArgumentNullException("before");
            TaughtPreview p = new TaughtPreview();
            if (corpus == null) return p;

            TaughtEntry[] with = Plus(layer, candidate);
            List<string> examples = new List<string>();
            for (int i = 0; i < corpus.Count; i++)
            {
                string msg = corpus[i];
                if (msg == null) continue;
                p.Total++;
                if (Matches(candidate, msg))
                {
                    p.Caught++;
                    if (examples.Count < MaxExamples) examples.Add(msg);
                }
                Verdict was = before(msg);
                Verdict now;
                TaughtEntry hit;
                if (!TryMatch(with, msg, out now, out hit)) now = was;
                if (now.Label == was.Label && TopicId.Same(now.Topic, was.Topic)) continue;
                p.Changed++;
                string key = DecisionLog.LabelText(was.Label, was.Topic) + "\u2192"
                    + DecisionLog.LabelText(now.Label, now.Topic);
                p.Flips[key] = p.Flips.ContainsKey(key) ? p.Flips[key] + 1 : 1;
            }
            p.Examples = examples.ToArray();
            return p;
        }

        // The layer with the candidate appended, whatever Add would say: the
        // preview shows the candidate's effect even where Add would refuse it.
        private static TaughtEntry[] Plus(IList<TaughtEntry> layer, TaughtEntry candidate)
        {
            TaughtEntry[] copy = Copy(layer);
            TaughtEntry[] with = new TaughtEntry[copy.Length + 1];
            Array.Copy(copy, with, copy.Length);
            with[copy.Length] = candidate;
            return with;
        }

        // False when the candidate misses the very message it is taught from
        // (whole words cut from inside words): the interface warns instead
        // of saving a correction that never fires.
        public static bool CatchesSource(TaughtEntry candidate, string source)
        {
            return candidate != null && source != null && Matches(candidate, source);
        }

        // The red entry already in the layer that would beat this green
        // candidate on the very message it is taught from, or null.
        public static TaughtEntry ConflictOnSource(IList<TaughtEntry> layer, TaughtEntry candidate, string source)
        {
            if (candidate == null || candidate.IsRed) return null;
            // A candidate that misses its own message is not blocked by
            // anything; CatchesSource is the warning for that.
            if (!CatchesSource(candidate, source)) return null;
            Verdict v;
            TaughtEntry hit;
            if (!TryMatch(Plus(layer, candidate), source, out v, out hit)) return null;
            return hit != null && hit.IsRed ? hit : null;
        }

        // ------------------------------------------------ the corpus

        // Whisper texts, without nicknames, from the CHAT lines of the last
        // `days` journals (today included, by the date in the file name),
        // newest first, at most `cap`. Best effort: a file that cannot be
        // read - today's is being appended to, another may be locked - is
        // skipped, never thrown on.
        public static string[] ReadCorpus(string logsDir, int days, DateTime today, int cap)
        {
            List<string> texts = new List<string>();
            if (string.IsNullOrEmpty(logsDir) || days <= 0 || cap <= 0) return texts.ToArray();

            List<KeyValuePair<DateTime, string>> files = JournalFiles(logsDir, days, today);
            for (int f = 0; f < files.Count && texts.Count < cap; f++)
            {
                string[] lines = ReadShared(files[f].Value);
                for (int i = lines.Length - 1; i >= 0 && texts.Count < cap; i--)
                {
                    string text = ChatText(lines[i]);
                    if (text != null) texts.Add(text);
                }
            }
            return texts.ToArray();
        }

        // journal-yyyy-MM-dd.txt within the window, newest day first.
        private static List<KeyValuePair<DateTime, string>> JournalFiles(string dir, int days, DateTime today)
        {
            List<KeyValuePair<DateTime, string>> found = new List<KeyValuePair<DateTime, string>>();
            string[] paths;
            try
            {
                if (!Directory.Exists(dir)) return found;
                paths = Directory.GetFiles(dir, "journal-*.txt");
            }
            catch (IOException) { return found; }
            catch (UnauthorizedAccessException) { return found; }
            catch (ArgumentException) { return found; }
            catch (NotSupportedException) { return found; }

            DateTime last = today.Date;
            DateTime first = last.AddDays(1 - days);
            for (int i = 0; i < paths.Length; i++)
            {
                // "*.txt" also matches "*.txtold" on Windows; only the real
                // journals count.
                if (!string.Equals(Path.GetExtension(paths[i]), ".txt", StringComparison.OrdinalIgnoreCase)) continue;
                string name = Path.GetFileNameWithoutExtension(paths[i]);
                DateTime day;
                if (!DateTime.TryParseExact(name, "'journal-'yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out day)) continue;
                if (day < first || day > last) continue;
                found.Add(new KeyValuePair<DateTime, string>(day, paths[i]));
            }
            found.Sort(delegate(KeyValuePair<DateTime, string> a, KeyValuePair<DateTime, string> b)
            {
                return b.Key.CompareTo(a.Key);
            });
            return found;
        }

        // "HH:mm:ss.f CHAT    | Name: text" -> "text", anything else -> null.
        // The name runs to the first ": " - a PoE name holds neither a space
        // nor a colon, while the text may hold both.
        private static string ChatText(string line)
        {
            if (line == null) return null;
            int bar = line.IndexOf(" | ", StringComparison.Ordinal);
            if (bar < 0) return null;
            string head = line.Substring(0, bar).TrimEnd();
            int space = head.LastIndexOf(' ');
            string kind = space < 0 ? head : head.Substring(space + 1);
            if (kind != Journal.Chat) return null;
            string detail = line.Substring(bar + 3);
            int colon = detail.IndexOf(": ", StringComparison.Ordinal);
            if (colon <= 0) return null;
            string text = detail.Substring(colon + 2);
            return text.Trim().Length == 0 ? null : text;
        }

        private static string[] ReadShared(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader sr = new StreamReader(fs, new UTF8Encoding(false)))
                    return sr.ReadToEnd().Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
            catch (SecurityException) { return new string[0]; }
            catch (ArgumentException) { return new string[0]; }
            catch (NotSupportedException) { return new string[0]; }
        }
    }
}
