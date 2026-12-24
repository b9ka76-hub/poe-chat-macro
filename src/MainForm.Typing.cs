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
        // The sender's priority inbox, its thread, its queue and its gate are
        // ChatSender's now (design v5, sections 5.1-5.11; the form's side of it
        // is src\MainForm.Sender.cs). What is left here is the chat line itself
        // - the keys, the clipboard, the focus test - and the entry points the
        // owner's buttons and the engine call, each of which is one call into
        // the core. An /invite still ages out after ninety seconds; the number
        // lives in ChatSender.InboxMaxAgeMs.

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
        // It is a JOB of the one sender now, so the refusal of a second run is
        // the core's own ("Busy - stop the current run first.", design v5 5.3).
        private void RunMacro(int index)
        {
            if (macros == null || index < 0 || index >= macros.Length) return;

            // A macro press is an OWNER action, and 7.4 lists it with the others: it was the one that
            // neither cancelled a handover nor was refused by one. Two halves.
            //
            // While the run has COMMITTED - the promote click, the "%" party line, the /leave - it is
            // refused: a macro is a job, and a job's pass serves the run's own queued Handover lines
            // FIRST, so his macro text would be spliced between them, and a macro that says /leave
            // would leave the party under the handover's feet.
            //
            // While it only watches or counts down to the next round it is cancelled first, exactly as
            // his Start, his Stop, a lap, F8, a profile load and closing do - otherwise the countdown
            // survives the press and, four minutes later, opens a round the sender then refuses.
            // Both call sites - the button and the bound key - come through here, so both are covered.
            if (HandoverActive())
            {
                UpdateStatus("\u0438\u0434\u0451\u0442 \u043f\u0435\u0440\u0435\u0434\u0430\u0447\u0430 \u043f\u0430\u0442\u0438 - F8/Stop \u043e\u0442\u043c\u0435\u043d\u044f\u0435\u0442");
                return;
            }
            if (HandoverRunning()) CancelHandover("owner start");

            MacroBind mb = macros[index];
            List<Step> st = ParseSteps(mb.Variants[mb.ActiveVariant].Steps);
            if (st.Count == 0)
            {
                UpdateStatus("Macro " + (index + 1) + " has no lines.");
                return;
            }

            string why = Sender.StartMacro(MacroJob(st));
            MirrorRun();
            if (why.Length > 0) { UpdateStatus(why); return; }

            pendingMacro = st;
            StashClipboard();
            btnStart.Enabled = false;
            btnStop.Enabled = true;

            string label = macros[index].Name.Trim();
            UpdateStatus("Macro " + (label.Length > 0 ? label : (index + 1).ToString(CultureInfo.InvariantCulture)) + " running.");
        }

        // The macro as the core takes it: a line and the wait after it.
        private static List<KeyValuePair<string, int>> MacroJob(List<Step> st)
        {
            var lines = new List<KeyValuePair<string, int>>();
            for (int i = 0; i < st.Count; i++)
                lines.Add(new KeyValuePair<string, int>(st[i].Text, st[i].Delay));
            return lines;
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

            // A new config, never a changed one: the pass that took this one
            // goes on reading it while the line is typed.
            public RunCfg KeysOnly()
            {
                RunCfg k = (RunCfg)MemberwiseClone();
                k.UseClipboard = false;
                k.ClearFirst = true;
                return k;
            }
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
            if (clipboardStash == null)
            {
                // He had NOTHING on it when the run began - empty, a picture, or another process owned it
                // and GetText threw - so there is nothing to put back. What is on it is our own last
                // advert, proved onto the clipboard by TrySetClipboard, and simply returning leaves it
                // there: his next Ctrl+V pastes the advert into a Discord message, a search box or the
                // game's own chat. Only ever cleared when it is still OUR line that is standing there.
                string mine = lastPasted;
                if (mine != null && ClipboardHolds(mine))
                {
                    try { Clipboard.Clear(); lastPasted = null; }
                    catch { /* best effort */ }
                }
                return;
            }
            try { Clipboard.SetText(clipboardStash); }
            catch { /* best effort */ }
            clipboardStash = null;
        }

        // The last line this program proved onto the clipboard, so that a give-back with nothing to give
        // back can tell our own advert from whatever somebody else has put there since. Written by the
        // sender thread inside TrySetClipboard and read by the UI thread in RestoreClipboard.
        private static volatile string lastPasted;

        // The give-back, under the sender's gate or not at all (5.9, V5) - the one thing the live
        // give-back on Stop and on close never had. SendChatLine's own comment says why: Ctrl+V is
        // asynchronous, the game reads the clipboard whenever it gets round to the keystroke, and a line
        // sitting between its CtrlTap(SC_V) and its Tap(SC_ENTER) is exactly the window in which putting
        // his own text back sends that text into trade chat - a Path of Building code, the time it
        // happened. With no sender thread alive nothing can be pasting and nothing but this thread can
        // start one, so it goes back here as it always has; with one alive the gate decides, and a
        // refusal leaves the borrow standing so the next stop or the close gives it back instead.
        private void GiveBackTheClipboard()
        {
            if (sender == null || !workerRunning) { RestoreClipboard(); return; }
            if (sender.GiveBackNow(ClipboardWaitMs())) return;
            J(Journal.App, "clipboard left: a line was still typing");
        }

        // One whole line plus the slack: the paste-to-Enter window is OpenDelay + PreSend and a little.
        // The close waits for two (ChatSender.ClosingWaitMs) because it has nothing to come back for.
        private int ClipboardWaitMs()
        {
            RunCfg c = senderCfg;
            return c == null ? ChatSender.ClosingSlackMs
                             : c.OpenDelay + c.PreSend + ChatSender.ClosingSlackMs;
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
                    if (ClipboardHolds(text)) { lastPasted = text; return true; }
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

        // One step NOW, at the cursor the form holds, through the core's own
        // gate - with no desire behind it and without moving the core's cursor
        // (ChatSender.StepNow). The sender's loop no longer calls this: it is
        // the primitive a lap and the suites step with, so the form's own
        // counters are moved here, as they always were, and nothing counts twice.
        //
        // Returns true when the cycle wrapped (channel advanced).
        private bool OneStep(RunCfg c)
        {
            senderCfg = c;
            // A step the gate refused was not typed, so the cursor does not move
            // either (5.5): the same step goes out when the game comes back.
            if (!Sender.StepNow(new SenderCursor(stepIndex, tradeNum, counter))) return false;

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

        // One place where a chat line leaves this app, so the inbox and the
        // spam cycle cannot interleave inside a single line.
        private void Emit(string text, RunCfg c)
        {
            Action<string> sink = sendSink;
            if (sink != null) sink(text);
            else SendChatLine(text, c);
            sentTotal++;
            // PostEcho, not Post: the line is shown only while nothing more important stands in the
            // status. A line already in flight is allowed to finish after a stop (e2e 5a), and its
            // echo may be marshalled while the run is still wanted and land after StopMacro has
            // written WHY the round stopped - so a `running` check here decides nothing.
            PostEcho(text);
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
            RememberPosted(Sender.Post(line, LineSource.Engine, null, when));
        }

        // A paste's line. Direct, because a paste is said after the cycle has been stopped and an
        // Engine line is held back then unless "type when stopped" is ticked (see SayPaste).
        private void PostPasteLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            RememberPosted(Sender.Post(line, LineSource.Direct, null, DateTime.UtcNow));
        }

        // A method, not a property: the wiring suite reaches it by reflection
        // and a property would hide behind get_InboxCount.
        //
        // The prune is this call's own, as it always was, and so is saying what
        // it dropped: an /invite is only worth sending while the buyer is still
        // waiting, and a long alt-tab would otherwise grow the queue and then
        // type a ten-minute-old invite at a man who has given up.
        private int InboxCount()
        {
            int before = Sender.InboxCount(false);
            int left = Sender.InboxCount(true);
            if (left < before) Post((before - left) + " queued line(s) went stale and were dropped.");
            return left;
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
            // The engine's lines carry no owner token (5.7), so this takes the
            // round's own queue and closes nothing: the next round posts again.
            int dropped = Sender.Withdraw((object)null, "a new round");
            if (dropped <= 0) return;
            J(Journal.Cycle, "dropped " + dropped + " queued line(s) from the last round");
            Post(dropped + " queued line(s) from the last round were dropped.");
        }

        // Every queued line, FIFO, whatever is eligible, through the cycle's own
        // path (ChatSender.DrainAll). Splicing an /invite into the middle of
        // "/trade 12 ру" would corrupt the line and break the channel hop, so a
        // line is only ever begun between two of them - which is what the gate
        // guarantees now, for every state, and not this call.
        //
        // Kept as the unconditional primitive the suites step with: three of
        // them drain with no sender alive and expect the lines typed.
        private void DrainInbox(RunCfg c)
        {
            senderCfg = c;
            Sender.DrainAll(delegate { return GameFocused(c); });
        }

        // Drain, then honour a stop that was waiting for the queue to empty.
        // Returns true when the cycle must not continue. This is the whole fix
        // for the fifth invite: StopCycle arrives in the same batch as the
        // Invite it caps, and the invite must be typed first. The sender's own
        // pass does the same thing for a running job (5.4, step 4).
        private bool ServeInbox(RunCfg c)
        {
            DrainInbox(c);
            if (!Sender.StopPending) return false;
            if (InboxCount() > 0) return false;
            FlushStop();
            return true;
        }

        private void FlushStop()
        {
            if (!Sender.StopPending) return;
            string reason = Sender.StopReason;
            Sender.StopJob();            // the pending stop goes with the desire
            MirrorRun();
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
            // The refill, and ONLY the refill: the cursor and the round stay
            // where they are, and the core refuses it while the panic key has
            // silenced the typing or a macro of his own is running (5.3, V2).
            // It no longer matters whether the old sender thread has left yet:
            // a live one adopts the new desire at its next pass, and that is
            // the half of the refill that used to be swallowed (e2e P5).
            if (!Sender.Resume())
            {
                MirrorRun();
                J(Journal.Cycle, "resume refused by the sender: " + why);
                return;
            }
            // The refill is ON from the line above, and WHY it is on goes up HERE - beside the run
            // mirror and BEFORE anything that can block - for the same reason StopMacro writes its
            // reason at the top: StashClipboard below goes to the Windows clipboard, and another
            // process owning it blocks this thread, the UI thread, for seconds. Measured 2026-12-25
            // over whole-suite runs under load: the resume was decided and Sender.Resume() had come
            // back in under a millisecond, then ContainsText/GetText sat for 4013 ms, and the journal
            // line - the only record that the refill happened at all - landed after it. The owner
            // reads these timestamps (his journal of 1.14.0 is quoted above SeeParty), and e2e P5
            // waits for this very line; both were reading the clipboard's luck, not the refill's.
            // Nothing between here and the old call site touches the clipboard, so moving the three
            // writes up changes only WHEN they land, never what they say.
            MirrorRun();
            J(Journal.Cycle, "resume: " + why);
            UpdateStatus("Running again - " + why);
            // Borrowed for the refill exactly as a Start borrows it, and given back once at the next stop.
            // This used to come free: the old ResumeMacro ended in LaunchWorker, whose first line is this
            // one. The refill is the very case that needs it - the engine's own stop at the fifth invite
            // has already called RestoreClipboard, so without this the adverts the refill types paste over
            // the owner's clipboard and never give it back. Idempotent, so a refill under a run that is
            // still borrowing changes nothing.
            StashClipboard();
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

        // The owner's own start: a Cycle, or one lap in manual mode. It writes a
        // DESIRE and nothing else - there is one sender thread, the core decides
        // whether it needs launching, and a live one adopts the new desire at
        // its next pass. The old "if (worker != null && worker.IsAlive) return;"
        // is what swallowed a Start pressed while the stopped line was still
        // being typed (e2e 5c), and it is gone with the second thread.
        private bool LaunchWorker(bool once)
        {
            return LaunchWorker(once, false);
        }

        // auto = the handover's next round (design v5, 5.3 and 7.5): the same call, with the one difference
        // that makes "a stop means stop" true - an auto start is REFUSED while the panic key has silenced
        // the typing, where the owner's own start clears it. One senderLock section inside the core, so a
        // panic cannot be raced across a UI check.
        // Returns whether the core TOOK the start. It always knew - the bool was computed here and
        // thrown away, and StartMacro then asked `running` instead, which mirrors "any job is desired"
        // and so reads true over the owner's own macro (F#3).
        private bool LaunchWorker(bool once, bool auto)
        {
            StashClipboard();          // borrowed for the whole run, given back on stop
            SenderCursor at = new SenderCursor(stepIndex, tradeNum, counter);
            bool ok = once ? Sender.StartLap(at) : (auto ? Sender.StartCycle(at, true) : Sender.StartCycle(at));
            MirrorRun();
            if (!ok)
            {
                UpdateStatus("Busy - stop the current run first.");
                return false;
            }
            btnStart.Enabled = false;
            btnStop.Enabled = true;
            return true;
        }

        // The whole round-opening path, for the owner's Start and for the handover's next round alike -
        // ONE path, so what his Start does and what the timer does can never drift apart. The overload
        // below it is the owner's.
        private void StartMacro(bool auto)
        {
            // THE REFUSAL FIRST, and before a single line of the round below (5.3: "if that call is
            // refused - suspended, or a Macro desired - nothing of the round is opened"). There is no
            // owner at the keyboard when the timer fires, so a round opened over a standing refusal is
            // not noticed and not pressed Stop on: the status reads «Работает», the rail is lit and a
            // second handover watch is armed while nothing is ever typed. The authority is still the
            // core's own senderLock section inside StartCycle(.., auto: true) - a panic can neither be
            // wiped by this question nor raced across it, because the question never writes - and the
            // branch after LaunchWorker below stays as the belt for a panic that lands in the gap.
            if (auto && sender != null)
            {
                string no = sender.WhyNextRoundWouldBeRefused();
                if (no.Length > 0) { NextRoundRefused(no); return; }
            }
            // Every owner start cancels a handover first, while HandoverRunning() - the countdown
            // included (7.4), so a late Ended(Done) of the old run cannot close the round he just opened
            // (V8). The next round is not an owner start and must NOT cancel the run that asked for it.
            if (!auto && HandoverRunning()) CancelHandover("owner start");
            if (!InitRun()) return;
            stepIndex = 0;
            tradeNum = numTradeStart.Value;
            counter = numCounter.Value;

            // A new round: the invite counter resets here and nowhere else, and
            // the names that were waiting for a slot are the first ones out.
            stopPending = false;
            stopReason = "";
            lock (engineLock) { if (engine != null) engine.NewRound(DateTime.UtcNow); }
            // A ledger of its own for this round, so the overlay's player list never shows last
            // round's party beside this one's members.
            PayNewRound(DateTime.UtcNow);
            J(Journal.Cycle, "start");
            // The counter and the invited list have just been cleared, so
            // anything the last round left in the send queue goes with them.
            DropQueuedLines();
            // And a briefing the last round armed and never said. It greets THAT party; typed into
            // this one it reads as a round that has already filled, in front of the first advert.
            DropPartyFullPaste("a new round");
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

            if (!LaunchWorker(false, auto) && auto)
            {
                // The refusal was asked for at the top, so reaching here means the panic key was latched
                // in the gap between that question and this call. Close what the lines above opened - all
                // of it this time, the run clock included: the old guard read `running`, which is true
                // over his own macro, and undid three things of eleven even when it did fire.
                roundOpen = false;
                runOn = false;
                lock (engineLock) { if (engine != null) engine.StopRound(DateTime.UtcNow); }
                if (clockTimer != null) clockTimer.Stop();
                RestoreClipboard();
                NextRoundRefused(RefusedWhy());
                return;
            }
            UpdateStatus("Работает");
            ArmHandover(auto ? "next round" : "start", false);
        }

        // Said, never swallowed (F#12): the journal keeps why, and the status line tells him on the spot.
        private void NextRoundRefused(string why)
        {
            J(Journal.Party, "next round refused by the sender: " + why);
            UpdateStatus("Следующий набор не запустился: " + why);
        }

        private string RefusedWhy()
        {
            WriterView w = WriterNow();
            return w.Suspended ? (string.IsNullOrEmpty(w.SuspendedWhy) ? "panic" : w.SuspendedWhy) : "busy";
        }

        private void StartMacro()
        {
            StartMacro(false);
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
            // A stop means stop, the countdown to the next round included: keyed on HandoverRunning(), which
            // is the one predicate that is still true after Ended(Done) (7.4, B-2). FIRST in the handler,
            // before anything else of it, so the run's lines are withdrawn before the queue is touched.
            if (HandoverRunning()) CancelHandover("stop");
            // A stop means stop, the briefing that was waiting included.
            DropPartyFullPaste("stop");
            // Only the button closes the round. StopMacro alone must not:
            // the cycle stops by itself at the fifth invite, and that is the
            // moment the party is still filling and most needs watching.
            roundOpen = false;
            runOn = false;
            StopTgPoller();
            StopMacro();
        }

        // Never joins the worker: it calls Invoke, so waiting here would deadlock.
        //
        // Every visible stop is also an OWNER stop: nothing is desired after it,
        // and the thread decides for itself whether it holds or ends (5.3). That
        // is what makes a Stop stop the QUEUE too - a line queued behind the one
        // in flight is no longer eligible, so it is never typed after the press
        // (e2e 5b). Whatever is still there ages out, and whatever survives to
        // the next Start goes then (DropQueuedLines).
        private void StopMacro(string reason)
        {
            Sender.StopJob();
            MirrorRun();
            J(Journal.Cycle, "stop: " + (string.IsNullOrEmpty(reason) ? "Stopped." : reason));
            // WHY the round stopped goes up HERE, beside the journal line and BEFORE anything that can
            // block, not at the end of the method. Measured, not reasoned (2026-12-24): a probe on every
            // status write timed 52 stops across ten suite runs that took 100 ms or more to reach
            // PinStatus, and EVERY ONE of them spent essentially all of it inside GiveBackTheClipboard,
            // in one of two ways - with the sender alive, Monitor.TryEnter on its gate times out after
            // OpenDelay + PreSend + ClosingSlackMs (1013-1017 ms, "gate refused"); with no sender alive,
            // RestoreClipboard goes to the Windows clipboard itself and another process owning it blocked
            // the UI thread for 2447 ms and 4026 ms. Until that returned, the status still showed the line
            // last TYPED: the owner reads "/trade 1 en" where the reason should be, for as long as the
            // wait lasts, and the suite reads it as the old echo bug coming back (E2E 2, 3, P4, P5 - a
            // different one each run, because which stop meets a busy clipboard is chance).
            //
            // Nothing between here and the old call site writes the status, so moving the write up
            // changes only WHEN the reason stands, never what it says.
            //
            // PinStatus, not UpdateStatus: the pin goes up BEFORE the reason is written, and the write
            // does not take it down again. The old pair - UpdateStatus here, statusPinned = true at
            // the end of the method - left an instant with the reason standing and the pin down, and
            // an echo dispatched in that instant (a nested pump inside the repaint) overwrote the
            // reason and was then pinned in its place. See PinStatus for the full mechanism.
            PinStatus(reason);
            // Freeze the run clock where it stands, then redraw once and let the
            // ticker go: a frozen number needs no timer behind it.
            lock (engineLock) { if (engine != null) engine.StopRound(DateTime.UtcNow); }
            if (clockTimer != null) clockTimer.Stop();
            RefreshDecisionPane();
            TgPushRound(true);
            GiveBackTheClipboard();    // give the owner his clipboard back, once, and never over a live paste
            if (btnStart != null) btnStart.Enabled = true;
            if (btnStop != null) btnStop.Enabled = false;
            // One repaint after the slow part, so the card shows the frozen clock and counters.
            // It writes no text and keeps the pin: the reason above stands.
            UpdateStatus("", false);
            // An OWNER stop ends a watch: the mark is `runOn` already cleared, not this call being made.
            // The engine's own stop at the fifth invite leaves runOn alone - and that is the very moment
            // the party is full and the watch matters most - so it must NOT reach here. A run that has
            // committed anything is not touched either: Stop/F9 (StopAll) and F8 cancel those unconditionally,
            // and the commit itself calls this method to stop the spam it has just taken over.
            if (!runOn && HandoverRunning() && HandoverOnlyWatching()) CancelHandover("owner stop");
            // Again, and deliberately redundant: CancelHandover above writes no status of its own
            // today (MainForm.Handover.cs CancelHandover ends in RailChanged), but it is UI code that
            // may grow one, and a deliberate write there would take the pin down. Re-asserting it
            // here costs a store and keeps the invariant true whatever that method becomes. The pin
            // is cleared by the next message the owner asked for - a Start, a profile load - which
            // goes through the unpinning UpdateStatus.
            statusPinned = true;
        }

        // One hotkey press = one full cycle (join channel + post), then advance.
        //
        // A press while a lap is still being typed is REFUSED, as the Start lever
        // refuses its own click (Shell.cs BuildRunButtons: "if (running) return;").
        // Without this guard F8 rewound the lap: stepIndex = 0 was written first
        // and the launch was then refused behind a sender that had not left yet,
        // so the lap in flight carried on from step 0 and posted the advert into
        // the SAME trade channel twice (E2E sender S2b, manual-f8-rewinds-the-lap).
        // The guard is asked FIRST, here, and a sender whose thread is still
        // winding down after a stop is the other half of it: the lap that press
        // would open is not the lap that is ending.
        //
        // A sender that is merely HOLDING is not busy, and the plain "the thread is alive" half swallowed
        // the press whenever it was: manual mode with "keep inviting and answering while the spam is
        // stopped" ticked, one /invite queued and the game not in front - which is the normal state when
        // he presses Start in this window - leaves the thread alive with no job desired, waiting out
        // NotInFrontRetryMs over and over. The press did nothing and said nothing, so he pressed again,
        // and the lap only began once the queue drained or the line aged out ninety seconds later. A hold
        // has no lap to rewind: there is no desire, the cursor is not in flight, and the live thread
        // adopts the new one at its next pass (5.6). A thread the CORE no longer counts as alive is a
        // different thing and is still refused - that is the dying lap, and its Job reads None, not Hold.
        private void ManualCycle()
        {
            if (running) { UpdateStatus("Busy - stop the current run first."); return; }
            if (worker != null && worker.IsAlive && WriterNow().Job != SenderJob.Hold)
            {
                UpdateStatus("Busy - stop the current run first.");
                return;
            }
            // A lap is an owner start too: it cancels a handover first, the countdown included (7.4).
            if (HandoverRunning()) CancelHandover("manual lap");
            if (!InitRun()) return;
            stepIndex = 0;
            LaunchWorker(true);
            UpdateStatus("Отправляю круг");
        }
    }
}
