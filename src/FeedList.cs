// The decision feed: an owner-drawn list, one 18 px row per decision, four columns
// (time / who / what they said / what was done). Contract: docs/REDESIGN.md section 10.
// Reference pixels: tools/mock/Mock.cs FeedRow().
//
// FOUNDATION STUB: the types and members below are frozen for the sprint; the feed agent implements them,
// adds the structured entries to DecisionLog and the Russian display mapper. The formatted decision line,
// the decisions file and every test that compares them stay byte-identical.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal enum FeedTone
    {
        Normal,   // the action in Ink
        Hi,       // wants a second look ("нужен ответ"): SemiBold, Theme.P.Hi
        Faint     // nothing happened ("пропущен"): Faint
    }

    /// <summary>One row as it is shown. Raw is the original formatted line, used for copying.</summary>
    internal struct FeedRow
    {
        public string Time;      // "21:04:12"
        public string Who;       // the player, or "игра" for a game event
        public bool Game;        // true: Who is drawn Dim
        public string Said;      // the whisper, already in guillemets: «беру»
        public string Action;    // what was done, in Russian: "приглашён"
        public string Digits;    // digits after the action, "3/5"; null for none
        public FeedTone Tone;
        public string Raw;
    }

    internal sealed class FeedList : Control
    {
        private readonly List<FeedRow> rows = new List<FeedRow>();

        /// <summary>Shown in Faint when there are no rows.</summary>
        public string EmptyText = "";

        /// <summary>Keep the newest row in view (the Auto-scroll check box drives this).</summary>
        public bool Follow = true;

        public FeedList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        }

        public int Count { get { return rows.Count; } }

        /// <summary>Replace every row. Cheap to call on every refresh: it repaints only when something changed.</summary>
        public void SetRows(IList<FeedRow> next)
        {
            rows.Clear();
            if (next != null) rows.AddRange(next);
            Invalidate();
        }

        /// <summary>The rows of a decision log, mapped for display.</summary>
        public static List<FeedRow> FromDecisions(DecisionLog log)
        {
            // STUB: the feed agent maps DecisionLog's structured entries; until then one raw line per row.
            var list = new List<FeedRow>();
            if (log == null) return list;
            foreach (string line in log.Lines)
                list.Add(new FeedRow { Time = "", Who = "", Said = "", Action = line, Raw = line, Tone = FeedTone.Normal });
            return list;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // STUB paint: the feed agent implements the four columns, scrolling, selection and copy.
            Graphics g = e.Graphics;
            g.Clear(Theme.P.Well);
            if (rows.Count == 0)
            {
                Theme.DrawText(g, EmptyText, Theme.FontBodyMedium, new Rectangle(10, 6, Width - 20, Kit.LineH), Theme.P.Faint, false);
                return;
            }
            int visible = Math.Max(1, (Height - 12) / Kit.LineH);
            int first = Math.Max(0, rows.Count - visible);
            for (int i = first; i < rows.Count; i++)
                Theme.DrawText(g, rows[i].Raw ?? "", Theme.FontStamp,
                               new Rectangle(10, 6 + (i - first) * Kit.LineH, Width - 20, Kit.LineH), Theme.P.Ink, false);
        }
    }
}
