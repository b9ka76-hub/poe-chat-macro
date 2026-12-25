using System;
using System.Collections.Generic;
using System.Globalization;

namespace PoeChatMacro
{
    // What the engine asks the app to do. Invite and Say become one chat line
    // each on the existing sender thread; NeedsAnswer and StopCycle are UI-only.
    // Note carries nothing but a line for the journal: a decision the owner cannot see any
    // other way, because it ends in the program doing NOTHING. The engine never writes to
    // the journal itself, so saying "here is why I did nothing" needs an action like any
    // other thing it reports.
    internal enum ActionKind { Invite, Say, NeedsAnswer, StopCycle, PartyFilled, ResumeCycle, Note }

    internal struct InviteAction
    {
        public ActionKind Kind;
        public string Name;
        public string Text;

        // What this player owes, in whole divines, when it is NOT the asking
        // price: a haggler taken at his own offer (design section 6). Zero on
        // every other invite and means "the asking price", which is what the
        // ledger has always charged - so no existing path changes.
        public int PriceDiv;

        // Why the haggle rule took him, in the decider's own words. Empty for
        // an ordinary invite. Journalled, so he can see afterwards why somebody
        // was invited at three when he asks four.
        public string Why;

        // The FEED line that caused this action, so the note the program writes lands on the message
        // that really caused the invite and not on whichever line happens to carry the same name - a
        // player who wrote twice has two rows, and guessing between them is the bug. Zero means "no
        // row": an invite by hand, where the click already knows its own row, or an action nothing
        // reads a row from.
        public long FeedId;

        public InviteAction(ActionKind kind, string name, string text)
            : this(kind, name, text, 0, "", 0L)
        {
        }

        public InviteAction(ActionKind kind, string name, string text, int priceDiv, string why)
            : this(kind, name, text, priceDiv, why, 0L)
        {
        }

        public InviteAction(ActionKind kind, string name, string text, int priceDiv, string why,
                            long feedId)
        {
            Kind = kind;
            Name = name;
            Text = text;
            PriceDiv = priceDiv;
            Why = why == null ? "" : why;
            FeedId = feedId;
        }
    }

    // Everything the engine reads from the owner's settings. The answers
    // themselves live in the vocabulary, next to the keywords that choose
    // them, so adding a topic adds its answer in the same place.
    internal sealed class InviteConfig
    {
        public const int AnswersPerMinute = 3;
        public const int ReinviteCap = 2;            // at most twice in a row

        // Taking hagglers (payment-collection design, section 6). His words:
        // "if the party has been filling for more than three minutes, invite
        // the ones who write for less". The defaults are the design's.
        public const int DefaultHaggleDiscountDiv = 1;
        public const double DefaultHaggleAfterMinutes = 3.0;
        public const int DefaultHaggleChancePercent = 25;
        // What the boxes offer. Zero is deliberately out of reach: a zero in a
        // profile is an OLD profile, never his own answer.
        public const int HaggleDiscountMin = 1;
        public const int HaggleDiscountMax = 20;
        public const double HaggleAfterMinutesMax = 60.0;
        public const int HaggleChanceMin = 1;
        public const int HaggleChanceMax = 100;

        // How much under the asking price may still be taken, in whole divines.
        public int AllowedDiscountDiv = DefaultHaggleDiscountDiv;
        // After this long recruiting, a haggler inside the allowance is taken
        // outright instead of on a roll.
        public double HaggleAfterMinutes = DefaultHaggleAfterMinutes;
        // The chance of taking him before that, rolled once per player per round.
        public int HaggleChancePercent = DefaultHaggleChancePercent;
        // Where the roll comes from. Null = a real Random; a test passes its own
        // sequence. Not a setting and never serialised.
        public Haggle.IChance Dice;

        public int Slots = 5;

        // What counts as a full party. Off (the default): the slot count above
        // does - the Nth invite stops the round. On: only the game's own
        // "your party is already full" does, and the invites keep going out
        // until then. Five invites are not five players: somebody declines and
        // somebody never clicks, and the owner is left with a half-empty party
        // and a macro that thinks it is done.
        public bool OnlyGameFull;

        // The screen says somebody left and the party is short again. Off by
        // default - his call: "по факту мы должны остановить набор как только
        // набролось 5 человек". With it on, the round re-opens by itself -
        // but only until the party has been full once (WasFull): after that
        // the recruiting of this round is over for good.
        public bool ResumeOnLeave;
        public List<string> Ignore = new List<string>();
        public Vocabulary Voc = Vocabulary.Default();

