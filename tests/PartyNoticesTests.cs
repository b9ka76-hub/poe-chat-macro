using System;
using System.Collections.Generic;
using System.IO;

namespace PoeChatMacro
{
    // The lower-right party notices, and the game's own answers in Client.txt.
    //
    // Every name here is invented (Runner1, Buyer_2, Бегун1). Nothing read off
    // a saved frame is printed: the frame tests assert counts only.
    internal static class PartyNoticesTests
    {
        public static void RunAll()
        {
            TestKit.Suite("Party notices: the sentences");
            EverySentenceAndItsName();
            TheSameSentenceWithOtherNames();
            UpperCaseIsAccepted();
            AsymmetricWordsAreRefused();
            TheAreaNoticeIsNotAPartyNotice();
            ANameIsOneRealName();
            AFusedReadingIsNeverANotice();

            TestKit.Suite("Party notices: reading the band");
            TheBandIsReadRowByRow();
            TwoNoticesOverEachOtherAreUnreadable();
            BlindEyesSayWhyAndSeeNothing();
            CountAnswersByKindAndName();
            ARefusedRowIsCountedAndNotHidden();

            TestKit.Suite("Party notices: the game's replies");
            EveryRefusalHasItsKind();
            OnlyTheGamesOwnLineIsAReply();
            TheEchoOfWhatWeSaid();

            TestKit.Suite("Party notices: saved frames");
            OnTheFrames();
        }

        // ---- Parse -------------------------------------------------------

        private static void Says(string line, NoticeKind kind, string name)
        {
            Notice n;
            bool ok = PartyNotices.Parse(line, out n);
            TestKit.Ok(ok, "читается: \"" + Tail(line) + "\"");
            if (!ok) return;
            TestKit.Eq(n.Kind, kind, "  вид: " + Tail(line));
            TestKit.Eq(n.Name, name, "  имя: " + Tail(line));
        }

        private static void SaysNothing(string line, string why)
        {
            Notice n;
            bool ok = PartyNotices.Parse(line, out n);
            TestKit.Check(!ok, "не оповещение (" + why + ")",
                          ok ? "прочитано как " + n.Kind : "");
        }

        // The sentence without its first word, so a test name never carries a
        // name even when the line is one of our invented ones.
        private static string Tail(string line)
        {
            if (line == null) return "null";
            int at = line.IndexOf(' ');
            return at > 0 ? line.Substring(at + 1) : line;
        }

        private static void EverySentenceAndItsName()
        {
            // The eleven of PoE2 1.0.0.5.3, with the name where the game puts
            // one. Each is checked with and without its final period, because
            // the reader drops a thin trailing glyph often enough.
            Says("Runner1 has been invited to your party.", NoticeKind.Invited, "Runner1");
            Says("Runner1 has been invited to your party", NoticeKind.Invited, "Runner1");
            Says("Runner1 has joined your party.", NoticeKind.Joined, "Runner1");
            Says("Runner1 has joined your party", NoticeKind.Joined, "Runner1");
            Says("Runner1 has left the party.", NoticeKind.Left, "Runner1");
            Says("Runner1 has left the party", NoticeKind.Left, "Runner1");
            Says("Runner1 was kicked from the party.", NoticeKind.Kicked, "Runner1");
            Says("Runner1 was kicked from the party", NoticeKind.Kicked, "Runner1");
            Says("Runner1 timed out and left the party.", NoticeKind.TimedOut, "Runner1");
            Says("Runner1 timed out and left the party", NoticeKind.TimedOut, "Runner1");
            Says("Runner1 changed character and left the party.", NoticeKind.ChangedCharacter, "Runner1");
            Says("Runner1 changed character and left the party", NoticeKind.ChangedCharacter, "Runner1");
            Says("Runner1 has become a leader of your party.", NoticeKind.BecameLeader, "Runner1");
            Says("Runner1 has become a leader of your party", NoticeKind.BecameLeader, "Runner1");

            // The four that name nobody carry an empty name, never a word of
            // their own sentence.
            Says("You have joined a party.", NoticeKind.YouJoined, "");
            Says("You have joined a party", NoticeKind.YouJoined, "");
            Says("You have left the party.", NoticeKind.YouLeft, "");
            Says("You have left the party", NoticeKind.YouLeft, "");
            Says("You were kicked from the party.", NoticeKind.YouWereKicked, "");
            Says("You were kicked from the party", NoticeKind.YouWereKicked, "");
            Says("The party was disbanded.", NoticeKind.Disbanded, "");
            Says("The party was disbanded", NoticeKind.Disbanded, "");

            // Leading and trailing space is the reader's, not the game's.
            Says("  Runner1 has joined your party.  ", NoticeKind.Joined, "Runner1");
        }

