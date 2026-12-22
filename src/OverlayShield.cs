using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

namespace PoeChatMacro
{
    // Keeps the overlay windows out of the program's own screen grabs and out
    // from under its own clicks.
    //
    // It listens on the seam in ScreenGrab and PoeMouse. A grab or a click
    // that misses every window returns at once: one handover is dozens of
    // grabs, and the party strip goes every two seconds. One that hits hides
    // the windows it hits, waits until they are really gone (the hide is
    // asynchronous, so the grabbing thread never waits on the UI thread), and
    // flushes the compositor once so the copy does not catch the last frame.
    // No lock is held while waiting, so the UI thread's own grabs get through.
    //
    // The windows come back only after a quiet spell with nobody inside:
    // a series of grabs would otherwise flicker, and a click has to be taken
    // by the game before the window is back under that point. Two threads
    // may be inside at once, so it is a count, not a flag.
    //
    // Nothing here throws: the count must stay right whatever the window
    // operations do, and a fault is journaled, not thrown.
    internal sealed class OverlayShield
    {
        public const int HideWaitMs = 250;
        public const int StepMs = 5;
        public const int QuietMs = 300;
        public const int LogEveryMs = 5000;
        public const int LandMs = 1000;     // a show of ours not seen by then is the owner's business again

        private const uint SWP_NOSIZE = 0x1;
        private const uint SWP_NOMOVE = 0x2;
        private const uint SWP_NOZORDER = 0x4;
        private const uint SWP_NOACTIVATE = 0x10;
        private const uint SWP_SHOWWINDOW = 0x40;
        private const uint SWP_HIDEWINDOW = 0x80;
        private const uint SWP_ASYNCWINDOWPOS = 0x4000;
        private const uint Quietly = SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_ASYNCWINDOWPOS;
        internal const uint HideFlags = SWP_HIDEWINDOW | Quietly;
        internal const uint ShowFlags = SWP_SHOWWINDOW | Quietly;
        private const uint WDA_EXCLUDEFROMCAPTURE = 0x11;

        // The window operations, injected so the tests run on fakes.
        internal sealed class Ops
        {
            public readonly Action<IntPtr> Hide;
            public readonly Action<IntPtr> Show;
            public readonly Func<IntPtr, bool> IsVisible;
            public readonly Action Flush;
            public readonly Func<int> Now;              // milliseconds, wrapping
            public readonly Action<int> Pause;          // one polling step
            public readonly Action<int, Action> Schedule;

            public Ops(Action<IntPtr> hide, Action<IntPtr> show, Func<IntPtr, bool> isVisible, Action flush,
                       Func<int> now, Action<int> pause, Action<int, Action> schedule)
            {
                Hide = hide;
                Show = show;
                IsVisible = isVisible;
                Flush = flush;
                Now = now;
                Pause = pause;
                Schedule = schedule;
            }

            public static Ops Real()
            {
                Later later = new Later();
                return new Ops(
                    delegate(IntPtr h) { Place(h, HideFlags); },
                    delegate(IntPtr h) { Place(h, ShowFlags); },
                    delegate(IntPtr h) { return IsWindowVisible(h); },
                    delegate { DwmFlush(); },       // fails only with composition off: nothing to wait for
                    delegate { return Environment.TickCount; },
                    delegate(int ms) { Thread.Sleep(ms); },
                    later.Run);
            }

            private static void Place(IntPtr h, uint flags)
            {
                if (!SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, flags))
                    throw new System.ComponentModel.Win32Exception();
            }
        }

        // One timer, re-armed by every call: only the latest request matters.
        private sealed class Later
        {
            private readonly object gate = new object();
            private Timer timer;
            private Action next;

            public void Run(int ms, Action what)
            {
                lock (gate)
                {
                    next = what;
                    if (timer == null) timer = new Timer(Fire, null, Timeout.Infinite, Timeout.Infinite);
                    timer.Change(Math.Max(ms, 0), Timeout.Infinite);
                }
            }

            private void Fire(object state)
            {
                Action what;
                lock (gate) what = next;
                if (what != null) what();       // CheckQuiet never throws
            }
        }

