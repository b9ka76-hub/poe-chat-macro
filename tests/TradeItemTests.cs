using System;
using System.Collections.Generic;
using System.IO;

namespace PoeChatMacro
{
    // The amount. A cell of the partner's half is hovered, the clipboard is
    // borrowed, Ctrl+C is pressed, the text is read and the owner's clipboard
    // is put back - and the one number the whole feature rests on is the first
    // number of the Stack Size line, not a pixel.
    //
    // Nothing here touches a real mouse, a real clipboard or the game: the
    // reader is driven through IItemWorld by the recorder below, which counts
    // every move, every Ctrl+C and every write to the clipboard.
    //
    // The frame suites at the end measure the one thing frames CAN settle -
    // that the rectangle the reader refuses to step outside really is the
    // partner's half of the owner's own trade window, and that the same
    // measurement is absent from a frame with no trade window in it.
    //
    // Every tooltip here is invented around the owner's own Divine Orb paste.
    // No real player's name, account or chat line appears in this file.
    internal static class TradeItemTests
    {
        // His paste, with the stack size he invented for it.
        private const string DivineOne =
            "Item Class: Stackable Currency\r\n" +
            "Rarity: Currency\r\n" +
            "Divine Orb\r\n" +
            "--------\r\n" +
            "Stack Size: 1/10\r\n" +
            "--------\r\n" +
            "Randomises the numeric values of modifiers on an item\r\n" +
            "--------\r\n" +
            "Right click this item then left click an item to apply it.";

        // The same paste with four orbs in the cell: his correction, in his own
        // words - the digits simply grow.
        private static readonly string DivineFour = DivineOne.Replace("Stack Size: 1/10", "Stack Size: 4/10");

        private const string NotDivine =
            "Item Class: Stackable Currency\r\n" +
            "Rarity: Currency\r\n" +
            "Exalted Orb\r\n" +
            "--------\r\n" +
            "Stack Size: 7/20\r\n" +
            "--------\r\n" +
            "Augments a Rare item with a new random modifier";

        // A rare with a name a PLAYER could have put on it. Nothing from this
        // text may ever reach a Why, a journal line or a report.
        private const string PlayerNamed =
            "Item Class: Body Armours\r\n" +
            "Rarity: Rare\r\n" +
            "Bramble Keep\r\n" +
            "Plate Vest\r\n" +
            "--------\r\n" +
            "Armour: 123";

        public static void RunAll()
        {
            TestKit.Suite("TradeItem");

            // the text, which is where the amount lives
            HisPasteIsOneDivine();
            FourOrbsReadAsFour();
            ADivineWithNoStackLineIsOneOrb();
            ABigStackWithSeparatorsIsRead();
            SomethingElseIsReadButNotCounted();
            OnlyTheNameLineNamesTheItem();
            GarbageIsUnreadNotZero();
            AnotherLanguageIsUnreadNotZero();
            AMangledStackSizeIsUnread();
            NothingAtAllIsUnread();
            TheLabelsCanTakeASecondSpelling();

            // the hover, the gate and the clipboard
            AReadHoversTheCellAndCopiesOnce();
            AnEmptyClipboardTwiceIsUnread();
            TheClipboardIsClearedBeforeEveryCopy();
            AClipboardThatWillNotClearIsUnread();
            HisClipboardComesBackByteForByte();
            HisClipboardComesBackWhenTheReadThrows();
            HisClipboardComesBackWhenTheGateRefuses();
            AnEmptyClipboardIsLeftEmptyNotLeftWithTheItem();
            TheGateIsTakenAndGivenBackOnce();
            ARefusedGateReadsNothing();
            TheReadWaitsOnTheClipboardNotOnTheClock();
            ASlowClipboardRunsOutOfTime();
            PanicStopsTheRead();
            TheGameMustBeInFront();
            AMouseThatRefusesIsUnread();

            // where the cursor may go
            TheirFirstCellIsAimedAtItsCentre();
            TheInventoryIsNeverHovered();
            OurOwnHalfIsNeverHovered();
            ACellOfTheWrongShapeIsRefused();
            AnUnmeasuredScreenIsRefused();

            // what may be said about an item
            NoItemTextEverLeavesTheReader();
            TheLiveWorldMovesAndNeverClicks();

            // the frames
            TheConstantsAreHisTradeWindow();
            AFrameWithNoTradeWindowHasNoSuchEdges();
            TheInventoryIsFarFromTheirHalf();
        }

