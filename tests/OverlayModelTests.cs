using System;
using System.Collections.Generic;
using System.Text;

namespace PoeChatMacro
{
    // The overlay's models without a window: which lines the feed filter lets
    // through, what a row carries to the painter, when the feed follows its
    // tail, and the party strip's words, colours and wrapping.
    internal static class OverlayModelTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 12, 22, 14, 37, 12);
        private const string Me = "Seller_Me";
        private const string Other = "Buyer_One";

        private static readonly FeedChannel[] Channels =
        {
            FeedChannel.WhisperIn, FeedChannel.WhisperOut, FeedChannel.Trade, FeedChannel.Global,
            FeedChannel.Party, FeedChannel.Guild, FeedChannel.Local, FeedChannel.System
        };

        public static void RunAll()
        {
            Run("OverlayModel: filter checkboxes", FilterCheckboxes);
            Run("OverlayModel: filter, hand-picked lines", FilterHandPicked);
            Run("OverlayModel: filter, the whole table", FilterWholeTable);
            Run("OverlayModel: filter, others channel", FilterOthersChannel);
            Run("OverlayModel: row marks", RowMarks);
            Run("OverlayModel: row states", RowStates);
            Run("OverlayModel: following the tail", FollowingTheTail);
            Run("OverlayModel: strip checks", StripChecksCopies);
            Run("OverlayModel: strip order and checks", StripOrderAndChecks);
            Run("OverlayModel: strip party and round", StripPartyAndRound);
            Run("OverlayModel: strip counters", StripCounters);
            Run("OverlayModel: strip spam", StripSpam);
            Run("OverlayModel: strip whispers", StripWhispers);
            Run("OverlayModel: strip gateway", StripGateway);
            Run("OverlayModel: strip today", StripToday);
            Run("OverlayModel: strip last event", StripLastEvent);
            Run("OverlayModel: strip handover", StripHandover);
            Run("OverlayModel: the handover step's clock", HandoverStepClock);
            Run("Handover: the ledger line the runner gets", LedgerTravels);
            Run("Handover: reading a pay> line", LedgerRead);
            Run("Handover: whose ledgers we accept", LedgerFrom);
            Run("Handover: which give-ups reach the phone", PhoneWorthIt);
            Run("OverlayModel: wrap", WrapItems);
            Run("OverlayModel: whispers in a window", WhispersInWindow);
        }

        private static void Run(string suite, Action test)
        {
            TestKit.Suite(suite);
            try { test(); }
            catch (Exception ex)
            {
                TestKit.Check(false, "the test ran to its end",
                    ex.GetType().Name + ": " + ex.Message.Replace("\r", " ").Replace("\n", " "));
            }
        }

        // ---------------------------------------------------------- helpers

        private static FeedLine Line(FeedChannel channel, string name)
        {
            return new FeedLine(1, T0, channel, name, "", "wts something", FeedVerdict.None,
                                ChatLabel.Junk, "", false, false, "", 0);
        }

        private static FeedLine At(FeedChannel channel, DateTime time)
        {
            return new FeedLine(1, time, channel, Other, "", "hi", FeedVerdict.None,
                                ChatLabel.Junk, "", false, false, "", 0);
        }

        private static FeedLine Whisper(FeedVerdict state, ChatLabel label, string topic, bool gateway,
                                        string action, int context)
        {
            return new FeedLine(7, T0, FeedChannel.WhisperIn, Other, "GLD", "how much for the whole set, please",
                                state, label, topic, gateway, false, action, context);
        }

        // "Dim:пати Ledger:3/5" - the words and their colours in one string.
        private static string Show(StripItem item)
        {
            if (item == null) return "null";
            var sb = new StringBuilder();
            for (int i = 0; i < item.Runs.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(item.Runs[i].Role).Append(':').Append(item.Runs[i].Text);
            }
            return sb.ToString();
        }

        private static StripItem Only(StripFacts f, string key)
        {
            List<StripItem> items = OverlayModel.Items(f, StripChecks.AllOff.With(key, true));
            if (items.Count != 1) return null;
            return items[0].Key == key ? items[0] : null;
        }

        private static StripFacts Facts()
        {
            var f = new StripFacts();
            f.OnScreen = 3;
            f.Slots = 5;
            f.RoundRunning = true;
            f.RoundElapsed = TimeSpan.FromSeconds(252);
            f.Invited = 7;
            f.Arrived = 5;
            f.Queue = 3;
            f.Whispers5m = 12;
            f.HasLastWhisper = true;
            f.LastWhisperAgo = TimeSpan.FromSeconds(40);
            f.TodayGroups = 4;
            f.TodayInvites = 37;
            f.HasTodayAvg = true;
            f.TodayAvg = TimeSpan.FromSeconds(190);
            f.HasLastEvent = true;
            f.LastEventName = Other;
            f.LastEventJoined = true;
            f.LastEventAgo = TimeSpan.FromSeconds(12);
            return f;
        }

        // ---------------------------------------------------------- the filter

        private static void FilterCheckboxes()
        {
            FeedFilter on = FeedFilter.AllOn();
            TestKit.Ok(on.Mine && on.WhispersOut && on.WhispersIn && on.Others, "AllOn lights every box");
            TestKit.Eq(on.OthersChannel, FeedChannel.Trade, "AllOn without a channel means trade");
            FeedFilter off = FeedFilter.AllOff(FeedChannel.Global);
            TestKit.Ok(!off.Mine && !off.WhispersOut && !off.WhispersIn && !off.Others, "AllOff clears every box");
            TestKit.Eq(off.OthersChannel, FeedChannel.Global, "AllOff keeps the channel it was given");
            TestKit.Eq(FeedFilter.AllOff().OthersChannel, FeedChannel.Trade, "AllOff without a channel means trade");

            FeedFilter a = FeedFilter.AllOff(FeedChannel.Trade);
            FeedFilter b = a.WithMine(true);
            TestKit.Ok(!a.Mine && b.Mine, "WithMine makes a copy, the original stays");
            TestKit.Ok(a.WithWhispersOut(true).WhispersOut && !a.WhispersOut, "WithWhispersOut makes a copy");
            TestKit.Ok(a.WithWhispersIn(true).WhispersIn && !a.WhispersIn, "WithWhispersIn makes a copy");
            TestKit.Ok(a.WithOthers(true).Others && !a.Others, "WithOthers makes a copy");
            FeedFilter g = a.WithOthersChannel(FeedChannel.Global);
            TestKit.Ok(g.OthersChannel == FeedChannel.Global && a.OthersChannel == FeedChannel.Trade,
                "WithOthersChannel makes a copy");
            FeedFilter c = FeedFilter.AllOn(FeedChannel.Global).WithWhispersIn(false);
            TestKit.Ok(c.Mine && c.WhispersOut && !c.WhispersIn && c.Others && c.OthersChannel == FeedChannel.Global,
                "a copy keeps every other box");

            bool threw = false;
            try { FeedFilter.AllOn(FeedChannel.Party); }
            catch (ArgumentException) { threw = true; }
            TestKit.Ok(threw, "the others channel is trade or global, nothing else");
        }

        private static void FilterHandPicked()
        {
            FeedFilter none = FeedFilter.AllOff(FeedChannel.Trade);
            TestKit.Ok(OverlayModel.Shows(none.WithWhispersIn(true), Line(FeedChannel.WhisperIn, Other), Me),
                "(c) a whisper to me shows with its box");
            TestKit.Ok(!OverlayModel.Shows(none.WithMine(true).WithOthers(true), Line(FeedChannel.WhisperIn, Other), Me),
                "(c) a whisper to me needs its own box, not mine or others");
            TestKit.Ok(OverlayModel.Shows(none.WithWhispersOut(true), Line(FeedChannel.WhisperOut, Other), Me),
                "(b) my whisper out shows with its box");
            // (b) owns the @To ALONE: every box hides exactly what it names and nothing else, so (a)
            // must not drag an outgoing whisper back after he unticked (b) - and (a) is on by default.
            TestKit.Ok(!OverlayModel.Shows(none.WithMine(true), Line(FeedChannel.WhisperOut, Other), Me),
                "(b) my whisper out needs its own box, not (a)");
            TestKit.Ok(!OverlayModel.Shows(none.WithMine(true), Line(FeedChannel.WhisperOut, Other), ""),
                "(b) and not even when my name is unknown");
            TestKit.Ok(OverlayModel.Shows(none.WithMine(true), Line(FeedChannel.Local, Me), Me),
                "(a) my line in local shows");
            TestKit.Ok(OverlayModel.Shows(none.WithMine(true), Line(FeedChannel.Global, Me), Me),
                "(a) my line in a channel not chosen shows");
            TestKit.Ok(!OverlayModel.Shows(none.WithOthers(true), Line(FeedChannel.Trade, Me), Me),
                "(d) my own trade line is not one of the others");
            TestKit.Ok(OverlayModel.Shows(none.WithOthers(true), Line(FeedChannel.Trade, Other), Me),
                "(d) somebody's trade line shows");
            TestKit.Ok(!OverlayModel.Shows(none.WithOthers(true), Line(FeedChannel.Global, Other), Me),
                "(d) a channel not chosen stays hidden");
            TestKit.Ok(OverlayModel.Shows(none.WithOthers(true), Line(FeedChannel.Trade, Me), ""),
                "(d) with no name of mine every trade line is somebody's");
            TestKit.Ok(!OverlayModel.Shows(none.WithMine(true), Line(FeedChannel.System, ""), ""),
                "(a) an empty name of mine matches no line, the system's either");
            TestKit.Ok(!OverlayModel.Shows(none.WithMine(true), Line(FeedChannel.Local, "seller_me"), Me),
                "(a) the name is compared exactly");
            FeedFilter all = FeedFilter.AllOn(FeedChannel.Trade);
            TestKit.Ok(!OverlayModel.Shows(all, Line(FeedChannel.System, ""), Me), "a system line never shows");
            TestKit.Ok(!OverlayModel.Shows(all, Line(FeedChannel.Party, Other), Me), "somebody in party: hidden");
            TestKit.Ok(!OverlayModel.Shows(all, Line(FeedChannel.Guild, Other), Me), "somebody in guild: hidden");
            TestKit.Ok(!OverlayModel.Shows(all, Line(FeedChannel.Local, Other), Me), "somebody in local: hidden");
            TestKit.Ok(!OverlayModel.Shows(null, Line(FeedChannel.Trade, Other), Me), "no filter shows nothing");
            TestKit.Ok(!OverlayModel.Shows(all, null, Me), "no line shows nothing");
            TestKit.Ok(OverlayModel.Shows(all, Line(FeedChannel.Trade, Other), null), "a null name of mine is no name");
        }

        // Every channel x every box x three speakers x two names of mine,
        // against an oracle that asks "which boxes can light this line".
        private static void FilterWholeTable()
        {
            string[] speakers = { "", Me, Other };
            string[] myNames = { "", Me };
            FeedChannel[] picks = { FeedChannel.Trade, FeedChannel.Global };
            int cases = 0, wrong = 0;
            string first = "";
            for (int bits = 0; bits < 16; bits++)
                foreach (FeedChannel pick in picks)
                {
                    FeedFilter f = FeedFilter.AllOff(pick).WithMine((bits & 1) != 0).WithWhispersOut((bits & 2) != 0)
                        .WithWhispersIn((bits & 4) != 0).WithOthers((bits & 8) != 0);
                    foreach (FeedChannel ch in Channels)
                        foreach (string who in speakers)
                            foreach (string mine in myNames)
                            {
                                bool want = Oracle(f, ch, who, mine);
                                bool got = OverlayModel.Shows(f, Line(ch, who), mine);
                                cases++;
                                if (got != want)
                                {
                                    wrong++;
                                    if (first.Length == 0)
                                        first = "bits=" + bits + " pick=" + pick + " ch=" + ch + " who='" + who
                                              + "' me='" + mine + "' want " + want;
                                }
                            }
                }
            TestKit.Eq(cases, 16 * 2 * 8 * 3 * 2, "the table is whole");
            TestKit.Check(wrong == 0, "every cell agrees with the oracle", first);
        }

        private static bool Oracle(FeedFilter f, FeedChannel ch, string who, string mine)
        {
            if (ch == FeedChannel.WhisperIn) return f.WhispersIn;
            if (ch == FeedChannel.WhisperOut) return f.WhispersOut;
            bool isMine = mine.Length > 0 && who == mine;
            if (isMine) return f.Mine;
            return ch == f.OthersChannel && f.Others;
        }

        private static void FilterOthersChannel()
        {
            FeedFilter g = FeedFilter.AllOff(FeedChannel.Global).WithOthers(true);
            TestKit.Ok(OverlayModel.Shows(g, Line(FeedChannel.Global, Other), Me), "global chosen: global shows");
            TestKit.Ok(!OverlayModel.Shows(g, Line(FeedChannel.Trade, Other), Me), "global chosen: trade hidden");
        }

        // ---------------------------------------------------------- rows

        private static void RowMarks()
        {
            string[] want = { "@From", "@To", "$", "#", "%", "&", "", ":" };
            for (int i = 0; i < Channels.Length; i++)
                TestKit.Eq(RowView.Of(Line(Channels[i], Other)).Mark, want[i], "mark of " + Channels[i]);

            string longText = new string('x', 400) + " the end";
            FeedLine l = new FeedLine(3, T0, FeedChannel.Trade, Other, "GLD", longText, FeedVerdict.None,
                                      ChatLabel.Junk, "", false, false, "", 0);
            RowView r = RowView.Of(l);
            TestKit.Eq(r.Text, longText, "the text is never cut");
            TestKit.Eq(r.Name, Other, "the name is carried");
            TestKit.Eq(r.Tag, "GLD", "the tag is carried");
            TestKit.Eq(r.State, FeedVerdict.None, "a trade line has no verdict");
            TestKit.Eq(r.Label + "|" + r.Source + "|" + r.Action, "||", "a line with no verdict says nothing of one");
        }

        private static void RowStates()
        {
            RowView pending = RowView.Of(Whisper(FeedVerdict.Pending, ChatLabel.Buy, "", true, "sent invite", 2));
            TestKit.Eq(pending.State, FeedVerdict.Pending, "pending stays pending");
            TestKit.Eq(pending.Label + "|" + pending.Source + "|" + pending.Action, "||",
                "pending: no label, no source, no action, whatever the line holds");

            RowView gw = RowView.Of(Whisper(FeedVerdict.Decided, ChatLabel.Question, "Price", true, "answered", 3));
            TestKit.Eq(gw.Label, "QUESTION:PRICE", "decided: the label as the decisions column writes it");
            TestKit.Eq(gw.Source, "gw", "decided by the model: gw");
            TestKit.Eq(gw.Action, "answered", "decided: the action");
            TestKit.Eq(gw.Context, 3, "decided: the context it saw");
            TestKit.Eq(gw.Mark, "@From", "a whisper to me is @From");

            RowView wl = RowView.Of(Whisper(FeedVerdict.Decided, ChatLabel.Buy, "", false, "invite", 0));
            TestKit.Eq(wl.Label + "|" + wl.Source, "BUY|wl", "decided by the lists: wl");

            RowView dropped = RowView.Of(Whisper(FeedVerdict.Dropped, ChatLabel.Junk, "", false, "the run stopped", 0));
            TestKit.Eq(dropped.State, FeedVerdict.Dropped, "dropped stays dropped");
            TestKit.Eq(dropped.Action, "the run stopped", "dropped: the reason as stored");
            TestKit.Eq(dropped.Label + "|" + dropped.Source, "|", "dropped: no label, no source");
        }

        // ---------------------------------------------------------- following

        private static void FollowingTheTail()
        {
            FollowState s = FollowState.Start;
            TestKit.Ok(s.Following, "a new feed follows its tail");
            TestKit.Ok(s.OnRowsAdded(), "following: new rows scroll to the end");

            FollowState up = s.OnScrolled(100, 500);
            TestKit.Ok(!up.Following, "scrolled up: no longer following");
            TestKit.Ok(s.Following, "the old state is untouched");
            TestKit.Ok(!up.OnRowsAdded(), "not following: new rows leave the view alone");

            TestKit.Ok(up.OnScrolled(500, 500).Following, "back at the very end: following again");
            TestKit.Ok(up.OnScrolled(500 - FollowState.NearEnd, 500).Following, "within the tolerance: following");
            TestKit.Ok(!up.OnScrolled(500 - FollowState.NearEnd - 1, 500).Following, "just past the tolerance: not");
            TestKit.Ok(up.OnScrolled(0, 0).Following, "nothing to scroll: following");
            TestKit.Ok(up.OnScrolled(600, 500).Following, "past the end: following");
        }

        // ---------------------------------------------------------- the strip

        private static void StripChecksCopies()
        {
            StripChecks d = StripChecks.Default;
            TestKit.Ok(d.Party && d.Round, "by default party and round are on");
            // The handover is on with them, and costs nothing while nothing is happening: its item is
            // given only once a handover is really going on, which is the only way he sees it at all -
            // he is looking at the game, not at this window.
            TestKit.Ok(d.Handover, "and so is the handover");
            TestKit.Ok(!d.Invited && !d.Queue && !d.ToAnswer && !d.Spam && !d.Whispers && !d.Gateway
                       && !d.Today && !d.LastEvent, "by default the other eight are off");
            StripChecks q = d.WithQueue(true);
            TestKit.Ok(q.Queue && !d.Queue, "WithQueue makes a copy");
            TestKit.Ok(q.Party && q.Round, "a copy keeps the other boxes");
            TestKit.Ok(!d.WithParty(false).Party && d.Party, "WithParty makes a copy");
            TestKit.Ok(!d.WithRound(false).Round, "WithRound");
            TestKit.Ok(d.WithInvited(true).Invited, "WithInvited");
            TestKit.Ok(d.WithToAnswer(true).ToAnswer, "WithToAnswer");
            TestKit.Ok(d.WithSpam(true).Spam, "WithSpam");
            TestKit.Ok(d.WithWhispers(true).Whispers, "WithWhispers");
            TestKit.Ok(d.WithGateway(true).Gateway, "WithGateway");
            TestKit.Ok(d.WithToday(true).Today, "WithToday");
            TestKit.Ok(d.WithLastEvent(true).LastEvent, "WithLastEvent");
            TestKit.Ok(d.WithHandover(true).Handover, "WithHandover");
            TestKit.Ok(StripChecks.AllOff.With(OverlayModel.KeyToday, true).Today, "With(key) finds its box");
            bool threw = false;
            try { d.With("Nope", true); }
            catch (ArgumentException) { threw = true; }
            TestKit.Ok(threw, "an unknown key is refused");
        }

        private static void StripOrderAndChecks()
        {
            TestKit.Eq(string.Join(",", OverlayModel.StripOrder),
                "Party,Round,Invited,Queue,ToAnswer,Spam,Whispers,Gateway,Today,LastEvent,Handover",
                "eleven keys in their fixed order");

            // Every StripChecks flag is found by its index in this order, so
            // nobody outside may write into it. Writes the same value back,
            // so a failing run does not corrupt the order for later checks.
            IList<string> order = OverlayModel.StripOrder;
            bool refused = false;
            try { order[0] = order[0]; }
            catch (NotSupportedException) { refused = true; }
            TestKit.Ok(refused, "the order cannot be written from outside");

            StripChecks all = StripChecks.AllOff;
            foreach (string k in OverlayModel.StripOrder) all = all.With(k, true);
            List<StripItem> items = OverlayModel.Items(Facts(), all);
            var keys = new List<string>();
            foreach (StripItem i in items) keys.Add(i.Key);
            TestKit.Eq(string.Join(",", keys.ToArray()),
                "Party,Round,Invited,Queue,ToAnswer,Spam,Whispers,Gateway,Today,LastEvent",
                "every box on: every item in order, and no handover - these facts say Off");

            List<StripItem> byDefault = OverlayModel.Items(Facts(), StripChecks.Default);
            TestKit.Eq(byDefault.Count, 2, "by default two items: the handover box is on and says nothing");
            TestKit.Eq(byDefault[0].Key + "," + byDefault[1].Key, "Party,Round", "party first, round second");

            // The box is on by default, and the item appears the moment a handover is really going on:
            // he watches the game, not this window.
            StripFacts going = Facts();
            going.HandoverStep = HandoverStep.RunnerComing;
            going.HandoverSeconds = 42;
            List<StripItem> withOne = OverlayModel.Items(going, StripChecks.Default);
            TestKit.Eq(withOne.Count, 3, "a handover going on: three items by default");
            TestKit.Eq(withOne[2].Key, OverlayModel.KeyHandover, "and the handover is the last of them");

            TestKit.Eq(OverlayModel.Items(Facts(), StripChecks.AllOff).Count, 0, "every box off: nothing");
            TestKit.Eq(OverlayModel.Items(Facts(), null).Count, 0, "no checks: nothing");
        }

        private static void StripPartyAndRound()
        {
            StripFacts f = Facts();
            TestKit.Eq(Show(Only(f, OverlayModel.KeyParty)), "Dim:пати Ledger:3/5", "party not full");
            f.OnScreen = 5;
            f.PartyFull = true;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyParty)), "Dim:пати Live:5/5", "party full: the fraction is live");

            f = Facts();
            TestKit.Eq(Show(Only(f, OverlayModel.KeyRound)), "Dim:идёт Ledger:4:12", "round running, m:ss");
            f.RoundElapsed = TimeSpan.FromSeconds(65.9);
            TestKit.Eq(Show(Only(f, OverlayModel.KeyRound)), "Dim:идёт Ledger:1:05", "seconds are whole, two digits");
            f.RoundElapsed = TimeSpan.FromSeconds(3725);
            TestKit.Eq(Show(Only(f, OverlayModel.KeyRound)), "Dim:идёт Ledger:62:05", "past an hour: still m:ss");
            f.RoundRunning = false;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyRound)), "Dim:остановлен", "round stopped");
            f.Filled = true;
            f.FilledIn = TimeSpan.FromSeconds(190);
            TestKit.Eq(Show(Only(f, OverlayModel.KeyRound)), "Dim:пати за Ledger:3:10", "party filled in");
            f.RoundRunning = true;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyRound)), "Dim:пати за Ledger:3:10",
                "filled wins over a clock still running");
        }

        private static void StripCounters()
        {
            StripFacts f = Facts();
            TestKit.Eq(Show(Only(f, OverlayModel.KeyInvited)), "Dim:позвано Ledger:7 Dim:зашло Ledger:5", "invited");
            TestKit.Eq(Show(Only(f, OverlayModel.KeyQueue)), "Dim:очередь Ledger:3", "queue");
            f.Questions = 2;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyToAnswer)), "Await:вопросы Await:2", "open questions: await");
            f.Questions = 0;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyToAnswer)), "Dim:вопросы Ledger:0", "no questions: quiet");
            f.Questions = -1;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyToAnswer)), "Dim:вопросы Ledger:0", "a negative count is none");
        }

        private static void StripSpam()
        {
            StripFacts f = Facts();
            SpamState[] states = { SpamState.Sending, SpamState.WaitingForGame, SpamState.ByButton,
                                   SpamState.Idle, SpamState.PartyFull };
            string[] want = { "Live:Работает", "Ink:Ждёт окно игры", "Ink:По кнопке", "Ink:Ожидание", "Live:Пати полная" };
            for (int i = 0; i < states.Length; i++)
            {
                f.Spam = states[i];
                TestKit.Eq(Show(Only(f, OverlayModel.KeySpam)), want[i], "spam " + states[i]);
            }
        }

        private static void StripWhispers()
        {
            StripFacts f = Facts();
            TestKit.Eq(Show(Only(f, OverlayModel.KeyWhispers)),
                "Dim:dm Ledger:12 Dim:за 5 мин Dim:последнее Ledger:40 с Dim:назад",
                "whispers with the last, in his own word for them (REDESIGN.md 11: «dm»)");
            f.LastWhisperAgo = TimeSpan.FromSeconds(59.9);
            TestKit.Eq(Only(f, OverlayModel.KeyWhispers).Runs[4].Text, "59 с", "under a minute: seconds");
            f.LastWhisperAgo = TimeSpan.FromSeconds(60);
            TestKit.Eq(Only(f, OverlayModel.KeyWhispers).Runs[4].Text, "1 мин", "a minute: minutes");
            f.LastWhisperAgo = TimeSpan.FromSeconds(179);
            TestKit.Eq(Only(f, OverlayModel.KeyWhispers).Runs[4].Text, "2 мин", "minutes are whole");
            f.LastWhisperAgo = TimeSpan.FromSeconds(-3);
            TestKit.Eq(Only(f, OverlayModel.KeyWhispers).Runs[4].Text, "0 с", "a clock that went back: zero");
            f.HasLastWhisper = false;
            f.Whispers5m = 0;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyWhispers)), "Dim:dm Ledger:0 Dim:за 5 мин",
                "no whisper yet: no second half");
        }

        private static void StripGateway()
        {
            StripFacts f = Facts();
            f.Gateway = GatewayState.Answering;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyGateway)), "Dim:шлюз отвечает", "gateway answering");
            f.Gateway = GatewayState.Off;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyGateway)), "Dim:шлюз выключен", "gateway off");
            f.Gateway = GatewayState.Down;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyGateway)), "Fault:шлюз не отвечает", "gateway down");
        }

        private static void StripToday()
        {
            StripFacts f = Facts();
            TestKit.Eq(Show(Only(f, OverlayModel.KeyToday)),
                "Dim:сегодня: Dim:групп собрано Ledger:4 Dim:ср. Ledger:190 с Dim:приглашений отправлено Ledger:37",
                "today, in the daily summary's words; the average belongs to the groups");
            f.TodayAvg = TimeSpan.FromSeconds(42.6);
            TestKit.Eq(Only(f, OverlayModel.KeyToday).Runs[4].Text, "43 с", "the average rounds like the summary");
            f.TodayAvg = TimeSpan.FromSeconds(-5);
            TestKit.Eq(Only(f, OverlayModel.KeyToday).Runs[4].Text, "0 с", "a negative average is zero");
            f.HasTodayAvg = false;
            f.TodayGroups = 0;
            f.TodayInvites = 0;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyToday)),
                "Dim:сегодня: Dim:групп собрано Ledger:0 Dim:приглашений отправлено Ledger:0",
                "no average: no average part");
        }

        private static void StripLastEvent()
        {
            StripFacts f = Facts();
            TestKit.Eq(Show(Only(f, OverlayModel.KeyLastEvent)),
                "Dim:зашёл Ink:Buyer_One Ledger:12 с Dim:назад", "somebody joined");
            f.LastEventJoined = false;
            f.LastEventName = "Buyer_Two";
            TestKit.Eq(Show(Only(f, OverlayModel.KeyLastEvent)),
                "Dim:вышел Ink:Buyer_Two Ledger:12 с Dim:назад", "somebody left");
            f.HasLastEvent = false;
            TestKit.Eq(OverlayModel.Items(f, StripChecks.AllOff.WithLastEvent(true)).Count, 0,
                "no event yet: no item");
            f.HasLastEvent = true;
            f.LastEventName = null;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyLastEvent)), "Dim:вышел Ink: Ledger:12 с Dim:назад",
                "a null name is an empty one");
        }

        // Section 7.1's table, row by row. Until this commit the item was never given at all, whatever the
        // box said - so every line below went red first with "null".
        private static void StripHandover()
        {
            StripFacts f = Facts();
            TestKit.Eq(OverlayModel.Items(f, StripChecks.AllOff.WithHandover(true)).Count, 0,
                "Off: no item at all - the box clear or no runner's character");

            f.HandoverStep = HandoverStep.NotReady;
            f.HandoverNotReady = "не задан ник бегуна";
            TestKit.Eq(Show(Only(f, OverlayModel.KeyHandover)), "Dim:передача Await:не задан ник бегуна",
                "NotReady says what is missing, in his own words");
            f.HandoverNotReady = "";
            TestKit.Eq(Show(Only(f, OverlayModel.KeyHandover)), "Dim:передача Await:не готова",
                "NotReady with nothing named still says it is not ready");

            f = Facts();
            f.HandoverStep = HandoverStep.Watching;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyHandover)), "Dim:ждёт полную пати", "Watching");

            f.HandoverStep = HandoverStep.RunnerComing;
            f.HandoverSeconds = 42;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyHandover)), "Dim:жду бегуна Ledger:0:42",
                "RunnerComing carries its own clock - the design's own example");

            f.HandoverSeconds = 125;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyHandover)), "Dim:жду бегуна Ledger:2:05", "m:ss past a minute");

            f.HandoverWaitingForGame = true;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyHandover)), "Await:жду окно игры Ledger:2:05",
                "the lines are waiting for the game window: that, and not the step, is what is happening");
            f.HandoverWaitingForGame = false;

            f.HandoverStep = HandoverStep.Inviting;
            f.HandoverSeconds = 3;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyHandover)), "Dim:зову бегуна Ledger:0:03", "Inviting");

            f.HandoverStep = HandoverStep.Promoting;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyHandover)), "Dim:передаю лидерку Ledger:0:03", "Promoting");

            f.HandoverStep = HandoverStep.Announcing;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyHandover)), "Dim:пишу в пати Ledger:0:03", "Announcing");

            f.HandoverStep = HandoverStep.Leaving;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyHandover)), "Dim:выхожу из пати Ledger:0:03", "Leaving");

            f.HandoverStep = HandoverStep.Done;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyHandover)), "Live:передано", "Done, until the next round arms");

            f.HandoverStep = HandoverStep.NextRoundWaiting;
            f.HandoverNextRoundIn = 240;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyHandover)), "Dim:следующий набор через Ledger:4:00",
                "the countdown, in the same whole seconds the rail paints");
            f.HandoverNextRoundIn = 0;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyHandover)), "Dim:следующий набор сейчас", "zero minutes");

            f = Facts();
            f.HandoverStep = HandoverStep.Failed;
            f.HandoverWhy = HandoverWhy.RunnerDidNotJoin;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyHandover)), "Fault:не вышло: бегун не пришёл",
                "Failed: the reason in the closed list's words");
            f.HandoverWhy = HandoverWhy.LeaderNotConfirmed;
            TestKit.Eq(Show(Only(f, OverlayModel.KeyHandover)), "Fault:не вышло: нет подтверждения лидерки",
                "and the one the screenshot is kept for");

            // Every reason has words of its own, and none of them is an enum name: the strip is the only
            // thing he reads while he is in the game.
            foreach (HandoverWhy why in Enum.GetValues(typeof(HandoverWhy)))
            {
                string words = OverlayModel.WhyWords(why);
                TestKit.Ok(words.Length > 0 && words.IndexOf(why.ToString(), StringComparison.Ordinal) < 0,
                           "the words for " + why + " are Russian, not its enum name");
            }
        }

        // The form's filler, without a form: the view the run publishes becomes the facts the strip reads.
        private static void HandoverStepClock()
        {
            DateTime now = new DateTime(2026, 12, 23, 20, 0, 0, DateTimeKind.Utc);
            HandoverView v = new HandoverView();
            TestKit.Eq((int)MainForm.HandoverStepSeconds(v, now), 0,
                "a view with no stamp is 0 seconds, not the age of DateTime's zero");
            v.Since = now.AddSeconds(-42);
            TestKit.Eq((int)MainForm.HandoverStepSeconds(v, now), 42, "the wall clock since the step began");
            v.Waited = 7.5;
            TestKit.Eq((int)MainForm.HandoverStepSeconds(v, now), 7, "the run's own observable count wins");
            v.Waited = 0.0;
            v.Since = now.AddSeconds(30);
            TestKit.Eq((int)MainForm.HandoverStepSeconds(v, now), 0, "a stamp in the future is 0, never negative");
            TestKit.Eq((int)MainForm.HandoverStepSeconds(null, now), 0, "no view at all: 0");
        }

        // ------------------------------------------- the ledger travels (section 8)
        //
        // Every name here is invented. `pay>` and `paid>` were in the tree only as a word in a comment
        // before this commit: the first run of each line below said "nothing was built".

        private static Ledger ThreeOwing()
        {
            DateTime at = new DateTime(2026, 12, 23, 19, 4, 0, DateTimeKind.Utc);
            Ledger l = Ledger.Begin("k7", at);
            l = l.WithInvite("Aurelia_Vex", 4, JoinWay.Engine, at);
            l = l.WithInvite("Brando_Kell", 4, JoinWay.Engine, at);
            l = l.WithInvite("Corwin_Ash", 3, JoinWay.Haggle, at);
            return l;
        }

        private static void LedgerTravels()
        {
            string[] lines = MainForm.LedgerAskLines(ThreeOwing());
            TestKit.Eq(lines.Length, 1, "three buyers fit one line");
            TestKit.Eq(lines[0], "pay> #k7 4: Aurelia_Vex, Brando_Kell  3: Corwin_Ash",
                "the design's own line: the id, then the prices, dearest first");

            TestKit.Eq(MainForm.LedgerAskLines(null).Length, 0, "no ledger: nothing to send");
            Ledger empty = Ledger.Begin("k8", new DateTime(2026, 12, 23, 19, 9, 0, DateTimeKind.Utc));
            TestKit.Eq(MainForm.LedgerAskLines(empty).Length, 0, "an empty ledger: nothing to send");

            // Nobody owes any more: the runner is sent nothing at all.
            Ledger paid = ThreeOwing().WithPayment("Aurelia_Vex", 4).WithPayment("Brando_Kell", 4)
                                      .WithPayment("Corwin_Ash", 3);
            TestKit.Eq(MainForm.LedgerAskLines(paid).Length, 0, "everybody has paid: no line");

            // "If the names do not fit one chat line, send two; each line stands alone."
            DateTime at = new DateTime(2026, 12, 23, 19, 14, 0, DateTimeKind.Utc);
            Ledger many = Ledger.Begin("k9", at);
            for (int i = 0; i < 12; i++) many = many.WithInvite("Buyer_Longish_Name_" + i, 4, JoinWay.Engine, at);
            string[] split = MainForm.LedgerAskLines(many);
            TestKit.Ok(split.Length > 1, "twelve names do not fit one line");
            for (int i = 0; i < split.Length; i++)
            {
                TestKit.Ok(split[i].StartsWith("pay> #k9", StringComparison.Ordinal),
                           "line " + (i + 1) + " stands alone: it carries the prefix and the id");
                TestKit.Ok(split[i].IndexOf("4:", StringComparison.Ordinal) > 0,
                           "line " + (i + 1) + " carries the price as well - a name without one is collected wrong");
                TestKit.Ok(split[i].Length <= MainForm.LedgerLineMax,
                           "line " + (i + 1) + " fits a chat line");
            }
        }

        private static void LedgerRead()
        {
            string id;
            string[] names;
            int[] prices;
            TestKit.Ok(MainForm.LedgerAskParse("pay> #k7 4: Aurelia_Vex, Brando_Kell  3: Corwin_Ash",
                                               out id, out names, out prices), "our own line reads back");
            TestKit.Eq(id, "k7", "the short id, so a late result cannot land on another party");
            TestKit.Eq(string.Join(",", names), "Aurelia_Vex,Brando_Kell,Corwin_Ash", "every name");
            TestKit.Eq(string.Join(",", new string[] { prices[0].ToString(), prices[1].ToString(), prices[2].ToString() }),
                       "4,4,3", "and each at its own price");

            TestKit.Ok(!MainForm.LedgerAskParse("pay> nonsense", out id, out names, out prices), "no id: refused");
            TestKit.Ok(!MainForm.LedgerAskParse("pay> #k7", out id, out names, out prices), "id and nothing else: refused");
            TestKit.Ok(!MainForm.LedgerAskParse("pay> #k7 x: Someone", out id, out names, out prices),
                       "a price that is not a number: refused");
            TestKit.Ok(!MainForm.LedgerAskParse("wts mirror pay> #k7 4: Someone", out id, out names, out prices),
                       "a line that merely contains the word: refused");
            TestKit.Ok(!MainForm.LedgerAskParse(null, out id, out names, out prices), "no line at all: refused");

            // What the recruiter writes is what the runner reads - the one pair that must agree.
            string[] lines = MainForm.LedgerAskLines(ThreeOwing());
            TestKit.Ok(MainForm.LedgerAskParse(lines[0], out id, out names, out prices)
                       && names.Length == 3 && prices[2] == 3, "writer and reader agree");
        }

        private static void LedgerFrom()
        {
            TestKit.Ok(MainForm.LedgerAccepts("Runner_One, Runner_Two", "Runner_Two"), "a listed name is taken");
            TestKit.Ok(MainForm.LedgerAccepts("Runner_One", "runner_one"), "the game's own case does not matter");
            TestKit.Ok(!MainForm.LedgerAccepts("Runner_One", "Stranger_Two"), "anybody else is ignored");
            TestKit.Ok(!MainForm.LedgerAccepts("", "Runner_One"), "an empty list accepts nobody");
            TestKit.Ok(!MainForm.LedgerAccepts(null, "Runner_One"), "no list accepts nobody");
            TestKit.Ok(!MainForm.LedgerAccepts("Runner_One", ""), "and a line from nobody is nobody's");
        }

        private static void PhoneWorthIt()
        {
            TestKit.Ok(MainForm.HandoverTellsPhone(HandoverWhy.RunnerDidNotJoin), "a real failure reaches the phone");
            TestKit.Ok(MainForm.HandoverTellsPhone(HandoverWhy.LeaderNotConfirmed), "and so does an unconfirmed promote");
            TestKit.Ok(!MainForm.HandoverTellsPhone(HandoverWhy.StoppedByOwner), "he pressed Stop: he knows");
            TestKit.Ok(!MainForm.HandoverTellsPhone(HandoverWhy.StoppedByOwnerAfterClick), "the same after the click");
            TestKit.Ok(!MainForm.HandoverTellsPhone(HandoverWhy.Panic), "the panic key: he is at the computer");
            TestKit.Ok(!MainForm.HandoverTellsPhone(HandoverWhy.Closing), "he closed the window himself");
        }

        // ---------------------------------------------------------- wrapping

        private static StripItem Item(string key, int width)
        {
            return new StripItem(key, new[] { new Run(new string('w', width), RunRole.Ink) });
        }

        private static string Lines(List<List<StripItem>> lines)
        {
            var parts = new List<string>();
            foreach (List<StripItem> line in lines)
            {
                var keys = new List<string>();
                foreach (StripItem i in line) keys.Add(i.Key);
                parts.Add(string.Join(",", keys.ToArray()));
            }
            return string.Join(" / ", parts.ToArray());
        }

        private static void WrapItems()
        {
            Func<string, int> len = delegate (string s) { return s.Length; };
            var items = new List<StripItem> { Item("a", 30), Item("b", 30), Item("c", 30), Item("d", 10) };

            TestKit.Eq(Lines(OverlayModel.Wrap(items, len, 70, 10)), "a,b / c,d", "two fit with a gap, the third wraps");
            TestKit.Eq(Lines(OverlayModel.Wrap(items, len, 69, 10)), "a / b / c,d", "one short of the gap: wraps");
            TestKit.Eq(Lines(OverlayModel.Wrap(items, len, 1000, 10)), "a,b,c,d", "wide enough: one line");

            var wide = new List<StripItem> { Item("a", 10), Item("huge", 200), Item("b", 10) };
            TestKit.Eq(Lines(OverlayModel.Wrap(wide, len, 50, 5)), "a / huge / b", "too wide: alone on its line");
            var wideFirst = new List<StripItem> { Item("huge", 200), Item("b", 10) };
            TestKit.Eq(Lines(OverlayModel.Wrap(wideFirst, len, 50, 5)), "huge / b", "too wide first: still alone");

            TestKit.Eq(OverlayModel.Wrap(new List<StripItem>(), len, 50, 5).Count, 0, "no items: no lines");

            var two = new StripItem("two", new[] { new Run("ab", RunRole.Dim), new Run("cd", RunRole.Ledger) });
            TestKit.Eq(two.Text, "ab cd", "an item is measured as its runs with one space between");
            var measured = new List<string>();
            OverlayModel.Wrap(new List<StripItem> { two }, delegate (string s) { measured.Add(s); return 1; }, 50, 5);
            TestKit.Eq(TestKit.Join(measured), "ab cd", "wrap measures the item's text");

            var runs = new[] { new Run("x", RunRole.Dim) };
            var held = new StripItem("k", runs);
            runs[0] = new Run("changed", RunRole.Fault);
            TestKit.Eq(held.Runs[0].Text, "x", "an item keeps its own copy of the runs");
        }

        // ---------------------------------------------------------- whispers counter

        private static void WhispersInWindow()
        {
            DateTime now = T0;
            TimeSpan five = TimeSpan.FromMinutes(5);
            bool any;
            TimeSpan ago;

            FeedLine[] snap =
            {
                At(FeedChannel.WhisperIn, now - five - TimeSpan.FromSeconds(1)),   // just outside
                At(FeedChannel.WhisperIn, now - five),                             // on the far edge
                At(FeedChannel.WhisperOut, now - TimeSpan.FromSeconds(10)),        // mine, not counted
                At(FeedChannel.Trade, now - TimeSpan.FromSeconds(5)),              // not a whisper
                At(FeedChannel.WhisperIn, now - TimeSpan.FromSeconds(40)),
                At(FeedChannel.WhisperIn, now),                                    // on the near edge
                At(FeedChannel.WhisperIn, now + TimeSpan.FromSeconds(1)),          // from the future
            };
            TestKit.Eq(OverlayModel.WhispersIn(snap, now, five, out any, out ago), 3, "both edges in, the rest out");
            TestKit.Ok(any, "there was a whisper");
            TestKit.Eq(ago, TimeSpan.Zero, "the last one is the one at now, not the future one");

            FeedLine[] old =
            {
                At(FeedChannel.WhisperIn, now - TimeSpan.FromMinutes(20)),
                At(FeedChannel.WhisperIn, now - TimeSpan.FromMinutes(9)),
                At(FeedChannel.WhisperIn, now - TimeSpan.FromMinutes(30)),
            };
            TestKit.Eq(OverlayModel.WhispersIn(old, now, five, out any, out ago), 0, "all old: none in the window");
            TestKit.Ok(any, "old whispers still count as the last one");
            TestKit.Eq(ago, TimeSpan.FromMinutes(9), "the newest wins, whatever its place in the snapshot");

            FeedLine[] noWhisper = { At(FeedChannel.Trade, now), At(FeedChannel.WhisperOut, now) };
            TestKit.Eq(OverlayModel.WhispersIn(noWhisper, now, five, out any, out ago), 0, "no whisper to me: zero");
            TestKit.Ok(!any, "no whisper to me: none");
            TestKit.Eq(ago, TimeSpan.Zero, "no whisper to me: no age");

            TestKit.Eq(OverlayModel.WhispersIn(null, now, five, out any, out ago), 0, "no snapshot: zero");
            TestKit.Ok(!any, "no snapshot: none");
            TestKit.Eq(OverlayModel.WhispersIn(new FeedLine[] { null, At(FeedChannel.WhisperIn, now) }, now, five,
                out any, out ago), 1, "a null slot is skipped");
        }
    }
}