        private static void TheSameSentenceWithOtherNames()
        {
            Says("Buyer_2 has joined your party.", NoticeKind.Joined, "Buyer_2");
            Says("Buyer_2 has become a leader of your party.", NoticeKind.BecameLeader, "Buyer_2");
            // A made-up Cyrillic name: the game's own rule is letters, digits
            // and the underscore, and LooksLikeAName takes letters of any
            // alphabet - so a notice about one must read, not be thrown away.
            Says("Бегун1 has joined your party.", NoticeKind.Joined, "Бегун1");
            Says("Бегун1 was kicked from the party.", NoticeKind.Kicked, "Бегун1");
            // Three characters is the shortest name the game allows.
            Says("Run has left the party.", NoticeKind.Left, "Run");
            // And 23 the longest.
            Says(new string('A', 23) + " has joined your party.", NoticeKind.Joined, new string('A', 23));
        }

        private static void UpperCaseIsAccepted()
        {
            // The reader returns small caps as upper case, so the sentence is
            // matched case-blind; the name comes back as it was read.
            Says("RUNNER1 HAS JOINED YOUR PARTY.", NoticeKind.Joined, "RUNNER1");
            Says("YOU HAVE LEFT THE PARTY.", NoticeKind.YouLeft, "");
            Says("Runner1 Has Become A Leader Of Your Party.", NoticeKind.BecameLeader, "Runner1");
        }

        private static void AsymmetricWordsAreRefused()
        {
            // The game says "has left THE party", "WAS kicked", "A leader" and
            // "has joined YOUR party". The plausible paraphrases are not the
            // game speaking and must not pass.
            SaysNothing("Runner1 has left your party.", "has left YOUR party");
            SaysNothing("Runner1 has been kicked from the party.", "has been kicked");
            SaysNothing("Runner1 has become the leader of your party.", "the leader");
            SaysNothing("Runner1 has become a leader of the party.", "a leader of THE party");
            SaysNothing("Runner1 has joined the party.", "joined THE party");
            SaysNothing("Runner1 was invited to your party.", "was invited");
            SaysNothing("You have left a party.", "left A party");
            SaysNothing("The party was disbanded by the leader.", "more words after the sentence");
        }

        private static void TheAreaNoticeIsNotAPartyNotice()
        {
            // The one sentence that really is in the log all day long.
            SaysNothing("Runner1 has joined the area.", "joined the area");
            SaysNothing("RUNNER1 HAS JOINED THE AREA.", "joined the AREA");
            SaysNothing("Runner1 has left the area.", "left the area");
        }

        private static void ANameIsOneRealName()
        {
            SaysNothing("Buyer2 Runner1 has joined your party.", "two words where one name goes");
            SaysNothing("Ru has joined your party.", "a two-letter name");
            SaysNothing(new string('A', 24) + " has joined your party.", "a 24-character name");
            SaysNothing("has joined your party.", "no name at all");
            SaysNothing(" has joined your party.", "a blank where the name goes");
            SaysNothing("Runner#1 has joined your party.", "a hash is not in a character name");
            SaysNothing("Runner1! has joined your party.", "punctuation in the name");
            SaysNothing("", "an empty line");
            SaysNothing(null, "no line at all");
        }

        private static void AFusedReadingIsNeverANotice()
        {
            // What the reader gives back when two notices are drawn over each
            // other: one line with both sentences in it. The parse is anchored
            // at both ends - the tail must END the line and the head must be
            // one name - so a fused reading can never yield either sentence.
            SaysNothing("Buyer2 has left the party. Runner1 has joined your party.",
                        "two sentences in one reading");
            SaysNothing("Runner1 has joiBuyer2 has left the partyned your party.",
                        "two sentences woven together");
            SaysNothing("Runner1 has joined your party. 12", "a sentence with a tail after it");
            SaysNothing("x Runner1 has joined your party.", "a sentence with a head before it");
        }

        // ---- Read --------------------------------------------------------

        private static FakeEyes Band()
        {
            return new FakeEyes(null);
        }

