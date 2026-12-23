using System;
using System.Collections.Generic;
using System.Globalization;

namespace PoeChatMacro
{
    // End-to-end rounds about the PARTY: how it fills, who is counted, what the
    // owner is told, and - as hard as the positive half - what must never be
    // typed, counted or started again. The harness is E2EHarness and the step
    // format is documented above E2EStep in E2EScenarios.cs; this file adds one
    // step of its own ("seen", below) and nothing else.
    //
    // Every name and every word a player says here is invented.
    //
    // Each scenario was first run with its "red:" line - a deliberately wrong
    // expectation - and went red; PCM_E2E_RED=1 runs those lines again.
    internal static class E2EPartyScenarios
    {
        public static void RunAll()
        {
            TestKit.Suite("E2E party: the round's life, through the real window");
            TheSeenStep();

            string station = E2EHarness.StationName();
            if (Environment.UserInteractive)
            {
                TestKit.Skip("every E2E party scenario", "this process is on an interactive window station ("
                    + station + "): the window would open on the owner's desktop - run the suites through "
                    + "tools\\quiet\\quiet.ps1");
                return;
            }

            foreach (E2EScenario sc in Scenarios()) E2EScript.Run(sc, Bugs);
        }

        private static E2EScenario[] Scenarios()
        {
            return new E2EScenario[]
            {
                new E2EScenario("P1. the party fills by the game's own join lines, and he is told once",
                    ThreeByArrivals, false, FillsByArrivals),
                new E2EScenario("P2. an arrival is counted once: the line again, and a leave and a re-join, add nothing",
                    ThreeByArrivals, false, CountedOnce),
                new E2EScenario("P3. a zone change re-counts the party it already has, and announces nothing twice",
                    ThreeByArrivals, false, AfterAZoneChange),
                new E2EScenario("P4. the panel fills the party on its own, and the same reading again says nothing",
                    ThreeOnScreen, false, FillsByThePanel),
                new E2EScenario("P5. the refill tops up a party the game called full and the panel says is not",
                    ThreeOnScreenWithRefill, false, RefillWhileRecruiting),
                new E2EScenario("P6. once the panel has shown a full party, a member leaving must not start the spam again",
                    ThreeOnScreenWithRefill, false, NoRefillAfterAFullParty),
                new E2EScenario("P7. {party} types the panel count while the reading is fresh, and nothing when it is stale",
                    PartyInTheAdvert, false, PartyInTheTypedLine),
                new E2EScenario("P8. the screen outvotes the arrivals while it is fresh, and hands the job back when it stops",
                    ThreeOnScreen, false, TheScreenIsTheBetterWitness)
            };
        }

        // ---------------------------------------------------------------- the settings

        // Only the game decides: three invites stop nothing, so the arrivals and
        // the game's own refusal are the only things that can fill the party.
        private static void ThreeByArrivals(Settings s)
        {
            s.InviteSlots = 3;
            s.InviteOnlyGameFull = true;
        }

        // The same, with the owner's "count the party off the screen" ticked. The
        // panel geometry is deliberately left uncalibrated: PanelReady is then
        // false, so the live poll never copies this station's screen, and the
        // "seen" step supplies the reading that poll would have produced.
        private static void ThreeOnScreen(Settings s)
        {
            ThreeByArrivals(s);
            s.ScreenOn = true;
        }

        private static void ThreeOnScreenWithRefill(Settings s)
        {
            ThreeOnScreen(s);
            s.ResumeOnLeave = true;
        }

        // {party} written into the advert step, and a fast cycle so that four
        // adverts are typed in about a second.
        private static void PartyInTheAdvert(Settings s)
        {
            s.InviteSlots = 5;
            s.InviteOnlyGameFull = true;
            s.ScreenOn = true;
            s.Steps = "{cmd} {t} {lang}|120\r\n{tag}{msg} {party}|120";
            s.CycleDelayMs = 120;
        }

