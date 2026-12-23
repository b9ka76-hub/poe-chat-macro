using System;
using System.Collections.Generic;

namespace PoeChatMacro
{
    // End-to-end rounds about ONE thing: getting a buyer into the party.
    // Everything here runs the real window through E2EHarness - its watcher
    // tailing a Client.txt written by the step list, its classifier pool and
    // engine deciding, its sender typing into the sink - and every name and
    // every word of chat below is invented.
    //
    // The step format is documented above E2EStep in E2EScenarios.cs. Each
    // scenario carries its own "red:" line, the deliberately wrong expectation
    // it was first run with; PCM_E2E_RED=1 puts that line in place of the step
    // after it, and the scenario must then fail.
    //
    // Half of inviting is NOT inviting, so each scenario says both: who is
    // typed at and who is not, what is counted and what is not, what stops the
    // round and what must leave it alone.
    internal static class E2EInviteScenarios
    {
        public static void RunAll()
        {
            TestKit.Suite("E2E invites: who gets an /invite, and who does not");
            string station = E2EHarness.StationName();
            if (Environment.UserInteractive)
            {
                TestKit.Skip("every invite scenario", "this process is on an interactive window station ("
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
                new E2EScenario("invites 1. one '+' is one /invite, however many times he writes it",
                    null, false, OneInvitePerBuyer),
                new E2EScenario("invites 2. the re-invite cap: twice in a row, and the third ask is the owner's",
                    null, false, ReinviteCap),
                new E2EScenario("invites 3. the ignore list: nothing is typed at him, whatever he writes",
                    TwoIgnoredNames, false, IgnoreList),
                new E2EScenario("invites 4. a '+' inside a sentence: a request, unless a refusal or a link comes first",
                    null, false, PlusInASentence),
                new E2EScenario("invites 5. names: a guild tag, another alphabet, the shift key",
                    null, false, NamesAsWritten),
                new E2EScenario("invites 6. the party is full: the next asker is written down, not invited",
                    TwoSlots, false, QueuedWhenFull),
                new E2EScenario("invites 7. only the game decides: the invites alone never stop the round",
                    TwoSlotsGameDecides, false, OnlyTheGameStops),
                new E2EScenario("invites 8. a name the game uses for itself, and our own whisper coming back",
                    null, false, SystemWordNames),
                new E2EScenario("invites 9. a haggler is answered with silence; the asking price is a buy",
                    null, false, HagglerAndFullPrice),
                new E2EScenario("invites 10. inviting back: the gate in front of it, with every slot spent",
                    InviteBackOneSlot, true, InviteBackWithAFullParty),
                new E2EScenario("invites 11. a new round invites nobody off the waiting list",
                    OneSlot, false, WaitingListIsNotAPlan),
                new E2EScenario("invites 12. eight buyers at once: five invites and not a sixth",
                    null, false, EightAtOnce)
            };
        }

        // ------------------------------------------------------------------ the settings

        private static void TwoIgnoredNames(Settings s)
        {
            // Two spellings on purpose: the second is matched against a whisper
            // written in another case, which is the shape a name really arrives in.
            s.IgnoreList = "Ignored1\r\nignored2";
        }

        private static void TwoSlots(Settings s)
        {
            s.InviteSlots = 2;               // the second invite fills the party and stops the round
        }

        private static void TwoSlotsGameDecides(Settings s)
        {
            s.InviteSlots = 2;
            s.InviteOnlyGameFull = true;     // ... unless only the game's own refusal may stop it
        }

        private static void OneSlot(Settings s)
        {
            s.InviteSlots = 1;               // one invite fills the party and stops the round
        }

        private static void InviteBackOneSlot(Settings s)
        {
            s.InviteBackOn = true;           // no stencil, no social key: the click sequence cannot run
            s.InviteSlots = 1;               // one invite fills the party
        }

        // The program's bugs these scenarios found. A "known" step names one;
        // it is reported, never counted, and fails the day it passes.
        private static readonly Dictionary<string, string> Bugs = new Dictionary<string, string>
        {
            {
                "back-past-the-slots",       // FIXED: InviteEngine.NoRoom, which MainForm.PartyIsFull now reads
                "with every slot spent the invite-back's gate is still open: the ordinary cap stops the cycle "
                + "WITHOUT setting the engine's PartyFull (InviteEngine.SendInvite, the \"InvitesSent >= Slots\" "
                + "branch), and only the Stop button closes roundOpen - deliberately, so the screen goes on being "
                + "watched while the invited players walk in (MainForm.Typing.cs StopAll). So after \"Party full "
                + "- 5 invited.\" InviteBack.MayRun is handed roundLive=true and partyFull=false and the plate "
                + "band is read on every poll: whoever invites us is counted into the party by "
                + "engine.InvitedBack and gets \"/invite <name>\" put in the send inbox, with the slots checked "
                + "nowhere on that path - the sixth man MayRun's own partyFull guard exists to refuse. Stopped "
                + "by the cap that queued line ages out unread; with \"only the game decides\" ticked the cap "
                + "stops nothing, the sender is still running and it is typed (MainForm.ScreenParty.cs "
                + "PollInvitesByReading, InviteBack.cs MayRun). Fixed by asking the engine the question the "
                + "gate means - InviteEngine.NoRoom, the slots included - instead of PartyFull alone"
            }
        };

        // ------------------------------------------------------------------ 1
        //
        // The repeat guard, from the engine's side: while a name is still
        // expected in the party, anything else he writes is read, journaled and
        // acted on by nobody. The second buyer in the middle proves the guard
        // is about HIM and not about the program having stopped inviting.

        private static readonly string[] OneInvitePerBuyer =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "// the same man, three more times, in three of the shapes he writes it in",
            "log       @From Buyer1: +",
            "log       @From Buyer1: ++",
            "log       @From Buyer1: inv",
            "// and somebody else, who is invited while all that is being ignored",
            "log       @From Buyer2: +",
            "typed     /invite Buyer2                   within 4000",
            "journal   DECIDE action=ignore             within 4000",
            "journal   DECIDE action=ignore             within 4000",
            "journal   DECIDE action=ignore             within 4000",
            "settle                                     within 4000",
            "red:      count /invite Buyer1 = 2",
            "count     /invite Buyer1 = 1",
            "count     /invite Buyer2 = 1",
            "field     engine.InvitesSent = 2",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ 2
        //
        // InviteConfig.ReinviteCap = 2, "at most twice in a row". Leaving the
        // area is what lets him be invited again at all (it clears the name
        // from the invited list), so the cap is only reachable through two
        // leaves. The third ask must become the owner's to answer - NeedsAnswer -
        // and not a third /invite.

        private static readonly string[] ReinviteCap =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "log       : Buyer1 has left the area.",
            "journal   PARTY left Buyer1                within 4000",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "log       : Buyer1 has left the area.",
            "journal   PARTY left Buyer1                within 4000",
            "// twice in a row is the cap: the third ask goes to the owner",
            "mark",
            "log       @From Buyer1: +",
            "journal   DECIDE action=needs answer       within 4000",
            "settle                                     within 4000",
            "red:      count /invite Buyer1 = 1",
            "count     /invite Buyer1 = 0",
            "nojournal INVITE sent Buyer1",
            "field     engine.InvitesSent = 2",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ 3
        //
        // The ignore list wins over everything and costs nothing: the whisper
        // is written to the journal as heard (CHAT, before the list is read)
        // and then nothing happens to it at all - no gateway call, no decision
        // line, no invite. The CHAT line is what proves the program heard him
        // rather than missed the line.

        private static readonly string[] IgnoreList =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Ignored1: +",
            "journal   CHAT Ignored1: +                 within 4000",
            "// the list names people, not spellings",
            "log       @From IGNORED2: +",
            "journal   CHAT IGNORED2: +                 within 4000",
            "// somebody who is not on it, to show the round is inviting at all",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "settle                                     within 4000",
            "red:      count /invite Ignored1 = 1",
            "count     /invite Ignored1 = 0",
            "count     /invite IGNORED2 = 0",
            "nojournal INVITE Ignored1",
            "nojournal INVITE IGNORED2",
            "field     engine.InvitesSent = 1",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ 4
        //
        // '+' is the first entry of the Buy list and it is looked for anywhere
        // in the message, so a sentence carrying one is a request - that is the
        // owner's rule, and the advert asks for exactly that. What the rule
        // must NOT do is beat the lists that are read before it
        // (Classifier.Core's order IS the specification): a refusal and an item
        // link both carry a '+' here and neither may buy a slot, and a question
        // that carries one is answered instead of invited.

        private static readonly string[] PlusInASentence =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "// a '+' in the middle of a sentence is still him asking to come",
            "log       @From Buyer1: hi mate + for the run",
            "typed     /invite Buyer1                   within 4000",
            "// a refusal that happens to carry one: the junk list is read first",
            "log       @From Buyer2: не кидай пати +",
            "journal   CHAT Buyer2                      within 4000",
            "// somebody selling to him, '+' and all: the item list is read first",
            "log       @From Buyer3: wts wand +1 cheap",
            "journal   CHAT Buyer3                      within 4000",
            "// a question that carries one: answered, never invited",
            "log       @From Buyer4: сколько стоит? +",
            "journal   SAY Buyer4                       within 4000",
            "settle                                     within 4000",
            "red:      count /invite Buyer2 = 1",
            "count     /invite Buyer2 = 0",
            "count     /invite Buyer3 = 0",
            "count     /invite Buyer4 = 0",
            "count     /invite Buyer1 = 1",
            "field     engine.InvitesSent = 1",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ 5
        //
        // The name is typed back into the game, so it has to survive the trip
        // exactly: the guild tag is the guild's and never part of it, a name in
        // another alphabet goes through the log file, the watcher and the sink
        // unchanged, and two spellings of one name are one man - he must not be
        // able to spend a second slot by holding shift.

        private static readonly string[] NamesAsWritten =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "// the tag belongs to the guild, not to the name",
            "log       @From <TAG> Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "// a name in another alphabet",
            "log       @From Покупатель1: +",
            "typed     /invite Покупатель1              within 4000",
            "// the same man with the shift key down: one invite, not two",
            "log       @From bUyEr1: +",
            "journal   DECIDE action=ignore             within 4000",
            "settle                                     within 4000",
            "red:      count /invite bUyEr1 = 1",
            "count     /invite bUyEr1 = 0",
            "count     /invite Buyer1 = 1",
            "count     /invite Покупатель1 = 1",
            "field     engine.InvitesSent = 2",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ 6
        //
        // Two slots, the ordinary rule (the invites themselves count). The
        // second invite fills the party, stops the round and says so on the
        // status line; the man who writes after that is written down on
        // "waiting for a slot" and is told nothing - the queue is a record, not
        // a plan, and nobody is ever invited off it.

        private static readonly string[] QueuedWhenFull =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "log       @From Buyer2: +",
            "typed     /invite Buyer2                   within 4000",
            "red:      journal CYCLE stop: Party full - 3 invited.   within 4000",
            "journal   CYCLE stop: Party full - 2 invited.   within 4000",
            "stopped                                    within 4000",
            "status    Party full - 2 invited.          within 2000",
            "// the next man: written down, and nothing typed at him",
            "mark",
            "log       @From Buyer3: +",
            "journal   DECIDE action=queued             within 4000",
            "quiet                                      for 800",
            "nojournal INVITE sent Buyer3",
            "count     /invite Buyer3 = 0",
            "field     engine.InvitesSent = 2"
        };