        private static void TheBandIsReadRowByRow()
        {
            List<int> rows = Promote.NoticeRows(1080);
            TestKit.Eq(rows.Count, 8, "в полосе восемь строк");
            TestKit.Eq(rows[0], Promote.NoticeBottomY, "нижняя строка - самая свежая");

            FakeEyes eyes = Band();
            eyes.Put("Runner1 has joined your party.", 1340, 1700, rows[0]);
            eyes.Put("Buyer_2 has been invited to your party.", 1340, 1750, rows[1]);

            DateTime now = new DateTime(2026, 12, 23, 3, 10, 0);
            NoticeReading r = PartyNotices.Read(eyes, 1920, 1080, now);

            TestKit.Ok(r.Seen, "полоса прочитана");
            TestKit.Eq(r.Why, "", "и причины отказа нет");
            TestKit.Eq(r.At, now, "время чтения - то, что передали");
            TestKit.Eq(r.Notices.Count, 2, "оба оповещения найдены");
            TestKit.Eq(r.Lines, 2, "и прочитаны обе строки");
            TestKit.Eq(r.Unreadable, 0, "нечитаемых строк нет");

            if (r.Notices.Count == 2)
            {
                TestKit.Eq(r.Notices[0].Kind, NoticeKind.Joined, "нижнее - про вход");
                TestKit.Eq(r.Notices[0].Name, "Runner1", "и с именем вошедшего");
                TestKit.Eq(r.Notices[0].Y, rows[0], "на своей строке");
                TestKit.Eq(r.Notices[1].Kind, NoticeKind.Invited, "над ним - про приглашение");
                TestKit.Eq(r.Notices[1].Name, "Buyer_2", "и с именем приглашённого");
                TestKit.Eq(r.Notices[1].Y, rows[1], "на своей строке");
            }

            // The quest tracker shares the band: a readable line that is no
            // notice is simply not one, and is not counted as unreadable.
            FakeEyes other = Band();
            other.Put("Runner1 has joined the area.", 1340, 1700, rows[2]);
            NoticeReading q = PartyNotices.Read(other, 1920, 1080, now);
            TestKit.Ok(q.Seen, "полоса с посторонним текстом всё равно прочитана");
            TestKit.Eq(q.Notices.Count, 0, "и оповещений в ней нет");
            TestKit.Eq(q.Lines, 1, "строка прочиталась");
            TestKit.Eq(q.Unreadable, 0, "и нечитаемой не считается");

            // An empty band is seen and says nothing.
            NoticeReading empty = PartyNotices.Read(Band(), 1920, 1080, now);
            TestKit.Ok(empty.Seen, "пустая полоса тоже прочитана");
            TestKit.Eq(empty.Notices.Count, 0, "в ней ничего нет");
            TestKit.Eq(empty.Lines, 0, "и ни одной строки");
            TestKit.Eq(empty.Unreadable, 0, "и ни одной нечитаемой");
        }

        private static void TwoNoticesOverEachOtherAreUnreadable()
        {
            // Two lines on one row, each reaching past the notice band on its
            // own side: their ink is one run, and the box built from that run
            // holds neither of them whole - which is exactly when the reader
            // refuses. The row must then be counted, and nothing may be
            // reported as a notice.
            List<int> rows = Promote.NoticeRows(1080);
            FakeEyes eyes = Band();
            eyes.Put("Runner1 has joined your party.", 1300, 1600, rows[0]);
            eyes.Put("Buyer_2 has left the party.", 1500, 1950, rows[0]);

            NoticeReading r = PartyNotices.Read(eyes, 1920, 1080,
                                                new DateTime(2026, 12, 23, 3, 11, 0));
            TestKit.Ok(r.Seen, "полоса снята");
            TestKit.Eq(r.Notices.Count, 0, "наложенные оповещения не дают ни одного");
            TestKit.Eq(r.Unreadable, 1, "строка посчитана как нечитаемая");
            TestKit.Eq(r.Lines, 0, "и прочитанной не считается");
            TestKit.Eq(r.Count(NoticeKind.Joined, ""), 0, "в частности - никакого входа");
            TestKit.Eq(r.Count(NoticeKind.Left, ""), 0, "и никакого выхода");
        }

        private static void BlindEyesSayWhyAndSeeNothing()
        {
            NoticeReading blind = PartyNotices.Read(new FakeEyes("нет кадра"), 1920, 1080, DateTime.Now);
            TestKit.Ok(!blind.Seen, "со слепыми глазами полоса не прочитана");
            TestKit.Eq(blind.Why, "нет кадра", "и причина - их собственная");
            TestKit.Eq(blind.Notices.Count, 0, "оповещений нет");
            TestKit.Eq(blind.Lines, 0, "строк нет");

            NoticeReading none = PartyNotices.Read(null, 1920, 1080, DateTime.Now);
            TestKit.Ok(!none.Seen, "без глаз - тоже не прочитана");
            TestKit.Ok(none.Why.Length > 0, "и причина названа");
            TestKit.Eq(none.Notices.Count, 0, "и ничего не придумано");
        }