        public string Answer(string topicId, bool russian)
        {
            if (!TopicId.IsAnswerable(topicId)) return "";
            Vocabulary v = Voc;
            if (v == null) return "";
            TopicDef t = v.Find(topicId);
            if (t == null) return "";
            string s = russian ? t.Ru : t.En;
            if (s == null) return "";
            // {price} in an answer means the same number the advert and the
            // haggle check use. Without it the price lives in three places
            // and quietly disagrees with itself: the shipped answer said
            // 3 div while the owner charged 4.
            return s.IndexOf("{price}", StringComparison.Ordinal) >= 0
                ? s.Replace("{price}", Classifier.PriceText(Classifier.AskPriceDiv))
                : s;
        }
    }

    // The whole decision layer, as a pure state machine: parsed lines in,
    // actions out. No file I/O, no network, no WinForms, and no clock of its
    // own - `now` always arrives from the caller, so both the per-minute answer
    // limit and the slot cap are testable without sleeping.
    internal sealed class InviteEngine
    {
        private readonly InviteConfig _cfg;
        private readonly Func<string[], string, Verdict> _classify;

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

        // The game itself said the party is full. That beats our own count:
        // the owner may have invited somebody by hand, or somebody from the
        // last run may still be in the party.
        public bool PartyFull;

        // Is there no room for one more? The one reading of a full party, for
        // every path that puts somebody in it: the whisper below, the owner's
        // click (InviteByHand), the phone, and the gate in front of inviting
        // back (MainForm.PartyIsFull -> InviteBack.MayRun).
        //
        // PartyFull alone is NOT that reading, and asking it instead is how a
        // sixth man got in: the ordinary cap stops the cycle without setting
        // the flag (SendInvite below says why - five invites are not five
        // players), so with every slot spent PartyFull is still false, and the
        // invite-back read "there is room" and typed another /invite. With
        // "only the game decides" on, the invite count stops nothing here
        // either - which is what that switch means.
        public bool NoRoom
        {
            get { return PartyFull || (!_cfg.OnlyGameFull && InvitesSent >= _cfg.Slots); }
        }

        // How long this round took to fill, in seconds, or -1 while it has
        // not filled yet. The clock is the caller's, like every other time in
        // here: NewRound(now) starts it, the last invite or the game's own
        // refusal stops it.
        public double FillSeconds = -1.0;
        private DateTime _roundStart = DateTime.MinValue;
        // Where the clock stopped: Stop, or the moment the party filled. While
        // it is MinValue the clock is still running and Elapsed(now) grows.
        private DateTime _roundEnd = DateTime.MinValue;
        // Said "party full" already this round. Both the slot count and the
        // game's refusal can get there, and he must not be told twice.
        private bool _announced;

        // This round has been full, counted: the panel read the slots, or that
        // many walked in. Cleared only by NewRound - pressing Start.
        //
        // What it is for: once the party has filled, the refill must never put
        // the spam back on in this round. His journal of 1.15.0 is why. The
        // party filled at 01:53:53 and the cycle stopped itself ("Party full -
        // 5 on screen."); he never pressed Stop, so the round stayed open and
        // he went off to carry it. At 01:55:41 somebody stepped out of the
        // area, the panel read four, and the refill started the spam again in
        // the middle of the carry - five seconds before he stopped it himself.
        // Again at 02:06:54. His rule, 2026-12-23: «больше не добирать» -
        // another man costs him a press of Start.
        //
        // The game's own refusal does NOT count as a fill: it can land on a
        // party of three (SeeParty below), and the refill while he is still
        // recruiting is the one case that must keep working.
        private bool _wasFull;

        // Read by the refill in SeeParty, and by the tests.
        public bool WasFull { get { return _wasFull; } }

        // ForgetPartyReading ran: the handover gave this round back before the click, so the one rule above
        // is suspended for the next man who steps out. One resume, then it is spent - his «больше не
        // добирать» still holds for the fill after that, and only Start (NewRound) grants another.
        private bool _gaveBack;

        public int Arrived;

        // What the party panel on screen last showed, or -1 when nothing has
        // been read. The log can only count people the program itself invited
        // and saw walk in; the screen counts who is actually in the party,
        // including somebody invited by hand, and notices when one leaves.
        public int Seen = -1;
        private DateTime _seenAt = DateTime.MinValue;

        // How long a reading off the screen keeps speaking for the party.
        // The panel is polled every two seconds, so anything older than this
        // means the screen has gone quiet - the game was alt-tabbed away, it
        // went exclusive fullscreen, or the owner unticked the box - and the
        // count of people who walked in has to take over again.
        public const double ScreenTrustSeconds = 15.0;

