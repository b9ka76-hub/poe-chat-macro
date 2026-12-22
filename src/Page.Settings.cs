// The Settings page: a section list on the left, one section on the right.
// Contract: docs/REDESIGN.md section 8 (Settings). Reference pixels: docs/redesign/mock/4-settings.png.
//
// FOUNDATION STUB, owned by the Settings-A agent for the sprint: this file (the page, the section list, the
// Save button, and the sections Profile / Chat and timing / Typing and window / Updates).
// The sections Party and screen / Auto-invite / Telegram live in Page.SettingsMore.cs (the Settings-B agent).
//
// Each section builds into its own panel at (Kit.SectionX, 0, Kit.SectionW, Kit.PageH) in page coordinates;
// coordinates inside a section are relative to that panel. A section taller than the page scrolls inside its
// own panel (Ui.Scroll), never the page.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm
    {
        private static readonly string[] SettingsSections =
            { "Profile", "Chat and timing", "Typing and window", "Party and screen", "Auto-invite", "Telegram", "Updates" };

        private NavList settingsNav;
        private Panel[] settingsPanels;

        private void BuildSettingsPage(Panel page)
        {
            settingsNav = Kit.Nav(page, SettingsSections, Kit.NavX, Kit.PadY, Kit.NavW);
            settingsPanels = new Panel[SettingsSections.Length];
            for (int i = 0; i < SettingsSections.Length; i++)
            {
                var p = new Panel
                {
                    Bounds = new Rectangle(Kit.SectionX, 0, Kit.SectionW, Kit.PageH),
                    BackColor = Color.Transparent,
                    Visible = false
                };
                page.Controls.Add(p);
                settingsPanels[i] = p;
            }
            BuildSettingsProfile(settingsPanels[0]);
            BuildSettingsChat(settingsPanels[1]);
            BuildSettingsTyping(settingsPanels[2]);
            BuildSettingsParty(settingsPanels[3]);
            BuildSettingsInvite(settingsPanels[4]);
            BuildSettingsTelegram(settingsPanels[5]);
            BuildSettingsUpdates(settingsPanels[6]);

            settingsNav.SelectedChanged += delegate { ShowSettingsSection(settingsNav.SelectedIndex); };
            int start = DebugStartSection();
            if (start > 0 && start < SettingsSections.Length) settingsNav.SelectedIndex = start;
            ShowSettingsSection(settingsNav.SelectedIndex);
        }

        private void ShowSettingsSection(int idx)
        {
            for (int i = 0; i < settingsPanels.Length; i++) settingsPanels[i].Visible = i == idx;
        }

        // Dev aid for the screenshot harness: POE_SETTINGS_SECTION=<n> opens Settings on section n. Harmless when unset.
        private static int DebugStartSection()
        {
            int n;
            string v = Environment.GetEnvironmentVariable("POE_SETTINGS_SECTION");
            return int.TryParse(v, out n) ? n : 1;
        }

        private void BuildSettingsProfile(Panel s) { Kit.Head(s, "Profile (stub)", 0, Kit.PadY); }
        private void BuildSettingsChat(Panel s) { Kit.Head(s, "Chat and timing (stub)", 0, Kit.PadY); }
        private void BuildSettingsTyping(Panel s) { Kit.Head(s, "Typing and window (stub)", 0, Kit.PadY); }
        private void BuildSettingsUpdates(Panel s) { Kit.Head(s, "Updates (stub)", 0, Kit.PadY); }
    }
}