        private static void CountAnswersByKindAndName()
        {
            List<int> rows = Promote.NoticeRows(1080);
            FakeEyes eyes = Band();
            eyes.Put("Runner1 has joined your party.", 1340, 1700, rows[0]);
            eyes.Put("BUYER_2 HAS JOINED YOUR PARTY.", 1340, 1700, rows[1]);
            eyes.Put("Runner1 has become a leader of your party.", 1340, 1780, rows[2]);

            NoticeReading r = PartyNotices.Read(eyes, 1920, 1080, DateTime.Now);
            TestKit.Eq(r.Notices.Count, 3, "три оповещения");
            TestKit.Eq(r.Count(NoticeKind.Joined, ""), 2, "вошли двое");
            TestKit.Eq(r.Count(NoticeKind.Joined, "runner1"), 1, "из них Runner1 - один раз");
            TestKit.Eq(r.Count(NoticeKind.Joined, "buyer_2"), 1, "регистр имени не важен");
            TestKit.Eq(r.Count(NoticeKind.BecameLeader, "RUNNER1"), 1, "глава пати - он же");
            TestKit.Eq(r.Count(NoticeKind.BecameLeader, "Buyer_2"), 0, "а не кто-то другой");
            TestKit.Eq(r.Count(NoticeKind.Left, ""), 0, "никто не выходил");
            TestKit.Eq(r.Count(NoticeKind.YouLeft, ""), 0, "и мы не выходили");
        }

        // A band that could not be GRABBED increments neither Lines nor Unreadable - it leaves no trace in
        // the reading at all - so a notice sitting on it is simply absent, and absent reads exactly like
        // "that row held nothing". Seen is no help: Read sets it as soon as ONE band of the eight comes
        // back. Grabbed/Rows is the only thing that says the whole stack was looked at, and the promote
        // click's baseline rests on precisely that difference (I5).
        private static void ARefusedRowIsCountedAndNotHidden()
        {
            List<int> rows = Promote.NoticeRows(1080);
            DateTime now = new DateTime(2026, 12, 23, 3, 13, 0);

            // the same stack, read twice: once whole, once with the row that holds the plate refused
            NoticeReading whole = PartyNotices.Read(Rows(rows, -1), 1920, 1080, now);
            TestKit.Ok(whole.Seen, "стопка снята");
            TestKit.Eq(whole.Rows, Promote.NoticeLines, "спрошены все восемь строк");
            TestKit.Eq(whole.Grabbed, Promote.NoticeLines, "и все восемь снялись");
            TestKit.Ok(whole.Whole, "чтение полное");
            TestKit.Eq(whole.Count(NoticeKind.BecameLeader, "Runner1"), 1, "плашка о лидерстве прочитана");

            NoticeReading short_ = PartyNotices.Read(Rows(rows, 0), 1920, 1080, now);
            TestKit.Ok(short_.Seen, "семь строк из восьми - Seen всё ещё true");
            TestKit.Eq(short_.Count(NoticeKind.BecameLeader, "Runner1"), 0,
                       "а плашки в чтении нет - ровно как у пустой стопки");
            TestKit.Eq(short_.Lines, whole.Lines - 1, "пропущенная строка не считается прочитанной");
            TestKit.Eq(short_.Unreadable, 0, "и нечитаемой тоже не считается: следа она не оставляет");
            TestKit.Eq(short_.Grabbed, Promote.NoticeLines - 1, "единственный след - счёт снятого");
            TestKit.Ok(!short_.Whole, "и поэтому чтение не полное");

            // nothing at all came back: Seen false, and Whole false with it
            NoticeReading none = PartyNotices.Read(new BlindRowEyes(rows, -2), 1920, 1080, now);
            TestKit.Ok(!none.Seen, "не снялось ничего");
            TestKit.Ok(!none.Whole, "и полным такое чтение не бывает");
            TestKit.Eq(none.Grabbed, 0, "снято ноль строк");
            TestKit.Ok(PartyNotices.Read(null, 1920, 1080, now).Whole == false,
                       "без глаз - тоже не полное");
        }

        // The stack with one leader plate on its bottom row, through eyes that refuse the band at
        // `refuseRow` (-1 refuses nothing, -2 refuses every row).
        private static BlindRowEyes Rows(List<int> rows, int refuseRow)
        {
            BlindRowEyes e = new BlindRowEyes(rows, refuseRow);
            e.Put("Runner1 has become a leader of your party.", 1340, 1780, rows[0]);
            e.Put("Buyer_2 has joined your party.", 1340, 1750, rows[1]);
            return e;
        }

        // ---- GameReply -----------------------------------------------------

        private const string Head =
            "2026/12/23 03:12:01 123456789 3ef23181 [INFO Client 15528] ";

