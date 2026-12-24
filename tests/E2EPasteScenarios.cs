// End-to-end rounds for the owner's two pastes (backlog from the field, items 1 and 2), offline.
//
// WHY THIS FILE EXISTS. Both pastes shipped with a wiring suite (tests\PasteWiringTests.cs) that was
// GREEN while neither paste could ever have been TYPED: every line went into the sender as an
// Engine line, and an Engine line with no job desired is only served while "type when stopped" is
// ticked - which it is not on a default profile. Both pastes are said AFTER the thing that stopped
// the cycle, so on the owner's own profile both were dead. The suite proved the line reached the
// QUEUE and stopped there, and that is exactly the distance the defect lived in.
//
// So every scenario here ends at the SINK - what the sender was asked to type into the game - and
// never at a queue. "count %* = N" is the shape that does it: the cycle's own lines are "/trade N en"
// and "$<advert>", so a line in the PARTY channel is a paste's line and nothing else, and the count
// says how many of them really went out.
//
// Everything the owner touches is touched through the real control: the Pastes section is opened by
// its tab, both boxes are TICKED BY THEIR CAPTION, and the delay is written into the real numeric.
// A row that was never wired to its mirror field fails here, in the scenario, and not in a unit test
// that sets the field itself.
//
// Every name is invented. The boss lines logged below are the SHIPPED fragments
// (Pastes.BossLinesDefault), wrapped in sentences of our own - no line of a real kill is in this
// file, and no real player name.
//
// Each scenario was first run with its "red:" line - a deliberately wrong expectation - and went
// red; PCM_E2E_RED=1 runs those lines again.

