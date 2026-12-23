// The Widgets page: the overlay's own switch and everything about it that is not a drag of the window.
// Contract: handoff/OVERLAY-BRIEF.md section 1 point 6 and the last line of phase 2 - "вкл/выкл оверлея,
// фильтры по умолчанию, канал, имя персонажа, сброс позиции".
//
// Owned by the Widgets agent: this file, the page's registration in Shell.cs, and the profile fields in
// Program.cs' Settings. Nothing here decides anything about a whisper: the four check boxes say what the
// overlay DRAWS (FeedFilter, src/OverlayModel.cs), the engine never sees them.
//
// Every value is read from shellCfg when the page is built - a profile load rebuilds the pages, so that is
// also how a load reaches these controls - and is set BEFORE its handler is attached, so building the page
// opens no window and writes no profile.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm
    {
        // ---------------------------------------------------------------- what the page keeps
        //
        // The filter the overlay paints with. Everything on, Trade for (d): that is what the window has
        // drawn since it existed, so an old profile keeps looking exactly as it does today.
        private FeedFilter feedFilter = FeedFilter.AllOn();

        // How solid the window is (percent; 100 = solid) and how big the feed's text is (percent of the
        // normal size). Both are pushed into the window itself - see PushGlassAndScale.
        private int overlayGlass = 100;
        private int overlayScale = 100;

        internal FeedFilter FeedFilterNow { get { return feedFilter; } }
        internal int OverlayGlass { get { return overlayGlass; } }
        internal int OverlayScale { get { return overlayScale; } }

        public const int GlassMin = 20, GlassMax = 100;     // below 20 % the feed cannot be read at all

        // Kept as the OUTER bounds a profile's percent is clamped to (Settings.NormaliseInvite): a file
        // written when this was a free 70-200 % box still loads, and is then snapped to the nearest step.
        public const int ScaleMin = 70, ScaleMax = 200;

        // The three steps of amendment O7/O22 (D2): 8 / 9 / 10.5 pt on 16 / 18 / 21 px rows. The window
        // scales ONE number - a percent of the feed's normal 9 pt - so the steps are stored as the percent
        // that lands exactly on each point size: 8/9 = 89 %, 9/9 = 100 %, 10.5/9 = 117 %. The font is what
        // O7 is about ("a step that clips is dropped, not squeezed"), so the font is what the percent is
        // chosen for; the Large row comes out 21 px, not the amendment's 20, until the window takes a step
        // instead of a percent (OverlayWindow.SetScale is another file - see `needs` in the report).
        public const int ScaleSmall = 89, ScaleMedium = 100, ScaleLarge = 117;

        internal static readonly string[] FeedSizeNames = { "Small", "Medium", "Large" };
        private static readonly int[] FeedSizePercents = { ScaleSmall, ScaleMedium, ScaleLarge };
        private static readonly float[] FeedSizePoints = { 8f, 9f, 10.5f };

        /// <summary>The percent a step is drawn at; anything outside the three steps is Medium.</summary>
        internal static int FeedSizePercent(int index)
        {
            return index < 0 || index >= FeedSizePercents.Length ? ScaleMedium : FeedSizePercents[index];
        }

        /// <summary>The step a saved percent belongs to: the nearest one, so a 150 % from the free-percent
        /// box reads as Large instead of being thrown away. A 0 (never set) is Medium.</summary>
        internal static int FeedSizeIndex(int percent)
        {
            if (percent <= 0) return 1;
            int best = 1, bestGap = int.MaxValue;
            for (int i = 0; i < FeedSizePercents.Length; i++)
            {
                int gap = Math.Abs(FeedSizePercents[i] - percent);
                if (gap >= bestGap) continue;
                bestGap = gap;
                best = i;
            }
            return best;
        }

        /// <summary>The point size the feed is drawn at on a step (D2: 8 / 9 / 10.5).</summary>
        internal static float FeedSizePt(int index)
        {
            return index < 0 || index >= FeedSizePoints.Length ? 9f : FeedSizePoints[index];
        }

        /// <summary>One feed row at a step, in pixels - the same arithmetic OverlayWindow.ScaledLineH does.</summary>
        internal static int FeedSizeRow(int index)
        {
            int h = Kit.LineH * FeedSizePercent(index) / 100;
            return h < 8 ? 8 : h;
        }

        private ShadCheck chkOverlayWidgets;
        private ShadCheck chkFeedMine, chkFeedOut, chkFeedIn, chkFeedOthers;
        private ShadSelect selFeedChannel;
        private ShadNumeric numGlass;
        private ShadSegmented segFeedSize;
        private ShadInput inpCharName;

        private static readonly string[] FeedChannels = { "Trade", "Global" };

        // ---------------------------------------------------------------- what he has taught the parser
        //
        // Ф4 point "отмена" and amendment O23. The layer itself is this form's: the overlay teaches a word,
        // this page lists what was taught and takes any of it back in ONE click. An unwise word that cannot
        // be removed is a classifier spoiled for good, so the row's button does the whole undo itself - no
        // dialog, no second press.
        internal const string TaughtEmptyNote = "Здесь появятся слова, которым ты научил разбор в оверлее.";
        public const int TaughtRowsVisible = 4;                  // O23: "at least four rows are visible"

        private TaughtEntry[] taughtLayer = new TaughtEntry[0];
        private ShadCard taughtWell;
        private Label lblTaughtEmpty;
        private ShadScroll widgetsScroll;

        /// <summary>The layer, by copy: what the classifier is to check before the model (Ф4).</summary>
        internal TaughtEntry[] TaughtLayerNow { get { return (TaughtEntry[])taughtLayer.Clone(); } }

        /// <summary>The layer as a profile stores it. CaptureSettings has one line to add for it - see the
        /// report's `needs`; until it does, a taught word lives for the session only.</summary>
        internal TaughtRecord[] TaughtSaved { get { return Taught.Save(taughtLayer); } }

        /// <summary>Teach one word or pair. Returns what the layer did with it (already there / the other
        /// side was taught before), which is what the overlay tells him.</summary>
        internal TaughtAdd TeachWord(TaughtEntry entry)
        {
            TaughtAdd outcome;
            taughtLayer = Taught.Add(taughtLayer, entry, out outcome);
            if (outcome == TaughtAdd.Added)
            {
                J(Journal.App, "taught " + TaughtSideWord(entry.Side) + " (" + taughtLayer.Length + " in all)");
                ShowTaught();
                SaveQuietly();
            }
            return outcome;
        }

        /// <summary>Take one taught word back - the whole undo, in one call, for one click.</summary>
        internal bool UntaughtWord(TaughtEntry entry)
        {
            int was = taughtLayer.Length;
            taughtLayer = Taught.Remove(taughtLayer, entry);
            if (taughtLayer.Length == was) return false;
            J(Journal.App, "taught word taken back (" + taughtLayer.Length + " left)");
            ShowTaught();
            SaveQuietly();
            return true;
        }

        /// <summary>His own word for a side, as the rows and the journal say it.</summary>
        private static string TaughtSideWord(TaughtSide side)
        {
            if (side == TaughtSide.Buy) return "покупает";
            if (side == TaughtSide.Junk) return "мусор";
            if (side == TaughtSide.Thanks) return "спасибо";
            return "продаёт мне";
        }

        // The pane, rebuilt from the layer: a row a word, its side beside it, and an Undo button that
        // removes exactly that row. Rebuilt whole, because a list that keeps stale rows is the same bug
        // as a check box nothing reads.
        private void ShowTaught()
        {
            if (taughtWell == null) return;
            var old = new List<Control>();
            foreach (Control c in taughtWell.Controls) if (c != lblTaughtEmpty) old.Add(c);
            foreach (Control c in old) { taughtWell.Controls.Remove(c); c.Dispose(); }

            lblTaughtEmpty.Visible = taughtLayer.Length == 0;
            int undoW = Kit.ButtonW("Undo", KitButton.Text);
            int y = 0;
            for (int i = 0; i < taughtLayer.Length; i++)
            {
                TaughtEntry e = taughtLayer[i];
                Kit.Value(taughtWell, e.Words + "  -  " + TaughtSideWord(e.Side), Kit.Gap8, y,
                          taughtWell.Width - undoW - 3 * Kit.Gap8);
                ShadButton undo = Kit.Button(taughtWell, "Undo", KitButton.Text,
                                             taughtWell.Width - undoW - Kit.Gap8, y, undoW);
                TaughtEntry mine = e;                       // the row's own entry, not the loop's variable
                undo.Click += delegate { UntaughtWord(mine); };
                y += Kit.RowH;
            }
            taughtWell.Height = Math.Max(TaughtRowsVisible, taughtLayer.Length) * Kit.RowH;
            if (widgetsScroll != null) widgetsScroll.AfterLayoutMeasured(Kit.PadY);
        }

        // ---------------------------------------------------------------- the page

        private void BuildWidgetsPage(Panel host)
        {
            Settings cfg = shellCfg;
            ReadWidgetSettings(cfg);

            // ONE section, filling the page, that scrolls INSIDE itself - a page never scrolls as a whole
            // (REDESIGN.md section 5, amendment O21). The page outgrew its 398 px when the four filters
            // landed: the channel, the window's own settings, the name and Reset position were all drawn
            // where no bar could reach them, which is why he said the Widgets page had run out of room.
            Panel page = new Panel
            {
                Location = new Point(0, 0),
                Size = new Size(Kit.ClientW, Kit.PageH),
                BackColor = Color.Transparent
            };
            host.Controls.Add(page);

            int x = Kit.PadX;
            int fieldX = Kit.PadX + 300;
            // Everything that spans the section stops short of the bar's own column, or the bar draws over
            // its right edge the moment the section is taller than the page (WiringTests "Nothing clips").
            int contentW = Kit.ClientW - 2 * Kit.PadX - Ui.ScrollbarW;
            int y = Kit.PadY;

            // ---- the switch, and the one thing a new owner has to be told about his game's own settings.
            chkOverlayWidgets = Kit.Check(page, "Show the overlay over the game chat", x, y);
            chkOverlayWidgets.Checked = overlayOn;
            // The ONE box for this switch now: SetOverlayOn syncs whatever `chkOverlay` points at,
            // and there is no second box on the settings page to disagree with it.
            chkOverlay = chkOverlayWidgets;
            chkOverlayWidgets.CheckedChanged += delegate
            {
                if (chkOverlayWidgets.Checked != overlayOn) SetOverlayOn(chkOverlayWidgets.Checked);
            };
            y += Kit.RowH + Kit.Gap4;

            Kit.Note(page, "Чтобы оверлей лёг ровно на чат, в настройках интерфейса игры поставь "
                         + "Chat Box Height в минимум и Chat Font Size = Small.",
                     x, y, contentW, 2 * Kit.LineH);
            y += 2 * Kit.LineH + Kit.Gap12;

            // The party block cannot be seen without selling: it needs a round with somebody invited
            // and a calibrated panel. This puts a standing example on screen so he can place it,
            // judge the glass and check his calibration with nobody in the party.
            var btnPayDemo = Kit.Button(page, PayDemoOn ? "Убрать пример" : "Показать пример", KitButton.Quiet, x, y, 0);
            btnPayDemo.Click += delegate
            {
                SetPayDemo(!PayDemoOn);
                btnPayDemo.Text = PayDemoOn ? "Убрать пример" : "Показать пример";
            };
            y += Kit.RowH + Kit.Gap4;

            Kit.Note(page, "Пример строк оплаты напротив панели пати - выдуманные покупатели, "
                         + "твоя цена. Ничего не записывается. Нужен оверлей включённым и "
                         + "нажатая Calibrate, иначе строки не встанут напротив портретов.",
                     x, y, contentW, 3 * Kit.LineH);
            y += 3 * Kit.LineH + Kit.Gap12;

            // ---- the four check boxes of the brief, in its own order, and the two bulk buttons.
            Kit.Head(page, "What the feed shows", x, y);
            y += Kit.HeadH + Kit.Gap4;

            chkFeedMine = FilterCheck(page, "My own lines, any channel", x, ref y, feedFilter.Mine);
            chkFeedOut = FilterCheck(page, "My whispers out (@To)", x, ref y, feedFilter.WhispersOut);
            chkFeedIn = FilterCheck(page, "Whispers to me (@From)", x, ref y, feedFilter.WhispersIn);
            chkFeedOthers = FilterCheck(page, "Everybody else in the channel below", x, ref y, feedFilter.Others);

            chkFeedMine.CheckedChanged += delegate { SetFilter(feedFilter.WithMine(chkFeedMine.Checked)); };
            chkFeedOut.CheckedChanged += delegate { SetFilter(feedFilter.WithWhispersOut(chkFeedOut.Checked)); };
            chkFeedIn.CheckedChanged += delegate { SetFilter(feedFilter.WithWhispersIn(chkFeedIn.Checked)); };
            chkFeedOthers.CheckedChanged += delegate { SetFilter(feedFilter.WithOthers(chkFeedOthers.Checked)); };

            int allW = Kit.ButtonW("All on", KitButton.Quiet);
            ShadButton allOn = Kit.Button(page, "All on", KitButton.Quiet, x, y, allW);
            allOn.Click += delegate { SetFilter(FeedFilter.AllOn(feedFilter.OthersChannel)); ShowFilter(); };
            ShadButton allOff = Kit.Button(page, "All off", KitButton.Text, x + allW + Kit.Gap8, y,
                                           Kit.ButtonW("All off", KitButton.Text));
            allOff.Click += delegate { SetFilter(FeedFilter.AllOff(feedFilter.OthersChannel)); ShowFilter(); };
            y += Kit.FormPitch;

            Kit.Caption(page, "Channel for everybody else", x, y);
            selFeedChannel = Kit.Select(page, fieldX, y, 140, null);
            selFeedChannel.SetItems(FeedChannels);
            selFeedChannel.SelectedItem = feedFilter.OthersChannel == FeedChannel.Global ? "Global" : "Trade";
            selFeedChannel.SelectedChanged += delegate
            {
                FeedChannel pick = selFeedChannel.SelectedItem == "Global" ? FeedChannel.Global : FeedChannel.Trade;
                SetFilter(feedFilter.WithOthersChannel(pick));
            };
            Kit.Help(page, selFeedChannel,
                "Глобал - пожарный шланг: порядка пятнадцати строк в минуту. "
                + "Трейд спокойнее. Галочка выше включает эти чужие строки, "
                + "этот выбор говорит, из какого они канала.", 440);
            y += Kit.FormPitch + Kit.Gap8;

            // ---- how the window itself looks.
            Kit.Head(page, "The window", x, y);
            y += Kit.HeadH + Kit.Gap4;

            Kit.Caption(page, "Transparency (100 = solid)", x, y);
            numGlass = Kit.Numeric(page, fieldX, y, Kit.FieldW, GlassMin, GlassMax, 5);
            numGlass.Value = overlayGlass;
            numGlass.ValueChanged += delegate { overlayGlass = numGlass.Value; PushGlassAndScale(); };
            y += Kit.FormPitch;

            // Three steps, not a free percent (O7): on an "awkward" percent the Cyrillic descenders of
            // «у р ц щ» are cut, and he finds that with his eyes. WidgetsPageTests measures the face's own
            // ink box against each step's row - and against a row one pixel shorter, which must not fit.
            Control sizeCaption = Kit.Caption(page, "Feed text size", x, y);
            y = Kit.Bottom(sizeCaption) + Kit.Gap4;
            // On its own row, not against the right edge: three captions in a track are wider than a field,
            // and with its help bubble beside it the row would end under the scrollbar's column.
            segFeedSize = Kit.Segmented(page, FeedSizeNames, x, y);
            segFeedSize.SelectedIndex = FeedSizeIndex(overlayScale);
            segFeedSize.SelectedChanged += delegate
            {
                int pick = FeedSizePercent(segFeedSize.SelectedIndex);
                if (pick == overlayScale) return;
                overlayScale = pick;
                PushGlassAndScale();
            };
            Kit.Help(page, segFeedSize,
                "Три шага, как в брифе: Small 8 pt, Medium 9 pt, Large 10.5 pt. "
                + "Свободного процента больше нет - на \"неудобном\" проценте "
                + "хвосты у, р, ц, щ режутся.", 420);
            y += Kit.FormPitch;

            Kit.Caption(page, "Character name", x, y);
            inpCharName = Kit.Input(page, fieldX, y, 180, "as the game spells it");
            inpCharName.Text = cfg != null && cfg.CharacterName != null ? cfg.CharacterName : characterName;
            inpCharName.Inner.TextChanged += delegate { characterName = inpCharName.Text.Trim(); RefreshOverlay(); };
            Kit.Help(page, inpCharName,
                "Оверлею это нужно, чтобы отличить твои собственные строки от "
                + "чужих. Программа дозаполняет имя сама, когда узнаёт в чате "
                + "строку, которую только что напечатала.", 440);
            y += Kit.FormPitch;

            int resetW = Kit.ButtonW("Reset position", KitButton.Quiet);
            ShadButton reset = Kit.Button(page, "Reset position", KitButton.Quiet, x, y, resetW);
            reset.Click += delegate { ResetOverlayPlace(); };
            Kit.Help(page, reset,
                "Возвращает окно на чат игры: x 160-701, y 560-829 - чат при "
                + "минимальной высоте и мелком шрифте.", 420);
            y += Kit.FormPitch + Kit.Gap8;

            // ---- what the overlay has been taught, and the click that takes it back (O23).
            Kit.Head(page, "Learned", x, y);
            y += Kit.HeadH + Kit.Gap4;

            taughtWell = new ShadCard
            {
                Location = new Point(x, y),
                Size = new Size(contentW, TaughtRowsVisible * Kit.RowH),
                DrawBorder = true
            };
            page.Controls.Add(taughtWell);
            lblTaughtEmpty = Kit.Note(taughtWell, TaughtEmptyNote, Kit.Gap8, 0,
                                      taughtWell.Width - 2 * Kit.Gap8, Kit.RowH);
            lblTaughtEmpty.ForeColor = Theme.P.Faint;
            y = Kit.Bottom(taughtWell) + Kit.Gap4;
            ShowTaught();

            // The bar belongs to the SECTION, never to the page, and it is told the height the section
            // really has - the lowest child plus the page's own bottom gutter.
            widgetsScroll = Ui.Scroll(page);
            widgetsScroll.AfterLayoutMeasured(Kit.PadY);

            // A profile load rebuilds the page, but the switch can also be flipped from elsewhere while
            // the page is alive (OnShown, a hotkey, the host itself): re-read it then.
            SettingsLoaded += delegate { ShowWidgets(); };
        }

        // The profile into the form's fields. The four flags are stored INVERTED (Settings.FeedHide*), so a
        // profile saved before this page existed reads as "everything shown", which is what the window does
        // today; a zero glass or scale is "never set" and means 100.
        private void ReadWidgetSettings(Settings cfg)
        {
            if (cfg == null) return;
            FeedChannel others = cfg.FeedOthersGlobal ? FeedChannel.Global : FeedChannel.Trade;
            feedFilter = new FeedFilter(!cfg.FeedHideMine, !cfg.FeedHideWhispersOut,
                                        !cfg.FeedHideWhispersIn, !cfg.FeedHideOthers, others);
            overlayGlass = Settings.Clamp(cfg.OverlayGlass, GlassMin, GlassMax, 80);
            // Clamped to the outer bounds a free-percent profile could hold, then snapped onto a step.
            overlayScale = FeedSizePercent(FeedSizeIndex(Settings.Clamp(cfg.OverlayScale, ScaleMin, ScaleMax, 100)));
            taughtLayer = Taught.Load(TaughtRecordsOf(cfg));
        }

        // The taught layer out of a profile. Read by name, because the field it lives in belongs to another
        // agent's file this sprint (`Settings.Taught`, see the report's `needs`): with the field in, a load
        // brings his words back; without it, the layer starts empty and nothing throws.
        private static TaughtRecord[] TaughtRecordsOf(Settings cfg)
        {
            if (cfg == null) return new TaughtRecord[0];
            FieldInfo fi = typeof(Settings).GetField("Taught",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (fi == null || fi.FieldType != typeof(TaughtRecord[])) return new TaughtRecord[0];
            TaughtRecord[] rs = fi.GetValue(cfg) as TaughtRecord[];
            return rs ?? new TaughtRecord[0];
        }

        private ShadCheck FilterCheck(Panel page, string caption, int x, ref int y, bool on)
        {
            ShadCheck c = Kit.Check(page, caption, x, y);
            c.Checked = on;
            y += Kit.FormPitch;
            return c;
        }

        // ---------------------------------------------------------------- the one place a filter changes

        private void SetFilter(FeedFilter next)
        {
            if (next == null) return;
            feedFilter = next;
            RefreshOverlay();
        }

        // The controls, re-read from what the form holds. Handlers are guarded by the "is it already
        // this?" test above, so putting a value back here fires nothing that loops.
        private void ShowFilter()
        {
            if (chkFeedMine == null) return;
            chkFeedMine.Checked = feedFilter.Mine;
            chkFeedOut.Checked = feedFilter.WhispersOut;
            chkFeedIn.Checked = feedFilter.WhispersIn;
            chkFeedOthers.Checked = feedFilter.Others;
            if (selFeedChannel != null)
                selFeedChannel.SelectedItem = feedFilter.OthersChannel == FeedChannel.Global ? "Global" : "Trade";
        }

        /// <summary>The whole page, re-read from the form's own state. Called by SetOverlayOn and by the
        /// profile-load event, so the page never disagrees with the window it switches.</summary>
        internal void ShowWidgets()
        {
            if (chkOverlayWidgets != null && chkOverlayWidgets.Checked != overlayOn)
                chkOverlayWidgets.Checked = overlayOn;
            ShowFilter();
            if (numGlass != null && numGlass.Value != overlayGlass) numGlass.Value = overlayGlass;
            if (segFeedSize != null) segFeedSize.SelectedIndex = FeedSizeIndex(overlayScale);
            ShowTaught();
            if (inpCharName != null && inpCharName.Text != (characterName ?? ""))
                inpCharName.Text = characterName ?? "";
        }

        // ---------------------------------------------------------------- what the window is told

        private void RefreshOverlay()
        {
            if (overlay != null && overlay.Open) overlay.Refresh();
        }

        // Back onto the game's chat box, open or closed: a window he has dragged off his screen is a
        // window he cannot drag back.
        private void ResetOverlayPlace()
        {
            overlayBounds = OverlayChatWindow.Default();
            payOffset = Point.Empty;
            if (overlay != null && overlay.Open)
            {
                overlay.PayOffset = Point.Empty;
                if (overlay.Window != null) overlay.Window.SetFeed(overlayBounds);
                overlay.Refresh();
            }
            J(Journal.App, "overlay placed back on the chat box");
            SaveQuietly();
        }

        // The glass and the scale live in the window's own painter, which is another agent's file in this
        // sprint. Called by name so that this page compiles and works either way: with the painter's half
        // in, the window dims and the text grows; without it, the two numbers are kept in the profile and
        // nothing else happens. A missing method is not an error - a throwing one is, and is journaled.
        private void PushGlassAndScale()
        {
            if (overlay == null || !overlay.Open) return;
            object w = overlay.Window;
            CallWithInt(w, "SetGlass", overlayGlass);
            CallWithInt(w, "SetScale", overlayScale);
            RefreshOverlay();
        }

        private void CallWithInt(object target, string name, int value)
        {
            if (target == null) return;
            MethodInfo m = target.GetType().GetMethod(name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null, new Type[] { typeof(int) }, null);
            if (m == null) return;
            try { m.Invoke(target, new object[] { value }); }
            catch (Exception ex)
            {
                Exception real = ex is TargetInvocationException && ex.InnerException != null
                               ? ex.InnerException : ex;
                J(Journal.Error, "overlay " + name + "(" + value + "): "
                    + real.GetType().Name + ": " + real.Message);
            }
        }
    }
}