        // The program's bugs these scenarios found. A "known" step names one; it
        // is reported, never counted, and fails the day it passes.
        private static readonly Dictionary<string, string> Bugs = new Dictionary<string, string>
        {
            {
                "party-refill-after-full",   // FIXED 2026-12-23 in fd2170a; kept for the record
                "the refill re-opens a round whose party has ALREADY been full: InviteEngine.SeeParty re-opens on "
                + "any count below the slots while \"Refill when somebody leaves\" and runOn hold, and nothing "
                + "remembers that the panel once showed a full party - so a member stepping out of the zone during "
                + "the carry clears PartyFull, hands the invite budget back (InvitesSent = count) and raises "
                + "ResumeCycle, which ResumeMacro turns into a new sender thread and the trade-chat spam comes back "
                + "(InviteEngine.SeeParty, MainForm.Typing.cs ResumeMacro). His decision of 2026-12-23, off his own "
                + "journal of that night: once the party has been full, do not recruit again. PartyPanelTests' "
                + "\"two is news: the round re-opens, once\" pins the OLD behaviour and has to go with the fix"
            }
        };

        // ------------------------------------------------------------------ P1
        //
        // The client writes an arrival as ": <name> has joined the area." - the
        // one usable signal in Client.txt - and the engine counts it only for a
        // name it invited itself. With "only the game decides" on, three invites
        // stop nothing: the three people who walked in are what fills the party.

        private static readonly string[] FillsByArrivals =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "log       @From Buyer2: +",
            "typed     /invite Buyer2                   within 4000",
            "log       @From Buyer3: +",
            "typed     /invite Buyer3                   within 4000",
            "// three invites out, and nothing stopped: the invites are not the party",
            "nojournal CYCLE stop asked",
            "log       : Buyer1 has joined the area.",
            "journal   PARTY arrived Buyer1 arrived=1 screen=none   within 4000",
            "log       : Buyer2 has joined the area.",
            "journal   PARTY arrived Buyer2 arrived=2 screen=none   within 4000",
            "// two of three: he is not told anything yet",
            "nojournal PARTY filled",
            "log       : Buyer3 has joined the area.",
            "red:      journal PARTY filled sec=-1      within 1500",
            "journal   PARTY filled sec=                within 4000",
            "journal   CYCLE stop: Party full - 3 in the party.   within 4000",
            "stopped                                    within 4000",
            "status    Party full - 3 in the party.     within 2000",
            "field     engine.Arrived = 3",
            "field     engine.PartyFull = True",
            "// the game refuses an invite he sent by hand. The party is already",
            "// known full, so he is not told a second time and nothing stops twice.",
            "mark",
            "log       : Failed to send invitation because your party is already full.",
            "log       @From Probe1: zzz",
            "journal   CHAT Probe1: zzz                 within 4000",
            "nojournal PARTY filled",
            "nojournal CYCLE stop asked",
            "quiet                                      for 600"
        };

        // ------------------------------------------------------------------ P2
        //
        // The negative half of the arrival count. The client repeats "has joined
        // the area" for everybody already in the party whenever anyone loads a
        // zone, and a player who steps out and walks back in writes it again -
        // neither may move the tally.

        private static readonly string[] CountedOnce =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "log       : Buyer1 has joined the area.",
            "journal   PARTY arrived Buyer1 arrived=1   within 4000",
            "field     engine.Arrived = 1",
            "// the same line again",
            "log       : Buyer1 has joined the area.",
            "log       @From Probe1: zzz",
            "journal   CHAT Probe1: zzz                 within 4000",
            "red:      field engine.Arrived = 2",
            "field     engine.Arrived = 1",
            "// the journal did see the repeat - the tally is what stayed still",
            "journal   PARTY arrived Buyer1 arrived=1   within 2000",
            "// he steps out of the zone and walks back in",
            "log       : Buyer1 has left the area.",
            "journal   PARTY left Buyer1 arrived=1      within 4000",
            "log       : Buyer1 has joined the area.",
            "log       @From Probe2: zzz",
            "journal   CHAT Probe2: zzz                 within 4000",
            "field     engine.Arrived = 1",
            "nojournal CYCLE stop asked",
            "count     /invite Buyer1 = 1",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ P3
        //
        // He takes the full party into a map. The client writes the zone load and
        // then an arrival for every single member, which is why the tally is
        // cleared on a load: without that it would double. What must NOT happen
        // is a second "party full" - it is the same party it was a moment ago.

