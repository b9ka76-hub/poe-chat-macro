using System;
using System.Collections.Generic;
using System.Text;

namespace PoeChatMacro
{
    // The pending questions and their clock. The rule that matters most: the
    // five minutes restart when he presses "answer and invite", so the message
    // does not vanish while he types the reply.
    internal static class QuestionsTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 12, 22, 20, 0, 0);

        public static void RunAll()
        {
            TestKit.Suite("Questions");

            IdsAreUniqueAndFitTelegram();
            FiveMinutesFromAsk();
            WaitingRestartsTheClock();
            WaitingClockIsNotTheAskClock();
            WaitingOneIsThePressedOne();
            CallbackRoundTrip();
            CallbackRefusesJunk();
            CallbackFits64Bytes();
            RemoveAndFind();
            MessageIdIsKept();
        }

        private static Questions Q() { return new Questions(); }

        private static void IdsAreUniqueAndFitTelegram()
        {
            Questions q = Q();
            Dictionary<string, bool> seen = new Dictionary<string, bool>();
            bool dup = false;
            for (int i = 0; i < 500; i++)
            {
                string id = q.Add("n", "t", T0);
                if (seen.ContainsKey(id)) dup = true;
                seen[id] = true;
            }
            TestKit.Ok(!dup, "500 questions get 500 distinct ids");
            TestKit.Ok(q.Add("n", "t", T0).Length <= 12, "an id is short");
        }

        private static void FiveMinutesFromAsk()
        {
            Questions q = Q();
            string id = q.Add("Ann", "za 3 diva?", T0);
            TestKit.Eq(q.Expired(T0.AddSeconds(240)).Length, 0, "a question at four minutes is not expired");
            Questions.Pending[] e = q.Expired(T0.AddSeconds(300));
            TestKit.Eq(e.Length, 1, "a question at five minutes is expired");
            TestKit.Eq(e.Length == 1 ? e[0].Id : "", id, "the expired one is the one asked");
            TestKit.Eq(Questions.LifeSeconds, 300.0, "life is 300 seconds");
        }

        // The anti-goal: asked at 0, pressed at 4:00, must still be there at 8:00
        // (four minutes after the press) and gone at 9:00 (five after it).
        private static void WaitingRestartsTheClock()
        {
            Questions q = Q();
            string id = q.Add("Ann", "q", T0);
            q.BeginWaiting(id, T0.AddSeconds(240));
            TestKit.Eq(q.Expired(T0.AddSeconds(300)).Length, 0, "waiting: past five minutes from the ask, still alive");
            TestKit.Eq(q.Expired(T0.AddSeconds(240 + 299)).Length, 0, "waiting: 299s after the press, still alive");
            TestKit.Eq(q.Expired(T0.AddSeconds(240 + 300)).Length, 1, "waiting: 300s after the press, expired");
        }

        private static void WaitingClockIsNotTheAskClock()
        {
            Questions q = Q();
            string a = q.Add("Ann", "q", T0);
            string b = q.Add("Bob", "q", T0);
            q.BeginWaiting(b, T0.AddSeconds(250));
            Questions.Pending[] e = q.Expired(T0.AddSeconds(310));
            TestKit.Eq(e.Length, 1, "only the one not pressed expires");
            TestKit.Eq(e.Length == 1 ? e[0].Id : "", a, "the unpressed one is the expired one");
            TestKit.Eq(q.Find(b).WaitingSince, T0.AddSeconds(250), "WaitingSince is the press time");
            TestKit.Ok(q.Find(b).Waiting, "Waiting is set");
        }

        private static void WaitingOneIsThePressedOne()
        {
            Questions q = Q();
            string a = q.Add("Ann", "q1", T0);
            string b = q.Add("Bob", "q2", T0.AddSeconds(5));
            TestKit.Ok(q.WaitingOne() == null, "nothing waiting: null");
            q.BeginWaiting(b, T0.AddSeconds(10));
            TestKit.Eq(q.WaitingOne().Id, b, "the pressed (newer) one, not the oldest");
            q.BeginWaiting(a, T0.AddSeconds(20));
            TestKit.Eq(q.WaitingOne().Id, a, "of two pressed, the latest press wins");
            q.Remove(a);
            TestKit.Eq(q.WaitingOne().Id, b, "after removal the other is next");
        }

        private static void CallbackRoundTrip()
        {
            Questions q = Q();
            string id = q.Add("n", "t", T0);
            string acts = "aix";
            for (int i = 0; i < acts.Length; i++)
            {
                string data = Questions.CallbackFor(id, acts[i]);
                string gid; char act;
                bool ok = Questions.ParseCallback(data, out gid, out act);
                TestKit.Ok(ok && gid == id && act == acts[i], "round trip of action " + acts[i]);
            }
        }

        private static void CallbackRefusesJunk()
        {
            string[] junk = { null, "", "q", "q:", "q::a", "q:abc", "q:abc:", "q:abc:z", "q:abc:ai",
                "x:abc:a", "abc:a", "q:a:b:c:a", "q:ab c:a", "\u0000", new string('q', 500) };
            bool allFalse = true; bool noThrow = true;
            for (int i = 0; i < junk.Length; i++)
            {
                try
                {
                    string id; char act;
                    if (Questions.ParseCallback(junk[i], out id, out act)) allFalse = false;
                }
                catch (Exception) { noThrow = false; }
            }
            TestKit.Ok(noThrow, "junk callback data never throws");
            TestKit.Ok(allFalse, "junk callback data is refused");
        }

        private static void CallbackFits64Bytes()
        {
            Questions q = Q();
            int max = 0;
            for (int i = 0; i < 20000; i++)
            {
                string id = q.Add("n", "t", T0);
                string d = Questions.CallbackFor(id, 'a');
                int n = Encoding.UTF8.GetByteCount(d);
                if (n > max) max = n;
                if (i % 100 != 0) q.Remove(id);
            }
            TestKit.Ok(max <= 32, "callback data stays far under 64 bytes (longest " + max + ")");
            TestKit.Ok(Encoding.UTF8.GetByteCount(Questions.CallbackFor(new string('z', 12), 'x')) <= 64,
                "even a 12-char id fits 64 bytes");
        }

        private static void RemoveAndFind()
        {
            Questions q = Q();
            string id = q.Add("Ann", "text", T0);
            TestKit.Eq(q.Find(id).Name, "Ann", "Find returns the question");
            TestKit.Ok(q.Find("nope") == null, "Find of unknown id is null");
            TestKit.Ok(q.Find(null) == null, "Find of null is null");
            TestKit.Ok(!q.Remove("nope"), "Remove of unknown id is false");
            TestKit.Ok(!q.Remove(null), "Remove of null is false");
            TestKit.Ok(q.Remove(id), "Remove of known id is true");
            TestKit.Ok(!q.Remove(id), "a second Remove is false (a press twice acts once)");
            q.BeginWaiting("nope", T0);
            TestKit.Eq(q.Expired(T0.AddHours(1)).Length, 0, "nothing left to expire");
        }

        private static void MessageIdIsKept()
        {
            Questions q = Q();
            string id = q.Add("n", "t", T0);
            q.SetMessageId(id, 4242);
            TestKit.Eq(q.Find(id).MessageId, 4242, "the Telegram message id is stored");
            Questions.Pending copy = q.Find(id);
            copy.MessageId = 1;
            TestKit.Eq(q.Find(id).MessageId, 4242, "Find hands out a copy, not the live record");
        }
    }
}