        // True while the screen is still the better witness.
        public bool ScreenFresh(DateTime now)
        {
            if (Seen < 0 || _seenAt == DateTime.MinValue) return false;
            double age = (now - _seenAt).TotalSeconds;
            // A reading stamped in the future is a clock that moved, not a
            // fresh one: trust it rather than throw the backstop away.
            if (age < 0.0) return true;
            return age <= ScreenTrustSeconds;
        }

        // What {party} in a cycle step or the advert types: how many the
        // party panel shows out of the slots, "3/5", and nothing at all while
        // the screen is not fresh. Never Arrived: it only counts people the
        // program invited and saw walk in, and it only grows - nobody leaving
        // ever takes it down - so it cannot say who is in the party now.
        public string PartyText(DateTime now)
        {
            if (!ScreenFresh(now)) return "";
            return Seen.ToString(CultureInfo.InvariantCulture) + "/"
                + _cfg.Slots.ToString(CultureInfo.InvariantCulture);
        }

        public readonly List<string> Queue = new List<string>();

        // The record is bounded: an evening of a full party must not turn
        // into an ever-growing list on a thread nobody is watching.
        public const int QueueCap = 60;
        // Raw whispers the owner has to deal with himself, as "name: text".
        public readonly List<string> Pending = new List<string>();

        public InviteEngine(InviteConfig cfg, Func<string[], string, Verdict> classify)
        {
            if (cfg == null) throw new ArgumentNullException("cfg");
            if (classify == null) throw new ArgumentNullException("classify");
            _cfg = cfg;
            _classify = classify;
        }

        public InviteConfig Config { get { return _cfg; } }

        // ---- taking hagglers (design section 6) ----
        //
        // The decider lives here because this is the layer that has all three
        // things it needs: the whisper, the round clock (Elapsed) and the one
        // place a round starts (NewRound). One instance per ledger, exactly as
        // Haggle's own comment demands.
        private Haggle _haggle;

        // Built fresh for a round so the asking price is read LIVE from
        // Classifier.AskPriceDiv - the day he sells at 4, the rule must haggle
        // against 4 and not against the 3 this class was compiled with. The
        // price is a whole number of divines, rounded up, like the ledger's.
        private int _hagglePrice;

        private Haggle NewHaggle()
        {
            _hagglePrice = AskWhole();
            return new Haggle(_hagglePrice, _cfg.AllowedDiscountDiv, _cfg.HaggleAfterMinutes,
                _cfg.HaggleChancePercent, _cfg.Dice);
        }

        // The asking price as a whole number of divines, which is all a price
        // ever is here and in the ledger.
        private static int AskWhole()
        {
            double ask = Classifier.AskPriceDiv > 0 ? Classifier.AskPriceDiv : Classifier.OwnerPriceDiv;
            int whole = (int)Math.Ceiling(ask - 0.0001);
            return whole < 1 ? 1 : whole;
        }

        // The round's decider. Lazy, so an engine that never saw a Start still
        // answers: his own plate invites and a whisper before Start both happen.
        private Haggle Hagglers()
        {
            if (_haggle == null) _haggle = NewHaggle();
            return _haggle;
        }

        // What the last haggle whisper was decided to be. Read by the tests and
        // by nothing else; the journal gets its copy on the action.
        public Haggle.Decision LastHaggle;

        // Pressing Start. The only thing that resets the invite counter: see the
        // plan's correction - RunStart fires on town and hideout loads too, so
        // resetting there would let a sixth invite out mid-run.
        public void NewRound()
        {
            NewRound(DateTime.MinValue);
        }

        public void NewRound(DateTime now)
        {
            _roundStart = now;
            _roundEnd = DateTime.MinValue;
            _announced = false;
            _wasFull = false;
            _gaveBack = false;
            Seen = -1;
            _seenAt = DateTime.MinValue;
            FillSeconds = -1.0;
            InvitesSent = 0;
            Arrived = 0;
            _invited.Clear();
            _invitedEver.Clear();
            _arrived.Clear();
            _answered.Clear();
            _answerTimes.Clear();
            _lastInvited = "";
            _streak = 0;
            PartyFull = false;
            // A new round is a new ledger: the dice are forgotten with it, so a
            // player who lost his roll last round gets a fresh one in this one,
            // and the asking price is read again (NewHaggle).
            if (_haggle != null && _hagglePrice == AskWhole()) _haggle.NewLedger();
            else _haggle = NewHaggle();
            LastHaggle = null;
            // A new party is a new conversation: what somebody said during the
            // last run must not speak for his first word in this one.
            _said.Clear();
            // The queue survives: the names waiting for a slot are the first
            // ones the new round invites. Drain() hands them out.
        }