        // ============================================================ the world

        // Everything the reader is allowed to do, counted. Answers[i] is what
        // the game puts on the clipboard for the i-th Ctrl+C; null = nothing.
        private sealed class World : IItemWorld
        {
            public DateTime Clock = new DateTime(2026, 12, 23, 12, 0, 0);
            public bool Panic;
            public bool InFront = true;
            public int W = ItemReader.RefW, H = ItemReader.RefH;
            public bool GateOk = true;
            public string GateWhy = "";
            public string Clip;
            public string MoveError = "";
            public bool ThrowOnCopy;
            public bool ClearFails;
            public int CopyAfterPolls;
            public string[] Answers;

            public int Gates, Releases, Moves, Copies, Clears, Writes, Sleeps, Reads;
            public List<string> Points = new List<string>();
            public List<string> Said = new List<string>();

            private string pending;
            private int pollsLeft;

            public DateTime Now { get { return Clock; } }
            public void Sleep(int ms) { Sleeps++; Clock = Clock.AddMilliseconds(ms); }
            public bool PanicDown() { return Panic; }
            public bool GameInFront() { return InFront; }
            public int ScreenWidth { get { return W; } }
            public int ScreenHeight { get { return H; } }

            public InputLease EnterInput(int timeoutMs)
            {
                Gates++;
                return new InputLease(new Action(delegate { Releases++; }), GateOk, GateWhy);
            }

            public bool MoveTo(int x, int y, out string error)
            {
                Moves++;
                Points.Add(x + "," + y);
                error = MoveError;
                return MoveError.Length == 0;
            }

            public void CtrlC()
            {
                Copies++;
                if (ThrowOnCopy) throw new InvalidOperationException("SendInput was blocked");
                pending = Answers != null && Copies - 1 < Answers.Length ? Answers[Copies - 1] : null;
                pollsLeft = CopyAfterPolls;
            }

            public string ReadClipboard()
            {
                Reads++;
                if (pending != null)
                {
                    if (pollsLeft <= 0) { Clip = pending; pending = null; }
                    else pollsLeft--;
                }
                return string.IsNullOrEmpty(Clip) ? null : Clip;
            }

            public bool WriteClipboard(string text) { Writes++; Clip = text; return true; }
            public bool ClearClipboard() { Clears++; if (ClearFails) return false; Clip = null; return true; }
            public void Journal(string line) { Said.Add(line); }
        }

        // The cells, from the lattice measured on his own frame: the columns of
        // the partner's grid sit at 309, 364, 416, ... (pitch 52.6) and the rows
        // start at 201 with the same pitch.
        private static TradeCell Cell(int x0, int y0, int x1, int y1)
        {
            TradeCell c = new TradeCell();
            c.X0 = x0; c.Y0 = y0; c.X1 = x1; c.Y1 = y1;
            return c;
        }

        private static TradeCell TheirFirst() { return Cell(309, 201, 362, 254); }
        private static TradeCell TheirLast() { return Cell(889, 418, 941, 470); }
        private static TradeCell InInventory() { return Cell(1291, 680, 1344, 733); }
        private static TradeCell InOurHalf() { return Cell(309, 532, 362, 585); }

        private static World Ready(params string[] answers)
        {
            World w = new World();
            w.Answers = answers;
            return w;
        }

        // ============================================================ the text

