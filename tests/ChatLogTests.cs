using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PoeChatMacro
{
    // Task 1 of the auto-invite plan: the client-log parser and the tail reader.
    // Nothing here needs the game; the tail tests write their own temp file.
    internal static class ChatLogTests
    {
        public static void RunAll()
        {
            TestKit.Suite("ChatLog");
            ParseWhispers();
            ParseAreaLines();
            ParseRunAndReopen();
            TailHoldsPartialLines();
            TailRereadsAfterShrink();
            ReplayFixture();
        }

        private const string Real =
            "2026/12/18 13:05:28 104003859 3ef23181 [INFO Client 15528] @From Жабе: инв";

        private static void ParseWhispers()
        {
            TestKit.Eq(ChatLog.Parse(Real).Kind, ChatKind.Whisper, "a real @From line is a whisper");
            TestKit.Eq(ChatLog.Parse(Real).Name, "Жабе", "the name comes from the log");
            TestKit.Eq(ChatLog.Parse(Real).Text, "инв", "the text is everything after the colon");
            TestKit.Eq(ChatLog.Parse("... @From Жабе: инв").Text,
                "инв", "a line without a [tag] header still parses");
            TestKit.Eq(ChatLog.Parse("... @From <ZOV> Жабе: инв").Name,
                "Жабе", "a guild tag is stripped from the name");
            TestKit.Eq(ChatLog.Parse("... @To Жабе: тп").Kind,
                ChatKind.None, "our own outgoing whisper is ignored");
            TestKit.Eq(ChatLog.Parse("... @From Garnulist: Divine Orb так?").Text,
                "Divine Orb так?", "a colon-free item link survives whole");
            TestKit.Eq(ChatLog.Parse("... @From X: 12:30?").Text, "12:30?",
                "only the first colon splits name from text");
            TestKit.Eq(ChatLog.Parse("").Kind, ChatKind.None, "an empty line is nothing");
            TestKit.Eq(ChatLog.Parse(null).Kind, ChatKind.None, "a null line is nothing");
        }

        private static void ParseAreaLines()
        {
            string joined = "2026/12/18 13:10:25 104301406 3ef23181 [INFO Client 15528] : Shama__ has joined the area.";
            TestKit.Eq(ChatLog.Parse(joined).Kind, ChatKind.Joined, "an arrival is Joined");
            TestKit.Eq(ChatLog.Parse(joined).Name, "Shama__", "the arrival carries the name");
            TestKit.Eq(ChatLog.Parse("... : Shama__ has joined the area.").Name, "Shama__",
                "the join pattern is anchored on the trailing sentence");
            TestKit.Eq(ChatLog.Parse("... : Shama__ has left the area.").Kind, ChatKind.Left,
                "a departure is Left");
            TestKit.Eq(ChatLog.Parse("... : Shama__ has left the area.").Name, "Shama__",
                "the departure carries the name");
            // Review Focus 2: one anchor away from the join pattern.
            TestKit.Eq(ChatLog.Parse("... : You have joined trade chat channel 10 Русский.").Kind,
                ChatKind.None, "joining trade chat is not an arrival");
            TestKit.Eq(ChatLog.Parse("... : You have joined global chat channel 1 Русский.").Kind,
                ChatKind.None, "joining global chat is not an arrival");
            TestKit.Eq(ChatLog.Parse("... : You have joined the area.").Kind, ChatKind.None,
                "'You' never enters the roster");
            TestKit.Eq(ChatLog.Parse("... : You have left the area.").Kind, ChatKind.None,
                "'You' never leaves the roster either");
        }

        private static void ParseRunAndReopen()
        {
            TestKit.Eq(ChatLog.Parse("... Generating level 80 area \"Sanctum_4_Foyer_3\" with seed 1").Kind,
                ChatKind.RunStart, "entering a new area starts a round");
            TestKit.Eq(ChatLog.Parse("2026/12/18 13:03:47 ***** LOG FILE OPENING *****").Kind,
                ChatKind.LogReopened, "a reopened log is a fresh start");
        }

        private static string TempPath()
        {
            return Path.Combine(Path.GetTempPath(),
                "poe-chatlog-test-" + Guid.NewGuid().ToString("N") + ".txt");
        }

        private static void Append(string path, string s)
        {
            using (FileStream fs = new FileStream(path, FileMode.Append, FileAccess.Write,
                FileShare.ReadWrite | FileShare.Delete))
            {
                byte[] b = Encoding.UTF8.GetBytes(s);
                fs.Write(b, 0, b.Length);
            }
        }

        private static void TailHoldsPartialLines()
        {
            string path = TempPath();
            try
            {
                File.WriteAllText(path, "old1\r\nold2\r\nold3\r\n");
                LogTail tail = new LogTail(path);
                TestKit.Eq(tail.ReadNew().Count, 0, "history is never replayed");

                Append(path, "a\r\nb\r\nhalf");
                List<string> got = tail.ReadNew();
                TestKit.Eq(TestKit.Join(got), "a|b", "whole lines come back, the fragment is held");

                // Review Focus 1: the game flushes mid-line.
                Append(path, "-line\r\n");
                TestKit.Eq(TestKit.Join(tail.ReadNew()), "half-line",
                    "the fragment is completed by its newline, not invented");

                TestKit.Eq(tail.ReadNew().Count, 0, "a quiet file yields nothing");
            }
            finally { try { File.Delete(path); } catch (IOException) { } }
        }

        private static void TailRereadsAfterShrink()
        {
            string path = TempPath();
            try
            {
                File.WriteAllText(path, "old1\r\nold2\r\n");
                LogTail tail = new LogTail(path);
                tail.ReadNew();
                File.WriteAllText(path, "fresh\r\n");
                TestKit.Eq(TestKit.Join(tail.ReadNew()), "fresh",
                    "a shrunken file is read from the top again");
            }
            finally { try { File.Delete(path); } catch (IOException) { } }
        }

        private static void TailMissingFile()
        {
            LogTail tail = new LogTail(Path.Combine(Path.GetTempPath(), "poe-no-such-file.txt"));
            TestKit.Eq(tail.ReadNew().Count, 0, "a missing log is empty, not an exception");
        }

        // samples/ is git-ignored, so the fixture may simply not be here.
        private static string FindFixture()
        {
            string[] roots = new string[] { Environment.CurrentDirectory, AppDomain.CurrentDomain.BaseDirectory };
            for (int i = 0; i < roots.Length; i++)
            {
                DirectoryInfo d = new DirectoryInfo(roots[i]);
                for (int up = 0; up < 6 && d != null; up++)
                {
                    string cand = Path.Combine(d.FullName, "samples\\seller-hansken.txt");
                    if (File.Exists(cand)) return cand;
                    d = d.Parent;
                }
            }
            return null;
        }

        private static void ReplayFixture()
        {
            TailMissingFile();
            string path = FindFixture();
            if (path == null)
            {
                TestKit.Skip("replay samples/seller-hansken.txt", "fixture absent (samples/ is git-ignored)");
                return;
            }
            int whispers = 0;
            int bad = 0;
            Dictionary<string, bool> senders = new Dictionary<string, bool>();
            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                ChatLine cl = ChatLog.Parse(line);
                if (cl.Kind != ChatKind.Whisper) continue;
                whispers++;
                senders[cl.Name] = true;
                if (cl.Name.Length == 0 || cl.Name == "You") bad++;
            }
            TestKit.Eq(whispers, 94, "the fixture holds 94 inbound whispers");
            TestKit.Eq(senders.Count, 67, "from 67 distinct senders");
            TestKit.Eq(bad, 0, "no whisper parsed to an empty name or to You");
        }
    }
}