        // The handover committed at a full party and then gave up before the click, so the round goes back
        // to work (B1). What it needs is ONLY that the panel reading be forgotten: with PartyFull still
        // latched and Seen already equal to the count, SeeParty swallows both the short count and the next
        // full one, and the round would advertise a full party for the rest of its life.
        //
        // It used to ask NewRound for that, which was the only call that cleared the two - and NewRound
        // rebases the whole round. The party is still full and it is the SAME round: it began when he
        // pressed Start, it filled once, and the fill message already told him when. So the clock
        // (_roundStart, _roundEnd), the fill span and the latch that keeps «Пати собрана за ...» from going
        // out twice all stay exactly as they are, and so do the invite counter and who has already been
        // invited, arrived and answered. Rebased instead, the next readable frame re-announced the fill with
        // a span measured from the GIVE-UP (2 seconds where the real fill was 5) - into the journal, the
        // strip, the rail and his phone - and the rail's run clock jumped back to 0:00 mid-round.
        public void ForgetPartyReading()
        {
            Seen = -1;
            _seenAt = DateTime.MinValue;
            PartyFull = false;
            // Once a round has been full a short count never re-opens it (_wasFull, SeeParty), and the
            // give-back is the program itself saying this round continues - so the next man who steps out
            // must re-open it. Clearing _wasFull here did NOT buy that: the party is still full, so the very
            // next readable frame is a full count and SeeParty latches it again before anybody leaves. The
            // round HAS been full, so _wasFull stays true and says so; this says the give-back handed the
            // round back, and the refill honours it exactly once (consumed where it resumes).
            _gaveBack = true;
        }

        // What this person said in the last few minutes, without recording
        // anything. The caller asks for it, classifies off the lock - the
        // gateway call is seconds long and the UI waits on the same lock -
        // and hands the verdict back to FeedClassified.
        public string[] ContextFor(string name, DateTime now)
        {
            return RecentFrom(name, now);
        }

        // Asked before classifying, so an ignored name never costs a call.
        public bool IsIgnored(string name)
        {
            return Has(_cfg.Ignore, name);
        }

        public List<InviteAction> Feed(ChatLine line, DateTime now)
        {
            return Feed(line, now, false, new Verdict(ChatLabel.Junk, TopicId.None));
        }

        // The same thing, with the classification already done elsewhere.
        // The injected classifier is not called at all on this path.
        public List<InviteAction> FeedClassified(ChatLine line, DateTime now, Verdict verdict)
        {
            return Feed(line, now, true, verdict);
        }