        private static readonly string[] AfterAZoneChange =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "log       @From Buyer2: +",
            "typed     /invite Buyer2                   within 4000",
            "log       @From Buyer3: +",
            "typed     /invite Buyer3                   within 4000",
            "log       : Buyer1 has joined the area.",
            "log       : Buyer2 has joined the area.",
            "log       : Buyer3 has joined the area.",
            "journal   PARTY filled sec=                within 4000",
            "stopped                                    within 4000",
            "field     engine.Arrived = 3",
            "mark",
            "// the zone load",
            "log       Generating level 80 area \"G2_13\" with seed 1",
            "log       @From Probe1: zzz",
            "journal   CHAT Probe1: zzz                 within 4000",
            "red:      field engine.Arrived = 3",
            "field     engine.Arrived = 0",
            "// and the client re-announcing the party it already has",
            "log       : Buyer1 has joined the area.",
            "log       : Buyer2 has joined the area.",
            "log       : Buyer3 has joined the area.",
            "log       @From Probe2: zzz",
            "journal   CHAT Probe2: zzz                 within 4000",
            "field     engine.Arrived = 3",
            "field     engine.PartyFull = True",
            "nojournal PARTY filled",
            "nojournal CYCLE stop asked",
            "quiet                                      for 600"
        };

        // ------------------------------------------------------------------ P4
        //
        // Nobody wrote and nobody was invited: the owner filled the party himself
        // and the panel is the only witness there is. The poll hands the engine
        // every readable frame, so the unchanged reading that follows must ask
        // for nothing - that loop (resume, invite, refusal, resume) was a real
        // one.

        private static readonly string[] FillsByThePanel =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "field     engine.Seen = -1",
            "seen      3",
            "field     engine.Seen = 3",
            "red:      journal CYCLE stop: Party full - 3 in the party.   within 1500",
            "journal   CYCLE stop: Party full - 3 on screen.   within 4000",
            "journal   PARTY filled sec=                within 4000",
            "stopped                                    within 4000",
            "status    Party full - 3 on screen.        within 2000",
            "// nobody walked in as far as the log is concerned",
            "field     engine.Arrived = 0",
            "mark",
            "// the same three, twice more",
            "seen      3",
            "seen      3",
            "log       @From Probe1: zzz",
            "journal   CHAT Probe1: zzz                 within 4000",
            "nojournal PARTY filled",
            "nojournal CYCLE stop asked",
            "quiet                                      for 600",
            "// a buyer who writes now is written down, not invited",
            "log       @From Buyer4: +",
            "journal   DECIDE action=queued             within 4000",
            "nojournal INVITE sent Buyer4",
            "count     /invite Buyer4 = 0"
        };

        // ------------------------------------------------------------------ P5
        //
        // The half of the refill that has to survive the fix P6 asks for, and the
        // reason the feature exists at all: a claimed full party is not a full
        // one. The game refuses an invite - which is its own word for "full" -
        // while the panel, the thing that counts actual rows, says one of three.
        // The round goes back to recruiting with the budget the panel proves.
        //
        // The difference from P6 is which witness said "full": here the claim is
        // the game's and the panel contradicts it; there the PANEL itself showed
        // a full party, which is the case his rule closes.

        private static readonly string[] RefillWhileRecruiting =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "log       @From Buyer2: +",
            "typed     /invite Buyer2                   within 4000",
            "field     engine.InvitesSent = 2",
            "// the game refuses the next invite he sends by hand",
            "log       : Failed to send invitation because your party is already full.",
            "journal   CYCLE stop: The game says the party is full.   within 4000",
            "stopped                                    within 4000",
            "field     engine.PartyFull = True",
            "// that stop gave the owner his clipboard back, which is what makes the next two lines matter",
            "field     clipboardBorrowed = False",
            "mark",
            "// the panel disagrees: one of three, so two slots are really free",
            "seen      1",
            "journal   CYCLE resume: resume - 1 of 3 on screen.   within 4000",
            // A resume has to start a whole new sender thread before it can type, and on a
            // machine with other suites running that took longer than four seconds more than
            // once. Every limit here is an upper bound, never a measurement of how fast the
            // program is: this one is generous on purpose, and the step still fails if the
            // resume types nothing at all.
            "typed     *                                within 20000",
            // The refill borrows the clipboard as a Start does, and for the same reason: its adverts paste
            // through it. It used to come free - the old ResumeMacro ended in LaunchWorker, whose first
            // line is StashClipboard - and the rewrite onto Sender.Resume() stashed nothing, so every
            // refill typed adverts over whatever the owner had copied and never gave it back.
            "red:      field clipboardBorrowed = False",
            "field     clipboardBorrowed = True",
            "field     engine.PartyFull = False",
            "red:      field engine.InvitesSent = 2",
            "field     engine.InvitesSent = 1",
            "// so another buyer is invited instead of being written down",
            "log       @From Buyer3: +",
            "typed     /invite Buyer3                   within 4000",
            "field     engine.InvitesSent = 2",
            "press     btnStop",
            "stopped                                    within 4000",
            "// and given back once, at the stop, as it always was",
            "field     clipboardBorrowed = False"
        };

        // ------------------------------------------------------------------ P6
        //
        // His own journal of 2026-12-23: the party filled at 01:53, the spam
        // stopped by itself, at 01:55 somebody stepped out of the zone - and the
        // refill started the spam again, with him already carrying. Asked what
        // the refill should do after the party has once been full, he said:
        // "Больше не добирать". The program still does, which is the KNOWN
        // FAILURE below.

        private static readonly string[] NoRefillAfterAFullParty =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "seen      3",
            "journal   CYCLE stop: Party full - 3 on screen.   within 4000",
            "journal   PARTY filled sec=                within 4000",
            "stopped                                    within 4000",
            "red:      field engine.PartyFull = False",
            "field     engine.PartyFull = True",
            "// he goes to carry, and one of the three steps out of the zone",
            "mark",
            "seen      2",
            // Fixed the same night, in the merge this file landed in: the engine now
            // remembers that the round has been full, counted, and the refill refuses
            // from then on (fd2170a). The mark came off; the scenario stays as the
            // end-to-end guard of his own journal.
            "quiet                                     for 1500"
        };

        // ------------------------------------------------------------------ P7
        //
        // {party} is the only thing in a typed line that speaks for the party, and
        // it speaks only while the panel is still being read: a count from a
        // minute ago is worse than none, because a buyer reads it as now.

        private static readonly string[] PartyInTheTypedLine =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "// no reading yet: the advert says nothing about the party",
            "typed     $WTS e2e advert                  within 4000",
            "seen      2",
            "field     engine.Seen = 2",
            "typed     $WTS e2e advert 2/5              within 6000",
            "mark",
            "red:      typed $WTS e2e advert            within 4000",
            "typed     $WTS e2e advert 2/5              within 6000",
            "count     $WTS e2e advert = 0",
            "// the game goes to exclusive fullscreen and the readings stop",
            "seen      2 stale",
            "typed     $WTS e2e advert                  within 6000",
            "mark",
            "typed     $WTS e2e advert                  within 6000",
            "count     $WTS e2e advert 2/5 = 0",
            "count     $WTS e2e advert {party} = 0",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ P8
        //
        // The arrival tally only grows: two people who walked in and left again
        // are still two arrivals. So while the panel is being read the panel
        // decides, and the tally is only the backstop - one that has to come
        // back the moment the readings stop, or alt-tabbing for the rest of the
        // round would take it down with them.

        private static readonly string[] TheScreenIsTheBetterWitness =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "log       @From Buyer2: +",
            "typed     /invite Buyer2                   within 4000",
            "log       @From Buyer3: +",
            "typed     /invite Buyer3                   within 4000",
            "// the panel says one: two of the three walked in and walked out",
            "seen      1",
            "log       : Buyer1 has joined the area.",
            "log       : Buyer2 has joined the area.",
            "log       : Buyer3 has joined the area.",
            "journal   PARTY arrived Buyer3 arrived=3 screen=1   within 4000",
            "field     engine.Arrived = 3",
            "// three arrivals and the party is not full: the screen outvoted them",
            "red:      journal CYCLE stop asked         within 1500",
            "nojournal CYCLE stop asked",
            "nojournal PARTY filled",
            "// the readings stop, and the tally is the only witness left",
            "seen      2 stale",
            "log       @From Buyer4: +",
            "typed     /invite Buyer4                   within 4000",
            "log       : Buyer4 has joined the area.",
            "journal   CYCLE stop: Party full - 4 in the party.   within 4000",
            "journal   PARTY filled sec=                within 4000",
            "stopped                                    within 4000"
        };

        // ================================================================ the step this file adds
        //
        //   seen <n>          a readable frame of the party panel showed n people, now
        //   seen <n> stale    the same, and it is the LAST one: the readings have
        //                     stopped for longer than InviteEngine.ScreenTrustSeconds
        //                     (he alt-tabbed, the game went exclusive fullscreen,
        //                     or he unticked the box)
        //
        // Why the step exists. MainForm.PollPanel is the program's only road from
        // the screen to the engine, and at this commit nothing can put a picture
        // in front of it: ScreenGrab.GreyStrip copies the real screen and its
        // hook only listens (E2EHarness.ShowFrame says exactly that). The quiet
        // runner's station shows a blank desktop, which PartyPanel.Count reads as
        // "I cannot tell" - so the live road ends there, and no scenario could
        // ever see a party on the panel.
        //
        // So this step joins that road where the picture has already become a
        // number, and walks the rest of it exactly as PollPanel does: the count
        // into screenSeen, engine.SeeParty under the form's engineLock with the
        // form's own runOn, every action back out through ApplyInviteAction, and
        // the panes refreshed. It also stands at the two gates that decide
        // whether the poll would have got this far at all - the owner's switch
        // and a live round - so a scenario cannot ask for a reading the program
        // would never have taken.
        //
        // What it does NOT reproduce is the half above it: the grab, the
        // alignment search, PartyPanel.Count and the SCREEN journal line. Those
        // are pinned elsewhere, on measured frames and on the form's own source
        // (PartyPanelTests: the measured frame, "the same reading again is not
        // news", "the poller hands over every reading").
        internal static string Seen(E2EHarness h, string arg)
        {
            int count;
            bool stale;
            string why = ReadSeen(arg, out count, out stale);
            if (why.Length > 0) return why;

            MainForm form = E2EHarness.F(h, "form") as MainForm;
            if (form == null) return "the window is gone";
            if (!(bool)E2EHarness.F(form, "screenOn"))
                return "\"count the party off the screen\" is off: the poll would never have read the panel";
            if (!(bool)E2EHarness.Call(form, "RoundLive"))
                return "no round is live: PollPanel leaves before it looks at the screen";

            InviteEngine engine = E2EHarness.F(form, "engine") as InviteEngine;
            if (engine == null) return "the window has no engine";

            DateTime now = DateTime.UtcNow;
            if (stale) now = now.AddSeconds(-(InviteEngine.ScreenTrustSeconds + 1.0));
            bool runOn = (bool)E2EHarness.F(form, "runOn");

            E2EHarness.SetF(form, "screenSeen", count);
            List<InviteAction> acts;
            lock (E2EHarness.F(form, "engineLock")) { acts = engine.SeeParty(count, now, runOn); }
            for (int i = 0; i < acts.Count; i++) E2EHarness.Call(form, "ApplyInviteAction", acts[i]);
            if (acts.Count > 0) E2EHarness.Call(form, "PostInviteRefresh");
            return "";
        }

        // "<n>" or "<n> stale". "" when it reads; else what is wrong with it,
        // so a mistyped step says so instead of quietly reading as zero.
        internal static string ReadSeen(string arg, out int count, out bool stale)
        {
            count = 0;
            stale = false;
            string[] words = (arg ?? "").Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || words.Length > 2)
                return "\"seen\" wants \"seen <n>\" or \"seen <n> stale\", not \"" + (arg ?? "") + "\"";
            if (!int.TryParse(words[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out count) || count < 0)
                return "\"" + words[0] + "\" is not a number of people in the party";
            if (words.Length == 2)
            {
                if (words[1] != "stale")
                    return "the only word \"seen <n>\" takes after the count is \"stale\", not \"" + words[1] + "\"";
                stale = true;
            }
            return "";
        }

        // ================================================================ the step's own test
        //
        // The scenarios prove that "seen" reaches the engine (they read
        // engine.Seen back out of the window). This proves the rest of it: that
        // the compiler knows the verb, that its argument is read the way the
        // scenarios write it, that a mistyped one is refused rather than read as
        // zero - and that every scenario in this file compiles in both rounds and
        // carries the red line it was first run with.
        private static void TheSeenStep()
        {
            string error;
            E2EStep one = E2EStep.Parse("seen 3", out error);
            TestKit.Check(one != null && error.Length == 0, "\"seen 3\" is a step the scenario compiler knows", error);
            if (one != null)
            {
                TestKit.Eq(one.Verb, "seen", "its verb");
                TestKit.Eq(one.Arg, "3", "and its whole argument");
            }
            E2EStep two = E2EStep.Parse("seen 2 stale", out error);
            TestKit.Check(two != null && error.Length == 0 && two.Arg == "2 stale",
                "and so is \"seen 2 stale\"", error);

            int n;
            bool stale;
            TestKit.Eq(ReadSeen("3", out n, out stale), "", "\"3\" reads");
            TestKit.Eq(n, 3, "as three people in the party");
            TestKit.Ok(!stale, "whose reading is fresh");
            TestKit.Eq(ReadSeen("2 stale", out n, out stale), "", "\"2 stale\" reads");
            TestKit.Eq(n, 2, "as two people in the party");
            TestKit.Ok(stale, "whose reading has aged past the trust window");
            TestKit.Eq(ReadSeen("0", out n, out stale), "", "and \"0\" is a reading like any other");
            TestKit.Ok(ReadSeen("three", out n, out stale).Length > 0, "a word that is not a number is refused");
            TestKit.Ok(ReadSeen("-1", out n, out stale).Length > 0, "and so is a count below zero");
            TestKit.Ok(ReadSeen("2 old", out n, out stale).Length > 0, "and a second word that is not \"stale\"");
            TestKit.Ok(ReadSeen("2 stale 2", out n, out stale).Length > 0, "and a third word of any kind");
            TestKit.Ok(ReadSeen("", out n, out stale).Length > 0, "and no argument at all");

            // The scenarios themselves: a step that does not parse would
            // otherwise be found only by the one run that reaches it.
            int reds = 0, knowns = 0;
            foreach (E2EScenario sc in Scenarios())
            {
                string why;
                TestKit.Check(E2EScript.Compile(sc.Lines, false, out why) != null,
                    sc.Title.Substring(0, 3) + " the steps read", why);
                TestKit.Check(E2EScript.Compile(sc.Lines, true, out why) != null,
                    sc.Title.Substring(0, 3) + " and so does its red round", why);

                int mine = 0;
                foreach (string raw in sc.Lines)
                {
                    string t = raw.Trim();
                    if (t.StartsWith("red:", StringComparison.Ordinal)) { mine++; reds++; continue; }
                    if (!t.StartsWith("known ", StringComparison.Ordinal)) continue;
                    knowns++;
                    int colon = t.IndexOf(':');
                    string bug = colon < 0 ? "" : t.Substring(6, colon - 6).Trim();
                    bool known = Bugs.ContainsKey(bug);
                    TestKit.Check(known, sc.Title.Substring(0, 3) + " its \"known\" step names a bug",
                        known ? "" : "no bug \"" + bug + "\" in this file's table");
                }
                TestKit.Check(mine > 0, sc.Title.Substring(0, 3) + " carries a red line of its own",
                    mine > 0 ? "" : "no \"red:\" line: nothing proves this scenario can fail");
            }
            TestKit.Check(reds >= 8, "every scenario in this file has its red line", reds + " red line(s)");
            // P6's mark came off the night it was written: the refill bug it found was
            // fixed in the same merge (fd2170a), and a "known" step fails the day it
            // passes. The file is allowed to carry none, and must never carry one that
            // does not name a bug in the table above - which the loop has just checked.
            TestKit.Check(knowns == 0, "no stale known-failure mark is left in this file",
                knowns + " known step(s)");
        }
    }
}