        // ------------------------------------------------------------------ 7
        //
        // His own switch: five invites are not five players, so he may say that
        // only the game's "your party is already full" ends a round. Then the
        // invite count stops nothing - a third invite goes out past two slots,
        // the round keeps advertising, and nothing says the party is full.

        private static readonly string[] OnlyTheGameStops =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "log       @From Buyer2: +",
            "log       @From Buyer3: +",
            "typed     /invite Buyer1                   within 4000",
            "typed     /invite Buyer2                   within 4000",
            "typed     /invite Buyer3                   within 4000",
            "settle                                     within 4000",
            "red:      journal CYCLE stop asked         within 1500",
            "nojournal CYCLE stop asked",
            "field     engine.InvitesSent = 3",
            "field     engine.PartyFull = False",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ 8
        //
        // Two lines that look like a buyer and are not. "You" is how the game
        // writes the owner himself, so no whisper is ever taken from it; and
        // "@To <name>: ..." is the game echoing back a line this program just
        // typed, which must never come round again as a request. A man whose
        // name happens to be one of the game's own words is an ordinary buyer -
        // his /invite is also what proves the two lines above were read and
        // dropped rather than never seen.

        private static readonly string[] SystemWordNames =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "// nobody is called \"You\": that is the game writing about the owner",
            "log       @From You: +",
            "// our own whisper, the way the game echoes it back into the log",
            "log       @To Buyer1: +",
            "// a man whose name is a word out of the game's own sentences",
            "log       @From Failed: +",
            "typed     /invite Failed                   within 4000",
            "settle                                     within 4000",
            "red:      count /invite You = 1",
            "count     /invite You = 0",
            "count     /invite Buyer1 = 0",
            "nojournal CHAT You",
            "nojournal CHAT Buyer1",
            "field     engine.InvitesSent = 1",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ 9
        //
        // The asking price is three divine (Classifier.OwnerPriceDiv). An offer
        // under it is a haggle, which is silence: no invite, no answer, nothing
        // typed at him at all. The same sentence with the asking price in it is
        // a buy and gets its invite - the number is the only difference between
        // the two lines.

