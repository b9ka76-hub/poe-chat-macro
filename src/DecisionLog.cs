using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace PoeChatMacro
{
    // One decision, as it happened. The watcher thread builds these; the UI
    // thread only reads the rendered strings back out, so nothing here touches
    // WinForms and every column is testable without a window.
    internal struct Decision
    {
        public bool Gateway;      // the model answered
        public bool Failed;       // the model was asked and could not answer
        public double TookSec;    // negative when there is nothing to measure
    }

    // The same decision with its fields kept apart, next to the line they were
    // formatted into. Add builds one per line, so Entries[i] is Lines[i], under
    // the same cap. The feed paints its columns from these; the line itself,
    // the file and every test that reads them are untouched. Immutable: the UI
    // reads a snapshot outside the lock.
    internal sealed class DecisionEntry
    {
        public const string GameLabel = "GAME";      // LogGameSaid: the game, the screen, Telegram

        public readonly DateTime When;
        public readonly double GapSec;     // since the previous decision; negative for the first one
        public readonly double TookSec;    // negative when there is nothing to measure
        public readonly bool Gateway;      // true: the model answered (gw); false: the word list (wl)
        public readonly bool Failed;       // the model was asked and could not answer
        public readonly string Label;      // BUY, QUESTION:LEVEL ... or GAME
        public readonly string Name;       // the player; empty on a GAME row
        public readonly string Whisper;    // what he wrote; on a GAME row the source: "screen", "telegram" ...
        public readonly string Action;     // exactly as Add got it, a context marker included
        public readonly int Context;       // K of a trailing " [+K ctx]", 0 when there is none
        public readonly string Line;       // the formatted line, byte for byte what Lines holds

        public DecisionEntry(DateTime when, double gapSec, double tookSec, bool gateway, bool failed,
                             string label, string name, string whisper, string action, string line)
        {
            When = when;
            GapSec = gapSec;
            TookSec = tookSec;
            Gateway = gateway;
            Failed = failed;
            Label = label ?? "";
            Name = name ?? "";
            Whisper = whisper ?? "";
            Action = action ?? "";
            Context = ContextOf(Action);
            Line = line ?? "";
        }

        public bool Game { get { return Label == GameLabel; } }

        // LogDecision appends " [+K ctx]" when a decision read K earlier
        // whispers with this one. Anything else that merely looks like it is
        // left alone.
        private const string CtxOpen = " [+";
        private const string CtxClose = " ctx]";

        public static int ContextOf(string action)
        {
            int k;
            return ContextAt(action, out k) >= 0 ? k : 0;
        }

        public static string WithoutContext(string action)
        {
            int k;
            int at = ContextAt(action, out k);
            return at >= 0 ? action.Substring(0, at) : (action ?? "");
        }

        // Where the marker starts, or -1 when the action does not end in one.
        private static int ContextAt(string action, out int k)
        {
            k = 0;
            if (string.IsNullOrEmpty(action) || !action.EndsWith(CtxClose, StringComparison.Ordinal)) return -1;
            int at = action.LastIndexOf(CtxOpen, StringComparison.Ordinal);
            if (at < 0) return -1;
            int from = at + CtxOpen.Length;
            int to = action.Length - CtxClose.Length;
            if (to <= from) return -1;
            if (!int.TryParse(action.Substring(from, to - from), NumberStyles.None,
                              CultureInfo.InvariantCulture, out k)) { k = 0; return -1; }
            return at;
        }
    }

    // A rolling log of what the classifier decided, newest line last. The owner
    // watches this while he spams: a silent fallback to the word list is the
    // thing it exists to make loud.
    internal sealed class DecisionLog
    {
        public const int MaxEntries = 200;
        public const int HealthWindow = 20;
        public const int WhisperWidth = 24;

        private readonly object _gate = new object();
        private readonly List<string> _lines = new List<string>();
        private readonly List<Decision> _stats = new List<Decision>();
        private readonly List<DecisionEntry> _entries = new List<DecisionEntry>();
        private DateTime _last;
        private bool _hasLast;

        public int Count { get { lock (_gate) { return _lines.Count; } } }

        // Returns the rendered line so the caller can also append it to disk.
        public string Add(DateTime when, double tookSec, bool gateway, bool failed,
                          string label, string name, string whisper, string action)
        {
            lock (_gate)
            {
                double gap = _hasLast ? (when - _last).TotalSeconds : -1.0;
                _last = when;
                _hasLast = true;

                string line = Format(when, gap, tookSec, gateway, label, name, whisper, action);
                _lines.Add(line);

                Decision d = new Decision();
                d.Gateway = gateway;
                d.Failed = failed;
                d.TookSec = tookSec;
                _stats.Add(d);

                _entries.Add(new DecisionEntry(when, gap, tookSec, gateway, failed,
                                               label, name, whisper, action, line));

                // Cap in memory: the oldest line goes, the newest stays visible.
                while (_lines.Count > MaxEntries) _lines.RemoveAt(0);
                while (_stats.Count > MaxEntries) _stats.RemoveAt(0);
                while (_entries.Count > MaxEntries) _entries.RemoveAt(0);

                return line;
            }
        }

        public string[] Lines
        {
            get { lock (_gate) { return _lines.ToArray(); } }
        }

        // The same decisions as Lines, field by field, oldest first: index i
        // here is index i there. A copy, so the UI can read it outside the lock.
        public DecisionEntry[] Entries
        {
            get { lock (_gate) { return _entries.ToArray(); } }
        }

        public string Text
        {
            get { return string.Join("\r\n", Lines); }
        }

        // The point of the feature. Four states: the switch, the gate, and the
        // last 20 decisions.
        //
        // shut is GatewayGate.Open - the gateway has been shut out and the word
        // list is deciding alone. It has to be asked, because a shut-out
        // gateway leaves NO mark in the decisions: ClassifyWhisper reports
        // those as neither an answer nor a failure on purpose, so that the feed
        // does not read "failed=yes" on every whisper for five minutes. Counted
        // alone, twenty quiet decisions emptied the window and the line went
        // back to "no decisions yet" - the owner's one indicator that the
        // gateway he pays for is dead, saying that nothing had happened yet
        // (E2E G5, tests\E2EGatewayScenarios.cs).
        public string Health(bool apiOn, bool shut)
        {
            if (!apiOn) return "word list (gateway off)";
            if (shut) return "gateway unreachable - using the word list";

            int ok = 0, errs = 0;
            double sum = 0.0;
            lock (_gate)
            {
                int from = _stats.Count > HealthWindow ? _stats.Count - HealthWindow : 0;
                for (int i = from; i < _stats.Count; i++)
                {
                    if (_stats[i].Failed) errs++;
                    if (_stats[i].Gateway && _stats[i].TookSec >= 0)
                    {
                        ok++;
                        sum += _stats[i].TookSec;
                    }
                }
            }

            if (ok == 0 && errs == 0) return "gateway on - no decisions yet";
            if (ok == 0) return "gateway unreachable - using the word list";

            double avg = sum / ok;
            return "gateway ok - " + avg.ToString("0.0", CultureInfo.InvariantCulture)
                 + "s avg - " + errs + (errs == 1 ? " error" : " errors");
        }

        public void Clear()
        {
            lock (_gate)
            {
                _lines.Clear();
                _stats.Clear();
                _entries.Clear();
                _hasLast = false;
            }
        }

        // ---------------------------------------------------------- rendering

        // 14:37:12  +28s  1.3s  gw  BUY             Taleron   "го"   -> invite 3/5
        // A negative gap or duration means "nothing to show", not zero.
        public static string Format(DateTime when, double gapSec, double tookSec, bool gateway,
                                    string label, string name, string whisper, string action)
        {
            return when.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
                 + "  " + Center(Gap(gapSec), 4)
                 + "  " + Center(Took(tookSec), 4)
                 + "  " + (gateway ? "gw" : "wl")
                 + "  " + Pad(label, 16)
                 + Pad(name, 10)
                 + Pad("\"" + Truncate(whisper, WhisperWidth) + "\"", 21)
                 + "-> " + Clean(action);
        }

        public static string LabelText(ChatLabel label, string topic)
        {
            string s = label.ToString().ToUpperInvariant();
            string id = TopicId.Norm(topic);
            if (label == ChatLabel.Question && id.Length > 0)
                s += ":" + id.ToUpperInvariant();
            return s;
        }

        // How long the party took to fill, for the line above the feed.
        // Empty while it has not filled: an empty space says "not yet" more
        // honestly than a zero does.
        // The run clock under the decision feed. It says three different things
        // with one number: the run is on, the run is over, or the party filled -
        // and it is the same clock in all three, started by Start.
        public static string Clock(double seconds, bool partyFull, bool running)
        {
            if (seconds < 0) return "";
            string t = Mmss(seconds);
            if (partyFull) return "party full in " + t;
            return running ? "running " + t : "stopped at " + t;
        }

        private static string Mmss(double seconds)
        {
            int total = (int)Math.Round(seconds);
            if (total < 0) total = 0;
            return (total / 60).ToString(CultureInfo.InvariantCulture) + ":"
                + (total % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        // Seconds while they still fit the column, minutes after that.
        private static string Gap(double sec)
        {
            if (sec < 0) return "--";
            int s = (int)Math.Round(sec);
            if (s < 100) return "+" + s.ToString(CultureInfo.InvariantCulture) + "s";
            return "+" + (s / 60).ToString(CultureInfo.InvariantCulture) + "m";
        }

        private static string Took(double sec)
        {
            if (sec < 0) return "--";
            if (sec >= 100) return "99s";
            return sec.ToString("0.0", CultureInfo.InvariantCulture) + "s";
        }

        // A whisper is one line of chat, whatever the sender put in it.
        public static string Truncate(string text, int max)
        {
            string s = Clean(text);
            if (s.Length <= max) return s;
            if (max <= 3) return s.Substring(0, max);
            return s.Substring(0, max - 3) + "...";
        }

        // One line, one space between words: a CRLF left two spaces behind and
        // shifted every column after it.
        private static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder(s.Length);
            bool gap = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\r' || c == '\n' || c == '\t' || c == ' ') { gap = true; continue; }
                if (gap && sb.Length > 0) sb.Append(' ');
                gap = false;
                sb.Append(c);
            }
            return sb.ToString();
        }

        // The same one-line cleaning, for the feed's columns.
        public static string OneLine(string s)
        {
            return Clean(s);
        }

        private static string Pad(string s, int width)
        {
            string t = s == null ? "" : s;
            return t.Length >= width ? t + " " : t.PadRight(width);
        }

        private static string Center(string s, int width)
        {
            string t = s == null ? "" : s;
            if (t.Length >= width) return t;
            int left = (width - t.Length) / 2;
            return new string(' ', left) + t + new string(' ', width - t.Length - left);
        }

        // ---------------------------------------------------------- the file

        public static string FileFor(string dir, DateTime when)
        {
            return System.IO.Path.Combine(dir,
                "decisions-" + when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".txt");
        }

        // Best effort, by design: an evening is nice to have, a run that stops
        // because a folder is read-only is not. Returns false instead of throwing.
        // Several whispers are read at once now, so several threads can land
        // here together. Two appends to one file at the same time is a sharing
        // violation, and the loser's line would simply vanish.
        private static readonly object _file = new object();

        public static bool Append(string dir, DateTime when, string line)
        {
            if (string.IsNullOrEmpty(dir) || line == null) return false;
            lock (_file)
            {
                return AppendOnce(dir, when, line);
            }
        }

        private static bool AppendOnce(string dir, DateTime when, string line)
        {
            if (string.IsNullOrEmpty(dir) || line == null) return false;
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(FileFor(dir, when), line + "\r\n",
                    new System.Text.UTF8Encoding(false));
                return true;
            }
            catch (Exception) { return false; }
        }
    }

    // The gateway on the second machine can go quiet, and then every whisper
    // waited out the whole timeout before the word list decided anyway. After
    // FailuresInARow failures in a row the gate shuts the gateway out: nobody
    // asks it, the word list decides at once, and RetrySeconds later exactly
    // one call goes out as a probe. The probe's answer lets every call ask
    // again; its failure starts another pause. Each change is one line for the
    // journal - one per change, never one per whisper.
    // Pure: the caller passes the clock, nothing here sleeps or reads the time.
    // One lock, because up to ten classify threads ask at once.
    internal sealed class GatewayGate
    {
        public const int FailuresInARow = 2;
        public const double RetrySeconds = 300.0;   // five minutes between probes

        private readonly object _lock = new object();
        private int _failures;        // in a row, counted while the gateway is asked
        private bool _open;           // true: the gateway is shut out
        private DateTime _retryAt;    // when the next probe may go; MinValue while not shut

        // True while the gateway is shut out and the word list decides alone.
        public bool Open { get { lock (_lock) { return _open; } } }

        // When the next probe may go. DateTime.MinValue while nothing is shut.
        public DateTime RetryAt { get { lock (_lock) { return _retryAt; } } }

        // May this call ask the gateway? Not shut: yes, and not as a probe.
        // Shut: no until RetryAt; then exactly one caller hears yes with probe
        // set, and RetryAt moves a whole pause on at once. That keeps the other
        // threads on the word list while the probe is out, and a probe that
        // never reports back cannot keep the gateway shut out for good.
        public bool MayAsk(DateTime now, out bool probe)
        {
            lock (_lock)
            {
                probe = false;
                if (!_open) return true;
                if (now < _retryAt) return false;
                _retryAt = now.AddSeconds(RetrySeconds);
                probe = true;
                return true;
            }
        }

        // The gateway was asked and did not answer; probe is what MayAsk said
        // for this call. Returns the one line for the journal, or "".
        public string Failed(DateTime now, bool probe, string why)
        {
            lock (_lock)
            {
                if (_open)
                {
                    // Already on the wire when the gateway was shut out: the
                    // line has been written and the pause stands.
                    if (!probe) return "";
                    _retryAt = now.AddSeconds(RetrySeconds);
                    return "gateway: still not answering" + Because(why)
                         + " - next try at " + Clock(_retryAt);
                }

                // Not shut - a probe from before a Reset included: an ordinary
                // failure, and it counts.
                _failures++;
                if (_failures < FailuresInARow) return "";
                _open = true;
                _retryAt = now.AddSeconds(RetrySeconds);
                return "gateway: " + FailuresInARow.ToString(CultureInfo.InvariantCulture)
                     + " failures in a row" + Because(why)
                     + " - word list only, next try at " + Clock(_retryAt);
            }
        }

        // The gateway answered - the probe, or any call still on the wire. now
        // is the caller's clock like everywhere here; the line names no time.
        public string Answered(DateTime now)
        {
            lock (_lock)
            {
                bool wasShut = _open;
                ClearUnderLock();
                return wasShut ? "gateway: answering again" : "";
            }
        }

        // A fresh start: nothing counted, nothing shut, no probe awaited.
        public void Reset()
        {
            lock (_lock) { ClearUnderLock(); }
        }

        private void ClearUnderLock()
        {
            _failures = 0;
            _open = false;
            _retryAt = DateTime.MinValue;
        }

        // The reason on one line, in brackets; nothing at all when there is none.
        private static string Because(string why)
        {
            string s = DecisionLog.OneLine(why);
            return s.Length > 0 ? " (" + s + ")" : "";
        }

        private static string Clock(DateTime t)
        {
            return t.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        }
    }
}