        private static void HisPasteIsOneDivine()
        {
            ItemText t = ItemReader.Parse(DivineOne);
            TestKit.Ok(!t.Unread, "his own Divine Orb paste is read");
            TestKit.Ok(t.IsDivine, "his own paste is a Divine Orb");
            TestKit.Eq(t.Stack, 1, "his own paste is one orb");
        }

        private static void FourOrbsReadAsFour()
        {
            ItemText t = ItemReader.Parse(DivineFour);
            TestKit.Ok(t.IsDivine && !t.Unread, "four orbs: still a Divine Orb");
            TestKit.Eq(t.Stack, 4, "four orbs: the first number of Stack Size");
        }

        private static void ADivineWithNoStackLineIsOneOrb()
        {
            ItemText t = ItemReader.Parse(
                "Item Class: Stackable Currency\r\nRarity: Currency\r\nDivine Orb\r\n--------\r\nRandomises things");
            TestKit.Ok(t.IsDivine && !t.Unread, "no Stack Size line: still a Divine Orb");
            TestKit.Eq(t.Stack, 1, "no Stack Size line: one orb");
            TestKit.Ok(t.Why.Length > 0, "no Stack Size line: and it says so");
        }

        private static void ABigStackWithSeparatorsIsRead()
        {
            ItemText t = ItemReader.Parse(
                "Item Class: Stackable Currency\r\nRarity: Currency\r\nDivine Orb\r\nStack Size: 1,234/5,000");
            TestKit.Eq(t.Stack, 1234, "a grouped number is one number");
            TestKit.Ok(!t.Unread, "a grouped number is not unread");
        }

        private static void SomethingElseIsReadButNotCounted()
        {
            ItemText t = ItemReader.Parse(NotDivine);
            TestKit.Ok(!t.Unread, "another currency is READ");
            TestKit.Ok(!t.IsDivine, "another currency is not a divine");
            TestKit.Eq(t.Stack, 0, "another currency counts for nothing");
        }

        private static void OnlyTheNameLineNamesTheItem()
        {
            // The words appear, but never as the item's own name line.
            ItemText t = ItemReader.Parse(
                "Item Class: Stackable Currency\r\nRarity: Currency\r\nOrb of Alchemy\r\n" +
                "--------\r\nStack Size: 9/20\r\n--------\r\nWorth less than a Divine Orb");
            TestKit.Ok(!t.IsDivine, "a mention in the description is not the name");
            TestKit.Eq(t.Stack, 0, "a mention in the description counts for nothing");
        }

        private static void GarbageIsUnreadNotZero()
        {
            ItemText t = ItemReader.Parse("qwerty 123 \r\n ;;;; ");
            TestKit.Ok(t.Unread, "garbage is unread");
            TestKit.Ok(!t.IsDivine && t.Stack == 0, "garbage claims nothing");
            TestKit.Ok(t.Why.Length > 0, "garbage says why");
        }

        private static void AnotherLanguageIsUnreadNotZero()
        {
            // A Russian client's wording is unknown. It must come back unread
            // with a reason, never as a silent "no divines here".
            ItemText t = ItemReader.Parse(
                "\u041a\u043b\u0430\u0441\u0441 \u043f\u0440\u0435\u0434\u043c\u0435\u0442\u0430: \u0412\u0430\u043b\u044e\u0442\u0430\r\n" +
                "\u0411\u043e\u0436\u0435\u0441\u0442\u0432\u0435\u043d\u043d\u0430\u044f \u0441\u0444\u0435\u0440\u0430\r\n" +
                "\u0420\u0430\u0437\u043c\u0435\u0440 \u0441\u0442\u043e\u043f\u043a\u0438: 4/10");
            TestKit.Ok(t.Unread, "an unknown client language is unread");
            TestKit.Eq(t.Stack, 0, "an unknown client language claims no amount");
        }

