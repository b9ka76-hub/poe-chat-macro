// TradeItem.cs - how much was offered.
//
// The whole payment feature rests on ONE number, and the owner settled where it
// lives: it is TEXT, not pixels. Ctrl+C on a hovered item gives its tooltip, and
// the first number of the "Stack Size: N/M" line is how many orbs are in that
// cell - «просто цифры будут увеличиваться бро если будет больше валюты».
//
// So this file does four things for one cell of the PARTNER's half: it checks
// the point is really over their grid, takes the SAME typing gate the chat
// sender uses, hovers the cell and presses Ctrl+C, and reads the text back -
// then puts the owner's own clipboard back exactly once, including when the
// read throws.
//
// Three rules it never breaks:
//   * the cursor never leaves the partner's half, and Ctrl is pressed only
//     while it rests there (his inventory is open on the right of the same
//     screen, and a Ctrl+click there moves HIS items);
//   * silence is never an amount. An unreadable cell, an unknown client
//     language and a mangled Stack Size all come back Unread, never 0 - the
//     loop treats Unread as "do not press ACCEPT";
//   * the item's own text is never logged, never put in a reason and never
//     reported: a player can write a name on an item.
//
// Geometry measured on the owner's own 1920x1080 frames (git-ignored,
// poe-craft\ocr-handoff\frames): trade-window-their-offer and
// trade-window-hover-divine-tooltip agree to the pixel, and
// trade-request-plate-and-cancelled is the negative class that carries none of
// it. The numbers and their margins are pinned in tests\TradeItemTests.cs.

