using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PoeChatMacro
{
    // The party panel, straight off the screen.
    //
    // The log tells the program who it invited and who walked into the area.
    // It cannot see a player the owner invited by hand, and it cannot see one
    // who leaves the party. The panel at the top-left of the screen knows both,
    // exactly, at every moment - and reading a screenshot is passive: nothing
    // is injected into the game and nothing of its memory is touched.
    //
    // Measured on the owner's machine (1920x1080, Windowed Fullscreen): the
    // capture comes back with a mean brightness around 30. In EXCLUSIVE
    // fullscreen the same call typically returns black, which is why the
    // caller checks for that and says so instead of reporting an empty party.
    internal static class ScreenGrab
    {
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        private const int SM_CXSCREEN = 0;
        private const int SM_CYSCREEN = 1;

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int max);

        // Whose window is in front. A capture takes whatever is on screen, so
        // the moment the owner alt-tabs to read Telegram the panel is not in
        // the picture at all - and believing that frame would read as "the
        // party emptied".
        public static string ForegroundTitle()
        {
            try
            {
                var sb = new System.Text.StringBuilder(256);
                GetWindowText(GetForegroundWindow(), sb, sb.Capacity);
                return sb.ToString();
            }
            catch (Exception) { return ""; }
        }

        public static bool LooksLike(string title, string want)
        {
            if (string.IsNullOrEmpty(want)) return true;
            if (title == null) return false;
            return title.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static int ScreenWidth { get { return GetSystemMetrics(SM_CXSCREEN); } }
        public static int ScreenHeight { get { return GetSystemMetrics(SM_CYSCREEN); } }

        // Overlay seam. Null unless somebody listens. The listener is told the
        // rectangle about to be copied off the screen, as fitted to the screen
        // (done = false), and told again when the copy is over (done = true),
        // on whichever thread is grabbing. A listener that throws must not
        // cost a grab: the throw is kept as text.
        public static volatile Action<Rectangle, bool> GrabHook;        // rectangle, done
        public static volatile string GrabHookFault = "";

        internal static void TellGrab(int x, int y, int w, int h, bool done)
        {
            Action<Rectangle, bool> hook = GrabHook;
            if (hook == null) return;
            try { hook(new Rectangle(x, y, w, h), done); }
            catch (Exception ex) { GrabHookFault = ex.GetType().Name + ": " + ex.Message; }
        }

        // Grabs a strip of the primary screen as 8-bit grey, row-major. Only a
        // strip: the panel lives in the first hundred pixels or so, and copying
        // two megapixels every two seconds to look at ninety thousand of them
        // would be rude on a machine that is also running the game.
        //
        // Returns null and a reason instead of throwing: this runs on the
        // watcher's own thread.
        public static byte[] GreyStrip(int x, int y, int w, int h, out int gotW, out int gotH,
                                       out string error)
        {
            gotW = 0;
            gotH = 0;
            error = "";

            int sw = ScreenWidth, sh = ScreenHeight;
            if (sw <= 0 || sh <= 0) { error = "не видно экрана"; return null; }

            if (x < 0) x = 0;
            if (y < 0) y = 0;
            if (w <= 0 || h <= 0) { error = "пустая область"; return null; }
            if (x + w > sw) w = sw - x;
            if (y + h > sh) h = sh - y;
            if (w <= 0 || h <= 0) { error = "область за краем экрана"; return null; }

            Bitmap bmp = null;
            try
            {
                bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    TellGrab(x, y, w, h, false);
                    try
                    {
                    g.CopyFromScreen(x, y, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
                    }
                    finally { TellGrab(x, y, w, h, true); }
                }

                BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                try
                {
                    byte[] grey = new byte[w * h];
                    byte[] row = new byte[data.Stride];
                    for (int ry = 0; ry < h; ry++)
                    {
                        IntPtr at = new IntPtr(data.Scan0.ToInt64() + (long)ry * data.Stride);
                        Marshal.Copy(at, row, 0, data.Stride);
                        int o = ry * w;
                        for (int rx = 0; rx < w; rx++)
                        {
                            int p = rx * 4;             // BGRX
                            grey[o + rx] = (byte)((row[p] + row[p + 1] + row[p + 2]) / 3);
                        }
                    }
                    gotW = w;
                    gotH = h;
                    return grey;
                }
                finally { bmp.UnlockBits(data); }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
            finally { if (bmp != null) bmp.Dispose(); }
        }
    }
}
