using System;
using System.Collections.Generic;

namespace PoeChatMacro
{
    // What the engine asks the app to do. Invite and Say become one chat line
    // each on the existing sender thread; NeedsAnswer and StopCycle are UI-only.
    internal enum ActionKind { Invite, Say, NeedsAnswer, StopCycle }

    internal struct InviteAction
    {
        public ActionKind Kind;
        public string Name;
        public string Text;

        public InviteAction(ActionKind kind, string name, string text)
        {
            Kind = kind;
            Name = name;
            Text = text;
        }
    }

    // Everything the engine reads from the owner's settings. The answer arrays
    // are indexed by Topic, so AnswerRu[(int)Topic.Level] is the Russian answer
    // to a level question. Topic.None and Topic.Other carry no answer by
    // design: Other is the bucket that asks the owner to write one.
    internal sealed class InviteConfig
    {
        public const int TopicCount = 8;             // Topic.None .. Topic.Other
        public const int AnswersPerMinute = 3;
        public const int ReinviteCap = 2;            // at most twice in a row

        public int Slots = 5;
        public List<string> Ignore = new List<string>();
        public string[] AnswerRu = DefaultRu();
        public string[] AnswerEn = DefaultEn();

        // The owner's own words, as measured from how he answers by hand.
        public static string[] DefaultRu()
        {
            string[] a = new string[TopicCount];
            for (int i = 0; i < a.Length; i++) a[i] = "";
            a[(int)Topic.Level] = "да, с любого уровня";
            a[(int)Topic.Points] = "4-е, все 8 очков";
            a[(int)Topic.When] = "прям щас";
            a[(int)Topic.Price] = "3 див, оплата после босса";
            a[(int)Topic.Reqs] = "требований нет";
            a[(int)Topic.Terms] = "кинешь - репорт всей гильдией";
            return a;
        }

        public static string[] DefaultEn()
        {
            string[] a = new string[TopicCount];
            for (int i = 0; i < a.Length; i++) a[i] = "";
            a[(int)Topic.Level] = "yes, any level";
            a[(int)Topic.Points] = "4th, all 8 points";
            a[(int)Topic.When] = "right now";
            a[(int)Topic.Price] = "3 div, paid after the boss";
            a[(int)Topic.Reqs] = "no requirements";
            a[(int)Topic.Terms] = "scam me and the whole guild reports you";
            return a;
        }

        public string Answer(Topic topic, bool russian)
        {
            int i = (int)topic;
            string[] src = russian ? AnswerRu : AnswerEn;
            if (src == null || i < 0 || i >= src.Length) return "";
            return src[i] == null ? "" : src[i];
        }
    }

    // The whole decision layer, as a pure state machine: parsed lines in,
    // actions out. No file I/O, no network, no WinForms, and no clock of its
    // own - `now` always arrives from the caller, so both the per-minute answer
    // limit and the slot cap are testable without sleeping.
    internal sealed class InviteEngine
    {
        private readonly InviteConfig _cfg;
        private readonly Func<string, Verdict> _classify;

        // Names invited and still expected in the party. Cleared for a name
        // when he leaves the area, so a fresh whisper may invite him again.
        private readonly List<string> _invited = new List<string>();
        // Names invited at any point this round - what an arrival is matched
        // against, so a leave/rejoin cannot double-count or lose an arrival.
        private readonly List<string> _invitedEver = new List<string>();
        private readonly List<string> _arrived = new List<string>();
        private readonly List<string> _answered = new List<string>();   // "name|topic"
        private readonly List<DateTime> _answerTimes = new List<DateTime>();

        // The two-in-a-row re-invite cap: only the most recently invited name
        // carries a streak, which is exactly what "in a row" means.
        private string _lastInvited = "";
        private int _streak;

        public int InvitesSent;
        public int Arrived;
        public readonly List<string> Queue = new List<string>();
        // Raw whispers the owner has to deal with himself, as "name: text".
        public readonly List<string> Pending = new List<string>();

        public InviteEngine(InviteConfig cfg, Func<string, Verdict> classify)
        {
            if (cfg == null) throw new ArgumentNullException("cfg");
            if (classify == null) throw new ArgumentNullException("classify");
            _cfg = cfg;
            _classify = classify;
        }

        public InviteConfig Config { get { return _cfg; } }

        // Pressing Start. The only thing that resets the invite counter: see the
        // plan's correction - RunStart fires on town and hideout loads too, so
        // resetting there would let a sixth invite out mid-run.
        public void NewRound()
        {
            InvitesSent = 0;
            Arrived = 0;
            _invited.Clear();
            _invitedEver.Clear();
            _arrived.Clear();
            _answered.Clear();
            _answerTimes.Clear();
            _lastInvited = "";
            _streak = 0;
            // The queue survives: the names waiting for a slot are the first
            // ones the new round invites. Drain() hands them out.
        }

