using System;
using System.Collections.Generic;
using System.Globalization;

namespace PoeChatMacro
{
    // The questions waiting on the owner's phone. Pure state and rules: no
    // WinForms, no clock of its own - every method takes the time from the
    // caller, the way InviteEngine does. The poller thread and the watcher
    // thread both reach this, so everything sits behind one lock, and what goes
    // out is a copy: a caller cannot change a record behind the lock's back.
    internal sealed class Questions
    {
        // How long a question stays on the phone before the sweep deletes it.
        public const double LifeSeconds = 300.0;

        public const char ActAnswer = 'a';   // answer and invite
        public const char ActInvite = 'i';   // invite, no answer
        public const char ActIgnore = 'x';   // nothing

        private const string CallbackTag = "q";
        private const int MaxIdLength = 12;

        public sealed class Pending
        {
            public string Id;
            public string Name;
            public string Text;
            public DateTime AskedAt;
            public bool Waiting;
            public DateTime WaitingSince;
            public int MessageId;

            public Pending Copy() { return (Pending)MemberwiseClone(); }
        }

        private readonly object _lock = new object();
        private readonly List<Pending> _items = new List<Pending>();
        private readonly string _seed;
        private int _counter;

        public Questions()
        {
            // Two characters that differ per run, so a button left on the phone
            // from an earlier run cannot name a question of this one.
            Random r = new Random(unchecked(Environment.TickCount * 31 + System.Diagnostics.Process.GetCurrentProcess().Id));
            _seed = Base36(r.Next(36 * 36), 2);
        }

        public string Add(string name, string text, DateTime now)
        {
            lock (_lock)
            {
                _counter++;
                Pending p = new Pending();
                p.Id = _seed + Base36(_counter, 1);
                p.Name = name ?? "";
                p.Text = text ?? "";
                p.AskedAt = now;
                _items.Add(p);
                return p.Id;
            }
        }

        public Pending Find(string id)
        {
            lock (_lock)
            {
                int i = IndexOf(id);
                return i < 0 ? null : _items[i].Copy();
            }
        }

        public bool Remove(string id)
        {
            lock (_lock)
            {
                int i = IndexOf(id);
                if (i < 0) return false;
                _items.RemoveAt(i);
                return true;
            }
        }

        public void SetMessageId(string id, int messageId)
        {
            lock (_lock)
            {
                int i = IndexOf(id);
                if (i < 0) return;
                Pending p = _items[i];
                p.MessageId = messageId;
                _items[i] = p;
            }
        }

        // He pressed "answer and invite": the five minutes now run from this
        // moment, not from the ask - the message must not vanish while he is
        // typing the reply on his phone.
        public void BeginWaiting(string id, DateTime now)
        {
            lock (_lock)
            {
                int i = IndexOf(id);
                if (i < 0) return;
                Pending p = _items[i];
                p.Waiting = true;
                p.WaitingSince = now;
                _items[i] = p;
            }
        }

        // The one his next plain message answers: the most recently pressed,
        // not the oldest. Null when nothing is waiting.
        public Pending WaitingOne()
        {
            lock (_lock)
            {
                int best = -1;
                for (int i = 0; i < _items.Count; i++)
                {
                    if (!_items[i].Waiting) continue;
                    if (best < 0 || _items[i].WaitingSince >= _items[best].WaitingSince) best = i;
                }
                if (best < 0) return null;
                return _items[best].Copy();
            }
        }

        public Pending[] Expired(DateTime now)
        {
            lock (_lock)
            {
                List<Pending> gone = new List<Pending>();
                for (int i = 0; i < _items.Count; i++)
                {
                    Pending p = _items[i];
                    DateTime from = p.Waiting ? p.WaitingSince : p.AskedAt;
                    if ((now - from).TotalSeconds >= LifeSeconds) gone.Add(p.Copy());
                }
                return gone.ToArray();
            }
        }

        // --- the button's callback data ("q:<id>:<action>", well under 64 bytes) ---

        public static string CallbackFor(string id, char action)
        {
            return CallbackTag + ":" + id + ":" + action.ToString();
        }

        public static bool ParseCallback(string data, out string id, out char action)
        {
            id = "";
            action = ' ';
            try
            {
                if (string.IsNullOrEmpty(data) || data.Length > 40) return false;
                string[] parts = data.Split(':');
                if (parts.Length != 3 || parts[0] != CallbackTag) return false;
                if (!ValidId(parts[1])) return false;
                if (parts[2].Length != 1) return false;
                char a = parts[2][0];
                if (a != ActAnswer && a != ActInvite && a != ActIgnore) return false;
                id = parts[1];
                action = a;
                return true;
            }
            catch (Exception)
            {
                id = "";
                action = ' ';
                return false;
            }
        }

        // --- internals -------------------------------------------------------

        private static bool ValidId(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > MaxIdLength) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'z'))) return false;
            }
            return true;
        }

        private int IndexOf(string id)
        {
            if (id == null) return -1;
            for (int i = 0; i < _items.Count; i++)
                if (_items[i].Id == id) return i;
            return -1;
        }

        private static string Base36(int n, int minLength)
        {
            const string digits = "0123456789abcdefghijklmnopqrstuvwxyz";
            string s = "";
            do { s = digits[n % 36].ToString() + s; n /= 36; } while (n > 0);
            while (s.Length < minLength) s = "0" + s;
            return s;
        }
    }
}