        private struct Entry
        {
            public readonly IntPtr Handle;
            public readonly Rectangle Bounds;

            public Entry(IntPtr handle, Rectangle bounds)
            {
                Handle = handle;
                Bounds = bounds;
            }
        }

        // Which of a thread's afters belong to a before that held something,
        // per shield: an after meant for a stopped shield must not count here.
        private readonly ThreadLocal<int> heldHere = new ThreadLocal<int>();

        private readonly Ops ops;
        private readonly Action<string> log;
        private readonly Action<Rectangle, bool> onGrab;
        private readonly Action<int, int, bool, bool> onSend;
        private readonly Action checkQuiet;
        private readonly object gate = new object();            // hiding and showing
        private readonly object registryGate = new object();    // writers of windows
        private readonly object logGate = new object();
        private readonly List<IntPtr> hidden = new List<IntPtr>();
        private readonly Dictionary<IntPtr, int> showing = new Dictionary<IntPtr, int>();  // our shows, when posted

        private volatile Entry[] windows = new Entry[0];
        private volatile bool grabsNeedHiding = true;
        private volatile string lastFault = "";
        private int depth;
        private int lastEvent;
        private int lastLog, lastFaultLog;
        private bool logged, faultLogged;

        public OverlayShield(Ops ops, Action<string> log)
        {
            this.ops = ops;
            this.log = log;
            onGrab = OnGrab;
            onSend = OnSend;
            checkQuiet = CheckQuiet;
        }

        // False once a live check proves capture exclusion keeps the window
        // out of CopyFromScreen; then grabs leave it be. Clicks always hide.
        public bool GrabsNeedHiding
        {
            get { return grabsNeedHiding; }
            set { grabsNeedHiding = value; }
        }

        public int Depth { get { return Thread.VolatileRead(ref depth); } }
        public string LastFault { get { return lastFault; } }

        // ---- the registry (UI thread) ----------------------------------------

        public void Register(IntPtr hwnd, Rectangle bounds)
        {
            lock (registryGate)
            {
                Entry[] now = windows;
                int at = IndexOf(now, hwnd);
                Entry[] next = new Entry[at < 0 ? now.Length + 1 : now.Length];
                Array.Copy(now, next, now.Length);
                next[at < 0 ? now.Length : at] = new Entry(hwnd, bounds);
                windows = next;
            }
        }

        public void Update(IntPtr hwnd, Rectangle bounds)
        {
            lock (registryGate)
            {
                Entry[] now = windows;
                int at = IndexOf(now, hwnd);
                if (at < 0) return;
                Entry[] next = (Entry[])now.Clone();
                next[at] = new Entry(hwnd, bounds);
                windows = next;
            }
        }

        // A window hidden here and unregistered meanwhile is not shown back.
        public void Unregister(IntPtr hwnd)
        {
            lock (registryGate)
            {
                Entry[] now = windows;
                int at = IndexOf(now, hwnd);
                if (at < 0) return;
                Entry[] next = new Entry[now.Length - 1];
                Array.Copy(now, 0, next, 0, at);
                Array.Copy(now, at + 1, next, at, now.Length - at - 1);
                windows = next;
            }
        }

        private static int IndexOf(Entry[] list, IntPtr hwnd)
        {
            for (int i = 0; i < list.Length; i++) if (list[i].Handle == hwnd) return i;
            return -1;
        }

        // ---- the hooks ---------------------------------------------------------

        // Takes both seam hooks, or neither if somebody already holds one.
        public bool Start()
        {
            if (ScreenGrab.GrabHook != null || PoeMouse.SendHook != null) return false;
            ScreenGrab.GrabHook = onGrab;
            PoeMouse.SendHook = onSend;
            return true;
        }

        public void Stop()
        {
            if (ReferenceEquals(ScreenGrab.GrabHook, onGrab)) ScreenGrab.GrabHook = null;
            if (ReferenceEquals(PoeMouse.SendHook, onSend)) PoeMouse.SendHook = null;
        }

