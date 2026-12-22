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
            PartyFull();
            FeedChannels();
            FeedStamp();
            FeedSkipsWhatIsNotChat();
            FeedGuildTag();
            FeedAgreesWithEngine();
            FeedKeepsTheWholeText();
            FeedChannelIsDecidedByTheStart();
            FeedShapes();
            FeedNothing();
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

        // The game refusing an invite because the party is full. Measured in
        // samples/seller-hansken.txt: the client writes its refusals into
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
        }

        // The feed must not show a whisper the engine refused, nor hide one it
        // took: on a body that opens with @From the two readings agree, name
        // and text included.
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
    }
}
