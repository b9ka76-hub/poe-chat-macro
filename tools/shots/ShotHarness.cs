// pcm-shots - renders PoE Chat Macro's REAL MainForm to PNG files, one per tab,
// so a redesign can be judged on actual pixels before and after.
//
// This file is compiled together with the application's own src\*.cs, referenced
// in place. It never modifies them and it supplies its own Main (-main:PcmShots.Harness).
//
// The application under test registers global hotkeys (F8 types a macro into the
// focused window through SendInput), can poll Telegram, tail a game log and call a
// classifier API. The owner may be in a fullscreen game while this runs. So the
// process that builds the form is made structurally unable to do any of that,
// and every guard is checked before the first WinForms type is touched:
//
//   launcher (this exe, no arguments beyond --out):
//     * creates a PRIVATE desktop object and never switches to it. Windows on it
//       are never composed on the user's screen, cannot become the foreground
//       window there and cannot be reached by his keyboard or mouse;
//     * starts itself again as --child ON that desktop, suspended, puts it in a
//       job (kill on close, no child processes, no clipboard, no display or
//       system-parameter changes, no desktop switching), then lets it run and
//       kills it if it outlives the timeout.
//
//   child (the only process that ever touches MainForm):
//     1. refuses to continue unless its thread desktop is that private desktop
//        and it is not the input desktop;
//     2. refuses to continue if a poe-chat-macro.json (or any .json) sits beside
//        the exe: the form loads its config from the exe directory, so an empty
//        directory means built-in defaults, no token and no key. The file is
//        never opened here, only tested for existence;
//     3. patches, in this process only, the user32 entry points it must never
//        reach: RegisterHotKey answers "registered" without registering, and
//        SendInput / keybd_event / mouse_event / OpenClipboard /
//        SetForegroundWindow / SwitchDesktop / SetCursorPos do nothing. Each
//        patch is read back, and the three the app really uses are proven by a
//        control call;
//     4. points every HttpWebRequest of the process at a dead loopback proxy that
//        records which hosts were asked for, and fails all TLS validation;
//     5. drops WM_HOTKEY and every keyboard / mouse message before dispatch.
//
// Only then is MainForm constructed, exactly as tests\MacroTests.cs does
// (Activator.CreateInstance(typeof(MainForm), true)), and shown the way Program.Main
// shows it - on the private desktop, where nobody can see it. Each tab is selected
// through ShadTabs.OnMouseClick and captured with PrintWindow; Control.DrawToBitmap of
// the same window is the cross-check (it paints overlapping siblings in reverse z-order,
// so it cannot be the primary frame).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace PcmShots
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct MOUSEINPUT
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct INPUT
    {
        public uint type;
        public MOUSEINPUT mi;
    }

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

    [StructLayout(LayoutKind.Sequential)]
    internal struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct IO_COUNTERS
    {
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct JOBOBJECT_BASIC_ACCOUNTING_INFORMATION
    {
        public long TotalUserTime, TotalKernelTime, ThisPeriodTotalUserTime, ThisPeriodTotalKernelTime;
        public uint TotalPageFaultCount, TotalProcesses, ActiveProcesses, TotalTerminatedProcesses;
    }

    internal static class N
    {
        public const uint SEM_FAILCRITICALERRORS = 0x0001, SEM_NOGPFAULTERRORBOX = 0x0002, SEM_NOOPENFILEERRORBOX = 0x8000;
        public const uint GENERIC_ALL = 0x10000000;
        public const int UOI_NAME = 2;
        public const uint CREATE_SUSPENDED = 0x00000004, DETACHED_PROCESS = 0x00000008;
        public const int STARTF_FORCEOFFFEEDBACK = 0x00000080;
        public const uint PAGE_EXECUTE_READWRITE = 0x40;
        public const uint WAIT_OBJECT_0 = 0;
        public const int ERROR_HOTKEY_NOT_REGISTERED = 1419;

        [DllImport("kernel32.dll")] public static extern uint SetErrorMode(uint mode);
        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadLibraryW(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, BestFitMapping = false, SetLastError = true)]
        public static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protect, out uint old);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern uint WaitForSingleObject(IntPtr handle, uint ms);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GetExitCodeProcess(IntPtr process, out uint code);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool TerminateProcess(IntPtr process, uint code);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateJobObjectW(IntPtr security, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int length);
        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "SetInformationJobObject")]
        public static extern bool SetInformationJobObjectUi(IntPtr job, int infoClass, ref uint restrictions, int length);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool QueryInformationJobObject(IntPtr job, int infoClass, out JOBOBJECT_BASIC_ACCOUNTING_INFORMATION info, int length, IntPtr returned);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool TerminateJobObject(IntPtr job, uint code);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CreateProcessW(string application, StringBuilder commandLine, IntPtr processSecurity,
            IntPtr threadSecurity, bool inheritHandles, uint flags, IntPtr environment, string directory,
            ref STARTUPINFO startup, out PROCESS_INFORMATION info);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr devmode, uint flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr GetThreadDesktop(uint threadId);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr GetProcessWindowStation();
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool GetUserObjectInformationW(IntPtr handle, int index, byte[] info, int length, out int needed);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint count, INPUT[] inputs, int size);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool CloseClipboard();
        [DllImport("user32.dll")] public static extern uint GetQueueStatus(uint flags);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", SetLastError = true)] public static extern bool PrintWindow(IntPtr window, IntPtr hdc, uint flags);

        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] public static extern int GetTextFaceW(IntPtr hdc, int count, StringBuilder name);
    }

    // Every HttpWebRequest in the process is handed this instead of the system
    // proxy: it answers with a closed loopback port, so nothing leaves the
    // machine, and it remembers which hosts were asked for. Hosts only - a
    // Telegram URL carries the bot token in its path, and that never gets logged.
    internal sealed class DeadProxy : IWebProxy
    {
        public static readonly Uri Nowhere = new Uri("http://127.0.0.1:1/");
        private readonly object gate = new object();
        private readonly List<string> seen = new List<string>();

        public ICredentials Credentials { get { return null; } set { } }

        public Uri GetProxy(Uri destination) { Note(destination); return Nowhere; }

        public bool IsBypassed(Uri host) { Note(host); return false; }

        private void Note(Uri u)
        {
            string h = u == null ? "?" : u.Scheme + "://" + u.Host;
            lock (gate) { if (!seen.Contains(h)) seen.Add(h); }
        }

        public string[] Seen() { lock (gate) { return seen.ToArray(); } }
    }

    // Nothing the keyboard or the mouse could say ever reaches the form, and a
    // WM_HOTKEY - which cannot exist here, see the RegisterHotKey patch - would
    // be swallowed and counted rather than start a macro.
    internal sealed class DropFilter : IMessageFilter
    {
        public int Hotkeys, Input;

        public bool PreFilterMessage(ref Message m)
        {
            int msg = m.Msg;
            if (msg == 0x0312) { Hotkeys++; return true; }                       // WM_HOTKEY
            bool key = msg >= 0x0100 && msg <= 0x0109;                           // WM_KEYDOWN .. WM_UNICHAR
            bool mouse = msg >= 0x0200 && msg <= 0x020E;                         // WM_MOUSEMOVE .. WM_MOUSEHWHEEL
            bool ncMouse = msg >= 0x00A0 && msg <= 0x00AD;                       // WM_NCMOUSEMOVE .. WM_NCXBUTTONDBLCLK
            bool hover = msg == 0x02A1 || msg == 0x02A3 || msg == 0x02A0 || msg == 0x02A2;
            if (key || mouse || ncMouse || hover) { Input++; return true; }
            return false;
        }
    }

    // A 24bpp frame read once into memory, for counting colours and comparing.
    internal sealed class Pix
    {
        public readonly int W, H, Stride;
        public readonly byte[] Data;

        public Pix(Bitmap b)
        {
            W = b.Width; H = b.Height;
            BitmapData d = b.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                Stride = d.Stride;
                Data = new byte[Stride * H];
                Marshal.Copy(d.Scan0, Data, 0, Data.Length);
            }
            finally { b.UnlockBits(d); }
        }

        public int Rgb(int x, int y)
        {
            int i = y * Stride + x * 3;
            return Data[i] | (Data[i + 1] << 8) | (Data[i + 2] << 16);
        }

        // 1 = one flat colour, 2 = at least two.
        public int Colours(Rectangle r)
        {
            r.Intersect(new Rectangle(0, 0, W, H));
            if (r.Width <= 0 || r.Height <= 0) return 0;
            int first = Rgb(r.Left, r.Top);
            for (int y = r.Top; y < r.Bottom; y++)
                for (int x = r.Left; x < r.Right; x++)
                    if (Rgb(x, y) != first) return 2;
            return 1;
        }
    }

    internal static class Harness
    {
        private const string ConfigName = "poe-chat-macro.json";
        private static string logPath;
        private static readonly object logGate = new object();

        [STAThread]
        private static int Main(string[] args)
        {
            Dictionary<string, string> opt = ParseArgs(args);
            if (opt.ContainsKey("child")) return ChildMain(opt);
            return LauncherMain(opt);
        }

        private static Dictionary<string, string> ParseArgs(string[] args)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string a in args)
            {
                if (!a.StartsWith("--", StringComparison.Ordinal)) continue;
                int eq = a.IndexOf('=');
                if (eq < 0) d[a.Substring(2)] = "";
                else d[a.Substring(2, eq - 2)] = a.Substring(eq + 1);
            }
            return d;
        }

        private static void Log(string line)
        {
            lock (logGate)
            {
                try { File.AppendAllText(logPath, line + "\r\n", new UTF8Encoding(false)); }
                catch (Exception) { /* a log that cannot be written must not take the run down */ }
            }
        }

        private static string Quote(string s)
        {
            return s.IndexOf(' ') >= 0 || s.IndexOf('\t') >= 0 ? "\"" + s + "\"" : s;
        }

        private static string ObjectName(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return "";
            byte[] buf = new byte[512];
            int needed;
            if (!N.GetUserObjectInformationW(handle, N.UOI_NAME, buf, buf.Length, out needed)) return "";
            string s = Encoding.Unicode.GetString(buf, 0, Math.Min(needed, buf.Length));
            int nul = s.IndexOf('\0');
            return nul >= 0 ? s.Substring(0, nul) : s;
        }

        private static string InputDesktopName()
        {
            IntPtr h = N.OpenInputDesktop(0, false, 0x0001 /* DESKTOP_READOBJECTS */);
            if (h == IntPtr.Zero) return "";
            try { return ObjectName(h); }
            finally { N.CloseDesktop(h); }
        }

        // ------------------------------------------------------------ launcher

        private static IntPtr MakeJob(bool uiLimits, out string why)
        {
            why = "";
            IntPtr job = N.CreateJobObjectW(IntPtr.Zero, null);
            if (job == IntPtr.Zero) { why = "CreateJobObject, win32 error " + Marshal.GetLastWin32Error(); return IntPtr.Zero; }

            JOBOBJECT_EXTENDED_LIMIT_INFORMATION ext = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            // KILL_ON_JOB_CLOSE | ACTIVE_PROCESS | DIE_ON_UNHANDLED_EXCEPTION
            ext.BasicLimitInformation.LimitFlags = 0x2000 | 0x0008 | 0x0400;
            ext.BasicLimitInformation.ActiveProcessLimit = 1;      // the child can start nothing: no browser, no updater script
            if (!N.SetInformationJobObject(job, 9, ref ext, Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION))))
            {
                why = "job limits, win32 error " + Marshal.GetLastWin32Error();
                N.CloseHandle(job);
                return IntPtr.Zero;
            }
            if (uiLimits)
            {
                // READCLIPBOARD | WRITECLIPBOARD | SYSTEMPARAMETERS | DISPLAYSETTINGS | DESKTOP | EXITWINDOWS
                uint ui = 0x0002 | 0x0004 | 0x0008 | 0x0010 | 0x0040 | 0x0080;
                if (!N.SetInformationJobObjectUi(job, 4, ref ui, sizeof(uint)))
                {
                    why = "job UI limits, win32 error " + Marshal.GetLastWin32Error();
                    N.CloseHandle(job);
                    return IntPtr.Zero;
                }
            }
            return job;
        }

        private static int LauncherMain(Dictionary<string, string> opt)
        {
            try { Console.OutputEncoding = new UTF8Encoding(false); } catch (Exception) { }
            if (IntPtr.Size != 8) { Console.WriteLine("pcm-shots: x64 only"); return 2; }

            string outDir;
            if (!opt.TryGetValue("out", out outDir) || outDir.Trim().Length == 0)
            {
                Console.WriteLine("usage: pcm-shots.exe --out=<dir> [--client=WxH] [--subtitle=keep|<text>] [--selftest] [--stages] [--offscreen] [--timeout=<seconds>]");
                return 2;
            }
            outDir = Path.GetFullPath(outDir.Trim()).TrimEnd('\\');
            Directory.CreateDirectory(outDir);
            opt["out"] = outDir;
            string log = Path.Combine(outDir, "harness-log.txt");
            try { if (File.Exists(log)) File.Delete(log); } catch (Exception) { }

            int timeoutSec = 120;
            string t;
            if (opt.TryGetValue("timeout", out t)) int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out timeoutSec);
            if (timeoutSec < 10) timeoutSec = 10;
            if (timeoutSec > 600) timeoutSec = 600;
            opt["timeout"] = timeoutSec.ToString(CultureInfo.InvariantCulture);

            string exe = Assembly.GetExecutingAssembly().Location;
            string exeDir = Path.GetDirectoryName(exe);
            if (File.Exists(Path.Combine(exeDir, ConfigName)))
            {
                Console.WriteLine("REFUSED: " + ConfigName + " sits beside the harness exe (" + exeDir + "). It was not opened. "
                    + "The harness only runs from a directory of its own, where the form falls back to built-in defaults.");
                return 3;
            }

            // Inherited by the child: a process that cannot start must not put a system error box on the user's screen.
            N.SetErrorMode(N.SEM_FAILCRITICALERRORS | N.SEM_NOGPFAULTERRORBOX | N.SEM_NOOPENFILEERRORBOX);

            string station = ObjectName(N.GetProcessWindowStation());
            if (station.Length == 0) station = "WinSta0";
            string here = ObjectName(N.GetThreadDesktop(N.GetCurrentThreadId()));
            string input = InputDesktopName();
            string desk = "pcm-shots-" + Process.GetCurrentProcess().Id + "-" + (Environment.TickCount & 0x7FFFFFFF);
            Console.WriteLine("launcher: window station " + station + ", launcher desktop " + here + ", input desktop "
                + (input.Length == 0 ? "(could not be opened)" : input));

            IntPtr hDesk = N.CreateDesktopW(desk, IntPtr.Zero, IntPtr.Zero, 0, N.GENERIC_ALL, IntPtr.Zero);
            if (hDesk == IntPtr.Zero)
            {
                Console.WriteLine("REFUSED: CreateDesktop failed, win32 error " + Marshal.GetLastWin32Error() + ". Nothing was started.");
                return 3;
            }
            Console.WriteLine("launcher: created private desktop " + station + "\\" + desk + " (never switched to)");

            int rc = RunChild(opt, exe, exeDir, station, desk, timeoutSec);

            bool closed = N.CloseDesktop(hDesk);
            Console.WriteLine("launcher: private desktop closed=" + closed);

            Console.WriteLine("---- " + log);
            try { Console.WriteLine(File.ReadAllText(log, Encoding.UTF8)); }
            catch (Exception ex) { Console.WriteLine("(no child log: " + ex.Message + ")"); }
            Console.WriteLine("launcher: exit code " + rc);
            return rc;
        }

        private static int RunChild(Dictionary<string, string> opt, string exe, string exeDir, string station, string desk, int timeoutSec)
        {
            StringBuilder cmd = new StringBuilder();
            cmd.Append(Quote(exe)).Append(" --child --desk=").Append(desk);
            foreach (KeyValuePair<string, string> kv in opt)
            {
                if (kv.Key == "child" || kv.Key == "desk") continue;
                cmd.Append(' ').Append(Quote("--" + kv.Key + (kv.Value.Length > 0 ? "=" + kv.Value : "")));
            }

            STARTUPINFO si = new STARTUPINFO();
            si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
            si.lpDesktop = station + "\\" + desk;
            si.dwFlags = N.STARTF_FORCEOFFFEEDBACK;               // no "app starting" cursor either

            PROCESS_INFORMATION pi;
            if (!N.CreateProcessW(exe, cmd, IntPtr.Zero, IntPtr.Zero, false, N.CREATE_SUSPENDED | N.DETACHED_PROCESS,
                    IntPtr.Zero, exeDir, ref si, out pi))
            {
                Console.WriteLine("REFUSED: CreateProcess failed, win32 error " + Marshal.GetLastWin32Error() + ". Nothing was started.");
                return 3;
            }

            IntPtr job = IntPtr.Zero;
            try
            {
                string why;
                bool uiLimits = true;
                job = MakeJob(true, out why);
                if (job == IntPtr.Zero || !N.AssignProcessToJobObject(job, pi.hProcess))
                {
                    string first = job == IntPtr.Zero ? why : "assign, win32 error " + Marshal.GetLastWin32Error();
                    if (job != IntPtr.Zero) { N.CloseHandle(job); job = IntPtr.Zero; }
                    uiLimits = false;
                    job = MakeJob(false, out why);
                    if (job == IntPtr.Zero || !N.AssignProcessToJobObject(job, pi.hProcess))
                    {
                        string second = job == IntPtr.Zero ? why : "assign, win32 error " + Marshal.GetLastWin32Error();
                        N.TerminateProcess(pi.hProcess, 90);
                        Console.WriteLine("REFUSED: the child could not be confined to a job (" + first + "; then " + second
                            + "). It was never resumed and has been terminated.");
                        return 3;
                    }
                    Console.WriteLine("launcher: WARNING job UI limits were refused (" + first + "), so clipboard / display-settings / "
                        + "desktop-switch denial is NOT enforced by the OS in this run; the in-process patches still apply.");
                }
                Console.WriteLine("launcher: child pid " + pi.dwProcessId + " confined to a job (kill-on-close, 1 process"
                    + (uiLimits ? ", UI limits: no clipboard, no display/system-parameter changes, no desktop switch, no exit-windows" : "")
                    + "), timeout " + timeoutSec + " s");

                N.ResumeThread(pi.hThread);
                bool timedOut = N.WaitForSingleObject(pi.hProcess, (uint)(timeoutSec * 1000)) != N.WAIT_OBJECT_0;
                if (timedOut)
                {
                    N.TerminateJobObject(job, 98);
                    N.WaitForSingleObject(pi.hProcess, 5000);
                    Console.WriteLine("launcher: TIMEOUT after " + timeoutSec + " s - the job was terminated");
                }

                uint code;
                if (!N.GetExitCodeProcess(pi.hProcess, out code)) code = 99;
                JOBOBJECT_BASIC_ACCOUNTING_INFORMATION acct;
                if (N.QueryInformationJobObject(job, 1, out acct, Marshal.SizeOf(typeof(JOBOBJECT_BASIC_ACCOUNTING_INFORMATION)), IntPtr.Zero))
                    Console.WriteLine("launcher: child exited with " + code + "; processes still alive in the job: " + acct.ActiveProcesses
                        + " (ever started in it: " + acct.TotalProcesses + ")");
                else
                    Console.WriteLine("launcher: child exited with " + code);
                return timedOut ? 98 : (int)code;
            }
            finally
            {
                N.CloseHandle(pi.hThread);
                N.CloseHandle(pi.hProcess);
                if (job != IntPtr.Zero) N.CloseHandle(job);        // KILL_ON_JOB_CLOSE: nothing outlives this handle
            }
        }

        // --------------------------------------------------------------- child

        private static int ChildMain(Dictionary<string, string> opt)
        {
            string outDir;
            if (!opt.TryGetValue("out", out outDir) || outDir.Length == 0) return 2;
            logPath = Path.Combine(outDir, "harness-log.txt");
            N.SetErrorMode(N.SEM_FAILCRITICALERRORS | N.SEM_NOGPFAULTERRORBOX | N.SEM_NOOPENFILEERRORBOX);
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                Log("FATAL unhandled exception: " + e.ExceptionObject);
                Environment.Exit(70);
            };

            // The launcher kills an overdue child anyway; this one leaves a line in the log first.
            int timeoutSec = 120;
            string t;
            if (opt.TryGetValue("timeout", out t)) int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out timeoutSec);
            System.Threading.Timer dog = new System.Threading.Timer(delegate
            {
                Log("WATCHDOG: still running shortly before the " + timeoutSec + " s limit - exiting");
                Environment.Exit(97);
            }, null, Math.Max(5, timeoutSec - 5) * 1000, System.Threading.Timeout.Infinite);

            int rc;
            try { rc = ChildBody(opt, outDir); }
            catch (Exception ex) { Log("FATAL: " + ex); rc = 71; }
            GC.KeepAlive(dog);
            Log("child exit code " + rc);
            Environment.Exit(rc);          // no thread the application may have left behind keeps this process alive
            return rc;
        }

        private static int ChildBody(Dictionary<string, string> opt, string outDir)
        {
            string exe = Assembly.GetExecutingAssembly().Location;
            string exeDir = Path.GetDirectoryName(exe);
            Log("pcm-shots child, pid " + Process.GetCurrentProcess().Id + ", "
                + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            Log("exe            " + exe);
            Log("os / clr       " + Environment.OSVersion.VersionString + " / " + Environment.Version + " / " + (IntPtr.Size * 8) + "-bit");
            if (IntPtr.Size != 8) { Log("REFUSED: x64 only (the patches are x64 machine code)"); return 3; }

            if (!GuardDesktop(opt)) return 3;
            if (!GuardDirectory(exeDir)) return 3;
            if (!GuardInput()) return 3;
            DeadProxy net = new DeadProxy();
            if (!GuardNetwork(net)) return 3;
            Log("GUARDS: all passed - only now is a WinForms or application type touched");

            if (opt.ContainsKey("selftest"))
            {
                Log("selftest only: MainForm was not constructed");
                return 0;
            }
            return RenderAll(opt, outDir, exeDir, net);
        }

        private static bool GuardDesktop(Dictionary<string, string> opt)
        {
            string want;
            opt.TryGetValue("desk", out want);
            string mine = ObjectName(N.GetThreadDesktop(N.GetCurrentThreadId()));
            string input = InputDesktopName();
            Log("desktop        this thread: '" + mine + "', expected: '" + want + "', input desktop: '"
                + (input.Length == 0 ? "(could not be opened)" : input) + "'");
            bool ok = !string.IsNullOrEmpty(want)
                && want.StartsWith("pcm-shots-", StringComparison.Ordinal)
                && string.Equals(mine, want, StringComparison.Ordinal)
                && !string.Equals(mine, input, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(mine, "Default", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(mine, "Winlogon", StringComparison.OrdinalIgnoreCase);
            if (!ok)
            {
                Log("REFUSED: this process is not on its private, non-input desktop. MainForm was not constructed.");
                return false;
            }
            Log("GUARD desktop: OK - this process's windows are not on the desktop the user sees");
            return true;
        }

        private static bool GuardDirectory(string exeDir)
        {
            List<string> bad = new List<string>();
            foreach (string j in Directory.GetFiles(exeDir, "*.json")) bad.Add(Path.GetFileName(j) + " is here (it was not opened)");
            if (Directory.Exists(Path.Combine(exeDir, "profiles"))) bad.Add("a profiles\\ folder is here");
            if (Directory.Exists(Path.Combine(exeDir, "src")) || Directory.Exists(Path.Combine(exeDir, ".git"))) bad.Add("this looks like a source tree");
            if (File.Exists(Path.Combine(exeDir, "PoEChatMacro.exe"))) bad.Add("the real PoEChatMacro.exe is here");
            if (bad.Count > 0)
            {
                Log("REFUSED: the harness must run from a directory of its own, where the form finds no config: "
                    + string.Join("; ", bad.ToArray()) + ". MainForm was not constructed.");
                return false;
            }
            Log("GUARD directory: OK - no " + ConfigName + ", no .json, no profiles\\ beside the exe (" + exeDir + ")");
            return true;
        }

        private static string Patch(string function, byte[] code)
        {
            IntPtr module = N.GetModuleHandleW("user32.dll");
            if (module == IntPtr.Zero) module = N.LoadLibraryW("user32.dll");
            if (module == IntPtr.Zero) return "user32.dll is not loaded";
            IntPtr address = N.GetProcAddress(module, function);
            if (address == IntPtr.Zero) return "no such export";
            UIntPtr size = (UIntPtr)(uint)code.Length;
            uint old, ignored;
            if (!N.VirtualProtect(address, size, N.PAGE_EXECUTE_READWRITE, out old))
                return "VirtualProtect, win32 error " + Marshal.GetLastWin32Error();
            Marshal.Copy(code, 0, address, code.Length);
            N.VirtualProtect(address, size, old, out ignored);
            N.FlushInstructionCache(N.GetCurrentProcess(), address, size);
            byte[] back = new byte[code.Length];
            Marshal.Copy(address, back, 0, back.Length);
            for (int i = 0; i < code.Length; i++) if (back[i] != code[i]) return "the bytes did not stick";
            return null;
        }

        private static bool GuardInput()
        {
            // The operating system's own answer first, before anything is patched: a thread that is not on
            // the input desktop may not inject input. The probe is a mouse move of (0,0), so even a wrong
            // assumption could neither move the pointer nor press anything.
            INPUT[] nop = new INPUT[1];
            nop[0].type = 0;                 // INPUT_MOUSE
            nop[0].mi.dwFlags = 0x0001;      // MOUSEEVENTF_MOVE with dx = dy = 0
            int size = Marshal.SizeOf(typeof(INPUT));
            uint accepted = N.SendInput(1, nop, size);
            int err = Marshal.GetLastWin32Error();
            Log("os probe       unpatched SendInput(mouse move 0,0) from this desktop: accepted " + accepted
                + " of 1 (win32 error " + err + ")");
            if (accepted != 0)
            {
                Log("REFUSED: the OS accepted synthetic input from this desktop, so it is not isolated. MainForm was not constructed.");
                return false;
            }

            byte[] sayYes = { 0xB8, 0x01, 0x00, 0x00, 0x00, 0xC3 };   // mov eax,1 ; ret
            byte[] sayNo = { 0x33, 0xC0, 0xC3 };                      // xor eax,eax ; ret
            string[] dead = { "SendInput", "keybd_event", "mouse_event", "OpenClipboard",
                              "SetForegroundWindow", "SwitchDesktop", "SetCursorPos" };
            string e = Patch("RegisterHotKey", sayYes);
            if (e != null) { Log("REFUSED: user32!RegisterHotKey could not be disabled (" + e + "). MainForm was not constructed."); return false; }
            foreach (string fn in dead)
            {
                e = Patch(fn, sayNo);
                if (e != null) { Log("REFUSED: user32!" + fn + " could not be disabled (" + e + "). MainForm was not constructed."); return false; }
            }
            Log("patched        in this process only: RegisterHotKey -> answers TRUE and registers nothing; "
                + string.Join(", ", dead) + " -> return 0 and do nothing");

            // Controls. An obscure combination, so a patch that had NOT taken could not shadow a key anyone uses.
            const int probeId = 0x5A17;
            bool said = N.RegisterHotKey(IntPtr.Zero, probeId, 0x0001 | 0x0002 | 0x0004 | 0x4000, 0x87 /* Ctrl+Alt+Shift+F24 */);
            bool wasReal = N.UnregisterHotKey(IntPtr.Zero, probeId);
            int unregErr = Marshal.GetLastWin32Error();
            Log("control        RegisterHotKey(Ctrl+Alt+Shift+F24) answered " + said
                + "; the real UnregisterHotKey then found something to remove: " + wasReal
                + " (win32 error " + unregErr + "; " + N.ERROR_HOTKEY_NOT_REGISTERED + " = hot key is not registered)");
            if (!said || wasReal)
            {
                Log("REFUSED: the RegisterHotKey patch is not in effect. MainForm was not constructed.");
                return false;
            }
            uint after = N.SendInput(1, nop, size);
            bool clip = N.OpenClipboard(IntPtr.Zero);
            if (clip) N.CloseClipboard();
            Log("control        patched SendInput accepted " + after + " of 1; patched OpenClipboard opened: " + clip);
            if (after != 0 || clip)
            {
                Log("REFUSED: an input or clipboard patch is not in effect. MainForm was not constructed.");
                return false;
            }
            Log("GUARD input: OK - no hotkey can be registered, no key or click can be sent, the clipboard cannot be opened");
            return true;
        }

        private static bool GuardNetwork(DeadProxy net)
        {
            WebRequest.DefaultWebProxy = net;
            ServicePointManager.ServerCertificateValidationCallback = delegate { return false; };

            const string host = "pcm-shots-control.invalid";      // a reserved name: it can never be a real server
            string outcome;
            bool refused = false;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://" + host + "/");
                req.Timeout = 8000;
                using (WebResponse resp = req.GetResponse()) { outcome = "ANSWERED (" + resp.ContentLength + " bytes)"; }
            }
            catch (WebException ex) { outcome = "WebException " + ex.Status; refused = ex.Status == WebExceptionStatus.ConnectFailure; }
            catch (Exception ex) { outcome = ex.GetType().Name + ": " + ex.Message; }
            bool asked = Array.IndexOf(net.Seen(), "http://" + host) >= 0;
            Log("control        HttpWebRequest to http://" + host + "/ -> " + outcome + "; the dead proxy was consulted: " + asked);
            if (!refused || !asked)
            {
                Log("REFUSED: requests are not being sent to the dead loopback proxy. MainForm was not constructed.");
                return false;
            }
            Log("GUARD network: OK - every HttpWebRequest of this process goes to " + DeadProxy.Nowhere
                + " (closed) and all TLS validation fails");
            return true;
        }

        // -------------------------------------------------------------- render

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const StringComparison NoCase = StringComparison.OrdinalIgnoreCase;

        private static FieldInfo FindField(Type t, string name)
        {
            for (; t != null; t = t.BaseType)
            {
                FieldInfo fi = t.GetField(name, Any | BindingFlags.DeclaredOnly);
                if (fi != null) return fi;
            }
            return null;
        }

        private static object GetField(object o, string name)
        {
            if (o == null) return null;
            FieldInfo fi = FindField(o.GetType(), name);
            return fi == null ? null : fi.GetValue(o);
        }

        private static object GetProp(object o, string name)
        {
            if (o == null) return null;
            PropertyInfo pi = o.GetType().GetProperty(name, Any);
            return pi == null ? null : pi.GetValue(o, null);
        }

        // Pump until the queue is empty: a tab switch posts its scroll-to-top behind the current message.
        private static void Settle()
        {
            for (int i = 0; i < 40; i++)
            {
                Application.DoEvents();
                if (i >= 2 && (N.GetQueueStatus(0x04FF /* QS_ALLINPUT */) >> 16) == 0) return;
            }
        }

        // Nothing above this method touches a WinForms or application type, and it is not inlined,
        // so those types are not even loaded until every guard has passed.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int RenderAll(Dictionary<string, string> opt, string outDir, string exeDir, DeadProxy net)
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);   // never a WinForms error dialog
            Application.EnableVisualStyles();                        // as Program.Main
            Application.SetCompatibleTextRenderingDefault(false);    // as Program.Main (the test suites leave this one out)
            DropFilter drop = new DropFilter();
            Application.AddMessageFilter(drop);

            Type formType = typeof(PoeChatMacro.MainForm);
            if (!GuardConfigPath(formType.Assembly, exeDir)) return 3;

            Form f = (Form)Activator.CreateInstance(formType, true); // exactly as tests\MacroTests.cs and tests\WiringTests.cs
            int rc;
            try { rc = Drive(f, opt, outDir, exeDir, net, drop); }
            finally
            {
                try { if (!f.IsDisposed) f.Dispose(); }
                catch (Exception ex) { Log("dispose: " + ex.Message); }
            }
            return rc;
        }

        private static bool GuardConfigPath(Assembly app, string exeDir)
        {
            Type settings = app.GetType("PoeChatMacro.Settings");
            PropertyInfo path = settings == null ? null : settings.GetProperty("Path", Any);
            string where = path == null ? null : path.GetValue(null, null) as string;
            if (where == null)
            {
                Log("REFUSED: cannot establish where the form loads its config from (no PoeChatMacro.Settings.Path). MainForm was not constructed.");
                return false;
            }
            string expected = Path.Combine(exeDir, ConfigName);
            bool beside = string.Equals(Path.GetFullPath(where), Path.GetFullPath(expected), NoCase);
            bool exists = File.Exists(where);
            Log("config         the application's own Settings.Path = " + where + " (exists: " + exists + ")");
            if (!beside || exists)
            {
                Log("REFUSED: the config path is not an absent file beside the harness exe. It was not opened. MainForm was not constructed.");
                return false;
            }
            Log("GUARD config: OK - the form will find no config file and build itself from the defaults in class Settings");
            return true;
        }

        private static int Drive(Form f, Dictionary<string, string> opt, string outDir, string exeDir, DeadProxy net, DropFilter drop)
        {
            Assembly app = f.GetType().Assembly;
            Log("constructed    " + f.GetType().FullName + " via Activator.CreateInstance(type, true); window handle created by the constructor: "
                + f.IsHandleCreated);
            if (!GuardDefaults(f)) return 4;

            bool stages = opt.ContainsKey("stages");
            if (stages)
            {
                Stage(f, "constructed");
                f.SizeChanged += delegate
                {
                    // Who resized the window: the frames between this handler and the harness.
                    string[] frames = Environment.StackTrace.Replace("\r", "").Split('\n');
                    StringBuilder who = new StringBuilder();
                    for (int i = 3; i < frames.Length && i < 22; i++)
                    {
                        string fr = frames[i].Trim();
                        int cut = fr.IndexOf(" in ", StringComparison.Ordinal);
                        if (cut > 0) fr = fr.Substring(0, cut);
                        who.Append(" <- ").Append(fr.Replace("at System.Windows.Forms.", "").Replace("at PoeChatMacro.", "APP:"));
                    }
                    Log("resize         client " + f.ClientSize.Width + "x" + f.ClientSize.Height + ", outer " + f.Width + "x" + f.Height + who);
                };
            }
            // Shown the way Program.Main shows it (centred, as built): the desktop it appears on is private, so
            // there is nothing to hide from. --offscreen adds the three lines tests\MacroTests.cs uses to keep
            // its form off the user's screen; the frames come out byte-identical either way.
            if (opt.ContainsKey("offscreen"))
            {
                f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(-4000, -4000);
            }
            if (stages) Stage(f, "placed");
            f.Show();
            if (stages) Stage(f, "shown, before the queue is pumped");
            Settle();
            if (stages) Stage(f, "shown and settled");

            ApplyOverrides(f, opt);
            LogWindowFacts(f);
            if (!SweepHotkeys(f)) return 6;
            Log("FACT fonts dir  beside the exe: " + Directory.Exists(Path.Combine(exeDir, "fonts"))
                + " (false = Theme.FontDir fell back to <source root>\\fonts through [CallerFilePath])");
            LogFonts(app);

            int written = CaptureTabs(f, app, outDir);

            f.Close();
            Settle();
            Application.RemoveMessageFilter(drop);
            Log("");
            Log("closed         form disposed: " + f.IsDisposed + "; messages dropped before dispatch: hotkey " + drop.Hotkeys
                + ", keyboard/mouse " + drop.Input);
            List<string> real = new List<string>();
            foreach (string h in net.Seen()) if (h.IndexOf("pcm-shots-control.invalid", NoCase) < 0) real.Add(h);
            Log("network        hosts the application asked for (all sent to the dead proxy): "
                + (real.Count == 0 ? "none" : string.Join(", ", real.ToArray())));
            if (written <= 0) { Log("RESULT: FAILED - no tab was captured"); return 5; }
            if (controlFailed)
            {
                Log("RESULT: " + written + " PNG files in " + outDir + ", but the cross-check failed its own control - nothing here is confirmed");
                return 9;
            }
            if (unconfirmed > 0)
            {
                Log("RESULT: " + written + " PNG files in " + outDir + ", but " + unconfirmed + " of them could NOT be confirmed by the cross-check");
                return 8;
            }
            Log("RESULT: OK - " + written + " PNG files in " + outDir + ", every frame confirmed by the cross-check");
            return 0;
        }

        private static void Stage(Form f, string when)
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Log("stage          " + when + ": client " + f.ClientSize.Width + "x" + f.ClientSize.Height + ", outer " + f.Width + "x" + f.Height
                + ", at " + f.Left + "," + f.Top + ", handle " + f.IsHandleCreated + ", min " + f.MinimumSize.Width + "x" + f.MinimumSize.Height
                + ", primary working area " + wa.Width + "x" + wa.Height);
        }

        // Values are never printed, only whether they are empty: two of these are secrets.
        private static bool GuardDefaults(Form f)
        {
            string[] mustBeEmpty = { "tgToken", "apiKey", "tgChat", "gameLogPath" };
            string[] mustBeOff = { "inviteOn", "tgOn", "apiOn", "tgDaily", "tgQuestions", "screenOn", "inviteBackOn",
                                   "promoteOn", "running", "watcherRunning", "workerRunning", "pollerRun" };
            StringBuilder sb = new StringBuilder();
            List<string> bad = new List<string>();
            foreach (string n in mustBeEmpty)
            {
                FieldInfo fi = FindField(f.GetType(), n);
                if (fi == null) { sb.Append(n).Append("=(no such field) "); continue; }
                bool empty = string.IsNullOrEmpty(fi.GetValue(f) as string);
                sb.Append(n).Append(empty ? "=empty " : "=NOT-EMPTY ");
                if (!empty) bad.Add(n);
            }
            foreach (string n in mustBeOff)
            {
                FieldInfo fi = FindField(f.GetType(), n);
                if (fi == null) { sb.Append(n).Append("=(no such field) "); continue; }
                object v = fi.GetValue(f);
                bool on = v is bool && (bool)v;
                sb.Append(n).Append(on ? "=ON " : "=off ");
                if (on) bad.Add(n);
            }
            Log("defaults       " + sb.ToString().Trim());
            if (bad.Count > 0)
            {
                Log("REFUSED: the form did not come up on built-in defaults (" + string.Join(", ", bad.ToArray())
                    + "). It was never shown and is being disposed.");
                return false;
            }
            Log("GUARD defaults: OK - no token, no key, no chat, no game log; every feature that talks or watches is off; nothing is running");
            return true;
        }

        private static void ApplyOverrides(Form f, Dictionary<string, string> opt)
        {
            string client;
            if (opt.TryGetValue("client", out client) && client.Length > 0)
            {
                string[] p = client.ToLowerInvariant().Split('x');
                int w, h;
                if (p.Length == 2 && int.TryParse(p[0], out w) && int.TryParse(p[1], out h))
                {
                    Size before = f.ClientSize;
                    f.ClientSize = new Size(w, h);      // the window is resizable: the path a drag of its edge takes (OnResize -> LayoutPages)
                    Settle();
                    Log("override       --client=" + client + ": client " + before.Width + "x" + before.Height + " -> "
                        + f.ClientSize.Width + "x" + f.ClientSize.Height);
                }
                else Log("override       --client=" + client + " ignored (want WxH)");
            }

            // The shipped exe carries a requireAdministrator manifest, so the owner's title bar always reads
            // "admin". This harness must never be elevated, so the form wrote the non-admin warning there.
            string subtitle = "admin", given;
            if (opt.TryGetValue("subtitle", out given)) subtitle = given;
            if (string.Equals(subtitle, "keep", NoCase)) { Log("override       title-bar subtitle left as the form wrote it"); return; }
            Control bar = GetField(f, "titleBar") as Control;
            FieldInfo sub = bar == null ? null : FindField(bar.GetType(), "Subtitle");
            if (sub == null || sub.FieldType != typeof(string))
            {
                Log("override       title-bar subtitle NOT changed (no titleBar.Subtitle string field in this source tree)");
                return;
            }
            string was = sub.GetValue(bar) as string;
            sub.SetValue(bar, subtitle);
            bar.Invalidate();
            Log("override       title-bar subtitle '" + was + "' -> '" + subtitle + "' (cosmetic; --subtitle=keep leaves it)");
        }

        private static string PageFacts(Control page)
        {
            int lowest = 0;
            Control bar = null;
            foreach (Control c in page.Controls)
            {
                if (c.GetType().Name == "ShadScroll") { bar = c; continue; }
                if (c.Bottom > lowest) lowest = c.Bottom;
            }
            string s = page.Width + "x" + page.Height + " at " + page.Left + "," + page.Top + ", visible " + page.Visible
                + ", " + page.Controls.Count + " children, lowest child bottom " + lowest;
            if (bar != null)
                s += ", scroll: content " + GetProp(bar, "ContentHeight") + " / view " + GetProp(bar, "ViewHeight")
                   + " / offset " + GetProp(bar, "Offset") + " / bar visible " + bar.Visible;
            return s;
        }

        private static void LogWindowFacts(Form f)
        {
            float dpiX, dpiY;
            using (Graphics g = f.CreateGraphics()) { dpiX = g.DpiX; dpiY = g.DpiY; }
            Log("FACT ClientSize " + f.ClientSize.Width + "x" + f.ClientSize.Height + "; outer " + f.Width + "x" + f.Height
                + " (frame adds " + (f.Width - f.ClientSize.Width) + "x" + (f.Height - f.ClientSize.Height) + "); location "
                + f.Left + "," + f.Top + "; MinimumSize " + f.MinimumSize.Width + "x" + f.MinimumSize.Height);
            Log("FACT DPI " + dpiX.ToString(CultureInfo.InvariantCulture) + " x " + dpiY.ToString(CultureInfo.InvariantCulture)
                + "; AutoScaleMode " + f.AutoScaleMode + "; FormBorderStyle " + f.FormBorderStyle + "; TopMost " + f.TopMost
                + "; Visible " + f.Visible + "; WindowState " + f.WindowState);
            Control active = f.ActiveControl;
            IntPtr fg = N.GetForegroundWindow();
            Log("FACT focus      ActiveControl " + (active == null ? "none" : active.GetType().Name) + "; ContainsFocus " + f.ContainsFocus
                + "; GetForegroundWindow as seen from this desktop: " + (fg == f.Handle ? "this form" : "0x" + fg.ToInt64().ToString("X")));
            string[] pages = { "pageBasic", "pageAdvanced", "pageMacros", "pageInvites" };
            foreach (string n in pages)
            {
                Control p = GetField(f, n) as Control;
                Log("FACT " + n.PadRight(13) + (p == null ? " no such field in this source tree" : " " + PageFacts(p)));
            }
        }

        private static bool SweepHotkeys(Form f)
        {
            IntPtr h = f.Handle;
            int found = 0;
            for (int id = 0; id <= 0xBFFF; id++)
            {
                if (N.UnregisterHotKey(h, id)) found++;
                if (N.UnregisterHotKey(IntPtr.Zero, id)) found++;
            }
            Label detail = GetField(f, "lblDetail") as Label;
            Log("hotkeys        the real UnregisterHotKey, ids 0..0xBFFF, on the form's window and on its thread, removed "
                + found + " registrations; the form's own status line reads: '" + (detail == null ? "?" : detail.Text) + "'");
            if (found != 0)
            {
                Log("FAILED: this process DID hold a hotkey (now removed). Not continuing.");
                return false;
            }
            Log("GUARD hotkeys: OK - the form believes its hotkeys work, and holds none");
            return true;
        }

        private static bool IsSystemFallback(string family)
        {
            if (string.IsNullOrEmpty(family)) return true;
            string f = family.Trim();
            return f.StartsWith("Segoe UI", NoCase) || f.Equals("Consolas", NoCase) || f.Equals("Microsoft Sans Serif", NoCase)
                || f.Equals("Tahoma", NoCase) || f.Equals("Arial", NoCase);
        }

        // What GDI really selects for this font: TextRenderer and the native controls draw with this face.
        private static string GdiFace(Font font)
        {
            IntPtr hfont = font.ToHfont();
            IntPtr dc = N.CreateCompatibleDC(IntPtr.Zero);
            try
            {
                IntPtr old = N.SelectObject(dc, hfont);
                StringBuilder sb = new StringBuilder(128);
                N.GetTextFaceW(dc, sb.Capacity, sb);
                N.SelectObject(dc, old);
                return sb.ToString();
            }
            finally { N.DeleteDC(dc); N.DeleteObject(hfont); }
        }

        private static void LogFonts(Assembly app)
        {
            Type theme = app.GetType("PoeChatMacro.Theme");
            if (theme == null) { Log("FACT fonts: no PoeChatMacro.Theme in this source tree"); return; }
            MethodInfo isBundled = theme.GetMethod("IsBundled", Any, null, new Type[] { typeof(string) }, null);
            bool fallback = false;
            string[] roles = { "body", "bodyMedium", "bodySemi", "mono" };
            string[] label = { "body", "medium", "semibold", "mono" };
            for (int i = 0; i < roles.Length; i++)
            {
                FieldInfo fi = theme.GetField(roles[i], Any);
                string family = fi == null ? null : fi.GetValue(null) as string;
                bool bundled = family != null && isBundled != null && (bool)isBundled.Invoke(null, new object[] { family });
                bool sys = IsSystemFallback(family);
                if (sys) fallback = true;
                Log("FACT font " + label[i].PadRight(9) + " Theme." + roles[i].PadRight(11) + "= '" + family + "'"
                    + (bundled ? "  (bundled, loaded from fonts\\)" : "  (NOT from fonts\\)") + (sys ? "   <<<<<< SYSTEM FALLBACK" : ""));
            }
            string[] props = { "FontSm", "FontSmMedium", "FontXs", "FontTitle", "FontMono" };
            foreach (string p in props)
            {
                PropertyInfo pi = theme.GetProperty(p, Any);
                Font font = pi == null ? null : pi.GetValue(null, null) as Font;
                if (font == null) { Log("FACT Theme." + p + ": not there"); continue; }
                string face = GdiFace(font);
                bool sys = IsSystemFallback(font.FontFamily.Name) || IsSystemFallback(face);
                if (sys) fallback = true;
                Log("FACT Theme." + p.PadRight(13) + "GDI+ family '" + font.FontFamily.Name + "' "
                    + font.SizeInPoints.ToString("0.##", CultureInfo.InvariantCulture) + "pt " + font.Style
                    + "; GDI face (TextRenderer, text boxes) '" + face + "'" + (sys ? "   <<<<<< SYSTEM FALLBACK" : ""));
            }
            if (fallback)
            {
                Log("!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!");
                Log("!!! FONTS FELL BACK TO A SYSTEM FACE (Segoe UI / Consolas). THE BUNDLED FONTS DID NOT LOAD IN THIS");
                Log("!!! BUILD CONTEXT. THESE IMAGES DO NOT SHOW THE REAL TYPOGRAPHY.");
                Log("!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!");
            }
            else Log("FACT fonts: every role resolved to a bundled face in GDI+ AND in GDI; nothing fell back to Segoe UI or Consolas");
        }

        // ------------------------------------------------------------- capture

        private static string Slug(string caption)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char ch in caption.ToLowerInvariant())
                sb.Append((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') ? ch : '-');
            return sb.ToString().Trim('-');
        }

        // Control.DrawToBitmap of the whole window, cropped to the client rectangle (the borderless form
        // still carries an invisible WS_THICKFRAME around it). It sends WM_PRINT, and the default WM_PRINT
        // paints sibling controls in REVERSE z-order without clipping: a control that sits on top of
        // another one is painted first and then painted over. So this is kept as the second opinion.
        private static Bitmap CaptureDrawToBitmap(Form f)
        {
            using (Bitmap whole = new Bitmap(f.Width, f.Height, PixelFormat.Format24bppRgb))
            {
                f.DrawToBitmap(whole, new Rectangle(0, 0, f.Width, f.Height));
                Point origin = f.PointToScreen(Point.Empty);
                Rectangle client = new Rectangle(origin.X - f.Left, origin.Y - f.Top, f.ClientSize.Width, f.ClientSize.Height);
                client.Intersect(new Rectangle(0, 0, whole.Width, whole.Height));
                return whole.Clone(client, PixelFormat.Format24bppRgb);
            }
        }

        // PrintWindow makes the window paint itself through its normal WM_PAINT path, with the real
        // clip regions, into our memory DC. Nothing is shown and nothing is activated.
        private static Bitmap CapturePrintWindow(Form f, uint flags, out bool ok)
        {
            Bitmap b = new Bitmap(f.ClientSize.Width, f.ClientSize.Height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                IntPtr hdc = g.GetHdc();
                try { ok = N.PrintWindow(f.Handle, hdc, flags); }
                finally { g.ReleaseHdc(hdc); }
            }
            return b;
        }

        private static bool Same(Pix a, Pix b)
        {
            if (a.W != b.W || a.H != b.H || a.Data.Length != b.Data.Length) return false;
            for (int i = 0; i < a.Data.Length; i++) if (a.Data[i] != b.Data[i]) return false;
            return true;
        }

        // The frame that goes into tab-N.png: PrintWindow with PW_RENDERFULLCONTENT, then plain PrintWindow,
        // and DrawToBitmap only if both came back failed or blank. A frame is taken again until two in a
        // row are identical, so a control that had not finished painting cannot end up in the file.
        private static Bitmap Capture(Form f, out string method)
        {
            uint[] flags = { 3, 1 };
            string[] names = { "PrintWindow(PW_CLIENTONLY | PW_RENDERFULLCONTENT)", "PrintWindow(PW_CLIENTONLY)" };
            for (int k = 0; k < flags.Length; k++)
            {
                Bitmap prev = null;
                Pix prevPix = null;
                for (int frame = 1; frame <= 6; frame++)
                {
                    bool ok;
                    Bitmap b = CapturePrintWindow(f, flags[k], out ok);
                    Pix pix = new Pix(b);
                    if (!ok || pix.Colours(new Rectangle(0, 0, b.Width, b.Height)) < 2) { b.Dispose(); break; }
                    if (prevPix != null && Same(prevPix, pix))
                    {
                        prev.Dispose();
                        method = names[k] + ", stable after " + frame + " frames";
                        return b;
                    }
                    if (prev != null) prev.Dispose();
                    prev = b;
                    prevPix = pix;
                    Settle();
                }
                if (prev != null) prev.Dispose();
            }
            method = "Control.DrawToBitmap (FALLBACK: PrintWindow failed, came back blank, or never gave two identical frames)";
            return CaptureDrawToBitmap(f);
        }

        // The click path: ShadTabs.OnMouseClick hit-tests TabRect and sets SelectedIndex, which raises
        // SelectedChanged - the handler in MainForm.BuildUi that shows the page and re-lays it out.
        private static string SelectTab(Control tabs, int index, int count)
        {
            PropertyInfo sel = tabs.GetType().GetProperty("SelectedIndex", Any);
            if (sel != null && (int)sel.GetValue(tabs, null) == index) return "already selected (the state the window opens in)";

            Rectangle r;
            MethodInfo tabRect = tabs.GetType().GetMethod("TabRect", Any, null, new Type[] { typeof(int) }, null);
            if (tabRect != null) r = (Rectangle)tabRect.Invoke(tabs, new object[] { index });
            else { int w = (tabs.Width - 8) / count; r = new Rectangle(4 + index * w, 4, w, tabs.Height - 8); }

            MethodInfo click = typeof(Control).GetMethod("OnMouseClick", BindingFlags.Instance | BindingFlags.NonPublic);
            Point at = new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
            click.Invoke(tabs, new object[] { new MouseEventArgs(MouseButtons.Left, 1, at.X, at.Y, 0) });
            if (sel != null && (int)sel.GetValue(tabs, null) == index)
                return "ShadTabs.OnMouseClick at " + at.X + "," + at.Y + " (the handler a real click runs)";

            if (sel != null && sel.CanWrite)
            {
                sel.SetValue(tabs, index, null);
                if ((int)sel.GetValue(tabs, null) == index) return "SelectedIndex setter (FALLBACK: the click did not land)";
            }
            return "NOT SELECTED";
        }

        private static Control VisiblePage(Form f)
        {
            foreach (Control c in f.Controls)
                if (c.GetType() == typeof(Panel) && c.Visible && c.Top > 60) return c;
            return null;
        }

        private static Dictionary<object, string> FieldNames(Form f)
        {
            Dictionary<object, string> map = new Dictionary<object, string>();
            for (Type t = f.GetType(); t != null && t != typeof(Form); t = t.BaseType)
            {
                foreach (FieldInfo fi in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    object v;
                    try { v = fi.GetValue(f); } catch (Exception) { continue; }
                    if (v is Control) { if (!map.ContainsKey(v)) map[v] = fi.Name; }
                    else if (v is Control[])
                    {
                        Control[] arr = (Control[])v;
                        for (int i = 0; i < arr.Length; i++)
                            if (arr[i] != null && !map.ContainsKey(arr[i])) map[arr[i]] = fi.Name + "[" + i + "]";
                    }
                }
            }
            return map;
        }

        private static string NameOf(Control c, Dictionary<object, string> names)
        {
            string n;
            if (names.TryGetValue(c, out n)) return n;
            if (c.Parent != null && names.TryGetValue(c.Parent, out n)) return n + "." + (c is TextBoxBase ? "Inner" : c.GetType().Name);
            return "-";
        }

        private static string Describe(Control c, Dictionary<object, string> names)
        {
            string text = (c.Text == null ? "" : c.Text).Replace("\r", " ").Replace("\n", " ");
            if (text.Length > 24) text = text.Substring(0, 24) + "...";
            string n = NameOf(c, names);
            return c.GetType().Name + (n == "-" ? "" : " " + n) + (text.Length > 0 ? " \"" + text + "\"" : "");
        }

        // The part of a control that is really on screen, in the form's client coordinates.
        private static Rectangle VisibleRect(Control c, Form f)
        {
            Rectangle r = new Rectangle(Point.Empty, c.Size);
            for (Control cur = c; cur != f; cur = cur.Parent)
            {
                Control parent = cur.Parent;
                if (parent == null) return Rectangle.Empty;
                r.Offset(cur.Left, cur.Top);
                r.Intersect(parent.ClientRectangle);
                if (r.Width <= 0 || r.Height <= 0) return Rectangle.Empty;
            }
            return r;
        }

        private sealed class Tally
        {
            public int Controls, TextBoxes, TextBoxesWithText, Labels, HandDrawn, Checked;
            public readonly List<string> Flat = new List<string>();
        }

        // Every visible control: where it is, and whether its pixels are more than one flat colour.
        // A text box with text, a label with text, or a hand-drawn control that came out flat was not painted.
        private static Tally Census(Form f, Assembly app, Pix pix, Dictionary<object, string> names, string treeFile)
        {
            Tally t = new Tally();
            StringBuilder tree = new StringBuilder();
            tree.AppendLine("# type  field  x,y wxh (the part on screen, client coordinates)  \"text\"   - children are listed top of the z-order first");
            Walk(f, f, app, pix, names, 0, tree, t);
            if (treeFile != null) File.WriteAllText(treeFile, tree.ToString(), new UTF8Encoding(false));
            return t;
        }

        private static void Walk(Control c, Form f, Assembly app, Pix pix, Dictionary<object, string> names, int depth, StringBuilder tree, Tally t)
        {
            foreach (Control child in c.Controls)
            {
                if (!child.Visible) continue;
                t.Controls++;
                bool isText = child is TextBoxBase, isLabel = child is Label, isApp = child.GetType().Assembly == app;
                string text = child.Text == null ? "" : child.Text;
                if (isText) { t.TextBoxes++; if (text.Length > 0) t.TextBoxesWithText++; }
                if (isLabel) t.Labels++;
                if (isApp) t.HandDrawn++;

                string name = NameOf(child, names);
                Rectangle r = VisibleRect(child, f);
                string verdict = "";
                if (r.IsEmpty) verdict = "   (not on screen: clipped by its page, or zero-sized)";
                else if (r.Width >= 4 && r.Height >= 4 && (isApp || ((isText || isLabel) && text.Trim().Length > 0)))
                {
                    t.Checked++;
                    if (pix.Colours(r) < 2)
                    {
                        verdict = "   <<< FLAT";
                        t.Flat.Add(Describe(child, names) + " @" + r.X + "," + r.Y + " " + r.Width + "x" + r.Height);
                    }
                }

                string shown = text.Replace("\r", " ").Replace("\n", " ");
                if (shown.Length > 56) shown = shown.Substring(0, 56) + "...";
                string lower = name.ToLowerInvariant();
                if (shown.Length > 0 && (lower.Contains("token") || lower.Contains("apikey"))) shown = "(not shown)";
                tree.Append(new string(' ', depth * 2)).Append(child.GetType().Name).Append("  ").Append(name).Append("  ")
                    .Append(r.X).Append(',').Append(r.Y).Append(' ').Append(r.Width).Append('x').Append(r.Height)
                    .Append(shown.Length > 0 ? "  \"" + shown + "\"" : "").Append(verdict).AppendLine();
                Walk(child, f, app, pix, names, depth + 1, tree, t);
            }
        }

        // Where two visible sibling controls share pixels. These are the only places the two capture
        // methods are allowed to disagree (z-order), and they are worth knowing about in their own right.
        private static void Overlaps(Control c, Form f, Dictionary<object, string> names, bool[] mask, int w, int h, List<string> pairs)
        {
            List<Control> kids = new List<Control>();
            List<Rectangle> rects = new List<Rectangle>();
            foreach (Control child in c.Controls)
            {
                if (!child.Visible) continue;
                Rectangle r = VisibleRect(child, f);
                if (r.Width <= 0 || r.Height <= 0) continue;
                kids.Add(child);
                rects.Add(r);
            }
            for (int i = 0; i < kids.Count; i++)
                for (int j = i + 1; j < kids.Count; j++)
                {
                    Rectangle x = Rectangle.Intersect(rects[i], rects[j]);
                    x.Intersect(new Rectangle(0, 0, w, h));
                    if (x.Width <= 0 || x.Height <= 0) continue;
                    for (int y = x.Top; y < x.Bottom; y++)
                        for (int xx = x.Left; xx < x.Right; xx++) mask[y * w + xx] = true;
                    pairs.Add(Describe(kids[i], names) + "  OVER  " + Describe(kids[j], names) + "  share " + x.X + "," + x.Y + " "
                        + x.Width + "x" + x.Height);
                }
            foreach (Control child in kids) Overlaps(child, f, names, mask, w, h, pairs);
        }

        // total: pixels that differ at all. material: pixels outside `allowed` whose largest channel
        // difference is above 8 levels - two text renderers disagree by one level here and there, and that is noise.
        private static void Compare(Pix a, Pix b, bool[] allowed, out int total, out int outside, out int material)
        {
            total = 0; outside = 0; material = 0;
            if (a.W != b.W || a.H != b.H) { total = outside = material = -1; return; }
            for (int y = 0; y < a.H; y++)
                for (int x = 0; x < a.W; x++)
                {
                    int i = y * a.Stride + x * 3;
                    int d0 = Math.Abs(a.Data[i] - b.Data[i]), d1 = Math.Abs(a.Data[i + 1] - b.Data[i + 1]), d2 = Math.Abs(a.Data[i + 2] - b.Data[i + 2]);
                    if (d0 == 0 && d1 == 0 && d2 == 0) continue;
                    total++;
                    if (allowed != null && allowed[y * a.W + x]) continue;
                    outside++;
                    if (d0 > 8 || d1 > 8 || d2 > 8) material++;
                }
        }

        // Second opinion on a frame: Control.DrawToBitmap of the same window. The two go through different
        // paint paths (WM_PRINT against the WM_PAINT path of PrintWindow) and may only disagree where sibling
        // controls overlap. Returns the number of material differences anywhere else: 0 means the frame is confirmed.
        private static int CrossCheck(Form f, Assembly app, Pix primary, Dictionary<object, string> names, string alt, string name, bool verbose)
        {
            bool[] mask = new bool[primary.W * primary.H];
            List<string> pairs = new List<string>();
            Overlaps(f, f, names, mask, primary.W, primary.H, pairs);
            int total, outside, material;
            using (Bitmap dtb = CaptureDrawToBitmap(f))
            {
                Pix p = new Pix(dtb);
                Compare(primary, p, mask, out total, out outside, out material);
                if (!verbose) return material;

                string file = Path.Combine(alt, name + ".drawtobitmap.png");
                dtb.Save(file, ImageFormat.Png);
                string overlapFile = Path.Combine(alt, name + ".overlaps.txt");
                File.WriteAllLines(overlapFile, pairs.ToArray(), new UTF8Encoding(false));
                Tally t = Census(f, app, p, names, null);
                Log("  cross-check: Control.DrawToBitmap of the same window differs in " + total + " of " + (primary.W * primary.H)
                    + " pixels; outside the " + pairs.Count + " places where sibling controls overlap: " + outside + " pixels, of which "
                    + material + " by more than 8 levels" + (material == 0 ? "  => frame CONFIRMED" : "  => NOT CONFIRMED"));
                Log("    controls Control.DrawToBitmap left blank (it paints siblings in reverse z-order): "
                    + (t.Flat.Count == 0 ? "none" : string.Join("; ", t.Flat.ToArray())));
                Log("    kept: " + file + " and " + overlapFile);
            }
            bool ok;
            using (Bitmap plain = CapturePrintWindow(f, 1, out ok))
            {
                int t2, o2, m2;
                Compare(primary, new Pix(plain), null, out t2, out o2, out m2);
                Log("    PrintWindow without PW_RENDERFULLCONTENT: returned " + ok + ", " + (t2 == 0 ? "pixel-identical" : t2 + " pixels differ"));
            }
            return material;
        }

        private static void Blit(Bitmap src, Rectangle r, Bitmap dst, int dx, int dy)
        {
            r.Intersect(new Rectangle(0, 0, src.Width, src.Height));
            int w = Math.Min(r.Width, dst.Width - dx), h = Math.Min(r.Height, dst.Height - dy);
            if (w <= 0 || h <= 0 || dx < 0 || dy < 0) return;
            BitmapData s = src.LockBits(new Rectangle(0, 0, src.Width, src.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            BitmapData d = dst.LockBits(new Rectangle(0, 0, dst.Width, dst.Height), ImageLockMode.ReadWrite, PixelFormat.Format24bppRgb);
            try
            {
                byte[] row = new byte[w * 3];
                for (int y = 0; y < h; y++)
                {
                    IntPtr from = new IntPtr(s.Scan0.ToInt64() + (long)(r.Top + y) * s.Stride + r.Left * 3);
                    IntPtr to = new IntPtr(d.Scan0.ToInt64() + (long)(dy + y) * d.Stride + dx * 3);
                    Marshal.Copy(from, row, 0, row.Length);
                    Marshal.Copy(row, 0, to, row.Length);
                }
            }
            finally { src.UnlockBits(s); dst.UnlockBits(d); }
        }

        // A page taller than the window: one numbered capture per screenful (scrolled with the page's own
        // ShadScroll.ScrollTo, which is what the wheel and the thumb call), and the whole page stitched.
        private static int ScrolledParts(Form f, Assembly app, Dictionary<object, string> names, Control page, string outDir, string name)
        {
            if (page == null) return 0;
            Control bar = null;
            foreach (Control c in page.Controls) if (c.GetType().Name == "ShadScroll") { bar = c; break; }
            if (bar == null) return 0;
            object ch = GetProp(bar, "ContentHeight"), vh = GetProp(bar, "ViewHeight");
            MethodInfo scrollTo = bar.GetType().GetMethod("ScrollTo", Any, null, new Type[] { typeof(int) }, null);
            if (!(ch is int) || !(vh is int) || scrollTo == null)
            {
                Log("  scroll: the page has a ShadScroll but no ContentHeight / ViewHeight / ScrollTo(int) - full page NOT captured");
                return 0;
            }
            int content = (int)ch, view = (int)vh;
            if (content <= view)
            {
                Log("  scroll: content " + content + " px fits the " + view + " px view - nothing below the fold");
                return 0;
            }

            int max = content - view, written = 0, part = 0;
            List<int> offsets = new List<int>();
            for (int o = 0; o < max; o += view) offsets.Add(o);
            offsets.Add(max);
            Rectangle pr = page.Bounds;            // a page is a direct child of the form, so this is client coordinates
            using (Bitmap full = new Bitmap(f.ClientSize.Width, pr.Top + content, PixelFormat.Format24bppRgb))
            {
                foreach (int o in offsets)
                {
                    scrollTo.Invoke(bar, new object[] { o });
                    Settle();
                    object now = GetProp(bar, "Offset");
                    int at = now is int ? (int)now : o;
                    string method;
                    using (Bitmap shot = Capture(f, out method))
                    {
                        part++;
                        string file = Path.Combine(outDir, name + "-part-" + part.ToString("00", CultureInfo.InvariantCulture) + ".png");
                        shot.Save(file, ImageFormat.Png);
                        written++;
                        if (part == 1) Blit(shot, new Rectangle(0, 0, shot.Width, pr.Top), full, 0, 0);      // title bar and tab strip, once
                        Blit(shot, pr, full, pr.Left, pr.Top + at);
                        int material = CrossCheck(f, app, new Pix(shot), names, null, null, false);
                        if (material != 0) unconfirmed++;
                        Log("  wrote " + file + " (page scrolled to " + at + " of " + max + "; " + method + "; cross-check: "
                            + (material == 0 ? "confirmed" : "NOT CONFIRMED, " + material + " material differences") + ")");
                    }
                }
                string fullFile = Path.Combine(outDir, name + "-full.png");
                full.Save(fullFile, ImageFormat.Png);
                written++;
                Log("  wrote " + fullFile + " (" + full.Width + "x" + full.Height + ": " + pr.Top + " px of chrome, then the whole "
                    + content + " px page stitched from " + offsets.Count + " screenfuls; the scrollbar thumb shows once per screenful)");
            }
            scrollTo.Invoke(bar, new object[] { 0 });
            Settle();
            return written;
        }

        // How many saved frames the cross-check could not confirm; a run with any is not a clean run.
        private static int unconfirmed;
        private static bool controlFailed;

        // The cross-check must be able to say "no": the same frame with a 64x64 magenta patch painted
        // into it has to come back as (close to) 4096 material differences. Magenta, because white or
        // grey would sit within the tolerance of text that is already there.
        private static bool ControlForCrossCheck(Bitmap shot, Pix pix)
        {
            using (Bitmap damaged = (Bitmap)shot.Clone())
            {
                using (Graphics g = Graphics.FromImage(damaged)) g.FillRectangle(Brushes.Magenta, 24, 60, 64, 64);
                int total, outside, material;
                Compare(pix, new Pix(damaged), new bool[pix.W * pix.H], out total, out outside, out material);
                bool sees = material >= 3686;        // nine tenths of the patch
                Log("  control for the cross-check: the same frame with a 64x64 magenta patch is reported as " + material
                    + " material differences of 4096" + (sees ? "  => the cross-check can see damage" : "  <<< THE CROSS-CHECK IS BLIND"));
                return sees;
            }
        }

        private static int CaptureTabs(Form f, Assembly app, string outDir)
        {
            Control tabs = null;
            foreach (Control c in f.Controls) if (c.GetType().Name == "ShadTabs") { tabs = c; break; }
            if (tabs == null) { Log("FAILED: the form has no ShadTabs control"); return 0; }
            string[] captions = GetField(tabs, "items") as string[];
            if (captions == null || captions.Length == 0) { Log("FAILED: ShadTabs.items is not readable"); return 0; }
            Log("FACT tabs       " + captions.Length + ": " + string.Join(" / ", captions) + "; strip " + tabs.Width + "x" + tabs.Height
                + " at " + tabs.Left + "," + tabs.Top);
            foreach (Control c in f.Controls)
                if (c.GetType().Name == "ShadButton")
                    Log("FACT chrome     ShadButton '" + c.Text + "' at " + c.Left + "," + c.Top + " " + c.Width + "x" + c.Height);

            string alt = Path.Combine(outDir, "alt");
            Directory.CreateDirectory(alt);
            Dictionary<object, string> names = FieldNames(f);
            int written = 0;
            for (int i = 0; i < captions.Length; i++)
            {
                string how = SelectTab(tabs, i, captions.Length);
                Settle();
                string name = "tab-" + i + "-" + Slug(captions[i]);
                Control page = VisiblePage(f);
                Log("");
                Log("TAB " + i + " '" + captions[i] + "'  selected by: " + how);
                Log("  page " + (page == null ? "(no page panel is visible)" : NameOf(page, names) + ": " + PageFacts(page))
                    + "; client now " + f.ClientSize.Width + "x" + f.ClientSize.Height);
                for (int attempt = 1; attempt <= 3; attempt++)
                {
                    string method;
                    using (Bitmap shot = Capture(f, out method))
                    {
                        string file = Path.Combine(outDir, name + ".png");
                        shot.Save(file, ImageFormat.Png);
                        Log("  wrote " + file + " (" + shot.Width + "x" + shot.Height + ", 24bpp, " + method + ")");
                        Pix pix = new Pix(shot);
                        Tally t = Census(f, app, pix, names, Path.Combine(alt, name + ".controls.txt"));
                        Log("  census: " + t.Controls + " visible controls (" + t.HandDrawn + " hand-drawn, " + t.Labels + " labels, " + t.TextBoxes
                            + " text boxes of which " + t.TextBoxesWithText + " hold text); " + t.Checked + " checked for ink; came out FLAT: "
                            + (t.Flat.Count == 0 ? "none" : string.Join("; ", t.Flat.ToArray())));
                        int material = CrossCheck(f, app, pix, names, alt, name, true);
                        if (i == 0 && attempt == 1 && !ControlForCrossCheck(shot, pix)) controlFailed = true;
                        if (material == 0) break;            // the FLAT list above is information, the cross-check is the verdict
                        if (attempt == 3) { unconfirmed++; Log("  WARNING: this frame could not be confirmed in 3 attempts - look at it before trusting it"); }
                        else { Log("  not confirmed - capturing this tab again"); Settle(); }
                    }
                }
                written++;
                written += ScrolledParts(f, app, names, page, outDir, name);
            }
            return written;
        }
    }
}