        internal void OnGrab(Rectangle r, bool done)
        {
            if (done) { Release(); return; }
            if (!grabsNeedHiding || !Hits(windows, r)) return;
            Hold(r, "спрятал для снимка " + r.X + "," + r.Y + "," + r.Width + "," + r.Height);
        }

        // A bare move (the cursor going back) leaves the window alone.
        internal void OnSend(int x, int y, bool click, bool done)
        {
            if (done) { Release(); return; }
            if (!click) return;
            Rectangle point = new Rectangle(x, y, 1, 1);
            if (!Hits(windows, point)) return;
            Hold(point, "спрятал для клика " + x + "," + y);
        }

        private static bool Hits(Entry[] list, Rectangle r)
        {
            for (int i = 0; i < list.Length; i++) if (list[i].Bounds.IntersectsWith(r)) return true;
            return false;
        }

        // ---- hiding and showing ---------------------------------------------------

        // The gate is never held while waiting: the window's own thread grabs
        // too (calibration), and locked out it could not take the hide we wait for.
        private void Hold(Rectangle r, string what)
        {
            heldHere.Value++;
            Interlocked.Increment(ref depth);
            int start = SafeNow();
            Interlocked.Exchange(ref lastEvent, start);
            List<IntPtr> landing;
            lock (gate) landing = Landing(r, start);
            if (landing.Count > 0) WaitFor(landing, true, start);
            List<IntPtr> up;
            lock (gate) up = HideHit(r, landing);
            if (up.Count == 0) return;
            WaitFor(up, false, start);
            Try(ops.Flush, "flush");
            Say(what);
        }

        // Hit windows with a show of ours still in flight: until the window's
        // thread takes it they read as hidden, yet are about to come back.
        private List<IntPtr> Landing(Rectangle r, int now)
        {
            List<IntPtr> found = new List<IntPtr>();
            if (showing.Count == 0) return found;
            Entry[] list = windows;
            for (int i = 0; i < list.Length; i++)
            {
                IntPtr h = list[i].Handle;
                int posted;
                if (!list[i].Bounds.IntersectsWith(r) || !showing.TryGetValue(h, out posted)) continue;
                if (now - posted < LandMs) found.Add(h);
                else showing.Remove(h);
            }
            return found;
        }

        // Hides every hit window that is up and returns them. One we hid
        // already is hidden again if still up: harmless off its thread, and on
        // its own thread the hide lands at once. A landing one is ours even if
        // its show never landed: the hide queues behind it.
        private List<IntPtr> HideHit(Rectangle r, List<IntPtr> landing)
        {
            List<IntPtr> up = new List<IntPtr>();
            Entry[] list = windows;
            for (int i = 0; i < list.Length; i++)
            {
                IntPtr h = list[i].Handle;
                if (!list[i].Bounds.IntersectsWith(r)) continue;
                bool claimed = landing.Contains(h);
                if (claimed) showing.Remove(h);
                if (!Visible(h, false) && !claimed) continue;   // gone, or hidden by its owner: not ours
                try
                {
                    ops.Hide(h);
                    if (!hidden.Contains(h)) hidden.Add(h);
                    up.Add(h);
                }
                catch (Exception ex) { Complain("hide", ex); }
            }
            return up;
        }

        // Polls the observable condition, bounded by the clock and by a step
        // count, so a broken clock cannot keep the grab waiting for ever.
        private void WaitFor(List<IntPtr> list, bool shown, int start)
        {
            for (int i = 0; ; i++)
            {
                if (shown ? AllVisible(list) : !AnyVisible(list)) return;
                if (SafeNow() - start >= HideWaitMs || i * StepMs >= HideWaitMs)
                {
                    string state = shown ? "still hidden" : "still visible";
                    Complain(shown ? "show" : "hide", new TimeoutException("window " + state + " after " + HideWaitMs + " ms"));
                    return;
                }
                Try(delegate { ops.Pause(StepMs); }, "pause");
            }
        }

