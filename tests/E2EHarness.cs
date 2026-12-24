using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // The end-to-end harness: the real MainForm, shown, with its own watcher,
    // classifier pool, sender and timers running, and every way out of it
    // caught where the program itself hands it over:
    //
    //   chat lines     MainForm.sendSink - Emit gives it every line it would
    //                  type (the wiring suite's seam); the sink can hold one
    //                  line "in flight" the way a slow paste would be;
    //   the mouse      PoeMouse.SendHook - told before and after every move or
    //                  click. It only listens, so no scenario may cause one,
    //                  and every scenario ends by checking that none happened;
    //   screen grabs   ScreenGrab.GrabHook - a listener as well;
    //   the game log   a temporary Client.txt that the window's own watcher
    //                  tails; each line is written with the client's header;
    //   time           the program's own threads and timers. Every wait here
    //                  is on a condition, with a limit.
    //
    // No seam at this commit, so kept out of reach by configuration and
    // checked before any step runs: PoeInput (the macro hotkeys and the old
    // invite-back click sequence tap keys straight into SendInput) and the
    // pixels of a grab (ScreenGrab.GreyStrip copies the screen; GrabHook does
    // not replace them). ShowFrame says so instead of pretending.
    //
    // It is only started off the owner's desktop: E2EScenarios refuses an
    // interactive window station, and the quiet runner provides the other kind.
    internal sealed class E2EHarness
    {
        public const string Advert = "WTS e2e advert";
        public const string AdvertLine = "$" + Advert;
        public const string JoinPrefix = "/trade ";
        // A step that could not run for a reason outside the program.
        public const string SkipMark = "SKIP: ";

        // What stands before the message on every line of Client.txt.
        private const string Header = " 3ef23181 [INFO Client 7224] ";
        // Where Telegram would be reached if anything tried: nothing listens there.
        private const string DeadEnd = "http://127.0.0.1:9/";

        private const int UiLimitMs = 10000;
        private const int HoldLimitMs = 20000;
        private const int ThreadLimitMs = 5000;
        private const int PollMs = 20;

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;

        private readonly object gate = new object();
        private readonly List<string> typed = new List<string>();
        private readonly List<string> mouse = new List<string>();
        private readonly List<Rectangle> grabs = new List<Rectangle>();
        private readonly List<string[]> journal = new List<string[]>();     // { kind, detail }
        private int typedMark, journalMark;
        private readonly Dictionary<string, int> typedWanted = new Dictionary<string, int>();
        private readonly Dictionary<string, int> journalWanted = new Dictionary<string, int>();

        private bool holdArmed;
        private string inFlight;
        private bool heldTooLong;
        private readonly ManualResetEvent released = new ManualResetEvent(true);

        private string dir = "";
        private string logPath = "";
        private Thread ui;
        private volatile MainForm form;
        private volatile Exception uiFault;
        private volatile string buildError = "";
        private readonly ManualResetEvent opened = new ManualResetEvent(false);
        private ThreadExceptionEventHandler onUiThrow;

        private string journalDir = "";
        private DateTime journalDay;
        private long journalPos;
        private readonly List<byte> journalTail = new List<byte>();

        private string savedApi;
        private Vocabulary savedVocab;
        private double savedPrice;
        private string modelCopy;
        private bool hooked;

        // ================================================================ the settings

        // Everything a scenario starts from: auto-invite on, the log at our
        // file, a two-line cycle (join, advert) at 300 ms a line and no jitter,
        // and every switch that could reach past a seam off.
        public static Settings BaseSettings(string logPath)
        {
            Settings s = new Settings();
            s.Message = Advert;
            s.Presets = new MessagePreset[]
            {
                new MessagePreset { Name = "E2E", Text = Advert, Command = "/trade", Language = "en" }
            };
            s.ActivePreset = 0;
            s.RotatePool = false;
            s.ChannelCommand = "/trade";
            s.MessageTag = "$";
            s.Steps = "{cmd} {t} {lang}|300\r\n{tag}{msg}|300";
            s.MaxTrade = 10;
            s.TradeStart = 1;
            s.CycleDelayMs = 300;
            s.JitterMs = 0;
            s.CharDelayMs = 0;
            s.OpenChatDelay = 0;
            s.PreSendDelay = 0;
            s.Counter = 1;
            s.CounterStep = 1;
            // The station has no foreground window; the sink stands in for the game.
            s.OnlyWhenFocused = false;
            s.WindowTitle = "Path of Exile";
            s.ManualMode = false;
            s.AlwaysOnTop = false;
            s.StartKey = 0;          // no global hotkey at all
            s.StopKey = 0;
            s.Macros = null;         // five empty binds: a macro types around the sink
            s.InviteOn = true;
            s.InviteSlots = Settings.DefaultSlots;
            s.InviteOnlyGameFull = false;
            s.GameLogPath = logPath;
            s.CharacterName = "";
            s.IgnoreList = "";
            s.ApiOn = false;
            s.ApiKey = "";
            s.Words = Vocabulary.Default();
            s.WordsDeclined = new string[0];
            s.TgOn = false;
            s.TgToken = "";
            s.TgChat = "";
            s.TgDaily = false;
            s.TgQuestions = false;
            s.ScreenOn = false;
            s.ResumeOnLeave = false;
            s.InviteBackOn = false;
            s.SocialKey = "";
            s.StencilNotice = "";
            s.PromoteOn = false;
            s.RunnerNick = "";
            return s;
        }

        // ================================================================ start and stop

        // Opens the window on a thread of its own. "" when it is up, tailing
        // our log, with every seam in place; else why not (SkipMark first when
        // the reason is outside the program).
        public string Start(Action<Settings> configure, bool eyes)
        {
            dir = Path.Combine(Path.GetTempPath(), "pcm-e2e-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            Directory.CreateDirectory(dir);
            logPath = Path.Combine(dir, "Client.txt");
            File.WriteAllText(logPath, "", new UTF8Encoding(false));

            if (eyes)
            {
                string why = PutModelBesideTheExe();
                if (why.Length > 0) return SkipMark + why;
            }

            savedApi = Tg.Api;
            savedVocab = Classifier.Active;
            savedPrice = Classifier.AskPriceDiv;
            Tg.Api = DeadEnd;
            PoeMouse.SendHook = OnMouse;
            PoeMouse.SendHookFault = "";
            ScreenGrab.GrabHook = OnGrab;
            ScreenGrab.GrabHookFault = "";
            onUiThrow = delegate(object sender, ThreadExceptionEventArgs e) { uiFault = e.Exception; };
            Application.ThreadException += onUiThrow;
            hooked = true;

            // The journal the program writes, read from where it is now on.
            PropertyInfo logDir = typeof(MainForm).GetProperty("DecisionLogDir", BindingFlags.Static | BindingFlags.NonPublic);
            if (logDir == null) return "MainForm.DecisionLogDir is gone: cannot find the journal";
            journalDir = (string)logDir.GetValue(null, null);
            journalDay = DateTime.Now.Date;
            string today = Journal.FileFor(journalDir, journalDay);
            journalPos = File.Exists(today) ? new FileInfo(today).Length : 0;

            Settings s = BaseSettings(logPath);
            if (configure != null) configure(s);
            s.NormalisePool();

            ui = new Thread(delegate() { WindowThread(s); });
            ui.Name = "e2e-window";
            ui.IsBackground = true;
            ui.SetApartmentState(ApartmentState.STA);
            ui.Start();

            if (!opened.WaitOne(UiLimitMs)) return "the window did not open within " + UiLimitMs + " ms";
            if (buildError.Length > 0) return buildError;
            if (!WaitUntil(TailReady, ThreadLimitMs))
                return "the window's watcher never started reading " + logPath;
            return Preconditions();
        }

        // The window's own thread: built the way a profile load builds it
        // (the pool, the macros, then BuildUi), the sink put in, then run.
        private void WindowThread(Settings s)
        {
            try
            {
                MainForm f = new MainForm();
                f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(-4000, -4000);
                f.TopMost = false;
                SetF(f, "sendSink", new Action<string>(Sink));
                SetF(f, "presets", s.Presets);
                SetF(f, "macros", s.Macros);
                SetF(f, "activePreset", s.ActivePreset);
                Call(f, "BuildUi", s);
                f.Shown += delegate { opened.Set(); };
                form = f;
                Application.Run(f);
            }
            catch (Exception ex)
            {
                Exception why = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                buildError = "the window could not be built: " + why.GetType().Name + ": " + why.Message;
                uiFault = why;
                opened.Set();
            }
        }

        // Everything that would reach past a seam, checked on the window
        // itself before a single step runs.
        private string Preconditions()
        {
            string found = "";
            string refused = OnUi(delegate
            {
                List<string> bad = new List<string>();
                if (F(form, "sendSink") == null) bad.Add("no sendSink: a line would reach the real keyboard");
                if (!(bool)F(form, "inviteOn")) bad.Add("the auto-invite is off");
                if (F(form, "engine") == null) bad.Add("the window made no engine");
                if ((bool)F(form, "tgOn")) bad.Add("Telegram is on");
                if ((bool)F(form, "apiOn") || F(form, "model") != null) bad.Add("the gateway model is on");
                // The hand-over used to click from a worker of its own the moment the switch was on, so the
                // switch was the thing to refuse. It is a controller now (src\HandoverRun.cs) that clicks
                // only inside a run, and a run exists only once the box below is ticked AND a round is
                // running - so what has to be off at the open is the box. A scenario that drives the
                // handover (tests\E2EHandoverScenarios.cs) gives its reader a script and only then ticks it,
                // so every point it clicks is one the script chose, never one read off this station.
                if ((bool)F(form, "autoHandover"))
                    bad.Add("the automatic hand-over is on at the open: it would read the station's screen");
                if (((string)F(form, "stencilNotice")).Length > 0) bad.Add("a notice stencil is set: the click sequence could run");
                if (((ShadCheck)F(form, "chkFocus")).Checked) bad.Add("'only while the game is in front' is on: the station has no game");
                if (((HotkeyBox)F(form, "hkStart")).Key != Keys.None || ((HotkeyBox)F(form, "hkStop")).Key != Keys.None)
                    bad.Add("a global hotkey is bound");
                foreach (object m in (Array)F(form, "macros"))
                    if ((int)F(m, "Key") != 0) bad.Add("a macro hotkey is bound: a macro types around the sink");
                found = string.Join("; ", bad.ToArray());
            });
            return refused.Length > 0 ? refused : found;
        }

        // Closes the window and waits for every thread of its own to end.
        // "" when nothing was left; else what was. Puts every static back.
        public string Stop()
        {
            List<string> left = new List<string>();
            released.Set();                       // a held line goes on, so its thread can leave
            MainForm f = form;
            Thread worker = f == null ? null : F(f, "worker") as Thread;
            Thread watcher = f == null ? null : F(f, "watcher") as Thread;
            // The handover's controller. Read before the close, like the two above: the field is nulled on
            // the UI thread, which may never run again once the window is going.
            Thread handover = f == null ? null : F(f, "handoverThread") as Thread;
            // The Telegram poller, read BEFORE the close like the three above:
            // the field alone says nothing once the thread has nulled it, and
            // the thread outliving the window is the thing that matters - the
            // owner closes the program and it goes on asking Telegram.
            Thread tgPoller = f == null ? null : F(f, "poller") as Thread;

            if (f != null && !f.IsDisposed)
            {
                try { f.BeginInvoke((MethodInvoker)delegate { f.Close(); }); }
                catch (Exception ex) { left.Add("the window refused to close: " + ex.Message); }
            }
            if (ui != null && !ui.Join(UiLimitMs)) left.Add("the window's thread is still running");
            if (f != null && !f.IsDisposed) left.Add("the window was not disposed");
            if (worker != null && !worker.Join(ThreadLimitMs)) left.Add("the sender thread is still alive");
            if (watcher != null && !watcher.Join(ThreadLimitMs)) left.Add("the log watcher is still alive");
            // Its longest sleep between two ticks is one reading interval, and the window's own FormClosing
            // cancelled it before anything else, so this is that plus the usual slack.
            if (handover != null && !handover.Join(ThreadLimitMs + HandoverRun.ReadEveryMs))
                left.Add("the handover thread is still alive");
            Stopwatch pool = Stopwatch.StartNew();
            while (f != null && (int)F(f, "poolThreads") > 0 && pool.ElapsedMilliseconds < ThreadLimitMs) Thread.Sleep(PollMs);
            if (f != null && (int)F(f, "poolThreads") > 0) left.Add("a classifier thread is still alive");
            if (f != null && F(f, "poller") != null) left.Add("the Telegram poller is still alive");
            // No join and no wait on purpose: the window's own close path waits
            // for it (MainForm.StopPollerAndWait), so by the time its thread has
            // ended the poller has ended too. A sleep here would hide that.
            if (tgPoller != null && tgPoller.IsAlive)
                left.Add("the Telegram poller's thread outlived the window");
            Pump();
            lock (gate) { if (heldTooLong) left.Add("a held line waited past " + HoldLimitMs + " ms"); }

            if (hooked)
            {
                PoeMouse.SendHook = null;
                ScreenGrab.GrabHook = null;
                Tg.Api = savedApi;
                Classifier.Active = savedVocab;
                Classifier.AskPriceDiv = savedPrice;
                Application.ThreadException -= onUiThrow;
                hooked = false;
            }
            if (modelCopy != null) { try { File.Delete(modelCopy); } catch (Exception) { } modelCopy = null; }
            try { if (dir.Length > 0) Directory.Delete(dir, true); } catch (Exception) { }
            return string.Join("; ", left.ToArray());
        }

        // The window loads its eyes from beside its exe, as the shipped
        // program does. The suite's exe has none there, so the vendored
        // model.bin is put there for this scenario and taken away after.
        private string PutModelBesideTheExe()
        {
            string want = GameEyes.DefaultModelPath();
            if (File.Exists(want)) return "";
            string from = GameEyesTests.ModelPath();
            if (from.Length == 0 || !File.Exists(from)) return "no model.bin to give the window its eyes (POE_MODEL)";
            File.Copy(from, want);
            modelCopy = want;
            return "";
        }

        // ================================================================ the seams

        // On the program's sender thread, inside Emit.
        private void Sink(string line)
        {
            bool held;
            lock (gate)
            {
                held = holdArmed;
                if (held) { holdArmed = false; inFlight = line; }
            }
            if (held)
            {
                bool let = released.WaitOne(HoldLimitMs);
                lock (gate) { inFlight = null; if (!let) heldTooLong = true; }
            }
            lock (gate) typed.Add(line);
        }

        private void OnMouse(int x, int y, bool click, bool done)
        {
            lock (gate) mouse.Add(x + "," + y + (click ? " click" : " move") + (done ? " after" : " before"));
        }

        private void OnGrab(Rectangle r, bool done)
        {
            if (!done) lock (gate) grabs.Add(r);
        }

        // ================================================================ inputs

        // One line of the game's log, with the header the client writes.
        public void Log(string message)
        {
            string line = DateTime.Now.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture) + " "
                + (Environment.TickCount & int.MaxValue).ToString(CultureInfo.InvariantCulture) + Header + message;
            byte[] data = new UTF8Encoding(false).GetBytes(line + "\r\n");
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using (FileStream fs = new FileStream(logPath, FileMode.Append, FileAccess.Write,
                        FileShare.ReadWrite | FileShare.Delete))
                        fs.Write(data, 0, data.Length);
                    return;
                }
                catch (IOException)
                {
                    if (attempt >= 50) throw;
                    Thread.Sleep(PollMs);       // the tail has it open this instant
                }
            }
        }

        // A click on a control the owner could click: shown and enabled.
        public string Press(string field)
        {
            string why = "";
            string refused = OnUi(delegate
            {
                Control c = F(form, field) as Control;
                if (c == null) { why = "no control in the field " + field; return; }
                if (!c.Visible) { why = field + " is not visible: the owner could not press it"; return; }
                if (!c.Enabled) { why = field + " is disabled: the owner could not press it"; return; }
                Call(c, "OnClick", EventArgs.Empty);
            });
            return refused.Length > 0 ? refused : why;
        }

        // The next line the sender types stays in flight until Release.
        public void Hold()
        {
            released.Reset();
            lock (gate) holdArmed = true;
        }

        public void Release()
        {
            released.Set();
        }

        // From here on, "since the mark" counts from now.
        public void Mark()
        {
            Pump();
            lock (gate)
            {
                typedMark = typed.Count;
                journalMark = journal.Count;
                typedWanted.Clear();
                journalWanted.Clear();
            }
        }

        // The station has no foreground window, so nothing there is ever "the
        // game in front". An empty wanted title is what LooksLike takes for
        // "any window": the game is in front from now on.
        public string GameInFront()
        {
            return OnUi(delegate { SetF(form, "wantedTitle", ""); });
        }

        // "The game is in front", for the STRICT window test - the one a line with no job behind it has
        // to pass (design v5, 5.10; MainForm.Sender.cs StrictlyTheGame). GameInFront above only answers
        // the loose test, and no title answers the strict one here: this station has no foreground
        // window at all. gameProbe is the seam the program keeps for exactly this and the handover
        // scenarios already drive it; what it says is "the window this suite drives IS the one the
        // program was told to type into", and the typing still ends in the sink.
        public string GameIsThere()
        {
            return OnUi(delegate { SetF(form, "gameProbe", new Func<bool>(delegate { return true; })); });
        }

        // One reading of the party panel, where the window cannot be given a
        // panel to read: the window's OWN engine decides and the window's OWN
        // ApplyInviteAction carries it out, under the window's engine lock,
        // from a thread of the kind that does it live (PollPanel runs on the
        // watcher, never on the UI). So everything the bug lives in - the
        // engine's refill, PostResume, ResumeMacro, the sender - is the real
        // thing; what this does NOT cover, rather than pretend to, is the
        // grab, the row counting and the journal line PollPanel writes above
        // the call. The seam exists for the reason ShowFrame states: nothing
        // can put a picture in front of the window yet. The day it can, this
        // goes through PollPanel instead.
        public string Panel(int count)
        {
            MainForm f = form;
            if (f == null || f.IsDisposed) return "the window is gone";
            object engine = F(f, "engine");
            if (engine == null) return "the window made no engine";
            bool on = (bool)F(f, "runOn");
            System.Collections.IEnumerable acts;
            lock (F(f, "engineLock"))
                acts = (System.Collections.IEnumerable)Call(engine, "SeeParty", count, DateTime.UtcNow, on);
            SetF(f, "screenSeen", count);
            int n = 0;
            foreach (object a in acts) { Call(f, "ApplyInviteAction", a); n++; }
            if (n > 0) Call(f, "PostInviteRefresh");
            return "";
        }

        // ================================================================ the frame feeder

        // A frame from POE_FRAMES as the live grab would see it, behind the
        // eyes the tests read frames with. null and SkipMark + why when the
        // frames or the model are not on this machine.
        public static FrameEyes LoadFrame(string file, out string why)
        {
            why = "";
            string d = GameEyesTests.FramesDir();
            if (d.Length == 0) { why = SkipMark + "POE_FRAMES is not set"; return null; }
            int w, h;
            byte[] grey = FrameEyes.LoadGrey(Path.Combine(d, file), out w, out h);
            if (grey == null) { why = SkipMark + "no frame " + file + " in POE_FRAMES"; return null; }
            GameEyes eyes = GameEyesTests.Eyes;
            if (eyes == null || !eyes.Available) { why = SkipMark + "no model.bin: nothing can read the frame"; return null; }
            return new FrameEyes(grey, w, h, eyes);
        }

        // Puts a frame where the window looks. At this commit nothing can:
        // the grab copies the screen and its hook only listens, and the
        // window's eyes are the sealed ScreenEyes. This says exactly that, and
        // turns into a failure the day a seam appears, so the harness learns
        // to use it instead of skipping for ever.
        public string ShowFrame(FrameEyes frame)
        {
            FieldInfo eyes = typeof(MainForm).GetField("screenEyes", BindingFlags.Instance | BindingFlags.NonPublic);
            bool eyesSeam = eyes != null && eyes.FieldType.IsAssignableFrom(typeof(FrameEyes));
            string grabSeam = "";
            foreach (FieldInfo fi in typeof(ScreenGrab).GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                MethodInfo invoke = typeof(Delegate).IsAssignableFrom(fi.FieldType) ? fi.FieldType.GetMethod("Invoke") : null;
                if (invoke != null && invoke.ReturnType == typeof(byte[])) grabSeam = fi.Name;
            }
            if (!eyesSeam && grabSeam.Length == 0)
                return SkipMark + "BLOCKED - no seam puts a frame in front of the window: ScreenGrab.GreyStrip copies the "
                    + "real screen (GrabHook is told about a grab, it does not supply one), MainForm.screenEyes is the "
                    + "sealed ScreenEyes, and PollInvitesByReading takes the screen size from GetSystemMetrics";
            return "a seam for frames exists now (" + (eyesSeam ? "screenEyes takes an IScreenText" : "ScreenGrab." + grabSeam)
                + "): teach E2EHarness.ShowFrame to use it";
        }

        // ================================================================ observations

        public bool WaitUntil(Func<bool> done, int ms)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (true)
            {
                Pump();
                if (done()) return true;
                if (sw.ElapsedMilliseconds >= ms || uiFault != null) return false;
                Thread.Sleep(PollMs);
            }
        }

        private bool TailReady()
        {
            MainForm f = form;
            if (f == null) return false;
            object tail = F(f, "tail");
            if (tail == null) return false;
            if (!string.Equals((string)F(tail, "_path"), logPath, StringComparison.OrdinalIgnoreCase)) return false;
            return (bool)F(tail, "_primed");
        }

        public string UiFault()
        {
            Exception ex = uiFault;
            return ex == null ? "" : ex.GetType().Name + ": " + ex.Message;
        }

        public int TypedCount() { lock (gate) return typed.Count; }

        private static bool Matches(string line, string want)
        {
            if (want == "*") return true;
            if (want.EndsWith("*", StringComparison.Ordinal))
                return line.StartsWith(want.Substring(0, want.Length - 1), StringComparison.Ordinal);
            return line == want;
        }

        public int CountSinceMark(string want)
        {
            lock (gate)
            {
                int n = 0;
                for (int i = typedMark; i < typed.Count; i++) if (Matches(typed[i], want)) n++;
                return n;
            }
        }

        // The k-th expectation of this line since the mark: typed X twice
        // asks for the second X, whatever was typed in between.
        public int ExpectTyped(string want)
        {
            lock (gate)
            {
                int k;
                typedWanted.TryGetValue(want, out k);
                typedWanted[want] = ++k;
                return k;
            }
        }

        public string FirstSinceMark()
        {
            lock (gate) return typed.Count > typedMark ? typed[typedMark] : null;
        }

        public string LastTyped()
        {
            lock (gate) return typed.Count > 0 ? typed[typed.Count - 1] : null;
        }

        public string TypedText(bool sinceMark, int max)
        {
            lock (gate)
            {
                int from = sinceMark ? typedMark : 0;
                List<string> show = new List<string>();
                for (int i = from; i < typed.Count && show.Count < max; i++) show.Add(typed[i]);
                if (typed.Count - from > max) show.Add("... " + (typed.Count - from - max) + " more");
                return show.Count == 0 ? "nothing" : string.Join(" | ", show.ToArray());
            }
        }

        public string InFlight() { lock (gate) return inFlight; }

        public int InboxCount() { return (int)Call(form, "InboxCount"); }

        public string Status() { return (string)F(form, "pendingStatus") ?? ""; }

        public bool WorkerIdle()
        {
            MainForm f = form;
            if ((bool)F(f, "running")) return false;
            Thread t = F(f, "worker") as Thread;
            return t == null || !t.IsAlive;
        }

        // A dotted path from the window: "engine.Arrived". A field, or a
        // property where there is only a property - WasFull is read-only on
        // purpose (nothing outside the engine may set it), and a scenario has
        // to be able to look at it all the same.
        public string Field(string path)
        {
            object o = form;
            foreach (string part in path.Split('.'))
            {
                if (o == null) return "null";
                o = FieldOrProperty(o, part);
            }
            return o == null ? "null" : Convert.ToString(o, CultureInfo.InvariantCulture);
        }

        private static object FieldOrProperty(object o, string name)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo fi = t.GetField(name, Any);
                if (fi != null) return fi.GetValue(o);
                PropertyInfo pi = t.GetProperty(name, Any);
                if (pi != null && pi.CanRead) return pi.GetValue(o, null);
            }
            throw new InvalidOperationException("no field or property " + name + " on " + o.GetType().Name);
        }

        public int MouseCount() { lock (gate) return mouse.Count; }
        public string MouseText() { lock (gate) return string.Join(" | ", mouse.ToArray()); }
        public int GrabCount() { lock (gate) return grabs.Count; }

        public string GrabText()
        {
            lock (gate)
            {
                List<string> show = new List<string>();
                for (int i = 0; i < grabs.Count && i < 4; i++)
                    show.Add(grabs[i].X + "," + grabs[i].Y + " " + grabs[i].Width + "x" + grabs[i].Height);
                return grabs.Count + " grab(s): " + string.Join(" | ", show.ToArray());
            }
        }

        public string HookFaults()
        {
            string a = PoeMouse.SendHookFault ?? "", b = ScreenGrab.GrabHookFault ?? "";
            return (a + (a.Length > 0 && b.Length > 0 ? "; " : "") + b).Trim();
        }

        // No advert twice in one channel: every advert stands after a join,
        // and no join is followed by two.
        public string OneAdvertPerJoin()
        {
            lock (gate)
            {
                int joinedAt = -1, adverts = 0;
                for (int i = 0; i < typed.Count; i++)
                {
                    if (typed[i].StartsWith(JoinPrefix, StringComparison.Ordinal)) { joinedAt = i; adverts = 0; continue; }
                    if (typed[i] != AdvertLine) continue;
                    if (joinedAt < 0) return "line " + (i + 1) + " is an advert before any channel was joined";
                    if (++adverts > 1)
                        return "line " + (i + 1) + " is a second advert in the channel joined at line " + (joinedAt + 1)
                            + " (" + typed[joinedAt] + ")";
                }
                return "";
            }
        }

        // ================================================================ the journal

        public int ExpectJournal(string kind, string text)
        {
            lock (gate)
            {
                int k;
                string key = kind + "|" + text;
                journalWanted.TryGetValue(key, out k);
                journalWanted[key] = ++k;
                return k;
            }
        }

        public int JournalCount(string kind, string text)
        {
            lock (gate)
            {
                int n = 0;
                for (int i = journalMark; i < journal.Count; i++)
                    if (journal[i][0] == kind && journal[i][1].IndexOf(text, StringComparison.Ordinal) >= 0) n++;
                return n;
            }
        }

        // Two journal lines in the order the program wrote them: "" when the first stands before the
        // second, both counted since the mark. Built like the readers above it, over the same parsed
        // list - the pastes needed it because the ORDER of the stop and the briefing is the owner's
        // own requirement ("the spam stops first"), and no reader here could read an order.
        public string JournalOrder(string kindA, string textA, string kindB, string textB)
        {
            Pump();
            lock (gate)
            {
                int a = FindLocked(kindA, textA), b = FindLocked(kindB, textB);
                if (a < 0) return "no " + kindA + " line holding \"" + textA + "\" since the mark";
                if (b < 0) return "no " + kindB + " line holding \"" + textB + "\" since the mark";
                if (a < b) return "";
                return kindB + " \"" + textB + "\" stands BEFORE " + kindA + " \"" + textA
                    + "\" in the journal: " + JournalText("", true, "");
            }
        }

        // The first line of that kind holding that text, since the mark. Under gate.
        private int FindLocked(string kind, string text)
        {
            for (int i = journalMark; i < journal.Count; i++)
                if (journal[i][0] == kind && journal[i][1].IndexOf(text, StringComparison.Ordinal) >= 0) return i;
            return -1;
        }

        // Empties one of the owner's text panes the way he does: the real control's text is cleared
        // on the window's own thread, so its TextChanged handler runs and writes its mirror field.
        // The settings step cannot do it - "set <pane>.Text = " has its empty value trimmed off the
        // step line - and emptying the mirror field instead would skip the very wiring under test.
        // The mirror is read back here, named after the pane, so a pane that is not wired fails.
        public string ClearPane(string pane)
        {
            string why = "";
            string refused = OnUi(delegate
            {
                object c = F(form, pane);
                if (c == null) { why = "no control in the field " + pane; return; }
                Control box = c as Control;
                if (box == null || !box.Visible) { why = pane + " is not visible: the owner could not clear it"; return; }
                box.Text = "";
                string mirror = pane == "panePastePartyFull" ? "pastePartyFullText"
                    : pane == "panePasteBossDead" ? "pasteBossDeadText" : "";
                if (mirror.Length == 0) { why = "no mirror field is known for " + pane; return; }
                string got = (string)F(form, mirror);
                if (got == null) why = pane + " was cleared and " + mirror + " is still null: the pane is not wired";
                else if (got.Length > 0) why = pane + " was cleared and " + mirror + " still holds " + got.Length + " characters";
            });
            return refused.Length > 0 ? refused : why;
        }

        // except: the openings of lines this reader does not want back. More than one, because a
        // scenario that switches the overlay on gets an ERROR the harness itself causes (the shield
        // cannot take seams the harness is already holding).
        public string JournalText(string kind, bool sinceMark, params string[] except)
        {
            lock (gate)
            {
                List<string> show = new List<string>();
                for (int i = sinceMark ? journalMark : 0; i < journal.Count; i++)
                {
                    if (kind.Length > 0 && journal[i][0] != kind) continue;
                    if (Excepted(journal[i][1], except)) continue;
                    show.Add(journal[i][0] + " " + journal[i][1]);
                }
                return string.Join(" | ", show.ToArray());
            }
        }

        private static bool Excepted(string text, string[] except)
        {
            if (except == null) return false;
            foreach (string one in except)
                if (!string.IsNullOrEmpty(one) && text.StartsWith(one, StringComparison.Ordinal)) return true;
            return false;
        }

        // Reads what the program appended to its journal since the last call,
        // one whole line at a time. The day can turn during a scenario.
        public void Pump()
        {
            if (journalDir.Length == 0) return;
            ReadJournal(journalDay);
            DateTime today = DateTime.Now.Date;
            if (today == journalDay) return;
            journalDay = today;
            journalPos = 0;
            journalTail.Clear();
            ReadJournal(today);
        }

        private void ReadJournal(DateTime day)
        {
            string path = Journal.FileFor(journalDir, day);
            if (!File.Exists(path)) return;
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Length <= journalPos) return;
                    fs.Seek(journalPos, SeekOrigin.Begin);
                    byte[] buf = new byte[fs.Length - journalPos];
                    int got = 0;
                    while (got < buf.Length)
                    {
                        int n = fs.Read(buf, got, buf.Length - got);
                        if (n <= 0) break;
                        got += n;
                    }
                    journalPos += got;
                    for (int i = 0; i < got; i++) journalTail.Add(buf[i]);
                }
            }
            catch (IOException) { return; }

            // Split on the byte: '\n' is never inside a UTF-8 character.
            int start = 0;
            for (int i = 0; i < journalTail.Count; i++)
            {
                if (journalTail[i] != (byte)'\n') continue;
                string one = Encoding.UTF8.GetString(journalTail.GetRange(start, i - start).ToArray()).TrimEnd('\r');
                start = i + 1;
                int bar = one.IndexOf(" | ", StringComparison.Ordinal);
                int space = one.IndexOf(' ');
                if (bar < 0 || space < 0 || space > bar) continue;
                string kind = one.Substring(space + 1, bar - space - 1).Trim();
                lock (gate) journal.Add(new string[] { kind, one.Substring(bar + 3) });
            }
            journalTail.RemoveRange(0, start);
        }

        // ================================================================ the window's thread

        // Runs work on the window's thread and waits for it, with a limit.
        // "" when it ran; else why not, or what it threw.
        private string OnUi(MethodInvoker work)
        {
            MainForm f = form;
            if (f == null || f.IsDisposed) return "the window is gone";
            Exception thrown = null;
            IAsyncResult r;
            try
            {
                r = f.BeginInvoke((MethodInvoker)delegate
                {
                    try { work(); }
                    catch (Exception ex) { thrown = ex; }
                });
            }
            catch (Exception ex) { return "the window refused the call: " + ex.Message; }
            if (!r.AsyncWaitHandle.WaitOne(UiLimitMs)) return "the window did not answer within " + UiLimitMs + " ms";
            if (thrown == null) return "";
            Exception why = thrown is TargetInvocationException && thrown.InnerException != null ? thrown.InnerException : thrown;
            return why.GetType().Name + ": " + why.Message;
        }

        // ================================================================ reflection

        public static object F(object o, string name)
        {
            FieldInfo fi = FieldOf(o.GetType(), name);
            if (fi == null) throw new InvalidOperationException("no field " + name + " on " + o.GetType().Name);
            return fi.GetValue(o);
        }

        public static void SetF(object o, string name, object value)
        {
            FieldInfo fi = FieldOf(o.GetType(), name);
            if (fi == null) throw new InvalidOperationException("no field " + name + " on " + o.GetType().Name);
            fi.SetValue(o, value);
        }

        private static FieldInfo FieldOf(Type t, string name)
        {
            for (; t != null; t = t.BaseType)
            {
                FieldInfo fi = t.GetField(name, Any);
                if (fi != null) return fi;
            }
            return null;
        }

        public static object Call(object o, string name, params object[] args)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
                foreach (MethodInfo m in t.GetMethods(Any))
                    if (m.Name == name && m.GetParameters().Length == args.Length) return m.Invoke(o, args);
            throw new InvalidOperationException("no method " + name + "/" + args.Length + " on " + o.GetType().Name);
        }

        // ================================================================ where this runs

        [DllImport("user32.dll")]
        private static extern IntPtr GetProcessWindowStation();

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetUserObjectInformation(IntPtr obj, int index, StringBuilder info, int length, out int needed);

        // The name of this process's window station: WinSta0 is the owner's.
        public static string StationName()
        {
            try
            {
                StringBuilder sb = new StringBuilder(256);
                int needed;
                if (GetUserObjectInformation(GetProcessWindowStation(), 2, sb, sb.Capacity * 2, out needed))
                    return sb.ToString();
            }
            catch (Exception) { }
            return "?";
        }
    }
}
