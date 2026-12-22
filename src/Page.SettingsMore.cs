// Settings sections Party and screen / Auto-invite / Telegram. Contract: docs/REDESIGN.md section 8 (Settings)
// and section 3 (the three screen buttons go through AfterSwitchToGame; lblScreen stays next to them and grows).
// FOUNDATION STUB, owned by the Settings-B agent for the sprint. Page.Settings.cs calls these three methods.

using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm
    {
        private void BuildSettingsParty(Panel s) { Kit.Head(s, "Party and screen (stub)", 0, Kit.PadY); }
        private void BuildSettingsInvite(Panel s) { Kit.Head(s, "Auto-invite (stub)", 0, Kit.PadY); }
        private void BuildSettingsTelegram(Panel s) { Kit.Head(s, "Telegram (stub)", 0, Kit.PadY); }
    }
}
