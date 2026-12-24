using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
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
        // What the round message should say, and what it is believed to say
        // now. One edit is in flight at a time; the worker keeps going until
        // the two agree, so the LAST thing that happened is always what ends
        // up on his screen - even if the party filled while a slower edit from
        // the ticker was still in the air.
        private readonly object tgLock = new object();
        private string tgWanted;
        private string tgShown = "";
        private bool tgBusy;
        private DateTime tgLastEdit = DateTime.MinValue;
        // Until when Telegram asked to be left alone (UTC), after a 429 on the
        // round message. It is a point in time and nothing waits on it: the
        // half-second clock tick is what tries again, so no thread of the
        // program - not the sender, not the watcher, not the window - is held
        // up by Telegram's rate limit.
        private DateTime tgQuietUntil = DateTime.MinValue;
        // Telegram tolerates about one request a second per chat and there is
        // no documented limit for edits, so the round message is rewritten at
        // most this often - and only when it actually says something new.
        private const int TgEditEveryMs = 15000;
        private volatile bool uploadBusy;
        private volatile bool summaryBusy;
        private DateTime summaryTried = DateTime.MinValue;

        // "fail" appears in the detail only when it did not go through.
        internal static string TgDetail(string what, bool ok, string error)
        {
            return ok ? what + " ok" : what + " failed: " + (error ?? "");
        }

        // What the round message says right now, read off the engine.
        private string TgRoundText()
        {
            double sec = -1.0;
            bool run = false, full = false;
            int invited = 0, slots = 0, arrived = 0;
            lock (engineLock)
            {
                if (engine != null)
                {
                    sec = engine.Elapsed(DateTime.UtcNow);
                    run = engine.ClockRunning;
                    full = engine.FillSeconds >= 0;
                    invited = engine.InvitesSent;
                    slots = engine.Config.Slots;
                    arrived = engine.Arrived;
                }
            }
            return Tg.Status(sec, run, full, invited, slots, arrived, onlyGameFull);
        }

        private bool TgReady()
        {
            return tgOn && tgToken.Trim().Length > 0 && tgChat.Trim().Length > 0;
        }

        // Rewrites the round message. Silent on purpose: an edit raises no
        // notification, and he said he does not need telling that he pressed
        // START himself. force skips the throttle, for the moments that matter
        // - the round starting, the party filling, the owner stopping.
        private void TgPushRound(bool force)
        {
            if (!TgReady()) return;

            string text = TgRoundText();
            string token = tgToken, chat = tgChat;

            lock (tgLock)
            {
                // Telegram answered "Too Many Requests: retry after N" and
                // those N seconds are not up. A force does not get through
                // either - a round starting or stopping is no reason Telegram
                // accepts, and asking anyway is what makes it hold the chat
                // longer. The text is kept, so the first push after the wait
                // writes what is true THEN rather than what was true now.
                if (DateTime.UtcNow < tgQuietUntil) { tgWanted = text; return; }
                if (!force)
                {
                    // Compared against what is ON SCREEN, never against what
                    // was merely wanted: an attempt that failed would latch
                    // its own text out and the message would stop updating.
                    if (text == tgShown) return;
                    if ((DateTime.UtcNow - tgLastEdit).TotalMilliseconds < TgEditEveryMs) return;
                }
                tgWanted = text;
                // An edit is already on its way; it will pick this up when it
                // lands, so the newest text is never simply dropped.
                if (tgBusy) return;
                tgBusy = true;
            }

            var t = new Thread(delegate() { TgWorker(token, chat); });
            t.IsBackground = true;
            t.Start();
        }

        // Keeps writing until the message says what it should. Runs on its own
        // thread; the only shared state it touches is guarded by tgLock.
        private void TgWorker(string token, string chat)
        {
            int created = 0;
            try
            {
                while (true)
                {
                    string text;
                    lock (tgLock)
                    {
                        if (tgWanted == null || tgWanted == tgShown) return;
                        text = tgWanted;
                    }

                    // The id of a message this worker created itself: it reaches
                    // tgStatusId only through BeginInvoke, which cannot have run
                    // yet, and reading 0 again would send a SECOND round message
                    // that nothing could ever edit or delete.
                    int id = created > 0 ? created : tgStatusId;
                    string error = "";
                    bool done = false;
                    bool gone = false;

                    if (id > 0)
                    {
                        // Twice, because a timeout is a moment's trouble and
                        // losing the state of the message is not.
                        for (int attempt = 0; attempt < 2 && !done && !gone; attempt++)
                        {
                            if (attempt > 0) Thread.Sleep(Tg.RetryMs);
                            if (Tg.Edit(token, chat, id, text, Tg.SlowMs, out error)) done = true;
                            else if (Tg.Unchanged(error)) done = true;
                            else if (Tg.Gone(error)) gone = true;
                            // The second attempt is for a timeout, which is a
                            // moment's trouble. A rate limit is not: Telegram
                            // named the seconds it wants, and two is fewer.
                            else if (Tg.RateLimited(error)) break;
                        }
                        if (!done && !gone)
                        {
                            // Leave tgShown alone: the next tick tries again.
                            KeepTgWait(error);
                            LogGameSaid("telegram", "edit failed: " + error);
                            J(Journal.Tg, TgDetail("edit", false, error));
                            return;
                        }
                        if (done) J(Journal.Tg, TgDetail("edit", true, ""));
                        else J(Journal.Tg, "edit: the message is gone, sending a new one");
                        // Gone: he deleted it by hand, or it aged out - start a new one.
                    }

                    if (!done)
                    {
                        int fresh;
                        // silent: the round message must never buzz, not even
                        // on the round it is created.
                        if (Tg.Send(token, chat, text, Tg.SlowMs, true, out fresh, out error))
                        {
                            created = fresh;
                            KeepTgId(true, fresh);
                            done = true;
                            J(Journal.Tg, TgDetail("send (round message)", true, ""));
                        }
                        else
                        {
                            KeepTgWait(error);
                            LogGameSaid("telegram", "NOT sent: " + error);
                            J(Journal.Tg, TgDetail("send (round message)", false, error));
                            return;
                        }
                    }

                    lock (tgLock)
                    {
                        tgShown = text;
                        tgLastEdit = DateTime.UtcNow;
                    }
                }
            }
            finally
            {
                lock (tgLock) { tgBusy = false; }
            }
        }

        // The round message was refused. If Telegram refused it for rate, it
        // also said for how long ("Too Many Requests: retry after 5"): keep
        // that moment, and no push before it will ask again. Without this the
        // half-second clock tick re-asked for as long as Telegram kept
        // refusing - about twice a second - which is exactly what makes
        // Telegram hold the chat longer, and filled the journal while it did.
        // Any other refusal leaves the wait alone: the next tick may try at
        // once, as it always has.
        private void KeepTgWait(string error)
        {
            int ms = Tg.RetryAfterMs(error);
            if (ms <= 0) return;
            lock (tgLock) { tgQuietUntil = DateTime.UtcNow.AddMilliseconds(ms); }
        }

        // Stores one of the two message ids, from whichever thread found it,
        // and writes it to disk: a restart must edit the same message rather
        // than start a third.
        private void KeepTgId(bool status, int id)
        {
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (status) tgStatusId = id; else tgFullId = id;
                    SaveQuietly();
                });
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // A new round: the full-party push from the last one goes away, and the
        // round message is rewritten from zero.
        private void TgNewRound()
        {
            tgRound++;
            lock (tgLock)
            {
                tgWanted = null;
                tgShown = "";
                tgLastEdit = DateTime.MinValue;
            }
            if (!TgReady()) return;

            int old = tgFullId;
            tgFullId = 0;
            if (old > 0)
            {
                string token = tgToken, chat = tgChat;
                var t = new Thread(delegate()
                {
                    string error;
                    if (!Tg.Delete(token, chat, old, Tg.TimeoutMs, out error) && !Tg.Gone(error))
                    {
                        LogGameSaid("telegram", "delete failed: " + error);
                        J(Journal.Tg, TgDetail("delete (last round's push)", false, error));
                    }
                    else J(Journal.Tg, TgDetail("delete (last round's push)", true, ""));
                });
                t.IsBackground = true;
                t.Start();
            }
            TgPushRound(true);
        }

        // ---- the day's numbers, and the log on demand ---------------------
        //
        // Both are Telegram work, so both run on a thread of their own and
        // tell the window through BeginInvoke. Neither touches a control or
        // the clipboard from here, and neither can throw into the watcher.

        private const int SummaryRetryMs = 600000;   // a failed send is tried again in 10 min

        // Called on every watcher tick, so the common case is two field reads
        // and one string compare. A file is read only when DueDay names a day.
        private void PollDaySummary(DateTime now)
        {
            try
            {
                if (!tgOn || !tgDaily || summaryBusy) return;
                string stored = tgSummaryDay;
                if (string.IsNullOrEmpty(stored))
                {
                    // Never sent: a day already half over would make a
                    // misleading first message. Remember today, wait for it.
                    RememberSummaryDay(now);
                    return;
                }
                string due = Journal.DueDay(stored, now);
                if (due.Length == 0) return;
                if ((now - summaryTried).TotalMilliseconds < SummaryRetryMs) return;
                if (!TgReady()) return;
                summaryTried = now;
                summaryBusy = true;

                string token = tgToken, chat = tgChat;
                string dir = DecisionLogDir;
                DateTime day = DateTime.ParseExact(due, "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture);
                var t = new Thread(delegate() { SummaryWorker(token, chat, dir, day, now); });
                t.IsBackground = true;
                t.Start();
            }
            catch (Exception ex)
            {
                summaryBusy = false;
                J(Journal.Error, "day summary: " + ex.Message);
            }
        }

        private void SummaryWorker(string token, string chat, string dir, DateTime day, DateTime now)
        {
            try
            {
                string file = Journal.FileFor(dir, day);
                string text;
                if (File.Exists(file))
                    text = "Сводка за " + day.ToString("yyyy-MM-dd",
                        System.Globalization.CultureInfo.InvariantCulture) + "\r\n"
                        + Journal.Summarize(ReadShared(file));
                else
                    text = "";

                if (text.Length > 0)
                {
                    string error;
                    int id;
                    // Silent: it is yesterday's numbers and must not wake him.
                    if (!Tg.Send(token, chat, text, Tg.SlowMs, true, out id, out error))
                    {
                        J(Journal.Tg, TgDetail("send (day summary)", false, error));
                        return;
                    }
                    J(Journal.Tg, TgDetail("send (day summary)", true, ""));
                }
                // No journal for that day is a day with nothing to say; the
                // check still moves on or it would look again every ten minutes.
                RememberSummaryDay(now);
            }
            catch (Exception ex)
            {
                J(Journal.Error, "day summary: " + ex.Message);
            }
            finally { summaryBusy = false; }
        }

        private void RememberSummaryDay(DateTime now)
        {
            string today = now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    tgSummaryDay = today;
                    SaveQuietly();
                });
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // The journal is being appended to while we read it: share the file.
        private static string[] ReadShared(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs, new System.Text.UTF8Encoding(false)))
                return sr.ReadToEnd().Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        }

        // "Upload log": the last three days of journal as one file, then those
        // days' pictures as one archive when there are any. Three days, not
        // today alone: a session that ran past midnight, or a button pressed
        // the morning after, would otherwise send a near-empty file. A
        // deliberate press, so it notifies.
        private void UploadLog()
        {
            if (uploadBusy) return;
            string token = inpTgToken != null ? inpTgToken.Text : tgToken;
            if (token.Trim().Length == 0) { SayTg("Telegram: сначала вставь токен бота."); return; }
            if (tgChat.Trim().Length == 0)
            {
                SayTg("Telegram: чат не найден - напиши боту и нажми \"Find my chat\".");
                return;
            }
            uploadBusy = true;
            if (btnTgUpload != null) btnTgUpload.Enabled = false;
            SayTg("Telegram: отправляю журнал за три дня...");

            string chat = tgChat;
            string dir = DecisionLogDir;
            DateTime today = DateTime.Now;
            var t = new Thread(delegate() { UploadWorker(token, chat, dir, today); });
            t.IsBackground = true;
            t.Start();
        }

        private void UploadWorker(string token, string chat, string dir, DateTime today)
        {
            string say;
            try { say = UploadSteps(token, chat, dir, today); }
            catch (Exception ex)
            {
                say = "Telegram: журнал не ушёл - " + ex.Message;
                J(Journal.Error, "upload log: " + ex.Message);
            }
            EndUpload(say);
        }

        // Returns what to tell him; every path ends in one, so the button is
        // always given back.
        private string UploadSteps(string token, string chat, string dir, DateTime today)
        {
            string say;
            string copyDir = null, zip = "";
            try
            {
                DateTime[] days = Journal.RecentDays(dir, today, Journal.UploadDays);
                if (days.Length == 0)
                {
                    say = "Telegram: журнала за последние три дня нет.";
                    J(Journal.Tg, TgDetail("send (log)", false, "no journal in 3 days"));
                    return say;
                }
                string span = Journal.DaySpan(days);

                // Joined into a temp folder, read with sharing: the program
                // keeps appending to today's, and a reader holding the live
                // file would make it drop lines. Joining beside the journals
                // would also risk writing over one of them.
                copyDir = Path.Combine(Path.GetTempPath(), "poe-log-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(copyDir);
                string error;
                string copy = Journal.JoinDays(dir, days, copyDir, out error);
                if (copy.Length == 0)
                {
                    say = "Telegram: журнал не ушёл - "
                        + (error.Length > 0 ? error : "не удалось собрать журнал за три дня");
                    J(Journal.Tg, TgDetail("send (log)", false,
                        error.Length > 0 ? error : "join failed"));
                    return say;
                }

                // The 45 MB ceiling is Tg.SendDocument's: three days can be
                // bigger than one, and it refuses with a readable error
                // instead of a wasted upload.
                if (!Tg.SendDocument(token, chat, copy, "Журнал PoE Chat Macro за " + span,
                        Tg.SlowMs * 3, out error))
                {
                    say = "Telegram: журнал не ушёл - " + error;
                    J(Journal.Tg, TgDetail("send (log)", false, error));
                    return say;
                }
                J(Journal.Tg, TgDetail("send (log)", true, ""));

                zip = Journal.ZipShots(dir, days, out error);
                if (error.Length > 0)
                {
                    say = "Telegram: журнал ушёл, картинки нет - " + error;
                    J(Journal.Tg, TgDetail("zip (pictures)", false, error));
                    return say;
                }
                if (zip.Length == 0)
                {
                    say = "Telegram: журнал за три дня отправлен (картинок за эти дни нет).";
                    return say;
                }
                if (!Tg.SendDocument(token, chat, zip, "Картинки за " + span, Tg.SlowMs * 3, out error))
                {
                    say = "Telegram: журнал ушёл, архив с картинками - нет: " + error;
                    J(Journal.Tg, TgDetail("send (pictures)", false, error));
                    return say;
                }
                J(Journal.Tg, TgDetail("send (pictures)", true, ""));
                say = "Telegram: журнал и картинки за три дня отправлены.";
            }
            catch (Exception ex)
            {
                say = "Telegram: журнал не ушёл - " + ex.Message;
                J(Journal.Error, "upload log: " + ex.Message);
            }
            finally
            {
                try { if (zip != null && zip.Length > 0 && File.Exists(zip)) File.Delete(zip); } catch (Exception) { }
                try { if (copyDir != null && Directory.Exists(copyDir)) Directory.Delete(copyDir, true); } catch (Exception) { }
            }
            return say;
        }
        private Thread poller;                    // under pollGate
        // The poller waits on this, never on a sleep running out: a window that
        // is closing sets it and the thread notices at once. Reset when a
        // poller is started, so a later round is not stopped by an older set.
        private readonly ManualResetEvent pollerStop = new ManualResetEvent(false);
        // The getUpdates that is in the air right now, under pollGate. It is
        // the one call that is meant to hang - Telegram holds it twelve seconds
        // - so the stop aborts it rather than waiting it out.
        private HttpWebRequest livePoll;
        // How long the closing window waits for the poller thread. The thread
        // is woken by an event and its request is aborted, so it comes back in
        // milliseconds; this is the bound on being wrong about that, and a
        // breach is journaled rather than passed over.
        private const int PollerExitMs = 3000;
        private long tgOffset;                    // the poller thread only
        private bool tgDrained;                   // the poller thread only
        private sealed class TgLine { public int Id; public DateTime At; }
        private readonly List<TgLine> tgLines = new List<TgLine>();   // under its own lock
        // The suite's seam: "" = the macro could type, else why it could not.
        private Func<string> tgTypeProbe;

        private const int QuestionMaxChars = 300;
        private const int DoneLineSeconds = 60;
        private const int PollMs = 15000;
        private const int ConflictBackoffMs = 30000;
        private const int ErrorBackoffMs = 10000;

        // Questions go out only while the switch is on, the bot is set up and a
        // round is on - the same gate the party counter uses.
        private bool QuestionsLive()
        {
            return tgQuestions && TgReady() && RoundLive();
        }

        private void AskOnPhone(InviteAction a)
        {
            try
            {
                if (!QuestionsLive()) return;
                string text = (a.Text ?? "").Trim();
                if (text.Length == 0) return;
                if (text.Length > QuestionMaxChars) text = text.Substring(0, QuestionMaxChars) + "...";

                string token = tgToken, chat = tgChat;
                string id = questions.Add(a.Name, text, DateTime.UtcNow);
                EnsureTgPoller();

                // The send is a network call: not on the watcher's path.
                var t = new Thread(delegate()
                {
                    try
                    {
                        string keyboard = Tg.Keyboard(
                            Questions.CallbackFor(id, Questions.ActAnswer),
                            Questions.CallbackFor(id, Questions.ActInvite),
                            Questions.CallbackFor(id, Questions.ActIgnore));
                        int messageId;
                        string error;
                        if (Tg.SendWithKeyboard(token, chat, text, keyboard, Tg.TimeoutMs,
                                out messageId, out error))
                        {
                            questions.SetMessageId(id, messageId);
                            J(Journal.Tg, TgDetail("send (question)", true, ""));
                            // Pressed or swept while it was still in the air:
                            // nobody knew its id, so take it away now.
                            if (questions.Find(id) == null) DeleteQuiet(messageId, "question (handled in flight)");
                        }
                        else
                        {
                            questions.Remove(id);
                            J(Journal.Tg, TgDetail("send (question)", false, error));
                            SayTg("Telegram: вопрос не ушёл - " + error);
                        }
                    }
                    catch (Exception ex)
                    {
                        questions.Remove(id);
                        J(Journal.Error, "question send: " + ex.Message);
                    }
                });
                t.IsBackground = true;
                t.Start();
            }
            catch (Exception ex)
            {
                J(Journal.Error, "question: " + ex.Message);
            }
        }

        // Tells the poller to stop and makes sure it can hear: the flag goes
        // down, the event goes up, and the getUpdates in the air is aborted.
        // Returns the thread, for a caller that must see it gone.
        private Thread SignalPollerStop()
        {
            Thread t;
            HttpWebRequest live;
            lock (pollGate)
            {
                pollerRun = false;
                t = poller;
                live = livePoll;
            }
            try { pollerStop.Set(); }
            catch (ObjectDisposedException) { }
            if (live != null)
            {
                // Abort throws into the polling thread, which is the point.
                try { live.Abort(); }
                catch (Exception ex) { J(Journal.Error, "poller: the poll in the air could not be aborted: " + ex.Message); }
            }
            return t;
        }

        // The window is closing. The poller must be GONE by then, not "soon":
        // the owner closes the program and a thread of it left behind goes on
        // asking Telegram for updates. Signalling alone used to be all this
        // did, and the thread could be anywhere inside a twelve-second long
        // poll, so whether it had left when the window went was chance.
        //
        // Waiting here is a wait on a thread that has been woken and whose
        // request has been aborted - milliseconds - never a wait on Telegram:
        // the deletes the poller does on its way out were moved off this thread
        // for exactly that reason (PollerLoop).
        private void StopPollerAndWait()
        {
            Thread t = SignalPollerStop();
            if (t == null) return;
            if (!t.Join(PollerExitMs))
                J(Journal.Error, "poller: still alive " + PollerExitMs + " ms after the window asked it to stop");
        }

        private void EnsureTgPoller()
        {
            try
            {
                bool live = QuestionsLive();
                lock (pollGate)
                {
                    if (!live) return;
                    // The event too, not only the flag: a round starting again
                    // before the last poller has finished leaving reuses that
                    // thread, and a stop event still standing would make every
                    // PollSleep return at once - a hot loop against Telegram.
                    if (poller != null) { pollerRun = true; pollerStop.Reset(); return; }
                    if (tgChatBusy) return;       // "Find my chat" is on getUpdates
                    pollerRun = true;
                    pollerStop.Reset();
                    poller = new Thread(PollerLoop);
                    poller.IsBackground = true;
                    poller.Name = "tg-poller";
                    poller.Start();
                }
            }
            catch (Exception ex)
            {
                J(Journal.Error, "poller start: " + ex.Message);
            }
        }

        // The round ended or the switch went off: stop listening and take the
        // unanswered questions off his phone. The deletes are network, so they
        // run on a thread of their own, not on the click that asked.
        private void StopTgPoller()
        {
            try
            {
                SignalPollerStop();
                if (!HasPhoneLeftovers()) return;
                var t = new Thread(delegate() { TgDropAll("round ended"); });
                t.IsBackground = true;
                t.Start();
            }
            catch (Exception ex)
            {
                J(Journal.Error, "poller stop: " + ex.Message);
            }
        }

        private bool HasPhoneLeftovers()
        {
            if (questions.Expired(DateTime.MaxValue).Length > 0) return true;
            lock (tgLines) { return tgLines.Count > 0; }
        }

        private void TgDropAll(string why)
        {
            try
            {
                Questions.Pending[] all = questions.Expired(DateTime.MaxValue);
                for (int i = 0; i < all.Length; i++)
                {
                    if (!questions.Remove(all[i].Id)) continue;
                    DeleteQuiet(all[i].MessageId, "question (" + why + ")");
                }
                List<int> ids = new List<int>();
                lock (tgLines)
                {
                    for (int i = 0; i < tgLines.Count; i++) ids.Add(tgLines[i].Id);
                    tgLines.Clear();
                }
                for (int i = 0; i < ids.Count; i++) DeleteQuiet(ids[i], "done line (" + why + ")");
            }
            catch (Exception ex)
            {
                J(Journal.Error, "tg drop: " + ex.Message);
            }
        }

        private void PollerLoop()
        {
            J(Journal.Tg, "poller: start");
            try
            {
                while (true)
                {
                    bool live = QuestionsLive();
                    lock (pollGate)
                    {
                        if (!pollerRun || !live)
                        {
                            pollerRun = false;
                            poller = null;
                            break;
                        }
                    }
                    PollOnce();
                }
            }
            catch (Exception ex)
            {
                lock (pollGate) { pollerRun = false; poller = null; }
                J(Journal.Error, "poller died: " + ex);
            }
            J(Journal.Tg, "poller: stop");
            // On its own thread: these are network deletes, and the closing
            // window waits for THIS thread. A window may not wait on Telegram.
            if (HasPhoneLeftovers())
            {
                var drop = new Thread(delegate() { TgDropAll("poller stopped"); });
                drop.IsBackground = true;
                drop.Start();
            }
        }

        private void PollOnce()
        {
            string token = tgToken;
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            int got = 0;
            try
            {
                // The first poll of this run only drains what piled up while
                // nothing listened (Telegram keeps updates 24 h): a stale press
                // or an old typed line must not act on a new run.
                bool first = !tgDrained;
                string raw, error;
                bool pok = Tg.Poll(token, tgOffset, first ? 3000 : PollMs,
                    delegate(HttpWebRequest req) { lock (pollGate) { livePoll = req; } },
                    out raw, out error);
                lock (pollGate) { livePoll = null; }
                // Our own abort, not Telegram going wrong: the loop above is
                // about to end anyway and the journal is not told off for it.
                if (!pollerRun) return;
                if (!pok)
                {
                    J(Journal.Tg, TgDetail("poll", false, error));
                    bool conflict = Tg.Conflicted(error);
                    if (conflict) SayTg("Telegram: кто-то ещё читает этого бота (Conflict) - вопросы не придут, пока он не уйдёт.");
                    TgSweep(DateTime.UtcNow);
                    // Our own backoff, or Telegram's own wait when it asked for
                    // a longer one: the listening side is rate limited by the
                    // same counter as the writing side.
                    int backoff = conflict ? ConflictBackoffMs : ErrorBackoffMs;
                    int asked = Tg.RetryAfterMs(error);
                    PollSleep(asked > backoff ? asked : backoff);
                    return;
                }

                long next;
                TgUpdate[] ups = Tg.ParseUpdates(raw, tgOffset, out next);
                got = ups.Length;
                if (first)
                {
                    tgDrained = true;
                    tgOffset = next;
                    J(Journal.Tg, "poller: dropped " + ups.Length + " update(s) from before this run");
                }
                else
                {
                    for (int i = 0; i < ups.Length; i++)
                    {
                        try
                        {
                            int replyId = ups[i].CallbackId.Length > 0 ? 0 : MessageIdOf(raw, ups[i].UpdateId);
                            HandleTgUpdate(ups[i], replyId);
                        }
                        catch (Exception ex)
                        {
                            J(Journal.Error, "update: " + ex.Message);
                        }
                    }
                    // Only now: an update below the offset never comes again.
                    tgOffset = next;
                }
            }
            catch (Exception ex)
            {
                J(Journal.Error, "poll: " + ex.Message);
                PollSleep(ErrorBackoffMs);
            }

            TgSweep(DateTime.UtcNow);
            // Telegram holds an empty poll for its timeout; an answer that came
            // back at once with nothing in it must not become a hot loop.
            if (got == 0 && sw.ElapsedMilliseconds < 1000) PollSleep(1000);
        }

        // Interruptible on purpose: the old loop checked the flag every 100 ms
        // and so ended because a sleep ran out. This ends because it was told.
        private void PollSleep(int ms)
        {
            if (!pollerRun) return;
            try { pollerStop.WaitOne(ms); }
            catch (ObjectDisposedException) { }
        }

        // The message_id of the update's own message. TgUpdate does not carry
        // it, and the typed reply has to be deleted. Read from the same raw
        // answer, inside this update's own slice only.
        internal static int MessageIdOf(string raw, long updateId)
        {
            try
            {
                if (string.IsNullOrEmpty(raw)) return 0;
                string key = "\"update_id\":" + updateId.ToString(CultureInfo.InvariantCulture);
                int at = raw.IndexOf(key, StringComparison.Ordinal);
                while (at >= 0)
                {
                    int after = at + key.Length;
                    if (after >= raw.Length || raw[after] < '0' || raw[after] > '9') break;
                    at = raw.IndexOf(key, after, StringComparison.Ordinal);
                }
                if (at < 0) return 0;
                int end = raw.IndexOf("\"update_id\":", at + key.Length, StringComparison.Ordinal);
                if (end < 0) end = raw.Length;
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(
                    raw.Substring(at, end - at), "\"message_id\":(\\d+)");
                int id;
                if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out id)) return id;
            }
            catch (Exception) { }
            return 0;
        }

        // One press or one typed line. Runs on the poller thread (or the
        // suite's), never throws to its caller's caller.
        internal void HandleTgUpdate(TgUpdate u, int replyId)
        {
            string token = tgToken, chat = tgChat;
            bool press = !string.IsNullOrEmpty(u.CallbackId);
            try
            {
                // A bot answers anybody who finds it; only his own chat counts.
                if (!string.Equals(u.ChatId ?? "", (chat ?? "").Trim(), StringComparison.Ordinal))
                {
                    J(Journal.Tg, (press ? "press" : "text") + " from another chat ignored");
                    return;
                }
                if (press) OnPress(u, token, chat);
                else OnReply(u.Text, replyId, token, chat);
            }
            catch (Exception ex)
            {
                J(Journal.Error, "tg update: " + ex.Message);
            }
        }

        private void OnPress(TgUpdate u, string token, string chat)
        {
            string id;
            char act;
            bool ours = Questions.ParseCallback(u.Data, out id, out act);
            Questions.Pending p = ours ? questions.Find(id) : null;

            // First, always: otherwise the phone spins on the button for ever.
            string error;
            string toast = p == null ? "Этот вопрос уже не актуален." : "";
            if (!Tg.AnswerCallback(token, u.CallbackId, toast, Tg.TimeoutMs, out error))
                J(Journal.Tg, TgDetail("answer press", false, error));

            if (p == null)
            {
                J(Journal.Tg, "press dropped: no such question (old or already handled)");
                return;
            }

            if (act == Questions.ActAnswer)
            {
                if (p.Waiting) return;           // the same press, delivered again
                questions.BeginWaiting(id, DateTime.UtcNow);
                J(Journal.Tg, "press: answer and invite, waiting for his text");
                string waiting = p.Text + "\r\n\r\nЖду ответ: напиши его сюда, у тебя 5 минут.";
                if (!Tg.Edit(token, chat, p.MessageId, waiting, Tg.TimeoutMs, out error) && !Tg.Unchanged(error))
                    J(Journal.Tg, TgDetail("edit (waiting line)", false, error));
                // The text edit takes the keyboard with it; say so explicitly.
                if (!Tg.EditMarkup(token, chat, p.MessageId, "", Tg.TimeoutMs, out error) && !Tg.Unchanged(error))
                    J(Journal.Tg, TgDetail("edit (buttons off)", false, error));
                return;
            }

            // Invite or ignore end the question. Whoever removes it first owns
            // the press: a second delivery finds it gone and does nothing.
            if (!questions.Remove(id)) return;
            DeleteQuiet(p.MessageId, "question (pressed)");

            if (act == Questions.ActIgnore)
            {
                J(Journal.Tg, "press: ignore");
                return;
            }

            J(Journal.Tg, "press: invite");
            string why = InviteFromPhone(p.Name, null);
            if (why.Length == 0) PhoneLine("Позвал " + p.Name, true, token, chat);
            else PhoneLine("Не позвал " + p.Name + ": " + why + ".", false, token, chat);
        }

        private void OnReply(string raw, int replyId, string token, string chat)
        {
            string text = (raw ?? "").Trim();
            if (text.Length == 0 || text[0] == '/')
            {
                J(Journal.Tg, "text ignored (empty or a command)");
                return;
            }
            Questions.Pending p = questions.WaitingOne();
            if (p == null)
            {
                J(Journal.Tg, "text ignored: no question is waiting");
                return;
            }
            if (!questions.Remove(p.Id)) return;     // a double delivery

            J(Journal.Tg, "answer typed");
            string why = InviteFromPhone(p.Name, text);
            DeleteQuiet(p.MessageId, "question (answered)");
            if (why.Length == 0)
            {
                DeleteQuiet(replyId, "his reply");
                PhoneLine("Ответил и позвал " + p.Name, true, token, chat);
            }
            else
            {
                // His reply stays: it is the only copy of what he wrote.
                PhoneLine("Не ответил и не позвал " + p.Name + ": " + why + ". Ответ не ушёл.", false, token, chat);
            }
        }

        // Why the macro cannot type right now, or "".
        //
        // NOT `workerRunning`. That field used to mean "a run is on"; since design v5 it is a mirror of the
        // core's "a sender thread is alive" (5.2), and a thread with nothing to do EXITS - so with his
        // "Keep inviting and answering while the spam is stopped" box ticked and the queue empty, the phone
        // was refused with «цикл макроса остановлен» in exactly the state that box exists for. What the
        // phone's answer-and-invite really needs is a run of his own, or that box standing in for one
        // (Q2 (a)) - and typing that the panic key has silenced, which no amount of either can undo.
        private string TgTypingBlocked()
        {
            Func<string> seam = tgTypeProbe;
            if (seam != null) return seam();
            if (!running && !typeWhenStopped) return "цикл макроса остановлен, набирать нечем";
            if (WriterNow().Suspended) return "печать остановлена клавишей-паникой - нажми Start";
            if (!ScreenGrab.LooksLike(ScreenGrab.ForegroundTitle(), WindowTitleWanted()))
                return "окно игры не найдено или не в фокусе";
            return "";
        }

        // The whisper (if any) and then the invite, through the ordinary path:
        // the slot count, the ignore list and the full party all still apply,
        // and are checked at this moment, not when the question was sent.
        // "" = done; otherwise the reason, in words. Nothing is queued on a no.
        private string InviteFromPhone(string name, string answer)
        {
            lock (engineLock)
            {
                if (engine == null) return "программа ещё не готова";
                if (engine.IsIgnored(name)) return "он в списке игнора";
                if (engine.NoRoom) return "пати уже полная";
            }
            string blocked = TgTypingBlocked();
            if (blocked.Length > 0) return blocked;

            List<InviteAction> acts;
            lock (engineLock)
            {
                if (engine == null) return "программа ещё не готова";
                ChatLine line = new ChatLine();
                line.Kind = ChatKind.Whisper;
                line.Name = name;
                line.Text = "+";
                acts = engine.FeedClassified(line, DateTime.UtcNow, new Verdict(ChatLabel.Buy, TopicId.None));
            }

            bool invited = false;
            for (int i = 0; i < acts.Count; i++)
                if (acts[i].Kind == ActionKind.Invite && string.Equals(acts[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    invited = true;
            if (!invited)
            {
                // The engine said no (full in the meantime, or he is already
                // invited). The other actions still apply - a stop is a stop.
                for (int i = 0; i < acts.Count; i++)
                    if (acts[i].Kind != ActionKind.NeedsAnswer) ApplyInviteAction(acts[i]);
                return "пати уже полная или он уже приглашён";
            }

            // The player hears the answer first, then gets the invite.
            if (!string.IsNullOrEmpty(answer))
                ApplyInviteAction(new InviteAction(ActionKind.Say, name, answer));
            for (int i = 0; i < acts.Count; i++)
                if (acts[i].Kind != ActionKind.NeedsAnswer) ApplyInviteAction(acts[i]);
            PostInviteRefresh();
            return "";
        }

        // One line in the bot chat about what just happened. A done line is
        // silent and deletes itself after a minute; a failure is loud and stays.
        // Two separate things, and they used to be one flag. "silent" is
        // whether his phone buzzes: a success should not, a failure should.
        // "fades" is whether the line is taken away a minute later - and the
        // owner asked on 2026-12-22 for the failures to go too, after a
        // handful of them piled up in his chat. His chat stays empty either
        // way; the journal keeps the record.
        private void PhoneLine(string text, bool ok, string token, string chat)
        {
            int id;
            string error;
            if (Tg.Send(token, chat, text, Tg.TimeoutMs, ok, out id, out error))
            {
                // "refusal line", not "failure line": the SEND went through. «Сбоев телеграма» counts a TG
                // row whose detail holds "fail" (src\Journal.cs), so a notice that Telegram delivered
                // perfectly used to be counted as Telegram misbehaving - 12 against a true 10 on his own
                // 22 December, over-reporting on exactly the evenings something else went wrong.
                J(Journal.Tg, TgDetail(ok ? "send (done line)" : "send (refusal line)", true, ""));
                lock (tgLines)
                {
                    TgLine l = new TgLine();
                    l.Id = id;
                    l.At = DateTime.UtcNow;
                    tgLines.Add(l);
                }
            }
            else
            {
                J(Journal.Tg, TgDetail("send (line)", false, error));
                SayTg("Telegram: " + text + " (в чат не ушло - " + error + ")");
            }
        }

        private void DeleteQuiet(int messageId, string what)
        {
            if (messageId <= 0) return;
            string error;
            if (Tg.Delete(tgToken, tgChat, messageId, Tg.TimeoutMs, out error))
                J(Journal.Tg, TgDetail("delete (" + what + ")", true, ""));
            else
                J(Journal.Tg, TgDetail("delete (" + what + ")", false, error));
        }

        // Expired questions and finished done-lines come off the phone. The
        // record goes first, and goes whatever Telegram says: a message too old
        // to delete must not keep a record alive for ever.
        internal void TgSweep(DateTime nowUtc)
        {
            try
            {
                Questions.Pending[] gone = questions.Expired(nowUtc);
                for (int i = 0; i < gone.Length; i++)
                {
                    if (!questions.Remove(gone[i].Id)) continue;    // a press got there first
                    DeleteQuiet(gone[i].MessageId, "question (expired)");
                }

                List<int> due = new List<int>();
                lock (tgLines)
                {
                    for (int i = tgLines.Count - 1; i >= 0; i--)
                    {
                        if ((nowUtc - tgLines[i].At).TotalSeconds < DoneLineSeconds) continue;
                        due.Add(tgLines[i].Id);
                        tgLines.RemoveAt(i);
                    }
                }
                for (int i = 0; i < due.Count; i++) DeleteQuiet(due[i], "done line");
            }
            catch (Exception ex)
            {
                J(Journal.Error, "tg sweep: " + ex.Message);
            }
        }

        private void EndUpload(string text)
        {
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    uploadBusy = false;
                    if (btnTgUpload != null && !btnTgUpload.IsDisposed) btnTgUpload.Enabled = true;
                    SayTg(text);
                });
            }
            catch (ObjectDisposedException) { uploadBusy = false; }
            catch (InvalidOperationException) { uploadBusy = false; }
        }

        private string TgStatus()
        {
            if (tgToken.Trim().Length == 0) return "Telegram: токен не заполнен.";
            if (tgChat.Trim().Length == 0) return "Telegram: чат не найден - напиши боту и нажми \"Найти мой чат\".";
            return "Telegram: чат " + tgChat + ", готово.";
        }

        private void SayTg(string text)
        {
            if (lblTg == null || lblTg.IsDisposed) return;
            try
            {
                if (lblTg.InvokeRequired)
                {
                    lblTg.BeginInvoke((MethodInvoker)delegate { SayTg(text); });
                    return;
                }
                lblTg.Text = text;
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // "Найти мой чат": asks the bot who wrote to it last - him, because he
        // was just told to - and sends one test message, so he finds out here
        // and not in the middle of a run that nothing works.
        // One at a time. Telegram allows a bot only one getUpdates in flight,
        // and this button used to start a thread per press: two presses close
        // together collided, and the owner's own journal caught the second one
        // coming back as "Conflict: terminated by other getUpdates request".
        // He read that as a second program using his bot. It was this button.
        private volatile bool tgChatBusy;

        private void FindTgChat()
        {
            string token = inpTgToken != null ? inpTgToken.Text : tgToken;
            tgToken = token;
            if (token.Trim().Length == 0)
            {
                SayTg("Telegram: сначала вставь токен бота.");
                return;
            }
            // The poller is the only caller of getUpdates while it runs, and
            // this button is the other one: two of them kill each other with
            // "Conflict" and a press can be eaten. So the button waits.
            lock (pollGate)
            {
                if (poller != null)
                {
                    SayTg("Telegram: идёт раунд с вопросами, бот сейчас слушает чат - найти чат можно после остановки макроса.");
                    return;
                }
                if (tgChatBusy)
                {
                    SayTg("Telegram: уже ищу, подожди.");
                    return;
                }
                tgChatBusy = true;
            }

            SayTg("Telegram: ищу чат...");
            var t = new Thread(delegate()
            {
                try
                {
                string error;
                if (!Tg.FindChat(token, Tg.TimeoutMs, out error))
                {
                    J(Journal.Tg, TgDetail("find chat", false, error));
                    SayTg("Telegram: не нашёл - " + error);
                    return;
                }
                string chat = Tg.Chat;
                if (!Tg.Send(token, chat, "PoE Chat Macro на связи. Напишу, когда пати соберётся.",
                        Tg.TimeoutMs, out error))
                {
                    J(Journal.Tg, TgDetail("send (test message)", false, error));
                    SayTg("Telegram: чат " + chat + ", но сообщение не ушло - " + error);
                    return;
                }
                J(Journal.Tg, TgDetail("send (test message)", true, ""));
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (!string.Equals(tgChat ?? "", chat, StringComparison.Ordinal))
                        {
                            // Another chat: the ids from the old one point at
                            // messages this one has never seen.
                            tgStatusId = 0;
                            tgFullId = 0;
                        }
                        tgChat = chat;
                        SayTg("Telegram: чат " + chat + ", проверочное сообщение ушло.");
                    });
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
                }
                finally { tgChatBusy = false; }
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
