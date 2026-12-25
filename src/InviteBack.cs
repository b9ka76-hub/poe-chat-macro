using System;
using System.Runtime.InteropServices;

namespace PoeChatMacro
{
    // Moving and clicking the real mouse. This is the only place in the whole
    // program that touches the cursor, and it is the part that can do visible
    // damage if it is wrong, so it does nothing clever: absolute coordinates,
    // one button at a time, and a reason string instead of an exception.
    //
    // ToAbsolute is pure and is where the arithmetic lives, because it is the
    // only piece that can be tested without a desktop.
    internal static class PoeMouse
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        // The same 40-byte explicit layout PoeInput uses, with the mouse
        // payload at the same offset as its keyboard one - one struct shape
        // for the whole program, not two that have to agree.
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        private struct INPUT
        {
            [FieldOffset(0)] public uint type;
            [FieldOffset(8)] public MOUSEINPUT mi;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT p);

        private const uint INPUT_MOUSE = 0;
        private const uint MOUSEEVENTF_MOVE = 0x0001;
        private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;

        // SendInput's absolute range is 0..65535 across the whole screen, and
        // the last pixel is the last step - hence span - 1. A span of 0 or 1
        // would divide by zero or by nothing, so both answer 0.
        public static int ToAbsolute(int pixel, int span)
        {
            if (span <= 1) return 0;
            if (pixel < 0) pixel = 0;
            if (pixel > span - 1) pixel = span - 1;
            long a = (long)pixel * 65535 / (span - 1);
            if (a < 0) a = 0;
            if (a > 65535) a = 65535;
            return (int)a;
        }

        // Where the cursor is right now, so the sequence can put it back.
        public static bool Where(out int x, out int y)
        {
            x = 0;
            y = 0;
            try
            {
                POINT p;
                if (!GetCursorPos(out p)) return false;
                x = p.X;
                y = p.Y;
                return true;
            }
            catch (Exception) { return false; }
        }

        public static bool MoveTo(int x, int y, out string error)
        {
            return Send(x, y, false, false, out error);
        }

        // Move there, then press and release. Absolute, so it does not matter
        // where the cursor was or what the pointer acceleration is set to.
        public static bool ClickAt(int x, int y, bool right, out string error)
        {
            return Send(x, y, true, right, out error);
        }

        // Overlay seam. Null unless somebody listens. The listener is told the
        // point about to be moved to or clicked (done = false) and told again
        // when Send is over (done = true), on whichever thread is sending. A
        // refused send is told too: that is what lets a test run the pair. A
        // listener that throws must not cost a click: it is kept as text.
        public static volatile Action<int, int, bool, bool> SendHook;   // x, y, click, done
        public static volatile string SendHookFault = "";

        internal static void TellSend(int x, int y, bool click, bool done)
        {
            Action<int, int, bool, bool> hook = SendHook;
            if (hook == null) return;
            try { hook(x, y, click, done); }
            catch (Exception ex) { SendHookFault = ex.GetType().Name + ": " + ex.Message; }
        }

