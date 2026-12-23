using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // End-to-end rounds for everything that reads pixels, offline.
    //
    // Two halves, because the program's eyes reach the screen through two
    // different doors:
    //
    //   the buttons    "Calibrate the party panel" and "Calibrate invites" go through
    //                  AfterSwitchToGame: pressing one brings THIS window to
    //                  the front, which is the one state every screen step
    //                  refuses to work in. The real buttons are pressed on the
    //                  real window here - while the game is away, where nothing
    //                  may happen, and again once it is there, where the work
    //                  must run and answer.
    //
    //   the frames     POE_FRAMES holds frames the owner saved off his own
    //                  1920x1080 screen. The readers are pure over grey bytes,
    //                  so a frame is fed to the SAME code the live grab feeds:
    //                  the party panel through the program's own band and row
    //                  count, the invite plate through InviteNotice.Find, the
    //                  notice stack through Promote.LeaderNotices. Every frame
    //                  step skips, saying so, when POE_FRAMES is not there.
    //
    // What cannot be reached at this commit, and is not pretended: a frame
    // cannot be put in front of the RUNNING window (E2EHarness.ShowFrame says
    // exactly why), so the plate's "/invite <name>" is read and gated here, not
    // typed by the window itself. No name read off a frame is ever printed -
    // only how many characters it has.
    //
    // Each scenario was first run with its "red:" line - a deliberately wrong
    // expectation - and went red; PCM_E2E_RED=1 runs those lines again.
    internal static class E2EScreenScenarios
    {
        public static void RunAll()
        {
            TestKit.Suite("E2E screen: the party panel, the plate, the notices and the two buttons");
            string station = E2EHarness.StationName();
            if (Environment.UserInteractive)
            {
                TestKit.Skip("every E2E screen scenario", "this process is on an interactive window station ("
                    + station + "): the window would open on the owner's desktop - run the suites through "
                    + "tools\\quiet\\quiet.ps1");
                return;
            }

            // A probe step ("... = ?") asks the program what to expect and
            // prints it instead of judging it: it is how the numbers below were
            // measured in the first place. One left behind would be a scenario
            // that checks nothing, so the file is red while any remains.
            int probes = 0;
            string where = "";
            foreach (E2EScenario sc in Scenarios())
                foreach (string line in sc.Lines)
                    if (E2EScreen.IsProbe(line)) { probes++; where += (where.Length > 0 ? " | " : "") + line.Trim(); }
            TestKit.Check(probes == 0, "no discovery probe is left in this file", where);

            foreach (E2EScenario sc in Scenarios()) E2EScript.Run(sc, Bugs);
        }

        private static E2EScenario[] Scenarios()
        {
            return new E2EScenario[]
            {
                new E2EScenario("S1. the party panel counted off the owner's own frames", null, false, PanelFromFrames),
                new E2EScenario("S2. a frame the panel reader refuses, and the refusal says why", null, false, PanelRefused),
                new E2EScenario("S3. a member menu open over the panel: what the poll keeps and what a press saves", null, false, MenuOverThePanel),
                new E2EScenario("S4. the invite plate: the name read, and not again within the repeat window", null, false, ThePlate),
                new E2EScenario("S5. the notice stack: a leader notice, and join notices are not one", null, false, TheNotices),
                new E2EScenario("S6. \"Calibrate the party panel\" acts only once the game is in front, and answers every press", ScreenCounting, false, CalibrateWaitsThenActs),
                new E2EScenario("S7. Calibrate invites waits for the game too, and learns nothing it cannot see", InviteBackReading, false, CalibrateInvitesTwice),
                new E2EScenario("S8. a run of refused frames: said once, the count kept, the round untouched", AlreadyCalibrated, false, RefusalsDoNotPinTheBar),
                new E2EScenario("S9. no model.bin: the window says it is blind and the fallback moves nothing", BlindWithInviteBack, false, BlindMovesNothing)
            };
        }

        // ---------------------------------------------------------------- the settings

        private static void ScreenCounting(Settings s)
        {
            s.ScreenOn = true;              // "Count the party off the screen", nothing calibrated yet
        }

        private static void InviteBackReading(Settings s)
        {
            s.ScreenOn = true;
            // The notice harvest reads the band and diffs two grabs. The click
            // sequence stays out of reach: no social key, no notice stencil.
            s.InviteBackOn = false;
        }

        // Inviting back with the eyes shut: the reading path cannot run, so
        // PollInvites falls through to the sequence that moves the mouse. The
        // baked-in notice stencil is all it has, and it is enough to let it
        // try - which is the point of S9.
        private static void BlindWithInviteBack(Settings s)
        {
            s.ScreenOn = true;
            s.InviteBackOn = true;
            s.SocialKey = "";               // no key: even a found notice cannot open the panel
            s.StencilNotice = "";           // the harvested one is empty; NoticeStencil falls back to the baked one
        }

        // A panel geometry a calibration could have left behind - the one shape
        // the 2026-12-22 journal shows (row 264, pitch 57) - so that PollPanel
        // runs at all: PanelReady wants a pitch and an edge, and a station with
        // no game on it can never calibrate one.
        private static void AlreadyCalibrated(Settings s)
        {
            s.ScreenOn = true;
            s.ScreenY0 = 264;
            s.ScreenPitch = 57;
            s.ScreenX0 = 0;
            s.ScreenX1 = 120;
            s.ScreenEdge = 20;
        }

        // The program's bugs these scenarios found. A "known" step names one;
        // it is reported, never counted, and fails the day it passes.
        private static readonly Dictionary<string, string> Bugs = new Dictionary<string, string>
        {
            {
                "menu-calibration",          // FIXED 2026-12-23; kept for the record
                "Calibrate takes a frame the COUNTER refuses and measures a panel in it anyway, so a press with a "
                + "window of the game's own over the panel saves a geometry that is not the panel's. Measured on "
                + "party-member-context-menu-social-1920x1080.png: PartyPanel.Count, given the geometry the "
                + "owner's other frames agree on (row 200, pitch 71), locks onto row 240, finds a hole in the run "
                + "and answers readable=false - a window is lying over the panel; PartyPanel.Calibrate, on the "
                + "same pixels, answers row=399 pitch=120 and \"2 in the party\". CalibratePanel then SetPanel()s "
                + "and SaveQuietly()s that, and every two-second poll of the round counts people by it. The 2026-"
                + "12-22 guard does not catch this one: the game IS the window in front. The sibling frame "
                + "(the same menu, no social panel) is refused, so refusing is in reach - what is missing is a "
                + "calibration that stops where the counter stops (MainForm.ScreenParty.cs CalibratePanel; "
                + "PartyPanel.Calibrate vs PartyPanel.Count). FIXED: Calibrate now asks its own counter about "
                + "the shape it measured, on the very pixels it measured it on, and refuses what the counter "
                + "cannot use - a full panel that runs off the strip the grab hands back (this frame: the fifth "
                + "row's bottom line at y 995 of 900) or a frame the counter reads as covered. The owner gets "
                + "\"Нашёл строки, но это не панель пати - закрой окна и меню поверх неё и откалибруй заново\" "
                + "with Describe's why=offstrip / why=covered after it, and nothing is saved "
                + "(PartyPanel.Unusable; PartyPanelTests \"a calibration stops where the counter stops\")"
            }
        };

        // ------------------------------------------------------------------ S1

        // The band is the program's own (MainForm.ScreenBandW x ScreenBandH off
        // the screen's origin) and the row count is PanelRows, so the number
        // below is the number the live program would count on that frame.
        private static readonly string[] PanelFromFrames =
        {
            "red:       frame-read party-join-notices-1920x1080.png panel = 99",
            "frame-read party-join-notices-1920x1080.png panel = 2",
            "frame-read party-leader-notice-1920x1080.png panel = 2",
            "// both frames come off the same screen, so both must find the panel in the same place",
            "frame-read party-join-notices-1920x1080.png panel-shape = row=200 pitch=71",
            "frame-read party-leader-notice-1920x1080.png panel-shape = row=200 pitch=71",
            "// and the two-second poll, which counts with the geometry it was given, agrees with the calibration",
            "frame-read party-join-notices-1920x1080.png panel-at = 2",
            "frame-read party-leader-notice-1920x1080.png panel-at = 2"
        };

        // ------------------------------------------------------------------ S2

        // A refusal is a sentence he can act on, not a zero: "Не вижу панели
        // пати" plus PartyPanel.Describe's own numbers, which say WHY (faint:
        // no run of rows carried enough edge energy).
        private static readonly string[] PanelRefused =
        {
            "red:       frame-read trade-window-their-offer-1920x1080.png panel = 2",
            "frame-read trade-window-their-offer-1920x1080.png panel = refused",
            "frame-read trade-window-their-offer-1920x1080.png panel-shape = refused",
            "// an item tooltip over the whole left half: the same refusal, never a count",
            "frame-read item-tooltip-alt-held.png panel = refused"
        };

        // ------------------------------------------------------------------ S3

        // The member menu's plate starts at x 80 and the portrait band ends at
        // 120, so an open menu covers part of the band the panel is counted in.
        private static readonly string[] MenuOverThePanel =
        {
            "red:       frame-read party-member-context-menu-1920x1080.png panel = 2",
            "frame-read party-member-context-menu-1920x1080.png panel = refused",
            "// one occupied row: a fresh calibration wants two of them and refuses, while the poll - which was",
            "// given the geometry already - reads the one row that is there. The two do not contradict each other.",
            "frame-read party-member-context-menu-1920x1080.png panel-at = 1",
            "frame-read trade-window-their-offer-1920x1080.png panel-at = 1",
            "// the social panel behind the menu: the poll finds a HOLE in the run and refuses to believe the frame,",
            "// which is what keeps the last count instead of reporting that somebody left",
            "frame-read party-member-context-menu-social-1920x1080.png panel-at = unreadable",
            "// and a calibration pressed on that very frame stops where the counter stopped: it measures the",
            "// social panel's own boxes (row 399, pitch 120), asks its own counter about them, and refuses -",
            "// a full party at that pitch would end past the bottom of the strip the grab hands back.",
            "frame-read party-member-context-menu-social-1920x1080.png panel-shape = refused"
        };

        // ------------------------------------------------------------------ S4

        private static readonly string[] ThePlate =
        {
            "red:       frame-read social-panel-friends-tab-and-invite-notice-1919x1079.png plate = none",
            "frame-read social-panel-friends-tab-and-invite-notice-1919x1079.png plate = name:18",
            "// the same name twice inside RepeatSeconds is one /invite, whatever case it is read in",
            "frame-read social-panel-friends-tab-and-invite-notice-1919x1079.png plate-again = once+after+case",
            "// a frame with notices but no invite plate: nothing to invite back",
            "frame-read party-join-notices-1920x1080.png plate = none"
        };

        // ------------------------------------------------------------------ S5

        private static readonly string[] TheNotices =
        {
            "red:       frame-read party-leader-notice-1920x1080.png notices = 0",
            "frame-read party-leader-notice-1920x1080.png notices = 1",
            "// joins stack in the same place and are NOT a leader notice",
            "frame-read party-join-notices-1920x1080.png notices = 0"
        };

        // ------------------------------------------------------------------ S6
        //
        // This is the PARTY PANEL calibration - the first button on Settings >
        // Party and screen, "Calibrate the party panel" (CalibratePanel), not
        // "Calibrate invites" further down the same page (that one is S7). The
        // caption carries "the party panel" on purpose: while both buttons read
        // "Calibrate", the owner could not tell them apart and reported the
        // first one as missing. The step below presses the caption word for
        // word, so a rename goes red here instead of silently pressing nothing.
        //
        // The press itself puts this window in front. On 2026-12-22 the button
        // guarded on the game being in front and was reached by a click, so the
        // guard could never pass - it refused every time. It now waits for the
        // game instead, and this is both halves of that: nothing while the game
        // is away, the work once it is there.

        private static readonly string[] CalibrateWaitsThenActs =
        {
            "tab        Settings > Party and screen",
            "press-text Calibrate the party panel",
            "says       калибровка: переключись в Path of Exile   within 2000",
            "red:       field calPresses = 1",
            "field      calPresses = 0",
            "journal    CALIB калибровка: waiting for the game to come forward   within 4000",
            "nojournal  CALIB press",
            "// he switches back: the press that was waiting runs",
            "game-in-front",
            "journal    CALIB press #1                           within 12000",
            "field      calPresses = 1",
            "says       #1                                       within 4000",
            "// nothing here is a party panel, and a press that found none saves no geometry",
            "field      panel.Pitch = 0",
            "// every press answers, and no answer is the last one word for word",
            "press-text Calibrate the party panel",
            "journal    CALIB press #2                         within 12000",
            "field      calPresses = 2",
            "says       #2                                       within 4000",
            "field      panel.Pitch = 0"
        };

        // ------------------------------------------------------------------ S7

        // The band this button learns from cannot be copied on a station with
        // no screen composed on it (S8 measures the same refusal), so the half
        // that needs TWO grabs - a background, then the diff that cuts the
        // notice out of it - is out of reach here, and the scenario says so
        // rather than pretending: what it does prove is the gate, that every
        // press answers with its own number, and that a press which saw
        // nothing teaches the program nothing.
        private static readonly string[] CalibrateInvitesTwice =
        {
            "tab        Settings > Party and screen",
            "press-text Calibrate invites",
            "says       калибровка приглашений: переключись в Path of Exile   within 2000",
            "red:       field invCalPresses = 1",
            "field      invCalPresses = 0",
            "journal    CALIB калибровка приглашений: waiting for the game to come forward   within 4000",
            "game-in-front",
            "says       #1                                       within 12000",
            "field      invCalPresses = 1",
            "press-text Calibrate invites",
            "says       #2                                       within 12000",
            "field      invCalPresses = 2",
            "// nothing was seen, so nothing was learnt: that branch returns before it touches the stencil",
            "says       не вышло снять экран                     within 4000",
            "field      noticeBaseline = null",
            "field      invitesBack = 0"
        };

        // ------------------------------------------------------------------ S8
        //
        // docs/REDESIGN.md 5.2: SayScreen pins its note to the status bar for
        // twelve seconds, and the poll comes round every two. Saying a failure
        // on every frame would renew that pin for as long as the screen stays
        // unreadable and bury "Waiting for...", the typed line and "Stopped".

        private static readonly string[] RefusalsDoNotPinTheBar =
        {
            "game-in-front",
            "press      btnStart",
            "typed      /trade 1 en                              within 4000",
            "grabbed                                             within 6000",
            "journal    SCREEN capture failed                    within 6000",
            "says       экран не читается                        within 4000",
            "// it has said its piece and goes quiet for the rest of the stretch",
            "field      screenQuiet = True",
            "mark",
            "// four more polls, two seconds apart: not one more journal line, not one more pin.",
            "// The program needs 4 x ScreenEveryMs = 8 s of polling for this, and the limit used to be",
            "// 12 s - four WinForms timer ticks with 4 s of slack between them, which is the machine and",
            "// not the program: with other agents building and running, a tick is late and the scenario",
            "// went red for a reason that proves nothing. Waiting longer can only make the \"nojournal\"",
            "// line under it stricter, never looser, so the limit is three times the program's own 8 s.",
            "red:       grabs 40                                 within 24000",
            "grabs      5                                        within 24000",
            "nojournal  SCREEN capture failed",
            "// no count was believed, the round is untouched and nobody was invited",
            "field      screenSeen = -1",
            "field      roundOpen = True",
            "settle                                              within 6000",
            "count      /invite * = 0",
            "press      btnStop",
            "stopped                                             within 4000"
        };

        // ------------------------------------------------------------------ S9
        //
        // The negative half of the whole area: with no model.bin the reading
        // path cannot run, so PollInvites falls through to the sequence that
        // opens the social panel and CLICKS. It is the only code in the program
        // that moves the mouse, and the harness fails any scenario in which the
        // mouse moves at all - so this one is about what must NOT happen while
        // the eyes are shut, with the round live and the game in front.

        private static readonly string[] BlindMovesNothing =
        {
            "says       чтение экрана выключено                  within 6000",
            "game-in-front",
            "press      btnStart",
            "typed      /trade 1 en                              within 4000",
            "// the fallback does look at the notice band",
            "grabbed                                             within 6000",
            "red:       count /invite * = 1",
            "count      /invite * = 0",
            "settle                                              within 6000",
            "field      invitesBack = 0",
            "press      btnStop",
            "stopped                                             within 4000"
        };
    }

    // ==================================================================== the screen steps
    //
    // The five steps the screen area adds to the scenario format, listed at the
    // end of it in E2EScenarios.cs. They reach the running window the way the
    // harness does - through its own public reflection helpers - so the harness
    // itself is used as it is.
    internal static class E2EScreen
    {
        private const int UiLimitMs = 10000;

        // ---- tab <page[ > section]> ----------------------------------------

        // Selecting a page of the shell, and a section of Settings inside it:
        // what clicking the tab and then the item in the list column does
        // (ShadTabs.SelectedIndex -> ShowShellPage, NavList.SelectedIndex ->
        // ShowSettingsSection). Both screen buttons live on
        // "Settings > Party and screen", and a control on a page or a section
        // that is not shown is not one the owner could press.
        public static string Tab(E2EHarness h, string path)
        {
            string[] parts = path.Split(new string[] { " > " }, StringSplitOptions.None);
            string caption = parts[0].Trim();
            string section = parts.Length > 1 ? parts[1].Trim() : "";

            string why = "";
            string refused = OnUi(h, delegate(MainForm f)
            {
                object tabs = E2EHarness.F(f, "shellTabs");
                if (tabs == null) { why = "the window has no tab strip"; return; }
                string[] items = (string[])E2EHarness.F(tabs, "items");
                int idx = Array.IndexOf(items, caption);
                if (idx < 0)
                {
                    why = "no page called \"" + caption + "\": " + string.Join(", ", items);
                    return;
                }
                ((ShadTabs)tabs).SelectedIndex = idx;
                Panel page = TestKit.ShellPage(f, caption);
                if (page == null) { why = "the shell has no page panel for \"" + caption + "\""; return; }
                if (!page.Visible) { why = "the \"" + caption + "\" page is still hidden after its tab was selected"; return; }
                if (section.Length == 0) return;

                NavList nav = E2EHarness.F(f, "settingsNav") as NavList;
                if (nav == null) { why = "\"" + caption + "\" has no section list"; return; }
                int si = Array.IndexOf(nav.Items, section);
                if (si < 0)
                {
                    why = "no section called \"" + section + "\": " + string.Join(", ", nav.Items);
                    return;
                }
                nav.SelectedIndex = si;
                Panel pane = TestKit.SettingsSection(f, section);
                if (pane == null) { why = "no panel for the section \"" + section + "\""; return; }
                if (!pane.Visible) why = "the \"" + section + "\" section is still hidden after it was selected";
            });
            return refused.Length > 0 ? refused : why;
        }

        // ---- press-text <caption> ------------------------------------------

        // A click on a button the owner could click, found by its caption,
        // matched word for word: "Calibrate the party panel" and "Calibrate
        // invites" are local variables in their page
        // builder, so no field of MainForm holds them.
        public static string PressText(E2EHarness h, string caption)
        {
            string why = "";
            string refused = OnUi(h, delegate(MainForm f)
            {
                ShadButton b = TestKit.ButtonUnder(f, caption);
                if (b == null) { why = "no button says \"" + caption + "\""; return; }
                if (!b.Visible)
                {
                    why = "\"" + caption + "\" is not visible (it is on " + TestKit.WhereIs(f, b)
                        + "): select its tab first";
                    return;
                }
                if (!b.Enabled) { why = "\"" + caption + "\" is disabled: the owner could not press it"; return; }
                E2EHarness.Call(b, "OnClick", EventArgs.Empty);
            });
            return refused.Length > 0 ? refused : why;
        }

        // ---- says <text> within <ms> ---------------------------------------

        // The vision line under the screen buttons (MainForm.screenNote, shown
        // as lblScreen and pinned to the status bar). It is the only answer
        // "Calibrate invites" gives: that one writes no journal line at all.
        public static bool Says(E2EHarness h, string text, int ms, out string detail)
        {
            if (IsProbeWord(text))
            {
                detail = "PROBE the vision line says: " + Cut(Note(h));
                return true;
            }
            bool ok = h.WaitUntil(delegate { return Note(h).IndexOf(text, StringComparison.Ordinal) >= 0; }, ms);
            detail = ok ? "" : "the vision line says: " + Cut(Note(h));
            return ok;
        }

        private static string Note(E2EHarness h)
        {
            string note = h.Field("screenNote");
            return note == "null" ? "" : note;
        }

        // ---- grabs <n> within <ms> -----------------------------------------

        // How many times the window has copied the screen in all. The screen
        // poll is the only thing here that grabs on its own, every two seconds,
        // so this is the condition a stretch of polls is waited on - never a
        // sleep.
        public static bool Grabs(E2EHarness h, string arg, int ms, out string detail)
        {
            int want;
            if (!int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out want))
            {
                detail = "\"grabs\" wants a number, not \"" + arg + "\"";
                return false;
            }
            bool ok = h.WaitUntil(delegate { return h.GrabCount() >= want; }, ms);
            detail = ok ? h.GrabText()
                        : "only " + h.GrabCount() + " of " + want + " grab(s) within " + ms + " ms: " + h.GrabText();
            return ok;
        }

        // ---- frame-read <file> <check> = <value> ---------------------------

        // A real frame from POE_FRAMES, through the real reader, judged by one
        // value. The checks:
        //
        //   panel        the party panel: the program's own band is cut out of
        //                the frame, calibrated and counted. The value is the
        //                count, or "refused" (no panel found) or "unreadable"
        //                (a shape that reads nothing, a black frame).
        //   plate        the invite notice: "name:<n>" - n characters read off
        //                the plate, never the name itself - or "none".
        //   plate-again  the repeat window over that same name, as
        //                PollInvitesByReading keeps it: "once" (the first is
        //                allowed), "+after" (allowed again once RepeatSeconds
        //                are up), "+case" (the same name in another case is the
        //                same player).
        //   notices      how many "has become a leader of your party" notices
        //                Promote.LeaderNotices finds in the stack.
        public static bool FrameRead(string arg, out string detail)
        {
            detail = "";
            int eq = arg.LastIndexOf(" = ", StringComparison.Ordinal);
            if (eq < 0) { detail = "\"frame-read\" wants \"<file> <check> = <value>\""; return false; }
            string want = arg.Substring(eq + 3).Trim();
            string head = arg.Substring(0, eq).Trim();
            int sp = head.LastIndexOf(' ');
            if (sp < 0) { detail = "\"frame-read\" wants a file and a check"; return false; }
            string file = head.Substring(0, sp).Trim();
            string check = head.Substring(sp + 1).Trim();

            string got;
            string why = "";
            switch (check)
            {
                case "panel": got = Panel(file, false, ref why); break;
                case "panel-shape": got = Panel(file, true, ref why); break;
                case "panel-at": got = PanelAt(file, ref why); break;
                case "plate": got = Plate(file, ref why); break;
                case "plate-again": got = PlateAgain(file, ref why); break;
                case "notices": got = Notices(file, ref why); break;
                default: detail = "no check \"" + check + "\""; return false;
            }
            if (got == null) { detail = why; return false; }      // a skip or a reason of its own

            if (IsProbeWord(want))
            {
                detail = "PROBE " + check + " on " + file + " reads " + got + "   [" + why + "]";
                return true;
            }
            detail = got == want ? why : "it reads " + got + ", not " + want + "   [" + why + "]";
            return got == want;
        }

        // The party panel, off the band the program itself grabs. shape asks
        // for the geometry a calibration would save ("row=<y> pitch=<n>")
        // instead of the count read with it.
        private static string Panel(string file, bool shapeWanted, ref string why)
        {
            int w, h;
            byte[] grey = Grey(file, out w, out h, ref why);
            if (grey == null) return null;

            int bw, bh;
            byte[] band = Crop(grey, w, h, 0, 0, Const("ScreenBandW"), Const("ScreenBandH"), out bw, out bh);
            if (band == null)
            {
                why = "the program's band (" + Const("ScreenBandW") + "x" + Const("ScreenBandH")
                    + ") is not inside the " + w + "x" + h + " frame";
                return "no-band";
            }

            string error;
            string seen = PartyPanel.Describe(band, bw, bh);
            PanelShape shape = PartyPanel.Calibrate(band, bw, bh, out error);
            if (shape.Pitch <= 0)
            {
                why = "frame " + w + "x" + h + ", band " + bw + "x" + bh + ": " + error + " | " + Cut(seen);
                return "refused";
            }

            bool readable;
            int count = PartyPanel.Count(band, bw, bh, shape, Const("PanelRows"), out readable);
            why = "frame " + w + "x" + h + ", row=" + shape.Y0 + " pitch=" + shape.Pitch
                + " x=" + shape.X0 + ".." + shape.X1 + " edge=" + shape.Edge
                + ", count=" + (readable ? count.ToString(CultureInfo.InvariantCulture) : "unreadable")
                + " | " + Cut(seen);
            if (shapeWanted) return "row=" + shape.Y0 + " pitch=" + shape.Pitch;
            return readable ? count.ToString(CultureInfo.InvariantCulture) : "unreadable";
        }

        // The panel counted the way the TWO-SECOND POLL counts it: with the
        // geometry a calibration saved earlier, not with one measured on this
        // very frame. PollPanel never calibrates; the shape below is the one
        // S1 pins off the owner's own frames.
        private static string PanelAt(string file, ref string why)
        {
            int w, h;
            byte[] grey = Grey(file, out w, out h, ref why);
            if (grey == null) return null;

            int bw, bh;
            byte[] band = Crop(grey, w, h, 0, 0, Const("ScreenBandW"), Const("ScreenBandH"), out bw, out bh);
            if (band == null) { why = "the program's band is not inside the " + w + "x" + h + " frame"; return "no-band"; }

            PanelShape saved = new PanelShape();
            saved.Y0 = 200;
            saved.Pitch = 71;
            saved.X0 = 0;
            saved.X1 = 120;
            saved.Edge = 3741;

            bool readable;
            int locked;
            int count = PartyPanel.Count(band, bw, bh, saved, Const("PanelRows"), out readable, out locked);
            why = "the saved row=" + saved.Y0 + " pitch=" + saved.Pitch + " edge=" + saved.Edge
                + " locked onto row " + locked + ", count=" + count + ", readable=" + readable;
            return readable ? count.ToString(CultureInfo.InvariantCulture) : "unreadable";
        }

        // The invite plate. The name is never printed - only its length, and
        // the shape of the line the program would queue for it.
        private static string Plate(string file, ref string why)
        {
            FrameEyes frame = Eyes(file, ref why);
            if (frame == null) return null;

            // The reader's own notes are COUNTED, never printed: one of them
            // carries the reading it refused, and a refused reading is still a
            // player's name half read.
            int notes = 0;
            string account;
            string name = InviteNotice.Find(frame, Promote.RefW, Promote.RefH, out account,
                delegate(string line) { notes++; });
            if (name == null) { why = notes + " note(s) from the reader, no plate"; return "none"; }

            // What PollInvitesByReading would queue, measured rather than shown.
            string queued = "/invite " + name;
            why = "account " + account.Length + " char(s), a name of " + name.Length
                + " char(s) that LooksLikeAName " + InviteNotice.LooksLikeAName(name)
                + ", the queued line is " + queued.Length + " char(s) starting \"/invite \" "
                + queued.StartsWith("/invite ", StringComparison.Ordinal)
                + ", " + notes + " note(s) from the reader";
            return "name:" + name.Length.ToString(CultureInfo.InvariantCulture);
        }

        // The same plate read twice: the program invites a name once and leaves
        // it alone for RepeatSeconds, whatever case the reader gives it in.
        private static string PlateAgain(string file, ref string why)
        {
            FrameEyes frame = Eyes(file, ref why);
            if (frame == null) return null;

            string account;
            string name = InviteNotice.Find(frame, Promote.RefW, Promote.RefH, out account, null);
            if (name == null) { why = "no plate on " + file + ": nothing to repeat"; return "none"; }

            // Exactly what the window keeps, and exactly how it writes it down.
            Dictionary<string, DateTime> invited = new Dictionary<string, DateTime>();
            DateTime at = new DateTime(2026, 12, 23, 3, 0, 0);
            bool first = InviteNotice.MayRepeat(invited, name, at);
            invited[name.ToLowerInvariant()] = at;

            double window = InviteNotice.RepeatSeconds;
            bool inside = InviteNotice.MayRepeat(invited, name, at.AddSeconds(window - 1.0));
            bool after = InviteNotice.MayRepeat(invited, name, at.AddSeconds(window));
            bool otherCase = InviteNotice.MayRepeat(invited, name.ToUpperInvariant(), at.AddSeconds(1.0));

            why = "a name of " + name.Length + " char(s), the window is " + window + " s: first " + first
                + ", at " + (window - 1.0) + " s " + inside + ", at " + window + " s " + after
                + ", upper case after 1 s " + otherCase;
            return (first ? "once" : "never") + (inside ? "+inside" : "") + (after ? "+after" : "-after")
                + (otherCase ? "+anycase" : "+case");
        }

        private static string Notices(string file, ref string why)
        {
            FrameEyes frame = Eyes(file, ref why);
            if (frame == null) return null;

            List<string> said = new List<string>();
            int found = Promote.LeaderNotices(frame, Promote.RefW, Promote.RefH,
                delegate(string line) { said.Add(line); });
            why = said.Count + " reading(s) in the stack";
            return found.ToString(CultureInfo.InvariantCulture);
        }

        // ---- the frames ----------------------------------------------------

        // The grey bytes of a frame, as the live grab would see them. No model
        // needed: the panel is read off the pixels alone.
        private static byte[] Grey(string file, out int w, out int h, ref string why)
        {
            w = 0;
            h = 0;
            string dir = GameEyesTests.FramesDir();
            if (dir.Length == 0) { why = E2EHarness.SkipMark + "POE_FRAMES is not set"; return null; }
            byte[] grey = FrameEyes.LoadGrey(Path.Combine(dir, file), out w, out h);
            if (grey == null) { why = E2EHarness.SkipMark + "no frame " + file + " in POE_FRAMES"; return null; }
            return grey;
        }

        // The frame behind the real reader, for the checks that read text.
        private static FrameEyes Eyes(string file, ref string why)
        {
            string reason;
            FrameEyes frame = E2EHarness.LoadFrame(file, out reason);
            if (frame == null) why = reason;
            return frame;
        }

        private static byte[] Crop(byte[] grey, int w, int h, int x, int y, int cw, int ch,
                                   out int gotW, out int gotH)
        {
            gotW = 0;
            gotH = 0;
            if (grey == null || x < 0 || y < 0) return null;
            if (x + cw > w) cw = w - x;
            if (y + ch > h) ch = h - y;
            if (cw <= 0 || ch <= 0) return null;

            byte[] c = new byte[cw * ch];
            for (int ry = 0; ry < ch; ry++) Array.Copy(grey, (y + ry) * w + x, c, ry * cw, cw);
            gotW = cw;
            gotH = ch;
            return c;
        }

        // A private const of MainForm, so a step measures the band and the row
        // count the program itself uses instead of a copy of them.
        private static int Const(string name)
        {
            FieldInfo fi = typeof(MainForm).GetField(name, BindingFlags.Static | BindingFlags.NonPublic);
            if (fi == null) throw new InvalidOperationException("MainForm." + name + " is gone");
            return (int)fi.GetRawConstantValue();
        }

        // ---- the window's thread --------------------------------------------

        private static string OnUi(E2EHarness h, Action<MainForm> work)
        {
            MainForm f = E2EHarness.F(h, "form") as MainForm;
            if (f == null || f.IsDisposed) return "the window is gone";
            Exception thrown = null;
            IAsyncResult r;
            try
            {
                r = f.BeginInvoke((MethodInvoker)delegate
                {
                    try { work(f); }
                    catch (Exception ex) { thrown = ex; }
                });
            }
            catch (Exception ex) { return "the window refused the call: " + ex.Message; }
            if (!r.AsyncWaitHandle.WaitOne(UiLimitMs)) return "the window did not answer within " + UiLimitMs + " ms";
            if (thrown == null) return "";
            Exception why = thrown is TargetInvocationException && thrown.InnerException != null
                ? thrown.InnerException : thrown;
            return why.GetType().Name + ": " + why.Message;
        }

        // ---- the discovery probe ---------------------------------------------

        // "<step> = ?" and "says ?" print what the program reads instead of
        // judging it. E2EScreenScenarios.RunAll goes red while one is left.
        public static bool IsProbe(string line)
        {
            string s = (line ?? "").Trim();
            if (s.Length == 0 || s.StartsWith("//", StringComparison.Ordinal)) return false;
            if (s.StartsWith("red:", StringComparison.Ordinal)) return false;
            string[] words = s.Split(' ');
            for (int i = words.Length - 1; i >= 0; i--)
            {
                if (words[i].Length == 0) continue;
                return IsProbeWord(words[i]) || LooksTimed(words, i);
            }
            return false;
        }

        // "says ? within 2000": the probe word is not the last one.
        private static bool LooksTimed(string[] words, int last)
        {
            if (last < 2) return false;
            if (words[last - 1] != "within" && words[last - 1] != "for") return false;
            for (int i = last - 2; i >= 0; i--)
            {
                if (words[i].Length == 0) continue;
                return IsProbeWord(words[i]);
            }
            return false;
        }

        private static bool IsProbeWord(string word) { return word == "?"; }

        private static string Cut(string s)
        {
            if (s == null) return "";
            return s.Length <= 220 ? s : s.Substring(0, 220) + "...";
        }
    }
}
