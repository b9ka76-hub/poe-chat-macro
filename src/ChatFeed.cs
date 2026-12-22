using System;

namespace PoeChatMacro
{
    // What became of a whisper to me. Every other line stays at None.
    internal enum FeedVerdict { None, Pending, Decided, Dropped }

    // One chat line as the overlay shows it. Nothing here can be assigned
    // after the constructor: a verdict that arrives later makes a new line in
    // the same place, so whoever still holds the old one - a paint half done,
    // a classifier thread - never sees it change under its hands.
    internal sealed class FeedLine
    {
        public readonly long Id;                // counts from 1, never given twice
        public readonly DateTime Time;
        public readonly FeedChannel Channel;
        public readonly string Name;            // never null
        public readonly string Tag;             // never null
        public readonly string Text;            // never null, never cut
        public readonly FeedVerdict State;      // None on everything but a whisper to me
        public readonly ChatLabel Label;        // means something only when State is Decided
        public readonly string Topic;           // "" unless it is a question with a topic
        public readonly bool Gateway;           // true: the model decided (gw); false: the word lists (wl)
        public readonly bool Failed;            // the gateway was asked, fell over, and the lists decided
        public readonly string Action;          // what the engine did, in the DECISIONS column's words;
                                                // "" until decided, the reason when Dropped
        public readonly int Context;            // how many earlier whispers the verdict saw

        internal FeedLine(long id, DateTime time, FeedChannel channel, string name, string tag, string text,
                          FeedVerdict state, ChatLabel label, string topic, bool gateway, bool failed,
                          string action, int context)
        {
            Id = id;
            Time = time;
            Channel = channel;
            Name = name ?? "";
            Tag = tag ?? "";
            Text = text ?? "";
            State = state;
            Label = label;
            Topic = topic ?? "";
            Gateway = gateway;
            Failed = failed;
            Action = action ?? "";
            Context = context;
        }
    }

    // The chat lines the overlay shows, newest last, in a ring that forgets
    // the oldest. The watcher thread adds, the classifier threads settle, the
    // UI thread reads: one lock guards the ring, and neither a listener nor
    // post is ever called while it is held.
    internal sealed class ChatFeed
    {
        public const int DefaultCapacity = 500;

        // What an unjudged line carries in Label. Label means nothing until
        // State is Decided, but the enum's zero is Buy: a reader that forgot
        // to look at State would find a buyer in every line.
        private const ChatLabel NoLabel = ChatLabel.Junk;

        private readonly object _gate = new object();
        private readonly FeedLine[] _ring;
        private readonly Action<Action> _post;
        private int _first;         // where the oldest line sits
        private int _count;
        private long _lastId;
        private string _lastFault = "";

        // post carries a change over to the listeners' thread: a form passes
        // its BeginInvoke. null means "call them right here".
        public ChatFeed(int capacity, Action<Action> post)
        {
            if (capacity < 1)
                throw new ArgumentOutOfRangeException("capacity", "a feed holds at least one line");
            _ring = new FeedLine[capacity];
            _post = post;
        }

        // (line, added): added is true for a new line, false for a new copy
        // of a line already shown.
        //
        // An event is news, not the truth: a change already handed to post is
        // delivered even after Clear(), and even to a listener that has since
        // unsubscribed. So a listener looks the line up with Find(line.Id)
        // before it shows anything - null means the line is gone (cleared, or
        // pushed out of the ring), anything else is the copy to show.
        public event Action<FeedLine, bool> Changed;

        public int Capacity { get { return _ring.Length; } }

        public int Count { get { lock (_gate) { return _count; } } }

        // The last exception a listener or post threw, "" when none has. The
        // feed swallows them: the thread reading the log must not die because
        // a window did.
        public string LastFault { get { lock (_gate) { return _lastFault; } } }

