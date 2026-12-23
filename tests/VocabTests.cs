using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // The vocabulary as data, and the per-person context window.
    internal static class VocabTests
    {
        public static void RunAll()
        {
            Repair();
            CustomTopics();
            CustomWords();
            Context();
            Prompt();
            Editor();
            MissingShippedWords();
            EditorOffersTheNewWords();
            ContextLifetime();
            DeletedTopicsStayDeleted();
            CopySurvivesARawVocabulary();
            PartyFullStops();
            FillTimer();
            RunClock();
            OnlyGameFullStops();
            PartyFilledIsAnnounced();
            ArrivalsFillTheParty();
            ARealEveningFromTheLog();
            TheScreenDecides();
            TheScreenOutranksArrivals();
            TheScreenGoingQuietHandsTheJobBack();
            PartyTextIsTheScreen();
        }

        private static Vocabulary Fresh()
        {
            return Vocabulary.Default().Copy();
        }

        // ---- a vocabulary that arrived from a file is not trusted

        private static void Repair()
        {
            TestKit.Suite("Vocabulary: repair");

            // Everything null is what a profile written before this feature
            // deserializes to - field initialisers do not run.
            Vocabulary empty = new Vocabulary().Repaired();
            TestKit.Ok(empty.BuyParts.Length > 0, "an empty vocabulary falls back to the shipped buy words");
            TestKit.Ok(empty.Topics.Count > 0, "and to the shipped topics");
            TestKit.Ok(empty.Find("level") != null, "including level");

            Vocabulary v = new Vocabulary();
            v.BuyParts = new string[] { "  ПАТИ  ", "", null, "пати" };
            Vocabulary r = v.Repaired();
            TestKit.Eq(r.BuyParts.Length, 1, "blank, null and duplicate entries are dropped");
            TestKit.Eq(r.BuyParts[0], "пати", "and what is left is trimmed and lowercased");

            // A blank entry would match every message ever written.
            Vocabulary blank = new Vocabulary();
            blank.BuyParts = new string[] { "   " };
            TestKit.Ok(blank.Repaired().BuyParts.Length > 1,
                "a list of nothing but blanks falls back rather than matching everything");

            Vocabulary dup = new Vocabulary();
            dup.Topics = new List<TopicDef>();
            dup.Topics.Add(new TopicDef("price", new string[] { "цена" }, "a", "b"));
            dup.Topics.Add(new TopicDef("PRICE", new string[] { "почем" }, "c", "d"));
            dup.Topics.Add(new TopicDef("", new string[] { "x" }, "e", "f"));
            Vocabulary dr = dup.Repaired();
            TestKit.Eq(dr.Topics.Count, 1, "a duplicate id and a nameless topic are dropped");
            TestKit.Eq(dr.Topics[0].Ru, "a", "the first one wins");

            TestKit.Eq(TopicId.CleanId("Free Carry?"), "free-carry",
                "an id is reduced to what can travel in the prompt");
            TestKit.Eq(TopicId.CleanId("???"), "", "an id of nothing usable is empty");
            TestKit.Eq(TopicId.Norm("  LEVEL "), "level", "ids compare case- and space-blind");
        }

        // ---- a topic he invented behaves exactly like a shipped one

        private static void CustomTopics()
        {
            TestKit.Suite("Vocabulary: his own topics");

            Vocabulary v = Fresh();
            v.Topics.Add(new TopicDef("discount",
                new string[] { "скидк", "дешевл" }, "скидок нет", "no discounts"));

            Verdict q = Classifier.ByWords(v, null, "а скидка будет?");
            TestKit.Eq(q.Label, ChatLabel.Question, "his own topic is recognised");
            TestKit.Eq(q.Topic, "discount", "and named");

            InviteConfig cfg = new InviteConfig();
            cfg.Voc = v;
            TestKit.Eq(cfg.Answer("discount", true), "скидок нет", "his answer comes back");
            TestKit.Eq(cfg.Answer("discount", false), "no discounts", "in both languages");

            // The engine must say it, not just know it.
            InviteEngine e = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            List<InviteAction> acts = e.Feed(ChatLog.Parse("@From Ivan: а скидка будет?"), Now());
            TestKit.Eq(acts.Count, 1, "one action");
            TestKit.Eq(acts[0].Kind, ActionKind.Say, "and it is an answer");
            TestKit.Eq(acts[0].Text, "скидок нет", "in his own words");

            // Deleting a topic must not answer from a ghost.
            Vocabulary gone = Fresh();
            gone.Topics.Remove(gone.Find("price"));
            Verdict p = Classifier.ByWords(gone, null, "сколько стоит?");
            TestKit.Ok(p.Topic != "price", "a deleted topic is never named again");

            // A topic with no keywords cannot match, and must not throw.
            Vocabulary bare = Fresh();
            bare.Topics.Add(new TopicDef("empty", new string[0], "x", "y"));
            TestKit.Eq(Classifier.ByWords(bare, null, "+").Label, ChatLabel.Buy,
                "a keyword-less topic changes nothing");

            // Order is his: the first topic that matches wins, so he can break
            // a tie by moving one up.
            Vocabulary order = Fresh();
            order.Topics.Insert(0, new TopicDef("vip",
                new string[] { "цена" }, "вип цена", "vip price"));
            TestKit.Eq(Classifier.ByWords(order, null, "какая цена?").Topic, "vip",
                "the topic he put first wins the tie");
        }

        // ---- the word lists

        private static void CustomWords()
        {
            TestKit.Suite("Vocabulary: his own words");

            Vocabulary v = Fresh();
            TestKit.Eq(Classifier.ByWords(v, null, "подвезешь?").Label, ChatLabel.Question,
                "before: an unknown word is not a request");

            List<string> buy = new List<string>(v.BuyParts);
            buy.Add("подвез");
            v.BuyParts = buy.ToArray();
            TestKit.Eq(Classifier.ByWords(v, null, "подвезешь?").Label, ChatLabel.Buy,
                "after: the word he added invites");

            // A root, not a whole word - the thing the measured miss was about.
            TestKit.Eq(Classifier.ByWords(v, null, "подвезете меня").Label, ChatLabel.Buy,
                "a root matches every case form");

            // Junk he added wins over a buy word, because silence is the safe side.
            Vocabulary j = Fresh();
            List<string> junk = new List<string>(j.JunkParts);
            junk.Add("продам");
            j.JunkParts = junk.ToArray();
            TestKit.Eq(Classifier.ByWords(j, null, "продам инв в лабу").Label, ChatLabel.Junk,
                "his junk word beats a buy word in the same message");

            // Removing a word must actually stop matching it.
            Vocabulary noPlus = Fresh();
            List<string> parts = new List<string>(noPlus.BuyParts);
            parts.Remove("+");
            noPlus.BuyParts = parts.ToArray();
            List<string> words = new List<string>(noPlus.BuyWords);
            words.Remove("+");
            noPlus.BuyWords = words.ToArray();
            TestKit.Eq(Classifier.ByWords(noPlus, null, "+").Label, ChatLabel.Junk,
                "a word he deleted stops inviting");
        }

        // ---- the per-person context window

        private static DateTime Now()
        {
            return new DateTime(2026, 12, 18, 20, 0, 0, DateTimeKind.Utc);
        }

        private static void Context()
        {
            TestKit.Suite("Context: one person, several messages");

            Vocabulary v = Fresh();

            // The case he described: a thought split across messages. The last
            // one alone says nothing.
            TestKit.Eq(Classifier.ByWords(v, null, "ещё").Label, ChatLabel.Junk,
                "'ещё' on its own is nothing");
            TestKit.Eq(Classifier.ByWords(v, new string[] { "есть" }, "ещё").Label,
                ChatLabel.Junk, "and two fragments that still say nothing stay nothing");
            TestKit.Eq(Classifier.ByWords(v, new string[] { "есть", "ещё" }, "место?").Label,
                ChatLabel.Buy, "read together they are a request");

            // Context can only turn silence into an action.
            TestKit.Eq(Classifier.ByWords(v, new string[] { "+" }, "иди спать сучара").Label,
                ChatLabel.Junk, "an insult stays junk however it is framed");
            TestKit.Eq(Classifier.ByWords(v, new string[] { "+", "инв" }, "спс").Label,
                ChatLabel.Thanks, "a message that matched on its own is not re-read");

            // No history behaves exactly as before.
            TestKit.Eq(Classifier.ByWords(v, new string[0], "место").Label,
                Classifier.ByWords(v, null, "место").Label, "an empty history changes nothing");

            // The engine is what remembers who said what.
            InviteConfig cfg = new InviteConfig();
            cfg.Voc = v;
            List<string[]> seen = new List<string[]>();
            InviteEngine e = new InviteEngine(cfg, delegate(string[] h, string t)
            {
                seen.Add(h);
                return Classifier.ByWords(v, h, t);
            });

            DateTime t0 = Now();
            e.Feed(ChatLog.Parse("@From Ivan: есть"), t0);
            e.Feed(ChatLog.Parse("@From Ivan: ещё"), t0.AddSeconds(5));
            List<InviteAction> acts = e.Feed(ChatLog.Parse("@From Ivan: место?"), t0.AddSeconds(9));

            TestKit.Eq(seen[2].Length, 2, "the third whisper is judged with the first two");
            TestKit.Eq(seen[2][0], "есть", "oldest first");
            TestKit.Eq(Count(acts, ActionKind.Invite), 1, "and he gets invited");

            // Somebody else's messages are not his context.
            InviteEngine e2 = new InviteEngine(cfg, delegate(string[] h, string t)
            {
                seen.Add(h);
                return Classifier.ByWords(v, h, t);
            });
            seen.Clear();
            e2.Feed(ChatLog.Parse("@From Ivan: есть"), t0);
            e2.Feed(ChatLog.Parse("@From Petr: место?"), t0.AddSeconds(2));
            TestKit.Eq(seen[1].Length, 0, "a stranger's message carries no context of its own");

            // An old conversation says nothing about now.
            InviteEngine e3 = new InviteEngine(cfg, delegate(string[] h, string t)
            {
                return Classifier.ByWords(v, h, t);
            });
            e3.Feed(ChatLog.Parse("@From Ivan: есть"), t0);
            TestKit.Eq(e3.ContextSize("Ivan", t0.AddSeconds(30)), 1, "a minute later he is still in context");
            TestKit.Eq(e3.ContextSize("Ivan", t0.AddMinutes(Classifier.ContextMinutes + 1)), 0,
                "past the window he is forgotten");

            // Only the last few messages travel, however talkative he is.
            InviteEngine e4 = new InviteEngine(cfg, delegate(string[] h, string t)
            {
                return Classifier.ByWords(v, h, t);
            });
            for (int i = 0; i < 12; i++)
                e4.Feed(ChatLog.Parse("@From Ivan: бла" + i), t0.AddSeconds(i));
            TestKit.Eq(e4.ContextSize("Ivan", t0.AddSeconds(13)), Classifier.ContextMessages,
                "the window is bounded");

            // A new party is a new conversation.
            e4.NewRound();
            TestKit.Eq(e4.ContextSize("Ivan", t0.AddSeconds(13)), 0,
                "pressing Start forgets what was said in the last round");
        }

        private static int Kinds(List<InviteAction> acts, ActionKind kind)
        {
            int n = 0;
            for (int i = 0; i < acts.Count; i++) if (acts[i].Kind == kind) n++;
            return n;
        }

        // Found by an adversarial review of this change, each reproduced
        // before it was fixed.
        private static void ContextLifetime()
        {
            TestKit.Suite("Context: what it must not outlive");

            Vocabulary v = Fresh();
            InviteConfig cfg = new InviteConfig();
            cfg.Voc = v;

            // 1. A player who leaves the area and then says anything neutral
            //    must not be re-read together with the "+" he already spent.
            InviteEngine e = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            DateTime t0 = Now();
            e.Feed(ChatLog.Parse("@From Bob: +"), t0);
            TestKit.Eq(e.InvitesSent, 1, "the '+' invites once");
            e.Feed(ChatLog.Parse(": Bob has left the area."), t0.AddSeconds(5));
            // "хм", not "ок": a bare "ок" is agreement and invites on purpose
            // now, which would hide what this case is about.
            e.Feed(ChatLog.Parse("@From Bob: хм"), t0.AddSeconds(25));
            TestKit.Eq(e.InvitesSent, 1, "a neutral word after leaving does not invite him again");

            // 2. A zone load clears the answered-topic memory, so the context
            //    behind it has to go too, or the same answer is sent twice.
            InviteEngine e2 = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            List<InviteAction> first = e2.Feed(ChatLog.Parse("@From Cid: какой уровень нужен"), t0);
            TestKit.Eq(Kinds(first, ActionKind.Say), 1, "the question is answered");
            e2.Feed(ChatLog.Parse("Generating level 68 area \"Hidden Grotto\""), t0.AddSeconds(5));
            List<InviteAction> again = e2.Feed(ChatLog.Parse("@From Cid: ага"), t0.AddSeconds(15));
            TestKit.Eq(Count(again, ActionKind.Say), 0, "a bare 'ага' does not replay the answer");

            // 3. The invite itself spends the context, even without a Left.
            InviteEngine e3 = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            e3.Feed(ChatLog.Parse("@From Dan: +"), t0);
            TestKit.Eq(e3.ContextSize("Dan", t0.AddSeconds(1)), 0,
                "an invited player starts a fresh conversation");
        }

        private static void PartyFullStops()
        {
            TestKit.Suite("Engine: the game says the party is full");

            Vocabulary v = Fresh();
            InviteConfig cfg = new InviteConfig();
            cfg.Voc = v;
            cfg.Slots = 5;
            InviteEngine e = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });

            DateTime t0 = Now();
            e.Feed(ChatLog.Parse("@From A: +"), t0);
            e.Feed(ChatLog.Parse("@From B: +"), t0.AddSeconds(1));
            TestKit.Eq(e.InvitesSent, 2, "two invites went out");

            // The game refuses the third: the party is full however many
            // invites we think we have spent.
            List<InviteAction> acts = e.Feed(ChatLog.Parse(
                "[INFO Client 1] : Failed to send invitation because your party is already full."),
                t0.AddSeconds(2));
            TestKit.Eq(Count(acts, ActionKind.StopCycle), 1, "it stops the spam cycle");
            TestKit.Ok(e.PartyFull, "and the engine knows the party is full");

            // Nothing else gets invited, whatever anybody writes.
            List<InviteAction> after = e.Feed(ChatLog.Parse("@From C: +"), t0.AddSeconds(10));
            TestKit.Eq(Kinds(after, ActionKind.Invite), 0, "no further invite goes out");
            TestKit.Eq(e.InvitesSent, 2, "and the count does not move");

            // A name waiting for a slot must not be handed one either.
            TestKit.Eq(Count(e.Drain(t0.AddSeconds(11)), ActionKind.Invite), 0,
                "the queue is not drained into a full party");

            // Saying it twice does not stop the cycle twice over.
            List<InviteAction> again = e.Feed(ChatLog.Parse(
                "[INFO Client 1] : Failed to send invitation because your party is already full."),
                t0.AddSeconds(12));
            TestKit.Eq(Count(again, ActionKind.StopCycle), 0, "the second refusal is quiet");

            // Questions are still answered: a full party is not a reason to
            // ignore somebody asking when the next one starts.
            List<InviteAction> q = e.Feed(ChatLog.Parse("@From D: какой уровень нужен"),
                t0.AddSeconds(20));
            TestKit.Eq(Count(q, ActionKind.Say), 1, "questions are still answered");

            // Pressing Start is what re-arms it.
            e.NewRound();
            TestKit.Ok(!e.PartyFull, "a new round clears it");
            // C wrote while the party was full. He is on the list, but the
            // new round does not invite him behind his back - only whoever
            // asks now.
            List<InviteAction> reopened = e.Feed(ChatLog.Parse("@From E: +"), t0.AddMinutes(10));
            TestKit.Eq(Count(reopened, ActionKind.Invite), 1, "only the one who asked now is invited");
            TestKit.Eq(reopened[0].Name, "E", "and it is him");
            TestKit.Ok(e.Queue.Contains("C"), "C stays on the list for him to decide about");
        }

        private static void FillTimer()
        {
            TestKit.Suite("Engine: how long the party took to fill");

            Vocabulary v = Fresh();
            InviteConfig cfg = new InviteConfig();
            cfg.Voc = v;
            cfg.Slots = 3;
            InviteEngine e = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });

            DateTime t0 = Now();
            e.NewRound(t0);
            TestKit.Eq(e.FillSeconds, -1.0, "nothing to show before it is full");

            e.Feed(ChatLog.Parse("@From A: +"), t0.AddSeconds(10));
            e.Feed(ChatLog.Parse("@From B: +"), t0.AddSeconds(40));
            TestKit.Eq(e.FillSeconds, -1.0, "still nothing with a slot left");

            e.Feed(ChatLog.Parse("@From C: +"), t0.AddSeconds(100));
            TestKit.Eq(e.FillSeconds, 100.0, "the last invite stops the clock");

            // Later whispers must not move it.
            e.Feed(ChatLog.Parse("@From D: +"), t0.AddSeconds(300));
            TestKit.Eq(e.FillSeconds, 100.0, "and nothing after it moves the number");

            // The game saying so counts too, even with slots left on our count.
            InviteEngine g = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            g.NewRound(t0);
            g.Feed(ChatLog.Parse("@From A: +"), t0.AddSeconds(5));
            g.Feed(ChatLog.Parse(
                "[INFO Client 1] : Failed to send invitation because your party is already full."),
                t0.AddSeconds(45));
            TestKit.Eq(g.FillSeconds, 45.0, "the game's refusal stops the clock too");

            // A new round starts a new measurement.
            g.NewRound(t0.AddMinutes(10));
            TestKit.Eq(g.FillSeconds, -1.0, "Start clears the last one");

            // NewRound() with no clock still works - it just has nothing to measure from.
            InviteEngine n = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            n.NewRound();
            n.Feed(ChatLog.Parse("@From A: +"), t0);
            n.Feed(ChatLog.Parse("@From B: +"), t0.AddSeconds(1));
            n.Feed(ChatLog.Parse("@From C: +"), t0.AddSeconds(2));
            TestKit.Eq(n.FillSeconds, -1.0, "with no start time there is no number to show");

        }

        // "Full party = only the game says so": five invites are not five
        // players. Somebody declines, somebody never clicks, and the owner is
        // left with a half-empty party and a macro that thinks it is done.
        // With the switch on, only the game's own refusal stops anything.
        private static void OnlyGameFullStops()
        {
            TestKit.Suite("Full party = only the game says so");

            Vocabulary v = Vocabulary.Default();
            InviteConfig cfg = new InviteConfig();
            cfg.Slots = 3;
            cfg.OnlyGameFull = true;
            cfg.Voc = v;
            InviteEngine e = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });

            DateTime t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            e.NewRound(t0);

            int invites = 0, stops = 0;
            string[] who = new string[] { "A", "B", "C", "D", "E" };
            for (int i = 0; i < who.Length; i++)
            {
                List<InviteAction> acts = e.Feed(
                    ChatLog.Parse("@From " + who[i] + ": +"), t0.AddSeconds(i + 1));
                for (int k = 0; k < acts.Count; k++)
                {
                    if (acts[k].Kind == ActionKind.Invite) invites++;
                    if (acts[k].Kind == ActionKind.StopCycle) stops++;
                }
            }

            TestKit.Eq(invites, 5, "past the slot count the invites keep going out");
            TestKit.Eq(stops, 0, "and nothing stops the cycle on our own count");
            TestKit.Eq(e.Queue.Count, 0, "nobody is parked on the waiting list");
            TestKit.Ok(!e.PartyFull, "the party is not full until the game says so");
            TestKit.Eq(e.FillSeconds, -1.0, "and the clock is still running");

            // The game's refusal is the one thing that stops it.
            List<InviteAction> stop = e.Feed(ChatLog.Parse(
                "[INFO Client 1] : Failed to send invitation because your party is already full."),
                t0.AddSeconds(50));
            bool stopped = false;
            for (int k = 0; k < stop.Count; k++)
                if (stop[k].Kind == ActionKind.StopCycle) stopped = true;
            TestKit.Ok(stopped, "the game's refusal stops the cycle");
            TestKit.Ok(e.PartyFull, "and sets the full-party state");
            TestKit.Eq(e.FillSeconds, 50.0, "the clock stops there and nowhere else");

            // From then on the switch changes nothing: whoever writes is a record.
            e.Feed(ChatLog.Parse("@From F: +"), t0.AddSeconds(60));
            TestKit.Eq(e.Queue.Count, 1, "after that a new '+' only gets written down");

            // With the switch off the slot count still rules, as before.
            InviteConfig off = new InviteConfig();
            off.Slots = 3;
            off.Voc = v;
            TestKit.Ok(!off.OnlyGameFull, "the switch is off by default");
            InviteEngine o = new InviteEngine(off,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            o.NewRound(t0);
            for (int i = 0; i < who.Length; i++)
                o.Feed(ChatLog.Parse("@From " + who[i] + ": +"), t0.AddSeconds(i + 1));
            TestKit.Eq(o.InvitesSent, 3, "off, it still stops at the slot count");
            TestKit.Eq(o.Queue.Count, 2, "and the rest wait for a slot");
        }

        // The engine has to say "the party filled" out loud, once, with the
        // span in it - that is what the Telegram notice hangs on. It must not
        // say it twice, and it must say it wherever the clock stops.
        private static void PartyFilledIsAnnounced()
        {
            TestKit.Suite("The party-filled announcement");

            Vocabulary v = Vocabulary.Default();
            InviteConfig cfg = new InviteConfig();
            cfg.Slots = 2;
            cfg.Voc = v;
            InviteEngine e = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });

            DateTime t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            e.NewRound(t0);

            List<InviteAction> first = e.Feed(ChatLog.Parse("@From A: +"), t0.AddSeconds(10));
            TestKit.Eq(Kinds(first, ActionKind.PartyFilled), 0, "one invite short, it says nothing");

            List<InviteAction> full = e.Feed(ChatLog.Parse("@From B: +"), t0.AddSeconds(72));
            TestKit.Eq(Kinds(full, ActionKind.PartyFilled), 1, "the last invite announces it, once");
            TestKit.Eq(Text(full, ActionKind.PartyFilled), "72", "with the span in seconds");

            // Nothing afterwards repeats it.
            List<InviteAction> after = e.Feed(ChatLog.Parse(
                "[INFO Client 1] : Failed to send invitation because your party is already full."),
                t0.AddSeconds(90));
            TestKit.Eq(Kinds(after, ActionKind.PartyFilled), 0, "and the game's refusal does not repeat it");

            // The other way round: the game gets there first.
            InviteEngine g = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            g.NewRound(t0);
            g.Feed(ChatLog.Parse("@From A: +"), t0.AddSeconds(5));
            List<InviteAction> said = g.Feed(ChatLog.Parse(
                "[INFO Client 1] : Failed to send invitation because your party is already full."),
                t0.AddSeconds(45));
            TestKit.Eq(Kinds(said, ActionKind.PartyFilled), 1, "the game's refusal announces it too");
            TestKit.Eq(Text(said, ActionKind.PartyFilled), "45", "with its own span");

            // A round nobody timed still announces, with nothing to say about time.
            InviteEngine n = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            n.NewRound();
            n.Feed(ChatLog.Parse("@From A: +"), t0);
            List<InviteAction> blind = n.Feed(ChatLog.Parse("@From B: +"), t0.AddSeconds(1));
            TestKit.Eq(Kinds(blind, ActionKind.PartyFilled), 1, "it still announces a full party");
            TestKit.Eq(Text(blind, ActionKind.PartyFilled), "", "with no span to report");
        }

        private static int Count(List<InviteAction> acts, ActionKind kind)
        {
            int n = 0;
            for (int i = 0; i < acts.Count; i++) if (acts[i].Kind == kind) n++;
            return n;
        }

        // The other half of the rule above. The screen outranks the arrivals
        // counter only while it is actually speaking: alt-tabbing for the rest
        // of the round, switching to exclusive fullscreen or unticking the box
        // all stop the readings dead. Before this, ONE readable frame at the
        // top of a round latched the backstop off for the whole round, and a
        // party that filled while the game was in the background was never
        // announced at all.
        private static void TheScreenGoingQuietHandsTheJobBack()
        {
            TestKit.Suite("The screen going quiet hands the job back");

            Vocabulary v = Vocabulary.Default();
            DateTime t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

            // The window itself, stated in one place so the rule is readable.
            TestKit.Eq(InviteEngine.ScreenTrustSeconds, 15.0,
                "a reading speaks for the party for fifteen seconds");

            // --- the predicate, on its own ---------------------------------
            InviteEngine w = Engine(v, 5);
            w.NewRound(t0);
            TestKit.Ok(!w.ScreenFresh(t0), "before any reading the screen is not fresh");
            w.SeeParty(3, t0.AddSeconds(10));
            TestKit.Ok(w.ScreenFresh(t0.AddSeconds(10)), "the reading just taken is fresh");
            TestKit.Ok(w.ScreenFresh(t0.AddSeconds(25)),
                "and still is at exactly fifteen seconds old");
            TestKit.Ok(!w.ScreenFresh(t0.AddSeconds(26)),
                "a second later it has gone quiet");
            // An unreadable frame is not a reading and must not refresh one.
            w.SeeParty(-1, t0.AddSeconds(40));
            TestKit.Ok(!w.ScreenFresh(t0.AddSeconds(41)),
                "an unreadable frame does not count as the screen speaking");
            // A clock that jumps backwards must not throw the backstop away.
            w.SeeParty(4, t0.AddSeconds(100));
            TestKit.Ok(w.ScreenFresh(t0.AddSeconds(50)),
                "a reading stamped in the future is a moved clock, not a stale read");

            // --- (a) while the screen speaks, the counter stays out of it ---
            InviteEngine fresh = Engine(v, 5);
            fresh.NewRound(t0);
            fresh.SeeParty(2, t0.AddSeconds(2));
            string[] who = new string[] { "A", "B", "C", "D", "E" };
            for (int i = 0; i < who.Length; i++)
                fresh.Feed(ChatLog.Parse("@From " + who[i] + ": +"), t0.AddSeconds(3 + i));
            int filledFresh = 0;
            for (int i = 0; i < who.Length; i++)
            {
                // Every two seconds, the way the poller does it.
                fresh.SeeParty(2, t0.AddSeconds(9 + i * 2));
                filledFresh += Kinds(fresh.Feed(
                    ChatLog.Parse(": " + who[i] + " has joined the area."),
                    t0.AddSeconds(10 + i * 2)), ActionKind.PartyFilled);
            }
            TestKit.Eq(fresh.Arrived, 5, "five of them walked in");
            TestKit.Eq(filledFresh, 0,
                "but the screen says two, so the counter does not end the round");
            TestKit.Ok(!fresh.PartyFull, "and the party is not called full");

            // --- (b) once it goes quiet, the counter takes over again -------
            InviteEngine quiet = Engine(v, 5);
            quiet.NewRound(t0);
            quiet.SeeParty(2, t0.AddSeconds(2));   // the one frame before alt-tab
            for (int i = 0; i < who.Length; i++)
                quiet.Feed(ChatLog.Parse("@From " + who[i] + ": +"), t0.AddSeconds(3 + i));
            int filledQuiet = 0, stoppedQuiet = 0;
            for (int i = 0; i < who.Length; i++)
            {
                List<InviteAction> acts = quiet.Feed(
                    ChatLog.Parse(": " + who[i] + " has joined the area."),
                    t0.AddSeconds(100 + i));
                filledQuiet += Kinds(acts, ActionKind.PartyFilled);
                stoppedQuiet += Kinds(acts, ActionKind.StopCycle);
            }
            TestKit.Eq(filledQuiet, 1,
                "with the screen quiet the fifth arrival ends the round, once");
            TestKit.Eq(stoppedQuiet, 1, "and the spam stops with it");
            TestKit.Ok(quiet.PartyFull, "the party is full");

            // --- (c) a new round starts with nothing latched ----------------
            // "fresh" above ended its round with a live reading and the
            // backstop stood down. The next round must not inherit that.
            fresh.NewRound(t0.AddSeconds(300));
            TestKit.Eq(fresh.Seen, -1, "a new round forgets what the screen said");
            TestKit.Ok(!fresh.ScreenFresh(t0.AddSeconds(300)),
                "and forgets when it said it");
            for (int i = 0; i < who.Length; i++)
                fresh.Feed(ChatLog.Parse("@From " + who[i] + ": +"), t0.AddSeconds(301 + i));
            int filledAgain = 0;
            for (int i = 0; i < who.Length; i++)
                filledAgain += Kinds(fresh.Feed(
                    ChatLog.Parse(": " + who[i] + " has joined the area."),
                    t0.AddSeconds(310 + i)), ActionKind.PartyFilled);
            TestKit.Eq(filledAgain, 1,
                "so the counter ends the new round on its own");
        }

        // {party} in a cycle step or the advert types how many people the
        // party panel shows out of the slots - "3/5" - and only while the
        // screen is the witness (ScreenFresh). Without a fresh reading it
        // types nothing at all. Never the arrivals: that count only grows -
        // it never sees anybody leave - so it cannot say who is in the party
        // now, and a wrong number in the chat is worse than none.
        private static void PartyTextIsTheScreen()
        {
            TestKit.Suite("{party} types what the screen shows");

            Vocabulary v = Vocabulary.Default();
            DateTime t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

            InviteEngine e = Engine(v, 5);
            e.NewRound(t0);
            TestKit.Eq(e.PartyText(t0), "", "before any reading {party} types nothing");

            e.SeeParty(3, t0.AddSeconds(2));
            TestKit.Eq(e.PartyText(t0.AddSeconds(2)), "3/5",
                "a fresh reading types what the panel shows out of the slots");
            TestKit.Eq(e.PartyText(t0.AddSeconds(17)), "3/5",
                "and still does at exactly fifteen seconds old");
            TestKit.Eq(e.PartyText(t0.AddSeconds(18)), "",
                "a second later the screen has gone quiet and it types nothing");
            // An unreadable frame is not a reading: it types no count and
            // does not bring the old one back.
            e.SeeParty(-1, t0.AddSeconds(19));
            TestKit.Eq(e.PartyText(t0.AddSeconds(19)), "",
                "an unreadable frame leaves it empty");

            e.SeeParty(5, t0.AddSeconds(20));
            TestKit.Eq(e.PartyText(t0.AddSeconds(20)), "5/5", "a full panel types 5/5");

            e.NewRound(t0.AddSeconds(30));
            TestKit.Eq(e.PartyText(t0.AddSeconds(30)), "",
                "a new round forgets the reading, so it is empty again");

            // The slots are read when the text is typed: the owner's setting
            // reaches a running engine the way SyncEngineConfig hands it
            // over, by changing the one config object in place.
            e.Config.Slots = 4;
            e.SeeParty(3, t0.AddSeconds(31));
            TestKit.Eq(e.PartyText(t0.AddSeconds(31)), "3/4",
                "the slot count is the owner's setting, not a fixed five");

            // Five invited buyers walked in and the screen never spoke.
            InviteEngine blind = Engine(v, 5);
            blind.NewRound(t0);
            string[] who = new string[] { "A", "B", "C", "D", "E" };
            for (int i = 0; i < who.Length; i++)
                blind.Feed(ChatLog.Parse("@From " + who[i] + ": +"), t0.AddSeconds(3 + i));
            for (int i = 0; i < who.Length; i++)
                blind.Feed(ChatLog.Parse(": " + who[i] + " has joined the area."),
                    t0.AddSeconds(10 + i));
            TestKit.Eq(blind.Arrived, 5, "five invited buyers walked in with no screen reading");
            TestKit.Eq(blind.PartyText(t0.AddSeconds(15)), "",
                "and {party} still types nothing - never the arrivals count");
            blind.SeeParty(-1, t0.AddSeconds(16));
            TestKit.Eq(blind.PartyText(t0.AddSeconds(16)), "",
                "nor after an unreadable frame");
        }

        private static InviteEngine Engine(Vocabulary v, int slots)
        {
            InviteConfig cfg = new InviteConfig();
            cfg.Slots = slots;
            cfg.OnlyGameFull = true;      // his setting: the invite count stops nothing
            cfg.Voc = v;
            return new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
        }

        private static string Text(List<InviteAction> acts, ActionKind kind)
        {
            for (int i = 0; i < acts.Count; i++) if (acts[i].Kind == kind) return acts[i].Text;
            return "(none)";
        }

        // Measured against a real evening (2026-12-19): with "full party =
        // only the game says so" on, the owner's party filled and he was told
        // nothing. The game only refuses an invite when the macro tries to add
        // somebody to a party that is already full - so if nobody writes after
        // the last man joins, there is no refusal and no notice.
        //
        // The honest signal is the one he cares about anyway: how many people
        // actually ARRIVED. Invites are not players - somebody declines,
        // somebody never clicks - which is exactly why he turned the switch on.
        private static void ArrivalsFillTheParty()
        {
            TestKit.Suite("Arrivals fill the party");

            Vocabulary v = Vocabulary.Default();
            InviteConfig cfg = new InviteConfig();
            cfg.Slots = 3;
            cfg.OnlyGameFull = true;      // his setting
            cfg.Voc = v;
            InviteEngine e = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });

            DateTime t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            e.NewRound(t0);

            // Four people ask and are invited - more than the slots, which is
            // the whole point of that switch.
            string[] who = new string[] { "A", "B", "C", "D" };
            for (int i = 0; i < who.Length; i++)
                e.Feed(ChatLog.Parse("@From " + who[i] + ": +"), t0.AddSeconds(i + 1));
            TestKit.Eq(e.InvitesSent, 4, "all four were invited");

            // Two of them turn up. Not full yet.
            e.Feed(ChatLog.Parse("2026/01/01 12:00:30 1 [INFO Client 1] : A has joined the area."),
                t0.AddSeconds(30));
            List<InviteAction> two = e.Feed(
                ChatLog.Parse("2026/01/01 12:00:40 1 [INFO Client 1] : B has joined the area."),
                t0.AddSeconds(40));
            TestKit.Eq(e.Arrived, 2, "two of them are in the party");
            TestKit.Eq(Kinds(two, ActionKind.PartyFilled), 0, "two is not a full party");
            TestKit.Ok(!e.PartyFull, "and it does not call itself full");

            // The third one joins: that is the party, and nobody had to write
            // another word for the program to notice.
            List<InviteAction> full = e.Feed(
                ChatLog.Parse("2026/01/01 12:00:55 1 [INFO Client 1] : C has joined the area."),
                t0.AddSeconds(55));
            TestKit.Eq(Kinds(full, ActionKind.PartyFilled), 1, "the third arrival fills it");
            TestKit.Eq(Text(full, ActionKind.PartyFilled), "55", "and times the round");
            TestKit.Eq(Kinds(full, ActionKind.StopCycle), 1, "the spam stops with it");
            TestKit.Ok(e.PartyFull, "the party is full");

            // A fourth man wandering in changes nothing and says nothing twice.
            List<InviteAction> late = e.Feed(
                ChatLog.Parse("2026/01/01 12:01:30 1 [INFO Client 1] : D has joined the area."),
                t0.AddSeconds(90));
            TestKit.Eq(Kinds(late, ActionKind.PartyFilled), 0, "a late arrival does not say it again");
            TestKit.Eq(e.FillSeconds, 55.0, "nor move the time it took");

            // Somebody who was never invited does not count as the party
            // filling - the log sees everyone who walks into the hideout.
            InviteEngine n = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            n.NewRound(t0);
            for (int i = 0; i < 3; i++)
                n.Feed(ChatLog.Parse("2026/01/01 12:00:10 1 [INFO Client 1] : Stranger"
                    + i + " has joined the area."), t0.AddSeconds(10));
            TestKit.Eq(n.Arrived, 0, "strangers do not fill his party");
            TestKit.Ok(!n.PartyFull, "and it stays open for buyers");
        }

        // Real lines from a seller's own Client.txt (PoE2 1.0.0c, 2026-12-18,
        // 21:43-21:45), copied byte for byte: five buyers write, five join,
        // one asks a question, one leaves and one comes back after the zone
        // change. Nothing invented - this is the shape the game actually
        // writes, Cyrillic names and all.
        //
        // The same log is the evidence for the rule: it contains no invite
        // refusal at all. The only "full" the client wrote was about a chat
        // channel.
        private static void ARealEveningFromTheLog()
        {
            TestKit.Suite("A real evening, from the log");

            string[] log = new string[]
            {
                "2026/12/18 21:43:31 135087687 3ef23181 [INFO Client 11084] @From Аллисель: +",
                "2026/12/18 21:43:39 135095328 3ef23181 [INFO Client 11084] : Аллисель has joined the area.",
                "2026/12/18 21:43:49 135105671 3ef23181 [INFO Client 11084] @From QwEEZED: +",
                "2026/12/18 21:43:58 135114156 3ef23181 [INFO Client 11084] : QwEEZED has joined the area.",
                "2026/12/18 21:44:07 135122968 3ef23181 [INFO Client 11084] @From GELLK: пати",
                "2026/12/18 21:44:17 135132875 3ef23181 [INFO Client 11084] : GELLK has joined the area.",
                "2026/12/18 21:44:29 135145140 3ef23181 [INFO Client 11084] @From Zeoxi: +",
                "2026/12/18 21:44:31 135147250 3ef23181 [INFO Client 11084] @From ХаотичныйЛеденец: +",
                "2026/12/18 21:44:33 135149359 3ef23181 [INFO Client 11084] @From ShadoWxSLASH: оплата выхами возмеш?",
                "2026/12/18 21:44:41 135157671 3ef23181 [INFO Client 11084] : ХаотичныйЛеденец has joined the area.",
                "2026/12/18 21:44:42 135158187 3ef23181 [INFO Client 11084] : Zeoxi has joined the area.",
                "2026/12/18 21:45:20 135196578 3ef23181 [INFO Client 11084] : GELLK has left the area.",
                "2026/12/18 21:45:33 135208750 3ef23181 [INFO Client 11084] : QwEEZED has joined the area.",
            };

            Vocabulary v = Vocabulary.Default();
            InviteConfig cfg = new InviteConfig();
            cfg.Slots = 5;
            cfg.OnlyGameFull = true;          // the setting he was running
            cfg.Voc = v;
            InviteEngine e = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });

            DateTime t0 = new DateTime(2026, 12, 18, 21, 43, 0, DateTimeKind.Utc);
            e.NewRound(t0);

            int invites = 0, questions = 0, filled = 0, stops = 0;
            string span = "";
            for (int i = 0; i < log.Length; i++)
            {
                List<InviteAction> acts = e.Feed(ChatLog.Parse(log[i]), t0.AddSeconds(i * 8));
                for (int k = 0; k < acts.Count; k++)
                {
                    if (acts[k].Kind == ActionKind.Invite) invites++;
                    if (acts[k].Kind == ActionKind.NeedsAnswer) questions++;
                    if (acts[k].Kind == ActionKind.StopCycle) stops++;
                    if (acts[k].Kind == ActionKind.PartyFilled) { filled++; span = acts[k].Text; }
                }
            }

            TestKit.Eq(invites, 5, "five buyers were invited");
            TestKit.Eq(questions, 1, "the one real question went to him, not to the party");
            TestKit.Eq(e.Arrived, 5, "and five of them turned up");
            TestKit.Eq(filled, 1, "the party is announced full, once");
            TestKit.Eq(stops, 1, "and the spam stops");
            TestKit.Eq(span, "80", "timed from START to the fifth arrival");
            TestKit.Ok(e.PartyFull, "the round is over");

            // "пати" is a request to be invited, like "+". It is in the log
            // because a real buyer wrote it.
            TestKit.Eq(Classifier.ByWords(v, null, "пати").Label, ChatLabel.Buy,
                "\"пати\" is somebody asking to be let in");

            // Leaving the hideout for the trial is not leaving the party: the
            // client writes "has left the area" for the zone change, and the
            // round must not re-open on it.
            TestKit.Ok(e.PartyFull, "somebody walking out of the hideout does not re-open it");
            TestKit.Eq(e.Arrived, 5, "nor change the count");
        }

        // The party panel is the only count that knows about a player invited
        // by hand and the only one that notices a player leaving. These are the
        // rules the owner chose for it: full stops the round, and leaving does
        // NOT restart it unless he asks.
        private static void TheScreenDecides()
        {
            TestKit.Suite("What the screen says about the party");

            Vocabulary v = Vocabulary.Default();
            InviteConfig cfg = new InviteConfig();
            cfg.Slots = 5;
            cfg.Voc = v;
            InviteEngine e = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            DateTime t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            e.NewRound(t0);

            // Nobody invited by the program, yet the screen shows four: he
            // invited them himself. The round is not over, but the count is
            // known.
            List<InviteAction> four = e.SeeParty(4, t0.AddSeconds(30));
            TestKit.Eq(e.Seen, 4, "it believes the screen");
            TestKit.Eq(four.Count, 0, "four of five is not an ending");
            TestKit.Ok(!e.PartyFull, "and the party is not full");

            // The fifth appears. That is the round, whoever invited him.
            List<InviteAction> five = e.SeeParty(5, t0.AddSeconds(72));
            TestKit.Eq(Kinds(five, ActionKind.PartyFilled), 1, "the fifth ends the round");
            TestKit.Eq(Text(five, ActionKind.PartyFilled), "72", "timed from START");
            TestKit.Eq(Kinds(five, ActionKind.StopCycle), 1, "and the spam stops");
            TestKit.Ok(e.PartyFull, "the party is full");

            // Reading it again says nothing new.
            TestKit.Eq(e.SeeParty(5, t0.AddSeconds(80)).Count, 0, "and it is not announced twice");

            // Somebody leaves. By default that changes nothing: "по факту мы
            // должны остановить набор как только набролось 5 человек".
            List<InviteAction> left = e.SeeParty(4, t0.AddSeconds(120));
            TestKit.Eq(left.Count, 0, "somebody leaving does not restart it");
            TestKit.Ok(e.PartyFull, "the round stays finished");
            TestKit.Eq(e.Seen, 4, "though the count is still believed");

            // With his switch on it does restart - but only before the party
            // has ever been full in this round. Once it has, the refill is
            // over for good (PartyPanelTests, "the refill stops for good"):
            // his rule of 2026-12-23, after it put the spam back on mid-carry.
            // So the way in here is the game's refusal, which can call a party
            // of three full and is the recruiting half of a round.
            InviteConfig on = new InviteConfig();
            on.Slots = 5;
            on.Voc = v;
            on.ResumeOnLeave = true;
            // The setting he actually runs: the invite counter stops nothing,
            // so the screen is the only thing that can end the round - which
            // is what makes the fill below meaningful.
            on.OnlyGameFull = true;
            InviteEngine r = new InviteEngine(on,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            r.NewRound(t0);
            r.SeeParty(5, t0.AddSeconds(55));
            TestKit.Ok(r.WasFull, "five on the panel is a party counted full");
            TestKit.Eq(Kinds(r.SeeParty(3, t0.AddSeconds(100)), ActionKind.ResumeCycle), 0,
                "and after that nothing puts the spam back on in this round");

            // He presses Start again. This round is called full by the game
            // while only three are on the panel: nobody counted five, so a
            // free slot is still the refill's business.
            r.NewRound(t0.AddSeconds(310));
            r.Feed(ChatLog.Parse(
                "[INFO Client 1] : Failed to send invitation because your party is already full."),
                t0.AddSeconds(320));
            TestKit.Ok(r.PartyFull && !r.WasFull, "the game's word is not a counted fill");
            List<InviteAction> again = r.SeeParty(3, t0.AddSeconds(400));
            TestKit.Eq(Kinds(again, ActionKind.ResumeCycle), 1, "two leaving puts it back to work");
            TestKit.Ok(!r.PartyFull, "the party is not full any more");
            TestKit.Eq(r.InvitesSent, 3,
                "and the invite budget follows the truth, not the old counter");

            // Which means two more may be invited, and the fifth ends it again.
            r.Feed(ChatLog.Parse("@From A: +"), t0.AddSeconds(410));
            r.Feed(ChatLog.Parse("@From B: +"), t0.AddSeconds(411));
            TestKit.Eq(r.InvitesSent, 5, "two more go out");
            List<InviteAction> full2 = r.SeeParty(5, t0.AddSeconds(440));
            TestKit.Eq(Kinds(full2, ActionKind.PartyFilled), 1, "and the party fills again");

            // A reading of -1 means "could not tell" and must change nothing.
            InviteEngine q = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            q.NewRound(t0);
            TestKit.Eq(q.SeeParty(-1, t0.AddSeconds(10)).Count, 0, "an unreadable frame does nothing");
            TestKit.Eq(q.Seen, -1, "and is not remembered as a count");
        }

        // His question: are the old signals gone now? No - but the one that
        // can contradict the screen has to stand down, or a round ends with
        // three people in the party.
        private static void TheScreenOutranksArrivals()
        {
            TestKit.Suite("The screen outranks the arrivals counter");

            Vocabulary v = Vocabulary.Default();
            InviteConfig cfg = new InviteConfig();
            cfg.Slots = 3;
            cfg.OnlyGameFull = true;      // his setting: the invite count stops nothing
            cfg.Voc = v;
            InviteEngine e = new InviteEngine(cfg,
                delegate(string[] h, string t2) { return Classifier.ByWords(v, h, t2); });
            DateTime t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            e.NewRound(t0);

            // The screen is watching and says one person is in. The real
            // poller reads the panel every two seconds, so the reading is
            // refreshed here as well: a reading only outranks the arrivals
            // counter while it is still fresh, and the arrivals below land
            // half a minute later.
            e.SeeParty(1, t0.AddSeconds(5));
            e.SeeParty(1, t0.AddSeconds(29));

            // Five people are invited; three of them walk in, two of those
            // leave again, and two more arrive. The arrivals counter now
            // stands at five - but the party holds three.
            string[] who = new string[] { "A", "B", "C", "D", "E" };
            for (int i = 0; i < who.Length; i++)
                e.Feed(ChatLog.Parse("@From " + who[i] + ": +"), t0.AddSeconds(10 + i));
            for (int i = 0; i < who.Length; i++)
                e.Feed(ChatLog.Parse(": " + who[i] + " has joined the area."), t0.AddSeconds(30 + i));

            TestKit.Eq(e.Arrived, 5, "the arrivals counter counted five");
            TestKit.Ok(!e.PartyFull,
                "but it does not end the round while the screen is the one watching");

            // Take the screen away and the old rule is back, exactly as it was
            // for everybody who does not use it.
            InviteEngine o = new InviteEngine(cfg,
                delegate(string[] h, string t2) { return Classifier.ByWords(v, h, t2); });
            o.NewRound(t0);
            for (int i = 0; i < 3; i++)
                o.Feed(ChatLog.Parse("@From " + who[i] + ": +"), t0.AddSeconds(10 + i));
            for (int i = 0; i < 3; i++)
                o.Feed(ChatLog.Parse(": " + who[i] + " has joined the area."), t0.AddSeconds(30 + i));
            TestKit.Ok(o.PartyFull, "with no screen, three arrivals still end the round");

            // And the game's own refusal keeps working either way: it is the
            // game's truth, not a count of ours.
            InviteEngine g = new InviteEngine(cfg,
                delegate(string[] h, string t2) { return Classifier.ByWords(v, h, t2); });
            g.NewRound(t0);
            g.SeeParty(2, t0.AddSeconds(5));
            List<InviteAction> said = g.Feed(ChatLog.Parse(
                "[INFO Client 1] : Failed to send invitation because your party is already full."),
                t0.AddSeconds(40));
            TestKit.Eq(Kinds(said, ActionKind.PartyFilled), 1,
                "the game's refusal still ends the round with the screen on");
        }

        // The clock he reads under the feed: it starts with Start, ticks while
        // the run is on, and freezes on Stop or when the party fills.
        private static void RunClock()
        {
            TestKit.Suite("The run clock");

            Vocabulary v = Vocabulary.Default();
            InviteConfig cfg = new InviteConfig();
            cfg.Slots = 3;
            cfg.Voc = v;
            InviteEngine e = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });

            DateTime t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

            TestKit.Eq(e.Elapsed(t0), -1.0, "before Start there is nothing to show");
            TestKit.Ok(!e.ClockRunning, "and the clock is not running");

            e.NewRound(t0);
            TestKit.Ok(e.ClockRunning, "Start starts it");
            TestKit.Eq(e.Elapsed(t0.AddSeconds(7)), 7.0, "it counts from Start");
            TestKit.Eq(e.Elapsed(t0.AddSeconds(42)), 42.0, "and keeps counting");

            // Stop freezes it: the number he was looking at stays on screen.
            e.StopRound(t0.AddSeconds(90));
            TestKit.Ok(!e.ClockRunning, "Stop stops it");
            TestKit.Eq(e.Elapsed(t0.AddSeconds(500)), 90.0, "and time after Stop does not move it");
            e.StopRound(t0.AddSeconds(600));
            TestKit.Eq(e.Elapsed(t0.AddSeconds(700)), 90.0, "a second Stop does not move it either");

            // Start again and let the party fill: that freezes it as well.
            e.NewRound(t0.AddMinutes(10));
            DateTime t1 = t0.AddMinutes(10);
            e.Feed(ChatLog.Parse("@From A: +"), t1.AddSeconds(5));
            e.Feed(ChatLog.Parse("@From B: +"), t1.AddSeconds(10));
            e.Feed(ChatLog.Parse("@From C: +"), t1.AddSeconds(30));
            TestKit.Eq(e.FillSeconds, 30.0, "the party filled in 30s");
            TestKit.Ok(!e.ClockRunning, "and that stops the clock");
            TestKit.Eq(e.Elapsed(t1.AddSeconds(200)), 30.0, "which then stays put");

            // A clockless round still answers honestly.
            InviteEngine n = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            n.NewRound();
            TestKit.Eq(n.Elapsed(t0), -1.0, "with no start time there is nothing to count");

            // How it reads on screen.
            TestKit.Eq(DecisionLog.Clock(-1.0, false, false), "", "nothing before Start");
            TestKit.Eq(DecisionLog.Clock(7.0, false, true), "running 0:07", "while the run is on");
            TestKit.Eq(DecisionLog.Clock(90.0, false, true), "running 1:30", "past a minute");
            TestKit.Eq(DecisionLog.Clock(90.0, false, false), "stopped at 1:30", "after Stop");
            TestKit.Eq(DecisionLog.Clock(45.0, true, false), "party full in 0:45", "when the party filled");
            TestKit.Eq(DecisionLog.Clock(3600.0, false, false), "stopped at 60:00", "and it keeps counting in minutes");
        }

        private static void DeletedTopicsStayDeleted()
        {
            TestKit.Suite("Vocabulary: deleting is a decision");

            // A vocabulary he saved with no topics at all means "answer
            // nothing automatically". Bringing the six factory answers back
            // would put words in his mouth that he removed on purpose.
            Vocabulary emptied = Vocabulary.Default().Copy();
            emptied.Topics.Clear();
            Vocabulary r = emptied.Repaired();
            TestKit.Eq(r.Topics.Count, 0, "a saved vocabulary with no topics keeps none");
            TestKit.Ok(r.BuyParts.Length > 0, "its word lists are untouched");

            Settings s = new Settings();
            s.Words = emptied;
            s.NormaliseInvite();
            TestKit.Eq(s.Words.Topics.Count, 0, "and a profile load does not resurrect them");
            TestKit.Eq(s.ToInviteConfig().Voc.Topics.Count, 0, "nor does the engine config");

            // A profile that never had a vocabulary still gets the shipped one.
            TestKit.Ok(new Vocabulary().Repaired().Topics.Count > 0,
                "an absent vocabulary still falls back");

            // And nothing is answered once they are gone.
            Verdict q = Classifier.ByWords(r, null, "какой уровень нужен?");
            TestKit.Ok(q.Topic != "level", "no topic is named");
            InviteConfig cfg = new InviteConfig();
            cfg.Voc = r;
            TestKit.Eq(cfg.Answer("level", true), "", "and no answer exists to send");
        }

        private static void CopySurvivesARawVocabulary()
        {
            TestKit.Suite("Vocabulary: copying what came off disk");

            // Straight from the serializer, before Repaired(): every member null.
            Vocabulary raw = new Vocabulary();
            raw.Topics = null;
            Vocabulary c = raw.Copy();
            TestKit.Ok(c != null, "copying a raw vocabulary does not throw");
            TestKit.Eq(c.Topics.Count, 0, "and gives an empty topic list, not null");
            TestKit.Ok(c.Repaired().Topics.Count > 0, "which then repairs to the shipped topics");
        }

        // ---- what the model is told

        private static void Prompt()
        {
            TestKit.Suite("Context: the prompt the model sees");

            Vocabulary v = Fresh();
            v.Topics.Add(new TopicDef("discount", new string[] { "скидк" }, "нет", "no"));
            string p = Classifier.BuildPrompt(v);

            TestKit.Ok(p.IndexOf("DISCOUNT") >= 0, "his own topic is offered to the model");
            TestKit.Ok(p.IndexOf("скидк") >= 0, "with the words that name it");
            TestKit.Ok(p.IndexOf("LEVEL") >= 0, "and the shipped ones are still there");

            // An example naming a topic he deleted would teach a label the
            // program can no longer answer.
            Vocabulary gone = Fresh();
            gone.Topics.Remove(gone.Find("terms"));
            string g = Classifier.BuildPrompt(gone);
            TestKit.Ok(g.IndexOf("QUESTION:TERMS") < 0,
                "examples for a deleted topic are dropped from the prompt");
            TestKit.Ok(g.IndexOf("QUESTION:LEVEL") >= 0, "the others stay");

            string u = ClassifierPrompt.UserContent(new string[] { "есть", "ещё" }, "место?");
            TestKit.Ok(u.IndexOf("- есть") >= 0, "earlier messages are listed");
            TestKit.Ok(u.IndexOf("Now: место?") >= 0, "and the one being judged is marked");
            TestKit.Eq(ClassifierPrompt.UserContent(null, "+"), "+",
                "with no history the model sees exactly the whisper");

            // A model answering with a topic he has since deleted must land in
            // the bucket that asks him, never in a stale answer.
            Vocabulary before = Classifier.Active;
            try
            {
                Classifier.Active = gone;
                Verdict verdict;
                TestKit.Ok(ModelClassifier.TryMap("QUESTION:TERMS", out verdict),
                    "the reply still maps");
                TestKit.Eq(verdict.Topic, TopicId.Other,
                    "but a deleted topic becomes Other, not an answer");
            }
            finally { Classifier.Active = before; }
        }

        // ---- the editor window

        private static object Call(object o, string name, params object[] args)
        {
            MethodInfo mi = o.GetType().GetMethod(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (mi == null) throw new Exception("no method " + name);
            return mi.Invoke(o, args);
        }

        private static ShadInput Box(object o, string name)
        {
            FieldInfo fi = o.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic);
            return (ShadInput)fi.GetValue(o);
        }

        private static void Editor()
        {
            TestKit.Suite("Vocabulary: the editor");

            Vocabulary source = Fresh();
            using (VocabEditor dlg = new VocabEditor(source, "level"))
            {
                // It edits a copy: cancelling must not have changed anything.
                Box(dlg, "inpRu").Text = "не трогай оригинал";
                Call(dlg, "Keep");
                TestKit.Eq(source.Find("level").Ru, Vocabulary.Default().Find("level").Ru,
                    "the editor works on a copy, so Cancel really cancels");
                TestKit.Eq(dlg.Result.Find("level").Ru, "не трогай оригинал",
                    "and the copy has the edit");

                // A topic he invents on the spot. "New" first - typing an id
                // over a topic that is on screen is a rename, which is what
                // the next block checks.
                Call(dlg, "ShowTopic", new object[] { "" });
                Box(dlg, "inpId").Text = "discount";
                Box(dlg, "inpWords").Text = "скидк\r\n\r\n  дешевл  ";
                Box(dlg, "inpRu").Text = "скидок нет";
                Box(dlg, "inpEn").Text = "no discounts";
                Call(dlg, "Keep");

                TopicDef made = dlg.Result.Find("discount");
                TestKit.Ok(made != null, "a new topic is created from the id he typed");
                TestKit.Eq(made.Words.Length, 2, "blank lines in the keywords are dropped");
                TestKit.Eq(made.Words[1], "дешевл", "and the rest trimmed");
                TestKit.Eq(made.Ru, "скидок нет", "with his answer");
                TestKit.Ok(dlg.Result.Find("level") != null,
                    "and the topic that was on screen before is still there");

                // Renaming: an id typed over an existing topic moves it.
                Call(dlg, "ShowTopic", new object[] { "reqs" });
                Box(dlg, "inpId").Text = "gear";
                Call(dlg, "Keep");
                TestKit.Ok(dlg.Result.Find("gear") != null, "a topic can be renamed");
                TestKit.Ok(dlg.Result.Find("reqs") == null, "and the old id is gone");
                TestKit.Eq(dlg.Result.Find("gear").Ru, Vocabulary.Default().Find("reqs").Ru,
                    "the rename keeps its answers");

                // A nameless topic is not kept: it could never be matched.
                int before = dlg.Result.Topics.Count;
                Call(dlg, "ShowTopic", new object[] { "" });
                Box(dlg, "inpId").Text = "   ";
                Box(dlg, "inpRu").Text = "ответ в никуда";
                Call(dlg, "Keep");
                TestKit.Eq(dlg.Result.Topics.Count, before, "a topic with no id is not kept");

                // Clearing the id box to retype it must not throw away the
                // answers typed in the same sitting.
                Call(dlg, "ShowTopic", new object[] { "price" });
                Box(dlg, "inpRu").Text = "3 дива, после босса";
                Box(dlg, "inpId").Text = "";
                Call(dlg, "Keep");
                TestKit.Ok(dlg.Result.Find("price") != null, "the topic keeps its id");
                TestKit.Eq(dlg.Result.Find("price").Ru, "3 дива, после босса",
                    "and the edit made beside the blank id survives");

                // Renaming onto an id that already exists must not write this
                // screen's answers onto that other topic.
                Call(dlg, "ShowTopic", new object[] { "price" });
                Box(dlg, "inpId").Text = "level";
                Box(dlg, "inpRu").Text = "это ответ про цену";
                Call(dlg, "Keep");
                TestKit.Ok(dlg.Result.Find("level").Ru != "это ответ про цену",
                    "a clashing rename does not clobber the other topic");
                TestKit.Eq(dlg.Result.Find("price").Ru, "это ответ про цену",
                    "the edit stays on the topic being edited");

                // The word lists round-trip through the one box.
                Call(dlg, "ShowList", new object[] { 0 });
                Box(dlg, "inpList").Text = "пати\r\nподвез";
                Call(dlg, "KeepList");
                TestKit.Eq(dlg.Result.BuyParts.Length, 2, "the buy list is what he typed");
                TestKit.Eq(Classifier.ByWords(dlg.Result, null, "подвезешь?").Label,
                    ChatLabel.Buy, "and it classifies by it");

                // Emptying a list entirely would silence the program.
                Box(dlg, "inpList").Text = "";
                Call(dlg, "KeepList");
                TestKit.Ok(dlg.Result.BuyParts.Length > 0,
                    "an emptied list keeps its words rather than matching nothing");
            }
        }

        // ---- the words the program gained since he last edited his list

        private static void MissingShippedWords()
        {
            TestKit.Suite("Vocabulary: words the program added");

            // Padding and case are how the same word is written twice. Compared
            // raw, "  ПАТИ  " would be offered to a man who already has "пати".
            string[] mine = new string[] { "  ПАТИ  ", "подвез" };
            string[] shipped = new string[] { "пати", "подвез", "своди" };
            string[] miss = Vocabulary.MissingParts(mine, shipped, null);
            TestKit.Eq(miss.Length, 1, "only the word his list really lacks is offered");
            TestKit.Eq(miss.Length == 1 ? miss[0] : "", "своди", "and it is the new one");

            // A word he said no to is gone for good, or it comes back every
            // start and he never learns why.
            TestKit.Eq(Vocabulary.MissingParts(mine, shipped, new string[] { " СВОДИ " }).Length, 0,
                "a declined word is never offered a second time");

            // The same word twice in the shipped list is one offer, not two.
            TestKit.Eq(Vocabulary.MissingParts(new string[0],
                    new string[] { "своди", "СВОДИ", "  своди  " }, null).Length, 1,
                "a duplicate is never offered twice");

            TestKit.Eq(Vocabulary.MissingParts(null, null, null).Length, 0,
                "nothing shipped, nothing to offer");

            // His vocabulary IS the shipped one: it owes him nothing.
            TestKit.Eq(Vocabulary.MissingCount(Fresh(), Vocabulary.Default(), null), 0,
                "a vocabulary equal to the shipped one offers nothing");
            TestKit.Eq(Vocabulary.MissingCount(null, Vocabulary.Default(), null), 0,
                "and a vocabulary that is not there asks for nothing");

            // The profile that found the bug: one list edited by hand, so
            // Pick() keeps it whole and every word the code gained is invisible.
            Vocabulary edited = Fresh();
            edited.BuyWords = new string[] { "го" };
            TestKit.Eq(Vocabulary.MissingCount(edited, Vocabulary.Default(), null),
                Vocabulary.Default().BuyWords.Length - 1,
                "the shipped buy words his own list lacks are counted");
            TestKit.Eq(Vocabulary.MissingCount(edited, Vocabulary.Default(),
                    Vocabulary.Default().BuyWords), 0,
                "declining them all leaves nothing to offer");
        }

        private static void EditorOffersTheNewWords()
        {
            TestKit.Suite("Vocabulary: the editor offers them");

            Vocabulary d = Vocabulary.Default();

            // A saved profile from before this evening: two lists he edited.
            Vocabulary his = Fresh();
            his.BuyWords = new string[] { "го", "+" };
            his.BuyParts = new string[] { "пати", "подвез" };

            using (VocabEditor dlg = new VocabEditor(his, "level", null))
            {
                int owed = Vocabulary.MissingCount(his, d, null);
                TestKit.Ok(owed > 0, "the editor has something to offer");
                TestKit.Eq(Call(dlg, "MissingTotal"), owed,
                    "and it is the count the window shows");

                string shown = (string)Call(dlg, "MissingText");
                TestKit.Ok(shown.IndexOf("ujnjd") >= 0,
                    "the words themselves are on screen before he decides");

                Call(dlg, "AddMissing");

                string[] words = dlg.Result.BuyWords;
                TestKit.Eq(words[0], "го", "his own first entry stays first");
                TestKit.Eq(words[1], "+", "and his second stays second");
                TestKit.Eq(words.Length, d.BuyWords.Length,
                    "the shipped words are appended, not substituted");
                int gos = 0;
                for (int i = 0; i < words.Length; i++) if (words[i] == "го") gos++;
                TestKit.Eq(gos, 1, "a word he already had is not added twice");
                TestKit.Eq(dlg.Result.BuyParts[0], "пати", "his other list keeps its order too");
                TestKit.Ok(dlg.Result.BuyParts.Length > 2, "and gains what it lacked");
                TestKit.Eq(Call(dlg, "MissingTotal"), 0, "after adding, nothing is owed");
            }

            // The other button: never offer these again.
            using (VocabEditor no = new VocabEditor(his, "level", null))
            {
                Call(no, "DeclineMissing");
                TestKit.Ok(no.Declined.Length > 0, "the declined words are remembered");
                TestKit.Eq(Vocabulary.MissingCount(no.Result, d, no.Declined), 0,
                    "and nothing is offered after that");
                TestKit.Eq(no.Result.BuyWords.Length, 2,
                    "declining adds nothing to his lists");
            }

            // A profile that already carries a declined list is offered nothing.
            using (VocabEditor quiet = new VocabEditor(his, "level", AllOf(d)))
            {
                TestKit.Eq(Call(quiet, "MissingTotal"), 0,
                    "a saved decline survives into the next sitting");
            }
        }

        // Every shipped word, as one declined list.
        private static string[] AllOf(Vocabulary v)
        {
            List<string> all = new List<string>();
            all.AddRange(v.BuyParts);
            all.AddRange(v.BuyWords);
            all.AddRange(v.JunkParts);
            all.AddRange(v.ThanksParts);
            all.AddRange(v.ThanksWords);
            all.AddRange(v.ItemParts);
            return all.ToArray();
        }
    }
}
