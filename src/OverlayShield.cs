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
    // A window whose absence from the program's own copies has been MEASURED
    // (CaptureProbe, recorded by OutOfShot) is left alone by grabs: the owner
    // saw the overlay blink away every couple of seconds and vanish for the
    // whole of a send, because the party strip is grabbed every ~2 s and the
    // waits inside a send re-grab every 60 ms. Clicks hide it regardless - the
    // exclusion is about the picture and says nothing about the mouse.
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
        private const uint WDA_NONE = 0x0;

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

            public static Ops Real() { return Make(true); }

            /// <summary>The same operations for a caller running ON the window's own thread, as
            /// the capture probe does. SWP_ASYNCWINDOWPOS posts the hide to that thread, so a
            /// waiter sleeping on it would wait for a message only it could pump: synchronous
            /// here, and the hide has happened by the time the call returns.</summary>
            public static Ops Here() { return Make(false); }

            private static Ops Make(bool async)
            {
                uint hide = async ? HideFlags : HideFlags & ~SWP_ASYNCWINDOWPOS;
                uint show = async ? ShowFlags : ShowFlags & ~SWP_ASYNCWINDOWPOS;
                Later later = new Later();
                return new Ops(
                    delegate(IntPtr h) { Place(h, hide); },
                    delegate(IntPtr h) { Place(h, show); },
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
            // Proved by CaptureProbe to be absent from a CopyFromScreen of its
            // own place on the screen. Grabs then leave it alone; clicks never do.
            public readonly bool OutOfShot;

            public Entry(IntPtr handle, Rectangle bounds, bool outOfShot)
            {
                Handle = handle;
                Bounds = bounds;
                OutOfShot = outOfShot;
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

        // The switch over all windows at once: false and no grab hides anything.
        // The per-window verdict is OutOfShot, which is the one the measurement
        // writes. Clicks always hide, whichever of the two says what.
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
                next[at < 0 ? now.Length : at] =
                    new Entry(hwnd, bounds, at >= 0 && now[at].OutOfShot);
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
                // The verdict survives a move: Update runs twice a second off
                // Refresh, and a verdict reset there would never be taken again.
                next[at] = new Entry(hwnd, bounds, now[at].OutOfShot);
                windows = next;
            }
        }

        /// <summary>Records that a live measurement proved this window absent from the program's
        /// own screen copies (CaptureProbe). From then on a grab that hits it leaves it alone -
        /// which is the whole of the blinking the owner sees. A click still hides it: the exclusion
        /// is about the picture, and says nothing about which window takes the mouse.</summary>
        public void OutOfShot(IntPtr hwnd)
        {
            lock (registryGate)
            {
                Entry[] now = windows;
                int at = IndexOf(now, hwnd);
                if (at < 0 || now[at].OutOfShot) return;
                Entry[] next = (Entry[])now.Clone();
                next[at] = new Entry(hwnd, now[at].Bounds, true);
                windows = next;
            }
        }

        public bool IsOutOfShot(IntPtr hwnd)
        {
            Entry[] now = windows;
            int at = IndexOf(now, hwnd);
            return at >= 0 && now[at].OutOfShot;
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
            if (!grabsNeedHiding || !Hits(windows, r, false)) return;
            Hold(r, false, "спрятал для снимка " + r.X + "," + r.Y + "," + r.Width + "," + r.Height);
        }

        // A bare move (the cursor going back) leaves the window alone.
        internal void OnSend(int x, int y, bool click, bool done)
        {
            if (done) { Release(); return; }
            if (!click) return;
            Rectangle point = new Rectangle(x, y, 1, 1);
            if (!Hits(windows, point, true)) return;
            Hold(point, true, "спрятал для клика " + x + "," + y);
        }

        // A window proved out of the picture is still under the mouse, so a
        // click counts it as a hit and a grab does not.
        private static bool Hits(Entry[] list, Rectangle r, bool click)
        {
            for (int i = 0; i < list.Length; i++) if (Concerned(list[i], r, click)) return true;
            return false;
        }

        private static bool Concerned(Entry e, Rectangle r, bool click)
        {
            if (!click && e.OutOfShot) return false;
            return e.Bounds.IntersectsWith(r);
        }

        // ---- hiding and showing ---------------------------------------------------

        // The gate is never held while waiting: the window's own thread grabs
        // too (calibration), and locked out it could not take the hide we wait for.
        private void Hold(Rectangle r, bool click, string what)
        {
            heldHere.Value++;
            Interlocked.Increment(ref depth);
            int start = SafeNow();
            Interlocked.Exchange(ref lastEvent, start);
            List<IntPtr> landing;
            lock (gate) landing = Landing(r, start, click);
            if (landing.Count > 0) WaitFor(landing, true, start);
            List<IntPtr> up;
            lock (gate) up = HideHit(r, landing, click);
            if (up.Count == 0) return;
            WaitFor(up, false, start);
            Try(ops.Flush, "flush");
            Say(what);
        }

        // Hit windows with a show of ours still in flight: until the window's
        // thread takes it they read as hidden, yet are about to come back.
        private List<IntPtr> Landing(Rectangle r, int now, bool click)
        {
            List<IntPtr> found = new List<IntPtr>();
            if (showing.Count == 0) return found;
            Entry[] list = windows;
            for (int i = 0; i < list.Length; i++)
            {
                IntPtr h = list[i].Handle;
                int posted;
                if (!Concerned(list[i], r, click) || !showing.TryGetValue(h, out posted)) continue;
                if (now - posted < LandMs) found.Add(h);
                else showing.Remove(h);
            }
            return found;
        }

        // Hides every hit window that is up and returns them. One we hid
        // already is hidden again if still up: harmless off its thread, and on
        // its own thread the hide lands at once. A landing one is ours even if
        // its show never landed: the hide queues behind it.
        private List<IntPtr> HideHit(Rectangle r, List<IntPtr> landing, bool click)
        {
            List<IntPtr> up = new List<IntPtr>();
            Entry[] list = windows;
            for (int i = 0; i < list.Length; i++)
            {
                IntPtr h = list[i].Handle;
                if (!Concerned(list[i], r, click)) continue;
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

        // Windows 10 2004 and newer can keep a window out of screen captures.
        // The call saying true proves nothing about THIS program's grab, which
        // is a BitBlt of the screen DC through Graphics.CopyFromScreen - so the
        // answer is never believed on its own: CaptureProbe measures it, and
        // only OutOfShot lets a grab leave the window alone.
        public static bool TryExcludeFromCapture(IntPtr hwnd)
        {
            try { return SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE); }
            catch (Exception) { return false; }    // no such entry point: an old Windows
        }

        // Back to an ordinary window, which is what the probe's positive
        // control needs: a capture that DOES contain the window.
        public static bool TryPlainCapture(IntPtr hwnd)
        {
            try { return SetWindowDisplayAffinity(hwnd, WDA_NONE); }
            catch (Exception) { return false; }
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

    /// <summary>Does the program's own kind of screen copy actually leave an excluded window out?
    ///
    /// SetWindowDisplayAffinity returning true says the flag was accepted, not that THIS program's
    /// grab - a BitBlt of the screen DC through Graphics.CopyFromScreen - stops seeing the window.
    /// Believing the flag and then not hiding would put the overlay's own text inside the strip the
    /// program reads chat from, and the program would act on words it wrote itself. So the flag is
    /// measured instead, with its own positive control, and the verdict is what the shield stores.
    ///
    /// Three copies of the window's own place on the screen, in order:
    ///   A  - the window up and NOT excluded: the capture must contain it;
    ///   B1 - the window hidden: the background alone, taken twice (B2) to measure how much the
    ///        screen changes on its own, because behind the overlay sits a game that animates;
    ///   C  - the window up and excluded.
    /// control = how far A is from B1: how much the window changes a capture when nothing hides it.
    /// noise   = how far B1 is from B2: the screen's own churn between two copies.
    /// test    = how far C is from B1: how much the window changes a capture while excluded.
    ///
    /// Proven only when the control is worth something (the window really does show up), the noise
    /// is small against it (what the control measured was the window and not the game moving), and
    /// the test is a quarter of the control or less (excluded, the window is all but gone). Every
    /// other outcome - including every exception - is "not proven", and not proven means the shield
    /// goes on hiding exactly as before. The dangerous verdict is the one that needs all three.
    ///
    /// Runs once, on the UI thread, BEFORE the window is registered with the shield, so no grab of
    /// another thread can be hiding the same window while it measures.</summary>
    internal sealed class CaptureProbe
    {
        private readonly OverlayShield.Ops ops;
        private readonly Func<IntPtr, bool> plain;
        private readonly Func<IntPtr, bool> exclude;
        private readonly Func<Rectangle, byte[]> sample;    // the program's own grab, grey, or null

        public const int Step = 8;          // a pixel further than this from its pair has changed

        public CaptureProbe(OverlayShield.Ops ops, Func<IntPtr, bool> plain, Func<IntPtr, bool> exclude,
                            Func<Rectangle, byte[]> sample)
        {
            this.ops = ops;
            this.plain = plain;
            this.exclude = exclude;
            this.sample = sample;
        }

        public bool Proven(IntPtr hwnd, Rectangle at, out string why)
        {
            bool hid = false;
            why = "";
            try
            {
                if (at.Width <= 0 || at.Height <= 0) { why = "окну негде быть на экране"; return false; }
                if (!plain(hwnd)) { why = "исключение не снялось - нечем мерить"; return false; }
                ops.Flush();
                byte[] a = sample(at);

                ops.Hide(hwnd);
                hid = true;
                if (!Settled(hwnd, false)) { why = "окно не спряталось"; return false; }
                ops.Flush();
                byte[] b1 = sample(at);
                ops.Flush();
                byte[] b2 = sample(at);
                if (!Comparable(a, b1) || !Comparable(b1, b2)) { why = "снимки не сравнить"; return false; }

                int cells = a.Length;
                int control = Apart(a, b1), noise = Apart(b1, b2);
                if (control * 8 < cells)
                {
                    why = "окна не видно и в обычном снимке: " + control + " из " + cells;
                    return false;
                }
                if (noise * 4 > control)
                {
                    why = "экран сам меняется: шум " + noise + " против " + control;
                    return false;
                }

                if (!exclude(hwnd)) { why = "исключение не включилось"; return false; }
                ops.Show(hwnd);
                hid = false;
                if (!Settled(hwnd, true)) { why = "окно не вернулось"; return false; }
                ops.Flush();
                byte[] c = sample(at);
                if (!Comparable(c, b1)) { why = "снимки не сравнить"; return false; }
                int test = Apart(c, b1);
                if (test * 4 > control)
                {
                    why = "окно всё ещё в снимке: " + test + " против " + control;
                    return false;
                }
                why = "в снимке " + test + " против " + control + " (шум " + noise + ", всего " + cells + ")";
                return true;
            }
            catch (Exception ex)
            {
                why = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
            finally
            {
                // However it ended, the window is excluded again (harmless even
                // when it changes nothing) and back up: a probe must not be the
                // reason the owner's overlay stayed hidden.
                try { exclude(hwnd); }
                catch (Exception) { }
                if (hid)
                {
                    try { ops.Show(hwnd); }
                    catch (Exception) { }
                }
            }
        }

        // Pixels that moved by more than Step between the two copies.
        public static int Apart(byte[] x, byte[] y)
        {
            int n = 0;
            for (int i = 0; i < x.Length; i++)
            {
                int d = x[i] - y[i];
                if (d < 0) d = -d;
                if (d > Step) n++;
            }
            return n;
        }

        private static bool Comparable(byte[] x, byte[] y)
        {
            return x != null && y != null && x.Length == y.Length && x.Length > 0;
        }

        // Waits on the window itself, not on a guessed sleep, and gives up on
        // the same budget a grab's own wait uses.
        private bool Settled(IntPtr hwnd, bool want)
        {
            for (int i = 0; i * OverlayShield.StepMs < OverlayShield.HideWaitMs; i++)
            {
                if (ops.IsVisible(hwnd) == want) return true;
                ops.Pause(OverlayShield.StepMs);
            }
            return ops.IsVisible(hwnd) == want;
        }
    }
}
