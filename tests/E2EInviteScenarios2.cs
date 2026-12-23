using System;
using System.Collections.Generic;

namespace PoeChatMacro
{
    // End-to-end rounds about ONE thing: what happens to an invite the engine
    // decided on while the spam cycle was stopped. The whisper, the decision,
    // the queue, the restart and the typing are all the real window's; only the
    // "aged" step below reaches in, and only because a line cannot be made two
    // minutes old by waiting two minutes.
    //
    // The coverage critic put it first by what it costs the owner: he presses
    // Stop and goes to carry, a buyer writes "+", nothing is typed - and the
    // next Start used to type that invite before its first advert, at a buyer
    // who asked a minute ago, without counting it against the round's slots.
    // A round now types only what that round decided: pressing Start drops
    // whatever the last one left in the queue and says how much
    // (MainForm.Typing.cs DropQueuedLines).
    //
    // Named Q1..Q3 (Q for the send queue), not 8..10: another file of this wave
    // numbers its own scenarios and two "8." in one run would read as one.
    //
    // Every name here is invented. Each scenario was first run with its "red:"
    // line - a deliberately wrong expectation - and went red; PCM_E2E_RED=1 runs
    // those lines again.
    internal static class E2EInviteScenarios2
    {
        public static void RunAll()
        {
            TheAgedStep();

            TestKit.Suite("E2E: the invite that waits in the send queue");
            if (Environment.UserInteractive)
            {
                TestKit.Skip("every queue scenario", "this process is on an interactive window station ("
                    + E2EHarness.StationName() + "): the window would open on the owner's desktop - run the "
                    + "suites through tools\\quiet\\quiet.ps1");
                return;
            }

            foreach (E2EScenario sc in Scenarios()) E2EScript.Run(sc, Bugs);
        }

        private static E2EScenario[] Scenarios()
        {
            return new E2EScenario[]
            {
                new E2EScenario("Q1. a '+' heard after Stop spends a slot and waits in the queue; the next round "
                    + "drops it, advertises first, and invites him only if he asks again", null, false, HeardAfterStop),
                new E2EScenario("Q2. what the next Start does with the line the stopped round left behind",
                    null, false, WhatStartShouldDo),
                new E2EScenario("Q3. past ninety seconds that line is dropped by the queue's own ageing, while a "
                    + "fresh one beside it lives until Start", null, false, PastNinetySeconds),
                new E2EScenario("Q4. a line that ages out under a running round is reported by the program "
                    + "itself, not only when something asks the queue how long it is", null, false,
                    AgedUnderARunningRound)
            };
        }

        // The program's bug these scenarios found. Its "known" step came off
        // with the fix - a mark fails the day it passes - and the entry is kept
        // for the record, with what the fix was and what it deliberately left.
        private static readonly Dictionary<string, string> Bugs = new Dictionary<string, string>
        {
            {
                "start-types-the-old-queue",    // FIXED: MainForm.Typing.cs DropQueuedLines, called by StartMacro
                "Stop leaves the send inbox as it is and the next Start types what is in it. StopAll says the "
                + "watcher may keep reading because \"Anything queued meanwhile ages out on its own\" - but "
                + "nothing clears the inbox and nothing ages before InboxMaxAgeMs (90 s), so an /invite the "
                + "engine decided on after Stop is typed by the next round, ahead of its first advert, at a "
                + "buyer who asked a minute ago and may well have left. Worse, StartMacro's NewRound has set "
                + "InvitesSent back to 0 by then, so the round that types that invite does not count it: with "
                + "the cap at five it can still send five more, which is a sixth man invited into a party of "
                + "five (MainForm.Typing.cs StopAll, StartMacro, DrainInbox, PruneInboxLocked; InviteEngine.cs "
                + "NewRound). Fixed by dropping the queue where the round's own bookkeeping is cleared: "
                + "StartMacro calls DropQueuedLines beside engine.NewRound, journals how many lines went and "
                + "says so on the status line. The other half of \"a Stop means stop\" - DrainInbox typing what "
                + "was queued BEFORE the press, because it never looks at workerRunning - is a bug of its own "
                + "(\"stop-types-queued\", tests\\E2EScenarios.cs scenario 5b) and is untouched here."
            }
        };

        // ------------------------------------------------------------------ Q1
        //
        // The whole chain is the window's own: its watcher reads the whisper,
        // its classifier labels it, its engine spends the slot, its sender types
        // what the queue holds. The scenario only writes log lines and presses
        // the two buttons the owner presses.
        //
        // What it costs him, step by step: the slot IS spent while he is stopped
        // (the engine hears every whisper, which is what lets him read who asked),
        // the line waits, nothing is typed - and the next Start drops it instead
        // of typing it at a man the program has already heard leave the zone. He
        // is invited then only by asking again, and that invite is counted: one
        // "+", one /invite, one slot, never twice over.

        private static readonly string[] HeardAfterStop =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "press     btnStop",
            "stopped                                    within 4000",
            "// he is done spamming; a buyer writes '+' a second later",
            "mark",
            "log       @From Buyer7: +",
            "journal   INVITE sent Buyer7               within 4000",
            "queued    1                                within 2000",
            "field     engine.InvitesSent = 1",
            "// with the sender gone nothing types it, and that much is right",
            "quiet                                      for 1200",
            "red:      count /invite Buyer7 = 1",
            "count     /invite Buyer7 = 0",
            "// the program itself hears the buyer give up and walk out of the zone",
            "log       : Buyer7 has left the area.",
            "journal   PARTY left Buyer7                within 4000",
            "// then he starts a new round, inside the ninety seconds a queued line lives",
            "mark",
            "press     btnStart",
            "// the line the stopped round left behind goes with that round. The status",
            "// line says so too, and is not read here: the sender's first advert is",
            "// about to overwrite it, and a reading that may be a millisecond late",
            "// proves nothing. The journal keeps it.",
            "journal   CYCLE dropped 1 queued line(s) from the last round   within 4000",
            "// so the new round's first line is its own advert, not an invite",
            "next      /trade 1 en                      within 4000",
            "field     engine.InvitesSent = 0",
            "settle                                     within 4000",
            "count     /invite Buyer7 = 0",
            "// and the player the program was told had left is typed at only if he asks again",
            "log       @From Buyer7: +",
            "typed     /invite Buyer7                   within 4000",
            "count     /invite Buyer7 = 1",
            "field     engine.InvitesSent = 1",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ Q2
        //
        // The same run, said the other way round: this is what the owner is
        // promised, in one step. It was the known failure of this file until
        // StartMacro began dropping the queue; the mark came off with the fix.

