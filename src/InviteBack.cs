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
}
