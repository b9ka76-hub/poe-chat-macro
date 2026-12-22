// The Messages page: what gets typed. Pool | Macros in one rectangle. Contract: docs/REDESIGN.md section 8 (Messages).
// Reference pixels: docs/redesign/mock/3-messages.png, tools/mock/Mock.cs PageMessages().
//
// BuildUi still runs the legacy builders first and parks their pages. This builder re-creates every control the
// page owns, assigns the SAME field and copies the legacy wiring: BuildBasic for the slots, the advert, the trade
// channels, Rotate, Manual and Save; BuildAdvanced for Channel command and Chat language; BuildMacros for the
// macros. Initial values come from shellCfg exactly as the legacy code read cfg.
//
// The switch row is in page coordinates; the two panels share one rectangle under it, and their rows are in
// panel coordinates (page y = panel y + 40):
//
//   page  12  [Pool | Macros]                                          [Save]
//   Pool   8  slot chips
//         44  Slot name [..........]              Duplicate  Copy  Clear slot
//         80  Channel command [....]                   Chat language [....]
//        116  the advert editor, 72 px: three lines of the 9.5 pt editor face
//        196  Trade channels [1] to [25]     [ ] Rotate the pool ?  [ ] Manual mode ?
//        236  Typed into chat each round
//        260  the preview, 62 px
//        330  круг 1,4 с   все 25 каналов 1 мин 13 с
//        346  + 12 bottom padding = 358, the panel's height (the page is 398)
//
// The mock has no Channel command row. Its 36 px are paid for on the gap scale: 12 -> 8 under the switch and
// under the editor, 16 -> 12 before the head, 10 -> 8 before the estimate, and 4 px off the editor (76 -> 72,
// still three lines of the editor face).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm
    {
        private const int MsgPanelTop = Kit.PadY + Kit.RowH;              // 40: the panels start under the switch row
        private const int MsgPanelH = Kit.PageH - MsgPanelTop;            // 358
        private const int MsgChipsY = Kit.Gap8;                           // the chip row, panel coordinates
        private const int MsgFootY = MsgPanelH - Kit.PadY - Kit.RowH;     // 318: Base template and the versions
        private const int MsgSaveW = 96;                                  // Save, as in the mock
        private const int MsgNameW = 168;                                 // Slot name, Channel command, macro name
        private const int MsgNumW = 52;                                   // a channel number, 1..999
        private const int MsgEditorH = 72;                                // three lines of Theme.FontEditor
        private const int MsgPreviewH = 62;                               // the mock's: three 16 px lines of the body face
        private const int MsgEstimateH = 16;
        private const int MsgHotkeyW = 120;
        private const int MsgTextInset = 12;                              // a chip or a text button: caption + 12 a side
        private const int MsgBubbleW = 360;                               // the two one-sentence bubbles of the trade row
        private const int MsgMacroHelpW = 460;                            // B-MAC-1, as it always was
        private const int MsgPreviewTickMs = 500;                         // the channel moves on the worker thread

        // The page's own pieces (new in the redesign).
        private ShadSegmented segMessages;
        private Panel msgPool, msgMacros;
        private ShadInput inpPreview;
        private ReadoutView roundEstimate;
        private System.Windows.Forms.Timer previewTimer;

        private void BuildMessagesPage(Panel page)
        {
            // A profile load runs BuildUi again; the old page's preview timer goes with the old page.
            if (previewTimer != null) { previewTimer.Dispose(); previewTimer = null; }

            ShadSegmented seg = Kit.Segmented(page, new string[] { "Pool", "Macros" }, Kit.PadX, Kit.PadY);
            segMessages = seg;

            // The one global save (BuildBasic's wiring): it writes the settings of every page.
            btnSave = Kit.Button(page, "Save", KitButton.Quiet, Kit.ClientW - Kit.PadX - MsgSaveW, Kit.PadY, MsgSaveW);
            btnSave.Click += delegate { SaveSettings(); };

            Panel pool = MessagesPanel(page, true);
            Panel mac = MessagesPanel(page, false);
            msgPool = pool;
            msgMacros = mac;
            BuildPoolPanel(pool, shellCfg);
            BuildMacrosPanel(mac);

            seg.SelectedChanged += delegate
            {
                pool.Visible = seg.SelectedIndex == 0;
                mac.Visible = seg.SelectedIndex == 1;
            };
            StartPreviewTimer(pool);
            RefreshTiming();
        }

        private static Panel MessagesPanel(Panel page, bool visible)
        {
            var p = new Panel
            {
                Bounds = new Rectangle(0, MsgPanelTop, Kit.ClientW, MsgPanelH),
                BackColor = Color.Transparent,
                Visible = visible
            };
            page.Controls.Add(p);
            return p;
        }

        // ------------------------------------------------------------------ Pool

        private void BuildPoolPanel(Panel pn, Settings cfg)
        {
            // Five fixed slots. RefreshChips owns their captions, sizes and look: all three change as he types.
            chips = new ShadButton[Settings.PoolSize];
            for (int i = 0; i < chips.Length; i++)
            {
                int slot = i;
                ShadButton chip = Kit.Button(pn, "", KitButton.Text, Kit.PadX, MsgChipsY, Kit.RowH);
                chip.Click += delegate { SelectPreset(slot); };
                chips[i] = chip;
            }

            // Slot name and Channel command, one under the other, share a field column measured off their captions.
            int col = Kit.PadX + Math.Max(Kit.TextW("Slot name", Theme.FontBodyMedium),
                                          Kit.TextW("Channel command", Theme.FontBodyMedium)) + Kit.Gap12;

            int y = MsgChipsY + Kit.FormPitch;
            Kit.Caption(pn, "Slot name", Kit.PadX, y);
            inpName = Kit.Input(pn, col, y, MsgNameW, "Slot name (optional)");
            inpName.Inner.Text = presets[activePreset].Name;
            inpName.Inner.TextChanged += delegate
            {
                presets[activePreset].Name = inpName.Inner.Text;
                RefreshChips();
                RefreshMacroChips();
            };

            // Packed from the right edge: the last caption ends on the content edge, its box 12 px past it.
            int right = Kit.ClientW - Kit.PadX;   // text buttons end at the content edge (nothing clips)
            btnClear = TextButton(pn, "Clear slot", ref right, y);
            btnCopy = TextButton(pn, "Copy", ref right, y);
            btnDup = TextButton(pn, "Duplicate", ref right, y);
            btnDup.Click += delegate { DuplicatePreset(); };
            btnCopy.Click += delegate
            {
                try
                {
                    if (inpMessage.Text.Length > 0)
                    {
                        Clipboard.SetText(inpMessage.Text);
                        UpdateStatus("Слот " + (activePreset + 1) + " скопирован в буфер.");
                    }
                }
                catch (Exception)
                {
                    UpdateStatus("Буфер занят другой программой, попробуй ещё раз.");
                }
            };
            btnClear.Click += delegate
            {
                presets[activePreset].Text = "";
                presets[activePreset].Name = "";
                inpMessage.Text = "";
                inpName.Inner.Text = "";
                RefreshChips();
                RefreshMacroChips();
                UpdateStatus("Слот " + (activePreset + 1) + " очищен.");
            };

            // Both belong to the ACTIVE slot (they used to sit on Advanced). The preview types them.
            y += Kit.FormPitch;
            Kit.Caption(pn, "Channel command", Kit.PadX, y);
            inpCommand = Kit.Input(pn, col, y, MsgNameW, null);
            inpCommand.Text = presets[activePreset].Command;
            inpCommand.Inner.TextChanged += delegate
            {
                presets[activePreset].Command = inpCommand.Text;
                RefreshPreview();
            };
            int langX = Kit.ClientW - Kit.PadX - Kit.FieldW;              // under Save
            Label langCap = Kit.Caption(pn, "Chat language", 0, y);
            langCap.Left = langX - Kit.Gap12 - langCap.Width;
            inpLang = Kit.Input(pn, langX, y, Kit.FieldW, "en");
            inpLang.Text = presets[activePreset].Language;
            inpLang.Inner.TextChanged += delegate
            {
                presets[activePreset].Language = inpLang.Text;
                RefreshPreview();
            };

            // The advert itself, in the editor face.
            y += Kit.FormPitch;
            inpMessage = Kit.Pane(pn, Kit.PadX, y, Kit.ContentW, MsgEditorH, false, false);
            inpMessage.Inner.Font = Theme.FontEditor;
            inpMessage.Text = presets[activePreset].Text;
            inpMessage.Inner.TextChanged += delegate
            {
                presets[activePreset].Text = inpMessage.Text;
                RefreshChips();      // a slot that gains or loses its text changes colour
                RefreshTiming();     // the estimate counts the text, the preview types it
            };
            EmptyHint(inpMessage,
                "Напиши сюда сообщение для трейд-чата. {t} — номер канала, {n} — счётчик.");

            y += MsgEditorH + Kit.Gap8;
            BuildTradeRow(pn, cfg, y);

            y += Kit.RowH + Kit.Gap12;
            Kit.Head(pn, "Typed into chat each round", Kit.PadX, y);
            y += Kit.HeadStep;
            inpPreview = Kit.Pane(pn, Kit.PadX, y, Kit.ContentW, MsgPreviewH, false, true);
            inpPreview.Inner.Font = Theme.FontBody;      // the game's chat is proportional: the body face, not mono
            inpPreview.Inner.TabStop = false;
            y += MsgPreviewH + Kit.Gap8;
            roundEstimate = Kit.Readout(pn, Kit.PadX, y, MsgEstimateH, "круг");
        }

        // Trade channels [start] to [max] on the left; Rotate the pool and Manual mode, each with its "?",
        // packed from the right edge. Their old description lines are the bubbles now, word for word.
        // The row is full (the mock's ran 3 px past the edge): the numbers sit right after their own caption,
        // not in the column above, and are a little narrower than the mock's 58.
        private void BuildTradeRow(Panel pn, Settings cfg, int y)
        {
            Label cap = Kit.Caption(pn, "Trade channels", Kit.PadX, y);
            numTradeStart = Kit.Numeric(pn, Kit.Right(cap) + Kit.Gap12, y, MsgNumW, 1, 999, 1);
            numTradeStart.Value = cfg.TradeStart;
            Label to = Kit.Unit(pn, "to", Kit.Right(numTradeStart) + Kit.Gap8, y);
            numMaxTrade = Kit.Numeric(pn, Kit.Right(to) + Kit.Gap8, y, MsgNumW, 1, 999, 1);
            numMaxTrade.Value = cfg.MaxTrade;
            // keep the total honest as soon as anything feeding it changes (BuildAdvanced's wiring)
            numTradeStart.ValueChanged += delegate { RefreshTiming(); };
            numMaxTrade.ValueChanged += delegate { RefreshTiming(); };

            chkRotate = Kit.Check(pn, "Rotate the pool", 0, y);
            chkRotate.Checked = cfg.RotatePool;
            HelpBadge rotateHelp = Kit.Help(pn, chkRotate,
                "На каждом канале берёт следующий заполненный слот.", MsgBubbleW);
            chkManual = Kit.Check(pn, "Manual mode", 0, y);
            chkManual.Checked = cfg.ManualMode;
            HelpBadge manualHelp = Kit.Help(pn, chkManual,
                "F8 отправляет один круг и переходит к следующему каналу.", MsgBubbleW);
            chkManual.CheckedChanged += delegate
            {
                UpdateStatus("");
                RefreshPreview();    // Start begins at Start at channel; one Manual press continues where it was
            };

            int right = Kit.ClientW - Kit.PadX;
            right = PackRight(chkManual, manualHelp, right) - Kit.Gap16;
            PackRight(chkRotate, rotateHelp, right);
        }

        // Moves a check and its badge (placed by Kit.Help) so the badge ends at 'right'; returns the check's left.
        private static int PackRight(ShadCheck check, HelpBadge badge, int right)
        {
            int shift = right - Kit.Right(badge);
            check.Left += shift;
            badge.Left += shift;
            return check.Left;
        }

        // A text button whose box ends at 'right'; 'right' moves to the box's left edge. The box is the caption
        // plus 12 px a side, so the captions of a packed row stand 24 px apart, as in the mock.
        private static ShadButton TextButton(Control parent, string caption, ref int right, int y)
        {
            int w = Kit.TextW(caption, Theme.FontBodyMedium) + 2 * MsgTextInset;
            right -= w;
            return Kit.Button(parent, caption, KitButton.Text, right, y, w);
        }

        // What the advert editor says while it is empty: a Faint line where the text will go, gone at the first
        // character. EM_SETCUEBANNER does nothing on a multi-line box, hence a label laid over it.
        private static void EmptyHint(ShadInput pane, string text)
        {
            var hint = new Label
            {
                Text = text,
                Font = Theme.FontBodyMedium,      // text in Faint is drawn in Medium (docs/REDESIGN.md 4.3)
                ForeColor = Theme.P.Faint,
                BackColor = Color.Transparent,
                AutoSize = false,
                UseMnemonic = false,
                TextAlign = ContentAlignment.TopLeft,
                Cursor = Cursors.IBeam
            };
            EventHandler fit = delegate { hint.Bounds = pane.Inner.Bounds; };
            hint.Click += delegate { pane.Inner.Focus(); };
            pane.Controls.Add(hint);
            hint.BringToFront();
            pane.Inner.Resize += fit;
            pane.Inner.Move += fit;
            fit(null, EventArgs.Empty);
            pane.Inner.TextChanged += delegate { hint.Visible = pane.Inner.TextLength == 0; };
            hint.Visible = pane.Inner.TextLength == 0;
        }

        // ------------------------------------------------------------------ the preview and the estimate

        // The preview follows the channel, which moves on the worker thread with no event of its own: while the
        // Pool panel is on screen it is re-read twice a second, and the pane is written only when it changed.
        private void StartPreviewTimer(Panel pool)
        {
            var timer = new System.Windows.Forms.Timer { Interval = MsgPreviewTickMs };
            timer.Tick += delegate
            {
                if (IsDisposed || Disposing || !pool.Visible) { timer.Stop(); return; }
                RefreshPreview();
            };
            pool.VisibleChanged += delegate
            {
                if (IsDisposed || Disposing || timer != previewTimer) return;
                timer.Enabled = pool.Visible;
                if (pool.Visible) RefreshPreview();
            };
            Disposed += delegate { timer.Dispose(); };
            previewTimer = timer;
        }

        private void RefreshPreview()
        {
            if (inpPreview == null || inpPreview.IsDisposed) return;
            string text = PreviewText();
            if (inpPreview.Inner.Text != text) inpPreview.Inner.Text = text;
        }

        // The round's lines exactly as the worker will type them next: Snapshot and Expand, the calls OneStep
        // makes, with {t} and {n} pinned first to the channel and the counter the next round will use (Expand
        // itself reads the live tradeNum and counter, which Start resets before typing).
        private string PreviewText()
        {
            RunCfg c = Snapshot();
            if (c == null || c.Steps.Count == 0) return "";
            string ch = PreviewChannel(c).ToString(CultureInfo.InvariantCulture);
            string n = PreviewCounter().ToString(CultureInfo.InvariantCulture);
            // c is this call's own snapshot: pinning its fields touches nothing the worker reads.
            c.Cmd = Pin(c.Cmd, ch, n);
            c.Lang = Pin(c.Lang, ch, n);
            c.Tag = Pin(c.Tag, ch, n);
            c.Msg = Pin(c.Msg, ch, n);
            var sb = new StringBuilder();
            for (int i = 0; i < c.Steps.Count; i++)
            {
                if (i > 0) sb.Append("\r\n");
                sb.Append(Expand(Pin(c.Steps[i].Text, ch, n), c));
            }
            return sb.ToString();
        }

        private static string Pin(string s, string channel, string counterNow)
        {
            return (s ?? "").Replace("{t}", channel).Replace("{n}", counterNow);
        }

        // A running sweep types tradeNum. Start restarts at Start at channel (StartMacro); one Manual press goes
        // on from tradeNum, pulled back into range the way InitRun does.
        private int PreviewChannel(RunCfg c)
        {
            if (running) return tradeNum;
            if (chkManual == null || !chkManual.Checked) return c.TradeStart;
            return tradeNum < c.TradeStart || tradeNum > c.MaxTrade ? c.TradeStart : tradeNum;
        }

        // Start resets the counter to its start value (StartMacro); a running sweep and a Manual press do not.
        private int PreviewCounter()
        {
            if (running || numCounter == null || (chkManual != null && chkManual.Checked)) return counter;
            return numCounter.Value;
        }

        // RefreshTiming's numbers as the read-out words them: one lap without the channel gap, then the whole
        // sweep from Start at channel to Max trade channel with the gaps between its laps.
        private string[] EstimateParts(int lapMs, int gapMs)
        {
            int channels = SweepChannels();
            double all = (double)channels * lapMs + (double)(channels - 1) * gapMs;
            var parts = new List<string>();
            parts.Add("круг");
            AddSpan(parts, lapMs);
            parts.Add("");                                   // two words in a row: no digits between them
            parts.Add("все " + channels.ToString(CultureInfo.InvariantCulture) + " " + ChannelsWord(channels));
            AddSpan(parts, all);
            return parts.ToArray();
        }

        // OneStep wraps past Max trade channel to Start at channel, so a reversed range is one channel.
        private int SweepChannels()
        {
            if (numTradeStart == null || numMaxTrade == null) return 1;
            return Math.Max(1, numMaxTrade.Value - numTradeStart.Value + 1);
        }

        // Appends digits, word [, digits, word]: "1,4" "с" under a minute, "1" "мин" "13" "с" from one up.
        private static void AddSpan(List<string> parts, double ms)
        {
            double sec = Math.Round(ms / 1000.0, 1);
            if (sec < 60)
            {
                parts.Add(sec.ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ','));
                parts.Add("с");
                return;
            }
            long whole = (long)Math.Round(ms / 1000.0);
            parts.Add((whole / 60).ToString(CultureInfo.InvariantCulture));
            parts.Add("мин");
            parts.Add((whole % 60).ToString(CultureInfo.InvariantCulture));
            parts.Add("с");
        }

        // все 21 канал, все 3 канала, все 25 каналов.
        private static string ChannelsWord(int n)
        {
            int d = n % 10, h = n % 100;
            if (d == 1 && h != 11) return "канал";
            if (d >= 2 && d <= 4 && (h < 12 || h > 14)) return "канала";
            return "каналов";
        }

        // ------------------------------------------------------------------ chips

        // One chip of a row (slots, macros, language versions): the active one is the only box (Raised + LineHi,
        // SemiBold); the others are text, Ink when they hold something and Faint when they are empty.
        private static void PaintChip(ShadButton chip, string caption, bool active, bool filled, ref int x, int y)
        {
            chip.Variant = active ? ShadVariant.Secondary : ShadVariant.Ghost;
            chip.TextColor = active ? Color.Empty : (filled ? Theme.P.Ink : Theme.P.Faint);
            chip.Font = active ? Theme.FontBodySemi : Theme.FontBodyMedium;
            chip.Text = caption;
            chip.SetBounds(x, y, ChipW(caption, active), Kit.RowH);
            chip.Visible = true;
            chip.Invalidate();
            x += chip.Width + Kit.Gap4;
        }

        private static int ChipW(string caption, bool active)
        {
            return Kit.TextW(caption, active ? Theme.FontBodySemi : Theme.FontBodyMedium) + 2 * MsgTextInset;
        }

        // Chips never wrap: a name too long for the row is shortened ON SCREEN; the stored name is untouched.
        private static string[] FitChips(string[] captions, int active)
        {
            string[] caps = (string[])captions.Clone();
            for (int guard = 0; guard < 400 && ChipRowW(caps, active) > Kit.ContentW; guard++)
            {
                int widest = 0;
                for (int i = 1; i < caps.Length; i++)
                    if (ChipW(caps[i], i == active) > ChipW(caps[widest], widest == active)) widest = i;
                string cut = Shorten(caps[widest]);
                if (cut == caps[widest]) break;
                caps[widest] = cut;
            }
            return caps;
        }

        private static int ChipRowW(string[] caps, int active)
        {
            int w = 0;
            for (int i = 0; i < caps.Length; i++) w += (i > 0 ? Kit.Gap4 : 0) + ChipW(caps[i], i == active);
            return w;
        }

        // RefreshVariantButtons (not this page's) still paints the active version as Primary, the LIT lever, which
        // the colour law forbids while nothing runs. Every call to it is followed by RefreshMacroChips, which
        // repaints the versions here like the other chips.
        private void PaintVariantChips()
        {
            if (variantButtons == null || macros == null) return;
            MacroBind m = macros[activeMacro];
            int x = Kit.PadX + Kit.ButtonW("Base template", KitButton.Quiet) + Kit.Gap12;
            int count = Math.Min(variantButtons.Length, m.Variants.Length);
            for (int v = 0; v < count; v++)
                PaintChip(variantButtons[v], m.Variants[v].Name, v == m.ActiveVariant,
                          m.Variants[v].Steps.Trim().Length > 0, ref x, MsgFootY);
        }

        // ------------------------------------------------------------------ Macros

        private void BuildMacrosPanel(Panel pn)
        {
            macroChips = new ShadButton[Settings.MacroCount];
            for (int i = 0; i < macroChips.Length; i++)
            {
                int slot = i;
                ShadButton chip = Kit.Button(pn, "", KitButton.Text, Kit.PadX, MsgChipsY, Kit.RowH);
                chip.Click += delegate { SelectMacro(slot); };
                macroChips[i] = chip;
            }

            int y = MsgChipsY + Kit.FormPitch;
            inpMacroName = Kit.Input(pn, Kit.PadX, y, MsgNameW, "macro name");
            inpMacroName.Text = macros[activeMacro].Name;
            inpMacroName.Inner.TextChanged += delegate
            {
                macros[activeMacro].Name = inpMacroName.Text;
                RefreshMacroChips();
            };

            Label bind = Kit.Caption(pn, "Bind", Kit.PadX + MsgNameW + Kit.Gap16, y);
            hkMacro = Kit.Hotkey(pn, Kit.Right(bind) + Kit.Gap8, y, MsgHotkeyW);
            hkMacro.Key = (Keys)macros[activeMacro].Key;
            hkMacro.KeyChanged += delegate
            {
                macros[activeMacro].Key = (int)hkMacro.Key;
                RefreshMacroChips();
                RebindHotkeys();
            };

            int right = Kit.ClientW - Kit.PadX;   // text buttons end at the content edge (nothing clips)
            ShadButton btnClearMacro = TextButton(pn, "Clear", ref right, y);
            int runW = Kit.ButtonW("Run now", KitButton.Quiet);
            ShadButton btnRun = Kit.Button(pn, "Run now", KitButton.Quiet, right - Kit.Gap4 - runW, y, runW);
            btnRun.Click += delegate { RunMacro(activeMacro); };
            btnClearMacro.Click += delegate
            {
                macros[activeMacro].Name = "";
                foreach (MacroVariant v in macros[activeMacro].Variants) v.Steps = "";
                macros[activeMacro].Key = 0;
                inpMacroName.Inner.Text = "";
                inpMacroSteps.Text = "";
                hkMacro.Key = Keys.None;
                RefreshMacroChips();
                RebindHotkeys();
                UpdateStatus("Macro " + (activeMacro + 1) + " cleared.");
            };

            // A multi-line pane takes its label above it.
            y += Kit.FormPitch;
            Label lines = Kit.Caption(pn, "Lines to send (text|delay in ms)", Kit.PadX, y);
            Kit.Help(pn, lines,
                "Одна строка - одно сообщение в чат. Число после | это пауза ПОСЛЕ неё, "
                + "в миллисекундах. Строка, начинающаяся с #, это комментарий.\r\n\r\n"
                + "Чат выбирается тегом в начале строки:\r\n"
                + "$ trade    # global    % party    & guild    @ник - личка\r\n"
                + "Пример:   %заходите|500\r\n\r\n"
                + "{msg} подставляет ВЕСЬ текст активного слота со вкладки Basic. Это "
                + "замена, а не пустое место, куда можно дописать.\r\n\r\n"
                + "{cmd} {t} {lang} {tag} - из цикла Basic, тут тоже работают, но {t} это "
                + "тот канал, до которого цикл дошёл последним. Сам макрос номер канала "
                + "не крутит.\r\n\r\n"
                + "Срабатывает ОДИН раз на нажатие - это макрос, а не цикл. Не трогает "
                + "номер канала, счётчик и пул слотов. Задержки применяются у всех строк, "
                + "включая последнюю.",
                MsgMacroHelpW);

            y += Kit.RowH + Kit.Gap4;
            inpMacroSteps = Kit.Pane(pn, Kit.PadX, y, Kit.ContentW, MsgFootY - Kit.Gap8 - y, true, false);
            inpMacroSteps.SetPlaceholder("one line per step: text|delay in ms");
            inpMacroSteps.Text = CurrentVariant().Steps;
            inpMacroSteps.Inner.TextChanged += delegate
            {
                CurrentVariant().Steps = inpMacroSteps.Text;
                RefreshVariantButtons();
                RefreshMacroChips();
            };

            ShadButton btnTemplate = Kit.Button(pn, "Base template", KitButton.Quiet, Kit.PadX, MsgFootY, 0);
            btnTemplate.Click += delegate { FillMacroTemplate(); };

            // one macro, two language versions - the active one is what the bind sends
            variantButtons = new ShadButton[macros[activeMacro].Variants.Length];
            for (int v = 0; v < variantButtons.Length; v++)
            {
                int which = v;
                ShadButton vb = Kit.Button(pn, macros[activeMacro].Variants[v].Name, KitButton.Text,
                                           Kit.Right(btnTemplate) + Kit.Gap12, MsgFootY, 0);
                vb.Click += delegate { SelectVariant(which); };
                variantButtons[v] = vb;
            }
            RefreshVariantButtons();
            RefreshMacroChips();       // lays the chips out and repaints the versions (see PaintVariantChips)
        }
    }
}
