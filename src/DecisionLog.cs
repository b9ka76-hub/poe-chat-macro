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

                // Cap in memory: the oldest line goes, the newest stays visible.
                while (_lines.Count > MaxEntries) _lines.RemoveAt(0);
                while (_stats.Count > MaxEntries) _stats.RemoveAt(0);

                return line;
            }
        }

        public string[] Lines
        {
            get { lock (_gate) { return _lines.ToArray(); } }
        }

        public string Text
        {
            get { return string.Join("\r\n", Lines); }
        }

        // The point of the feature. Three states, read off the last 20 decisions.
        public string Health(bool apiOn)
        {
            if (!apiOn) return "word list (gateway off)";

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
                _hasLast = false;
            }
        }

        // ---------------------------------------------------------- rendering

        // 14:37:12  +28s  1.3s  gw  BUY             Shama__   "го"   -> invite 3/5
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
}