        private static void Reply(string body, ReplyKind kind, string what)
        {
            TestKit.Eq(GameReply.Classify(ChatLog.ParseFeed(Head + body)), kind, what);
        }

        private static void EveryRefusalHasItsKind()
        {
            // The one shape measured in a real Client.txt (ChatLogTests:209).
            Reply(": Failed to send invitation because your party is already full.",
                  ReplyKind.PartyFull, "пати полная - настоящая строка из лога");
            TestKit.Eq(GameReply.Classify(ChatLog.ParseFeed(
                "[INFO Client 1234] : Failed to send invitation because your party is already full.")),
                ReplyKind.PartyFull, "та же строка с коротким заголовком");

            Reply(": Party invite failed. That character is already in a party.",
                  ReplyKind.AlreadyInParty, "он уже в пати");
            Reply(": That character is not online.", ReplyKind.NotOnline, "персонажа нет в сети");
            Reply(": Runner1 is not online.", ReplyKind.NotOnline, "и то же самое с именем");
            Reply(": The specified character does not exist.",
                  ReplyKind.NoSuchCharacter, "такого персонажа нет");
            Reply(": Please specify a character name.",
                  ReplyKind.NoCharacterGiven, "имя не указано");
            Reply(": You have been ignored by the target player.",
                  ReplyKind.Ignored, "нас игнорируют");
            Reply(": Request rejected due to your cross platform limitations.",
                  ReplyKind.CrossplayBlocked, "кроссплей запрещён");
            Reply(": Failed to send Party Invite due to cross platform permissions",
                  ReplyKind.CrossplayBlocked, "и вторая его формулировка, без точки");
            Reply(": Please wait before sending another chat message.",
                  ReplyKind.RateLimited, "слишком часто пишем");
            Reply(": Please wait before sending another message in trade chat.",
                  ReplyKind.RateLimited, "слишком часто пишем в трейд");
            Reply(": Requested failed because you have made too many requests in a short time.",
                  ReplyKind.RateLimited, "слишком много запросов");
            Reply(": You have been kicked for performing too many actions too fast.",
                  ReplyKind.RateLimited, "выкинуло за частые действия");
            Reply(": You are not in this party.", ReplyKind.NotInParty, "мы не в этой пати");
            Reply(": You cannot perform this operation because you are not the party leader",
                  ReplyKind.NotLeader, "мы не глава пати");

            // Case and the final period are not load-bearing.
            Reply(": FAILED TO SEND INVITATION BECAUSE YOUR PARTY IS ALREADY FULL",
                  ReplyKind.PartyFull, "регистр и точка ничего не решают");

            // The sibling sentence that IS in the measured log.
            Reply(": Failed to join requested chat channel because it is full.",
                  ReplyKind.None, "полный чат-канал - не полная пати");
            Reply(": Your party is already full of people who like you.",
                  ReplyKind.None, "просто предложение про полную пати");
            Reply(": Trade accepted.", ReplyKind.None, "чужое системное сообщение");
            Reply(": Runner1 has joined your party.", ReplyKind.None,
                  "оповещение пати - не ответ на команду");
        }

        private static void OnlyTheGamesOwnLineIsAReply()
        {
            string full = "Failed to send invitation because your party is already full.";

            TestKit.Eq(GameReply.Classify(ChatLog.ParseFeed(Head + "@From Buyer1: " + full)),
                       ReplyKind.None, "шёпот с теми же словами - не ответ игры");
            TestKit.Eq(GameReply.Classify(ChatLog.ParseFeed(Head + "$Buyer1: " + full)),
                       ReplyKind.None, "трейд-чат с теми же словами - не ответ игры");
            TestKit.Eq(GameReply.Classify(ChatLog.ParseFeed(Head + "#Buyer1: " + full)),
                       ReplyKind.None, "общий чат с теми же словами - не ответ игры");
            TestKit.Eq(GameReply.Classify(ChatLog.ParseFeed(Head + "%Buyer1: " + full)),
                       ReplyKind.None, "пати-чат с теми же словами - не ответ игры");
            // No client header at all: ChatLog does not believe a bare ": ..."
            // line, and neither does this.
            TestKit.Eq(GameReply.Classify(ChatLog.ParseFeed(": " + full)),
                       ReplyKind.None, "строка без заголовка клиента - не ответ игры");
            TestKit.Eq(GameReply.Classify(ChatLog.ParseFeed("[DEBUG Client 1] : " + full)),
                       ReplyKind.None, "и не-INFO уровень - тоже");
            TestKit.Eq(GameReply.Classify(new FeedParse()), ReplyKind.None,
                       "пустое чтение - не ответ игры");
        }

