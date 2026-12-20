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

        private static bool Send(int x, int y, bool click, bool right, out string error)
        {
            error = "";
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
    }
}