        public List<InviteAction> Feed(ChatLine line, DateTime now)
        {
            List<InviteAction> acts = new List<InviteAction>();

            // Slots freed since the last line (by NewRound) go out first.
            DrainInto(acts);

            switch (line.Kind)
            {
                case ChatKind.Whisper:
                    OnWhisper(line, now, acts);
                    break;

                case ChatKind.Joined:
                    if (Has(_invitedEver, line.Name) && !Has(_arrived, line.Name))
                    {
                        _arrived.Add(line.Name);
                        Arrived++;
                    }
                    break;

                case ChatKind.Left:
                    Remove(_invited, line.Name);
                    break;

                case ChatKind.RunStart:
                case ChatKind.LogReopened:
                    // Arrival tally and answered-topic memory only. NOT the
                    // invite counter and NOT the queue.
                    Arrived = 0;
                    _arrived.Clear();
                    _answered.Clear();
                    break;
            }

            return acts;
        }

        // Hand out queued names while slots remain. Called at the head of every
        // Feed and directly by the UI after NewRound.
        public List<InviteAction> Drain(DateTime now)
        {
            List<InviteAction> acts = new List<InviteAction>();
            DrainInto(acts);
            return acts;
        }

        private void DrainInto(List<InviteAction> acts)
        {
            while (Queue.Count > 0 && InvitesSent < _cfg.Slots)
            {
                string name = Queue[0];
                Queue.RemoveAt(0);
                if (Has(_invited, name)) continue;
                SendInvite(name, acts);
            }
        }

        private void OnWhisper(ChatLine line, DateTime now, List<InviteAction> acts)
        {
            string name = line.Name;
            if (string.IsNullOrEmpty(name)) return;
            if (Has(_cfg.Ignore, name)) return;          // the ignore list wins over everything

            Verdict v = _classify(line.Text == null ? "" : line.Text);

            if (v.Label == ChatLabel.Question)
            {
                OnQuestion(line, v.Topic, now, acts);
                return;
            }

            if (v.Label != ChatLabel.Buy) return;        // haggle, thanks, junk: silence

            // Review Focus 4: the same person writing '+' twenty times is one
            // invite, and the repeats never enter the queue, so they cannot
            // eat the five slots.
            if (Has(_invited, name)) return;
            if (Has(Queue, name)) return;

            // Re-invite at most twice in a row; after that the owner decides.
            if (Same(_lastInvited, name) && _streak >= InviteConfig.ReinviteCap)
            {
                AddPending(line, acts);
                return;
            }

            if (InvitesSent < _cfg.Slots) SendInvite(name, acts);
            else Queue.Add(name);
        }

        private void SendInvite(string name, List<InviteAction> acts)
        {
            if (Same(_lastInvited, name)) _streak++;
            else { _lastInvited = name; _streak = 1; }

            _invited.Add(name);
            if (!Has(_invitedEver, name)) _invitedEver.Add(name);
            InvitesSent++;

            acts.Add(new InviteAction(ActionKind.Invite, name, "/invite " + name));

            // The cap counts invites sent, not arrivals: the fifth one also
            // stops the spam cycle and lets the owner take over.
            if (InvitesSent >= _cfg.Slots)
                acts.Add(new InviteAction(ActionKind.StopCycle, name,
                    "Party full - " + InvitesSent + " invited."));
        }

        // A question is answered, never invited: with only five invites to
        // spend, one must not go to somebody still deciding. The owner answers,
        // the buyer writes "тогда +", and that '+' is what triggers the invite.
        private void OnQuestion(ChatLine line, Topic topic, DateTime now, List<InviteAction> acts)
        {
            if (topic == Topic.None || topic == Topic.Other)
            {
                AddPending(line, acts);
                return;
            }

            string key = line.Name + "|" + (int)topic;
            if (Has(_answered, key)) return;             // one answer per person per topic

            string text = _cfg.Answer(topic, Classifier.IsCyrillic(line.Text));
            if (text.Length == 0)                        // no answer written yet
            {
                AddPending(line, acts);
                return;
            }

            if (RecentAnswers(now) >= InviteConfig.AnswersPerMinute)
            {
                AddPending(line, acts);                  // nobody can make it type without stopping
                return;
            }

            _answered.Add(key);
            _answerTimes.Add(now);
            acts.Add(new InviteAction(ActionKind.Say, line.Name, text));
        }

        private int RecentAnswers(DateTime now)
        {
            DateTime cut = now.AddSeconds(-60);
            for (int i = _answerTimes.Count - 1; i >= 0; i--)
                if (_answerTimes[i] <= cut) _answerTimes.RemoveAt(i);
            return _answerTimes.Count;
        }

        private void AddPending(ChatLine line, List<InviteAction> acts)
        {
            string entry = line.Name + ": " + (line.Text == null ? "" : line.Text);
            if (!Has(Pending, entry)) Pending.Add(entry);
            acts.Add(new InviteAction(ActionKind.NeedsAnswer, line.Name,
                line.Text == null ? "" : line.Text));
        }

        private static bool Same(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static bool Has(List<string> xs, string s)
        {
            if (xs == null) return false;
            for (int i = 0; i < xs.Count; i++)
                if (Same(xs[i], s)) return true;
            return false;
        }

        private static void Remove(List<string> xs, string s)
        {
            for (int i = xs.Count - 1; i >= 0; i--)
                if (Same(xs[i], s)) xs.RemoveAt(i);
        }
    }
}
