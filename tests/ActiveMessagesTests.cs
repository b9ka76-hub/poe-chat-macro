// The top of the overlay: the personal whispers nobody has answered yet, pinned above the feed and
// emptying themselves as the program works. Subjects: src\ActiveMessages.cs, the strip's second
// payload in src\OverlayHost.cs, and the ONE seam (MainForm.MarkAnswered) that both the manual and
// the automatic paths go through. Contract:
// docs\superpowers\specs\2026-12-23-active-messages-design.md.
//
// Somebody is playing on the machine these run on, so NO window is ever shown: OverlayHost.Shower is
// swapped for one that only makes the handle. Nothing is typed, clicked or pressed, and every name
// and chat line in this file is invented.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal static class ActiveMessagesTests
    {
        private const string Seller = "Testy_Seller";          // him
        private const string Buyer = "Testy_Buyer";
        private const string Other = "Testy_Other";

        private static readonly DateTime At = new DateTime(2026, 12, 23, 22, 0, 0);

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.NonPublic | BindingFlags.Public;

        private static object F(object o, string name)
        {
            FieldInfo fi = o.GetType().GetField(name, Any);
            if (fi == null) throw new Exception("no field " + name);
            return fi.GetValue(o);
        }

        private static void SetF(object o, string name, object value)
        {
            FieldInfo fi = o.GetType().GetField(name, Any);
            if (fi == null) throw new Exception("no field " + name);
            fi.SetValue(o, value);
        }

        private static object Call(object o, string name, params object[] args)
        {
            foreach (MethodInfo cand in o.GetType().GetMethods(Any))
                if (cand.Name == name && cand.GetParameters().Length == args.Length)
                    return cand.Invoke(o, args);
            throw new Exception("no method " + name + "/" + args.Length);
        }

        // A handle, no window.
        private static void HandleOnly(Form w)
        {
            IntPtr unused = w.Handle;
            GC.KeepAlive(unused);
        }

        private static void Run(string suite, Action test)
        {
            TestKit.Suite(suite);
            Action<Form> was = OverlayHost.Shower;
            OverlayHost.Shower = HandleOnly;
            try { test(); }
            catch (Exception ex)
            {
                TestKit.Check(false, "the test ran to its end", ex.GetType().Name + ": " + ex.Message);
            }
            finally { OverlayHost.Shower = was; }
        }

        public static int RunAll()
        {
            Run("Active: a whisper to him is in BOTH places at once", BothPlacesAtOnce);
            Run("Active: the program's own reply takes it off the top", TheProgramsReplyClearsTheTop);
            Run("Active: an automatic invite clears the top AND notes the right row",
                AnAutoInviteClearsTheTopAndNotesTheRow);
            Run("Active: the program's note reads the same as his own", TheNoteReadsLikeHisOwn);
            Run("Active: the line id travels on the action, not guessed from the name",
                TheLineIdTravelsOnTheAction);
            Run("Active: two whispers from one player both leave on one answer", OneAnswerClearsTheMan);
            Run("Active: a man who wrote three times takes ONE row, and it says so",
                OneRowPerManHoweverTalkative);
            Run("Active: a sixth whisper does not put the strip over five rows", TheCapIsFiveAndQueues);
            Run("Active: a global line with his name never reaches the top", GlobalNeverReachesTheTop);
            Run("Active: the feed keeps every line regardless", TheFeedKeepsEveryLine);
            Run("Active: the top survives a close and a profile load", TheTopSurvivesAReopen);
            return TestKit.Fails;
        }

        // ------------------------------------------------------------------ the plumbing

        // A form the suites build and never show, with the overlay open on a handle. Everything the
        // feature touches is real: the real ChatFeed, the real OverlayHost, the real window.
        private static MainForm Opened(out ChatFeed feed, out OverlayChatWindow window)
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            SetF(f, "characterName", Seller);
            f.SetOverlayOn(true);
            feed = (ChatFeed)F(f, "feed");
            OverlayHost host = (OverlayHost)F(f, "overlay");
            window = host.Window;
            window.ClientSize = new Size(OverlayChatWindow.DefaultW, OverlayChatWindow.DefaultH);
            return f;
        }

        private static FeedLine Whisper(ChatFeed feed, string who, string text)
        {
            return feed.Add(At, FeedChannel.WhisperIn, who, "", text, true);
        }

        // What the window is showing at the top, in the order it paints them.
        private static List<string> Pinned(OverlayChatWindow w)
        {
            var said = new List<string>();
            for (int i = 0; i < w.ActiveLineCount; i++) said.Add(w.ActiveAt(i).Text);
            return said;
        }

        private static bool Mentions(List<string> rows, string who)
        {
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].IndexOf(who, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        // How many lines of the SCROLLING feed carry that name. The feed is history and nothing is
        // ever taken out of it, so this is what proves the pinned copy really is a copy.
        private static int FeedRowsAbout(OverlayChatWindow w, string who)
        {
            int n = 0;
            for (int i = 0; i < w.LineCount; i++)
            {
                OverlayLine l = w.LineAt(i);
                if (l.Kind != OverlayLineKind.Message) continue;
                if (l.Text != null && l.Text.IndexOf(who, StringComparison.Ordinal) >= 0) n++;
            }
            return n;
        }

        // ------------------------------------------------------------------ the two places

        private static void BothPlacesAtOnce()
        {
            ChatFeed feed;
            OverlayChatWindow w;
            MainForm f = Opened(out feed, out w);
            try
            {
                FeedLine line = Whisper(feed, Buyer, "+ беру");
                Call(f, "RefreshOverlay");

                TestKit.Ok(line != null && line.Channel == FeedChannel.WhisperIn,
                    "the whisper went into the feed as a whisper to him");
                TestKit.Eq(FeedRowsAbout(w, Buyer), 1, "it is in the scrolling feed, as before");

                TestKit.Eq(w.ActiveLineCount, 1, "and pinned at the top at the same time");
                TestKit.Ok(Mentions(Pinned(w), Buyer), "the pinned row names the man who wrote   ["
                    + string.Join(" / ", Pinned(w).ToArray()) + "]");

                // The to-do list is ABOVE the status facts: the very top is what he reads without
                // looking for it.
                TestKit.Ok(w.StripLineCount >= 2, "the strip has the pinned row and the facts");
                TestKit.Eq(w.StripLineAt(0).Items[0].Key, ActiveMessages.Key,
                    "and the pinned row is the FIRST line of the strip, above «пати»");

                // BOTH roads to the window carry it, and each on its own. A new chat line calls
                // Reload (the feed's own Changed event) and the rail's half-second clock calls
                // Refresh: if only one of them fed the strip, a whisper would reach the top either
                // only on the next tick or only on the next line.
                OverlayHost host = (OverlayHost)F(f, "overlay");
                host.Window.SetActive(null);
                TestKit.Eq(w.ActiveLineCount, 0, "cleared, to see which call puts it back");
                host.Reload();
                TestKit.Eq(w.ActiveLineCount, 1, "a new chat line's own Reload pins it at once");

                host.Window.SetActive(null);
                TestKit.Eq(w.ActiveLineCount, 0, "cleared again");
                host.Refresh();
                TestKit.Eq(w.ActiveLineCount, 1, "and the rail's half-second Refresh pins it too");

                // The top is a to-do list, not a view of the feed: unticking «@вх» to quiet the feed
                // does NOT empty it (his decision, 2026-12-23). A to-do list that vanishes because of
                // a tick box is the worse failure.
                SetF(f, "feedFilter", FeedFilter.AllOn().WithWhispersIn(false));
                Call(f, "RefreshOverlay");
                TestKit.Eq(FeedRowsAbout(w, Buyer), 0, "unticked, it is out of the scrolling feed");
                TestKit.Eq(w.ActiveLineCount, 1, "but still pinned at the top, waiting for an answer");
            }
            finally { f.Dispose(); }
        }

        // ------------------------------------------------------------------ how it leaves

        private static void TheProgramsReplyClearsTheTop()
        {
            ChatFeed feed;
            OverlayChatWindow w;
            MainForm f = Opened(out feed, out w);
            try
            {
                Whisper(feed, Buyer, "сколько стоит");
                Call(f, "RefreshOverlay");
                TestKit.Eq(w.ActiveLineCount, 1, "his question is waiting at the top");

                // The program answers by itself: the engine's Say, through the one place every
                // engine action becomes app behaviour.
                Call(f, "ApplyInviteAction",
                    new InviteAction(ActionKind.Say, Buyer, "4 дива с человека"));
                Call(f, "RefreshOverlay");

                TestKit.Ok(f.ActiveMessagesNow.IsAnswered(Buyer),
                    "the program's own reply counts as answering the man");
                TestKit.Eq(w.ActiveLineCount, 0,
                    "so it is gone from the top with no gesture from him");
                TestKit.Eq(FeedRowsAbout(w, Buyer), 1, "and still in the feed below");
            }
            finally { f.Dispose(); }
        }

        private static InviteEngine Engine(int sent, int slots)
        {
            InviteConfig cfg = new InviteConfig();
            cfg.Slots = slots;
            InviteEngine e = new InviteEngine(cfg, Classifier.ByWords);
            e.InvitesSent = sent;
            return e;
        }

        // The gap he found: the automatic invite journalled, paid and posted its line and left the
        // feed row BARE, so two whispers looked identical while one was already handled. And the row
        // it marks has to be the one that caused the invite - a player who wrote twice has two.
        private static void AnAutoInviteClearsTheTopAndNotesTheRow()
        {
            ChatFeed feed;
            OverlayChatWindow w;
            MainForm f = Opened(out feed, out w);
            try
            {
                SetF(f, "engine", Engine(3, 5));
                FeedLine first = Whisper(feed, Buyer, "привет, это ещё актуально");
                FeedLine asked = Whisper(feed, Buyer, "+");
                Call(f, "RefreshOverlay");
                TestKit.Eq(w.ActiveLineCount, 1, "he wrote twice and takes ONE row at the top");

                // The engine's own invite, carrying the line that caused it.
                Call(f, "ApplyInviteAction", new InviteAction(ActionKind.Invite, Buyer,
                    "/invite " + Buyer, 0, "", asked.Id));
                Call(f, "RefreshOverlay");

                TestKit.Eq(w.ActiveLineCount, 0,
                    "an invite the PROGRAM sent takes him off the top: the deal is done");
                TestKit.Eq(w.NoteOf(asked.Id), "позван 3/5",
                    "and the program writes the note his own [+] writes, on the row that caused it");
                TestKit.Eq(w.NoteOf(first.Id), "",
                    "not on his other message, which caused nothing");

                // The note is a line of the feed, where he reads it.
                bool drawn = false;
                for (int i = 0; i < w.LineCount; i++)
                    if (w.LineAt(i).Text == "→ позван 3/5") drawn = true;
                TestKit.Ok(drawn, "the note is painted under that row");
            }
            finally { f.Dispose(); }
        }

        private static void TheNoteReadsLikeHisOwn()
        {
            TestKit.Eq(MainForm.InviteNote(3, 5, 0), "позван 3/5",
                "the program's note reads exactly like his own click's");
            TestKit.Eq(InviteEngine.HandText(InviteEngine.HandOutcome.Invited, 3, 5),
                MainForm.InviteNote(3, 5, 0),
                "because both come out of the one vocabulary");
            TestKit.Eq(MainForm.InviteNote(3, 5, 3), "позван 3/5 за 3д",
                "and a haggler's row says what he was really promised");
        }

        // The id is carried ON THE ACTION rather than looked up by name afterwards: a player who
        // wrote twice has two rows, and a lookup by name cannot say which of them bought. This is the
        // engine's half of that - the field is filled in where the invite is decided.
        private static void TheLineIdTravelsOnTheAction()
        {
            InviteEngine e = Engine(0, 5);
            ChatLine line = ChatLog.Parse("2026/12/23 22:00:00 1 x [INFO Client 1] @From "
                                          + Buyer + ": +");
            TestKit.Eq(line.Kind, ChatKind.Whisper, "the log line parsed as a whisper");
            line.FeedId = 77;                       // what the watcher stamps on it

            List<InviteAction> acts = e.Feed(line, At);
            InviteAction invite = new InviteAction(ActionKind.NeedsAnswer, "", "");
            bool found = false;
            for (int i = 0; i < acts.Count; i++)
                if (acts[i].Kind == ActionKind.Invite) { invite = acts[i]; found = true; }

            TestKit.Ok(found, "his '+' asked the engine for an invite");
            TestKit.Eq(invite.Name, Buyer, "for him");
            TestKit.Eq(invite.FeedId, 77L,
                "and the action carries the feed line that caused it, not a name to guess from");

            // An invite BY HAND carries none: the click already knows its own row, and a second note
            // written from the action would double his own.
            var byHand = new List<InviteAction>();
            InviteEngine h = Engine(0, 5);
            h.InviteByHand(Other, At, byHand);
            bool hand = false;
            for (int i = 0; i < byHand.Count; i++)
                if (byHand[i].Kind == ActionKind.Invite) { hand = true; TestKit.Eq(byHand[i].FeedId, 0L,
                    "an invite by hand carries no row: the click writes its own note"); }
            TestKit.Ok(hand, "and the hand path really did invite");
        }

        // «Отвечаешь человеку, а не строчке»: one reply, and every whisper of his leaves.
        private static void OneAnswerClearsTheMan()
        {
            ChatFeed feed;
            OverlayChatWindow w;
            MainForm f = Opened(out feed, out w);
            try
            {
                Whisper(feed, Buyer, "беру одну");
                Whisper(feed, Buyer, "ты тут?");
                Whisper(feed, Other, "+");
                Call(f, "RefreshOverlay");
                TestKit.Eq(w.ActiveLineCount, 2,
                    "three whispers, two men, two rows - he wrote twice and takes one");
                TestKit.Ok(Mentions(Pinned(w), Buyer) && Mentions(Pinned(w), Other),
                    "both men are up there   [" + string.Join(" / ", Pinned(w).ToArray()) + "]");

                // A reply he typed himself, through the overlay's own field.
                Call(f, "OverlayDid", Buyer, "reply", "да, пиши");
                Call(f, "RefreshOverlay");

                TestKit.Eq(w.ActiveLineCount, 1,
                    "one answer took BOTH of his messages off the top");
                TestKit.Ok(!Mentions(Pinned(w), Buyer),
                    "nothing of his is left up there, not even his older line");
                TestKit.Ok(Mentions(Pinned(w), Other),
                    "and the other man is still waiting   [" + string.Join(" / ", Pinned(w).ToArray()) + "]");

                // His own [x] is the fourth thing that counts as answered.
                Call(f, "OverlayDid", Other, "skip", null);
                Call(f, "RefreshOverlay");
                TestKit.Eq(w.ActiveLineCount, 0, "and his [x] clears the last one");
            }
            finally { f.Dispose(); }
        }

        // One row per MAN, not per whisper - decision 4 carried through to the display. Pinning each
        // LINE was the first build of this: one talkative buyer writing three times took three of the
        // five slots and the other four people were not seen at all.
        private static void OneRowPerManHoweverTalkative()
        {
            ChatFeed feed;
            OverlayChatWindow w;
            MainForm f = Opened(out feed, out w);
            try
            {
                Whisper(feed, Buyer, "привет");
                Whisper(feed, Buyer, "это ещё актуально");
                FeedLine newest = Whisper(feed, Buyer, "+ беру");
                Whisper(feed, Other, "сколько");
                Call(f, "RefreshOverlay");

                TestKit.Eq(w.ActiveLineCount, 2,
                    "four whispers from two men make two rows, not four");

                // The model is where the rule lives: one entry per man, with the count on it.
                List<ActiveMan> men = ActiveMessages.Pick(feed.Snapshot(), f.ActiveMessagesNow);
                TestKit.Eq(men.Count, 2, "the model hands out one entry per man");
                int his = men[0].Line.Name == Buyer ? 0 : 1;
                TestKit.Eq(men[his].Count, 3, "and counts the three whispers he really sent");
                TestKit.Eq(men[his].Line.Id, newest.Id,
                    "the row carries his NEWEST whisper: what he most recently wants");
                TestKit.Eq(men[1 - his].Count, 1, "the man who wrote once has a count of one");

                // What the row says. His own word for a whisper, and nothing at all at one.
                string talkative = "";
                string quiet = "";
                for (int i = 0; i < w.ActiveLineCount; i++)
                {
                    string text = w.ActiveAt(i).Text;
                    if (text.IndexOf(Buyer, StringComparison.Ordinal) >= 0) talkative = text;
                    if (text.IndexOf(Other, StringComparison.Ordinal) >= 0) quiet = text;
                }
                TestKit.Ok(talkative.IndexOf("3 dm", StringComparison.Ordinal) >= 0,
                    "his row says he wrote three times   [" + talkative + "]");
                TestKit.Ok(talkative.IndexOf("+ беру", StringComparison.Ordinal) >= 0,
                    "and shows the newest of the three");
                TestKit.Ok(quiet.IndexOf("dm", StringComparison.Ordinal) < 0,
                    "a man who wrote once gets no «1 dm» clutter   [" + quiet + "]");

                // And the whole man leaves on one answer, which is the rule this came from.
                Call(f, "ApplyInviteAction", new InviteAction(ActionKind.Say, Buyer, "4 дива"));
                Call(f, "RefreshOverlay");
                TestKit.Eq(w.ActiveLineCount, 1, "one answer clears his row and all three whispers");
                TestKit.Eq(FeedRowsAbout(w, Buyer), 3, "while all three stay in the feed");
            }
            finally { f.Dispose(); }
        }

        // The anti-goal: a to-do list that hides the feed is worse than no list. He sells by reading
        // the feed.
        private static void TheCapIsFiveAndQueues()
        {
            ChatFeed feed;
            OverlayChatWindow w;
            MainForm f = Opened(out feed, out w);
            try
            {
                var names = new List<string>();
                for (int i = 1; i <= 6; i++)
                {
                    string who = "Testy_Buyer" + i;
                    names.Add(who);
                    Whisper(feed, who, "+ " + i);
                }
                int facts = 0;
                Call(f, "RefreshOverlay");

                TestKit.Eq(w.ActiveLineCount, ActiveMessages.Cap,
                    "six men, five pinned rows");
                TestKit.Eq(ActiveMessages.Cap, 5, "and five is his number");

                // Both halves hold the cap on their own, because the cap is the only thing between
                // the to-do list and the feed it would cover - the model, for whoever asks it next:
                TestKit.Eq(ActiveMessages.Pick(feed.Snapshot(), f.ActiveMessagesNow).Count,
                    ActiveMessages.Cap, "the model hands out five MEN, whatever is waiting");
                // and the window, which is the last place it can be held:
                var six = new List<StripItem>();
                for (int i = 0; i < 6; i++)
                    six.Add(new StripItem(ActiveMessages.Key, new Run[] { new Run("x", RunRole.Dim) }));
                w.SetActive(six);
                TestKit.Eq(w.ActiveLineCount, ActiveMessages.Cap,
                    "and the window refuses a sixth row even if it is handed one");
                Call(f, "RefreshOverlay");

                List<string> rows = Pinned(w);
                TestKit.Ok(Mentions(rows, names[5]), "the newest is up there");
                TestKit.Ok(rows[rows.Count - 1].IndexOf(names[1], StringComparison.Ordinal) >= 0,
                    "the oldest of the five is at the BOTTOM of the list   ["
                    + string.Join(" / ", rows.ToArray()) + "]");
                TestKit.Ok(!Mentions(rows, names[0]),
                    "and the sixth-oldest waits its turn rather than being thrown away");

                // The strip never grew past the pinned rows plus the facts it always had.
                for (int i = 0; i < w.StripLineCount; i++)
                    if (w.StripLineAt(i).Items[0].Key != ActiveMessages.Key) facts++;
                TestKit.Eq(w.StripLineCount - facts, ActiveMessages.Cap,
                    "exactly five lines of the strip are pinned men");
                TestKit.Ok(w.StripHeight < w.ClientSize.Height,
                    "and the header still leaves a feed to read   [" + w.StripHeight
                    + " of " + w.ClientSize.Height + "]");
                TestKit.Ok(w.ViewHeight > 0, "the feed's own window is not nothing");

                // Answer the newest: the one that was waiting comes up, at the bottom.
                f.MarkAnswered(names[5], "test");
                Call(f, "RefreshOverlay");
                rows = Pinned(w);
                TestKit.Eq(w.ActiveLineCount, ActiveMessages.Cap,
                    "the top refills itself as it empties");
                TestKit.Ok(rows[rows.Count - 1].IndexOf(names[0], StringComparison.Ordinal) >= 0,
                    "the one that waited is now the oldest at the bottom   ["
                    + string.Join(" / ", rows.ToArray()) + "]");
            }
            finally { f.Dispose(); }
        }

        // The other anti-goal: the strip must never show a line he did not personally receive.
        private static void GlobalNeverReachesTheTop()
        {
            ChatFeed feed;
            OverlayChatWindow w;
            MainForm f = Opened(out feed, out w);
            try
            {
                // A global line that carries his own character name, and a trade advert.
                feed.Add(At, FeedChannel.Global, Other, "", "кто-нибудь видел " + Seller, false);
                feed.Add(At, FeedChannel.Global, Seller, "", "я тут", false);
                feed.Add(At, FeedChannel.Trade, Other, "", "WTS something", false);
                Call(f, "RefreshOverlay");

                TestKit.Eq(w.ActiveLineCount, 0,
                    "nothing from the global or the trade channel reaches the top, name or no name");
                TestKit.Ok(w.LineCount > 0, "though the lines are all in the feed");

                // The positive control: the same window DOES pin a whisper, so the zero above is
                // the channel test and not a dead feature.
                Whisper(feed, Buyer, "+");
                Call(f, "RefreshOverlay");
                TestKit.Eq(w.ActiveLineCount, 1, "and a whisper to him still does reach it");
            }
            finally { f.Dispose(); }
        }

        private static void TheFeedKeepsEveryLine()
        {
            ChatFeed feed;
            OverlayChatWindow w;
            MainForm f = Opened(out feed, out w);
            try
            {
                Whisper(feed, Buyer, "беру");
                Whisper(feed, Buyer, "+");
                Call(f, "RefreshOverlay");
                int before = FeedRowsAbout(w, Buyer);
                TestKit.Eq(before, 2, "both his lines are in the feed");

                Call(f, "ApplyInviteAction", new InviteAction(ActionKind.Say, Buyer, "4 дива"));
                Call(f, "RefreshOverlay");

                TestKit.Eq(w.ActiveLineCount, 0, "answered, so it is off the top");
                TestKit.Eq(feed.Count, 2, "and the feed's ring still holds every line");
                TestKit.Eq(FeedRowsAbout(w, Buyer), before,
                    "nothing is ever removed from the feed because it was answered");
            }
            finally { f.Dispose(); }
        }

        // The class of bug he has caught four times: drawn, but nothing reads it back after a save
        // or a profile load. A profile load re-reads the ticks and rebuilds the window; closing and
        // reopening the overlay builds a brand new one.
        private static void TheTopSurvivesAReopen()
        {
            ChatFeed feed;
            OverlayChatWindow w;
            MainForm f = Opened(out feed, out w);
            try
            {
                Whisper(feed, Buyer, "+");
                Whisper(feed, Other, "сколько");
                Call(f, "ApplyInviteAction", new InviteAction(ActionKind.Say, Other, "4 дива"));
                Call(f, "RefreshOverlay");
                TestKit.Eq(w.ActiveLineCount, 1, "one waiting, one answered");

                // What a profile load does to the strip: a new set of ticks.
                f.StripChecksCsv = "Party,Round";
                TestKit.Eq(w.ActiveLineCount, 1, "a profile's ticks do not blank the to-do list");

                // And a close and a reopen, which is a whole new window.
                f.SetOverlayOn(false);
                f.SetOverlayOn(true);
                OverlayChatWindow again = ((OverlayHost)F(f, "overlay")).Window;
                again.ClientSize = new Size(OverlayChatWindow.DefaultW, OverlayChatWindow.DefaultH);
                Call(f, "RefreshOverlay");

                TestKit.Eq(again.ActiveLineCount, 1,
                    "the new window is given the to-do list straight away");
                TestKit.Ok(Mentions(Pinned(again), Buyer),
                    "the one still waiting is on it   [" + string.Join(" / ", Pinned(again).ToArray()) + "]");
                TestKit.Ok(!Mentions(Pinned(again), Other),
                    "and the one the program answered does not come back");
            }
            finally { f.Dispose(); }
        }
    }
}