        private static void TheEchoOfWhatWeSaid()
        {
            string said = "pay the new leader, he is in charge now";
            FeedParse mine = ChatLog.ParseFeed(Head + "%Runner1: " + said);
            TestKit.Eq(mine.Channel, FeedChannel.Party, "наша строка ушла в пати-чат");

            TestKit.Ok(GameReply.IsEcho(mine, said, "Runner1"), "эхо своей строки узнаётся");
            TestKit.Ok(GameReply.IsEcho(mine, "  " + said + "  ", "Runner1"),
                       "пробелы по краям не мешают");
            TestKit.Ok(GameReply.IsEcho(ChatLog.ParseFeed(Head + "%RUNNER1: " + said), said, "Runner1"),
                       "регистр имени не важен");
            TestKit.Ok(GameReply.IsEcho(mine, said, ""), "без своего имени хватает текста");
            TestKit.Ok(GameReply.IsEcho(mine, said, null), "и когда имени просто нет");

            TestKit.Ok(!GameReply.IsEcho(mine, "another line entirely", "Runner1"),
                       "другой текст - не эхо");
            TestKit.Ok(!GameReply.IsEcho(mine, said + " and more", "Runner1"),
                       "текст с добавкой - не эхо");
            TestKit.Ok(!GameReply.IsEcho(ChatLog.ParseFeed(Head + "%Buyer_2: " + said), said, "Runner1"),
                       "та же строка от другого - не эхо");
            TestKit.Ok(!GameReply.IsEcho(ChatLog.ParseFeed(Head + "@From Buyer_2: " + said), said, "Runner1"),
                       "шёпот с тем же текстом - не эхо");
            TestKit.Ok(!GameReply.IsEcho(ChatLog.ParseFeed(Head + "#Runner1: " + said), said, "Runner1"),
                       "общий чат - не пати-чат");
            TestKit.Ok(!GameReply.IsEcho(ChatLog.ParseFeed(Head + ": " + said), said, "Runner1"),
                       "системная строка - не эхо");
            TestKit.Ok(!GameReply.IsEcho(mine, "", "Runner1"), "пустой текст ничего не подтверждает");
            TestKit.Ok(!GameReply.IsEcho(mine, null, "Runner1"), "и отсутствующий - тоже");
        }

        // ---- the saved frames ------------------------------------------------

        private static FrameEyes Frame(string file)
        {
            string dir = GameEyesTests.FramesDir();
            if (dir.Length == 0) return null;
            int w, h;
            byte[] grey = FrameEyes.LoadGrey(Path.Combine(dir, file), out w, out h);
            if (grey == null) return null;
            return new FrameEyes(grey, w, h, GameEyesTests.Eyes);
        }

        private static void OnTheFrames()
        {
            if (GameEyesTests.Eyes == null || !GameEyesTests.Eyes.Available)
            { TestKit.Skip("оповещения на кадрах", "нет model.bin"); return; }

            TheJoinFrame();
            TheLeaderFrame();
            TheParsedNameIsAPanelName("party-leader-notice-1920x1080.png");
        }

        // Design 10.3's last comparison, in its strict form: the name PartyNotices PARSED out of a notice,
        // against the name PartyRows read off the panel of the SAME frame. Two rectangles at opposite
        // corners of one picture, two readers, one answer.
        //
        // It used to be a bare TestKit.Skip reading "PartyRows (ядро 2) ещё не в дереве". That was true
        // where it was written - the two cores were built in parallel worktrees and met only at a merge -
        // and false from the merge onwards: src\PartyRows.cs is compiled into this very test exe. The
        // weaker form next door (PartyRowsTests.TheNamesMatchANoticeOnTheSameFrame) compares the FIRST
        // TOKEN of a notice line; this one compares what Parse returned, which is the string the handover
        // actually matches the runner against.
        private static void TheParsedNameIsAPanelName(string file)
        {
            FrameEyes eye = Frame(file);
            if (eye == null) { TestKit.Skip("разобранное имя == имя строки панели", "нет кадра"); return; }

            NoticeReading r = PartyNotices.Read(eye, 1920, 1080, DateTime.Now);
            RowsReading panel = PartyRows.Read(eye, 1920, 1080, true, DateTime.Now);
            if (!r.Seen || panel == null || panel.Seen != RowsSeen.Rows)
            {
                TestKit.Check(false, "разобранное имя == имя строки панели",
                              "кадр не прочитан обоими ядрами");
                return;
            }

            List<string> onPanel = new List<string>();
            for (int i = 0; i < panel.Rows.Length; i++)
                if (panel.Rows[i].Name != null) onPanel.Add(panel.Rows[i].Name);

            int named = 0, matched = 0;
            for (int i = 0; i < r.Notices.Count; i++)
            {
                string who = r.Notices[i].Name;
                if (who == null || who.Length == 0) continue;     // the four addressed to us carry no name
                named++;
                for (int k = 0; k < onPanel.Count; k++)
                    if (Promote.SameName(who, onPanel[k])) { matched++; break; }
            }

            // Counts only, never a name: a notice carries another player's handle.
            TestKit.Ok(named > 0, file + ": оповещения с именем есть (" + named + ")");
            TestKit.Ok(onPanel.Count > 0, file + ": и панель дала имена (" + onPanel.Count + ")");
            TestKit.Check(matched > 0, "разобранное имя == имя строки панели",
                          matched + " из " + named + " совпало с именами панели (" + onPanel.Count + ")");
        }

