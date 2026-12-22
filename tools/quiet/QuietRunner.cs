// pcm-quiet - runs tests\run-tests.cmd, unmodified, where the owner of this PC cannot notice it.
//
// Run the normal way, the two suites show a window, take the focus, register real global hotkeys
// (F8 and F9, then F7 and F6) and write to the clipboard, while the owner may be in a fullscreen
// game. The script is not changed for that. The place it runs in is.
//
//   launcher (this exe; it stays on the owner's desktop and creates no window there):
//     * takes a machine-wide mutex, so that two quiet runs never share the loopback ports the
//       suites listen on, and waits for a test run somebody started outside this tool to end;
//     * opens the logon session's own non-interactive WINDOW STATION (CreateWindowStation with no
//       name: an unelevated process gets Service-0x0-<logon id>$, created on first use) and makes
//       a fresh desktop inside it. A window station owns its own clipboard, its own atom table
//       and its own desktops, and only WinSta0 is interactive: on any other station the system
//       itself refuses RegisterHotKey (error 1459) and SendInput (error 5), nothing is ever
//       composed on a screen and there is no foreground window;
//     * starts cmd.exe there - suspended, with no console window, inside a kill-on-close job -
//       with the script as its command line. csc.exe and both test exes are cmd's children, so
//       they inherit the station, the job, the redirected output and the environment (a TEMP of
//       their own, POE_FRAMES) and nothing in run-tests.cmd has to be repeated here;
//     * before the script, starts itself there as a probe and refuses to go on unless the probe
//       is on that station, sees a clipboard write move the station's own counter while the
//       owner's stays where it was, and is refused both a hotkey and a synthetic input;
//     * while anything it started is alive, samples the owner's desktop every 100 ms - the
//       foreground window, every top-level window, the clipboard sequence number - and keeps one
//       harmless hotkey (Ctrl+Alt+Shift+F24) registered there, to show at the end that a chord
//       held on the owner's side was never disturbed.
//
// What this does NOT give you: a hotkey cannot be registered inside the station at all. The
// application under test therefore always sees its hotkeys refused, and a test whose only
// evidence is "a second window could not take the key" passes without proving anything.
// The station is not a security boundary either (any process of the same user can open it),
// and it outlives the run: its clipboard and atoms are what the previous quiet run left.
//
// Exit code: the script's own (0 = both suites green, 1 = a build or a test failed), or
//   90 bad arguments   93 refused: a guard failed, the script was not run   94 gave up waiting for a free slot
//   95 a loopback port was taken (a clash with another run, NOT a test failure: run it again)
//   97 isolation breach seen on the owner's desktop   98 timeout, everything was killed   99 internal error
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace PcmQuiet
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

    [StructLayout(LayoutKind.Sequential)]
    internal struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        public int bInheritHandle;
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

    [StructLayout(LayoutKind.Sequential)]
    internal struct USEROBJECTFLAGS
    {
        public int fInherit, fReserved;
        public uint dwFlags;
    }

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

    internal delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    internal static class N
    {
        public const uint SEM_FAILCRITICALERRORS = 0x0001, SEM_NOGPFAULTERRORBOX = 0x0002, SEM_NOOPENFILEERRORBOX = 0x8000;
        public const uint GENERIC_READ = 0x80000000, GENERIC_ALL = 0x10000000, FILE_APPEND_DATA = 0x0004, SYNCHRONIZE = 0x00100000;
        public const uint WINSTA_ALL_ACCESS = 0x000F037F;
        public const uint CREATE_SUSPENDED = 0x00000004, CREATE_NO_WINDOW = 0x08000000;
        public const int STARTF_USESTDHANDLES = 0x00000100, STARTF_FORCEOFFFEEDBACK = 0x00000080;
        public const int UOI_FLAGS = 1, UOI_NAME = 2;
        public const uint WSF_VISIBLE = 0x0001;
        public const uint WAIT_OBJECT_0 = 0;
        public const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002, MOD_SHIFT = 0x0004, MOD_NOREPEAT = 0x4000, VK_F24 = 0x87;
        public const int ERROR_HOTKEY_ALREADY_REGISTERED = 1409;
        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        public static readonly IntPtr INVALID_HANDLE = new IntPtr(-1);

        [DllImport("kernel32.dll")] public static extern uint SetErrorMode(uint mode);
        [DllImport("kernel32.dll")] public static extern void SetLastError(uint code);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern uint WaitForSingleObject(IntPtr handle, uint ms);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GetExitCodeProcess(IntPtr process, out uint code);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool TerminateProcess(IntPtr process, uint code);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateFileW(string name, uint access, uint share, ref SECURITY_ATTRIBUTES security,
            uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateJobObjectW(IntPtr security, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int length);
        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "SetInformationJobObject")]
        public static extern bool SetInformationJobObjectUi(IntPtr job, int infoClass, ref uint restrictions, int length);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool QueryInformationJobObject(IntPtr job, int infoClass, out JOBOBJECT_BASIC_ACCOUNTING_INFORMATION info, int length, IntPtr returned);
        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "QueryInformationJobObject")]
        public static extern bool QueryInformationJobObjectRaw(IntPtr job, int infoClass, IntPtr buffer, int length, IntPtr returned);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool TerminateJobObject(IntPtr job, uint code);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CreateProcessW(string application, StringBuilder commandLine, IntPtr processSecurity,
            IntPtr threadSecurity, bool inheritHandles, uint flags, IntPtr environment, string directory,
            ref STARTUPINFO startup, out PROCESS_INFORMATION info);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateWindowStationW(string name, uint flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SetProcessWindowStation(IntPtr station);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr GetProcessWindowStation();
        [DllImport("user32.dll", SetLastError = true)] public static extern bool CloseWindowStation(IntPtr station);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr devmode, uint flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr GetThreadDesktop(uint threadId);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool GetUserObjectInformationW(IntPtr handle, int index, byte[] info, int length, out int needed);
        [DllImport("user32.dll", SetLastError = true, EntryPoint = "GetUserObjectInformationW")]
        public static extern bool GetUserObjectFlags(IntPtr handle, int index, ref USEROBJECTFLAGS info, int length, out int needed);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint count, INPUT[] inputs, int size);
        [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] public static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool EnumDesktopWindows(IntPtr desktop, EnumWindowsProc callback, IntPtr parameter);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    }

    // Everything the launcher prints also goes into quiet-report.txt, so a run can be read afterwards.
    internal static class Out
    {
        private static readonly object gate = new object();
        private static string file;

        public static void To(string path)
        {
            file = path;
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { }
        }

        public static void Say(string line)
        {
            lock (gate)
            {
                Console.WriteLine(line);
                if (file == null) return;
                try { File.AppendAllText(file, line + "\r\n", new UTF8Encoding(false)); }
                catch (Exception) { /* a report that cannot be written must not take the run down */ }
            }
        }
    }

    internal static class Win
    {
        public static string ObjectName(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return "";
            byte[] buf = new byte[512];
            int needed;
            if (!N.GetUserObjectInformationW(handle, N.UOI_NAME, buf, buf.Length, out needed)) return "";
            string s = Encoding.Unicode.GetString(buf, 0, Math.Min(needed, buf.Length));
            int nul = s.IndexOf('\0');
            return nul >= 0 ? s.Substring(0, nul) : s;
        }

        // true = the station a screen, a keyboard and a mouse are attached to. `known` is false when the flags cannot be read.
        public static bool IsInteractive(IntPtr station, out bool known)
        {
            USEROBJECTFLAGS f = new USEROBJECTFLAGS();
            int needed;
            known = N.GetUserObjectFlags(station, N.UOI_FLAGS, ref f, Marshal.SizeOf(typeof(USEROBJECTFLAGS)), out needed);
            return known && (f.dwFlags & N.WSF_VISIBLE) != 0;
        }

        public static string InputDesktopName()
        {
            IntPtr h = N.OpenInputDesktop(0, false, 0x0001 /* DESKTOP_READOBJECTS */);
            if (h == IntPtr.Zero) return "";
            try { return ObjectName(h); }
            finally { N.CloseDesktop(h); }
        }

        public static string ProcessImage(int pid)
        {
            try { using (Process p = Process.GetProcessById(pid)) return p.ProcessName; }
            catch (Exception) { return "?"; }
        }

        // FILETIME of the process start, 0 when it cannot be read. Together with the pid it names one process, not a reused number.
        public static long CreationTime(int pid)
        {
            IntPtr h = N.OpenProcess(N.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return 0;
            try
            {
                long c, e, k, u;
                return N.GetProcessTimes(h, out c, out e, out k, out u) ? c : 0;
            }
            finally { N.CloseHandle(h); }
        }
    }

    // What can be seen from the owner's own desktop while our processes run. Nothing in here writes,
    // sends or activates anything: every call is a read.
    internal sealed class Witness
    {
        private const int PidCapacity = 1024;
        private readonly IntPtr job, privateDesktop, pidBuffer;
        private readonly int selfPid;
        private readonly ManualResetEvent stop = new ManualResetEvent(false);
        private readonly Thread thread;
        private readonly EnumWindowsProc ownerCensus, privateCensus;
        private readonly Stopwatch clock = new Stopwatch();
        private HashSet<int> current = new HashSet<int>();
        private int censusAll, censusJob, censusSelf, censusSeen;
        private IntPtr lastForeground = IntPtr.Zero;
        private uint lastClip;
        private bool first = true;

        public string ThreadDesktop = "";
        public int Samples, ForegroundOurs, ForegroundChanges, ForegroundNone;
        public int OwnerDesktopWindowsMax, OwnerDesktopOursMax, OwnerDesktopOursSamples, OwnerDesktopSelfMax;
        public int PrivateDesktopOursMax, PrivateDesktopOursSamples, PrivateDesktopEnumFailures, PrivateDesktopEnumError;
        public int JobProcessesPeak, ClipChanges;
        public double Seconds;
        public bool ControlRan, ControlFires, ControlQuiet;
        public readonly HashSet<int> JobPidsEver = new HashSet<int>();
        public readonly Dictionary<int, string> ForegroundOwners = new Dictionary<int, string>();
        public readonly Dictionary<int, string> ForeignRuns = new Dictionary<int, string>();
        public readonly List<string> Breaches = new List<string>();
        // "--- <name> suite" lines of the script's log, with the second each one appeared at.
        public readonly List<KeyValuePair<string, double>> Milestones = new List<KeyValuePair<string, double>>();
        private volatile string watchedLog;
        private readonly Stopwatch watchClock = new Stopwatch();
        private long watchedTo;
        private string watchedTail = "";

        public Witness(IntPtr job, IntPtr privateDesktop)
        {
            this.job = job;
            this.privateDesktop = privateDesktop;
            selfPid = Process.GetCurrentProcess().Id;
            pidBuffer = Marshal.AllocHGlobal(8 + IntPtr.Size * PidCapacity);
            ownerCensus = OwnerCensus;
            privateCensus = PrivateCensus;
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Name = "witness";
        }

        public void Start() { thread.Start(); }

        // From now on the log is read as it grows, so that the report can say how long each part took.
        public void Watch(string logFile)
        {
            watchClock.Restart();
            watchedLog = logFile;
        }

        private void ReadMilestones()
        {
            string file = watchedLog;
            if (file == null) return;
            try
            {
                using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Length <= watchedTo) return;
                    fs.Seek(watchedTo, SeekOrigin.Begin);
                    byte[] buf = new byte[(int)Math.Min(fs.Length - watchedTo, 4 * 1024 * 1024)];
                    int got = fs.Read(buf, 0, buf.Length);
                    watchedTo += got;
                    string text = watchedTail + Encoding.UTF8.GetString(buf, 0, got);
                    int lastBreak = text.LastIndexOf('\n');
                    watchedTail = lastBreak < 0 ? text : text.Substring(lastBreak + 1);
                    if (watchedTail.Length > 4096) watchedTail = "";
                    if (lastBreak < 0) return;
                    foreach (string line in text.Substring(0, lastBreak).Split('\n'))
                        if (line.StartsWith("--- ", StringComparison.Ordinal))
                            Milestones.Add(new KeyValuePair<string, double>(line.Substring(4).Trim(), watchClock.Elapsed.TotalSeconds));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public void Stop()
        {
            stop.Set();
            thread.Join(5000);
        }

        // The one question every sample asks: does this process id belong to us?
        private static bool Ours(int pid, HashSet<int> jobPids, int self)
        {
            return pid != 0 && (pid == self || jobPids.Contains(pid));
        }

        private bool OwnerCensus(IntPtr window, IntPtr parameter)
        {
            int pid;
            N.GetWindowThreadProcessId(window, out pid);
            censusAll++;
            if (pid == selfPid) censusSelf++;
            else if (current.Contains(pid)) censusJob++;
            return true;
        }

        private bool PrivateCensus(IntPtr window, IntPtr parameter)
        {
            int pid;
            N.GetWindowThreadProcessId(window, out pid);
            censusSeen++;
            if (current.Contains(pid)) censusJob++;
            return true;
        }

        private HashSet<int> JobPids()
        {
            HashSet<int> set = new HashSet<int>();
            if (!N.QueryInformationJobObjectRaw(job, 3 /* JobObjectBasicProcessIdList */, pidBuffer, 8 + IntPtr.Size * PidCapacity, IntPtr.Zero))
                return set;
            int listed = Marshal.ReadInt32(pidBuffer, 4);
            for (int i = 0; i < listed && i < PidCapacity; i++)
                set.Add((int)Marshal.ReadIntPtr(pidBuffer, 8 + i * IntPtr.Size).ToInt64());
            return set;
        }

        private void Loop()
        {
            ThreadDesktop = Win.ObjectName(N.GetThreadDesktop(N.GetCurrentThreadId()));
            clock.Start();
            Sample();
            // One sample per 100 ms of wall clock, whatever a sample itself costs.
            for (long due = 100; ; due += 100)
            {
                long wait = due - clock.ElapsedMilliseconds;
                if (stop.WaitOne(wait > 0 ? (int)wait : 0)) break;
                Sample();
            }
            Sample();
            clock.Stop();
            Seconds = clock.Elapsed.TotalSeconds;
        }

        private void Sample()
        {
            Samples++;
            current = JobPids();
            foreach (int p in current) JobPidsEver.Add(p);
            if (current.Count > JobProcessesPeak) JobProcessesPeak = current.Count;

            IntPtr fg = N.GetForegroundWindow();
            int fgPid = 0;
            if (fg == IntPtr.Zero) ForegroundNone++;
            else N.GetWindowThreadProcessId(fg, out fgPid);
            if (!first && fg != lastForeground) ForegroundChanges++;
            lastForeground = fg;
            if (fgPid != 0 && !ForegroundOwners.ContainsKey(fgPid))
                ForegroundOwners[fgPid] = Win.ProcessImage(fgPid) + " (pid " + fgPid + ", first at " + clock.Elapsed.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s)";
            if (Ours(fgPid, current, selfPid))
            {
                ForegroundOurs++;
                if (Breaches.Count < 20)
                    Breaches.Add("sample " + Samples + ": the foreground window 0x" + fg.ToInt64().ToString("X") + " belongs to pid " + fgPid
                        + " (" + Win.ProcessImage(fgPid) + "), which is one of ours");
            }
            if (!ControlRan && fgPid != 0)
            {
                // The same question, asked with a list that DOES hold the foreground owner: it has to answer "ours".
                HashSet<int> rigged = new HashSet<int>();
                rigged.Add(fgPid);
                ControlFires = Ours(fgPid, rigged, selfPid);
                ControlQuiet = !Ours(fgPid, current, selfPid);
                ControlRan = true;
            }

            censusAll = 0; censusJob = 0; censusSelf = 0;
            N.EnumWindows(ownerCensus, IntPtr.Zero);
            if (censusAll > OwnerDesktopWindowsMax) OwnerDesktopWindowsMax = censusAll;
            if (censusSelf > OwnerDesktopSelfMax) OwnerDesktopSelfMax = censusSelf;
            if (censusJob > 0)
            {
                OwnerDesktopOursSamples++;
                if (censusJob > OwnerDesktopOursMax) OwnerDesktopOursMax = censusJob;
                if (Breaches.Count < 20)
                    Breaches.Add("sample " + Samples + ": " + censusJob + " top-level window(s) of our job are on the owner's desktop");
            }

            // EnumDesktopWindows answers FALSE, with no error, for a desktop that has no top-level window at all.
            censusJob = 0;
            censusSeen = 0;
            N.SetLastError(0);
            bool listed = N.EnumDesktopWindows(privateDesktop, privateCensus, IntPtr.Zero);
            int listError = listed ? 0 : Marshal.GetLastWin32Error();
            if (!listed && censusSeen == 0 && listError != 0)
            {
                PrivateDesktopEnumFailures++;
                PrivateDesktopEnumError = listError;
            }
            if (censusJob > 0) PrivateDesktopOursSamples++;
            if (censusJob > PrivateDesktopOursMax) PrivateDesktopOursMax = censusJob;

            uint clip = N.GetClipboardSequenceNumber();
            if (!first && clip != lastClip) ClipChanges++;
            lastClip = clip;

            if (Samples % 10 == 0) LookForForeignRuns();      // once a second: listing every process is not free
            ReadMilestones();
            first = false;
        }

        // A test run somebody started outside this tool listens on the same ports.
        private void LookForForeignRuns()
        {
            foreach (KeyValuePair<int, string> kv in Runner.TestProcesses())
                if (!current.Contains(kv.Key) && !JobPidsEver.Contains(kv.Key) && !ForeignRuns.ContainsKey(kv.Key))
                    ForeignRuns[kv.Key] = kv.Value + " (pid " + kv.Key + ", seen from " + clock.Elapsed.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s)";
        }
    }

    internal sealed class Check
    {
        public string Suite, Group, Verdict, Name, Detail;
    }

    internal sealed class SuiteTally
    {
        public string Name, LastLine = "";
        public int Passed, Failed, Skipped, Listener;
    }

    internal static class Runner
    {
        private const string MutexName = "Global\\pcm-quiet-loopback-8781-8794";
        private const int FirstPort = 8781, LastPort = 8794;
        private const int ProbeHotkeyId = 0x5A17;
        // How long the probe keeps its one window alive, so that the census of the private desktop has something to find.
        private const int LingerMs = 1200;
        private const uint ProbeMods = N.MOD_ALT | N.MOD_CONTROL | N.MOD_SHIFT | N.MOD_NOREPEAT;
        // How tests\*.cs word a listener that could not be opened (TelegramTests, WiringTests).
        private static readonly string[] ListenerFailures = { "could not open a local listener:", "no local listener:" };

        [STAThread]
        private static int Main(string[] args)
        {
            Dictionary<string, string> opt = ParseArgs(args);
            if (opt.ContainsKey("inside")) return Inside.Report(opt);
            try { Console.OutputEncoding = new UTF8Encoding(false); } catch (Exception) { }
            try { return Launch(opt); }
            catch (Exception ex)
            {
                Out.Say("INTERNAL ERROR: " + ex);
                return 99;
            }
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

        private static int IntOpt(Dictionary<string, string> opt, string key, int fallback, int min, int max)
        {
            string s;
            int v;
            if (!opt.TryGetValue(key, out s) || !int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) v = fallback;
            return Math.Max(min, Math.Min(max, v));
        }

        private static string Quote(string s)
        {
            return "\"" + s + "\"";
        }

        private static string Num(double v, string format)
        {
            return v.ToString(format, CultureInfo.InvariantCulture);
        }

        // The test exes run-tests.cmd builds are named PoEChatMacro-<suite>-tests-<random>.exe.
        public static Dictionary<int, string> TestProcesses()
        {
            Dictionary<int, string> found = new Dictionary<int, string>();
            Process[] all;
            try { all = Process.GetProcesses(); }
            catch (Exception) { return found; }
            foreach (Process p in all)
            {
                try
                {
                    string n = p.ProcessName;
                    if (n.StartsWith("PoEChatMacro-", StringComparison.OrdinalIgnoreCase) && n.IndexOf("-tests-", StringComparison.OrdinalIgnoreCase) > 0)
                        found[p.Id] = n;
                }
                catch (Exception) { }
                finally { p.Dispose(); }
            }
            return found;
        }

        private static List<int> BusyPorts()
        {
            List<int> busy = new List<int>();
            try
            {
                foreach (IPEndPoint ep in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
                    if (ep.Port >= FirstPort && ep.Port <= LastPort && !busy.Contains(ep.Port)) busy.Add(ep.Port);
            }
            catch (Exception) { }
            busy.Sort();
            return busy;
        }

        private static string OwnerProgram()
        {
            List<string> seen = new List<string>();
            Process[] ps;
            try { ps = Process.GetProcessesByName("PoEChatMacro"); }
            catch (Exception) { return "(could not be listed)"; }
            foreach (Process p in ps)
            {
                long started = Win.CreationTime(p.Id);
                seen.Add("pid " + p.Id + " started " + (started == 0 ? "?" : DateTime.FromFileTime(started).ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)));
                p.Dispose();
            }
            seen.Sort(StringComparer.Ordinal);
            return seen.Count == 0 ? "not running" : string.Join("; ", seen.ToArray());
        }

        // A second thread asks for the chord the main thread holds. Refused with 1409 = it is held.
        private static bool HeldAgainstASecondRegistration(out int error)
        {
            bool got = false;
            int err = 0;
            Thread t = new Thread(delegate()
            {
                got = N.RegisterHotKey(IntPtr.Zero, ProbeHotkeyId + 1, ProbeMods, N.VK_F24);
                err = got ? 0 : Marshal.GetLastWin32Error();
                if (got) N.UnregisterHotKey(IntPtr.Zero, ProbeHotkeyId + 1);
            });
            t.Start();
            t.Join();
            error = err;
            return !got && err == N.ERROR_HOTKEY_ALREADY_REGISTERED;
        }

        private static IntPtr MakeJob(bool belowNormal, out string why)
        {
            why = "";
            IntPtr job = N.CreateJobObjectW(IntPtr.Zero, null);
            if (job == IntPtr.Zero) { why = "CreateJobObject, win32 error " + Marshal.GetLastWin32Error(); return IntPtr.Zero; }
            JOBOBJECT_EXTENDED_LIMIT_INFORMATION ext = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            // KILL_ON_JOB_CLOSE | DIE_ON_UNHANDLED_EXCEPTION: nothing outlives this process, and a crash never opens a dialog
            ext.BasicLimitInformation.LimitFlags = 0x2000 | 0x0400;
            if (belowNormal)
            {
                ext.BasicLimitInformation.LimitFlags |= 0x0020;        // PRIORITY_CLASS
                ext.BasicLimitInformation.PriorityClass = 0x4000;      // BELOW_NORMAL_PRIORITY_CLASS
            }
            if (!N.SetInformationJobObject(job, 9, ref ext, Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION))))
            {
                why = "job limits, win32 error " + Marshal.GetLastWin32Error();
                N.CloseHandle(job);
                return IntPtr.Zero;
            }
            // SYSTEMPARAMETERS | DISPLAYSETTINGS | DESKTOP | EXITWINDOWS. The clipboard is NOT denied here: the
            // suites test it, and in the private station it is not the owner's.
            uint ui = 0x0008 | 0x0010 | 0x0040 | 0x0080;
            if (!N.SetInformationJobObjectUi(job, 4, ref ui, sizeof(uint)))
            {
                why = "job UI limits, win32 error " + Marshal.GetLastWin32Error();
                N.CloseHandle(job);
                return IntPtr.Zero;
            }
            return job;
        }

        private static IntPtr OpenInheritable(string path, uint access, uint disposition, out int error)
        {
            SECURITY_ATTRIBUTES sa = new SECURITY_ATTRIBUTES();
            sa.nLength = Marshal.SizeOf(typeof(SECURITY_ATTRIBUTES));
            sa.bInheritHandle = 1;
            IntPtr h = N.CreateFileW(path, access, 0x0001 | 0x0002 /* share read and write */, ref sa, disposition, 0x80, IntPtr.Zero);
            error = Marshal.GetLastWin32Error();
            return h;
        }

        // One process: in the private station, in the job, its output appended to a file. Returns its exit code,
        // 98 when it had to be killed (`why` says so), or -1 with `why` when it could not be started at all.
        private static int RunIsolated(string application, string commandLine, string directory, string desktop, IntPtr job,
            string outputFile, int timeoutSec, out string why)
        {
            why = "";
            int err;
            IntPtr nul = OpenInheritable("NUL", N.GENERIC_READ, 3 /* OPEN_EXISTING */, out err);
            if (nul == N.INVALID_HANDLE) { why = "cannot open NUL, win32 error " + err; return -1; }
            IntPtr log = OpenInheritable(outputFile, N.FILE_APPEND_DATA | N.SYNCHRONIZE, 4 /* OPEN_ALWAYS */, out err);
            if (log == N.INVALID_HANDLE) { N.CloseHandle(nul); why = "cannot open " + outputFile + ", win32 error " + err; return -1; }

            STARTUPINFO si = new STARTUPINFO();
            si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
            si.lpDesktop = desktop;
            si.dwFlags = N.STARTF_USESTDHANDLES | N.STARTF_FORCEOFFFEEDBACK;      // no "app starting" cursor either
            si.hStdInput = nul;
            si.hStdOutput = log;
            si.hStdError = log;
            PROCESS_INFORMATION pi;
            bool started = N.CreateProcessW(application, new StringBuilder(commandLine), IntPtr.Zero, IntPtr.Zero, true,
                N.CREATE_SUSPENDED | N.CREATE_NO_WINDOW, IntPtr.Zero, directory, ref si, out pi);
            err = Marshal.GetLastWin32Error();
            N.CloseHandle(nul);
            N.CloseHandle(log);
            if (!started) { why = "CreateProcess failed, win32 error " + err; return -1; }
            try
            {
                if (!N.AssignProcessToJobObject(job, pi.hProcess))
                {
                    why = "the process could not be put into the job, win32 error " + Marshal.GetLastWin32Error() + "; it was never resumed";
                    N.TerminateProcess(pi.hProcess, 93);
                    return -1;
                }
                N.ResumeThread(pi.hThread);
                if (N.WaitForSingleObject(pi.hProcess, (uint)timeoutSec * 1000) != N.WAIT_OBJECT_0)
                {
                    N.TerminateJobObject(job, 98);
                    N.WaitForSingleObject(pi.hProcess, 5000);
                    why = "still running after " + timeoutSec + " s - the whole job was terminated";
                    return 98;
                }
                uint code;
                if (!N.GetExitCodeProcess(pi.hProcess, out code)) code = 99;
                return (int)code;
            }
            finally
            {
                N.CloseHandle(pi.hThread);
                N.CloseHandle(pi.hProcess);
            }
        }

        private static Dictionary<string, string> ReadFacts(string file)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(file)) return d;
            foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
            {
                int eq = line.IndexOf('=');
                if (eq > 0) d[line.Substring(0, eq)] = line.Substring(eq + 1);
            }
            return d;
        }

        private static string Fact(Dictionary<string, string> d, string key)
        {
            string v;
            return d != null && d.TryGetValue(key, out v) ? v : "(missing)";
        }

        private static int Launch(Dictionary<string, string> opt)
        {
            string tree, outDir;
            if (!opt.TryGetValue("tree", out tree) || tree.Trim().Length == 0 || !opt.TryGetValue("out", out outDir) || outDir.Trim().Length == 0)
            {
                Console.WriteLine("usage: pcm-quiet.exe --tree=<poe-chat-macro folder> --out=<folder> [--script=<.cmd, default tests\\run-tests.cmd>]");
                Console.WriteLine("       [--frames=<folder for POE_FRAMES>] [--timeout=<s, 900>] [--wait=<s, 1800>] [--probe] [--keep-temp] [--head=<text>]");
                return 90;
            }
            tree = Path.GetFullPath(tree.Trim()).TrimEnd('\\');
            outDir = Path.GetFullPath(outDir.Trim()).TrimEnd('\\');
            string script;
            if (!opt.TryGetValue("script", out script) || script.Trim().Length == 0) script = "tests\\run-tests.cmd";
            script = Path.IsPathRooted(script) ? Path.GetFullPath(script) : Path.GetFullPath(Path.Combine(tree, script));
            bool probeOnly = opt.ContainsKey("probe");
            if (!Directory.Exists(tree)) { Console.WriteLine("no such folder: " + tree); return 90; }
            if (!probeOnly && !File.Exists(script)) { Console.WriteLine("no such script: " + script); return 90; }
            if (script.IndexOf('"') >= 0 || script.IndexOf('%') >= 0)
            {
                Console.WriteLine("the script path may not contain a quote or a percent sign: " + script);
                return 90;
            }
            int timeoutSec = IntOpt(opt, "timeout", 900, 10, 7200);
            int waitSec = IntOpt(opt, "wait", 1800, 0, 86400);
            Directory.CreateDirectory(outDir);
            Out.To(Path.Combine(outDir, "quiet-report.txt"));

            int self = Process.GetCurrentProcess().Id;
            string head;
            opt.TryGetValue("head", out head);
            Out.Say("pcm-quiet, pid " + self + ", " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            Out.Say("tree      " + tree + (string.IsNullOrEmpty(head) ? "" : "   (" + head + ")"));
            Out.Say("script    " + (probeOnly ? "(none: --probe)" : script));
            Out.Say("output    " + outDir);

            // Inherited by every process started below: one that cannot start, or that crashes, must not put a
            // system error box on the owner's screen.
            N.SetErrorMode(N.SEM_FAILCRITICALERRORS | N.SEM_NOGPFAULTERRORBOX | N.SEM_NOOPENFILEERRORBOX);

            // ---- one run at a time
            bool createdNew;
            using (Mutex slot = new Mutex(false, MutexName, out createdNew))
            {
                Stopwatch waited = Stopwatch.StartNew();
                bool mine;
                try
                {
                    mine = slot.WaitOne(0);
                    if (!mine)
                    {
                        Out.Say("waiting   another quiet run holds the slot (up to " + waitSec + " s)");
                        mine = slot.WaitOne(TimeSpan.FromSeconds(waitSec));
                    }
                }
                catch (AbandonedMutexException) { mine = true; }      // its holder died: the slot is ours
                if (!mine)
                {
                    Out.Say("GAVE UP: another quiet run still holds the slot after " + waitSec + " s. Nothing was run.");
                    return 94;
                }
                try { return Slot(opt, tree, outDir, script, probeOnly, timeoutSec, waitSec, waited, self); }
                finally { slot.ReleaseMutex(); }
            }
        }

        private static int Slot(Dictionary<string, string> opt, string tree, string outDir, string script, bool probeOnly,
            int timeoutSec, int waitSec, Stopwatch waited, int self)
        {
            // ---- a test run started outside this tool, or anything else on our ports
            bool saidWaiting = false;
            while (true)
            {
                Dictionary<int, string> foreign = TestProcesses();
                List<int> busy = BusyPorts();
                if (foreign.Count == 0 && busy.Count == 0) break;
                string what = "";
                foreach (KeyValuePair<int, string> kv in foreign) what += (what.Length > 0 ? ", " : "") + kv.Value + " (pid " + kv.Key + ")";
                if (busy.Count > 0)
                {
                    string ports = "";
                    foreach (int p in busy) ports += (ports.Length > 0 ? "," : "") + p.ToString(CultureInfo.InvariantCulture);
                    what += (what.Length > 0 ? "; " : "") + "loopback port(s) " + ports + " are listening";
                }
                if (waited.Elapsed.TotalSeconds > waitSec)
                {
                    Out.Say("GAVE UP: somebody else's test run is still in the way after " + waitSec + " s: " + what + ". Nothing was run.");
                    return 94;
                }
                if (!saidWaiting) Out.Say("waiting   a test run that was not started here is in flight: " + what);
                saidWaiting = true;
                Thread.Sleep(1000);
            }
            if (waited.Elapsed.TotalSeconds >= 1) Out.Say("waited    " + Num(waited.Elapsed.TotalSeconds, "0") + " s for a free slot");

            // ---- where this process is, and the owner's side before anything is started
            string exe = Assembly.GetExecutingAssembly().Location;
            IntPtr originalStation = N.GetProcessWindowStation();
            string ownStation = Win.ObjectName(originalStation);
            string ownDesktop = Win.ObjectName(N.GetThreadDesktop(N.GetCurrentThreadId()));
            string inputDesktop = Win.InputDesktopName();
            string ownerBefore = OwnerProgram();
            uint clipBefore = N.GetClipboardSequenceNumber();
            bool hotkeyHeld = N.RegisterHotKey(IntPtr.Zero, ProbeHotkeyId, ProbeMods, N.VK_F24);
            int hotkeyError = hotkeyHeld ? 0 : Marshal.GetLastWin32Error();
            bool hadHotkey = hotkeyHeld;
            int secondError = 0;
            bool conflictSeen = hotkeyHeld && HeldAgainstASecondRegistration(out secondError);
            Out.Say("");
            Out.Say("== the owner's side, before");
            Out.Say("this launcher              window station " + ownStation + ", desktop " + ownDesktop + "; the input desktop is "
                + (inputDesktop.Length == 0 ? "(could not be opened)" : inputDesktop));
            Out.Say("owner's PoEChatMacro.exe   " + ownerBefore);
            Out.Say("clipboard sequence number  " + clipBefore);
            if (hadHotkey)
                Out.Say("hotkey probe               Ctrl+Alt+Shift+F24 is now registered here. Control: a second registration of it from this desktop -> error "
                    + secondError + (conflictSeen ? " (1409 = already registered: a conflict shows)" : "  <<< EXPECTED 1409"));
            else
                Out.Say("hotkey probe               NOT AVAILABLE: Ctrl+Alt+Shift+F24 could not be registered here (win32 error " + hotkeyError
                    + "), so this run cannot show that a chord held on the owner's side survives it");

            IntPtr station = IntPtr.Zero, desktop = IntPtr.Zero, job = IntPtr.Zero;
            Witness witness = null;
            string temp = null;
            try
            {
                // ---- the private station and its desktop
                station = N.CreateWindowStationW(null, 0, N.WINSTA_ALL_ACCESS, IntPtr.Zero);
                if (station == IntPtr.Zero)
                {
                    Out.Say("REFUSED: CreateWindowStation failed, win32 error " + Marshal.GetLastWin32Error() + ". Nothing was started.");
                    return 93;
                }
                string stationName = Win.ObjectName(station);
                bool known;
                bool interactive = Win.IsInteractive(station, out known);
                string deskName = "pcm-quiet-" + self;
                // CreateDesktop works on the calling process's window station, so this process visits the new one
                // for exactly one call. It owns no window and no hook, and it is single-threaded at this point.
                if (!N.SetProcessWindowStation(station))
                {
                    Out.Say("REFUSED: SetProcessWindowStation failed, win32 error " + Marshal.GetLastWin32Error() + ". Nothing was started.");
                    return 93;
                }
                desktop = N.CreateDesktopW(deskName, IntPtr.Zero, IntPtr.Zero, 0, N.GENERIC_ALL, IntPtr.Zero);
                int deskError = Marshal.GetLastWin32Error();
                bool restored = N.SetProcessWindowStation(originalStation);
                string nowStation = Win.ObjectName(N.GetProcessWindowStation());
                string nowDesktop = Win.ObjectName(N.GetThreadDesktop(N.GetCurrentThreadId()));
                Out.Say("");
                Out.Say("== isolation");
                Out.Say("window station             " + stationName + (known ? (interactive ? "  (INTERACTIVE)" : "  (not interactive: the logon session's own)") : "  (flags unreadable)")
                    + ", new desktop " + deskName + "; this launcher is back on " + nowStation + "\\" + nowDesktop);
                if (desktop == IntPtr.Zero)
                {
                    Out.Say("REFUSED: CreateDesktop in the private station failed, win32 error " + deskError + ". Nothing was started.");
                    return 93;
                }
                if (!restored || !string.Equals(nowStation, ownStation, StringComparison.Ordinal) || !string.Equals(nowDesktop, ownDesktop, StringComparison.Ordinal))
                {
                    Out.Say("REFUSED: this launcher did not come back to its own window station and desktop. Nothing was started.");
                    return 93;
                }
                if (stationName.Length == 0 || string.Equals(stationName, ownStation, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(stationName, "WinSta0", StringComparison.OrdinalIgnoreCase) || !known || interactive)
                {
                    Out.Say("REFUSED: that station is the interactive one, or cannot be told apart from it. Nothing was started.");
                    return 93;
                }
                string where = stationName + "\\" + deskName;

                string why;
                bool belowNormal = opt.ContainsKey("below-normal");
                job = MakeJob(belowNormal, out why);
                if (job == IntPtr.Zero)
                {
                    Out.Say("REFUSED: no job object (" + why + "). Nothing was started.");
                    return 93;
                }
                Out.Say("job                        kill-on-close, " + (belowNormal ? "below-normal" : "normal") + " priority, no crash dialogs, no desktop switch, no display or system-parameter change, no exit-windows");

                witness = new Witness(job, desktop);
                witness.Start();

                // ---- the probe: is that place what it is supposed to be?
                string probeFile = Path.Combine(outDir, "probe-before.txt");
                string probeConsole = Path.Combine(outDir, "probe-console.txt");
                Dictionary<string, string> f = null;
                uint clipAfterProbe = clipBefore;
                bool ownerClipStill = false;
                for (int attempt = 1; attempt <= 3 && !ownerClipStill; attempt++)
                {
                    if (File.Exists(probeFile)) File.Delete(probeFile);
                    clipBefore = N.GetClipboardSequenceNumber();
                    int prc = RunIsolated(exe, Quote(exe) + " --inside " + Quote("--report=" + probeFile) + " --act --linger=" + LingerMs,
                        Path.GetDirectoryName(exe), where, job, probeConsole, 60, out why);
                    clipAfterProbe = N.GetClipboardSequenceNumber();
                    f = ReadFacts(probeFile);
                    if (prc != 0)
                    {
                        Out.Say("REFUSED: the probe could not run in " + where + " (exit code " + prc + (why.Length > 0 ? ", " + why : "")
                            + "). The script was not started.");
                        return 93;
                    }
                    ownerClipStill = clipBefore == clipAfterProbe;
                    if (!ownerClipStill && attempt < 3)
                        Out.Say("probe                      attempt " + attempt + ": the owner's clipboard counter moved " + clipBefore + " -> " + clipAfterProbe
                            + " while the probe ran. The owner may have copied something - asking again.");
                }

                bool gPlace = string.Equals(Fact(f, "station"), stationName, StringComparison.Ordinal) && Fact(f, "interactive") == "0"
                    && string.Equals(Fact(f, "desktop"), deskName, StringComparison.Ordinal);
                bool gHotkey = Fact(f, "hotkey") == "0" && Fact(f, "f7") == "0";
                bool gInput = Fact(f, "sendinput") == "0";
                bool gForeground = Fact(f, "foreground") == "0";
                uint s0 = 0, s1 = 0;
                bool gClipInside = uint.TryParse(Fact(f, "clip_before"), out s0) && uint.TryParse(Fact(f, "clip_after"), out s1) && s1 != s0
                    && Fact(f, "clip_roundtrip") == "1";
                Out.Say("probe (pid " + Fact(f, "pid") + ") started in " + where + ":");
                Out.Say("  where it finds itself     window station '" + Fact(f, "station") + "', interactive " + Fact(f, "interactive") + ", desktop '"
                    + Fact(f, "desktop") + "', input desktop it can open: '" + Fact(f, "input_desktop") + "'   " + (gPlace ? "OK" : "<<< NOT WHERE IT SHOULD BE"));
                Out.Say("  RegisterHotKey there      Ctrl+Alt+Shift+F24 -> " + (Fact(f, "hotkey") == "0" ? "refused" : "NOT REFUSED") + ", win32 error "
                    + Fact(f, "hotkey_error") + "; plain F7, which nobody there holds -> " + (Fact(f, "f7") == "0" ? "refused" : "NOT REFUSED") + ", win32 error "
                    + Fact(f, "f7_error") + "   " + (gHotkey ? "OK" : "<<< A HOTKEY CAN BE REGISTERED THERE"));
                Out.Say("                            (1459 = needs an interactive window station; 1409 would have been a conflict with the owner's)");
                Out.Say("  SendInput there           a mouse move of 0,0 -> accepted " + Fact(f, "sendinput") + " of 1, win32 error " + Fact(f, "sendinput_error")
                    + "   " + (gInput ? "OK" : "<<< INPUT CAN BE INJECTED FROM THERE"));
                Out.Say("  foreground window there   0x" + Fact(f, "foreground") + "   " + (gForeground ? "OK (there is none)" : "<<< THERE IS ONE"));
                Out.Say("  clipboard write there     the station's own counter " + Fact(f, "clip_before") + " -> " + Fact(f, "clip_after") + ", text read back: "
                    + Fact(f, "clip_roundtrip") + "; the owner's counter across it " + clipBefore + " -> " + clipAfterProbe + "   "
                    + (gClipInside && ownerClipStill ? "OK (a write is counted where it happens, and only there)" : "<<< NOT PROVEN"));
                Out.Say("  screen there              " + Fact(f, "screen") + ", virtual " + Fact(f, "virtual") + ", " + Fact(f, "monitors") + " monitor(s)");
                if (f.ContainsKey("exception")) Out.Say("  the probe threw           " + Fact(f, "exception"));
                if (!(gPlace && gHotkey && gInput && gForeground && gClipInside && ownerClipStill))
                {
                    Out.Say("REFUSED: that station is not isolated the way this tool was proven against. The script was not started.");
                    return 93;
                }
                Out.Say("GUARDS: all passed");

                // ---- the script
                int scriptCode = 0;
                double scriptSeconds = 0, machineBusy = -1;
                string logFile = Path.Combine(outDir, "run-tests.log");
                bool timedOut = false;
                if (!probeOnly)
                {
                    if (File.Exists(logFile)) File.Delete(logFile);
                    string realTemp = Path.GetTempPath().TrimEnd('\\');
                    temp = Path.Combine(realTemp, "pcm-quiet\\run-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + self);
                    Directory.CreateDirectory(temp);
                    Environment.SetEnvironmentVariable("TEMP", temp);
                    Environment.SetEnvironmentVariable("TMP", temp);
                    string frames;
                    if (opt.TryGetValue("frames", out frames) && frames.Trim().Length > 0)
                    {
                        frames = Path.GetFullPath(frames.Trim()).TrimEnd('\\');
                        if (Directory.Exists(frames)) Environment.SetEnvironmentVariable("POE_FRAMES", frames);
                        else Out.Say("NOTE: --frames names a folder that does not exist (" + frames + "); POE_FRAMES is left as it was");
                    }
                    string framesNow = Environment.GetEnvironmentVariable("POE_FRAMES");
                    Out.Say("");
                    Out.Say("== the script");
                    Out.Say("TEMP and TMP               " + temp + "   (the test exes are built and run here: no config beside them, nothing shared with another run)");
                    Out.Say("POE_FRAMES                 " + (string.IsNullOrEmpty(framesNow)
                        ? "(not set: the script falls back to its own default, and the frame tests skip if that folder is absent)" : framesNow));
                    string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
                    // /d = no AutoRun. The code page is UTF-8 so that the Russian in the test names reaches the log intact.
                    string line = Quote(cmd) + " /d /s /c \"chcp 65001>nul & call " + Quote(script) + "\"";
                    Out.Say("command                    " + line);
                    Out.Say("working directory          " + tree + "; timeout " + timeoutSec + " s");
                    long idle0, kernel0, user0, idle1, kernel1, user1;
                    bool load0 = N.GetSystemTimes(out idle0, out kernel0, out user0);
                    witness.Watch(logFile);
                    Stopwatch sw = Stopwatch.StartNew();
                    scriptCode = RunIsolated(cmd, line, tree, where, job, logFile, timeoutSec, out why);
                    sw.Stop();
                    scriptSeconds = sw.Elapsed.TotalSeconds;
                    // GetSystemTimes: kernel time includes idle time. Busy = everything that was not idle.
                    if (load0 && N.GetSystemTimes(out idle1, out kernel1, out user1) && (kernel1 - kernel0) + (user1 - user0) > 0)
                        machineBusy = 100.0 * (1.0 - (double)(idle1 - idle0) / ((kernel1 - kernel0) + (user1 - user0)));
                    if (scriptCode == -1)
                    {
                        Out.Say("REFUSED: the script could not be started (" + why + ").");
                        return 93;
                    }
                    timedOut = scriptCode == 98 && why.Length > 0;
                    Out.Say("finished                   exit code " + scriptCode + " after " + Num(scriptSeconds, "0.0") + " s" + (timedOut ? "   TIMEOUT: " + why : ""));
                }

                // ---- what the script left in the station, and the owner's side afterwards
                Dictionary<string, string> after = new Dictionary<string, string>();
                if (!timedOut)
                {
                    string afterFile = Path.Combine(outDir, "probe-after.txt");
                    if (File.Exists(afterFile)) File.Delete(afterFile);
                    RunIsolated(exe, Quote(exe) + " --inside " + Quote("--report=" + afterFile), Path.GetDirectoryName(exe), where, job, probeConsole, 60, out why);
                    after = ReadFacts(afterFile);
                }
                JOBOBJECT_BASIC_ACCOUNTING_INFORMATION acct;
                bool haveAcct = N.QueryInformationJobObject(job, 1, out acct, Marshal.SizeOf(typeof(JOBOBJECT_BASIC_ACCOUNTING_INFORMATION)), IntPtr.Zero);
                if (haveAcct && acct.ActiveProcesses > 0)
                {
                    Out.Say("NOTE: " + acct.ActiveProcesses + " process(es) of the job were still alive after the script ended - terminated");
                    N.TerminateJobObject(job, 96);
                }
                witness.Stop();

                uint clipAfter = N.GetClipboardSequenceNumber();
                string ownerAfter = OwnerProgram();
                int stillError = 0;
                bool stillHeld = false, released = false;
                if (hadHotkey)
                {
                    stillHeld = HeldAgainstASecondRegistration(out stillError);
                    released = N.UnregisterHotKey(IntPtr.Zero, ProbeHotkeyId);
                    hotkeyHeld = false;
                }

                Out.Say("");
                Out.Say("== the owner's side, during and after");
                Out.Say("samples                    " + witness.Samples + " over " + Num(witness.Seconds, "0.0") + " s (one every "
                    + (witness.Samples > 1 ? Num(witness.Seconds * 1000 / (witness.Samples - 1), "0") : "?") + " ms), taken on desktop '" + witness.ThreadDesktop
                    + "'; processes ever seen in our job: " + witness.JobPidsEver.Count + " (at most " + witness.JobProcessesPeak + " at once"
                    + (haveAcct ? "; " + acct.TotalProcesses + " by the job's own count" : "") + ")");
                string owners = "";
                foreach (KeyValuePair<int, string> kv in witness.ForegroundOwners) owners += (owners.Length > 0 ? ", " : "") + kv.Value;
                Out.Say("foreground window          ours in " + witness.ForegroundOurs + " of " + witness.Samples + " samples; it changed " + witness.ForegroundChanges
                    + " time(s) and was nobody's in " + witness.ForegroundNone + "; it belonged to: " + (owners.Length == 0 ? "(nothing seen)" : owners));
                Out.Say("  control                  " + (witness.ControlRan
                    ? "the same question, given a list that holds the foreground owner's pid, answers 'ours': " + witness.ControlFires
                        + "; given our real list it answers 'not ours': " + witness.ControlQuiet
                    : "not run (no foreground window was ever seen)"));
                Out.Say("windows on his desktop     of our job: at most " + witness.OwnerDesktopOursMax + " (seen in " + witness.OwnerDesktopOursSamples
                    + " samples), among up to " + witness.OwnerDesktopWindowsMax + " top-level windows there; of this launcher itself: " + witness.OwnerDesktopSelfMax);
                Out.Say("  control                  the same census on the private desktop found up to " + witness.PrivateDesktopOursMax
                    + " window(s) of our job (in " + witness.PrivateDesktopOursSamples + " samples)" + (witness.PrivateDesktopEnumFailures > 0
                        ? "; it could NOT be taken " + witness.PrivateDesktopEnumFailures + " time(s), win32 error " + witness.PrivateDesktopEnumError : ""));
                bool clipStill = clipAfter == clipBefore && witness.ClipChanges == 0;
                Out.Say("clipboard sequence number  the owner's: " + clipBefore + " before, " + clipAfter + " after, " + witness.ClipChanges
                    + " change(s) seen in between   " + (clipStill ? "UNCHANGED" : "<<< IT MOVED"));
                if (!clipStill)
                {
                    int ownerPid = 0;
                    IntPtr ownerWindow = N.GetClipboardOwner();
                    if (ownerWindow != IntPtr.Zero) N.GetWindowThreadProcessId(ownerWindow, out ownerPid);
                    Out.Say("  it moved: the clipboard now belongs to " + (ownerPid == 0 ? "no window" : Win.ProcessImage(ownerPid) + " (pid " + ownerPid + ")")
                        + (witness.JobPidsEver.Contains(ownerPid) ? "  <<< ONE OF OURS." : ", which is not one of ours: the owner copied something, or another program did.")
                        + " This run does not prove the clipboard claim - run it again.");
                }
                uint a0;
                bool haveAfter = uint.TryParse(Fact(after, "clip_before"), out a0);
                Out.Say("  control                  the station's own counter: " + s1 + " after the probe's write, " + (haveAfter ? a0.ToString(CultureInfo.InvariantCulture) : "?")
                    + " at the end" + (haveAfter && !probeOnly ? " - the script made " + (a0 - s1) + " clipboard change(s), and every one of them landed in the station" : ""));
                if (hadHotkey)
                    Out.Say("hotkey probe               after: a second registration from this desktop -> error " + stillError
                        + (stillHeld ? " (1409: ours is still held)" : "  <<< NOT 1409") + "; releasing ours found it registered: " + released);
                Out.Say("owner's PoEChatMacro.exe   " + ownerAfter + "   " + (ownerAfter == ownerBefore
                    ? (ownerAfter == "not running" ? "(it was not running before either: nothing to compare)" : "SAME PROCESS as before")
                    : "<<< NOT AS BEFORE (" + ownerBefore + "). This tool signals no process it did not start, so that was the owner."));
                if (witness.ForeignRuns.Count > 0)
                {
                    string runs = "";
                    foreach (KeyValuePair<int, string> kv in witness.ForeignRuns) runs += (runs.Length > 0 ? ", " : "") + kv.Value;
                    Out.Say("ANOTHER TEST RUN OVERLAPPED THIS ONE: " + runs + ". It listens on the same ports: a clash below is its doing, and ours may have hurt it too.");
                }

                bool wrongDesktop = !string.Equals(witness.ThreadDesktop, ownDesktop, StringComparison.Ordinal);
                if (wrongDesktop)
                    Out.Say("BREACH: the sampling thread was on desktop '" + witness.ThreadDesktop + "', not on '" + ownDesktop + "': its samples say nothing about the owner's desktop");
                foreach (string b in witness.Breaches) Out.Say("BREACH: " + b);
                if (hadHotkey && !(stillHeld && released)) Out.Say("BREACH: the chord held on the owner's side was not held to the end");
                bool breach = wrongDesktop || witness.ForegroundOurs > 0 || witness.OwnerDesktopOursMax > 0 || (hadHotkey && !(stillHeld && released));

                // ---- the result
                bool clash = false;
                if (!probeOnly)
                {
                    clash = Summarise(logFile, outDir, scriptCode, timedOut);
                    string parts = "";
                    double last = 0;
                    string lastName = "builds";
                    foreach (KeyValuePair<string, double> m in witness.Milestones)
                    {
                        parts += (parts.Length > 0 ? ", " : "") + lastName + " " + Num(m.Value - last, "0.0") + " s";
                        last = m.Value;
                        lastName = m.Key;
                    }
                    parts += (parts.Length > 0 ? ", " : "") + lastName + " " + Num(Math.Max(0, scriptSeconds - last), "0.0") + " s";
                    Out.Say("wall clock                 " + Num(scriptSeconds, "0.0") + " s for the script: " + parts);
                    Out.Say("  what it ran against      " + (haveAcct ? "our processes used " + Num((acct.TotalUserTime + acct.TotalKernelTime) / 1e7, "0.0") + " s of CPU; " : "")
                        + (machineBusy >= 0 ? "the whole machine was " + Num(machineBusy, "0") + " % busy meanwhile (" + Environment.ProcessorCount + " logical processors)" : "machine load unknown")
                        + (witness.ForeignRuns.Count > 0 ? "; another test run overlapped" : ""));
                }
                Out.Say("");
                if (breach) { Out.Say("RESULT: ISOLATION BREACH SEEN ON THE OWNER'S DESKTOP (see BREACH above) - exit code 97"); return 97; }
                if (timedOut) { Out.Say("RESULT: TIMEOUT - everything was killed - exit code 98"); return 98; }
                if (clash) { Out.Say("RESULT: PORT CLASH with another run - not a test failure, run it again - exit code 95"); return 95; }
                if (probeOnly) { Out.Say("RESULT: probe only - the isolation holds - exit code 0"); return 0; }
                Out.Say("RESULT: the script's own exit code " + scriptCode + (scriptCode == 0 ? " (both suites green)" : " (red: see FAILED above, or the log)"));
                return scriptCode;
            }
            finally
            {
                if (witness != null) witness.Stop();
                if (hotkeyHeld) N.UnregisterHotKey(IntPtr.Zero, ProbeHotkeyId);
                if (job != IntPtr.Zero) { N.TerminateJobObject(job, 96); N.CloseHandle(job); }      // and KILL_ON_JOB_CLOSE
                if (desktop != IntPtr.Zero) N.CloseDesktop(desktop);
                if (station != IntPtr.Zero) N.CloseWindowStation(station);
                if (temp != null && !opt.ContainsKey("keep-temp")) RemoveTemp(temp);
                else if (temp != null) Out.Say("kept      " + temp);
            }
        }

        // Only the folder this run created. A config a test may have saved beside its exe goes with it, unread.
        private static void RemoveTemp(string temp)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    if (Directory.Exists(temp)) Directory.Delete(temp, true);
                    return;
                }
                catch (Exception) { Thread.Sleep(300); }
            }
            Out.Say("NOTE: could not remove " + temp + " (still in use?) - it is safe to delete by hand");
        }

        private static List<Check> Parse(string[] lines, List<SuiteTally> tallies)
        {
            List<Check> checks = new List<Check>();
            SuiteTally cur = null;
            string group = "";
            foreach (string raw in lines)
            {
                string l = raw.Replace("\uFEFF", "").TrimEnd('\r', ' ');
                if (l.StartsWith("--- ", StringComparison.Ordinal))
                {
                    cur = new SuiteTally();
                    cur.Name = l.Substring(4).Trim();
                    if (cur.Name.EndsWith(" suite", StringComparison.Ordinal)) cur.Name = cur.Name.Substring(0, cur.Name.Length - 6);
                    tallies.Add(cur);
                    group = "";
                    continue;
                }
                if (cur == null) continue;
                if (l.StartsWith("=== ", StringComparison.Ordinal)) { group = l.Substring(4).Trim(); continue; }
                if (l == "ALL TESTS PASSED" || l.EndsWith(" TEST(S) FAILED", StringComparison.Ordinal)) { cur.LastLine = l; continue; }
                string verdict = l.StartsWith("PASS  ", StringComparison.Ordinal) ? "PASS"
                    : l.StartsWith("FAIL  ", StringComparison.Ordinal) ? "FAIL"
                    : l.StartsWith("SKIP  ", StringComparison.Ordinal) ? "SKIP" : null;
                if (verdict == null) continue;
                Check c = new Check();
                c.Suite = cur.Name;
                c.Group = group;
                c.Verdict = verdict;
                string rest = l.Substring(6);
                int cut = rest.IndexOf("   [", StringComparison.Ordinal);
                c.Name = cut < 0 ? rest : rest.Substring(0, cut);
                c.Detail = cut < 0 ? "" : rest.Substring(cut + 4).TrimEnd(']');
                checks.Add(c);
                if (verdict == "PASS") cur.Passed++;
                else if (verdict == "SKIP") cur.Skipped++;
                else
                {
                    bool listener = false;
                    foreach (string p in ListenerFailures) if (c.Name.StartsWith(p, StringComparison.Ordinal)) listener = true;
                    if (listener) cur.Listener++;
                    else cur.Failed++;
                }
            }
            return checks;
        }

        // Returns true when a loopback listener could not be opened: a clash with another run, not a test failure.
        private static bool Summarise(string logFile, string outDir, int scriptCode, bool timedOut)
        {
            Out.Say("");
            Out.Say("== the suites");
            string[] lines = File.Exists(logFile) ? File.ReadAllLines(logFile, Encoding.UTF8) : new string[0];
            Out.Say("log                        " + logFile + " (" + lines.Length + " lines)");
            List<SuiteTally> tallies = new List<SuiteTally>();
            List<Check> checks = Parse(lines, tallies);
            if (tallies.Count == 0)
            {
                Out.Say("NO SUITE STARTED: the script ended with " + scriptCode + " before its first '--- ... suite' line - a build failed, or it is another script. The log begins:");
                for (int i = 0; i < lines.Length && i < 40; i++) Out.Say("  | " + lines[i]);
                return false;
            }
            Out.Say("suite        passed  failed  skipped  listener  its last line");
            int listener = 0;
            foreach (SuiteTally t in tallies)
            {
                listener += t.Listener;
                Out.Say(t.Name.PadRight(11) + t.Passed.ToString(CultureInfo.InvariantCulture).PadLeft(8) + t.Failed.ToString(CultureInfo.InvariantCulture).PadLeft(8)
                    + t.Skipped.ToString(CultureInfo.InvariantCulture).PadLeft(9) + t.Listener.ToString(CultureInfo.InvariantCulture).PadLeft(10) + "  "
                    + (t.LastLine.Length > 0 ? t.LastLine : (timedOut ? "(none: killed by the timeout)" : "(none: it did not finish - crashed?)")));
            }
            foreach (string verdict in new string[] { "FAIL", "SKIP" })
            {
                int n = 0;
                foreach (Check c in checks) if (c.Verdict == verdict) n++;
                Out.Say((verdict == "FAIL" ? "FAILED" : "SKIPPED") + " (" + n + ")");
                foreach (Check c in checks)
                    if (c.Verdict == verdict)
                        Out.Say("  " + c.Suite + (c.Group.Length > 0 ? " / " + c.Group : "") + ": " + c.Name + (c.Detail.Length > 0 ? "   [" + c.Detail + "]" : ""));
            }
            if (listener > 0)
                Out.Say("PORT CLASH: " + listener + " listener(s) could not be opened. They are in the FAILED list and in the suite's own count, "
                    + "and each one cut its group short, so the numbers above are not comparable with a clean run.");

            StringBuilder canon = new StringBuilder();
            foreach (Check c in checks) canon.Append(c.Suite).Append('\t').Append(c.Group).Append('\t').Append(c.Verdict).Append('\t').Append(c.Name).Append('\n');
            string resultsFile = Path.Combine(outDir, "results.txt");
            File.WriteAllText(resultsFile, canon.ToString(), new UTF8Encoding(false));
            string print;
            using (SHA256 sha = SHA256.Create())
                print = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(canon.ToString()))).Replace("-", "").Substring(0, 16).ToLowerInvariant();
            Out.Say("results                    " + resultsFile + " - " + checks.Count + " checks as suite, group, verdict, name (no details); fingerprint " + print);
            return listener > 0;
        }
    }

    // The same exe, started inside the private station: it says where it is and what the system lets it do there.
    internal static class Inside
    {
        public static int Report(Dictionary<string, string> opt)
        {
            string report;
            if (!opt.TryGetValue("report", out report) || report.Length == 0) return 90;
            N.SetErrorMode(N.SEM_FAILCRITICALERRORS | N.SEM_NOGPFAULTERRORBOX | N.SEM_NOOPENFILEERRORBOX);
            StringBuilder sb = new StringBuilder();
            int rc = 0;
            try
            {
                IntPtr station = N.GetProcessWindowStation();
                string stationName = Win.ObjectName(station);
                bool known;
                bool interactive = Win.IsInteractive(station, out known);
                sb.Append("pid=").Append(Process.GetCurrentProcess().Id).Append('\n');
                sb.Append("station=").Append(stationName).Append('\n');
                sb.Append("interactive=").Append(!known ? "?" : (interactive ? "1" : "0")).Append('\n');
                sb.Append("desktop=").Append(Win.ObjectName(N.GetThreadDesktop(N.GetCurrentThreadId()))).Append('\n');
                sb.Append("input_desktop=").Append(Win.InputDesktopName()).Append('\n');
                sb.Append("foreground=").Append(N.GetForegroundWindow().ToInt64().ToString("X")).Append('\n');
                sb.Append("screen=").Append(N.GetSystemMetrics(0)).Append('x').Append(N.GetSystemMetrics(1)).Append('\n');
                sb.Append("virtual=").Append(N.GetSystemMetrics(78)).Append('x').Append(N.GetSystemMetrics(79)).Append('\n');
                sb.Append("monitors=").Append(N.GetSystemMetrics(80)).Append('\n');
                sb.Append("clip_before=").Append(N.GetClipboardSequenceNumber()).Append('\n');

                // Anything that DOES something is tried only where it provably cannot reach the owner: a window
                // station that is neither WinSta0 nor interactive. Anywhere else this probe only looks, and the
                // launcher, finding the answers missing, refuses to go on.
                bool safe = known && !interactive && stationName.Length > 0 && !string.Equals(stationName, "WinSta0", StringComparison.OrdinalIgnoreCase);
                if (opt.ContainsKey("act") && safe)
                {
                    // A mouse move of (0,0): even where it were accepted it would move nothing and press nothing.
                    INPUT[] nop = new INPUT[1];
                    nop[0].type = 0;
                    nop[0].mi.dwFlags = 0x0001;
                    uint accepted = N.SendInput(1, nop, Marshal.SizeOf(typeof(INPUT)));
                    sb.Append("sendinput=").Append(accepted).Append('\n');
                    sb.Append("sendinput_error=").Append(Marshal.GetLastWin32Error()).Append('\n');

                    bool hot = N.RegisterHotKey(IntPtr.Zero, 0x5A19, N.MOD_ALT | N.MOD_CONTROL | N.MOD_SHIFT | N.MOD_NOREPEAT, N.VK_F24);
                    int hotError = hot ? 0 : Marshal.GetLastWin32Error();
                    if (hot) N.UnregisterHotKey(IntPtr.Zero, 0x5A19);
                    sb.Append("hotkey=").Append(hot ? "1" : "0").Append('\n');
                    sb.Append("hotkey_error=").Append(hotError).Append('\n');

                    // Plain F7, the key tests\MacroTests.cs tries to "steal" - asked for while nobody here holds it.
                    bool f7 = N.RegisterHotKey(IntPtr.Zero, 0x5A1A, 0, 0x76);
                    int f7Error = f7 ? 0 : Marshal.GetLastWin32Error();
                    if (f7) N.UnregisterHotKey(IntPtr.Zero, 0x5A1A);
                    sb.Append("f7=").Append(f7 ? "1" : "0").Append('\n');
                    sb.Append("f7_error=").Append(f7Error).Append('\n');

                    sb.Append("clip_roundtrip=").Append(WriteClipboard() ? "1" : "0").Append('\n');
                }
                sb.Append("clip_after=").Append(N.GetClipboardSequenceNumber()).Append('\n');
                File.WriteAllText(report, sb.ToString(), new UTF8Encoding(false));
                int linger;
                string l;
                if (safe && opt.TryGetValue("linger", out l) && int.TryParse(l, out linger) && linger > 0) HoldAWindow(Math.Min(linger, 10000));
            }
            catch (Exception ex)
            {
                sb.Append("exception=").Append(ex.GetType().Name).Append(": ").Append(ex.Message.Replace('\n', ' ').Replace('\r', ' ')).Append('\n');
                rc = 70;
            }
            try { File.WriteAllText(report, sb.ToString(), new UTF8Encoding(false)); }
            catch (Exception) { return 71; }
            return rc;
        }

        // One invisible top-level window, alive for a moment. The launcher counts our windows on both desktops
        // every 100 ms: here it has to find this one, on the owner's desktop it has to find none.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void HoldAWindow(int ms)
        {
            using (System.Windows.Forms.Form f = new System.Windows.Forms.Form())
            {
                f.ShowInTaskbar = false;
                IntPtr handle = f.Handle;          // creates the window; it is never shown
                if (handle != IntPtr.Zero) Thread.Sleep(ms);
            }
        }

        // Kept out of line, so that System.Windows.Forms is loaded by this probe only and never by the launcher.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool WriteClipboard()
        {
            const string text = "pcm-quiet probe: written inside the private window station";
            System.Windows.Forms.Clipboard.SetText(text);
            return System.Windows.Forms.Clipboard.GetText() == text;
        }
    }
}
