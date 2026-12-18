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
            List<InviteAction> acts = Say(e, "@From Shama__: го");
            TestKit.Eq(acts.Count, 1, "a buy whisper produces exactly one action");
            TestKit.Eq(acts[0].Kind, ActionKind.Invite, "and that action is an invite");
            TestKit.Eq(acts[0].Name, "Shama__", "the name comes from the log, never retyped");
            TestKit.Eq(acts[0].Text, "/invite Shama__", "the chat line is built directly");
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
            Say(e, "@From Shama__: го");
            Say(e, ": Shama__ has joined the area.");
            TestKit.Eq(e.Arrived, 1, "an invited player arriving is counted");
            TestKit.Eq(e.InvitesSent, 1, "the invite counter is untouched by an arrival");

            Say(e, ": Shama__ has joined the area.");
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
            List<InviteAction> acts = Say(e, "@From Zonnicc: 44 уровнем можно идти?");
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
            Say(e, "@From Zonnicc: 44 уровнем можно идти?");
            List<InviteAction> again = Say(e, "@From Zonnicc: на 21 лвл можно?");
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

        private static void SilentLabelsAndIgnoreList()
        {
            InviteConfig cfg = Cfg();
            cfg.Ignore.Add("Troll");
            InviteEngine e = New(cfg);
            TestKit.Eq(Say(e, "@From lowuszka: спс").Count, 0, "thanks produces nothing");
            TestKit.Eq(Say(e, "@From K: за 2 дивана возьмешь?").Count, 0, "haggling produces nothing");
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
                    string cand = Path.Combine(d.FullName, "samples\\seller-hansken.txt");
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
                TestKit.Skip("replay samples/seller-hansken.txt", "fixture absent (samples/ is git-ignored)");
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
    }
}
