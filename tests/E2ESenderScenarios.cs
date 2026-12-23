using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // End-to-end rounds for the SENDER, offline: the focus gate, the macro keys
    // (F8 / F9 / a macro bind), the macro binds and "Run now", manual mode, the
    // channel sweep and the borrowed clipboard. The window, the watcher, the
    // engine and the sender are the real ones; the format and the harness are
    // E2EScenarios.cs and E2EHarness.cs. Every name and every line of text here
    // is made up.
    //
    // Each scenario was first run with its "red:" line - a deliberately wrong
    // expectation - and went red; PCM_E2E_RED=1 runs those lines again.
    //
    // WHAT THIS AREA CANNOT REACH, said once here rather than pretended at:
    //
    //   the macro's own lines. MacroWorker types through SendChatLine
    //   (MainForm.Typing.cs: "SendChatLine(text, c)"), not through Emit, so a
    //   macro line never passes sendSink and no E2E step can see it. A macro
    //   that was allowed to type would tap keys straight into SendInput, which
    //   is why E2EHarness refuses to start with a macro hotkey bound. Every
    //   macro scenario below therefore presses the focus gate FIRST, exactly as
    //   the macro suite does (MacroTests.cs: "make the worker wait for a window
    //   that does not exist"), and then asserts what the macro does AROUND its
    //   lines - the refusals, the clipboard, the status, the round.
    //
    //   Ctrl+V, the clipboard read-back and the type-instead fallback. With
    //   sendSink in place SendChatLine never runs at all, so TrySetClipboard,
    //   ClipboardHolds and PoeInput.TypeText have no end-to-end cover here;
    //   what the scenarios below do reach is the borrow and the give-back
    //   (StashClipboard / RestoreClipboard), which happen around the run.
    internal static class E2ESenderScenarios
    {
        // What stands on this station's clipboard before a run, so that the
        // borrow and the give-back can be seen. Both made up.
        private const string Keep = "PCM-E2E-CLIPBOARD-KEEP-ME";
        private const string Else = "PCM-E2E-SOMETHING-ELSE";

        // The two slots of the sweep, and the two lines of a macro bind. Made up.
        private const string SweepOne = "WTS e2e sweep one";
        private const string SweepTwo = "WTS e2e sweep two";
        private const string MacroLines = "%e2e macro line one|200\r\n%e2e macro line two|0";

        // UpdateStatus's state word for manual mode: "ПО КНОПКЕ".
        private const string ByButton = "\u041f\u041e \u041a\u041d\u041e\u041f\u041a\u0415";

        public static void RunAll()
        {
            TestKit.Suite("E2E: the sender - the focus gate, the macro keys, manual mode, the sweep, the clipboard");
            StepsRefuseNonsense();
            string station = E2EHarness.StationName();
            if (Environment.UserInteractive)
            {
                TestKit.Skip("every E2E sender scenario", "this process is on an interactive window station ("
                    + station + "): the window would open on the owner's desktop - run the suites through "
                    + "tools\\quiet\\quiet.ps1");
                return;
            }
            foreach (E2EScenario sc in Scenarios()) E2EScript.Run(sc, Bugs);
        }

        // The four steps this area added, tested where they are easiest to be
        // sure of: a step that quietly returned "" for nonsense would make every
        // scenario above pass without doing anything. Needs no window, so it
        // runs on the owner's desktop too.
        private static void StepsRefuseNonsense()
        {
            Refuses(E2ESenderSteps.Tab(null, "shellTabs"), "rail-tab with no item number");
            Refuses(E2ESenderSteps.Tab(null, "shellTabs 1"), "rail-tab with no window open");
            Refuses(E2ESenderSteps.Click(null, ""), "rail-click with no caption");
            Refuses(E2ESenderSteps.Click(null, "Run now"), "rail-click with no window open");
            Refuses(E2ESenderSteps.Hotkey(null, "wobble"), "hotkey with a key nobody has");
            Refuses(E2ESenderSteps.Hotkey(null, "macro 9"), "hotkey for a macro slot past the last");
            Refuses(E2ESenderSteps.Hotkey(null, "start"), "hotkey with no window open");
            Refuses(E2ESenderSteps.Board("sideways"), "clipboard with neither put nor is");
            Refuses(E2ESenderSteps.Board("put "), "clipboard put with nothing to put");
        }

        private static void Refuses(string said, string what)
        {
            TestKit.Check(said.Length > 0, "the step says why it could not: " + what,
                said.Length > 0 ? "" : "it returned \"\", which the runner reads as a pass");
        }

        private static E2EScenario[] Scenarios()
        {
            return new E2EScenario[]
            {
                new E2EScenario("S1. the focus gate: nothing is typed while the game is not in front, and the "
                    + "queue is held, then drained", null, false, FocusGate),
                new E2EScenario("S2a. F8 stops the cycle and leaves the round open; F9 closes it",
                    null, false, MacroKeys),
                new E2EScenario("S2b. F8 pressed again while the manual lap is still typing is refused, and the "
                    + "channel keeps its one advert", null, false, F8DuringALap),
                new E2EScenario("S2c. a macro bind's key reaches RunMacro, and the gate keeps its lines off the "
                    + "keyboard", AMacroToRun, false, TheMacroKey),
                new E2EScenario("S3a. Run now inside an open round: the macro borrows the clipboard, waits for "
                    + "the game and types nothing", OneInviteFillsIt, false, RunNowInARound),
                new E2EScenario("S3b. Run now while the cycle is sending: \"Busy\", and the borrowed clipboard "
                    + "is left alone", SlowCycleWithAMacro, false, RunNowIsBusy),
                new E2EScenario("S4. manual mode: one press, one lap, then stopped", null, false, ManualMode),
                new E2EScenario("S5. the channel sweep: the wrap at MaxTrade, the counter step and the "
                    + "advert-pool rotation", TwoSlotsAndAWrap, false, ChannelSweep),
                new E2EScenario("S6. the clipboard is borrowed for the whole run and given back once",
                    null, false, TheClipboard)
            };
        }

        // ------------------------------------------------------------------ the settings

        // One invite is the whole party: the engine stops the cycle at the first
        // one and leaves the round open, which is the only state a macro can run
        // in (RunMacro refuses while the sender is alive).
        private static void OneInviteFillsIt(Settings s)
        {
            s.InviteSlots = 1;
            s.InviteOnlyGameFull = false;    // the invite count stops the cycle, no panel needed
            s.Macros = TwoLineMacro();
        }

        // Slot one filled and UNBOUND: E2EHarness refuses to start a window with
        // a macro hotkey bound (a bound macro types around the sink), and the
        // "hotkey" step posts the message the binding would have produced.
        private static void AMacroToRun(Settings s)
        {
            s.Macros = TwoLineMacro();
        }

        // A line every six seconds, so that a status written between two lines
        // is still there to be read. The macro bind is filled and unbound: a
        // bound one is refused by E2EHarness, a filled one is what RunMacro runs.
        private static void SlowCycleWithAMacro(Settings s)
        {
            s.Steps = "{cmd} {t} {lang}|6000\r\n{tag}{msg}|6000";
            s.CycleDelayMs = 6000;
            s.Macros = TwoLineMacro();
        }

        // Two filled slots, two channels, and the counter stepping by two.
        private static void TwoSlotsAndAWrap(Settings s)
        {
            s.Message = SweepOne;            // NormalisePool copies Message onto slot 1
            s.Presets = new MessagePreset[]
            {
                new MessagePreset { Name = "E2E one", Text = SweepOne, Command = "/trade", Language = "en" },
                new MessagePreset { Name = "E2E two", Text = SweepTwo, Command = "/trade", Language = "en" }
            };
            s.ActivePreset = 0;
            s.RotatePool = true;
            s.MaxTrade = 2;
            s.TradeStart = 1;
            s.Counter = 1;
            s.CounterStep = 2;
            s.Steps = "{cmd} {t} {lang}|500\r\n{tag}{msg}|500";
            s.CycleDelayMs = 500;
        }

        // Slot one filled, nothing bound: NormaliseMacros copies Steps into the
        // active version, which is what RunMacro reads.
        private static MacroBind[] TwoLineMacro()
        {
            MacroBind[] m = new MacroBind[Settings.MacroCount];
            for (int i = 0; i < m.Length; i++) m[i] = new MacroBind();
            m[0].Name = "E2E";
            m[0].Steps = MacroLines;
            return m;
        }

        // The program's bugs these scenarios found. A "known" step names one; it
        // is reported, never counted, and fails the day it passes.
        //
        // This area's one finding is FIXED, so the table is empty and every step
        // here is counted:
        //   manual-f8-rewinds-the-lap   F8 in manual mode had no "already running"
        //       guard, so a second press rewound the lap that was still being typed
        //       and the advert went into the same trade channel twice. The Start
        //       BUTTON refused the press (Shell.cs BuildRunButtons: "if (running)
        //       return;"); WndProc's HK_START went straight to ManualCycle, which
        //       set stepIndex = 0 and only then called LaunchWorker - and
        //       LaunchWorker returned at "if (worker != null && worker.IsAlive)"
        //       without undoing it, so the sender, still inside OneStep, carried on
        //       from step 0: join, advert, advert. ManualCycle refuses the press
        //       itself now (MainForm.Typing.cs); S2b is the proof.
        private static readonly Dictionary<string, string> Bugs = new Dictionary<string, string>();

        // ------------------------------------------------------------------ S1

        // The gate must be PRESSED, not configured: E2EHarness refuses to start
        // a window with it on, because the station has no game to be in front.
        // It lives on the Settings page, section "Typing and window", so the
        // owner's two clicks to reach it are two clicks here.
        private static readonly string[] FocusGate =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "rail-tab       shellTabs 2",
            "rail-tab       settingsNav 2",
            "press     chkFocus",
            "status    Waiting for 'Path of Exile'      within 4000",
            "mark",
            "// a buyer writes while the game is not in front: the invite is decided, and held",
            "log       @From Buyer2: +",
            "journal   INVITE sent Buyer2               within 4000",
            "queued    1                                within 4000",
            "quiet                                      for 1500",
            "red:      count * = 1",
            "count     * = 0",
            "// the game comes back: the held line is typed, and the journal says how long it waited",
            "press     chkFocus",
            "typed     /invite Buyer2                   within 6000",
            "journal   SAY typed after                  within 4000",
            "queued    0                                within 4000",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ S2a

        // F8 and F9 go through the real WndProc (Program.cs: WM_HOTKEY), which
        // is the only path the owner has while the game has the keyboard. The
        // harness's "no hotkey is bound" precondition stays true: nothing is
        // registered, and on this window station RegisterHotKey is refused
        // anyway - the message is posted to the window by hand.
        private static readonly string[] MacroKeys =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "field     roundOpen = True",
            "field     runOn = True",
            "// F8 while the cycle runs stops the cycle - and leaves the round open",
            "hotkey    start",
            "stopped                                    within 4000",
            "field     runOn = False",
            "red:      field roundOpen = False",
            "field     roundOpen = True",
            "journal   CYCLE stop                       within 4000",
            "quiet                                      for 800",
            "// F9 is the Stop button: it closes the round",
            "hotkey    stop",
            "field     roundOpen = False",
            "field     runOn = False"
        };

        // ------------------------------------------------------------------ S2b

        // F8 sends one lap in manual mode, exactly as the button does. Then the
        // lap is frozen on its advert (the sink holds it, as a slow paste would)
        // and F8 is pressed AGAIN: the second press is refused, the lap it would
        // have rewound finishes once, and the channel keeps its one advert. See
        // the "manual-f8-rewinds-the-lap" entry above for what it used to do.
        private static readonly string[] F8DuringALap =
        {
            "rail-tab       shellTabs 1",
            "press     chkManual",
            "hotkey    start",
            "next      /trade 1 en                      within 4000",
            "hold",
            "inflight  $WTS e2e advert                  within 4000",
            "hotkey    start",
            "release",
            "stopped                                    within 6000",
            "quiet                                      for 1200",
            "red:      count $WTS e2e advert = 7",
            "field     chkManual.Checked = True",
            "// one lap, whatever he pressed in the middle of it",
            "count     /trade 1 en = 1",
            "count     $WTS e2e advert = 1",
            "check     one-advert-per-join",
            "// and the refused press left the lap's own place in the sweep alone:",
            "// the lap wrapped, so the next channel is 2 and the counter has stepped",
            "field     tradeNum = 2",
            "field     cyclesDone = 1"
        };

        // ------------------------------------------------------------------ S2c

        // The whole bind route, end to end: WM_HOTKEY with macro one's id ->
        // WndProc -> RunMacro(0) -> MacroWorker, which borrows the clipboard,
        // finds no game in front and waits. The lines it would type are the one
        // thing no step can see (see the note at the top of this file), so what
        // is asserted is that it got that far and that nothing was typed.
        private static readonly string[] TheMacroKey =
        {
            "rail-tab       shellTabs 2",
            "rail-tab       settingsNav 2",
            "press     chkFocus",
            "field     clipboardBorrowed = False",
            "mark",
            "red:      hotkey macro 9",
            "hotkey    macro 1",
            "status    Waiting for 'Path of Exile'      within 4000",
            "field     running = True",
            "field     clipboardBorrowed = True",
            "// the round was never opened: a macro is not a round",
            "field     roundOpen = False",
            "quiet                                      for 1200",
            "count     * = 0",
            "// Stop ends it and gives the clipboard back",
            "press     btnStop",
            "stopped                                    within 4000",
            "field     clipboardBorrowed = False"
        };

        // ------------------------------------------------------------------ S3a

        private static readonly string[] RunNowInARound =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "// one invite is the whole party: the cycle stops itself, the round stays open",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 4000",
            "journal   CYCLE stop asked: Party full - 1 invited.   within 4000",
            "stopped                                    within 4000",
            "field     roundOpen = True",
            "field     runOn = True",
            "// the engine froze the round clock when the party filled, and StopRound",
            "// only ever fires once: nothing below can move the number he reads",
            "field     engine.ClockRunning = False",
            "// the cycle gave the clipboard back at its own stop, inside the open round",
            "field     clipboardBorrowed = False",
            "// the gate first: a macro types through SendChatLine, never through the sink",
            "rail-tab       shellTabs 2",
            "rail-tab       settingsNav 2",
            "press     chkFocus",
            "rail-tab       shellTabs 1",
            "rail-tab       segMessages 1",
            "mark",
            "rail-click     Run now",
            "status    Waiting for 'Path of Exile'      within 4000",
            "field     running = True",
            "field     roundOpen = True",
            "red:      field clipboardBorrowed = False",
            "field     clipboardBorrowed = True",
            "quiet                                      for 1200",
            "count     * = 0",
            "press     btnStop",
            "stopped                                    within 4000",
            "field     clipboardBorrowed = False",
            "field     engine.ClockRunning = False",
            "field     roundOpen = False"
        };

        // ------------------------------------------------------------------ S3b

        private static readonly string[] RunNowIsBusy =
        {
            "clipboard put " + Keep,
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "field     clipboardBorrowed = True",
            "field     clipboardStash = " + Keep,
            "rail-tab       shellTabs 1",
            "rail-tab       segMessages 1",
            "rail-click     Run now",
            "red:      status Macro E2E running         within 2000",
            "status    Busy - stop the current run first.   within 2000",
            "// refused before it could borrow anything: the cycle still holds the clipboard",
            "field     clipboardBorrowed = True",
            "field     clipboardStash = " + Keep,
            "press     btnStop",
            "stopped                                    within 4000",
            "field     clipboardBorrowed = False",
            "clipboard is " + Keep
        };

        // ------------------------------------------------------------------ S4

        // btnStart branches on chkManual (Shell.cs BuildRunButtons) and the
        // sender stops on the first wrap (MainForm.Typing.cs WorkerLoop:
        // "if (once && wrapped)"). The state word is UpdateStatus's own.
        private static readonly string[] ManualMode =
        {
            "rail-tab       shellTabs 1",
            "press     chkManual",
            "press     btnStart",
            "next      /trade 1 en                      within 4000",
            "typed     $WTS e2e advert                  within 4000",
            "stopped                                    within 4000",
            "quiet                                      for 1200",
            "red:      count * = 3",
            "count     * = 2",
            StateIs(ByButton, 2, 2, 1, 2),
            "// ManualCycle never calls StartMacro, so no round was ever opened",
            "field     roundOpen = False",
            "// the next press carries on at the next channel",
            "press     btnStart",
            "typed     /trade 2 en                      within 4000",
            "typed     $WTS e2e advert                  within 4000",
            "stopped                                    within 4000",
            "count     * = 4",
            "check     one-advert-per-join"
        };

        // UpdateStatus's line, as the owner reads it off the rail:
        // "<state> · канал <t> · n <counter> · кругов <laps> · отправлено <sent>".
        private static string StateIs(string state, int channel, int n, int laps, int sent)
        {
            return "field     lblState.Text = " + state
                + " \u00b7 \u043a\u0430\u043d\u0430\u043b " + channel.ToString(CultureInfo.InvariantCulture)
                + " \u00b7 n " + n.ToString(CultureInfo.InvariantCulture)
                + " \u00b7 \u043a\u0440\u0443\u0433\u043e\u0432 " + laps.ToString(CultureInfo.InvariantCulture)
                + " \u00b7 \u043e\u0442\u043f\u0440\u0430\u0432\u043b\u0435\u043d\u043e "
                + sent.ToString(CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------ S5

        // Two channels, two filled slots, the counter stepping by two: the hop
        // at the wrap takes the next filled slot (AdvancePool) and the channel
        // goes back to TradeStart past MaxTrade (OneStep).
        private static readonly string[] ChannelSweep =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "typed     $" + SweepOne + "               within 4000",
            "// the pool hops at the wrap: the next channel carries the second slot's advert",
            "typed     /trade 2 en                      within 4000",
            "typed     $" + SweepTwo + "               within 4000",
            "// channel 3 does not exist - MaxTrade is 2 - so it wraps back to TradeStart",
            "red:      typed /trade 3 en                within 2000",
            "typed     /trade 1 en                      within 6000",
            "field     counter = 5",
            "check     one-advert-per-join",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ S6

        // Borrowed once at the start of the run and given back once at its stop
        // (MainForm.Typing.cs StashClipboard / RestoreClipboard), never per
        // line: the old per-line restore raced the game's own paste.
        private static readonly string[] TheClipboard =
        {
            "clipboard put " + Keep,
            "field     clipboardBorrowed = False",
            "press     btnStart",
            "field     clipboardBorrowed = True",
            "field     clipboardStash = " + Keep,
            "typed     /trade 1 en                      within 4000",
            "typed     $WTS e2e advert                  within 4000",
            "typed     /trade 2 en                      within 4000",
            "// still the same borrow, three lines later",
            "field     clipboardBorrowed = True",
            "field     clipboardStash = " + Keep,
            "press     btnStop",
            "stopped                                    within 4000",
            "field     clipboardBorrowed = False",
            "field     clipboardStash = null",
            "red:      clipboard is " + Else,
            "clipboard is " + Keep
        };
    }

    // ==================================================================== the sender area's own steps
    //
    //   tab <field> <n>        click item n of the selector in that field of MainForm
    //   click <caption>        click the one visible, enabled control with that caption
    //   hotkey start|stop|macro <n>   post WM_HOTKEY to the window, as Windows would
    //   clipboard put <text>   put a string on this window station's clipboard
    //   clipboard is <text>    the clipboard holds it (polled, with a limit)
    //
    // They are here, not in E2EHarness, because no other area needs them: the
    // gate, "Run now" and the macro keys are the sender's. Each is registered at
    // the END of E2EScenarios.cs's step list, each is exercised by the scenarios
    // above - where a refusal is a counted failure, not a note - and each is fed
    // nonsense by StepsRefuseNonsense, so a step that stopped doing anything but
    // kept answering "" cannot pass unnoticed.
    internal static class E2ESenderSteps
    {
        private const int UiLimitMs = 10000;
        private const int BoardLimitMs = 3000;
        private const int PollMs = 20;
        private const int WM_HOTKEY = 0x0312;

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        // ---------------------------------------------------------------- tab

        // The three selectors of the shell (ShadTabs, NavList, ShadSegmented)
        // all pick an item in OnMouseClick from a hit test, and all three can
        // say where an item is. So this is the owner's click, at the middle of
        // the item, not a property written from the side - and the selection is
        // read back afterwards.
        public static string Tab(E2EHarness h, string arg)
        {
            string field, rest;
            Split(arg, out field, out rest);
            int index;
            if (field.Length == 0 || !int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out index))
                return "\"rail-tab\" wants \"<field> <n>\", got \"" + arg + "\"";

            string why;
            Form f = Window(h, out why);
            if (f == null) return why;
            string said = "";
            string refused = OnUi(f, delegate
            {
                Control c = Member(f, field) as Control;
                if (c == null) { said = "no control in the field " + field; return; }
                if (!c.Visible) { said = field + " is not visible: the owner could not click it"; return; }
                if (!c.Enabled) { said = field + " is disabled: the owner could not click it"; return; }
                object box = ItemRect(c, index);
                if (box == null)
                {
                    said = field + " is a " + c.GetType().Name + ", which cannot say where its items are";
                    return;
                }
                Rectangle r = (Rectangle)box;
                if (r.Width <= 0 || r.Height <= 0) { said = field + " has no item " + index; return; }
                E2EHarness.Call(c, "OnMouseClick", new MouseEventArgs(MouseButtons.Left, 1,
                    r.X + r.Width / 2, r.Y + r.Height / 2, 0));
                object now = Member(c, "SelectedIndex");
                if (!(now is int) || (int)now != index)
                    said = "the click on item " + index + " of " + field + " left it on " + Show(now);
            });
            return refused.Length > 0 ? refused : said;
        }

        // ItemRect (NavList, ShadSegmented) or TabRect (ShadTabs), whichever
        // the control has: both take an index and give a rectangle in control
        // coordinates.
        private static object ItemRect(Control c, int index)
        {
            string[] names = { "ItemRect", "TabRect" };
            for (int n = 0; n < names.Length; n++)
                for (Type t = c.GetType(); t != null; t = t.BaseType)
                {
                    MethodInfo m = t.GetMethod(names[n], Any, null, new Type[] { typeof(int) }, null);
                    if (m != null && m.ReturnType == typeof(Rectangle))
                        return m.Invoke(c, new object[] { index });
                }
            return null;
        }

        // ---------------------------------------------------------------- click

        // A control the owner could click that has no field of its own to name:
        // "Run now" is a local in BuildMacrosPanel. Exactly one visible, enabled
        // control may carry the caption, or the step says how many it found
        // rather than clicking the wrong one.
        public static string Click(E2EHarness h, string caption)
        {
            if (caption.Length == 0) return "\"rail-click\" wants a caption";
            string why;
            Form f = Window(h, out why);
            if (f == null) return why;
            string said = "";
            string refused = OnUi(f, delegate
            {
                List<Control> found = new List<Control>();
                Collect(f, caption, found);
                if (found.Count == 0)
                {
                    said = "no visible, enabled control is captioned \"" + caption
                        + "\": is its page shown? (a \"tab\" step shows one)";
                    return;
                }
                if (found.Count > 1)
                {
                    said = found.Count + " visible controls are captioned \"" + caption + "\"";
                    return;
                }
                E2EHarness.Call(found[0], "OnClick", EventArgs.Empty);
            });
            return refused.Length > 0 ? refused : said;
        }

        private static void Collect(Control root, string caption, List<Control> found)
        {
            foreach (Control c in root.Controls)
            {
                if (c.Visible && c.Enabled && (c.Text ?? "") == caption) found.Add(c);
                Collect(c, caption, found);
            }
        }

        // ---------------------------------------------------------------- hotkey

        // What Windows itself sends when a registered chord is pressed: the
        // window's own WndProc then does the rest (Program.cs WM_HOTKEY). The
        // ids are read off MainForm, so renaming them breaks this loudly
        // instead of quietly posting an id nothing answers.
        public static string Hotkey(E2EHarness h, string arg)
        {
            string what, rest;
            Split(arg, out what, out rest);
            int id = 0;
            string why = "";
            if (what == "start") id = Id("HK_START", out why);
            else if (what == "stop") id = Id("HK_STOP", out why);
            else if (what == "macro")
            {
                int n;
                if (!int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)
                    || n < 1 || n > Settings.MacroCount)
                    return "\"hotkey macro\" wants a slot of 1.." + Settings.MacroCount + ", got \"" + rest + "\"";
                id = Id("HK_MACRO_BASE", out why) + n - 1;
            }
            else return "\"hotkey\" wants start, stop or \"macro <n>\", got \"" + arg + "\"";
            if (why.Length > 0) return why;

            Form f = Window(h, out why);
            if (f == null) return why;
            IntPtr handle = IntPtr.Zero;
            string refused = OnUi(f, delegate { handle = f.Handle; });
            if (refused.Length > 0) return refused;
            if (handle == IntPtr.Zero) return "the window has no handle to post to";
            if (!PostMessage(handle, WM_HOTKEY, (IntPtr)id, IntPtr.Zero))
                return "PostMessage(WM_HOTKEY, " + id + ") failed with error "
                    + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture);
            // Anything posted after it is handled after it: this waits for the
            // window to have worked through the hotkey before the next step.
            return OnUi(f, delegate { });
        }

        private static int Id(string name, out string why)
        {
            why = "";
            FieldInfo fi = typeof(MainForm).GetField(name,
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null) { why = "MainForm." + name + " is gone: the hotkey ids moved"; return 0; }
            object v = fi.GetValue(null);
            if (!(v is int)) { why = "MainForm." + name + " is no longer an int"; return 0; }
            return (int)v;
        }

        // ---------------------------------------------------------------- clipboard

        // This window station owns its own clipboard (tools\quiet\QuietRunner.cs
        // proves the owner's is untouched), and the suite's thread is STA, so
        // the string really is put there and really is read back.
        public static string Board(string arg)
        {
            string what, rest;
            Split(arg, out what, out rest);
            if (what == "put")
            {
                if (rest.Length == 0) return "\"clipboard put\" wants a string";
                string ex = Put(rest);
                if (ex.Length > 0)
                    return E2EHarness.SkipMark + "this window station refused a clipboard write: " + ex;
                if (!Holds(rest, BoardLimitMs))
                    return E2EHarness.SkipMark + "this window station did not keep a clipboard write";
                return "";
            }
            if (what == "is")
            {
                if (Holds(rest, BoardLimitMs)) return "";
                return "the clipboard holds " + Show(Read());
            }
            return "\"clipboard\" wants \"put <text>\" or \"is <text>\", got \"" + arg + "\"";
        }

        // "" when it took; else what the clipboard said. Another process can own
        // the clipboard for a moment, so a refusal is retried before it counts.
        private static string Put(string text)
        {
            string last = "";
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try { Clipboard.SetText(text); return ""; }
                catch (Exception ex) { last = ex.GetType().Name + ": " + ex.Message; }
                System.Threading.Thread.Sleep(60);
            }
            return last;
        }

        private static bool Holds(string want, int ms)
        {
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                if (Read() == want) return true;
                if (sw.ElapsedMilliseconds >= ms) return false;
                System.Threading.Thread.Sleep(PollMs);
            }
        }

        private static string Read()
        {
            try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
            catch (Exception) { return null; }
        }

        // ---------------------------------------------------------------- shared

        // The window under test, from the harness that opened it. Read by
        // reflection on purpose: the harness is shared with every other area
        // and this adds nothing to it.
        private static Form Window(E2EHarness h, out string why)
        {
            why = "";
            if (h == null) { why = "no window is open: this step needs one"; return null; }
            object got;
            try { got = E2EHarness.F(h, "form"); }
            catch (Exception ex)
            {
                why = "E2EHarness holds its window somewhere else now (" + ex.Message
                    + "): teach E2ESenderSteps where to find it";
                return null;
            }
            Form f = got as Form;
            if (f == null || f.IsDisposed) { why = "the window is gone"; return null; }
            return f;
        }

        // Runs work on the window's thread and waits for it, with a limit.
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

        // A field or, where there is only a property, a property.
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

        private static void Split(string arg, out string head, out string rest)
        {
            string s = (arg ?? "").Trim();
            int sp = s.IndexOf(' ');
            head = sp < 0 ? s : s.Substring(0, sp);
            rest = sp < 0 ? "" : s.Substring(sp + 1).Trim();
        }

        private static string Show(object o)
        {
            return o == null ? "nothing" : Convert.ToString(o, CultureInfo.InvariantCulture);
        }
    }
}
