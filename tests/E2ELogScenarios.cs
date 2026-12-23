using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;

namespace PoeChatMacro
{
    // End-to-end rounds about the ONE thing between the game and this program:
    // the tail of Client.txt. Everything above it has a scenario of its own -
    // these are about what happens when the file itself misbehaves, which the
    // owner cannot see and cannot work around:
    //
    //   tail 1. a line that arrives in two reads, the cut inside a letter;
    //   tail 2. the log replaced by a SHORTER file (the game's own rotation);
    //   tail 3. the log replaced by a BIGGER one.
    //
    // The window, its watcher, its engine and its sender are the real ones, as
    // in E2EScenarios; only the writing into Client.txt is done here, byte by
    // byte, because a whole line written through "log" can never be cut. The
    // scenarios are numbered by their area, not on from E2EScenarios' seven:
    // this wave adds a file an area and plain numbers would collide.
    //
    // Every name and every message here is invented.
    internal static class E2ELogScenarios
    {
        public static void RunAll()
        {
            // The two steps this area added, and the line shape it writes:
            // proven before any scenario leans on them.
            E2ELogSteps.SelfTest();

            TestKit.Suite("E2E: the tail of the game's own log");
            string station = E2EHarness.StationName();
            if (Environment.UserInteractive)
            {
                TestKit.Skip("every log-tail scenario", "this process is on an interactive window station (" + station
                    + "): the window would open on the owner's desktop - run the suites through tools\\quiet\\quiet.ps1");
                return;
            }
            Console.WriteLine("      window station " + station + ", not interactive"
                + (E2EScript.RedMode ? "; RED MODE (" + E2EScript.RedVariable + "=1): each red line replaces its step" : ""));

            foreach (E2EScenario sc in Scenarios()) E2EScript.Run(sc, Bugs);
        }

        private static E2EScenario[] Scenarios()
        {
            return new E2EScenario[]
            {
                new E2EScenario("tail 1. a request cut in half between two reads of the log", null, false, SplitAcrossTwoReads),
                new E2EScenario("tail 2. the log replaced by a shorter file: the old requests are read again", null, false, ReplacedByAShorterFile),
                new E2EScenario("tail 3. the log replaced by a bigger file", null, false, ReplacedByABiggerFile)
            };
        }

        // The program's bugs these scenarios found. A "known" step names one;
        // it is reported, never counted, and fails the day it passes.
        private static readonly Dictionary<string, string> Bugs = new Dictionary<string, string>
        {
            {
                // FIXED 2026-12-23: LogTail keeps one decoder across reads
                // (ChatLog.cs, _utf8 beside _pending). Kept for the record.
                "tail-splits-utf8",
                "A line of the log that arrives in two reads loses the character the cut fell inside: LogTail.ReadNew "
                + "decodes each read on its own (ChatLog.cs:467, Encoding.UTF8.GetString(buf, 0, read)) and only THEN "
                + "joins the pieces (ChatLog.cs:475, _pending += chunk), so the dangling lead byte and the orphan "
                + "continuation byte each become U+FFFD before they can be put back together. The name in "
                + "\"@From <name>: +\" is then not the name: /invite goes to somebody who does not exist, one of the "
                + "five slots is spent on him, and the engine's repeat guard remembers the broken spelling. Only a "
                + "name outside ASCII can be hit - a Cyrillic one, which is most of his buyers. The decode has to "
                + "carry its state across reads (Encoding.UTF8.GetDecoder(), kept beside _pending) instead of "
                + "starting again on every chunk"
            },
            {
                // FIXED 2026-12-23: the tail tells one log from another by its
                // opening bytes, not by its length (ChatLog.cs, LogTail.SameLog).
                // Kept for the record.
                "tail-skips-a-bigger-file",
                "The tail only notices a replaced log when the new file is SHORTER: ReadNew rewinds to 0 on "
                + "len < _pos (ChatLog.cs:454) and otherwise seeks straight to the place it left off "
                + "(ChatLog.cs:453-457). A log replaced by a file that is already BIGGER is therefore read from that "
                + "old offset on, so every line of the new file in front of it - a buyer's '+' among them - is never "
                + "read at all, and the line the offset falls inside is handed to the engine as a fragment. The "
                + "game's own rotation writes a short file and is covered; a replacement that arrives bigger (a "
                + "restored copy, a synced folder, a log put back by hand) is not. Nothing but the length is looked "
                + "at - not the file's identity, not its opening banner"
            }
        };

