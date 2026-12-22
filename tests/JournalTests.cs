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
    }
}
