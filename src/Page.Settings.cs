// The Settings page: a section list on the left, one section on the right.
// Contract: docs/REDESIGN.md section 8 (Settings). Reference pixels: docs/redesign/mock/4-settings.png,
// painted by tools/mock/Mock.cs PageSettings().
//
// Owned by the Settings-A agent for the sprint: this file (the page, the section list, the Save button, and
// the sections Profile / Chat and timing / Typing and window / Updates).
// The sections Party and screen / Auto-invite / Telegram live in Page.SettingsMore.cs (the Settings-B agent).
//
// Each section builds into its own panel at (Kit.SectionX, 0, Kit.SectionW, Kit.PageH) in page coordinates;
// coordinates inside a section are relative to that panel: x runs 0..380 and the first row starts at y 12.
// Labels sit left, numerics and short fields end on the right edge. A section taller than the page scrolls
// inside its own panel (Ui.Scroll), never the page; the four sections here all fit.
//
// Every control below takes over a field the legacy BuildAdvanced assigned (gone since phase D) and carries
// its wiring: same handlers, same calls, initial values read from shellCfg
// exactly as the legacy code read cfg. A value is set BEFORE its handler is attached, as the legacy
// initialisers did, so building the page fires nothing (no LoadProfile, no RebindHotkeys, no TopMost flip).

