// The overlay's wiring: the switch, the settings, the feed reaching the painter, the party strip,
// the shield and the window's styles. Subject: src\OverlayHost.cs.
//
// Somebody is playing on the machine these run on, so NO window is ever shown here: OverlayHost.Shower
// is swapped for one that only makes the handle. Nothing is typed, clicked or pressed; the only names
// and chat lines in this file are invented.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal static class OverlayHostTests
    {
        private const string Buyer = "Testy_Buyer";
        private const string Seller = "Testy_Seller";

        private static object F(object o, string name)
        {
            FieldInfo fi = o.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null) throw new Exception("no field " + name);
            return fi.GetValue(o);
        }

        private static void SetF(object o, string name, object value)
        {
            FieldInfo fi = o.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null) throw new Exception("no field " + name);
            fi.SetValue(o, value);
        }

        private static object Call(object o, string name, params object[] args)
        {
            foreach (MethodInfo cand in o.GetType().GetMethods(BindingFlags.Instance
                | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                if (cand.Name == name && cand.GetParameters().Length == args.Length)
                    return cand.Invoke(o, args);
            throw new Exception("no method " + name + "/" + args.Length);
        }

        // A handle, no window: everything the host does needs one, and nothing here needs a desktop.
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
                TestKit.Check(false, "the test ran to its end",
                    ex.GetType().Name + ": " + ex.Message);
            }
            finally { OverlayHost.Shower = was; }
        }

        public static int RunAll()
        {
            Run("Overlay: nothing exists until he asks", NothingUntilHeAsks);
            Run("Overlay: the switch opens and closes the window", TheSwitchOpensAndCloses);
            Run("Overlay: the settings round-trip", TheSettingsRoundTrip);
            Run("Overlay: the feed reaches the painter", TheFeedReachesThePainter);
            Run("Overlay: the question line's buttons", TheQuestionLineHasButtons);
            Run("Overlay: the party strip", ThePartyStrip);
            Run("Overlay: the party strip is pinned", ThePartyStripIsPinned);
            Run("Overlay: the party strip is one optical size", TheStripIsOneOpticalSize);
            Run("Overlay: the shield knows the window", TheShieldKnowsTheWindow);
            Run("Overlay: the live shield after a reopen", TheLiveShieldAfterAReopen);
            Run("Overlay: the default place is outside what the program reads",
                TheDefaultPlaceIsOutsideTheReadBands);
            Run("Overlay: the window's styles and place", TheWindowStylesAndPlace);
            Run("Overlay: the player list is in the ONE window", TheListIsInTheOneWindow);
            Run("Overlay: an uncalibrated list stays in the feed's window", TheNoticeStaysInTheFeed);
            Run("Overlay: the list's offset round-trips", TheListOffsetRoundTrips);
            Run("Overlay: the list is seated by the slot it was read at", TheListIsSeatedBySlot);
            Run("Overlay: a same-count swap drops the panel's order", ASameCountSwapDropsTheOrder);
            Run("Overlay: the panel seats a man the chat log never confirmed",
                TheListSeatsAManTheLogNeverConfirmed);
            Run("Overlay: one refresh a tick, off the rail's clock", OneRefreshATick);
            Run("Overlay: a dragged list stops at the bands the program reads",
                ADraggedListStopsAtTheBannedBands);
            Run("Overlay: a drag moves and repaints, and reads nothing", ADragReadsNothing);
            Run("Overlay: the tick draws a tick", TheTickDrawsATick);
            Run("Overlay: the filters are chips in the overlay itself", TheFiltersAreInTheOverlay);
            Run("Overlay: the gear folds out the eleven strip ticks", TheGearFoldsOutTheTicks);
            Run("Overlay: a chip reaches the one place a value changes", AChipReachesTheOwner);
            Run("Overlay: the open field holds the writer", TheFieldHoldsTheWriter);
            Run("Overlay: позвано/зашло come off the round's ledger", TheLedgerFeedsTheStrip);
            Run("Overlay: сегодня and последнее событие are counted", TheTallyCountsTheDay);
            return TestKit.Fails;
        }

        // ------------------------------------------------------------------ the chips (O6, §8)
        //
        // To turn the global off he had to leave the game for the Widgets page, and nine of the
        // eleven strip items could not be switched on ANYWHERE. These prove the chips exist in the
        // overlay, that a tap reaches the one place a value changes, and that the strip's ticks are
        // all reachable from the window itself.

        private static Point Middle(OverlayChip chip)
        {
            return new Point(chip.Box.Left + chip.Box.Width / 2, chip.Box.Top + chip.Box.Height / 2);
        }

        private static OverlayChatWindow Chipped(FeedFilter filter, StripChecks checks)
        {
            OverlayChatWindow w = new OverlayChatWindow();
            w.ClientSize = new Size(OverlayChatWindow.DefaultW, OverlayChatWindow.DefaultH);
            w.SetChips(filter, checks);
            return w;
        }

        private static void TheFiltersAreInTheOverlay()
        {
            OverlayChatWindow w = Chipped(FeedFilter.AllOn(), StripChecks.Default);
            try
            {
                string[] want = { OverlayChip.Mine, OverlayChip.Out, OverlayChip.In,
                                  OverlayChip.Others, OverlayChip.AllOn, OverlayChip.AllOff,
                                  OverlayChip.Gear };
                foreach (string key in want)
                    TestKit.Ok(w.ChipOf(key).Key == key, "the overlay itself has a chip for " + key);
                TestKit.Ok(w.ChipOf(OverlayChip.Mine).On, "everything on: the chip is lit");
                TestKit.Eq(w.ChipOf(OverlayChip.Others).Text, "трейд",
                    "and the chip for everybody else says which channel they are from");

                // Off, and with the global picked: the same chip says so.
                w.SetChips(FeedFilter.AllOff(FeedChannel.Global), StripChecks.Default);
                TestKit.Ok(!w.ChipOf(OverlayChip.Mine).On, "everything off: the chip is not lit");
                TestKit.Eq(w.ChipOf(OverlayChip.Others).Text, "глобал", "and it now says глобал");

                // A tap on the chip, at the pixel it is painted at, is what the host hears about.
                string got = null;
                w.ChipClicked = delegate(string key) { got = key; };
                Point at = Middle(w.ChipOf(OverlayChip.AllOff));
                string hit;
                TestKit.Ok(w.HitsChip(at, out hit), "the chip's own pixels are a click zone");
                TestKit.Eq(hit, OverlayChip.AllOff, "and the zone is that chip's");
                TestKit.Ok(w.Interactive(at), "the window handles the click itself, it is not a drag");
                Call(w, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, at.X, at.Y, 0));
                TestKit.Eq(got, OverlayChip.AllOff, "and the tap reaches the host");
            }
            finally { w.Dispose(); }
        }

        private static void TheGearFoldsOutTheTicks()
        {
            OverlayChatWindow w = Chipped(FeedFilter.AllOn(), StripChecks.Default);
            try
            {
                TestKit.Ok(!w.ChecksOpen, "the ticks start folded away");
                TestKit.Ok(w.ChipOf(OverlayChip.StripKey(OverlayModel.KeyQueue)).Key == null,
                    "so there is no tick chip yet");

                w.ToggleChecks();
                TestKit.Ok(w.ChecksOpen, "the gear unfolds them");
                for (int i = 0; i < OverlayModel.StripOrder.Count; i++)
                {
                    string key = OverlayModel.StripOrder[i];
                    OverlayChip chip = w.ChipOf(OverlayChip.StripKey(key));
                    TestKit.Ok(chip.Key != null, "every strip item has a tick of its own: " + key);
                    TestKit.Eq(chip.On, StripChecks.Default.Has(key),
                        "and it is lit exactly when that item is on: " + key);
                }
                TestKit.Eq(OverlayModel.StripOrder.Count, 11, "all eleven of them");

                string got = null;
                w.ChipClicked = delegate(string key) { got = key; };
                Point at = Middle(w.ChipOf(OverlayChip.StripKey(OverlayModel.KeyQueue)));
                Call(w, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, at.X, at.Y, 0));
                TestKit.Eq(got, OverlayChip.StripKey(OverlayModel.KeyQueue),
                    "and a tap on очередь names that item");
                TestKit.Eq(OverlayChip.StripOf(got), OverlayModel.KeyQueue,
                    "which the owner reads back as the strip's own key");
            }
            finally { w.Dispose(); }
        }

        private static void AChipReachesTheOwner()
        {
            ChatFeed feed = new ChatFeed(10, null);
            OverlayState state;
            OverlayHost host = Host(feed, null, out state);
            try
            {
                var told = new List<string>();
                host.Chip = delegate(string key) { told.Add(key); };
                host.Show(OverlayChatWindow.Default());

                host.ChipAction(OverlayChip.Mine);
                TestKit.Eq(told.Count, 1, "a filter chip goes out to the one place a filter changes");
                TestKit.Eq(told[0], OverlayChip.Mine, "and it is the chip he tapped");

                // The gear is the window's own business: nothing is saved, nothing changes value.
                TestKit.Ok(!host.Window.ChecksOpen, "the ticks are folded to start with");
                host.ChipAction(OverlayChip.Gear);
                TestKit.Ok(host.Window.ChecksOpen, "the gear unfolds them");
                TestKit.Eq(told.Count, 1, "and asks nobody to change a value");
            }
            finally { host.Dispose(); }
        }

        // ------------------------------------------------------------------ the writer's hold (G4)

        private static void TheFieldHoldsTheWriter()
        {
            ChatFeed feed = new ChatFeed(10, null);
            FeedLine line = feed.Add(DateTime.Now, FeedChannel.WhisperIn, Buyer, "", "wtb carry", false);
            OverlayState state;
            OverlayHost host = Host(feed, null, out state);
            Action<Form> was = OverlayReplyBox.Shower;
            OverlayReplyBox.Shower = HandleOnly;
            try
            {
                var holds = new List<string>();
                int released = 0;
                host.HoldTyping = delegate(string why) { holds.Add(why); };
                host.ReleaseTyping = delegate { released++; };
                host.Did = delegate(string who, string what, string text) { return "ответ отправлен"; };
                host.Show(OverlayChatWindow.Default());
                host.Reload();

                host.RowAction(line.Id, "reply");
                TestKit.Eq(holds.Count, 1, "the field opening holds the writer");
                TestKit.Ok(host.TypingHeld, "and the hold is outstanding while it is open");
                TestKit.Eq(released, 0, "nothing is given back while he is still typing");

                // Escape, a click back into the game, Enter - all one path: the field is gone.
                object box = F(host, "reply");
                TestKit.Ok(box != null, "the field is the one thing that holds it");
                Call(box, "Finish", false);
                TestKit.Eq(released, 1, "the field closing gives the writer back");
                TestKit.Ok(!host.TypingHeld, "exactly once, and nothing is left held");

                // A second close must not release a hold nobody is holding.
                Call(box, "Finish", false);
                TestKit.Eq(released, 1, "a second close releases nothing");
            }
            finally { OverlayReplyBox.Shower = was; host.Dispose(); }
        }

        // ------------------------------------------------------------------ the strip's own data (§8)

        private static void TheLedgerFeedsTheStrip()
        {
            DateTime at = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
            Ledger led = Ledger.Begin(null, at);
            led = led.WithInvite("Testy_One", 4, JoinWay.Engine, at);
            led = led.WithInvite("Testy_Two", 4, JoinWay.Engine, at);
            led = led.WithInvite("Testy_Three", 4, JoinWay.Engine, at);
            led = led.WithJoined("Testy_One", at);
            led = led.WithJoined("Testy_Two", at);
            led = led.WithLeft("Testy_Two", at);

            StripFacts f = MainForm.LedgerFacts(new StripFacts(), led);
            TestKit.Eq(f.Invited, 3, "three were invited, so позвано is three");
            TestKit.Eq(f.Arrived, 2, "two were seen, so зашло is two - a man who left still arrived");

            StripFacts none = MainForm.LedgerFacts(new StripFacts(), null);
            TestKit.Eq(none.Invited, 0, "no round, no numbers");

            // And the item the owner actually reads is built from them.
            StripChecks all = StripChecks.AllOff.WithInvited(true);
            List<StripItem> items = OverlayModel.Items(f, all);
            TestKit.Eq(items.Count, 1, "the tick draws exactly its own item");
            TestKit.Eq(items[0].Text, "позвано 3 зашло 2", "and it says what the ledger counted");
        }

        private static void TheTallyCountsTheDay()
        {
            DateTime utc = new DateTime(2026, 12, 23, 18, 0, 0, DateTimeKind.Utc);
            OverlayTally t = OverlayTally.Empty;
            StripFacts blank = t.Into(new StripFacts(), utc);
            TestKit.Eq(blank.TodayGroups, 0, "nothing has happened yet");
            TestKit.Ok(!blank.HasLastEvent, "and there is no last event to show");

            t = t.WithInvite(utc).WithInvite(utc).WithInvite(utc);
            t = t.WithGroup(100.0, utc).WithGroup(200.0, utc);
            t = t.WithEvent("Testy_One", true, utc.AddMinutes(-3));
            StripFacts f = t.Into(new StripFacts(), utc);
            TestKit.Eq(f.TodayInvites, 3, "three invites today");
            TestKit.Eq(f.TodayGroups, 2, "two groups filled");
            TestKit.Ok(f.HasTodayAvg, "and they were both timed");
            TestKit.Eq((int)f.TodayAvg.TotalSeconds, 150, "so the average is their mean");
            TestKit.Ok(f.HasLastEvent, "the last join is known");
            TestKit.Eq(f.LastEventName, "Testy_One", "whose it was");
            TestKit.Ok(f.LastEventJoined, "that he walked IN");
            TestKit.Eq((int)f.LastEventAgo.TotalMinutes, 3, "and how long ago");

            // Midnight: сегодня means today. The last event is not a count and stays.
            StripFacts next = t.Into(new StripFacts(), utc.AddDays(1));
            TestKit.Eq(next.TodayInvites, 0, "a new day starts the counts again");
            TestKit.Eq(next.TodayGroups, 0, "both of them");
            TestKit.Ok(next.HasLastEvent, "and still remembers who last walked in");

            // What he reads on the strip.
            List<StripItem> items = OverlayModel.Items(f, StripChecks.AllOff.WithToday(true)
                                                            .WithLastEvent(true));
            TestKit.Eq(items.Count, 2, "both ticks draw their own item");
            TestKit.Eq(items[0].Text, "сегодня: групп собрано 2 ср. 150 с приглашений отправлено 3",
                "the day's line reads as the daily summary does");
            TestKit.Eq(items[1].Text, "зашёл Testy_One 3 мин назад", "and the last event names him");
        }

        // ------------------------------------------------------------------ the player list
        //
        // The owner asked for ONE overlay. The list is anchored beside the game's party panel and the
        // feed sits over the game's chat box - 350 px apart - so the one window is the union of the
        // two and its REGION is the two parts themselves. These prove there is still exactly one
        // window, that the gap between the parts is not part of it, and that what the profile keeps
        // is the FEED's rectangle and not the union.

        private sealed class StateBox { public OverlayState S; }

        private static OverlayState Blank()
        {
            OverlayState s = new OverlayState();
            s.Checks = StripChecks.Default;
            s.Filter = FeedFilter.AllOn();
            s.MyName = Seller;
            return s;
        }

        // His measured panel, and three people in the party.
        private static PayView HisList(int pitch)
        {
            PanelShape his = new PanelShape();
            his.Y0 = 204; his.Pitch = pitch; his.X0 = 0; his.X1 = 120; his.Edge = 2300;
            PayView v = new PayView();
            v.On = true;
            v.Phase = PayPhase.Recruiting;
            v.Panel = his;
            v.Slots = 5;
            v.Target = 5;
            v.InParty = 3;
            v.Round = 1;
            v.Rounds = MainForm.PayRounds;
            v.Order = new string[] { "Testy_One", "Testy_Two", "Testy_Three" };
            v.Rows = new PayRowView[]
            {
                new PayRowView("Testy_One", 4, 4, PayState.Paid),
                new PayRowView("Testy_Two", 4, 0, PayState.InParty),
                new PayRowView("Testy_Three", 4, 0, PayState.Queued),
            };
            return v;
        }

        private static OverlayHost PayHost(ChatFeed feed, StateBox box)
        {
            return new OverlayHost(feed, null, delegate() { return box.S; }, null);
        }

        private static void TheListIsInTheOneWindow()
        {
            Func<Rectangle> was = OverlayHost.ScreenNow;
            OverlayHost.ScreenNow = delegate { return new Rectangle(0, 0, 1920, 1080); };
            ChatFeed feed = new ChatFeed(10, null);
            StateBox box = new StateBox();
            box.S = Blank();
            box.S.Pay = HisList(70);
            OverlayHost host = PayHost(feed, box);
            try
            {
                Rectangle feedAt = OverlayChatWindow.Default();
                host.Show(feedAt);
                OverlayChatWindow w = host.Window;

                TestKit.Ok(w.Pay.Anchored, "the list is anchored beside the party panel");
                TestKit.Eq(w.Pay.Lines.Count, 4, "a head line and one line per member");
                TestKit.Eq(w.FeedScreen, feedAt, "the feed is exactly where he put it");
                TestKit.Eq(w.Bounds, Rectangle.Union(feedAt, w.BlockScreen),
                    "and the ONE window is the union of the two parts   [" + w.Bounds + "]");
                TestKit.Eq(host.Bounds, feedAt,
                    "what the profile keeps is the FEED's rectangle, never the union");
                TestKit.Ok(w.Region != null,
                    "the gap between the parts is cut out of the window: the game shows through it");

                // The feed's own insides are measured against the feed's part of the client, not the
                // whole of it - otherwise the strip, the scrollbar and the wrap would all be 350 px out.
                TestKit.Eq(w.FeedBox, new Rectangle(feedAt.X - w.Bounds.X, feedAt.Y - w.Bounds.Y,
                    feedAt.Width, feedAt.Height), "the feed's box inside the window");
                TestKit.Eq(w.ViewTop, w.FeedBox.Top + w.StripHeight, "the feed starts under its strip");
                TestKit.Eq(w.ViewHeight, w.FeedBox.Height - w.StripHeight, "and is as tall as what is left");
                TestKit.Eq(w.BarRect().Right, w.FeedBox.Right, "the scrollbar keeps the feed's own column");

                // Row 1 beside member 1, at the GAME'S pitch.
                TestKit.Eq(w.Pay.Lines[1].Rect.Top + PayList.RowH / 2, 204 + 35,
                    "row 1 is centred on the first member");
                TestKit.Eq(w.Pay.Lines[2].Rect.Top - w.Pay.Lines[1].Rect.Top, 70,
                    "and the rows step by the panel's pitch");
                TestKit.Eq(w.BlockScreen, w.Pay.Rect, "the window took the block's own rectangle");

                // Dragging the list moves its offset, never the feed and never the spacing.
                host.PayOffset = new Point(40, 0);
                host.Refresh();
                TestKit.Eq(w.FeedScreen, feedAt, "a dragged list leaves the feed where it was");
                TestKit.Eq(w.BlockScreen.Left, w.Pay.Rect.Left, "and the window follows the block");
                TestKit.Eq(w.Pay.Lines[2].Rect.Top - w.Pay.Lines[1].Rect.Top, 70,
                    "the spacing is still the game's");

                // And with the list gone the window is the plain rectangle it always was.
                box.S.Pay = null;
                host.Refresh();
                TestKit.Eq(w.Bounds, feedAt, "no list, no union: the window is the feed again");
                TestKit.Eq(w.Region, null, "and no region at all");
                TestKit.Eq(w.FeedBox, new Rectangle(0, 0, feedAt.Width, feedAt.Height),
                    "the feed is the whole client again");
            }
            finally { host.Dispose(); OverlayHost.ScreenNow = was; }
        }

        // Without the calibration nothing can line up, so no row is drawn anywhere: the list says so
        // in the window the feed already has, and offers Calibrate.
        private static void TheNoticeStaysInTheFeed()
        {
            Func<Rectangle> was = OverlayHost.ScreenNow;
            OverlayHost.ScreenNow = delegate { return new Rectangle(0, 0, 1920, 1080); };
            ChatFeed feed = new ChatFeed(10, null);
            StateBox box = new StateBox();
            box.S = Blank();
            box.S.Pay = HisList(0);                 // pitch 0: never calibrated
            OverlayHost host = PayHost(feed, box);
            try
            {
                Rectangle feedAt = OverlayChatWindow.Default();
                host.Show(feedAt);
                OverlayChatWindow w = host.Window;

                TestKit.Eq(w.Pay.Shown, true, "it still says something");
                TestKit.Eq(w.Pay.Anchored, false, "but nothing is anchored");
                TestKit.Eq(w.BlockScreen, Rectangle.Empty, "so the window claims no second place");
                TestKit.Eq(w.Bounds, feedAt, "and is the feed's rectangle alone");
                TestKit.Eq(w.Region, null, "with no region");
                TestKit.Eq(w.StripHeight, (1 + w.Pay.Lines.Count + w.ChipRows) * Kit.LineH,
                    "the notice is pinned over the strip, where he cannot miss it");
            }
            finally { host.Dispose(); OverlayHost.ScreenNow = was; }
        }

        private static void TheListOffsetRoundTrips()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                TestKit.Eq(f.PayOffset, Point.Empty,
                    "a fresh form has the list at its anchor, which is where it belongs");
                SetF(f, "payOffset", new Point(40, -24));
                Settings snap = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(snap.PayDx, 40, "CaptureSettings keeps where he dragged the list (x)");
                TestKit.Eq(snap.PayDy, -24, "CaptureSettings keeps where he dragged the list (y)");

                SetF(f, "payOffset", Point.Empty);
                Call(f, "BuildUi", snap);
                TestKit.Eq(F(f, "payOffset"), new Point(40, -24), "BuildUi puts it back");
                TestKit.Eq(F(f, "overlay"), null, "and a profile load conjures no window");

                // An old profile deserialises to zero, and zero is the anchor - nothing to repair.
                Settings old = new Settings();
                old.NormaliseInvite();
                TestKit.Eq(new Point(old.PayDx, old.PayDy), Point.Empty,
                    "an old profile has the list at the anchor");
            }
            finally { f.Dispose(); }
        }

        // ------------------------------------------------------------------ the list and the panel
        //
        // These four drive the form itself: the ledger, the panel's own reading and the one window,
        // because the bugs they hold live in the WIRING between them and not in any of the three.

        private static PanelShape HisPanel()
        {
            PanelShape p = new PanelShape();
            p.Y0 = 204; p.Pitch = 70; p.X0 = 0; p.X1 = 120; p.Edge = 2300;
            return p;
        }

        private static PartyRow Read(string name, int slot)
        {
            PartyRow r = new PartyRow();
            r.Slot = slot;
            r.Name = name;
            r.Member = true;
            r.Framed = true;
            r.Note = "";
            return r;
        }

        private static RowsReading Reading(DateTime at, params PartyRow[] rows)
        {
            RowsReading r = new RowsReading();
            r.Seen = rows.Length > 0 ? RowsSeen.Rows : RowsSeen.None;
            r.Rows = rows;
            r.Members = rows.Length;
            r.AllNamed = true;
            r.At = at;
            return r;
        }

        // A round with everybody invited and arrived, so the list has rows to put somewhere.
        private static void Round(MainForm f, DateTime at, params string[] names)
        {
            Call(f, "PayNewRound", at);
            foreach (string name in names)
            {
                Call(f, "PayInvited", name, at);
                Call(f, "PaySeen", name, true, at);
            }
        }

        // PartyRows returns the MEMBER rows only and drops the slots it could not call a member, so
        // "the second name" and "the second portrait" stop being the same thing the moment one slot
        // does not read. The form used to hand the list names[i] and the list seated name i at slot
        // i: one missed slot in the middle moved every row below it one portrait up, silently.
        private static void TheListIsSeatedBySlot()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                DateTime at = new DateTime(2026, 12, 23, 22, 0, 0);
                Call(f, "SetPanel", HisPanel());
                Round(f, at, "Testy_One", "Testy_Three");
                SetF(f, "payOrder", Reading(at, Read("Testy_One", 0), Read("Testy_Three", 2)));

                PayView v = (PayView)Call(f, "ReadPay", new StripFacts());
                TestKit.Eq(v.Order.Length, 2, "the reading found two members");
                TestKit.Ok(v.OrderSlots != null, "and the view carries the slot each was read at");
                if (v.OrderSlots == null) return;
                TestKit.Eq(v.OrderSlots[0], 0, "the first at the first slot");
                TestKit.Eq(v.OrderSlots[1], 2, "the second at the THIRD: slot 1 did not read");

                PayBlock b = PayList.Build(v, at, delegate(string s) { return s.Length * 7; },
                                           0, 0, 1920, 1080, 0);
                int topOf = -1, lowOf = -1;
                foreach (PayBlockLine l in b.Lines)
                {
                    if (l.Slot == 0) topOf = l.Rect.Top;
                    if (l.Slot == 2) lowOf = l.Rect.Top;
                    TestKit.Ok(l.Slot != 1, "no line claims the slot nobody read: \"" + l.Text + "\"");
                }
                TestKit.Eq(topOf, 204 + 35 - PayList.RowH / 2, "row 1 is beside the first portrait");
                TestKit.Eq(lowOf, 204 + 70 * 2 + 35 - PayList.RowH / 2,
                    "and the other man is beside HIS portrait, two rows down - not one");
            }
            finally { f.Dispose(); }
        }

        // The owner's own round of 2026-12-24, through the form: invites were made, the chat log
        // never produced a join line the program attributed to them (his journal has «count=4
        // arrived=1» while the panel held four men), and so every row stayed at PayState.Invited.
        // The list pushed Invited rows under the block before it looked at the panel at all, so not
        // one amount sat beside a portrait - «позван кто-то за 4 дивайна» and nothing else, which is
        // exactly what he reported. The panel naming him is what seats him now.
        //
        // Deliberately NO PaySeen call: that is the whole point of the case.
        private static void TheListSeatsAManTheLogNeverConfirmed()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                DateTime at = new DateTime(2026, 12, 24, 0, 36, 0);
                Call(f, "SetPanel", HisPanel());
                Call(f, "PayNewRound", at);
                Call(f, "PayInvited", "Testy_One", at, 4);
                Call(f, "PayInvited", "Testy_Two", at, 7);
                Call(f, "PayInvited", "Testy_Away", at, 4);
                SetF(f, "payOrder", Reading(at, Read("Testy_One", 0), Read("Testy_Two", 1)));

                PayView v = (PayView)Call(f, "ReadPay", new StripFacts());
                TestKit.Eq(v.Rows.Length, 3, "three invites are in the round's ledger");
                foreach (PayRowView r in v.Rows)
                    TestKit.Eq(r.State, PayState.Invited, "and the log confirmed none of them");

                PayBlock b = PayList.Build(v, at, delegate(string s) { return s.Length * 7; },
                                           0, 0, 1920, 1080, 0);
                string seated = "";
                foreach (PayBlockLine l in b.Lines) if (l.Slot >= 0) seated += l.Slot + ":" + l.Text + "|";
                TestKit.Eq(seated, "0:4 div  приглашён|1:7 div  приглашён|",
                    "each man the panel named carries HIS own amount, at HIS own slot");

                int topOf = -1;
                foreach (PayBlockLine l in b.Lines) if (l.Slot == 0) topOf = l.Rect.Top;
                TestKit.Eq(topOf, 204 + 35 - PayList.RowH / 2,
                    "and the first one is beside the first portrait, at the game's own pitch");

                string under = "";
                foreach (PayBlockLine l in b.Lines) if (l.Slot < 0) under += l.Text + "|";
                TestKit.Ok(under.Contains("позван Testy_Away · 4 div"),
                    "the invite the panel did not name is still said under the block   [" + under + "]");
            }
            finally { f.Dispose(); }
        }

        // One member leaves and another walks in between two polls of the screen: the COUNT is
        // identical, so the form never re-read the panel and the leaver's row stayed anchored beside
        // the newcomer's portrait. The reading is dropped by the chat line itself now, and until the
        // next one the list says it does not know the order rather than anchoring by a stale one.
        private static void ASameCountSwapDropsTheOrder()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                DateTime at = new DateTime(2026, 12, 23, 22, 0, 0);
                Call(f, "SetPanel", HisPanel());
                Round(f, at, "Testy_One", "Testy_Two", "Testy_Three");
                SetF(f, "payOrder", Reading(at, Read("Testy_One", 0), Read("Testy_Two", 1),
                                                Read("Testy_Three", 2)));
                TestKit.Ok(F(f, "payOrder") != null, "the panel's order is known to start with");
                TestKit.Eq(Call(f, "PayOrderStale"), false, "so nothing is asking for a reading");

                // The swap: three in the party before, three after.
                Call(f, "PaySeen", "Testy_Two", false, at.AddSeconds(1));
                Call(f, "PayInvited", "Testy_Four", at.AddSeconds(1));
                Call(f, "PaySeen", "Testy_Four", true, at.AddSeconds(2));

                TestKit.Eq(F(f, "payOrder"), null,
                    "a join or a leave drops the reading it has just made stale");
                TestKit.Eq(Call(f, "PayOrderStale"), true,
                    "so the next poll reads the panel again, though the count never changed");

                PayView v = (PayView)Call(f, "ReadPay", new StripFacts());
                TestKit.Eq(v.Order, null, "and until it has, the view carries no order at all");
                PayBlock b = PayList.Build(v, at, delegate(string s) { return s.Length * 7; },
                                           0, 0, 1920, 1080, 0);
                string said = "";
                foreach (PayBlockLine l in b.Lines) said += l.Text + "|";
                TestKit.Ok(said.Contains(PayList.OrderUnread),
                    "which the list SAYS instead of anchoring by the stale one   [" + said + "]");
            }
            finally { f.Dispose(); }
        }

        // The overlay rode TWO half-second timers - the rail's, which always runs, and the clock's,
        // which runs during a Start cycle - so while a round was going it read the engine twice a
        // tick, under engineLock, for one repaint. The rail's is the one that is kept: the collection
        // happens after the round is stopped, when the clock timer does not run at all.
        private static void OneRefreshATick()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                int[] reads = new int[1];
                OverlayHost mine = new OverlayHost((ChatFeed)F(f, "feed"), null,
                    delegate() { reads[0]++; return Blank(); }, null);
                SetF(f, "overlay", mine);
                f.SetOverlayOn(true);
                TestKit.Ok(mine.Open, "the overlay is open");

                System.Windows.Forms.Timer clock = (System.Windows.Forms.Timer)F(f, "clockTimer");
                System.Windows.Forms.Timer rail = (System.Windows.Forms.Timer)F(f, "railTimer");
                TestKit.Ok(clock != null && rail != null, "both half-second timers exist");
                TestKit.Eq(clock.Interval, rail.Interval, "and they tick at the same rate");

                reads[0] = 0;
                Call(clock, "OnTick", EventArgs.Empty);
                TestKit.Eq(reads[0], 0, "the Start cycle's clock does not refresh the overlay");

                Call(rail, "OnTick", EventArgs.Empty);
                TestKit.Eq(reads[0], 1, "the rail's clock refreshes it exactly once");

                // Both of them together is what a Start cycle really looks like: still one read.
                reads[0] = 0;
                Call(clock, "OnTick", EventArgs.Empty);
                Call(rail, "OnTick", EventArgs.Empty);
                TestKit.Eq(reads[0], 1, "and during a Start cycle, when both tick, it is still one");

                f.SetOverlayOn(false);
            }
            finally { f.Dispose(); }
        }

        // A drag of the list goes through OnMouseMove, never WM_MOVING, so the ban that keeps a
        // WINDOW off what the program reads was never asked about it: dragged left, the block covered
        // the very portraits the program counts.
        private static void ADraggedListStopsAtTheBannedBands()
        {
            Func<Rectangle> was = OverlayHost.ScreenNow;
            OverlayHost.ScreenNow = delegate { return new Rectangle(0, 0, 1920, 1080); };
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                DateTime at = new DateTime(2026, 12, 23, 22, 0, 0);
                Call(f, "SetPanel", HisPanel());
                Round(f, at, "Testy_One");
                SetF(f, "payOrder", Reading(at, Read("Testy_One", 0)));

                f.SetOverlayOn(true);
                OverlayHost host = (OverlayHost)F(f, "overlay");
                OverlayChatWindow w = host.Window;
                host.Refresh();
                TestKit.Ok(w.Pay.Anchored, "the list is anchored beside his party panel");
                TestKit.Ok(host.Allowed != null, "and the host knows which places are banned");

                Rectangle home = w.BlockScreen;
                Rectangle rows = Placement.PartyRows(HisPanel(), Settings.DefaultSlots);
                TestKit.Eq(home.IntersectsWith(rows), false, "where it starts it is clear of them");

                // Far enough left to lie over the portraits - the step is refused outright.
                host.DragBlock(-(home.Left - rows.Left - 4), 0);
                TestKit.Eq(host.PayOffset, Point.Empty, "a drag onto the portraits moves nothing");
                TestKit.Eq(w.BlockScreen, home, "and the block has not moved");

                // Somewhere allowed: it goes, and the rows keep the game's own pitch.
                host.DragBlock(60, -20);
                TestKit.Eq(host.PayOffset, new Point(60, -20), "a drag to a place that is allowed goes");
                TestKit.Eq(w.BlockScreen.Left, home.Left + 60, "and the block went with it");
                TestKit.Eq(w.BlockScreen.Top, home.Top - 20, "in both directions");
                TestKit.Eq(w.BlockScreen.IntersectsWith(rows), false, "still clear of the portraits");

                f.SetOverlayOn(false);
            }
            finally { f.Dispose(); OverlayHost.ScreenNow = was; }
        }

        // And a drag reads NOTHING: Refresh asks the form for the whole world (ReadOverlay takes
        // engineLock on the UI thread) and a drag is one mouse-move event per pixel, while the round
        // is typing. The block is rebuilt from the list as it was last read, and repainted.
        private static void ADragReadsNothing()
        {
            Func<Rectangle> was = OverlayHost.ScreenNow;
            OverlayHost.ScreenNow = delegate { return new Rectangle(0, 0, 1920, 1080); };
            ChatFeed feed = new ChatFeed(10, null);
            StateBox box = new StateBox();
            box.S = Blank();
            box.S.Pay = HisList(70);
            int[] reads = new int[1];
            OverlayHost host = new OverlayHost(feed, null,
                delegate() { reads[0]++; return box.S; }, null);
            try
            {
                host.Show(OverlayChatWindow.Default());
                OverlayChatWindow w = host.Window;
                Rectangle home = w.BlockScreen;
                TestKit.Ok(w.Pay.Anchored && !home.IsEmpty, "the list is anchored");

                reads[0] = 0;
                for (int i = 0; i < 12; i++) host.DragBlock(1, 0);
                TestKit.Eq(reads[0], 0, "twelve mouse-moves read the world not once");
                TestKit.Eq(host.PayOffset, new Point(12, 0), "and the list moved every one of them");
                TestKit.Eq(w.BlockScreen.Left, home.Left + 12, "the block with it");
                TestKit.Eq(w.Pay.Lines[2].Rect.Top - w.Pay.Lines[1].Rect.Top, 70,
                    "at the game's own pitch, which a drag never touches");

                host.Refresh();
                TestKit.Eq(reads[0], 1, "the half-second refresh is what reads it");
            }
            finally { host.Dispose(); OverlayHost.ScreenNow = was; }
        }

        // ------------------------------------------------------------------ the switch

        private static void NothingUntilHeAsks()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                TestKit.Eq(f.OverlayOn, false, "a fresh form has the overlay off");
                TestKit.Eq(F(f, "overlay"), null, "and no host is made");
                TestKit.Eq(F(f, "overlayShield"), null, "and no shield is made");
                TestKit.Eq(f.FeedWanted, false, "and nobody wants the log read");
                TestKit.Eq(f.OverlayBounds, OverlayChatWindow.Default(),
                    "it would open over the game's chat box");
                // The player list is part of that one window, so with the switch off it is not built
                // either: no window of its own, no second place on his screen, nothing drawn.
                TestKit.Eq(f.PayOffset, Point.Empty, "the list is at its anchor and nowhere yet");
                TestKit.Eq(f.PayLedgerNow(), null, "and no ledger exists until a round opens");
            }
            finally { f.Dispose(); }
        }

        private static void TheSwitchOpensAndCloses()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                // A calibrated party panel, so the ban below has something to ban.
                PanelShape shape = new PanelShape();
                shape.Y0 = 120; shape.Pitch = 40; shape.X0 = 10; shape.X1 = 260; shape.Edge = 3;
                Call(f, "SetPanel", shape);

                f.SetOverlayOn(true);
                OverlayHost host = (OverlayHost)F(f, "overlay");
                TestKit.Ok(host != null && host.Open, "switching it on makes the one window");
                TestKit.Ok(f.FeedWanted, "and asks for the log to be read");
                OverlayChatWindow w = host.Window;
                TestKit.Ok(w != null && !w.IsDisposed, "the window is alive");

                f.SetOverlayOn(true);
                TestKit.Ok(ReferenceEquals(host.Window, w), "switching it on twice makes no second window");

                // It may not be put over what the program reads off the screen.
                TestKit.Ok(w.Allowed != null, "the window knows which places are banned");
                TestKit.Eq(w.Allowed(new Rectangle(0, 560, 702, 270)), true,
                    "over the game's chat box is allowed");
                TestKit.Eq(w.Allowed(new Rectangle(0, 100, 702, 270)), false,
                    "over the party rows is not");

                f.SetOverlayOn(false);
                TestKit.Ok(!host.Open, "switching it off takes the window down");
                TestKit.Ok(w.IsDisposed, "and disposes it");
                TestKit.Eq(f.FeedWanted, false, "and withdraws the request for the log");
                TestKit.Eq(F(f, "overlayShield"), null, "and lets the shield's hooks go");

                // Closing the form must not leave a window over his game.
                f.SetOverlayOn(true);
                OverlayChatWindow again = ((OverlayHost)F(f, "overlay")).Window;
                Call(f, "CloseOverlay");
                TestKit.Ok(again.IsDisposed, "closing the program takes the overlay with it");
            }
            finally { f.Dispose(); }
        }

        // ------------------------------------------------------------------ the settings

        private static void TheSettingsRoundTrip()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Rectangle moved = new Rectangle(40, 500, 800, 300);
                SetF(f, "overlayOn", true);
                SetF(f, "overlayBounds", moved);

                Settings snap = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(snap.OverlayOn, true, "CaptureSettings keeps OverlayOn");
                TestKit.Eq(snap.OverlayX, 40, "CaptureSettings keeps where he put it (x)");
                TestKit.Eq(snap.OverlayY, 500, "CaptureSettings keeps where he put it (y)");
                TestKit.Eq(snap.OverlayW, 800, "CaptureSettings keeps how wide he made it");
                TestKit.Eq(snap.OverlayH, 300, "CaptureSettings keeps how tall he made it");

                // The other half of a theme switch or a profile load.
                SetF(f, "overlayOn", false);
                SetF(f, "overlayBounds", OverlayChatWindow.Default());
                Call(f, "BuildUi", snap);
                TestKit.Eq(F(f, "overlayOn"), true, "BuildUi restores the switch");
                TestKit.Eq(F(f, "overlayBounds"), moved, "BuildUi restores the place");
                ShadCheck box = (ShadCheck)F(f, "chkOverlay");
                TestKit.Ok(box != null && box.Checked, "and the check box shows it");
                TestKit.Eq(F(f, "overlay"), null, "a profile load does not conjure the window up");

                // An old profile: every field deserialises to zero, and zero must mean off, at the
                // measured default place.
                Settings old = new Settings();
                old.OverlayOn = false;
                old.OverlayX = 0; old.OverlayY = 0; old.OverlayW = 0; old.OverlayH = 0;
                old.NormaliseInvite();
                TestKit.Eq(old.OverlayOn, false, "an old profile has the overlay off");
                TestKit.Eq(new Rectangle(old.OverlayX, old.OverlayY, old.OverlayW, old.OverlayH),
                    OverlayChatWindow.Default(), "and the default place over the game's chat box");
            }
            finally { f.Dispose(); }
        }

        // ------------------------------------------------------------------ the feed

        private static OverlayHost Host(ChatFeed feed, OverlayShield shield, out OverlayState state)
        {
            OverlayState s = new OverlayState();
            s.Checks = StripChecks.Default;
            s.Filter = FeedFilter.AllOn();
            s.MyName = Seller;
            state = s;
            OverlayState copy = s;
            return new OverlayHost(feed, delegate() { return shield; }, delegate() { return copy; }, null);
        }

        private static List<string> TextLines(OverlayChatWindow w)
        {
            var all = new List<string>();
            for (int i = 0; i < w.LineCount; i++)
            {
                OverlayLine l = w.LineAt(i);
                all.Add(l.Kind + ": " + l.Text);
            }
            return all;
        }

        private static void TheFeedReachesThePainter()
        {
            ChatFeed feed = new ChatFeed(50, null);
            OverlayState state;
            OverlayHost host = Host(feed, null, out state);
            try
            {
                DateTime t = new DateTime(2026, 12, 23, 21, 4, 0);
                feed.Add(t, FeedChannel.Trade, "Someone_Else", "", "wts a map", false);
                host.Show(OverlayChatWindow.Default());
                OverlayChatWindow w = host.Window;
                TestKit.Ok(w.LineCount >= 1, "what the feed already held is on screen when it opens");

                FeedLine dm = feed.Add(t.AddSeconds(5), FeedChannel.WhisperIn, Buyer, "", "beru", true);
                TestKit.Ok(TextLines(w).Contains("Message: @From " + Buyer + ": beru"),
                    "a new whisper arrives as its own line");

                feed.Decide(dm.Id, ChatLabel.Buy, "", true, false, "invite 3/5", 0);
                List<string> lines = TextLines(w);
                // Since Ф3 the buttons belong on EVERY whisper to me, answered or not (§1 п.3: his
                // own click must always be one click away), so the verdict of a dm to me is drawn
                // as the line that CARRIES them - which is what OverlayChatWindow.Relayout does.
                TestKit.Ok(lines.Contains("Question: BUY gw приглашён 3/5"),
                    "and the verdict follows it on the line that carries the buttons");
                TestKit.Ok(!lines.Contains("Verdict: BUY gw приглашён 3/5"),
                    "a whisper to me is never left without them");

                // The filter decides what is shown, and nothing else.
                TestKit.Eq(OverlayModel.Shows(FeedFilter.AllOff(), dm, Seller), false,
                    "with every box clear nothing is shown");
            }
            finally { host.Dispose(); }
        }

        private static void TheQuestionLineHasButtons()
        {
            ChatFeed feed = new ChatFeed(50, null);
            OverlayState state;
            OverlayHost host = Host(feed, null, out state);
            try
            {
                host.Show(OverlayChatWindow.Default());
                FeedLine dm = feed.Add(new DateTime(2026, 12, 23, 21, 10, 0), FeedChannel.WhisperIn,
                                       Buyer, "", "a question nobody could answer", true);
                feed.Decide(dm.Id, ChatLabel.Question, "price", true, false, "needs answer", 0);

                List<string> lines = TextLines(host.Window);
                TestKit.Ok(lines.Contains("Question: QUESTION:PRICE gw нужен ответ"),
                    "a question he must answer is drawn as a question line");
                TestKit.Eq(OverlayChatWindow.Buttons.Length, 4,
                    "four glyphs: [+], [↩], [↩+], [x]");
                TestKit.Eq(OverlayChatWindow.Buttons[0], "[+]", "позвать comes first (§1 п.3)");
                TestKit.Eq(OverlayChatWindow.Actions[0], "invite", "and it means an invite");
                TestKit.Eq(OverlayChatWindow.Actions[3], "skip", "the last one puts the note away");
                TestKit.Ok(OverlayChatWindow.ButtonsW() > 0, "they take room on the line");
            }
            finally { host.Dispose(); }
        }

        // ------------------------------------------------------------------ the strip

        private static string StripText(StripFacts f, StripChecks c)
        {
            var parts = new List<string>();
            foreach (StripItem item in OverlayModel.Items(f, c)) parts.Add(item.Text);
            return string.Join(" | ", parts.ToArray());
        }

        private static void ThePartyStrip()
        {
            ChatFeed feed = new ChatFeed(10, null);
            OverlayState state;
            OverlayHost host = Host(feed, null, out state);
            try
            {
                host.Show(OverlayChatWindow.Default());
                OverlayChatWindow w = host.Window;
                TestKit.Eq(w.StripLineCount, 1,
                    "the strip is the pinned header of the window, above everything else");
                TestKit.Ok(w.StripLineAt(0).Items != null && w.StripLineAt(0).Items.Count == 2,
                    "by default it carries the party and the clock, and nothing else");

                StripFacts f = new StripFacts();
                f.Slots = 5;
                f.OnScreen = 3;
                f.RoundRunning = true;
                f.RoundElapsed = TimeSpan.FromSeconds(252);
                TestKit.Eq(StripText(f, StripChecks.Default), "пати 3/5 | идёт 4:12",
                    "a round in progress reads as the rail reads it");

                f.Filled = true;
                f.FilledIn = TimeSpan.FromSeconds(252);
                TestKit.Eq(StripText(f, StripChecks.Default), "пати 3/5 | пати за 4:12",
                    "a filled party wins over a clock still running");

                f.RoundRunning = false;
                f.Filled = false;
                TestKit.Eq(StripText(f, StripChecks.Default), "пати 3/5 | остановлен",
                    "and a stopped round says so");

                f.Questions = 2;
                TestKit.Eq(StripText(f, StripChecks.Default.WithToAnswer(true)),
                    "пати 3/5 | остановлен | вопросы 2", "an open question joins the strip");
                // SpamState's zero is Sending, so the form always says which one it means
                // (ReadOverlay does); a strip built from a bare StripFacts would claim it is running.
                f.Spam = SpamState.Idle;
                TestKit.Eq(StripText(f, StripChecks.Default.WithSpam(true).WithGateway(true)),
                    "пати 3/5 | остановлен | Ожидание | шлюз отвечает",
                    "so do the sender's state and the gateway's");

                // The colour law: Await only while somebody really waits, and only the painter
                // chooses a colour - the model names a role.
                TestKit.Eq(OverlayChatWindow.ColourOf(RunRole.Await), Theme.P.Await,
                    "the strip paints Await in the Await token");
                TestKit.Eq(OverlayChatWindow.ColourOf(RunRole.Ledger), Theme.P.Ledger,
                    "and digits in Ledger");
            }
            finally { host.Dispose(); }
        }

        // The strip was the feed's first line, so it scrolled away the moment the feed overflowed -
        // which is every open window after a minute of trade chat (the reviewer caught it in
        // overlay-resized-short.png). It is a pinned header now, and this says so with a feed long
        // enough to have carried it off the top.
        private static void ThePartyStripIsPinned()
        {
            ChatFeed feed = new ChatFeed(10, null);
            OverlayState state;
            OverlayHost host = Host(feed, null, out state);
            try
            {
                host.Show(OverlayChatWindow.Default());
                OverlayChatWindow w = host.Window;
                w.ClientSize = new Size(OverlayChatWindow.DefaultW, OverlayChatWindow.DefaultH);

                TestKit.Eq(w.StripLineCount, 1, "one pinned line to start with");
                TestKit.Ok(w.ChipRows >= 1, "and the filter chips are pinned with it");
                TestKit.Eq(w.StripHeight, Kit.LineH * (1 + w.ChipRows),
                    "as tall as the strip's line and the chips' own rows");
                TestKit.Eq(w.ViewTop, w.StripHeight, "and the feed starts under it");

                var many = new List<RowView>();
                for (int i = 0; i < 200; i++) many.Add(MadeRow("line number " + i));
                w.SetRows(many);

                TestKit.Ok(w.MaxScroll > 0, "two hundred lines are more than the window holds");
                TestKit.Eq(w.ScrollOffset, w.MaxScroll, "and it is scrolled to the newest of them");
                TestKit.Eq(w.StripLineCount, 1, "the strip is still there, scrolled to the bottom");
                TestKit.Eq(w.StripLineAt(0).Kind, OverlayLineKind.Strip, "and it is still the strip");
                int strips = 0;
                for (int i = 0; i < w.LineCount; i++)
                    if (w.LineAt(i).Kind == OverlayLineKind.Strip) strips++;
                TestKit.Eq(strips, 0, "no strip line is left in the scrolling content");

                // What the scrollbar measures is the feed's own window, not the whole client.
                TestKit.Eq(w.ViewHeight, w.ClientSize.Height - w.StripHeight,
                    "the feed's view is the window minus the pinned strip");
                TestKit.Eq(w.MaxScroll, w.ContentHeight - w.ViewHeight,
                    "and the scroll range is measured against that view");
                TestKit.Eq(w.BarRect().Top, w.StripHeight,
                    "the scrollbar belongs to the feed, so it starts under the strip");
                TestKit.Ok(w.ThumbRect().Top >= w.StripHeight,
                    "and its thumb never climbs into the strip");
                TestKit.Ok(w.ThumbRect().Bottom <= w.ClientSize.Height,
                    "nor past the bottom of the window");

                // And it is pinned in PAINT, not only in the lists. Two renders of the same window
                // at two scroll positions must put the very same pixels in the strip's band: a feed
                // line scrolling under it may not show through. (It did: Kit.DrawAt writes its text
                // with GDI, which ignores the GDI+ clip, so the header has to be painted OVER the
                // feed rather than clipped away from it. The first render of this window had a chat
                // line printed across the strip.)
                Bitmap bottom = Painted(w);
                w.SetScroll(0);
                Bitmap top = Painted(w);
                try
                {
                    TestKit.Eq(SameBand(bottom, top, 0, w.StripHeight), true,
                        "the strip's band is the same whatever the feed is scrolled to");
                    // The control: the two renders really are different renders.
                    TestKit.Eq(SameBand(bottom, top, w.StripHeight, w.ClientSize.Height), false,
                        "while the feed under it did move");
                }
                finally { bottom.Dispose(); top.Dispose(); }

                TestKit.Eq(w.StripLineCount, 1, "scrolling to the top does not double the strip");
                TestKit.Eq(w.ViewTop, Kit.LineH * (1 + w.ChipRows),
                    "the header keeps its line, and the chips keep theirs");

                // The header GROWS: the gear unfolds eleven strip ticks, and on a narrow window they
                // wrap over several rows. So the feed's view may never be measured against a constant
                // - it is the window minus whatever the header is right now. Drive the ticks up and
                // down, and the window small and large, and the invariant has to hold at every step.
                FeedFillsTheWindow(w, "ticks shut");
                w.ToggleChecks();
                TestKit.Ok(w.ChecksOpen, "the gear unfolded the eleven ticks");
                TestKit.Ok(w.ChipRows >= 2, "which took the header at least one row more");
                FeedFillsTheWindow(w, "ticks open");
                w.ClientSize = new Size(320, 120);
                TestKit.Ok(w.ChipRows >= 3, "a narrow short window wraps the ticks over more rows");
                FeedFillsTheWindow(w, "ticks open in a small window");
                w.ToggleChecks();
                TestKit.Ok(!w.ChecksOpen, "the gear folds them away again");
                FeedFillsTheWindow(w, "ticks shut again");
            }
            finally { host.Dispose(); }
        }

        // The one product rule behind the pinned strip, checked without a magic number: the feed's
        // view is exactly the window minus the header, the scrollbar is that view, and nothing the
        // window draws reaches past its bottom edge. (The feed's box used to be REMEMBERED from a
        // client size read inside OnResize, which before the handle exists reports the bordered size
        // - the box came out 14 px too tall and the bar and its thumb were drawn off the window.)
        private static void FeedFillsTheWindow(OverlayChatWindow w, string what)
        {
            int h = w.ClientSize.Height;
            TestKit.Ok(w.StripHeight <= h, what + ": the header fits in the window");
            TestKit.Eq(w.ViewHeight, h - w.StripHeight, what + ": the view is the window minus it");
            TestKit.Eq(w.ViewTop + w.ViewHeight, h, what + ": and the two together ARE the window");
            TestKit.Eq(w.BarRect().Top, w.ViewTop, what + ": the bar starts where the feed does");
            TestKit.Eq(w.BarRect().Bottom, h, what + ": and ends at the window's own bottom");
            TestKit.Ok(w.ThumbRect().Top >= w.StripHeight, what + ": the thumb stays out of the strip");
            TestKit.Ok(w.ThumbRect().Bottom <= h, what + ": and never past the bottom of the window");
            TestKit.Ok(w.FeedBox.Bottom <= h, what + ": the feed's own box ends inside the window");
            TestKit.Ok(w.FeedBox.Right <= w.ClientSize.Width, what + ": and inside its right edge");
        }

        // ------------------------------------------------------------------ one optical size

        // How tall s really stands, in pixels: the first and last row of the bitmap that got any
        // paint. Drawn through Kit.DrawAt, the one the strip is painted with, so this measures the
        // shipped pipeline (GDI, ClearType, NoPadding) and not a font table.
        private static int InkHeight(string s, Font f)
        {
            const int W = 260, H = 40, Base = 28;
            int top = -1, bottom = -1;
            using (Bitmap bmp = new Bitmap(W, H))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Black);
                    Kit.DrawAt(g, s, f, Color.White, 6, Base);
                }
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                    {
                        Color c = bmp.GetPixel(x, y);
                        // ClearType colours the edges; anything off pure black is ink.
                        if (c.R <= 40 && c.G <= 40 && c.B <= 40) continue;
                        if (top < 0) top = y;
                        bottom = y;
                        break;
                    }
            }
            return bottom < 0 ? 0 : bottom - top + 1;
        }

        // How much ink each row of a mark has, top to bottom of its own ink box - drawn through
        // Kit.DrawAt, the one the list is painted with, so this measures the shipped pipeline.
        private static int[] InkRows(string s, Font f)
        {
            const int W = 60, H = 40, Base = 28;
            var rows = new List<int>();
            using (Bitmap bmp = new Bitmap(W, H))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Black);
                    Kit.DrawAt(g, s, f, Color.White, 6, Base);
                }
                for (int y = 0; y < H; y++)
                {
                    int ink = 0;
                    for (int x = 0; x < W; x++)
                    {
                        Color c = bmp.GetPixel(x, y);
                        // ClearType colours the edges; anything off pure black is ink.
                        if (c.R > 40 || c.G > 40 || c.B > 40) ink++;
                    }
                    rows.Add(ink);
                }
            }
            while (rows.Count > 0 && rows[0] == 0) rows.RemoveAt(0);
            while (rows.Count > 0 && rows[rows.Count - 1] == 0) rows.RemoveAt(rows.Count - 1);
            return rows.ToArray();
        }

        // A tick's two strokes MEET at a point: its bottom row carries a fraction of the ink its
        // widest row does. A square root lands on a flat stem and carries a third of it or more.
        private static double TipShare(string mark, Font f)
        {
            int[] rows = InkRows(mark, f);
            if (rows.Length == 0) return 1.0;
            int widest = 0;
            foreach (int ink in rows) if (ink > widest) widest = ink;
            return widest == 0 ? 1.0 : (double)rows[rows.Length - 1] / widest;
        }

        // «✓ 4/4» came back from the render as a SQUARE ROOT, and the tick is the one glyph in the
        // list that has to be unmistakable. Probed, not guessed (2026-12-23): the face the list is
        // painted in is IBM Plex Sans SemiBold and it HAS U+2713 ✓ (GetGlyphIndices: glyph 941) -
        // nothing was missing - but it draws it with a near-vertical stroke on a flat foot, all but
        // identical to its own U+221A √ (glyph 184). U+2714 ✔ is in neither Plex nor Segoe UI, so GDI
        // font-linking draws it from Segoe UI Symbol, and that one is a tick: a long diagonal ending
        // in a point. Both the old mark and the radical are measured here as the controls, so this
        // says something about the SHAPE and not about the name of a codepoint.
        private static void TheTickDrawsATick()
        {
            Font face = Theme.FontStripDigits;          // what PaintBlock draws every row in
            TestKit.Ok(PayPanelModel.StateText(new PayRowView("Testy_One", 4, 4, PayState.Paid))
                           .StartsWith(PayPanelModel.Tick, StringComparison.Ordinal),
                "the paid row really is marked with PayPanelModel.Tick");

            double tick = TipShare(PayPanelModel.Tick, face);
            double was = TipShare("\u2713", face);       // what the first render shipped
            double root = TipShare("\u221A", face);      // what it looked like
            string got = "tick " + tick.ToString("0.00") + ", old ✓ " + was.ToString("0.00")
                       + ", √ " + root.ToString("0.00") + " (bottom row / widest row)";

            TestKit.Check(tick <= 0.30, "the list's tick ends in a point, as a tick does: " + got,
                tick <= 0.30 ? "" : "FLAT FOOT");
            // The control, twice: the rule has to be able to fail, and it fails on exactly the two
            // shapes the owner could not tell apart.
            TestKit.Check(was > 0.30, "and the mark it used to use does NOT: " + got,
                was > 0.30 ? "" : "the control passed - this test proves nothing");
            TestKit.Check(root > 0.30, "nor does the square root it read as: " + got,
                root > 0.30 ? "" : "the control passed - this test proves nothing");
            TestKit.Ok(InkRows(PayPanelModel.Tick, face).Length > 0,
                "and the face draws it at all - a mark nobody's font has is a box");
        }

        private static string DigitsOf(string s)
        {
            var kept = new List<char>();
            foreach (char ch in s ?? "") if (ch >= '0' && ch <= '9') kept.Add(ch);
            return new string(kept.ToArray());
        }

        // His complaint about the strip he was shown: «я про верхнюю полоску цифры сильно больше
        // букв» (2026-12-23). The cause was not a colour and not a weight: the kit gives words the
        // body face and digits the mono face at the SAME point size, and the mono face inks a
        // quarter taller there, so every number shouted. This pins the rule that fixes it - whatever
        // face a run resolves to, its digits must stand within 1 px of the letters beside them - and
        // carries its own control, so it is known to catch the strip he saw.
        private static void TheStripIsOneOpticalSize()
        {
            StripFacts f = new StripFacts();
            f.Slots = 5;
            f.OnScreen = 3;
            f.RoundRunning = true;
            f.RoundElapsed = TimeSpan.FromSeconds(252);
            f.Questions = 1;
            f.Spam = SpamState.Sending;
            f.Whispers5m = 12;
            f.HasLastWhisper = true;
            f.LastWhisperAgo = TimeSpan.FromSeconds(40);
            StripChecks c = StripChecks.Default.WithToAnswer(true).WithSpam(true).WithWhispers(true);

            // The size of the letters: the capitals of the face every word on the strip is drawn in.
            Font words = OverlayChatWindow.FaceOf(RunRole.Dim);
            int letters = InkHeight("H", words);
            TestKit.Ok(letters > 0, "the strip's word face inks something at all");

            int checkedRuns = 0;
            foreach (StripItem item in OverlayModel.Items(f, c))
                foreach (Run run in item.Runs)
                {
                    string digits = DigitsOf(run.Text);
                    if (digits.Length == 0) continue;
                    checkedRuns++;
                    int tall = InkHeight(digits, OverlayChatWindow.FaceOf(run.Role));
                    TestKit.Ok(Math.Abs(tall - letters) <= 1,
                        "«" + run.Text + "»: its digits ink " + tall + " px to the letters' "
                        + letters + " px - one optical size is at most 1 px apart");
                }
            TestKit.Ok(checkedRuns >= 5, "his whole strip was measured, run by run: " + checkedRuns);

            // The control. The rule has to be able to fail: the face the strip was drawn in until
            // today - the kit's FontDigits, mono at the body's own 9 pt - breaks it outright.
            int was = InkHeight("0", Theme.FontDigits);
            TestKit.Ok(was - letters >= 2, "the 9 pt mono face it used to use inks " + was
                + " px to the letters' " + letters + " px, so this test would have caught that strip");

            // The clock must not twitch: a strip item is redrawn every second, so its digits have to
            // be TABULAR - every figure the same width - or the words beside them would shuffle as the
            // numbers change. The mono face gave that by its nature; this one is measured for it.
            int w0 = Kit.TextW("0", Theme.FontStripDigits);
            for (char d = '1'; d <= '9'; d++)
                TestKit.Eq(Kit.TextW(d.ToString(), Theme.FontStripDigits), w0,
                    "the strip's figure " + d + " is as wide as 0, so the line cannot twitch");
            TestKit.Eq(Kit.TextW("4:12", Theme.FontStripDigits), Kit.TextW("0:00", Theme.FontStripDigits),
                "a clock measures by its shape, not by which digits it holds");
            TestKit.Eq(Kit.TextW("40", Theme.FontStripDigits), Kit.TextW("00", Theme.FontStripDigits),
                "and so does a two-figure count");
        }

        // The painter, run straight onto a bitmap: no handle, no desktop, nothing shown.
        private static Bitmap Painted(OverlayChatWindow w)
        {
            Bitmap bmp = new Bitmap(w.ClientSize.Width, w.ClientSize.Height);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Theme.P.Ground);
                using (PaintEventArgs pe = new PaintEventArgs(g, new Rectangle(Point.Empty, w.ClientSize)))
                    Call(w, "OnPaint", pe);
            }
            return bmp;
        }

        private static bool SameBand(Bitmap a, Bitmap b, int y0, int y1)
        {
            if (a.Width != b.Width || a.Height != b.Height) return false;
            for (int y = y0; y < y1 && y < a.Height; y++)
                for (int x = 0; x < a.Width; x++)
                    if (a.GetPixel(x, y) != b.GetPixel(x, y)) return false;
            return true;
        }

        // ------------------------------------------------------------------ the shield

        private static int Registered(OverlayShield shield)
        {
            Array windows = (Array)F(shield, "windows");
            return windows == null ? 0 : windows.Length;
        }

        private static void TheShieldKnowsTheWindow()
        {
            OverlayShield shield = new OverlayShield(OverlayShield.Ops.Real(), null);
            ChatFeed feed = new ChatFeed(10, null);
            OverlayState state;
            OverlayHost host = Host(feed, shield, out state);
            try
            {
                TestKit.Eq(Registered(shield), 0, "the shield knows no window before the overlay opens");
                host.Show(OverlayChatWindow.Default());
                TestKit.Eq(Registered(shield), 1,
                    "an open overlay is registered, so it stays out of the program's own grabs");
                host.Hide();
                TestKit.Eq(Registered(shield), 0, "and is taken off the register when it closes");
            }
            finally { host.Dispose(); }
        }

        // Switching the overlay off stops the shield and drops it, so the host must not keep the
        // instance: with the old code the second window was registered with the stopped shield and
        // was hidden from neither the program's own screen grabs nor its own clicks.
        private static void TheLiveShieldAfterAReopen()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                f.SetOverlayOn(true);
                OverlayShield first = (OverlayShield)F(f, "overlayShield");
                TestKit.Ok(first != null, "switching it on makes a shield");
                TestKit.Eq(Registered(first), 1, "and the first window is on its register");

                f.SetOverlayOn(false);
                TestKit.Eq(Registered(first), 0, "switching it off takes that window off again");

                f.SetOverlayOn(true);
                OverlayShield live = (OverlayShield)F(f, "overlayShield");
                TestKit.Ok(live != null, "a second open has a shield again");
                TestKit.Ok(!ReferenceEquals(live, first), "a NEW one: the first was stopped");
                TestKit.Eq(Registered(live), 1,
                    "the second window is registered with the LIVE shield");
                TestKit.Eq(Registered(first), 0,
                    "and nothing is handed to the stopped one, which hides nothing any more");

                Call(f, "CloseOverlay");
            }
            finally { f.Dispose(); }
        }

        // ------------------------------------------------------------------ where it opens

        // The default place must be clear of every band the program reads off the screen, measured
        // against HIS panel - the one in his own frames - and not against a friendly panel the test
        // calibrated for itself.
        private static void TheDefaultPlaceIsOutsideTheReadBands()
        {
            Rectangle def = OverlayChatWindow.Default();

            PanelShape his = new PanelShape();
            his.Y0 = 204; his.Pitch = 70; his.X0 = 0; his.X1 = 120; his.Edge = 2300;
            Rectangle rows = Placement.PartyRows(his, Settings.DefaultSlots);
            TestKit.Ok(rows.Height > 0, "his measured panel really has rows to keep clear of");
            TestKit.Eq(def.IntersectsWith(rows), false,
                "the default place misses his party rows (y " + rows.Top + ".." + rows.Bottom
                + ", x " + rows.Left + ".." + rows.Right + ")");

            // The band the party count itself is grabbed from, every couple of seconds.
            Rectangle band = new Rectangle(0, 0, MainForm.ScreenBandW, MainForm.ScreenBandH);
            TestKit.Eq(def.IntersectsWith(band), false,
                "and the whole band the party is read from (" + band.Width + "x" + band.Height + ")");

            // And the leader-notice stack, on his 1080p screen.
            Rectangle notices = Placement.NoticeStack(1920, 1080);
            TestKit.Ok(notices.Height > 0, "the notice stack is a real band at 1080p");
            TestKit.Eq(def.IntersectsWith(notices), false, "which it also misses");

            // Still over the game's chat box: x 0..701, y 560..829 at Chat Box Height minimum and
            // Font Small, measured off his frames. Both can be true, so both are.
            Rectangle chat = Rectangle.FromLTRB(0, 560, 702, 830);
            TestKit.Eq(Rectangle.Intersect(def, chat), def, "it lies wholly over the game's chat box");
            TestKit.Ok(def.Width >= 320, "and is wide enough to read a chat line in");

            // The form's own ban agrees, with his panel calibrated into it.
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Call(f, "SetPanel", his);
                f.SetOverlayOn(true);
                OverlayChatWindow w = ((OverlayHost)F(f, "overlay")).Window;
                TestKit.Eq(w.Allowed(def), true,
                    "the window's own ban allows the default place at his measured panel");
                TestKit.Eq(w.Bounds, def, "and that is where it opened");
                f.SetOverlayOn(false);
            }
            finally { f.Dispose(); }
        }

        // ------------------------------------------------------------------ the window itself

        private static void TheWindowStylesAndPlace()
        {
            OverlayChatWindow w = new OverlayChatWindow();
            try
            {
                TestKit.Eq(w.Bounds, new Rectangle(160, 560, 542, 270),
                    "it opens over the right-hand part of the chat box, clear of the read band");
                TestKit.Eq(w.FormBorderStyle, FormBorderStyle.None, "no border of the system's");
                TestKit.Eq(w.ShowInTaskbar, false, "and nothing in the taskbar");

                PropertyInfo cp = typeof(Form).GetProperty("CreateParams",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                int ex = ((CreateParams)cp.GetValue(w, null)).ExStyle;
                TestKit.Ok((ex & OverlayForm.WS_EX_NOACTIVATE) != 0,
                    "it never takes the game's focus (WS_EX_NOACTIVATE)");
                TestKit.Ok((ex & OverlayForm.WS_EX_TOPMOST) != 0, "it stays over the game");
                TestKit.Ok((ex & OverlayForm.WS_EX_TOOLWINDOW) != 0, "and out of alt-tab");

                PropertyInfo no = typeof(Form).GetProperty("ShowWithoutActivation",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                TestKit.Eq(no.GetValue(w, null), true, "showing it activates nothing");
                TestKit.Ok(w.Text.IndexOf("Exile", StringComparison.OrdinalIgnoreCase) < 0,
                    "its title is not the game's, or the program would type into itself");

                // The edges resize, a control is clicked, the body drags.
                TestKit.Eq(OverlayForm.HitZone(new Size(700, 270), new Point(2, 2),
                    OverlayForm.Grip, null), OverlayForm.HTTOPLEFT, "the corner resizes");
                TestKit.Eq(OverlayForm.HitZone(new Size(700, 270), new Point(300, 100),
                    OverlayForm.Grip, null), OverlayForm.HTCAPTION, "the body drags");

                // The scrollbar column is reserved for ever (text must not jump) but is only drawn
                // while the cursor is on it.
                w.ClientSize = new Size(OverlayChatWindow.DefaultW, OverlayChatWindow.DefaultH);
                TestKit.Ok(w.BarRect().Width == OverlayChatWindow.BarW
                    && w.BarRect().Right == w.ClientSize.Width, "the scrollbar keeps its column");
                TestKit.Eq(w.BarHot, false, "and is dark until the cursor is on it");
                w.SetBarHot(true);
                TestKit.Eq(w.BarHot, true, "the cursor on it lights it up");

                // Scrolling: the newest line is followed until he scrolls up to read.
                var rows = new List<RowView>();
                for (int i = 0; i < 80; i++)
                    rows.Add(MadeRow("line number " + i));
                w.SetRows(rows);
                TestKit.Ok(w.MaxScroll > 0, "eighty lines are more than the window holds");
                TestKit.Eq(w.ScrollOffset, w.MaxScroll, "and it shows the newest of them");
                w.SetScroll(0);
                TestKit.Eq(w.ScrollOffset, 0, "scrolling up stays where he put it");
                w.SetRows(rows);
                TestKit.Eq(w.ScrollOffset, 0, "a new line does not drag the view back down");

                // A long line wraps; nothing is cut, because there is nowhere else to read it.
                List<string> wrapped = OverlayChatWindow.Wrap(
                    "one two three four five six seven eight nine ten", 60, Theme.FontBody);
                TestKit.Ok(wrapped.Count > 1, "a long line wraps instead of being cut");
                string joined = string.Join(" ", wrapped.ToArray());
                TestKit.Eq(joined, "one two three four five six seven eight nine ten",
                    "and every word survives the wrap");
            }
            finally { w.Dispose(); }
        }

        private static RowView MadeRow(string text)
        {
            ChatFeed feed = new ChatFeed(1, null);
            FeedLine line = feed.Add(DateTime.Now, FeedChannel.Trade, Buyer, "", text, false);
            return RowView.Of(line);
        }
    }
}