        private static bool Send(int x, int y, bool click, bool right, out string error)
        {
            error = "";
            TellSend(x, y, click, false);
            try
            {
            int sw = ScreenGrab.ScreenWidth, sh = ScreenGrab.ScreenHeight;
            if (sw <= 1 || sh <= 1) { error = "не видно экрана"; return false; }
            if (x < 0 || y < 0 || x >= sw || y >= sh)
            {
                error = "точка за краем экрана: " + x + "," + y;
                return false;
            }

            INPUT[] inputs = new INPUT[click ? 3 : 1];
            inputs[0] = At(x, y, sw, sh, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE);
            if (click)
            {
                uint down = right ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_LEFTDOWN;
                uint up = right ? MOUSEEVENTF_RIGHTUP : MOUSEEVENTF_LEFTUP;
                inputs[1] = At(x, y, sw, sh, down | MOUSEEVENTF_ABSOLUTE);
                inputs[2] = At(x, y, sw, sh, up | MOUSEEVENTF_ABSOLUTE);
            }

            try
            {
                uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
                if (sent != inputs.Length)
                {
                    error = "SendInput заблокирован (" + sent + " из " + inputs.Length
                          + ") - запустите от администратора";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
            }
            finally { TellSend(x, y, click, true); }
        }

        private static INPUT At(int x, int y, int sw, int sh, uint flags)
        {
            INPUT i = new INPUT();
            i.type = INPUT_MOUSE;
            i.mi.dx = ToAbsolute(x, sw);
            i.mi.dy = ToAbsolute(y, sh);
            i.mi.dwFlags = flags;
            return i;
        }
    }

    // The feature itself, minus the clicking: everything here is pure, which
    // is the whole point. The sequence in Program.cs is the part that cannot
    // be tested without the game running, so as little as possible lives
    // there - the gate, the harvest and the key lookup are all here instead.
    internal static class InviteBack
    {
        // How far a pixel has to move before it counts as "something appeared".
        // The band is dark UI, so a notification sliding in is a large step;
        // 24 is above the noise of the background art and well below it.
        public const int NoticeChange = 24;

        // Learning the invite notification off the owner's own screen.
        //
        // Nothing in the game tells us where the notification will be: notices
        // stack, and the stack's height depends on what else happened. So the
        // program keeps one grab of the band from a moment with no invite, and
        // when he presses the button with an invite up it diffs the two. The
        // box that changed IS the notification, and it is cut out of the frame
        // that HAS it.
        //
        // Returns W == 0 and a reason for every way this can go wrong, because
        // it runs behind a button on a machine we cannot see and the reason is
        // the only thing he can send back to us.
        public static Stencil Harvest(byte[] before, byte[] after, int w, int h,
                                      int minChange, out string error)
        {
            error = "";
            Stencil none = new Stencil();

            if (before == null) { error = "нет кадра без приглашения"; return none; }
            if (after == null) { error = "нет кадра с приглашением"; return none; }
            if (w <= 0 || h <= 0) { error = "пустая область"; return none; }
            if (before.Length != w * h || after.Length != w * h)
            {
                error = "кадры разного размера";
                return none;
            }
            if (minChange < 1) minChange = 1;

            int x0 = w, y0 = h, x1 = -1, y1 = -1;
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    int d = before[row + x] - after[row + x];
                    if (d < 0) d = -d;
                    if (d < minChange) continue;
                    if (x < x0) x0 = x;
                    if (x > x1) x1 = x;
                    if (y < y0) y0 = y;
                    if (y > y1) y1 = y;
                }
            }

            if (x1 < 0)
            {
                error = "на экране ничего не изменилось - приглашение видно?";
                return none;
            }

            int bw = x1 - x0 + 1, bh = y1 - y0 + 1;

            // Half the band moving is the game doing something else entirely -
            // a zone load, a weather change, the whole notice stack shifting.
            // Keeping that would make the program hunt for a shape that never
            // comes back the same way twice.
            if ((long)bw * bh * 2 > (long)w * h)
            {
                error = "изменилось слишком много (" + bw + "x" + bh
                      + ") - похоже, это не приглашение";
                return none;
            }

            Stencil s = Stencil.Crop(after, w, h, x0, y0, bw, bh);
            if (s.W == 0) error = "не вышло вырезать " + bw + "x" + bh;
            return s;
        }

        // The Social key, as the owner typed it, turned into the set-1 scancode
        // PoeInput sends. Scancodes and not virtual keys because PoE reads the
        // physical key and he plays on a Russian layout half the time.
        //
        // Empty is J, the game's own default, so the common case stores
        // nothing at all - which is what lets "" be the zero value a profile
        // written before this feature deserialises to.
        //
        // Anything we do not recognise is 0, and 0 stops the sequence dead.
        // Tapping a guessed key in the middle of a fight is worse than never
        // inviting anybody back.
        private const string Letters = "qwertyuiopasdfghjklzxcvbnm";
        private static readonly int[] LetterScans = new int[]
        {
            0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19,  // q..p
            0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26,        // a..l
            0x2C, 0x2D, 0x2E, 0x2F, 0x30, 0x31, 0x32                     // z..m
        };