        private static readonly string[] HagglerAndFullPrice =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "// under the asking price",
            "log       @From Buyer1: беру за 1 див",
            "journal   DECIDE verdict=HAGGLE            within 4000",
            "// the asking price itself",
            "log       @From Buyer2: 3 дивайна, беру",
            "typed     /invite Buyer2                   within 4000",
            "settle                                     within 4000",
            "red:      count /invite Buyer1 = 1",
            "count     /invite Buyer1 = 0",
            "nojournal INVITE sent Buyer1",
            "nojournal SAY Buyer1",
            "field     engine.InvitesSent = 1",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ 10
        //
        // Inviting back reads the right-hand band of the screen for a party
        // invite plate and types "/invite <the name on it>". InviteBack.MayRun
        // is the gate in front of that, and this scenario pins the one
        // condition of it that costs the owner a slot: a party with no room.
        //
        // One slot, one '+': the slot is spent, the cycle stops and the owner
        // is told "Party full - 1 invited.". Only then is the game brought to
        // the front, so the gate has had no chance to open earlier in the
        // scenario - lastInviteTry, which the poll stamps the moment the gate
        // lets it through, is still at its initial DateTime.MinValue, and that
        // step is the control for the one after it. Everything the gate asks
        // for is in place and said so: the eyes are loaded (the journal line),
        // the game is in front, the round is still open. The only thing left
        // that stops it is the spent slot - and that is what this pins.
        //
        // The plate itself cannot be put in front of the real window at this
        // commit: E2EHarness.ShowFrame names the missing seam, and scenario 4b
        // reads a real plate frame with the real reader. So this says how far
        // the gate lets the poll get, which is the half that decides whether a
        // sixth man is invited at all.