        private static void AMangledStackSizeIsUnread()
        {
            string head = "Item Class: Stackable Currency\r\nRarity: Currency\r\nDivine Orb\r\n";
            ItemText a = ItemReader.Parse(head + "Stack Size: /10");
            TestKit.Ok(a.Unread, "a Stack Size with no number is unread");
            TestKit.Eq(a.Stack, 0, "a Stack Size with no number claims nothing");
            ItemText b = ItemReader.Parse(head + "Stack Size: 0/10");
            TestKit.Ok(b.Unread, "a stack of zero is unread, not zero orbs");
            ItemText c = ItemReader.Parse(head + "Stack Size: many/10");
            TestKit.Ok(c.Unread, "a Stack Size in words is unread");
        }

        private static void NothingAtAllIsUnread()
        {
            TestKit.Ok(ItemReader.Parse(null).Unread, "null text is unread");
            TestKit.Ok(ItemReader.Parse("   \r\n  ").Unread, "blank text is unread");
        }

        private static void TheLabelsCanTakeASecondSpelling()
        {
            TestKit.Ok(ItemReader.StackLabels.Length >= 1 && ItemReader.StackLabels[0] == "Stack Size:",
                "the Stack Size label is a constant list, so a second spelling can join it");
            TestKit.Ok(ItemReader.DivineNames.Length >= 1 && ItemReader.DivineNames[0] == "Divine Orb",
                "the item name is a constant list too");
            TestKit.Ok(ItemReader.ClassLabels.Length >= 1 && ItemReader.RarityLabels.Length >= 1,
                "and so are the two labels that say this text is an item at all");
        }

        // ================================================= the hover and the gate

        private static void AReadHoversTheCellAndCopiesOnce()
        {
            World w = Ready(DivineFour);
            ItemText t = new ItemReader(w).Read(TheirFirst());
            TestKit.Eq(t.Stack, 4, "the read gives the amount");
            TestKit.Eq(w.Moves, 1, "one hover");
            TestKit.Eq(w.Copies, 1, "one Ctrl+C");
            TestKit.Eq(w.Points.Count > 0 ? w.Points[0] : "", "335,227", "the hover is the cell's centre");
        }

        private static void AnEmptyClipboardTwiceIsUnread()
        {
            World w = Ready(null, null);
            ItemText t = new ItemReader(w).Read(TheirFirst());
            TestKit.Ok(t.Unread, "an empty clipboard twice is unread");
            TestKit.Ok(!t.IsDivine && t.Stack == 0, "unread never means zero divines");
            TestKit.Eq(w.Copies, 2, "and it was tried twice, not once");
        }

        private static void TheClipboardIsClearedBeforeEveryCopy()
        {
            // The danger: the previous cell's text still sitting there would be
            // credited to this cell. So the clipboard is cleared before each try.
            World w = Ready(null, null);
            w.Clip = DivineFour;                       // the cell before this one
            ItemText t = new ItemReader(w).Read(TheirFirst());
            TestKit.Ok(t.Unread, "a stale clipboard is not this cell's amount");
            TestKit.Ok(w.Clears >= 2, "the clipboard is cleared before every Ctrl+C");
        }

        private static void AClipboardThatWillNotClearIsUnread()
        {
            // Another process can own the clipboard. Reading an item we could
            // not first empty would credit this cell with the last one's text.
            World w = Ready(DivineOne);
            w.ClearFails = true;
            string his = "his own text";
            w.Clip = his;
            ItemText t = new ItemReader(w).Read(TheirFirst());
            TestKit.Ok(t.Unread, "a clipboard that will not empty is unread");
            TestKit.Eq(w.Copies, 0, "and Ctrl is never pressed over one");
            TestKit.Eq(w.Clip, his, "and his own text is still there afterwards");
        }

        private static void HisClipboardComesBackByteForByte()
        {
            World w = Ready(DivineOne);
            string his = "  his own text\r\nwith two lines  ";
            w.Clip = his;
            ItemText t = new ItemReader(w).Read(TheirFirst());
            TestKit.Ok(t.IsDivine, "the item was read");
            TestKit.Eq(w.Clip, his, "his clipboard came back byte for byte");
            TestKit.Eq(w.Writes, 1, "and it was given back exactly once");
        }

