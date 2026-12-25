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
        private DateTime lastGrab = DateTime.MinValue;
        // Watcher thread only: when the last readable frame was read, and
        // whether the last frame was one the journal already said was bad.
        private DateTime lastReadAt = DateTime.MinValue;
        private bool screenQuiet;
        private const int ScreenEveryMs = 2000;

        // Written by ClassifyWhisper on the watcher thread and read by the same
        // thread a few lines later, within one Feed. Nothing else looks at them.
        // What one reading cost and what it decided. Ten whispers can now be
        // read at once, so these travel WITH their own line instead of sitting
        // in fields: shared, the decision feed would show one buyer's timing
        // next to another buyer's words.
        private sealed class Reading
        {
            public double TookSec = -1.0;
            public bool Gateway;
            public bool Failed;
            public int Context;
            public Verdict Verdict;
        }

        // The watcher: one background thread tailing the game's own log,
        // feeding the engine and pushing the engine's actions into the
        // sender's inbox. It touches no control except through BeginInvoke.
        private Thread watcher;
        private InviteConfig engineCfg;
        private ModelClassifier model;
        // Measured on his friend's PC: 133 of 133 decisions waited the whole
        // 12 s for a gateway that never answered, and the word list decided
        // them anyway. After two failures in a row this stops the asking, and
        // one probe goes out when the pause is over.
        private readonly GatewayGate gatewayGate = new GatewayGate();
        internal bool FeedWanted { get { return feedWanted; } }
        // Every watcher thread is started with the next number and leaves once
        // the number has moved on. Stop followed at once by Start - picking a
        // new log file, closing and reopening the overlay - used to wake the
        // old thread up again beside the new one: StopWatcher does not wait
        // for it, and StartWatcher raises the very flag it was told to watch.
        private volatile int watcherGen;
        internal ChatFeed Feed { get { return feed; } }

        // ------------------------------------------------------- the classifier gateway

        // The gateway the owner pays for. The URL is not a secret; the key is,
        // and it lives in the config file only - never in the repository.
        private const string ApiBaseUrl = "https://api.aikeysforyou.com";
        // 4000 was too tight: the flash model medians ~1.3 s and its slow
        // tail ran past the deadline, so healthy calls were counted as
        // outages and the tab read "gateway unreachable". 9 s still answers
        // long before the median whisper-to-arrival gap of 16 s.
        // Measured again on 2026-12-18, after the prompt grew to carry his own
        // topics: five calls came back in 2.4-6.6 s, median ~4 s, where the
        // first measurement had a 1.3 s median. 12 s covers that spread; much
        // more than that and a slow gateway would delay the invite itself,
        // and buyers arrive a median 16 s after they write. A call that does
        // time out is not lost - the word list answers it.
        private const int ApiTimeoutMs = 12000;
        private const int WatcherPollMs = 300;

        // ---- the engine and its watcher thread

        // One config object, mutated in place from the mirror fields, so a
        // changed answer or a changed ignore list reaches a running engine
        // without restarting the watcher.
        private void SyncEngineConfig()
        {
            lock (engineLock)
            {
                // The statics first and unconditionally: the engine does not
                // exist until the watcher starts, and the word list is read
                // through them from the moment the window opens.
                Classifier.Active = vocab;
                Classifier.AskPriceDiv = askPriceDiv > 0 ? askPriceDiv : Classifier.OwnerPriceDiv;

                if (engineCfg == null) return;
                engineCfg.Slots = inviteSlots > 0 ? inviteSlots : Settings.DefaultSlots;
                engineCfg.OnlyGameFull = onlyGameFull;
                engineCfg.ResumeOnLeave = resumeOnLeave;
                engineCfg.Ignore = Settings.SplitLines(ignoreList);
                engineCfg.Voc = vocab;
            }
        }

        private void RebuildModel()
        {
            // A new key, a new model or the switch itself is a fresh chance:
            // whatever was wrong may be exactly what was just changed.
            gatewayGate.Reset();
            if (!apiOn || apiKey.Trim().Length == 0) { model = null; return; }
            model = new ModelClassifier(
                Classifier.HttpTransport(ApiBaseUrl, apiKey.Trim(), apiModel, ApiTimeoutMs));
        }

        // The one place where either the model or the word list decides, so the one
        // place that can time it and name who answered. Called on the watcher thread,
        // from inside InviteEngine.Feed; the fields it writes are read by that same
        // thread right after Feed returns.
        // history is what this same person wrote in the last few minutes,
        // oldest first - the engine keeps it, because the engine is the layer
        // that knows who is speaking.
        private Verdict ClassifyWhisper(string[] history, string text)
        {
            Reading ignored;
            return ClassifyWhisper(history, text, out ignored);
        }

        private Verdict ClassifyWhisper(string[] history, string text, out Reading read)
        {
            read = new Reading();
            read.Context = history == null ? 0 : history.Length;

            ModelClassifier m = model;
            if (m == null)
            {
                read.Verdict = Classifier.ByWords(history, text);
                return read.Verdict;
            }

            // The gateway has failed twice in a row and the pause is not over:
            // the word list decides at once instead of waiting out the timeout
            // one more time. This is not a failure of its own - the feed would
            // otherwise read "failed=yes" on every whisper for five minutes.
            bool probe;
            if (!gatewayGate.MayAsk(DateTime.Now, out probe))
            {
                read.Gateway = false;
                read.Failed = false;
                read.TookSec = -1.0;
                read.Verdict = Classifier.ByWords(history, text);
                return read.Verdict;
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            Verdict v = m.Classify(history, text);
            sw.Stop();

            // ModelClassifier falls back to the word list on its own and leaves the
            // reason in LastError: that is the only way a gateway failure shows.
            bool failed = !string.IsNullOrEmpty(m.LastError);

            // One line per change of state, never one per whisper.
            string say = failed
                ? gatewayGate.Failed(DateTime.Now, probe, m.LastError)
                : gatewayGate.Answered(DateTime.Now);
            if (say.Length > 0) J(Journal.App, say);

            read.Gateway = !failed;
            read.Failed = failed;
            read.TookSec = failed ? -1.0 : sw.Elapsed.TotalSeconds;
            read.Verdict = v;
            return v;
        }

        private void StartWatcher()
        {
            // The tail may already be running for the overlay alone when the
            // auto-invite is ticked. The thread is left as it is, but the
            // engine still has to be made ready: returning here, as this used
            // to, left it null and every whisper was dropped without a word.
            bool alive = watcher != null && watcher.IsAlive;

            string path = gameLogPath == null ? "" : gameLogPath.Trim();
            // Left as it is - unless he has since pointed the program at
            // another log, and that log is there. Then the tail starts again
            // on it, and the old thread goes by its number. A path that names
            // no file moves nothing: a tail that works is worth more than a
            // typo.
            LogTail running = tail;
            if (alive && running != null && path.Length > 0
                && !string.Equals(running.Path, path, StringComparison.OrdinalIgnoreCase)
                && File.Exists(path))
                alive = false;

            if (!alive && (path.Length == 0 || !File.Exists(path)))
            {
                UpdateStatus("Point 'Game log' at the game's Client.txt first.");
                return;
            }

            // The overlay alone only reads: no engine and no gateway model
            // until the auto-invite is asked for.
            if (inviteOn)
            {
                lock (engineLock)
                {
                    if (engine == null)
                    {
                        engineCfg = CaptureSettings().ToInviteConfig();
                        engine = new InviteEngine(engineCfg, ClassifyWhisper);
                    }
                }
                SyncEngineConfig();
                RebuildModel();
            }

            if (alive)
            {
                // StopWatcher may have left its "still reading for the
                // overlay" line on screen, and with the auto-invite back on
                // that is no longer what is happening.
                if (inviteOn && running != null && pendingStatus == FeedOnlyStatus)
                    UpdateStatus("Watching " + running.Path);
                return;
            }

            tail = new LogTail(path);
            LogTail own = tail;
            int gen = ++watcherGen;
            watcherRunning = true;
            watcher = new Thread(delegate() { WatcherLoop(gen, own); });
            watcher.IsBackground = true;
            watcher.Start();
            UpdateStatus("Watching " + path);
        }

        private void StopWatcher(string reason)
        {
            // A reason means the owner switched the auto-invite off. With the
            // overlay open that must not take the log away from it: the tail
            // goes on, and WatcherLoop already keeps the engine out of it once
            // inviteOn is false. The rule sits here and not in the switch's
            // handler so that it holds however the Invites page is built.
            if (!string.IsNullOrEmpty(reason) && feedWanted && !inviteOn)
            {
                // The tail may be dead by now - an exception on its thread
                // ends it for the session - and the overlay has then had
                // nobody reading for it. This is the moment to put it back.
                if (!watcherRunning || watcher == null || !watcher.IsAlive)
                {
                    watcher = null;
                    StartWatcher();
                }
                if (watcherRunning)
                {
                    UpdateStatus(FeedOnlyStatus);
                    return;
                }
                // No log to read for it either: on to the plain stop below,
                // which then says what is true.
            }

            watcherRunning = false;
            watcher = null;
            if (!string.IsNullOrEmpty(reason)) UpdateStatus(reason);
        }

        private LogTail tail;

        // mine is the number this thread was started with (see watcherGen), and
        // own is the one LogTail it was started with. The `tail` field belongs
        // to whichever thread was started last, and LogTail keeps its place in
        // the file unguarded - a thread that read the field instead could end
        // up reading beside its successor.
        private void WatcherLoop(int mine, LogTail own)
        {
            while (watcherRunning)
            {
                // Replaced by a later Start: leave, and touch nothing on the way.
                if (watcherGen != mine) break;
                try
                {
                    LogTail t = own;
                    if (t == null) break;

                    List<string> lines = t.ReadNew();
                    for (int i = 0; i < lines.Count && watcherRunning; i++)
                    {
                        if (watcherGen != mine) break;      // replaced in mid-batch
                        HearLine(lines[i], DateTime.UtcNow);
                    }
                    if (watcherGen != mine) break;
                    if (lines.Count > 0) PostInviteRefresh();
                    // Counting the party off the screen and inviting back are
                    // the auto-invite's, as they always were: without it this
                    // loop did not run at all, and now it runs for the overlay.
                    // The three calls keep their old indentation on purpose -
                    // another branch is editing them, and re-indenting them
                    // here would turn that merge into a conflict.
                    if (inviteOn)
                    {
                    PollPanel(DateTime.UtcNow);
                    PollPartyFullPaste(DateTime.UtcNow);
                    PollInvites(DateTime.UtcNow);
                    PollDaySummary(DateTime.Now);
                    }
                }
                catch (Exception ex)
                {
                    // A thread that has already been replaced must not switch
                    // off the one that took over.
                    if (watcherGen != mine)
                    {
                        J(Journal.Error, "a replaced watcher failed: " + ex);
                        break;
                    }
                    // Lowered here, in the same breath as that check. It used
                    // to come last, after the status post and the journal
                    // line, and a tail restarted while those were written had
                    // its flag lowered by the very thread it replaced.
                    if (watcherGen == mine) watcherRunning = false;
                    Post("Watcher stopped: " + ex.Message);
                    J(Journal.Error, "watcher stopped: " + ex);
                    break;
                }

                for (int slept = 0; slept < WatcherPollMs && watcherRunning; slept += 50)
                    Thread.Sleep(50);
            }
        }

        // One line of the log, start to finish: the overlay's feed gets it,
        // and the engine gets what it may be told. Its own method, off the
        // loop, so that this - the one road a line of the log takes - can be
        // walked in a test without a thread.
        //
        // Parse finds its phrases anywhere in a line, so a stranger's words in
        // a public channel used to pass for a whisper, an arrival, a level
        // load or the game's refusal: one line of chat could have anybody
        // invited, or stop the cycle. ChatLog.Trusted holds every kind to the
        // one shape the game itself writes it in, and that is all the engine
        // hears. Parse is still asked, but only to notice when the two differ.
        internal void HearLine(string raw, DateTime now)
        {
            // A live handover hears every line the watcher does: the game's own replies to its /invite and
            // the echo of its party line are in Client.txt and nowhere else (7.3). It only files them.
            HandoverHears(raw);
            ChatLine heard = ChatLog.Parse(raw);
            ChatLine parsed = ChatLog.Trusted(raw);
            if (heard.Kind != ChatKind.None && parsed.Kind != heard.Kind)
                NoteDistrust(raw, heard.Kind, parsed.Kind, now);

            // The switch is read once per line, so the feed and the engine
            // cannot disagree about whether a verdict is on its way.
            bool engineOn = inviteOn;
            parsed.FeedId = FeedOffer(raw, now,
                engineOn && parsed.Kind == ChatKind.Whisper && !string.IsNullOrEmpty(parsed.Name));

            // The boss paste (backlog item 2) is asked BEFORE the None return, because that is what
            // a bark is: ChatLog.Parse knows nothing about NPC speech, so one of Zarokh's lines
            // reads as Kind None and would be dropped on the line below. It is handed the RAW line
            // and the channel, so HearBossLine can refuse a player who typed the phrase himself.
            HearBossLine(raw, ChatLog.ParseFeed(raw).Channel, HeaderLevel(raw), now);

            if (parsed.Kind == ChatKind.None) return;
            // The overlay alone: the feed has the line, and the engine never
            // hears of it.
            if (!engineOn) return;
            OfferLine(parsed, now);
        }

        // ---- a line the engine was not told the way Parse read it ----------
        //
        // Mostly that is a stranger trying it on. But it can also be a real
        // line of the game in a shape nobody has seen yet - the party-full
        // refusal has not turned up in the owner's log even once - and that
        // one must show itself instead of vanishing. So it is written down;
        // not more than once in ten seconds, or a flood of fakes would fill
        // the journal, and the next note says how many went unwritten.
        private const int DistrustEveryMs = 10000;

        // Watcher thread only.
        private DateTime distrustSaid = DateTime.MinValue;
        private int distrustSkipped;
        private string distrustLast = "";

        // Nothing in here may throw into the watcher's loop: a note is not
        // worth the tail.
        private void NoteDistrust(string raw, ChatKind heard, ChatKind told, DateTime now)
        {
            try
            {
                double since = (now - distrustSaid).TotalMilliseconds;
                // A clock that went backwards must not silence this for hours.
                if (since >= 0 && since < DistrustEveryMs)
                {
                    distrustSkipped++;
                    return;
                }

                string note = DistrustNote(raw, heard, told, distrustSkipped);
                distrustSaid = now;
                distrustSkipped = 0;
                distrustLast = note;
                // APP, not ERROR: the day's summary counts ERROR lines as
                // failures, and somebody else's forgery is not one of ours.
                J(Journal.App, note);
            }
            catch (Exception) { }
        }

        // What the journal is told: how Parse read the line, what the engine
        // was told instead, the channel and the header's level. Every one of
        // them a word of ours - never the name, never a word of the message.
        // The line may be a stranger's, written to be read in this file.
        internal static string DistrustNote(string raw, ChatKind heard, ChatKind told, int skipped)
        {
            return "distrust parse=" + heard
                + " engine=" + told
                + " channel=" + ChatLog.ParseFeed(raw).Channel
                + " header=" + HeaderLevel(raw)
                + " skipped=" + skipped.ToString(CultureInfo.InvariantCulture);
        }

        // The level in the client's own header - "[INFO Client 15528]" - as
        // one of a few fixed words. What stands in brackets on a line that is
        // not the client's can be anything a player typed, so nothing is
        // copied out of it.
        internal static string HeaderLevel(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "none";
            // Read the way ChatLog reads it: the first "] " closes the header.
            int close = raw.IndexOf("] ", StringComparison.Ordinal);
            if (close < 0) return "none";
            int open = raw.LastIndexOf('[', close);
            if (open < 0) return "other";

            string word = raw.Substring(open + 1, close - open - 1);
            int blank = word.IndexOf(' ');
            if (blank >= 0) word = word.Substring(0, blank);
            switch (word)
            {
                case "INFO": return "INFO";
                case "DEBUG": return "DEBUG";
                case "WARN": return "WARN";
                case "CRIT": return "CRIT";
                default: return "other";
            }
        }

        // ---- the overlay's half of the tail --------------------------------

        // What the status line says while the tail runs for the overlay alone.
        internal const string FeedOnlyStatus =
            "Auto-invite off. Still reading the log for the overlay.";

        // The overlay opening (true) and closing (false). UI thread only, like
        // every other caller of StartWatcher: it writes the status line.
        internal void SetFeedWanted(bool on)
        {
            if (on)
            {
                feedWanted = true;
                StartWatcher();
                return;
            }

            feedWanted = false;
            if (inviteOn) return;       // the auto-invite still wants the log
            bool was = watcherRunning;
            StopWatcher(null);
            // Said only when something did stop, so the line he reads does not
            // go on claiming that the log is being read.
            if (was) UpdateStatus("Watcher off.");
        }

        // Whether the log is in fact being read. Wanted is not the same as
        // running: a path that is not there starts nothing, and says so only
        // on the status line.
        internal bool TailRunning { get { return watcherRunning; } }

        // The feed's one road to its listeners: the UI thread, or nowhere. A
        // change made on the watcher thread or in the classifier pool must not
        // run a window's code there, and a form that has no handle, or has
        // been closed, has no window to tell - the change is simply not
        // delivered, and what the feed holds is read from the feed itself.
        private void PostFeed(Action change)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(change); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // His own character, as the game log spells it; "" until it is known.
        internal string CharacterName { get { return characterName; } }

        // Every raw line of the log, in file order, before the engine sees
        // any of it. Answers with the id of the feed line it became, or 0
        // when it became none. awaitVerdict says the auto-invite is about to
        // classify this whisper, so its feed line has a verdict coming.
        //
        // Only the watcher thread calls this, so only the watcher thread ever
        // ADDS to the feed, one line at a time and in the order of the log -
        // the overlay's window relies on that. (The classifier pool settles
        // lines that are already there; it never adds one.) The feed fills
        // whenever the tail runs, overlay open or not: that is the history
        // the overlay opens onto.
        //
        // It never throws. An exception on the watcher thread stops the tail
        // for the rest of the session, and a fault in the overlay's feed must
        // not cost the auto-invite its log.
        internal long FeedOffer(string rawLine, DateTime now, bool awaitVerdict)
        {
            try
            {
                FeedParse seen = ChatLog.ParseFeed(rawLine);
                if (seen.Channel == FeedChannel.None) return 0;

                // The game's echo of a line this program typed is the one
                // honest witness to what the owner's character is called, so
                // it outranks a name already held: he may have changed
                // character. Nothing is saved from here - the name goes to
                // disk with the next ordinary save.
                if (!string.IsNullOrEmpty(seen.Name) && TakeEcho(seen.Channel, seen.Text, now))
                    characterName = seen.Name;

                // The game's own stamp when the line carries one - local time,
                // as it wrote it - and otherwise the moment the line was read.
                DateTime when = seen.HasStamp ? seen.Stamp : now.ToLocalTime();
                FeedLine line = feed.Add(when, seen.Channel, seen.Name, seen.Tag, seen.Text, awaitVerdict);
                feedQuiet = false;
                return line == null ? 0 : line.Id;
            }
            catch (Exception ex)
            {
                // Once per run of failures, not once per line of chat: trade
                // chat alone can be several lines a second.
                if (!feedQuiet) J(Journal.Error, "overlay feed: " + ex);
                feedQuiet = true;
                return 0;
            }
        }

        // Watcher thread only: the last line offered to the feed failed, and
        // the journal has been told about this run of failures already.
        private bool feedQuiet;

        // ---- what was typed lately -----------------------------------------
        //
        // The game echoes a line sent to a chat channel back into its own log
        // under the sender's character name. Remembering the last few lines
        // this program typed is what lets that echo name the owner's
        // character without asking him. The memory is short on purpose: an
        // echo arrives within a poll or two, and an old line that happens to
        // match somebody else's words would name the wrong man.
        //
        // The one call is ISenderHost.Typed (src\MainForm.Sender.cs): every line
        // the sender really typed, stamped with the moment it left, after the
        // gate was released.
        internal const int EchoWindowMs = 15000;
        private const int TypedCap = 8;

        private struct TypedLine
        {
            public string Text;
            public DateTime At;
        }

        // Its own lock: the sender's thread writes, and the watcher's reads
        // and uses up.
        private readonly object typedLock = new object();
        private readonly List<TypedLine> typed = new List<TypedLine>();

        internal void NoteTyped(string text, DateTime now)
        {
            if (string.IsNullOrEmpty(text)) return;
            lock (typedLock)
            {
                for (int i = typed.Count - 1; i >= 0; i--)
                    if (!EchoFresh(typed[i].At, now)) typed.RemoveAt(i);
                typed.Add(new TypedLine { Text = text, At = now });
                if (typed.Count > TypedCap) typed.RemoveAt(0);
            }
        }

        // What an echo arriving at `now` may still be matched against, oldest
        // first. Reading takes nothing out.
        internal string[] TypedLately(DateTime now)
        {
            List<string> fresh = new List<string>();
            lock (typedLock)
            {
                for (int i = 0; i < typed.Count; i++)
                    if (EchoFresh(typed[i].At, now)) fresh.Add(typed[i].Text);
            }
            return fresh.ToArray();
        }

        private static bool EchoFresh(DateTime at, DateTime now)
        {
            return (now - at).TotalMilliseconds <= EchoWindowMs;
        }

        // True when (channel, text) is the echo of a line typed lately - and
        // that line is then used up: one echo for one typed line. Without
        // that, the same words from somebody else a moment later would pass
        // for a second echo and take the name.
        private bool TakeEcho(FeedChannel channel, string text, DateTime now)
        {
            lock (typedLock)
            {
                for (int i = 0; i < typed.Count; i++)
                {
                    if (!EchoFresh(typed[i].At, now)) continue;
                    if (!EchoOf(typed[i].Text, channel, text)) continue;
                    typed.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        // Whether a line of chat can be the game's echo of a line that was
        // typed. A leading channel mark sends the line to that channel and is
        // not part of what comes back; with no mark it went to whichever
        // channel was open in the game. A whisper and a command are never
        // echoed into a channel at all, so "@..." and "/..." match nothing -
        // whoever repeats them.
        internal static bool EchoOf(string typedLine, FeedChannel channel, string text)
        {
            if (string.IsNullOrEmpty(typedLine)) return false;
            char first = typedLine[0];
            if (first == '@' || first == '/') return false;

            string sent;
            FeedChannel marked = MarkedBy(first);
            if (marked != FeedChannel.None)
            {
                if (channel != marked) return false;
                sent = typedLine.Substring(1).Trim();
            }
            else
            {
                if (channel != FeedChannel.Trade && channel != FeedChannel.Global
                    && channel != FeedChannel.Party && channel != FeedChannel.Guild
                    && channel != FeedChannel.Local) return false;
                sent = typedLine.Trim();
            }
            return sent.Length > 0 && string.Equals(sent, text, StringComparison.Ordinal);
        }

        // The four marks ChatLog reads a channel by.
        private static FeedChannel MarkedBy(char first)
        {
            switch (first)
            {
                case '$': return FeedChannel.Trade;
                case '#': return FeedChannel.Global;
                case '%': return FeedChannel.Party;
                case '&': return FeedChannel.Guild;
                default: return FeedChannel.None;
            }
        }

        // ---- reading several buyers at once -------------------------------
        //
        // His words: "если прямо сейчас напишет 2 человека, 1ого человека
        // иишка пропустит". Classifying on the watcher thread meant the second
        // buyer waited out the first one's gateway call - a median 4 s, up to
        // the 12 s timeout - and a buyer kept waiting goes with somebody else.
        //
        // So whispers are handed to a small pool. Two rules keep it honest:
        // one person's lines are never read at the same time or out of order,
        // because they are one conversation; and everything that is not a
        // whisper (a join, a leave, the game's refusal) stays on the watcher
        // thread, where it is cheap and its order matters.
        private const int ClassifyThreads = 10;
        private const int PendingCap = 200;

        private sealed class PendingLine
        {
            public ChatLine Line;
            public DateTime At;
        }

        private readonly object poolLock = new object();
        private readonly List<PendingLine> pending = new List<PendingLine>();
        private readonly List<string> classifying = new List<string>();
        private int poolThreads;

        private void OfferLine(ChatLine parsed, DateTime now)
        {
            if (parsed.Kind != ChatKind.Whisper || string.IsNullOrEmpty(parsed.Name))
            {
                ProcessLine(parsed, now);
                return;
            }

            lock (poolLock)
            {
                if (pending.Count >= PendingCap)   // a flood is not worth a queue
                {
                    feed.Drop(parsed.FeedId, "queue full");
                    return;
                }
                pending.Add(new PendingLine { Line = parsed, At = now });
                if (poolThreads >= ClassifyThreads) return;
                poolThreads++;
            }

            var t = new Thread(ClassifyLoop);
            t.IsBackground = true;
            t.Start();
        }

        private void ClassifyLoop()
        {
            try
            {
                while (true)
                {
                    PendingLine item;
                    lock (poolLock)
                    {
                        int at = NextFree();
                        if (at < 0) return;
                        item = pending[at];
                        pending.RemoveAt(at);
                        classifying.Add(item.Line.Name);
                    }

                    try { ProcessLine(item.Line, item.At); }
                    catch (Exception ex)
                    {
                        Post("Reading a whisper failed: " + ex.Message);
                        J(Journal.Error, "reading a whisper failed: " + ex);
                    }
                    finally
                    {
                        lock (poolLock) { Remove(classifying, item.Line.Name); }
                        // However that went, this whisper is done with. A feed
                        // line that got its verdict ignores this; one that did
                        // not stops looking as if somebody were still reading.
                        feed.Drop(item.Line.FeedId, "no verdict");
                        PostInviteRefresh();
                    }
                }
            }
            finally
            {
                lock (poolLock) { poolThreads--; }
            }
        }

        // The oldest waiting line whose writer is not already being read.
        // Called under poolLock.
        private int NextFree()
        {
            for (int i = 0; i < pending.Count; i++)
            {
                bool busy = false;
                for (int k = 0; k < classifying.Count; k++)
                    if (string.Equals(classifying[k], pending[i].Line.Name,
                            StringComparison.OrdinalIgnoreCase))
                    { busy = true; break; }
                if (!busy) return i;
            }
            return -1;
        }

        private static void Remove(List<string> names, string name)
        {
            for (int i = 0; i < names.Count; i++)
                if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase))
                { names.RemoveAt(i); return; }
        }

        // One log line, start to finish. Split out of the watcher loop so the
        // slow part can be measured and tested on its own.
        //
        // The classification is deliberately NOT inside the lock. It can take
        // the full gateway timeout, and the UI thread waits on the same lock
        // to refresh its panes or to save an edited vocabulary - holding it
        // across a network call froze the window for as long as the gateway
        // felt like taking. Only the watcher thread feeds the engine, so
        // nothing else can touch its state between the two locked sections.
        private void ProcessLine(ChatLine parsed, DateTime now)
        {
            Verdict verdict = new Verdict(ChatLabel.Junk, TopicId.None);
            bool classified = false;
            Reading read = null;

            if (parsed.Kind == ChatKind.Whisper && !string.IsNullOrEmpty(parsed.Name))
            {
                J(Journal.Chat, parsed.Name + ": " + parsed.Text);
                string[] history;
                lock (engineLock)
                {
                    if (engine == null) return;
                    // The overlay shows that nobody is going to read this one, and why.
                    if (engine.IsIgnored(parsed.Name)) feed.Drop(parsed.FeedId, "ignore list");
                    // An ignored name never costs a gateway call.
                    if (engine.IsIgnored(parsed.Name)) return;
                    history = engine.ContextFor(parsed.Name, now);
                }

                verdict = ClassifyWhisper(history, parsed.Text, out read);
                classified = true;
            }

            List<InviteAction> acts;
            int sent, slots, arrivedNow, onScreen;
            bool queued;
            lock (engineLock)
            {
                if (engine == null) return;
                acts = classified
                    ? engine.FeedClassified(parsed, now, verdict)
                    : engine.Feed(parsed, now);
                sent = engine.InvitesSent;
                slots = engine.Config.Slots;
                queued = QueueHolds(engine, parsed.Name);
                arrivedNow = engine.Arrived;
                onScreen = engine.ScreenFresh(now) ? engine.Seen : -1;
            }

            // Both counts side by side, so a later disagreement can be traced
            // to the arrival that preceded it.
            if (parsed.Kind == ChatKind.Joined || parsed.Kind == ChatKind.Left)
            {
                J(Journal.Party, (parsed.Kind == ChatKind.Joined ? "arrived " : "left ")
                    + parsed.Name + " arrived=" + arrivedNow + " screen="
                    + (onScreen >= 0 ? onScreen.ToString(CultureInfo.InvariantCulture) : "none"));
                PaySeen(parsed.Name, parsed.Kind == ChatKind.Joined, now);
            }

            // Composing and storing the line is a string build, a list append
            // and one short file append - no UI, no lock the UI thread holds,
            // so the watcher keeps its 300 ms rhythm.
            if (parsed.Kind == ChatKind.Whisper)
                LogDecision(parsed, acts, sent, slots, queued, read);
            else if (parsed.Kind == ChatKind.PartyFull && acts.Count > 0)
            {
                LogGameSaid("party full", "stop - the game refused an invite");
                J(Journal.Invite, InviteDetail(false, "the game said the party is full"));
            }

            for (int k = 0; k < acts.Count; k++) ApplyInviteAction(acts[k]);
        }

        private void PostInviteRefresh()
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action(RefreshInvitePanes)); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // Carry-over 1: Drain() hands out the names that were waiting for a
        // slot. Called after NewRound and whenever the cap is raised.
        private void DrainEngine()
        {
            List<InviteAction> acts;
            lock (engineLock)
            {
                if (engine == null) return;
                acts = engine.Drain(DateTime.UtcNow);
            }
            for (int i = 0; i < acts.Count; i++) ApplyInviteAction(acts[i]);
            RefreshInvitePanes();
        }

        private static string Scrub(string text, string secret)
        {
            if (string.IsNullOrEmpty(secret) || secret.Length < 8) return text;
            return text.Replace(secret, "***");
        }

        // The detail shapes below are READ BACK by Journal.Summarize. A call site
        // that wrote another shape would make its count read zero with no error
        // anywhere, so every shape lives here, once, and the suite feeds each
        // one through the real summary.
        internal static string DecideDetail(string label, string src, bool failed,
                                            double sec, string action)
        {
            string l = string.IsNullOrEmpty(label) ? "?" : label.Replace(' ', '_');
            return "verdict=" + l
                + " src=" + src
                + " sec=" + (sec >= 0 ? sec.ToString("0.0", CultureInfo.InvariantCulture) : "-1")
                + (failed ? " failed=yes" : "")
                + " action=" + (action ?? "");
        }

        internal static string PartyFilledDetail(string span)
        {
            int n;
            if (!string.IsNullOrEmpty(span)
                && int.TryParse(span, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n >= 0)
                return "filled sec=" + n.ToString(CultureInfo.InvariantCulture);
            return "filled sec=-1";
        }

        // The disagreement that was reported twice: the screen says one number,
        // the people who walked into the zone say another.
        internal static bool Disagrees(int count, int arrived)
        {
            return count != arrived;
        }

        internal static string ScreenDetail(int row, int pitch, int count, int arrived,
                                            double sinceLastSec, bool fresh)
        {
            return "row=" + row.ToString(CultureInfo.InvariantCulture)
                + " pitch=" + pitch.ToString(CultureInfo.InvariantCulture)
                + " count=" + count.ToString(CultureInfo.InvariantCulture)
                + " arrived=" + arrived.ToString(CultureInfo.InvariantCulture)
                + " since_last=" + (sinceLastSec >= 0
                    ? sinceLastSec.ToString("0.0", CultureInfo.InvariantCulture) + "s" : "none")
                + " fresh=" + (fresh ? "yes" : "no")
                + (Disagrees(count, arrived) ? " disagree" : " agree");
        }

        internal static string InviteDetail(bool sent, string who)
        {
            return sent ? "sent " + (who ?? "") : "refused: " + (who ?? "");
        }

        // One journal line per taken haggle: who, what he offered, what the
        // asking price was, and the reason the rule gave for taking him.
        internal static string HaggleDetail(string who, int offeredDiv, int askDiv, string why)
        {
            return "haggle " + (who ?? "")
                + " at " + offeredDiv.ToString(CultureInfo.InvariantCulture)
                + " div (asking " + askDiv.ToString(CultureInfo.InvariantCulture) + ") - "
                + (string.IsNullOrEmpty(why) ? "no reason given" : why);
        }

        private static bool QueueHolds(InviteEngine e, string name)
        {
            if (e == null || string.IsNullOrEmpty(name)) return false;
            for (int i = 0; i < e.Queue.Count; i++)
                if (string.Equals(e.Queue[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // What the program did with this whisper, in the owner's words. Only the
        // actions carrying this sender's own name count: a drained invite for
        // somebody else rode along in the same batch and is not this decision.
        internal static string DescribeActions(ChatLine line, List<InviteAction> acts,
                                               int sent, int slots, bool queued)
        {
            List<string> parts = new List<string>();
            bool mine = false, stop = false;

            for (int i = 0; acts != null && i < acts.Count; i++)
            {
                InviteAction a = acts[i];
                if (a.Kind == ActionKind.StopCycle) { stop = true; continue; }
                // A Note carries its own journal line and nothing this summary names. Counting
                // it would make the line "mine" with no part to show, and a lost roll would
                // print an EMPTY decision instead of "ignore".
                if (a.Kind == ActionKind.Note) continue;
                if (!string.Equals(a.Name, line.Name, StringComparison.OrdinalIgnoreCase)) continue;

                mine = true;
                if (a.Kind == ActionKind.Invite)
                    parts.Add("invite " + sent + "/" + slots
                        + (a.PriceDiv > 0
                            ? " at " + a.PriceDiv.ToString(CultureInfo.InvariantCulture) + "d"
                            : ""));
                else if (a.Kind == ActionKind.Say)
                    parts.Add(Classifier.IsCyrillic(line.Text) ? "answer ru" : "answer en");
                else if (a.Kind == ActionKind.NeedsAnswer)
                    parts.Add("needs answer");
            }

            if (!mine) parts.Add(queued ? "queued" : "ignore");
            if (stop) parts.Add("stop - party full");
            return string.Join(", ", parts.ToArray());
        }

        private void LogDecision(ChatLine line, List<InviteAction> acts,
                                 int sent, int slots, bool queued, Reading read)
        {
            if (read == null) read = new Reading();
            DateTime when = DateTime.Now;      // wall clock: he reads it against his own
            // The context marker is in the action column on purpose: it is
            // the one place he reads per decision, and the columns either
            // side are pinned by their own tests.
            string what = DescribeActions(line, acts, sent, slots, queued);
            // The overlay's copy: the action before the marker goes on, the context as a number.
            feed.Decide(line.FeedId, read.Verdict.Label, read.Verdict.Topic, read.Gateway, read.Failed, what, read.Context);
            if (read.Context > 0) what += " [+" + read.Context + " ctx]";

            string rendered = decisions.Add(when, read.TookSec, read.Gateway, read.Failed,
                DecisionLog.LabelText(read.Verdict.Label, read.Verdict.Topic),
                line.Name, line.Text, what);

            // A folder that cannot be written is not a reason to stop inviting.
            DecisionLog.Append(DecisionLogDir, when, rendered);

            J(Journal.Decide, DecideDetail(
                DecisionLog.LabelText(read.Verdict.Label, read.Verdict.Topic),
                read.Gateway ? "gw" : "wl", read.Failed, read.TookSec, what));
        }

        // The note an AUTOMATIC invite writes on its feed row, in exactly the words his own click
        // writes there - InviteEngine.HandText is the one vocabulary, so the two can never drift
        // apart - with the haggler's real number after them when he was not charged the asking price.
        // Reads "позван 3/5", and "позван 3/5 за 3д" for a haggler.
        internal static string InviteNote(int sent, int slots, int priceDiv)
        {
            string note = InviteEngine.HandText(InviteEngine.HandOutcome.Invited, sent, slots);
            if (priceDiv > 0)
                note += " за " + priceDiv.ToString(CultureInfo.InvariantCulture) + "д";
            return note;
        }

        // The same, with the round's own counters read off the engine. Called from
        // ApplyInviteAction, which its callers run OUTSIDE engineLock on purpose.
        private string AutoInviteNote(int priceDiv)
        {
            int sent, slots;
            lock (engineLock)
            {
                sent = engine == null ? 0 : engine.InvitesSent;
                slots = engine == null ? Settings.DefaultSlots : engine.Config.Slots;
            }
            return InviteNote(sent, slots, priceDiv);
        }

        // The engine's actions, turned into app behaviour. Invite and Say are
        // chat lines; NeedsAnswer is the owner's problem and only the Invites
        // tab shows it (Task 6); StopCycle stops the spam macro.
        private void ApplyInviteAction(InviteAction a)
        {
            switch (a.Kind)
            {
                // A decision that ended in the program doing nothing. It reaches the journal
                // and nowhere else: there is no invite, no row and no typed line to carry it,
                // which is exactly why it was invisible before.
                case ActionKind.Note:
                    J(Journal.Invite, a.Text);
                    break;

                case ActionKind.Invite:
                    J(Journal.Invite, InviteDetail(true, a.Name));
                    // Why somebody was taken at three when he asks four, in the decider's own
                    // words, beside the name and the number he was promised (design section 6).
                    if (a.PriceDiv > 0)
                        J(Journal.Invite, HaggleDetail(a.Name, a.PriceDiv, PayPrice(), a.Why));
                    // The overlay's player list is fed from the round itself: a row per invite, at
                    // the price being asked - or at the price he was actually promised - before
                    // anything is typed.
                    PayInvited(a.Name, DateTime.UtcNow, a.PriceDiv);
                    // The row note his own [+] writes, written by the PROGRAM too. Until this, an
                    // automatic invite journalled, paid and posted the line and left the feed row
                    // bare, so two whispers looked identical while one was already handled - the gap
                    // he found. The id travels ON THE ACTION, so a player who wrote twice gets the
                    // note on the message that actually caused the invite.
                    NoteOnRow(a.FeedId, AutoInviteNote(a.PriceDiv));
                    // The deal is done, so the man leaves the top of the overlay. THE ONE SEAM.
                    MarkAnswered(a.Name, "позван");
                    PostChatLine(a.Text);
                    break;
                case ActionKind.Say:
                    J(Journal.Say, a.Name + ": " + a.Text);
                    PostChatLine("@" + a.Name + " " + a.Text);
                    // The program answered him itself, so there is nothing left for him to answer.
                    MarkAnswered(a.Name, "ответ скриптом");
                    break;
                case ActionKind.NeedsAnswer:
                    AskOnPhone(a);
                    break;
                case ActionKind.ResumeCycle:
                    PostResume(a.Text);
                    break;
                case ActionKind.PartyFilled:
                    J(Journal.Party, PartyFilledDetail(a.Text));
                    AnnouncePartyFull(a.Text);
                    // The briefing for the newcomers (backlog item 1). Beside the push and not inside
                    // it: AnnouncePartyFull returns early when Telegram is off, and the paste has
                    // nothing to do with his phone.
                    //
                    // ARMED, not said: his own order is "остановка спама и паста через x времени
                    // после набора пати". The engine hands the stop over first (InviteEngine
                    // StopFull puts StopCycle in front of this action), and the briefing goes out
                    // on a later watcher pass, once the owner's delay has run out.
                    ArmPartyFullPaste(DateTime.UtcNow);
                    break;
                case ActionKind.StopCycle:
                    J(Journal.Cycle, "stop asked: " + a.Text);
                    // One call, one critical section: while a job is desired the
                    // stop waits behind that job's own lines (the fifth /invite
                    // goes first); with nothing desired it is the visible stop at
                    // once. The old check-then-act from two threads is gone
                    // (design v5, 5.3; C#12).
                    Sender.EngineStop(a.Text);
                    break;
            }
        }

        private void PollPanel(DateTime now)
        {
            if (!PanelReady()) return;
            if ((now - lastGrab).TotalMilliseconds < ScreenEveryMs) return;
            if (!RoundLive()) return;

            // The capture takes whatever is on screen. With the game behind
            // another window the panel is simply not in the picture, and
            // reading that frame would say the party emptied.
            if (!ScreenGrab.LooksLike(ScreenGrab.ForegroundTitle(), WindowTitleWanted())) return;
            lastGrab = now;

            int w, h;
            string error;
            byte[] grey = ScreenGrab.GreyStrip(0, 0, ScreenBandW, ScreenBandH,
                out w, out h, out error);
            if (grey == null)
            {
                // Said once per stretch of failures, like the journal line
                // under it: the poll comes round every two seconds and
                // SayScreen pins the note for twelve, so saying it on every
                // failed frame would renew the pin for as long as the capture
                // fails and bury "Waiting for...", the typed line and
                // "Stopped" (docs/REDESIGN.md 5.2).
                if (!screenQuiet) SayScreen("экран не читается: " + error);
                if (!screenQuiet) J(Journal.Screen, "capture failed: " + error);
                screenQuiet = true;
                return;
            }

            bool readable;
            PanelShape shape = PanelNow();
            int count = PartyPanel.Count(grey, w, h, shape, PanelRows, out readable);
            if (!readable)
            {
                // Said once per stretch of bad frames, not every two seconds.
                if (!screenQuiet)
                    J(Journal.Screen, "unreadable frame, the last count is kept (row="
                        + shape.Y0 + " pitch=" + shape.Pitch + ")");
                screenQuiet = true;
                // A black capture (exclusive fullscreen) or a window covering
                // the panel. Keep the last count rather than believe a wrong
                // one - saying "nobody is in the party" here would restart a
                // round that is running fine.
                return;
            }

            screenQuiet = false;
            double sinceLast = lastReadAt == DateTime.MinValue
                ? -1.0 : (now - lastReadAt).TotalSeconds;
            lastReadAt = now;

            // The engine hears every readable frame, changed or not: that is
            // what keeps the screen the party's witness while nobody joins or
            // leaves. An unchanged reading asks it for nothing, so only the
            // freshness moves. The journal and the kept picture are still for
            // a CHANGED count - a line every two seconds would bury the rest.
            bool same = count == screenSeen;
            screenSeen = count;
            // The player list anchors its rows in the GAME'S party order, so the panel's own names
            // are read when the count has changed - and when a join or a leave has dropped the last
            // reading (PaySeen). The count alone is not enough: one man leaves and another walks in
            // between two of these polls, the count is identical, and without this the leaver's row
            // would stay anchored beside the newcomer's portrait. Once per change is a blink he will
            // not see; every two seconds would be a window that flickers, and PayOrderStale goes
            // false again on the very next reading, so this cannot become that.
            if (overlayOn && (!same || PayOrderStale())) PayReadOrder(now);
            // K#9: a handover he cancelled may only arm again after a fill this program WATCHED. This is the
            // reading that says the party is short again - without it a Start over a party that is still
            // full would re-arm and hand over at once, which is not what cancelling meant.
            if (!handoverRearmOk && count < inviteSlots) handoverRearmOk = true;

            List<InviteAction> acts;
            int arrived;
            bool fresh;
            lock (engineLock)
            {
                if (engine == null) return;
                acts = engine.SeeParty(count, now, runOn);
                arrived = engine.Arrived;
                fresh = engine.ScreenFresh(now);
            }

            // Every change of the count, with what it was compared with and
            // whether the engine took it as the party's witness. When it
            // disagrees with the arrivals the strip itself is kept: a number
            // cannot say which of the two was wrong, the picture can.
            if (!same)
            {
                J(Journal.Screen, ScreenDetail(shape.Y0, shape.Pitch, count, arrived, sinceLast, fresh));
                if (Disagrees(count, arrived))
                    KeepShot("screen " + count + " vs arrived " + arrived, grey, w, h);
            }

            if (acts.Count > 0)
                LogGameSaid("screen", count + " in the party");
            for (int i = 0; i < acts.Count; i++) ApplyInviteAction(acts[i]);
            if (acts.Count > 0) PostInviteRefresh();
        }

        private void PollInvites(DateTime now)
        {
            if (PollInvitesByReading(now)) return;

            if (!InviteBack.MayRun(inviteBackOn, RoundLive(), PartyIsFull(), StillTheGame(),
                                   NoticeStencil().W > 0, now, lastInviteTry,
                                   InviteBack.InviteBackEverySeconds)) return;

            // Stamped here, before any work: a sequence that fails, or throws,
            // still waits out the interval before it is tried again.
            lastInviteTry = now;

            // Is an invite actually pending? Only the right-hand band is read,
            // and only this one stencil, which is cheap enough to do on every
            // pass that gets this far.
            int bx, by, bw, bh;
            if (!NoticeBand(out bx, out by, out bw, out bh)) return;

            int gw, gh;
            string grabError;
            byte[] band = ScreenGrab.GreyStrip(bx, by, bw, bh, out gw, out gh, out grabError);
            if (band == null) return;

            Stencil notice = NoticeStencil();
            int nx, ny, ns;
            if (!Stencil.Find(band, gw, gh, notice, 0, 0, gw - 1, gh - 1, out nx, out ny, out ns))
                return;      // nobody is inviting us; the common case, and silent

            InviteBackSequence(now);
        }
    }
}