        public static int ScanForKey(string key)
        {
            string k = key == null ? "" : key.Trim().ToLowerInvariant();
            if (k.Length == 0) return 0x24;        // J
            if (k.Length != 1) return 0;
            int at = Letters.IndexOf(k[0]);
            return at < 0 ? 0 : LetterScans[at];
        }
    

        // ---- the gate -----------------------------------------------------
        //
        // Every reason the program must not touch the mouse, in one pure
        // function, because this is the decision that matters and a decision
        // spread over a sequence cannot be tested at all.
        //
        // It is asked TWICE per invite: once before the panel is opened, and
        // once in the instant before the click that sends the invite. The
        // party can fill while the context menu is opening, and the sixth
        // invite is a slot he paid for.
        // Once a second. It was four, which is three seconds of a buyer
        // staring at an unanswered invite; the reading costs about 300 ms of
        // one poll (see InviteNotice.MaxReads), so a second is affordable.
        public const double InviteBackEverySeconds = 1.0;

        public static bool MayRun(bool on, bool roundLive, bool partyFull, bool foreground,
                                  bool haveNotice, DateTime now, DateTime lastTry,
                                  double everySeconds)
        {
            if (!on) return false;              // he has not asked for this
            if (!roundLive) return false;       // not recruiting: no reason to click
            if (partyFull) return false;        // a sixth invite is a wasted slot
            if (!foreground) return false;      // he is reading Telegram, not playing
            if (!haveNotice) return false;      // nothing to look for

            if (everySeconds <= 0) return true;
            double since = (now - lastTry).TotalSeconds;
            // A clock that went backwards - he changed the time, or the machine
            // came back from sleep - must not lock the feature out for hours.
            if (since < 0) return true;
            return since >= everySeconds;
        }

        // ---- where to look --------------------------------------------------
        //
        // A whole-frame search costs about 1.6 thousand million byte
        // comparisons, which is not a thing that may happen on the watcher
        // thread of a program running beside the game. Every search is a small
        // box instead, and a box also settles the one real ambiguity: DECLINE
        // genuinely appears twice when a notification is up - once on the
        // panel row, once in the notice - and a whole-frame Find therefore
        // refuses, correctly. Scoped to the row, there is one.
        //
        // The numbers are measured at 1920x1080 and scaled for another screen.
        // Scaling is a best effort: PoE's UI does not scale linearly with
        // resolution, so at another size the search box is a starting point,
        // and a miss shows up in the decision feed as "not found" rather than
        // as a click in the wrong place.
        public const int RefW = 1920;
        public const int RefH = 1080;

        // "Invitation Received", top-left of the match, generous either way.
        public const int ListBoxX0 = 215, ListBoxY0 = 165;
        public const int ListBoxX1 = 300, ListBoxY1 = 250;

        // DECLINE, measured 149 right and 124 below the header's top-left.
        // Anchored on the header rather than on the screen, so it follows the
        // panel instead of assuming where the panel is.
        public const int DeclineRightOfHeader = 100, DeclineBelowHeader = 80;
        public const int DeclineSpanX = 100, DeclineSpanY = 90;

        // The context menu opens AT the cursor, so INVITE TO PARTY is hunted
        // around the point that was right-clicked. Measured 247 right and 91
        // below that point on the owner's frame, so the box reaches well past
        // both.
        public const int MenuLeftOfClick = 40, MenuAboveClick = 40;
        public const int MenuRightOfClick = 320, MenuBelowClick = 160;

        // How long each step is given before the whole thing is abandoned.
        // Observed, not slept through: the waiter re-grabs the screen until
        // one of these runs out.
        public const int PanelWaitMs = 2000;
        public const int MenuWaitMs = 1000;
        public const int RowWaitMs = 1000;
        public const int LookEveryMs = 60;

        // A measured pixel on another monitor. Pure so the arithmetic can be
        // read back; a span of 0 or less is the reference size, not a crash.
        public static int Scale(int v, int from, int to)
        {
            if (from <= 0 || to <= 0 || from == to) return v;
            return (int)((long)v * to / from);
        }
    }
}
