// overlay-shot - renders the overlay window (src\OverlayHost.cs) and saves it as a PNG.
//
// Like tools\shots\ShotHarness.cs it paints on a desktop of its own: the process relaunches itself
// with STARTUPINFO.lpDesktop pointing at a desktop this tool created and never switches to, so the
// window is real (it is shown, and PrintWindow copies what the compositor drew) but the owner's
// screen never sees it. It types nothing, clicks nothing and reads no game.
//
// Every player name and every chat line below is invented.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using PoeChatMacro;

namespace PcmOverlayShot
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct STARTUPINFO
    {
        public int cb;
        public string lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    internal static class W
    {
        public const uint GENERIC_ALL = 0x10000000;
        public const int UOI_NAME = 2;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CreateProcessW(string application, StringBuilder commandLine,
            IntPtr processSecurity, IntPtr threadSecurity, bool inheritHandles, uint flags,
            IntPtr environment, string directory, ref STARTUPINFO startup, out PROCESS_INFORMATION info);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GetExitCodeProcess(IntPtr p, out uint code);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool TerminateProcess(IntPtr p, uint code);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr devmode, uint flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool CloseDesktop(IntPtr d);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr GetThreadDesktop(uint threadId);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool GetUserObjectInformationW(IntPtr h, int index, byte[] info, int length, out int needed);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool PrintWindow(IntPtr w, IntPtr hdc, uint flags);
        // COMPLEXREGION 3 / SIMPLEREGION 2 / NULLREGION 1 / ERROR 0: the window really is clipped.
        [DllImport("user32.dll", SetLastError = true)] public static extern int GetWindowRgn(IntPtr w, IntPtr rgn);
        [DllImport("gdi32.dll", SetLastError = true)] public static extern IntPtr CreateRectRgn(int x1, int y1, int x2, int y2);
        [DllImport("gdi32.dll", SetLastError = true)] public static extern bool DeleteObject(IntPtr o);
    }

    internal static class Shot
    {
        private static string outDir = ".";

        [STAThread]
        private static int Main(string[] args)
        {
            bool child = false;
            foreach (string a in args)
            {
                if (a == "--child") child = true;
                else if (a.StartsWith("--out=")) outDir = a.Substring(6);
            }
            try { return child ? Child() : Launch(); }
            catch (Exception ex)
            {
                Console.WriteLine("FAILED: " + ex.GetType().Name + ": " + ex.Message);
                return 9;
            }
        }

        // ---- the launcher: a desktop of its own, and the real work in a child on it

        private static string NameOf(IntPtr handle)
        {
            byte[] buf = new byte[512];
            int need;
            if (!W.GetUserObjectInformationW(handle, W.UOI_NAME, buf, buf.Length, out need)) return "?";
            return Encoding.Unicode.GetString(buf, 0, Math.Max(0, need - 2));
        }

        private static int Launch()
        {
            Directory.CreateDirectory(outDir);
            string desk = "pcm-overlay-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            IntPtr h = W.CreateDesktopW(desk, IntPtr.Zero, IntPtr.Zero, 0, W.GENERIC_ALL, IntPtr.Zero);
            if (h == IntPtr.Zero)
            {
                Console.WriteLine("REFUSED: CreateDesktop failed, win32 " + Marshal.GetLastWin32Error());
                return 3;
            }
            string input = NameOf(W.OpenInputDesktop(0, false, 0x0001));
            if (string.Equals(input, desk, StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("REFUSED: our own desktop is the input desktop");
                W.CloseDesktop(h);
                return 4;
            }
            Console.WriteLine("private desktop  : " + desk + "   (the input desktop stays " + input + ")");

            STARTUPINFO si = new STARTUPINFO();
            si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
            si.lpDesktop = "WinSta0\\" + desk;
            string exe = Application.ExecutablePath;
            StringBuilder cmd = new StringBuilder("\"" + exe + "\" --child \"--out=" + outDir + "\"");
            PROCESS_INFORMATION pi;
            if (!W.CreateProcessW(exe, cmd, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero,
                                  Path.GetDirectoryName(exe), ref si, out pi))
            {
                Console.WriteLine("REFUSED: CreateProcess failed, win32 " + Marshal.GetLastWin32Error());
                W.CloseDesktop(h);
                return 5;
            }
            uint code = 1;
            if (W.WaitForSingleObject(pi.hProcess, 120000) != 0)
            {
                W.TerminateProcess(pi.hProcess, 7);
                Console.WriteLine("REFUSED: the render did not finish in 120 s - it was killed");
                code = 7;
            }
            else W.GetExitCodeProcess(pi.hProcess, out code);
            W.CloseHandle(pi.hThread);
            W.CloseHandle(pi.hProcess);
            W.CloseDesktop(h);
            Console.WriteLine("render exit code : " + code);
            return (int)code;
        }

        // ---- the child: the window, the invented feed, the PNGs

        private static int Child()
        {
            if (string.Equals(NameOf(W.GetThreadDesktop(W.GetCurrentThreadId())),
                              NameOf(W.OpenInputDesktop(0, false, 0x0001)), StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("REFUSED: the child is on the input desktop");
                return 4;
            }
            Application.EnableVisualStyles();
            Theme.P = Palette.Dark();

            ChatFeed feed = new ChatFeed(200, null);
            StripFacts facts = Facts();
            OverlayState state = new OverlayState();
            state.Checks = StripChecks.Default.WithToAnswer(true).WithSpam(true).WithWhispers(true);
            state.Filter = FeedFilter.AllOn();
            state.MyName = "Demo_Seller";
            state.Facts = facts;

            OverlayHost host = new OverlayHost(feed, null, delegate() { return state; }, null);
            Fill(feed);
            host.Show(new Rectangle(40, 40, OverlayChatWindow.DefaultW, OverlayChatWindow.DefaultH));
            OverlayChatWindow w = host.Window;
            Settle();
            Save(w, "overlay-over-the-chat.png");
            Console.WriteLine("full window      : strip " + w.StripHeight + " px pinned, feed "
                              + w.ContentHeight + " px in a " + w.ViewHeight + " px view, scroll "
                              + w.MaxScroll);

            // The bar is drawn only where the feed really overflows, so the shot of the lit bar is
            // taken on a window short enough for it to. At the full height this feed very nearly
            // fits, which is how the old "lit" shot came out byte-identical to the plain one.
            w.Size = new Size(OverlayChatWindow.DefaultW, 170);
            w.SetBarHot(false);
            Settle();
            string plain = Save(w, "overlay-resized-short.png");

            w.SetBarHot(true);
            Settle();
            string lit = Save(w, "overlay-scrollbar-lit.png");
            int overflow = w.MaxScroll;         // read before the window is taken down
            Console.WriteLine("short window     : feed " + w.ContentHeight + " px in a " + w.ViewHeight
                              + " px view, scroll " + overflow + ", bar hot " + w.BarHot);

            // ---- the ONE window with the player list in it ----------------------------------
            //
            // The list is anchored beside the game's own party panel (his measured Y0 204, pitch 70)
            // and the feed stays over the chat box, so the window becomes the union of the two and
            // its region cuts the gap between them out.
            //
            // What proves the gap is GetWindowRgn on the live HWND, not the picture: PrintWindow
            // renders the window's whole rectangle and ignores the region, so the shot would show
            // the gap filled whatever the compositor really does with it. The shot is therefore
            // taken over a known colour AND the two parts are the only thing kept of it - which is
            // what the region makes the screen show, verified a line below.
            w.Bounds = new Rectangle(OverlayChatWindow.DefaultX, OverlayChatWindow.DefaultY,
                                     OverlayChatWindow.DefaultW, OverlayChatWindow.DefaultH);
            state.Pay = DemoList();
            host.Refresh();
            Settle();
            Rectangle block = w.BlockScreen;
            Console.WriteLine("one window       : feed " + w.FeedScreen + ", list " + block
                              + ", window " + w.Bounds);
            Color under = Color.FromArgb(255, 255, 0, 255);
            string shot = SaveOver(w, "overlay-with-the-party-list.png", under,
                                   new Rectangle[] { w.FeedBox, w.BlockBox });
            bool holed = false, inked = false;
            if (!block.IsEmpty)
            {
                using (Bitmap got = new Bitmap(shot))
                {
                    Point gap = new Point(block.Right - w.Bounds.X + 40, block.Top - w.Bounds.Y + 8);
                    Point on = new Point(block.Left - w.Bounds.X + 4, block.Top - w.Bounds.Y + 24);
                    if (gap.X < got.Width && gap.Y < got.Height)
                        holed = got.GetPixel(gap.X, gap.Y).ToArgb() == under.ToArgb();
                    if (on.X < got.Width && on.Y < got.Height)
                        inked = got.GetPixel(on.X, on.Y).ToArgb() != under.ToArgb();
                }
            }
            // And the window itself is clipped to its two parts, which no picture can show: the
            // region is asked of the HWND. COMPLEXREGION (3) is two rectangles with a gap.
            IntPtr probe = W.CreateRectRgn(0, 0, 1, 1);
            int kind = W.GetWindowRgn(w.Handle, probe);
            W.DeleteObject(probe);
            Console.WriteLine("control          : the gap is a hole " + holed
                              + ", the list is painted " + inked
                              + ", the window region is kind " + kind + " (3 = two parts with a gap)");

            // ---- the closeup: the list BESIDE the game's own name column ---------------------
            //
            // The shot above is the window alone, and the window alone cannot show the thing that was
            // wrong with it: at its old anchor (x 168) the block lay over the names the game draws
            // from x 96 to x 424, which an anchored row deliberately does not repeat - the first
            // render cut "Demo_Buyer_One" to "Demo_Buy". So this one draws a STAND-IN of the party
            // panel underneath, at PartyRows' own measured geometry, and the window over it. The names
            // in it are invented: a real frame carries real players' names and never goes in a render.
            string closeup = SaveCloseup(w, "overlay-list-closeup.png",
                                         new Rectangle[] { w.FeedBox, w.BlockBox });
            Console.WriteLine("closeup          : " + closeup + "   list starts at x " + block.Left
                              + ", the game's name box ends at x "
                              + (PartyRows.NameX + PartyRows.NameBandW - 1));
            bool clear = block.Left >= PartyRows.GrabX0 + PartyRows.GrabW;

            host.Dispose();

            if (!clear)
            {
                Console.WriteLine("REFUSED: the list still reaches into the band the names are read from");
                return 6;
            }
            if (kind != 3)
            {
                Console.WriteLine("REFUSED: the window is not clipped to its two parts - region kind " + kind);
                return 6;
            }
            if (!holed || !inked)
            {
                Console.WriteLine("REFUSED: the window did not come back as two parts with a hole between them");
                return 6;
            }

            // The control. A name is not evidence: if the two shots of the same window are the same
            // bytes, there is no bar in the lit one and the render has failed.
            if (overflow <= 0)
            {
                Console.WriteLine("REFUSED: nothing overflows, so a lit scrollbar cannot be shown");
                return 6;
            }
            if (!Differ(plain, lit))
            {
                Console.WriteLine("REFUSED: the lit shot is byte-identical to the plain one - no bar in it");
                return 6;
            }
            Console.WriteLine("control          : the lit shot differs from the plain one   OK");
            return 0;
        }

        private static bool Differ(string a, string b)
        {
            byte[] x = File.ReadAllBytes(a);
            byte[] y = File.ReadAllBytes(b);
            if (x.Length != y.Length) return true;
            for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return true;
            return false;
        }

        private static StripFacts Facts()
        {
            StripFacts f = new StripFacts();
            f.Slots = 5;
            f.OnScreen = 3;
            f.RoundRunning = true;
            f.RoundElapsed = TimeSpan.FromSeconds(252);
            f.Questions = 1;
            f.Spam = SpamState.Sending;
            f.Whispers5m = 12;
            f.HasLastWhisper = true;
            f.LastWhisperAgo = TimeSpan.FromSeconds(40);
            return f;
        }

        // Invented names and invented words: nothing from a real log ever reaches a demo.
        private static void Fill(ChatFeed feed)
        {
            DateTime t = new DateTime(2026, 12, 23, 21, 4, 0);
            feed.Add(t, FeedChannel.Trade, "Demo_Seller", "", "WTS trial carry / 4 floors / 3div", false);
            feed.Add(t.AddSeconds(3), FeedChannel.Global, "Demo_Passerby", "", "anyone selling maps", false);

            long buy = feed.Add(t.AddSeconds(9), FeedChannel.WhisperIn, "Demo_Buyer_One", "", "beru", true).Id;
            feed.Decide(buy, ChatLabel.Buy, "", true, false, "invite 3/5", 0);

            feed.Add(t.AddSeconds(12), FeedChannel.WhisperOut, "Demo_Buyer_One", "", "invited, come in", false);

            long ask = feed.Add(t.AddSeconds(20), FeedChannel.WhisperIn, "Demo_Buyer_Two", "",
                                "how many ascendancy points does the run give, and is the price for two runs?",
                                true).Id;
            feed.Decide(ask, ChatLabel.Question, "price", true, false, "needs answer", 2);

            long junk = feed.Add(t.AddSeconds(26), FeedChannel.WhisperIn, "Demo_Passerby", "", "thanks", true).Id;
            feed.Decide(junk, ChatLabel.Junk, "", false, false, "ignore", 0);

            long full = feed.Add(t.AddSeconds(31), FeedChannel.WhisperIn, "Demo_Buyer_Three", "", "+", true).Id;
            feed.Decide(full, ChatLabel.Buy, "", true, false, "queued", 0);
        }

        // His measured panel, and a party part way through a round. Every name is invented.
        private static PayView DemoList()
        {
            PanelShape his = new PanelShape();
            his.Y0 = 204; his.Pitch = 70; his.X0 = 0; his.X1 = 120; his.Edge = 2300;

            PayView v = new PayView();
            v.On = true;
            v.Phase = PayPhase.Collecting;
            v.Panel = his;
            v.Slots = 5;
            v.Target = 5;
            v.InParty = 4;
            v.Round = 1;
            v.Rounds = 3;
            v.Order = new string[] { "Demo_Buyer_One", "Demo_Buyer_Two", "Demo_Buyer_Three", "Demo_Buyer_Four" };
            v.Rows = new PayRowView[]
            {
                new PayRowView("Demo_Buyer_One", 4, 4, PayState.Paid),
                new PayRowView("Demo_Buyer_Two", 3, 0, PayState.TradeOpen),
                new PayRowView("Demo_Buyer_Three", 4, 2, PayState.Underpaid),
                new PayRowView("Demo_Buyer_Four", 4, 0, PayState.Queued),
                new PayRowView("Demo_Buyer_Five", 4, 0, PayState.Invited),
            };
            v.Clock = PayClock.On("Demo_Buyer_Two", PayStep.TradeOpen,
                                  DateTime.UtcNow.AddSeconds(-7));
            return v;
        }

        private static void Settle()
        {
            for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(25); }
        }

        // The same render, with only the parts the window's region really keeps: PrintWindow ignores
        // the region, so everything outside `keep` goes back to `under` afterwards. The region is
        // checked against the live HWND by the caller - this only draws what that check found.
        private static string SaveOver(Form f, string name, Color under, Rectangle[] keep)
        {
            string path = Path.Combine(outDir, name);
            using (Bitmap bmp = new Bitmap(f.Width, f.Height))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    using (SolidBrush b = new SolidBrush(under)) g.FillRectangle(b, 0, 0, f.Width, f.Height);
                    IntPtr hdc = g.GetHdc();
                    try { W.PrintWindow(f.Handle, hdc, 2); }   // PW_RENDERFULLCONTENT
                    finally { g.ReleaseHdc(hdc); }

                    using (Region outside = new Region(new Rectangle(0, 0, f.Width, f.Height)))
                    {
                        foreach (Rectangle r in keep) if (!r.IsEmpty) outside.Exclude(r);
                        using (SolidBrush b = new SolidBrush(under)) g.FillRegion(b, outside);
                    }
                }
                bmp.Save(path, ImageFormat.Png);
                Console.WriteLine("wrote            : " + path + "   " + f.Width + "x" + f.Height);
            }
            return path;
        }

        // Invented names at the party panel's own measured places (PartyRows: portraits x 0..88 with
        // a 65 px frame at SlotTop, the name box from x 96 and 330 px wide), with the window's two
        // parts printed over them where the window really is. Everything here is a stand-in drawn by
        // this tool - there is no game, no frame and no real player in it.
        private static string SaveCloseup(OverlayChatWindow w, string name, Rectangle[] keep)
        {
            string[] who = { "Demo_Buyer_One", "Demo_Buyer_Two", "Demo_Buyer_Three", "Demo_Buyer_Four" };
            Rectangle win = w.Bounds;
            int cw = win.Right + 16, ch = win.Bottom + 16;
            string path = Path.Combine(outDir, name);
            using (Bitmap bmp = new Bitmap(cw, ch))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    using (SolidBrush ground = new SolidBrush(Color.FromArgb(255, 24, 22, 20)))
                        g.FillRectangle(ground, 0, 0, cw, ch);
                    Kit.DrawAt(g, "stand-in party panel - invented names, drawn by tools\\shots",
                               Theme.FontSmall, Color.FromArgb(255, 120, 110, 100), 4, 180);
                    for (int slot = 0; slot < who.Length; slot++)
                    {
                        int top = PartyRows.SlotTop(slot, 1080);
                        using (Pen frame = new Pen(Color.FromArgb(255, 86, 78, 66)))
                            g.DrawRectangle(frame, PartyRows.PortraitX0, top,
                                            PartyRows.PortraitX1 - PartyRows.PortraitX0,
                                            PartyRows.PortraitBottomDy);
                        using (SolidBrush fill = new SolidBrush(Color.FromArgb(255, 48, 44, 40)))
                            g.FillRectangle(fill, PartyRows.PortraitX0 + 2, top + 2,
                                            PartyRows.PortraitX1 - PartyRows.PortraitX0 - 3,
                                            PartyRows.PortraitBottomDy - 3);
                        Kit.DrawAt(g, who[slot], Theme.FontBody, Color.FromArgb(255, 214, 202, 184),
                                   PartyRows.NameStartMin, top + PartyRows.NameDy + PartyRows.NameH - 6);
                    }

                    using (Bitmap shot = new Bitmap(win.Width, win.Height))
                    {
                        using (Graphics sg = Graphics.FromImage(shot))
                        {
                            IntPtr hdc = sg.GetHdc();
                            try { W.PrintWindow(w.Handle, hdc, 2); }   // PW_RENDERFULLCONTENT
                            finally { sg.ReleaseHdc(hdc); }
                        }
                        // Only the parts the window's REGION really keeps; the gap between them is
                        // where the game shows through, so the stand-in stays visible there.
                        foreach (Rectangle box in keep)
                        {
                            if (box.IsEmpty) continue;
                            g.DrawImage(shot, new Rectangle(win.X + box.X, win.Y + box.Y,
                                                            box.Width, box.Height),
                                        box, GraphicsUnit.Pixel);
                        }
                    }
                }
                bmp.Save(path, ImageFormat.Png);
                Console.WriteLine("wrote            : " + path + "   " + cw + "x" + ch);
            }
            return path;
        }

        private static string Save(Form f, string name)
        {
            string path = Path.Combine(outDir, name);
            using (Bitmap bmp = new Bitmap(f.Width, f.Height))
            {
                bool ok = false;
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    IntPtr hdc = g.GetHdc();
                    try { ok = W.PrintWindow(f.Handle, hdc, 2); }   // PW_RENDERFULLCONTENT
                    finally { g.ReleaseHdc(hdc); }
                }
                if (!ok) f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                bmp.Save(path, ImageFormat.Png);
            }
            Console.WriteLine("wrote            : " + path + "   " + f.Width + "x" + f.Height);
            return path;
        }
    }
}
