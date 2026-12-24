// The overlay the owner actually sees: ONE window over the game, with three parts in it - the player
// list anchored beside the game's own party panel, the party strip, and the chat feed over the game's
// chat box. Contract: handoff/OVERLAY-BRIEF.md, scratchpad ONE-OVERLAY.md («нужно как то
// комбинировать оверлей из оплаты с верхнем оверлеем»), docs/REDESIGN.md sections 4 and 8,
// docs/redesign/KIT.md section 6 (the drawing primitives).
//
// One window, not two: two would be two places to put, two things to keep out of the program's own
// grabs, two that could take the focus, and two places to look during a sale. The list and the feed
// are far apart on the screen, so the window is the union of the two and its REGION is the two parts
// themselves - the gap between them is not part of the window, the game shows through it, and a click
// there reaches the game. The list's lines come from src\PayList.cs; this file only paints them.
//
// Three things live here, in one file because they are one feature:
//   OverlayChatWindow  the painted window (an OverlayForm: never takes the game's focus),
//   OverlayHost        the one owner of that window - it subscribes to the ChatFeed, registers the
//                      window with the shield and tears everything down again,
//   MainForm's wiring  the switch, the settings mirror and the half-second refresh.
//
// Nothing here types a key of its own: every line this window causes goes through MainForm's
// PostChatLine, which is the ONE sender's inbox (§2.5 of the brief) - the sender thread is still
// the only code that synthesizes input, and the handover's and the collector's own lease is
// therefore never fought. The buttons on a whisper-to-me line are LIVE since this wave (Ф3):
// [+] invites by hand, [↩] opens the one field that takes the focus and gives it straight back to
// the game, [↩+] does both in the proven order (the answer, then the invite), [x] drops the row's
// own note. What came of a click is written on the row itself ("позван 3/5", "пати полная").
//
// There are no child controls on purpose. OverlayForm answers WM_NCHITTEST itself (the body drags,
// the edges resize), and a child window would take that hit test away from it - so the window paints
// its own header, feed and scrollbar, and the scrollbar measures the feed's own window (the client
// minus the pinned strip). One consequence is honest and documented: a window that never
// takes the focus is never sent WM_MOUSEWHEEL, so the wheel only reaches it when the system happens
// to deliver it; the scrollbar is dragged instead, and it is the scrollbar that is the contract.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // What the host asks the form for, every refresh. A plain copy: the painter never reads live state.
    internal struct OverlayState
    {
        public StripFacts Facts;
        public StripChecks Checks;
        public FeedFilter Filter;
        public string MyName;
        // Who has already been answered, so the host can work out what is still waiting at the top
        // of the overlay (src\ActiveMessages.cs). A default state answers nobody, which is the right
        // thing for a caller that knows nothing of the pinned list: everything waits.
        public ActiveMessages Active;
        public PayView Pay;        // the player list beside the party panel; null = no list
    }

    // One painted line of the window.
    internal enum OverlayLineKind { Strip, Message, Verdict, Question }

    internal struct OverlayLine
    {
        public OverlayLineKind Kind;
        public string Text;             // Message / Verdict / Question: already wrapped
        public List<StripItem> Items;   // Strip only
        public long Id;                 // Question: the feed line the buttons act on; 0 = none
        public string Who;              // Question: the nick the buttons act on
    }

    /// <summary>One tappable chip in the overlay's own header: the four feed filters, the two bulk
    /// buttons, the gear, and - unfolded - one per strip item. The key is the whole vocabulary the
    /// host knows; the text and the lit state are what the window paints. Box is filled in by the
    /// layout, in client pixels, and is what the hit test reads, so paint and click cannot
    /// disagree.</summary>
    internal struct OverlayChip
    {
        public string Key;
        public string Text;
        public bool On;
        public Rectangle Box;

        public OverlayChip(string key, string text, bool on)
        {
            Key = key;
            Text = text ?? "";
            On = on;
            Box = Rectangle.Empty;
        }

        // The keys. "f." is a filter, "s." + a strip key is one of the eleven ticks.
        public const string Mine = "f.mine";
        public const string Out = "f.out";
        public const string In = "f.in";
        public const string Others = "f.others";
        public const string AllOn = "f.allon";
        public const string AllOff = "f.alloff";
        public const string Gear = "gear";
        public const string StripPrefix = "s.";

        public static string StripKey(string key) { return StripPrefix + key; }

        /// <summary>The strip item a key names, or null when the key is not a tick's.</summary>
        public static string StripOf(string key)
        {
            if (key == null || !key.StartsWith(StripPrefix, StringComparison.Ordinal)) return null;
            return key.Substring(StripPrefix.Length);
        }
    }

    /// <summary>What a painted row needs that RowView does not carry: which feed line it is, whose
    /// it is, and whether it is a whisper TO ME - the only kind of row that gets buttons (§1 п.3).
    /// </summary>
    internal struct RowKey
    {
        public readonly long Id;
        public readonly string Who;
        public readonly bool Mine;      // a whisper to me: buttons belong on it

        public RowKey(long id, string who, bool mine) { Id = id; Who = who ?? ""; Mine = mine; }

        public static RowKey Of(FeedLine line)
        {
            return new RowKey(line.Id, line.Name, line.Channel == FeedChannel.WhisperIn);
        }
    }

    internal sealed class OverlayChatWindow : OverlayForm
    {
        // Where it opens, before he ever drags it. The game's chat box, with Chat Box Height at its
        // minimum and Font Small, is x 0..701, y 560..829 - measured off his frames. The overlay takes
        // the right-hand part of that box and leaves the first 160 columns alone, because those are
        // what the program reads off the screen:
        //   MainForm.ScreenBandW x ScreenBandH = 160 x 900 is the band the party count is grabbed
        //   from, every couple of seconds, and his measured panel's rows (Y0 204, pitch 70, x 0..120)
        //   reach y 589 - 29 px into the chat box.
        // Both can be true at once, so neither is given up: 160..701 is still the chat box, and the
        // shield no longer has to hide the window on every party read (a window that blinks twice a
        // second), nor does a wider calibration blind the count. Dragging it left is still his to do.
        public const int DefaultX = 160, DefaultY = 560, DefaultW = 542, DefaultH = 270;

        public const int Pad = 8;            // left and right of the text
        public const int BarW = 8;           // the scrollbar column, always reserved (D9)
        public const int BarInset = 2;
        public const int WheelPx = 3 * Kit.LineH;
        public const int ClickH = 24;        // FRONTEND rule 11: the click zone, not the glyph

        // The glyphs the owner asked for, in his own order (§1 п.3): позвать, ответить, ответить и
        // позвать - and one more to put the row's note away once he has read it. The caption is the
        // glyph; the English word is the tooltip G3 asked for, and Actions is what the click means
        // to the host, which is the only vocabulary OverlayHost.RowAction knows.
        public static readonly string[] Buttons = { "[+]", "[↩]", "[↩+]", "[x]" };
        public static readonly string[] Actions = { "invite", "reply", "replyinvite", "skip" };
        public static readonly string[] Tips = { "Invite", "Reply", "Reply and invite", "Skip" };

        private readonly List<RowView> rows = new List<RowView>();
        private readonly List<RowKey> keys = new List<RowKey>();                   // parallel to rows
        private readonly Dictionary<long, string> notes = new Dictionary<long, string>();
        private readonly List<OverlayLine> lines = new List<OverlayLine>();        // the feed: scrolls
        private readonly List<OverlayLine> stripLines = new List<OverlayLine>();   // the strip: pinned
        private readonly List<PayBlockLine> noteLines = new List<PayBlockLine>();  // the list's notice
        private readonly List<StripItem> active = new List<StripItem>();           // the to-do list
        // Who has been answered. Not for painting: it is what the ONE decider (ActiveMessages
        // .IsWaiting) is asked with when a row is laid out, so a row's buttons and the pinned strip
        // are the same judgement rather than two that can drift.
        private ActiveMessages answered = ActiveMessages.Empty;
        private List<StripItem> strip = new List<StripItem>();

        private int scroll;                  // pixels hidden above the first line
        private bool follow = true;          // the newest line stays in view
        private bool barHot;                 // the cursor is on the scrollbar
        private bool dragging;
        private int dragFrom, dragScroll;

        // ---- the one window, two parts -------------------------------------------------------
        //
        // The player list is anchored BESIDE the game's party panel (y 204..554 on his screen) and
        // the feed sits over the game's chat box (y 560..830). One rectangle cannot be both without
        // covering 350 px of the game between them, so the window is the UNION of the two parts and
        // its REGION is the two parts themselves: the gap is not part of the window at all, the game
        // shows through it, and a click there reaches the game. With no list the region is dropped
        // and the window is exactly the rectangle it always was.
        private Rectangle feedScreen = Default();   // the feed's own rectangle, screen pixels
        private Rectangle blockScreen;              // the list's, screen pixels; Empty = no list
        private Rectangle feedBoxSet;               // the same two in client pixels, which is what
        private Rectangle blockBox;                 // every paint and hit test below works in

        // With no player list the feed IS the client, and that is read LIVE rather than remembered:
        // a cached box outlived the client it was measured from (setting ClientSize before the handle
        // exists reports the bordered size inside the resize, so the box came out 14 px taller and
        // wider than the window) and the feed, its scrollbar and its thumb were then drawn past the
        // window's bottom and right edges. With a list the two parts keep the boxes Boxes() made.
        private Rectangle feedBox
        {
            get
            {
                if (blockScreen.IsEmpty) return new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
                return feedBoxSet;
            }
            set { feedBoxSet = value; }
        }
        private PayBlock pay = PayBlock.Nothing;

        private bool blockDrag;
        private Point blockFrom;
        private Rectangle gestureFrom, gestureFeed; // where a move or a resize started

        // The list was dragged, or let go. The host keeps the offset and saves it: the block is
        // anchored to the game's panel, so a drag moves the OFFSET and never the spacing.
        public Action<int, int> BlockDragged;
        public Action BlockDropped;

        /// <summary>A button on a row was clicked: (the feed line's id, one word of Actions). The
        /// host does the deed; the window only says which row and which glyph.</summary>
        public Action<long, string> Clicked;

        // ---- the chips: the filters and the strip's own tick boxes, IN the overlay (O6, §8) ----
        //
        // The four filter boxes and the eleven strip items used to live only on the main window's
        // Widgets page, so turning the global off meant leaving the game. They are chips in the
        // pinned header now: one tap each, no window to find. The window owns no state of its own -
        // it paints what SetChips was handed and reports the key that was tapped; MainForm is still
        // the one place a filter or a tick changes, and the one place that saves.
        private readonly List<OverlayChip> chips = new List<OverlayChip>();
        private int chipRows;                 // how many painted rows the chips took
        private FeedFilter chipFilter = FeedFilter.AllOn();
        private StripChecks chipChecks = StripChecks.Default;
        private bool checksOpen;              // the gear: the eleven strip ticks are shown

        /// <summary>A chip was tapped: its key, one of OverlayChip.Keys. The host turns it into a
        /// filter, a tick or the gear; the window decides nothing.</summary>
        public Action<string> ChipClicked;

        /// <summary>Are the eleven strip ticks unfolded under the filter chips?</summary>
        public bool ChecksOpen { get { return checksOpen; } }

        public void ToggleChecks()
        {
            checksOpen = !checksOpen;
            Relayout();
        }

        /// <summary>What the chips SHOW: the filter the feed is drawn with and the ticks the strip is
        /// built from. Called every refresh, so a change made anywhere (the Widgets page, a profile
        /// load) is on the chips at once.</summary>
        public void SetChips(FeedFilter filter, StripChecks checks)
        {
            chipFilter = filter ?? FeedFilter.AllOn();
            chipChecks = checks ?? StripChecks.Default;
            Relayout();
        }

        public int ChipCount { get { return chips.Count; } }

        /// <summary>How many painted rows the chips took in the pinned header.</summary>
        public int ChipRows { get { return chipRows; } }

        public OverlayChip ChipAt(int i) { return chips[i]; }

        /// <summary>The chip with that key, or a chip with a null key when there is none.</summary>
        public OverlayChip ChipOf(string key)
        {
            for (int i = 0; i < chips.Count; i++) if (chips[i].Key == key) return chips[i];
            return new OverlayChip(null, "", false);
        }

        public OverlayChatWindow()
        {
            DoubleBuffered = true;
            BackColor = Theme.P.Ground;
            MinimumSize = new Size(320, 120);
            Bounds = Default();
            Interactive = HitsControl;
            Boxes();
        }

        public static Rectangle Default()
        {
            return new Rectangle(DefaultX, DefaultY, DefaultW, DefaultH);
        }

        // A saved rectangle, repaired: an old profile saves zeroes, and a window smaller than the
        // minimum or wider than every screen is not a window he can use.
        public static Rectangle Repair(Rectangle r)
        {
            if (r.Width < 320 || r.Height < 120) return Default();
            Rectangle all = Rectangle.Empty;
            foreach (Screen s in Screen.AllScreens) all = all.IsEmpty ? s.Bounds : Rectangle.Union(all, s.Bounds);
            if (!all.IsEmpty && !all.IntersectsWith(r)) return Default();
            return r;
        }

        public int LineCount { get { return lines.Count; } }
        public int ScrollOffset { get { return scroll; } }
        public bool BarHot { get { return barHot; } }

        public OverlayLine LineAt(int i) { return lines[i]; }

        // The pinned header. It is NOT part of the scrolling content: the party line is the one thing
        // he reads without looking for it, and as the feed's first line it scrolled away the moment
        // the feed overflowed.
        public int StripLineCount { get { return stripLines.Count; } }

        public OverlayLine StripLineAt(int i) { return stripLines[i]; }

        protected override void OnScaleChanged() { Relayout(); }

        // The pinned header's own height. It GROWS: the notice, the wrapped strip and the chip rows
        // (eleven more of them once the gear is open) all live in it, so it is never a constant - and
        // it is capped by the feed's own box, because a header taller than the window would otherwise
        // be painted past the bottom edge and leave the feed a negative view.
        public int StripHeight
        {
            get
            {
                int want = (noteLines.Count + stripLines.Count + chipRows) * Kit.LineH;
                return Math.Max(0, Math.Min(want, feedBox.Height));
            }
        }

        // The feed's own window: what is left of the feed's part of the client under the pinned
        // strip. With no player list the feed IS the whole client, which is what it always was.
        public int ViewTop { get { return feedBox.Top + StripHeight; } }

        public int ViewHeight { get { return Math.Max(0, feedBox.Height - StripHeight); } }

        // ---- the two parts ---------------------------------------------------------------------

        /// <summary>The feed's rectangle in screen pixels - what the owner drags, resizes and saves.
        /// With no list it is the window; with one it is the window's lower part.</summary>
        public Rectangle FeedScreen { get { return feedScreen; } }

        /// <summary>The player list's rectangle in screen pixels; Empty when there is none.</summary>
        public Rectangle BlockScreen { get { return blockScreen; } }

        /// <summary>The feed's rectangle in client pixels.</summary>
        public Rectangle FeedBox { get { return feedBox; } }

        /// <summary>The list's rectangle in client pixels; Empty when there is none.</summary>
        public Rectangle BlockBox { get { return blockBox; } }

        /// <summary>What the list is saying right now.</summary>
        public PayBlock Pay { get { return pay; } }

        /// <summary>The list, built by the host. Anchored lines put the window beside the party
        /// panel; the not-calibrated notice does not - it is drawn in the window the feed already
        /// has, because nothing can be lined up and rows in the wrong places are worse than none.
        /// </summary>
        public void SetPay(PayBlock block)
        {
            pay = block ?? PayBlock.Nothing;
            Rectangle want = pay.Anchored ? pay.Rect : Rectangle.Empty;
            if (want != blockScreen)
            {
                blockScreen = want;
                Place();
            }
            Relayout();
        }

        /// <summary>Where the feed goes. Repaired like any saved rectangle, then the window is put
        /// back over the union of the two parts.</summary>
        public void SetFeed(Rectangle at)
        {
            feedScreen = Repair(at);
            Place();
        }

        // The window is the union; the two parts keep their own places inside it. Boxes() runs
        // whatever Bounds did: a change of LOCATION alone raises OnMove and not OnResize, so relying
        // on the resize would leave the two parts measured against the window's old corner.
        private void Place()
        {
            Rectangle want = blockScreen.IsEmpty ? feedScreen : Rectangle.Union(feedScreen, blockScreen);
            if (Bounds != want) Bounds = want;
            Boxes();
        }

        // Where each part is in client pixels, and the region that makes the gap between them not
        // part of the window. With no list: no region at all, and the feed is the whole client.
        private void Boxes()
        {
            Rectangle b = Bounds;
            if (blockScreen.IsEmpty)
            {
                feedScreen = b;
                feedBox = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
                blockBox = Rectangle.Empty;
                // Control.Region disposes whatever it held, so the old shape is not leaked.
                if (Region != null) Region = null;
                return;
            }
            feedBox = new Rectangle(feedScreen.X - b.X, feedScreen.Y - b.Y,
                                    feedScreen.Width, feedScreen.Height);
            blockBox = new Rectangle(blockScreen.X - b.X, blockScreen.Y - b.Y,
                                     blockScreen.Width, blockScreen.Height);
            Region made = new Region(feedBox);
            made.Union(blockBox);
            Region = made;
        }

        // Oldest first, as the feed hands them over.
        public void SetRows(IList<RowView> next)
        {
            SetRows(next, null);
        }

        /// <summary>The rows and, line for line, what the buttons need to know about them. A null
        /// list of keys is a feed with no buttons at all, which is what every caller that does not
        /// care (and every old suite) still gets.</summary>
        public void SetRows(IList<RowView> next, IList<RowKey> rowKeys)
        {
            rows.Clear();
            keys.Clear();
            if (next != null) foreach (RowView r in next) rows.Add(r);
            if (rowKeys != null) foreach (RowKey k in rowKeys) keys.Add(k);
            Relayout();
        }

        /// <summary>What came of a click on that row, in his words: "позван 3/5", "пати полная".
        /// An empty note takes the line away again.</summary>
        public void SetNote(long id, string text)
        {
            if (id <= 0) return;
            if (string.IsNullOrEmpty(text)) notes.Remove(id);
            else notes[id] = text;
            Relayout();
        }

        public string NoteOf(long id)
        {
            string s;
            return notes.TryGetValue(id, out s) ? s : "";
        }

        public void SetStrip(List<StripItem> items)
        {
            strip = items ?? new List<StripItem>();
            Relayout();
        }

        /// <summary>The strip's SECOND payload: the personal whispers nobody has answered yet, newest
        /// first, pinned above the status facts. One row each - they are not packed left to right
        /// like the facts, because a to-do list he has to read along a line is not a list - and never
        /// more than ActiveMessages.Cap of them, enforced here as well as in the model: this cap is
        /// the only thing between the to-do list and the feed it would otherwise cover, and the
        /// window is the last place it can be held.</summary>
        public void SetActive(List<StripItem> items)
        {
            SetActive(items, answered);
        }

        /// <summary>The pinned rows AND the men they were picked from, in one call: the strip and
        /// every row's buttons are then built from the same answer, by the same decider, in the same
        /// breath. A caller that hands over items alone (the suite's cap check) keeps the men it
        /// already gave.</summary>
        public void SetActive(List<StripItem> items, ActiveMessages men)
        {
            answered = men ?? ActiveMessages.Empty;
            active.Clear();
            if (items != null)
                for (int i = 0; i < items.Count && active.Count < ActiveMessages.Cap; i++)
                    if (items[i] != null) active.Add(items[i]);
            Relayout();
        }

        /// <summary>How many pinned active-message rows the strip is showing.</summary>
        public int ActiveLineCount { get { return active.Count; } }

        /// <summary>The i-th pinned active message, newest first.</summary>
        public StripItem ActiveAt(int i) { return active[i]; }

        public int ContentHeight { get { return lines.Count * Kit.LineH + 2 * Pad; } }

        public int MaxScroll { get { return Math.Max(0, ContentHeight - ViewHeight); } }

        public void ScrollBy(int px)
        {
            SetScroll(scroll + px);
        }

        public void SetScroll(int px)
        {
            int max = MaxScroll;
            int want = px < 0 ? 0 : (px > max ? max : px);
            follow = want >= max;
            if (want == scroll) return;
            scroll = want;
            Invalidate();
        }

        // ------------------------------------------------------------------ layout

        // Two lists, because the window has two parts. The strip is the pinned header (its own line,
        // or lines when it wraps); the feed scrolls under it, one or more lines per row, with the
        // verdict under each judged dm as a grey line (question 1a) and the buttons on the question's
        // own line.
        private void Relayout()
        {
            lines.Clear();
            stripLines.Clear();
            noteLines.Clear();
            int w = TextWidth();

            // A list that cannot be anchored says so HERE, over the feed, pinned above the strip:
            // there is nowhere else it could be, because without the calibration there is no anchor.
            if (pay.Shown && !pay.Anchored)
                for (int i = 0; i < pay.Lines.Count; i++) noteLines.Add(pay.Lines[i]);

            // His to-do list comes FIRST, above the status facts: the very top of the overlay is the
            // one place he reads without looking for it, and the whole point of the list is that the
            // answer is visible without scrolling or remembering. One row per message, never packed
            // in with a fact - a buyer's name beside «пати 3/5» is not a to-do list.
            for (int i = 0; i < active.Count; i++)
            {
                var one = new List<StripItem>();
                one.Add(active[i]);
                stripLines.Add(new OverlayLine { Kind = OverlayLineKind.Strip, Items = one });
            }

            foreach (List<StripItem> one in OverlayModel.Wrap(strip, Measure, w, Kit.Gap12))
                stripLines.Add(new OverlayLine { Kind = OverlayLineKind.Strip, Items = one });

            LayoutChips();

            for (int r = 0; r < rows.Count; r++)
            {
                RowView row = rows[r];
                RowKey key = r < keys.Count ? keys[r] : new RowKey(0, row.Name, false);
                // The buttons belong on a whisper that is STILL UNDER QUESTION and on no other row:
                // «эти сообщения нужны только на те сообщения которые под вопросом - те на которые
                // нету ответа» (2026-12-24). Lighting them on every whisper forever - what this line
                // did until today - offered [+] on men he had already invited, which is the thing he
                // reported. Asked what a man already in the party should get: «никакие очевидно».
                //
                // THE SAME CALL decides the pinned strip (ActiveMessages.Pick), so pinned at the top
                // and buttons lit are one judgement, not two. Id > 0 is not part of that judgement -
                // it is only whether there is a feed row for a click to name.
                bool acts = ActiveMessages.IsWaiting(key.Mine, key.Who, answered) && key.Id > 0;

                string head = Head(row);
                foreach (string piece in Wrap(head + row.Text, w, Theme.FontBody))
                    lines.Add(new OverlayLine { Kind = OverlayLineKind.Message, Text = piece });

                string verdict = Verdict(row);
                if (verdict.Length > 0)
                {
                    int room = acts ? w - ButtonsW() - Kit.Gap8 : w;
                    List<string> pieces = Wrap(verdict, Math.Max(40, room), Theme.FontBodyMedium);
                    for (int i = 0; i < pieces.Count; i++)
                    {
                        // The buttons go on the LAST piece of the verdict, so a verdict that wraps
                        // does not push them off their own row.
                        bool last = i == pieces.Count - 1;
                        lines.Add(new OverlayLine
                        {
                            Kind = acts && last ? OverlayLineKind.Question : OverlayLineKind.Verdict,
                            Text = pieces[i],
                            Id = acts && last ? key.Id : 0,
                            Who = key.Who
                        });
                    }
                }
                else if (acts)
                {
                    // Nothing decided yet - the buttons still get a row of their own, because he can
                    // answer a man before the gateway has said anything about him.
                    lines.Add(new OverlayLine
                    {
                        Kind = OverlayLineKind.Question,
                        Text = "",
                        Id = key.Id,
                        Who = key.Who
                    });
                }

                string note = NoteOf(key.Id);
                if (note.Length > 0)
                    foreach (string piece in Wrap("→ " + note, w, Theme.FontBodyMedium))
                        lines.Add(new OverlayLine { Kind = OverlayLineKind.Verdict, Text = piece });
            }

            if (follow) scroll = MaxScroll;
            else if (scroll > MaxScroll) scroll = MaxScroll;
            Invalidate();
        }

        // ---- the chips' own layout ---------------------------------------------------------
        //
        // One row of filter chips, always; under it, when the gear is open, the eleven strip ticks.
        // They are laid out as painted rows of the pinned header, so they never scroll away and the
        // feed's own window starts under them (ViewTop reads StripHeight, which counts chipRows).

        /// <summary>The strip items in the strip's own order, in his words. The chip for an item the
        /// strip cannot draw yet (Handover: its wording is not agreed) is still shown, because its
        /// tick is his to set - the strip simply draws nothing for it.</summary>
        internal static string StripChipText(string key)
        {
            switch (key)
            {
                case OverlayModel.KeyParty: return "пати";
                case OverlayModel.KeyRound: return "время";
                case OverlayModel.KeyInvited: return "позвано";
                case OverlayModel.KeyQueue: return "очередь";
                case OverlayModel.KeyToAnswer: return "вопросы";
                case OverlayModel.KeySpam: return "спам";
                case OverlayModel.KeyWhispers: return "dm";
                case OverlayModel.KeyGateway: return "шлюз";
                case OverlayModel.KeyToday: return "сегодня";
                case OverlayModel.KeyLastEvent: return "событие";
                case OverlayModel.KeyHandover: return "передача";
                default: return key ?? "";
            }
        }

        internal static int ChipW(string text)
        {
            return Kit.TextW(text ?? "", Theme.FontSmall) + 14;
        }

        private void LayoutChips()
        {
            chips.Clear();
            chipRows = 0;

            var want = new List<OverlayChip>();
            want.Add(new OverlayChip(OverlayChip.Mine, "мои", chipFilter.Mine));
            want.Add(new OverlayChip(OverlayChip.Out, "@исх", chipFilter.WhispersOut));
            want.Add(new OverlayChip(OverlayChip.In, "@вх", chipFilter.WhispersIn));
            want.Add(new OverlayChip(OverlayChip.Others,
                chipFilter.OthersChannel == FeedChannel.Global ? "глобал" : "трейд",
                chipFilter.Others));
            want.Add(new OverlayChip(OverlayChip.AllOn, "всё вкл", false));
            want.Add(new OverlayChip(OverlayChip.AllOff, "всё выкл", false));
            want.Add(new OverlayChip(OverlayChip.Gear, checksOpen ? "строка ▴" : "строка ▾", checksOpen));
            if (checksOpen)
                for (int i = 0; i < OverlayModel.StripOrder.Count; i++)
                {
                    string key = OverlayModel.StripOrder[i];
                    want.Add(new OverlayChip(OverlayChip.StripKey(key), StripChipText(key),
                                             chipChecks.Has(key)));
                }

            int rowTop = (noteLines.Count + stripLines.Count) * Kit.LineH;
            int right = Math.Max(feedBox.X + Pad + 40, feedBox.Right - Pad - BarW);
            int x = feedBox.X + Pad;
            int row = 0;
            for (int i = 0; i < want.Count; i++)
            {
                OverlayChip chip = want[i];
                int w = ChipW(chip.Text);
                if (x > feedBox.X + Pad && x + w > right) { row++; x = feedBox.X + Pad; }
                int y = feedBox.Y + rowTop + row * Kit.LineH;
                chip.Box = new Rectangle(x, y + 1, w, Kit.LineH - 2);
                chips.Add(chip);
                x += w + Kit.Gap4;
            }
            chipRows = chips.Count == 0 ? 0 : row + 1;
        }

        /// <summary>The chip under the cursor, if any. The click zone is ClickH tall, like every
        /// other button in this window (FRONTEND rule 11).</summary>
        internal bool HitsChip(Point p, out string key)
        {
            key = null;
            for (int i = 0; i < chips.Count; i++)
            {
                Rectangle box = chips[i].Box;
                int top = box.Top + (box.Height - ClickH) / 2;
                Rectangle zone = Rectangle.FromLTRB(box.Left, Math.Min(top, box.Top),
                                                    box.Right, Math.Max(top + ClickH, box.Bottom));
                if (!zone.Contains(p)) continue;
                key = chips[i].Key;
                return true;
            }
            return false;
        }

        private void PaintChips(Graphics g)
        {
            for (int i = 0; i < chips.Count; i++)
            {
                OverlayChip chip = chips[i];
                if (chip.On) Kit.FillRound(g, chip.Box, Kit.Radius, Theme.P.LineHi);
                else Kit.StrokeRound(g, chip.Box, Kit.Radius, Theme.P.Line);
                Kit.DrawAt(g, chip.Text, Theme.FontSmall, chip.On ? Theme.P.Ink : Theme.P.Dim,
                           chip.Box.Left + 7, Kit.Baseline(chip.Box.Top, chip.Box.Height, Theme.FontSmall));
            }
        }

        public static string Head(RowView row)
        {
            string who = row.Name.Length > 0 ? row.Name + ": " : "";
            return row.Mark.Length > 0 ? row.Mark + " " + who : who;
        }

        // The verdict in the DECISIONS column's words: "BUY gw приглашён 3/5". Empty while nothing
        // has been decided - a line with no verdict gets no grey line under it.
        public static string Verdict(RowView row)
        {
            if (row.State == FeedVerdict.Decided)
            {
                FeedRow shown = FeedList.ShowAction(row.Action);
                string tail = shown.Action + (shown.Digits == null ? "" : " " + shown.Digits)
                            + (shown.Tail == null ? "" : shown.Tail);
                return (row.Label + " " + row.Source + " " + tail).Trim();
            }
            if (row.State == FeedVerdict.Dropped && row.Action.Length > 0) return row.Action;
            return "";
        }

        // A question is a dm the bot would not answer itself: the decision feed draws exactly those
        // in Hi, and it is the same test here, so the two windows never disagree about which line
        // is waiting for him.
        public static bool IsQuestion(RowView row)
        {
            return row.State == FeedVerdict.Decided
                && FeedList.ShowAction(row.Action).Tone == FeedTone.Hi;
        }

        public static int ButtonsW()
        {
            int w = 0;
            for (int i = 0; i < Buttons.Length; i++)
                w += Kit.TextW(Buttons[i], Theme.FontSmall) + 16 + (i > 0 ? Kit.Gap4 : 0);
            return w;
        }

        /// <summary>Where the buttons are drawn on a row, counted from the feed's right edge in
        /// exactly the order ButtonsW() measures them, so the paint and the hit test can never
        /// disagree about which glyph the cursor is on.</summary>
        public static Rectangle ButtonBox(int index, int right, int y)
        {
            int x = right - ButtonsW();
            for (int i = 0; i < index && i < Buttons.Length; i++)
                x += Kit.TextW(Buttons[i], Theme.FontSmall) + 16 + Kit.Gap4;
            int bw = Kit.TextW(Buttons[index], Theme.FontSmall) + 16;
            return new Rectangle(x, y + 1, bw, Kit.LineH - 2);
        }

        private int ButtonsRight()
        {
            return feedBox.Right - Pad - BarW;
        }

        // The top of painted line i, the same arithmetic OnPaint walks.
        private int LineTopAt(int i)
        {
            return ViewTop + Pad - scroll + i * Kit.LineH;
        }

        /// <summary>The glyph under the cursor, if any. The click ZONE is ClickH tall even where the
        /// glyph's own row is shorter (FRONTEND rule 11): a 9 px glyph he cannot hit is not a button.
        /// </summary>
        internal bool HitsButton(Point p, out long id, out string action)
        {
            id = 0;
            action = null;
            if (lines.Count == 0) return false;
            int right = ButtonsRight();
            for (int i = 0; i < lines.Count; i++)
            {
                OverlayLine line = lines[i];
                if (line.Kind != OverlayLineKind.Question || line.Id <= 0) continue;
                int y = LineTopAt(i);
                if (y + Kit.LineH < ViewTop || y > feedBox.Bottom) continue;
                int zoneTop = y + (Kit.LineH - ClickH) / 2;
                for (int b = 0; b < Buttons.Length; b++)
                {
                    Rectangle box = ButtonBox(b, right, y);
                    Rectangle zone = Rectangle.FromLTRB(box.Left, zoneTop, box.Right, zoneTop + ClickH);
                    if (!zone.Contains(p)) continue;
                    id = line.Id;
                    action = Actions[b];
                    return true;
                }
            }
            return false;
        }

        private int TextWidth()
        {
            return Math.Max(40, feedBox.Width - 2 * Pad - BarW);
        }

        private static int Measure(string s)
        {
            return Kit.TextW(s, Theme.FontBodyMedium);
        }

        // Greedy word wrap; a word longer than the width stands on its own line uncut (the owner's
        // chat box is the only place left to read it, so nothing is thrown away).
        internal static List<string> Wrap(string text, int width, Font font)
        {
            var outLines = new List<string>();
            string s = (text ?? "").Replace("\r", " ").Replace("\n", " ");
            if (s.Length == 0) { outLines.Add(""); return outLines; }
            string[] words = s.Split(' ');
            string line = "";
            foreach (string word in words)
            {
                if (word.Length == 0) continue;
                string next = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && Kit.TextW(next, font) > width) { outLines.Add(line); line = word; }
                else line = next;
            }
            if (line.Length > 0) outLines.Add(line);
            if (outLines.Count == 0) outLines.Add("");
            return outLines;
        }

        // ------------------------------------------------------------------ the scrollbar

        // The bar belongs to the feed, so it starts under the pinned strip.
        public Rectangle BarRect()
        {
            return new Rectangle(feedBox.Right - BarW, ViewTop, BarW, ViewHeight);
        }

        public Rectangle ThumbRect()
        {
            int h = ViewHeight;
            int content = Math.Max(h, ContentHeight);          // ContentHeight is never 0: 2 * Pad
            int thumb = Math.Max(24, (int)((long)h * h / content));
            if (thumb > h) thumb = h;
            int span = h - thumb;
            int max = MaxScroll;
            int top = max <= 0 ? 0 : (int)((long)span * scroll / max);
            return new Rectangle(feedBox.Right - BarW + BarInset, ViewTop + top,
                                 BarW - 2 * BarInset, thumb);
        }

        private bool HitsBar(Point p)
        {
            return BarRect().Contains(p);
        }

        // What the window handles itself rather than letting the window manager drag or resize:
        // the scrollbar, and the player list - which is dragged by its own offset, not by moving
        // the whole window, because it is anchored to the game's party panel.
        private bool HitsControl(Point p)
        {
            long id;
            string action;
            string chip;
            return HitsBar(p) || HitsButton(p, out id, out action) || HitsChip(p, out chip)
                || (!blockBox.IsEmpty && blockBox.Contains(p));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (blockDrag)
            {
                // In SCREEN pixels: the window itself moves under the drag (the block's anchor does
                // not), so a client delta would feed its own movement back in.
                Point now = PointToScreen(e.Location);
                int dx = now.X - blockFrom.X, dy = now.Y - blockFrom.Y;
                blockFrom = now;
                Action<int, int> moved = BlockDragged;
                if (moved != null && (dx != 0 || dy != 0)) moved(dx, dy);
                return;
            }
            if (dragging)
            {
                int span = Math.Max(1, ViewHeight - ThumbRect().Height);
                SetScroll(dragScroll + (int)((long)(e.Y - dragFrom) * MaxScroll / span));
                return;
            }
            SetBarHot(HitsBar(e.Location));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            // The chips sit in the pinned header, above every row: they are tested first because the
            // header is painted over the feed, so a click there must never reach a row under it.
            string chipKey;
            if (HitsChip(e.Location, out chipKey))
            {
                Action<string> tapped = ChipClicked;
                if (tapped != null) tapped(chipKey);
                return;
            }
            // A glyph first: it sits inside the list's own box on a narrow window, and a button that
            // dragged the list instead of inviting would be the worst of both.
            long hitId;
            string hitAction;
            if (HitsButton(e.Location, out hitId, out hitAction))
            {
                Action<long, string> told = Clicked;
                if (told != null) told(hitId, hitAction);
                return;
            }
            if (!blockBox.IsEmpty && blockBox.Contains(e.Location) && !HitsBar(e.Location))
            {
                blockDrag = true;
                blockFrom = PointToScreen(e.Location);
                return;
            }
            if (!HitsBar(e.Location)) return;
            if (ThumbRect().Contains(e.Location))
            {
                dragging = true;
                dragFrom = e.Y;
                dragScroll = scroll;
                return;
            }
            // A click above or below the thumb pages by a screen, as every list does.
            SetScroll(scroll + (e.Y < ThumbRect().Top ? -ViewHeight : ViewHeight));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            dragging = false;
            if (!blockDrag) return;
            blockDrag = false;
            Action dropped = BlockDropped;
            if (dropped != null) dropped();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!dragging) SetBarHot(false);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollBy(e.Delta > 0 ? -WheelPx : WheelPx);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // Mid-gesture the window is whatever the owner is dragging it to, and the feed has to
            // follow it live: without this the feed's painted part would stay its old size until he
            // let go, which looks like a window that resizes everything except what he is resizing.
            if (!gestureFrom.IsEmpty && !blockScreen.IsEmpty) feedScreen = Dragged();
            Boxes();
            Relayout();
        }

        // The feed, moved and resized by whatever the window has done at each of its four edges
        // since the gesture started.
        private Rectangle Dragged()
        {
            Rectangle now = Bounds;
            return Rectangle.FromLTRB(
                gestureFeed.Left + (now.Left - gestureFrom.Left),
                gestureFeed.Top + (now.Top - gestureFrom.Top),
                gestureFeed.Right + (now.Right - gestureFrom.Right),
                gestureFeed.Bottom + (now.Bottom - gestureFrom.Bottom));
        }

        internal void SetBarHot(bool on)
        {
            if (on == barHot) return;
            barHot = on;
            Invalidate(BarRect());
        }

        protected override void WndProc(ref Message m)
        {
            // The body is a caption, so a cursor over it sends NC messages and OnMouseLeave never
            // comes: the bar would stay lit after the cursor walked off it.
            const int WM_NCMOUSEMOVE = 0xA0, WM_NCMOUSELEAVE = 0x2A2;
            if (m.Msg == WM_NCMOUSEMOVE || m.Msg == WM_NCMOUSELEAVE) SetBarHot(false);
            // A window-manager move or resize is a move or resize of the FEED: the list is anchored
            // to the game's party panel and goes back beside it when the gesture ends. Read before
            // the base handles it, applied after, so the drag loop is never fought mid-gesture.
            if (m.Msg == OverlayForm.WM_ENTERSIZEMOVE) { gestureFrom = Bounds; gestureFeed = feedScreen; }
            base.WndProc(ref m);
            if (m.Msg == OverlayForm.WM_EXITSIZEMOVE) AfterGesture();
        }

        // The gesture is over: the feed keeps what the drag gave it, and the union is taken again so
        // the list lands back on its anchor beside the party panel.
        private void AfterGesture()
        {
            if (gestureFrom.IsEmpty) return;
            Rectangle want = Dragged();
            gestureFrom = Rectangle.Empty;
            SetFeed(want);
        }

        // ------------------------------------------------------------------ paint

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // Only the part the window really has. The gap between the two parts is not painted at
            // all, so it is a hole even where the window region is not applied - a PrintWindow of
            // this window, for one. With no list the feed IS the whole client, as it always was.
            Kit.FillRect(e.Graphics, feedBox.X, feedBox.Y, feedBox.Width, feedBox.Height,
                         Theme.P.Ground);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color edge = Banned ? Theme.P.Fault : Theme.P.Line;
            Kit.FillRect(g, feedBox.X, feedBox.Y, feedBox.Width, feedBox.Height, Theme.P.Ground);
            // While a drag is over a banned place (the party rows, the notice stack) the frame says so.
            Kit.StrokeRound(g, feedBox, 0, edge);

            // The feed first, the pinned header over it. The header's own fill is what hides the
            // line being scrolled under it - a clipping region would NOT: Kit.DrawAt puts its text
            // down with GDI (TextRenderer), which ignores the GDI+ clip, and the first render of
            // this window came back with a feed line printed straight across the strip.
            int top = ViewTop;
            int y = top + Pad - scroll;
            for (int i = 0; i < lines.Count; i++, y += Kit.LineH)
            {
                if (y + Kit.LineH < top) continue;
                if (y > feedBox.Bottom) break;
                PaintLine(g, lines[i], y);
            }
            PaintHeader(g);
            PaintBar(g);
            PaintBlock(g, edge);
        }

        // The player list, beside the game's own party panel. Its own well and frame, so it reads as
        // one block however far it sits from the feed, and one line per member at the GAME'S pitch.
        private void PaintBlock(Graphics g, Color edge)
        {
            if (blockBox.IsEmpty || !pay.Anchored) return;
            Kit.FillRect(g, blockBox.X, blockBox.Y, blockBox.Width, blockBox.Height, Theme.P.Well);
            Kit.StrokeRound(g, blockBox, 0, edge);
            Point at = Bounds.Location;
            for (int i = 0; i < pay.Lines.Count; i++)
            {
                PayBlockLine l = pay.Lines[i];
                int ly = l.Rect.Top - at.Y;
                bool head = l.Slot < 0 && i == 0;
                Font f = head ? Theme.FontBodyMedium : Theme.FontStripDigits;
                Kit.DrawAt(g, l.Text, f, head ? Theme.P.Hi : ColourOf(l.Role),
                           l.Rect.Left - at.X + PayList.Pad, Kit.Baseline(ly, PayList.RowH, f));
            }
        }

        // The pinned strip: always at the top, however long the feed grows, with a hairline under it
        // so the two parts read as two parts. The player list's notice, when it cannot be anchored,
        // is pinned above the strip - it is the one thing he must read before he trusts the rest.
        private void PaintHeader(Graphics g)
        {
            if (stripLines.Count == 0 && noteLines.Count == 0 && chips.Count == 0) return;
            int x = feedBox.X, w = feedBox.Width;
            int h = StripHeight;
            Kit.FillRect(g, x, feedBox.Y, w, h, Theme.P.Well);
            int row = 0;
            for (int i = 0; i < noteLines.Count; i++, row++)
            {
                int y = feedBox.Y + row * Kit.LineH;
                Kit.DrawAt(g, noteLines[i].Text, Theme.FontBodyMedium, ColourOf(noteLines[i].Role),
                           x + Pad, Kit.Baseline(y, Kit.LineH, Theme.FontBodyMedium));
            }
            for (int i = 0; i < stripLines.Count; i++, row++)
            {
                int y = feedBox.Y + row * Kit.LineH;
                PaintStrip(g, stripLines[i], Kit.Baseline(y, Kit.LineH, Theme.FontBody));
            }
            PaintChips(g);
            Kit.FillRect(g, x, feedBox.Y + h - 1, w, 1, Theme.P.Line);
        }

        private void PaintLine(Graphics g, OverlayLine line, int y)
        {
            int baseline = Kit.Baseline(y, Kit.LineH, Theme.FontBody);
            if (line.Kind == OverlayLineKind.Message)
            {
                Kit.DrawAt(g, line.Text, Theme.FontBody, Theme.P.Ink, feedBox.X + Pad, baseline);
                return;
            }

            // The verdict, and on a whisper-to-me row the live buttons beside it.
            if (line.Text.Length > 0)
                Kit.DrawAt(g, line.Text, Theme.FontBodyMedium, Theme.P.Dim, feedBox.X + Pad, baseline);
            if (line.Kind != OverlayLineKind.Question || line.Id <= 0) return;

            int right = ButtonsRight();
            for (int b = 0; b < Buttons.Length; b++)
            {
                Rectangle box = ButtonBox(b, right, y);
                Kit.StrokeRound(g, box, Kit.Radius, Theme.P.Line);
                // Live, so they are inked in the body colour: Faint was the colour of a dead button.
                Kit.DrawAt(g, Buttons[b], Theme.FontSmall, Theme.P.Ink, box.Left + 8,
                           Kit.Baseline(y, Kit.LineH, Theme.FontSmall));
            }
        }

        // One line of the header. The background is the header's, not this line's.
        private void PaintStrip(Graphics g, OverlayLine line, int baseline)
        {
            int x = feedBox.X + Pad;
            foreach (StripItem item in line.Items)
            {
                foreach (Run run in item.Runs)
                {
                    // DrawAt answers with the text's advance, not with the next x.
                    x += Kit.DrawAt(g, run.Text, FaceOf(run.Role), ColourOf(run.Role), x, baseline) + 4;
                }
                x += Kit.Gap12 - 4;
            }
        }

        // ONE optical size across the strip. The kit gives digits the mono face and words the body
        // face at the same 9 pt, but a point size is not an optical size: the mono face inks a figure
        // 10 px where the body face inks a capital 8, so the numbers stood a quarter taller than the
        // words beside them and the line read as noise ("цифры сильно больше букв", 2026-12-23).
        // Theme.FontStripDigits is the same mono face a size down - 9 px of ink, and the body face's
        // own 7 px figure advance, so nothing reflows. Emphasis here is colour and weight, never size.
        internal static Font FaceOf(RunRole role)
        {
            return role == RunRole.Ledger ? Theme.FontStripDigits : Theme.FontBodyMedium;
        }

        // The redesign's tokens, by name (OverlayModel chooses the name, never the colour).
        internal static Color ColourOf(RunRole role)
        {
            switch (role)
            {
                case RunRole.Ledger: return Theme.P.Ledger;
                case RunRole.Ink: return Theme.P.Ink;
                case RunRole.Live: return Theme.P.Live;
                case RunRole.Await: return Theme.P.Await;
                case RunRole.Fault: return Theme.P.Fault;
                case RunRole.Faint: return Theme.P.Faint;
                default: return Theme.P.Dim;
            }
        }

        // The column is always there (text must not jump), but the bar itself is drawn only while
        // the cursor is on it - the owner's own rule.
        private void PaintBar(Graphics g)
        {
            if (!Hovered || MaxScroll <= 0) return;
            Rectangle thumb = ThumbRect();
            Kit.FillRound(g, thumb, Kit.Radius, Theme.P.LineHi);
        }
    }

    // The one thing in the whole overlay that takes the focus (G4, and priority 3 allows exactly
    // this one): a small field tied to a nick. It remembers who was in front when it opened - the
    // game, because the overlay itself never activates - and hands the focus straight back when it
    // closes, by Enter, by Escape or by a click anywhere else. Nothing is typed from here: Enter
    // hands the text to the host, which puts it in the ONE sender's inbox.
    internal sealed class OverlayReplyBox : Form
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        public const int BoxW = 420, BoxH = 26;

        // The suite swaps it, so a reply can be proven without a field appearing over his game.
        internal static Action<Form> Shower = delegate(Form w) { w.Show(); };

        private readonly TextBox input = new TextBox();
        private readonly IntPtr giveBackTo;
        private readonly Action<string> send;
        private bool done;

        // The field is gone: by Enter, by Escape, or because he clicked back into the game. Always
        // exactly once, and that is what releases the sender's hold - a hold nothing released would
        // be a bot that never spams again (G4).
        private readonly Action gone;

        private OverlayReplyBox(Point at, string nick, string prefill, Action<string> send, Action gone)
        {
            this.send = send;
            this.gone = gone;
            giveBackTo = GetForegroundWindow();
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.P.Line;
            Bounds = new Rectangle(at.X, at.Y, BoxW, BoxH);
            input.BorderStyle = BorderStyle.None;
            input.Font = Theme.FontBody;
            input.BackColor = Theme.P.Well;
            input.ForeColor = Theme.P.Ink;
            input.Text = prefill ?? "";
            input.SelectionStart = input.Text.Length;
            input.Bounds = new Rectangle(1, 5, BoxW - 2, BoxH - 6);
            // The nick is not editable and not part of the text: the host knows whose row it is.
            input.KeyDown += OnKey;
            Controls.Add(input);
            Text = nick ?? "";
        }

        /// <summary>Opens the field at a point on the screen. Null reply = he closed it.</summary>
        public static OverlayReplyBox Open(Point at, string nick, string prefill, Action<string> send)
        {
            return Open(at, nick, prefill, send, null);
        }

        /// <summary>The same, and who to tell when the field is gone whatever closed it.</summary>
        public static OverlayReplyBox Open(Point at, string nick, string prefill, Action<string> send,
                                           Action gone)
        {
            OverlayReplyBox box = new OverlayReplyBox(at, nick, prefill, send, gone);
            Shower(box);
            box.Focus();
            box.input.Focus();
            return box;
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { e.Handled = true; Finish(false); return; }
            if (e.KeyCode != Keys.Enter) return;
            e.Handled = true;
            e.SuppressKeyPress = true;          // no ding, and no newline in a one-line field
            Finish(true);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            // He clicked back into the game: the field goes, and nothing is sent he did not confirm.
            if (!done) Finish(false);
        }

        private void Finish(bool ok)
        {
            if (done) return;
            done = true;
            string text = (input.Text ?? "").Trim();
            Action<string> tell = send;
            // The focus goes back to the game BEFORE the line is handed over, so the sender's own
            // "is the game in front" gate is already true by the time it looks.
            if (giveBackTo != IntPtr.Zero) SetForegroundWindow(giveBackTo);
            if (ok && tell != null && text.Length > 0) tell(text);
            // The hold is released LAST: the line he just confirmed is in the inbox by now, so the
            // sender wakes to a queue that already has his answer in front of the next advert.
            Action after = gone;
            try { Close(); } catch (ObjectDisposedException) { }
            if (after != null) after();
        }
    }

    // The one owner of the one window. Nothing is created until Show().
    internal sealed class OverlayHost : IDisposable
    {
        private readonly ChatFeed feed;
        // The shield is asked for, never kept: MainForm stops and drops it when the overlay is
        // switched off, so a host holding the instance would register the next window with a dead
        // shield - hidden from neither the program's own screen grabs nor its own clicks.
        private readonly Func<OverlayShield> shieldNow;
        private readonly Func<OverlayState> read;
        private readonly Action<string> log;
        private Action<string> note;   // non-faults: the capture probe's verdict (see Note)
        private readonly Action<FeedLine, bool> onChanged;

        // How a window is put on the screen. The suites swap it for one that only makes the handle,
        // so a test can prove the wiring without a window appearing on the owner's desktop while he
        // is playing. Nothing else ever changes it.
        internal static Action<Form> Shower = delegate(Form w) { w.Show(); };

        private OverlayChatWindow window;
        private Rectangle bounds = OverlayChatWindow.Default();

        public OverlayHost(ChatFeed feed, Func<OverlayShield> shield, Func<OverlayState> read, Action<string> log)
        {
            if (feed == null) throw new ArgumentNullException("feed");
            if (read == null) throw new ArgumentNullException("read");
            this.feed = feed;
            this.shieldNow = shield;
            this.read = read;
            this.log = log;

            onChanged = delegate { Reload(); };
        }

        // Whoever is shielding right now; null when nobody is. A throw out of the supplier would
        // take a close or a half-second refresh down with it, so it is caught and journaled.
        private OverlayShield Shield
        {
            get
            {
                Func<OverlayShield> ask = shieldNow;
                if (ask == null) return null;
                try { return ask(); }
                catch (Exception ex)
                {
                    Say("overlay shield: " + ex.GetType().Name + ": " + ex.Message);
                    return null;
                }
            }
        }

        // Where the window may NOT be put: the party rows and the notice stack, which the program
        // reads off the screen and cannot read through a window. Null allows everything.
        public Func<Rectangle, bool> Allowed;

        public bool Open { get { return window != null; } }

        public OverlayChatWindow Window { get { return window; } }

        // Where the FEED is, or was: a closed overlay still has a place to open at. The window may be
        // bigger than that - with a player list it is the union of the two parts - but what the owner
        // placed, and what the profile keeps, is the feed.
        public Rectangle Bounds
        {
            get { return window == null ? bounds : window.FeedScreen; }
        }

        // How far the owner has dragged the player list from its anchor beside the party panel, and
        // who to tell when it moves so the profile keeps it.
        public Point PayOffset;
        public Action<Point> PayOffsetChanged;

        // The screen the game is on. A seam, so the block's geometry can be driven at a known size
        // from a suite instead of at whatever the machine running it happens to have.
        internal static Func<Rectangle> ScreenNow =
            delegate { return Screen.PrimaryScreen.Bounds; };

        public void Show(Rectangle at)
        {
            if (window != null) { Refresh(); return; }
            bounds = OverlayChatWindow.Repair(at);
            window = new OverlayChatWindow();
            window.SetFeed(bounds);
            window.Allowed = Allowed;
            window.BannedChanged += delegate { if (window != null) window.Invalidate(); };
            window.FormClosed += delegate { Hide(); };
            // A drag of the list moves its OFFSET from the anchor, never the window: the rows have
            // to stay beside their members, which is the whole point of anchoring them.
            window.BlockDragged = delegate(int dx, int dy) { DragBlock(dx, dy); };
            window.Clicked = delegate(long id, string what) { RowAction(id, what); };
            window.ChipClicked = delegate(string key) { ChipAction(key); };
            window.BlockDropped = delegate
            {
                Action<Point> saved = PayOffsetChanged;
                if (saved != null) saved(PayOffset);
            };
            feed.Changed += onChanged;
            Reload();
            Refresh();
            Shower(window);
            Register();
        }

        public void Hide()
        {
            if (window == null) return;
            OverlayChatWindow w = window;
            window = null;                      // before Close(): FormClosed comes back here
            if (reply != null)
            {
                try { reply.Close(); } catch (ObjectDisposedException) { }
                reply = null;
            }
            // The overlay going away is the last moment anybody could give the writer back.
            ReleaseTheWriter();
            bounds = w.FeedScreen;
            feed.Changed -= onChanged;
            OverlayShield live = Shield;
            if (live != null && w.IsHandleCreated) live.Unregister(w.Handle);
            try { w.Close(); w.Dispose(); }
            catch (Exception ex) { Say("overlay close: " + ex.GetType().Name + ": " + ex.Message); }
        }

        // The strip and the player list, every half second, off the same clock as the rail. The
        // list's clock needs nothing else: the seconds are counted from the step's own start time
        // against this clock, so the number moves without the collector touching anything - and a
        // number that has stopped moving is itself the sign that the collector is stuck.
        public void Refresh()
        {
            if (window == null) return;
            OverlayState s = read();
            lastPay = s.Pay;
            window.SetStrip(OverlayModel.Items(s.Facts, s.Checks ?? StripChecks.Default));
            window.SetActive(Pinned(s), s.Active);
            // The chips are a VIEW of the same two values the strip and the feed are built from, so
            // a tick changed anywhere - here, the Widgets page, a profile load - shows on them.
            window.SetChips(s.Filter, s.Checks);
            window.SetPay(BuildPay(s.Pay, DateTime.UtcNow));
            OverlayShield live = Shield;
            if (live != null && window.IsHandleCreated) live.Update(window.Handle, window.Bounds);
        }

        // The list as it was last read. A drag moves it with THIS, and reads nothing: ReadOverlay
        // takes engineLock on the UI thread, and a drag is one mouse-move event after another while
        // the round is typing - the whole world re-read per pixel.
        private PayView lastPay;

        /// <summary>The list dragged by (dx, dy): the OFFSET moves, never the window and never the
        /// spacing. A step that would put the block over something the program READS off the screen
        /// is refused - the party rows, the notice stack - which is the test a window move goes
        /// through and a drag of the list never did: it comes through OnMouseMove, not WM_MOVING, so
        /// nothing ever asked. Dragged 9 px left of the old anchor the block sat in the party-count
        /// band and 68 px left it covered the portraits, with the program still reading both.</summary>
        internal void DragBlock(int dx, int dy)
        {
            if (window == null) return;
            Point want = new Point(PayOffset.X + dx, PayOffset.Y + dy);
            PayBlock block = BuildPay(lastPay, DateTime.UtcNow, want);
            if (block.Anchored && !PlaceAllowed(block.Rect)) return;
            PayOffset = want;
            window.SetPay(block);
            OverlayShield live = Shield;
            if (live != null && window.IsHandleCreated) live.Update(window.Handle, window.Bounds);
        }

        // A ban test that throws bans nothing: the owner must still be able to move his list.
        private bool PlaceAllowed(Rectangle r)
        {
            Func<Rectangle, bool> ask = Allowed;
            if (ask == null) return true;
            try { return ask(r); }
            catch (Exception ex)
            {
                Say("overlay ban: " + ex.GetType().Name + ": " + ex.Message);
                return true;
            }
        }

        // The list, measured with the font it is painted in and kept clear of the game's chat box.
        internal PayBlock BuildPay(PayView view, DateTime now)
        {
            return BuildPay(view, now, PayOffset);
        }

        internal PayBlock BuildPay(PayView view, DateTime now, Point offset)
        {
            Rectangle screen = ScreenNow();
            int floor = Placement.ChatBox(screen.Width, screen.Height).Top;
            try
            {
                return PayList.Build(view, now, MeasurePay, offset.X, offset.Y,
                                     screen.Width, screen.Height, floor);
            }
            catch (Exception ex)
            {
                // A list that throws must not take the feed down with it: the feed is what he reads
                // while a sale is going on.
                Say("overlay list: " + ex.GetType().Name + ": " + ex.Message);
                return PayBlock.Nothing;
            }
        }

        private static int MeasurePay(string s)
        {
            return Kit.TextW(s, Theme.FontStripDigits);
        }

        // Every line the filter shows, oldest first. The whole tail is rebuilt rather than appended
        // to: a verdict changes a line that is already there, and 500 rows cost nothing.
        public void Reload()
        {
            if (window == null) return;
            OverlayState s = read();
            FeedFilter f = s.Filter ?? FeedFilter.AllOn();
            FeedLine[] snapshot = feed.Snapshot();
            var views = new List<RowView>(snapshot.Length);
            var rowKeys = new List<RowKey>(snapshot.Length);
            foreach (FeedLine line in snapshot)
                if (OverlayModel.Shows(f, line, s.MyName))
                {
                    views.Add(RowView.Of(line));
                    rowKeys.Add(RowKey.Of(line));
                }
            window.SetRows(views, rowKeys);
            // The SAME whisper, in the second place, in the same breath: a line that reached the feed
            // and not the top would be exactly the bug this feature is for. Reload is what a new chat
            // line calls (the feed's own Changed), so the pinned list cannot wait for the next
            // half-second refresh to notice it.
            window.SetActive(Pinned(s), s.Active);
        }

        // What belongs at the top right now: the personal whispers nobody has answered, newest first,
        // capped at five. Read off the feed's own snapshot and the answered men the state carries, so
        // the payload is decided HERE - where the view is built - and a suite can assert on it without
        // a window on his screen. The FEED is not touched: nothing is ever taken out of it because it
        // was answered, and the pinned copy is a copy.
        private List<StripItem> Pinned(OverlayState s)
        {
            return ActiveMessages.Items(feed.Snapshot(), s.Active);
        }

        // ---- the buttons (Ф3) -------------------------------------------------------------------
        //
        // What a click DOES is MainForm's: the engine's gates, the inbox, the journal. The host only
        // finds out whose row was clicked, opens the reply field when the glyph asks for one, and
        // writes the answer back onto that row.

        /// <summary>The deed: (nick, one word of OverlayChatWindow.Actions, the reply text or null)
        /// answered with the note to put on the row, in his words. Null = nobody is listening, which
        /// is what a suite with no form gets.</summary>
        /// <summary>Where the non-faults go. Unset, they fall back to the fault channel.</summary>
        public Action<string> Noted { set { note = value; } }

        public Func<string, string, string, string> Did;

        /// <summary>For QUESTION:&lt;topic&gt; the program already knows what it would have said, so
        /// the field opens with that text and Enter is the whole gesture (G6 п.2).</summary>
        public Func<FeedLine, string> Suggest;

        /// <summary>Where the reply field opens. A seam, so a suite never puts one on his screen at
        /// the cursor's real place.</summary>
        internal static Func<Point> CursorNow = delegate { return Cursor.Position; };

        private OverlayReplyBox reply;

        /// <summary>While his field is open the writer must not type over him (G4, §3 priority 1):
        /// the host holds the ONE sender's gate for exactly as long as the field is on the screen.
        /// Two seams, because the sender itself belongs to MainForm.</summary>
        public Action<string> HoldTyping;
        public Action ReleaseTyping;

        private bool typingHeld;

        private void HoldTheWriter(string why)
        {
            if (typingHeld) return;
            Action<string> ask = HoldTyping;
            if (ask == null) return;
            try { ask(why); typingHeld = true; }
            catch (Exception ex) { Say("overlay hold: " + ex.GetType().Name + ": " + ex.Message); }
        }

        private void ReleaseTheWriter()
        {
            if (!typingHeld) return;
            typingHeld = false;                 // before the call: a throw must not leave it stuck
            Action give = ReleaseTyping;
            if (give == null) return;
            try { give(); }
            catch (Exception ex) { Say("overlay release: " + ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>Is the sender's gate held by the open reply field right now?</summary>
        internal bool TypingHeld { get { return typingHeld; } }

        // ---- the chips (O6, §8) ----------------------------------------------------------------
        //
        // The gear is the window's own business - it only folds the ticks out. Every other chip is a
        // value MainForm owns and saves, so it goes straight out to it and comes back on the next
        // refresh; the host keeps no copy that could disagree.

        /// <summary>A chip was tapped: its key. MainForm sets this; null is a suite with no form.</summary>
        public Action<string> Chip;

        internal void ChipAction(string key)
        {
            if (window == null || string.IsNullOrEmpty(key)) return;
            if (key == OverlayChip.Gear) { window.ToggleChecks(); return; }
            Action<string> ask = Chip;
            if (ask != null)
            {
                try { ask(key); }
                catch (Exception ex)
                {
                    Say("overlay chip: " + ex.GetType().Name + ": " + ex.Message);
                    return;
                }
            }
            // The filter decides which lines are in the feed at all, so the rows are rebuilt too.
            Reload();
            Refresh();
        }

        /// <summary>A click on one row's glyph. The contract the form routes through.</summary>
        public void RowAction(long lineId, string action)
        {
            if (window == null || string.IsNullOrEmpty(action)) return;
            FeedLine line = LineById(lineId);
            if (line == null) { Note(lineId, "строка уже ушла из ленты"); return; }

            if (action == "skip") { Note(lineId, ""); Tell(line.Name, "skip", null); return; }
            if (action == "invite") { Note(lineId, Tell(line.Name, "invite", null)); return; }

            // [↩] and [↩+]: the field first, the deed when he presses Enter. One field at a time.
            if (reply != null) { try { reply.Close(); } catch (ObjectDisposedException) { } reply = null; }
            string prefill = Suggested(line);
            long id = lineId;
            string name = line.Name;
            string what = action;
            Point at = CursorNow();
            // The hold goes BEFORE the field exists: between the two the sender could start a line,
            // and the whole point is that his answer is not cut in half by an advert.
            HoldTheWriter("overlay reply");
            try
            {
                reply = OverlayReplyBox.Open(new Point(at.X, at.Y + Kit.LineH), name, prefill,
                    delegate(string text) { Note(id, Tell(name, what, text)); },
                    delegate { reply = null; ReleaseTheWriter(); });
            }
            catch (Exception ex)
            {
                // No field on the screen means nothing will ever close it: give the writer back.
                ReleaseTheWriter();
                Say("overlay reply: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private string Suggested(FeedLine line)
        {
            Func<FeedLine, string> ask = Suggest;
            if (ask == null) return "";
            try { return ask(line) ?? ""; }
            catch (Exception ex)
            {
                Say("overlay suggest: " + ex.GetType().Name + ": " + ex.Message);
                return "";
            }
        }

        // A deed that throws must not take the window with it: he is mid-sale.
        private string Tell(string name, string action, string text)
        {
            Func<string, string, string, string> ask = Did;
            if (ask == null) return "";
            try { return ask(name, action, text) ?? ""; }
            catch (Exception ex)
            {
                Say("overlay action: " + ex.GetType().Name + ": " + ex.Message);
                return "не вышло: " + ex.Message;
            }
        }

        private void Note(long id, string text)
        {
            if (window != null) window.SetNote(id, text);
        }

        /// <summary>The note the PROGRAM writes on a row, in the same words his own click writes
        /// there. Until this existed only a click could mark a row, so an invite the program sent
        /// itself left the row bare and two whispers looked identical while one was already handled.
        /// The caller is on the UI thread: MainForm marshals.</summary>
        public void SetNote(long id, string text)
        {
            Note(id, text);
        }

        private FeedLine LineById(long id)
        {
            if (id <= 0) return null;
            FeedLine[] snapshot = feed.Snapshot();
            foreach (FeedLine line in snapshot) if (line.Id == id) return line;
            return null;
        }

        // Asks the window manager to keep the overlay out of screen captures, then MEASURES whether
        // that actually holds for the kind of copy this program takes - and only a measurement that
        // came out yes lets grabs stop hiding the window. The probe runs before Register on purpose:
        // unregistered, no grabbing thread can be hiding the same window while it measures.
        private void Register()
        {
            OverlayShield live = Shield;
            if (live == null || window == null || !window.IsHandleCreated) return;
            IntPtr h = window.Handle;
            bool proven = false;
            // A window that is not on the screen cannot be measured, and the suites show none:
            // OverlayHost.Shower is swapped for one that only makes the handle, because somebody
            // is playing on the machine they run on. Unmeasured means hidden, as before.
            if (!window.Visible)
                Note("оверлей ещё не на экране: мерить нечего, прячу под каждый снимок");
            else if (!OverlayShield.TryExcludeFromCapture(h))
                Note("оверлей попадает в снимки, прячу под каждый: Windows не приняла исключение");
            else
            {
                // Painted before it is photographed: Register runs the instant after Show, and an
                // overlay still blank would show up in no capture at all - which the probe would
                // read as "nothing to see here" and refuse. Refresh sends WM_PAINT and waits,
                // which is also the glass path (OverlayWindow.WndProc -> Redraw).
                string why;
                try { window.Refresh(); }
                catch (Exception ex) { Say("overlay paint: " + ex.GetType().Name + ": " + ex.Message); }
                proven = Measure(h, window.Bounds, out why);
                Note(proven ? "оверлей вне снимков программы, прятать не нужно: " + why
                           : "оверлей попадает в снимки, прячу под каждый: " + why);
            }
            live.Register(h, window.Bounds);
            if (proven) live.OutOfShot(h);
        }

        // The seam the suites drive: set, it answers in place of the live measurement, so a
        // scenario can say "proven" or "not proven" where no screen can be read. null in the
        // program, and then the real probe runs.
        internal static volatile Func<IntPtr, Rectangle, bool> MeasureHook;

        private static bool Measure(IntPtr hwnd, Rectangle at, out string why)
        {
            Func<IntPtr, Rectangle, bool> hook = MeasureHook;
            if (hook != null)
            {
                why = "по сценарию";
                try { return hook(hwnd, at); }
                catch (Exception ex) { why = ex.GetType().Name + ": " + ex.Message; return false; }
            }
            CaptureProbe probe = new CaptureProbe(OverlayShield.Ops.Here(),
                OverlayShield.TryPlainCapture, OverlayShield.TryExcludeFromCapture, Copy);
            return probe.Proven(hwnd, at, out why);
        }

        // One copy of a patch of the screen, through the very call the program reads chat with.
        private static byte[] Copy(Rectangle at)
        {
            int gotW, gotH;
            string error;
            return ScreenGrab.GreyStrip(at.X, at.Y, at.Width, at.Height, out gotW, out gotH, out error);
        }

        private void Say(string text)
        {
            Action<string> l = log;
            if (l != null) l(text);
        }

        /// <summary>Something worth knowing that is NOT a fault. Say() goes to the journal's ERROR
        /// channel, which is right for a fault and wrong for the capture probe's verdict: "the
        /// overlay is not on the screen yet, nothing to measure" is the ordinary state in every
        /// suite, and routed as an error it failed four E2E scenarios that assert the journal holds
        /// no ERROR line. Falls back to Say when nobody wired a note channel.</summary>
        private void Note(string text)
        {
            Action<string> n = note;
            if (n != null) { n(text); return; }
            Say(text);
        }

        public void Dispose()
        {
            Hide();
        }
    }

    /// <summary>The two strip items nothing was counting: «сегодня» and «последнее событие» (§8 пп.
    /// 9, 10). Both are a day's worth of small facts, so they live in one value and not in five
    /// fields on the form: invites sent, groups filled and how fast, and the last join or leave the
    /// program saw. Immutable, like the ledger - every change returns a new tally - and it rolls
    /// over by itself at midnight, because «сегодня» means today and not since-the-program-started.
    /// </summary>
    internal sealed class OverlayTally
    {
        private readonly DateTime day;          // local date the counts belong to
        private readonly int groups, invites;
        private readonly double fillSum;        // seconds, summed over the groups counted
        private readonly int fillCount;
        private readonly string lastName;
        private readonly bool lastJoined, hasLast;
        private readonly DateTime lastAt;       // UTC

        public static readonly OverlayTally Empty = new OverlayTally(DateTime.MinValue, 0, 0, 0.0, 0,
                                                                     null, false, false, DateTime.MinValue);

        private OverlayTally(DateTime day, int groups, int invites, double fillSum, int fillCount,
                             string lastName, bool lastJoined, bool hasLast, DateTime lastAt)
        {
            this.day = day; this.groups = groups; this.invites = invites;
            this.fillSum = fillSum; this.fillCount = fillCount;
            this.lastName = lastName; this.lastJoined = lastJoined;
            this.hasLast = hasLast; this.lastAt = lastAt;
        }

        public int Groups { get { return groups; } }
        public int Invites { get { return invites; } }

        // A new local day starts the counts again; the last event is kept, because "who walked in"
        // does not stop being true at midnight.
        private OverlayTally OnDay(DateTime now)
        {
            DateTime today = now.ToLocalTime().Date;
            if (day == today) return this;
            return new OverlayTally(today, 0, 0, 0.0, 0, lastName, lastJoined, hasLast, lastAt);
        }

        public OverlayTally WithInvite(DateTime now)
        {
            OverlayTally t = OnDay(now);
            return new OverlayTally(t.day, t.groups, t.invites + 1, t.fillSum, t.fillCount,
                                    t.lastName, t.lastJoined, t.hasLast, t.lastAt);
        }

        /// <summary>A party filled, in that many seconds. A negative time is a fill the engine could
        /// not time: the group still counts, the average does not.</summary>
        public OverlayTally WithGroup(double seconds, DateTime now)
        {
            OverlayTally t = OnDay(now);
            bool timed = seconds >= 0.0;
            return new OverlayTally(t.day, t.groups + 1, t.invites,
                                    t.fillSum + (timed ? seconds : 0.0), t.fillCount + (timed ? 1 : 0),
                                    t.lastName, t.lastJoined, t.hasLast, t.lastAt);
        }

        /// <summary>Somebody joined or left, at that UTC moment.</summary>
        public OverlayTally WithEvent(string name, bool joined, DateTime utc)
        {
            OverlayTally t = OnDay(utc);
            return new OverlayTally(t.day, t.groups, t.invites, t.fillSum, t.fillCount,
                                    name ?? "", joined, true, utc);
        }

        /// <summary>The four strip fields these facts are for. The clock is passed in, so a suite
        /// proves "3 минуты назад" without waiting three minutes.</summary>
        public StripFacts Into(StripFacts f, DateTime utc)
        {
            OverlayTally t = OnDay(utc);
            f.TodayGroups = t.groups;
            f.TodayInvites = t.invites;
            f.HasTodayAvg = t.fillCount > 0;
            if (f.HasTodayAvg) f.TodayAvg = TimeSpan.FromSeconds(t.fillSum / t.fillCount);
            f.HasLastEvent = t.hasLast;
            if (t.hasLast)
            {
                f.LastEventName = t.lastName;
                f.LastEventJoined = t.lastJoined;
                TimeSpan ago = utc - t.lastAt;
                f.LastEventAgo = ago < TimeSpan.Zero ? TimeSpan.Zero : ago;
            }
            return f;
        }
    }

    internal sealed partial class MainForm : Form
    {
        // The owner's switch, and where he last put the window. Off on an old profile: a window that
        // appeared over his chat without being asked for would be the program taking his screen.
        private bool overlayOn;
        private Rectangle overlayBounds = OverlayChatWindow.Default();
        private OverlayHost overlay;
        private OverlayShield overlayShield;
        private ShadCheck chkOverlay;
        // How far he has dragged the player list from its anchor beside the game's party panel.
        private Point payOffset;

        // ---- the eleven strip ticks (§8, O19/O22: «ок давай все 10 галочками») ------------------
        //
        // Which of the strip's items he wants on it. This was StripChecks.Default, hard-coded in
        // ReadOverlay, so nine of the eleven items existed in the model and could not be switched on
        // anywhere in the program. The chips in the overlay's own header set it; the profile keeps
        // it as a comma list of the keys that are ON (StripChecksCsv), which is a format an older
        // profile cannot half-understand: no key, no tick.
        private StripChecks stripChecks = StripChecks.Default;

        internal StripChecks StripChecksNow { get { return stripChecks; } }

        internal void SetStripChecks(StripChecks next)
        {
            stripChecks = next ?? StripChecks.Default;
            RefreshOverlay();
        }

        /// <summary>The ticks as the profile keeps them: the keys that are ON, comma separated. An
        /// empty or missing value is the old default (пати + время), never a blank strip - a profile
        /// written before this existed must not come back with nothing on it.</summary>
        internal string StripChecksCsv
        {
            get
            {
                var on = new List<string>();
                for (int i = 0; i < OverlayModel.StripOrder.Count; i++)
                {
                    string key = OverlayModel.StripOrder[i];
                    if (stripChecks.Has(key)) on.Add(key);
                }
                return string.Join(",", on.ToArray());
            }
            set
            {
                if (string.IsNullOrEmpty(value)) { stripChecks = StripChecks.Default; return; }
                StripChecks next = StripChecks.AllOff;
                foreach (string raw in value.Split(','))
                {
                    string key = raw.Trim();
                    if (key.Length == 0) continue;
                    if (OverlayModel.StripOrder.IndexOf(key) < 0) continue;   // an unknown key is ignored
                    next = next.With(key, true);
                }
                stripChecks = next;
                RefreshOverlay();
            }
        }

        // ---- what a chip in the overlay's header does (O6, §8) ---------------------------------
        //
        // The ONE place a chip turns into a value. Each one sets exactly what the main window's own
        // box sets - SetFilter / SetStripChecks - puts the page's controls back in step (ShowFilter,
        // so the Widgets page never disagrees with the chips) and SAVES, because a tick he set over
        // the game and lost on the next launch is the same bug as a tick he could not set at all.
        private void OverlayChipTapped(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            FeedFilter f = FeedFilterNow ?? FeedFilter.AllOn();
            string strip = OverlayChip.StripOf(key);
            if (strip != null)
            {
                SetStripChecks(stripChecks.With(strip, !stripChecks.Has(strip)));
                SaveQuietly();
                return;
            }
            switch (key)
            {
                case OverlayChip.Mine: SetFilter(f.WithMine(!f.Mine)); break;
                case OverlayChip.Out: SetFilter(f.WithWhispersOut(!f.WhispersOut)); break;
                case OverlayChip.In: SetFilter(f.WithWhispersIn(!f.WhispersIn)); break;
                case OverlayChip.Others: SetFilter(f.WithOthers(!f.Others)); break;
                case OverlayChip.AllOn: SetFilter(FeedFilter.AllOn(f.OthersChannel)); break;
                case OverlayChip.AllOff: SetFilter(FeedFilter.AllOff(f.OthersChannel)); break;
                default: return;
            }
            ShowFilter();
            SaveQuietly();
        }

        internal bool OverlayOn { get { return overlayOn; } }
        internal OverlayHost Overlay { get { return overlay; } }

        internal Point PayOffset
        {
            get { return overlay != null && overlay.Open ? overlay.PayOffset : payOffset; }
        }

        // Where the overlay is right now, for CaptureSettings: an open window has moved, a closed
        // one still remembers.
        internal Rectangle OverlayBounds
        {
            get { return overlay != null && overlay.Open ? overlay.Bounds : overlayBounds; }
        }

        // The switch itself. Creating the window is the only thing that reads the log for the
        // overlay (SetFeedWanted), and closing it gives that back.
        internal void SetOverlayOn(bool on)
        {
            overlayOn = on;
            if (chkOverlay != null && chkOverlay.Checked != on) chkOverlay.Checked = on;
            if (on) OpenOverlay(); else CloseOverlay();
        }

        private void OpenOverlay()
        {
            if (overlay != null && overlay.Open) return;
            if (overlayShield == null)
            {
                overlayShield = new OverlayShield(OverlayShield.Ops.Real(),
                                                  delegate(string s) { J(Journal.App, s); });
                // Somebody else holding the seam means the window would show up in the program's own
                // grabs: say so in the journal rather than find out from a wrong party count.
                if (!overlayShield.Start())
                    J(Journal.Error, "щит не встал: снимок или клик уже кем-то перехвачен");
            }
            if (overlay == null)
            {
                // The LIVE shield, read on every register: CloseOverlay drops the instance.
                overlay = new OverlayHost(feed, delegate() { return overlayShield; }, ReadOverlay,
                                          delegate(string s) { J(Journal.Error, s); });
                overlay.Noted = delegate(string t) { J(Journal.App, t); };
                overlay.Allowed = OverlayPlaceAllowed;
                overlay.Did = OverlayDid;
                overlay.Suggest = OverlaySuggest;
                overlay.PayOffsetChanged = delegate(Point at) { payOffset = at; SaveQuietly(); };
                overlay.Chip = OverlayChipTapped;
                // While his reply field is open the ONE sender does not type: the hold is the
                // sender's own, so it is taken and given back here and nowhere else (G4).
                overlay.HoldTyping = delegate(string why)
                {
                    ChatSender s = Sender;
                    if (s == null) return;
                    bool quiet = s.HoldTyping(why);
                    J(Journal.App, "оверлей держит писателя: " + why + (quiet ? "" : " (строка в полёте)"));
                };
                overlay.ReleaseTyping = delegate
                {
                    ChatSender s = Sender;
                    if (s == null) return;
                    s.ReleaseTyping();
                    J(Journal.App, "оверлей отпустил писателя");
                };
            }
            overlay.PayOffset = payOffset;
            SetFeedWanted(true);
            overlay.Show(overlayBounds);
            // The glass and the scale the profile carries: the window is made here, so here is the
            // only place it can be told. Without this the two numbers reached it only when he turned
            // one of the spinners, and a profile with a 60 % glass opened solid.
            PushGlassAndScale();
        }

        private void CloseOverlay()
        {
            if (overlay == null) return;
            overlayBounds = overlay.Bounds;
            payOffset = overlay.PayOffset;
            overlay.Hide();
            if (overlayShield != null) { overlayShield.Stop(); overlayShield = null; }
            SetFeedWanted(false);
        }

        // The two places a window of ours would blind the program: the party rows it counts and the
        // leader-notice stack it reads. Called from the window's own drag AND from a drag of the
        // player list inside it, so the panel shape is read through PanelNow() under its lock, like
        // every other reader of it.
        private bool OverlayPlaceAllowed(Rectangle r)
        {
            var banned = new List<Rectangle>();
            int slots = inviteSlots > 0 ? inviteSlots : Settings.DefaultSlots;
            banned.Add(Placement.PartyRows(PanelNow(), slots));
            Rectangle screen = Screen.PrimaryScreen.Bounds;
            banned.Add(Placement.NoticeStack(screen.Width, screen.Height));
            return Placement.Allowed(r, banned);
        }

        // ---- what a glyph on a row does (Ф3) ----------------------------------------------------
        //
        // The one place the overlay's buttons turn into deeds. Three rules hold here and are the
        // reason this is in MainForm and not in the window:
        //   * the engine's own gates decide an invite - ignore list, Slots, dedup, the re-invite cap
        //     - through InviteEngine.InviteByHand, which is the click's own path: no synthetic "+"
        //     lands in the man's context and no Pending entry pretends he was handled (§7, Ф3);
        //   * nothing is typed here. Every line goes to PostChatLine, which is the ONE sender's
        //     inbox, so the sender thread stays the only writer and the handover's and the
        //     collector's lease is never fought (§2.5, G6 п.1 - the spam is not stopped for this);
        //   * the answer goes BEFORE the invite, the order the suite already proves.
        // The string it answers with is what the owner reads on that row.
        private string OverlayDid(string name, string action, string text)
        {
            if (string.IsNullOrEmpty(name)) return "нет ника";

            if (action == "skip")
            {
                // [x] is his own way of taking a man off the top when he does not intend to answer
                // (design, goal 3). It is one of the four things that count as answered.
                MarkAnswered(name, "[x]");
                J(Journal.App, "overlay: пропущено " + name);
                return "";
            }

            bool wantsReply = action == "reply" || action == "replyinvite";
            bool wantsInvite = action == "invite" || action == "replyinvite";
            string said = "";

            if (wantsReply)
            {
                if (string.IsNullOrEmpty(text)) return "пустой ответ";
                J(Journal.Say, name + ": " + text);
                PostChatLine("@" + name + " " + text);
                // A reply he typed himself is an answer: the man leaves the top of the overlay.
                MarkAnswered(name, "ответ руками");
                said = "ответ отправлен";
            }

            if (!wantsInvite) return said;

            var acts = new List<InviteAction>();
            InviteEngine.HandOutcome outcome;
            int sent = 0, slots = Settings.DefaultSlots;
            lock (engineLock)
            {
                if (engine == null) return said.Length > 0 ? said + "; движок не готов" : "движок не готов";
                outcome = engine.InviteByHand(name, DateTime.UtcNow, acts);
                sent = engine.InvitesSent;
                slots = engine.Config.Slots;
            }
            // Outside the lock: ApplyInviteAction journals, posts and touches the UI's own state.
            for (int i = 0; i < acts.Count; i++) ApplyInviteAction(acts[i]);
            J(Journal.Invite, "overlay [+] " + name + ": " + outcome);
            string note = InviteEngine.HandText(outcome, sent, slots);
            return said.Length > 0 ? said + "; " + note : note;
        }

        // ---- the top of the overlay: his to-do list (design 2026-12-23) -------------------------
        //
        // THE ONE SEAM. Everything that counts as answering a man goes through MarkAnswered, and
        // nothing else may decide it: the manual path (OverlayDid - his reply, his [x]) and the
        // automatic one (ApplyInviteAction, cases Invite and Say - the program's own reply and the
        // program's own invite, including the one the Telegram card asks for) both call it, so a
        // third caller added later cannot quietly forget the top of the overlay.
        //
        // It clears the MAN, not the line: two whispers from one player and one reply, and both
        // leave the top. «Отвечаешь человеку, а не строчке.» The FEED is untouched - both lines stay
        // in it, in the order they arrived, because the feed is history and he reads it as a log.
        private readonly object activeLock = new object();
        private ActiveMessages activeMessages = ActiveMessages.Empty;

        /// <summary>Who has been answered, for the overlay's own view. Under the lock: the seam is
        /// called from the watcher's thread as well as the UI's.</summary>
        internal ActiveMessages ActiveMessagesNow
        {
            get { lock (activeLock) { return activeMessages; } }
        }

        /// <summary>This man has been answered - by a reply he typed, a reply the program sent, an
        /// invite (his or automatic), or his own [x] - so every whisper of his leaves the top of the
        /// overlay. `why` is for the journal only. Thread-safe and repaint-free: the window is
        /// rebuilt from this on the rail's own half-second refresh (Shell.cs) and on the next feed
        /// change, both of which are on the UI thread where the window may be touched.</summary>
        internal void MarkAnswered(string name, string why)
        {
            if (string.IsNullOrEmpty(name)) return;
            lock (activeLock)
            {
                ActiveMessages next = activeMessages.WithAnswered(name);
                if (ReferenceEquals(next, activeMessages)) return;      // already answered
                activeMessages = next;
            }
            J(Journal.App, "снято сверху: " + name + " - " + (string.IsNullOrEmpty(why) ? "ответ" : why));
        }

        /// <summary>The note the PROGRAM writes on a feed row, marshalled onto the UI thread:
        /// ApplyInviteAction runs on the watcher's thread and the window's relayout is the UI's. With
        /// no handle yet - a form a suite built but never showed - it is written straight through,
        /// because there is no message loop to queue it on and nothing to race with.</summary>
        private void NoteOnRow(long id, string text)
        {
            if (id <= 0 || string.IsNullOrEmpty(text)) return;
            if (IsDisposed || !IsHandleCreated) { NoteOnRowNow(id, text); return; }
            try { BeginInvoke(new Action<long, string>(NoteOnRowNow), id, text); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void NoteOnRowNow(long id, string text)
        {
            if (overlay == null || !overlay.Open) return;
            overlay.SetNote(id, text);
        }

        // What the program would have answered itself: the topic's own answer, the same one the auto
        // reply and the Telegram card send (G6 п.2). Empty when the verdict is not an answerable
        // question - then the field opens blank and the words are his.
        private string OverlaySuggest(FeedLine line)
        {
            if (line == null || string.IsNullOrEmpty(line.Topic)) return "";
            lock (engineLock)
            {
                if (engine == null) return "";
                return engine.Config.Answer(line.Topic, Classifier.IsCyrillic(line.Text)) ?? "";
            }
        }

        // ---- the ledger the player list shows ---------------------------------------------------
        //
        // Until the collecting loop exists (it needs the trade window read, which waits for a live
        // run) the ledger is fed by the engine's own round: who was invited, who walked in, who left.
        // The price is therefore the ASKING price for everybody - a price a buyer haggled down is the
        // collector's business and is not known here. The round's own numbers are real today; what
        // has been PAID is not, and nothing pretends otherwise: every row sits at 0 paid until the
        // collection is built.
        public const int PayRounds = 3;            // "круг 1 из 3", the design's own round cap

        private readonly object payLock = new object();
        private Ledger payLedger;
        private RowsReading payOrder;              // the panel's own order, as last read
        // The day's own counts and the last join or leave - the strip's «сегодня» and «последнее
        // событие». Under payLock with the ledger, because the same two methods write both.
        private OverlayTally payTally = OverlayTally.Empty;
        private bool tallyFilled;                  // this round's fill has already been counted

        internal Ledger PayLedgerNow() { lock (payLock) { return payLedger; } }

        // ---- the collection's own door into the SAME store -------------------------------------
        //
        // The collection (src\MainForm.Collect.cs) used to keep a ledger field of its OWN, and the
        // only thing that ever set it was the handover's take-over. So after an ordinary round the
        // bind walked an empty notebook, answered "тетрадь пуста - некого собирать" and did nothing:
        // the feature worked only for a party handed to him, which is the rarer case. There is one
        // store now - payLedger, under payLock - and these three are how the collection reaches it.
        //
        // A COPY in a second field is exactly what is not done here. Two copies diverge the moment
        // the collector credits a payment: the overlay's player list would go on showing the old
        // amounts, and the owner watching the list empty is the whole point of a collection run.
        //
        // Each returns the ledger as it now stands, for the caller to persist, or null when there
        // was nothing to change - the caller then saves nothing, exactly as it did before.

        /// <summary>Replace the open ledger wholesale: the handover's take-over of somebody else's
        /// round, and the archiving of a ledger just whispered to a runner.</summary>
        internal Ledger PayLedgerIs(Ledger ledger)
        {
            lock (payLock)
            {
                // Another party's rows: the last reading of the panel was of the OTHER roster, so
                // seating by it would anchor a row beside a stranger's portrait - the same reason
                // PaySeen drops it. The SAME ledger archived (WithHandover) keeps its reading: same
                // rows, same order, and dropping it there would blank the list he is still reading.
                string had = payLedger == null ? null : payLedger.Id;
                string got = ledger == null ? null : ledger.Id;
                if (!string.Equals(had, got, StringComparison.OrdinalIgnoreCase)) payOrder = null;
                payLedger = ledger;
                return payLedger;
            }
        }

        /// <summary>Credit divines to one row. Null when no ledger is open.</summary>
        internal Ledger PayCredited(string name, int divines)
        {
            lock (payLock)
            {
                if (payLedger == null) return null;
                payLedger = payLedger.WithPayment(name, divines);
                return payLedger;
            }
        }

        /// <summary>The four state marks the collecting loop sets. Null when no ledger is open, or
        /// when the state is not one of those four.</summary>
        internal Ledger PayMarked(string name, PayState state)
        {
            lock (payLock)
            {
                if (payLedger == null) return null;
                switch (state)
                {
                    case PayState.Queued: payLedger = payLedger.WithQueued(name); break;
                    case PayState.RequestSent:
                        payLedger = payLedger.WithRequestSent(name, DateTime.UtcNow); break;
                    case PayState.TradeOpen: payLedger = payLedger.WithTradeOpen(name); break;
                    case PayState.NoAnswer: payLedger = payLedger.WithNoAnswer(name); break;
                    default: return null;
                }
                return payLedger;
            }
        }

        // A round of his own gets a ledger of its own: last round's debts never ride along.
        private void PayNewRound(DateTime at)
        {
            lock (payLock) { payLedger = Ledger.Begin(null, at); payOrder = null; }
        }

        // The asking price as a whole number of divines, which is the only thing a row takes.
        internal int PayPrice()
        {
            double ask = askPriceDiv > 0 ? askPriceDiv : Classifier.OwnerPriceDiv;
            int whole = (int)Math.Ceiling(ask - 0.0001);
            return whole < 1 ? 1 : whole;
        }

        private void PayInvited(string name, DateTime at)
        {
            PayInvited(name, at, 0);
        }

        // priceDiv: what this buyer was actually promised, when it is not the asking price - a
        // haggler the rule took at his own offer (design section 6). Zero means the asking price,
        // which is every other invite. The row carries the number he owes, so the overlay's list
        // and the collection ask him for THAT and not for the advertised one.
        private void PayInvited(string name, DateTime at, int priceDiv)
        {
            int price = priceDiv > 0 ? priceDiv : PayPrice();
            lock (payLock)
            {
                // An invite before a Start (the plate flow, or his own) still belongs somewhere.
                if (payLedger == null) payLedger = Ledger.Begin(null, at);
                // price, not PayPrice(): a haggler was promised less than the asking price.
                payLedger = payLedger.WithInvite(name, price, JoinWay.Engine, at);
                payTally = payTally.WithInvite(at);
            }
        }

        private void PaySeen(string name, bool joined, DateTime at)
        {
            lock (payLock)
            {
                // The strip's «последнее событие» is counted even with no ledger open: a man walking
                // in before the first invite of a round is still the last thing that happened.
                payTally = payTally.WithEvent(name, joined, at);
                if (payLedger == null) return;
                payLedger = joined ? payLedger.WithJoined(name, at) : payLedger.WithLeft(name, at);
                // The game has just said who came or went, so the last reading of the panel is out of
                // date - and the COUNT alone would not notice: one man leaves and another walks in
                // between two polls, the count is the same, and the leaver's row stays anchored
                // beside the newcomer's portrait. Dropped, the list says "порядок пати не прочитан"
                // until PollPanel has read it again, which is the one thing it may say when it does
                // not know, and PayOrderStale is what asks for that reading.
                payOrder = null;
            }
        }

        /// <summary>The panel's order is not known: never read, or dropped by a join or a leave.</summary>
        private bool PayOrderStale()
        {
            lock (payLock) { return payOrder == null; }
        }

        // The order the rows are anchored in is the GAME'S, not the order they were invited in: a
        // leave and a re-join shuffle the panel and not the log. Read off the panel when the count
        // changes and when a join or a leave has dropped the last reading - that grab covers the name
        // boxes the list sits beside, so the shield hides the window for its length. Once per join or
        // leave is a blink he will not see; every two seconds would be a window that flickers.
        private void PayReadOrder(DateTime now)
        {
            ScreenEyes live = screenEyes;
            if (live == null || live.Blind.Length > 0) return;
            // Nobody has been invited yet, so there is no list to put in order and no reason to make
            // the overlay blink for a reading nothing would use.
            Ledger led = PayLedgerNow();
            if (led == null || led.Count == 0) return;
            RowsReading got = PartyRows.Read(live, ScreenGrab.ScreenWidth, ScreenGrab.ScreenHeight,
                                             true, now);
            lock (payLock) { payOrder = got; }
            // Said once per VERDICT, never per poll: without it the journal of a round where not one
            // amount sat beside a portrait cannot say whether the list ever got a reading to seat by.
            string verdict = got.Seen + " members=" + got.Members + " named=" + got.AllNamed
                           + " dy=" + got.LockedDy + " " + got.Why;
            if (!string.Equals(verdict, payOrderSaid, StringComparison.Ordinal))
            {
                payOrderSaid = verdict;
                J(Journal.Party, "list order: " + verdict);
            }
        }

        // The last verdict journalled by PayReadOrder. Watcher thread only, like PayReadOrder itself.
        private string payOrderSaid = "";

        // What the list says, built under the same locks every other reader of this state uses.
        /// <summary>The owner could only see the party block by selling: it appears with the first
        /// invite of a round and sits beside the portraits only once the panel is calibrated. That
        /// made it impossible to place or to judge without a live round, so the Widgets page can put
        /// it into this standing example - invented buyers, his own asking price; no ledger is
        /// touched, nothing is recorded and nothing is journalled.</summary>
        private volatile bool payDemo;

        internal void SetPayDemo(bool on)
        {
            payDemo = on;
            if (overlay != null) overlay.Refresh();
        }

        internal bool PayDemoOn { get { return payDemo; } }

        private PayView DemoPay()
        {
            int price = askPriceDiv > 0 ? (int)askPriceDiv : 4;
            PayView v = new PayView();
            v.On = true;
            v.Phase = PayPhase.Recruiting;
            v.Slots = inviteSlots > 0 ? inviteSlots : Settings.DefaultSlots;
            v.Target = v.Slots;
            v.InParty = 4;
            v.Round = 1;
            v.Rounds = PayRounds;
            v.Panel = PanelNow();
            v.Rows = new PayRowView[]
            {
                new PayRowView("Demo_One", price, price, PayState.Paid),
                new PayRowView("Demo_Two", price, 0, PayState.InParty),
                new PayRowView("Demo_Three", price, price / 2, PayState.Underpaid),
                new PayRowView("Demo_Four", price, 0, PayState.InParty),
                new PayRowView("Demo_Five", price, 0, PayState.Invited)
            };
            v.Order = new string[] { "Demo_One", "Demo_Two", "Demo_Three", "Demo_Four" };
            v.OrderSlots = new int[] { 0, 1, 2, 3 };
            return v;
        }

        private PayView ReadPay(StripFacts f)
        {
            if (payDemo) return DemoPay();
            Ledger led;
            RowsReading order;
            lock (payLock) { led = payLedger; order = payOrder; }

            PayView v = new PayView();
            v.On = true;
            // The collecting loop is not built, so the phase is always the one that IS: recruiting.
            v.Phase = PayPhase.Recruiting;
            v.Slots = inviteSlots > 0 ? inviteSlots : Settings.DefaultSlots;
            v.Target = v.Slots;
            v.InParty = f.OnScreen > 0 ? f.OnScreen : 0;
            v.Round = led == null ? 1 : led.Round;
            v.Rounds = PayRounds;
            v.Panel = PanelNow();
            v.Rows = PayRowViews(led);
            if (order != null && (order.Seen == RowsSeen.Rows || order.Seen == RowsSeen.None))
            {
                // The name AND the slot it was read at. PartyRows returns the member rows only, so a
                // slot it could not call a member is missing from this list while the rows under it
                // keep their own slot numbers: seating by position would put every one of them beside
                // the portrait above its own.
                string[] names = new string[order.Rows.Length];
                int[] slots = new int[order.Rows.Length];
                for (int i = 0; i < names.Length; i++)
                {
                    names[i] = order.Rows[i].Name;
                    slots[i] = order.Rows[i].Slot;
                }
                v.Order = names;
                v.OrderSlots = slots;
                v.OrderWhy = "";
            }
            else
            {
                v.Order = null;
                v.OrderWhy = order == null ? "панель ещё не читалась" : order.Why;
            }
            return v;
        }

        /// <summary>«позвано N зашло M» off the round's own ledger (§8 п.3). Invited is every row
        /// there is - a row exists because an invite was made - and Arrived is every row the game
        /// has since SEEN: anything past Invited. A man who walked in and left again still arrived,
        /// which is why LeftArea counts too; the strip says what happened, not what is true now.
        /// Static and ledger-only, so it is provable without a form.</summary>
        internal static StripFacts LedgerFacts(StripFacts f, Ledger led)
        {
            if (led == null) return f;
            LedgerRow[] rows = led.Rows();
            int arrived = 0;
            for (int i = 0; i < rows.Length; i++)
                if (rows[i].State != PayState.Invited) arrived++;
            f.Invited = rows.Length;
            f.Arrived = arrived;
            return f;
        }

        private static PayRowView[] PayRowViews(Ledger led)
        {
            if (led == null) return new PayRowView[0];
            LedgerRow[] rows = led.Rows();
            PayRowView[] views = new PayRowView[rows.Length];
            for (int i = 0; i < rows.Length; i++)
                views[i] = new PayRowView(rows[i].Name, rows[i].Price, rows[i].Paid, rows[i].State);
            return views;
        }

        // What the strip reports, read exactly as the rail reads it (Shell.cs ReadRail): the engine
        // under its own lock, the questions under theirs, the whispers off a feed snapshot.
        private OverlayState ReadOverlay()
        {
            OverlayState s = new OverlayState();
            // His eleven ticks (the chips in the overlay's header, the profile's StripChecksCsv).
            // This used to be StripChecks.Default, hard-coded: nine of the items could not be shown.
            s.Checks = stripChecks ?? StripChecks.Default;
            // His four tick boxes (Page.Widgets.cs), not a fresh AllOn: this is the only place the
            // painter ever learns what he unticked. It used to be hardcoded here, so every box on the
            // Widgets page drew nothing at all. A copy, so the painter cannot write back onto his.
            s.Filter = feedFilter != null ? feedFilter.Copy() : FeedFilter.AllOn();
            s.MyName = characterName ?? "";
            // Who has already been answered. The host turns this plus a feed snapshot into the rows
            // pinned at the top - the one place that decides the strip's second payload.
            s.Active = ActiveMessagesNow;

            StripFacts f = new StripFacts();
            double elapsed = -1.0;
            double fill = -1.0;
            DateTime utc = DateTime.UtcNow;
            lock (engineLock)
            {
                if (engine != null)
                {
                    DateTime now = utc;
                    elapsed = engine.Elapsed(now);
                    fill = engine.FillSeconds;
                    f.Filled = engine.FillSeconds >= 0;
                    if (f.Filled) f.FilledIn = TimeSpan.FromSeconds(engine.FillSeconds);
                    f.RoundRunning = engine.ClockRunning;
                    f.Slots = engine.Config.Slots;
                    f.OnScreen = engine.ScreenFresh(now) ? engine.Seen : 0;
                    f.PartyFull = engine.PartyFull;
                    // «очередь»: the engine's own waiting list, which nothing outside it ever read.
                    f.Queue = engine.Queue.Count;
                }
            }
            // A group is counted on the EDGE: the round's fill time appears once and stays until the
            // next round, so counting it every half-second tick would make one party into hundreds.
            if (f.Filled && !tallyFilled)
            {
                lock (payLock) { payTally = payTally.WithGroup(fill, utc); }
                tallyFilled = true;
            }
            else if (!f.Filled) tallyFilled = false;

            // «позвано / зашло» off the round's own ledger, and the day's counts.
            lock (payLock)
            {
                f = LedgerFacts(f, payLedger);
                f = payTally.Into(f, utc);
            }
            if (elapsed >= 0) f.RoundElapsed = TimeSpan.FromSeconds(elapsed);
            f.Questions = questions.Expired(DateTime.MaxValue).Length;
            f.Spam = running ? SpamState.Sending
                   : (f.PartyFull ? SpamState.PartyFull
                   : (chkManual != null && chkManual.Checked ? SpamState.ByButton : SpamState.Idle));
            bool anyWhisper;
            TimeSpan lastWhisper;
            f.Whispers5m = OverlayModel.WhispersIn(feed.Snapshot(), DateTime.Now,
                                                   TimeSpan.FromMinutes(5), out anyWhisper, out lastWhisper);
            f.HasLastWhisper = anyWhisper;
            f.LastWhisperAgo = lastWhisper;
            // GatewayGate.Open means "shut out": the word list is deciding alone, which is exactly
            // what the strip calls "шлюз не отвечает".
            f.Gateway = !apiOn ? GatewayState.Off
                      : (gatewayGate.Open ? GatewayState.Down : GatewayState.Answering);
            s.Facts = f;
            s.Pay = ReadPay(f);
            return s;
        }
    }
}