        // The owner's join frame holds four notices on four stack lines: each
        // of two players was invited and then joined. Measured here, not
        // assumed - and asserted as that STRUCTURE, which a count alone cannot
        // tell from the same notice read twice off two neighbouring lines.
        private static void TheJoinFrame()
        {
            const string file = "party-join-notices-1920x1080.png";
            NoticeReading r = ReadFrame(file);
            if (r == null) return;

            TestKit.Eq(r.Notices.Count, 4, file + ": четыре оповещения");
            TestKit.Eq(r.Count(NoticeKind.Joined, ""), 2, file + ": вошли двое");
            TestKit.Eq(r.Count(NoticeKind.Invited, ""), 2, file + ": и приглашены были оба");
            TestKit.Eq(r.Count(NoticeKind.BecameLeader, ""), 0, file + ": смены главы тут нет");
            TestKit.Eq(r.Count(NoticeKind.Left, ""), 0, file + ": и никто не выходил");
            TestKit.Eq(r.Count(NoticeKind.YouJoined, ""), 0, file + ": и не мы входили");
            EachOnItsOwnLine(r, file);

            List<string> joined = NamesOf(r, NoticeKind.Joined);
            if (joined.Count != 2) return;
            TestKit.Ok(!Promote.SameName(joined[0], joined[1]),
                       file + ": вошли два РАЗНЫХ игрока, а не одна строка дважды");
            TestKit.Eq(r.Count(NoticeKind.Invited, joined[0]), 1,
                       file + ": первого перед входом приглашали");
            TestKit.Eq(r.Count(NoticeKind.Invited, joined[1]), 1,
                       file + ": второго тоже");
        }

        // The leader frame holds the leader notice and, above it, the join that
        // came before it. The leader notice must name somebody else than the
        // join does: a count of leader notices says nothing about WHO got the
        // party, which is the whole reason the handover reads the name.
        private static void TheLeaderFrame()
        {
            const string file = "party-leader-notice-1920x1080.png";
            NoticeReading r = ReadFrame(file);
            if (r == null) return;

            TestKit.Eq(r.Notices.Count, 2, file + ": два оповещения");
            TestKit.Eq(r.Count(NoticeKind.BecameLeader, ""), 1, file + ": смена главы - одна");
            TestKit.Eq(r.Count(NoticeKind.Joined, ""), 1, file + ": и один вход перед ней");
            TestKit.Eq(r.Count(NoticeKind.Invited, ""), 0, file + ": приглашений тут нет");
            EachOnItsOwnLine(r, file);

            List<string> leader = NamesOf(r, NoticeKind.BecameLeader);
            List<string> joined = NamesOf(r, NoticeKind.Joined);
            if (leader.Count != 1 || joined.Count != 1) return;
            TestKit.Ok(!Promote.SameName(leader[0], joined[0]),
                       file + ": главой стал не тот, кто вошёл");
            TestKit.Eq(r.Count(NoticeKind.BecameLeader, joined[0]), 0,
                       file + ": и вошедший главой не назван");
        }

