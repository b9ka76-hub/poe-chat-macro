using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace PoeChatMacro
{
    // The permanent debtor list: the line shape, the file, the case-insensitive
    // lookup, the note shown when a debtor whispers again, paying later, and
    // the owner's ways to clear it.
    //
    // Every name and every message here is invented. Nothing from a real log.
    internal static class DebtorsTests
    {
        private static readonly DateTime Day = new DateTime(2026, 12, 23, 21, 14, 0);

        public static void RunAll()
        {
            LineShape();
            ParseHostile();
            AddAndCap();
            Lookup();
            NoteText();
            PayLater();
            ClearAndForget();
            FileRoundTrip();
            AReadThatFailedIsNotAnEmptyList();
            Privacy();
        }

        // This file is the ONLY copy of a debt - unlike the journal next door,
        // which is append-only. A read that failed used to be indistinguishable
        // from "no debts" (both an empty list), so a scan holding the file for a
        // second, or his own editor open on it, and then any Add + Save, left
        // the file holding the one new row with every real debt gone. Measured
        // 2026-12-23 (review 29): Load -> 0 debts, then Add + Save -> 1 debt,
        // the two real ones deleted.
        private static void AReadThatFailedIsNotAnEmptyList()
        {
            TestKit.Suite("Debtors: a file that cannot be read is not 'no debts'");

            string dir = Temp();
            try
            {
                List<DebtorRow> xs = Three();
                TestKit.Ok(Debtors.Save(dir, xs), "control: the list is written");
                TestKit.Eq(Debtors.Load(dir).Count, 3, "control: and read back whole");

                string path = Debtors.FileIn(dir);
                using (FileStream hold = new FileStream(path, FileMode.Open,
                           FileAccess.Read, FileShare.None))
                {
                    TestKit.Ok(Debtors.Load(dir) == null,
                        "a read that failed answers null, never an empty list");
                    TestKit.Ok(!Debtors.Save(dir, Debtors.Add(null, "Quillrest", Day, 4, 0)),
                        "and a save it cannot complete says so");
                }
                TestKit.Eq(Debtors.Load(dir).Count, 3, "the three real debts are still on disk");
                TestKit.Ok(!File.Exists(path + ".tmp"), "and no half-written file is left behind");

                // The save is temp-then-replace, and the list it replaced stays
                // beside it: an overwrite he did not mean can be undone by hand.
                TestKit.Ok(Debtors.Save(dir, Debtors.Add(null, "Quillrest", Day, 4, 0)),
                    "a later save goes through");
                TestKit.Eq(Debtors.Load(dir).Count, 1, "and the file holds the new list");
                TestKit.Ok(File.Exists(path + ".bak"), "with the list it replaced kept beside it");
                TestKit.Eq(File.Exists(path + ".bak")
                        ? Debtors.Parse(File.ReadAllLines(path + ".bak")).Count : -1, 3,
                    "holding the three rows that were there before");

                // Nothing to read is still an empty list, not a refusal: a first
                // run has no file and owes nobody an error.
                string empty = Temp();
                try
                {
                    TestKit.Ok(Debtors.Load(empty) != null, "a folder with no file is not a failure");
                    TestKit.Eq(Debtors.Load(empty).Count, 0, "it is an empty list");
                }
                finally { try { Directory.Delete(empty, true); } catch (Exception) { } }
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        private static string Temp()
        {
            return Path.Combine(Path.GetTempPath(), "poe-debtors-" + Guid.NewGuid().ToString("N"));
        }

        private static List<DebtorRow> Three()
        {
            List<DebtorRow> xs = Debtors.Add(null, "Zapvolt", Day, 4, 0);
            xs = Debtors.Add(xs, "Mirebrand", Day.AddDays(1), 3, 1);
            xs = Debtors.Add(xs, "zapvolt", Day.AddDays(2), 4, 2);
            return xs;
        }

        // ------------------------------------------------------------ lines

        private static void LineShape()
        {
            TestKit.Suite("Debtors: the line");

            TestKit.Eq(Debtors.Line(new DebtorRow("Zapvolt", Day, 4, 0)),
                "2026-12-23\tZapvolt\t0/4", "date, name as first seen, paid of price");
            TestKit.Eq(Debtors.Line(new DebtorRow("Mirebrand", Day, 3, 1)),
                "2026-12-23\tMirebrand\t1/3", "a partial payment is kept");

            DebtorRow got;
            TestKit.Ok(Debtors.TryParseLine("2026-12-23\tZapvolt\t0/4", out got), "a written line parses back");
            TestKit.Eq(got.Name, "Zapvolt", "name survives the round trip");
            TestKit.Eq(got.Price, 4, "price survives");
            TestKit.Eq(got.Paid, 0, "paid survives");
            TestKit.Eq(got.When.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), "2026-12-23", "the day survives");
        }

        private static void ParseHostile()
        {
            TestKit.Suite("Debtors: a file a person edited");

            DebtorRow r;
            TestKit.Ok(!Debtors.TryParseLine("", out r), "an empty line is not a row");
            TestKit.Ok(!Debtors.TryParseLine("   ", out r), "blank is not a row");
            TestKit.Ok(!Debtors.TryParseLine("# a comment", out r), "a comment is not a row");
            TestKit.Ok(!Debtors.TryParseLine("2026-12-23\tZapvolt", out r), "a line without the amount is dropped");
            TestKit.Ok(!Debtors.TryParseLine("not-a-date\tZapvolt\t0/4", out r), "a line without a date is dropped");
            TestKit.Ok(!Debtors.TryParseLine("2026-12-23\t\t0/4", out r), "a line without a name is dropped");
            TestKit.Ok(!Debtors.TryParseLine("2026-12-23\tZapvolt\t0/0", out r), "a price of zero is not a debt");
            TestKit.Ok(!Debtors.TryParseLine("2026-12-23\tZapvolt\t4/4", out r), "a settled row is not a debt");
            TestKit.Ok(!Debtors.TryParseLine("2026-12-23\tZapvolt\tx/4", out r), "a non-number is dropped");

            List<DebtorRow> xs = Debtors.Parse(new string[]
            {
                "# debtors",
                "2026-12-23\tZapvolt\t0/4",
                "rubbish a person typed",
                "2026-12-24\tMirebrand\t1/3",
                ""
            });
            TestKit.Eq(xs.Count, 2, "the good rows survive a damaged file");
            TestKit.Eq(xs[1].Name, "Mirebrand", "and keep their order");

            TestKit.Eq(Debtors.Render(xs),
                "2026-12-23\tZapvolt\t0/4\r\n2026-12-24\tMirebrand\t1/3\r\n",
                "Render writes what Parse reads, CRLF, one row a line");
        }

        // ------------------------------------------------------------ the list

        private static void AddAndCap()
        {
            TestKit.Suite("Debtors: adding a row");

            List<DebtorRow> one = Debtors.Add(null, "Zapvolt", Day, 4, 0);
            TestKit.Eq(one.Count, 1, "an empty list takes the first row");

            List<DebtorRow> two = Debtors.Add(one, "Mirebrand", Day, 3, 0);
            TestKit.Eq(one.Count, 1, "Add does not touch the list it was given");
            TestKit.Eq(two.Count, 2, "the new list has both");

            TestKit.Eq(Debtors.Add(two, "Quillrest", Day, 4, 4).Count, 2,
                "a row that paid in full is never a debt");
            TestKit.Eq(Debtors.Add(two, "   ", Day, 4, 0).Count, 2, "a blank name is refused");
            TestKit.Eq(Debtors.Add(two, null, Day, 4, 0).Count, 2, "no name is refused");
            TestKit.Eq(Debtors.Add(two, "Quillrest", Day, 0, 0).Count, 2, "a price of zero is refused");

            // The same name twice is two rows: the program cannot tell two
            // people apart, so it keeps the dates and lets the owner judge.
            List<DebtorRow> twice = Debtors.Add(Debtors.Add(null, "Zapvolt", Day, 4, 0),
                "ZAPVOLT", Day.AddDays(3), 3, 0);
            TestKit.Eq(twice.Count, 2, "a repeat offence is a second row, not an overwrite");
            TestKit.Eq(twice[0].Name, "Zapvolt", "the first spelling is kept as written");

            // A file that grows for a year must not grow without end.
            List<DebtorRow> many = null;
            for (int i = 0; i < Debtors.MaxPerName + 5; i++)
                many = Debtors.Add(many, "Zapvolt", Day.AddDays(i), 4, 0);
            TestKit.Eq(Debtors.Owed(many, "zapvolt").Count, Debtors.MaxPerName,
                "one name keeps at most MaxPerName rows");
            TestKit.Eq(Debtors.Owed(many, "zapvolt")[Debtors.MaxPerName - 1].When.Day,
                Day.AddDays(Debtors.MaxPerName + 4).Day, "the newest row is the one kept");

            List<DebtorRow> crowd = null;
            for (int i = 0; i < Debtors.MaxRows + 7; i++)
                crowd = Debtors.Add(crowd, "Name" + i.ToString(CultureInfo.InvariantCulture), Day.AddMinutes(i), 4, 0);
            TestKit.Eq(crowd.Count, Debtors.MaxRows, "the whole list is capped too");
            TestKit.Eq(crowd[crowd.Count - 1].Name, "Name" + (Debtors.MaxRows + 6).ToString(CultureInfo.InvariantCulture),
                "the oldest rows are the ones dropped");
        }

        private static void Lookup()
        {
            TestKit.Suite("Debtors: finding a name");

            List<DebtorRow> xs = Three();

            TestKit.Eq(Debtors.Owed(xs, "ZAPVOLT").Count, 2, "a name is matched whatever its case");
            TestKit.Eq(Debtors.Owed(xs, " zapvolt ").Count, 2, "and whatever the spaces around it");
            TestKit.Eq(Debtors.Owed(xs, "Mirebrand").Count, 1, "the other name is separate");
            TestKit.Eq(Debtors.Owed(xs, "Quillrest").Count, 0, "a player with no debt has no rows");
            TestKit.Eq(Debtors.Owed(xs, null).Count, 0, "no name, no rows");
            TestKit.Eq(Debtors.Owed(null, "Zapvolt").Count, 0, "no list, no rows");

            TestKit.Ok(Debtors.Owes(xs, "zapvolt"), "Owes says yes for a debtor");
            TestKit.Ok(!Debtors.Owes(xs, "Quillrest"), "and no for everybody else");

            TestKit.Eq(Debtors.OwedDiv(xs, "zapvolt"), 6, "what is still owed: (4-0) + (4-2)");
            TestKit.Eq(Debtors.OwedDiv(xs, "Mirebrand"), 2, "a partial payment is subtracted");
            TestKit.Eq(Debtors.OwedDiv(xs, "Quillrest"), 0, "nothing owed by a stranger");
        }

        private static void NoteText()
        {
            TestKit.Suite("Debtors: the note in the feed");

            TestKit.Eq(Debtors.Note(Three(), "Quillrest"), null, "no note for a player who owes nothing");
            TestKit.Eq(Debtors.Note(null, "Zapvolt"), null, "no list, no note");

            List<DebtorRow> one = Debtors.Add(null, "Zapvolt", Day, 4, 0);
            TestKit.Eq(Debtors.Note(one, "zapvolt"), "кинул 23.12 на 4 div",
                "one unpaid round: the day and the price");

            List<DebtorRow> part = Debtors.Add(null, "Mirebrand", Day, 3, 1);
            TestKit.Eq(Debtors.Note(part, "Mirebrand"), "недоплатил 23.12: 1 из 3 div",
                "a partial payment is said as it is, not as a bilk");

            TestKit.Eq(Debtors.Note(Three(), "Zapvolt"),
                "кинул 2 раза, последний 25.12, долг 6 div",
                "several rounds: how many, the last day, the whole debt");

            // Russian counts the word: 2-4 «раза», 5 and up «раз». The count was
            // pasted in front of a hard-coded «раза», so from the fifth debt on
            // the line he reads while deciding whether to invite somebody said
            // «кинул 5 раза» (review 46, 2026-12-23). PayPanelModel.Unattributed
            // already does this job correctly two files away.
            TestKit.Eq(Debtors.Note(Many("Quillrest", 5), "quillrest"),
                "кинул 5 раз, последний 27.12, долг 20 div", "five debts: «5 раз»");
            TestKit.Eq(Debtors.Note(Many("Quillrest", 3), "Quillrest"),
                "кинул 3 раза, последний 25.12, долг 12 div", "three: «3 раза»");
            TestKit.Eq(Debtors.Note(Many("Quillrest", 4), "Quillrest"),
                "кинул 4 раза, последний 26.12, долг 16 div", "four: «4 раза»");
            TestKit.Eq(Debtors.Note(Many("Quillrest", 11), "Quillrest"),
                "кинул 11 раз, последний 02.01, долг 44 div", "eleven: «11 раз»");
        }

        // n dated debts of 4 div under one name, a day apart from Day.
        private static List<DebtorRow> Many(string name, int n)
        {
            List<DebtorRow> xs = null;
            for (int i = 0; i < n; i++) xs = Debtors.Add(xs, name, Day.AddDays(i), 4, 0);
            return xs;
        }

        // ------------------------------------------------------------ paying later

        private static void PayLater()
        {
            TestKit.Suite("Debtors: a player who pays later");

            List<DebtorRow> xs = Three();

            List<DebtorRow> part = Debtors.Settle(xs, "zapvolt", 1);
            TestKit.Eq(Debtors.OwedDiv(part, "Zapvolt"), 5, "a part payment lowers the debt");
            TestKit.Eq(Debtors.Owed(part, "Zapvolt").Count, 2, "but keeps both rows");
            TestKit.Eq(Debtors.OwedDiv(xs, "Zapvolt"), 6, "Settle does not touch the list it was given");

            List<DebtorRow> gone = Debtors.Settle(xs, "Zapvolt", 4);
            TestKit.Eq(Debtors.Owed(gone, "Zapvolt").Count, 1,
                "the oldest debt is cleared first and its row leaves");
            TestKit.Eq(Debtors.OwedDiv(gone, "Zapvolt"), 2, "the rest is still owed");

            List<DebtorRow> clean = Debtors.Settle(xs, "ZAPVOLT", 99);
            TestKit.Eq(Debtors.Owed(clean, "Zapvolt").Count, 0, "paying everything clears the name");
            TestKit.Eq(clean.Count, 1, "and leaves the other debtors alone");

            TestKit.Eq(Debtors.Settle(xs, "Quillrest", 4).Count, xs.Count, "a stranger's payment changes nothing");
            TestKit.Eq(Debtors.Settle(xs, "Zapvolt", 0).Count, xs.Count, "a payment of nothing changes nothing");
            TestKit.Eq(Debtors.Settle(xs, "Zapvolt", -3).Count, xs.Count, "a negative payment is refused");
        }

        private static void ClearAndForget()
        {
            TestKit.Suite("Debtors: the owner clears it");

            List<DebtorRow> xs = Three();

            List<DebtorRow> f = Debtors.Forget(xs, "ZAPVOLT");
            TestKit.Eq(f.Count, 1, "forgetting a name drops all of its rows");
            TestKit.Eq(f[0].Name, "Mirebrand", "and nobody else's");
            TestKit.Eq(xs.Count, 3, "Forget does not touch the list it was given");

            TestKit.Eq(Debtors.Forget(xs, "Quillrest").Count, 3, "forgetting a stranger changes nothing");

            string dir = Temp();
            try
            {
                Debtors.Save(dir, xs);
                TestKit.Ok(File.Exists(Debtors.FileIn(dir)), "the file is there before the clear");
                TestKit.Ok(Debtors.Erase(dir), "Erase reports success");
                TestKit.Ok(!File.Exists(Debtors.FileIn(dir)), "and the file is gone");
                TestKit.Eq(Debtors.Load(dir).Count, 0, "a missing file reads as an empty list");
                TestKit.Ok(Debtors.Erase(dir), "erasing nothing is still success");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        private static void FileRoundTrip()
        {
            TestKit.Suite("Debtors: the file");

            string dir = Temp();
            try
            {
                TestKit.Eq(Debtors.FileIn(dir), Path.Combine(dir, "debtors.txt"), "named beside the logs");
                TestKit.Eq(Debtors.Load(dir).Count, 0, "nothing read before anything is written");

                List<DebtorRow> xs = Three();
                TestKit.Ok(Debtors.Save(dir, xs), "Save makes the folder and writes");

                List<DebtorRow> back = Debtors.Load(dir);
                TestKit.Eq(back.Count, 3, "every row comes back");
                TestKit.Eq(back[0].Name, "Zapvolt", "with its name");
                TestKit.Eq(Debtors.OwedDiv(back, "zapvolt"), 6, "and its numbers");
                TestKit.Eq(Debtors.Note(back, "Zapvolt"), Debtors.Note(xs, "Zapvolt"),
                    "a restart shows the same note");

                TestKit.Ok(Debtors.Save(dir, null), "saving nothing is not a crash");
                TestKit.Eq(Debtors.Load(dir).Count, 0, "and empties the file");

                TestKit.Ok(!Debtors.Save(null, xs), "no folder, no save, no exception");
                TestKit.Eq(Debtors.Load(null).Count, 0, "no folder, an empty list");
                TestKit.Eq(Debtors.Load(Path.Combine(dir, "nope")).Count, 0, "a folder that is not there reads empty");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        private static void Privacy()
        {
            TestKit.Suite("Debtors: nothing secret in the file");

            // A name is all the file ever holds of a player. Anything a player
            // could put in it that would break the line shape is removed, and
            // no message text is stored at all: the row has nowhere to put it.
            DebtorRow r = new DebtorRow("Zap\tvolt\r\nmore", Day, 4, 0);
            TestKit.Eq(r.Name, "Zap volt more", "tabs and newlines in a name become spaces");
            TestKit.Eq(Debtors.Line(r).Split('\t').Length, 3, "so a row is always three columns");

            DebtorRow back;
            TestKit.Ok(Debtors.TryParseLine(Debtors.Line(r), out back), "and still parses");
            TestKit.Eq(back.Name, "Zap volt more", "with the cleaned name");

            TestKit.Eq(Debtors.Key("  ZapVolt "), "zapvolt", "the key is trimmed and lowered");
            TestKit.Eq(Debtors.Key(null), "", "no name, no key");
        }
    }
}
