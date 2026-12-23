using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // End-to-end rounds for the SETTINGS area: the real window, and what it
    // remembers. Same harness and same step format as E2EScenarios (the format
    // is documented above E2EStep there); these scenarios add two steps of
    // their own, "set" and "click", implemented in E2EUi at the bottom of this
    // file and wired into the script at the end of E2EScenarios' step list.
    //
    // What a scenario here drives:
    //   * a profile is SAVED from the live window (SaveProfile -> CaptureSettings)
    //     to a real file and LOADED back (LoadProfile -> ProfileStore.Load ->
    //     BuildUi -> AdoptInviteSettings), with the live state deliberately
    //     wrecked in between, so a value that does not survive the trip is seen;
    //   * a profile file written BEFORE today's fields existed - the keys are
    //     simply absent from the JSON - and every new switch read off it;
    //   * the one sentence the owner must not miss when a profile carries the
    //     auto-invite off - in the journal and on the status bar, which the same
    //     profile load rebuilds under it;
    //   * switching profiles while a round is running;
    //   * the hotkeys rebound, and what the window says when they are refused -
    //     including a key the window holds twice itself, which is his own doing
    //     and not another program's;
    //   * the collapse chevron;
    //   * Save with the profile name empty;
    //   * a number half-typed into a field, which must not be acted on until it
    //     reads as a number.
    //
    // Two REAL defects were found here and are FIXED; the steps that reported
    // them as KNOWN FAILURES are ordinary, counted steps now, and the Bugs table
    // below (empty) says what each one was:
    //   profile-notice-lost-on-rebuild  the auto-invite-off sentence was pinned on
    //                                   a status bar that BuildUi then replaced;
    //   hotkey-none-is-a-fault          a hotkey the owner cleared was reported as
    //                                   taken by another program.
    //
    // Every name, advert, token and key in this file is invented. The Telegram
    // token and the gateway key are deliberate nonsense: nothing here may carry
    // a real secret, and nothing here reaches a network (Tg.Api is a dead port
    // and every switch that talks is left off).
    //
    // WHERE THE FILES GO: a profile lives beside the exe (ProfileStore.Dir), and
    // the suite's exe is built into the quiet runner's private TEMP. RunAll
    // refuses to run at all unless that is where it is, so a suite started by
    // hand from a real install can never write over the owner's profiles.
    //
    // Each scenario was first run with its "red:" line - a deliberately wrong
    // expectation - and went red; PCM_E2E_RED=1 runs those lines again.
    internal static class E2ESettingsScenarios
    {
        // The owner's own words, pinned here as text so that the program cannot
        // quietly reword them; RunAll checks this against the program's constant.
        private const string AutoInviteOff = "автоинвайт выключен — так сохранено в профиле";

        // Profile names this suite writes. All share one prefix, which is the
        // only thing ClearProfiles ever deletes.
        private const string Prefix = "e2e-";
        private const string Rich = "e2e-rich";
        private const string Plain = "e2e-plain";
        private const string Channel = "e2e-chan";
        private const string Legacy = "e2e-legacy";
        private const string Alt = "e2e-alt";
        private const string Silent = "e2e-quiet";

        public static void RunAll()
        {
            TestKit.Suite("E2E settings: the window and what it remembers");
            if (Environment.UserInteractive)
            {
                TestKit.Skip("every settings scenario", "this process is on an interactive window station ("
                    + E2EHarness.StationName() + "): the window would open on the owner's desktop, and a profile "
                    + "would be written beside the real exe - run the suites through tools\\quiet\\quiet.ps1");
                return;
            }

            // The sentence above is the program's, not this file's.
            TestKit.Eq(MainForm.AutoInviteOffByProfile, AutoInviteOff,
                "the pinned sentence is the program's own AutoInviteOffByProfile");

            // Where a profile would land. Anything but the runner's private TEMP
            // and this suite does not run: it writes profile files.
            if (!UnderOwnTemp(ProfileStore.Dir))
            {
                TestKit.Skip("every settings scenario", "this exe is not running from the quiet runner's private "
                    + "TEMP, so ProfileStore.Dir is some real install's profiles folder: these scenarios write "
                    + "profile files and will not touch it");
                return;
            }

            Console.WriteLine("      window station " + E2EHarness.StationName() + ", profiles in this run's own TEMP"
                + (E2EScript.RedMode ? "; RED MODE (" + E2EScript.RedVariable + "=1): each red line replaces its step" : ""));

            // A window reads poe-chat-macro.json in its own constructor, and
            // currentProfile starts as that file's LastProfile. An earlier suite
            // (or this one's own last scenario, which presses Save) may have
            // left one there, and these scenarios check currentProfile - so
            // every one of them starts from no live settings file at all.
            ClearLiveSettings();
            try
            {
                foreach (E2EScenario sc in Scenarios()) E2EScript.Run(sc, Bugs);
            }
            finally { ClearProfiles(); ClearLiveSettings(); }
        }

        private static E2EScenario[] Scenarios()
        {
            return new E2EScenario[]
            {
                new E2EScenario("S0. the two steps this area added do what they say", NoFixtures, false, TheTwoSteps),
                new E2EScenario("S1. every setting survives Save as and a load back, with the live state wrecked in between",
                                RichLive, false, RoundTrip),
                new E2EScenario("S2. the loaded profile's channel, language, tag and steps are what the sender types",
                                ChannelFixture, false, LoadedProfileReachesTheSender),
                new E2EScenario("S3. a profile written before today's fields existed: every new switch off, the old values through",
                                LegacyFixture, false, OldProfileLoads),
                new E2EScenario("S4. a profile that carries the auto-invite off says so, and really is off",
                                SilentFixture, false, AutoInviteOffSaid),
                new E2EScenario("S5. switching profiles mid-round stops the round and starts no new one",
                                AltFixture, false, SwitchMidRound),
                new E2EScenario("S6. the hotkeys rebound: the keys are kept, and the window says they are taken",
                                NoFixtures, false, HotkeysRebound),
                new E2EScenario("S7. a hotkey the owner cleared is not a fault: the window says it is not set",
                                NoFixtures, false, HotkeyNoneIsAFault),
                new E2EScenario("S8. the collapse chevron folds the window to the rail and the round goes on",
                                NoFixtures, false, CollapseChevron),
                new E2EScenario("S9. Save with the profile name empty writes nothing and says what to do",
                                NoFixtures, false, SaveWithNoName),
                new E2EScenario("S10. a half-typed number is not acted on: the engine keeps the last one until a digit is there",
                                NoFixtures, false, HalfTypedNumber),
                new E2EScenario("S11. a key the window holds itself is named as his own two bindings, not as another program's",
                                NoFixtures, false, AKeyBoundTwice)
            };
        }

        // The program's bugs these scenarios found. A "known" step names one; it
        // is reported, never counted, and fails the day it passes.
        //
        // Both of this area's findings are FIXED, so the table is empty and every
        // step here is counted. What they were, and what the scenarios that found
        // them now assert instead:
        //   profile-notice-lost-on-rebuild  the auto-invite-off sentence was pinned
        //       at the top of BuildUi, on the status bar BuildShell then replaced,
        //       so the owner read only 'Profile "X" loaded.'. The pin is kept on
        //       the form now and put back on the new bar (Shell.cs SayPinned /
        //       RestorePin); S4's last steps are the proof.
        //   hotkey-none-is-a-fault          'a = ks != Keys.None && RegisterHotKey(...)'
        //       short-circuited, so a key the owner had CLEARED came back as a fault
        //       and as taken by another program. It is '||' now, and the sentence
        //       about taken keys names only keys he really chose (Program.cs
        //       RebindHotkeys, HotkeyTaken); S6 and S7 are the proof.
        private static readonly Dictionary<string, string> Bugs = new Dictionary<string, string>();

        // ------------------------------------------------------------------ the settings a scenario starts from

        // Nothing on disk: the selector is empty and currentProfile is "".
        private static void NoFixtures(Settings s)
        {
            ClearProfiles();
        }

        // S1: the live window is set to a value that is not the default for
        // every setting the scenario checks, and a PLAIN profile is put on disk
        // to wreck that state with. Everything Preconditions insists on at open
        // (the hand-over off, no hotkey, Telegram and the gateway off, no
        // stencil, "only while the game is in front" off) stays as the harness
        // wants it here and is set by a step instead.
        private static void RichLive(Settings s)
        {
            ClearProfiles();
            Settings plain = E2EHarness.BaseSettings(s.GameLogPath);
            plain.CharacterName = "Plain1";
            plain.NormalisePool();
            ProfileStore.Save(Plain, plain);

            s.Presets = new MessagePreset[]
            {
                new MessagePreset { Name = "E2E day", Text = "WTS e2e day run", Command = "/trade", Language = "en" },
                new MessagePreset { Name = "E2E night", Text = "WTS e2e night run", Command = "/global", Language = "de" }
            };
            s.ActivePreset = 1;
            s.RotatePool = true;
            s.ChannelCommand = "/global";
            s.MessageTag = "!";
            s.AlwaysOnTop = true;
            s.Steps = "{cmd} {t} {lang}|200\r\n{tag}{msg}|200";
            s.MaxTrade = 9;
            s.TradeStart = 4;
            s.Counter = 5;
            s.CounterStep = 3;
            s.UseClipboard = false;
            s.ClearChatBox = false;
            s.CloseChatAfter = true;
            s.WindowTitle = "Night of Exile";
            s.ManualMode = true;
            s.InviteSlots = 3;
            s.InviteOnlyGameFull = true;
            s.TgDaily = true;                 // inert while TgOn is false (PollDaySummary returns at once)
            s.TgSummaryDay = "2026-12-01";
            s.TgToken = "0000000000:E2E-invented-token";
            s.TgChat = "-100100100100";
            s.TgStatusId = 4242;
            s.TgFullId = 2424;
            s.ScreenOn = true;
            s.ScreenY0 = 210;
            s.ScreenPitch = 58;
            s.ScreenX0 = 12;
            s.ScreenX1 = 96;
            s.ScreenEdge = 27;
            s.ResumeOnLeave = true;
            s.InviteBackOn = true;            // no stencil and no round: the click sequence cannot run
            s.SocialKey = "K";
            s.RunnerNick = "Runner2#1234";
            s.PromoteOffsetKnown = true;
            s.PromoteDy = -24;
            s.CharacterName = "E2ERunner";
            s.IgnoreList = "Ignored1";
            s.ApiKey = "sk-e2e-invented-key";
            s.ApiModel = "deepseek-v4-pro-0813";
            s.AskPriceDiv = 7;
            s.DecisionsNoFollow = true;
        }

        // S2: a profile whose channel, language, tag and steps differ from the
        // ones the window opens with, and whose every talking switch is off.
        private static void ChannelFixture(Settings s)
        {
            ClearProfiles();
            Settings p = E2EHarness.BaseSettings(s.GameLogPath);
            p.Presets = new MessagePreset[]
            {
                new MessagePreset { Name = "E2E day", Text = "WTS e2e day run", Command = "/trade", Language = "en" },
                new MessagePreset { Name = "E2E night", Text = "WTS e2e night run", Command = "/global", Language = "de" }
            };
            p.ActivePreset = 1;
            p.ChannelCommand = "/global";
            p.MessageTag = "!";
            p.Steps = "{cmd} {t} {lang}|200\r\n{tag}{msg}|200";
            p.TradeStart = 4;
            p.MaxTrade = 9;
            p.NormalisePool();
            ProfileStore.Save(Channel, p);
        }

        // S4: a profile saved with the auto-invite switched off, and nothing
        // else changed - so the only thing the load can be read as is the switch.
        private static void SilentFixture(Settings s)
        {
            ClearProfiles();
            Settings p = E2EHarness.BaseSettings(s.GameLogPath);
            p.InviteOn = false;
            p.CharacterName = "Silent1";
            p.NormalisePool();
            ProfileStore.Save(Silent, p);
        }

        // S5: any second profile will do; the marker says the load really ran.
        private static void AltFixture(Settings s)
        {
            ClearProfiles();
            Settings p = E2EHarness.BaseSettings(s.GameLogPath);
            p.InviteSlots = 2;
            p.CharacterName = "Alt1";
            p.NormalisePool();
            ProfileStore.Save(Alt, p);
        }

        // S3: the old file itself.
        private static void LegacyFixture(Settings s)
        {
            ClearProfiles();
            WriteLegacyProfile(Legacy);
        }

        // ------------------------------------------------------------------ S0

        // The two steps this area added, proved before anything leans on them:
        //   - "set" writes a plain field of the window;
        //   - "set" goes through the PROPERTY when there is one, so the handler
        //     behind it runs - numSlots.Value is the owner turning the spinner,
        //     and its handler is what writes inviteSlots;
        //   - "click" finds a button by the caption the owner reads, wherever it
        //     is, and only while it is shown and enabled - so the page has to be
        //     switched to first, exactly as he would.
        private static readonly string[] TheTwoSteps =
        {
            "set       inviteSlots = 4",
            "field     inviteSlots = 4",
            "// through the spinner, whose handler is the only writer of inviteSlots",
            "set       numSlots.Value = 6",
            "red:      field inviteSlots = 4",
            "field     inviteSlots = 6",
            "// a caption nobody can see is not clickable: the Settings page has to be opened first",
            "red:      click Save as",
            "set       shellTabs.SelectedIndex = 2",
            "set       settingsNav.SelectedIndex = 0",
            "click     Save as",
            "field     statusBar.routine = Type a profile name first.",
            "// nothing of this types, counts or runs anything",
            "quiet                                      for 300",
            "count     * = 0",
            "field     running = False"
        };

        // ------------------------------------------------------------------ S1

        private static readonly string[] RoundTrip =
        {
            "// the three the window refuses to OPEN with are set now, by hand, as he would",
            "set       promoteOn = True",
            "set       hkStart.Key = F8",
            "set       hkStop.Key = F9",
            "set       shellTabs.SelectedIndex = 2",
            "set       settingsNav.SelectedIndex = 0",
            "set       inpProfileName.Text = e2e-rich",
            "click     Save as",
            "field     statusBar.routine = Profile \"e2e-rich\" saved.",
            "field     currentProfile = e2e-rich",
            "",
            "// WRECK IT: load the plain profile, and check it really did land",
            "set       selProfile.SelectedItem = e2e-plain",
            "field     currentProfile = e2e-plain",
            "field     characterName = Plain1",
            "field     inviteSlots = 5",
            "field     askPriceDiv = 3",
            "field     promoteOn = False",
            "field     screenOn = False",
            "field     panel.Y0 = 0",
            "field     hkStart.key = None",
            "field     chkClipboard.Checked = True",
            "field     chkManual.Checked = False",
            "",
            "// and back again: everything saved from the window has to come back",
            "set       selProfile.SelectedItem = e2e-rich",
            "field     currentProfile = e2e-rich",
            "red:      field inviteSlots = 5",
            "field     inviteSlots = 3",
            "field     onlyGameFull = True",
            "field     inviteOn = True",
            "field     activePreset = 1",
            "field     characterName = E2ERunner",
            "field     ignoreList = Ignored1",
            "field     askPriceDiv = 7",
            "field     followDecisions = False",
            "field     apiModel = deepseek-v4-pro-0813",
            "field     apiKey = sk-e2e-invented-key",
            "field     apiOn = False",
            "field     screenOn = True",
            "field     resumeOnLeave = True",
            "field     inviteBackOn = True",
            "field     socialKey = K",
            "field     promoteOn = True",
            "field     runnerNick = Runner2#1234",
            "field     promoteDy = -24",
            "field     panel.Y0 = 210",
            "field     panel.Pitch = 58",
            "field     panel.X0 = 12",
            "field     panel.X1 = 96",
            "field     panel.Edge = 27",
            "field     tgOn = False",
            "field     tgDaily = True",
            "field     tgQuestions = False",
            "field     tgSummaryDay = 2026-12-01",
            "field     tgToken = 0000000000:E2E-invented-token",
            "field     tgChat = -100100100100",
            "field     tgStatusId = 4242",
            "field     tgFullId = 2424",
            "field     wantedTitle = Night of Exile",
            "// and the controls the rebuilt pages show him",
            "field     hkStart.key = F8",
            "field     hkStop.key = F9",
            "field     chkRotate.Checked = True",
            "field     chkTop.Checked = True",
            "field     chkClipboard.Checked = False",
            "field     chkClear.Checked = False",
            "field     chkClose.Checked = True",
            "field     chkFocus.Checked = False",
            "field     chkManual.Checked = True",
            "field     chkInvite.Checked = True",
            "field     chkGameFull.Checked = True",
            "field     chkScreen.Checked = True",
            "field     chkResume.Checked = True",
            "field     chkInviteBack.Checked = True",
            "field     chkPromote.Checked = True",
            "field     chkTg.Checked = False",
            "field     chkTgDaily.Checked = True",
            "field     chkApi.Checked = False",
            "// saving and loading never typed a line and never started a round",
            "quiet                                      for 300",
            "count     * = 0",
            "nojournal CYCLE start"
        };

        // ------------------------------------------------------------------ S2

        // The strings a profile carries are only worth anything if they reach
        // the keyboard. /global, "de", the "!" tag and the channel the profile
        // starts counting from all have to show up in what the sender types.
        private static readonly string[] LoadedProfileReachesTheSender =
        {
            "set       selProfile.SelectedItem = e2e-chan",
            "field     currentProfile = e2e-chan",
            "press     btnStart",
            "red:      typed /trade 4 de                within 4000",
            "typed     /global 4 de                     within 4000",
            "typed     !WTS e2e night run               within 4000",
            "typed     /global 5 de                     within 4000",
            "// the channel command the window opened with is never typed again",
            "count     /trade * = 0",
            "count     $WTS e2e advert = 0",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ S3

        // A profile file written before any of today's switches existed: the
        // keys are simply ABSENT from the JSON, which is what the serializer
        // reads as 0 / null / false, and NormaliseInvite is what has to put the
        // documented defaults back. The old values in the file are the positive
        // control: if they came through, the whole file parsed, and the new
        // switches are off because they are not in it - not because the read
        // gave up early.
        private static readonly string[] OldProfileLoads =
        {
            "set       selProfile.SelectedItem = e2e-legacy",
            "field     currentProfile = e2e-legacy",
            "// the control: the old file's own values are live",
            "red:      field wantedTitle = Night of Exile",
            "field     wantedTitle = Old of Exile",
            "field     chkManual.Checked = True",
            "field     hkStart.key = F8",
            "field     hkStop.key = F9",
            "// every switch that did not exist back then reads as off",
            "field     inviteOn = False",
            "field     onlyGameFull = False",
            "field     screenOn = False",
            "field     resumeOnLeave = False",
            "field     inviteBackOn = False",
            "field     promoteOn = False",
            "field     tgOn = False",
            "field     tgDaily = False",
            "field     tgQuestions = False",
            "field     apiOn = False",
            "// ... and the fields where 0 is not a legal default get theirs back",
            "field     inviteSlots = 5",
            "field     askPriceDiv = 3",
            "field     apiModel = deepseek-v4.1-flash-1214",
            "field     promoteDy = -2147483648",
            "// 'no decision following' is stored inverted on purpose, so an old file follows",
            "field     followDecisions = True",
            "// nothing threw, nothing typed, no round started",
            "quiet                                      for 300",
            "count     * = 0",
            "nojournal CYCLE start"
        };

        // ------------------------------------------------------------------ S4

        // Both halves of the promise: the journal line and the line he reads on
        // the bar. They are written by the same two lines of AdoptInviteSettings,
        // one after the other, at the TOP of BuildUi - and BuildUi then replaces
        // the bar they were written to, which is how the sentence used to be lost
        // (profile-notice-lost-on-rebuild, fixed: Shell.cs SayPinned/RestorePin).
        // The last two steps are that fix: the routine line of the load is there,
        // the pin stands over it, and Shown is what the owner's eye lands on.
        private static readonly string[] AutoInviteOffSaid =
        {
            "set       selProfile.SelectedItem = e2e-quiet",
            "field     currentProfile = e2e-quiet",
            "field     characterName = Silent1",
            "red:      field inviteOn = True",
            "field     inviteOn = False",
            "// his own words reach the journal",
            "journal   APP автоинвайт выключен — так сохранено в профиле   within 4000",
            "// and the switch really is off: a '+' from a buyer is not even read, let alone invited",
            "log       @From Buyer1: +",
            "quiet                                      for 800",
            "nojournal INVITE sent Buyer1",
            "nojournal DECIDE action=invite",
            "count     /invite Buyer1 = 0",
            "// the routine line a load always writes, and his sentence pinned over it",
            "field     statusBar.routine = Profile \"e2e-quiet\" loaded.",
            "field     statusBar.pinned = автоинвайт выключен — так сохранено в профиле",
            "field     statusBar.Shown = автоинвайт выключен — так сохранено в профиле"
        };

        // ------------------------------------------------------------------ S5

        private static readonly string[] SwitchMidRound =
        {
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "mark",
            "set       selProfile.SelectedItem = e2e-alt",
            "journal   CYCLE stop: Загружаю профиль     within 4000",
            "stopped                                    within 4000",
            "field     runOn = False",
            "field     currentProfile = e2e-alt",
            "field     characterName = Alt1",
            "field     inviteSlots = 2",
            "// the load must not start a round of its own",
            "red:      journal CYCLE start               within 1500",
            "nojournal CYCLE start",
            "quiet                                      for 600"
        };

        // ------------------------------------------------------------------ S6

        // Inside the quiet runner's window station RegisterHotKey is refused by
        // the system itself (QuietRunner.cs says so at the top), so the hotkeys
        // ALWAYS come back refused here and the happy wording - "горячие клавиши
        // F8 / F9 работают" - cannot be reached at all. That is this scenario's
        // red line. What it does prove: the keys the owner chose are kept, the
        // refusal names them - only them, the Stop key being empty at the first
        // step - and a rebind types nothing and runs nothing.
        private static readonly string[] HotkeysRebound =
        {
            "set       hkStart.Key = F8",
            "status    F8 занята другой программой — выбери другую клавишу   within 2000",
            "set       hkStop.Key = F9",
            "red:      status горячие клавиши F8 / F9 работают   within 1500",
            "status    F8 / F9 заняты другой программой — выбери другие клавиши   within 2000",
            "field     hkStart.key = F8",
            "field     hkStop.key = F9",
            "field     hotkeyStartOk = False",
            "field     hotkeyStopOk = False",
            "// a combination is kept and named whole",
            "set       hkStart.Key = Control, Shift, F8",
            "status    Ctrl+Shift+F8 / F9 заняты другой программой   within 2000",
            "// no macro hotkey was ever bound, so none can be reported as taken",
            "field     hotkeyMacrosBound = 0",
            "field     hotkeyMacrosRefused = 0",
            "// rebinding is not a transport control",
            "quiet                                      for 300",
            "count     * = 0",
            "field     running = False",
            "nojournal CYCLE start"
        };

        // ------------------------------------------------------------------ S7

        // Cleared keys are the one case the station cannot be blamed for: with
        // Keys.None RegisterHotKey is never called at all, so nothing refused
        // anything. The window used to answer that both were taken by another
        // program and to light the rail's fault lever over them
        // (hotkey-none-is-a-fault, fixed in Program.cs RebindHotkeys).
        private static readonly string[] HotkeyNoneIsAFault =
        {
            "set       hkStart.Key = F8",
            "red:      field hkStart.key = None",
            "field     hkStart.key = F8",
            "// he clears it again: he wants no hotkey at all",
            "set       hkStart.Key = None",
            "field     hkStart.key = None",
            "field     hkStop.key = None",
            "// not a fault and not taken: not set",
            "red:      status None / None заняты другой программой   within 1500",
            "status    горячие клавиши не назначены   within 2000",
            "field     hotkeyStartOk = True",
            "field     hotkeyStopOk = True",
            "// and the rail's lever is not lit as broken: there is no fault to paint",
            "field     rail.Model.Run = Idle",
            "field     rail.Model.Word = Ожидание"
        };

        // ------------------------------------------------------------------ S8

        private static readonly string[] CollapseChevron =
        {
            "field     uiLocked = False",
            "field     wantedClient = {Width=560, Height=518}",
            "field     btnLock.Glyph = ChevronUp",
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "press     btnLock",
            "red:      field uiLocked = False",
            "field     uiLocked = True",
            "field     wantedClient = {Width=560, Height=96}",
            "field     btnLock.Glyph = ChevronDown",
            "// folding the window away must not touch the round",
            "settle                                     within 4000",
            "field     running = True",
            "press     btnLock",
            "field     uiLocked = False",
            "field     wantedClient = {Width=560, Height=518}",
            "field     btnLock.Glyph = ChevronUp",
            "settle                                     within 4000",
            "press     btnStop",
            "stopped                                    within 4000",
            "check     one-advert-per-join"
        };

        // ------------------------------------------------------------------ S9

        // "Save as" saves under the TYPED name and falls back to the SELECTED
        // one (MainForm.SaveProfile). With nothing typed and nothing selected
        // there is no name at all: it must write nothing and say so.
        private static readonly string[] SaveWithNoName =
        {
            "set       shellTabs.SelectedIndex = 2",
            "set       settingsNav.SelectedIndex = 0",
            "field     selProfile.selected = -1",
            "click     Save as",
            "red:      field statusBar.routine = Profile \"\" saved.",
            "field     statusBar.routine = Type a profile name first.",
            "// nothing was written: the selector still has nothing to show",
            "field     selProfile.selected = -1",
            "nojournal ERROR could not save profile",
            "// the same button, with a name typed into the box, does save",
            "set       inpProfileName.Text = e2e-named",
            "click     Save as",
            "field     statusBar.routine = Profile \"e2e-named\" saved.",
            "field     currentProfile = e2e-named",
            "field     selProfile.selected = 0",
            "// and the page's own Save (the whole settings file) answers too",
            "click     Save",
            "field     statusBar.routine = Настройки сохранены",
            "quiet                                      for 300",
            "count     * = 0"
        };

        // ------------------------------------------------------------------ S10

        // A number is RETYPED by selecting the digits and pressing Delete, so the
        // box stands empty for as long as it takes him to type the new one. The
        // field reported Minimum in that gap and its handler committed it at
        // once: clearing "Party slots" told the engine Slots=1 with the caret
        // still in the box (window review, finding 9). The box is cleared here to
        // the one non-digit the field itself accepts - a lone minus - because the
        // step vocabulary cannot carry an empty value (E2EStep.Parse trims it);
        // it is the same branch of the getter and the same unparseable state, and
        // the empty box itself is checked in ControlsTests.
        //
        // Writing numSlots.box.Text is the keystroke, not the spinner: it is the
        // inner field a Delete lands in, and the handler hangs off its
        // TextChanged (S0 drives numSlots.Value, which is the spinner).
        private static readonly string[] HalfTypedNumber =
        {
            "set       numSlots.Value = 5",
            "field     inviteSlots = 5",
            "// half-typed: the field holds text that is not a number",
            "set       numSlots.box.Text = -",
            "red:      field inviteSlots = 1",
            "field     inviteSlots = 5",
            "field     numSlots.Value = 5",
            "// and the moment a digit is there, THAT is what the engine is told",
            "set       numSlots.box.Text = 4",
            "field     inviteSlots = 4",
            "// a number nobody can mean is still clamped to the field's own range",
            "set       numSlots.box.Text = 99",
            "field     inviteSlots = 20",
            "// none of this types, counts or runs anything",
            "quiet                                      for 300",
            "count     * = 0",
            "field     running = False"
        };

        // ------------------------------------------------------------------ S11

        // Inside the quiet runner's window station RegisterHotKey is refused by
        // the system itself (S6 says so at length), so "taken" is the only answer
        // the happy path can give here. What this scenario turns on is the half
        // that does NOT depend on the station: the keys are compared to each
        // other BEFORE anything is registered, so a key the window holds twice is
        // named as his own two bindings and is never counted among the keys other
        // programs hold (window review, finding 39).
        private static readonly string[] AKeyBoundTwice =
        {
            "set       hkStart.Key = F8",
            "status    F8 занята другой программой                   within 2000",
            "// the same key on the first macro slot: this window already asked for it",
            "set       hkMacro.Key = F8",
            "red:      status занято чужими: 1                       within 1500",
            "status    F8 назначена дважды: Start и макрос 1          within 2000",
            "field     hotkeyMacrosRefused = 0",
            "field     hotkeyMacrosBound = 0",
            "// his two own levers on one key: the bar and the rail say the same thing",
            "set       hkMacro.Key = None",
            "set       hkStop.Key = F8",
            "status    F8 назначена дважды: Start и Stop              within 2000",
            "quiet                                                   for 700",
            "field     rail.Model.FaultText = F8 назначена дважды: Start и Stop",
            "// two keys of his own, both refused by this station, are somebody else's again",
            "set       hkStop.Key = F9",
            "status    F8 / F9 заняты другой программой               within 2000",
            "count     * = 0",
            "field     running = False"
        };

        // ================================================================ the files on disk

        // Only ever this suite's own profiles, and only in the runner's TEMP.
        private static void ClearProfiles()
        {
            string dir = ProfileStore.Dir;
            if (!UnderOwnTemp(dir) || !Directory.Exists(dir)) return;
            foreach (string f in Directory.GetFiles(dir, Prefix + "*.json"))
            {
                try { File.Delete(f); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        // The live settings file, which sits beside the exe like the profiles.
        // Guarded by the same rule: only ever inside the runner's own TEMP.
        private static void ClearLiveSettings()
        {
            if (!UnderOwnTemp(ProfileStore.Dir)) return;
            try { if (File.Exists(Settings.Path)) File.Delete(Settings.Path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static bool UnderOwnTemp(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            string temp = Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar);
            if (temp.Length == 0) return false;
            return dir.StartsWith(temp + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        // A profile as the program wrote them before the auto-invite, the
        // screen, the hand-over, Telegram and the gateway existed: those keys
        // are not in the file at all. Written by hand for that reason - a
        // Settings serialised today carries every key, which is the opposite of
        // what this scenario is about. The members are in the order
        // DataContractJsonSerializer expects them (its contract order, which is
        // alphabetical here); the old values are the scenario's positive
        // control that the whole file really was read.
        private static void WriteLegacyProfile(string name)
        {
            StringBuilder j = new StringBuilder();
            j.Append("{");
            j.Append("\"ActivePreset\":0,");
            j.Append("\"AlwaysOnTop\":false,");
            j.Append("\"ChannelCommand\":\"/trade\",");
            j.Append("\"CharDelayMs\":0,");
            j.Append("\"ClearChatBox\":true,");
            j.Append("\"CloseChatAfter\":false,");
            j.Append("\"Counter\":1,");
            j.Append("\"CounterStep\":1,");
            j.Append("\"CycleDelayMs\":300,");
            j.Append("\"DarkTheme\":true,");
            j.Append("\"JitterMs\":0,");
            j.Append("\"LastProfile\":\"\",");
            j.Append("\"Macros\":[],");
            j.Append("\"ManualMode\":true,");
            j.Append("\"MaxTrade\":10,");
            j.Append("\"Message\":\"WTS e2e old run\",");
            j.Append("\"MessageTag\":\"$\",");
            j.Append("\"OnlyWhenFocused\":false,");
            j.Append("\"OpenChatDelay\":0,");
            j.Append("\"PreSendDelay\":0,");
            j.Append("\"Presets\":[],");
            j.Append("\"RotatePool\":false,");
            j.Append("\"StartKey\":119,");
            j.Append("\"Steps\":\"{cmd} {t} {lang}|300\\r\\n{tag}{msg}|300\",");
            j.Append("\"StopKey\":120,");
            j.Append("\"TradeStart\":1,");
            j.Append("\"UseClipboard\":true,");
            j.Append("\"WindowHeight\":0,");
            j.Append("\"WindowTitle\":\"Old of Exile\",");
            j.Append("\"WindowWidth\":0");
            j.Append("}");

            Directory.CreateDirectory(ProfileStore.Dir);
            File.WriteAllBytes(Path.Combine(ProfileStore.Dir, ProfileStore.Sanitise(name) + ".json"),
                new UTF8Encoding(false).GetBytes(j.ToString()));
        }
    }

    // ==================================================================== the two steps this area added
    //
    // Both run on the window's own thread and wait for it, with a limit, the
    // way E2EHarness.Press does. They reach the window through E2EHarness's own
    // public reflection helpers, so the harness itself is untouched.
    //
    //   set <path> = <value>    write one value into the window: a dotted path
    //                           from MainForm, the PROPERTY of that name when
    //                           there is a settable one (so the handler behind
    //                           it runs, which is what the owner's own gesture
    //                           does), else the field. The write is read back
    //                           and compared: a setter that quietly ignored the
    //                           value fails the step instead of passing it on.
    //   click <caption>         click the one button or switch the owner can
    //                           read as <caption> - shown and enabled, anywhere
    //                           in the window. Two of them, or none, fails and
    //                           says which captions are on screen.
    //                           NEVER point it at a control that opens a dialog
    //                           (Delete asks "Delete profile?"): this station
    //                           has no desktop to show one on and the window's
    //                           thread would sit in it.
    internal static class E2EUi
    {
        private const int UiLimitMs = 10000;
        private const int ShowAtMost = 12;

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;

        public static string Set(E2EHarness h, string path, string value)
        {
            string why = "";
            string refused = OnUi(h, delegate
            {
                object owner = Window(h);
                if (owner == null) { why = "the window is gone"; return; }
                string[] parts = (path ?? "").Split('.');
                for (int i = 0; i < parts.Length - 1; i++)
                {
                    owner = Read(owner, parts[i]);
                    if (owner == null) { why = "nothing at \"" + parts[i] + "\" in the path " + path; return; }
                }
                why = Write(owner, parts[parts.Length - 1], value);
            });
            return refused.Length > 0 ? refused : why;
        }

        public static string Click(E2EHarness h, string caption)
        {
            string why = "";
            string refused = OnUi(h, delegate
            {
                Control root = Window(h) as Control;
                if (root == null) { why = "the window is gone"; return; }
                List<Control> hits = new List<Control>();
                List<string> shown = new List<string>();
                Collect(root, caption, hits, shown);
                if (hits.Count == 0)
                {
                    why = "nothing the owner could press says \"" + caption + "\"; shown and enabled now: "
                        + (shown.Count == 0 ? "nothing" : string.Join(", ", shown.ToArray()));
                    return;
                }
                if (hits.Count > 1)
                {
                    why = hits.Count + " controls say \"" + caption + "\" at once: the step cannot tell them apart";
                    return;
                }
                E2EHarness.Call(hits[0], "OnClick", EventArgs.Empty);
            });
            return refused.Length > 0 ? refused : why;
        }

        // ---------------------------------------------------------------- the window

        private static object Window(E2EHarness h)
        {
            return E2EHarness.F(h, "form");
        }

        private static string OnUi(E2EHarness h, MethodInvoker work)
        {
            Form f = Window(h) as Form;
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
            Exception why = thrown is TargetInvocationException && thrown.InnerException != null
                ? thrown.InnerException : thrown;
            return why.GetType().Name + ": " + why.Message;
        }

        // ---------------------------------------------------------------- reading and writing

        private static object Read(object o, string name)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo fi = t.GetField(name, Any);
                if (fi != null) return fi.GetValue(o);
                PropertyInfo pi = t.GetProperty(name, Any);
                if (pi != null && pi.CanRead && pi.GetIndexParameters().Length == 0) return pi.GetValue(o, null);
            }
            return null;
        }

        private static string Write(object o, string name, string text)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                PropertyInfo pi = t.GetProperty(name, Any);
                if (pi != null && pi.CanWrite && pi.GetIndexParameters().Length == 0)
                    return Put(o, pi.PropertyType, text, delegate(object v) { pi.SetValue(o, v, null); }, name);
                FieldInfo fi = t.GetField(name, Any);
                if (fi != null)
                    return Put(o, fi.FieldType, text, delegate(object v) { fi.SetValue(o, v); }, name);
            }
            return "no settable property or field \"" + name + "\" on " + o.GetType().Name;
        }

        // Writes, then reads back: a setter that clamped the value or dropped it
        // (ShadSelect ignores an item that is not in its list) must not look
        // like a write that worked.
        private static string Put(object o, Type type, string text, Action<object> set, string name)
        {
            object want;
            string bad = Parse(type, text, out want);
            if (bad.Length > 0) return bad;
            set(want);
            object got = Read(o, name);
            if (!object.Equals(got, want))
                return "the window took \"" + name + "\" as "
                    + (got == null ? "null" : Convert.ToString(got, CultureInfo.InvariantCulture))
                    + ", not " + text + ": the setter refused or clamped it";
            return "";
        }

        private static string Parse(Type type, string text, out object value)
        {
            value = null;
            if (type == typeof(string)) { value = text; return ""; }
            if (type == typeof(bool))
            {
                bool b;
                if (!bool.TryParse(text, out b)) return "\"" + text + "\" is not True or False";
                value = b;
                return "";
            }
            if (type == typeof(int))
            {
                int n;
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                    return "\"" + text + "\" is not a whole number";
                value = n;
                return "";
            }
            if (type == typeof(double))
            {
                double d;
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                    return "\"" + text + "\" is not a number";
                value = d;
                return "";
            }
            if (type.IsEnum)
            {
                try { value = Enum.Parse(type, text); return ""; }
                catch (ArgumentException) { return "\"" + text + "\" is not one of " + type.Name; }
            }
            return "the step cannot write a " + type.Name;
        }

        // ---------------------------------------------------------------- finding a control by its caption

        // Only what the owner clicks by its caption: a button or a switch. A
        // label that happens to carry the same words is not one of them.
        private static void Collect(Control parent, string caption, List<Control> hits, List<string> shown)
        {
            foreach (Control c in parent.Controls)
            {
                bool clickable = c is ShadButton || c is ShadCheck;
                if (clickable && c.Visible && c.Enabled)
                {
                    string text = c.Text ?? "";
                    if (text == caption) hits.Add(c);
                    else if (text.Length > 0 && shown.Count < ShowAtMost) shown.Add("\"" + text + "\"");
                }
                Collect(c, caption, hits, shown);
            }
        }
    }
}
