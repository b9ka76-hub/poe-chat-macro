using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm : Form
    {
        // The sender's priority inbox: /invite and answer lines the watcher
        // produced, drained by WorkerLoop between steps. Guarded by its own
        // lock because the watcher thread writes it and the sender reads it.
        private readonly Queue<InboxLine> inbox = new Queue<InboxLine>();
        private readonly object inboxLock = new object();

        // An invite is only worth sending while the buyer is still waiting.
        // DrainInbox holds everything while the game is unfocused, so a long
        // alt-tab would otherwise grow the queue without bound and then type a
        // ten-minute-old /invite at a buyer who has given up.
        private const int InboxMaxAgeMs = 90000;

        private struct InboxLine
        {
            public string Text;
            public DateTime When;

            public InboxLine(string text, DateTime when) { Text = text; When = when; }
        }

        // Test seam. Null in the app, so every line goes through SendChatLine
        // and the real keyboard; the wiring suite sets it to record lines
        // instead, which is how the drain order is proven without typing.
        // Set by the test suite through reflection to record what would be typed;
        // null in the shipped build, so every line goes to the real keyboard.
#pragma warning disable 649
        private Action<string> sendSink;
#pragma warning restore 649
        private List<Step> pendingMacro;

        private Thread worker;
        private int stepIndex;
        private readonly Random rng = new Random(12345);

        // A macro is a one-shot sequence: it does not touch the channel number,
        // the counter or the pool - only the lines you wrote, with your delays.
        private void RunMacro(int index)
        {
            if (macros == null || index < 0 || index >= macros.Length) return;
            if (worker != null && worker.IsAlive)
            {
                UpdateStatus("Busy - stop the current run first.");
                return;
            }

            MacroBind mb = macros[index];
            List<Step> st = ParseSteps(mb.Variants[mb.ActiveVariant].Steps);
            if (st.Count == 0)
            {
                UpdateStatus("Macro " + (index + 1) + " has no lines.");
                return;
            }

            pendingMacro = st;
            StashClipboard();
            workerRunning = true;
            running = true;
            btnStart.Enabled = false;
            btnStop.Enabled = true;

            worker = new Thread(MacroWorker);
            worker.IsBackground = true;
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();

            string label = macros[index].Name.Trim();
            UpdateStatus("Macro " + (label.Length > 0 ? label : (index + 1).ToString(CultureInfo.InvariantCulture)) + " running.");
        }

        private void MacroWorker()
        {
            try
            {
                RunCfg c = Snapshot();
                List<Step> st = pendingMacro;
                if (c == null || st == null) { PostStop(null); return; }

                for (int i = 0; i < st.Count && workerRunning; i++)
                {
                    if (PoeInput.PanicKeyDown()) { runOn = false; PostStop("Panic key pressed."); return; }

                    if (!GameFocused(c))
                    {
                        Post("Waiting for '" + c.WindowTitle + "'");
                        if (!SleepUnlessStopped(300)) break;
                        i--;                       // retry the same line once the game is back
                        continue;
                    }

                    string text = Expand(st[i].Text, c);
                    SendChatLine(text, c);
                    sentTotal++;
                    Post(text);

                    if (!SleepUnlessStopped(st[i].Delay + Jitter(c))) break;
                }
                PostStop(null);
            }
            catch (Exception ex)
            {
                J(Journal.Error, "macro failed: " + ex);
                PostStop("Macro failed: " + ex.Message);
            }
        }

        private string CurrentMessage()
        {
            return presets[activePreset].Text;
        }

        // Advances to the next filled slot; stays put if this is the only one.
        private void AdvancePool()
        {
            for (int step = 1; step <= presets.Length; step++)
            {
                int i = (activePreset + step) % presets.Length;
                if (presets[i].Text.Trim().Length > 0) { SelectPreset(i); return; }
            }
        }

        private static List<Step> ParseSteps(string text)
        {
            var list = new List<Step>();
            foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("#", StringComparison.Ordinal)) continue;

                int delay = 1000;
                string body = l;
                int idx = l.LastIndexOf('|');
                if (idx >= 0)
                {
                    int n;
                    if (int.TryParse(l.Substring(idx + 1).Trim(), NumberStyles.Integer,
                                     CultureInfo.InvariantCulture, out n))
                    {
                        body = l.Substring(0, idx);
                        delay = Math.Max(0, n);
                    }
                }
                if (body.Length == 0) continue;
                list.Add(new Step { Text = body, Delay = delay });
            }
            return list;
        }

        // ---- sending runs on its own thread ----
        //
        // Every send sleeps for roughly half a second (open chat, paste, send).
        // On the UI thread that froze the window, so delays could not be edited
        // while the macro ran. The worker owns the sleeping; the UI only reads
        // controls when the worker asks for a fresh snapshot, which is cheap.

        private sealed class RunCfg
        {
            public List<Step> Steps;
            public int MaxTrade, TradeStart, CycleDelay, JitterMs, OpenDelay, PreSend, CharDelay, CounterStep;
            public bool UseClipboard, ClearFirst, CloseAfter, OnlyFocused, Rotate;
            public string WindowTitle, Tag, Cmd, Lang, Msg;
            public double Price;
        }

        // Called from the worker; hops to the UI thread to read the controls.
        private RunCfg Snapshot()
        {
            if (InvokeRequired)
            {
                try { return (RunCfg)Invoke(new Func<RunCfg>(Snapshot)); }
                catch (ObjectDisposedException) { return null; }
                catch (InvalidOperationException) { return null; }
            }
            if (IsDisposed || inpSteps == null) return null;

            return new RunCfg
            {
                Steps = ParseSteps(inpSteps.Text),
                MaxTrade = numMaxTrade.Value,
                TradeStart = numTradeStart.Value,
                CycleDelay = numCycle.Value,
                JitterMs = numJitter.Value,
                OpenDelay = numOpenDelay.Value,
                PreSend = numPreSend.Value,
                CharDelay = numCharDelay.Value,
                CounterStep = numCounterStep.Value,
                UseClipboard = chkClipboard.Checked,
                ClearFirst = chkClear.Checked,
                CloseAfter = chkClose.Checked,
                OnlyFocused = chkFocus.Checked,
                Rotate = chkRotate.Checked,
                WindowTitle = inpWindow.Text.Trim(),
                Tag = inpTag.Text.Trim(),
                Cmd = presets[activePreset].Command.Trim(),
                Lang = presets[activePreset].Language.Trim(),
                Msg = CurrentMessage().Replace("\r\n", " ").Replace("\n", " ").Trim(),
                Price = askPriceDiv
            };
        }

        // ResumeCycle is raised on the watcher thread, and ResumeMacro writes
        // the status labels and takes the clipboard - both of which belong to
        // the UI thread. Done directly it threw, the watcher's catch set
        // watcherRunning = false, and the log stopped being read for the rest
        // of the session. StopMacro has always hopped; this is its twin.
        private void PostResume(string reason)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action<string>(ResumeMacro), reason); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void PostStop(string reason)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action<string>(StopMacro), reason); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // The price written in the advert, in divines, or -1 when it names no
        // price at all. Deliberately the same shapes the classifier accepts
        // from a buyer ("4d", "4 div", "4 дива"), so the advert and the haggle
        // check read a price the same way.
        internal static double AdvertPrice(string advert)
        {
            if (string.IsNullOrEmpty(advert)) return -1.0;
            string low = advert.ToLowerInvariant();
            int i = 0;
            while (i < low.Length)
            {
                if (!char.IsDigit(low[i])) { i++; continue; }
                int start = i;
                while (i < low.Length && char.IsDigit(low[i])) i++;
                double n;
                if (!double.TryParse(low.Substring(start, i - start),
                        NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                    continue;
                while (i < low.Length && low[i] == ' ') i++;
                int w = i;
                while (i < low.Length && char.IsLetter(low[i])) i++;
                string unit = low.Substring(w, i - w);
                if (unit == "d" || unit == "\u0434" || unit.StartsWith("\u0434\u0438\u0432") || unit.StartsWith("div"))
                    return n;
            }
            return -1.0;
        }

        // Says so when the advert and the Asking price field name different
        // numbers. Silence here is what let the program treat a div less than
        // he charges as the full price, every round, with nothing to see.
        internal static string PriceWarning(string advert, double asking)
        {
            if (advert != null && advert.Contains("{price}")) return "";
            double adv = AdvertPrice(advert);
            if (adv < 0.0 || asking <= 0.0) return "";
            if (Math.Abs(adv - asking) < 0.001) return "";
            return "\u0412 \u043e\u0431\u044a\u044f\u0432\u043b\u0435\u043d\u0438\u0438 \u0446\u0435\u043d\u0430 " + PriceText(adv)
                 + ", \u0430 \u0432 \u043f\u043e\u043b\u0435 Asking price - " + PriceText(asking)
                 + ". \u0422\u043e\u0440\u0433 \u0441\u0447\u0438\u0442\u0430\u0435\u0442\u0441\u044f \u043e\u0442 " + PriceText(asking)
                 + " - \u043f\u043e\u0441\u0442\u0430\u0432\u044c {price} \u0432 \u043e\u0431\u044a\u044f\u0432\u043b\u0435\u043d\u0438\u0435 \u0438\u043b\u0438 \u043f\u043e\u043f\u0440\u0430\u0432\u044c \u043f\u043e\u043b\u0435.";
        }

        // "4", not "4.0", and "3.5" when he really does charge halves.
        internal static string PriceText(double div)
        {
            if (div <= 0.0) return "";
            if (Math.Abs(div - Math.Round(div)) < 0.001)
                return ((int)Math.Round(div)).ToString(CultureInfo.InvariantCulture);
            return div.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private int Jitter(RunCfg c)
        {
            return c.JitterMs <= 0 ? 0 : rng.Next(0, c.JitterMs + 1);
        }

        private string Expand(string t, RunCfg c)
        {
            // Literal replacements only - the payload is never treated as a pattern.
            t = t.Replace("{cmd}", c.Cmd);
            t = t.Replace("{lang}", c.Lang);
            t = t.Replace("{tag}", c.Tag);
            t = t.Replace("{msg}", c.Msg);
            // After {msg} on purpose: the price is usually typed inside the
            // advert, not in the step. The point is that the number he charges
            // lives in ONE place - the Asking price field - so the advert and
            // the haggle check can no longer drift apart, which is how the
            // program came to treat 3 div as full price while he charged 4.
            t = t.Replace("{price}", PriceText(c.Price));
            // Also after {msg}, so a {party} written inside the advert is
            // expanded too. The empty case leaves nothing behind: the
            // double-space collapse and the Trim below clean the gap up.
            if (t.IndexOf("{party}", StringComparison.Ordinal) >= 0)
                t = t.Replace("{party}", PartyNow());
            t = t.Replace("{t}", tradeNum.ToString(CultureInfo.InvariantCulture));
            t = t.Replace("{n}", counter.ToString(CultureInfo.InvariantCulture));
            t = t.Replace("{max}", c.MaxTrade.ToString(CultureInfo.InvariantCulture));
            // An empty {lang} would otherwise leave "/trade 1 " with a trailing space.
            while (t.Contains("  ")) t = t.Replace("  ", " ");
            return t.Trim();
        }

        // "<seen>/<slots>" while the party panel is still being read, "" when
        // it is not. UtcNow, because the panel poll stamps its readings with
        // UtcNow. Expand runs both on the sender thread and on the UI thread
        // (the Messages preview), so the engine read is taken under the same
        // lock as its neighbours - and the lock is never held across typing.
        private string PartyNow()
        {
            lock (engineLock)
            {
                return engine == null ? "" : engine.PartyText(DateTime.UtcNow);
            }
        }

        private void SendChatLine(string text, RunCfg c)
        {
            PoeInput.ReleaseModifiers();
            PoeInput.Tap(PoeInput.SC_ENTER);                   // open chat
            Thread.Sleep(c.OpenDelay + Jitter(c));

            if (c.ClearFirst) PoeInput.CtrlTap(PoeInput.SC_A);

            // Ctrl+V is asynchronous: the game reads the clipboard whenever it gets
            // round to processing the keystroke. The old code restored the previous
            // contents 120 ms later, which races that read - a stuttering client
            // then pastes what was there before, and a Path of Building code once
            // went into trade chat that way.
            //
            // So the clipboard is borrowed for the whole run, not per line: saved
            // once in StashClipboard() at start, given back once in RestoreClipboard()
            // at stop. Per line this costs nothing, and nothing can race it.
            bool pasted = false;

            if (c.UseClipboard && TrySetClipboard(text))
            {
                PoeInput.CtrlTap(PoeInput.SC_V);
                pasted = true;
            }

            if (!pasted)
            {
                // Only when the clipboard could not be proved to hold our own line.
                // Slower, but it can never publish somebody else's clipboard.
                PoeInput.TypeText(text, c.CharDelay);
            }

            Thread.Sleep(c.PreSend + Jitter(c));
            PoeInput.Tap(PoeInput.SC_ENTER);                   // send

            if (c.CloseAfter)
            {
                Thread.Sleep(60);
                PoeInput.Tap(PoeInput.SC_ESC);
            }
        }

        // The owner's clipboard, borrowed for the duration of a run.
        private string clipboardStash;
        private bool clipboardBorrowed;

        internal void StashClipboard()
        {
            if (clipboardBorrowed) return;
            clipboardStash = null;
            try { if (Clipboard.ContainsText()) clipboardStash = Clipboard.GetText(); }
            catch { /* owned by another process; nothing to give back */ }
            clipboardBorrowed = true;
        }

        internal void RestoreClipboard()
        {
            if (!clipboardBorrowed) return;
            clipboardBorrowed = false;
            if (clipboardStash == null) return;
            try { Clipboard.SetText(clipboardStash); }
            catch { /* best effort */ }
            clipboardStash = null;
        }

        // Puts text on the clipboard and reads it back to be sure it took. The
        // clipboard is a shared, lockable resource: another process can own it,
        // and SetText can throw or quietly lose. Returns false when we cannot
        // prove our own text is there, and the caller then types instead.
        internal static bool TrySetClipboard(string text)
        {
            if (text == null) return false;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    Clipboard.SetText(text);
                    Thread.Sleep(40);
                    if (ClipboardHolds(text)) return true;
                }
                catch (ExternalException) { /* another process owns it; try again */ }
                catch (ArgumentException) { return false; }
                Thread.Sleep(60);
            }
            return false;
        }

        internal static bool ClipboardHolds(string text)
        {
            try { return Clipboard.ContainsText() && Clipboard.GetText() == text; }
            catch { return false; }
        }

        private static bool GameFocused(RunCfg c)
        {
            if (!c.OnlyFocused) return true;
            if (c.WindowTitle.Length == 0) return true;
            return PoeInput.ActiveWindowTitle().IndexOf(c.WindowTitle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Returns true when the cycle wrapped (channel advanced).
        private bool OneStep(RunCfg c)
        {
            Step step = c.Steps[stepIndex];
            string text = Expand(step.Text, c);
            Emit(text, c);

            stepIndex++;
            if (stepIndex >= c.Steps.Count)
            {
                stepIndex = 0;
                cyclesDone++;
                counter += c.CounterStep;
                tradeNum++;
                if (tradeNum > c.MaxTrade) tradeNum = c.TradeStart;
                if (c.Rotate && IsHandleCreated)
                {
                    try { BeginInvoke(new Action(AdvancePool)); }
                    catch (InvalidOperationException) { }
                }
                return true;
            }
            return false;
        }

        // Sleeps in slices so Stop and the panic key are honoured promptly.
        private bool SleepUnlessStopped(int ms)
        {
            int left = Math.Max(0, ms);
            while (left > 0)
            {
                if (!workerRunning) return false;
                if (PoeInput.PanicKeyDown()) return false;
                int slice = Math.Min(50, left);
                Thread.Sleep(slice);
                left -= slice;
            }
            return workerRunning;
        }

        // One place where a chat line leaves this app, so the inbox and the
        // spam cycle cannot interleave inside a single line.
        private void Emit(string text, RunCfg c)
        {
            Action<string> sink = sendSink;
            if (sink != null) sink(text);
            else SendChatLine(text, c);
            sentTotal++;
            Post(text);
        }

        // Called from the watcher thread (Task 6). It only enqueues: the
        // existing sender thread stays the only code that synthesizes keys.
        private void PostChatLine(string line)
        {
            PostChatLine(line, DateTime.UtcNow);
        }

        // The overload exists for the suite: ageing cannot be proven without
        // handing the queue a line that is already old.
        private void PostChatLine(string line, DateTime when)
        {
            if (string.IsNullOrEmpty(line)) return;
            lock (inboxLock) inbox.Enqueue(new InboxLine(line, when));
        }

        // A method, not a property: the wiring suite reaches it by reflection
        // and a property would hide behind get_InboxCount.
        private int InboxCount()
        {
            lock (inboxLock) { PruneInboxLocked(DateTime.UtcNow); return inbox.Count; }
        }

        // A round types only what that round decided. Whatever the last one
        // left in the queue goes when Start is pressed, however fresh it is.
        //
        // Why, in his own words: never a sixth man, a Stop means stop, never
        // invite one buyer twice. The watcher keeps reading while the cycle is
        // stopped (StopAll says why), so an /invite decided after Stop sits in
        // this queue; nothing types it then, and nothing ages it before
        // InboxMaxAgeMs. The next Start used to type it ahead of its own first
        // advert, at a buyer who asked a round ago - and StartMacro's NewRound
        // had already put InvitesSent back to 0 and cleared the invited list,
        // so the round did not count that invite (five more could still go out)
        // and the same buyer's next '+' invited him a second time.
        //
        // It is the rule the engine's waiting list already follows
        // (InviteEngine.DrainInto, deliberately empty): a request from the last
        // round is a record, not a plan. If he still wants in, he writes again
        // and is invited like anybody - and the owner is told what was dropped.
        private void DropQueuedLines()
        {
            int dropped;
            lock (inboxLock)
            {
                dropped = inbox.Count;
                inbox.Clear();
            }
            if (dropped <= 0) return;
            J(Journal.Cycle, "dropped " + dropped + " queued line(s) from the last round");
            Post(dropped + " queued line(s) from the last round were dropped.");
        }

        // Caller holds inboxLock. Stale lines are dropped from the head; the
        // queue is in arrival order, so the first fresh entry ends the scan.
        private void PruneInboxLocked(DateTime now)
        {
            int dropped = 0;
            while (inbox.Count > 0)
            {
                if ((now - inbox.Peek().When).TotalMilliseconds <= InboxMaxAgeMs) break;
                inbox.Dequeue();
                dropped++;
            }
            if (dropped > 0) Post(dropped + " queued line(s) went stale and were dropped.");
        }

        // Drained by WorkerLoop AFTER a line has been sent and before the next
        // step begins. Splicing an /invite into the middle of "/trade 12 ру"
        // would corrupt the line and break the channel hop, so this is never
        // called from inside SendChatLine.
        private void DrainInbox(RunCfg c)
        {
            while (true)
            {
                string line;
                double waited;
                lock (inboxLock)
                {
                    PruneInboxLocked(DateTime.UtcNow);
                    if (inbox.Count == 0) return;
                    if (!GameFocused(c)) return; // keep them queued, do not type elsewhere
                    InboxLine got = inbox.Dequeue();
                    line = got.Text;
                    waited = (DateTime.UtcNow - got.When).TotalSeconds;
                }
                Emit(line, c);
                // The decision was journalled the moment it was made; this is
                // the moment it actually reached the game. The owner asked why
                // an answer sometimes takes forty seconds and neither of us
                // could tell, because only the first half was ever recorded.
                J(Journal.Say, "typed after " + waited.ToString("0.0",
                    CultureInfo.InvariantCulture) + "s in the queue: " + line);
            }
        }

        // Drain, then honour a stop that was waiting for the queue to empty.
        // Returns true when the cycle must not continue. This is the whole fix
        // for the fifth invite: StopCycle arrives in the same batch as the
        // Invite it caps, and the invite must be typed first.
        private bool ServeInbox(RunCfg c)
        {
            DrainInbox(c);
            if (!stopPending) return false;
            if (InboxCount() > 0) return false;
            FlushStop();
            return true;
        }

        private void FlushStop()
        {
            if (!stopPending) return;
            stopPending = false;
            string reason = stopReason;
            stopReason = "";
            PostStop(reason);
        }

        // Somebody left and the owner asked for the round to carry on. The
        // round itself is NOT restarted - the clock, the counters and the
        // Telegram message all belong to the round that is still running - only
        // the spam cycle is put back to work.
        private void ResumeMacro(string why)
        {
            // The engine decided on the watcher thread; he may have pressed
            // Stop in the same instant. His stop wins.
            if (!runOn)
            {
                J(Journal.Cycle, "resume refused - the owner stopped the run: " + why);
                return;
            }
            stopPending = false;
            stopReason = "";
            J(Journal.Cycle, "resume: " + why);
            UpdateStatus("Running again - " + why);
            if (!workerRunning) LaunchWorker(false);
        }

        private void WorkerLoop(object state)
        {
            bool once = (bool)state;
            try
            {
                while (workerRunning)
                {
                    RunCfg c = Snapshot();
                    if (c == null || c.Steps.Count == 0) { PostStop("No steps defined."); return; }

                    if (PoeInput.PanicKeyDown()) { runOn = false; PostStop("Panic key pressed."); return; }

                    if (!GameFocused(c))
                    {
                        Post("Waiting for '" + c.WindowTitle + "'");
                        if (!SleepUnlessStopped(300)) break;
                        continue;
                    }

                    bool wrapped = OneStep(c);

                    // Between lines, never inside one. A stop the engine asked
                    // for is honoured here, after the queue has emptied.
                    if (ServeInbox(c)) return;

                    if (once && wrapped) { PostStop(null); return; }

                    int wait = wrapped ? c.CycleDelay : c.Steps[stepIndex].Delay;
                    if (!SleepUnlessStopped(wait + Jitter(c))) break;
                }
                PostStop(PoeInput.PanicKeyDown() ? "Panic key pressed." : null);
            }
            catch (Exception ex)
            {
                J(Journal.Error, "send failed: " + ex);
                PostStop("Send failed: " + ex.Message);
            }
        }

        private bool InitRun()
        {
            List<Step> parsed = ParseSteps(inpSteps.Text);
            if (parsed.Count == 0)
            {
                UpdateStatus("нет ни одного шага: Settings -> Chat and timing, поле \"Delay between steps\"");
                return false;
            }
            // Editing the channel numbers must take effect without a Reset first.
            if (tradeNum < numTradeStart.Value || tradeNum > numMaxTrade.Value)
                tradeNum = numTradeStart.Value;

            if (CurrentMessage().Trim().Length == 0 && inpSteps.Text.Contains("{msg}"))
            {
                UpdateStatus("Слот " + (activePreset + 1) + " пустой — напиши в него сообщение.");
                return false;
            }
            return true;
        }

        private void LaunchWorker(bool once)
        {
            if (worker != null && worker.IsAlive) return;

            StashClipboard();          // borrowed for the whole run, given back on stop
            workerRunning = true;
            running = true;
            btnStart.Enabled = false;
            btnStop.Enabled = true;

            worker = new Thread(WorkerLoop);
            worker.IsBackground = true;
            // STA or the clipboard calls throw - OLE clipboard needs an STA thread.
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start(once);
        }

        private void StartMacro()
        {
            if (!InitRun()) return;
            stepIndex = 0;
            tradeNum = numTradeStart.Value;
            counter = numCounter.Value;

            // A new round: the invite counter resets here and nowhere else, and
            // the names that were waiting for a slot are the first ones out.
            stopPending = false;
            stopReason = "";
            lock (engineLock) { if (engine != null) engine.NewRound(DateTime.UtcNow); }
            J(Journal.Cycle, "start");
            // The counter and the invited list have just been cleared, so
            // anything the last round left in the send queue goes with them.
            DropQueuedLines();
            string priceSays = PriceWarning(CurrentMessage(), askPriceDiv);
            if (priceSays.Length > 0)
            {
                Post(priceSays);
                J(Journal.App, "price mismatch: advert "
                    + PriceText(AdvertPrice(CurrentMessage()))
                    + " vs asking " + PriceText(askPriceDiv));
            }
            // Without this the second round never hears from the screen at
            // all: the poll reports only when the count CHANGES, so starting
            // a round with the same five people still in the party reads 5,
            // sees 5 again, says nothing, and the macro spams a full party
            // for the whole round.
            screenSeen = -1;
            roundOpen = true;
            runOn = true;
            EnsureTgPoller();
            DrainEngine();
            if (clockTimer != null) clockTimer.Start();
            TgNewRound();
            // Clear the last round's fill time straight away: without this it
            // stays on screen until the next log line arrives, and reads as
            // this round's.
            RefreshInvitePanes();

            LaunchWorker(false);
            UpdateStatus("Работает");
        }

        private void StopMacro()
        {
            StopMacro("Остановлен");
        }

        // The visible Stop, and F9. It stops the spam cycle and nothing else.
        //
        // It used to stop the watcher and untick the switch as well, which looked
        // like the checkbox turning itself off while buyers were writing. That
        // bought no safety: an invite or an answer only ever reaches the game
        // through the send inbox, and the inbox is drained by the cycle worker.
        // With the cycle stopped nothing can be typed at all, so the watcher may
        // keep reading the log, and the switch keeps meaning what the owner set
        // it to. Anything queued meanwhile ages out on its own - and whatever is
        // still there when he presses Start goes then (DropQueuedLines): it used
        // to be typed by the new round, which is the bug that note hid.
        private void StopAll()
        {
            // Only the button closes the round. StopMacro alone must not:
            // the cycle stops by itself at the fifth invite, and that is the
            // moment the party is still filling and most needs watching.
            roundOpen = false;
            runOn = false;
            StopTgPoller();
            StopMacro();
        }

        // Never joins the worker: it calls Invoke, so waiting here would deadlock.
        private void StopMacro(string reason)
        {
            workerRunning = false;
            running = false;
            J(Journal.Cycle, "stop: " + (string.IsNullOrEmpty(reason) ? "Stopped." : reason));
            // Freeze the run clock where it stands, then redraw once and let the
            // ticker go: a frozen number needs no timer behind it.
            lock (engineLock) { if (engine != null) engine.StopRound(DateTime.UtcNow); }
            if (clockTimer != null) clockTimer.Stop();
            RefreshDecisionPane();
            TgPushRound(true);
            RestoreClipboard();        // give the owner his clipboard back, once
            if (btnStart != null) btnStart.Enabled = true;
            if (btnStop != null) btnStop.Enabled = false;
            UpdateStatus(string.IsNullOrEmpty(reason) ? "Stopped." : reason);
        }

        // One hotkey press = one full cycle (join channel + post), then advance.
        //
        // A press while a lap is still being typed is REFUSED, as the Start lever
        // refuses its own click (Shell.cs BuildRunButtons: "if (running) return;").
        // Without this guard F8 rewound the lap: stepIndex = 0 was written first and
        // LaunchWorker then returned at "worker != null && worker.IsAlive" without
        // undoing it, so the sender - still inside OneStep, with the advert in flight
        // - carried on from step 0 and posted the advert into the SAME trade channel
        // twice (E2E sender S2b, manual-f8-rewinds-the-lap). A live sender with
        // `running` already false is the other half of the same thing: nothing would
        // start, and the rewind would be all the press did.
        private void ManualCycle()
        {
            if (running || (worker != null && worker.IsAlive)) return;
            if (!InitRun()) return;
            stepIndex = 0;
            LaunchWorker(true);
            UpdateStatus("Отправляю круг");
        }
    }
}
