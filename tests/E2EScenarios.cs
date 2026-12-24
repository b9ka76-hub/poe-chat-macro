using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace PoeChatMacro
{
    // End-to-end rounds, offline. Each scenario opens the real window, lets its
    // watcher tail a Client.txt written here, its classifier and engine decide
    // and its sender type - into E2EHarness's sink, never into a game - and
    // closes it again. The step format is described above E2EStep, below the
    // scenarios. Every name is made up.
    //
    // Each scenario was first run with its "red:" line - a deliberately wrong
    // expectation - and went red; PCM_E2E_RED=1 runs those lines again.
    internal static class E2EScenarios
    {
        public static void RunAll()
        {
            TestKit.Suite("E2E: the real window, driven through its seams");
            string station = E2EHarness.StationName();
            if (Environment.UserInteractive)
            {
                TestKit.Skip("every E2E scenario", "this process is on an interactive window station (" + station
                    + "): the window would open on the owner's desktop - run the suites through tools\\quiet\\quiet.ps1");
                return;
            }
            Console.WriteLine("      window station " + station + ", not interactive; its screen reads "
                + ScreenGrab.ScreenWidth + "x" + ScreenGrab.ScreenHeight
                + (E2EScript.RedMode ? "; RED MODE (" + E2EScript.RedVariable + "=1): each red line replaces its step" : ""));

            foreach (E2EScenario sc in Scenarios()) E2EScript.Run(sc, Bugs);
        }

        private static E2EScenario[] Scenarios()
        {
            return new E2EScenario[]
            {
                new E2EScenario("1. auto-invite: one /invite per '+', again only after he left the area", null, false, AutoInvite),
                new E2EScenario("2. arrivals fill the party: the round stops, nobody else is invited", OnlyArrivalsFillThree, false, ArrivalsFill),
                new E2EScenario("3. the game's refusal stops the round, a player's copy of it does not", null, false, RefusalIsTheGames),
                new E2EScenario("4a. invite-back looks at the plate band and, with no plate, invites and clicks nothing", InviteBackOn, true, NoPlateNoInvite),
                new E2EScenario("4b. invite-back from the plate frame", InviteBackOn, true, PlateFromAFrame),
                new E2EScenario("5a. Stop lets the line in flight finish and types nothing after it; Start begins at step one", null, false, StopAndStartAgain),
                new E2EScenario("5b. Stop with an /invite queued behind the line in flight", null, false, StopWithAnInviteQueued),
                new E2EScenario("5c. Start pressed while the stopped line is still in flight", null, false, StartWhileTheLineIsInFlight),
                new E2EScenario("6. an arrival forged in a player's chat is not counted, the game's own line is", null, false, ForgedArrival),
                new E2EScenario("7. the party filled and the cycle stopped itself: a player leaving the zone types nothing", HisRefillSettings, false, RefillAfterAFullParty)
            };
        }

        private static void OnlyArrivalsFillThree(Settings s)
        {
            s.InviteSlots = 3;
            s.InviteOnlyGameFull = true;     // the invites alone never stop the round
        }

        private static void InviteBackOn(Settings s)
        {
            s.InviteBackOn = true;           // no stencil, no social key: the click sequence cannot run
        }

        // The two switches he was running that night, with three slots instead
        // of five to keep the round short. "Screen on" costs nothing here: the
        // panel is never calibrated in this window, so PollPanel leaves before
        // it grabs anything and the "panel" step is the only reading there is.
        private static void HisRefillSettings(Settings s)
        {
            s.InviteSlots = 3;
            s.InviteOnlyGameFull = true;     // invites alone never end the round: the panel does
            s.ScreenOn = true;
            s.ResumeOnLeave = true;          // the refill, as he had it
        }

        // The program's bugs these scenarios found. A "known" step names one;
        // it is reported, never counted, and fails the day it passes.
        //
        // Both findings are FIXED, so the table is empty and every step of 5b
        // and 5c is a counted one. Kept for the record, with what the fix was:
        //
        //   stop-types-queued    Stop did not stop the sender's QUEUE. The line
        //       in flight finished, then WorkerLoop called ServeInbox ->
        //       DrainInbox, which never looked at workerRunning, so every
        //       /invite or answer queued behind that line was typed AFTER the
        //       press. Fixed by the one sender (handover design v5, section 5):
        //       a Stop clears the DESIRE, the thread adopts that at its next
        //       pass, and a queued engine line is eligible only while a job is
        //       desired - or while the owner's own box says it may be typed with
        //       the spam stopped (MainForm.Typing.cs StopMacro,
        //       ChatSender.StopJob / EligibleQueued).
        //
        //   start-swallowed      Start pressed while the stopped line was still
        //       being typed was lost: StartMacro opened the round (NewRound,
        //       roundOpen, runOn) but LaunchWorker returned at "if (worker !=
        //       null && worker.IsAlive)" because the old sender had not left
        //       yet; that sender then saw workerRunning == false, left, and its
        //       PostStop(null) stopped the round it never served. Fixed by the
        //       same thing: there is ONE thread, a live one adopts the new
        //       desire, and EndJob posts a stop only while the desire it ran is
        //       still the current one (ChatSender.Settle / EndJobLocked).
        private static readonly Dictionary<string, string> Bugs = new Dictionary<string, string>();

        // ------------------------------------------------------------------ 1

        private static readonly string[] AutoInvite =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "journal   INVITE sent Buyer1               within 4000",
            "typed     /invite Buyer1                   within 4000",
            "// the same buyer again while he is still invited: no second /invite",
            "log       @From Buyer1: +",
            "journal   DECIDE action=ignore             within 4000",
            "settle                                     within 4000",
            "red:      count /invite Buyer1 = 2",
            "count     /invite Buyer1 = 1",
            "// he leaves the area, which ends the window; his next '+' is a new request",
            "log       : Buyer1 has left the area.",
            "journal   PARTY left Buyer1                within 4000",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "settle                                     within 4000",
            "count     /invite Buyer1 = 2",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ 2
        //
        // The brief's arrival line was ": Buyer1 has joined the party."; the
        // client writes arrivals as "has joined the area." (ChatLog.JoinedTail,
        // and the design spec: that is the one usable signal in Client.txt).

        private static readonly string[] ArrivalsFill =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "log       @From Buyer2: +",
            "log       @From Buyer3: +",
            "typed     /invite Buyer1                   within 4000",
            "typed     /invite Buyer2                   within 4000",
            "typed     /invite Buyer3                   within 4000",
            "log       : Buyer1 has joined the area.",
            "log       : Buyer2 has joined the area.",
            "journal   PARTY arrived Buyer2 arrived=2   within 4000",
            "// two of three: the round goes on",
            "settle                                     within 4000",
            "nojournal CYCLE stop asked",
            "log       : Buyer3 has joined the area.",
            "red:      journal CYCLE stop: Party full - 2 in the party.   within 4000",
            "journal   CYCLE stop: Party full - 3 in the party.   within 4000",
            "stopped                                    within 4000",
            "status    Party full - 3 in the party.     within 2000",
            "// a fourth buyer is written down, not invited",
            "log       @From Buyer4: +",
            "journal   DECIDE action=queued             within 4000",
            "nojournal INVITE sent Buyer4",
            "quiet                                      for 600",
            "count     /invite Buyer4 = 0"
        };

        // ------------------------------------------------------------------ 3

        private static readonly string[] RefusalIsTheGames =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "// the game's sentence, typed by players in trade, global, party, guild and local chat",
            "log       $Seller1: Failed to send invitation because your party is already full.",
            "log       #Seller2: Failed to send invitation because your party is already full.",
            "log       %Seller3: Failed to send invitation because your party is already full.",
            "log       &Seller4: Failed to send invitation because your party is already full.",
            "log       Seller5: Failed to send invitation because your party is already full.",
            "journal   APP distrust parse=PartyFull engine=None channel=Trade   within 4000",
            "// a whisper after them: once its /invite is typed, every line above was heard",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "settle                                     within 4000",
            "red:      journal CYCLE stop asked         within 1500",
            "nojournal CYCLE stop asked",
            "// the game's own line",
            "log       : Failed to send invitation because your party is already full.",
            "journal   CYCLE stop: The game says the party is full.   within 4000",
            "stopped                                    within 4000",
            "status    The game says the party is full. within 2000"
        };

        // ------------------------------------------------------------------ 4

        // As far as the real window can be driven at this commit: its own eyes
        // (model.bin beside the exe, loaded by LoadEyes), a round running, the
        // game "in front" - and the plate band is copied off the station's
        // screen, where no plate is.
        private static readonly string[] NoPlateNoInvite =
        {
            "journal   SCREEN eyes loaded               within 4000",
            "game-in-front",
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "grabbed                                    within 6000",
            "settle                                     within 4000",
            "red:      count /invite * = 1",
            "count     /invite * = 0",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // The brief's scenario 4: the plate frame -> "/invite <the name read>"
        // typed once, and not again within InviteNotice.RepeatSeconds. The
        // frame step reads the plate with the real reader, then tries to put
        // the frame in front of the window, which nothing allows yet.
        private static readonly string[] PlateFromAFrame =
        {
            "game-in-front",
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "frame     social-panel-friends-tab-and-invite-notice-1919x1079.png",
            "// with a seam the scenario goes on, the name being the one read off the frame (never printed):",
            "//   typed  /invite <name>  within 6000   then  settle within 6000   then  count /invite <name> = 1",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ 5
        //
        // "No advert twice in one channel" is read as: every advert follows its
        // own channel join. A new round joins its first channel again, which is
        // the restart the brief asks for.

        private static readonly string[] StopAndStartAgain =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "hold",
            "inflight  $WTS e2e advert                  within 4000",
            "press     btnStop",
            "release",
            "stopped                                    within 4000",
            "last      $WTS e2e advert",
            "quiet                                      for 600",
            "// Start again",
            "mark",
            "press     btnStart",
            "red:      next $WTS e2e advert             within 4000",
            "next      /trade 1 en                      within 4000",
            "typed     $WTS e2e advert                  within 4000",
            "typed     /trade 2 en                      within 4000",
            "typed     $WTS e2e advert                  within 4000",
            "press     btnStop",
            "stopped                                    within 4000",
            "check     one-advert-per-join"
        };

        private static readonly string[] StopWithAnInviteQueued =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "hold",
            "inflight  $WTS e2e advert                  within 4000",
            "log       @From Buyer5: +",
            "journal   INVITE sent Buyer5               within 4000",
            "queued    1                                within 2000",
            "press     btnStop",
            "release",
            "stopped                                    within 4000",
            "count     /invite Buyer5 = 0",
            "last      $WTS e2e advert"
        };

        private static readonly string[] StartWhileTheLineIsInFlight =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "hold",
            "inflight  $WTS e2e advert                  within 4000",
            "press     btnStop",
            "mark",
            "press     btnStart",
            "release",
            "typed     /trade 1 en                      within 4000",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ 6
        //
        // The brief's forgery was "$Seller2: Buyer3 has joined the party."; it
        // is written here with the arrival shape the program counts ("area"),
        // so that the line would be an arrival if it were believed.

        private static readonly string[] ForgedArrival =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer3: +",
            "typed     /invite Buyer3                   within 4000",
            "// his arrival, typed by a player in trade, global, party and local chat",
            "log       $Seller2: Buyer3 has joined the area.",
            "log       #Seller2: Buyer3 has joined the area.",
            "log       %Seller2: Buyer3 has joined the area.",
            "log       Seller2: Buyer3 has joined the area.",
            "journal   APP distrust parse=Joined engine=None channel=Trade   within 4000",
            "// a whisper after them: once it is journaled, every line above was heard",
            "log       @From Probe1: zzz",
            "journal   CHAT Probe1: zzz                 within 4000",
            "red:      journal PARTY arrived Buyer3     within 1500",
            "nojournal PARTY arrived Buyer3",
            "field     engine.Arrived = 0",
            "// the game's own line",
            "log       : Buyer3 has joined the area.",
            "journal   PARTY arrived Buyer3 arrived=1   within 4000",
            "field     engine.Arrived = 1",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ 7
        //
        // His journal of 1.15.0, 2026-12-23. The party filled at 01:53:53 and
        // the cycle stopped itself ("Party full - 5 on screen."); he never
        // pressed Stop, so the round stayed open and he went off to carry. At
        // 01:55:41 one of them stepped out of the area, the panel read four,
        // and the spam started again in the middle of the carry - five seconds
        // before he stopped it by hand. The same at 02:06:54.
        //
        // The whole chain is the window's own: its watcher reads the whispers,
        // its engine decides, its sender types. Only the panel reading comes
        // from the harness, for the reason written above E2EHarness.Panel.
        private static readonly string[] RefillAfterAFullParty =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "log       @From Buyer2: +",
            "log       @From Buyer3: +",
            "typed     /invite Buyer1                   within 4000",
            "typed     /invite Buyer2                   within 4000",
            "typed     /invite Buyer3                   within 4000",
            "// the panel reads three: the cycle stops itself and the round stays open",
            "panel     3",
            "journal   CYCLE stop asked: Party full - 3 on screen.   within 4000",
            "stopped                                    within 4000",
            "field     engine.PartyFull = True",
            "field     roundOpen = True",
            "field     runOn = True",
            "// he is carrying now; one of them steps out of the zone",
            "mark",
            "panel     2",
            "red:      journal CYCLE resume             within 1500",
            "nojournal CYCLE resume",
            "quiet                                     for 1200",
            "count     * = 0",
            "// and it stays quiet however the party empties after that",
            "panel     1",
            "panel     0",
            "nojournal CYCLE resume",
            "quiet                                     for 1200",
            "count     * = 0",
            "field     engine.WasFull = True",
            "// another man costs him a press of Start, and that is the only",
            "// thing that brings the spam back. (His own Stop is disabled by",
            "// then - the cycle stopped itself; that evening he used F9.)",
            "press     btnStart",
            "field     engine.WasFull = False",
            "typed     /trade 1 en                      within 4000",
            "press     btnStop",
            "stopped                                    within 4000"
        };
    }

    // ==================================================================== the scenario format
    //
    // One step a line, a verb and its words; a wait ends in "within <ms>",
    // an observation window in "for <ms>". "Since the mark" is since the
    // scenario began, until a "mark" step moves it.
    //
    //   log <message>                  a line of Client.txt, with the client's header
    //   press <field>                  click the control in that field of MainForm (shown and enabled only)
    //   hold / release                 the next typed line stays in flight until release
    //   mark                           counts start again from here
    //   game-in-front                  the station has no game window: make every window count as it
    //   typed <line> within <ms>       the k-th "typed <line>" since the mark wants the k-th such line
    //   next <line> within <ms>        the first line typed since the mark is exactly this one
    //   count <line> = <n>             typed since the mark, exactly n times ("<prefix>*" for a prefix)
    //   last <line>                    the last line typed so far
    //   settle within <ms>             two more lines typed: the sender has drained its queue since now
    //   quiet for <ms>                 nothing typed for that long
    //   stopped within <ms>            the sender has stopped and its thread is gone
    //   inflight <line> within <ms>    a held line is in flight, and it is this one
    //   queued <n> within <ms>         the sender's inbox holds n lines
    //   journal <KIND> <text> within <ms>   the k-th such step wants the k-th journal line of KIND holding text
    //   nojournal <KIND> <text>        no journal line of KIND holds text since the mark
    //   status <text> within <ms>      the status line says it
    //   field <path> = <value>         a field of the window, by a dotted path
    //   grabbed within <ms>            the window copied the screen (GrabHook heard it)
    //   check one-advert-per-join      no advert twice in one channel
    //   frame <file>                   put a POE_FRAMES frame in front of the window
    //   panel <n>                      one reading of the party panel (E2EHarness.Panel)
    //   seen <n> [stale]               the party panel showed n people (E2EPartyScenarios.Seen)
    //   tg <what> ... within <ms>      Telegram's own waits (E2ETelegramScenarios lists the sub-words)
    //   phone <what> ...               the phone's side, and its negatives (same file)
    //
    // The screen area's own steps (E2EScreenScenarios.cs implements them; no
    // other area needs them, so they stand apart at the end of the list):
    //
    //   tab <page[ > section]>         select that page of the shell, and a section of Settings inside it
    //   press-text <caption>           click the button with that caption (the screen buttons are
    //                                  local variables, so "press <field>" cannot reach them)
    //   says <text> within <ms>        MainForm.screenNote - the vision line under the buttons - holds it
    //   grabs <n> within <ms>          the window has copied the screen n times in all (GrabHook counted)
    //   frame-read <file> <check> = <value>   a real POE_FRAMES frame through the real readers
    //                                  (checks: panel, panel-shape, plate, plate-again, notices)
    //   set <path> = <value>           write one value into the window (the settings area; E2EUi.Set)
    //   click <caption>                click the one shown, enabled button or switch that says it (E2EUi.Click)
    //   aged <line>                    queue that line in the sender's inbox, stamped two minutes ago
    //   logsplit <k> <message> / logsplit rest   a line written in two pieces, the cut inside a
    //                                  UTF-8 character (the log-tail area; E2ELogScenarios.cs)
    //   replace shorter <message> / replace longer <first> ;; <last>   Client.txt replaced by
    //                                  another file (the log-tail area; E2ELogScenarios.cs)
    //   bot <what> ... within <ms>     what reached the Telegram stand-in (E2ETelegramScenarios2 lists the sub-words)
    //   refuse <mode> <method>         how that stand-in refuses from now on (same file)
    //   gateway <what>                 the paid gateway, answered on 127.0.0.1: its own forms and its own
    //                                  reasons are documented in tests\E2EGatewayScenarios.cs, which no
    //                                  other area needs
    //   handover <what> ...            the automatic handover's own steps - the scripted reader it reads
    //                                  with, the rows and notices it answers, and what is true of it now
    //                                  (tests\E2EHandoverScenarios.cs lists the sub-words)
    //   handover-wait <what> within <ms>   waits for the handover to reach a step (same file)
    //   tab <field> <n>                click item n of the selector in that field (E2ESenderScenarios.cs)
    //   click <caption>                click the one visible, enabled control with that caption
    //   hotkey start|stop|macro <n>    post WM_HOTKEY to the window, as Windows would
    //   clipboard put|is <text>        this window station's clipboard
    //
    // "red: <step>" is the deliberately wrong expectation the scenario was
    // first run with; PCM_E2E_RED=1 runs it in place of the step after it, and
    // the scenario must then fail. "known <bug>: <step>" states the intended
    // behaviour where the program is known to fail it: reported as a skip
    // naming the bug, not counted - and a failure once it passes.
    internal sealed class E2EStep
    {
        public string Source = "";
        public string Verb = "";
        public string Arg = "";
        public string Kind = "";
        public string Want = "";
        public int Ms = -1;
        public string Known;
        public bool Red;

        private static readonly Regex Limit = new Regex(@"\s+(within|for)\s+(\d+)\s*$");
        private static readonly string[] Timed = {
            "typed", "next", "settle", "quiet", "stopped", "inflight", "queued", "journal", "status",
            "grabbed", "tg", "says", "grabs", "bot", "handover-wait" };
        private static readonly string[] Untimed = {
            "log", "press", "hold", "release", "mark", "game-in-front", "count", "last", "nojournal",
            "field", "check", "frame", "panel", "seen", "phone", "tab", "press-text",
            "frame-read", "set", "click", "aged", "logsplit", "replace", "refuse", "gateway",
            "hotkey", "clipboard", "rail-tab", "rail-click", "handover", "overlay", "paste" };

        public bool Expects
        {
            get
            {
                // every step that only ACTS - nothing is asserted by it
                return Verb != "log"
                    && Verb != "press"
                    && Verb != "hold"
                    && Verb != "release"
                    && Verb != "mark"
                    && Verb != "game-in-front"
                    && Verb != "panel"
                    && Verb != "tab"
                    && Verb != "press-text";
            }
        }

        public static E2EStep Parse(string line, out string error)
        {
            error = "";
            E2EStep st = new E2EStep();
            string s = (line ?? "").Trim();
            st.Source = s;
            if (s.StartsWith("red:", StringComparison.Ordinal)) { st.Red = true; s = s.Substring(4).Trim(); st.Source = s; }
            if (s.StartsWith("known ", StringComparison.Ordinal))
            {
                int colon = s.IndexOf(':');
                if (colon < 0) { error = "\"known\" wants \"known <bug>: <step>\": " + line; return null; }
                st.Known = s.Substring(6, colon - 6).Trim();
                s = s.Substring(colon + 1).Trim();
            }

            int sp = s.IndexOf(' ');
            st.Verb = sp < 0 ? s : s.Substring(0, sp);
            string rest = sp < 0 ? "" : s.Substring(sp + 1).Trim();
            bool timed = Array.IndexOf(Timed, st.Verb) >= 0;
            if (!timed && Array.IndexOf(Untimed, st.Verb) < 0) { error = "no verb \"" + st.Verb + "\": " + line; return null; }

            if (timed)
            {
                Match m = Limit.Match(rest.Length > 0 ? " " + rest : rest);
                if (!m.Success) { error = "\"" + st.Verb + "\" wants a limit (within/for <ms>): " + line; return null; }
                st.Ms = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                rest = (" " + rest).Substring(0, m.Index).Trim();
            }

            if (st.Verb == "journal" || st.Verb == "nojournal")
            {
                int k = rest.IndexOf(' ');
                if (k < 0) { error = "\"" + st.Verb + "\" wants a KIND and a text: " + line; return null; }
                st.Kind = rest.Substring(0, k);
                rest = rest.Substring(k + 1).Trim();
            }
            if (st.Verb == "count" || st.Verb == "field" || st.Verb == "set")
            {
                int eq = rest.LastIndexOf(" = ", StringComparison.Ordinal);
                if (eq < 0) { error = "\"" + st.Verb + "\" wants \"<what> = <value>\": " + line; return null; }
                st.Want = rest.Substring(eq + 3).Trim();
                rest = rest.Substring(0, eq).Trim();
            }
            st.Arg = rest;
            return st;
        }
    }

    internal sealed class E2EScenario
    {
        public readonly string Title;
        public readonly Action<Settings> Configure;
        public readonly bool Eyes;
        public readonly string[] Lines;

        public E2EScenario(string title, Action<Settings> configure, bool eyes, string[] lines)
        {
            Title = title;
            Configure = configure;
            Eyes = eyes;
            Lines = lines;
        }
    }

    internal static class E2EScript
    {
        public const string RedVariable = "PCM_E2E_RED";

        public static bool RedMode
        {
            get { return Environment.GetEnvironmentVariable(RedVariable) == "1"; }
        }

        // The steps to run: comments out, and each red line either dropped or,
        // in red mode, put in place of the step after it.
        public static List<E2EStep> Compile(string[] lines, bool red, out string error)
        {
            error = "";
            List<E2EStep> steps = new List<E2EStep>();
            E2EStep pendingRed = null;
            foreach (string raw in lines)
            {
                string t = raw.Trim();
                if (t.Length == 0 || t.StartsWith("//", StringComparison.Ordinal)) continue;
                E2EStep st = E2EStep.Parse(t, out error);
                if (st == null) return null;
                if (st.Red)
                {
                    if (pendingRed != null) { error = "two red lines in a row: " + t; return null; }
                    pendingRed = st;
                    continue;
                }
                if (pendingRed != null && red) { steps.Add(pendingRed); pendingRed = null; continue; }
                pendingRed = null;
                steps.Add(st);
            }
            if (pendingRed != null) { error = "a red line with no step after it: " + pendingRed.Source; return null; }
            return steps;
        }

        public static void Run(E2EScenario sc, IDictionary<string, string> bugs)
        {
            TestKit.Suite("E2E " + sc.Title);
            string error;
            List<E2EStep> steps = Compile(sc.Lines, RedMode, out error);
            if (steps == null) { TestKit.Check(false, "the scenario reads", error); return; }

            Stopwatch took = Stopwatch.StartNew();
            E2EHarness h = new E2EHarness();
            string why = h.Start(sc.Configure, sc.Eyes);
            if (why.StartsWith(E2EHarness.SkipMark, StringComparison.Ordinal))
            {
                TestKit.Skip("the whole scenario", why.Substring(E2EHarness.SkipMark.Length));
                h.Stop();
                return;
            }
            TestKit.Check(why.Length == 0, "the window opens, tails its log and has every seam in place", why);

            for (int i = 0; why.Length == 0 && i < steps.Count; i++)
            {
                if (Step(h, steps[i], bugs)) continue;
                for (int k = i + 1; k < steps.Count; k++) Console.WriteLine("      - not run: " + steps[k].Source);
                break;
            }
            Finish(h, took);
        }

        // Runs one step and reports it. False ends the scenario.
        private static bool Step(E2EHarness h, E2EStep st, IDictionary<string, string> bugs)
        {
            string detail;
            bool ok;
            try { ok = Do(h, st, out detail); }
            catch (Exception ex)
            {
                Exception why = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                ok = false;
                detail = "the step threw " + why.GetType().Name + ": " + why.Message;
            }
            string fault = h.UiFault();
            if (fault.Length > 0) { ok = false; detail = "the window threw " + fault; }

            if (!ok && detail.StartsWith(E2EHarness.SkipMark, StringComparison.Ordinal))
            {
                TestKit.Skip(st.Source, detail.Substring(E2EHarness.SkipMark.Length));
                return false;
            }
            if (st.Known != null)
            {
                string bug;
                if (!bugs.TryGetValue(st.Known, out bug)) bug = "(no description)";
                if (ok)
                {
                    TestKit.Check(false, st.Source, "marked known (" + st.Known + ") but it passes now: the bug is fixed, take the mark off");
                    return true;
                }
                Console.WriteLine("SKIP  " + st.Source + "   [KNOWN FAILURE, not counted - " + st.Known + ": " + bug
                    + " | seen: " + detail + "]");
                return false;
            }
            if (!st.Expects && ok)
            {
                Console.WriteLine("      > " + st.Source + (detail.Length > 0 ? "   (" + detail + ")" : ""));
                return true;
            }
            TestKit.Check(ok, st.Source, detail);
            return ok;
        }

        private static bool Do(E2EHarness h, E2EStep st, out string detail)
        {
            detail = "";
            Stopwatch sw = Stopwatch.StartNew();
            bool ok;
            switch (st.Verb)
            {
                case "log": h.Log(st.Arg); return true;
                case "hold": h.Hold(); return true;
                case "release": h.Release(); return true;
                case "mark": h.Mark(); return true;
                case "press": detail = h.Press(st.Arg); return detail.Length == 0;
                case "game-in-front": detail = h.GameInFront(); return detail.Length == 0;
                case "panel": detail = h.Panel(int.Parse(st.Arg, CultureInfo.InvariantCulture)); return detail.Length == 0;

                case "typed":
                {
                    int k = h.ExpectTyped(st.Arg);
                    ok = h.WaitUntil(delegate { return h.CountSinceMark(st.Arg) >= k; }, st.Ms);
                    detail = ok ? Took(sw) : "wanted it " + k + " time(s) since the mark, typed " + h.CountSinceMark(st.Arg)
                        + "; since the mark: " + h.TypedText(true, 30);
                    return ok;
                }
                case "next":
                {
                    ok = h.WaitUntil(delegate { return h.CountSinceMark("*") >= 1; }, st.Ms) && h.FirstSinceMark() == st.Arg;
                    detail = ok ? Took(sw) : "the first line since the mark: " + (h.FirstSinceMark() ?? "none within " + st.Ms + " ms");
                    return ok;
                }
                case "count":
                {
                    int n = h.CountSinceMark(st.Arg);
                    detail = n.ToString(CultureInfo.InvariantCulture) == st.Want ? "" : "typed " + n + " time(s); since the mark: " + h.TypedText(true, 30);
                    return detail.Length == 0;
                }
                case "last":
                    detail = h.LastTyped() == st.Arg ? "" : "the last line: " + (h.LastTyped() ?? "none") + "; all: " + h.TypedText(false, 30);
                    return detail.Length == 0;
                case "settle":
                {
                    int from = h.TypedCount();
                    ok = h.WaitUntil(delegate { return h.TypedCount() >= from + 2; }, st.Ms);
                    detail = ok ? Took(sw) : "the sender typed " + (h.TypedCount() - from) + " of 2 lines - it is not running";
                    return ok;
                }
                case "quiet":
                {
                    int from = h.TypedCount();
                    ok = !h.WaitUntil(delegate { return h.TypedCount() > from; }, st.Ms);
                    detail = ok ? "" : "typed after " + sw.ElapsedMilliseconds + " ms: " + h.LastTyped();
                    return ok;
                }
                case "stopped":
                    ok = h.WaitUntil(h.WorkerIdle, st.Ms);
                    detail = ok ? Took(sw) : "the sender is still running; status: " + h.Status();
                    return ok;
                case "inflight":
                    ok = h.WaitUntil(delegate { return h.InFlight() == st.Arg; }, st.Ms);
                    detail = ok ? Took(sw) : "in flight: " + (h.InFlight() ?? "nothing") + "; typed: " + h.TypedText(false, 30);
                    return ok;
                case "queued":
                    ok = h.WaitUntil(delegate { return h.InboxCount().ToString(CultureInfo.InvariantCulture) == st.Arg; }, st.Ms);
                    detail = ok ? Took(sw) : "the inbox holds " + h.InboxCount();
                    return ok;
                case "journal":
                {
                    int k = h.ExpectJournal(st.Kind, st.Arg);
                    ok = h.WaitUntil(delegate { return h.JournalCount(st.Kind, st.Arg) >= k; }, st.Ms);
                    detail = ok ? Took(sw) : "wanted " + k + ", found " + h.JournalCount(st.Kind, st.Arg) + "; " + st.Kind
                        + " since the mark: " + Cut(h.JournalText(st.Kind, true, ""));
                    return ok;
                }
                case "nojournal":
                    h.Pump();
                    ok = h.JournalCount(st.Kind, st.Arg) == 0;
                    detail = ok ? "" : "found: " + Cut(h.JournalText(st.Kind, true, ""));
                    return ok;
                case "status":
                    ok = h.WaitUntil(delegate { return h.Status().IndexOf(st.Arg, StringComparison.Ordinal) >= 0; }, st.Ms);
                    detail = ok ? "" : "the status line says: " + h.Status();
                    return ok;
                case "field":
                {
                    string got = h.Field(st.Arg);
                    detail = got == st.Want ? "" : "it is " + got;
                    return detail.Length == 0;
                }
                case "grabbed":
                    ok = h.WaitUntil(delegate { return h.GrabCount() > 0; }, st.Ms);
                    detail = ok ? Took(sw) + ", " + h.GrabText() : "no grab within " + st.Ms + " ms; the screen here is "
                        + ScreenGrab.ScreenWidth + "x" + ScreenGrab.ScreenHeight;
                    return ok;
                case "check":
                    if (st.Arg != "one-advert-per-join") { detail = "no check \"" + st.Arg + "\""; return false; }
                    detail = h.OneAdvertPerJoin();
                    return detail.Length == 0;
                case "frame":
                    return Frame(h, st.Arg, out detail);
                // The party area's own step; its reason for existing, and what it
                // does not reproduce, are written above E2EPartyScenarios.Seen.
                case "seen":
                    detail = E2EPartyScenarios.Seen(h, st.Arg);
                    return detail.Length == 0;
                // Telegram's own two steps. Only that area needs them, so they
                // live with its scenarios (tests\E2ETelegramScenarios.cs, where
                // the sub-words are listed) and are only dispatched here.
                case "tg":
                case "phone":
                    return E2ETelegramScenarios.Step(h, st, out detail);
                // ---- the screen area's own steps (E2EScreenScenarios.cs) ----
                case "tab": detail = E2EScreen.Tab(h, st.Arg); return detail.Length == 0;
                case "press-text": detail = E2EScreen.PressText(h, st.Arg); return detail.Length == 0;
                case "says": return E2EScreen.Says(h, st.Arg, st.Ms, out detail);
                case "grabs": return E2EScreen.Grabs(h, st.Arg, st.Ms, out detail);
                case "frame-read": return E2EScreen.FrameRead(st.Arg, out detail);
                // The settings area's own two steps (E2ESettingsScenarios.cs, E2EUi).
                case "set":
                    detail = E2EUi.Set(h, st.Arg, st.Want); return detail.Length == 0;
                case "click":
                    detail = E2EUi.Click(h, st.Arg); return detail.Length == 0;
                // The queue's own ageing (MainForm.Typing.cs InboxMaxAgeMs, 90 s)
                // cannot be reached by waiting: this hands the window's send
                // inbox a line already two minutes old, through the overload
                // MainForm keeps for the suites. E2EInviteScenarios2 explains
                // why that is the only way, and tests the step itself.
                case "aged":
                {
                    object f = E2EHarness.F(h, "form");
                    if (f == null) { detail = "the window is gone"; return false; }
                    E2EHarness.Call(f, "PostChatLine", st.Arg, DateTime.UtcNow.AddMinutes(-2));
                    detail = "queued as if it had waited two minutes";
                    return true;
                }
                // The log-tail area's own two steps (E2ELogScenarios.cs), which
                // write into Client.txt in a way "log" cannot.
                case "logsplit": return E2ELogSteps.Split(h, st.Arg, out detail);
                case "replace": return E2ELogSteps.Replace(h, st.Arg, out detail);
                // The two steps the Telegram refusals need. Only that area
                // needs them, so they live with its scenarios
                // (tests\E2ETelegramScenarios2.cs, where the sub-words are
                // listed) and are only dispatched here.
                case "bot":
                case "refuse":
                    return E2ETelegramScenarios2.Step(h, st, out detail);
                // Its own area's step, kept in its own file: the gateway is the
                // one seam a scenario has to BUILD rather than only watch.
                case "gateway":
                    return E2EGatewayScenarios.GatewayStep(h, st.Arg, out detail);
                // The sender area's own steps, bodies in tests\E2ESenderScenarios.cs.
                case "handover": detail = E2EHandoverSteps.Act(h, st.Arg); return detail.Length == 0;
                case "handover-wait": return E2EHandoverSteps.Wait(h, st.Arg, st.Ms, out detail);
                case "rail-tab": detail = E2ESenderSteps.Tab(h, st.Arg); return detail.Length == 0;
                case "rail-click": detail = E2ESenderSteps.Click(h, st.Arg); return detail.Length == 0;
                case "hotkey": detail = E2ESenderSteps.Hotkey(h, st.Arg); return detail.Length == 0;
                case "clipboard": detail = E2ESenderSteps.Board(st.Arg); return detail.Length == 0;
                // The widgets area's own step: what the overlay window really DRAWS, and what the feed
                // behind it still holds (tests\E2EWidgetScenarios.cs, where its sub-words are listed).
                case "overlay": detail = E2EWidgetScenarios.Step(h, st.Arg); return detail.Length == 0;
                // The two pastes' own step: the order of two journal lines, and emptying one of the
                // owner's panes through the real control (tests\E2EPasteScenarios.cs, where its
                // sub-words are listed).
                case "paste": detail = E2EPasteScenarios.Step(h, st.Arg); return detail.Length == 0;
            }
            detail = "no verb \"" + st.Verb + "\"";
            return false;
        }

        // The frame is read with the real reader first, so that a scenario
        // is never blocked by a picture that shows nothing; the name is never
        // printed, only its length.
        private static bool Frame(E2EHarness h, string file, out string detail)
        {
            FrameEyes frame = E2EHarness.LoadFrame(file, out detail);
            if (frame == null) return false;
            string account;
            string name = InviteNotice.Find(frame, 1920, 1080, out account, null);
            if (name == null) { detail = "the real reader finds no invite plate on " + file; return false; }
            Console.WriteLine("      > the real reader finds the plate on " + file + " and a name of " + name.Length + " characters");
            detail = h.ShowFrame(frame);
            return false;
        }

        private static void Finish(E2EHarness h, Stopwatch took)
        {
            string left = h.Stop();
            Console.WriteLine("      typed " + h.TypedCount() + ": " + h.TypedText(false, 40));
            if (h.GrabCount() > 0) Console.WriteLine("      " + h.GrabText());
            TestKit.Check(left.Length == 0, "the window closes and no thread of its own is left", left);
            TestKit.Check(h.MouseCount() == 0, "nothing moved or clicked the mouse", h.MouseText());
            string faults = h.HookFaults();
            TestKit.Check(faults.Length == 0, "no listener at a seam failed", faults);
            // The expected ERRORs. One: a window with no model.bin beside it says it is blind.
            // Two: the overlay's shield cannot stand inside a suite, because the HARNESS holds the
            // two seams it needs (ScreenGrab.GrabHook and PoeMouse.SendHook - OverlayShield.Start
            // refuses while anybody else has them), so every scenario that switches the overlay on
            // journals that line. It is the harness' own doing, not the program's.
            string errors = h.JournalText(Journal.Error, false, "eyes off", "щит не встал");
            TestKit.Check(errors.Length == 0, "the journal holds no ERROR line", Cut(errors));
            Console.WriteLine("      " + took.ElapsedMilliseconds + " ms");
        }

        private static string Took(Stopwatch sw)
        {
            return "in " + sw.ElapsedMilliseconds + " ms";
        }

        private static string Cut(string s)
        {
            return s.Length <= 600 ? s : s.Substring(0, 600) + "...";
        }
    }
}