        private static void HisClipboardComesBackWhenTheReadThrows()
        {
            World w = Ready(DivineOne);
            w.ThrowOnCopy = true;
            string his = "his own text";
            w.Clip = his;
            ItemText t = new ItemReader(w).Read(TheirFirst());
            TestKit.Ok(t.Unread, "a read that throws is unread");
            TestKit.Eq(w.Clip, his, "his clipboard came back even so");
            TestKit.Eq(w.Writes, 1, "exactly once");
            TestKit.Eq(w.Releases, 1, "and the gate was given back too");
        }

        private static void HisClipboardComesBackWhenTheGateRefuses()
        {
            World w = Ready(DivineOne);
            w.GateOk = false;
            w.GateWhy = "busy";
            string his = "his own text";
            w.Clip = his;
            ItemText t = new ItemReader(w).Read(TheirFirst());
            TestKit.Ok(t.Unread, "a refused gate is unread");
            TestKit.Eq(w.Clip, his, "a refused gate never touched his clipboard");
            TestKit.Eq(w.Writes, 0, "nothing was written back, because nothing was taken");
        }

        private static void AnEmptyClipboardIsLeftEmptyNotLeftWithTheItem()
        {
            World w = Ready(DivineOne);
            w.Clip = null;                              // he had nothing of his own
            new ItemReader(w).Read(TheirFirst());
            TestKit.Eq(w.Clip, null, "the item text does not stay on his clipboard");
        }

        private static void TheGateIsTakenAndGivenBackOnce()
        {
            World w = Ready(DivineOne);
            new ItemReader(w).Read(TheirFirst());
            TestKit.Eq(w.Gates, 1, "the read takes the typing gate");
            TestKit.Eq(w.Releases, 1, "and gives it back exactly once");
        }

        private static void ARefusedGateReadsNothing()
        {
            World w = Ready(DivineOne);
            w.GateOk = false;
            w.GateWhy = "held";
            ItemText t = new ItemReader(w).Read(TheirFirst());
            TestKit.Ok(t.Unread, "a refused gate is unread");
            TestKit.Eq(w.Moves, 0, "a refused gate moves no mouse");
            TestKit.Eq(w.Copies, 0, "a refused gate presses no Ctrl");
        }

        private static void TheReadWaitsOnTheClipboardNotOnTheClock()
        {
            World w = Ready(DivineFour);
            w.CopyAfterPolls = 3;                       // the game answers late
            ItemText t = new ItemReader(w).Read(TheirFirst());
            TestKit.Eq(t.Stack, 4, "the read waits for the clipboard to fill");
            TestKit.Eq(w.Copies, 1, "and one Ctrl+C was enough");
            TestKit.Ok(w.Sleeps >= 1 && w.Sleeps <= 5, "it waited on the condition, a tick at a time");
        }

        private static void ASlowClipboardRunsOutOfTime()
        {
            World w = Ready(DivineFour, DivineFour);
            w.CopyAfterPolls = 100000;                  // it never arrives
            ItemText t = new ItemReader(w).Read(TheirFirst());
            TestKit.Ok(t.Unread, "a clipboard that never fills is unread");
            TestKit.Ok(w.Clock <= new DateTime(2026, 12, 23, 12, 0, 0).AddMilliseconds(
                           2 * ItemReader.ClipboardWaitMs + 4 * ItemReader.PollMs),
                "and it gave up inside the deadline, twice over");
        }

        private static void PanicStopsTheRead()
        {
            World w = Ready(DivineOne);
            w.Panic = true;
            ItemText t = new ItemReader(w).Read(TheirFirst());
            TestKit.Ok(t.Unread, "the panic key stops a read");
            TestKit.Eq(w.Moves, 0, "the panic key moves no mouse");
        }