using System;
using System.Drawing;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm
    {
        private static readonly string[] SettingsSections =
            { "Profile", "Chat and timing", "Typing and window", "Party and screen", "Auto-invite", "Telegram", "Updates", "Pastes" };

        // The page's one Save sits at the bottom of the list column, where the mock puts it
        // (Mock.cs: top + 12 + 7 * RowH + 146). Its bottom edge (382) is also where the steps pane of
        // Chat and timing ends, so the two columns finish on one line.
        private const int SettingsSaveTop = 354;
        private const int SettingsSaveW = 116;

        private NavList settingsNav;
        private Panel[] settingsPanels;

        private void BuildSettingsPage(Panel page)
        {
            settingsNav = Kit.Nav(page, SettingsSections, Kit.NavX, Kit.PadY, Kit.NavW);

            // The 1 px rule between the list and the section, as tall as the list (Mock.cs: dx - 16).
            var rule = new Panel
            {
                Bounds = new Rectangle(Kit.SectionX - Kit.Gap16, Kit.PadY, 1, SettingsSections.Length * Kit.RowH),
                BackColor = Theme.P.Line
            };
            page.Controls.Add(rule);

            // One Save for the whole page: the same global save as btnSave, which is the Messages page's field.
            ShadButton save = Kit.Button(page, "Save", KitButton.Quiet, Kit.NavX, SettingsSaveTop, SettingsSaveW);
            save.Click += delegate { SaveSettings(); };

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
            BuildSettingsPastes(settingsPanels[7]);

            settingsNav.SelectedChanged += delegate { ShowSettingsSection(settingsNav.SelectedIndex); };
            int start = DebugStartSection();
            if (start > 0 && start < SettingsSections.Length) settingsNav.SelectedIndex = start;
            ShowSettingsSection(settingsNav.SelectedIndex);

            // The legacy tail of BuildAdvanced: compute the estimate once, now that its inputs are the new fields.
            RefreshTiming();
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

        // ------------------------------------------------------------------ Profile

        // Two rows, each a field with the action that belongs to it: Delete removes the SELECTED profile,
        // Save as saves under the TYPED name (DeleteProfile / SaveProfile read them in that order).
        private void BuildSettingsProfile(Panel s)
        {
            int btnW = Math.Max(Kit.ButtonW("Save as", KitButton.Quiet), Kit.ButtonW("Delete", KitButton.Text));
            int btnX = Kit.SectionW - btnW;
            int fieldW = btnX - Kit.Gap8;
            int y = Kit.PadY;

            selProfile = Kit.Select(s, 0, y, fieldW, "(unsaved)");
            selProfile.SetItems(ProfileStore.List());
            selProfile.SelectedItem = currentProfile;
            selProfile.SelectedChanged += delegate { LoadProfile(selProfile.SelectedItem); };

            ShadButton btnProfDel = Kit.Button(s, "Delete", KitButton.Text, btnX, y, btnW);
            btnProfDel.Click += delegate { DeleteProfile(); };
            y += Kit.FormPitch;

            inpProfileName = Kit.Input(s, 0, y, fieldW, "new profile name");
            inpProfileName.Text = currentProfile;

            ShadButton btnProfSave = Kit.Button(s, "Save as", KitButton.Quiet, btnX, y, btnW);
            btnProfSave.Click += delegate { SaveProfile(); };
        }

        // ------------------------------------------------------------------ Chat and timing

        // A long list: rows at ListPitch, every value right-aligned in a FieldW box (Mock.cs PageSettings).
        // Channel command and Chat language belong to the active slot and live on Messages (REDESIGN.md 8).
        private void BuildSettingsChat(Panel s)
        {
            Settings cfg = shellCfg;
            int fieldX = Kit.SectionW - Kit.FieldW;
            int y = Kit.PadY;

            Kit.Caption(s, "Message tag", 0, y);
            inpTag = Kit.Input(s, fieldX, y, Kit.FieldW, null);
            inpTag.Inner.Font = Theme.FontStamp;      // a literal chat template: mono, as the mock draws it
            inpTag.Text = cfg.MessageTag;
            y += Kit.ListPitch;

            numCycle = SettingsNumericRow(s, "Delay between channels (ms)", ref y, 0, 600000, cfg.CycleDelayMs, 500);
            numOpenDelay = SettingsNumericRow(s, "Delay after opening chat (ms)", ref y, 0, 5000, cfg.OpenChatDelay, 10);
            numPreSend = SettingsNumericRow(s, "Delay before pressing Enter (ms)", ref y, 0, 5000, cfg.PreSendDelay, 10);
            numJitter = SettingsNumericRow(s, "Random jitter added to each wait (ms)", ref y, 0, 2000, cfg.JitterMs, 10);
            numCharDelay = SettingsNumericRow(s, "Typing mode: per-character delay (ms)", ref y, 0, 200, cfg.CharDelayMs, 1);
            numCounter = SettingsNumericRow(s, "Counter {n} start value", ref y, -99999, 99999, cfg.Counter, 1);
            numCounterStep = SettingsNumericRow(s, "Counter {n} step per cycle", ref y, -999, 999, cfg.CounterStep, 1);

            // A multi-line pane takes its label ABOVE it: a 20 px line 2 px under the last row, the pane 2 px
            // under that (Mock.cs: y += 2, a 20 px line, y += 22). The label is cut to 20 px so that it does
            // not reach over the pane's top stroke.
            Label stepsCap = Kit.Caption(s, "Delay between steps (text|ms)", 0, y);
            stepsCap.Bounds = new Rectangle(0, y + 2, stepsCap.Width, Kit.HeadH);
            Kit.Help(s, stepsCap,
                "Одна строка - один шаг круга: текст|пауза в миллисекундах.\r\n\r\n"
                + "При отправке подставляются {cmd} {t} {lang} {tag} {msg} {price} {n} {max} "
                + "{party}.\r\n\r\n"
                + "{party} - сколько человек показывает панель пати и сколько всего мест, "
                + "например 3/5, пока чтение экрана свежее. Когда экран не читается, {party} "
                + "не подставляет ничего, и строка уходит так, будто его в ней и не было.", 460);
            int paneTop = y + 2 + Kit.HeadH + 2;
            inpSteps = Kit.Pane(s, 0, paneTop, Kit.SectionW, SettingsSaveTop + Kit.RowH - paneTop, true, false);
            inpSteps.SetPlaceholder("one line per step: text|delay in ms");
            inpSteps.Text = cfg.Steps;

            // Keep the total honest as soon as anything feeding it changes (the legacy tail of BuildAdvanced;
            // numMaxTrade and numTradeStart are the Messages page's fields and are wired there).
            foreach (ShadNumeric n in new[] { numCycle, numOpenDelay, numPreSend, numJitter, numCharDelay })
                n.ValueChanged += delegate { RefreshTiming(); };
            inpSteps.Inner.TextChanged += delegate { RefreshTiming(); };
        }

        // One row of a long list: the legacy caption left, the numeric right-aligned (FieldW), then ListPitch.
        private ShadNumeric SettingsNumericRow(Panel s, string caption, ref int y, int min, int max, int value, int step)
        {
            Kit.Caption(s, caption, 0, y);
            ShadNumeric n = Kit.Numeric(s, Kit.SectionW - Kit.FieldW, y, Kit.FieldW, min, max, step);
            n.Value = value;
            y += Kit.ListPitch;
            return n;
        }

        // ------------------------------------------------------------------ Typing and window

        private void BuildSettingsTyping(Panel s)
        {
            Settings cfg = shellCfg;
            // Hotkey boxes and the window title are wider than a numeric: "Ctrl+Shift+Num 5" and
            // "Press a key..." must fit without clipping.
            const int wideW = 132;
            int wideX = Kit.SectionW - wideW;
            int y = Kit.PadY;

            chkClipboard = Kit.Check(s, "Send text via clipboard + Ctrl+V (needed for Cyrillic)", 0, y);
            chkClipboard.Checked = cfg.UseClipboard;
            y += Kit.FormPitch;

            chkClear = Kit.Check(s, "Ctrl+A first (clears text the chat box kept)", 0, y);
            chkClear.Checked = cfg.ClearChatBox;
            y += Kit.FormPitch;

            chkClose = Kit.Check(s, "Escape after sending (leave the chat box closed)", 0, y);
            chkClose.Checked = cfg.CloseChatAfter;
            y += Kit.FormPitch;

            // The rule and the window it means share one row: inpWindow has no caption of its own.
            chkFocus = Kit.Check(s, "Only send while this window is active", 0, y);
            chkFocus.Checked = cfg.OnlyWhenFocused;
            int winX = Math.Max(wideX, Kit.Right(chkFocus) + Kit.Gap8);
            inpWindow = Kit.Input(s, winX, y, Kit.SectionW - winX, null);
            inpWindow.Inner.TextChanged += delegate { RememberWantedTitle(); };
            inpWindow.Text = cfg.WindowTitle;
            RememberWantedTitle();
            y += Kit.FormPitch;

            Kit.Caption(s, "Start", 0, y);
            hkStart = Kit.Hotkey(s, wideX, y, wideW);
            hkStart.Key = (Keys)cfg.StartKey;
            hkStart.KeyChanged += delegate { RebindHotkeys(); };
            y += Kit.FormPitch;

            Kit.Caption(s, "Stop", 0, y);
            hkStop = Kit.Hotkey(s, wideX, y, wideW);
            hkStop.Key = (Keys)cfg.StopKey;
            hkStop.KeyChanged += delegate { RebindHotkeys(); };
            y += Kit.FormPitch;

            // Backlog item 3: one key raises the panel, bound like the two levers above it. The box
            // is read by RebindShowHotkey through hkShow, the same way hkStart and hkStop are read,
            // so the ask happens in the ONE place that asks and cannot be forgotten here.
            Label showCap = Kit.Caption(s, "Show this window", 0, y);
            hkShow = Kit.Hotkey(s, wideX, y, wideW);
            hkShow.Key = (Keys)cfg.ShowKey;
            hkShow.KeyChanged += delegate { RebindHotkeys(); };
            Kit.Help(s, showCap,
                "Одна клавиша поднимает это окно наверх и делает его активным: "
                + "из свёрнутого, из-за игры, откуда угодно.\r\n\r\n"
                + "Работает и когда впереди игра - в этом и смысл.\r\n\r\n"
                + "По умолчанию клавиша не назначена.\r\n\r\n"
                + "Не ставь ту же, что на Start, Stop или на макросе: дважды "
                + "одну и ту же клавишу Windows не даёт, и в строке состояния "
                + "появится \"окно: клавиша занята\".",
                470);
            y += Kit.FormPitch;

            chkTop = Kit.Check(s, "Always on top", 0, y);
            chkTop.Checked = cfg.AlwaysOnTop;
            chkTop.CheckedChanged += delegate { TopMost = chkTop.Checked; };

            // The estimate counts the paste and the Escape (the legacy tail of BuildAdvanced).
            chkClipboard.CheckedChanged += delegate { RefreshTiming(); };
            chkClose.CheckedChanged += delegate { RefreshTiming(); };
        }

        // ------------------------------------------------------------------ Updates

        private void BuildSettingsUpdates(Panel s)
        {
            int y = Kit.PadY;

            Label lblVersion = Kit.Caption(s, "Version " + Updater.Version, 0, y);
            string versionHelp =
                "\"Check for updates\" спрашивает у GitHub, есть ли сборка новее "
                + "этой, и если есть - качает её и ставит.\r\n\r\n"
                + "Как это проходит: программа закрывается, поверх папки "
                + "распаковывается новый exe со шрифтами, программа "
                + "запускается снова. Твои настройки, профили и ключ от "
                + "gateway лежат в poe-chat-macro.json - этого файла в "
                + "обновлении нет, его не трогают.\r\n\r\n"
                + "Пока макрос или авто-инвайт работают, кнопка ничего не "
                + "делает: перезапуск в середине спама оборвал бы цикл.";
            Kit.Help(s, lblVersion, versionHelp, 460);

            int updW = Kit.ButtonW("Check for updates", KitButton.Quiet);
            btnUpdate = Kit.Button(s, "Check for updates", KitButton.Quiet, Kit.SectionW - updW, y, updW);
            btnUpdate.Click += delegate { CheckForUpdate(); };
            y += Kit.RowH + Kit.Gap8;

            // Progress and result in Russian, written by SayUpdate / EndUpdate. The longest message
            // ("Папку ... нельзя изменить - ...") wraps, so the note has room for three lines.
            lblUpdate = Kit.Note(s, "", 0, y, Kit.SectionW, 3 * Kit.LineH);
        }
    }
}
