using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PoeChatMacro
{
    // The invite engine: the slot cap, the queue, the re-invite cap and the
    // answer rules. Every rule here was decided from the measured sample, so
    // each test names the rule it protects rather than the method it calls.
    internal static class EngineTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 12, 18, 13, 0, 0);

        public static void RunAll()
        {
            TestKit.Suite("Engine");

            OneBuyOneInvite();
            RepeatsDoNotEatSlots();
            CapCountsInvitesAndStopsCycle();
            QueueAndNewRound();
            ArrivalsGateNothing();
            RunStartDoesNotResetTheCounter();
            QuestionsAreAnsweredNeverInvited();
            AnswerLanguageAndTopicMemory();
            AnswersPerMinute();
            SilentLabelsAndIgnoreList();
            ReinviteTwiceInARow();
            ReplayFixture();
            HandInvitesLikeABuy();
            HandNeedsAName();
            HandIgnoreListWins();
            HandAfterAutoInvite();
            HandReinviteCap();
            HandPartyFullBySlots();
            HandPartyFullByGame();
            HandMatchesWhisperInvites();
            HandLeavesNoContext();
            HandCountsOnlyInvites();
            HandTextForEveryOutcome();
            TheGiveBackDoesNotRebaseTheRound();
        }

        // What the handover's give-up before the click asks of the engine, and what it must not ask. The
        // party is still full and it is the SAME round: it began when he pressed Start, it filled once, and
        // the fill was announced with the span he read. Asking NewRound for the one thing the give-back
        // needs - the panel reading forgotten, so SeeParty's StopCycle and ResumeCycle fire again (B1) -
        // rebased everything else with it: the next readable frame re-announced the fill with a span
        // measured from the give-up, and the run clock jumped back to 0:00 mid-round.
        private static void TheGiveBackDoesNotRebaseTheRound()
        {
            TestKit.Suite("Engine: передача вернула круг - круг не начинается заново");

            InviteConfig cfg = Cfg();
            cfg.Slots = 4;
            cfg.OnlyGameFull = false;
            // The refill is a setting and it is off by default (InviteConfig.ResumeOnLeave). Without it no
            // short count re-opens anything and the leaver below would prove nothing about the give-back,
            // which is what this test is for: the latch (WasFull), not the switch.
            cfg.ResumeOnLeave = true;
            InviteEngine e = New(cfg);

            DateTime t0 = T0;
            e.NewRound(t0);
            // The fourth invite is the one that spends the last slot, so the engine announces the fill
            // there (InviteEngine.SendInvite -> StopClock), not on the frame that confirms it. Counted
            // across both, because what this round promises is ONE announcement, wherever it falls.
            int filled = 0;
            for (int i = 0; i < 4; i++)
                filled += Count(e.Feed(Line("@From Nick" + i + ": +"), t0.AddSeconds(5)),
                                ActionKind.PartyFilled);

            // the panel agrees: full, announced, the clock stopped at the real five seconds
            List<InviteAction> full = e.SeeParty(4, t0.AddSeconds(5), true);
            TestKit.Eq(Count(full, ActionKind.StopCycle), 1, "полная пати остановила круг рекламы");
            TestKit.Eq(filled + Count(full, ActionKind.PartyFilled), 1, "и объявила сбор - один раз");
            TestKit.Eq((int)Math.Round(e.FillSeconds), 5, "за пять секунд");
            double frozen = e.Elapsed(t0.AddSeconds(5));

            // ... and ninety seconds later the handover gives the round back, with the party STILL full
            DateTime gave = t0.AddSeconds(95);
            e.ForgetPartyReading();

            TestKit.Eq((int)Math.Round(e.FillSeconds), 5, "сбор как был пять секунд - так и остался");
            TestKit.Eq((int)Math.Round(e.Elapsed(gave)), (int)Math.Round(frozen),
                       "часы круга стоят там, где встали, а не на нуле");
            TestKit.Ok(e.InvitesSent >= cfg.Slots,
                       "счётчик инвайтов не обнулён: шестого звать некуда, пати всё ещё полная");

            // the very thing the give-back needs: the next reading is believed again
            List<InviteAction> again = e.SeeParty(4, gave.AddSeconds(2), true);
            TestKit.Eq(Count(again, ActionKind.StopCycle), 1, "следующее чтение снова останавливает рекламу");
            TestKit.Eq(Count(again, ActionKind.PartyFilled), 0,
                       "но сбор второй раз не объявляется - «Пати собрана за 0:02» ему не придёт");
            TestKit.Eq((int)Math.Round(e.FillSeconds), 5, "и число в объявлении не переписано");

            // and a buyer leaving re-opens the round, which PartyFull/WasFull left latched would swallow
            List<InviteAction> shortAgain = e.SeeParty(3, gave.AddSeconds(30), true);
            TestKit.Eq(Count(shortAgain, ActionKind.ResumeCycle), 1, "ушедший покупатель открывает круг заново");
            TestKit.Eq(e.InvitesSent, 3, "и бюджет инвайтов идёт за правдой экрана");
        }

        // --- harness -------------------------------------------------------

        private static InviteConfig Cfg()
        {
            return new InviteConfig();
        }

        private static InviteEngine New(InviteConfig cfg)
        {
            return new InviteEngine(cfg, Classifier.ByWords);
        }

        // A real log line, parsed by the shipped parser, so the tests exercise
        // the same path the watcher will.
        private static ChatLine Line(string body)
        {
            return ChatLog.Parse("2026/12/18 13:00:00 1 x [INFO Client 1] " + body);
        }

        private static List<InviteAction> Say(InviteEngine e, string body)
        {
            return e.Feed(Line(body), T0);
        }

        private static List<InviteAction> SayAt(InviteEngine e, string body, DateTime now)
        {
            return e.Feed(Line(body), now);
        }

        private static int Count(List<InviteAction> acts, ActionKind kind)
        {
            int n = 0;
            for (int i = 0; i < acts.Count; i++) if (acts[i].Kind == kind) n++;
            return n;
        }

        // --- tests ---------------------------------------------------------

        private static void OneBuyOneInvite()
        {
            InviteEngine e = New(Cfg());
            List<InviteAction> acts = Say(e, "@From Taleron: го");
            TestKit.Eq(acts.Count, 1, "a buy whisper produces exactly one action");
            TestKit.Eq(acts[0].Kind, ActionKind.Invite, "and that action is an invite");
            TestKit.Eq(acts[0].Name, "Taleron", "the name comes from the log, never retyped");
            TestKit.Eq(acts[0].Text, "/invite Taleron", "the chat line is built directly");
            TestKit.Eq(e.InvitesSent, 1, "one invite counted");
        }

        // Review Focus 4.
        private static void RepeatsDoNotEatSlots()
        {
            InviteConfig cfg = Cfg();
            InviteEngine e = New(cfg);
            int invites = 0;
            for (int i = 0; i < 20; i++)
                invites += Count(Say(e, "@From Spammer: +"), ActionKind.Invite);
            TestKit.Eq(invites, 1, "twenty '+' from one person emit one invite");
            TestKit.Eq(e.InvitesSent, 1, "and consume one slot, not twenty");
            TestKit.Eq(e.Queue.Count, 0, "the repeats never enter the queue");

            // The other four slots are still there for real buyers.
            for (int i = 0; i < 4; i++) Say(e, "@From Buyer" + i + ": инв");
            TestKit.Eq(e.InvitesSent, 5, "four more buyers still fit");
        }

        private static void CapCountsInvitesAndStopsCycle()
        {
            InviteConfig cfg = Cfg();
            InviteEngine e = New(cfg);
            List<InviteAction> last = null;
            for (int i = 0; i < 5; i++) last = Say(e, "@From Nick" + i + ": +");
            TestKit.Eq(e.InvitesSent, 5, "five different names fill the five slots");
            TestKit.Eq(Count(last, ActionKind.Invite), 1, "the fifth batch still invites");
            TestKit.Eq(Count(last, ActionKind.StopCycle), 1, "and the fifth invite stops the cycle");

            List<InviteAction> sixth = Say(e, "@From Sixth: +");
            TestKit.Eq(Count(sixth, ActionKind.Invite), 0, "a sixth name is not invited");
            TestKit.Eq(e.Queue.Count, 1, "it is queued");
            TestKit.Eq(e.InvitesSent, 5, "and the counter stays at the cap");
        }

        // "Waiting for a slot" is a record, not a plan. Whoever wrote while
        // the party was full is written down and never invited behind his
        // back - the next round is for whoever is asking NOW, and he decides
        // himself whether to go back to anybody on that list.
        private static void QueueAndNewRound()
        {
            InviteEngine e = New(Cfg());
            for (int i = 0; i < 7; i++) Say(e, "@From Nick" + i + ": +");
            TestKit.Eq(e.InvitesSent, 5, "five invited");
            TestKit.Eq(e.Queue.Count, 2, "two written down");

            e.NewRound();
            TestKit.Eq(e.InvitesSent, 0, "NewRound clears the invite counter");
            TestKit.Eq(e.Queue.Count, 2, "the names stay on the list");

            List<InviteAction> drained = e.Drain(T0);
            TestKit.Eq(Count(drained, ActionKind.Invite), 0, "and nobody is invited from it");
            TestKit.Eq(e.InvitesSent, 0, "so the new round starts empty");

            // The first person to write in the new round is invited normally,
            // and somebody already on the list is invited if he asks again.
            TestKit.Eq(Count(Say(e, "@From Fresh: +"), ActionKind.Invite), 1,
                "a new request is invited as usual");
            TestKit.Eq(Count(Say(e, "@From Nick5: +"), ActionKind.Invite), 1,
                "and so is somebody from the list who asks again");
            TestKit.Eq(e.Queue.Count, 1, "who then comes off the list");

            // The list does not grow without end.
            InviteEngine big = New(Cfg());
            for (int i = 0; i < InviteEngine.QueueCap + 20; i++)
                Say(big, "@From Guy" + i + ": +");
            TestKit.Eq(big.Queue.Count, InviteEngine.QueueCap, "the list is capped");
            TestKit.Eq(big.Queue[big.Queue.Count - 1], "Guy" + (InviteEngine.QueueCap + 19),
                "and keeps the most recent");

            // He can wipe it himself.
            e.ClearQueue();
            TestKit.Eq(e.Queue.Count, 0, "and he can clear it");
        }

        private static void ArrivalsGateNothing()
        {
            InviteEngine e = New(Cfg());
            Say(e, "@From Taleron: го");
            Say(e, ": Taleron has joined the area.");
            TestKit.Eq(e.Arrived, 1, "an invited player arriving is counted");
            TestKit.Eq(e.InvitesSent, 1, "the invite counter is untouched by an arrival");

            Say(e, ": Taleron has joined the area.");
            TestKit.Eq(e.Arrived, 1, "the duplicate join line in the sample counts once");

            Say(e, ": Прохожий has joined the area.");
            TestKit.Eq(e.Arrived, 1, "a passer-by we never invited is not counted");
        }

        // The plan's correction: RunStart fires on town and hideout loads too.
        private static void RunStartDoesNotResetTheCounter()
        {
            InviteEngine e = New(Cfg());
            for (int i = 0; i < 5; i++) Say(e, "@From Nick" + i + ": +");
            Say(e, ": Nick0 has joined the area.");
            Say(e, "Generating level 80 area \"G2_13\" with seed 1");
            TestKit.Eq(e.InvitesSent, 5, "a zone load does not reset the invite counter");
            TestKit.Eq(e.Arrived, 0, "it does clear the arrival tally");
            TestKit.Eq(Count(Say(e, "@From Sixth: +"), ActionKind.Invite), 0,
                "so no sixth invite escapes mid-run");
        }

        private static void QuestionsAreAnsweredNeverInvited()
        {
            InviteConfig cfg = Cfg();
            InviteEngine e = New(cfg);
            List<InviteAction> acts = Say(e, "@From Quibbly: 44 уровнем можно идти?");
            TestKit.Eq(acts.Count, 1, "a question produces one action");
            TestKit.Eq(acts[0].Kind, ActionKind.Say, "which is an answer, not an invite");
            TestKit.Eq(acts[0].Text, cfg.Answer("level", true), "the owner's own level answer");
            TestKit.Eq(e.InvitesSent, 0, "a question spends no invite");

            // TopicId.Other says nothing and asks the owner.
            List<InviteAction> other = Say(e, "@From X: а ты не возьмешь меня за ?");
            TestKit.Eq(other.Count, 1, "an unknown topic produces one action");
            TestKit.Eq(other[0].Kind, ActionKind.NeedsAnswer, "and it is a question for the owner");
            TestKit.Eq(e.Pending.Count, 1, "the raw whisper is listed for him");
            TestKit.Eq(Count(other, ActionKind.Say), 0, "nothing is said to an unknown topic");
        }

        private static void AnswerLanguageAndTopicMemory()
        {
            InviteConfig cfg = Cfg();
            InviteEngine e = New(cfg);
            Say(e, "@From Quibbly: 44 уровнем можно идти?");
            List<InviteAction> again = Say(e, "@From Quibbly: на 21 лвл можно?");
            TestKit.Eq(again.Count, 0, "the same topic is answered to the same person only once");

            List<InviteAction> en = Say(e, "@From Trevor: can i come at level 44?");
            TestKit.Eq(en.Count, 1, "a question from somebody else is answered");
            TestKit.Eq(en[0].Text, cfg.Answer("level", false),
                "a message with no Cyrillic gets the English answer");
        }

        private static void AnswersPerMinute()
        {
            InviteConfig cfg = Cfg();
            InviteEngine e = New(cfg);
            int said = 0;
            int asked = 0;
            for (int i = 0; i < 5; i++)
            {
                List<InviteAction> acts = SayAt(e, "@From Asker" + i + ": 44 уровнем можно идти?",
                    T0.AddSeconds(i * 5));
                said += Count(acts, ActionKind.Say);
                asked += Count(acts, ActionKind.NeedsAnswer);
            }
            TestKit.Eq(said, 3, "at most three answers go out in one minute");
            TestKit.Eq(asked, 2, "the rest are handed to the owner");

            // A minute later the budget is back.
            List<InviteAction> later = SayAt(e, "@From Asker9: 44 уровнем можно идти?",
                T0.AddSeconds(120));
            TestKit.Eq(Count(later, ActionKind.Say), 1, "the limit is a rolling minute, not a total");
        }

        // Everything that leaves the program: a chat line, an invite, a stop. A Note is
        // none of those - it only reaches the journal.
        private static int Typed(List<InviteAction> acts)
        {
            int n = 0;
            for (int i = 0; acts != null && i < acts.Count; i++)
                if (acts[i].Kind != ActionKind.Note) n++;
            return n;
        }

        private static void SilentLabelsAndIgnoreList()
        {
            InviteConfig cfg = Cfg();
            cfg.Ignore.Add("Troll");
            // A haggle is only silence when the rule of design section 6 does not take the
            // haggler: "за 2 дивана" is one under the asking three, which is inside the
            // allowed discount, so before the wait is up it is a 25% roll - and a roll is
            // not something a test about SILENT LABELS may depend on. Nought per cent is
            // "never on a roll", which is the behaviour this test has always pinned; what
            // the rule does when it DOES take somebody is HaggleWiringTests' subject.
            cfg.HaggleChancePercent = 0;
            InviteEngine e = New(cfg);
            TestKit.Eq(Say(e, "@From vendrika: спс").Count, 0, "thanks produces nothing");
            // A refused haggler is SILENT in the chat but no longer silent in the journal:
            // the one action is a Note, which types nothing and clicks nothing. Counting
            // actions here would pin "says nothing to anybody", which was never the claim.
            List<InviteAction> haggled = Say(e, "@From K: за 2 дивана возьмешь?");
            TestKit.Eq(Typed(haggled), 0, "haggling the rule does not take types nothing");
            TestKit.Eq(haggled.Count, 1, "but it is written down, so the roll can be seen working");
            TestKit.Eq(Say(e, "@From Rude: иди спать сучара").Count, 0, "junk produces nothing");
            TestKit.Eq(Say(e, "@From Troll: +").Count, 0, "the ignore list wins over a buy signal");
            TestKit.Eq(Say(e, "@From troll: 44 уровнем можно идти?").Count, 0,
                "and over a question, whatever the case of the name");
            TestKit.Eq(e.InvitesSent, 0, "none of them spent a slot");
        }

        private static void ReinviteTwiceInARow()
        {
            InviteEngine e = New(Cfg());
            Say(e, "@From Flake: +");
            Say(e, ": Flake has left the area.");
            Say(e, "@From Flake: +");
            TestKit.Eq(e.InvitesSent, 2, "a player who left may be invited again");

            Say(e, ": Flake has left the area.");
            List<InviteAction> third = Say(e, "@From Flake: +");
            TestKit.Eq(Count(third, ActionKind.Invite), 0, "but not a third time in a row");
            TestKit.Eq(Count(third, ActionKind.NeedsAnswer), 1, "he is parked for the owner");
            TestKit.Eq(e.InvitesSent, 2, "and no slot is spent on him");
        }

        // samples/ is git-ignored: skip, never fail, when the fixture is absent.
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
            string path = FindFixture();
            if (path == null)
            {
                TestKit.Skip("replay samples/seller-session.txt", "fixture absent (samples/ is git-ignored)");
                return;
            }

            InviteConfig cfg = Cfg();
            InviteEngine e = New(cfg);
            int worst = 0;
            int invites = 0;
            int says = 0;
            DateTime now = T0;
            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                now = now.AddSeconds(1);
                List<InviteAction> acts = e.Feed(ChatLog.Parse(line), now);
                invites += Count(acts, ActionKind.Invite);
                says += Count(acts, ActionKind.Say);
                if (e.InvitesSent > worst) worst = e.InvitesSent;
            }
            TestKit.Ok(worst <= cfg.Slots, "replaying the real log never exceeds "
                + cfg.Slots + " invites in a round (peak " + worst + ")");
            TestKit.Ok(invites <= cfg.Slots, "and emits no more invite actions than slots ("
                + invites + ")");
            TestKit.Ok(says >= 0, "answers emitted while replaying: " + says);
        }

        // --- the owner's own [+] click --------------------------------------

        private static InviteEngine.HandOutcome Hand(InviteEngine e, string name, List<InviteAction> acts)
        {
            return e.InviteByHand(name, T0, acts);
        }

        // Kind and text of every action, in order: what the form would apply.
        private static string Shape(List<InviteAction> acts)
        {
            List<string> xs = new List<string>();
            for (int i = 0; i < acts.Count; i++) xs.Add(acts[i].Kind + ":" + acts[i].Text);
            return TestKit.Join(xs);
        }

        private static string Context(InviteEngine e, string name)
        {
            return string.Join("|", e.ContextFor(name, T0));
        }

        private static void HandInvitesLikeABuy()
        {
            InviteEngine e = New(Cfg());
            List<InviteAction> acts = new List<InviteAction>();
            TestKit.Eq(Hand(e, "Buyer_One", acts), InviteEngine.HandOutcome.Invited, "a hand invite on an empty party invites");
            TestKit.Eq(Shape(acts), "Invite:/invite Buyer_One", "with exactly one invite line");
            TestKit.Eq(e.InvitesSent, 1, "and spends one slot");
            TestKit.Eq(e.Queue.Count, 0, "nothing is written to the queue");
            TestKit.Eq(e.Pending.Count, 0, "nothing is handed back as a question");
        }

        private static void HandNeedsAName()
        {
            InviteEngine e = New(Cfg());
            string[] blanks = new string[] { null, "", "   " };
            for (int i = 0; i < blanks.Length; i++)
            {
                List<InviteAction> acts = new List<InviteAction>();
                TestKit.Eq(Hand(e, blanks[i], acts), InviteEngine.HandOutcome.NoName,
                    "a blank name is refused (case " + i + ")");
                TestKit.Eq(acts.Count, 0, "and does nothing (case " + i + ")");
            }
            TestKit.Eq(e.InvitesSent, 0, "no slot is spent on a blank name");
        }

        private static void HandIgnoreListWins()
        {
            InviteConfig cfg = Cfg();
            cfg.Ignore.Add("Troll_One");
            InviteEngine e = New(cfg);
            List<InviteAction> acts = new List<InviteAction>();
            TestKit.Eq(Hand(e, "troll_one", acts), InviteEngine.HandOutcome.Ignored,
                "the ignore list wins over a click too, whatever the case");
            TestKit.Eq(acts.Count, 0, "and the click does nothing");
            TestKit.Eq(e.InvitesSent, 0, "and spends no slot");
        }

        private static void HandAfterAutoInvite()
        {
            InviteEngine e = New(Cfg());
            Say(e, "@From Buyer_One: +");
            List<InviteAction> acts = new List<InviteAction>();
            TestKit.Eq(Hand(e, "buyer_one", acts), InviteEngine.HandOutcome.AlreadyInvited,
                "a click on somebody the whisper already invited is a no");
            TestKit.Eq(acts.Count, 0, "with no second invite line");
            TestKit.Eq(e.InvitesSent, 1, "and no second slot");

            List<InviteAction> again = new List<InviteAction>();
            Hand(e, "Buyer_Two", again);
            TestKit.Eq(Hand(e, "Buyer_Two", again), InviteEngine.HandOutcome.AlreadyInvited,
                "a second click on the same name is a no as well");
            TestKit.Eq(e.InvitesSent, 2, "so two clicks spend one slot");
        }

        // The pattern of ReinviteTwiceInARow, by hand and mixed with whispers.
        private static void HandReinviteCap()
        {
            InviteEngine e = New(Cfg());
            List<InviteAction> acts = new List<InviteAction>();
            Hand(e, "Flake_One", acts);
            Say(e, ": Flake_One has left the area.");
            TestKit.Eq(Hand(e, "Flake_One", acts), InviteEngine.HandOutcome.Invited, "a player who left may be clicked again");
            Say(e, ": Flake_One has left the area.");
            List<InviteAction> third = new List<InviteAction>();
            TestKit.Eq(Hand(e, "Flake_One", third), InviteEngine.HandOutcome.ReinviteCap, "but not a third time in a row");
            TestKit.Eq(third.Count, 0, "with no action at all - no question for the owner");
            TestKit.Eq(e.Pending.Count, 0, "and nothing parked in Pending");
            TestKit.Eq(e.InvitesSent, 2, "and no slot spent");

            // The streak is one streak whoever started it.
            InviteEngine m = New(Cfg());
            Say(m, "@From Flake_Two: +");
            Say(m, ": Flake_Two has left the area.");
            Say(m, "@From Flake_Two: +");
            Say(m, ": Flake_Two has left the area.");
            TestKit.Eq(Hand(m, "Flake_Two", new List<InviteAction>()), InviteEngine.HandOutcome.ReinviteCap,
                "two whisper invites in a row cap the click too");

            // Gate order, as in OnWhisper: already invited before the cap,
            // the cap before a full party.
            // The streak belongs to the last name invited, so the others go first.
            InviteEngine o = New(Cfg());
            for (int i = 0; i < 3; i++) Say(o, "@From Buyer" + i + ": +");
            Hand(o, "Flake_Three", new List<InviteAction>());
            Say(o, ": Flake_Three has left the area.");
            Hand(o, "Flake_Three", new List<InviteAction>());
            TestKit.Eq(o.InvitesSent, 5, "the fixture: the party is at the cap");
            TestKit.Eq(Hand(o, "Flake_Three", new List<InviteAction>()), InviteEngine.HandOutcome.AlreadyInvited,
                "still in the party after two invites reads as already invited, not capped");
            Say(o, ": Flake_Three has left the area.");
            TestKit.Eq(Hand(o, "Flake_Three", new List<InviteAction>()), InviteEngine.HandOutcome.ReinviteCap,
                "and the cap is reported before the full party");
        }

        // Nobody ever invites from the queue (DrainInto is empty on purpose),
        // so writing a clicked name there would only make him look handled.
        private static void HandPartyFullBySlots()
        {
            InviteEngine e = New(Cfg());
            for (int i = 0; i < 5; i++) Say(e, "@From Buyer" + i + ": +");
            List<InviteAction> acts = new List<InviteAction>();
            TestKit.Eq(Hand(e, "Buyer_Six", acts), InviteEngine.HandOutcome.PartyFull, "a click past the slot cap is refused");
            TestKit.Eq(acts.Count, 0, "with no action");
            TestKit.Eq(e.Queue.Count, 0, "and the name is not queued");
            TestKit.Eq(e.InvitesSent, 5, "and the counter stays at the cap");
            TestKit.Eq(Hand(e, "buyer0", new List<InviteAction>()), InviteEngine.HandOutcome.AlreadyInvited,
                "somebody already in the full party reads as already invited");
        }

        private static void HandPartyFullByGame()
        {
            ChatLine full = new ChatLine();
            full.Kind = ChatKind.PartyFull;
            full.Name = "";
            full.Text = "";

            InviteConfig only = Cfg();
            only.OnlyGameFull = true;
            InviteEngine g = New(only);
            List<InviteAction> acts = new List<InviteAction>();
            int invited = 0;
            for (int i = 0; i < 7; i++)
                if (Hand(g, "Buyer" + i, acts) == InviteEngine.HandOutcome.Invited) invited++;
            TestKit.Eq(invited, 7, "with only the game judging, clicks go past the slot count");
            TestKit.Eq(Count(acts, ActionKind.StopCycle), 0, "and none of them stops the cycle");

            g.Feed(full, T0);
            List<InviteAction> after = new List<InviteAction>();
            TestKit.Eq(Hand(g, "Buyer_Late", after), InviteEngine.HandOutcome.PartyFull, "the game's refusal stops the clicks");
            TestKit.Eq(after.Count, 0, "with no action");

            // With the slot count on, the game's word still counts first.
            InviteEngine s = New(Cfg());
            Hand(s, "Buyer_One", new List<InviteAction>());
            s.Feed(full, T0);
            TestKit.Eq(Hand(s, "Buyer_Two", new List<InviteAction>()), InviteEngine.HandOutcome.PartyFull,
                "a game-full party refuses a click below the slot count");
            TestKit.Eq(s.Queue.Count, 0, "without queueing him");
        }

        // The Nth click must do exactly what the Nth '+' does - the fifth one
        // included, which also says the party filled and stops the cycle.
        private static void HandMatchesWhisperInvites()
        {
            for (int n = 1; n <= 5; n++)
            {
                InviteEngine w = New(Cfg());
                InviteEngine h = New(Cfg());
                w.NewRound(T0);
                h.NewRound(T0);
                List<InviteAction> byWhisper = null;
                List<InviteAction> byHand = null;
                for (int i = 1; i <= n; i++)
                {
                    byWhisper = SayAt(w, "@From Buyer" + i + ": +", T0.AddSeconds(i));
                    byHand = new List<InviteAction>();
                    h.InviteByHand("Buyer" + i, T0.AddSeconds(i), byHand);
                }
                TestKit.Eq(Shape(byHand), Shape(byWhisper), "click " + n + " acts like whisper " + n);
                TestKit.Eq(h.PartyFull, w.PartyFull, "and leaves the same party-full flag (" + n + ")");
            }
        }

        // The whole point: a click is not a whisper. The old phone path fed a
        // fake "+" that stayed in the name's context and went to the model
        // with his next real whisper.
        private static void HandLeavesNoContext()
        {
            InviteEngine e = New(Cfg());
            for (int i = 0; i < 5; i++) Say(e, "@From Buyer" + i + ": +");
            Say(e, "@From Buyer_Six: спс");
            string before = Context(e, "Buyer_Six");
            TestKit.Eq(before, "спс", "the fixture: one real word in his context");

            TestKit.Eq(Hand(e, "Buyer_Six", new List<InviteAction>()), InviteEngine.HandOutcome.PartyFull, "refused");
            TestKit.Eq(Context(e, "Buyer_Six"), before, "a refused click adds nothing to his context");

            // The whisper path, for contrast: the same refusal remembers the '+'.
            Say(e, "@From Buyer_Six: +");
            TestKit.Eq(Context(e, "Buyer_Six"), "спс|+", "while a refused whisper is remembered");

            // Already invited and capped: no context either.
            InviteEngine c = New(Cfg());
            Say(c, "@From Buyer_One: +");
            Hand(c, "Buyer_One", new List<InviteAction>());
            TestKit.Eq(c.ContextSize("Buyer_One", T0), 0, "an already-invited click adds no context");

            InviteEngine r = New(Cfg());
            Hand(r, "Flake_One", new List<InviteAction>());
            Say(r, ": Flake_One has left the area.");
            Hand(r, "Flake_One", new List<InviteAction>());
            Say(r, ": Flake_One has left the area.");
            Hand(r, "Flake_One", new List<InviteAction>());
            TestKit.Eq(r.ContextSize("Flake_One", T0), 0, "nor does a capped one");
            TestKit.Eq(r.Pending.Count, 0, "nor a Pending entry");
        }

        private static void HandCountsOnlyInvites()
        {
            InviteConfig cfg = Cfg();
            cfg.Ignore.Add("Troll_One");
            InviteEngine e = New(cfg);
            List<InviteAction> acts = new List<InviteAction>();
            InviteEngine.HandOutcome[] got = new InviteEngine.HandOutcome[]
            {
                Hand(e, "Buyer_One", acts),
                Hand(e, "Buyer_One", acts),
                Hand(e, "Troll_One", acts),
                Hand(e, " ", acts),
                Hand(e, "Buyer_Two", acts)
            };
            int invited = 0;
            for (int i = 0; i < got.Length; i++) if (got[i] == InviteEngine.HandOutcome.Invited) invited++;
            TestKit.Eq(invited, 2, "two of five clicks invited");
            TestKit.Eq(e.InvitesSent, 2, "and only those two moved the counter");
            TestKit.Eq(Count(acts, ActionKind.Invite), 2, "and only those two produced invite lines");
        }

        private static void HandTextForEveryOutcome()
        {
            TestKit.Eq(InviteEngine.HandText(InviteEngine.HandOutcome.Invited, 3, 5), "позван 3/5", "Invited");
            TestKit.Eq(InviteEngine.HandText(InviteEngine.HandOutcome.Queued, 3, 5), "в очереди", "Queued");
            TestKit.Eq(InviteEngine.HandText(InviteEngine.HandOutcome.PartyFull, 5, 5), "пати полная", "PartyFull");
            TestKit.Eq(InviteEngine.HandText(InviteEngine.HandOutcome.AlreadyInvited, 1, 5), "уже позван", "AlreadyInvited");
            TestKit.Eq(InviteEngine.HandText(InviteEngine.HandOutcome.ReinviteCap, 2, 5), "лимит повторов", "ReinviteCap");
            TestKit.Eq(InviteEngine.HandText(InviteEngine.HandOutcome.Ignored, 0, 5), "в игноре", "Ignored");
            TestKit.Eq(InviteEngine.HandText(InviteEngine.HandOutcome.NoName, 0, 5), "нет ника", "NoName");
        }
    }
}
