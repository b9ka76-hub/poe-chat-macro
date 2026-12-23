// End-to-end rounds for the WIDGETS page and the FEED FILTERS: the real window, the real overlay
// window behind it (handle only - OverlayHost.Shower is swapped, so nothing appears on a desktop),
// and what the feed really DRAWS.
//
// Subject: src\Page.Widgets.cs (the four tick boxes, the two bulk buttons, the channel, the glass and
// the scale), src\FeedFilter.cs (the one decision point), src\OverlayHost.cs (ReadOverlay and Reload),
// and the profile fields in src\Program.cs.
//
// The contract is his own: handoff\OVERLAY-BRIEF.md section 1 point 2 and point 6.
//   (а) мои сообщения в любом канале          -> "My own lines, any channel"
//   (б) мои личные - исходящий @To            -> "My whispers out (@To)"
//   (в) личные мне - входящий @From           -> "Whispers to me (@From)"
//   (г) остальные строки выбранного канала    -> "Everybody else in the channel below" + the channel
// and the iron rule: the filter changes what is DRAWN and NOTHING else - an unticked line is still
// parsed, still classified, still journalled.
//
// Every name and chat line here is invented. Nothing reaches a network, a keyboard or a screen: the
// sender writes into the harness' sink, the overlay window is never shown, and the profiles this file
// writes live in the quiet runner's own TEMP (the same guard E2ESettingsScenarios uses).
//
// Each step was first run with its "red:" line - a deliberately wrong expectation - and went red;
// PCM_E2E_RED=1 runs those lines again.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal static class E2EWidgetScenarios
    {
        private const string Prefix = "e2ew-";
        private const string Saved = "e2ew-saved";
        private const string Plain = "e2ew-plain";
        private const string Legacy = "e2ew-legacy";

        // His own character in these rounds, and the strangers around him.
        private const string Me = "E2EMine";

        public static void RunAll()
        {
            TestKit.Suite("E2E widgets: the four tick boxes and what the overlay draws");
            if (Environment.UserInteractive)
            {
                TestKit.Skip("every widgets scenario", "this process is on an interactive window station ("
                    + E2EHarness.StationName() + "): an overlay window and a profile file would land on the "
                    + "owner's own desktop - run the suites through tools\\quiet\\quiet.ps1");
                return;
            }
            if (!UnderOwnTemp(ProfileStore.Dir))
            {
                TestKit.Skip("every widgets scenario", "this exe is not running from the quiet runner's private "
                    + "TEMP, so ProfileStore.Dir is some real install's profiles folder: these scenarios write "
                    + "profile files and will not touch it");
                return;
            }

            ClearLiveSettings();
            // No window on anybody's screen: the handle is all the host needs.
            Action<Form> was = OverlayHost.Shower;
            OverlayHost.Shower = HandleOnly;
            try
            {
                foreach (E2EScenario sc in Scenarios()) E2EScript.Run(sc, Bugs);
            }
            finally
            {
                OverlayHost.Shower = was;
                ClearProfiles();
                ClearLiveSettings();
            }
        }

        private static void HandleOnly(Form w)
        {
            IntPtr unused = w.Handle;
            GC.KeepAlive(unused);
        }

        // Empty: everything these scenarios found is FIXED in the same commit.
        private static readonly Dictionary<string, string> Bugs = new Dictionary<string, string>();

        private static E2EScenario[] Scenarios()
        {
            return new E2EScenario[]
            {
                new E2EScenario("W1. each tick box hides exactly its own category and nothing else",
                                NoFixtures, false, Categories),
                new E2EScenario("W2. all on / all off, and the channel that says what \"everybody else\" means",
                                NoFixtures, false, BulkAndChannel),
                new E2EScenario("W3. an unticked line is still classified, journalled and counted - only not drawn",
                                NoFixtures, false, IronRule),
                new E2EScenario("W4. the filter, the glass and the scale survive Save as and a load back",
                                PlainFixture, false, RoundTrip),
                new E2EScenario("W5. a profile older than the Widgets page: every box on, the window solid and normal",
                                LegacyFixture, false, OldProfile)
            };
        }

        // ------------------------------------------------------------------ fixtures

        private static void NoFixtures(Settings s)
        {
            ClearProfiles();
            s.CharacterName = Me;
        }

        // W4: a second profile to wreck the live state with between the save and the load back.
        private static void PlainFixture(Settings s)
        {
            ClearProfiles();
            Settings p = E2EHarness.BaseSettings(s.GameLogPath);
            p.CharacterName = "E2EPlain";
            p.NormalisePool();
            ProfileStore.Save(Plain, p);
            s.CharacterName = Me;
        }

        private static void LegacyFixture(Settings s)
        {
            ClearProfiles();
            WriteLegacyProfile(Legacy);
            s.CharacterName = Me;
        }

        // ------------------------------------------------------------------ W1

        // The five lines are one of each category plus the channel that is NOT selected, so every
        // step below can tell "hidden because of this box" from "hidden because of the channel".
        private static readonly string[] Categories =
        {
            "field     characterName = E2EMine",
            "set       shellTabs.SelectedIndex = 3",
            "click     Show the overlay over the game chat",
            "field     overlayOn = True",
            "field     overlay.Open = True",
            // The switch lives in "Оверлей"; the four boxes live in "Лента". Open that section the way
            // he would - the same step the Settings scenarios use on settingsNav - or the clicks below
            // land on a panel that is not shown and find nothing.
            "set       widgetsNav.SelectedIndex = 1",
            "",
            "log       @From Buyer1: wts your mirror?",
            "log       @To Seller1: 1 div and it is yours",
            "log       $Trader1: WTS a shiny invented thing",
            "log       #Shouter1: hello to nobody in particular",
            "log       $E2EMine: WTS my own invented advert",
            "quiet                                      for 800",
            "",
            "// everything on, Trade for (г): four of the five are drawn, the global one is not",
            "red:      overlay hides Buyer1",
            "overlay   shows Buyer1",
            "overlay   shows Seller1",
            "overlay   shows Trader1",
            "overlay   shows E2EMine",
            "overlay   hides Shouter1",
            "",
            "// (а) off: only my own channel line goes",
            "click     My own lines, any channel",
            "field     chkFeedMine.Checked = False",
            "overlay   hides E2EMine",
            "overlay   shows Buyer1",
            "overlay   shows Seller1",
            "overlay   shows Trader1",
            "click     My own lines, any channel",
            "overlay   shows E2EMine",
            "",
            "// (б) off: only the outgoing whisper goes",
            "click     My whispers out (@To)",
            "field     chkFeedOut.Checked = False",
            "overlay   hides Seller1",
            "overlay   shows Buyer1",
            "overlay   shows E2EMine",
            "overlay   shows Trader1",
            "click     My whispers out (@To)",
            "overlay   shows Seller1",
            "",
            "// (в) off: only the whisper TO me goes",
            "click     Whispers to me (@From)",
            "field     chkFeedIn.Checked = False",
            "overlay   hides Buyer1",
            "overlay   shows Seller1",
            "overlay   shows E2EMine",
            "overlay   shows Trader1",
            "click     Whispers to me (@From)",
            "overlay   shows Buyer1",
            "",
            "// (г) off: only the stranger in the chosen channel goes",
            "click     Everybody else in the channel below",
            "field     chkFeedOthers.Checked = False",
            "overlay   hides Trader1",
            "overlay   shows Buyer1",
            "overlay   shows Seller1",
            "overlay   shows E2EMine",
            "click     Everybody else in the channel below",
            "overlay   shows Trader1",
            "",
            "// none of this typed a line or started a round",
            "quiet                                      for 300",
            "count     * = 0"
        };

        // ------------------------------------------------------------------ W2

        private static readonly string[] BulkAndChannel =
        {
            "set       shellTabs.SelectedIndex = 3",
            "click     Show the overlay over the game chat",
            // "All off" / "All on" and the channel are in "Лента", not on the section the page opens on.
            "set       widgetsNav.SelectedIndex = 1",
            "log       @From Buyer1: wts your mirror?",
            "log       @To Seller1: 1 div and it is yours",
            "log       $Trader1: WTS a shiny invented thing",
            "log       #Shouter1: hello to nobody in particular",
            "log       $E2EMine: WTS my own invented advert",
            "quiet                                      for 800",
            "",
            "// all off: the feed is empty, and every box says so",
            "click     All off",
            "field     chkFeedMine.Checked = False",
            "field     chkFeedOut.Checked = False",
            "field     chkFeedIn.Checked = False",
            "field     chkFeedOthers.Checked = False",
            "red:      overlay shows Buyer1",
            "overlay   hides Buyer1",
            "overlay   hides Seller1",
            "overlay   hides Trader1",
            "overlay   hides E2EMine",
            "overlay   hides Shouter1",
            "",
            "// all on: everything but the channel nobody chose",
            "click     All on",
            "field     chkFeedMine.Checked = True",
            "field     chkFeedOthers.Checked = True",
            "overlay   shows Buyer1",
            "overlay   shows Trader1",
            "overlay   hides Shouter1",
            "",
            "// the channel is what (г) MEANS: global in, trade out, and my own lines untouched",
            "set       selFeedChannel.SelectedItem = Global",
            "overlay   shows Shouter1",
            "overlay   hides Trader1",
            "overlay   shows Buyer1",
            "overlay   shows E2EMine",
            "set       selFeedChannel.SelectedItem = Trade",
            "overlay   shows Trader1",
            "overlay   hides Shouter1",
            "quiet                                      for 300",
            "count     * = 0"
        };

        // ------------------------------------------------------------------ W3

        // The iron rule. The box he unticks is the one the line falls under, so the line is NOT drawn -
        // and everything the program does with it happens exactly as before.
        private static readonly string[] IronRule =
        {
            "set       shellTabs.SelectedIndex = 3",
            "click     Show the overlay over the game chat",
            // the box he unticks is in "Лента"
            "set       widgetsNav.SelectedIndex = 1",
            "click     Whispers to me (@From)",
            "field     chkFeedIn.Checked = False",
            "mark",
            "log       @From Buyer7: wts a shiny invented thing",
            "quiet                                      for 1200",
            "// not drawn ...",
            "red:      overlay shows Buyer7",
            "overlay   hides Buyer7",
            "// ... and still read, still journalled, still decided",
            "journal   CHAT Buyer7: wts a shiny invented thing   within 4000",
            "journal   DECIDE verdict=                           within 6000",
            "// and still in the feed the overlay reads from, with its verdict on it",
            "overlay   feed Buyer7",
            "// ticking the box back shows the very same line, verdict and all",
            "click     Whispers to me (@From)",
            "overlay   shows Buyer7"
        };

        // ------------------------------------------------------------------ W4

        private static readonly string[] RoundTrip =
        {
            "set       shellTabs.SelectedIndex = 3",
            // the filter and the channel are in "Лента", the glass and the text size in "Окно"
            "set       widgetsNav.SelectedIndex = 1",
            "click     My own lines, any channel",
            "click     Whispers to me (@From)",
            "set       selFeedChannel.SelectedItem = Global",
            "set       widgetsNav.SelectedIndex = 2",
            "set       numGlass.Value = 60",
            // The free percent is gone (O7): three named steps. Large is the third one, 117 %.
            "set       segFeedSize.SelectedIndex = 2",
            "field     overlayGlass = 60",
            "field     overlayScale = 117",
            "",
            "set       shellTabs.SelectedIndex = 2",
            "set       settingsNav.SelectedIndex = 0",
            "set       inpProfileName.Text = e2ew-saved",
            "click     Save as",
            "field     currentProfile = e2ew-saved",
            "",
            "// WRECK IT: another profile, whose new fields are all at their defaults",
            "set       selProfile.SelectedItem = e2ew-plain",
            "field     currentProfile = e2ew-plain",
            "field     characterName = E2EPlain",
            "field     chkFeedMine.Checked = True",
            "field     chkFeedIn.Checked = True",
            "field     overlayGlass = 100",
            "field     overlayScale = 100",
            "",
            "// and back: every one of the seven new fields has to come home",
            "set       selProfile.SelectedItem = e2ew-saved",
            "field     currentProfile = e2ew-saved",
            "red:      field chkFeedMine.Checked = True",
            "field     chkFeedMine.Checked = False",
            "field     chkFeedIn.Checked = False",
            "field     chkFeedOut.Checked = True",
            "field     chkFeedOthers.Checked = True",
            "field     selFeedChannel.SelectedItem = Global",
            "field     overlayGlass = 60",
            "field     overlayScale = 117",
            "field     numGlass.Value = 60",
            "field     segFeedSize.SelectedIndex = 2",
            "",
            "// the window itself is told, the moment it opens - not only when he turns a spinner.",
            "// (a profile load rebuilt the pages, so the tab is back on Session: open Widgets again,",
            "//  exactly as he would, before a caption on it can be pressed)",
            "set       shellTabs.SelectedIndex = 3",
            "click     Show the overlay over the game chat",
            "field     overlay.Window.Glass = 60",
            "field     overlay.Window.ContentScale = 117",
            "quiet                                      for 300",
            "count     * = 0"
        };

        // ------------------------------------------------------------------ W5

        // A profile file written before the Widgets page existed: none of its seven keys is in the
        // JSON at all. The old file's own values are the positive control that it really was read.
        private static readonly string[] OldProfile =
        {
            "set       selProfile.SelectedItem = e2ew-legacy",
            "field     currentProfile = e2ew-legacy",
            "red:      field wantedTitle = Path of Exile",
            "field     wantedTitle = Old of Exile",
            "",
            "// every box ON: an old profile looks exactly as the overlay has always looked",
            "set       shellTabs.SelectedIndex = 3",
            "field     chkFeedMine.Checked = True",
            "field     chkFeedOut.Checked = True",
            "field     chkFeedIn.Checked = True",
            "field     chkFeedOthers.Checked = True",
            "field     selFeedChannel.SelectedItem = Trade",
            "// ... and the two percents come up at their documented defaults, not at zero",
            "field     overlayGlass = 100",
            "field     overlayScale = 100",
            "field     numGlass.Value = 100",
            // The scale box is three named steps now, not a percent: an old profile has to come up on the
            // NORMAL step (Medium = 100 %), which is the same thing the old "numScale.Value = 100" asserted.
            "field     segFeedSize.SelectedIndex = 1"
        };

        // ------------------------------------------------------------------ this area's own step
        //
        //   overlay shows <text>    the painted feed of the overlay window carries that text
        //   overlay hides <text>    it does not
        //   overlay feed <name>     the FEED behind the window still holds a line from that name,
        //                           whatever the filter says - the iron rule's other half
        //
        // "shows" and "hides" read the window's own painted lines (OverlayChatWindow.lines, what
        // Relayout built), never the filter: a step that asked FeedFilter.Show would be testing a
        // copy of the thing under test.
        public static string Step(E2EHarness h, string arg)
        {
            string what = (arg ?? "").Trim();
            int sp = what.IndexOf(' ');
            if (sp < 0) return "\"overlay\" wants \"shows|hides|feed <text>\"";
            string verb = what.Substring(0, sp);
            string needle = what.Substring(sp + 1).Trim();
            if (needle.Length == 0) return "\"overlay " + verb + "\" wants some text to look for";

            string painted = "";
            string why = OnUi(h, delegate(MainForm f)
            {
                painted = verb == "feed" ? FeedText(f) : PaintedText(f);
            });
            if (why.Length > 0) return why;
            if (painted == null) return "the overlay is not open";

            bool there = painted.IndexOf(needle, StringComparison.Ordinal) >= 0;
            switch (verb)
            {
                case "shows":
                case "feed":
                    return there ? "" : "no \"" + needle + "\" in " + Cut(painted);
                case "hides":
                    return there ? "\"" + needle + "\" is still drawn: " + Cut(painted) : "";
                default:
                    return "no \"overlay " + verb + "\" step";
            }
        }

        private static string Cut(string s)
        {
            if (s.Length <= 400) return s.Length == 0 ? "an empty feed" : s;
            return s.Substring(0, 400) + " ...";
        }

        // Every line the window would paint in its feed, as one string.
        private static string PaintedText(MainForm f)
        {
            object window = Window(f);
            if (window == null) return null;
            IEnumerable lines = Read(window, "lines") as IEnumerable;
            if (lines == null) return null;
            StringBuilder sb = new StringBuilder();
            foreach (object line in lines)
            {
                object text = Read(line, "Text");
                sb.Append(text == null ? "" : text.ToString()).Append(" | ");
            }
            return sb.ToString();
        }

        // What the FEED holds, filter or no filter: name and text of every line in the ring.
        private static string FeedText(MainForm f)
        {
            object feed = Read(f, "feed");
            if (feed == null) return null;
            Array snapshot = Call(feed, "Snapshot") as Array;
            if (snapshot == null) return null;
            StringBuilder sb = new StringBuilder();
            foreach (object line in snapshot)
                sb.Append(Read(line, "Name")).Append(": ").Append(Read(line, "Text")).Append(" | ");
            return sb.ToString();
        }

        private static object Window(MainForm f)
        {
            object host = Read(f, "overlay");
            return host == null ? null : Read(host, "window");
        }

        // ------------------------------------------------------------------ plumbing

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.NonPublic | BindingFlags.Public;

        private static object Read(object o, string name)
        {
            if (o == null) return null;
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo fi = t.GetField(name, Any);
                if (fi != null) return fi.GetValue(o);
                PropertyInfo pi = t.GetProperty(name, Any);
                if (pi != null && pi.CanRead && pi.GetIndexParameters().Length == 0) return pi.GetValue(o, null);
            }
            return null;
        }

        private static object Call(object o, string name)
        {
            MethodInfo m = o.GetType().GetMethod(name, Any, null, Type.EmptyTypes, null);
            return m == null ? null : m.Invoke(o, null);
        }

        private const int UiLimitMs = 10000;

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
            Exception real = thrown is TargetInvocationException && thrown.InnerException != null
                           ? thrown.InnerException : thrown;
            return real.GetType().Name + ": " + real.Message;
        }

        // ------------------------------------------------------------------ the files, and only ours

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

        // A profile from before the Widgets page: not one of its seven keys is in the file. Written by
        // hand for that reason - a Settings serialised today carries every key, which is the opposite
        // of what W5 is about. Member order is the serializer's (alphabetical).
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
            j.Append("\"Steps\":\"{cmd} {t} {lang}|300\\r\\n{tag}{msg}|300\",");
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
}