        // ------------------------------------------------------------ tail 1
        //
        // The game writes its log a line at a time, but the tail reads whatever
        // has arrived when it looks, and a 300 ms poll lands in the middle of a
        // line often enough. ReadNew holds an unterminated tail for the next
        // read, and the character the cut fell inside with it: the decode is one
        // decoder's, kept across the reads, so the half character waits in it
        // instead of being spent on a U+FFFD before the pieces can meet.
        // "logsplit" waits until the tail really has read the first piece, so
        // the two can never arrive together and leave this scenario proving
        // nothing.
        //
        // A Cyrillic name first, read whole, as the control: without it a
        // failure here would say nothing about the cut.

        private static readonly string[] SplitAcrossTwoReads =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "// read in one piece, a Cyrillic name is invited exactly as it is written",
            "log       @From Покупатель2: +",
            "typed     /invite Покупатель2              within 4000",
            "journal   INVITE sent Покупатель2          within 4000",
            "mark",
            "// the same request, written in two pieces with the cut inside one letter",
            "logsplit  7 @From Покупатель1: +",
            "logsplit  rest",
            "journal   DECIDE action=invite             within 4000",
            "typed     /invite *                        within 4000",
            "settle                                     within 4000",
            "// either way one of his five slots is now spent - here, on the buyer",
            "field     engine.InvitesSent = 2",
            "red:      count /invite * = 2",
            "count     /invite * = 1",
            "count     /invite Покупатель1 = 1"
        };

        // ------------------------------------------------------------ tail 2
        //
        // The rotation the game itself does: Client.txt is put aside and a
        // fresh, shorter one takes its place. ReadNew sees a file shorter than
        // the place it left off and starts again from 0 - which is right, and
        // which also means every request still written in that file is read a
        // second time. Nothing in the tail can tell an old line from a new one;
        // what keeps the owner from inviting the same man twice is the engine's
        // own list of who has been invited. This says so out loud, because the
        // day that list is shortened the tail will still be replaying.

        private static readonly string[] ReplacedByAShorterFile =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "journal   INVITE sent Buyer1               within 4000",
            "// two more lines, so that the log stands well past the length of the",
            "// one line its replacement holds - and each of them read, so that the",
            "// tail is known to be at the end of the file when it is replaced",
            "log       @From Probe1: zzz",
            "journal   CHAT Probe1: zzz                 within 4000",
            "log       @From Probe2: zzz",
            "journal   CHAT Probe2: zzz                 within 4000",
            "mark",
            "// the game rotates its log: a shorter file that still carries his old '+'",
            "replace   shorter @From Buyer1: +",
            "// the tail rewound to 0 and read that stale request again ...",
            "journal   CHAT Buyer1: +                   within 6000",
            "// ... and only the engine's own memory of him keeps it from inviting him twice",
            "journal   DECIDE action=ignore             within 6000",
            "red:      count /invite Buyer1 = 1",
            "count     /invite Buyer1 = 0",
            "// and the tail goes on working on the file that took the old one's place",
            "log       @From Runner2: +",
            "typed     /invite Runner2                  within 6000",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------ tail 3
        //
        // The other replacement: a file that is already bigger than the one it
        // replaces. Length alone says nothing here - only a SHORTER file makes
        // a tail that watches the length rewind - so the file is told by its
        // opening instead, and a log whose opening is not the one being read is
        // read from its first line. Written here with a request on each side of
        // the offset the tail held: both have to be heard, and the one in front
        // of that offset is the one a length alone loses.

