// The overlay's wiring: the switch, the settings, the feed reaching the painter, the party strip,
// the shield and the window's styles. Subject: src\OverlayHost.cs.
//
// Somebody is playing on the machine these run on, so NO window is ever shown here: OverlayHost.Shower
// is swapped for one that only makes the handle. Nothing is typed, clicked or pressed; the only names
// and chat lines in this file are invented.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal static class OverlayHostTests
    {
        private const string Buyer = "Testy_Buyer";
        private const string Seller = "Testy_Seller";

        private static object F(object o, string name)
        {
            FieldInfo fi = o.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null) throw new Exception("no field " + name);
            return fi.GetValue(o);
        }

        private static void SetF(object o, string name, object value)
        {
            FieldInfo fi = o.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null) throw new Exception("no field " + name);
            fi.SetValue(o, value);
        }

        private static object Call(object o, string name, params object[] args)
        {
            foreach (MethodInfo cand in o.GetType().GetMethods(BindingFlags.Instance
                | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                if (cand.Name == name && cand.GetParameters().Length == args.Length)
                    return cand.Invoke(o, args);
            throw new Exception("no method " + name + "/" + args.Length);
        }

        // A handle, no window: everything the host does needs one, and nothing here needs a desktop.
        private static void HandleOnly(Form w)
        {
            IntPtr unused = w.Handle;
            GC.KeepAlive(unused);
        }

        private static void Run(string suite, Action test)
        {
            TestKit.Suite(suite);
            Action<Form> was = OverlayHost.Shower;
            OverlayHost.Shower = HandleOnly;
            try { test(); }
            catch (Exception ex)
            {
                TestKit.Check(false, "the test ran to its end",
                    ex.GetType().Name + ": " + ex.Message);
            }
            finally { OverlayHost.Shower = was; }
        }

        public static int RunAll()
        {
            Run("Overlay: nothing exists until he asks", NothingUntilHeAsks);
            Run("Overlay: the switch opens and closes the window", TheSwitchOpensAndCloses);
            Run("Overlay: the settings round-trip", TheSettingsRoundTrip);
            Run("Overlay: the feed reaches the painter", TheFeedReachesThePainter);
            Run("Overlay: the question line's buttons", TheQuestionLineHasButtons);
            Run("Overlay: the party strip", ThePartyStrip);
            Run("Overlay: the shield knows the window", TheShieldKnowsTheWindow);
            Run("Overlay: the window's styles and place", TheWindowStylesAndPlace);
            return TestKit.Fails;
        }

        // ------------------------------------------------------------------ the switch

        private static void NothingUntilHeAsks()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                TestKit.Eq(f.OverlayOn, false, "a fresh form has the overlay off");
                TestKit.Eq(F(f, "overlay"), null, "and no host is made");
                TestKit.Eq(F(f, "overlayShield"), null, "and no shield is made");
                TestKit.Eq(f.FeedWanted, false, "and nobody wants the log read");
                TestKit.Eq(f.OverlayBounds, OverlayChatWindow.Default(),
                    "it would open over the game's chat box");
            }
            finally { f.Dispose(); }
        }

        private static void TheSwitchOpensAndCloses()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                // A calibrated party panel, so the ban below has something to ban.
                PanelShape shape = new PanelShape();
                shape.Y0 = 120; shape.Pitch = 40; shape.X0 = 10; shape.X1 = 260; shape.Edge = 3;
                Call(f, "SetPanel", shape);

                f.SetOverlayOn(true);
                OverlayHost host = (OverlayHost)F(f, "overlay");
                TestKit.Ok(host != null && host.Open, "switching it on makes the one window");
                TestKit.Ok(f.FeedWanted, "and asks for the log to be read");
                OverlayChatWindow w = host.Window;
                TestKit.Ok(w != null && !w.IsDisposed, "the window is alive");

                f.SetOverlayOn(true);
                TestKit.Ok(ReferenceEquals(host.Window, w), "switching it on twice makes no second window");

                // It may not be put over what the program reads off the screen.
                TestKit.Ok(w.Allowed != null, "the window knows which places are banned");
                TestKit.Eq(w.Allowed(new Rectangle(0, 560, 702, 270)), true,
                    "over the game's chat box is allowed");
                TestKit.Eq(w.Allowed(new Rectangle(0, 100, 702, 270)), false,
                    "over the party rows is not");

                f.SetOverlayOn(false);
                TestKit.Ok(!host.Open, "switching it off takes the window down");
                TestKit.Ok(w.IsDisposed, "and disposes it");
                TestKit.Eq(f.FeedWanted, false, "and withdraws the request for the log");
                TestKit.Eq(F(f, "overlayShield"), null, "and lets the shield's hooks go");

                // Closing the form must not leave a window over his game.
                f.SetOverlayOn(true);
                OverlayChatWindow again = ((OverlayHost)F(f, "overlay")).Window;
                Call(f, "CloseOverlay");
                TestKit.Ok(again.IsDisposed, "closing the program takes the overlay with it");
            }
            finally { f.Dispose(); }
        }

        // ------------------------------------------------------------------ the settings

        private static void TheSettingsRoundTrip()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Rectangle moved = new Rectangle(40, 500, 800, 300);
                SetF(f, "overlayOn", true);
                SetF(f, "overlayBounds", moved);

                Settings snap = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(snap.OverlayOn, true, "CaptureSettings keeps OverlayOn");
                TestKit.Eq(snap.OverlayX, 40, "CaptureSettings keeps where he put it (x)");
                TestKit.Eq(snap.OverlayY, 500, "CaptureSettings keeps where he put it (y)");
                TestKit.Eq(snap.OverlayW, 800, "CaptureSettings keeps how wide he made it");
                TestKit.Eq(snap.OverlayH, 300, "CaptureSettings keeps how tall he made it");

                // The other half of a theme switch or a profile load.
                SetF(f, "overlayOn", false);
                SetF(f, "overlayBounds", OverlayChatWindow.Default());
                Call(f, "BuildUi", snap);
                TestKit.Eq(F(f, "overlayOn"), true, "BuildUi restores the switch");
                TestKit.Eq(F(f, "overlayBounds"), moved, "BuildUi restores the place");
                ShadCheck box = (ShadCheck)F(f, "chkOverlay");
                TestKit.Ok(box != null && box.Checked, "and the check box shows it");
                TestKit.Eq(F(f, "overlay"), null, "a profile load does not conjure the window up");

                // An old profile: every field deserialises to zero, and zero must mean off, at the
                // measured default place.
                Settings old = new Settings();
                old.OverlayOn = false;
                old.OverlayX = 0; old.OverlayY = 0; old.OverlayW = 0; old.OverlayH = 0;
                old.NormaliseInvite();
                TestKit.Eq(old.OverlayOn, false, "an old profile has the overlay off");
                TestKit.Eq(new Rectangle(old.OverlayX, old.OverlayY, old.OverlayW, old.OverlayH),
                    OverlayChatWindow.Default(), "and the default place over the game's chat box");
            }
            finally { f.Dispose(); }
        }

        // ------------------------------------------------------------------ the feed

        private static OverlayHost Host(ChatFeed feed, OverlayShield shield, out OverlayState state)
        {
            OverlayState s = new OverlayState();
            s.Checks = StripChecks.Default;
            s.Filter = FeedFilter.AllOn();
            s.MyName = Seller;
            state = s;
            OverlayState copy = s;
            return new OverlayHost(feed, shield, delegate() { return copy; }, null);
        }

        private static List<string> TextLines(OverlayChatWindow w)
        {
            var all = new List<string>();
            for (int i = 0; i < w.LineCount; i++)
            {
                OverlayLine l = w.LineAt(i);
                all.Add(l.Kind + ": " + l.Text);
            }
            return all;
        }

        private static void TheFeedReachesThePainter()
        {
            ChatFeed feed = new ChatFeed(50, null);
            OverlayState state;
            OverlayHost host = Host(feed, null, out state);
            try
            {
                DateTime t = new DateTime(2026, 12, 23, 21, 4, 0);
                feed.Add(t, FeedChannel.Trade, "Someone_Else", "", "wts a map", false);
                host.Show(OverlayChatWindow.Default());
                OverlayChatWindow w = host.Window;
                TestKit.Ok(w.LineCount >= 1, "what the feed already held is on screen when it opens");

                FeedLine dm = feed.Add(t.AddSeconds(5), FeedChannel.WhisperIn, Buyer, "", "beru", true);
                TestKit.Ok(TextLines(w).Contains("Message: @From " + Buyer + ": beru"),
                    "a new whisper arrives as its own line");

                feed.Decide(dm.Id, ChatLabel.Buy, "", true, false, "invite 3/5", 0);
                List<string> lines = TextLines(w);
                TestKit.Ok(lines.Contains("Verdict: BUY gw приглашён 3/5"),
                    "and the verdict follows it as a grey line of its own");
                TestKit.Ok(!lines.Contains("Question: BUY gw приглашён 3/5"),
                    "an answered dm gets no buttons");

                // The filter decides what is shown, and nothing else.
                TestKit.Eq(OverlayModel.Shows(FeedFilter.AllOff(), dm, Seller), false,
                    "with every box clear nothing is shown");
            }
            finally { host.Dispose(); }
        }

        private static void TheQuestionLineHasButtons()
        {
            ChatFeed feed = new ChatFeed(50, null);
            OverlayState state;
            OverlayHost host = Host(feed, null, out state);
            try
            {
                host.Show(OverlayChatWindow.Default());
                FeedLine dm = feed.Add(new DateTime(2026, 12, 23, 21, 10, 0), FeedChannel.WhisperIn,
                                       Buyer, "", "a question nobody could answer", true);
                feed.Decide(dm.Id, ChatLabel.Question, "price", true, false, "needs answer", 0);

                List<string> lines = TextLines(host.Window);
                TestKit.Ok(lines.Contains("Question: QUESTION:PRICE gw нужен ответ"),
                    "a question he must answer is drawn as a question line");
                TestKit.Ok(lines.Contains("Verdict: " + OverlayChatWindow.ButtonsNote),
                    "with the line that says the buttons are not wired yet");
                TestKit.Eq(OverlayChatWindow.Buttons.Length, 4,
                    "four buttons: Reply, Invite, Reply and invite, Skip");
                TestKit.Eq(OverlayChatWindow.Buttons[0], "Reply", "his own Reply comes first");
                TestKit.Eq(OverlayChatWindow.Buttons[3], "Skip", "and Skip closes the question");
                TestKit.Ok(OverlayChatWindow.ButtonsW() > 0, "they take room on the line");
            }
            finally { host.Dispose(); }
        }

        // ------------------------------------------------------------------ the strip

        private static string StripText(StripFacts f, StripChecks c)
        {
            var parts = new List<string>();
            foreach (StripItem item in OverlayModel.Items(f, c)) parts.Add(item.Text);
            return string.Join(" | ", parts.ToArray());
        }

        private static void ThePartyStrip()
        {
            ChatFeed feed = new ChatFeed(10, null);
            OverlayState state;
            OverlayHost host = Host(feed, null, out state);
            try
            {
                host.Show(OverlayChatWindow.Default());
                OverlayChatWindow w = host.Window;
                TestKit.Ok(w.LineCount >= 1 && w.LineAt(0).Kind == OverlayLineKind.Strip,
                    "the strip is the first line of the window, above everything else");
                TestKit.Ok(w.LineAt(0).Items != null && w.LineAt(0).Items.Count == 2,
                    "by default it carries the party and the clock, and nothing else");

                StripFacts f = new StripFacts();
                f.Slots = 5;
                f.OnScreen = 3;
                f.RoundRunning = true;
                f.RoundElapsed = TimeSpan.FromSeconds(252);
                TestKit.Eq(StripText(f, StripChecks.Default), "пати 3/5 | идёт 4:12",
                    "a round in progress reads as the rail reads it");

                f.Filled = true;
                f.FilledIn = TimeSpan.FromSeconds(252);
                TestKit.Eq(StripText(f, StripChecks.Default), "пати 3/5 | пати за 4:12",
                    "a filled party wins over a clock still running");

                f.RoundRunning = false;
                f.Filled = false;
                TestKit.Eq(StripText(f, StripChecks.Default), "пати 3/5 | остановлен",
                    "and a stopped round says so");

                f.Questions = 2;
                TestKit.Eq(StripText(f, StripChecks.Default.WithToAnswer(true)),
                    "пати 3/5 | остановлен | вопросы 2", "an open question joins the strip");
                // SpamState's zero is Sending, so the form always says which one it means
                // (ReadOverlay does); a strip built from a bare StripFacts would claim it is running.
                f.Spam = SpamState.Idle;
                TestKit.Eq(StripText(f, StripChecks.Default.WithSpam(true).WithGateway(true)),
                    "пати 3/5 | остановлен | Ожидание | шлюз отвечает",
                    "so do the sender's state and the gateway's");

                // The colour law: Await only while somebody really waits, and only the painter
                // chooses a colour - the model names a role.
                TestKit.Eq(OverlayChatWindow.ColourOf(RunRole.Await), Theme.P.Await,
                    "the strip paints Await in the Await token");
                TestKit.Eq(OverlayChatWindow.ColourOf(RunRole.Ledger), Theme.P.Ledger,
                    "and digits in Ledger");
            }
            finally { host.Dispose(); }
        }

        // ------------------------------------------------------------------ the shield

        private static int Registered(OverlayShield shield)
        {
            Array windows = (Array)F(shield, "windows");
            return windows == null ? 0 : windows.Length;
        }

        private static void TheShieldKnowsTheWindow()
        {
            OverlayShield shield = new OverlayShield(OverlayShield.Ops.Real(), null);
            ChatFeed feed = new ChatFeed(10, null);
            OverlayState state;
            OverlayHost host = Host(feed, shield, out state);
            try
            {
                TestKit.Eq(Registered(shield), 0, "the shield knows no window before the overlay opens");
                host.Show(OverlayChatWindow.Default());
                TestKit.Eq(Registered(shield), 1,
                    "an open overlay is registered, so it stays out of the program's own grabs");
                host.Hide();
                TestKit.Eq(Registered(shield), 0, "and is taken off the register when it closes");
            }
            finally { host.Dispose(); }
        }

        // ------------------------------------------------------------------ the window itself

        private static void TheWindowStylesAndPlace()
        {
            OverlayChatWindow w = new OverlayChatWindow();
            try
            {
                TestKit.Eq(w.Bounds, new Rectangle(0, 560, 702, 270),
                    "it opens over the whole chat box, measured off his frames");
                TestKit.Eq(w.FormBorderStyle, FormBorderStyle.None, "no border of the system's");
                TestKit.Eq(w.ShowInTaskbar, false, "and nothing in the taskbar");

                PropertyInfo cp = typeof(Form).GetProperty("CreateParams",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                int ex = ((CreateParams)cp.GetValue(w, null)).ExStyle;
                TestKit.Ok((ex & OverlayForm.WS_EX_NOACTIVATE) != 0,
                    "it never takes the game's focus (WS_EX_NOACTIVATE)");
                TestKit.Ok((ex & OverlayForm.WS_EX_TOPMOST) != 0, "it stays over the game");
                TestKit.Ok((ex & OverlayForm.WS_EX_TOOLWINDOW) != 0, "and out of alt-tab");

                PropertyInfo no = typeof(Form).GetProperty("ShowWithoutActivation",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                TestKit.Eq(no.GetValue(w, null), true, "showing it activates nothing");
                TestKit.Ok(w.Text.IndexOf("Exile", StringComparison.OrdinalIgnoreCase) < 0,
                    "its title is not the game's, or the program would type into itself");

                // The edges resize, a control is clicked, the body drags.
                TestKit.Eq(OverlayForm.HitZone(new Size(700, 270), new Point(2, 2),
                    OverlayForm.Grip, null), OverlayForm.HTTOPLEFT, "the corner resizes");
                TestKit.Eq(OverlayForm.HitZone(new Size(700, 270), new Point(300, 100),
                    OverlayForm.Grip, null), OverlayForm.HTCAPTION, "the body drags");

                // The scrollbar column is reserved for ever (text must not jump) but is only drawn
                // while the cursor is on it.
                w.ClientSize = new Size(702, 270);
                TestKit.Ok(w.BarRect().Width == OverlayChatWindow.BarW
                    && w.BarRect().Right == w.ClientSize.Width, "the scrollbar keeps its column");
                TestKit.Eq(w.BarHot, false, "and is dark until the cursor is on it");
                w.SetBarHot(true);
                TestKit.Eq(w.BarHot, true, "the cursor on it lights it up");

                // Scrolling: the newest line is followed until he scrolls up to read.
                var rows = new List<RowView>();
                for (int i = 0; i < 80; i++)
                    rows.Add(MadeRow("line number " + i));
                w.SetRows(rows);
                TestKit.Ok(w.MaxScroll > 0, "eighty lines are more than the window holds");
                TestKit.Eq(w.ScrollOffset, w.MaxScroll, "and it shows the newest of them");
                w.SetScroll(0);
                TestKit.Eq(w.ScrollOffset, 0, "scrolling up stays where he put it");
                w.SetRows(rows);
                TestKit.Eq(w.ScrollOffset, 0, "a new line does not drag the view back down");

                // A long line wraps; nothing is cut, because there is nowhere else to read it.
                List<string> wrapped = OverlayChatWindow.Wrap(
                    "one two three four five six seven eight nine ten", 60, Theme.FontBody);
                TestKit.Ok(wrapped.Count > 1, "a long line wraps instead of being cut");
                string joined = string.Join(" ", wrapped.ToArray());
                TestKit.Eq(joined, "one two three four five six seven eight nine ten",
                    "and every word survives the wrap");
            }
            finally { w.Dispose(); }
        }

        private static RowView MadeRow(string text)
        {
            ChatFeed feed = new ChatFeed(1, null);
            FeedLine line = feed.Add(DateTime.Now, FeedChannel.Trade, Buyer, "", text, false);
            return RowView.Of(line);
        }
    }
}