        private bool AnyVisible(List<IntPtr> list)
        {
            for (int i = 0; i < list.Count; i++) if (Visible(list[i], false)) return true;
            return false;
        }

        private bool AllVisible(List<IntPtr> list)
        {
            for (int i = 0; i < list.Count; i++) if (!Visible(list[i], true)) return false;
            return true;
        }

        private void Release()
        {
            if (heldHere.Value <= 0) return;
            heldHere.Value--;
            Interlocked.Exchange(ref lastEvent, SafeNow());
            Interlocked.Decrement(ref depth);
            try { ops.Schedule(QuietMs, checkQuiet); }
            catch (Exception ex) { Complain("schedule", ex); }
        }

        // Runs on the timer: shows the windows back once nobody is inside and
        // nothing has happened for QuietMs; otherwise looks again later.
        private void CheckQuiet()
        {
            try
            {
                lock (gate)
                {
                    if (hidden.Count == 0 || Depth > 0) return;
                    int now = SafeNow();
                    int since = now - Thread.VolatileRead(ref lastEvent);
                    if (since >= 0 && since < QuietMs)
                    {
                        ops.Schedule(QuietMs - since, checkQuiet);
                        return;
                    }
                    // A window that failed to come back stays on the list and
                    // is tried again: dropped, it would stay hidden for good.
                    Entry[] list = windows;
                    List<IntPtr> stuck = new List<IntPtr>();
                    for (int i = 0; i < hidden.Count; i++)
                    {
                        IntPtr h = hidden[i];
                        if (IndexOf(list, h) < 0) continue;
                        try
                        {
                            ops.Show(h);
                            showing[h] = now;       // in flight until the window's thread takes it
                        }
                        catch (Exception ex)
                        {
                            Complain("show", ex);
                            stuck.Add(h);
                        }
                    }
                    hidden.Clear();
                    hidden.AddRange(stuck);
                    if (stuck.Count > 0) ops.Schedule(QuietMs, checkQuiet);
                }
            }
            catch (Exception ex) { Complain("quiet", ex); }
        }

        private bool Visible(IntPtr h, bool ifUnknown)
        {
            try { return ops.IsVisible(h); }
            catch (Exception ex)
            {
                Complain("visible", ex);
                return ifUnknown;
            }
        }

        private int SafeNow()
        {
            try { return ops.Now(); }
            catch (Exception ex)
            {
                Complain("clock", ex);
                return 0;
            }
        }

        private void Try(Action act, string what)
        {
            try { act(); }
            catch (Exception ex) { Complain(what, ex); }
        }

        // ---- the journal -------------------------------------------------------

        private void Say(string line)
        {
            if (Due(ref lastLog, ref logged)) Write(line);
        }

        private void Complain(string what, Exception ex)
        {
            lastFault = what + ": " + ex.GetType().Name + ": " + ex.Message;
            if (Due(ref lastFaultLog, ref faultLogged)) Write("щит: сбой " + lastFault);
        }

        // At most one line every LogEveryMs per kind. Reads the clock directly:
        // SafeNow would complain about a broken clock from inside Complain.
        private bool Due(ref int last, ref bool ever)
        {
            int now;
            try { now = ops.Now(); }
            catch (Exception) { now = 0; }
            lock (logGate)
            {
                if (ever && now - last < LogEveryMs) return false;
                ever = true;
                last = now;
                return true;
            }
        }

        private void Write(string line)
        {
            Action<string> sink = log;
            if (sink == null) return;
            try { sink(line); }
            catch (Exception ex) { lastFault = "journal: " + ex.GetType().Name + ": " + ex.Message; }
        }

        // ---- native ------------------------------------------------------------

        // An experiment for later: Windows 10 2004 and newer can keep a window
        // out of screen captures. Whether that covers CopyFromScreen has to be
        // proved live before GrabsNeedHiding may be turned off.
        public static bool TryExcludeFromCapture(IntPtr hwnd)
        {
            try { return SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE); }
            catch (Exception) { return false; }    // no such entry point: an old Windows
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);

        [DllImport("dwmapi.dll")]
        private static extern int DwmFlush();
    }
}
