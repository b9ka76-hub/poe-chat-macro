using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // The automatic party handover, end to end, through the real window (handover design v5, sections 7 and
    // 11: W6 and W7). Each scenario opens the window, lets its watcher tail a Client.txt written here, its
    // engine decide, its ONE sender type into E2EHarness's sink and its handover controller run on its own
    // thread - and then closes it again. Every name is made up.
    //
    // What is real and what is scripted, exactly:
    //   REAL   the controller (src\HandoverRun.cs) and every decision it makes; the form's arming, readiness,
    //          commit, Ended and next round; the sender, its queue, its input lease and every typed line; the
    //          log tail, ChatLog's parsing of the game's own replies and of the echo; the journal; the rail;
    //          the two clicks, which leave through the real PoeMouse and are counted by the harness's hook.
    //   SCRIPT what the EYES answer - the member rows, the notice stack and the PROMOTE caption. Nothing can
    //          put a party panel on this station's screen (E2EHarness.ShowFrame says so in full), so the
    //          seam is handed the readings instead: MainForm.handoverSeam, an IHandoverSeam. It answers
    //          the two clicks as well, because the station refuses SendInput outright - see the seam.
    //
    // Why the reader also moves its own clock: the design's "full" needs two readings that AGREE and stand
    // more than seven seconds apart (HandoverRun.FullApartMs), which is eight or nine real seconds of waiting
    // per scenario. The RULE is the core's and is untouched; the reader simply stamps each reading a settable
    // step further on, so the agreement window passes in two readings instead of five. The step is part of
    // the script, so a scenario can set it to zero and watch the core refuse to commit - which is what H4
    // does, and which is the positive control for every "it committed" line in H1, H2 and H3.
    //
    // Each scenario was first run with its "red:" line - a deliberately wrong expectation - and went red;
    // PCM_E2E_RED=1 runs those lines again.
    internal static class E2EHandoverScenarios
    {
        public static void RunAll()
        {
            TestKit.Suite("E2E: the party hands itself over");
            if (Environment.UserInteractive)
            {
                TestKit.Skip("every handover scenario", "this process is on an interactive window station ("
                    + E2EHarness.StationName() + "): the window would open on the owner's desktop and the "
                    + "handover would move his mouse - run the suites through tools\\quiet\\quiet.ps1");
                return;
            }

            // H9 is the one scenario here that puts a file on disk: a second profile for the selector to
            // load. It goes beside the exe (ProfileStore.Dir), which under the quiet runner is this run's
            // own TEMP; anywhere else the scenario is skipped rather than allowed near a real install's
            // profiles folder. Everything before it writes nothing.
            bool profiles = CanWriteProfiles();
            try
            {
                foreach (E2EScenario sc in Scenarios())
                {
                    if (!profiles && sc.Title.StartsWith("H9.", StringComparison.Ordinal))
                    {
                        TestKit.Skip(sc.Title, "this exe is not running from the quiet runner's private TEMP, so "
                            + "ProfileStore.Dir is some real install's profiles folder: this scenario writes a "
                            + "profile file and will not touch it");
                        continue;
                    }
                    E2EScript.Run(sc, Bugs);
                }
            }
            finally { ClearAltProfile(); }
        }

        // Nothing here is known to fail.
        private static readonly Dictionary<string, string> Bugs = new Dictionary<string, string>();

        private static E2EScenario[] Scenarios()
        {
            return new E2EScenario[]
            {
                new E2EScenario("H1. full -> invite the runner -> he joins -> promote -> say -> leave -> the next round",
                    HandoverAtOnce, true, WholeFlow),
                new E2EScenario("H2. his minutes tick and Stop means stop: the next round never opens",
                    HandoverInFourMinutes, true, TheCountdownIsCancelled),
                new E2EScenario("H3. F8 while it is handing over cancels it and opens no round",
                    HandoverNoNextRound, true, F8CancelsTheHandover),
                new E2EScenario("H4. one reading is never a full party",
                    HandoverNoNextRound, true, OneReadingIsNotFull),
                new E2EScenario("H5. Stop takes back the /invite the run had queued - it is never typed after "
                    + "the press", HandoverNoNextRound, true, StopWithdrawsTheQueuedInvite),
                new E2EScenario("H6. the panic key cancels a committed run from the UI side, and takes its "
                    + "queued lines with it", HandoverNoNextRound, true, ThePanicKeyCancelsIt),
                new E2EScenario("H7. with the automatic box CLEAR the old button is what it was: it promotes, "
                    + "says nothing, leaves nobody, and needs no round running",
                    HandoverByTheButtonOnly, true, TheButtonWithTheBoxClear),
                new E2EScenario("H8. unticking the box mid-run stops the run it is about - it does not keep "
                    + "reading, clicking and leaving behind a window that says \"off\"",
                    HandoverNoNextRound, true, TheBoxClearedMidRun),
                new E2EScenario("H9. loading a profile mid-run cancels the run armed from the old one",
                    HandoverFromAnotherProfile, true, AProfileLoadCancelsIt),
                new E2EScenario("H10. the ledger goes with the party: the runner is whispered who owes what, "
                    + "and the strip says \"передано\"", HandoverNoNextRound, true, TheLedgerTravels),
                new E2EScenario("H11. the leader notice never comes: a picture is kept, the phone is told, "
                    + "and the strip says why", HandoverNoNextRound, true, NoLeaderNotice)
            };
        }

        // ------------------------------------------------------------------ settings
        //
        // PromoteOn is the master switch the manual button has always needed. AutoHandover - the box that
        // lets the program do it by itself - is deliberately NOT set here: the harness refuses to open a
        // window with it already on, because at that moment there is no scripted reader and the first reading
        // would come off this station's screen. Every scenario ticks the field with a `set` step, after
        // `handover eyes on`. The box itself, and its four neighbours, are driven as the owner drives them in
        // WiringTests.CaptureRoundTrip.
        private static void HandoverNoNextRound(Settings s)
        {
            s.InviteSlots = 4;                 // four buyers + the runner + the owner = the game's six
            s.InviteOnlyGameFull = true;
            s.ScreenOn = true;
            s.PromoteOn = true;
            s.RunnerNick = "RunnerAcc#4711";   // his ACCOUNT, read in the menu header before the click
            s.RunnerChar = "RunnerOne";        // his CHARACTER: /invite, the panel row, the leader notice
            s.HandoverSay = "%платит {runner}";
            s.AutoNextRound = false;
            s.NextRoundMinutes = 0;
        }

        private static void HandoverAtOnce(Settings s)
        {
            HandoverNoNextRound(s);
            s.AutoNextRound = true;
            s.NextRoundMinutes = 0;            // 0 = at once, which is what the plain switch used to do
        }

        private static void HandoverInFourMinutes(Settings s)
        {
            HandoverNoNextRound(s);
            s.AutoNextRound = true;
            s.NextRoundMinutes = 4;            // OWNER-TIMER: his own number, wall-clock
        }

        // H7's own. The automatic box stays CLEAR - no "set autoHandover" step at all - and the party panel
        // is CALIBRATED, because PanelReady is the one question HandOver asks that the readiness table does
        // not. Calibrating it cannot make the live poll copy this station's screen: PollPanel also wants a
        // live round (there is none here, Start is never pressed) and the game in the foreground, which on
        // this station nothing is.
        private static void HandoverByTheButtonOnly(Settings s)
        {
            HandoverNoNextRound(s);
            s.ScreenY0 = 200;
            s.ScreenPitch = 50;
            s.ScreenX0 = 10;
            s.ScreenX1 = 210;
            s.ScreenEdge = 8;
        }

        // ------------------------------------------------------------------ H1

        private static readonly string[] WholeFlow =
        {
            "handover  eyes on",
            "handover  rows 0",
            "set       autoHandover = true",
            "press     btnStart",
            "typed     /trade 1 en                                within 8000",
            "handover-wait step Watching                          within 8000",

            "// four buyers on the panel, and a notice it could read: that is the gate before any click",
            "handover  rows 4",
            "handover  notice joined Buyer4",
            "handover-wait step Checking                          within 10000",

            "// two readings that agree and stand more than seven seconds apart",
            "journal   PARTY handover commit asked                 within 12000",
            "journal   PARTY handover committed                    within 8000",
            "// the commit holds his run and stops the spam - and Stop stays pressable throughout",
            "handover  committed yes",
            "field     running = False",
            "field     btnStop.Enabled = True",

            "// the runner is invited by CHARACTER, once",
            "typed     /invite RunnerOne                           within 20000",
            "count     /invite RunnerOne = 1",
            "handover  notice invited RunnerOne",

            "// he joins: his row reads by name, which is the only thing that confirms it",
            "handover  rows 4+runner",
            "handover-wait step Promoting                          within 20000",

            "// the right-click and the PROMOTE click, inside the sender's input lease",
            "journal   PARTY handover promote clicked              within 20000",
            "// and they went where the ROWS said, never to a remembered point - the right-click on his row,",
            "// the PROMOTE click where the caption was read. The real mouse was never touched: the harness",
            "// checks that for itself at the end of every scenario.",
            "handover  clicks 0",
            "handover-wait step Leader                             within 8000",
            "handover  notice leader RunnerOne",
            "journal   PARTY handover leader confirmed             within 8000",

            "// the party line with {runner} expanded, and the game's own echo of it",
            "typed     %платит RunnerOne                           within 20000",
            "log       %Owner1: платит RunnerOne",
            "journal   PARTY handover party line echoed            within 8000",

            "// out of the party, confirmed by the game's own line and by nothing else",
            "typed     /leave                                      within 20000",
            "log       : You have left the party.",
            "journal   PARTY handover done                         within 8000",

            "// and his next round opens by itself: zero minutes means at once",
            "journal   PARTY next round starting                   within 8000",
            "red:      nojournal CYCLE start",
            "journal   CYCLE start                                 within 8000",
            "field     running = True",
            "handover  committed no",
            "// he has left the party, so his panel reads nobody - and his new round arms a fresh watch, which",
            "// is what the box means: it waits for the NEXT four buyers without being asked again.",
            "handover  rows 0",
            "handover-wait step Watching                           within 12000"
        };

        // ------------------------------------------------------------------ H2

        private static readonly string[] TheCountdownIsCancelled =
        {
            "handover  eyes on",
            "handover  rows 0",
            "set       autoHandover = true",
            "press     btnStart",
            "typed     /trade 1 en                                within 8000",
            "handover  rows 4",
            "handover  notice joined Buyer4",
            "typed     /invite RunnerOne                           within 30000",
            "handover  notice invited RunnerOne",
            "handover  rows 4+runner",
            "handover-wait step Leader                             within 30000",
            "handover  notice leader RunnerOne",
            "typed     %платит RunnerOne                           within 20000",
            "log       %Owner1: платит RunnerOne",
            "typed     /leave                                      within 20000",
            "log       : You have left the party.",

            "// handed over, and now HIS four minutes are ticking - journalled at the start, counted down live",
            "journal   PARTY next round in 4:00                    within 10000",
            "handover-wait counting                                within 8000",
            "// the committed window is over, but the RUN is not: that is what every cancel path is keyed on,",
            "// and keying them on the committed window instead is the bug this scenario is here for.",
            "handover  committed no",
            "handover  running yes",
            "field     btnStop.Enabled = True",
            "mark",

            "// a stop means stop",
            "press     btnStop",
            "red:      journal PARTY next round starting           within 5000",
            "handover-wait gone                                    within 8000",
            "journal   PARTY handover cancelled: stop              within 5000",
            "nojournal PARTY next round starting",
            "nojournal CYCLE start",
            "field     running = False",
            "quiet                                                 within 6000"
        };

        // ------------------------------------------------------------------ H3

        private static readonly string[] F8CancelsTheHandover =
        {
            "handover  eyes on",
            "handover  rows 0",
            "set       autoHandover = true",
            "press     btnStart",
            "typed     /trade 1 en                                within 8000",
            "handover  rows 4",
            "handover  notice joined Buyer4",
            "journal   PARTY handover committed                    within 30000",
            "typed     /invite RunnerOne                           within 20000",
            "handover  committed yes",
            "mark",

            "// F8 through the real WndProc chain. Committed, the press CANCELS and opens nothing: with the",
            "// branch written the obvious way it would fall through to StartMacro, because `running` is",
            "// false after a commit - and open the very round it was pressed to kill.",
            "hotkey    start",
            "red:      journal CYCLE start                         within 5000",
            "handover-wait gone                                    within 8000",
            "journal   PARTY handover cancelled: F8                within 5000",
            "nojournal CYCLE start",
            "field     running = False",
            "handover  committed no",
            "// nothing more is typed: the `%` line and the `/leave` were never posted, and the invite that",
            "// was already out is the last line of this round",
            "quiet                                                 within 6000"
        };

        // ------------------------------------------------------------------ H4

        private static readonly string[] OneReadingIsNotFull =
        {
            "handover  eyes on",
            "handover  skew 0",                 // every reading now carries the same instant
            "handover  rows 0",
            "set       autoHandover = true",
            "press     btnStart",
            "typed     /trade 1 en                                within 8000",
            "handover  rows 4",
            "handover  notice joined Buyer4",
            "handover-wait step Checking                          within 10000",

            "// It looks full and it keeps looking full, but no two readings can ever stand seven seconds",
            "// apart, so nothing is committed and nobody is invited. Live, eight screen 'fulls' out of nine",
            "// were contradicted within seconds, which is why one reading decides nothing.",
            "red:      journal PARTY handover committed            within 6000",
            "nojournal PARTY handover committed",
            "count     /invite RunnerOne = 0",
            "handover  committed no",
            "handover  clicks 0",

            "// and a party that goes short is watched again, never handed over",
            "handover  rows 2",
            "journal   PARTY handover full disagreed               within 10000",
            "handover-wait step Watching                          within 8000"
        };

        // ------------------------------------------------------------------ H5
        //
        // The bug the whole branch was built to kill, in the handover's own queue. A Stop cancelled the run
        // but withdrew nothing: CancelHandover's overload defaulted to withdraw: false and every caller but
        // the window closing took the default, and the run's own GaveUp(withdraw: true) was a no-op because
        // the cancel had already nulled the field its Withdraw read the token off. A handover line carries
        // no job behind it and never ages, so the /invite sat there and the sender typed it AFTER the press.
        //
        // The hold is what makes it visible rather than lucky: with an advert in flight the sender cannot
        // reach the queue until the release, so the press happens while the /invite is provably still in it
        // ("queued 1"). The red line below is the bug itself - it passed before the fix.

        private static readonly string[] StopWithdrawsTheQueuedInvite =
        {
            "handover  eyes on",
            "handover  rows 0",
            "set       autoHandover = true",
            "press     btnStart",
            "typed     /trade 1 en                                within 8000",

            "// an advert in flight: the sender is inside Emit and will not look at the queue until released",
            "hold",
            "inflight  $WTS e2e advert                            within 8000",

            "// the party reads full under it, twice over, so the run commits and calls the runner. Every",
            "// limit from here to the release is short on purpose: the held line may not wait past the",
            "// harness's own 20 s, which it reports as a leftover rather than swallowing.",
            "handover  rows 4",
            "handover  notice joined Buyer4",
            "journal   PARTY handover committed                    within 10000",
            "journal   PARTY handover invite queued                within 5000",
            "queued    1                                           within 2000",
            "handover  committed yes",
            "mark",

            "// a stop means stop - including the line the run had already put in the queue",
            "press     btnStop",
            "release",
            "// the held advert lands, because it was already going out when he pressed; the /invite behind",
            "// it must not. Before the fix the sender typed both, in that order.",
            "typed     $WTS e2e advert                             within 6000",
            "red:      typed /invite RunnerOne                     within 4000",
            "quiet                                                 within 4000",
            "last      $WTS e2e advert",
            "count     /invite RunnerOne = 0",
            "queued    0                                           within 2000",
            "journal   PARTY handover cancelled: stop               within 5000",
            "journal   PARTY handover cancelled: stop (its queued lines are withdrawn)   within 2000",
            "handover-wait gone                                    within 8000",
            "handover  committed no",
            "handover  clicks 0"
        };

        // ------------------------------------------------------------------ H6
        //
        // 7.4 lists the panic key beside Stop, F9, F8, a profile load and closing. It used to reach the run
        // only through StopMacro's last line, which cancels a run that is merely WATCHING - so a panic over
        // a committed run, or over the countdown to his next round, cancelled nothing and left the
        // controller to notice the key by itself. The panic is also one of the two paths that withdraw after
        // the click (M5); here it is before it, where every path withdraws.

        private static readonly string[] ThePanicKeyCancelsIt =
        {
            "handover  eyes on",
            "handover  rows 0",
            "set       autoHandover = true",
            "press     btnStart",
            "typed     /trade 1 en                                within 8000",
            "hold",
            "inflight  $WTS e2e advert                            within 8000",
            "handover  rows 4",
            "handover  notice joined Buyer4",
            "journal   PARTY handover committed                    within 10000",
            "journal   PARTY handover invite queued                within 5000",
            "queued    1                                           within 2000",
            "handover  committed yes",
            "mark",

            "// the panic's UI part, with the run committed: it is the cancel, not a bystander. Before the",
            "// fix nothing here cancelled anything - StopMacro's last line only ends a WATCHING run - and",
            "// the /invite behind the held advert was typed after the panic.",
            "handover  panic",
            "release",
            "typed     $WTS e2e advert                             within 6000",
            "red:      typed /invite RunnerOne                     within 4000",
            "quiet                                                 within 4000",
            "last      $WTS e2e advert",
            "count     /invite RunnerOne = 0",
            "journal   PARTY handover cancelled: panic              within 5000",
            "handover-wait gone                                    within 8000",
            "handover  committed no",
            "field     runOn = False"
        };

        // ------------------------------------------------------------------ H7
        //
        // "With every new box unticked the program is what it was" - for the old «передача лидерства»
        // button it was not. HandOver() now arms the whole controller, so with the box CLEAR the button
        // would invite the runner, write in party chat and LEAVE THE PARTY, none of which it ever did, and
        // it was refused outright unless a round was running, which it never needed. Q6 (a) is the owner's
        // answer for the box TICKED ("the manual button does promote, say and leave"); with it clear the
        // button promotes and stops there.
        //
        // Start is never pressed in this scenario: that IS the second half of the finding.

        private static readonly string[] TheButtonWithTheBoxClear =
        {
            "handover  eyes on",
            "// two buyers and the runner on the panel, which is the party he presses the button for",
            "handover  rows 2+runner",
            "field     running = False",
            "field     autoHandover = False",

            "// a caption nobody can see is not clickable; the Session page is the one the window opens on",
            "click     Hand over the party",
            "journal   PARTY handover armed (the button): promote only                within 8000",
            "red:      journal PARTY handover commit asked                            within 4000",
            "nojournal PARTY handover commit asked",

            "// the same reading and the same two clicks as the automatic run, inside the sender's lease",
            "journal   PARTY handover promote clicked                                within 20000",
            "handover-wait step Leader                                                within 8000",
            "handover  notice leader RunnerOne",
            "journal   PARTY handover leader confirmed                                within 8000",

            "// and there it stops. It did not call the runner, did not write in the party channel and did",
            "// not leave - the three things the old button never did.",
            "journal   PARTY handover promoted only                                   within 8000",
            "journal   PARTY handover done by the button                              within 8000",
            "handover-wait gone                                                       within 8000",
            "count     /invite RunnerOne = 0",
            "count     %платит RunnerOne = 0",
            "count     /leave = 0",
            "count     * = 0",
            "// his round was never opened and is not closed either",
            "field     running = False",
            "field     roundOpen = False",
            "quiet                                                                    within 4000"
        };

        // ------------------------------------------------------------------ H8 and H9
        //
        // The two cancel paths WiringTests' sweep could not speak for. Its floor used to read ">= 8" over
        // ten lines, so these two could be deleted inside the slack: unticking the box, or loading a
        // profile, would then leave the controller reading the screen, right-clicking, typing the `%` line
        // and /leave, while HandoverNow() reported Off and the strip and the rail both said "off" - "a Stop
        // means stop" and "with every box unticked the program is exactly what it was" broken at once, with
        // nothing to notice it. The floor is exact now; these two drive it.
        //
        // H8 writes the CONTROL, not the field: `set autoHandover = false` would miss the whole point, which
        // is the box's own CheckedChanged handler. Ticking it again re-arms at once (K#9 is not about this
        // cancel), which the last step reads back.
        //
        // `set chkAutoHandover.Checked`, not `click`, and now for a reason rather than for want of anything
        // better: ShadCheck.Checked is a property that raises CheckedChanged on a change, and OnClick's only
        // body is `Checked = !Checked` - so the step goes through the very line a click goes through. The
        // `click` step is the truer gesture in one respect only, and costs more than it buys: E2EUi.Collect
        // takes a caption only while the control is VISIBLE and enabled, so H8 would have to switch to
        // Settings -> Party and screen in the middle of a committed run, and the scenario would be partly
        // about page navigation rather than about the cancel. The assertions below are untouched either way.
        //
        // And H8 ARMS through the box too, where its siblings write the field. That is not symmetry for its
        // own sake: the box is only ever put in step with the field where it is built
        // (src\MainForm.Handover.cs:1189, and a profile load rebuilds the page), the harness refuses to open
        // with the automatic handover on (tests\E2EHarness.cs:257), and ShadCheck.Checked raises
        // CheckedChanged only on a CHANGE (src\Controls.cs:572). So a scenario that armed by writing
        // `autoHandover` left the box standing at False, and its "untick" wrote False over False: no change,
        // no handler, no cancel - the run walked on and the queued `/invite` was typed the moment the lease
        // was released. Ticking the box here fires the same handler, and before Start it arms nothing
        // (ArmHandover returns at "круг не запущен", src\MainForm.Handover.cs:267); btnStart arms the run,
        // exactly as in H1-H7.

        private static readonly string[] TheBoxClearedMidRun =
        {
            "handover  eyes on",
            "handover  rows 0",
            "set       chkAutoHandover.Checked = True",
            "field     autoHandover = True",
            "press     btnStart",
            "typed     /trade 1 en                                within 8000",
            "hold",
            "inflight  $WTS e2e advert                            within 8000",
            "handover  rows 4",
            "handover  notice joined Buyer4",
            "journal   PARTY handover committed                    within 10000",
            "journal   PARTY handover invite queued                within 5000",
            "queued    1                                           within 2000",
            "handover  committed yes",
            "mark",

            "// he unticks the box while the run is committed: the box's own handler, as he clicks it",
            "set       chkAutoHandover.Checked = False",
            "release",
            "typed     $WTS e2e advert                             within 6000",
            "red:      typed /invite RunnerOne                     within 4000",
            "quiet                                                 within 4000",
            "count     /invite RunnerOne = 0",
            "journal   PARTY handover cancelled: the box was cleared   within 5000",
            "handover-wait gone                                    within 8000",
            "handover  committed no",
            "handover  clicks 0",
            "// and nothing was said in the party and nobody was left behind",
            "count     %платит RunnerOne = 0",
            "count     /leave = 0",
            "// ticking it again arms at once: this cancel is not the one K#9 is about",
            "field     autoHandover = False",
            "set       chkAutoHandover.Checked = True",
            "field     handoverRearmOk = True"
        };

        private static readonly string[] AProfileLoadCancelsIt =
        {
            "handover  eyes on",
            "handover  rows 0",
            "set       autoHandover = true",
            "press     btnStart",
            "typed     /trade 1 en                                within 8000",
            "hold",
            "inflight  $WTS e2e advert                            within 8000",
            "handover  rows 4",
            "handover  notice joined Buyer4",
            "journal   PARTY handover committed                    within 10000",
            "journal   PARTY handover invite queued                within 5000",
            "queued    1                                           within 2000",
            "handover  committed yes",
            "mark",

            "// the settings the run was armed from are replaced under it, through the real selector",
            "set       selProfile.SelectedItem = e2e-handover-alt",
            "release",
            "typed     $WTS e2e advert                             within 6000",
            "red:      typed /invite RunnerOne                     within 4000",
            "quiet                                                 within 6000",
            "count     /invite RunnerOne = 0",
            "journal   PARTY handover cancelled: profile load      within 6000",
            "handover-wait gone                                    within 10000",
            "handover  committed no",
            "handover  clicks 0",
            "count     %платит RunnerOne = 0",
            "count     /leave = 0",
            "field     running = False"
        };

        // ------------------------------------------------------------------ H10
        //
        // Section 8: "the recruiter's copy whispers the runner one line the runner's copy understands".
        // Before this commit `pay>` existed in the tree as a word in a comment and nothing else, so the
        // party was handed over and the collection of it was simply lost. The ledger's rows are put there
        // by a step rather than by real invites: the buyers of this scenario arrive on the screen script,
        // which is what the handover reads, and no whisper of theirs ever reached the classifier.
        //
        // Each expectation below was first run against the tree as it was and went red: no whisper was
        // typed at all, and the strip gave no item whatever the box said.

        private static readonly string[] TheLedgerTravels =
        {
            "handover  eyes on",
            "handover  phone on",
            "handover  rows 0",
            "set       autoHandover = true",
            "press     btnStart",
            "typed     /trade 1 en                                within 8000",
            "handover-wait step Watching                          within 8000",
            "// the strip's item, built the way the overlay builds it - this said nothing at all before",
            "red:      handover strip -",
            "handover  strip ждёт полную пати",

            "// two buyers of this round owe four divine each",
            "handover  ledger Aurelia_Vex 4",
            "handover  ledger Brando_Kell 4",

            "handover  rows 4",
            "handover  notice joined Buyer4",
            "typed     /invite RunnerOne                           within 30000",
            "handover  notice invited RunnerOne",
            "handover  rows 4+runner",
            "handover-wait step Leader                             within 30000",
            "handover  notice leader RunnerOne",
            "typed     %платит RunnerOne                           within 20000",
            "log       %Owner1: платит RunnerOne",
            "typed     /leave                                      within 20000",
            "log       : You have left the party.",
            "journal   PARTY handover done                         within 8000",

            "// and the ledger goes with the party: one whisper, the id, the price, the names",
            "typed     @RunnerOne pay> #k7 4: Aurelia_Vex, Brando_Kell   within 10000",
            "journal   PARTY ledger #k7 sent to the runner          within 8000",
            "handover  strip передано",
            "// a handover that WORKED says nothing on his phone: it is the failures he is away for",
            "handover  phone count 0",
            "handover  phone off"
        };

        // ------------------------------------------------------------------ H11
        //
        // Section 7: "a missing confirmation after the promote click or after /leave also keeps a
        // screenshot", and a failure "tells him on the screen line and, if Telegram is set up, on the
        // phone". Both were journal lines and nothing else: `ScreenGrab` was never called for a failed
        // frame, and LogGameSaid drops the Telegram case on the floor.
        //
        // The game's own "has become a leader of your party" notice never arrives here, which is exactly
        // the case the design is unsure about: PoE2 may be sitting on "Promote {0} to Party Leader?" and
        // nobody has ever seen what it does. Red first: shots 0 and an empty phone both passed.

        private static readonly string[] NoLeaderNotice =
        {
            "handover  eyes on",
            "handover  phone on",
            "handover  shots on",
            "handover  rows 0",
            "set       autoHandover = true",
            "press     btnStart",
            "typed     /trade 1 en                                within 8000",
            "handover  rows 4",
            "handover  notice joined Buyer4",
            "typed     /invite RunnerOne                           within 30000",
            "handover  notice invited RunnerOne",
            "handover  rows 4+runner",
            "handover-wait step Leader                             within 30000",

            "// no leader notice, ever: eight seconds and one retry, and it gives up after the click",
            "handover-wait why LeaderNotConfirmed                   within 60000",
            "red:      handover shots 0",
            "handover  shots 1",
            "red:      handover phone count 0",
            "handover  phone said не подтвердилась",
            "handover  strip не вышло: нет подтверждения лидерки",
            "handover  phone off",
            "handover  shots off"
        };

        // H9's own: a second profile on disk for the selector to load. It lives beside the exe
        // (ProfileStore.Dir), which under the quiet runner is this run's private TEMP - RunAll refuses the
        // scenario outright anywhere else, so a suite started by hand can never write over his profiles.
        private const string AltProfile = "e2e-handover-alt";

        private static void HandoverFromAnotherProfile(Settings s)
        {
            HandoverNoNextRound(s);
            ClearAltProfile();
            Settings other = E2EHarness.BaseSettings(s.GameLogPath);
            other.InviteSlots = 2;
            other.CharacterName = "Alt1";
            other.NormalisePool();
            ProfileStore.Save(AltProfile, other);
        }

        private static bool CanWriteProfiles()
        {
            string dir = ProfileStore.Dir;
            if (string.IsNullOrEmpty(dir)) return false;
            string temp = System.IO.Path.GetTempPath().TrimEnd(System.IO.Path.DirectorySeparatorChar);
            if (temp.Length == 0) return false;
            return dir.StartsWith(temp + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private static void ClearAltProfile()
        {
            if (!CanWriteProfiles()) return;
            try
            {
                string f = System.IO.Path.Combine(ProfileStore.Dir, ProfileStore.Sanitise(AltProfile) + ".json");
                if (System.IO.File.Exists(f)) System.IO.File.Delete(f);
            }
            catch (Exception) { }
        }
    }

    // The scripted reader. Built and installed by "handover eyes on", driven by the steps after it, and read
    // by the controller on its own thread - so everything it answers from is taken under its own lock.
    internal sealed class ScriptedHandoverSeam : IHandoverSeam
    {
        // How much further on each reading is stamped. See the file head: the agreement RULE stays the
        // core's, this only moves the clock the reader reports. "handover skew 0" turns it off.
        public const int SkewMs = 8000;

        private readonly object gate = new object();
        private readonly List<Notice> notices = new List<Notice>();
        private readonly string runner;
        private int members;
        private bool named = true;
        private bool runnerIn;
        private int skewMs = SkewMs;
        private DateTime at = DateTime.UtcNow;
        private int rowsRead, noticesRead, aimed;
        private bool aimFound = true;
        private bool noticesRefused;
        private int noticesGrabbed = -1;             // -1 = the whole stack came back

        public ScriptedHandoverSeam(string runnerChar) { runner = runnerChar ?? ""; }

        public void Rows(int buyers, bool withRunner, bool allNamed)
        {
            lock (gate) { members = buyers; runnerIn = withRunner; named = allNamed; }
        }

        public void Skew(int ms) { lock (gate) skewMs = ms < 0 ? 0 : ms; }
        public void Add(Notice n) { lock (gate) notices.Add(n); }
        public bool AimFound { set { lock (gate) aimFound = value; } }
        public bool NoticesRefused { set { lock (gate) noticesRefused = value; } }
        public int NoticesGrabbed { set { lock (gate) noticesGrabbed = value; } }
        public int RowsRead { get { lock (gate) return rowsRead; } }
        public int NoticesRead { get { lock (gate) return noticesRead; } }
        public int Aimed { get { lock (gate) return aimed; } }

        // The point the right-click really goes to. Inside this station's screen on purpose: PoeMouse
        // refuses a point past the edge before SendInput, and the step would then read as "the menu never
        // opened" rather than as what it is.
        private static int RowX { get { return Math.Max(1, Math.Min(212, ScreenGrab.ScreenWidth - 4)); } }
        private static int RowY { get { return Math.Max(1, Math.Min(270, ScreenGrab.ScreenHeight - 4)); } }

        public RowsReading ReadRows(bool names)
        {
            lock (gate)
            {
                rowsRead++;
                at = at.AddMilliseconds(skewMs);
                RowsReading r = new RowsReading();
                r.At = at;
                int total = members + (runnerIn ? 1 : 0);
                if (total <= 0)
                {
                    r.Seen = RowsSeen.None;
                    r.Rows = new PartyRow[0];
                    r.Members = 0;
                    r.AllNamed = true;
                    return r;
                }
                r.Seen = RowsSeen.Rows;
                r.Members = total;
                r.AllNamed = named;
                List<PartyRow> rows = new List<PartyRow>();
                for (int i = 0; i < members; i++)
                    rows.Add(Row(i, named ? "Buyer" + (i + 1).ToString(CultureInfo.InvariantCulture) : null));
                if (runnerIn) rows.Add(Row(members, named ? runner : null));
                r.Rows = rows.ToArray();
                return r;
            }
        }

        private static PartyRow Row(int slot, string name)
        {
            PartyRow row = new PartyRow();
            row.Slot = slot;
            row.Member = true;
            row.Framed = true;
            row.NameRun = true;
            row.Name = name;
            row.Note = "scripted";
            row.ClickX = RowX;
            row.ClickY = RowY;
            return row;
        }

        // The two clicks. Answered here and not by the real PoeMouse, for one measured reason: the window
        // station the offline suites run on refuses SendInput outright - the quiet runner proves it on every
        // run ("SendInput there: a mouse move of 0,0 -> accepted 0 of 1, win32 error 5") - so a real click
        // could only ever fail there and no scenario could be walked past it. This also keeps the harness's
        // own postcondition true for every scenario: nothing moved or clicked the mouse. That the LIVE path
        // goes to PoeMouse inside the sender's lease is pinned on the source, in WiringTests.
        private readonly List<string> clicked = new List<string>();

        public string ClickText { get { lock (gate) return string.Join(" | ", clicked.ToArray()); } }

        public bool RightClick(int x, int y, out string error)
        {
            error = "";
            lock (gate) clicked.Add("right " + x + "," + y);
            return true;
        }

        public bool Click(int x, int y, out string error)
        {
            error = "";
            lock (gate) clicked.Add("left " + x + "," + y);
            return true;
        }

        // Rows and Grabbed are answered the way the real reader answers them off a 1920x1080 frame: all
        // eight stack lines asked for, all eight grabbed. Without them the reading is not Whole, and the
        // promote step refuses to measure its click against a stack it was never shown (I5) - so a seam
        // that left them at zero would make every scenario here stop one step before the click.
        // "handover notices refused" scripts the other answer, which is what an alt-tab really produces.
        public NoticeReading ReadNotices()
        {
            lock (gate)
            {
                noticesRead++;
                NoticeReading nr = new NoticeReading();
                nr.At = DateTime.UtcNow;
                nr.Rows = Promote.NoticeLines;
                if (noticesRefused)
                {
                    nr.Why = "scripted: окно игры не впереди";
                    return nr;
                }
                nr.Seen = true;
                nr.Grabbed = noticesGrabbed < 0 ? Promote.NoticeLines : noticesGrabbed;
                nr.Notices = new List<Notice>(notices);
                nr.Lines = notices.Count;
                nr.Unreadable = Promote.NoticeLines - nr.Grabbed;
                return nr;
            }
        }

        public PromoteAim Aim(int x, int y)
        {
            lock (gate)
            {
                aimed++;
                PromoteAim a = new PromoteAim();
                if (!aimFound) { a.Reason = "scripted: no caption"; a.Looks = 3; return a; }
                a.Found = true;
                a.ClickX = Math.Max(1, Math.Min(x + 1, ScreenGrab.ScreenWidth - 2));
                a.ClickY = Math.Max(1, Math.Min(y + 1, ScreenGrab.ScreenHeight - 2));
                a.CentreY = a.ClickY;
                a.Dy = 95;
                a.Who = "RunnerAcc#4711";
                a.Looks = 2;
                return a;
            }
        }
    }

    // The two verbs. "handover <what> ..." acts or asserts what is true this instant; "handover-wait <what>
    // within <ms>" waits for the handover to reach a state. Both are registered in E2EScenarios' own switch,
    // the way every other area registers its own.
    internal static class E2EHandoverSteps
    {
        private const int UiLimitMs = 10000;
        private const int PollMs = 25;

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;

        public static string Act(E2EHarness h, string arg)
        {
            string what, rest;
            Split(arg, out what, out rest);
            MainForm f = Window(h);
            if (f == null) return "the window is gone";

            switch (what)
            {
                case "eyes": return Eyes(f, rest);
                case "skew": return Skew(f, rest);
                case "rows": return Rows(f, rest);
                case "notice": return AddNotice(f, rest);
                case "notices": return Notices(f, rest);
                case "aim": return SetAim(f, rest);
                case "clicks": return Clicks(h, rest);
                case "clicked": return Clicked(f, rest);
                case "panic": return Panic(f, rest);
                case "strip": return Strip(f, rest);
                case "phone": return Phone(rest);
                case "shots": return Shots(rest);
                case "ledger": return LedgerRow(f, rest);
                case "committed": return Says(f, "HandoverActive", rest, "committed");
                case "running": return Says(f, "HandoverRunning", rest, "running");
                default: return "\"handover\" has no word \"" + what + "\"";
            }
        }

        public static bool Wait(E2EHarness h, string arg, int ms, out string detail)
        {
            detail = "";
            string what, rest;
            Split(arg, out what, out rest);
            MainForm f = Window(h);
            if (f == null) { detail = "the window is gone"; return false; }

            Stopwatch sw = Stopwatch.StartNew();
            string last = "nothing";
            while (true)
            {
                h.Pump();
                string said;
                if (Reached(f, what, rest, out said)) return true;
                last = said;
                if (sw.ElapsedMilliseconds >= ms) break;
                Thread.Sleep(PollMs);
            }
            detail = "after " + ms + " ms the handover says " + last;
            return false;
        }

        private static bool Reached(MainForm f, string what, string rest, out string said)
        {
            HandoverView v = View(f);
            said = v == null ? "nothing" : v.Step + "/" + v.Why + " (" + v.Detail + ")";
            switch (what)
            {
                case "step":
                    return v != null && string.Equals(v.Step.ToString(), rest, StringComparison.OrdinalIgnoreCase);
                case "why":
                    return v != null && string.Equals(v.Why.ToString(), rest, StringComparison.OrdinalIgnoreCase);
                case "counting":
                    said = v == null ? "nothing" : v.Step + " with " + v.NextRoundIn + " s left";
                    return v != null && v.Step == HandoverStep.NextRoundWaiting && v.NextRoundIn > 0;
                case "gone":
                    bool running = Asks(f, "HandoverRunning");
                    said = running ? "a run is still going: " + said : "no run";
                    return !running;
                default:
                    said = "\"handover-wait\" has no word \"" + what + "\"";
                    return false;
            }
        }

        // ---------------------------------------------------------------- the words

        private static string Eyes(MainForm f, string rest)
        {
            if (rest != "on") return "\"handover eyes\" wants \"on\", got \"" + rest + "\"";
            string why = "";
            string refused = OnUi(f, delegate
            {
                string runner = (string)Member(f, "runnerChar");
                if (string.IsNullOrEmpty(runner)) { why = "no runner character is set"; return; }
                Set(f, "handoverSeam", new ScriptedHandoverSeam(runner));
                // And the window test: this station has NO foreground window at all - the quiet runner
                // measures and reports exactly that - so neither the loose nor the strict test can be made
                // true here by any title, and every line the handover types is one with no job behind it,
                // which is refused unless the strict test passes (design v5, 5.10). The seam says "the
                // window the suite drives IS the one the program was told to type into"; the typing still
                // goes to the harness's sink and never to a key.
                Set(f, "gameProbe", new Func<bool>(delegate { return true; }));
            });
            return refused.Length > 0 ? refused : why;
        }

        private static string Skew(MainForm f, string rest)
        {
            int ms;
            if (!int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out ms))
                return "\"handover skew\" wants a number of milliseconds, got \"" + rest + "\"";
            ScriptedHandoverSeam eyes = Script(f);
            if (eyes == null) return "no scripted seam: say \"handover eyes on\" first";
            eyes.Skew(ms);
            return "";
        }

        // "rows 4", "rows 4+runner", "rows 4 unnamed": how many BUYERS, whether the runner is among them,
        // and whether every row reads.
        private static string Rows(MainForm f, string rest)
        {
            ScriptedHandoverSeam eyes = Script(f);
            if (eyes == null) return "no scripted seam: say \"handover eyes on\" first";
            string[] parts = (rest ?? "").Split(' ');
            string head = parts.Length > 0 ? parts[0] : "";
            bool withRunner = head.EndsWith("+runner", StringComparison.OrdinalIgnoreCase);
            if (withRunner) head = head.Substring(0, head.Length - "+runner".Length);
            int buyers;
            if (!int.TryParse(head, NumberStyles.Integer, CultureInfo.InvariantCulture, out buyers))
                return "\"handover rows\" wants a count, got \"" + rest + "\"";
            bool named = true;
            for (int i = 1; i < parts.Length; i++)
                if (string.Equals(parts[i], "unnamed", StringComparison.OrdinalIgnoreCase)) named = false;
            eyes.Rows(buyers, withRunner, named);
            return "";
        }

        private static string AddNotice(MainForm f, string rest)
        {
            ScriptedHandoverSeam eyes = Script(f);
            if (eyes == null) return "no scripted seam: say \"handover eyes on\" first";
            string kind, name;
            Split(rest, out kind, out name);
            NoticeKind k;
            switch (kind.ToLowerInvariant())
            {
                case "invited": k = NoticeKind.Invited; break;
                case "joined": k = NoticeKind.Joined; break;
                case "left": k = NoticeKind.Left; break;
                case "leader": k = NoticeKind.BecameLeader; break;
                case "youleft": k = NoticeKind.YouLeft; break;
                default: return "\"handover notice\" has no kind \"" + kind + "\"";
            }
            Notice n = new Notice();
            n.Kind = k;
            n.Name = name ?? "";
            n.Y = 796;
            eyes.Add(n);
            return "";
        }

        // "notices refused" (nothing came back at all, which is what an alt-tab gives), "notices whole"
        // (every row did), "notices grabbed <n>" (n of the eight did - Seen, and silently short).
        private static string Notices(MainForm f, string rest)
        {
            ScriptedHandoverSeam eyes = Script(f);
            if (eyes == null) return "no scripted seam: say \"handover eyes on\" first";
            string what, count;
            Split(rest ?? "", out what, out count);
            if (what == "refused") { eyes.NoticesRefused = true; return ""; }
            if (what == "whole") { eyes.NoticesRefused = false; eyes.NoticesGrabbed = -1; return ""; }
            if (what == "grabbed")
            {
                int n;
                if (!int.TryParse(count, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                    return "\"handover notices grabbed\" wants a count, got \"" + count + "\"";
                eyes.NoticesRefused = false;
                eyes.NoticesGrabbed = n;
                return "";
            }
            return "\"handover notices\" wants \"refused\", \"whole\" or \"grabbed <n>\", got \"" + rest + "\"";
        }

        private static string SetAim(MainForm f, string rest)
        {
            ScriptedHandoverSeam eyes = Script(f);
            if (eyes == null) return "no scripted seam: say \"handover eyes on\" first";
            if (rest == "found") { eyes.AimFound = true; return ""; }
            if (rest == "lost") { eyes.AimFound = false; return ""; }
            return "\"handover aim\" wants \"found\" or \"lost\", got \"" + rest + "\"";
        }

        private static string Clicks(E2EHarness h, string rest)
        {
            int want;
            if (!int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out want))
                return "\"handover clicks\" wants a count, got \"" + rest + "\"";
            int got = h.MouseCount();
            return got == want ? ""
                : "the window moved or clicked the mouse " + got + " time(s), not " + want + ": " + h.MouseText();
        }

        // Where the seam was asked to click, in order. The real mouse is not touched at all, which the
        // harness checks for itself at the end of every scenario.
        private static string Clicked(MainForm f, string rest)
        {
            ScriptedHandoverSeam seam = Script(f);
            if (seam == null) return "no scripted seam: say \"handover eyes on\" first";
            string got = seam.ClickText;
            return string.Equals(got, rest, StringComparison.Ordinal) ? ""
                : "the seam was asked to click \"" + got + "\", not \"" + rest + "\"";
        }

        // The panic key, as the UI really meets it. The key itself is polled with GetAsyncKeyState deep in
        // the sender's wait (PoeInput.PanicKeyDown) and no suite can press it on this station - so what is
        // driven here is the step after it: ChatSender.PanicCore has already silenced the typing and
        // withdrawn the queue, and posts ShowStop(..., StopOrigin.Panic) to the UI thread. This calls that
        // same UI-side method, on the UI thread, with the same origin. The seq is the live one; a panic is
        // the one stop that is never dropped for being an older run's, which that call reads for itself.
        private static string Panic(MainForm f, string rest)
        {
            if (rest.Length > 0) return "\"handover panic\" takes no argument, got \"" + rest + "\"";
            return OnUi(f, delegate
            {
                ChatSender s = f.Sender;
                E2EHarness.Call(f, "ShowStop", "Паника", s == null ? 0 : s.DesireSeq, (int)StopOrigin.Panic);
            });
        }

        private static string Says(MainForm f, string predicate, string rest, string word)
        {
            bool want;
            if (string.Equals(rest, "yes", StringComparison.OrdinalIgnoreCase)) want = true;
            else if (string.Equals(rest, "no", StringComparison.OrdinalIgnoreCase)) want = false;
            else return "\"handover " + word + "\" wants yes or no, got \"" + rest + "\"";
            bool got = Asks(f, predicate);
            return got == want ? ""
                : "the window says " + word + " is " + got + ", not " + want;
        }

        // ------------------------------------------------- the strip, the phone, the shot, the ledger
        //
        // The four links the audit of 2026-12-23 found missing. Each step below walks the WHOLE chain the
        // program walks: the live run publishes a view, the form turns it into the strip's facts, and the
        // strip builds its item; the form's own give-up asks for a picture and a message on the phone; the
        // handover whispers the ledger to the runner through the real sender.

        // "handover strip <words>": the item the overlay's party strip would draw, right now, built the way
        // OverlayHost builds it - the form's facts through OverlayModel. "-" means no item at all.
        private static string Strip(MainForm f, string rest)
        {
            string got = "";
            string refused = OnUi(f, delegate
            {
                StripFacts facts = new StripFacts();
                f.HandoverFacts(ref facts);
                List<StripItem> items = OverlayModel.Items(facts, StripChecks.AllOff.WithHandover(true));
                got = items.Count == 0 ? "-" : items[0].Text;
            });
            if (refused.Length > 0) return refused;
            return string.Equals(got, rest, StringComparison.Ordinal) ? ""
                : "the strip's handover item says \"" + got + "\", not \"" + rest + "\"";
        }

        private static readonly List<string> PhoneSaid = new List<string>();
        private static int shotsAsked;

        // "handover phone on|off", "handover phone said <text>", "handover phone count <n>". The sender
        // itself is Tg.Send and has its own suites; what is proven here is that the form reaches for it.
        private static string Phone(string rest)
        {
            string what, arg;
            Split(rest, out what, out arg);
            switch (what)
            {
                case "on":
                    lock (PhoneSaid) PhoneSaid.Clear();
                    MainForm.HandoverPhoneHook = delegate(string text) { lock (PhoneSaid) PhoneSaid.Add(text ?? ""); };
                    return "";
                case "off":
                    MainForm.HandoverPhoneHook = null;
                    return "";
                case "said":
                    lock (PhoneSaid)
                    {
                        for (int i = 0; i < PhoneSaid.Count; i++)
                            if (PhoneSaid[i].IndexOf(arg, StringComparison.Ordinal) >= 0) return "";
                        return "nothing on the phone says \"" + arg + "\"; it was told: "
                            + (PhoneSaid.Count == 0 ? "nothing at all" : string.Join(" | ", PhoneSaid.ToArray()));
                    }
                case "count":
                    int want;
                    if (!int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out want))
                        return "\"handover phone count\" wants a number, got \"" + arg + "\"";
                    lock (PhoneSaid)
                        return PhoneSaid.Count == want ? ""
                            : "the phone was told " + PhoneSaid.Count + " thing(s), not " + want;
                default:
                    return "\"handover phone\" wants on, off, said <text> or count <n>, got \"" + rest + "\"";
            }
        }

        // "handover shots on|off", "handover shots <n>". No screen on this station can be grabbed, so the
        // grab itself is replaced; the thing under test is whether a give-up asks for one at all.
        private static string Shots(string rest)
        {
            if (rest == "on")
            {
                shotsAsked = 0;
                MainForm.HandoverShotHook = delegate(string why) { Interlocked.Increment(ref shotsAsked); };
                return "";
            }
            if (rest == "off") { MainForm.HandoverShotHook = null; return ""; }
            int want;
            if (!int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out want))
                return "\"handover shots\" wants on, off or a count, got \"" + rest + "\"";
            int got = Thread.VolatileRead(ref shotsAsked);
            return got == want ? "" : "the handover asked for " + got + " picture(s), not " + want;
        }

        // "handover ledger <name> <price>": a row in the party's ledger, so the handover has something to
        // hand over. Every name a scenario uses is invented.
        private static string LedgerRow(MainForm f, string rest)
        {
            string name, priceText;
            Split(rest, out name, out priceText);
            int price;
            if (name.Length == 0 || !int.TryParse(priceText, NumberStyles.Integer, CultureInfo.InvariantCulture, out price))
                return "\"handover ledger\" wants <name> <price>, got \"" + rest + "\"";
            // Straight into the round's own ledger (OverlayHost payLedger), which is the one the real
            // invite paths fill and the one the handover reads. A real invite would put the row there at
            // the asking price; this scenario needs a price it chose, so the field is set under its lock.
            return OnUi(f, delegate
            {
                DateTime now = DateTime.UtcNow;
                Ledger l = f.PayLedgerNow();
                // The round's Start has already begun an empty ledger under an id off the clock; the
                // scenario wants to name it, so an EMPTY one is begun again as #k7 and a filled one is
                // kept - the second row of a scenario must land in the same ledger as the first.
                if (l == null || l.Count == 0) l = Ledger.Begin("k7", now);
                l = l.WithInvite(name, price, JoinWay.Engine, now).WithJoined(name, now);
                Set(f, "payLedger", l);
            });
        }

        // ---------------------------------------------------------------- plumbing

        private static ScriptedHandoverSeam Script(MainForm f)
        {
            return Member(f, "handoverSeam") as ScriptedHandoverSeam;
        }

        private static HandoverView View(MainForm f)
        {
            HandoverView v = null;
            OnUi(f, delegate { v = (HandoverView)Call(f, "HandoverNow"); });
            return v;
        }

        private static bool Asks(MainForm f, string predicate)
        {
            bool answer = false;
            OnUi(f, delegate { answer = (bool)Call(f, predicate); });
            return answer;
        }

        private static MainForm Window(E2EHarness h)
        {
            if (h == null) return null;
            MainForm f = E2EHarness.F(h, "form") as MainForm;
            return f == null || f.IsDisposed ? null : f;
        }

        private static string OnUi(Form f, MethodInvoker work)
        {
            if (f == null || f.IsDisposed) return "the window is gone";
            Exception thrown = null;
            IAsyncResult r;
            try
            {
                r = f.BeginInvoke((MethodInvoker)delegate
                {
                    try { work(); }
                    catch (Exception ex) { thrown = ex; }
                });
            }
            catch (Exception ex) { return "the window refused the call: " + ex.Message; }
            if (!r.AsyncWaitHandle.WaitOne(UiLimitMs)) return "the window did not answer within " + UiLimitMs + " ms";
            if (thrown == null) return "";
            Exception cause = thrown is TargetInvocationException && thrown.InnerException != null
                ? thrown.InnerException : thrown;
            return cause.GetType().Name + ": " + cause.Message;
        }

        private static object Member(object o, string name)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo fi = t.GetField(name, Any);
                if (fi != null) return fi.GetValue(o);
                PropertyInfo pi = t.GetProperty(name, Any);
                if (pi != null && pi.CanRead) return pi.GetValue(o, null);
            }
            return null;
        }

        private static void Set(object o, string name, object value)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo fi = t.GetField(name, Any);
                if (fi != null) { fi.SetValue(o, value); return; }
            }
            throw new MissingFieldException(o.GetType().Name, name);
        }

        private static object Call(object o, string name)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                MethodInfo mi = t.GetMethod(name, Any, null, Type.EmptyTypes, null);
                if (mi != null) return mi.Invoke(o, null);
            }
            throw new MissingMethodException(o.GetType().Name, name);
        }

        private static void Split(string arg, out string head, out string rest)
        {
            string s = (arg ?? "").Trim();
            int sp = s.IndexOf(' ');
            head = sp < 0 ? s : s.Substring(0, sp);
            rest = sp < 0 ? "" : s.Substring(sp + 1).Trim();
        }
    }
}