using System;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal static class E2EPasteScenarios
    {
        // ---------------------------------------------------------------- what the program says

        // The built-in briefing and the built-in boss line, as the chat messages they are cut into
        // (Pastes.PartyFullDefault and Pastes.BossDeadDefault through Pastes.PartyLines). Spelled out
        // rather than computed: a scenario that built its expectation from the same constant the
        // program cuts would pass on any cutting at all.
        private const string Brief1 = "%Пати собрана, погнали!";
        private const string Brief2 = "%Новичкам: от вас ничего не требуется, просто идите за мной и не умирайте.";
        private const string Brief3 = "%Если умрёте - ждите у входа, заберу.";
        private const string Brief4 = "%Оплата после захода, цену вы уже знаете.";
        private const string Boss1 = "%Босс упал, можно заходить!";
        private const string Boss2 = "%Заходите по одному, не толпитесь.";
        private const string Boss3 = "%Жду всех внутри.";

        // The captions the owner clicks. Word for word from Page.SettingsPastes.cs: a rename goes red
        // here instead of silently ticking nothing.
        private const string BriefBox = "click     Say the briefing when the party fills";
        private const string BossBox = "click     Say this when the boss dies (one sentence a line)";

        public static void RunAll()
        {
            TestKit.Suite("E2E pastes: the briefing and the boss line, as far as the sender");
            string station = E2EHarness.StationName();
            if (Environment.UserInteractive)
            {
                TestKit.Skip("every E2E paste scenario", "this process is on an interactive window station ("
                    + station + "): the window would open on the owner's desktop - run the suites through "
                    + "tools\\quiet\\quiet.ps1");
                return;
            }
            foreach (E2EScenario sc in Scenarios()) E2EScript.Run(sc, Bugs);
        }

        private static readonly System.Collections.Generic.Dictionary<string, string> Bugs
            = new System.Collections.Generic.Dictionary<string, string>();

        private static E2EScenario[] Scenarios()
        {
            return new E2EScenario[]
            {
                new E2EScenario("P1. the party fills on a default profile: the stop is read first, then every sentence of the briefing is TYPED",
                    Fills, false, BriefingAfterTheStop),
                new E2EScenario("P2. the same with the delay set to 0: still the stop first, then the briefing",
                    Fills, false, BriefingWithNoDelay),
                new E2EScenario("P3. the boss dies with the cycle already stopped - which is the only state it ever fires in",
                    null, false, BossWithTheCycleStopped),
                new E2EScenario("P4. the hideout hourglass and a failed trial type nothing; the death line still does",
                    null, false, OnlyTheDeathLineFires),
                new E2EScenario("P5. the owner cannot press Stop while the briefing waits - the button is disabled - and it is typed",
                    Fills, false, StopIsOutOfReachWhileItWaits),
                new E2EScenario("P6. a new round while the briefing is waiting: it is never typed in that round",
                    Fills, false, ANewRoundDropsTheBriefing),
                new E2EScenario("P7. both boxes emptied by the owner: nothing is typed and the journal says why",
                    Fills, false, AnEmptyBoxSaysSo)
            };
        }

        // Three slots and "the invites alone never stop the round", so the party fills on the
        // ARRIVALS - the one path that raises PartyFilled with the engine's own stop in front of it.
        // Nothing else is changed: "type when stopped" stays off, which is the default profile the
        // shipped pastes were dead on.
        private static void Fills(Settings s)
        {
            s.InviteSlots = 3;
            s.InviteOnlyGameFull = true;
        }

        // ------------------------------------------------------------------ P1

        // The scenario the shipped wiring tests passed while the feature was dead: a default profile,
        // the briefing ticked, "type when stopped" NOT ticked, the delay left at its shipped 3 s.
        //
        // The order is proven twice. At the sender: the round is idle and the status line already
        // carries the stop reason while the sink is still silent ("quiet for 1500" - a window inside
        // the delay). In the journal: the stop stands before the briefing was even armed.
        private static readonly string[] BriefingAfterTheStop =
        {
            "paste     game-is-there",
            "tab       Settings > Pastes",
            BriefBox,
            "field     pastePartyFullOn = True",
            "field     pastePartyFullDelaySec = 3",
            "// the box the defect lived behind stays as it ships",
            "field     typeWhenStopped = False",
            "press     btnStart",
            "typed     /trade 1 en                                    within 4000",
            "mark",
            "log       @From Testy_One: +",
            "log       @From Testy_Two: +",
            "log       @From Testy_Three: +",
            "typed     /invite Testy_One                              within 4000",
            "typed     /invite Testy_Two                              within 4000",
            "typed     /invite Testy_Three                            within 4000",
            "log       : Testy_One has joined the area.",
            "log       : Testy_Two has joined the area.",
            "log       : Testy_Three has joined the area.",
            "// the stop, and the owner reading it, come first",
            "journal   CYCLE stop: Party full - 3 in the party.        within 4000",
            "stopped                                                  within 4000",
            "status    Party full - 3 in the party.                   within 2000",
            "journal   SAY paste party full armed in=3s                within 4000",
            "paste     order CYCLE stop asked: Party full ;; SAY paste party full armed",
            "// and inside the owner's delay the game hears nothing at all",
            "red:      count %* = 4",
            "count     %* = 0",
            "quiet                                                    for 1500",
            "// then every sentence of it is TYPED, one message each",
            "journal   SAY paste party full lines=4                    within 4000",
            "typed     " + Brief1 + "                                  within 4000",
            "typed     " + Brief2 + "                                  within 4000",
            "typed     " + Brief3 + "                                  within 4000",
            "typed     " + Brief4 + "                                  within 4000",
            "quiet                                                    for 800",
            "count     %* = 4",
            "// and the sender is idle: the briefing did not restart the spam",
            "field     running = False"
        };

        // ------------------------------------------------------------------ P2

        // Zero is a legal delay and means "right after the stop", never before it: the briefing is
        // armed on the action and said on a LATER watcher pass. Proven at the sender the same way -
        // the status line carries the stop reason, and the only lines in the party channel are the
        // four sentences.
        private static readonly string[] BriefingWithNoDelay =
        {
            "paste     game-is-there",
            "tab       Settings > Pastes",
            BriefBox,
            "set       numPastePartyFullDelay.Value = 0",
            "field     pastePartyFullDelaySec = 0",
            "press     btnStart",
            "typed     /trade 1 en                                    within 4000",
            "mark",
            "log       @From Testy_One: +",
            "log       @From Testy_Two: +",
            "log       @From Testy_Three: +",
            "typed     /invite Testy_One                              within 4000",
            "typed     /invite Testy_Two                              within 4000",
            "typed     /invite Testy_Three                            within 4000",
            "log       : Testy_One has joined the area.",
            "log       : Testy_Two has joined the area.",
            "log       : Testy_Three has joined the area.",
            "journal   CYCLE stop: Party full - 3 in the party.        within 4000",
            "journal   SAY paste party full armed in=0s                within 4000",
            "paste     order CYCLE stop asked: Party full ;; SAY paste party full armed",
            "red:      journal SAY paste party full lines=3            within 4000",
            "journal   SAY paste party full lines=4                    within 4000",
            "typed     " + Brief1 + "                                  within 4000",
            "typed     " + Brief2 + "                                  within 4000",
            "typed     " + Brief3 + "                                  within 4000",
            "typed     " + Brief4 + "                                  within 4000",
            "stopped                                                  within 4000",
            "status    Party full - 3 in the party.                   within 2000",
            "quiet                                                    for 800",
            "count     %* = 4",
            "// WHY THE TAIL. At a delay of 0 the briefing goes out about 50 ms after the party filled,",
            "// while the sender is still inside the job it was serving: the stop waits behind the line in",
            "// flight, so a job is still DESIRED and a paste queued as an Engine line would be served too.",
            "// Measured, not reasoned - with the source put back to Engine every other scenario here goes",
            "// red and this one did not, and holding a line across the fill did not change that either.",
            "// So the delay-0 scenario proves the DELAY and the order, and this tail is what makes it",
            "// prove the source as well: once everything has settled there is no desire left, and only a",
            "// line the sender takes without one can still be typed.",
            "mark",
            "paste     boss-box",
            "log       My sands shift; you would have made a worthy heir.",
            "journal   SAY paste boss dead lines=3                     within 4000",
            "typed     " + Boss1 + "                                   within 4000",
            "typed     " + Boss2 + "                                   within 4000",
            "typed     " + Boss3 + "                                   within 4000",
            "count     %* = 3"
        };

        // ------------------------------------------------------------------ P3

        // The boss paste ALWAYS fires with the cycle stopped: the owner spams for a party, the party
        // goes in, the boss dies. Nothing was ever started here, so the round has never run - and the
        // paste still has to be typed. This is the defect's home ground: as an Engine line not one
        // word of it would reach the game.
        private static readonly string[] BossWithTheCycleStopped =
        {
            "paste     game-is-there",
            "tab       Settings > Pastes",
            BossBox,
            "field     pasteBossDeadOn = True",
            "field     typeWhenStopped = False",
            "field     runOn = False",
            "mark",
            "// one of the shipped fragments, in a sentence of our own",
            "log       I had forseen much, but it is not my time.",
            "journal   SAY paste boss dead lines=3                     within 4000",
            "red:      count %* = 0",
            "typed     " + Boss1 + "                                   within 4000",
            "typed     " + Boss2 + "                                   within 4000",
            "typed     " + Boss3 + "                                   within 4000",
            "quiet                                                     for 800",
            "count     %* = 3",
            "// the paste did not start a round of its own",
            "field     runOn = False",
            "field     running = False",
            "stopped                                                   within 4000"
        };

        // ------------------------------------------------------------------ P4

        // The hourglass in the hideout speaks Zarokh's lines too, and a careless fragment would post
        // the paste while the owner is standing in his own hideout. The silence below is paired with
        // a control in the SAME scenario: the real death line types, so a form that types nothing
        // ever cannot pass this.
        private static readonly string[] OnlyTheDeathLineFires =
        {
            "paste     game-is-there",
            "tab       Settings > Pastes",
            BossBox,
            "field     pasteBossDeadOn = True",
            "mark",
            "// the decorative hourglass, all four of its lines",
            "log       The hour grows late.",
            "log       Eternity awaits you.",
            "log       Time distorts.",
            "log       Your fate binds you.",
            "// and a trial that ran out of time - near the fragments, not one of them",
            "log       The sands of time run out. The trial has failed.",
            "// the window heard them: a line after them is answered",
            "log       @From Testy_One: +",
            "journal   DECIDE action=                                  within 4000",
            "nojournal SAY paste boss dead",
            "quiet                                                     for 800",
            "count     %* = 0",
            "// the control: the death line itself DOES type",
            "log       My sands shift; you would have made a worthy heir.",
            "journal   SAY paste boss dead lines=3                     within 4000",
            "typed     " + Boss1 + "                                   within 4000",
            "typed     " + Boss2 + "                                   within 4000",
            "typed     " + Boss3 + "                                   within 4000",
            "red:      count %* = 0",
            "count     %* = 3"
        };

        // ------------------------------------------------------------------ P5
        //
        // WHAT THIS FOUND. The briefing is withdrawn on the owner's Stop (DropPartyFullPaste("stop"),
        // reached from StopAll, which is the Stop BUTTON's handler) - and the moment the briefing is
        // waiting is exactly the moment that button is DISABLED, because the cycle has just stopped
        // itself at the full party. So from the UI the owner cannot withdraw a waiting briefing at
        // all: the drop-on-stop branch is only reachable by the Stop HOTKEY, which this station
        // cannot register, or by closing the window. The new-round branch (P6) is the one he can
        // reach. The step below states that as a fact instead of pressing a dead button, and the
        // rest of the scenario is the control: left alone, the briefing is typed.
        private static readonly string[] StopIsOutOfReachWhileItWaits =
        {
            "paste     game-is-there",
            "tab       Settings > Pastes",
            BriefBox,
            "field     pastePartyFullDelaySec = 3",
            "press     btnStart",
            "typed     /trade 1 en                                    within 4000",
            "// while a round runs, Stop is his to press",
            "field     btnStop.Enabled = True",
            "log       @From Testy_One: +",
            "log       @From Testy_Two: +",
            "log       @From Testy_Three: +",
            "typed     /invite Testy_One                              within 4000",
            "typed     /invite Testy_Two                              within 4000",
            "typed     /invite Testy_Three                            within 4000",
            "log       : Testy_One has joined the area.",
            "log       : Testy_Two has joined the area.",
            "log       : Testy_Three has joined the area.",
            "journal   SAY paste party full armed in=3s                within 4000",
            "stopped                                                  within 4000",
            "mark",
            "// and now, with the briefing waiting, it is not: BLOCKED, the owner has no way to withdraw it",
            "red:      field btnStop.Enabled = True",
            "field     btnStop.Enabled = False",
            "// left alone it goes out, every sentence of it",
            "typed     " + Brief1 + "                                  within 8000",
            "typed     " + Brief2 + "                                  within 4000",
            "typed     " + Brief3 + "                                  within 4000",
            "typed     " + Brief4 + "                                  within 4000",
            "quiet                                                    for 800",
            "count     %* = 4"
        };

        // ------------------------------------------------------------------ P6

        // The other way a waiting briefing is withdrawn: a new round. Typed into the next party it
        // reads as a round that has already filled, standing in front of its first advert.
        private static readonly string[] ANewRoundDropsTheBriefing =
        {
            "paste     game-is-there",
            "tab       Settings > Pastes",
            BriefBox,
            "field     pastePartyFullDelaySec = 3",
            "press     btnStart",
            "typed     /trade 1 en                                    within 4000",
            "log       @From Testy_One: +",
            "log       @From Testy_Two: +",
            "log       @From Testy_Three: +",
            "typed     /invite Testy_One                              within 4000",
            "typed     /invite Testy_Two                              within 4000",
            "typed     /invite Testy_Three                            within 4000",
            "log       : Testy_One has joined the area.",
            "log       : Testy_Two has joined the area.",
            "log       : Testy_Three has joined the area.",
            "journal   SAY paste party full armed in=3s                within 4000",
            "stopped                                                  within 4000",
            "mark",
            "press     btnStart",
            "journal   SAY paste party full dropped: a new round       within 4000",
            "// the new round spams, and not one word of the last party's briefing goes with it",
            "typed     /trade 1 en                                    within 4000",
            "settle                                                   within 4000",
            "settle                                                   within 4000",
            "settle                                                   within 4000",
            "red:      count %* = 4",
            "count     %* = 0",
            "press     btnStop",
            "stopped                                                  within 4000"
        };

        // ------------------------------------------------------------------ P7

        // An empty box is the owner's own "say nothing". Nothing may be typed - and the journal has
        // to say that is what happened, or a paste that silently went missing looks exactly like a
        // paste that was dropped by a bug.
        private static readonly string[] AnEmptyBoxSaysSo =
        {
            "paste     game-is-there",
            "tab       Settings > Pastes",
            BriefBox,
            BossBox,
            "paste     clear briefing",
            "paste     clear boss",
            "set       numPastePartyFullDelay.Value = 0",
            "field     pastePartyFullDelaySec = 0",
            "press     btnStart",
            "typed     /trade 1 en                                    within 4000",
            "mark",
            "log       @From Testy_One: +",
            "log       @From Testy_Two: +",
            "log       @From Testy_Three: +",
            "typed     /invite Testy_One                              within 4000",
            "typed     /invite Testy_Two                              within 4000",
            "typed     /invite Testy_Three                            within 4000",
            "log       : Testy_One has joined the area.",
            "log       : Testy_Two has joined the area.",
            "log       : Testy_Three has joined the area.",
            "journal   SAY paste party full armed in=0s                within 4000",
            "journal   SAY paste party full not said: the box is empty within 4000",
            "log       My sands shift; you would have made a worthy heir.",
            "journal   SAY paste boss dead not said: the box is empty  within 4000",
            "quiet                                                    for 800",
            "red:      count %* = 4",
            "count     %* = 0"
        };

        // ================================================================ this area's own step

        // "paste <what>". Two sub-words:
        //
        //   order <KIND> <text> ;; <KIND> <text>   the first journal line stands before the second.
        //       The stop-before-the-briefing order is kept by the ARM/POLL split (the briefing is
        //       only noted down on the action and said on a later pass), so at the sender the two can
        //       never swap places; the journal is where swapping them in InviteEngine.StopFull does
        //       show, and this is the step that reads it.
        //
        //   game-is-there                          the window the suite drives IS the one the program was
        //       told to type into. WITHOUT IT NOTHING BELOW CAN BE TYPED, and that is the program being
        //       careful rather than the suite cheating: a paste carries no job behind it, and a line with
        //       no job is refused unless the STRICT window test passes (design v5, 5.10) - it is never
        //       typed into whatever happens to have the keyboard. This station has no foreground window
        //       at all, so no title can make that test true; the seam the program keeps for it is
        //       gameProbe, the one the handover scenarios drive. The typing still ends in the sink.
        //
        //   boss-box                               ticks the boss paste's own box mid-scenario, by the
        //       same caption click the other scenarios open with.
        //
        //   clear briefing | clear boss            empties the owner's pane THROUGH the real control,
        //       which is how he empties it. A "set <pane>.Text = " step cannot: the step line is
        //       trimmed, so an empty value is unspellable.
        public static string Step(E2EHarness h, string arg)
        {
            string rest = (arg ?? "").Trim();
            if (rest.StartsWith("order ", StringComparison.Ordinal)) return Order(h, rest.Substring(6).Trim());
            if (rest == "game-is-there") return h.GameIsThere();
            if (rest == "boss-box") return E2EUi.Click(h, "Say this when the boss dies (one sentence a line)");
            if (rest == "clear briefing") return Clear(h, "panePastePartyFull");
            if (rest == "clear boss") return Clear(h, "panePasteBossDead");
            return "no \"paste\" step \"" + rest + "\"";
        }

        private static string Order(E2EHarness h, string both)
        {
            string[] halves = both.Split(new string[] { ";;" }, StringSplitOptions.None);
            if (halves.Length != 2) return "\"paste order\" wants \"<KIND> <text> ;; <KIND> <text>\": " + both;
            string kindA, textA, kindB, textB;
            string why = Half(halves[0], out kindA, out textA);
            if (why.Length > 0) return why;
            why = Half(halves[1], out kindB, out textB);
            if (why.Length > 0) return why;
            return h.JournalOrder(kindA, textA, kindB, textB);
        }

        private static string Half(string one, out string kind, out string text)
        {
            kind = "";
            text = "";
            string s = one.Trim();
            int sp = s.IndexOf(' ');
            if (sp < 0) return "\"paste order\" wants a KIND and a text: " + s;
            kind = s.Substring(0, sp);
            text = s.Substring(sp + 1).Trim();
            return text.Length == 0 ? "\"paste order\" wants a text after " + kind : "";
        }

        private static string Clear(E2EHarness h, string field)
        {
            return h.ClearPane(field);
        }
    }
}