        private static void TheGameMustBeInFront()
        {
            World w = Ready(DivineOne);
            w.InFront = false;
            ItemText t = new ItemReader(w).Read(TheirFirst());
            TestKit.Ok(t.Unread, "no game in front, no read");
            TestKit.Eq(w.Moves, 0, "no game in front, no mouse");
        }

        private static void AMouseThatRefusesIsUnread()
        {
            World w = Ready(DivineOne);
            w.MoveError = "point off the screen";
            ItemText t = new ItemReader(w).Read(TheirFirst());
            TestKit.Ok(t.Unread, "a mouse that refuses is unread");
            TestKit.Eq(w.Copies, 0, "and Ctrl is never pressed where the cursor did not go");
        }

        // ============================================== where the cursor may go

        private static void TheirFirstCellIsAimedAtItsCentre()
        {
            int cx, cy; string why;
            TestKit.Ok(ItemReader.OnTheirHalf(TheirFirst(), 1920, 1080, out cx, out cy, out why),
                "the first cell of their grid is theirs");
            TestKit.Eq(cx + "," + cy, "335,227", "and the aim is its centre");
            TestKit.Ok(ItemReader.OnTheirHalf(TheirLast(), 1920, 1080, out cx, out cy, out why),
                "so is the last cell of the bottom row");
        }

        private static void TheInventoryIsNeverHovered()
        {
            int cx, cy; string why;
            TestKit.Ok(!ItemReader.OnTheirHalf(InInventory(), 1920, 1080, out cx, out cy, out why),
                "a cell in his own inventory is refused");
            World w = Ready(DivineOne);
            ItemText t = new ItemReader(w).Read(InInventory());
            TestKit.Ok(t.Unread, "and reading it is unread");
            TestKit.Eq(w.Moves, 0, "the cursor never goes near his inventory");
            TestKit.Eq(w.Copies, 0, "and Ctrl is never pressed there");
        }

        private static void OurOwnHalfIsNeverHovered()
        {
            int cx, cy; string why;
            TestKit.Ok(!ItemReader.OnTheirHalf(InOurHalf(), 1920, 1080, out cx, out cy, out why),
                "a cell of OUR offer is not theirs");
        }

        private static void ACellOfTheWrongShapeIsRefused()
        {
            int cx, cy; string why;
            TestKit.Ok(!ItemReader.OnTheirHalf(Cell(335, 227, 335, 227), 1920, 1080, out cx, out cy, out why),
                "a cell with no size is refused");
            TestKit.Ok(!ItemReader.OnTheirHalf(Cell(309, 201, 1900, 1000), 1920, 1080, out cx, out cy, out why),
                "a cell the size of the screen is refused");
            TestKit.Ok(!ItemReader.OnTheirHalf(null, 1920, 1080, out cx, out cy, out why),
                "no cell at all is refused");
        }

        private static void AnUnmeasuredScreenIsRefused()
        {
            int cx, cy; string why;
            TestKit.Ok(!ItemReader.OnTheirHalf(TheirFirst(), 2560, 1440, out cx, out cy, out why),
                "a resolution the frames never showed is refused");
            TestKit.Ok(why.Length > 0, "and it says which resolution it was measured at");
            World w = Ready(DivineOne);
            w.W = 2560; w.H = 1440;
            ItemText t = new ItemReader(w).Read(TheirFirst());
            TestKit.Ok(t.Unread, "an unmeasured screen reads unread, never an amount");
            TestKit.Eq(w.Moves, 0, "and moves nothing");
        }

        // ======================================= what may be said about an item