        public FeedLine Add(DateTime time, FeedChannel channel, string name, string tag, string text,
                            bool awaitVerdict)
        {
            // Not something the overlay shows: nothing to keep or announce.
            if (channel == FeedChannel.None) return null;

            // Only a whisper to me is ever judged.
            FeedVerdict state = awaitVerdict && channel == FeedChannel.WhisperIn
                ? FeedVerdict.Pending : FeedVerdict.None;

            FeedLine line;
            lock (_gate)
            {
                line = new FeedLine(++_lastId, time, channel, name, tag, text,
                                    state, NoLabel, "", false, false, "", 0);
                if (_count < _ring.Length)
                {
                    _ring[Slot(_count)] = line;
                    _count++;
                }
                else
                {
                    // Full: the newest takes the oldest's place.
                    _ring[_first] = line;
                    _first = Slot(1);
                }
            }
            Raise(line, true);
            return line;
        }

        // The verdict on a pending whisper. False when there is nothing to
        // decide: an id never handed out (0 is the watcher's "no feed line"),
        // a line the ring has already forgotten, or one settled before.
        public bool Decide(long id, ChatLabel label, string topic, bool gateway, bool failed,
                           string action, int context)
        {
            return Settle(id, FeedVerdict.Decided, label, topic, gateway, failed, action, context);
        }

        // A pending whisper that will get no verdict after all. Action says why.
        public bool Drop(long id, string reason)
        {
            return Settle(id, FeedVerdict.Dropped, NoLabel, "", false, false, reason, 0);
        }

        public FeedLine Find(long id)
        {
            lock (_gate)
            {
                int i = IndexOf(id);
                return i < 0 ? null : _ring[i];
            }
        }

        // Oldest first, and a copy: the caller may keep it and do as it likes.
        public FeedLine[] Snapshot()
        {
            lock (_gate)
            {
                FeedLine[] copy = new FeedLine[_count];
                for (int n = 0; n < _count; n++) copy[n] = _ring[Slot(n)];
                return copy;
            }
        }

        // Ids go on counting: a verdict still on its way to a cleared line
        // must find nothing, not somebody else's whisper.
        public void Clear()
        {
            lock (_gate)
            {
                Array.Clear(_ring, 0, _ring.Length);
                _first = 0;
                _count = 0;
            }
        }

        // ---------------------------------------------------------- the ring

        // Where the n-th oldest line sits.
        private int Slot(int n)
        {
            return (_first + n) % _ring.Length;
        }

        // Newest first: a verdict nearly always lands on one of the last few lines.
        private int IndexOf(long id)
        {
            for (int n = _count - 1; n >= 0; n--)
            {
                int i = Slot(n);
                if (_ring[i].Id == id) return i;
            }
            return -1;
        }

        // Pending is the only state a line leaves, and it leaves it once. The
        // line itself is not touched: a new one takes its place.
        private bool Settle(long id, FeedVerdict state, ChatLabel label, string topic, bool gateway,
                            bool failed, string action, int context)
        {
            FeedLine now;
            lock (_gate)
            {
                int i = IndexOf(id);
                if (i < 0) return false;
                FeedLine was = _ring[i];
                if (was.State != FeedVerdict.Pending) return false;
                now = new FeedLine(was.Id, was.Time, was.Channel, was.Name, was.Tag, was.Text,
                                   state, label, topic, gateway, failed, action, context);
                _ring[i] = now;
            }
            Raise(now, false);
            return true;
        }

        // ---------------------------------------------------------- the event

        // Called with the lock released, on the thread that made the change:
        // a listener may come straight back into the feed, and a first-in
        // first-out post shows a line before it shows its verdict.
        private void Raise(FeedLine line, bool added)
        {
            Action<FeedLine, bool> listeners = Changed;
            if (listeners == null) return;

            Action tell = delegate ()
            {
                // One at a time: a listener that throws must not cost the
                // ones after it the event.
                foreach (Delegate d in listeners.GetInvocationList())
                {
                    try { ((Action<FeedLine, bool>)d)(line, added); }
                    catch (Exception ex) { Fault(ex); }
                }
            };

            if (_post == null)
            {
                tell();
                return;
            }

            // post is the only road to the listeners. When it fails (the form
            // is gone) the change is not delivered some other way.
            try { _post(tell); }
            catch (Exception ex) { Fault(ex); }
        }

        private void Fault(Exception ex)
        {
            string text = ex.GetType().Name + ": " + ex.Message;
            lock (_gate) { _lastFault = text; }
        }
    }
}
