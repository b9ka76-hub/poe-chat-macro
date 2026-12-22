// The Session page: what he watches while selling. Contract: docs/REDESIGN.md section 8 (Session).
// Reference pixels: docs/redesign/mock/1-session-running.png, tools/mock/Mock.cs PageSession().
// FOUNDATION STUB, owned by the Session agent for the sprint.

using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm
    {
        private FeedList feed;

        private void BuildSessionPage(Panel page)
        {
            Kit.Head(page, "Session (stub)", Kit.PadX, Kit.PadY);
        }
    }
}
