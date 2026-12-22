using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PoeChatMacro
{
    // The journal: one line per thing the program saw or did, one file per
    // day, beside decisions-*.txt. The summary is NOT counted alongside the
    // lines as they are written - it is read back off the file, so there is one
    // source of truth and a crash cannot make the two disagree.
    //
    // Line shape (fixed columns, so a person and the parser read the same line):
    //
    //     HH:mm:ss.f KIND    | detail
    //
    // The details the summary reads (everything else is free text for people):
    //     DECIDE  verdict=<LABEL> src=gw|wl sec=<seconds, -1 when not measured> ...
    //     INVITE  starts with "sent" or "refused"
    //     PARTY   "filled sec=<seconds to fill>" when a party filled
    //     SCREEN  contains "disagree" when the screen and the arrivals differ
    //     TG      contains "fail" when a send, edit or delete did not go through
    // CHAT, SAY, CALIB, SHOT, ERROR are counted by kind alone.
    internal static class Journal
    {
        public const string App = "APP";
        public const string Cycle = "CYCLE";
        public const string Chat = "CHAT";
        public const string Decide = "DECIDE";
        public const string Say = "SAY";
        public const string Invite = "INVITE";
        public const string Party = "PARTY";
        public const string Screen = "SCREEN";
        public const string Calib = "CALIB";
        public const string Shot = "SHOT";
        public const string Tg = "TG";
        public const string Error = "ERROR";

        // Telegram refuses a document above 50 MB; stay clear of the edge.
        public const int MaxUploadBytes = 47185920;

        // The longest kind (INVITE, SCREEN, DECIDE) plus one.
        private const int KindWidth = 7;
        private const string Bar = " | ";

        private static readonly object _file = new object();

        // ---------------------------------------------------------- the file

        public static string FileFor(string dir, DateTime when)
        {
            return Path.Combine(dir,
                "journal-" + when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".txt");
        }

        public static string ShotDir(string dir)
        {
            return Path.Combine(dir, "shots");
        }

        // Named after the moment it was taken; the day prefix is what ZipShots
        // matches on.
        public static string ShotName(DateTime when)
        {
            return "shot-" + when.ToString("yyyy-MM-dd-HHmmss-fff", CultureInfo.InvariantCulture) + ".png";
        }

        public static string Line(DateTime when, string kind, string detail)
        {
            string k = kind == null ? "" : kind;
            return when.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
                 + "." + (when.Millisecond / 100).ToString(CultureInfo.InvariantCulture)
                 + " " + k.PadRight(KindWidth) + Bar + OneLine(detail);
        }

        // One event is one line, whatever a player put in his message.
        private static string OneLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
        }

        // Best effort, by design: a journal that stops the round because a
        // folder is read-only is worse than no journal. Returns false instead
        // of throwing. Several watcher threads land here together; two appends
        // to one file at once is a sharing violation, so one lock covers them.
        public static bool Append(string dir, DateTime when, string kind, string detail)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                string line = Line(when, kind, detail);
                lock (_file)
                {
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.AppendAllText(FileFor(dir, when), line + "\r\n", new UTF8Encoding(false));
                    return true;
                }
            }
            catch (Exception) { return false; }
        }

        // ---------------------------------------------------------- the summary

        // Counts only. Nothing from a CHAT, SAY, INVITE or ERROR detail is ever
        // copied into the result, so no nickname and no message text can leave
        // through it. Never throws: the owner's day is not worth an exception.
        public static string Summarize(string[] lines)
        {
            try { return SummarizeInner(lines); }
            catch (Exception) { return "Сводка не собралась: журнал за день не читается."; }
        }

        private static string SummarizeInner(string[] lines)
        {
            int whispers = 0, say = 0, calib = 0, shots = 0, errors = 0, tgFail = 0;
            int sent = 0, refused = 0, disagree = 0, known = 0;
            int gw = 0, wl = 0, gwTimed = 0, filled = 0, filledTimed = 0;
            double gwSum = 0.0, fillSum = 0.0;
            var verdicts = new Dictionary<string, int>();
            var order = new List<string>();

            if (lines != null)
            {
                for (int i = 0; i < lines.Length; i++)
                {
                    string kind, detail;
                    if (!Split(lines[i], out kind, out detail)) continue;
                    switch (kind)
                    {
                        case Chat: whispers++; known++; break;
                        case Say: say++; known++; break;
                        case Calib: calib++; known++; break;
                        case Shot: shots++; known++; break;
                        case Error: errors++; known++; break;
                        case App: case Cycle: known++; break;
                        case Decide:
                            known++;
                            string v = Verdict(Token(detail, "verdict="));
                            if (!verdicts.ContainsKey(v)) { verdicts[v] = 0; order.Add(v); }
                            verdicts[v]++;
                            string src = Token(detail, "src=");
                            if (src == "gw")
                            {
                                gw++;
                                double sec;
                                if (Num(Token(detail, "sec="), out sec) && sec >= 0)
                                {
                                    gwTimed++;
                                    gwSum += sec;
                                }
                            }
                            else if (src == "wl") wl++;
                            break;
                        case Invite:
                            known++;
                            if (detail.StartsWith("sent", StringComparison.Ordinal)) sent++;
                            else if (detail.StartsWith("refused", StringComparison.Ordinal)) refused++;
                            break;
                        case Party:
                            known++;
                            if (detail.StartsWith("filled", StringComparison.Ordinal))
                            {
                                filled++;
                                double fs;
                                if (Num(Token(detail, "sec="), out fs) && fs >= 0)
                                {
                                    filledTimed++;
                                    fillSum += fs;
                                }
                            }
                            break;
                        case Screen:
                            known++;
                            if (detail.IndexOf("disagree", StringComparison.Ordinal) >= 0) disagree++;
                            break;
                        case Tg:
                            known++;
                            if (detail.IndexOf("fail", StringComparison.Ordinal) >= 0) tgFail++;
                            break;
                    }
                }
            }

            if (known == 0)
                return "За день было тихо: в журнале нет ни одного события.";

            var sb = new StringBuilder();
            // «dm» is the owner's word for a whisper, the window's too (docs/REDESIGN.md section 11).
            sb.Append("dm: ").Append(whispers).Append("\r\n");

            sb.Append("По вердиктам: ");
            if (order.Count == 0) sb.Append("нет");
            for (int i = 0; i < order.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(order[i]).Append(": ").Append(verdicts[order[i]]);
            }
            sb.Append("\r\n");

            sb.Append("Ответов: шлюз: ").Append(gw);
            if (gwTimed > 0)
                sb.Append(" (ср. ").Append((gwSum / gwTimed).ToString("0.0", CultureInfo.InvariantCulture)).Append(" с)");
            sb.Append(", словарь: ").Append(wl).Append("\r\n");

            sb.Append("Реплик отправлено: ").Append(say).Append("\r\n");
            sb.Append("Приглашений отправлено: ").Append(sent)
              .Append(", отказов: ").Append(refused).Append("\r\n");

            sb.Append("Групп собрано: ").Append(filled);
            if (filledTimed > 0)
                sb.Append(" (ср. ").Append(((int)Math.Round(fillSum / filledTimed)).ToString(CultureInfo.InvariantCulture)).Append(" с)");
            sb.Append("\r\n");

            sb.Append("Экран расходился с приходами: ").Append(disagree).Append("\r\n");
            sb.Append("Калибровок: ").Append(calib).Append(", снимков: ").Append(shots).Append("\r\n");
            sb.Append("Сбоев телеграма: ").Append(tgFail).Append("\r\n");
            sb.Append("Ошибок: ").Append(errors);
            return sb.ToString();
        }

        // "HH:mm:ss.f KIND    | detail" -> kind, detail. False for any line
        // that does not have that shape; the caller skips it.
        private static bool Split(string line, out string kind, out string detail)
        {
            kind = ""; detail = "";
            if (string.IsNullOrEmpty(line)) return false;
            int bar = line.IndexOf(Bar, StringComparison.Ordinal);
            if (bar < 1) return false;
            string head = line.Substring(0, bar).Trim();
            int sp = head.LastIndexOf(' ');
            if (sp < 1) return false;
            kind = head.Substring(sp + 1);
            detail = line.Substring(bar + Bar.Length);
            return kind.Length > 0;
        }

        // The value after "key=" up to the next space; "" when absent.
        private static string Token(string detail, string key)
        {
            int at = detail.IndexOf(key, StringComparison.Ordinal);
            if (at < 0) return "";
            int from = at + key.Length;
            int to = detail.IndexOf(' ', from);
            return to < 0 ? detail.Substring(from) : detail.Substring(from, to - from);
        }

        // A verdict label is a short controlled word; anything else is "?" so a
        // malformed line cannot smuggle free text into the summary.
        private static string Verdict(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 24) return "?";
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')
                       || (c >= '0' && c <= '9') || c == ':' || c == '_' || c == '-';
                if (!ok) return "?";
            }
            return s;
        }

        private static bool Num(string s, out double v)
        {
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        // The day whose summary is owed, "" when none is. Never-sent is not
        // owed: a day already half over would make a misleading first message,
        // so the caller records today and waits for it to finish.
        public static string DueDay(string stored, DateTime todayLocal)
        {
            if (string.IsNullOrEmpty(stored)) return "";
            DateTime d;
            if (!DateTime.TryParseExact(stored, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out d)) return "";
            return d.Date < todayLocal.Date
                ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : "";
        }

        // ---------------------------------------------------------- the pictures

        // One archive of a day's pictures so the owner forwards one file, not
        // twenty. "" with no error when the day kept none; "" with an error
        // when it could not be built.
        public static string ZipShots(string dir, DateTime day, out string error)
        {
            error = "";
            try
            {
                string shots = ShotDir(dir);
                if (!Directory.Exists(shots)) return "";
                string prefix = "shot-" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "-*.png";
                string[] files = Directory.GetFiles(shots, prefix);
                if (files.Length == 0) return "";

                string zip = Path.Combine(dir,
                    "shots-" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".zip");
                if (File.Exists(zip)) File.Delete(zip);
                using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
                {
                    for (int i = 0; i < files.Length; i++)
                        System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z, files[i], Path.GetFileName(files[i]));
                }
                return zip;
            }
            catch (Exception ex)
            {
                error = "не удалось собрать архив с картинками: " + ex.Message;
                return "";
            }
        }
    }
}
