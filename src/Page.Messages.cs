// The Messages page: what gets typed. Pool | Macros in one rectangle. Contract: docs/REDESIGN.md section 8 (Messages).
// Reference pixels: docs/redesign/mock/3-messages.png, tools/mock/Mock.cs PageMessages().
// FOUNDATION STUB, owned by the Messages agent for the sprint.

using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm
    {
        private void BuildMessagesPage(Panel page)
        {
            Kit.Head(page, "Messages (stub)", Kit.PadX, Kit.PadY);
        }
    }
}
