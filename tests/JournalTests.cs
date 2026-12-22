using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace PoeChatMacro
{
    // The journal, without a window: the line shape, the file, the appender's
    // best-effort contract, and the day summary read back off the lines.
    internal static class JournalTests
    {
        private static readonly DateTime Day = new DateTime(2026, 12, 22, 14, 37, 12, 345);

        public static void RunAll()
        {
            LineShape();
            FileAndAppend();
            Concurrency();
            SummaryCounts();
            SummaryHostile();
            SummaryPrivacy();
            DueDays();
            Pictures();
            ThreeDays();
        }

        private static string Temp()
        {
            string d = Path.Combine(Path.GetTempPath(), "poe-journal-" + Guid.NewGuid().ToString("N"));
            return d;
        }

        private static void LineShape()
        {
            TestKit.Suite("Journal: the line");

            TestKit.Eq(Journal.Line(Day, Journal.Chat, "hello"),
                "14:37:12.3 CHAT    | hello", "kind padded to the longest kind plus one, tenths of a second");
            TestKit.Eq(Journal.Line(Day, Journal.Invite, "sent"),
                "14:37:12.3 INVITE  | sent", "the longest kinds still leave a space");
            TestKit.Eq(Journal.Line(Day, Journal.App, null),
                "14:37:12.3 APP     | ", "a null detail is still a well-formed line");
            TestKit.Eq(Journal.Line(Day, Journal.App, ""),
                "14:37:12.3 APP     | ", "an empty detail is still a well-formed line");
            TestKit.Eq(Journal.Line(Day, Journal.Chat, "a\r\nb\tc").IndexOf('\n'), -1,
                "a newline inside the detail cannot split the line in two");
            TestKit.Eq(Journal.FileFor("logs", Day),
                Path.Combine("logs", "journal-2026-12-22.txt"), "one file per day");
            TestKit.Eq(Journal.ShotDir("logs"), Path.Combine("logs", "shots"), "pictures live in shots");
        }

        private static void FileAndAppend()
        {
            TestKit.Suite("Journal: the file");

            string dir = Path.Combine(Temp(), "nested");
            bool ok = Journal.Append(dir, Day, Journal.App, "start 1.10.0");
            TestKit.Ok(ok, "append into a fresh folder creates it and returns true");
            string f = Journal.FileFor(dir, Day);
            TestKit.Ok(File.Exists(f), "the day's file exists");
            byte[] raw = File.Exists(f) ? File.ReadAllBytes(f) : new byte[0];
            TestKit.Ok(raw.Length > 3 && !(raw[0] == 0xEF && raw[1] == 0xBB), "no BOM, like the decision log");
            TestKit.Eq(File.Exists(f) ? File.ReadAllText(f) : "",
                "14:37:12.3 APP     | start 1.10.0\r\n", "CRLF line, content as rendered");

            // A file where the folder should be: it cannot be created.
            string blocker = Path.Combine(Temp() + "-file");
            File.WriteAllText(blocker, "x");
            bool threw = false, res = true;
            try { res = Journal.Append(Path.Combine(blocker, "sub"), Day, Journal.App, "x"); }
            catch (Exception) { threw = true; }
            TestKit.Ok(!threw, "an uncreatable folder does not throw");
            TestKit.Ok(!res, "an uncreatable folder returns false");
            TestKit.Ok(!Journal.Append("", Day, Journal.App, "x"), "an empty folder returns false");
            TestKit.Ok(!Journal.Append(null, Day, Journal.App, "x"), "a null folder returns false");

            try { File.Delete(blocker); Directory.Delete(Path.GetDirectoryName(dir), true); } catch (Exception) { }
        }

        private static void Concurrency()
        {
            TestKit.Suite("Journal: four threads");

            string dir = Temp();
            var threads = new List<Thread>();
            for (int t = 0; t < 4; t++)
            {
                int id = t;
                var th = new Thread(delegate ()
                {
                    for (int i = 0; i < 50; i++)
                        Journal.Append(dir, Day, Journal.Chat, "t" + id + " n" + i);
                });
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads) th.Join();

            string f = Journal.FileFor(dir, Day);
            int n = File.Exists(f) ? File.ReadAllLines(f).Length : -1;
            TestKit.Eq(n, 200, "two hundred appends from four threads leave two hundred lines");
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }

        // Details the way the call sites write them.
        private static string L(string kind, string detail)
        {
            return Journal.Line(Day, kind, detail);
        }

        private static void SummaryCounts()
        {
            TestKit.Suite("Journal: the day in numbers");

            string[] lines = new string[]
            {
                L(Journal.Chat, "from=Zed text=want to buy"),
                L(Journal.Chat, "from=Zed text=go"),
                L(Journal.Chat, "from=Yan text=hello"),
                L(Journal.Decide, "verdict=BUY src=gw sec=1.0 rule=model"),
                L(Journal.Decide, "verdict=BUY src=gw sec=2.0 rule=model"),
                L(Journal.Decide, "verdict=OTHER src=wl sec=-1 rule=none"),
                L(Journal.Say, "reply sent"),
                L(Journal.Invite, "sent to=Zed"),
                L(Journal.Invite, "sent to=Yan"),
                L(Journal.Invite, "refused to=Kim why=party full"),
                L(Journal.Party, "filled sec=60 arrivals=5 screen=5"),
                L(Journal.Party, "filled sec=100 arrivals=5 screen=5"),
                L(Journal.Party, "join arrivals=2 screen=2"),
                L(Journal.Screen, "row=3 pitch=20 count=2 age=0.4 fresh=yes agree=yes"),
                L(Journal.Screen, "row=3 pitch=20 count=4 age=0.4 fresh=yes disagrees with arrivals=2"),
                L(Journal.Tg, "send ok"),
                L(Journal.Tg, "send fail 401"),
                L(Journal.Error, "boom"),
                L(Journal.Error, "bang"),
                L(Journal.Error, "crack"),
            };
            string s = Journal.Summarize(lines);

            TestKit.Ok(s.Contains("dm: 3"), "whispers seen: " + s);
            TestKit.Ok(s.IndexOf("Шёпот", StringComparison.Ordinal) < 0, "a whisper is dm in the summary too");
            TestKit.Ok(s.Contains("BUY: 2"), "count per verdict, BUY");
            TestKit.Ok(s.Contains("OTHER: 1"), "count per verdict, OTHER");
            TestKit.Ok(s.Contains("шлюз: 2 (ср. 1.5 с)"), "gateway count and average seconds");
            TestKit.Ok(s.Contains("словарь: 1"), "word list count");
            TestKit.Ok(s.Contains("Приглашений отправлено: 2"), "invites sent");
            TestKit.Ok(s.Contains("отказов: 1"), "invites refused");
            TestKit.Ok(s.Contains("Групп собрано: 2 (ср. 80 с)"), "parties filled and average fill time");
            TestKit.Ok(s.Contains("Экран расходился с приходами: 1"), "screen disagreements");
            TestKit.Ok(s.Contains("Сбоев телеграма: 1"), "telegram failures");
            TestKit.Ok(s.Contains("Ошибок: 3"), "errors");

            // Zero is still printed.
            string quiet = Journal.Summarize(new string[]
            {
                L(Journal.App, "start"),
                L(Journal.Chat, "from=Zed text=hi"),
            });
            TestKit.Ok(quiet.Contains("dm: 1"), "one whisper");
            TestKit.Ok(quiet.Contains("Приглашений отправлено: 0"), "zero invites sent is printed");
            TestKit.Ok(quiet.Contains("отказов: 0"), "zero refusals is printed");
            TestKit.Ok(quiet.Contains("Групп собрано: 0"), "zero parties is printed");
            TestKit.Ok(quiet.Contains("Экран расходился с приходами: 0"), "zero disagreements is printed");
            TestKit.Ok(quiet.Contains("Сбоев телеграма: 0"), "zero telegram failures is printed");
            TestKit.Ok(quiet.Contains("Ошибок: 0"), "zero errors is printed");
            TestKit.Ok(quiet.Contains("шлюз: 0"), "zero gateway answers is printed");
        }

        private static void SummaryHostile()
        {
            TestKit.Suite("Journal: a summary that cannot throw");

            bool threw = false;
            string empty = "";
            try { empty = Journal.Summarize(new string[0]); } catch (Exception) { threw = true; }
            TestKit.Ok(!threw, "an empty day does not throw");
            TestKit.Ok(empty.Contains("тихо"), "an empty day says it was quiet");

            threw = false;
            string nul = "";
            try { nul = Journal.Summarize(null); } catch (Exception) { threw = true; }
            TestKit.Ok(!threw && nul.Contains("тихо"), "null lines say quiet too");

            threw = false;
            try
            {
                Journal.Summarize(new string[]
                {
                    null, "", "garbage", "|", " | ", "99:99:99 WHAT | x",
                    "14:37:12.3 DECIDE  | verdict=",
                    "14:37:12.3 DECIDE  | sec=abc src=gw",
                    "14:37:12.3 PARTY   | filled sec=",
                    "14:37:12.3 PARTY   | filled sec=zzz",
                    "14:37:12.3 CHA",
                    "14:37:12.3 INVITE",
                    "старый формат: что-то совсем другое",
                });
            }
            catch (Exception) { threw = true; }
            TestKit.Ok(!threw, "unknown and truncated shapes do not throw");

            threw = false;
            string only = "";
            try { only = Journal.Summarize(new string[] { "garbage", "more garbage" }); }
            catch (Exception) { threw = true; }
            TestKit.Ok(!threw && only.Length > 0, "a file of only unknown lines still yields a message");
        }

        private static void SummaryPrivacy()
        {
            TestKit.Suite("Journal: the summary carries no nickname and no text");

            string name = "Zxqvortex";
            string said = "kuplyu-sekretnuyu-frazu";
            string s = Journal.Summarize(new string[]
            {
                L(Journal.Chat, "from=" + name + " text=" + said),
                L(Journal.Decide, "verdict=BUY src=gw sec=1.0 rule=model from=" + name),
                L(Journal.Say, "to=" + name + " " + said),
                L(Journal.Invite, "sent to=" + name),
                L(Journal.Invite, "refused to=" + name + " why=" + said),
                L(Journal.Party, "joined " + name + " arrivals=1 screen=1"),
                L(Journal.Screen, "disagrees " + name),
                L(Journal.Tg, "fail " + name),
                L(Journal.Error, name + " " + said),
            });
            TestKit.Ok(!s.Contains(name), "the nickname is absent from the summary");
            TestKit.Ok(!s.Contains("Zxqvortex".ToLowerInvariant()), "nor its lowercase");
            TestKit.Ok(!s.Contains(said), "the message text is absent from the summary");
            TestKit.Ok(s.Contains("dm: 1"), "the same input was in fact read");
        }

        private static void DueDays()
        {
            TestKit.Suite("Journal: which day's summary is owed");

            DateTime today = new DateTime(2026, 12, 22, 9, 0, 0);
            TestKit.Eq(Journal.DueDay("", today), "", "never sent: nothing owed, today is only recorded");
            TestKit.Eq(Journal.DueDay(null, today), "", "null stored: nothing owed");
            TestKit.Eq(Journal.DueDay("2026-12-21", today), "2026-12-21", "yesterday is owed");
            TestKit.Eq(Journal.DueDay("2026-12-22", today), "", "today is not owed");
            TestKit.Eq(Journal.DueDay("2026-12-23", today), "", "a day in the future is not owed");
            TestKit.Eq(Journal.DueDay("not a date", today), "", "garbage is not owed");
            TestKit.Eq(Journal.DueDay("2026-13-45", today), "", "an impossible date is not owed");
        }

        private static void Pictures()
        {
            TestKit.Suite("Journal: the picture archive");

            TestKit.Eq(Journal.MaxUploadBytes, 47185920, "the upload ceiling is 45 MB");

            string dir = Temp();
            string err;
            string none = Journal.ZipShots(dir, Day, out err);
            TestKit.Eq(none, "", "no pictures: no archive");
            TestKit.Eq(err, "", "no pictures: and no error");

            Directory.CreateDirectory(Journal.ShotDir(dir));
            File.WriteAllBytes(Path.Combine(Journal.ShotDir(dir), Journal.ShotName(Day)), new byte[] { 1, 2, 3 });
            File.WriteAllBytes(Path.Combine(Journal.ShotDir(dir), Journal.ShotName(Day.AddMinutes(5))), new byte[] { 4, 5 });
            File.WriteAllBytes(Path.Combine(Journal.ShotDir(dir), Journal.ShotName(Day.AddDays(1))), new byte[] { 9 });

            string zip = Journal.ZipShots(dir, Day, out err);
            TestKit.Ok(zip.Length > 0 && File.Exists(zip), "two pictures: an archive exists " + err);
            int entries = -1;
            if (zip.Length > 0 && File.Exists(zip))
            {
                using (var z = System.IO.Compression.ZipFile.OpenRead(zip))
                    entries = z.Entries.Count;
            }
            TestKit.Eq(entries, 2, "the archive holds that day's two pictures and not the next day's");
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }

        // "Upload log" sends the last UploadDays days, not only today. The
        // fixture: D-3 lies outside the window, D-1 kept no journal, D+1 is a
        // clock that ran ahead; none of them may leak into the upload.
        private static void ThreeDays()
        {
            TestKit.Suite("Journal: the last three days in one upload");

            TestKit.Eq(Journal.UploadDays, 3, "the upload covers three days, today included");

            string root = Temp();
            string dir = Path.Combine(root, "logs");
            Journal.Append(dir, Day.AddDays(-3), Journal.Invite, "sent to=Ada outside-the-window");
            Journal.Append(dir, Day.AddDays(-2), Journal.Invite, "sent to=Bo");
            Journal.Append(dir, Day.AddDays(-2), Journal.Chat, "from=Bo text=привет | как дела");
            Journal.Append(dir, Day.AddDays(-2), Journal.Invite, "sent to=Cy");
            Journal.Append(dir, Day, Journal.Invite, "sent to=Di");
            Journal.Append(dir, Day.AddDays(1), Journal.Invite, "sent to=Ed clock-ran-ahead");

            DateTime[] days = Journal.RecentDays(dir, Day, Journal.UploadDays);
            TestKit.Eq(Dates(days), "2026-12-20,2026-12-22", "the days that kept a journal, oldest first; D-1 and D-3 left out");
            TestKit.Ok(days.Length == 2 && days[0] == Day.Date.AddDays(-2) && days[1] == Day.Date, "as dates, at midnight");
            TestKit.Eq(Journal.DaySpan(days), "2026-12-20 - 2026-12-22", "the span names the first and the last day");
            TestKit.Eq(Journal.DaySpan(new DateTime[] { Day }), "2026-12-22", "one day is one date");

            JoinedDays(root, dir, days);
            JoinGuards(root, dir, days);
            HeldDay(root, dir, days);
            try { Directory.Delete(root, true); } catch (Exception) { }

            NoDays();
            DaysOfPictures();
        }

        // The joined file: each day under its header, its lines byte for byte.
        private static void JoinedDays(string root, string dir, DateTime[] days)
        {
            DateTime d = Day.Date;
            string err;
            string joined = Journal.JoinDays(dir, days, Path.Combine(root, "up"), out err);
            TestKit.Eq(err, "", "two days join without an error");
            TestKit.Eq(joined, Path.Combine(Path.Combine(root, "up"), "journal-2026-12-20_2026-12-22.txt"),
                "one file, in the folder it was given, named after the first and the last day");
            byte[] want = Cat(Ascii("==== 2026-12-20 ====\r\n"), File.ReadAllBytes(Journal.FileFor(dir, d.AddDays(-2))),
                              Ascii("==== 2026-12-22 ====\r\n"), File.ReadAllBytes(Journal.FileFor(dir, d)));
            byte[] got = BytesOf(joined);
            TestKit.Ok(Same(got, want), "each day under its header, oldest first, its lines byte for byte (CRLF, no BOM)");
            string text = System.Text.Encoding.UTF8.GetString(got);
            TestKit.Ok(text.IndexOf("outside-the-window", StringComparison.Ordinal) < 0, "nothing of the day before the window");
            TestKit.Ok(text.IndexOf("clock-ran-ahead", StringComparison.Ordinal) < 0, "nothing of a day after today");

            TestKit.Ok(Journal.Summarize(LinesOf(joined)).Contains("Приглашений отправлено: 3"),
                "the summary of the joined file counts both days (2 + 1)");
            TestKit.Eq(Journal.Summarize(new string[] { "==== 2026-12-22 ====" }), Journal.Summarize(new string[0]),
                "a day's header is not an event: alone it reads as an empty day");

            string again = Journal.JoinDays(dir, new DateTime[] { d, d.AddDays(-2), Day }, Path.Combine(root, "again"), out err);
            TestKit.Ok(Same(BytesOf(again), want), "days out of order or twice over join the same way");
            string gap = Journal.JoinDays(dir, new DateTime[] { d.AddDays(-2), d.AddDays(-1), d }, Path.Combine(root, "gap"), out err);
            TestKit.Ok(err == "" && Same(BytesOf(gap), want), "a day asked for without a journal gets no header");
            string one = Journal.JoinDays(dir, new DateTime[] { Day }, Path.Combine(root, "one"), out err);
            TestKit.Eq(Path.GetFileName(one), "journal-2026-12-22.txt", "one day is named after that day");
            TestKit.Ok(Same(BytesOf(one), Cat(Ascii("==== 2026-12-22 ====\r\n"), File.ReadAllBytes(Journal.FileFor(dir, d)))),
                "one day: its header, then its lines");
        }

        // What JoinDays refuses, and what it says when there is nothing to join.
        private static void JoinGuards(string root, string dir, DateTime[] days)
        {
            DateTime d = Day.Date;
            string err;
            string nothing = Journal.JoinDays(dir, new DateTime[] { d.AddDays(-1) }, Path.Combine(root, "nothing"), out err);
            TestKit.Ok(nothing == "" && err == "", "only a day without a journal: no file and no error");

            byte[] before = File.ReadAllBytes(Journal.FileFor(dir, d));
            string over = Journal.JoinDays(dir, new DateTime[] { d }, dir, out err);
            TestKit.Ok(over == "" && err.Length > 0, "one day joined into the journal folder would write over its own source: refused");
            TestKit.Ok(Same(File.ReadAllBytes(Journal.FileFor(dir, d)), before), "and that day's journal is untouched");

            string noOut = Journal.JoinDays(dir, days, "", out err);
            TestKit.Ok(noOut == "" && err.Length > 0, "no folder to write into: an error, not the working directory");
        }

        // Today's file held by a writer that lets others read, the way
        // File.AppendAllText holds it. A reader that does not share writing
        // (File.ReadAllBytes) fails on such a file.
        private static void HeldDay(string root, string dir, DateTime[] days)
        {
            string err = "";
            string joined = "";
            using (var w = new FileStream(Journal.FileFor(dir, Day), FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                byte[] line = System.Text.Encoding.UTF8.GetBytes(
                    Journal.Line(Day.AddMinutes(2), Journal.Invite, "sent to=Fa while-held") + "\r\n");
                w.Write(line, 0, line.Length);
                w.Flush();
                joined = Journal.JoinDays(dir, days, Path.Combine(root, "held"), out err);
            }
            TestKit.Eq(err, "", "a day's file held open for writing: no error");
            TestKit.Ok(System.Text.Encoding.UTF8.GetString(BytesOf(joined)).Contains("while-held"),
                "it is still read, to the last line written");
        }

        // No journal at all: nothing to send, and no error.
        private static void NoDays()
        {
            string root = Temp();
            string empty = Path.Combine(root, "logs");
            Directory.CreateDirectory(empty);
            string err;
            DateTime[] none = Journal.RecentDays(empty, Day, Journal.UploadDays);
            TestKit.Eq(none.Length, 0, "an empty folder: no days");
            TestKit.Eq(Journal.RecentDays(Path.Combine(root, "missing"), Day, Journal.UploadDays).Length, 0, "a missing folder: no days");
            TestKit.Eq(Journal.RecentDays(null, Day, Journal.UploadDays).Length, 0, "no folder at all: no days");
            string joined = Journal.JoinDays(empty, none, Path.Combine(root, "up"), out err);
            TestKit.Ok(joined == "" && err == "", "no days: no file and no error");
            string nul = Journal.JoinDays(empty, null, Path.Combine(root, "up"), out err);
            TestKit.Ok(nul == "" && err == "", "null days: the same");
            string zip = Journal.ZipShots(empty, none, out err);
            TestKit.Ok(zip == "" && err == "", "no days: no archive and no error");
            TestKit.Eq(Journal.DaySpan(none), "", "no days: no span");
            try { Directory.Delete(root, true); } catch (Exception) { }
        }

        // The pictures of the days asked for, in one archive.
        private static void DaysOfPictures()
        {
            string dir = Temp();
            string shots = Journal.ShotDir(dir);
            Directory.CreateDirectory(shots);
            DateTime[] taken = { Day.AddDays(-3), Day.AddDays(-2), Day.AddDays(-1), Day, Day.AddMinutes(5), Day.AddDays(1) };
            for (int i = 0; i < taken.Length; i++)
                File.WriteAllBytes(Path.Combine(shots, Journal.ShotName(taken[i])), new byte[] { (byte)i });

            DateTime d = Day.Date;
            string err;
            string zip = Journal.ZipShots(dir, new DateTime[] { d.AddDays(-2), d.AddDays(-1), d }, out err);
            TestKit.Eq(err, "", "three days of pictures: no error");
            TestKit.Eq(Path.GetFileName(zip), "shots-2026-12-20_2026-12-22.zip", "the archive is named after the first and the last day");
            TestKit.Eq(EntriesOf(zip), Names(taken[1], taken[2], taken[3], taken[4]),
                "it holds the pictures of D-2 to D, none of D-3 or D+1");

            string one = Journal.ZipShots(dir, new DateTime[] { Day }, out err);
            TestKit.Eq(Path.GetFileName(one), "shots-2026-12-22.zip", "one day: named as the one-day ZipShots names it");
            TestKit.Eq(EntriesOf(one), Names(taken[3], taken[4]), "one day: that day's two pictures");
            string bare = Journal.ZipShots(dir, new DateTime[] { d.AddDays(-5) }, out err);
            TestKit.Ok(bare == "" && err == "", "days that kept no pictures: no archive and no error");
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }

        private static string Dates(DateTime[] days)
        {
            if (days == null) return "null";
            var parts = new List<string>();
            foreach (DateTime x in days) parts.Add(x.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            return string.Join(",", parts.ToArray());
        }

        private static byte[] Ascii(string s)
        {
            return System.Text.Encoding.ASCII.GetBytes(s);
        }

        private static byte[] Cat(params byte[][] parts)
        {
            using (var ms = new MemoryStream())
            {
                foreach (byte[] p in parts) ms.Write(p, 0, p.Length);
                return ms.ToArray();
            }
        }

        private static bool Same(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        // The file's bytes; none when there is no file ("" included).
        private static byte[] BytesOf(string path)
        {
            return !string.IsNullOrEmpty(path) && File.Exists(path) ? File.ReadAllBytes(path) : new byte[0];
        }

        private static string[] LinesOf(string path)
        {
            return !string.IsNullOrEmpty(path) && File.Exists(path) ? File.ReadAllLines(path) : new string[0];
        }

        // The archive's entry names, sorted and joined; "" when there is none.
        private static string EntriesOf(string zip)
        {
            if (string.IsNullOrEmpty(zip) || !File.Exists(zip)) return "";
            var names = new List<string>();
            using (var z = System.IO.Compression.ZipFile.OpenRead(zip))
                foreach (var e in z.Entries) names.Add(e.FullName);
            names.Sort(StringComparer.Ordinal);
            return string.Join("|", names.ToArray());
        }

        private static string Names(params DateTime[] taken)
        {
            var names = new List<string>();
            foreach (DateTime t in taken) names.Add(Journal.ShotName(t));
            names.Sort(StringComparer.Ordinal);
            return string.Join("|", names.ToArray());
        }
    }
}
