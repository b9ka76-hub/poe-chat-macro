using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // The overlay window and its shield, with a single exception without a
    // real window: no Show, no handle, no screen, no mouse. The exception is
    // ShowingItLeavesTheGameActive, which shows real windows, because who is
    // active after a Show is WinForms' answer as much as our flags' - like the
    // macro suite, it must only ever run through tools\quiet. The form is
    // poked through a test subclass that hands it messages directly; the
    // shield runs on fake window operations and a fake clock, so "wait until
    // hidden" and "quiet for 300 ms" are counted, not slept.
    internal static class OverlayWindowTests
    {
        public static void RunAll()
        {
            TestKit.Suite("Overlay window: never the game, never the focus");
            TheWindowNeverStealsTheGame();
            ShowingItLeavesTheGameActive();
            TheTitleIsNeverTheGame();
            ADoubleClickOnTheBodyIsSwallowed();

            TestKit.Suite("Overlay window: where the mouse lands");
            HitZoneTable();
            HitTestGoesThroughHitZone();

            TestKit.Suite("Overlay window: banned places");
            ABannedDragSnapsBack();
            AnAllowedDragStaysWhereItWasLeft();
            PartyRowsAgainstTheDefaultWindow();
            NoticeStackIsWhatPromoteReads();
            AllowedTable();

            TestKit.Suite("Overlay shield: grabs and clicks");
            AMissIsFree();
            AHitHidesWaitsThenFlushes();
            AWindowThatWontHideIsWaitedForBoundedly();
            ShowOnlyAfterQuiet();
            TwoThreadsAtOnce();
            AHitWhileOurShowIsInFlightStillHides();
            AWaitingGrabDoesNotLockOutTheWindowThread();
            AStrayAfterFromAnotherShieldIsIgnored();
            ThrowingOpsStayInside();
            ClicksAlwaysHideGrabsOnlyWhenAsked();
            AnUnregisteredWindowIsNotShownBack();
            TheJournalIsTerse();

            TestKit.Suite("Overlay shield: proved out of the picture");
            AGrabLeavesAProvedWindowAlone();
            AnUnprovenWindowIsStillHiddenForEveryGrab();
            AClickHidesBothKinds();
            TheCountIsRightWithBothKindsFromTwoThreads();
            TheVerdictSurvivesAMove();

            TestKit.Suite("Overlay shield: the capture probe");
            TheProbeBelievesAMeasuredDisappearance();
            TheProbeRefusesWhateverTheApiSays();
            TheProbeNeverThrowsAndPutsTheExclusionBack();

            TestKit.Suite("Overlay shield: the hooks and the native side");
            StartStopOwnTheHooks();
            TheRealFlagsAreAsyncAndNoActivate();
            TheOnThreadFlagsAreSynchronous();
            ExcludeFromCaptureRefusesNoWindow();
        }

        // ---- helpers -------------------------------------------------------

        // The default overlay on 1920x1080: x 0-701, y 560-829.
        private static readonly Rectangle Default = new Rectangle(0, 560, 702, 270);

        private static readonly IntPtr One = new IntPtr(1);
        private static readonly IntPtr Two = new IntPtr(2);

        // Opens up what Form keeps protected. Never shown, never given a handle.
        private sealed class Probe : OverlayForm
        {
            public CreateParams Params { get { return CreateParams; } }
            public bool NoActivation { get { return ShowWithoutActivation; } }
            public void Feed(ref Message m) { WndProc(ref m); }
        }

        private static string Thrown(Action act)
        {
            try { act(); return ""; }
            catch (Exception ex) { return ex.GetType().Name + ": " + ex.Message; }
        }

        private static void Quiet()
        {
            ScreenGrab.GrabHook = null;
            ScreenGrab.GrabHookFault = "";
            PoeMouse.SendHook = null;
            PoeMouse.SendHookFault = "";
        }

        private static IntPtr LParam(int x, int y)
        {
            return new IntPtr((y << 16) | (x & 0xFFFF));
        }

        private static int Send(Probe f, int msg, IntPtr lParam)
        {
            Message m = Message.Create(IntPtr.Zero, msg, IntPtr.Zero, lParam);
            f.Feed(ref m);
            return m.Result.ToInt32();
        }

        // WM_MOVING / WM_SIZING carry a RECT the window manager proposes.
        private static void Placing(Probe f, int msg, Rectangle r)
        {
            IntPtr rect = Marshal.AllocHGlobal(16);
            try
            {
                Marshal.WriteInt32(rect, 0, r.Left);
                Marshal.WriteInt32(rect, 4, r.Top);
                Marshal.WriteInt32(rect, 8, r.Right);
                Marshal.WriteInt32(rect, 12, r.Bottom);
                Send(f, msg, rect);
            }
            finally { Marshal.FreeHGlobal(rect); }
        }

        private static string R(Rectangle r)
        {
            return r.X + "," + r.Y + "," + r.Width + "," + r.Height;
        }

        // Window operations and a clock, all counted. After Hide a window stays
        // visible for PollsToHide more questions, the way an asynchronous hide
        // lags behind the call.
        private sealed class Fake
        {
            private readonly object gate = new object();
            private readonly Dictionary<IntPtr, bool> visible = new Dictionary<IntPtr, bool>();
            private readonly Dictionary<IntPtr, int> lagging = new Dictionary<IntPtr, int>();
            private readonly List<KeyValuePair<int, Action>> due = new List<KeyValuePair<int, Action>>();
            private readonly List<string> calls = new List<string>();
            private int now = 100000;
            private int touched;

            private readonly Dictionary<IntPtr, int> showLag = new Dictionary<IntPtr, int>();

            public int PollsToHide = 1;
            public int PollsToShow;                 // a show can lag the same way
            public volatile bool ThrowAll;
            public volatile string ThrowOn;     // only the calls that start with this throw
            public volatile Thread Owner;           // on the window's own thread a hide lands at once
            public ManualResetEvent Stall;          // if set up, a pause off that thread waits for it
            public readonly ManualResetEvent Stalled = new ManualResetEvent(false);

            public OverlayShield.Ops Ops()
            {
                return new OverlayShield.Ops(Hide, Show, IsVisible, Flush, Now, Pause, Schedule);
            }

            public void Window(IntPtr h) { lock (gate) visible[h] = true; }
            public bool Shown(IntPtr h) { lock (gate) return visible[h]; }
            public int Touched { get { lock (gate) return touched; } }
            public int Clock { get { lock (gate) return now; } }
            public string Calls { get { lock (gate) return string.Join(" ", calls.ToArray()); } }
            public void Forget() { lock (gate) calls.Clear(); }

            public int Count(string call)
            {
                lock (gate)
                {
                    int n = 0;
                    for (int i = 0; i < calls.Count; i++) if (calls[i] == call) n++;
                    return n;
                }
            }

            private void Touch(string call)
            {
                lock (gate)
                {
                    touched++;
                    if (call != null) calls.Add(call);
                }
                string only = ThrowOn;
                bool picked = only != null && call != null && call.StartsWith(only, StringComparison.Ordinal);
                if (ThrowAll || picked) throw new InvalidOperationException("fake " + (call ?? "op") + " broke");
            }

            public void OwnerHides(IntPtr h)
            {
                lock (gate) { visible[h] = false; lagging.Remove(h); showLag.Remove(h); }
            }

            // A hide queued behind a show still in flight wins: the window ends up hidden.
            private void Hide(IntPtr h)
            {
                Touch("hide" + h);
                lock (gate)
                {
                    showLag.Remove(h);
                    if (Owner == Thread.CurrentThread) { visible[h] = false; lagging.Remove(h); }
                    else lagging[h] = PollsToHide;
                }
            }

            private void Show(IntPtr h)
            {
                Touch("show" + h);
                lock (gate)
                {
                    lagging.Remove(h);
                    if (PollsToShow > 0) showLag[h] = PollsToShow;
                    else visible[h] = true;
                }
            }

            private bool IsVisible(IntPtr h)
            {
                Touch("visible?" + h);
                lock (gate)
                {
                    int lag;
                    if (showLag.TryGetValue(h, out lag))
                    {
                        if (lag > 0) { showLag[h] = lag - 1; return false; }
                        showLag.Remove(h);
                        visible[h] = true;
                    }
                    bool v;
                    if (!visible.TryGetValue(h, out v) || !v) return false;
                    int left;
                    if (!lagging.TryGetValue(h, out left)) return true;
                    if (left <= 0) { visible[h] = false; lagging.Remove(h); return false; }
                    lagging[h] = left - 1;
                    return true;
                }
            }

            private void Flush() { Touch("flush"); }

            private int Now()
            {
                Touch(null);
                lock (gate) return now;
            }

            private void Pause(int ms)
            {
                Touch("pause");
                ManualResetEvent stall = Stall;
                if (stall != null && Owner != Thread.CurrentThread)
                {
                    Stalled.Set();
                    stall.WaitOne(5000);
                }
                lock (gate) now += ms;
            }

            private void Schedule(int ms, Action what)
            {
                Touch(null);
                lock (gate) due.Add(new KeyValuePair<int, Action>(now + ms, what));
            }

            // Moves the clock on, running whatever falls due on the way, in order.
            public void Advance(int ms)
            {
                int target;
                lock (gate) target = now + ms;
                while (true)
                {
                    Action run = null;
                    lock (gate)
                    {
                        int best = -1;
                        for (int i = 0; i < due.Count; i++)
                            if (due[i].Key <= target && (best < 0 || due[i].Key < due[best].Key)) best = i;
                        if (best >= 0)
                        {
                            if (due[best].Key > now) now = due[best].Key;
                            run = due[best].Value;
                            due.RemoveAt(best);
                        }
                    }
                    if (run == null) break;
                    run();
                }
                lock (gate) now = target;
            }
        }

        private static OverlayShield Shield(Fake fake, List<string> journal)
        {
            OverlayShield s = new OverlayShield(fake.Ops(),
                journal == null ? null : (Action<string>)delegate(string line) { lock (journal) journal.Add(line); });
            fake.Window(One);
            s.Register(One, Default);
            return s;
        }

        // ---- the window ----------------------------------------------------

        // The program believes "the game is in front" by the foreground title;
        // an overlay that took the focus would mute typing, grabs and handover.
        private static void TheWindowNeverStealsTheGame()
        {
            Probe f = new Probe();
            try
            {
                TestKit.Ok(f.NoActivation, "ShowWithoutActivation is true");
                int ex = f.Params.ExStyle;
                TestKit.Ok((ex & 0x08000000) != 0, "ExStyle has WS_EX_NOACTIVATE");
                TestKit.Ok((ex & 0x80) != 0, "ExStyle has WS_EX_TOOLWINDOW");
                TestKit.Ok((ex & 0x8) != 0, "ExStyle has WS_EX_TOPMOST");
                TestKit.Eq(Send(f, 0x21, IntPtr.Zero), 3, "WM_MOUSEACTIVATE answers MA_NOACTIVATE");
                TestKit.Ok(!f.IsHandleCreated, "and not one of these made a window handle");
            }
            finally { f.Dispose(); }
        }

        [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int index);
        [DllImport("user32.dll")] private static extern uint GetQueueStatus(uint flags);
        private const int GWL_EXSTYLE = -20;
        private const uint QS_ALLINPUT = 0x04FF;
        private const int WindowThreadMs = 30000;

        // The owner's question: the game is in front and the overlay comes up -
        // is the game still the active window? Only real windows can answer,
        // because WinForms has a say beside our flags: Form.SetVisibleCore gives
        // the focus (SetFocus) to a form whose TopMost property is set, and that
        // activates it whatever ShowWithoutActivation and WS_EX_NOACTIVATE say.
        //
        // The windows live on a thread of their own, so pumping them runs nothing
        // an earlier suite left queued on this one. On the quiet runner's private
        // desktop nothing is ever in the foreground, so what is asked is that
        // thread's active window; the game's own process is the live check
        // (docs\overlay\HANDOFF.md, 7).
        private static void ShowingItLeavesTheGameActive()
        {
            Exception died = null;
            Thread t = new Thread(delegate()
            {
                try { ShowTheGameThenTheOverlay(); }
                catch (Exception ex) { died = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            bool ended = t.Join(WindowThreadMs);
            TestKit.Check(ended && died == null, "the window thread ran to its end",
                !ended ? "still running after " + WindowThreadMs + " ms"
                : died == null ? "" : died.GetType().Name + ": " + died.Message);
        }

        // Runs on the window thread; it alone calls TestKit while the suite's
        // thread waits in Join. Far off every screen, like the macro suite's form.
        private static void ShowTheGameThenTheOverlay()
        {
            Form game = new Form();
            OverlayForm overlay = new OverlayForm();
            OverlayForm topMost = new OverlayForm();
            try
            {
                game.Text = "stand-in for the game";
                game.ShowInTaskbar = false;
                game.StartPosition = FormStartPosition.Manual;
                game.Bounds = new Rectangle(-4000, -4000, 400, 300);
                game.Show();
                Drain();
                IntPtr active = GetActiveWindow();
                TestKit.Check(active == game.Handle, "control: a plain window, shown, is the active window",
                    active == game.Handle ? "" : "active: " + Who(active, game, null));

                overlay.Bounds = new Rectangle(-4000, -3000, 300, 120);
                overlay.Show();
                Drain();
                active = GetActiveWindow();
                TestKit.Check(active == game.Handle, "the overlay, shown, leaves the game the active window",
                    active == game.Handle ? "" : "active: " + Who(active, game, overlay));
                int ex = GetWindowLong(overlay.Handle, GWL_EXSTYLE);
                TestKit.Ok((ex & OverlayForm.WS_EX_TOPMOST) != 0, "and lies above it: WS_EX_TOPMOST on the real window");
                TestKit.Ok((ex & OverlayForm.WS_EX_NOACTIVATE) != 0, "WS_EX_NOACTIVATE on the real window");

                topMost.TopMost = true;
                topMost.Bounds = new Rectangle(-4000, -2000, 300, 120);
                topMost.Show();
                Drain();
                active = GetActiveWindow();
                TestKit.Check(active == topMost.Handle,
                    "control: the same window with the TopMost property set takes the activation on Show - the check sees a theft",
                    active == topMost.Handle ? "" : "active: " + Who(active, game, topMost));
            }
            finally
            {
                topMost.Dispose();
                overlay.Dispose();
                game.Dispose();
            }
        }

        // Runs what was queued on this thread until nothing is left, so "who is
        // active" is asked once WinForms and the window manager are done, not
        // after a guessed sleep. Bounded, should something keep posting.
        private static void Drain()
        {
            for (int i = 0; i < 100; i++)
            {
                Application.DoEvents();
                if ((GetQueueStatus(QS_ALLINPUT) >> 16) == 0) return;
            }
        }

        private static string Who(IntPtr h, Form game, Form overlay)
        {
            if (h == IntPtr.Zero) return "no window";
            if (game.IsHandleCreated && h == game.Handle) return "the stand-in game";
            if (overlay != null && overlay.IsHandleCreated && h == overlay.Handle) return "the overlay";
            return "another window 0x" + h.ToString("x");
        }

        private static void TheTitleIsNeverTheGame()
        {
            Probe f = new Probe();
            try
            {
                TestKit.Ok(!ScreenGrab.LooksLike(f.Text, "Path of Exile"),
                    "the title is not mistaken for the game");
                TestKit.Ok(f.Text.Length > 0, "but there is a title, for the journal");
                TestKit.Eq(f.FormBorderStyle, FormBorderStyle.None, "no border");
                TestKit.Ok(!f.ShowInTaskbar, "not on the taskbar");
                TestKit.Eq(f.StartPosition, FormStartPosition.Manual, "placed by hand");
                TestKit.Ok((f.Params.ExStyle & OverlayForm.WS_EX_TOPMOST) != 0,
                    "above the game: WS_EX_TOPMOST through CreateParams (the TopMost property would make Show take the focus)");
                TestKit.Ok(f.Owner == null, "nobody owns it: minimising the main window does not hide it");
                TestKit.Ok(f.MinimumSize.Width > 0 && f.MinimumSize.Height > 0, "it has a minimum size");
                TestKit.Ok(!f.MaximizeBox, "nothing to maximise");
                TestKit.Ok(!f.IsHandleCreated, "still no handle");
            }
            finally { f.Dispose(); }
        }

        // The body is a caption to the window manager: a double click there
        // would otherwise maximise the overlay over the whole game.
        private static void ADoubleClickOnTheBodyIsSwallowed()
        {
            Probe f = new Probe();
            try
            {
                f.Bounds = Default;
                TestKit.Eq(Send(f, 0xA3, LParam(350, 700)), 0, "WM_NCLBUTTONDBLCLK is answered 0");
                TestKit.Ok(f.Bounds == Default, "and the window did not change");
                TestKit.Ok(!f.IsHandleCreated, "no handle");
            }
            finally { f.Dispose(); }
        }

        // ---- hit testing ---------------------------------------------------

        private static void HitZoneTable()
        {
            Size c = new Size(702, 270);
            Func<Point, bool> none = delegate(Point p) { return false; };
            Func<Point, bool> all = delegate(Point p) { return true; };
            object[][] rows =
            {
                new object[] { 0, 0, none, OverlayForm.HTTOPLEFT, "top-left corner" },
                new object[] { 701, 0, none, OverlayForm.HTTOPRIGHT, "top-right corner" },
                new object[] { 0, 269, none, OverlayForm.HTBOTTOMLEFT, "bottom-left corner" },
                new object[] { 701, 269, none, OverlayForm.HTBOTTOMRIGHT, "bottom-right corner" },
                new object[] { 350, 0, none, OverlayForm.HTTOP, "top edge" },
                new object[] { 350, 269, none, OverlayForm.HTBOTTOM, "bottom edge" },
                new object[] { 0, 135, none, OverlayForm.HTLEFT, "left edge" },
                new object[] { 701, 135, none, OverlayForm.HTRIGHT, "right edge" },
                new object[] { 5, 135, none, OverlayForm.HTLEFT, "last pixel of the left grip" },
                new object[] { 6, 135, none, OverlayForm.HTCAPTION, "first pixel past the left grip" },
                new object[] { 695, 135, none, OverlayForm.HTCAPTION, "last pixel before the right grip" },
                new object[] { 696, 135, none, OverlayForm.HTRIGHT, "first pixel of the right grip" },
                new object[] { 350, 5, none, OverlayForm.HTTOP, "last pixel of the top grip" },
                new object[] { 350, 6, none, OverlayForm.HTCAPTION, "first pixel past the top grip" },
                new object[] { 350, 135, none, OverlayForm.HTCAPTION, "the body drags" },
                new object[] { 350, 135, all, OverlayForm.HTCLIENT, "a control is clicked, not dragged" },
                new object[] { 350, 135, null, OverlayForm.HTCAPTION, "no controls known: the body drags" },
                new object[] { 0, 135, all, OverlayForm.HTLEFT, "the grip wins over a control under it" },
                new object[] { -1, 5, none, OverlayForm.HTNOWHERE, "left of the window" },
                new object[] { 702, 5, none, OverlayForm.HTNOWHERE, "right of the window" },
                new object[] { 5, 270, none, OverlayForm.HTNOWHERE, "below the window" },
            };
            for (int i = 0; i < rows.Length; i++)
            {
                object[] r = rows[i];
                int got = OverlayForm.HitZone(c, new Point((int)r[0], (int)r[1]), 6, (Func<Point, bool>)r[2]);
                TestKit.Eq(got, (int)r[3], "HitZone " + r[4] + " (" + r[0] + "," + r[1] + ")");
            }

            Point seen = Point.Empty;
            OverlayForm.HitZone(c, new Point(300, 100), 6, delegate(Point p) { seen = p; return false; });
            TestKit.Eq(seen, new Point(300, 100), "the control test is asked in client coordinates");
        }

        private static void HitTestGoesThroughHitZone()
        {
            Probe f = new Probe();
            try
            {
                f.Bounds = Default;
                TestKit.Eq(Send(f, 0x84, LParam(701, 829)), OverlayForm.HTBOTTOMRIGHT,
                    "screen point at the far corner resizes");
                TestKit.Eq(Send(f, 0x84, LParam(350, 700)), OverlayForm.HTCAPTION,
                    "screen point on the body drags");
                f.Interactive = delegate(Point p) { return p.X > 300; };
                TestKit.Eq(Send(f, 0x84, LParam(350, 700)), OverlayForm.HTCLIENT,
                    "screen point on a control is a click");
                TestKit.Eq(Send(f, 0x84, LParam(250, 700)), OverlayForm.HTCAPTION,
                    "and beside it, a drag again");

                f.Bounds = new Rectangle(-300, 100, 400, 200);
                f.Interactive = null;
                TestKit.Eq(Send(f, 0x84, LParam(-295, 150)), OverlayForm.HTLEFT,
                    "a monitor left of the primary one: negative x is read as negative");

                f.Bounds = Default;
                f.Interactive = delegate(Point p) { throw new InvalidOperationException("broken"); };
                string threw = Thrown(delegate { Send(f, 0x84, LParam(350, 700)); });
                TestKit.Eq(threw, "", "a control test that throws does not throw out of WndProc");
                TestKit.Ok(f.Fault.IndexOf("broken", StringComparison.Ordinal) >= 0,
                    "and is kept as text: " + f.Fault);
                TestKit.Ok(!f.IsHandleCreated, "no handle");
            }
            finally { f.Dispose(); }
        }

        // ---- banned places -------------------------------------------------

        private static void ABannedDragSnapsBack()
        {
            Probe f = new Probe();
            try
            {
                Rectangle rows = new Rectangle(0, 200, 120, 390);
                f.Bounds = Default;
                f.Allowed = delegate(Rectangle r) { return !r.IntersectsWith(rows); };
                int changes = 0;
                f.BannedChanged += delegate { changes++; };

                Send(f, 0x231, IntPtr.Zero);                                  // WM_ENTERSIZEMOVE
                Rectangle fine = new Rectangle(0, 600, 702, 270);
                Placing(f, 0x216, fine);                                      // WM_MOVING
                TestKit.Ok(!f.Banned, "a free place is not banned");
                Rectangle bad = new Rectangle(0, 300, 702, 270);
                Placing(f, 0x216, bad);
                TestKit.Ok(f.Banned, "over the party rows is banned while dragging");
                TestKit.Eq(changes, 1, "and the painter was told once");
                Placing(f, 0x216, new Rectangle(0, 310, 702, 270));
                TestKit.Eq(changes, 1, "staying over it says nothing new");

                f.Bounds = new Rectangle(0, 310, 702, 270);                   // where the drag left it
                Send(f, 0x232, IntPtr.Zero);                                  // WM_EXITSIZEMOVE
                TestKit.Eq(R(f.Bounds), R(fine), "let go on a banned place: back to the last free one");
                TestKit.Ok(!f.Banned, "and no longer banned");
                TestKit.Eq(changes, 2, "the painter was told that too");

                Send(f, 0x231, IntPtr.Zero);
                Placing(f, 0x214, new Rectangle(0, 600, 702, 500));          // WM_SIZING, fine
                Placing(f, 0x214, new Rectangle(0, 100, 702, 1000));         // grown over the rows
                TestKit.Ok(f.Banned, "resizing over the rows is banned too");
                f.Bounds = new Rectangle(0, 100, 702, 1000);
                Send(f, 0x232, IntPtr.Zero);
                TestKit.Eq(R(f.Bounds), R(new Rectangle(0, 600, 702, 500)), "and snaps back to the last free size");

                f.Allowed = delegate(Rectangle r) { throw new InvalidOperationException("ban broke"); };
                Send(f, 0x231, IntPtr.Zero);
                string threw = Thrown(delegate { Placing(f, 0x216, bad); });
                TestKit.Eq(threw, "", "a ban test that throws does not throw out of WndProc");
                TestKit.Ok(!f.Banned, "and bans nothing: the owner can still place his window");
                TestKit.Ok(!f.IsHandleCreated, "no handle");
            }
            finally { f.Dispose(); }
        }

        private static void AnAllowedDragStaysWhereItWasLeft()
        {
            Probe f = new Probe();
            try
            {
                f.Bounds = Default;
                f.Allowed = delegate(Rectangle r) { return true; };
                Send(f, 0x231, IntPtr.Zero);
                Placing(f, 0x216, new Rectangle(40, 600, 702, 270));
                f.Bounds = new Rectangle(40, 600, 702, 270);
                Send(f, 0x232, IntPtr.Zero);
                TestKit.Eq(R(f.Bounds), R(new Rectangle(40, 600, 702, 270)), "a free drop stays");
                TestKit.Ok(!f.Banned, "and was never banned");

                f.Allowed = null;
                Send(f, 0x231, IntPtr.Zero);
                Placing(f, 0x216, new Rectangle(0, 0, 702, 270));
                TestKit.Ok(!f.Banned, "no ban test at all bans nothing");
            }
            finally { f.Dispose(); }
        }

        // Y0 ~ 200 and Pitch ~ 71 are the numbers in PartyPanel's comments
        // about the owner's frame, not a measurement of this screen.
        private static void PartyRowsAgainstTheDefaultWindow()
        {
            PanelShape p = new PanelShape();
            p.Y0 = 200; p.Pitch = 71; p.X0 = 0; p.X1 = 120; p.Edge = 1;

            TestKit.Eq(R(Placement.PartyRows(p, 1)), "0,200,120,106", "one member: one row and half a row spare");
            TestKit.Eq(R(Placement.PartyRows(p, 5)), "0,200,120,390", "five members: y 200 to 589");
            for (int n = 1; n <= 4; n++)
            {
                bool ok = Placement.Allowed(Default, new List<Rectangle> { Placement.PartyRows(p, n) });
                TestKit.Ok(ok, "the default window is allowed beside " + n + " member(s)");
            }
            TestKit.Ok(!Placement.Allowed(Default, new List<Rectangle> { Placement.PartyRows(p, 5) }),
                "with five, the half-row spare reaches y 589 and bans the default window");

            TestKit.Ok(Placement.PartyRows(p, 0).IsEmpty, "nobody in the party: nothing banned");
            PanelShape raw = new PanelShape();
            TestKit.Ok(Placement.PartyRows(raw, 5).IsEmpty, "an uncalibrated panel bans nothing");
            PanelShape narrow = p;
            narrow.X1 = narrow.X0;
            TestKit.Ok(Placement.PartyRows(narrow, 3).IsEmpty, "a panel with no width bans nothing");
        }

        // Promote reads the stack band by band; the ban is the union of what it
        // reads, so a change to Promote's numbers cannot leave the ban behind.
        private sealed class Eyes : IScreenText
        {
            public Rectangle Union = Rectangle.Empty;
            public int Grabs;

            public bool Confirm(int x, int y, int w, int h, string expected, out string note)
            {
                note = "";
                return false;
            }

            public string ReadLine(int x, int y, int w, int h, out string note)
            {
                note = "";
                return null;
            }

            public string ReadLineEvenIfUnsure(int x, int y, int w, int h, out string note)
            {
                note = "";
                return null;
            }

            public byte[] Grab(int x, int y, int w, int h, out int gotW, out int gotH, out string note)
            {
                Rectangle r = new Rectangle(x, y, w, h);
                Union = Grabs == 0 ? r : Rectangle.Union(Union, r);
                Grabs++;
                gotW = 0; gotH = 0; note = "fake";
                return null;
            }

            public string Blind { get { return ""; } }
        }

        private static void NoticeStackIsWhatPromoteReads()
        {
            TestKit.Eq(R(Placement.NoticeStack(1920, 1080)), "1330,595,560,214",
                "1920x1080: x 1330-1889, y 595-808");
            int[][] screens = { new[] { 1920, 1080 }, new[] { 2560, 1440 }, new[] { 1280, 720 }, new[] { 3840, 2160 } };
            for (int i = 0; i < screens.Length; i++)
            {
                int sw = screens[i][0], sh = screens[i][1];
                Eyes eyes = new Eyes();
                Promote.LeaderNotices(eyes, sw, sh, null);
                TestKit.Eq(eyes.Grabs, Promote.NoticeLines, sw + "x" + sh + ": Promote grabbed every line");
                TestKit.Eq(R(Placement.NoticeStack(sw, sh)), R(eyes.Union),
                    sw + "x" + sh + ": the ban is exactly what Promote reads");
            }
            TestKit.Ok(Placement.Allowed(Default, new List<Rectangle> { Placement.NoticeStack(1920, 1080) }),
                "the default window is far from the stack");
            TestKit.Ok(!Placement.Allowed(new Rectangle(1300, 600, 702, 270),
                new List<Rectangle> { Placement.NoticeStack(1920, 1080) }),
                "moved over to the right, it is banned");
            TestKit.Ok(Placement.NoticeStack(0, 0).IsEmpty, "no screen, no stack");
        }

        private static void AllowedTable()
        {
            Rectangle w = new Rectangle(100, 100, 50, 50);
            TestKit.Ok(Placement.Allowed(w, null), "no bans at all");
            TestKit.Ok(Placement.Allowed(w, new List<Rectangle>()), "an empty list");
            TestKit.Ok(Placement.Allowed(w, new List<Rectangle> { Rectangle.Empty, new Rectangle(110, 110, 0, 10) }),
                "empty bans ban nothing, even inside the window");
            TestKit.Ok(Placement.Allowed(w, new List<Rectangle> { new Rectangle(150, 100, 10, 10) }),
                "touching the right edge is not overlapping");
            TestKit.Ok(Placement.Allowed(w, new List<Rectangle> { new Rectangle(100, 150, 10, 10) }),
                "touching the bottom edge is not overlapping");
            TestKit.Ok(!Placement.Allowed(w, new List<Rectangle> { new Rectangle(0, 0, 5, 5), new Rectangle(149, 149, 5, 5) }),
                "one pixel of overlap with any ban is banned");
        }

        // ---- the shield ----------------------------------------------------

        // One handover is dozens of grabs and the panel strip goes every ~2 s:
        // anything that misses the overlay must not cost a single operation.
        private static void AMissIsFree()
        {
            Fake fake = new Fake();
            OverlayShield s = Shield(fake, null);
            int before = fake.Touched;

            s.OnGrab(new Rectangle(1360, 0, 560, 320), false);
            s.OnGrab(new Rectangle(1360, 0, 560, 320), true);
            s.OnGrab(new Rectangle(0, 0, 160, 560), false);                  // ends right above y 560
            s.OnGrab(new Rectangle(0, 0, 160, 560), true);
            s.OnSend(60, 235, true, false);
            s.OnSend(60, 235, true, true);
            s.OnSend(702, 600, true, false);                                  // one past the right edge
            s.OnSend(702, 600, true, true);
            s.OnSend(100, 600, false, false);                                 // a move, not a click
            s.OnSend(100, 600, false, true);
            s.OnGrab(new Rectangle(0, 0, 160, 900), true);                    // an "after" with no "before"

            TestKit.Eq(fake.Touched - before, 0, "misses, moves and stray afters touch nothing at all");
            TestKit.Eq(s.Depth, 0, "and hold nothing");
        }

        private static void AHitHidesWaitsThenFlushes()
        {
            Fake fake = new Fake();
            fake.PollsToHide = 2;
            OverlayShield s = Shield(fake, null);
            fake.Forget();

            s.OnGrab(new Rectangle(0, 0, 160, 900), false);
            TestKit.Eq(fake.Calls, "visible?1 hide1 visible?1 pause visible?1 pause visible?1 flush",
                "hide, ask until it is gone, then flush once");
            TestKit.Eq(s.Depth, 1, "the grab is held");
            TestKit.Ok(!fake.Shown(One), "the window is hidden when the copy starts");

            fake.Forget();
            s.OnGrab(new Rectangle(0, 0, 160, 900), true);
            TestKit.Eq(s.Depth, 0, "released");
            TestKit.Ok(fake.Calls.IndexOf("show", StringComparison.Ordinal) < 0, "but not shown at once");
        }

        private static void AWindowThatWontHideIsWaitedForBoundedly()
        {
            Fake fake = new Fake();
            fake.PollsToHide = int.MaxValue;
            OverlayShield s = Shield(fake, null);
            int start = fake.Clock;
            s.OnGrab(new Rectangle(0, 0, 160, 900), false);
            int waited = fake.Clock - start;
            TestKit.Ok(waited >= OverlayShield.HideWaitMs && waited < OverlayShield.HideWaitMs + 2 * OverlayShield.StepMs,
                "a window that never hides is waited for about " + OverlayShield.HideWaitMs + " ms (" + waited + ")");
            TestKit.Eq(fake.Count("flush"), 1, "and the grab still goes ahead after one flush");
            s.OnGrab(new Rectangle(0, 0, 160, 900), true);
            TestKit.Eq(s.Depth, 0, "released");
        }

        private static void ShowOnlyAfterQuiet()
        {
            Fake fake = new Fake();
            OverlayShield s = Shield(fake, null);

            for (int i = 0; i < 5; i++)
            {
                s.OnGrab(new Rectangle(0, 0, 160, 900), false);
                s.OnGrab(new Rectangle(0, 0, 160, 900), true);
                fake.Advance(100);
            }
            TestKit.Eq(fake.Count("hide1"), 1, "a series of grabs hides once");
            TestKit.Eq(fake.Count("flush"), 1, "and flushes once");
            TestKit.Eq(fake.Count("show1"), 0, "100 ms apart is never quiet");

            fake.Advance(OverlayShield.QuietMs - 101);
            TestKit.Eq(fake.Count("show1"), 0, "one ms short of the quiet period: still hidden");
            fake.Advance(1);
            TestKit.Eq(fake.Count("show1"), 1, "quiet for " + OverlayShield.QuietMs + " ms: shown back");
            TestKit.Ok(fake.Shown(One), "the window is up");

            s.OnSend(60, 614, true, false);
            s.OnSend(60, 614, true, true);
            fake.Advance(OverlayShield.QuietMs - 1);
            TestKit.Eq(fake.Count("show1"), 1, "after a click the window stays away while the game takes it");
            fake.Advance(1);
            TestKit.Eq(fake.Count("show1"), 2, "and comes back after the quiet period");
        }

        // The watcher and the handover thread can both be inside a grab. An
        // "after" from one must not bring the window back over the other's copy.
        private static void TwoThreadsAtOnce()
        {
            Fake fake = new Fake();
            OverlayShield s = Shield(fake, null);
            Rectangle strip = new Rectangle(0, 0, 160, 900);

            ManualResetEvent aIn = new ManualResetEvent(false), aGo = new ManualResetEvent(false), aOut = new ManualResetEvent(false);
            ManualResetEvent bIn = new ManualResetEvent(false), bGo = new ManualResetEvent(false), bOut = new ManualResetEvent(false);
            Thread a = new Thread(delegate() { s.OnGrab(strip, false); aIn.Set(); aGo.WaitOne(5000); s.OnGrab(strip, true); aOut.Set(); });
            Thread b = new Thread(delegate() { s.OnSend(60, 614, true, false); bIn.Set(); bGo.WaitOne(5000); s.OnSend(60, 614, true, true); bOut.Set(); });
            a.IsBackground = true;
            b.IsBackground = true;
            try
            {
                a.Start();
                bool ok = aIn.WaitOne(5000);
                b.Start();
                ok = ok && bIn.WaitOne(5000);
                TestKit.Ok(ok, "both threads are inside");
                TestKit.Eq(s.Depth, 2, "two held");
                TestKit.Eq(fake.Count("hide1"), 1, "hidden once for both");

                aGo.Set();
                ok = aOut.WaitOne(5000);
                fake.Advance(1000);
                TestKit.Ok(ok, "the grab thread is out");
                TestKit.Eq(s.Depth, 1, "one still held");
                TestKit.Eq(fake.Count("show1"), 0, "one is out, one is in: still hidden, however long");

                bGo.Set();
                ok = bOut.WaitOne(5000);
                TestKit.Ok(ok, "the click thread is out");
                fake.Advance(OverlayShield.QuietMs - 1);
                TestKit.Eq(fake.Count("show1"), 0, "both out, quiet not yet over: still hidden");
                fake.Advance(1);
                TestKit.Eq(fake.Count("show1"), 1, "both out and quiet: shown, once");
                TestKit.Eq(s.Depth, 0, "nothing held");
            }
            finally
            {
                aGo.Set();
                bGo.Set();
                a.Join(5000);
                b.Join(5000);
            }
        }

        // The show after the quiet spell is asynchronous too: until the window's
        // thread takes it, the window reads as hidden. A click in that gap must
        // still hide it, after the show lands, or the show lands under the click.
        private static void AHitWhileOurShowIsInFlightStillHides()
        {
            Fake fake = new Fake();
            fake.PollsToShow = 3;
            OverlayShield s = Shield(fake, null);
            Rectangle strip = new Rectangle(0, 0, 160, 900);

            s.OnGrab(strip, false);
            s.OnGrab(strip, true);
            fake.Advance(OverlayShield.QuietMs);
            TestKit.Eq(fake.Count("show1"), 1, "quiet: the show is posted");
            TestKit.Ok(!fake.Shown(One), "but the window's thread has not taken it yet");

            fake.Forget();
            s.OnSend(60, 614, true, false);
            TestKit.Eq(fake.Calls,
                "visible?1 pause visible?1 pause visible?1 pause visible?1 visible?1 hide1 visible?1 pause visible?1 flush",
                "a click in that gap waits for the show to land, then hides and waits again");
            TestKit.Ok(!fake.Shown(One), "the window is down under the click");
            s.OnSend(60, 614, true, true);
            fake.Advance(OverlayShield.QuietMs);
            TestKit.Eq(fake.Count("show1"), 1, "and comes back after the quiet period");
            TestKit.Eq(s.Depth, 0, "nothing held");

            fake.OwnerHides(One);
            fake.Advance(OverlayShield.LandMs);
            fake.Forget();
            s.OnGrab(strip, false);
            TestKit.Eq(fake.Calls, "visible?1", "long after our show, a window its owner hid is left to its owner");
            s.OnGrab(strip, true);
            TestKit.Eq(s.Depth, 0, "released");
        }

        // The UI thread grabs too (calibration). It must never queue behind a
        // grab that is waiting for the UI thread to take the hide.
        private static void AWaitingGrabDoesNotLockOutTheWindowThread()
        {
            Fake fake = new Fake();
            fake.PollsToHide = int.MaxValue;
            fake.Stall = new ManualResetEvent(false);
            OverlayShield s = Shield(fake, null);
            Rectangle strip = new Rectangle(0, 0, 160, 900);
            ManualResetEvent uiIn = new ManualResetEvent(false);
            Thread watcher = new Thread(delegate() { s.OnGrab(strip, false); s.OnGrab(strip, true); });
            Thread ui = new Thread(delegate() { s.OnGrab(strip, false); uiIn.Set(); s.OnGrab(strip, true); });
            watcher.IsBackground = true;
            ui.IsBackground = true;
            fake.Owner = ui;
            try
            {
                watcher.Start();
                TestKit.Ok(fake.Stalled.WaitOne(5000), "the watcher waits for the window's thread to hide it");
                ui.Start();
                TestKit.Ok(uiIn.WaitOne(2000), "meanwhile a grab on the window's own thread gets in");
                TestKit.Ok(!fake.Shown(One), "and its hide lands at once, so its copy is clean");
                fake.Stall.Set();
                TestKit.Ok(watcher.Join(5000) && ui.Join(5000), "both grabs are done");
                TestKit.Ok(s.LastFault.IndexOf("still visible", StringComparison.Ordinal) < 0,
                    "the watcher saw the window go, without the timeout: '" + s.LastFault + "'");
                TestKit.Eq(s.Depth, 0, "nothing held");
            }
            finally
            {
                fake.Stall.Set();
                watcher.Join(5000);
                ui.Join(5000);
            }
        }

        // A shield stopped while a thread was inside and a new one started:
        // that thread's "after" belongs to the old shield, not the new one.
        private static void AStrayAfterFromAnotherShieldIsIgnored()
        {
            Fake fake = new Fake();
            OverlayShield old = Shield(fake, null);
            OverlayShield next = Shield(fake, null);
            Rectangle strip = new Rectangle(0, 0, 160, 900);

            old.OnGrab(strip, false);
            TestKit.Eq(old.Depth, 1, "the old shield holds the grab");
            next.OnGrab(strip, true);
            TestKit.Eq(next.Depth, 0, "its after, told to the new shield, counts nothing there");
            next.OnGrab(strip, false);
            TestKit.Eq(next.Depth, 1, "the new shield holds its own grab");
            next.OnGrab(strip, true);
            TestKit.Eq(next.Depth, 0, "and releases it");
            old.OnGrab(strip, true);
            TestKit.Eq(old.Depth, 0, "the old one's after still balances the old one");
        }

        private static void ThrowingOpsStayInside()
        {
            Fake fake = new Fake();
            List<string> journal = new List<string>();
            OverlayShield s = Shield(fake, journal);
            fake.ThrowAll = true;

            string threw = Thrown(delegate { s.OnGrab(new Rectangle(0, 0, 160, 900), false); });
            TestKit.Eq(threw, "", "every operation throwing: nothing comes out of the grab's before");
            TestKit.Eq(s.Depth, 1, "the grab is held all the same");
            threw = Thrown(delegate { s.OnGrab(new Rectangle(0, 0, 160, 900), true); });
            TestKit.Eq(threw, "", "nor out of its after");
            TestKit.Eq(s.Depth, 0, "and the count is back to zero");

            threw = Thrown(delegate { s.OnSend(60, 614, true, false); s.OnSend(60, 614, true, true); });
            TestKit.Eq(threw, "", "nor out of a click");
            TestKit.Eq(s.Depth, 0, "count still right");
            TestKit.Ok(s.LastFault.IndexOf("broke", StringComparison.Ordinal) >= 0, "the fault is kept: " + s.LastFault);
            lock (journal) TestKit.Ok(journal.Count >= 1, "and journaled");

            OverlayShield loud = new OverlayShield(fake.Ops(), delegate(string line) { throw new InvalidOperationException("journal broke"); });
            loud.Register(One, Default);
            threw = Thrown(delegate { loud.OnGrab(new Rectangle(0, 0, 160, 900), false); loud.OnGrab(new Rectangle(0, 0, 160, 900), true); });
            TestKit.Eq(threw, "", "a journal that throws does not throw either");
            TestKit.Eq(loud.Depth, 0, "and costs no count");

            fake.ThrowAll = false;
            s.OnGrab(new Rectangle(0, 0, 160, 900), false);
            TestKit.Ok(!fake.Shown(One), "once the operations work again, the window is hidden");
            s.OnGrab(new Rectangle(0, 0, 160, 900), true);
            fake.Advance(OverlayShield.QuietMs);
            TestKit.Ok(fake.Shown(One), "and shown back: nothing was left wedged");

            // One operation at a time, each past the one before it.
            string[] ops = { "hide", "flush", "pause", "show" };
            for (int i = 0; i < ops.Length; i++)
            {
                fake.ThrowOn = ops[i];
                threw = Thrown(delegate
                {
                    s.OnGrab(new Rectangle(0, 0, 160, 900), false);
                    s.OnSend(60, 614, true, false);
                    s.OnSend(60, 614, true, true);
                    s.OnGrab(new Rectangle(0, 0, 160, 900), true);
                    fake.Advance(OverlayShield.QuietMs);
                });
                TestKit.Eq(threw, "", "only " + ops[i] + " throwing: nothing comes out");
                TestKit.Eq(s.Depth, 0, "only " + ops[i] + " throwing: the count is right");
                fake.ThrowOn = null;
                if (!fake.Shown(One))
                {
                    s.OnGrab(new Rectangle(0, 0, 160, 900), false);
                    s.OnGrab(new Rectangle(0, 0, 160, 900), true);
                    fake.Advance(OverlayShield.QuietMs);
                }
                TestKit.Ok(fake.Shown(One), "after " + ops[i] + " threw, the next grab brings the window back");
            }
        }

        private static void ClicksAlwaysHideGrabsOnlyWhenAsked()
        {
            Fake fake = new Fake();
            OverlayShield s = Shield(fake, null);
            TestKit.Ok(s.GrabsNeedHiding, "grabs hide the window by default");
            s.GrabsNeedHiding = false;
            int before = fake.Touched;
            s.OnGrab(new Rectangle(0, 0, 160, 900), false);
            s.OnGrab(new Rectangle(0, 0, 160, 900), true);
            TestKit.Eq(fake.Touched - before, 0, "excluded from capture: a grab touches nothing");
            s.OnSend(60, 614, true, false);
            TestKit.Eq(fake.Count("hide1"), 1, "but a click still hides it");
            s.OnSend(60, 614, true, true);
            TestKit.Eq(s.Depth, 0, "released");
        }

        private static void AnUnregisteredWindowIsNotShownBack()
        {
            Fake fake = new Fake();
            OverlayShield s = Shield(fake, null);
            fake.Window(Two);
            s.Register(Two, new Rectangle(1000, 0, 100, 100));

            s.OnGrab(new Rectangle(0, 0, 1920, 1080), false);
            TestKit.Eq(fake.Count("hide1") + fake.Count("hide2"), 2, "a full-screen grab hides both windows");
            s.Unregister(Two);
            s.OnGrab(new Rectangle(0, 0, 1920, 1080), true);
            fake.Advance(OverlayShield.QuietMs);
            TestKit.Eq(fake.Count("show1"), 1, "the registered one comes back");
            TestKit.Eq(fake.Count("show2"), 0, "the one closed meanwhile is left alone");

            s.Update(One, new Rectangle(1500, 0, 100, 100));
            int before = fake.Touched;
            s.OnGrab(new Rectangle(0, 0, 160, 900), false);
            s.OnGrab(new Rectangle(0, 0, 160, 900), true);
            TestKit.Eq(fake.Touched - before, 0, "moved away by Update: the panel strip misses it");
            s.Update(Two, new Rectangle(0, 0, 100, 100));
            s.OnGrab(new Rectangle(0, 0, 160, 900), false);
            s.OnGrab(new Rectangle(0, 0, 160, 900), true);
            TestKit.Eq(fake.Count("hide2"), 1, "Update does not bring back a window that was unregistered");
        }

        private static void TheJournalIsTerse()
        {
            Fake fake = new Fake();
            List<string> journal = new List<string>();
            OverlayShield s = Shield(fake, journal);

            s.OnGrab(new Rectangle(0, 0, 160, 900), false);
            s.OnGrab(new Rectangle(0, 0, 160, 900), true);
            fake.Advance(OverlayShield.QuietMs);
            s.OnSend(60, 614, true, false);
            s.OnSend(60, 614, true, true);
            fake.Advance(OverlayShield.QuietMs);
            lock (journal)
            {
                TestKit.Eq(journal.Count, 1, "two hides within a few seconds: one line");
                TestKit.Eq(journal.Count > 0 ? journal[0] : "", "спрятал для снимка 0,0,160,900", "says which layer and where");
            }

            fake.Advance(OverlayShield.LogEveryMs);
            s.OnSend(60, 614, true, false);
            s.OnSend(60, 614, true, true);
            lock (journal)
            {
                TestKit.Eq(journal.Count, 2, "a few seconds later: the next line");
                TestKit.Eq(journal.Count > 1 ? journal[1] : "", "спрятал для клика 60,614", "a click says so");
            }
        }

        // ---- hooks and native side -------------------------------------------

        private static void StartStopOwnTheHooks()
        {
            try
            {
                Quiet();
                Fake fake = new Fake();
                OverlayShield a = Shield(fake, null);
                OverlayShield b = Shield(fake, null);

                TestKit.Ok(a.Start(), "Start takes free hooks");
                TestKit.Ok(ScreenGrab.GrabHook != null && PoeMouse.SendHook != null, "both hooks set");
                Action<Rectangle, bool> grab = ScreenGrab.GrabHook;
                Action<int, int, bool, bool> send = PoeMouse.SendHook;
                TestKit.Ok(!b.Start(), "a second shield is refused");
                TestKit.Ok(ReferenceEquals(ScreenGrab.GrabHook, grab) && ReferenceEquals(PoeMouse.SendHook, send),
                    "and the first one's hooks are untouched");
                b.Stop();
                TestKit.Ok(ReferenceEquals(ScreenGrab.GrabHook, grab) && ReferenceEquals(PoeMouse.SendHook, send),
                    "Stop of the refused one takes nothing down");

                ScreenGrab.TellGrab(0, 0, 160, 900, false);
                TestKit.Eq(fake.Count("hide1"), 1, "a grab told through the seam reaches the shield");
                ScreenGrab.TellGrab(0, 0, 160, 900, true);
                PoeMouse.TellSend(60, 614, true, false);
                PoeMouse.TellSend(60, 614, true, true);
                TestKit.Eq(a.Depth, 0, "pairs told through the seam balance");
                TestKit.Eq(ScreenGrab.GrabHookFault + PoeMouse.SendHookFault, "", "and leave no fault");

                a.Stop();
                TestKit.Ok(ScreenGrab.GrabHook == null && PoeMouse.SendHook == null, "Stop takes its own hooks down");

                Action<Rectangle, bool> someone = delegate(Rectangle r, bool done) { };
                ScreenGrab.GrabHook = someone;
                TestKit.Ok(!a.Start(), "a grab hook somebody else set is not overwritten");
                TestKit.Ok(ReferenceEquals(ScreenGrab.GrabHook, someone), "it is still theirs");
                TestKit.Ok(PoeMouse.SendHook == null, "and the free one was not taken half-way");
                a.Stop();
                TestKit.Ok(ReferenceEquals(ScreenGrab.GrabHook, someone), "Stop does not take down somebody else's");
            }
            finally { Quiet(); }
        }

        private static void TheRealFlagsAreAsyncAndNoActivate()
        {
            uint hide = OverlayShield.HideFlags, show = OverlayShield.ShowFlags;
            TestKit.Ok((hide & 0x80) != 0 && (hide & 0x40) == 0, "hide hides and does not show");
            TestKit.Ok((show & 0x40) != 0 && (show & 0x80) == 0, "show shows and does not hide");
            uint both = 0x10 | 0x4000 | 0x1 | 0x2 | 0x4;    // NOACTIVATE ASYNC NOSIZE NOMOVE NOZORDER
            TestKit.Eq(hide & both, both, "hide: no activation, asynchronous, nothing else moves");
            TestKit.Eq(show & both, both, "show: no activation, asynchronous, nothing else moves");
            OverlayShield.Ops real = OverlayShield.Ops.Real();
            TestKit.Ok(real.Hide != null && real.Show != null && real.IsVisible != null && real.Flush != null
                && real.Now != null && real.Pause != null && real.Schedule != null,
                "the real operations are all there (none was called)");
        }

        // ---- proved out of the picture ---------------------------------------
        //
        // The whole of the blinking the owner reported: the party strip is
        // grabbed every couple of seconds and the waits inside a send re-grab
        // every 60 ms, and every one of those hid the overlay. A window the
        // probe proved absent from the program's own copies is left alone.

        private static void AGrabLeavesAProvedWindowAlone()
        {
            Fake fake = new Fake();
            OverlayShield s = Shield(fake, null);
            TestKit.Ok(!s.IsOutOfShot(One), "a window starts unproven");
            s.OutOfShot(One);
            TestKit.Ok(s.IsOutOfShot(One), "and the measurement's verdict is kept");

            int before = fake.Touched;
            s.OnGrab(new Rectangle(0, 0, 160, 900), false);
            s.OnGrab(new Rectangle(0, 0, 160, 900), true);
            TestKit.Eq(fake.Touched - before, 0, "the party strip: not one window operation");
            TestKit.Ok(fake.Shown(One), "the overlay stays up through the grab");
            TestKit.Eq(s.Depth, 0, "and nothing is held");
        }

        // The other half, and the dangerous one: SetWindowDisplayAffinity may
        // say true while the copy still contains the window, and then the
        // program would read its own text as the game's chat.
        private static void AnUnprovenWindowIsStillHiddenForEveryGrab()
        {
            Fake fake = new Fake();
            fake.PollsToHide = 2;
            OverlayShield s = Shield(fake, null);
            fake.Forget();

            s.OnGrab(new Rectangle(0, 0, 160, 900), false);
            TestKit.Eq(fake.Calls, "visible?1 hide1 visible?1 pause visible?1 pause visible?1 flush",
                "unproven: hide, ask until it is gone, then flush - exactly as before");
            TestKit.Ok(!fake.Shown(One), "the window is hidden when the copy starts");
            TestKit.Eq(s.Depth, 1, "the grab is held");
            s.OnGrab(new Rectangle(0, 0, 160, 900), true);
            TestKit.Eq(s.Depth, 0, "released");
        }

        private static void AClickHidesBothKinds()
        {
            Fake fake = new Fake();
            OverlayShield s = Shield(fake, null);
            fake.Window(Two);
            s.Register(Two, new Rectangle(0, 560, 702, 270));
            s.OutOfShot(One);
            fake.Forget();

            s.OnSend(60, 614, true, false);
            TestKit.Eq(fake.Count("hide1"), 1, "a click hides the window proved out of the picture");
            TestKit.Eq(fake.Count("hide2"), 1, "and the one that was not");
            TestKit.Ok(!fake.Shown(One) && !fake.Shown(Two), "both are gone before the click goes out");
            s.OnSend(60, 614, true, true);
            fake.Advance(OverlayShield.QuietMs);
            TestKit.Eq(fake.Count("show1"), 1, "both come back after the quiet period");
            TestKit.Eq(fake.Count("show2"), 1, "both come back after the quiet period");
            TestKit.Eq(s.Depth, 0, "released");
        }

        // A grab and a click, overlapping, over one proved and one unproven
        // window: the grab must leave the proved one alone and the count must
        // still come back to nothing.
        private static void TheCountIsRightWithBothKindsFromTwoThreads()
        {
            Fake fake = new Fake();
            OverlayShield s = Shield(fake, null);
            fake.Window(Two);
            s.Register(Two, new Rectangle(0, 560, 702, 270));
            s.OutOfShot(One);
            Rectangle strip = new Rectangle(0, 0, 1920, 1080);

            ManualResetEvent aIn = new ManualResetEvent(false), aGo = new ManualResetEvent(false), aOut = new ManualResetEvent(false);
            ManualResetEvent bIn = new ManualResetEvent(false), bGo = new ManualResetEvent(false), bOut = new ManualResetEvent(false);
            Thread a = new Thread(delegate() { s.OnGrab(strip, false); aIn.Set(); aGo.WaitOne(5000); s.OnGrab(strip, true); aOut.Set(); });
            Thread b = new Thread(delegate() { s.OnSend(60, 614, true, false); bIn.Set(); bGo.WaitOne(5000); s.OnSend(60, 614, true, true); bOut.Set(); });
            a.IsBackground = true;
            b.IsBackground = true;
            try
            {
                a.Start();
                TestKit.Ok(aIn.WaitOne(5000), "the grab got in");
                // Before the click: the grab alone has run, and it must have
                // left the proved window alone. Without this the hide count
                // below proves nothing - a window the grab hid is not hidden
                // twice, so the click's own hide would never show up as a second.
                TestKit.Ok(fake.Shown(One), "the grab left the proved window up");
                TestKit.Eq(fake.Count("hide1"), 0, "and never touched it");
                b.Start();
                TestKit.Ok(bIn.WaitOne(5000), "the click got in while the grab is inside");
                TestKit.Eq(s.Depth, 2, "two threads inside: the count says two");
                TestKit.Ok(!fake.Shown(Two), "the unproven window is hidden for both");
                TestKit.Ok(!fake.Shown(One), "the proved one is hidden too - the click wanted it gone");
                TestKit.Eq(fake.Count("hide1"), 1, "but only the click ever hid it, not the grab");

                aGo.Set();
                TestKit.Ok(aOut.WaitOne(5000), "the grab came out");
                TestKit.Eq(s.Depth, 1, "the click is still inside");
                bGo.Set();
                TestKit.Ok(bOut.WaitOne(5000), "the click came out");
                TestKit.Eq(s.Depth, 0, "and the count is back to nothing");
                fake.Advance(OverlayShield.QuietMs);
                TestKit.Ok(fake.Shown(One) && fake.Shown(Two), "both windows are back up");
            }
            finally
            {
                aGo.Set();
                bGo.Set();
                a.Join(5000);
                b.Join(5000);
            }
        }

        // Update runs twice a second off Refresh. A verdict dropped there would
        // never be taken again - the probe runs once, at Show.
        private static void TheVerdictSurvivesAMove()
        {
            Fake fake = new Fake();
            OverlayShield s = Shield(fake, null);
            s.OutOfShot(One);
            s.Update(One, new Rectangle(0, 300, 702, 270));
            TestKit.Ok(s.IsOutOfShot(One), "moved: still proved out of the picture");
            int before = fake.Touched;
            s.OnGrab(new Rectangle(0, 0, 160, 900), false);
            s.OnGrab(new Rectangle(0, 0, 160, 900), true);
            TestKit.Eq(fake.Touched - before, 0, "and a grab over its new place leaves it alone");

            s.Register(One, new Rectangle(0, 400, 702, 270));
            TestKit.Ok(s.IsOutOfShot(One), "registering the same window again keeps the verdict");
            s.Unregister(One);
            s.Register(One, Default);
            TestKit.Ok(!s.IsOutOfShot(One), "a window registered afresh is unproven until measured");
        }

        // ---- the capture probe ------------------------------------------------

        // The four copies the probe takes, in the order it takes them: the
        // window up and not excluded, the background twice, the window up and
        // excluded. Each is "how many pixels differ from a plain background".
        private sealed class Shots
        {
            private readonly List<byte[]> queue = new List<byte[]>();
            public int Taken;
            public Rectangle Last;

            public void Add(byte[] shot) { queue.Add(shot); }

            public byte[] Next(Rectangle r)
            {
                Last = r;
                byte[] shot = Taken < queue.Count ? queue[Taken] : null;
                Taken++;
                return shot;
            }
        }

        private const int Cells = 400;

        // A copy of Cells pixels of which the first `changed` stand out: against
        // Field(0) that is exactly `changed` pixels apart.
        private static byte[] Field(int changed)
        {
            byte[] shot = new byte[Cells];
            for (int i = 0; i < changed && i < Cells; i++) shot[i] = 200;
            return shot;
        }

        private sealed class Affinity
        {
            public bool PlainAnswers = true;
            public bool ExcludeAnswers = true;
            public int Plains, Excludes;
            public string Order = "";

            public bool Plain(IntPtr h) { Plains++; Order += "plain "; return PlainAnswers; }
            public bool Exclude(IntPtr h) { Excludes++; Order += "exclude "; return ExcludeAnswers; }
        }

        private static CaptureProbe Probing(Fake fake, Affinity affinity, Shots shots)
        {
            fake.Owner = Thread.CurrentThread;      // on the window's own thread a hide lands at once
            fake.Window(One);
            return new CaptureProbe(fake.Ops(), affinity.Plain, affinity.Exclude, shots.Next);
        }

        private static readonly Rectangle Patch = new Rectangle(0, 560, 20, 20);

        private static void TheProbeBelievesAMeasuredDisappearance()
        {
            Fake fake = new Fake();
            Affinity affinity = new Affinity();
            Shots shots = new Shots();
            shots.Add(Field(200));      // A: the window shows up strongly
            shots.Add(Field(0));        // B1: the background
            shots.Add(Field(0));        // B2: and it is not moving
            shots.Add(Field(10));       // C: excluded, all but gone
            string why;
            bool proven = Probing(fake, affinity, shots).Proven(One, Patch, out why);

            TestKit.Check(proven, "control 200, noise 0, excluded 10: proved out of the picture", why);
            TestKit.Eq(shots.Taken, 4, "four copies: window, background, background, window excluded");
            TestKit.Eq(shots.Last, Patch, "of the window's own place on the screen");
            TestKit.Eq(why, "в снимке 10 против 200 (шум 0, всего 400)", "and says what it measured");
            TestKit.Ok(affinity.Order.StartsWith("plain ", StringComparison.Ordinal),
                "the positive control comes first: the exclusion is taken off");
            TestKit.Ok(fake.Shown(One), "the window is back up");
            TestKit.Eq(fake.Count("flush"), 4, "a flush before every copy");
        }

        // The verification's own test, and the reason it exists: the API says
        // true and the window is still in the copy.
        private static void TheProbeRefusesWhateverTheApiSays()
        {
            string[] names = { "still in the shot", "no control", "the screen itself moving", "no exclusion to take off" };
            for (int i = 0; i < names.Length; i++)
            {
                Fake fake = new Fake();
                Affinity affinity = new Affinity();
                Shots shots = new Shots();
                if (i == 0) { shots.Add(Field(200)); shots.Add(Field(0)); shots.Add(Field(0)); shots.Add(Field(200)); }
                if (i == 1) { shots.Add(Field(10)); shots.Add(Field(0)); shots.Add(Field(0)); shots.Add(Field(0)); }
                if (i == 2) { shots.Add(Field(200)); shots.Add(Field(0)); shots.Add(Field(100)); shots.Add(Field(0)); }
                if (i == 3) { affinity.PlainAnswers = false; }

                string why;
                bool proven = Probing(fake, affinity, shots).Proven(One, Patch, out why);
                TestKit.Check(!proven, names[i] + ": not proved, so grabs go on hiding it", why);
                TestKit.Ok(why.Length > 0, names[i] + ": and the journal is told why (" + why + ")");
                TestKit.Ok(fake.Shown(One), names[i] + ": the window is back up all the same");
                TestKit.Ok(affinity.Excludes > 0, names[i] + ": and left excluded, which costs nothing");
            }

            // The exclusion accepted by the window manager is not the verdict.
            Fake lying = new Fake();
            Affinity says = new Affinity();
            Shots seen = new Shots();
            seen.Add(Field(200));
            seen.Add(Field(0));
            seen.Add(Field(0));
            seen.Add(Field(200));       // excluded, and every bit as visible
            string said;
            bool believed = Probing(lying, says, seen).Proven(One, Patch, out said);
            TestKit.Ok(says.ExcludeAnswers && !believed,
                "SetWindowDisplayAffinity answering true does not make it true");
            TestKit.Eq(said, "окно всё ещё в снимке: 200 против 200", "the measurement is what answers");
        }

        private static void TheProbeNeverThrowsAndPutsTheExclusionBack()
        {
            string[] ops = { "hide", "show", "visible?", "flush" };
            for (int i = 0; i < ops.Length; i++)
            {
                Fake fake = new Fake();
                Affinity affinity = new Affinity();
                Shots shots = new Shots();
                shots.Add(Field(200));
                shots.Add(Field(0));
                shots.Add(Field(0));
                shots.Add(Field(10));
                CaptureProbe probe = Probing(fake, affinity, shots);
                fake.ThrowOn = ops[i];

                string why = null;
                bool proven = true;
                string threw = Thrown(delegate { proven = probe.Proven(One, Patch, out why); });
                fake.ThrowOn = null;
                TestKit.Eq(threw, "", "only " + ops[i] + " throwing: nothing comes out of the probe");
                TestKit.Ok(!proven, "only " + ops[i] + " throwing: and nothing is proved");
                TestKit.Ok(why != null && why.Length > 0, "only " + ops[i] + " throwing: the fault is the reason");
                TestKit.Ok(affinity.Excludes > 0, "only " + ops[i] + " throwing: the exclusion is put back");
            }

            // A sampler that answers nothing is a refusal, not a disappearance.
            Fake blind = new Fake();
            Affinity affinity2 = new Affinity();
            Shots nothing = new Shots();
            string said;
            TestKit.Ok(!Probing(blind, affinity2, nothing).Proven(One, Patch, out said),
                "no copy came back: not proved");
            TestKit.Eq(said, "снимки не сравнить", "and it says so");
            TestKit.Ok(blind.Shown(One), "the window is up");

            Fake tiny = new Fake();
            Affinity affinity3 = new Affinity();
            TestKit.Ok(!Probing(tiny, affinity3, new Shots()).Proven(One, Rectangle.Empty, out said),
                "a window with no place on the screen: not proved");
            TestKit.Eq(said, "окну негде быть на экране", "and nothing was touched to find out");
            TestKit.Eq(affinity3.Plains, 0, "not even the affinity");
        }

        private static void TheOnThreadFlagsAreSynchronous()
        {
            OverlayShield.Ops here = OverlayShield.Ops.Here();
            TestKit.Ok(here.Hide != null && here.Show != null && here.IsVisible != null && here.Flush != null
                && here.Now != null && here.Pause != null && here.Schedule != null,
                "the on-thread operations are all there (none was called)");
            TestKit.Ok((OverlayShield.HideFlags & 0x4000) != 0 && (OverlayShield.ShowFlags & 0x4000) != 0,
                "the shield's own flags stay asynchronous: it works off the window's thread");
        }

        // Asked about no window at all, the native call must refuse, not throw.
        private static void ExcludeFromCaptureRefusesNoWindow()
        {
            bool got = true;
            string threw = Thrown(delegate { got = OverlayShield.TryExcludeFromCapture(IntPtr.Zero); });
            TestKit.Eq(threw, "", "TryExcludeFromCapture on no window does not throw");
            TestKit.Ok(!got, "and says false");
        }
    }
}