        private static void NoItemTextEverLeavesTheReader()
        {
            string[] leaks = { "Bramble", "Keep", "Plate Vest", "Armour", "Randomises", "Right click" };
            World w = Ready(PlayerNamed);
            ItemText t = new ItemReader(w).Read(TheirFirst());
            string all = t.Why;
            for (int i = 0; i < w.Said.Count; i++) all += " | " + w.Said[i];
            bool clean = true;
            for (int i = 0; i < leaks.Length; i++)
                if (all.IndexOf(leaks[i], StringComparison.OrdinalIgnoreCase) >= 0) clean = false;
            TestKit.Check(clean, "no word of the item's own text reaches a reason or the journal",
                clean ? "" : "something of the item's text leaked");
            TestKit.Ok(!t.IsDivine, "and a player-named rare is not a divine");
        }

        private static void TheLiveWorldMovesAndNeverClicks()
        {
            string src = Source();
            if (src == null) { TestKit.Skip("the live world's own source", "src\\TradeItem.cs not beside the tests"); return; }
            TestKit.Ok(src.IndexOf("PoeMouse.MoveTo", StringComparison.Ordinal) >= 0,
                "the live world moves the cursor through PoeMouse");
            TestKit.Ok(src.IndexOf("PoeMouse.ClickAt", StringComparison.Ordinal) < 0,
                "and never clicks: reading an item is a hover, nothing else");
            TestKit.Ok(src.IndexOf("sender.EnterInput", StringComparison.Ordinal) >= 0,
                "and takes the typing gate that already exists, not a second one");
        }

        private static string Source([System.Runtime.CompilerServices.CallerFilePath] string here = "")
        {
            string p = Path.Combine(Path.GetDirectoryName(here), ".." + Path.DirectorySeparatorChar + "src"
                + Path.DirectorySeparatorChar + "TradeItem.cs");
            return File.Exists(p) ? File.ReadAllText(p) : null;
        }

        // ============================================================ the frames

        private const string OfferFrame = "trade-window-their-offer-1920x1080.png";
        private const string HoverFrame = "trade-window-hover-divine-tooltip-1920x1080.png";
        private const string PlateFrame = "trade-request-plate-and-cancelled-1920x1080.png";

        private static byte[] Frame(string file, out int w, out int h, out string why)
        {
            w = 0; h = 0; why = "";
            string dir = GameEyesTests.FramesDir();
            if (dir.Length == 0) { why = "POE_FRAMES is not set"; return null; }
            byte[] g = FrameEyes.LoadGrey(Path.Combine(dir, file), out w, out h);
            if (g == null) { why = "no frame " + file + " in POE_FRAMES"; return null; }
            if (w != ItemReader.RefW || h != ItemReader.RefH) { why = "frame is " + w + "x" + h; return null; }
            return g;
        }

        // A border is a CONTINUOUS line and the decoration inside a cell is not,
        // so every reading here is an average across the width (or the height)
        // of the grid, and then the brightest such average in a narrow band.
        // Single pixels cannot carry it: measured, a per-pixel maximum reads 28
        // where the averaged line reads 53, because one lit speck of cell
        // decoration is as bright as the border itself.
        private static int BrightestRow(byte[] g, int w, int x0, int x1, int y0, int y1)
        {
            int best = 0;
            for (int y = y0; y <= y1; y++)
            {
                long sum = 0;
                for (int x = x0; x <= x1; x++) sum += g[y * w + x];
                int avg = (int)(sum / (x1 - x0 + 1));
                if (avg > best) best = avg;
            }
            return best;
        }

        private static int BrightestCol(byte[] g, int w, int x0, int x1, int y0, int y1)
        {
            int best = 0;
            for (int x = x0; x <= x1; x++)
            {
                long sum = 0;
                for (int y = y0; y <= y1; y++) sum += g[y * w + x];
                int avg = (int)(sum / (y1 - y0 + 1));
                if (avg > best) best = avg;
            }
            return best;
        }

