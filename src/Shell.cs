// The window shell of the redesign: chrome row, rail, three pages, status bar.
// Contract: docs/REDESIGN.md sections 5-7.
//
// FOUNDATION STUB, owned by the shell agent for the sprint. How it works today:
//   1. BuildUi still runs the four LEGACY builders (BuildBasic / BuildAdvanced / BuildMacros / BuildInvites):
//      they create every control field with its wiring. Their panels are PARKED - hidden, never shown.
//   2. BuildShell then builds the new window. Each new page builder re-creates the controls it owns,
//      assigning the SAME fields, so the field now points at the visible control and the parked one is dead.
//   3. LayoutPages stops touching legacy geometry once the shell exists (see the guard there).
// Parking keeps every field non-null while pages are written in parallel; phase D removes the legacy builders.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm
    {
        // ---------------------------------------------------------------- the page table
        // ONE line per page. The overlay window appends its Widgets page here, nowhere else.
        private void RegisterPages()
        {
            AddPage("Session", BuildSessionPage);
            AddPage("Messages", BuildMessagesPage);
            AddPage("Settings", BuildSettingsPage);
        }

        private sealed class ShellPage
        {
            public string Caption;
            public Action<Panel> Build;
            public Panel Panel;
        }

        private readonly List<ShellPage> shellPages = new List<ShellPage>();
        private bool shellBuilt;
        private ShadTabs shellTabs;
        private RailView rail;
        private StatusBarView statusBar;

        /// <summary>Raised at the end of a profile load, after the pages are rebuilt.
        /// Promised to the overlay window: its windows refresh from this instead of patching LoadProfile.</summary>
        internal event EventHandler SettingsLoaded;

        private void RaiseSettingsLoaded()
        {
            EventHandler h = SettingsLoaded;
            if (h != null) h(this, EventArgs.Empty);
        }

        private void AddPage(string caption, Action<Panel> build)
        {
            shellPages.Add(new ShellPage { Caption = caption, Build = build });
        }

        /// <summary>The settings BuildUi was called with. Page builders read initial values from here exactly as
        /// the legacy builders read them from their cfg parameter.</summary>
        private Settings shellCfg;

        private void BuildShell(Settings cfg)
        {
            shellCfg = cfg;
            // 1. Park the legacy UI. Exactly one ShadTabs may remain a direct child of the form: the new one.
            for (int i = Controls.Count - 1; i >= 0; i--)
            {
                Control c = Controls[i];
                if (c is ShadTabs) { Controls.RemoveAt(i); continue; }
                if (c == titleBar) continue;
                c.Visible = false;
            }
            titleBar.Height = Kit.ChromeH;

            // 2. The page table and the tabs that switch it.
            shellPages.Clear();
            RegisterPages();
            var captions = new string[shellPages.Count];
            for (int i = 0; i < captions.Length; i++) captions[i] = shellPages[i].Caption;
            shellTabs = new ShadTabs(captions)
            {
                Location = new Point(Kit.PadX + 130, 0),
                Size = new Size(96 * captions.Length, Kit.ChromeH)
            };
            Controls.Add(shellTabs);
            shellTabs.BringToFront();

            // 3. The rail.
            rail = new RailView { Location = new Point(0, Kit.ChromeH) };
            Controls.Add(rail);

            // 4. The pages.
            for (int i = 0; i < shellPages.Count; i++)
            {
                ShellPage p = shellPages[i];
                p.Panel = new Panel
                {
                    Bounds = new Rectangle(0, Kit.PageTop, Kit.ClientW, Kit.PageH),
                    BackColor = Color.Transparent,
                    Visible = false
                };
                Controls.Add(p.Panel);
                p.Build(p.Panel);
            }

            // 5. The status bar.
            statusBar = new StatusBarView { Location = new Point(0, Kit.ClientH - Kit.StatusH) };
            Controls.Add(statusBar);

            shellTabs.SelectedChanged += delegate { ShowShellPage(shellTabs.SelectedIndex); };
            int start = DebugStartTab();
            if (start > 0 && start < shellPages.Count) shellTabs.SelectedIndex = start;
            ShowShellPage(shellTabs.SelectedIndex);
            shellBuilt = true;
        }

        private void ShowShellPage(int idx)
        {
            for (int i = 0; i < shellPages.Count; i++)
                if (shellPages[i].Panel != null) shellPages[i].Panel.Visible = i == idx;
        }

        // Dev aid for the screenshot harness: POE_REDESIGN_TAB=<n> opens the window on page n. Harmless when unset.
        private static int DebugStartTab()
        {
            int n;
            string v = Environment.GetEnvironmentVariable("POE_REDESIGN_TAB");
            return int.TryParse(v, out n) ? n : 0;
        }

        // Called by LayoutPages once the shell exists. The window is a fixed size: nothing to stretch.
        private void LayoutShell()
        {
            if (titleBar != null) titleBar.Height = Kit.ChromeH;
        }
    }
}