        private static readonly string[] ReplacedByABiggerFile =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "log       : Buyer1 has joined the area.",
            "journal   PARTY arrived Buyer1 arrived=1   within 4000",
            "log       @From Probe1: zzz",
            "journal   CHAT Probe1: zzz                 within 4000",
            "mark",
            "// a log replaced by one that is already bigger: a request at its head,",
            "// before the place the tail left off, and another at its very end",
            "replace   longer @From Buyer2: + ;; @From Buyer3: +",
            "// the one past that place is heard",
            "journal   CHAT Buyer3: +                   within 6000",
            "typed     /invite Buyer3                   within 6000",
            "settle                                     within 6000",
            "red:      count /invite Buyer3 = 0",
            "count     /invite Buyer3 = 1",
            "// and so is the one in front of it",
            "count     /invite Buyer2 = 1"
        };
    }

    // ==================================================================== two steps of its own
    //
    // The step list in E2EScenarios.cs cannot write half a line or put another
    // file in the log's place, and no other area needs either; these two are
    // appended there and live here, with SelfTest below proving them.
    //
    //   logsplit <k> <message>   the client's header and the first k BYTES of
    //                            the message, with no newline, where byte k
    //                            falls inside a UTF-8 character; then waits
    //                            until the window's tail has read it, so the
    //                            cut is a fact of the run and not a hope
    //   logsplit rest            the rest of that message, and the newline
    //   replace shorter <message>
    //                            Client.txt replaced by a file holding that
    //                            one line - shorter than what it replaces
    //   replace longer <first> ;; <last>
    //                            replaced by a BIGGER file: <first>, filler
    //                            until the file is past the old length, then
    //                            <last>. So <first> stands in front of the
    //                            place the tail left off and <last> past it
    //
    // Both forms of "replace" put the file in place by writing a new one
    // beside it, deleting and renaming - never by truncating the file the
    // watcher is reading, which would be seen as a rotation for as long as the
    // write took and would make the bigger-file scenario a coin toss.
    internal static class E2ELogSteps
    {
        private const string Crlf = "\r\n";
        private const string Stamp = "yyyy/MM/dd HH:mm:ss";
        // A line of the client's own that means nothing to either reading of
        // the log: ChatLog.Parse finds no phrase in it and ParseFeed refuses a
        // body that opens with '[' (ParseLocal).
        private const string Filler = "[SHADER] Delay: OFF";
        // How far past the old length the filler is taken, so that the place
        // the tail left off lands inside the filler and never inside <last>.
        private const int Margin = 64;
        private const int WaitMs = 6000;
        private const int PollMs = 20;

        private static readonly UTF8Encoding Enc = new UTF8Encoding(false);

        // What "logsplit <k> <message>" kept back for "logsplit rest".
        private static byte[] rest;

        // ---------------------------------------------------------------- the steps

        public static bool Split(E2EHarness h, string arg, out string detail)
        {
            detail = "";
            if (arg == "rest")
            {
                if (rest == null) { detail = "\"logsplit rest\" with no \"logsplit <k> <message>\" before it"; return false; }
                byte[] tail = rest;
                rest = null;
                Append(LogPath(h), tail);
                detail = tail.Length + " more byte(s), and the line ends";
                return true;
            }

            int sp = arg.IndexOf(' ');
            int k;
            if (sp < 0 || !int.TryParse(arg.Substring(0, sp), NumberStyles.Integer, CultureInfo.InvariantCulture, out k))
            {
                detail = "\"logsplit\" wants \"<k> <message>\" or \"rest\", not \"" + arg + "\"";
                return false;
            }
            string message = arg.Substring(sp + 1);

            string prefix = Prefix();
            if (Enc.GetByteCount(prefix) != prefix.Length)
            {
                detail = "the client's header is not all ASCII here, so a byte count of the message cannot be taken from it";
                return false;
            }
            byte[] all = Enc.GetBytes(prefix + message + Crlf);
            int cut = prefix.Length + k;
            if (cut <= 0 || cut >= all.Length)
            {
                detail = "k = " + k + " is outside a message of " + (all.Length - prefix.Length - Crlf.Length) + " byte(s)";
                return false;
            }
            if ((all[cut] & 0xC0) != 0x80)
            {
                detail = "byte " + k + " of the message is " + Hex(all[cut])
                    + ", which starts a character of its own: the cut has to fall INSIDE one (a continuation byte, 0x80-0xBF)";
                return false;
            }

            byte[] head = new byte[cut];
            Array.Copy(all, 0, head, 0, cut);
            rest = new byte[all.Length - cut];
            Array.Copy(all, cut, rest, 0, rest.Length);

            string before = Pending(h);
            if (before == null) { detail = "the window has no tail to read it"; return false; }
            if (before.Length > 0) { detail = "the tail already holds " + before.Length + " characters of an unfinished line"; return false; }

            Stopwatch sw = Stopwatch.StartNew();
            Append(LogPath(h), head);
            bool got = h.WaitUntil(delegate { string p = Pending(h); return p != null && p.Length > 0; }, WaitMs);
            string now = Pending(h);
            if (!got || now == null || now.Length == 0)
            {
                detail = "the tail never read the first piece: nothing unfinished in it after " + WaitMs + " ms";
                return false;
            }
            char last = now[now.Length - 1];
            detail = cut + " byte(s) written, cut at byte " + k + " of the message (" + Hex(all[cut - 1]) + " " + Hex(all[cut])
                + "); " + sw.ElapsedMilliseconds + " ms later the tail holds " + now.Length + " unfinished character(s) ending "
                + (last == '\uFFFD'
                    ? "U+FFFD - the half character is already lost"
                    : "U+" + ((int)last).ToString("X4", CultureInfo.InvariantCulture) + " - the half character was carried over");
            return true;
        }

        public static bool Replace(E2EHarness h, string arg, out string detail)
        {
            detail = "";
            int sp = arg.IndexOf(' ');
            if (sp < 0) { detail = "\"replace\" wants \"shorter <message>\" or \"longer <first> ;; <last>\""; return false; }
            string mode = arg.Substring(0, sp);
            string[] parts = arg.Substring(sp + 1).Split(new string[] { " ;; " }, StringSplitOptions.None);

            string path = LogPath(h);
            if (!File.Exists(path)) { detail = "there is no log to replace at " + path; return false; }
            long was = new FileInfo(path).Length;
            long left = Pos(h);
            if (left < 0) { detail = "the window has no tail reading it"; return false; }

            byte[] made;
            int lastAt;
            string why;
            if (mode == "shorter")
            {
                made = Shorter(parts[0]);
                lastAt = 0;
                // ReadNew rewinds on a file shorter than the place IT left
                // off, which is not the same as the length of the old file.
                why = made.Length < left ? ""
                    : "the replacement is " + made.Length + " byte(s) and the tail had read only " + left
                      + ": the rewind this step is about would not happen. Write more log lines before it";
            }
            else if (mode == "longer")
            {
                if (parts.Length < 2) { detail = "\"replace longer\" wants \"<first> ;; <last>\""; return false; }
                if (left != was)
                {
                    detail = "the tail stands at " + left + " and the log is " + was
                        + " byte(s): it has not read the log to its end, so where the replacement's lines fall"
                        + " either side of its place cannot be said. Wait for the last log line first";
                    return false;
                }
                made = Longer(parts[0], parts[parts.Length - 1], was, out lastAt, out why);
            }
            else { detail = "no \"replace " + mode + "\": it is \"shorter\" or \"longer\""; return false; }
            if (why.Length > 0) { detail = why; return false; }
            if (made == null) { detail = "no replacement file was built"; return false; }

            string beside = path + ".replacing";
            File.WriteAllBytes(beside, made);
            for (int attempt = 0; ; attempt++)
            {
                try { File.Delete(path); File.Move(beside, path); break; }
                catch (IOException)
                {
                    // The watcher has it open this instant, or the name has not
                    // gone yet. Both pass; the tail sees no file meanwhile and
                    // keeps its place.
                    if (attempt >= 100) throw;
                    Thread.Sleep(PollMs);
                }
            }

            Stopwatch sw = Stopwatch.StartNew();
            bool read = h.WaitUntil(delegate { return Pos(h) == made.Length; }, WaitMs);
            detail = "was " + was + " byte(s) and read to " + left + ", now " + made.Length
                + (mode == "longer" ? " with its last line at " + lastAt : "")
                + "; the tail stands at " + Pos(h) + " after " + sw.ElapsedMilliseconds + " ms";
            if (!read) detail = "the tail never read the replacement to its end: " + detail;
            return read;
        }

        // ---------------------------------------------------------------- the files

        // The one line, as the client would have written it.
        internal static byte[] Shorter(string message)
        {
            return Enc.GetBytes(Line(message) + Crlf);
        }

        // first, then filler until the file stands past oldLen + Margin, then
        // last. lastAt is the byte the last line starts at: the tail left off
        // at oldLen or earlier, so first lies behind it and last ahead of it.
        internal static byte[] Longer(string first, string last, long oldLen, out int lastAt, out string why)
        {
            why = "";
            lastAt = 0;
            StringBuilder head = new StringBuilder();
            head.Append(Line(first)).Append(Crlf);
            int firstLen = Enc.GetByteCount(head.ToString());
            if (firstLen + 8 > oldLen)
            {
                why = "the log being replaced is only " + oldLen + " byte(s) and the replacement's first line is "
                    + firstLen + ": the place the tail left off would fall inside that first line instead of behind it."
                    + " Write a few more log lines before this step";
                return null;
            }
            while (Enc.GetByteCount(head.ToString()) <= oldLen + Margin) head.Append(Line(Filler)).Append(Crlf);
            lastAt = Enc.GetByteCount(head.ToString());
            head.Append(Line(last)).Append(Crlf);
            byte[] made = Enc.GetBytes(head.ToString());
            if (made.Length <= oldLen)
                why = "the replacement came out at " + made.Length + " byte(s), not past " + oldLen;
            return made;
        }

        // The stamp, the thread number and the client's own header, exactly as
        // E2EHarness.Log writes them: read off the harness so the two cannot
        // drift apart.
        internal static string Line(string message)
        {
            return Prefix() + message;
        }

        private static string Prefix()
        {
            return DateTime.Now.ToString(Stamp, CultureInfo.InvariantCulture) + " "
                + (Environment.TickCount & int.MaxValue).ToString(CultureInfo.InvariantCulture) + Header();
        }

        private static string header;

        private static string Header()
        {
            if (header != null) return header;
            FieldInfo fi = typeof(E2EHarness).GetField("Header", BindingFlags.Static | BindingFlags.NonPublic);
            if (fi == null)
                throw new InvalidOperationException(
                    "E2EHarness.Header is gone: a log line cannot be written the way the client writes one");
            header = (string)fi.GetValue(null);
            return header;
        }

        private static void Append(string path, byte[] data)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using (FileStream fs = new FileStream(path, FileMode.Append, FileAccess.Write,
                        FileShare.ReadWrite | FileShare.Delete))
                        fs.Write(data, 0, data.Length);
                    return;
                }
                catch (IOException)
                {
                    if (attempt >= 100) throw;
                    Thread.Sleep(PollMs);       // the tail has it open this instant
                }
            }
        }

        private static string Hex(byte b)
        {
            return "0x" + b.ToString("X2", CultureInfo.InvariantCulture);
        }

        // ---------------------------------------------------------------- the window's tail

        private static string LogPath(E2EHarness h)
        {
            return (string)E2EHarness.F(h, "logPath");
        }

        // The LogTail the window's own watcher is reading with, or null before
        // there is one. Its place in the file and its unfinished tail are what
        // these scenarios are about, and nothing else can see them.
        private static object Tail(E2EHarness h)
        {
            object form = E2EHarness.F(h, "form");
            return form == null ? null : E2EHarness.F(form, "tail");
        }

        private static long Pos(E2EHarness h)
        {
            object t = Tail(h);
            return t == null ? -1 : (long)E2EHarness.F(t, "_pos");
        }

        private static string Pending(E2EHarness h)
        {
            object t = Tail(h);
            return t == null ? null : (string)E2EHarness.F(t, "_pending");
        }

        // ---------------------------------------------------------------- its own test
        //
        // Neither step opens a window, so what they are made of is checked
        // here instead: that the step list reads them, that the line they write
        // is the client's own line and not an approximation of it, and that the
        // byte scenario "tail 1" cuts at really is inside a letter while
        // the one before it is not.

        private const string Buyer = "Покупатель1";
        private const string Request = "@From " + Buyer + ": +";
        private const int InsideALetter = 7;      // "@From " is 6 bytes, then the lead byte of 'П'
        private const int BetweenLetters = 6;

        internal static void SelfTest()
        {
            TestKit.Suite("E2E steps of the log-tail area: logsplit and replace");

            string error;
            E2EStep a = E2EStep.Parse("logsplit  " + InsideALetter + " " + Request, out error);
            TestKit.Check(a != null && a.Verb == "logsplit" && a.Arg == InsideALetter + " " + Request,
                "\"logsplit <k> <message>\" reads as one step", a == null ? error : a.Verb + " | " + a.Arg);
            E2EStep b = E2EStep.Parse("logsplit  rest", out error);
            TestKit.Check(b != null && b.Verb == "logsplit" && b.Arg == "rest",
                "\"logsplit rest\" reads as one step", b == null ? error : b.Verb + " | " + b.Arg);
            E2EStep c = E2EStep.Parse("replace   longer @From Buyer2: + ;; @From Buyer3: +", out error);
            TestKit.Check(c != null && c.Verb == "replace" && c.Arg == "longer @From Buyer2: + ;; @From Buyer3: +",
                "\"replace longer <first> ;; <last>\" reads as one step", c == null ? error : c.Verb + " | " + c.Arg);

            // The line these steps write is a line of the client's: the engine
            // takes it for a whisper from the name it carries, text and all.
            ChatLine told = ChatLog.Trusted(Line(Request));
            TestKit.Check(told.Kind == ChatKind.Whisper && told.Name == Buyer && told.Text == "+",
                "a line written by this area is read as a whisper from the name it carries",
                told.Kind + ", a name of " + told.Name.Length + " character(s), text \"" + told.Text + "\"");

            // And the filler is a line the program has nothing to say about,
            // so a replacement file cannot invite anybody by accident.
            ChatLine nothing = ChatLog.Trusted(Line(Filler));
            TestKit.Check(nothing.Kind == ChatKind.None, "the filler line means nothing to either reading of the log",
                nothing.Kind + " " + nothing.Name);

            // Where the cut falls. This is the whole of scenario "tail 1": byte
            // 7 of the request is the second byte of 'П' and byte 6 is its first.
            byte[] bytes = Enc.GetBytes(Request);
            TestKit.Check((bytes[InsideALetter] & 0xC0) == 0x80,
                "byte " + InsideALetter + " of the request is inside a letter", Hex(bytes[InsideALetter]));
            TestKit.Check((bytes[BetweenLetters] & 0xC0) != 0x80,
                "byte " + BetweenLetters + " of the request starts one, so the step would refuse that k",
                Hex(bytes[BetweenLetters]));
            // Decoded as two pieces, each on its own - a decode that starts
            // again on every read - the letter is lost; decoded whole it is
            // not. This is the mechanism the scenario then proves is gone,
            // through the real window.
            string halves = Encoding.UTF8.GetString(bytes, 0, InsideALetter)
                + Encoding.UTF8.GetString(bytes, InsideALetter, bytes.Length - InsideALetter);
            TestKit.Check(halves != Request && halves.IndexOf('\uFFFD') >= 0,
                "decoded as two pieces and only then joined, the request is not the request",
                halves.Length + " character(s) against " + Request.Length + ", "
                + (halves.IndexOf('\uFFFD') >= 0 ? "U+FFFD at " + halves.IndexOf('\uFFFD') : "no U+FFFD"));
            TestKit.Check(Encoding.UTF8.GetString(bytes) == Request,
                "decoded whole, it is", "");

            // The replacement files.
            byte[] small = Shorter("@From Buyer1: +");
            TestKit.Check(small.Length > 0 && small[small.Length - 1] == (byte)'\n',
                "\"replace shorter\" writes one finished line", small.Length + " byte(s)");

            int lastAt;
            string why;
            byte[] big = Longer("@From Buyer2: +", "@From Buyer3: +", 300, out lastAt, out why);
            TestKit.Check(big != null && why.Length == 0, "\"replace longer\" builds its file", why);
            if (big != null)
            {
                TestKit.Check(big.Length > 300 && lastAt > 300,
                    "its last line starts past the place a 300-byte log left off",
                    big.Length + " byte(s) in all, the last line at " + lastAt);
                TestKit.Check(Enc.GetByteCount(Line("@From Buyer2: +") + Crlf) < 300,
                    "and its first line ends well in front of that place", "");
            }
            // A log too short for the twin is refused, not quietly turned into
            // a scenario that proves nothing.
            byte[] none = Longer("@From Buyer2: +", "@From Buyer3: +", 40, out lastAt, out why);
            TestKit.Check(none == null && why.Length > 0, "a log too short for that is refused", why);
        }
    }
}