using System;
using System.Text;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // ===================== SEAM STAND-IN, DELETE ON MERGE =====================
    // TradeCell belongs to src\TradeSight.cs, which the EYES half of this work
    // writes. This copy - spelled exactly as the agreed seam spells it - only
    // exists so this file compiles and is tested before that file lands. The
    // moment src\TradeSight.cs is added, DELETE the three lines below; nothing
    // else in this file has to change.
    internal sealed class TradeCell { public int X0, Y0, X1, Y1; }
    // =================== end of the stand-in to be deleted ====================

    /// <summary>What one cell's text said. Unread = nothing is known about this
    /// cell, which is never the same thing as "no divines in it".</summary>
    internal sealed class ItemText
    {
        public bool Unread;
        public bool IsDivine;
        public int Stack;
        public string Why;
    }

    internal interface IItemReader { ItemText Read(TradeCell cell); }

    /// <summary>Everything the reader may do outside itself. The form implements
    /// it over the one chat sender, the real mouse and the real clipboard
    /// (<see cref="LiveItemWorld"/>); a suite hands it a recorder instead, so no
    /// test ever sends real input or touches the owner's clipboard.</summary>
    internal interface IItemWorld
    {
        DateTime Now { get; }
        void Sleep(int ms);
        bool PanicDown();
        bool GameInFront();
        int ScreenWidth { get; }
        int ScreenHeight { get; }

        /// <summary>The ONE input gate, ChatSender.EnterInput. Monitor is
        /// reentrant, so a caller that already holds the lease on this thread
        /// nests inside it and the reader still gives back what it took.</summary>
        InputLease EnterInput(int timeoutMs);

        bool MoveTo(int x, int y, out string error);
        void CtrlC();

        /// <summary>The clipboard's text, or null when there is none to read.</summary>
        string ReadClipboard();
        bool WriteClipboard(string text);
        bool ClearClipboard();

        void Journal(string line);
    }

    internal sealed class ItemReader : IItemReader
    {
        // ---- the frames -------------------------------------------------
        public const int RefW = 1920, RefH = 1080;

        // The partner's offer grid, inner borders, measured on both trade
        // frames: the right border column is 947 and the empty cells 7-12 px
        // inside it are 50+ grey levels darker; the bottom border is 471-472
        // over the same kind of gap. Our own offer grid starts at 532.
        public const int TheirX0 = 309, TheirY0 = 201, TheirX1 = 947, TheirY1 = 471;
        public const int OurGridTop = 532;

        // The leftmost lit pixel of the owner's own inventory on row 700 of the
        // their-offer frame. Nothing is computed from it: it is the number that
        // says how much room the guard below leaves, and the tests check it.
        public const int InventoryLeft = 1291;

        // The grid's own pitch, 52.6 px measured off the column lattice.
        public const int CellPitch = 53;

        // How far outside the measured rectangle a cell's centre may still sit.
        // A third of a cell: enough for another reading of the same borders,
        // and 45 px short of OUR grid and 328 px short of the inventory.
        public const int Slack = 16;

        // A cell is one square or an item spanning a few of them; nothing in
        // this grid is 6 rows tall or a pixel wide.
        public const int MinCell = 8, MaxCell = 6 * CellPitch;

        // ---- the waits ---------------------------------------------------
        public const int InputWaitMs = 10000;     // for the typing gate
        public const int ClipboardWaitMs = 700;   // for the game to answer Ctrl+C
        public const int PollMs = 25;             // one look at the clipboard
        public const int Tries = 2;               // "empty twice" is unread

        // Scancode (set 1) for C, the neighbour of PoeInput.SC_V = 0x2F.
        public const ushort ScanC = 0x2E;

        // ---- the text ----------------------------------------------------
        //
        // Every test the parser makes is a LIST, so a second spelling can join
        // it the day the owner sends a frame from a Russian client. Until one
        // does, a tooltip that matches none of them is Unread with a reason -
        // never a silent zero.
        public static readonly string[] ClassLabels = { "Item Class:" };
        public static readonly string[] RarityLabels = { "Rarity:" };
        public static readonly string[] StackLabels = { "Stack Size:" };
        public static readonly string[] DivineNames = { "Divine Orb" };

        private readonly IItemWorld world;

        public ItemReader(IItemWorld world) { this.world = world; }

        // ================================================= where the cursor may go

        /// <summary>true = the cell really is a cell of the PARTNER's half and
        /// cx,cy is its centre. Everything else - our own half, his inventory, a
        /// cell of an impossible shape, a screen the frames never showed - is
        /// false with a reason.</summary>
        public static bool OnTheirHalf(TradeCell cell, int screenW, int screenH,
                                       out int cx, out int cy, out string why)
        {
            cx = 0; cy = 0; why = "";
            if (cell == null) { why = "ячейки нет"; return false; }

            if (screenW != RefW || screenH != RefH)
            {
                why = "экран " + screenW + "x" + screenH + ", а чужая половина измерена только на "
                    + RefW + "x" + RefH;
                return false;
            }

            int x0 = Math.Min(cell.X0, cell.X1), x1 = Math.Max(cell.X0, cell.X1);
            int y0 = Math.Min(cell.Y0, cell.Y1), y1 = Math.Max(cell.Y0, cell.Y1);
            int w = x1 - x0, h = y1 - y0;
            if (w < MinCell || h < MinCell || w > MaxCell || h > MaxCell)
            {
                why = "ячейка размером " + w + "x" + h + " - такой в сетке нет";
                return false;
            }

            int px = x0 + w / 2, py = y0 + h / 2;
            if (px < TheirX0 - Slack || px > TheirX1 + Slack || py < TheirY0 - Slack || py > TheirY1 + Slack)
            {
                why = "точка " + px + "," + py + " вне чужой половины";
                return false;
            }

            cx = px; cy = py;
            return true;
        }

        // ============================================================== the text

        /// <summary>The tooltip, as the clipboard gave it. Pure: no screen, no
        /// input, no clock. The reason it returns never carries a word of the
        /// text it was given.</summary>
        public static ItemText Parse(string text)
        {
            ItemText it = new ItemText();
            it.Why = "";
            if (text == null || text.Trim().Length == 0)
            {
                it.Unread = true;
                it.Why = "буфер пуст";
                return it;
            }

            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            bool known = false, divine = false;
            string stackLine = null;
            for (int i = 0; i < lines.Length; i++)
            {
                string ln = lines[i].Trim();
                if (ln.Length == 0) continue;
                if (StartsWithAny(ln, ClassLabels) || StartsWithAny(ln, RarityLabels)) known = true;
                if (EqualsAny(ln, DivineNames)) divine = true;
                if (stackLine == null && StartsWithAny(ln, StackLabels)) stackLine = ln;
            }

            if (!known)
            {
                // Garbage, half a tooltip, or a client whose wording nobody has
                // measured yet. All three are "I do not know", not "no divines".
                it.Unread = true;
                it.Why = "незнакомый текст: ни одной известной строки предмета (другой язык клиента?)";
                return it;
            }

            if (!divine)
            {
                // Non-goal 1 of the design: anything that is not a Divine Orb is
                // accepted with the trade and counts for nothing.
                it.Why = "не дивайн";
                return it;
            }

            if (stackLine == null)
            {
                // A single orb has no stack line at all.
                it.IsDivine = true;
                it.Stack = 1;
                it.Why = "без строки Stack Size - одна штука";
                return it;
            }

            int n;
            if (!FirstNumber(stackLine, out n) || n < 1)
            {
                it.Unread = true;
                it.Why = "строка Stack Size не разобрана";
                return it;
            }

            it.IsDivine = true;
            it.Stack = n;
            return it;
        }

        private static bool StartsWithAny(string line, string[] labels)
        {
            for (int i = 0; i < labels.Length; i++)
                if (line.StartsWith(labels[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool EqualsAny(string line, string[] names)
        {
            for (int i = 0; i < names.Length; i++)
                if (string.Equals(line, names[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // The first number after the label: "Stack Size: 4/10" -> 4, and a
        // grouped "1,234/5,000" -> 1234. Anything else is a refusal, which the
        // caller turns into Unread.
        private static bool FirstNumber(string line, out int n)
        {
            n = 0;
            int i = 0;
            for (int k = 0; k < StackLabels.Length; k++)
            {
                if (line.StartsWith(StackLabels[k], StringComparison.OrdinalIgnoreCase))
                { i = StackLabels[k].Length; break; }
            }
            while (i < line.Length && (line[i] == ' ' || line[i] == '\t' || line[i] == '\u00a0')) i++;

            StringBuilder digits = new StringBuilder();
            while (i < line.Length)
            {
                char c = line[i];
                if (c >= '0' && c <= '9') { digits.Append(c); i++; continue; }
                bool sep = c == ',' || c == ' ' || c == '\u00a0' || c == '\'';
                if (digits.Length > 0 && sep && i + 1 < line.Length
                    && line[i + 1] >= '0' && line[i + 1] <= '9') { i++; continue; }
                break;
            }

            if (digits.Length == 0 || digits.Length > 9) return false;
            return int.TryParse(digits.ToString(), out n);
        }

        // ============================================================== the read

        public ItemText Read(TradeCell cell)
        {
            int cx, cy, screenW, screenH;
            string why;

            try { screenW = world.ScreenWidth; screenH = world.ScreenHeight; }
            catch (Exception) { return Refuse("экран не прочитан"); }

            if (!OnTheirHalf(cell, screenW, screenH, out cx, out cy, out why)) return Refuse(why);

            // Nothing may escape from here: this runs on the collecting thread,
            // and a throw that got out would take the whole round with it.
            try { return Gated(cx, cy); }
            catch (Exception ex) { return Refuse("сбой чтения: " + ex.GetType().Name); }
        }

        private ItemText Gated(int cx, int cy)
        {
            if (world.PanicDown()) return Refuse("паника");
            if (!world.GameInFront()) return Refuse("игра не впереди");

            using (InputLease lease = world.EnterInput(InputWaitMs))
            {
                if (!lease.Ok) return Refuse("ввод занят: " + (lease.Why ?? ""));
                if (world.PanicDown()) return Refuse("паника");
                if (!world.GameInFront()) return Refuse("игра не впереди");

                // The owner's clipboard, borrowed for this one read. Taken here
                // and given back in the finally below - once, on every path out,
                // including a throw.
                string his = null;
                try { his = world.ReadClipboard(); }
                catch (Exception) { his = null; }

                try { return Said(Copy(cx, cy)); }
                catch (Exception ex) { return Said(Refuse("сбой чтения: " + ex.GetType().Name)); }
                finally { GiveBack(his); }
            }
        }

        // Clear, hover, Ctrl+C, wait for the text. Twice before giving up: an
        // empty clipboard twice in a row is Unread, which is NOT "no divines".
        private ItemText Copy(int cx, int cy)
        {
            for (int attempt = 1; attempt <= Tries; attempt++)
            {
                // Without this a previous cell's text would be credited to this one.
                if (!world.ClearClipboard()) return Refuse("буфер не очистить");

                string error;
                if (!world.MoveTo(cx, cy, out error)) return Refuse("курсор не встал: " + error);

                // Only now, with the cursor resting on the partner's grid.
                world.CtrlC();

                string got = WaitForText();
                if (got != null) return Parse(got);
                if (world.PanicDown()) return Refuse("паника");
            }
            return Refuse("буфер пуст дважды");
        }

        // Waits on the CONDITION - the clipboard holding something - not on a
        // fixed sleep, and gives up at the deadline.
        private string WaitForText()
        {
            DateTime end = world.Now.AddMilliseconds(ClipboardWaitMs);
            while (true)
            {
                string s;
                try { s = world.ReadClipboard(); }
                catch (Exception) { s = null; }
                if (s != null && s.Trim().Length > 0) return s;
                if (world.PanicDown()) return null;
                if (world.Now >= end) return null;
                world.Sleep(PollMs);
            }
        }

        // His clipboard, back exactly once. He had text -> that text, verified
        // by the writer. He had nothing readable -> empty, because the item's
        // text must not be left sitting there.
        private void GiveBack(string his)
        {
            try
            {
                if (his == null) world.ClearClipboard();
                else world.WriteClipboard(his);
            }
            catch (Exception) { /* best effort: a failed give-back must not cost the read */ }
        }

        // The one place anything is said about a cell. The item's own text never
        // reaches it - only what was decided about it.
        private ItemText Said(ItemText t)
        {
            try
            {
                if (t.Unread) world.Journal("trade cell unread: " + t.Why);
                else if (t.IsDivine) world.Journal("trade cell read: divine, stack " + t.Stack);
                else world.Journal("trade cell read: another item, not counted");
            }
            catch (Exception) { }
            return t;
        }

        private static ItemText Refuse(string why)
        {
            ItemText t = new ItemText();
            t.Unread = true;
            t.Why = why ?? "";
            return t;
        }
    }

    /// <summary>The real world for <see cref="ItemReader"/>: the one chat
    /// sender's gate, the real cursor and the real clipboard. Clipboard calls
    /// need an STA thread - the sender's own thread is one.</summary>
    internal sealed class LiveItemWorld : IItemWorld
    {
        private readonly ChatSender sender;
        private readonly Func<bool> inFront;
        private readonly Action<string> journal;

        public LiveItemWorld(ChatSender sender, Func<bool> inFront, Action<string> journal)
        {
            this.sender = sender;
            this.inFront = inFront;
            this.journal = journal;
        }

        public DateTime Now { get { return DateTime.Now; } }
        public void Sleep(int ms) { System.Threading.Thread.Sleep(ms); }
        public bool PanicDown() { return PoeInput.PanicKeyDown(); }
        public bool GameInFront() { return inFront == null || inFront(); }
        public int ScreenWidth { get { return ScreenGrab.ScreenWidth; } }
        public int ScreenHeight { get { return ScreenGrab.ScreenHeight; } }

        public InputLease EnterInput(int timeoutMs)
        {
            return sender == null
                ? new InputLease((Action)null, false, "нет печати")
                : sender.EnterInput(timeoutMs);
        }

        // Moving only. Reading an item is a hover - this world never presses a
        // mouse button, which is why it calls the move and nothing else.
        public bool MoveTo(int x, int y, out string error) { return PoeMouse.MoveTo(x, y, out error); }

        public void CtrlC() { PoeInput.CtrlTap(ItemReader.ScanC); }

        public string ReadClipboard()
        {
            try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
            catch (Exception) { return null; }
        }

        // The same verified write the typing path uses: set it, read it back.
        public bool WriteClipboard(string text) { return MainForm.TrySetClipboard(text); }

        public bool ClearClipboard()
        {
            try { Clipboard.Clear(); return true; }
            catch (Exception) { return false; }
        }

        public void Journal(string line) { if (journal != null) journal(line); }
    }
}
