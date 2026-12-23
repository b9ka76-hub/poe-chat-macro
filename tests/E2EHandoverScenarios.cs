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

            foreach (E2EScenario sc in Scenarios()) E2EScript.Run(sc, Bugs);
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
                    HandoverNoNextRound, true, OneReadingIsNotFull)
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

        public ScriptedHandoverSeam(string runnerChar) { runner = runnerChar ?? ""; }

        public void Rows(int buyers, bool withRunner, bool allNamed)
        {
            lock (gate) { members = buyers; runnerIn = withRunner; named = allNamed; }
        }

        public void Skew(int ms) { lock (gate) skewMs = ms < 0 ? 0 : ms; }
        public void Add(Notice n) { lock (gate) notices.Add(n); }
        public bool AimFound { set { lock (gate) aimFound = value; } }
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

        public NoticeReading ReadNotices()
        {
            lock (gate)
            {
                noticesRead++;
                NoticeReading nr = new NoticeReading();
                nr.Seen = true;
                nr.At = DateTime.UtcNow;
                nr.Notices = new List<Notice>(notices);
                nr.Lines = notices.Count;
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
                case "aim": return SetAim(f, rest);
                case "clicks": return Clicks(h, rest);
                case "clicked": return Clicked(f, rest);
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
