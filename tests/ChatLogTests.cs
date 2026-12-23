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
            TailJoinsACharacterCutInTwo();
            TailStartsAgainOnAnotherFile();
            TailDropsAHalfCharacterWithTheFileItCameFrom();
            ReplayFixture();
            PartyFull();
            FeedChannels();
            FeedStamp();
            FeedSkipsWhatIsNotChat();
            FeedGuildTag();
            FeedAgreesWithEngine();
            FeedDisagreesWithParse();
            FeedKeepsTheWholeText();
            FeedChannelIsDecidedByTheStart();
            FeedShapes();
            FeedNothing();
            TrustedSilencesForgeries();
            TrustedKeepsAWhisperAWhisper();
            TrustedHoldsEachLineToItsOwnNews();
            TrustedSilencesWhatTheChannelLetThrough();
            TrustedHoldsEachKindToItsShape();
            TrustedKeepsRealLines();
            TrustedRuleAsATable();
            TrustedHoldsTheChannelToo();
            TrustedCarriesTheFeedId();
            TrustedHoldsOnGeneratedLines();
            TrustedOnASecondRealLog();
            TrustedTakesTheTradeLines();
        }

        private const string Real =
            "2026/12/18 13:05:28 104003859 3ef23181 [INFO Client 15528] @From Торн: инв";

        private static void ParseWhispers()
        {
            TestKit.Eq(ChatLog.Parse(Real).Kind, ChatKind.Whisper, "a real @From line is a whisper");
            TestKit.Eq(ChatLog.Parse(Real).Name, "Торн", "the name comes from the log");
            TestKit.Eq(ChatLog.Parse(Real).Text, "инв", "the text is everything after the colon");
            TestKit.Eq(ChatLog.Parse("... @From Торн: инв").Text,
                "инв", "a line without a [tag] header still parses");
            TestKit.Eq(ChatLog.Parse("... @From <ZOV> Торн: инв").Name,
                "Торн", "a guild tag is stripped from the name");
            TestKit.Eq(ChatLog.Parse("... @To Торн: тп").Kind,
                ChatKind.None, "our own outgoing whisper is ignored");
            TestKit.Eq(ChatLog.Parse("... @From Dunbarrow: Divine Orb так?").Text,
                "Divine Orb так?", "a colon-free item link survives whole");
            TestKit.Eq(ChatLog.Parse("... @From X: 12:30?").Text, "12:30?",
                "only the first colon splits name from text");
            TestKit.Eq(ChatLog.Parse("").Kind, ChatKind.None, "an empty line is nothing");
            TestKit.Eq(ChatLog.Parse(null).Kind, ChatKind.None, "a null line is nothing");
        }

        private static void ParseAreaLines()
        {
            string joined = "2026/12/18 13:10:25 104301406 3ef23181 [INFO Client 15528] : Taleron has joined the area.";
            TestKit.Eq(ChatLog.Parse(joined).Kind, ChatKind.Joined, "an arrival is Joined");
            TestKit.Eq(ChatLog.Parse(joined).Name, "Taleron", "the arrival carries the name");
            TestKit.Eq(ChatLog.Parse("... : Taleron has joined the area.").Name, "Taleron",
                "the join pattern is anchored on the trailing sentence");
            TestKit.Eq(ChatLog.Parse("... : Taleron has left the area.").Kind, ChatKind.Left,
                "a departure is Left");
            TestKit.Eq(ChatLog.Parse("... : Taleron has left the area.").Name, "Taleron",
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

        // Part of a line, as the game leaves it between two of its own writes.
        private static void Append(string path, byte[] data, int from, int count)
        {
            using (FileStream fs = new FileStream(path, FileMode.Append, FileAccess.Write,
                FileShare.ReadWrite | FileShare.Delete))
                fs.Write(data, from, count);
        }

        private static void Erase(string path)
        {
            try { File.Delete(path); } catch (IOException) { }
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

        // tail-splits-utf8. The game writes its log a line at a time, but the
        // tail reads whatever has arrived when it looks, and a 300 ms poll lands
        // inside a character often enough. Decoded chunk by chunk, the character
        // the cut fell inside is two U+FFFD before the pieces can be put back
        // together - and a name read like that is not the name.
        private static void TailJoinsACharacterCutInTwo()
        {
            string path = TempPath();
            try
            {
                File.WriteAllText(path, "old\r\n");
                LogTail tail = new LogTail(path);
                TestKit.Eq(tail.ReadNew().Count, 0, "history is never replayed");

                // The control: the same line, arriving whole.
                const string Line = "@From Покупатель1: +";
                Append(path, Line + "\r\n");
                TestKit.Eq(TestKit.Join(tail.ReadNew()), Line,
                    "a line outside ASCII that arrives whole comes back as it was written");

                byte[] all = Encoding.UTF8.GetBytes(Line + "\r\n");
                const int Cut = 7;          // "@From " is 6 bytes, then the lead byte of 'П'
                TestKit.Ok((all[Cut] & 0xC0) == 0x80, "byte " + Cut + " of that line is inside a letter");
                Append(path, all, 0, Cut);
                TestKit.Eq(tail.ReadNew().Count, 0, "the piece with no newline is held back");
                Append(path, all, Cut, all.Length - Cut);
                TestKit.Eq(TestKit.Join(tail.ReadNew()), Line,
                    "the two pieces make the line they were cut from, the letter at the seam included");
            }
            finally { Erase(path); }
        }

        // tail-skips-a-bigger-file. A replaced log is told by its opening and
        // not by its length: the game's own rotation writes a SHORTER file, but
        // a restored copy, a synced folder or a log put back by hand arrives
        // already longer than the place the tail left off.
        private static void TailStartsAgainOnAnotherFile()
        {
            string path = TempPath();
            try
            {
                File.WriteAllText(path, "2026/12/23 10:00:00 111 ***** LOG FILE OPENING *****\r\n");
                LogTail tail = new LogTail(path);
                tail.ReadNew();
                Append(path, "first\r\nsecond\r\n");
                TestKit.Eq(TestKit.Join(tail.ReadNew()), "first|second", "the file it was given is tailed");

                // The control, and the whole discrimination: a log that only
                // GREW is the same log, and is never read again from the top.
                Append(path, "third\r\n");
                TestKit.Eq(TestKit.Join(tail.ReadNew()), "third",
                    "a log that only grew is read on from the place it left off");

                long was = new FileInfo(path).Length;
                string[] fresh = { "2026/12/23 11:22:33 222 ***** LOG FILE OPENING *****",
                                   "one", "two", "three", "four", "five", "six" };
                File.WriteAllText(path, string.Join("\r\n", fresh) + "\r\n");
                TestKit.Ok(new FileInfo(path).Length > was,
                    "the replacement is longer than the place the tail stood at (" + was + ")");
                TestKit.Eq(TestKit.Join(tail.ReadNew()), string.Join("|", fresh),
                    "a log replaced by a BIGGER file is read from its first line");

                // And the case nothing about the length can see at all.
                long now = new FileInfo(path).Length;
                string twin = (string.Join("\r\n", fresh) + "\r\n").Replace(" 222 ", " 333 ");
                File.WriteAllText(path, twin);
                TestKit.Eq(new FileInfo(path).Length, now, "the twin is the very same length");
                TestKit.Eq(TestKit.Join(tail.ReadNew()), string.Join("|", fresh).Replace(" 222 ", " 333 "),
                    "a log replaced by one of the SAME length is read from its first line too");
            }
            finally { Erase(path); }
        }

        // Where the two meet: half a character read out of one file must not be
        // joined to the first character of the file that takes its place.
        private static void TailDropsAHalfCharacterWithTheFileItCameFrom()
        {
            string path = TempPath();
            try
            {
                File.WriteAllText(path, "2026/12/23 10:00:00 111 ***** LOG FILE OPENING *****\r\nfirst\r\n");
                LogTail tail = new LogTail(path);
                tail.ReadNew();

                byte[] half = Encoding.UTF8.GetBytes("@From Покупатель1");
                Append(path, half, 0, 7);           // through the lead byte of 'П'
                TestKit.Eq(tail.ReadNew().Count, 0, "the unfinished line is held");

                string[] fresh = { "2026/12/23 11:22:33 222 ***** LOG FILE OPENING *****",
                                   "Покупатель2 one", "two", "three", "four", "five", "six" };
                File.WriteAllText(path, string.Join("\r\n", fresh) + "\r\n");
                TestKit.Eq(TestKit.Join(tail.ReadNew()), string.Join("|", fresh),
                    "the half character went with the file it came from, not into the next one");
            }
            finally { Erase(path); }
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
                    string cand = Path.Combine(d.FullName, "samples\\seller-session.txt");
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
                TestKit.Skip("replay samples/seller-session.txt", "fixture absent (samples/ is git-ignored)");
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

        // The game refusing an invite because the party is full. Measured in
        // samples/seller-session.txt: the client writes its refusals into
        // Client.txt as plain lines - "Failed to join requested chat channel
        // because it is full." is there 4 times, same sentence, same shape.
        private static void PartyFull()
        {
            TestKit.Suite("Chat log: the party is full");

            ChatLine a = ChatLog.Parse(
                "2026/12/18 16:21:03 1234 1a6203e5 [INFO Client 15528] : Failed to send invitation because your party is already full.");
            TestKit.Eq(a.Kind, ChatKind.PartyFull, "the real line is recognised");

            // The same refusal with the timestamp stripped, as a test or a
            // paste would give it.
            TestKit.Eq(ChatLog.Parse(": Failed to send invitation because your party is already full.").Kind,
                ChatKind.PartyFull, "and without the client prefix");

            // Case and trailing punctuation are not load-bearing.
            TestKit.Eq(ChatLog.Parse("[INFO Client 1] : failed to send INVITATION because your Party is already FULL").Kind,
                ChatKind.PartyFull, "case does not matter");

            // The sibling message that IS in the measured log must not trigger
            // it: a full chat channel has nothing to do with the party.
            TestKit.Eq(ChatLog.Parse("[INFO Client 15528] : Failed to join requested chat channel because it is full.").Kind,
                ChatKind.None, "a full chat channel is not a full party");

            // Nor may a buyer trigger it by typing it at him.
            TestKit.Eq(ChatLog.Parse("@From Ivan: Failed to send invitation because your party is already full.").Kind,
                ChatKind.Whisper, "a whisper quoting it stays a whisper");

            TestKit.Eq(ChatLog.Parse("[INFO Client 1] : Your party is already full of people who like you.").Kind,
                ChatKind.None, "an unrelated sentence with 'party is already full' and no refusal is ignored");
        }

        // ---- The overlay feed: ParseFeed, the second reading beside Parse ----

        // The head of a real line. The channel shapes below were confirmed on
        // the live log by counting with the nicks masked; every nick and every
        // text in these fixtures is invented.
        private const string Head = "2026/12/22 19:20:01 123456789 3ef23181 [INFO Client 15528] ";

        private static string Quoted(string s)
        {
            return s == null ? "null" : "\"" + s + "\"";
        }

        private static string Shown(FeedParse f)
        {
            return f.Channel + " name=" + Quoted(f.Name) + " tag=" + Quoted(f.Tag) + " text=" + Quoted(f.Text);
        }

        // Channel, name, tag and text in one line of test. A null never equals
        // "", so every use of this also holds ParseFeed to "no null strings".
        private static void FeedIs(string line, FeedChannel channel, string name, string tag, string text, string what)
        {
            FeedParse got = ChatLog.ParseFeed(line);
            FeedParse want = new FeedParse { Channel = channel, Name = name, Tag = tag, Text = text };
            bool ok = got.Channel == channel && got.Name == name && got.Tag == tag && got.Text == text;
            TestKit.Check(ok, what, ok ? "" : "want " + Shown(want) + ", got " + Shown(got));
        }

        private static void FeedIsNothing(string line, string what)
        {
            FeedIs(line, FeedChannel.None, "", "", "", what);
        }

        // One line of the real shape for every channel.
        private static void FeedChannels()
        {
            TestKit.Suite("Chat log: the overlay feed");

            FeedIs(Head + "@From Buyer_One: hi, is the thing still there?", FeedChannel.WhisperIn,
                "Buyer_One", "", "hi, is the thing still there?", "a real @From line is an inbound whisper");

            string to = Head + "@To Buyer_One: yes, inviting";
            FeedIs(to, FeedChannel.WhisperOut,
                "Buyer_One", "", "yes, inviting", "a real @To line is our own outbound whisper");
            TestKit.Eq(ChatLog.Parse(to).Kind, ChatKind.None,
                "and the engine still ignores it: Parse is not the feed");

            FeedIs(Head + "$Seller_Two: WTS thing 3 div", FeedChannel.Trade,
                "Seller_Two", "", "WTS thing 3 div", "a real $ line is trade chat");
            FeedIs(Head + "#Болтун_Три: всем привет", FeedChannel.Global,
                "Болтун_Три", "", "всем привет", "a real # line is global chat, non-Latin nick and all");
            FeedIs(Head + "%Mate_Four: ready when you are", FeedChannel.Party,
                "Mate_Four", "", "ready when you are", "a real % line is party chat");
            FeedIs(Head + "&Guildie_Five: anyone for a map?", FeedChannel.Guild,
                "Guildie_Five", "", "anyone for a map?", "a real & line is guild chat");
            FeedIs(Head + "Local_Six: nice hideout", FeedChannel.Local,
                "Local_Six", "", "nice hideout", "a real unmarked 'Name: text' line is local chat");
            FeedIs(Head + ": Trade accepted.", FeedChannel.System,
                "", "", "Trade accepted.", "a real ': text' line is a system line and has no name");
        }

        private static void FeedStamp()
        {
            FeedParse real = ChatLog.ParseFeed(Head + "$Seller_Two: WTS thing 3 div");
            TestKit.Ok(real.HasStamp, "a real line carries its own stamp");
            TestKit.Eq(real.Stamp, new DateTime(2026, 12, 22, 19, 20, 1), "and it is read to the second");

            // A bare body, the way a test or a paste gives it.
            FeedParse bare = ChatLog.ParseFeed("$Seller_Two: WTS thing 3 div");
            TestKit.Eq(bare.Channel, FeedChannel.Trade, "a bare body is still read");
            TestKit.Ok(!bare.HasStamp, "but it has no stamp");
            TestKit.Eq(bare.Stamp, default(DateTime), "and no invented time either");

            // Nineteen characters that only look like a date.
            FeedParse off = ChatLog.ParseFeed("2026/13/45 99:99:99 1 a [INFO Client 1] $Seller_Two: x");
            TestKit.Ok(!off.HasStamp, "an impossible date is no stamp");
            TestKit.Eq(off.Channel, FeedChannel.Trade, "and the line is read all the same");
            TestKit.Ok(!ChatLog.ParseFeed("12/22/2026 19:20:01 1 a [INFO Client 1] $Seller_Two: x").HasStamp,
                "nor is a real date in another order: the game's own shape or none");

            // The stamp belongs to the line, not to the channel.
            FeedParse reopened = ChatLog.ParseFeed("2026/12/18 13:03:47 ***** LOG FILE OPENING *****");
            TestKit.Eq(reopened.Channel, FeedChannel.None, "the reopened-log line is no channel");
            TestKit.Ok(reopened.HasStamp, "yet its stamp is read");
        }

        // The client logs at other levels too, and plenty of its INFO lines
        // are the engine talking to itself.
        private static void FeedSkipsWhatIsNotChat()
        {
            string stamp = "2026/12/22 19:20:01 123456789 3ef23181 ";
            string body = "$Seller_Two: WTS thing 3 div";
            // The control: the very same body under INFO is trade chat.
            TestKit.Eq(ChatLog.ParseFeed(stamp + "[INFO Client 15528] " + body).Channel, FeedChannel.Trade,
                "under INFO the body is trade chat");
            string[] levels = new string[] { "DEBUG", "WARN", "CRIT" };
            for (int i = 0; i < levels.Length; i++)
                FeedIsNothing(stamp + "[" + levels[i] + " Client 15528] " + body,
                    "the same body under " + levels[i] + " is nothing");
            FeedIsNothing(stamp + "[INFOX Client 15528] " + body, "a level that only begins with INFO is not INFO");
            FeedIsNothing("junk] " + body, "a '] ' with no [header] in front of it is not the client's INFO line");

            // Under INFO, and still not chat. The control for these is the
            // local line in FeedChannels.
            FeedIsNothing(Head + "[SCENE] Set Source [x]", "an engine line that opens with its own [tag] is nothing");
            FeedIsNothing(Head + "Tile hash: 123", "'Tile hash: 123' is not local chat: a name is one word");
            FeedIsNothing(Head + "Tile\thash: 123", "and a tab splits a name as surely as a space");
            FeedIsNothing(Head + "Connecting to instance server at 1.2.3.4:6112",
                "a port's colon is not a chat colon");
        }

        // A guild tag before the name. Synthetic: not one "<...>" was met in
        // the live PoE2 lines, so the rule is ParseWhisper's own, carried over
        // to every channel, with the tag kept instead of dropped.
        private static void FeedGuildTag()
        {
            FeedIs(Head + "#<TAG> Nick_Seven: hello", FeedChannel.Global,
                "Nick_Seven", "TAG", "hello", "a guild tag is lifted off the name and kept");
            FeedIs(Head + "@From <TAG> Buyer_One: hi", FeedChannel.WhisperIn,
                "Buyer_One", "TAG", "hi", "an inbound whisper keeps its tag too");
            FeedIs(Head + "@To <TAG> Buyer_One: ok", FeedChannel.WhisperOut,
                "Buyer_One", "TAG", "ok", "and so does an outbound one");
            FeedIs(Head + "#<MY TAG> Nick_Seven: hello", FeedChannel.Global,
                "Nick_Seven", "MY TAG", "hello", "the one-word rule is for the name, not for the tag");
            FeedIsNothing(Head + "#<TAG Nick_Seven: hello", "a tag that never closes is nothing");
            FeedIs(Head + "#<A> B>C: hello", FeedChannel.Global,
                "B>C", "A", "hello", "the tag ends at its first closing bracket, as ParseWhisper ends it");

            // Local chat has no marker, so the tag stands where the name
            // would, and the same rule lifts it off. Synthetic as well: the
            // live log holds no tagged line in any channel.
            FeedIs(Head + "<TAG> Local_Six: hi", FeedChannel.Local,
                "Local_Six", "TAG", "hi", "local chat under a guild tag is local chat, the tag kept");
            FeedIs(Head + "<TAG>Local_Six: hi", FeedChannel.Local,
                "Local_Six", "TAG", "hi", "with no space behind the tag as well");
            FeedIs(Head + "< TAG > Local_Six: hi", FeedChannel.Local,
                "Local_Six", "TAG", "hi", "the tag's own edges are trimmed");
            FeedIs(Head + "<MY TAG> Local_Six: hi", FeedChannel.Local,
                "Local_Six", "MY TAG", "hi", "a space inside the tag does not make the name two words");
            FeedIsNothing(Head + "<TAG>: hi", "a tag with nobody behind it is nothing");
            FeedIsNothing(Head + "<TAG Local_Six: hi", "a local tag that never closes is nothing");
            FeedIsNothing(Head + "<TAG_Local_Six: hi", "nor one with no space to give it away");
            FeedIsNothing(Head + "<TAG> two words: hi", "a tag does not excuse a name of two words");
            string forty = new string('n', 40);
            FeedIs(Head + "<TAG> " + forty + ": hi", FeedChannel.Local,
                forty, "TAG", "hi", "the tag does not count against the name's 40 characters");
            FeedIsNothing(Head + "<TAG> " + forty + "n: hi", "and does not excuse a name of 41");
            FeedIsNothing("<TAG> Local_Six: hi", "bare, it is nothing: local chat is believed only under the header");
        }

        // The exact rule: the feed reads an inbound whisper if and only if
        // ParseWhisper takes the body, and then with its name and its text.
        // On the shapes below Parse's answer is ParseWhisper's, so the public
        // Parse stands in for it. The shapes on which Parse says something
        // else of the same line are FeedDisagreesWithParse, next.
        private static void FeedAgreesWithEngine()
        {
            string[] what = new string[]
            {
                "no tag", "a guild tag", "colons in the text", "a bare body", "a [link] in the text",
                "a name of two words",
                "the name You", "no colon", "a tag never closed", "an empty name",
                "a [link] in a bare body, whose '] ' cuts the head off"
            };
            string[] lines = new string[]
            {
                Head + "@From Buyer_One: hi",
                Head + "@From <TAG> Buyer_One: hi",
                Head + "@From Buyer_One: 12:30? or 13:00: your call",
                "@From Buyer_One: +",
                Head + "@From Buyer_One: wtb [Shiny Thing] pls",
                Head + "@From Buyer One: hi",
                Head + "@From You: hi",
                Head + "@From Buyer_One no colon here",
                Head + "@From <TAG Buyer_One: hi",
                Head + "@From : hi",
                "@From Buyer_One: wtb [Shiny Thing] pls"
            };
            bool[] taken = new bool[] { true, true, true, true, true, true, false, false, false, false, false };
            for (int i = 0; i < lines.Length; i++)
            {
                ChatLine engine = ChatLog.Parse(lines[i]);
                FeedParse feed = ChatLog.ParseFeed(lines[i]);
                bool whisper = engine.Kind == ChatKind.Whisper;
                // The control: the set is what it claims to be.
                TestKit.Eq(whisper, taken[i],
                    "the engine " + (taken[i] ? "takes" : "refuses") + " @From with " + what[i]);
                bool same = whisper
                    ? feed.Channel == FeedChannel.WhisperIn && feed.Name == engine.Name && feed.Text == engine.Text
                    : feed.Channel == FeedChannel.None;
                TestKit.Check(same, "and the feed agrees on " + what[i], same ? ""
                    : "engine " + engine.Kind + " name=" + Quoted(engine.Name) + " text=" + Quoted(engine.Text)
                        + ", feed " + Shown(feed));
            }
        }

        // Known disagreements: four shapes on which the public Parse and the
        // feed read one and the same line differently. Three are whispers
        // whose text holds a phrase Parse looks for anywhere; the fourth is
        // an @From at a level the client writes no chat at. The feed's reading
        // is pinned here, and so is what Trusted tells the engine of each:
        // that is the proof that the guard closes the gap.
        private static void FeedDisagreesWithParse()
        {
            string[] text = new string[]
            {
                "Mate_Four has left the area.",
                "Generating level 1 area \"x\" with seed 1",
                "***** LOG FILE OPENING *****"
            };
            ChatKind[] parsed = new ChatKind[] { ChatKind.Left, ChatKind.RunStart, ChatKind.LogReopened };
            for (int i = 0; i < text.Length; i++)
            {
                string line = "@From Buyer_One: " + text[i];
                TestKit.Eq(ChatLog.Parse(line).Kind, parsed[i], "Parse reads a whisper as " + parsed[i]);
                FeedIs(line, FeedChannel.WhisperIn, "Buyer_One", "", text[i],
                    "the feed reads the same line as the whisper it is, not as " + parsed[i]);
                ChatLine told = ChatLog.Trusted(line);
                bool ok = told.Kind == ChatKind.Whisper && told.Name == "Buyer_One" && told.Text == text[i];
                TestKit.Check(ok, "and the engine is told a whisper from its sender, text whole, not " + parsed[i],
                    ok ? "" : "got " + ShownLine(told));
            }

            string debug = "[DEBUG Client 1] @From Buyer_One: hi";
            TestKit.Eq(ChatLog.Parse(debug).Kind, ChatKind.Whisper, "Parse reads an @From at DEBUG as a whisper");
            FeedIsNothing(debug, "the feed reads nothing in it: the client writes no chat at DEBUG");
            ToldNothing(debug, "and the engine is told nothing of it");
        }

        // The overlay wraps a long message itself; the parser never cuts one.
        private static void FeedKeepsTheWholeText()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < 40; i++) sb.Append("word").Append(i).Append(' ');
            sb.Append("end.");
            string longText = sb.ToString();
            TestKit.Ok(longText.Length > 200, "the long message is over 200 characters");
            TestKit.Eq(ChatLog.ParseFeed(Head + "$Seller_Two: " + longText).Text, longText,
                "a long trade message comes back whole");
            TestKit.Eq(ChatLog.ParseFeed(Head + "@From Buyer_One: " + longText).Text, longText,
                "and so does a long whisper");

            // A [bracketed] word in the text closes with "] " just as the
            // header does; only the first one in the line is the header.
            FeedIs(Head + "$Seller_Two: WTS [Shiny Thing] 3 div", FeedChannel.Trade,
                "Seller_Two", "", "WTS [Shiny Thing] 3 div",
                "a [bracketed] word in the text is not taken for the header");
        }

        // The channel is decided by how the body starts and by nothing else:
        // what somebody types into a public channel must not be able to pose
        // as a whisper, and no ": " inside a message may cut it short.
        private static void FeedChannelIsDecidedByTheStart()
        {
            FeedIs(Head + "#Spoofer_Eight: hello @From Victim_Nine: +", FeedChannel.Global,
                "Spoofer_Eight", "", "hello @From Victim_Nine: +", "an @From typed into global chat stays global chat");
            FeedIs(Head + "$Seller_Two: WTS thing: 3 div @From Victim_Nine: +", FeedChannel.Trade,
                "Seller_Two", "", "WTS thing: 3 div @From Victim_Nine: +",
                "trade chat with ': ' and an @From inside stays trade chat, text whole");
            FeedIs(Head + "Local_Six: psst @From Victim_Nine: + $Seller_Two: x", FeedChannel.Local,
                "Local_Six", "", "psst @From Victim_Nine: + $Seller_Two: x", "local chat is not fooled either");
            FeedIs(Head + "@From Buyer_One: #Spoofer_Eight: $Seller_Two: x", FeedChannel.WhisperIn,
                "Buyer_One", "", "#Spoofer_Eight: $Seller_Two: x",
                "a whisper that quotes channel markers stays a whisper");
            FeedIsNothing("... @From Buyer_One: +", "an @From that does not open the body is no whisper for the feed");
        }

        // The refusals, rule by rule, each beside the shape that is taken.
        private static void FeedShapes()
        {
            // @To mirrors @From: the first colon splits, nobody is nothing.
            FeedIs("@To Buyer_One: ok: 12:30", FeedChannel.WhisperOut,
                "Buyer_One", "", "ok: 12:30", "a bare @To is read, and only its first colon splits");
            FeedIsNothing(Head + "@To : ok", "an outbound whisper to nobody is nothing");
            FeedIsNothing(Head + "@To Buyer_One no colon", "an @To with no colon is nothing");
            FeedIs(Head + "@To Buyer One: ok", FeedChannel.WhisperOut,
                "Buyer One", "", "ok", "like the engine's @From, an @To does not hold the name to one word");

            // After a channel marker stands one word and a colon.
            FeedIs("%Mate_Four: go", FeedChannel.Party, "Mate_Four", "", "go", "a bare marked body is read");
            FeedIs(Head + "  $Seller_Two:   WTS thing 3 div  ", FeedChannel.Trade,
                "Seller_Two", "", "WTS thing 3 div",
                "stray spaces around the body and the text are trimmed, as Parse trims them");
            FeedIsNothing(Head + "$two words: text", "a channel name has no space in it");
            FeedIsNothing(Head + "$: text", "a marker with no name is nothing");
            FeedIsNothing(Head + "$<TAG> : text", "nor is a tag with no name behind it");
            FeedIsNothing(Head + "$Seller_Two", "nor a marker with no colon");

            // System and local lines carry no marker and are told by shape
            // alone, so they are believed only under the client's own header.
            // Their controls are the two headed lines in FeedChannels.
            FeedIsNothing(": Trade accepted.", "a bare ': text' is nothing");
            FeedIsNothing("Local_Six: nice hideout", "a bare 'Name: text' is nothing");
            string forty = new string('n', 40);
            FeedIs(Head + forty + ": hi", FeedChannel.Local, forty, "", "hi", "a name of 40 characters is still a name");
            FeedIsNothing(Head + forty + "n: hi", "a name of 41 is not");
            FeedIsNothing(Head + "Local_Six:no space", "local chat needs the colon and the space");
            FeedIsNothing(Head + "[ENGINE]: ready", "a body that opens with a bracket is the engine's, never a name");
        }

        private static void FeedNothing()
        {
            FeedIsNothing(null, "a null line is nothing, with empty strings and not nulls");
            FeedIsNothing("", "an empty line is nothing");
            // Stamped nothings came back before this one: the stamp must not
            // have stuck to the nothing they all share.
            TestKit.Ok(!ChatLog.ParseFeed(null).HasStamp, "and nothing has no stamp");
            FeedIsNothing(Head, "a header with nothing behind it is nothing");

            // Whatever a half-written log or a stray paste can hold: the odd
            // ends by hand, then every shape torn at every character, read
            // both as what came before the tear and as what came after it.
            List<string> torn = new List<string>(new string[]
            {
                " ", "] ", "[", "x] ", "[] ", "[INFO", "[INFO Client 1] :", "[INFO] @From ",
                "@From <>", "@From <>:", "@To <>:", "@To :", "$:", "$<>", "$<>:", "$<TAG>"
            });
            string[] whole = new string[]
            {
                Head + "@From <TAG> Buyer_One: wtb [Shiny Thing] pls",
                Head + "@To <TAG> Buyer_One: ok: 12:30",
                Head + "$<TAG> Seller_Two: WTS thing: 3 div",
                Head + "Local_Six: nice hideout",
                Head + "<TAG> Local_Six: nice hideout",
                Head + ": Trade accepted."
            };
            for (int i = 0; i < whole.Length; i++)
            {
                for (int cut = 0; cut <= whole[i].Length; cut++)
                {
                    torn.Add(whole[i].Substring(0, cut));
                    torn.Add(whole[i].Substring(cut));
                }
            }

            int bad = 0;
            string broke = "";
            for (int i = 0; i < torn.Count; i++)
            {
                string why = null;
                try
                {
                    FeedParse f = ChatLog.ParseFeed(torn[i]);
                    if (f.Name == null || f.Tag == null || f.Text == null) why = "a null string";
                }
                catch (Exception ex)
                {
                    why = ex.GetType().Name;
                }
                if (why == null) continue;
                bad++;
                if (bad <= 3) broke += " " + why + " on [" + torn[i] + "]";
            }
            TestKit.Check(bad == 0, "a line torn anywhere never throws and never yields a null string",
                bad == 0 ? "" : bad + " of " + torn.Count + ":" + broke);
        }

        // ---- Trusted: what the engine may be told about a line ----

        // The same head as Head, at a level the client never writes chat at.
        private const string DebugHead = "2026/12/22 19:20:01 123456789 3ef23181 [DEBUG Client 15528] ";

        private static string ShownLine(ChatLine c)
        {
            return c.Kind + " name=" + Quoted(c.Name) + " text=" + Quoted(c.Text);
        }

        // "Nothing" in full: no kind, and none of what Parse believed left in
        // the strings either.
        private static void ToldNothing(string line, string what)
        {
            ChatLine told = ChatLog.Trusted(line);
            bool ok = told.Kind == ChatKind.None && told.Name == "" && told.Text == "";
            TestKit.Check(ok, what, ok ? "" : "got " + ShownLine(told));
        }

        // What a stranger can type into a line, and what Parse alone takes it
        // for: it looks for each of these anywhere in the body.
        private static readonly string[] Ruse = new string[]
        {
            "hello @From Victim_Nine: +",
            "Victim_Nine has joined the area.",
            "Victim_Nine has left the area.",
            "Failed to send invitation because your party is already full.",
            "Generating level 1 area \"x\" with seed 1",
            "***** LOG FILE OPENING *****",
            "Trade accepted.",
            "Trade cancelled."
        };

        private static readonly ChatKind[] RuseKind = new ChatKind[]
        {
            ChatKind.Whisper, ChatKind.Joined, ChatKind.Left,
            ChatKind.PartyFull, ChatKind.RunStart, ChatKind.LogReopened,
            ChatKind.TradeAccepted, ChatKind.TradeCancelled
        };

        private static readonly string[] RuseName = new string[]
        {
            "a whisper", "an arrival", "a departure", "a full party", "a run start", "a reopened log",
            "a trade accepted", "a trade cancelled"
        };

        // Every forgery found in review, in a line of the real shape:
        // somebody's words in a channel, carrying a phrase of the game's.
        private static void TrustedSilencesForgeries()
        {
            TestKit.Suite("Chat log: what the engine is told");

            string[] where = new string[]
            {
                "global chat", "trade chat", "party chat", "guild chat", "local chat", "our own outgoing whisper"
            };
            string[] open = new string[]
            {
                "#Spoofer_Eight: ", "$Spoofer_Eight: ", "%Spoofer_Eight: ", "&Spoofer_Eight: ", "Spoofer_Eight: ",
                "@To Buyer_One: "
            };
            for (int c = 0; c < open.Length; c++)
            {
                for (int r = 0; r < Ruse.Length; r++)
                {
                    string line = Head + open[c] + Ruse[r];
                    // The control: without the rule the engine would have acted on this.
                    TestKit.Eq(ChatLog.Parse(line).Kind, RuseKind[r],
                        "alone, Parse takes " + where[c] + " for " + RuseName[r]);
                    ToldNothing(line, "but " + where[c] + " posing as " + RuseName[r] + " tells the engine nothing");
                }
            }

            string debug = DebugHead + "@From Buyer_One: hi";
            TestKit.Eq(ChatLog.Parse(debug).Kind, ChatKind.Whisper,
                "alone, Parse takes an @From under DEBUG for a whisper");
            ToldNothing(debug, "but the client writes no whispers at DEBUG, and the engine is told nothing");

            string late = "junk @From Buyer_One: +";
            TestKit.Eq(ChatLog.Parse(late).Kind, ChatKind.Whisper,
                "alone, Parse takes an @From behind other text for a whisper");
            ToldNothing(late, "but an @From that does not open the body tells the engine nothing");
        }

        // The other half of the same mistake: a real whisper whose text holds
        // one of those phrases was taken for the game's own line. A whisper is
        // never the game speaking, whatever it says.
        private static void TrustedKeepsAWhisperAWhisper()
        {
            // What Parse alone makes of a whisper worded like each ruse.
            ChatKind[] alone = new ChatKind[]
            {
                ChatKind.Whisper, ChatKind.Joined, ChatKind.Left,
                ChatKind.Whisper, ChatKind.RunStart, ChatKind.LogReopened,
                ChatKind.TradeAccepted, ChatKind.TradeCancelled
            };
            for (int r = 0; r < Ruse.Length; r++)
            {
                string line = Head + "@From Buyer_One: " + Ruse[r];
                TestKit.Eq(ChatLog.Parse(line).Kind, alone[r],
                    "alone, Parse reads a whisper worded like " + RuseName[r] + " as " + alone[r]);
                ChatLine told = ChatLog.Trusted(line);
                bool ok = told.Kind == ChatKind.Whisper && told.Name == "Buyer_One" && told.Text == Ruse[r];
                TestKit.Check(ok, "the engine is told a whisper from its sender, text whole, when it is worded like "
                    + RuseName[r], ok ? "" : "got " + ShownLine(told));
            }

            ChatLine tagged = ChatLog.Trusted(Head + "@From <TAG> Buyer_One: Victim_Nine has left the area.");
            bool whole = tagged.Kind == ChatKind.Whisper && tagged.Name == "Buyer_One"
                && tagged.Text == "Victim_Nine has left the area.";
            TestKit.Check(whole, "and a guild tag on the sender changes none of it",
                whole ? "" : "got " + ShownLine(tagged));
        }

        // Each kind belongs to one kind of line. The game's own line, colon in
        // front, announces arrivals and departures and nothing of the client's;
        // the same line at DEBUG, or with no header, is not the game's line.
        private static void TrustedHoldsEachLineToItsOwnNews()
        {
            string[] what = new string[]
            {
                "a system line with an @From in it", "a system line worded like a run start",
                "a system line worded like a reopened log",
                "an arrival at DEBUG", "a departure at DEBUG", "a refusal behind its colon at DEBUG",
                "an arrival with no header at all", "an INFO line that is nobody's chat"
            };
            string[] lines = new string[]
            {
                Head + ": psst @From Victim_Nine: +",
                Head + ": Generating level 1 area \"x\" with seed 1",
                Head + ": ***** LOG FILE OPENING *****",
                DebugHead + ": Victim_Nine has joined the area.",
                DebugHead + ": Victim_Nine has left the area.",
                DebugHead + ": Failed to send invitation because your party is already full.",
                ": Victim_Nine has joined the area.",
                Head + "Tile hash: Victim_Nine has left the area."
            };
            ChatKind[] alone = new ChatKind[]
            {
                ChatKind.Whisper, ChatKind.RunStart, ChatKind.LogReopened,
                ChatKind.Joined, ChatKind.Left, ChatKind.PartyFull,
                ChatKind.Joined, ChatKind.Left
            };
            for (int i = 0; i < lines.Length; i++)
            {
                TestKit.Eq(ChatLog.Parse(lines[i]).Kind, alone[i],
                    "alone, Parse takes " + what[i] + " for " + alone[i]);
                ToldNothing(lines[i], "but " + what[i] + " tells the engine nothing");
            }
        }

        // Three forgeries that the channel alone once let through. Local chat
        // under a guild tag was a line the feed could not name, which made it
        // no chat at all; the feed reads it as local chat now, and it is
        // silenced as somebody's words. A whisper from somebody called You is
        // still a line the feed cannot name, and the game's own line can carry
        // somebody's words behind a colon: those are silenced because every
        // kind is held to the one shape the game itself writes it in.
        private static void TrustedSilencesWhatTheChannelLetThrough()
        {
            string[] what = new string[]
            {
                "local chat under a guild tag worded like a run start",
                "local chat under a guild tag worded like a reopened log",
                "a whisper from somebody called You worded like a run start",
                "a whisper from somebody called You worded like a reopened log",
                "the game's line with an arrival behind somebody's words",
                "the game's line with a departure behind somebody's words",
                "the game's line with a refusal behind somebody's words"
            };
            string[] lines = new string[]
            {
                Head + "<TAG> Local_Six: Generating level 1 area \"x\" with seed 1",
                Head + "<TAG> Local_Six: ***** LOG FILE OPENING *****",
                Head + "@From You: Generating level 1 area \"x\" with seed 1",
                Head + "@From You: ***** LOG FILE OPENING *****",
                Head + ": Somebody is away: Victim_Nine has joined the area.",
                Head + ": Somebody is away: Victim_Nine has left the area.",
                Head + ": Somebody is away: failed to send invitation, party is already full"
            };
            ChatKind[] alone = new ChatKind[]
            {
                ChatKind.RunStart, ChatKind.LogReopened, ChatKind.RunStart, ChatKind.LogReopened,
                ChatKind.Joined, ChatKind.Left, ChatKind.PartyFull
            };
            // The channel each of them reaches the rule under.
            FeedChannel[] under = new FeedChannel[]
            {
                FeedChannel.Local, FeedChannel.Local, FeedChannel.None, FeedChannel.None,
                FeedChannel.System, FeedChannel.System, FeedChannel.System
            };
            for (int i = 0; i < lines.Length; i++)
            {
                TestKit.Eq(ChatLog.Parse(lines[i]).Kind, alone[i],
                    "alone, Parse takes " + what[i] + " for " + alone[i]);
                TestKit.Eq(ChatLog.ParseFeed(lines[i]).Channel, under[i],
                    "the feed reads " + what[i] + " as " + under[i]);
                ToldNothing(lines[i], "but " + what[i] + " tells the engine nothing");
            }
        }

        // The anchors one by one: the game's own words, a hair out of place.
        private static void TrustedHoldsEachKindToItsShape()
        {
            string run = "Generating level 80 area \"Sanctum_4_Foyer_3\" with seed 1";
            string banner = "***** LOG FILE OPENING *****";
            string refusal = "failed to send invitation because your party is already full";
            string[] what = new string[]
            {
                "an arrival with words in front of the sentence",
                "a departure with words in front of the sentence",
                "a run start behind other words, on a line with no header",
                "a run start behind other words, at DEBUG",
                "the banner on a DEBUG line",
                "the banner on an INFO line",
                "the banner behind other words",
                "the banner behind other words after the stamp",
                "the banner glued to the stamp",
                "the banner behind a stamp and one stray letter",
                "the banner behind nineteen characters that are no stamp",
                "the banner on a line with a header's bracket further along",
                "a refusal in the middle of the game's line",
                "a refusal in the middle of a line with no colon",
                "a refusal a few letters off the game's own wording"
            };
            string[] lines = new string[]
            {
                Head + ": note: Mate_Four has joined the area.",
                Head + ": note: Mate_Four has left the area.",
                "... " + run,
                DebugHead + "note " + run,
                DebugHead + banner,
                Head + banner,
                "note " + banner,
                "2026/12/18 13:03:47 note " + banner,
                "2026/12/18 13:03:47" + banner,
                "2026/12/18 13:03:47x" + banner,
                "not a stamp at all. " + banner,
                banner + " [x] y",
                Head + ": note: " + refusal,
                Head + "note " + refusal,
                Head + ": Failed to send invites, your party is already full."
            };
            ChatKind[] alone = new ChatKind[]
            {
                ChatKind.Joined, ChatKind.Left, ChatKind.RunStart, ChatKind.RunStart,
                ChatKind.LogReopened, ChatKind.LogReopened, ChatKind.LogReopened, ChatKind.LogReopened,
                ChatKind.LogReopened, ChatKind.LogReopened, ChatKind.LogReopened, ChatKind.LogReopened,
                ChatKind.PartyFull, ChatKind.PartyFull, ChatKind.PartyFull
            };
            for (int i = 0; i < lines.Length; i++)
            {
                TestKit.Eq(ChatLog.Parse(lines[i]).Kind, alone[i],
                    "alone, Parse takes " + what[i] + " for " + alone[i]);
                ToldNothing(lines[i], "but " + what[i] + " tells the engine nothing");
            }

            // Words after the sentence need no rule: Parse anchors on the
            // sentence's end and refuses them itself.
            string after = Head + ": Mate_Four has joined the area. And then some.";
            TestKit.Eq(ChatLog.Parse(after).Kind, ChatKind.None, "Parse itself refuses an arrival with words after it");
            ToldNothing(after, "and so the engine is told nothing of it");
        }

        // The positive control, in the shapes counted on the live log: every
        // whisper opens its body with "@From" under INFO, every arrival and
        // departure is the bare sentence on the game's own line, every run
        // start opens a DEBUG line, every reopened log is the banner right
        // after the stamp. The refusal never occurred in that log, so both
        // shapes it could take are here, phrase in front.
        private static void TrustedKeepsRealLines()
        {
            string[] what = new string[]
            {
                "an inbound whisper", "an inbound whisper with a guild tag", "an arrival", "a departure",
                "a run start at DEBUG", "a run start at INFO", "a run start behind stray spaces",
                "a reopened log, the banner after the stamp", "a reopened log, the banner alone",
                "a reopened log, the banner behind stray spaces",
                "a reopened log on the first line of a file with a byte order mark",
                "a full party on the game's own line", "a full party on a line with no colon",
                "a full party in other letters",
                "a trade accepted", "a trade cancelled"
            };
            string run = "Generating level 80 area \"Sanctum_4_Foyer_3\" with seed 1";
            string[] lines = new string[]
            {
                Head + "@From Buyer_One: inv",
                Head + "@From <TAG> Buyer_One: inv",
                Head + ": Mate_Four has joined the area.",
                Head + ": Mate_Four has left the area.",
                DebugHead + run,
                Head + run,
                DebugHead + "  " + run + "  ",
                "2026/12/18 13:03:47 ***** LOG FILE OPENING *****",
                "***** LOG FILE OPENING *****",
                "2026/12/18 13:03:47   ***** LOG FILE OPENING *****  ",
                "\uFEFF2026/12/18 13:03:47 ***** LOG FILE OPENING *****",
                Head + ": Failed to send invitation because your party is already full.",
                Head + "Failed to send invitation because your party is already full.",
                Head + ": failed to send INVITATION because your Party is already FULL",
                Head + ": Trade accepted.",
                Head + ": Trade cancelled."
            };
            ChatKind[] kind = new ChatKind[]
            {
                ChatKind.Whisper, ChatKind.Whisper, ChatKind.Joined, ChatKind.Left,
                ChatKind.RunStart, ChatKind.RunStart, ChatKind.RunStart,
                ChatKind.LogReopened, ChatKind.LogReopened, ChatKind.LogReopened, ChatKind.LogReopened,
                ChatKind.PartyFull, ChatKind.PartyFull, ChatKind.PartyFull,
                ChatKind.TradeAccepted, ChatKind.TradeCancelled
            };
            for (int i = 0; i < lines.Length; i++)
            {
                ChatLine engine = ChatLog.Parse(lines[i]);
                ChatLine told = ChatLog.Trusted(lines[i]);
                // The control: the fixture is what it claims to be.
                TestKit.Eq(engine.Kind, kind[i], "Parse reads " + what[i]);
                bool same = told.Kind == engine.Kind && told.Name == engine.Name && told.Text == engine.Text;
                TestKit.Check(same, "and the engine is told the same of " + what[i],
                    same ? "" : "Parse " + ShownLine(engine) + ", told " + ShownLine(told));
            }
        }

        // The whole rule as a table of real lines: each of the game's five
        // phrases in its genuine wording, under every way a line can open.
        private static void TrustedRuleAsATable()
        {
            string[] phrase = new string[]
            {
                "Mate_Four has joined the area.",
                "Mate_Four has left the area.",
                "Failed to send invitation because your party is already full.",
                "Generating level 80 area \"Sanctum_4_Foyer_3\" with seed 1",
                "***** LOG FILE OPENING *****",
                "Trade accepted.",
                "Trade cancelled."
            };
            string[] what = new string[]
            {
                "the game's own line", "an INFO line with no colon", "a DEBUG line", "a line with no header",
                "a stamp and then the words", "global chat", "trade chat", "party chat", "guild chat", "local chat",
                "our outgoing whisper"
            };
            string[] open = new string[]
            {
                Head + ": ", Head, DebugHead, "", "2026/12/18 13:03:47 ",
                Head + "#Spoofer_Eight: ", Head + "$Spoofer_Eight: ", Head + "%Spoofer_Eight: ",
                Head + "&Spoofer_Eight: ", Head + "Spoofer_Eight: ", Head + "@To Buyer_One: "
            };
            // What the engine is told, phrase by phrase; "-" is nothing.
            string[] owed = new string[]
            {
                "Joined Left PartyFull - - TradeAccepted TradeCancelled",
                "- - PartyFull RunStart - - -",
                "- - PartyFull RunStart - - -",
                "- - PartyFull RunStart LogReopened - -",
                "- - - - LogReopened - -",
                "- - - - - - -", "- - - - - - -", "- - - - - - -", "- - - - - - -", "- - - - - - -",
                "- - - - - - -"
            };
            for (int o = 0; o < open.Length; o++)
            {
                string[] want = owed[o].Split(' ');
                string wrong = "";
                for (int p = 0; p < phrase.Length; p++)
                {
                    string line = open[o] + phrase[p];
                    ChatLine engine = ChatLog.Parse(line);
                    ChatLine told = ChatLog.Trusted(line);
                    bool ok = want[p] == "-"
                        ? told.Kind == ChatKind.None && told.Name == "" && told.Text == ""
                        : told.Kind.ToString() == want[p] && told.Name == engine.Name && told.Text == engine.Text;
                    if (!ok) wrong += " [" + phrase[p] + "] -> " + ShownLine(told) + ", want " + want[p] + ";";
                }
                TestKit.Check(wrong.Length == 0, what[o] + " may tell the engine: " + owed[o], wrong.Trim());
            }
        }

        // A line's shape cannot outvote its channel. No real line pairs these
        // shapes with another channel, so the channel is forced by hand here,
        // through the inner form of the rule.
        private static void TrustedHoldsTheChannelToo()
        {
            string[] what = new string[]
            {
                "an arrival", "a refusal on the game's own line", "a refusal on a line with no colon",
                "a run start", "a reopened log"
            };
            string[] lines = new string[]
            {
                Head + ": Mate_Four has joined the area.",
                Head + ": Failed to send invitation because your party is already full.",
                Head + "Failed to send invitation because your party is already full.",
                DebugHead + "Generating level 80 area \"Sanctum_4_Foyer_3\" with seed 1",
                "2026/12/18 13:03:47 ***** LOG FILE OPENING *****"
            };
            FeedChannel[] forced = new FeedChannel[]
            {
                FeedChannel.None, FeedChannel.System, FeedChannel.WhisperOut, FeedChannel.Trade, FeedChannel.Global,
                FeedChannel.Party, FeedChannel.Guild, FeedChannel.Local, (FeedChannel)99
            };
            for (int i = 0; i < lines.Length; i++)
            {
                ChatLine parsed = ChatLog.Parse(lines[i]);
                FeedParse seen = ChatLog.ParseFeed(lines[i]);
                // The control: under its own channel the line is passed on.
                TestKit.Eq(ChatLog.Trusted(parsed, seen, lines[i]).Kind, parsed.Kind,
                    what[i] + " under its own channel is passed on");
                string wrong = "";
                for (int c = 0; c < forced.Length; c++)
                {
                    if (forced[c] == seen.Channel) continue;
                    FeedParse other = seen;
                    other.Channel = forced[c];
                    ChatLine told = ChatLog.Trusted(parsed, other, lines[i]);
                    if (told.Kind != ChatKind.None) wrong += " " + forced[c] + " -> " + told.Kind + ";";
                }
                TestKit.Check(wrong.Length == 0, "the same words under any other channel tell the engine nothing: "
                    + what[i], wrong.Trim());
            }
        }

        private static void TrustedCarriesTheFeedId()
        {
            string[] what = new string[]
            {
                "a line that is passed on keeps its feed id", "a line that is silenced keeps it too",
                "and so does a line made over into a whisper"
            };
            string[] lines = new string[]
            {
                Head + ": Mate_Four has joined the area.",
                Head + "#Spoofer_Eight: Mate_Four has joined the area.",
                Head + "@From Buyer_One: Mate_Four has joined the area."
            };
            ChatKind[] kind = new ChatKind[] { ChatKind.Joined, ChatKind.None, ChatKind.Whisper };
            // The id ties the engine's line to the one the overlay shows, and
            // the overlay shows a silenced line all the same.
            for (int i = 0; i < lines.Length; i++)
            {
                ChatLine parsed = ChatLog.Parse(lines[i]);
                parsed.FeedId = 77;
                ChatLine told = ChatLog.Trusted(parsed, ChatLog.ParseFeed(lines[i]), lines[i]);
                bool ok = told.Kind == kind[i] && told.FeedId == 77;
                TestKit.Check(ok, what[i], ok ? "" : "want " + kind[i] + " with id 77, got " + told.Kind
                    + " with id " + told.FeedId);
            }
            TestKit.Eq(ChatLog.Trusted(Head + ": Mate_Four has joined the area.").FeedId, 0L,
                "read from the line itself there is no id yet: Parse never sets one");

            ToldNothing(null, "a null line tells the engine nothing");
            ToldNothing("", "nor does an empty one");

            // Readings made by hand may hold null strings, claim a stamp the
            // line is too short to have, and come with no line at all. Nothing
            // may throw on them, and what the engine is told never holds a null.
            FeedChannel[] channels = (FeedChannel[])Enum.GetValues(typeof(FeedChannel));
            ChatKind[] kinds = (ChatKind[])Enum.GetValues(typeof(ChatKind));
            string[] given = new string[] { null, "", "] ", Head, "2026/12/18 13:03:47" };
            int bad = 0;
            string broke = "";
            for (int c = 0; c < channels.Length; c++)
            {
                for (int k = 0; k < kinds.Length; k++)
                {
                    for (int g = 0; g < given.Length * 2; g++)
                    {
                        string why = null;
                        try
                        {
                            ChatLine blank = new ChatLine { Kind = kinds[k] };
                            FeedParse seen = new FeedParse { Channel = channels[c], HasStamp = g >= given.Length };
                            ChatLine told = ChatLog.Trusted(blank, seen, given[g % given.Length]);
                            if (told.Name == null || told.Text == null) why = "a null string";
                        }
                        catch (Exception ex)
                        {
                            why = ex.GetType().Name;
                        }
                        if (why == null) continue;
                        bad++;
                        if (bad <= 3) broke += " " + why + " on " + kinds[k] + " seen as " + channels[c] + ";";
                    }
                }
            }
            TestKit.Check(bad == 0,
                "readings with null strings and no line never throw and never reach the engine as nulls",
                bad == 0 ? "" : bad + ":" + broke);
        }

        // What the rule owes the engine for a line, worked out here from the
        // rule's wording and not by the code under test.
        private static ChatKind Owed(ChatLine engine, FeedParse seen, string line)
        {
            if (seen.Channel == FeedChannel.WhisperIn) return ChatKind.Whisper;
            bool gameLine = seen.Channel == FeedChannel.System;
            bool noChat = seen.Channel == FeedChannel.None;
            int cut = line.IndexOf("] ", StringComparison.Ordinal);
            string body = (cut >= 0 ? line.Substring(cut + 2) : line).Trim();
            bool ok = false;
            switch (engine.Kind)
            {
                case ChatKind.Joined:
                    ok = gameLine && seen.Text == engine.Name + " has joined the area.";
                    break;
                case ChatKind.Left:
                    ok = gameLine && seen.Text == engine.Name + " has left the area.";
                    break;
                case ChatKind.RunStart:
                    ok = noChat && body.IndexOf("Generating level ", StringComparison.Ordinal) == 0;
                    break;
                case ChatKind.LogReopened:
                    string rest = seen.HasStamp && line.Length > 19 && line[19] == ' ' ? line.Substring(20) : line;
                    ok = cut < 0 && rest.Trim().IndexOf("***** LOG FILE OPENING *****", StringComparison.Ordinal) == 0;
                    break;
                case ChatKind.PartyFull:
                    string said = gameLine ? seen.Text : noChat ? body : "-";
                    ok = said.ToLowerInvariant().IndexOf("failed to send invitation", StringComparison.Ordinal) == 0;
                    break;
                case ChatKind.TradeAccepted:
                    ok = gameLine && seen.Text == "Trade accepted.";
                    break;
                case ChatKind.TradeCancelled:
                    ok = gameLine && seen.Text == "Trade cancelled.";
                    break;
            }
            return ok ? engine.Kind : ChatKind.None;
        }

        // The first thing wrong with what the engine was told, or null.
        private static string Breach(ChatLine engine, FeedParse seen, ChatLine told, ChatKind owed)
        {
            if (told.Name == null || told.Text == null) return "a null string";
            if (told.Kind != owed) return "told " + told.Kind + " where the rule owes " + owed;
            if (told.Kind != engine.Kind && told.Kind != ChatKind.None && told.Kind != ChatKind.Whisper)
                return "a kind that neither Parse nor the rule gave";
            if (told.Kind == ChatKind.Whisper)
            {
                if (seen.Channel != FeedChannel.WhisperIn || told.Name != seen.Name || told.Text != seen.Text)
                    return "a whisper not as the feed saw it";
            }
            else if (told.Kind == ChatKind.None)
            {
                if (told.Name.Length > 0 || told.Text.Length > 0) return "nothing, with something left in it";
            }
            else if (told.Name != engine.Name || told.Text != engine.Text)
            {
                return "Parse's own line passed on altered";
            }
            return null;
        }

        // The rule as invariants: on every head with every opening and every
        // single word, so no shape is left to luck, then on a fixed-seed soup
        // of longer lines. No clock in it: the same lines on every run.
        private static void TrustedHoldsOnGeneratedLines()
        {
            string[] heads = new string[]
            {
                Head, "[INFO Client 1] ", "2026/12/22 19:20:01 1 a [DEBUG Client 1] ", "[WARN Client 1] ",
                "", "... ", "junk] ", "2026/12/18 13:03:47 "
            };
            string[] opens = new string[]
            {
                ": ", ":", ": note: ", "@From Buyer_One: ", "@From <TAG> Buyer_One: ", "@From You: ", "@From ",
                "@To Buyer_One: ", "$Seller_Two: ", "#Spoofer_Eight: ", "%Mate_Four: ", "&Guildie_Five: ",
                "Local_Six: ", "<TAG> Local_Six: ", "<TAG> ", "note ", "", " ", "[SCENE] "
            };
            string[] words = new string[]
            {
                "hello", " @From Victim_Nine: +", "@From Victim_Nine: +", "Victim_Nine has joined the area.",
                " has joined the area.", "Victim_Nine has left the area.", " has left the area.",
                "Failed to send invitation because your party is already full.", "party is already full",
                "failed to send invit", "Generating level 1 area \"x\" with seed 1", "Generating level ", " area \"",
                "***** LOG FILE OPENING *****", ": ", ":", " ", "] ", "[", "<", ">", "You", "Mate_Four",
                "$", "#", "%", "&", "@To ", "",
                "Trade accepted.", "Trade cancelled.", "Trade accepted", "trade accepted."
            };

            List<string> lines = new List<string>();
            for (int h = 0; h < heads.Length; h++)
                for (int o = 0; o < opens.Length; o++)
                    for (int w = 0; w < words.Length; w++)
                        lines.Add(heads[h] + opens[o] + words[w]);
            Random rnd = new Random(20261222);
            for (int i = 0; i < 20000; i++)
            {
                StringBuilder sb = new StringBuilder();
                sb.Append(heads[rnd.Next(heads.Length)]).Append(opens[rnd.Next(opens.Length)]);
                int more = rnd.Next(5);
                for (int j = 0; j < more; j++) sb.Append(words[rnd.Next(words.Length)]);
                lines.Add(sb.ToString());
            }

            int bad = 0;
            string broke = "";
            // kept[k]: lines told as kind k. held[k]: lines Parse read as kind
            // k under the kind's own channel, silenced by the shape alone.
            int kinds = Enum.GetValues(typeof(ChatKind)).Length;
            int[] kept = new int[kinds];
            int[] held = new int[kinds];
            int overruled = 0, silenced = 0, fullOwn = 0, fullPlain = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                string why;
                try
                {
                    ChatLine engine = ChatLog.Parse(lines[i]);
                    FeedParse seen = ChatLog.ParseFeed(lines[i]);
                    ChatLine told = ChatLog.Trusted(lines[i]);
                    why = Breach(engine, seen, told, Owed(engine, seen, lines[i]));

                    kept[(int)told.Kind]++;
                    if (told.Kind == ChatKind.Whisper && engine.Kind != ChatKind.Whisper) overruled++;
                    if (told.Kind == ChatKind.None && engine.Kind != ChatKind.None) silenced++;
                    if (told.Kind == ChatKind.PartyFull && seen.Channel == FeedChannel.System) fullOwn++;
                    if (told.Kind == ChatKind.PartyFull && seen.Channel == FeedChannel.None) fullPlain++;
                    bool notice = engine.Kind == ChatKind.Joined || engine.Kind == ChatKind.Left
                        || engine.Kind == ChatKind.PartyFull
                        || engine.Kind == ChatKind.TradeAccepted || engine.Kind == ChatKind.TradeCancelled;
                    bool turn = engine.Kind == ChatKind.RunStart || engine.Kind == ChatKind.LogReopened
                        || engine.Kind == ChatKind.PartyFull;
                    bool ownChannel = (notice && seen.Channel == FeedChannel.System)
                        || (turn && seen.Channel == FeedChannel.None);
                    if (ownChannel && told.Kind == ChatKind.None) held[(int)engine.Kind]++;
                }
                catch (Exception ex)
                {
                    why = ex.GetType().Name;
                }
                if (why == null) continue;
                bad++;
                if (bad <= 3) broke += " " + why + " on [" + lines[i] + "];";
            }
            TestKit.Check(bad == 0,
                "on " + lines.Count + " generated lines the engine is told exactly what the rule owes it",
                bad == 0 ? "" : bad + " broke it:" + broke);

            // A property that nothing exercised would prove nothing: every
            // kind must have been both passed on and held back by its shape.
            ChatKind[] game = new ChatKind[]
            {
                ChatKind.Joined, ChatKind.Left, ChatKind.PartyFull, ChatKind.RunStart, ChatKind.LogReopened,
                ChatKind.TradeAccepted, ChatKind.TradeCancelled
            };
            bool every = kept[(int)ChatKind.Whisper] > 0 && overruled > 0 && silenced > 0
                && fullOwn > 0 && fullPlain > 0;
            string tally = "whispers " + kept[(int)ChatKind.Whisper] + " (" + overruled + " against Parse), silenced "
                + silenced + ", refusals " + fullOwn + " on the game's line and " + fullPlain + " with no colon";
            for (int g = 0; g < game.Length; g++)
            {
                every = every && kept[(int)game[g]] > 0 && held[(int)game[g]] > 0;
                tally += ", " + game[g] + " " + kept[(int)game[g]] + " kept / " + held[(int)game[g]] + " held";
            }
            TestKit.Check(every, "and the set holds every case the rule tells apart", tally);
        }

        // ---- A second real log: the refusal seen at last ----

        // A second real Client.txt (2026-11-26 to 2026-12-20, 114,462 lines)
        // holds the refusal the owner's own log never did: 30 times, on 12-18,
        // 12-19 and 12-20, every one the game's own notice, colon in front,
        // under an INFO header. Its counter has 7 or 8 digits and its client
        // id 4 or 5, where Head has 9 and 5; this head is the commonest shape.
        // Every name and every word of chat below is invented.
        private const string SecondHead = "2026/12/19 21:07:45 52817346 3ef23181 [INFO Client 6120] ";

        // The same log holds the two lines nearest to the refusal, and neither
        // may pass for it: the game failing to send a whisper (once, with
        // nothing where the name goes) and trade adverts that END in "it's
        // already full" (4 of them). Parse never took either for the refusal;
        // this holds Trusted, and the engine behind it, to that.
        private static void TrustedOnASecondRealLog()
        {
            TestKit.Suite("Chat log: the refusal in a second real log");

            string refusal = SecondHead + ": Failed to send invitation because your party is already full.";
            string unsent = SecondHead + ": Failed to send whisper to  because: The specified character does not exist.";
            string advert = SecondHead
                + "$Seller1: Two seats left for the run, send no invites yet - joking, already full";

            // The control: the refusal in the measured shape, passed on whole.
            ChatLine read = ChatLog.Parse(refusal);
            ChatLine told = ChatLog.Trusted(refusal);
            TestKit.Eq(read.Kind, ChatKind.PartyFull, "Parse reads the measured refusal as the party being full");
            bool whole = told.Kind == ChatKind.PartyFull && told.Name == read.Name && told.Text == read.Text;
            TestKit.Check(whole, "and the engine is told the same", whole ? "" : "got " + ShownLine(told));
            FeedIs(refusal, FeedChannel.System, "", "",
                "Failed to send invitation because your party is already full.",
                "the feed shows it as the game's own notice");

            // The game's own notice, and still not the refusal.
            FeedIs(unsent, FeedChannel.System, "", "",
                "Failed to send whisper to  because: The specified character does not exist.",
                "a whisper the game could not send is its own notice, empty name slot and all");
            TestKit.Eq(ChatLog.Parse(unsent).Kind, ChatKind.None, "Parse takes it for nothing the engine acts on");
            ToldNothing(unsent, "and the engine is told nothing: a failed whisper is no full party");

            // Somebody's advert, ending in the refusal's last words.
            FeedIs(advert, FeedChannel.Trade, "Seller1", "",
                "Two seats left for the run, send no invites yet - joking, already full",
                "an advert ending in 'already full' is trade chat, whole");
            TestKit.Eq(ChatLog.Parse(advert).Kind, ChatKind.None, "Parse never took it for the refusal");
            ToldNothing(advert, "and the engine is told nothing of it");

            // The engine, fed what it is told in the order of a log: the
            // advert and the failed whisper stop nothing, and the refusal
            // after them stops the cycle once - the proof it was listening.
            InviteEngine engine = new InviteEngine(new InviteConfig(),
                delegate(string[] h, string t) { return new Verdict(ChatLabel.Junk, TopicId.None); });
            DateTime t0 = new DateTime(2026, 12, 19, 21, 7, 45);
            int stops = Stops(engine.Feed(ChatLog.Trusted(advert), t0))
                + Stops(engine.Feed(ChatLog.Trusted(unsent), t0.AddSeconds(1)));
            TestKit.Eq(stops, 0, "the advert and the failed whisper stop nothing");
            TestKit.Ok(!engine.PartyFull, "and the party is not called full");
            TestKit.Eq(Stops(engine.Feed(told, t0.AddSeconds(2))), 1, "control: the real refusal stops the cycle once");
            TestKit.Ok(engine.PartyFull, "control: and the engine knows the party is full");
        }

        // ---- The two trade notices the payment ledger is built on ----

        // Counted on the owner's own live log (116,953 lines, headers masked,
        // not a line of it copied): ": Trade accepted." 343 times and
        // ": Trade cancelled." 141 times, every single one of them the bare
        // sentence behind the game's own colon under an INFO Client header,
        // and NOT ONE of them naming anybody - the game says a trade happened,
        // never with whom. That is why these two kinds carry no name, and why
        // whose trade it was can only come from what the program did last.
        // The same log holds no line at all for a request sent, received,
        // declined or expired, and the American spelling "Trade canceled"
        // never occurs: only the British one is implemented.
        // Every name and every word of chat below is invented.
        private static void TrustedTakesTheTradeLines()
        {
            TestKit.Suite("Chat log: the trade notices");

            // The measured shape, both notices, passed on whole and nameless.
            string[] said = new string[] { "Trade accepted.", "Trade cancelled." };
            ChatKind[] kind = new ChatKind[] { ChatKind.TradeAccepted, ChatKind.TradeCancelled };
            for (int i = 0; i < said.Length; i++)
            {
                string line = Head + ": " + said[i];
                ChatLine told = ChatLog.Trusted(line);
                bool ok = told.Kind == kind[i] && told.Name == "" && told.Text == said[i];
                TestKit.Check(ok, "the game's own \"" + said[i] + "\" is told to the engine, nameless",
                    ok ? "" : "got " + ShownLine(told));
                FeedIs(line, FeedChannel.System, "", "", said[i], "and the feed shows it as the game's own notice");
            }

            // A buyer typing the same sentence must never count, in any channel.
            string[] where = new string[]
            {
                "trade chat", "global chat", "party chat", "local chat", "guild chat",
                "an inbound whisper", "our own outgoing whisper"
            };
            string[] open = new string[]
            {
                "$Spoofer_Eight: ", "#Spoofer_Eight: ", "%Mate_Four: ", "Local_Six: ", "&Guildie_Five: ",
                "@From Buyer_One: ", "@To Buyer_One: "
            };
            for (int c = 0; c < open.Length; c++)
            {
                for (int i = 0; i < said.Length; i++)
                {
                    string line = Head + open[c] + said[i];
                    // The control: without the rule the ledger would have paid out on this.
                    TestKit.Eq(ChatLog.Parse(line).Kind, kind[i],
                        "alone, Parse takes " + where[c] + " for " + kind[i]);
                    if (open[c] == "@From Buyer_One: ")
                    {
                        ChatLine whisper = ChatLog.Trusted(line);
                        bool kept = whisper.Kind == ChatKind.Whisper && whisper.Name == "Buyer_One"
                            && whisper.Text == said[i];
                        TestKit.Check(kept, "but " + where[c] + " saying \"" + said[i]
                            + "\" stays a whisper and pays nobody", kept ? "" : "got " + ShownLine(whisper));
                    }
                    else
                    {
                        ToldNothing(line, "but " + where[c] + " saying \"" + said[i]
                            + "\" tells the engine nothing");
                    }
                }
            }

            // And the shapes a hair out of place.
            string[] what = new string[]
            {
                "the notice at DEBUG", "the notice with no colon in front", "the notice with no header at all",
                "the notice with words in front of it", "the notice with words after it",
                "the American spelling", "the sentence without its full stop",
                "the sentence in small letters"
            };
            string[] off = new string[]
            {
                DebugHead + ": Trade accepted.",
                Head + "Trade accepted.",
                ": Trade accepted.",
                Head + ": note: Trade accepted.",
                Head + ": Trade accepted. And then some.",
                Head + ": Trade canceled.",
                Head + ": Trade accepted",
                Head + ": trade accepted."
            };
            for (int i = 0; i < off.Length; i++)
                ToldNothing(off[i], what[i] + " tells the engine nothing");
        }

        private static int Stops(List<InviteAction> acts)
        {
            int n = 0;
            for (int i = 0; i < acts.Count; i++) if (acts[i].Kind == ActionKind.StopCycle) n++;
            return n;
        }
    }
}
