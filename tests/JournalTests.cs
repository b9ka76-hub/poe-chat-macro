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

    }
}