        private static readonly string[] InviteBackWithAFullParty =
        {
            "journal   SCREEN eyes loaded               within 4000",
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "journal   CYCLE stop: Party full - 1 invited.   within 4000",
            "stopped                                    within 4000",
            "// the control: with no game in front, the gate has never opened",
            "field     lastInviteTry = 01/01/0001 00:00:00",
            "// now the game is in front, with the one slot already spent. The poll",
            "// comes round every 300 ms and its own 4 s interval has never been used,",
            "// so this window gives the gate four chances to open; it also says that",
            "// nothing was typed at anybody while they went by.",
            "game-in-front",
            "quiet                                      for 1500",
            "red:      count /invite * = 2",
            "count     /invite * = 1",
            "// and the gate stays shut on the spent slot: the stamp the poll",
            "// writes the moment it is let through is still untouched",
            "field     lastInviteTry = 01/01/0001 00:00:00"
        };

        // ------------------------------------------------------------------ 11
        //
        // "Waiting for a slot" is a record of who asked while the party was
        // full, not a plan: InviteEngine.DrainInto is empty on purpose, because
        // inviting those names when the next round opens would spend the new
        // five slots on people who asked half an hour ago and have long since
        // gone with somebody else. So a new round starts at step one of the
        // cycle and types nothing at the man who is still on the list; if he
        // still wants in he writes again, and then he is invited like anybody.

        private static readonly string[] WaitingListIsNotAPlan =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "journal   CYCLE stop: Party full - 1 invited.   within 4000",
            "stopped                                    within 4000",
            "// he asks while there is no room, and is written down",
            "log       @From Buyer2: +",
            "journal   DECIDE action=queued             within 4000",
            "// a new round: the cycle begins again and the list is left alone",
            "mark",
            "press     btnStart",
            "red:      next /invite Buyer2              within 4000",
            "next      /trade 1 en                      within 4000",
            "settle                                     within 4000",
            "count     /invite Buyer2 = 0",
            "nojournal INVITE sent Buyer2",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ 12
        //
        // Eight buyers inside one read of the log, which is the case the
        // classifier pool exists for - up to ten whispers are read side by
        // side, and whoever reaches the engine's lock first gets the slot. Two
        // things must hold however that race falls out: exactly the five slots
        // are spent, never a sixth, and the three who did not fit are written
        // down rather than told anything. Which three is nobody's business
        // here, so nothing below names them.

        private static readonly string[] EightAtOnce =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "log       @From Buyer2: +",
            "log       @From Buyer3: +",
            "log       @From Buyer4: +",
            "log       @From Buyer5: +",
            "log       @From Buyer6: +",
            "log       @From Buyer7: +",
            "log       @From Buyer8: +",
            "red:      journal CYCLE stop: Party full - 6 invited.   within 6000",
            "journal   CYCLE stop: Party full - 5 invited.   within 6000",
            "// the three who did not fit",
            "journal   DECIDE action=queued             within 6000",
            "journal   DECIDE action=queued             within 6000",
            "journal   DECIDE action=queued             within 6000",
            "stopped                                    within 6000",
            "quiet                                      for 1000",
            "count     /invite * = 5",
            "field     engine.InvitesSent = 5"
        };
    }
}
