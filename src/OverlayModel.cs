using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace PoeChatMacro
{
    // The overlay's models: plain data and pure functions, no controls. The
    // painter reads them later; nothing here knows a font, a colour or a form,
    // so every rule is testable without a window.

    // The feed filter lives in src/FeedFilter.cs: it is the one decision point
    // for what gets DRAWN, and the overlay's painter is not the only caller.

    // ---------------------------------------------------------- a feed row

    // One feed line as the painter needs it: the game's own channel mark and
    // the verdict already in the DECISIONS column's words.
    internal struct RowView
    {
        public readonly string Mark;
        public readonly string Name;
        public readonly string Tag;
        public readonly string Text;            // never cut: the painter wraps
        public readonly FeedVerdict State;
        public readonly string Label;           // "" unless Decided
        public readonly string Source;          // "gw" / "wl" when Decided, else ""
        public readonly string Action;          // Decided: what was done; Dropped: why; else ""
        public readonly int Context;

        private RowView(string mark, FeedLine line, string label, string source, string action)
        {
            Mark = mark;
            Name = line.Name;
            Tag = line.Tag;
            Text = line.Text;
            State = line.State;
            Label = label;
            Source = source;
            Action = action;
            Context = line.Context;
        }

        public static RowView Of(FeedLine line)
        {
            if (line == null) throw new ArgumentNullException("line");
            string mark = MarkOf(line.Channel);
            switch (line.State)
            {
                case FeedVerdict.Decided:
                    return new RowView(mark, line, DecisionLog.LabelText(line.Label, line.Topic),
                                       line.Gateway ? "gw" : "wl", line.Action);
                case FeedVerdict.Dropped:
                    return new RowView(mark, line, "", "", line.Action);
                default:
                    // Pending or None: whatever the line holds means nothing yet.
                    return new RowView(mark, line, "", "", "");
            }
        }

        // The marks the game itself prints in front of a line.
        private static string MarkOf(FeedChannel channel)
        {
            switch (channel)
            {
                case FeedChannel.Trade: return "$";
                case FeedChannel.Global: return "#";
                case FeedChannel.Party: return "%";
                case FeedChannel.Guild: return "&";
                case FeedChannel.WhisperIn: return "@From";
                case FeedChannel.WhisperOut: return "@To";
                case FeedChannel.System: return ":";
                default: return "";
            }
        }
    }

    // ---------------------------------------------------------- following the tail

    // Whether new rows pull the view to the end. The owner scrolling up to read
    // stops it; scrolling back to the end starts it again.
    internal sealed class FollowState
    {
        // How close to the end still counts as "at the end", in the scroller's
        // own units: a wheel notch that stops a hair short must not unpin the view.
        public const int NearEnd = 4;

        public static readonly FollowState Start = new FollowState(true);

        public readonly bool Following;

        private FollowState(bool following)
        {
            Following = following;
        }

        public FollowState OnScrolled(int offset, int maxOffset)
        {
            return new FollowState(maxOffset - offset <= NearEnd);
        }

        // True: scroll to the end now.
        public bool OnRowsAdded()
        {
            return Following;
        }
    }

    // ---------------------------------------------------------- the party strip

    // The redesign's colour tokens, by name; the painter maps them to colours.
    internal enum RunRole { Ledger, Dim, Ink, Live, Await, Fault, Faint }

    internal enum SpamState { Sending, WaitingForGame, ByButton, Idle, PartyFull }

    internal enum GatewayState { Answering, Off, Down }

    internal struct Run
    {
        public readonly string Text;
        public readonly RunRole Role;

        public Run(string text, RunRole role)
        {
            Text = text ?? "";
            Role = role;
        }
    }

    internal sealed class StripItem
    {
        public readonly string Key;
        private readonly Run[] _runs;

        public StripItem(string key, Run[] runs)
        {
            Key = key ?? "";
            // A copy: whoever built the array cannot repaint the item later.
            _runs = runs == null ? new Run[0] : (Run[])runs.Clone();
        }

        // A copy every time, for the same reason.
        public Run[] Runs { get { return (Run[])_runs.Clone(); } }

        // What Wrap measures: the runs with one space between them.
        public string Text
        {
            get
            {
                var parts = new string[_runs.Length];
                for (int i = 0; i < _runs.Length; i++) parts[i] = _runs[i].Text;
                return string.Join(" ", parts);
            }
        }
    }

    // Which strip items the owner ticked. Indexed by StripOrder.
    internal sealed class StripChecks
    {
        private readonly bool[] _on;

        public static readonly StripChecks AllOff = new StripChecks(new bool[OverlayModel.StripOrder.Count]);
        // Handover is ON by default and costs nothing while it is Off: the item
        // is given only once a handover is really going on (OverlayModel.HandoverItem),
        // and he watches the game, not this window - a handover stuck on "жду
        // бегуна" that says so nowhere is a round standing still in silence.
        public static readonly StripChecks Default =
            AllOff.WithParty(true).WithRound(true).WithHandover(true);

        private StripChecks(bool[] on)
        {
            _on = on;
        }

        public bool Party { get { return Has(OverlayModel.KeyParty); } }
        public bool Round { get { return Has(OverlayModel.KeyRound); } }
        public bool Invited { get { return Has(OverlayModel.KeyInvited); } }
        public bool Queue { get { return Has(OverlayModel.KeyQueue); } }
        public bool ToAnswer { get { return Has(OverlayModel.KeyToAnswer); } }
        public bool Spam { get { return Has(OverlayModel.KeySpam); } }
        public bool Whispers { get { return Has(OverlayModel.KeyWhispers); } }
        public bool Gateway { get { return Has(OverlayModel.KeyGateway); } }
        public bool Today { get { return Has(OverlayModel.KeyToday); } }
        public bool LastEvent { get { return Has(OverlayModel.KeyLastEvent); } }
        public bool Handover { get { return Has(OverlayModel.KeyHandover); } }

        public StripChecks WithParty(bool on) { return With(OverlayModel.KeyParty, on); }
        public StripChecks WithRound(bool on) { return With(OverlayModel.KeyRound, on); }
        public StripChecks WithInvited(bool on) { return With(OverlayModel.KeyInvited, on); }
        public StripChecks WithQueue(bool on) { return With(OverlayModel.KeyQueue, on); }
        public StripChecks WithToAnswer(bool on) { return With(OverlayModel.KeyToAnswer, on); }
        public StripChecks WithSpam(bool on) { return With(OverlayModel.KeySpam, on); }
        public StripChecks WithWhispers(bool on) { return With(OverlayModel.KeyWhispers, on); }
        public StripChecks WithGateway(bool on) { return With(OverlayModel.KeyGateway, on); }
        public StripChecks WithToday(bool on) { return With(OverlayModel.KeyToday, on); }
        public StripChecks WithLastEvent(bool on) { return With(OverlayModel.KeyLastEvent, on); }
        public StripChecks WithHandover(bool on) { return With(OverlayModel.KeyHandover, on); }

        public bool Has(string key)
        {
            return _on[IndexOf(key)];
        }

        public StripChecks With(string key, bool on)
        {
            bool[] copy = (bool[])_on.Clone();
            copy[IndexOf(key)] = on;
            return new StripChecks(copy);
        }

        private static int IndexOf(string key)
        {
            int i = OverlayModel.StripOrder.IndexOf(key);
            if (i < 0) throw new ArgumentException("no strip item is called '" + key + "'", "key");
            return i;
        }
    }

    // What the strip reports, gathered by the form under its locks. A plain
    // value: the strip is built from a copy, never from live state.
    internal struct StripFacts
    {
        public int OnScreen;
        public int Slots;
        public bool PartyFull;
        public bool RoundRunning;
        public TimeSpan RoundElapsed;
        public bool Filled;
        public TimeSpan FilledIn;
        public int Invited;
        public int Arrived;
        public int Queue;
        public int Questions;               // questions still really open
        public SpamState Spam;
        public int Whispers5m;
        public bool HasLastWhisper;
        public TimeSpan LastWhisperAgo;
        public GatewayState Gateway;
        public int TodayGroups;
        public int TodayInvites;
        public bool HasTodayAvg;
        public TimeSpan TodayAvg;
        public string LastEventName;
        public bool LastEventJoined;
        public bool HasLastEvent;
        public TimeSpan LastEventAgo;

        // The handover (auto-handover design 7.1). A default StripFacts reads
        // HandoverStep.Off, which is the table's "item hidden" - so a strip
        // built by somebody who knows nothing of the handover claims nothing.
        public HandoverStep HandoverStep;
        public HandoverWhy HandoverWhy;
        public string HandoverNotReady;         // "" unless NotReady
        public bool HandoverWaitingForGame;     // the lines wait for the game window
        public double HandoverSeconds;          // seconds in this step, for "жду бегуна 0:42"
        public int HandoverNextRoundIn;         // seconds left on the countdown, <= 0 = none
    }

    internal static class OverlayModel
    {
        public const string KeyParty = "Party";
        public const string KeyRound = "Round";
        public const string KeyInvited = "Invited";
        public const string KeyQueue = "Queue";
        public const string KeyToAnswer = "ToAnswer";
        public const string KeySpam = "Spam";
        public const string KeyWhispers = "Whispers";
        public const string KeyGateway = "Gateway";
        public const string KeyToday = "Today";
        public const string KeyLastEvent = "LastEvent";
        public const string KeyHandover = "Handover";

        // The strip's fixed order. Every StripChecks flag is found by its index
        // here, so outside code gets a read-only view, never the array.
        private static readonly string[] Order =
        {
            KeyParty, KeyRound, KeyInvited, KeyQueue, KeyToAnswer, KeySpam,
            KeyWhispers, KeyGateway, KeyToday, KeyLastEvent, KeyHandover
        };

        public static readonly ReadOnlyCollection<string> StripOrder = Array.AsReadOnly(Order);

        // ------------------------------------------------------ the filter

        // One decision point, and it is FeedFilter.Show. This stays only so the
        // painter and its tests keep their old call; no rule is repeated here.
        public static bool Shows(FeedFilter f, FeedLine line, string myName)
        {
            return f != null && f.Show(line, myName);
        }

        // ------------------------------------------------------ the strip

        public static List<StripItem> Items(StripFacts f, StripChecks c)
        {
            var items = new List<StripItem>();
            if (c == null) return items;
            if (c.Party) items.Add(PartyItem(f));
            if (c.Round) items.Add(RoundItem(f));
            if (c.Invited)
                items.Add(Item(KeyInvited, Dim("позвано"), Num(f.Invited), Dim("зашло"), Num(f.Arrived)));
            if (c.Queue) items.Add(Item(KeyQueue, Dim("очередь"), Num(f.Queue)));
            if (c.ToAnswer) items.Add(ToAnswerItem(f));
            if (c.Spam) items.Add(SpamItem(f.Spam));
            if (c.Whispers) items.Add(WhispersItem(f));
            if (c.Gateway) items.Add(GatewayItem(f.Gateway));
            if (c.Today) items.Add(TodayItem(f));
            if (c.LastEvent && f.HasLastEvent) items.Add(LastEventItem(f));
            if (c.Handover)
            {
                StripItem handover = HandoverItem(f);
                if (handover != null) items.Add(handover);
            }
            return items;
        }

        private static StripItem PartyItem(StripFacts f)
        {
            string fraction = Int(f.OnScreen) + "/" + Int(f.Slots);
            return Item(KeyParty, Dim("пати"), new Run(fraction, f.PartyFull ? RunRole.Live : RunRole.Ledger));
        }

        // Filled wins over a clock still running, as in DecisionLog.Clock.
        private static StripItem RoundItem(StripFacts f)
        {
            if (f.Filled) return Item(KeyRound, Dim("пати за"), Ledger(Mmss(f.FilledIn)));
            if (f.RoundRunning) return Item(KeyRound, Dim("идёт"), Ledger(Mmss(f.RoundElapsed)));
            return Item(KeyRound, Dim("остановлен"));
        }

        private static StripItem ToAnswerItem(StripFacts f)
        {
            if (f.Questions > 0)
                return Item(KeyToAnswer, new Run("вопросы", RunRole.Await), new Run(Int(f.Questions), RunRole.Await));
            return Item(KeyToAnswer, Dim("вопросы"), Ledger("0"));
        }

        private static StripItem SpamItem(SpamState s)
        {
            switch (s)
            {
                case SpamState.Sending: return Item(KeySpam, new Run("Работает", RunRole.Live));
                case SpamState.WaitingForGame: return Item(KeySpam, new Run("Ждёт окно игры", RunRole.Ink));
                case SpamState.ByButton: return Item(KeySpam, new Run("По кнопке", RunRole.Ink));
                case SpamState.PartyFull: return Item(KeySpam, new Run("Пати полная", RunRole.Live));
                default: return Item(KeySpam, new Run("Ожидание", RunRole.Ink));
            }
        }

        private static StripItem WhispersItem(StripFacts f)
        {
            // «dm», not «лички»: the owner's own word for a whisper, everywhere (docs/REDESIGN.md §11,
            // decided 2026-12-23) - so «последнее», agreeing with it, and not «последняя».
            if (!f.HasLastWhisper)
                return Item(KeyWhispers, Dim("dm"), Num(f.Whispers5m), Dim("за 5 мин"));
            return Item(KeyWhispers, Dim("dm"), Num(f.Whispers5m), Dim("за 5 мин"),
                        Dim("последнее"), Ledger(Ago(f.LastWhisperAgo)), Dim("назад"));
        }

        private static StripItem GatewayItem(GatewayState g)
        {
            switch (g)
            {
                case GatewayState.Answering: return Item(KeyGateway, Dim("шлюз отвечает"));
                case GatewayState.Off: return Item(KeyGateway, Dim("шлюз выключен"));
                default: return Item(KeyGateway, new Run("шлюз не отвечает", RunRole.Fault));
            }
        }

        // The daily summary's words (Journal.Summarize): "Групп собрано",
        // "Приглашений отправлено", "ср. N с" - one vocabulary for one number.
        // The average is the groups' fill time, so it follows the group count
        // as in the summary; after the invites it would read as theirs.
        private static StripItem TodayItem(StripFacts f)
        {
            var runs = new List<Run> { Dim("сегодня:"), Dim("групп собрано"), Num(f.TodayGroups) };
            if (f.HasTodayAvg)
            {
                runs.Add(Dim("ср."));
                runs.Add(Ledger(Int((int)Math.Round(Math.Max(0.0, f.TodayAvg.TotalSeconds))) + " с"));
            }
            runs.Add(Dim("приглашений отправлено"));
            runs.Add(Num(f.TodayInvites));
            return new StripItem(KeyToday, runs.ToArray());
        }

        private static StripItem LastEventItem(StripFacts f)
        {
            return Item(KeyLastEvent, Dim(f.LastEventJoined ? "зашёл" : "вышел"),
                        new Run(f.LastEventName, RunRole.Ink), Ledger(Ago(f.LastEventAgo)), Dim("назад"));
        }

        // ------------------------------------------------------ the handover

        // The one item of the handover, section 7.1's table in the owner's words.
        // null means "no item at all", which is the table's own first row: with
        // the box clear, or no runner's character, there is nothing to say.
        //
        // The waiting steps carry their own m:ss, because "жду бегуна" with no
        // number beside it is the state he cannot tell from a hung program -
        // and the strip is the only thing he looks at while he is in the game.
        public static StripItem HandoverItem(StripFacts f)
        {
            switch (f.HandoverStep)
            {
                case HandoverStep.Off:
                    return null;
                case HandoverStep.NotReady:
                    return Item(KeyHandover, Dim("передача"),
                                new Run(Missing(f.HandoverNotReady), RunRole.Await));
                case HandoverStep.Watching:
                    return Waiting(f, "ждёт полную пати", false);
                case HandoverStep.Checking:
                    return Waiting(f, "проверяет пати", false);
                case HandoverStep.Committing:
                    return Waiting(f, "держит круг", false);
                case HandoverStep.Inviting:
                    return Waiting(f, "зову бегуна", true);
                case HandoverStep.RunnerComing:
                    return Waiting(f, "жду бегуна", true);
                case HandoverStep.Promoting:
                    return Waiting(f, "передаю лидерку", true);
                case HandoverStep.Leader:
                    return Waiting(f, "жду подтверждения лидерки", true);
                case HandoverStep.Announcing:
                    return Waiting(f, "пишу в пати", true);
                case HandoverStep.Leaving:
                    return Waiting(f, "выхожу из пати", true);
                case HandoverStep.Done:
                    return Item(KeyHandover, new Run("передано", RunRole.Live));
                case HandoverStep.NextRoundWaiting:
                    if (f.HandoverNextRoundIn > 0)
                        return Item(KeyHandover, Dim("следующий набор через"),
                                    Ledger(Mmss(TimeSpan.FromSeconds(f.HandoverNextRoundIn))));
                    return Item(KeyHandover, Dim("следующий набор сейчас"));
                default:
                    return Item(KeyHandover, new Run("не вышло: " + WhyWords(f.HandoverWhy), RunRole.Fault));
            }
        }

        private static string Missing(string notReady)
        {
            string s = notReady == null ? "" : notReady.Trim();
            return s.Length > 0 ? s : "не готова";
        }

        // A step that is waiting: its words, its clock, and - while the lines
        // sit in the queue with the game behind another window - the one thing
        // that explains why nothing moves.
        private static StripItem Waiting(StripFacts f, string words, bool clock)
        {
            var runs = new List<Run>();
            runs.Add(f.HandoverWaitingForGame ? new Run("жду окно игры", RunRole.Await) : Dim(words));
            if (clock || f.HandoverWaitingForGame)
                runs.Add(Ledger(Mmss(TimeSpan.FromSeconds(Math.Max(0.0, f.HandoverSeconds)))));
            return new StripItem(KeyHandover, runs.ToArray());
        }

        // The closed list of section 7: every reason has its words, and a reason
        // nobody wrote words for still reads as a failure rather than as English.
        public static string WhyWords(HandoverWhy why)
        {
            switch (why)
            {
                case HandoverWhy.StoppedByOwner:
                case HandoverWhy.StoppedByOwnerAfterClick:
                case HandoverWhy.Panic:
                case HandoverWhy.Closing: return "остановлено";
                case HandoverWhy.RunStopped: return "круг остановлен";
                case HandoverWhy.NoSeat: return "нет места в пати";
                case HandoverWhy.PartyChanged: return "пати изменилась";
                case HandoverWhy.InviteNotTyped: return "игра не впереди";
                case HandoverWhy.RunnerOffline: return "бегун не в игре";
                case HandoverWhy.NoSuchRunner: return "нет такого ника";
                case HandoverWhy.RunnerBusy: return "бегун уже в пати";
                case HandoverWhy.RunnerIgnoresYou: return "бегун тебя игнорит";
                case HandoverWhy.CrossplayBlocked: return "кроссплей выключен";
                case HandoverWhy.PartyFullForRunner: return "пати полная для бегуна";
                case HandoverWhy.RunnerDidNotJoin: return "бегун не пришёл";
                case HandoverWhy.NamesUnreadable:
                case HandoverWhy.NoticesNotReadable: return "нет читалки";
                case HandoverWhy.RunnerNotOnPanel: return "бегун не найден";
                case HandoverWhy.MenuNotOpened:
                case HandoverWhy.WrongMenu: return "меню не открылось";
                case HandoverWhy.PromoteNotFound: return "нет кнопки лидерки";
                case HandoverWhy.InputBusy: return "мышь и клавиатура заняты";
                case HandoverWhy.RateLimited: return "игра не принимает строки";
                case HandoverWhy.NotLeader: return "ты не лидер пати";
                case HandoverWhy.NotInParty: return "ты не в пати";
                case HandoverWhy.LeaderNotConfirmed: return "нет подтверждения лидерки";
                case HandoverWhy.WrongLeader: return "лидер не бегун";
                case HandoverWhy.NotAnnounced: return "строка в пати не ушла";
                case HandoverWhy.DidNotLeave: return "не вышел из пати";
                default: return "передача не подтвердилась";
            }
        }

        private static StripItem Item(string key, params Run[] runs) { return new StripItem(key, runs); }
        private static Run Dim(string s) { return new Run(s, RunRole.Dim); }
        private static Run Ledger(string s) { return new Run(s, RunRole.Ledger); }
        private static Run Num(int n) { return Ledger(Int(Math.Max(0, n))); }

        private static string Int(int n)
        {
            return n.ToString(CultureInfo.InvariantCulture);
        }

        // Whole seconds, as a stopwatch shows them; minutes run past 59.
        private static string Mmss(TimeSpan t)
        {
            long total = Math.Max(0L, (long)Math.Floor(t.TotalSeconds));
            return (total / 60).ToString(CultureInfo.InvariantCulture) + ":"
                 + (total % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        // "40 с" under a minute, "3 мин" after; a clock that went back is 0.
        private static string Ago(TimeSpan t)
        {
            long sec = Math.Max(0L, (long)Math.Floor(t.TotalSeconds));
            if (sec < 60) return sec.ToString(CultureInfo.InvariantCulture) + " с";
            return (sec / 60).ToString(CultureInfo.InvariantCulture) + " мин";
        }

        // ------------------------------------------------------ wrapping

        // Items left to right; one that does not fit starts a new line. An item
        // is never split, and one wider than maxWidth stands alone on its line.
        public static List<List<StripItem>> Wrap(IList<StripItem> items, Func<string, int> measure,
                                                 int maxWidth, int gap)
        {
            if (measure == null) throw new ArgumentNullException("measure");
            var lines = new List<List<StripItem>>();
            if (items == null) return lines;
            List<StripItem> line = null;
            int used = 0;
            foreach (StripItem item in items)
            {
                if (item == null) continue;
                int w = measure(item.Text);
                if (line != null && used + gap + w <= maxWidth)
                {
                    line.Add(item);
                    used += gap + w;
                    continue;
                }
                line = new List<StripItem> { item };
                lines.Add(line);
                used = w;
            }
            return lines;
        }

        // ------------------------------------------------------ counters

        // Whispers to me with Time in [now - window, now]. any/lastAgo describe
        // the newest whisper to me at or before now, in or out of the window:
        // "the last one" is worth showing even when the window is empty. A line
        // stamped after now is a clock mix-up and counts for nothing. Both
        // times are local, as FeedLine.Time is.
        public static int WhispersIn(FeedLine[] snapshot, DateTime now, TimeSpan window,
                                     out bool any, out TimeSpan lastAgo)
        {
            any = false;
            lastAgo = TimeSpan.Zero;
            if (snapshot == null) return 0;
            DateTime from = now - window;
            DateTime newest = DateTime.MinValue;
            int count = 0;
            foreach (FeedLine line in snapshot)
            {
                if (line == null || line.Channel != FeedChannel.WhisperIn || line.Time > now) continue;
                if (line.Time >= from) count++;
                if (!any || line.Time > newest) newest = line.Time;
                any = true;
            }
            if (any) lastAgo = now - newest;
            return count;
        }
    }
}