        private List<InviteAction> Feed(ChatLine line, DateTime now, bool haveVerdict,
            Verdict given)
        {
            List<InviteAction> acts = new List<InviteAction>();

            // Slots freed since the last line (by NewRound) go out first.
            DrainInto(acts, now);

            switch (line.Kind)
            {
                case ChatKind.Whisper:
                    OnWhisper(line, now, acts, haveVerdict, given);
                    break;

                case ChatKind.Joined:
                    if (Has(_invitedEver, line.Name) && !Has(_arrived, line.Name))
                    {
                        _arrived.Add(line.Name);
                        Arrived++;

                        // People in the party are the only honest measure of a
                        // full one. Invites are not players: somebody declines
                        // and somebody never clicks, which is why the owner can
                        // let the game decide instead of counting invites - and
                        // the game only refuses when the macro tries to add one
                        // more, so with nobody else writing it would never say
                        // anything at all. Measured on a real evening: his party
                        // filled and he was told nothing.
                        // Only while nothing better is watching. While the
                        // screen is reporting a readable count it decides:
                        // this counter can only ever grow, so two players who
                        // joined and left would still be counted and the round
                        // would end with three people in it.
                        // It has to hand the job back when it goes quiet.
                        // Alt-tabbing for the rest of the round, switching to
                        // exclusive fullscreen or unticking the box all stop
                        // the readings dead, and a frozen count must not take
                        // the backstop down with it for the rest of the round.
                        if (!PartyFull && !ScreenFresh(now) && Arrived >= _cfg.Slots)
                        {
                            PartyFull = true;
                            // Counted full: the refill is done for this round.
                            // Only here, where the tally is actually believed -
                            // Arrived alone proves nothing while the screen is
                            // the witness, because it only ever grows (two who
                            // joined and left are still in it).
                            _wasFull = true;
                            StopFull(now, acts, line.Name,
                                "Party full - " + Arrived + " in the party.");
                        }
                    }
                    break;

                case ChatKind.PartyFull:
                    // Stop everything that puts people in the party, and stop
                    // advertising for more: both are pointless now, and the
                    // spam costs him trade-chat throttling for nothing.
                    if (!PartyFull)
                    {
                        PartyFull = true;
                        StopFull(now, acts, "", "The game says the party is full.");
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
                    // The context window goes with the answered-topic memory,
                    // not past it: otherwise a bare "ага" after a zone load is
                    // re-read with the question it follows and the same answer
                    // is sent to the same person twice.
                    _said.Clear();
                    break;
            }

            return acts;
        }

        // Hand out queued names while slots remain. Called at the head of every
        // Feed and directly by the UI after NewRound.
        public List<InviteAction> Drain(DateTime now)
        {
            List<InviteAction> acts = new List<InviteAction>();
            DrainInto(acts, now);
            return acts;
        }

        // Deliberately empty. "Waiting for a slot" is a record of who asked
        // while the party was full, not a plan: inviting those names when the
        // next round opens would spend his five slots on people who asked
        // half an hour ago and have long since gone with somebody else. If
        // one of them still wants in, he writes again and is invited like
        // anybody else - and then he comes off the list.
        private void DrainInto(List<InviteAction> acts, DateTime now)
        {
        }

        private void OnWhisper(ChatLine line, DateTime now, List<InviteAction> acts,
            bool haveVerdict, Verdict given)
        {
            string name = line.Name;
            if (string.IsNullOrEmpty(name)) return;
            if (IsIgnored(name)) return;                 // the ignore list wins over everything

            string text = line.Text == null ? "" : line.Text;
            string[] history = RecentFrom(name, now);
            Remember(name, text, now);

            Verdict v = haveVerdict ? given : _classify(history, text);

            if (v.Label == ChatLabel.Question)
            {
                OnQuestion(line, v.Topic, now, acts);
                return;
            }

            // A haggle is no longer silence: the rule of section 6 gets a say,
            // and a small enough discount late enough in the round is an invite
            // at HIS price. Everything the rule does not take stays exactly as
            // it was - shown in the feed, no invite, no answer.
            if (v.Label == ChatLabel.Haggle)
            {
                OnHaggle(line, text, now, acts);
                return;
            }

            if (v.Label != ChatLabel.Buy) return;        // thanks, junk: silence

            // Review Focus 4: the same person writing '+' twenty times is one
            // invite. Remember() keeps the list free of duplicates, so the
            // repeats cost nothing - and being on that list must NOT silence
            // him: it is a record of an old request, and asking again in a
            // round with room is a new one.
            if (Has(_invited, name)) return;

            // Re-invite at most twice in a row; after that the owner decides.
            if (Same(_lastInvited, name) && _streak >= InviteConfig.ReinviteCap)
            {
                AddPending(line, acts);
                return;
            }

            if (NoRoom) Remember(name);
            else SendInvite(name, acts, now, 0, "", line.FeedId);
        }

        // One journal line about a haggler, through the actions like everything else
        // the engine reports. The caller says what happened; the name and the
        // asking price are added here so every line reads the same way.
        private void Note(List<InviteAction> acts, string name, string what)
        {
            if (acts == null) return;
            acts.Add(new InviteAction(ActionKind.Note, name,
                "haggle " + (name == null ? "" : name) + ": " + what
                + " (asking " + _hagglePrice.ToString(CultureInfo.InvariantCulture) + ")"));
        }

        private static string Taken(Haggle.Decision d)
        {
            return "taken at " + d.PriceDiv.ToString(CultureInfo.InvariantCulture)
                + " div - " + d.Reason;
        }

        // Somebody offered less than the asking price. Design section 6.
        //
        // The clock is the round's own (Elapsed): it starts at the Start that
        // began this ledger and freezes while the round is stopped, which is
        // exactly "recruiting has run, stopped time excluded". Before any Start
        // it is -1, read here as nought minutes - the roll, not the free pass.
        private void OnHaggle(ChatLine line, string text, DateTime now, List<InviteAction> acts)
        {
            double sec = Elapsed(now);
            double minutes = sec > 0 ? sec / 60.0 : 0.0;

            Haggle.Decision d = Hagglers().Decide(line.Name, text, minutes);
            LastHaggle = d;

            // TooCheap, NotTaken, TakeLater, NotHaggling, NoOffer: as before -
            // the owner sees the line in the feed and decides for himself. But the
            // journal now says so, because the reason is the only place the dice
            // show: "won the roll" means he was taken EARLY by luck, "recruiting
            // longer than N min" means the rule took him by the clock, as designed.
            // Until this, every refusal was silent and the roll could not be seen
            // working at all.
            if (d.Action != Haggle.HaggleAction.TakeNow)
            {
                Note(acts, line.Name, "not taken - " + d.Reason);
                return;
            }

            // The same gates a buy whisper goes through, in the same order: a
            // discount is not a reason to spend a sixth slot or to re-invite a
            // third time. Each one says itself: a taken haggler who never gets an
            // invite is exactly the gap worth seeing.
            if (Has(_invited, line.Name))
            {
                Note(acts, line.Name, Taken(d) + " but not invited - he is already in");
                return;
            }
            if (Same(_lastInvited, line.Name) && _streak >= InviteConfig.ReinviteCap)
            {
                Note(acts, line.Name, Taken(d) + " but not invited - the re-invite cap; written down");
                AddPending(line, acts);
                return;
            }

            if (NoRoom)
            {
                Note(acts, line.Name, Taken(d) + " but not invited - no room; written down");
                Remember(line.Name);
                return;
            }
            SendInvite(line.Name, acts, now, d.PriceDiv, d.Reason, line.FeedId);
        }

        // Writes a name onto "Waiting for a slot", newest last, without
        // duplicates and without growing for ever.
        private void Remember(string name)
        {
            Remove(Queue, name);
            Queue.Add(name);
            if (Queue.Count > QueueCap) Queue.RemoveRange(0, Queue.Count - QueueCap);
        }

        // One reading of the party panel. The caller only passes a count it
        // trusts: an unreadable frame never reaches here, so this never has to
        // guess what "0" meant.
        //
        // The same count may come again on every poll. That keeps the screen
        // the party's witness (ScreenFresh) and acts on nothing: only a
        // different count is news. The three on screen after the game refused
        // an invite ("your party is already full") are the three it showed
        // before the refusal - nobody left - and re-opening the round on them
        // with Refill on would loop on every poll: resume, invite, refusal,
        // resume. NewRound forgets the reading, so the first one of a new
        // round is always news.
        public List<InviteAction> SeeParty(int count, DateTime now)
        {
            return SeeParty(count, now, true);
        }

        // runOn: the owner's run is on. A refill re-opens the round only then.
        // After he stops the run himself the party may empty in front of the
        // panel - he left, he kicked somebody, the next round is not his yet -
        // and that must not start the spam again behind his back (seen twice
        // in his journal of 1.14.0: Stop, then 0.3 s later "resume - 0 of 5").
        // A stop the engine asked for because the party filled leaves runOn
        // set, which is exactly when the refill is wanted.
        public List<InviteAction> SeeParty(int count, DateTime now, bool runOn)
        {
            var acts = new List<InviteAction>();
            if (count < 0) return acts;
            bool same = count == Seen;
            Seen = count;
            _seenAt = now;
            if (same) return acts;

            if (count >= _cfg.Slots)
            {
                // The party is full on the panel, which is the count he trusts:
                // this round has been full, whatever happens to it afterwards.
                // Outside the announcement below on purpose - the game may have
                // called it full first, and the panel confirming it is still
                // the moment the refill is over.
                _wasFull = true;
                if (!PartyFull)
                {
                    PartyFull = true;
                    StopFull(now, acts, "", "Party full - " + count + " on screen.");
                }
                return acts;
            }

            // Short again. Whether that re-opens the round is his setting - and
            // never once this round has been full (WasFull, above): from then
            // on a free slot is his to fill, by pressing Start. The one
            // exception is a round the handover gave back (_gaveBack): that is
            // the program saying this round is still recruiting.
            if (PartyFull && (!_wasFull || _gaveBack) && _cfg.ResumeOnLeave && runOn)
            {
                PartyFull = false;
                // The give-back bought this one resume and no more.
                _gaveBack = false;
                // The budget follows the truth: with two of five gone, two
                // more may be invited, whatever the invite counter said.
                InvitesSent = count;
                // The round is open again, so the last fill time is the last
                // fill's news. Clearing the flag without clearing the span
                // let the next refusal re-announce the OLD seconds: the same
                // "Пати собрана за 0:15" landed on his phone twice, and once
                // more for every player who left after that.
                _announced = false;
                FillSeconds = -1.0;
                _roundEnd = DateTime.MinValue;
                acts.Add(new InviteAction(ActionKind.ResumeCycle, "",
                    "resume - " + count + " of " + _cfg.Slots + " on screen."));
            }
            return acts;
        }

        public void ClearQueue()
        {
            Queue.Clear();
        }

        // priceDiv: 0 for an ordinary invite - the ledger charges the asking
        // price, as it always has. A taken haggler carries HIS number, and that
        // is the one the row and the collection use.
        //
        // feedId: the overlay row this invite answers, carried on the action so
        // the note goes onto the message that caused it. 0 where there is none.
        private void SendInvite(string name, List<InviteAction> acts, DateTime now,
            int priceDiv, string why, long feedId)
        {
            // Somebody who was written down and asked again is being dealt
            // with now, so he leaves the list.
            Remove(Queue, name);

            if (Same(_lastInvited, name)) _streak++;
            else { _lastInvited = name; _streak = 1; }

            // What he said to get invited is spent. Without this, a player who
            // leaves the area (which clears _invited) and then types anything
            // neutral gets re-read together with his old "+" and burns a
            // second slot out of five.
            RemoveSaid(name);

            _invited.Add(name);
            if (!Has(_invitedEver, name)) _invitedEver.Add(name);
            InvitesSent++;

            acts.Add(new InviteAction(ActionKind.Invite, name, "/invite " + name, priceDiv, why, feedId));

            // The cap counts invites sent, not arrivals: the fifth one also
            // stops the spam cycle and lets the owner take over. Unless the
            // owner said the game is the only judge of a full party - then this
            // count stops nothing and only the game's refusal does.
            if (!_cfg.OnlyGameFull && InvitesSent >= _cfg.Slots)
            {
                StopFull(now, acts, name, "Party full - " + InvitesSent + " invited.");
            }
        }

        // The invite-back read somebody's party invite off the screen and
        // typed "/invite <name>" for him, outside this engine. It has to be
        // told: his join is an arrival like any invitee's (the Joined case
        // matches _invitedEver - the live journal showed them walking in with
        // arrived=0), and his own '+' must not type a second /invite. He is
        // not one of the invites the round spends: InvitesSent, the re-invite
        // streak, the waiting list and what he said are left as they were.
        public void InvitedBack(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (!Has(_invitedEver, name)) _invitedEver.Add(name);
            if (!Has(_invited, name)) _invited.Add(name);
        }

        // A question is answered, never invited: with only five invites to
        // spend, one must not go to somebody still deciding. The owner answers,
        // the buyer writes "тогда +", and that '+' is what triggers the invite.
        private void OnQuestion(ChatLine line, string topic, DateTime now, List<InviteAction> acts)
        {
            if (!TopicId.IsAnswerable(topic))
            {
                AddPending(line, acts);
                return;
            }

            string key = line.Name + "|" + TopicId.Norm(topic);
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

        // ---- the per-person context window ----
        //
        // One person's last few whispers, so three fragments typed in a row
        // are read as one thought instead of three strangers. Kept here
        // rather than in the classifier because this is the layer that knows
        // who said what; the classifier stays a pure function of its input.

        private sealed class Said
        {
            public string Name;
            public string Text;
            public DateTime At;
        }

        private readonly List<Said> _said = new List<Said>();

        // What this person wrote before the message being judged, oldest
        // first, inside the window. Anything older is forgotten: a question
        // from an hour ago says nothing about "+" now.
        private string[] RecentFrom(string name, DateTime now)
        {
            Forget(now);
            List<string> xs = new List<string>();
            for (int i = 0; i < _said.Count; i++)
                if (Same(_said[i].Name, name)) xs.Add(_said[i].Text);
            if (xs.Count > Classifier.ContextMessages)
                xs.RemoveRange(0, xs.Count - Classifier.ContextMessages);
            return xs.ToArray();
        }

        private void Remember(string name, string text, DateTime now)
        {
            if (string.IsNullOrEmpty(text)) return;
            Said s = new Said();
            s.Name = name;
            s.Text = text;
            s.At = now;
            _said.Add(s);

            // Bound the list by people, not only by time: a busy hour must not
            // turn into an ever-growing list on a thread nobody is watching.
            int cap = Classifier.ContextMessages * 40;
            if (_said.Count > cap) _said.RemoveRange(0, _said.Count - cap);
        }

        // Stops the fill clock, once. A second full-party line, or an invite
        // after the game already refused one, must not move the number he is
        // reading.
        // Says, once per round, that the party is full - and how long it took,
        // in seconds, or "" for a round nobody timed. The engine states the
        // fact; what the form does with it (a line in the feed, a message on
        // his phone) is the form's business.
        //
        // Hands the PartyFilled action BACK instead of adding it, and says false when this round
        // has already announced itself. The caller adds it after its own StopCycle line: the stop is
        // the signal "enough, stop the spam" and may not wait behind anything, least of all behind a
        // briefing whose length is the owner's to type (StopFull below).
        private bool StopClock(DateTime now, out InviteAction filled)
        {
            filled = new InviteAction(ActionKind.PartyFilled, "", "");
            if (_announced) return false;
            _announced = true;

            string span = "";
            if (FillSeconds < 0 && _roundStart != DateTime.MinValue)
            {
                double sec = (now - _roundStart).TotalSeconds;
                FillSeconds = sec < 0 ? 0 : sec;
                StopRound(now);
                span = ((int)Math.Round(FillSeconds)).ToString(CultureInfo.InvariantCulture);
            }
            else if (FillSeconds >= 0)
            {
                span = ((int)Math.Round(FillSeconds)).ToString(CultureInfo.InvariantCulture);
            }

            filled = new InviteAction(ActionKind.PartyFilled, "", span);
            return true;
        }

        // The party is full: stop the cycle, THEN say it is full. One order, one place, for all four
        // ways a round can fill (the game's refusal, the screen count, the panel count, the last
        // invite) - the owner reads the stop reason in the status line the moment it happens, and
        // the full-party briefing follows it.
        private void StopFull(DateTime now, List<InviteAction> acts, string name, string why)
        {
            InviteAction filled;
            bool say = StopClock(now, out filled);
            if (acts == null) return;
            acts.Add(new InviteAction(ActionKind.StopCycle, name, why));
            if (say) acts.Add(filled);
        }

        // Pressing Stop. Freezes the clock where it stands, once: a second Stop,
        // or anything that happens afterwards, must not move the number he is
        // reading.
        public void StopRound(DateTime now)
        {
            if (_roundStart == DateTime.MinValue) return;
            if (_roundEnd != DateTime.MinValue) return;
            _roundEnd = now < _roundStart ? _roundStart : now;
        }

        // True while the run clock is counting.
        public bool ClockRunning
        {
            get { return _roundStart != DateTime.MinValue && _roundEnd == DateTime.MinValue; }
        }

        // Seconds since Start, or -1 if Start was pressed without a clock. Once
        // the clock has stopped this is the frozen span, whatever `now` says.
        public double Elapsed(DateTime now)
        {
            if (_roundStart == DateTime.MinValue) return -1.0;
            DateTime at = _roundEnd != DateTime.MinValue ? _roundEnd : now;
            double sec = (at - _roundStart).TotalSeconds;
            return sec < 0 ? 0 : sec;
        }

        private void RemoveSaid(string name)
        {
            for (int i = _said.Count - 1; i >= 0; i--)
                if (Same(_said[i].Name, name)) _said.RemoveAt(i);
        }

        private void Forget(DateTime now)
        {
            DateTime cut = now.AddMinutes(-Classifier.ContextMinutes);
            for (int i = _said.Count - 1; i >= 0; i--)
                if (_said[i].At <= cut) _said.RemoveAt(i);
        }

        // Exposed for the tests and for the decision log: how much context the
        // next whisper from this person would carry.
        public int ContextSize(string name, DateTime now)
        {
            return RecentFrom(name, now).Length;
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

        // ---- the owner's own click ----

        // The same gates a buy whisper goes through, in the same order, but
        // nothing is written down as if he had said something: no "+" in his
        // context (it would ride along with his next real whisper to the
        // model), no Pending entry, no question for the owner - the click IS
        // the owner's answer. A full party is a plain no: the queue is a
        // record nobody invites from, so putting him there would only make
        // him look handled. Apply every action in `acts`, in order: the last
        // slot also brings PartyFilled and StopCycle.
        public HandOutcome InviteByHand(string name, DateTime now, List<InviteAction> acts)
        {
            if (string.IsNullOrWhiteSpace(name)) return HandOutcome.NoName;
            if (IsIgnored(name)) return HandOutcome.Ignored;
            if (Has(_invited, name)) return HandOutcome.AlreadyInvited;
            if (Same(_lastInvited, name) && _streak >= InviteConfig.ReinviteCap)
                return HandOutcome.ReinviteCap;
            if (NoRoom) return HandOutcome.PartyFull;
            // No feed id: the click already knows its own row and the host writes the note on it
            // from HandText, so carrying one here would write the same note twice.
            SendInvite(name, acts, now, 0, "", 0L);
            return HandOutcome.Invited;
        }

        // One status word for the overlay row the click came from.
        internal static string HandText(HandOutcome o, int sent, int slots)
        {
            switch (o)
            {
                case HandOutcome.Invited: return "позван " + sent + "/" + slots;
                case HandOutcome.Queued: return "в очереди";
                case HandOutcome.PartyFull: return "пати полная";
                case HandOutcome.AlreadyInvited: return "уже позван";
                case HandOutcome.ReinviteCap: return "лимит повторов";
                case HandOutcome.Ignored: return "в игноре";
                default: return "нет ника";
            }
        }

        // What a click on [+] came to. Queued is kept for the overlay's wording,
        // but InviteByHand never returns it: nothing invites from the queue.
        internal enum HandOutcome { Invited, Queued, PartyFull, AlreadyInvited, ReinviteCap, Ignored, NoName }
    }
}