        // How hard the partner grid's right border stands out from the empty
        // cells just inside it, and the same for its bottom border and for the
        // top of OUR grid. Measured on his two trade frames: 70, 53 and 60.
        // On the frame with no trade window: 4, 1 and -1.
        private static void Edges(byte[] g, int w, out int right, out int bottom, out int ourTop)
        {
            right = BrightestCol(g, w, ItemReader.TheirX1 - 1, ItemReader.TheirX1 + 2, 220, 459)
                  - BrightestCol(g, w, ItemReader.TheirX1 - 17, ItemReader.TheirX1 - 8, 220, 459);
            bottom = BrightestRow(g, w, 400, 899, ItemReader.TheirY1 - 1, ItemReader.TheirY1 + 2)
                   - BrightestRow(g, w, 400, 899, ItemReader.TheirY1 - 16, ItemReader.TheirY1 - 7);
            ourTop = BrightestRow(g, w, 400, 899, ItemReader.OurGridTop - 2, ItemReader.OurGridTop + 2)
                   - BrightestRow(g, w, 400, 899, ItemReader.OurGridTop + 4, ItemReader.OurGridTop + 12);
        }

        private const int EdgeFound = 30;

        private static void TheConstantsAreHisTradeWindow()
        {
            string[] files = { OfferFrame, HoverFrame };
            for (int i = 0; i < files.Length; i++)
            {
                int w, h; string why;
                byte[] g = Frame(files[i], out w, out h, out why);
                if (g == null) { TestKit.Skip("the grid constants on " + files[i], why); continue; }
                int right, bottom, ourTop;
                Edges(g, w, out right, out bottom, out ourTop);
                TestKit.Check(right >= EdgeFound,
                    files[i] + ": their grid's right border is at the constant x " + ItemReader.TheirX1,
                    "border minus the cells inside it = " + right + ", want >= " + EdgeFound);
                TestKit.Check(bottom >= EdgeFound,
                    files[i] + ": their grid's bottom border is at the constant y " + ItemReader.TheirY1,
                    "border minus the cells above it = " + bottom + ", want >= " + EdgeFound);
                TestKit.Check(ourTop >= EdgeFound,
                    files[i] + ": OUR grid starts at the constant y " + ItemReader.OurGridTop,
                    "border minus the cells below it = " + ourTop + ", want >= " + EdgeFound);
                TestKit.Check(ItemReader.TheirY1 + ItemReader.Slack < ItemReader.OurGridTop,
                    files[i] + ": the slack around their half stops short of our own",
                    "gap = " + (ItemReader.OurGridTop - ItemReader.TheirY1 - ItemReader.Slack) + " px");
            }
        }

        private static void AFrameWithNoTradeWindowHasNoSuchEdges()
        {
            int w, h; string why;
            byte[] g = Frame(PlateFrame, out w, out h, out why);
            if (g == null) { TestKit.Skip("the negative class", why); return; }
            int right, bottom, ourTop;
            Edges(g, w, out right, out bottom, out ourTop);
            TestKit.Check(right < EdgeFound && bottom < EdgeFound && ourTop < EdgeFound,
                PlateFrame + ": a frame with no trade window carries none of the three edges",
                "right " + right + ", bottom " + bottom + ", our top " + ourTop + ", all want < " + EdgeFound);
        }

        private static void TheInventoryIsFarFromTheirHalf()
        {
            int w, h; string why;
            byte[] g = Frame(OfferFrame, out w, out h, out why);
            if (g == null) { TestKit.Skip("the gap to his inventory", why); return; }
            int first = -1;
            for (int x = 1200; x < 1400 && first < 0; x++) if (g[700 * w + x] > 60) first = x;
            TestKit.Check(first >= ItemReader.InventoryLeft - 4 && first <= ItemReader.InventoryLeft + 4,
                OfferFrame + ": his inventory starts where the constant says",
                "first lit pixel of row 700 at x=" + first + ", constant " + ItemReader.InventoryLeft);
            int gap = (first < 0 ? ItemReader.InventoryLeft : first) - (ItemReader.TheirX1 + ItemReader.Slack);
            TestKit.Check(gap >= 300,
                OfferFrame + ": the furthest point the reader may hover is far from his inventory",
                "gap = " + gap + " px, want >= 300");
        }
    }
}