        private static readonly string[] WhatStartShouldDo =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "press     btnStop",
            "stopped                                    within 4000",
            "mark",
            "log       @From Runner2: +",
            "journal   INVITE sent Runner2              within 4000",
            "red:      queued 2                         within 1000",
            "queued    1                                within 2000",
            "// the new round, inside the ninety seconds",
            "mark",
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "settle                                     within 4000",
            "// StopAll's own promise, kept: nothing the stopped round left behind",
            "// is typed by this one - it went when Start was pressed",
            "count     /invite Runner2 = 0",
            "queued    0                                within 2000",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ Q3
        //
        // The positive control for Q1 and Q2, end to end: the same line, two
        // minutes old, IS dropped by the queue's own ageing - so the queue is
        // not simply never pruned - while the fresh invite beside it lives on
        // until Start. Without this the two above would only say "the queue
        // survives", with no reading that distinguishes a 90-second window from
        // no ageing at all.
        //
        // Two numbers carry it. The inbox reads 1 after two lines were handed
        // to it: 2 would mean nothing ages, 0 that everything goes. And the
        // round's own drop says 1 as well - the aged one was already gone when
        // Start was pressed, so the two mechanisms are told apart by count and
        // not by the same reading twice.

        private static readonly string[] PastNinetySeconds =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "press     btnStop",
            "stopped                                    within 4000",
            "mark",
            "// what a stopped round left behind two minutes ago, and a '+' heard just now",
            "aged      /invite Seller3",
            "log       @From Buyer8: +",
            "journal   INVITE sent Buyer8               within 4000",
            "red:      queued 2                         within 1000",
            "queued    1                                within 2000",
            "status    queued line(s) went stale and were dropped.   within 4000",
            "// the new round types neither: the fresh one goes with the round that",
            "// decided it, and the count says the aged one had already gone",
            "press     btnStart",
            "journal   CYCLE dropped 1 queued line(s) from the last round   within 4000",
            "next      /trade 1 en                      within 4000",
            "settle                                     within 4000",
            "count     /invite Buyer8 = 0",
            "count     /invite Seller3 = 0",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ Q4
        //
        // Who tells him. The sentence has always been the form's InboxCount, and InboxCount was called by
        // the sender's loop (ServeInbox). The loop is the core's now and prunes inside its own pass, which
        // said nothing - and nothing in the program calls InboxCount any more, so a line he had watched
        // queue up left the queue with no word of it in the journal, on the status line or anywhere else.
        //
        // Q3's own "status" step passes either way and is not the proof: the "queued" step above it calls
        // the form's InboxCount through the harness, and that call posts the sentence itself. This one
        // touches nothing but the queue and then reads the JOURNAL, which no step of this suite writes.

        private static readonly string[] AgedUnderARunningRound =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "mark",
            "// a line already two minutes old, handed to the queue of a round that IS running",
            "aged      /invite Seller4",
            "red:      nojournal CYCLE queued line(s) went stale and were dropped.",
            "journal   CYCLE 1 queued line(s) went stale and were dropped.   within 8000",
            "// and the line itself never reaches the game",
            "count     /invite Seller4 = 0",
            "queued    0                                within 2000",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ the step this area adds
        //
        // "aged <line>" is the one step no other area needs: it hands the
        // window's own send queue a line stamped two minutes ago, through the
        // overload MainForm keeps for the suites ("ageing cannot be proven
        // without handing the queue a line that is already old"). No other verb
        // can do it - "log" is always read now, and the alternative is a
        // ninety-second scenario.
        //
        // Its own test is here; what it does is proven by Q3, where the line it
        // queues is the one the prune drops and the fresh line beside it is not.
        private static void TheAgedStep()
        {
            TestKit.Suite("E2E: the \"aged\" step");
            string error;
            List<E2EStep> steps = E2EScript.Compile(
                new string[] { "// a comment", "aged /invite Seller3" }, false, out error);
            TestKit.Check(steps != null, "the compiler takes \"aged\"", error);
            if (steps == null) return;
            TestKit.Eq(steps.Count, 1, "one step, the comment dropped");
            TestKit.Eq(steps[0].Verb, "aged", "the verb");
            TestKit.Eq(steps[0].Arg, "/invite Seller3", "the whole line is its argument");
            TestKit.Eq(steps[0].Ms, -1, "and it carries no limit: it waits for nothing");

            // Red mode must be able to replace it like any other step, or a
            // scenario built around it could never be proved able to fail.
            List<E2EStep> red = E2EScript.Compile(
                new string[] { "red: queued 2 within 1000", "aged /invite Seller3" }, true, out error);
            TestKit.Check(red != null, "a red line in front of it compiles", error);
            if (red == null) return;
            TestKit.Eq(red.Count, 1, "one step in red mode");
            TestKit.Eq(red[0].Verb, "queued", "and it is the red line, not the aged one");
        }
    }
}
