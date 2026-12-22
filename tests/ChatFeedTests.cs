using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Threading;

namespace PoeChatMacro
{
    // The overlay's chat feed, without a window: the line that never changes,
    // the ring that forgets the oldest, the one step a whisper can take
    // (Pending to Decided or Dropped), and how a change reaches a listener
    // that lives on another thread.
    internal static class ChatFeedTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 12, 22, 14, 37, 12, 345);

        // Only a failure ever waits this long: a held lock or a real deadlock
        // ends as a FAIL line instead of a run that never finishes.
        private const int ProbeMs = 5000;
        private const int WorkerMs = 60000;

        public static void RunAll()
        {
            Run("ChatFeed: ids", IdsNeverComeBack);
            Run("ChatFeed: a line never changes", ALineNeverChanges);
            Run("ChatFeed: the ring", TheRing);
            Run("ChatFeed: the whole text", TheWholeText);
            Run("ChatFeed: who waits for a verdict", WhoWaitsForAVerdict);
            Run("ChatFeed: one verdict per whisper", OneVerdictPerWhisper);
            Run("ChatFeed: events through a post", EventsThroughAPost);
            Run("ChatFeed: events without a post", EventsWithoutAPost);
            Run("ChatFeed: a listener that throws", AListenerThatThrows);
            Run("ChatFeed: a post that throws", APostThatThrows);
            Run("ChatFeed: many threads add", ManyThreadsAdd);
            Run("ChatFeed: many threads decide", ManyThreadsDecide);
            Run("ChatFeed: added comes before updated", AddedComesBeforeUpdated);
            Run("ChatFeed: no event under the lock", NoEventUnderTheLock);
        }

        // A test that throws is a failed test, not a dead run: nothing above
        // this catches, and the line that says how the suites went would
        // never print.
        private static void Run(string suite, Action test)
        {
            TestKit.Suite(suite);
            try { test(); }
            catch (Exception ex)
            {
                TestKit.Check(false, "the test ran to its end", Why(ex));
            }
        }

        // On one line, whatever the exception says: a FAIL that wraps loses
        // its second half to anything that reads the output a line at a time.
        private static string Why(Exception ex)
        {
            return ex.GetType().Name + ": " + ex.Message.Replace("\r", " ").Replace("\n", " ");
        }

        // What it got only when it failed: the name of a passing check stays
        // the same from run to run.
        private static void Holds(bool ok, string what, string got)
        {
            TestKit.Check(ok, what, ok ? "" : "got " + (got ?? "null").Replace("\r", " ").Replace("\n", " "));
        }

        // ---------------------------------------------------------- fixtures

        private static FeedLine Whisper(ChatFeed feed, string name, string text)
        {
            return feed.Add(T0, FeedChannel.WhisperIn, name, "", text, true);
        }

        private static FeedLine Trade(ChatFeed feed, string text)
        {
            return feed.Add(T0, FeedChannel.Trade, "Seller_One", "", text, false);
        }

        private static bool Buy(ChatFeed feed, long id)
        {
            return feed.Decide(id, ChatLabel.Buy, "", true, false, "invite 1/5", 0);
        }

        private static string IdsOf(FeedLine[] lines)
        {
            if (lines == null) return "null";
            var parts = new List<string>();
            foreach (FeedLine l in lines)
                parts.Add(l == null ? "null" : l.Id.ToString(CultureInfo.InvariantCulture));
            return string.Join("|", parts.ToArray());
        }

        // How many lines are not where a gapless run starting at `first` puts them.
        private static int OutOfOrder(FeedLine[] lines, long first)
        {
            int wrong = 0;
            for (int i = 0; i < lines.Length; i++)
                if (lines[i] == null || lines[i].Id != first + i) wrong++;
            return wrong;
        }

        // What a form's BeginInvoke looks like from here: the action waits
        // until the "UI thread" gets round to it.
        private sealed class Pump
        {
            public readonly Queue<Action> Waiting = new Queue<Action>();
            public int Posts;
            public int PostedOn = -1;

            public void Post(Action a)
            {
                Posts++;
                PostedOn = Thread.CurrentThread.ManagedThreadId;
                Waiting.Enqueue(a);
            }

            public void Drain()
            {
                while (Waiting.Count > 0) Waiting.Dequeue()();
            }
        }

        private sealed class Seen
        {
            public readonly List<FeedLine> Lines = new List<FeedLine>();
            public readonly List<bool> Added = new List<bool>();

            public void On(FeedLine line, bool added)
            {
                Lines.Add(line);
                Added.Add(added);
            }
        }

        // Start together, finish together, no sleeping. A thread that throws
        // says so here instead of taking the whole run down with it.
        private static string Together(int threads, Action<int> body)
        {
            object gate = new object();
            string error = "";
            ManualResetEvent go = new ManualResetEvent(false);
            var all = new List<Thread>();
            for (int t = 0; t < threads; t++)
            {
                int n = t;
                Thread th = new Thread(delegate ()
                {
                    try
                    {
                        go.WaitOne();
                        body(n);
                    }
                    catch (Exception ex)
                    {
                        lock (gate)
                        {
                            if (error.Length == 0) error = Why(ex);
                        }
                    }
                });
                th.IsBackground = true;
                all.Add(th);
                th.Start();
            }
            go.Set();
            foreach (Thread th in all)
                if (!th.Join(WorkerMs)) return "a thread never came back";
            lock (gate) { return error; }
        }

        // True when another thread can get into the feed and out again right
        // now. Under a held lock it cannot, and the Join gives up instead of
        // hanging the run. A feed that throws at it did not let it through
        // either - and an exception loose on this thread would end the run.
        private static bool OthersCanEnter(ChatFeed feed)
        {
            bool through = false;
            Thread other = new Thread(delegate ()
            {
                try
                {
                    int n = feed.Count;
                    feed.Snapshot();
                    feed.Find(n);
                    through = true;
                }
                catch (Exception) { }
            });
            other.IsBackground = true;
            other.Start();
            return other.Join(ProbeMs) && through;
        }

        // ---------------------------------------------------------- the line

        private static void IdsNeverComeBack()
        {
            ChatFeed feed = new ChatFeed(8, null);
            FeedLine a = Trade(feed, "wts");
            FeedLine b = Whisper(feed, "Buyer_One", "hi");
            FeedLine c = feed.Add(T0, FeedChannel.System, "", "", "connected", false);
            TestKit.Eq(a.Id, 1L, "the first line is number one");
            TestKit.Eq(b.Id, 2L, "the second is two");
            TestKit.Eq(c.Id, 3L, "the third is three");

            feed.Clear();
            TestKit.Eq(feed.Count, 0, "Clear empties the feed");
            TestKit.Eq(feed.Snapshot().Length, 0, "and its snapshot");
            TestKit.Ok(feed.Find(1) == null && feed.Find(2) == null && feed.Find(3) == null,
                "a cleared line cannot be found");
            TestKit.Ok(!Buy(feed, b.Id), "a verdict for a cleared whisper lands nowhere");

            FeedLine d = Trade(feed, "wtb");
            TestKit.Eq(d.Id, 4L, "ids go on after Clear: an old id never names a new line");
            TestKit.Eq(IdsOf(feed.Snapshot()), "4", "and the feed holds only the new line");
        }

        private static void Readonly(string name, Type type)
        {
            FieldInfo f = typeof(FeedLine).GetField(name, BindingFlags.Instance | BindingFlags.Public);
            TestKit.Ok(f != null && f.FieldType == type && f.IsInitOnly,
                "FeedLine." + name + " is a public readonly " + type.Name);
        }

        private static void ALineNeverChanges()
        {
            ChatFeed feed = new ChatFeed(8, null);
            FeedLine was = feed.Add(T0, FeedChannel.WhisperIn, "Buyer_One", "GUILD", "want to buy", true);
            TestKit.Eq(was.State, FeedVerdict.Pending, "a whisper that awaits its verdict starts Pending");
            TestKit.Ok(object.ReferenceEquals(feed.Find(was.Id), was), "Find hands back the very line Add made");

            bool landed = feed.Decide(was.Id, ChatLabel.Question, "level", true, false, "answer ru", 2);
            TestKit.Ok(landed, "the verdict lands");

            TestKit.Eq(was.State, FeedVerdict.Pending, "the line Add returned is still Pending");
            TestKit.Eq(was.Action, "", "and still says nothing was done");
            TestKit.Eq(was.Topic, "", "about no topic");
            TestKit.Eq(was.Context, 0, "on no context");

            FeedLine now = feed.Find(was.Id);
            TestKit.Ok(now != null && !object.ReferenceEquals(now, was), "Find now hands back another object");
            TestKit.Eq(now.State, FeedVerdict.Decided, "which is Decided");
            TestKit.Eq(now.Id, was.Id, "with the same id");
            TestKit.Eq(now.Time, T0, "the same time");
            TestKit.Eq(now.Channel, FeedChannel.WhisperIn, "the same channel");
            TestKit.Eq(now.Name, "Buyer_One", "the same name");
            TestKit.Eq(now.Tag, "GUILD", "the same tag");
            TestKit.Eq(now.Text, "want to buy", "the same text");
            TestKit.Eq(now.Label, ChatLabel.Question, "and the verdict's label");
            TestKit.Eq(now.Topic, "level", "topic");
            TestKit.Eq(now.Gateway, true, "source");
            TestKit.Eq(now.Failed, false, "failure flag");
            TestKit.Eq(now.Action, "answer ru", "action");
            TestKit.Eq(now.Context, 2, "and context");

            // The shape other code is written against, and the promise itself:
            // there is nothing on a line that can be assigned after it is made.
            Readonly("Id", typeof(long));
            Readonly("Time", typeof(DateTime));
            Readonly("Channel", typeof(FeedChannel));
            Readonly("Name", typeof(string));
            Readonly("Tag", typeof(string));
            Readonly("Text", typeof(string));
            Readonly("State", typeof(FeedVerdict));
            Readonly("Label", typeof(ChatLabel));
            Readonly("Topic", typeof(string));
            Readonly("Gateway", typeof(bool));
            Readonly("Failed", typeof(bool));
            Readonly("Action", typeof(string));
            Readonly("Context", typeof(int));

            int writable = 0;
            BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (FieldInfo f in typeof(FeedLine).GetFields(any))
                if (!f.IsInitOnly) writable++;
            foreach (PropertyInfo p in typeof(FeedLine).GetProperties(any))
                if (p.CanWrite) writable++;
            TestKit.Eq(writable, 0, "nothing on a line can be written after it is made");

            TestKit.Eq(string.Join("|", Enum.GetNames(typeof(FeedVerdict))), "None|Pending|Decided|Dropped",
                "the four states, None first");
        }

        // ---------------------------------------------------------- the ring

        private static bool Refuses(int capacity)
        {
            try { new ChatFeed(capacity, null); }
            catch (ArgumentOutOfRangeException) { return true; }
            catch (Exception) { return false; }
            return false;
        }

        private static void TheRing()
        {
            const int cap = 5;
            ChatFeed feed = new ChatFeed(cap, null);
            TestKit.Eq(feed.Capacity, cap, "Capacity is what the constructor was given");
            TestKit.Eq(feed.Count, 0, "a new feed is empty");
            TestKit.Eq(feed.Snapshot().Length, 0, "and its snapshot is an empty array, not null");

            for (int i = 0; i < cap + 3; i++)
                feed.Add(T0.AddSeconds(i), FeedChannel.WhisperIn, "Buyer_One", "", "line " + i, true);

            TestKit.Eq(feed.Count, cap, "capacity + 3 lines leave exactly capacity");
            FeedLine[] snap = feed.Snapshot();
            TestKit.Eq(IdsOf(snap), "4|5|6|7|8", "the three oldest went; the rest are oldest first");
            TestKit.Ok(feed.Find(1) == null && feed.Find(2) == null && feed.Find(3) == null,
                "a pushed-out line cannot be found");
            TestKit.Ok(!Buy(feed, 3), "a verdict for a pushed-out whisper lands nowhere");
            TestKit.Ok(!feed.Drop(2, "ignored"), "nor does a drop");
            TestKit.Eq(IdsOf(feed.Snapshot()), "4|5|6|7|8", "and neither disturbs what is there");

            snap[0] = null;
            snap[cap - 1] = snap[1];
            TestKit.Eq(IdsOf(feed.Snapshot()), "4|5|6|7|8", "scribbling on a snapshot does not reach the feed");

            TestKit.Ok(Buy(feed, 6), "a verdict lands on a line in a ring that has gone round");
            FeedLine[] after = feed.Snapshot();
            TestKit.Eq(IdsOf(after), "4|5|6|7|8", "the line keeps its place");
            TestKit.Eq(after[2].State, FeedVerdict.Decided, "the copy in that place is the decided one");
            TestKit.Eq(after[1].State, FeedVerdict.Pending, "the older neighbour is untouched");
            TestKit.Eq(after[3].State, FeedVerdict.Pending, "and so is the newer");

            for (int i = 0; i < cap * 3 + 2; i++) Trade(feed, "wts");
            TestKit.Eq(IdsOf(feed.Snapshot()), "21|22|23|24|25", "three more times round: still the newest five, in order");
            TestKit.Ok(feed.Find(6) == null, "and the decided line went the way of the rest");

            ChatFeed one = new ChatFeed(1, null);
            Trade(one, "first");
            FeedLine last = Trade(one, "second");
            TestKit.Eq(one.Count, 1, "a ring of one holds one");
            TestKit.Ok(one.Find(1) == null && object.ReferenceEquals(one.Find(2), last), "the newest");

            TestKit.Ok(Refuses(0), "a capacity of zero is refused");
            TestKit.Ok(Refuses(-1), "and so is a negative one");
            TestKit.Eq(ChatFeed.DefaultCapacity, 500, "the default holds five hundred lines");
        }

        private static void TheWholeText()
        {
            ChatFeed feed = new ChatFeed(8, null);
            string long300 = new string('x', 299) + "!";
            FeedLine line = Trade(feed, long300);
            TestKit.Eq(line.Text.Length, 300, "three hundred characters stay three hundred");
            TestKit.Ok(line.Text == long300, "and are the same characters");

            FeedLine w = Whisper(feed, "Buyer_One", long300);
            Buy(feed, w.Id);
            TestKit.Ok(feed.Find(w.Id).Text == long300, "the decided copy carries the whole text too");

            string odd = "  two  spaces\tand a tab  ";
            TestKit.Eq(feed.Add(T0, FeedChannel.Local, "Buyer_Two", "", odd, false).Text, odd,
                "the text is kept as it came, not tidied");

            FeedLine bare = feed.Add(T0, FeedChannel.System, null, null, null, false);
            TestKit.Eq(bare.Name, "", "a null name is an empty one");
            TestKit.Eq(bare.Tag, "", "a null tag is an empty one");
            TestKit.Eq(bare.Text, "", "a null text is an empty one");
            TestKit.Eq(bare.Topic, "", "a fresh line has an empty topic");
            TestKit.Eq(bare.Action, "", "and an empty action");
        }

        // ---------------------------------------------------------- the verdict

        private static void WhoWaitsForAVerdict()
        {
            ChatFeed feed = new ChatFeed(16, null);
            FeedLine waiting = feed.Add(T0, FeedChannel.WhisperIn, "Buyer_One", "", "hi", true);
            TestKit.Eq(waiting.State, FeedVerdict.Pending, "a whisper to me that awaits a verdict is Pending");
            TestKit.Eq(feed.Add(T0, FeedChannel.WhisperIn, "Buyer_One", "", "hi", false).State, FeedVerdict.None,
                "a whisper to me that nobody will judge stays at None");

            FeedChannel[] others =
            {
                FeedChannel.WhisperOut, FeedChannel.Trade, FeedChannel.Global, FeedChannel.Party,
                FeedChannel.Guild, FeedChannel.Local, FeedChannel.System
            };
            FeedLine trade = null;
            foreach (FeedChannel ch in others)
            {
                FeedLine l = feed.Add(T0, ch, "Seller_One", "", "x", true);
                TestKit.Eq(l.State, FeedVerdict.None, "awaitVerdict means nothing on " + ch);
                TestKit.Eq(l.Channel, ch, "the channel is kept: " + ch);
                if (ch == FeedChannel.Trade) trade = l;
            }

            // Label only means something once State is Decided, but a reader
            // that forgets to look must not find a buyer in every line.
            TestKit.Ok(waiting.Label != ChatLabel.Buy, "a whisper nobody has judged yet does not read as a BUY");
            TestKit.Ok(trade != null && trade.Label != ChatLabel.Buy, "nor does a trade line");

            int before = feed.Count;
            FeedLine nowhere = feed.Add(T0, FeedChannel.None, "Buyer_One", "", "hi", true);
            TestKit.Ok(nowhere == null, "a line on no channel is not kept: Add returns null");
            TestKit.Eq(feed.Count, before, "and Count does not move");
        }

        private static void OneVerdictPerWhisper()
        {
            ChatFeed feed = new ChatFeed(16, null);

            FeedLine w = Whisper(feed, "Buyer_One", "+");
            TestKit.Ok(feed.Decide(w.Id, ChatLabel.Buy, null, false, true, null, 0), "the first verdict lands");
            FeedLine d = feed.Find(w.Id);
            TestKit.Eq(d.Topic, "", "a null topic is an empty one");
            TestKit.Eq(d.Action, "", "a null action is an empty one");
            TestKit.Eq(d.Failed, true, "the gateway was asked and fell over");
            TestKit.Eq(d.Gateway, false, "so the word list decided");
            TestKit.Ok(!feed.Decide(w.Id, ChatLabel.Junk, "", true, false, "ignore", 0), "a second verdict is refused");
            TestKit.Ok(!feed.Drop(w.Id, "too late"), "and a decided whisper cannot be dropped");
            TestKit.Ok(object.ReferenceEquals(feed.Find(w.Id), d), "the first verdict stays as it was");

            FeedLine t = feed.Add(T0, FeedChannel.Trade, "Seller_One", "", "wts", true);
            TestKit.Ok(!Buy(feed, t.Id), "a trade line takes no verdict");
            TestKit.Ok(!feed.Drop(t.Id, "ignored"), "and cannot be dropped");
            TestKit.Ok(object.ReferenceEquals(feed.Find(t.Id), t), "it is left as it was");

            FeedLine quiet = feed.Add(T0, FeedChannel.WhisperIn, "Buyer_Two", "", "hi", false);
            TestKit.Ok(!Buy(feed, quiet.Id), "a whisper that was never waiting takes no verdict");

            FeedLine p = feed.Add(T0.AddSeconds(1), FeedChannel.WhisperIn, "Buyer_Three", "TAG", "hello", true);
            TestKit.Ok(feed.Drop(p.Id, "ignored nick"), "a pending whisper can be dropped");
            FeedLine gone = feed.Find(p.Id);
            TestKit.Eq(gone.State, FeedVerdict.Dropped, "it is Dropped");
            TestKit.Eq(gone.Action, "ignored nick", "and Action says why");
            TestKit.Ok(gone.Id == p.Id && gone.Time == p.Time && gone.Channel == FeedChannel.WhisperIn
                && gone.Name == "Buyer_Three" && gone.Tag == "TAG" && gone.Text == "hello",
                "the dropped copy is the same line otherwise");
            TestKit.Ok(gone.Label != ChatLabel.Buy, "a dropped whisper does not read as a BUY");
            TestKit.Eq(p.State, FeedVerdict.Pending, "the line Add returned is still Pending");
            TestKit.Ok(!feed.Drop(p.Id, "again"), "a second drop is refused");
            TestKit.Ok(!Buy(feed, p.Id), "and a dropped whisper takes no verdict");

            FeedLine q = Whisper(feed, "Buyer_Four", "?");
            feed.Drop(q.Id, null);
            TestKit.Eq(feed.Find(q.Id).Action, "", "a null reason is an empty one");

            // 0 is what the watcher holds when no feed line was made.
            TestKit.Ok(!Buy(feed, 0) && !feed.Drop(0, "x") && feed.Find(0) == null, "id 0 names no line");
            TestKit.Ok(!Buy(feed, -1) && !feed.Drop(-1, "x") && feed.Find(-1) == null, "nor does a negative id");
            TestKit.Ok(!Buy(feed, 9999) && !feed.Drop(9999, "x") && feed.Find(9999) == null,
                "nor one that was never handed out");
        }

        // ---------------------------------------------------------- the event

        private static void EventsThroughAPost()
        {
            Pump pump = new Pump();
            ChatFeed feed = new ChatFeed(16, pump.Post);

            Trade(feed, "wts");
            TestKit.Eq(pump.Posts, 0, "with nobody listening, post is not called at all");

            Seen seen = new Seen();
            feed.Changed += seen.On;

            FeedLine w = Whisper(feed, "Buyer_One", "+");
            TestKit.Eq(pump.Posts, 1, "one new line, one post");
            TestKit.Eq(pump.PostedOn, Thread.CurrentThread.ManagedThreadId, "made on the thread that added the line");
            TestKit.Eq(seen.Lines.Count, 0, "the listener is not called until the queue is pumped");

            pump.PostedOn = -1;
            Buy(feed, w.Id);
            TestKit.Eq(pump.Posts, 2, "the verdict is a second post");
            TestKit.Eq(pump.PostedOn, Thread.CurrentThread.ManagedThreadId, "made on the thread that judged it");
            TestKit.Eq(seen.Lines.Count, 0, "and still nothing reaches the listener directly");

            pump.Drain();
            TestKit.Eq(seen.Lines.Count, 2, "pumping delivers both");
            TestKit.Eq(seen.Added[0], true, "first: a new line");
            TestKit.Ok(object.ReferenceEquals(seen.Lines[0], w), "the one Add returned");
            TestKit.Eq(seen.Added[1], false, "then: a new copy of a line already shown");
            TestKit.Ok(object.ReferenceEquals(seen.Lines[1], feed.Find(w.Id)), "the one now in the feed");
            TestKit.Eq(seen.Lines[1].State, FeedVerdict.Decided, "which is Decided");
            TestKit.Eq(seen.Lines[1].Id, w.Id, "and has the id of the line it replaces");

            int posts = pump.Posts;
            Buy(feed, w.Id);
            Buy(feed, 9999);
            feed.Drop(w.Id, "too late");
            feed.Add(T0, FeedChannel.None, "Buyer_One", "", "hi", true);
            TestKit.Eq(pump.Posts, posts, "a refused verdict, a refused drop and a line on no channel post nothing");

            FeedLine p = Whisper(feed, "Buyer_Two", "hi");
            feed.Drop(p.Id, "ignored nick");
            pump.Drain();
            TestKit.Eq(seen.Lines.Count, 4, "a drop is announced too");
            TestKit.Eq(seen.Added[3], false, "as a new copy");
            TestKit.Eq(seen.Lines[3].State, FeedVerdict.Dropped, "which is Dropped");

            // There is no "emptied" to say with (line, added): whoever clears
            // the feed clears its own view.
            posts = pump.Posts;
            feed.Clear();
            TestKit.Eq(pump.Posts, posts, "Clear posts nothing");

            feed.Changed -= seen.On;
            Trade(feed, "wtb");
            TestKit.Eq(pump.Posts, posts, "after the last listener leaves, post is not called again");
        }

        private static void EventsWithoutAPost()
        {
            ChatFeed feed = new ChatFeed(16, null);
            Seen seen = new Seen();
            int heardOn = -1;
            feed.Changed += seen.On;
            feed.Changed += delegate (FeedLine l, bool added) { heardOn = Thread.CurrentThread.ManagedThreadId; };

            FeedLine w = Whisper(feed, "Buyer_One", "+");
            TestKit.Eq(seen.Lines.Count, 1, "without a post the listener is called before Add returns");
            TestKit.Eq(heardOn, Thread.CurrentThread.ManagedThreadId, "on the thread that added the line");
            TestKit.Eq(seen.Added[0], true, "as a new line");
            TestKit.Ok(object.ReferenceEquals(seen.Lines[0], w), "the one Add returned");

            feed.Drop(w.Id, "ignored nick");
            TestKit.Eq(seen.Lines.Count, 2, "and before Drop returns");
            TestKit.Eq(seen.Added[1], false, "as a new copy");
            TestKit.Eq(seen.Lines[1].State, FeedVerdict.Dropped, "which is Dropped");
        }

        private static void AListenerThatThrows()
        {
            ChatFeed feed = new ChatFeed(16, null);
            TestKit.Eq(feed.LastFault, "", "no fault to begin with");

            int calls = 0;
            Seen healthy = new Seen();
            Action<FeedLine, bool> broken = delegate (FeedLine l, bool added)
            {
                calls++;
                throw new InvalidOperationException("listener broke");
            };
            feed.Changed += broken;
            feed.Changed += healthy.On;

            FeedLine line = null;
            bool threw = false;
            try { line = Trade(feed, "wts"); }
            catch (Exception) { threw = true; }
            TestKit.Ok(!threw, "a listener that throws does not throw into Add");
            TestKit.Ok(line != null && feed.Count == 1, "the line is kept all the same");
            string fault = feed.LastFault;
            Holds(fault.Contains("InvalidOperationException") && fault.Contains("listener broke"),
                "LastFault names the type and the message", fault);
            TestKit.Eq(healthy.Lines.Count, 1, "the listener after the broken one still hears it");

            threw = false;
            try { Trade(feed, "wtb"); }
            catch (Exception) { threw = true; }
            TestKit.Ok(!threw && calls == 2, "the next event still reaches the broken listener");
            TestKit.Eq(healthy.Lines.Count, 2, "and the healthy one");

            // Through a post the listener runs on the UI thread's pump: it is
            // that pump an escaped exception would kill.
            Pump pump = new Pump();
            ChatFeed posted = new ChatFeed(16, pump.Post);
            posted.Changed += broken;
            Trade(posted, "wts");
            TestKit.Eq(posted.LastFault, "", "through a post the listener has not run yet: no fault yet");
            threw = false;
            try { pump.Drain(); }
            catch (Exception) { threw = true; }
            TestKit.Ok(!threw, "the posted action swallows the listener's exception");
            TestKit.Ok(posted.LastFault.Contains("listener broke"), "and LastFault has it");
        }

        private static void APostThatThrows()
        {
            int posts = 0;
            ChatFeed feed = new ChatFeed(16, delegate (Action a)
            {
                posts++;
                throw new ObjectDisposedException("OverlayForm");
            });
            Seen seen = new Seen();
            feed.Changed += seen.On;

            FeedLine line = null;
            bool threw = false;
            try { line = Whisper(feed, "Buyer_One", "+"); }
            catch (Exception) { threw = true; }
            TestKit.Ok(!threw, "a post that throws does not throw into Add");
            TestKit.Ok(line != null, "Add still returns the line");
            TestKit.Ok(line != null && object.ReferenceEquals(feed.Find(line.Id), line), "and it is in the feed");
            string fault = feed.LastFault;
            Holds(fault.Contains("ObjectDisposedException") && fault.Contains("OverlayForm"),
                "LastFault names the post's exception and what it said", fault);
            TestKit.Eq(seen.Lines.Count, 0, "the feed does not call the listener behind a failed post's back");

            bool landed = false;
            threw = false;
            try { landed = line != null && Buy(feed, line.Id); }
            catch (Exception) { threw = true; }
            TestKit.Ok(!threw && landed, "Decide survives it too and still says the verdict landed");
            TestKit.Eq(posts, 2, "each change was offered to post once");
        }

        // ---------------------------------------------------------- threads

        private static void ManyThreadsAdd()
        {
            const int threads = 8, each = 500, total = threads * each;

            // Room for everything: nothing may be lost and no id given twice.
            ChatFeed roomy = new ChatFeed(total, null);
            int events = 0;
            roomy.Changed += delegate (FeedLine l, bool added) { if (added) Interlocked.Increment(ref events); };
            long[] ids = new long[total];
            string error = Together(threads, delegate (int n)
            {
                for (int i = 0; i < each; i++)
                    ids[n * each + i] = Whisper(roomy, "Buyer_One", "line " + i).Id;
            });
            TestKit.Eq(error, "", "eight threads adding at once: none threw");
            TestKit.Eq(roomy.Count, total, "Count is every line that was added");
            Array.Sort(ids);
            int wrong = 0;
            for (int i = 0; i < total; i++)
                if (ids[i] != i + 1) wrong++;
            TestKit.Eq(wrong, 0, "the ids handed out are 1 to " + total + ", each exactly once");
            TestKit.Eq(events, total, "every line raised its one event");
            TestKit.Eq(OutOfOrder(roomy.Snapshot(), 1), 0, "and the feed holds them in id order");

            // The same load into a small ring keeps the newest and nothing else.
            const int small = 64;
            ChatFeed tight = new ChatFeed(small, null);
            error = Together(threads, delegate (int n)
            {
                for (int i = 0; i < each; i++) Trade(tight, "line " + i);
            });
            TestKit.Eq(error, "", "the same load into a small ring: none threw");
            TestKit.Eq(tight.Count, Math.Min(total, small), "Count stops at the capacity");
            TestKit.Eq(OutOfOrder(tight.Snapshot(), total - small + 1), 0,
                "and what is left is the newest " + small + ", oldest first");
        }

        private static void ManyThreadsDecide()
        {
            const int threads = 10;     // the classifier reads up to ten whispers at once
            const int whispers = 300;

            // Every thread tries to judge every whisper: each is won once.
            ChatFeed feed = new ChatFeed(whispers, null);
            int updates = 0;
            feed.Changed += delegate (FeedLine l, bool added) { if (!added) Interlocked.Increment(ref updates); };
            long[] ids = new long[whispers];
            for (int i = 0; i < whispers; i++) ids[i] = Whisper(feed, "Buyer_One", "line " + i).Id;

            int[] won = new int[whispers];
            string error = Together(threads, delegate (int n)
            {
                for (int i = 0; i < whispers; i++)
                    if (feed.Decide(ids[i], ChatLabel.Buy, "", true, false, "thread " + n, n))
                        Interlocked.Increment(ref won[i]);
            });
            TestKit.Eq(error, "", "ten threads judging the same whispers: none threw");
            int notOnce = 0, torn = 0;
            for (int i = 0; i < whispers; i++)
            {
                if (won[i] != 1) notOnce++;
                FeedLine d = feed.Find(ids[i]);
                if (d == null || d.State != FeedVerdict.Decided || d.Action != "thread " + d.Context) torn++;
            }
            TestKit.Eq(notOnce, 0, "each whisper takes exactly one verdict");
            TestKit.Eq(updates, whispers, "and raises exactly one update");
            TestKit.Eq(torn, 0, "and ends Decided by one thread's verdict, whole");

            // Each thread adds a whisper and judges it at once, into a ring
            // too small to keep them: a verdict may find its line already gone.
            const int each = 300, cap = 32;
            ChatFeed ring = new ChatFeed(cap, null);
            int announced = 0, updated = 0, landed = 0;
            ring.Changed += delegate (FeedLine l, bool added)
            {
                if (added) Interlocked.Increment(ref announced);
                else Interlocked.Increment(ref updated);
            };
            error = Together(threads, delegate (int n)
            {
                for (int i = 0; i < each; i++)
                {
                    FeedLine l = Whisper(ring, "Buyer_One", "line " + i);
                    bool ok = i % 2 == 0 ? Buy(ring, l.Id) : ring.Drop(l.Id, "ignored");
                    if (ok) Interlocked.Increment(ref landed);
                    ring.Find(l.Id);
                    ring.Snapshot();
                }
            });
            TestKit.Eq(error, "", "ten threads adding and judging into a small ring: none threw");
            TestKit.Eq(announced, threads * each, "every line was announced");
            TestKit.Eq(updated, landed, "every verdict that landed raised one update, and no other did");
            Holds(landed > 0, "and some of them did land", landed + " of " + (threads * each));
            TestKit.Eq(OutOfOrder(ring.Snapshot(), threads * each - cap + 1), 0,
                "the ring is still the newest " + cap + ", oldest first");
        }

        // The watcher adds, a classifier thread judges. The overlay must hear
        // "new line" before "new copy of it", or it has nothing to update.
        private static void AddedComesBeforeUpdated()
        {
            const int lines = 200;
            object gate = new object();
            var posted = new Queue<Action>();
            ChatFeed feed = new ChatFeed(lines, delegate (Action a) { lock (gate) { posted.Enqueue(a); } });
            var heard = new List<KeyValuePair<long, bool>>();
            feed.Changed += delegate (FeedLine l, bool added) { heard.Add(new KeyValuePair<long, bool>(l.Id, added)); };

            int judged = 0, landed = 0, broke = 0;
            ManualResetEvent allJudged = new ManualResetEvent(false);
            for (int i = 0; i < lines; i++)
            {
                FeedLine l = Whisper(feed, "Buyer_One", "line " + i);
                ThreadPool.QueueUserWorkItem(delegate (object unused)
                {
                    try { if (Buy(feed, l.Id)) Interlocked.Increment(ref landed); }
                    catch (Exception) { Interlocked.Increment(ref broke); }
                    if (Interlocked.Increment(ref judged) == lines) allJudged.Set();
                });
            }
            TestKit.Ok(allJudged.WaitOne(WorkerMs), "every verdict came back from the pool");
            TestKit.Eq(broke, 0, "none threw");
            TestKit.Eq(landed, lines, "and every one landed");

            // The UI thread's turn: what was posted, in the order it was posted.
            Action[] inOrder;
            lock (gate) { inOrder = posted.ToArray(); }
            foreach (Action a in inOrder) a();

            var shown = new Dictionary<long, bool>();
            int adds = 0, updates = 0, early = 0;
            foreach (KeyValuePair<long, bool> e in heard)
            {
                if (e.Value)
                {
                    adds++;
                    shown[e.Key] = true;
                }
                else
                {
                    updates++;
                    if (!shown.ContainsKey(e.Key)) early++;
                }
            }
            TestKit.Eq(adds, lines, "every line was announced");
            TestKit.Eq(updates, lines, "every verdict was announced");
            TestKit.Eq(early, 0, "and no verdict was announced before its line");
        }

        // Add, decide, add, drop on a worker thread; at each change another
        // thread tries the feed. Returns "<times it was locked out> of <changes>".
        private static string LockedOut(bool throughPost)
        {
            ChatFeed feed = null;
            int changes = 0, lockedOut = 0;
            Action probe = delegate ()
            {
                changes++;
                if (!OthersCanEnter(feed)) lockedOut++;
            };
            if (throughPost) feed = new ChatFeed(16, delegate (Action a) { probe(); });
            else feed = new ChatFeed(16, null);
            feed.Changed += delegate (FeedLine l, bool added) { if (!throughPost) probe(); };

            string error = "";
            Thread worker = new Thread(delegate ()
            {
                try
                {
                    FeedLine a = Whisper(feed, "Buyer_One", "+");
                    Buy(feed, a.Id);
                    FeedLine b = Whisper(feed, "Buyer_Two", "hi");
                    feed.Drop(b.Id, "ignored");
                }
                catch (Exception ex) { error = Why(ex); }
            });
            worker.IsBackground = true;
            worker.Start();
            if (!worker.Join(WorkerMs)) return "the worker never came back";
            if (error.Length > 0) return error;
            return lockedOut + " of " + changes;
        }

        private static void NoEventUnderTheLock()
        {
            // The listener goes back into the feed on its own thread.
            ChatFeed feed = new ChatFeed(16, null);
            int seenInside = -1;
            FeedLine echo = null;
            bool busy = false;
            feed.Changed += delegate (FeedLine l, bool added)
            {
                if (busy) return;       // the Add below raises an event of its own
                busy = true;
                seenInside = feed.Snapshot().Length;
                echo = feed.Add(T0, FeedChannel.System, "", "", "seen", false);
                busy = false;
            };
            string error = "";
            Thread adder = new Thread(delegate ()
            {
                try { Trade(feed, "wts"); }
                catch (Exception ex) { error = Why(ex); }
            });
            adder.IsBackground = true;
            adder.Start();
            TestKit.Ok(adder.Join(WorkerMs), "a listener that reads and adds inside the event does not hang the adder");
            TestKit.Eq(error, "", "and nothing threw");
            TestKit.Eq(seenInside, 1, "inside the event the new line is already in the snapshot");
            TestKit.Ok(echo != null && feed.Count == 2, "and the listener's own line went in");

            // One thread may take the same lock twice, so the test above
            // cannot tell a held lock from a free one. Another thread can:
            // while a listener - or post itself - runs, it must get in and out.
            TestKit.Eq(LockedOut(false), "0 of 4", "the lock is free while a listener runs: add, decide, add, drop");
            TestKit.Eq(LockedOut(true), "0 of 4", "and while post runs");
        }
    }
}
