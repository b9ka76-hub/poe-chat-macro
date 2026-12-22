// The two bands that sit outside the pages and look the same on every tab:
//   RailView      - the rail under the title row: Start/Stop, the state word, the party, the channel sweep.
//   StatusBarView - the one-line status bar at the bottom of the window.
// Contract: docs/REDESIGN.md sections 5.2 and 6. Reference pixels: tools/mock/Mock.cs, Rail() and StatusBar().
//
// FOUNDATION STUB: the types and members below are frozen for the sprint; the bands agent paints them.
// These controls only PAINT a model. They never read MainForm fields: the shell fills the model.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace PoeChatMacro
{
    /// <summary>What the sender is doing, as far as the rail needs to know. The shell decides it.</summary>
    internal enum RailRun
    {
        Idle,            // "Ожидание", Ink
        Manual,          // "По кнопке", Ink: idle with Manual mode on
        Running,         // "Работает", Live: the loop is really sending
        WaitingForGame,  // "Ждёт окно игры", Ink: running but blocked at the focus gate
        PartyFull,       // "Пати полная", Live
        Fault            // Model.FaultText in Fault: a hotkey could not be registered, a send failed
    }

    /// <summary>Everything the rail paints. A value type: the shell builds a fresh one and assigns it;
    /// the view repaints only when it differs from the last one.</summary>
    internal struct RailModel
    {
        public RailRun Run;
        public string Word;            // the state word, already in Russian; the view does not choose words
        public string FaultText;       // shown instead of Word when Run == Fault
        public int Questions;          // questions open on the phone right now; 0 hides "вопросы N"
        public int ChStart;            // Start at channel
        public int ChMax;              // Max trade channel
        public int ChNow;              // the channel pointer (tradeNum)
        public double NextSend;        // 0..1 towards the next send, or < 0 when unknown
        public int InParty;            // < 0 = not known: the party block is hidden
        public int Slots;
        public bool PartyFull;
        public string ClockWord;       // "идёт" / "остановлен" / "пати за"; null hides the clock
        public string ClockDigits;     // "4:12"
        public string StartKey;        // the real hotkey names, e.g. "F8"; "" = unbound
        public string StopKey;

        public static bool Same(RailModel a, RailModel b)
        {
            return a.Run == b.Run && a.Word == b.Word && a.FaultText == b.FaultText && a.Questions == b.Questions
                && a.ChStart == b.ChStart && a.ChMax == b.ChMax && a.ChNow == b.ChNow
                && Math.Abs(a.NextSend - b.NextSend) < 0.01
                && a.InParty == b.InParty && a.Slots == b.Slots && a.PartyFull == b.PartyFull
                && a.ClockWord == b.ClockWord && a.ClockDigits == b.ClockDigits
                && a.StartKey == b.StartKey && a.StopKey == b.StopKey;
        }

        /// <summary>True while the sender is really running: the only time any Live pixel may exist.</summary>
        public bool IsLive { get { return Run == RailRun.Running || Run == RailRun.PartyFull; } }
    }

    /// <summary>The rail. Start and Stop are real ShadButtons (btnStart, btnStop) that the shell adds as CHILDREN of
    /// this control at StartRect / StopRect; the rail paints everything else around them.</summary>
    internal sealed class RailView : Control
    {
        public static readonly Rectangle StartRect = new Rectangle(16, 6, 92, 28);
        public static readonly Rectangle StopRect = new Rectangle(114, 6, 84, 28);
        public const int WordX = 214;                 // the state word starts here (row A)
        public const int RowATop = 6, RowBTop = 40, RowBHeight = 14;

        private RailModel model;

        public RailView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.ResizeRedraw, true);
            Size = new Size(Kit.ClientW, Kit.RailH);
        }

        public RailModel Model
        {
            get { return model; }
            set
            {
                if (RailModel.Same(model, value)) return;
                model = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // STUB paint: the bands agent implements docs/REDESIGN.md section 6 from Mock.cs Rail().
            Graphics g = e.Graphics;
            g.Clear(Theme.P.Ground);
            string word = model.Run == RailRun.Fault ? model.FaultText : model.Word;
            Theme.DrawText(g, word ?? "", Theme.FontState, new Rectangle(WordX, RowATop, 200, Kit.RowH),
                           model.IsLive ? Theme.P.Live : Theme.P.Ink, false);
            using (var p = new Pen(Theme.P.Line)) g.DrawLine(p, 0, Height - 1, Width, Height - 1);
        }
    }

    /// <summary>The status bar. Two classes of message: routine ones replace each other; pinned ones (anything the
    /// screen buttons report, and their outcome) stay at least pinMs and routine chatter cannot displace them.</summary>
    internal sealed class StatusBarView : Control
    {
        private string routine = "";
        private string pinned = "";
        private DateTime pinnedUntil = DateTime.MinValue;
        private string health = "";
        private readonly Timer unpin = new Timer();

        public StatusBarView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.ResizeRedraw, true);
            Size = new Size(Kit.ClientW, Kit.StatusH);
            unpin.Interval = 1000;
            unpin.Tick += delegate { if (DateTime.Now >= pinnedUntil && pinned.Length > 0) { pinned = ""; unpin.Stop(); Invalidate(); } };
        }

        /// <summary>A routine message (the last typed line, "Slot 1 selected", ...). Hidden while a pinned one is up.</summary>
        public void Say(string text)
        {
            text = text ?? "";
            if (text == routine) return;
            routine = text;
            Invalidate();
        }

        /// <summary>A message that must not be missed: shown for at least pinMs from now.</summary>
        public void SayPinned(string text, int pinMs)
        {
            pinned = text ?? "";
            pinnedUntil = DateTime.Now.AddMilliseconds(pinMs);
            unpin.Start();
            Invalidate();
        }

        /// <summary>The gateway health, right-aligned.</summary>
        public string Health
        {
            get { return health; }
            set { value = value ?? ""; if (value == health) return; health = value; Invalidate(); }
        }

        /// <summary>What the left side shows right now.</summary>
        public string Shown { get { return pinned.Length > 0 ? pinned : routine; } }

        protected override void Dispose(bool disposing)
        {
            if (disposing) unpin.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // STUB paint: the bands agent implements docs/REDESIGN.md section 5.2 from Mock.cs StatusBar().
            Graphics g = e.Graphics;
            g.Clear(Theme.P.Ground);
            using (var p = new Pen(Theme.P.Line)) g.DrawLine(p, 0, 0, Width, 0);
            Theme.DrawText(g, Shown, Theme.FontSmall, new Rectangle(Kit.PadX, 1, Width - 200, Height - 1), Theme.P.Dim, false);
            int hw = Kit.TextW(health, Theme.FontSmall);
            Theme.DrawText(g, health, Theme.FontSmall, new Rectangle(Width - Kit.PadX - hw, 1, hw, Height - 1), Theme.P.Faint, false);
        }
    }
}