        private static NoticeReading ReadFrame(string file)
        {
            FrameEyes eye = Frame(file);
            if (eye == null) { TestKit.Skip("кадр " + file, "нет кадра"); return null; }
            NoticeReading r = PartyNotices.Read(eye, 1920, 1080, DateTime.Now);
            TestKit.Ok(r.Seen, "кадр " + file + " прочитан");
            // Nothing read off a frame is printed: a notice carries another
            // player's name. Counts and comparisons only.
            Console.WriteLine("      " + file + ": строк " + r.Lines
                              + ", нечитаемых " + r.Unreadable
                              + ", снято " + r.Grabbed + " из " + r.Rows
                              + ", оповещений " + r.Notices.Count);

            // The promote step will not click unless the reading it measures its click against is Whole, so
            // what Whole costs is measured HERE, on the owner's own frames, and not assumed: a healthy
            // screen must pass it. Every one of the eight stack lines comes back from the grab - and
            // several of them hold ink that is not a notice, which is exactly why "nothing unreadable"
            // could never be part of the test (this frame: Unreadable above).
            TestKit.Eq(r.Rows, Promote.NoticeLines, file + ": спрошены все восемь строк стопки");
            TestKit.Eq(r.Grabbed, Promote.NoticeLines, file + ": и все восемь снялись");
            TestKit.Ok(r.Whole, file + ": чтение полное - по такому клик разрешён");
            return r.Seen ? r : null;
        }

        private static void EachOnItsOwnLine(NoticeReading r, string file)
        {
            List<int> rows = Promote.NoticeRows(1080);
            bool ownLine = true;
            for (int i = 0; i < r.Notices.Count; i++)
            {
                if (!rows.Contains(r.Notices[i].Y)) ownLine = false;
                for (int k = 0; k < i; k++)
                    if (r.Notices[k].Y == r.Notices[i].Y) ownLine = false;
            }
            TestKit.Ok(ownLine, file + ": каждое оповещение на своей строке стопки");
        }

        private static List<string> NamesOf(NoticeReading r, NoticeKind kind)
        {
            List<string> names = new List<string>();
            for (int i = 0; i < r.Notices.Count; i++)
                if (r.Notices[i].Kind == kind) names.Add(r.Notices[i].Name);
            return names;
        }
    }

    // Eyes that can refuse ONE row of the notice stack while answering the rest, which is what our own
    // window over the band, or a grab caught mid-flip, really does. FakeEyes (tests\PromoteTests.cs) always
    // grants a grab, so it cannot show the case the promote click's baseline is about.
    internal sealed class BlindRowEyes : IScreenText
    {
        private sealed class Line
        {
            public int X0, X1, CentreY;
            public string Text;
        }

        private readonly List<Line> lines = new List<Line>();
        private readonly List<int> rows;
        private readonly int refuseRow;           // an index into rows; -1 refuses nothing, -2 refuses all

        public BlindRowEyes(List<int> stackRows, int refuseRowIndex)
        {
            rows = stackRows;
            refuseRow = refuseRowIndex;
        }

        public string Blind { get { return ""; } }

        public void Put(string text, int x0, int x1, int centreY)
        {
            Line l = new Line();
            l.X0 = x0; l.X1 = x1; l.CentreY = centreY; l.Text = text;
            lines.Add(l);
        }

        private bool Refused(int y, int h)
        {
            if (refuseRow == -2) return true;
            if (refuseRow < 0 || refuseRow >= rows.Count) return false;
            int centre = rows[refuseRow];
            return centre >= y && centre < y + h;
        }

        public byte[] Grab(int x, int y, int w, int h, out int gotW, out int gotH, out string note)
        {
            note = ""; gotW = 0; gotH = 0;
            if (w <= 0 || h <= 0) { note = "пустая область"; return null; }
            if (Refused(y, h)) { note = "полосу не снять"; return null; }
            byte[] b = new byte[w * h];
            for (int i = 0; i < lines.Count; i++)
            {
                Line l = lines[i];
                int ly = l.CentreY - y;
                for (int ry = ly - 4; ry <= ly + 4; ry++)
                {
                    if (ry < 0 || ry >= h) continue;
                    for (int lx = l.X0; lx <= l.X1; lx++)
                    {
                        int rx = lx - x;
                        if (rx >= 0 && rx < w) b[ry * w + rx] = 200;
                    }
                }
            }
            gotW = w; gotH = h;
            return b;
        }

        private Line At(int x, int y, int w, int h)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                Line l = lines[i];
                if (l.CentreY < y || l.CentreY >= y + h) continue;
                if (l.X0 < x || l.X1 > x + w - 1) continue;      // the box must hold it whole
                return l;
            }
            return null;
        }

        public bool Confirm(int x, int y, int w, int h, string expected, out string note)
        {
            Line l = At(x, y, w, h);
            if (l == null) { note = "no text"; return false; }
            note = "";
            return l.Text == expected;
        }

        public string ReadLine(int x, int y, int w, int h, out string note)
        {
            note = "";
            Line l = At(x, y, w, h);
            return l == null ? null : l.Text;
        }

        public string ReadLineEvenIfUnsure(int x, int y, int w, int h, out string note)
        {
            note = "";
            Line l = At(x, y, w, h);
            return l == null ? null : l.Text;
        }
    }
}
