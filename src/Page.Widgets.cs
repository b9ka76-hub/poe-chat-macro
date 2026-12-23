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
//
// LAYOUT. One long column ran off the bottom of the window: the transparency row was below the fold and the
// scale, the character name and the reset-position row had nowhere to go (the owner, 2026-12-23). So the page
// takes the shape the Settings page has had since the redesign (Page.Settings.cs:39-87): a NavList of named
// sections on the left, one section panel shown at a time on the right, each with its own scroll bar. Three
// sections - Оверлей / Лента / Окно. Nothing moved between controls: every handler, every field and every
// read of shellCfg below is the one that was here, only its parent and its coordinates changed.
//
// Coordinates inside a section are relative to its panel, exactly as the Settings sections are: x runs
// 0..Kit.SectionW and the first row starts at Kit.PadY. Controls whose right edge is the section's are
// collected per section and stepped left of the scroll bar when one appears (SealWidgetSection, the same
// arithmetic as PinPartyRight in Page.SettingsMore.cs:320).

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

        // Two fields that are wider than a numeric: the channel drop-down has to hold "Global" with its
        // chevron, the name box a full character name.
        private const int ChannelW = 140;
        private const int CharNameW = 180;

        // The section list, in the order the owner reads it: the switch first, then what the feed shows,
        // then the window itself.
        private static readonly string[] WidgetSections = { "Оверлей", "Лента", "Окно" };

        private NavList widgetsNav;
        private Panel[] widgetPanels;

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

        private void BuildWidgetsPage(Panel page)
        {
            ReadWidgetSettings(shellCfg);

            widgetsNav = Kit.Nav(page, WidgetSections, Kit.NavX, Kit.PadY, Kit.NavW);

            // The 1 px rule between the list and the section, as tall as the list (Page.Settings.cs:44).
            var rule = new Panel
            {
                Bounds = new Rectangle(Kit.SectionX - Kit.Gap16, Kit.PadY, 1, WidgetSections.Length * Kit.RowH),
                BackColor = Theme.P.Line
            };
            page.Controls.Add(rule);

            widgetPanels = new Panel[WidgetSections.Length];
            for (int i = 0; i < WidgetSections.Length; i++)
            {
                var p = new Panel
                {
                    Bounds = new Rectangle(Kit.SectionX, 0, Kit.SectionW, Kit.PageH),
                    BackColor = Color.Transparent,
                    Visible = false
                };
                page.Controls.Add(p);
                widgetPanels[i] = p;
            }
            BuildWidgetsOverlay(widgetPanels[0]);
            BuildWidgetsFeed(widgetPanels[1]);
            BuildWidgetsWindow(widgetPanels[2]);

            widgetsNav.SelectedChanged += delegate { ShowWidgetSection(widgetsNav.SelectedIndex); };
            int start = DebugStartWidgetSection();
            if (start > 0 && start < WidgetSections.Length) widgetsNav.SelectedIndex = start;
            ShowWidgetSection(widgetsNav.SelectedIndex);

            // A profile load rebuilds the page, but the switch can also be flipped from elsewhere while
            // the page is alive (OnShown, a hotkey, the host itself): re-read it then.
            SettingsLoaded += delegate { ShowWidgets(); };
        }

        private void ShowWidgetSection(int idx)
        {
            for (int i = 0; i < widgetPanels.Length; i++) widgetPanels[i].Visible = i == idx;
        }

        // Dev aid for the screenshot harness, the twin of Page.Settings.cs' DebugStartSection:
        // POE_WIDGETS_SECTION=<n> opens Widgets on section n. Harmless when unset - then the page opens
        // on the switch, which is what a new owner needs first.
        private static int DebugStartWidgetSection()
        {
            int n;
            string v = Environment.GetEnvironmentVariable("POE_WIDGETS_SECTION");
            return int.TryParse(v, out n) ? n : 0;
        }

        // A section is finished the way Party and screen is: its own themed bar, measured against its own
        // children (never the page - docs/REDESIGN.md section 5), and the controls that end on the section's
        // right edge stepped left of the bar's column if the bar is needed. All three sections fit their
        // 398 px today, so the bar stays hidden and nothing moves; a row added later cannot push a control
        // out of reach.
        private static ShadScroll SealWidgetSection(Panel s, Control[] pinned)
        {
            ShadScroll bar = Ui.Scroll(s);
            bar.AfterLayoutMeasured(Kit.PadY);
            int edge = SectionEdge(bar);
            if (pinned == null) return bar;
            foreach (Control c in pinned) c.Left = edge - c.Width;
            return bar;
        }

        // The edge a section's right-hand controls end on: left of the bar's own column while the bar
        // is needed, the section's own edge while it is not. A control that SPANS the section (the
        // learned well) takes this as its WIDTH; a control pinned to the right takes it as its right.
        private static int SectionEdge(ShadScroll bar)
        {
            return ShadScroll.Needed(bar.ContentHeight, bar.ViewHeight) ? bar.Left - Kit.Gap4 : Kit.SectionW;
        }

        // ------------------------------------------------------------------ Оверлей

        private void BuildWidgetsOverlay(Panel s)
        {
            int x = 0;
            int y = Kit.PadY;

            // ---- the switch, and the one thing a new owner has to be told about his game's own settings.
            chkOverlayWidgets = Kit.Check(s, "Show the overlay over the game chat", x, y);
            chkOverlayWidgets.Checked = overlayOn;
            // The ONE box for this switch now: SetOverlayOn syncs whatever `chkOverlay` points at,
            // and there is no second box on the settings page to disagree with it.
            chkOverlay = chkOverlayWidgets;
            chkOverlayWidgets.CheckedChanged += delegate
            {
                if (chkOverlayWidgets.Checked != overlayOn) SetOverlayOn(chkOverlayWidgets.Checked);
            };
            y += Kit.RowH + Kit.Gap4;

            // The notes are narrower than they were (a section is 380 px, not the page's 528), so each one
            // is given the height its own text needs at that width instead of a hand-counted line count.
            const string chatSetup = "Чтобы оверлей лёг ровно на чат, в настройках интерфейса игры поставь "
                                   + "Chat Box Height в минимум и Chat Font Size = Small.";
            Kit.Note(s, chatSetup, x, y, Kit.SectionW, Kit.NoteHeight(chatSetup, Kit.SectionW));
            y += Kit.NoteHeight(chatSetup, Kit.SectionW) + Kit.Gap12;

            // The party block cannot be seen without selling: it needs a round with somebody invited
            // and a calibrated panel. This puts a standing example on screen so he can place it,
            // judge the glass and check his calibration with nobody in the party.
            // The caption says what the NEXT press will do, and the button is LIT while the example
            // is standing - he switched it on, could not tell from the page that he had, and then
            // read the widened, anchored overlay as a broken window stuck in a strange mode. Sized
            // for the WIDER of the two captions, because the kit sizes a button once, for the caption
            // it was built with: built while the example was on, the button was too narrow to say
            // «Показать пример» afterwards and clipped its own word.
            int demoW = Math.Max(Kit.ButtonW(PayDemoOff, KitButton.Quiet),
                                 Kit.ButtonW(PayDemoOnText, KitButton.Quiet));
            var btnPayDemo = Kit.Button(s, PayDemoCaption(PayDemoOn), KitButton.Quiet, x, y, demoW);
            btnPayDemo.Variant = PayDemoVariant(PayDemoOn);
            btnPayDemo.Click += delegate
            {
                SetPayDemo(!PayDemoOn);
                btnPayDemo.Text = PayDemoCaption(PayDemoOn);
                btnPayDemo.Variant = PayDemoVariant(PayDemoOn);
                btnPayDemo.Invalidate();
            };
            y += Kit.RowH + Kit.Gap4;

            const string demoNote = "Пока пример показан, оверлей шире обычного и строки стоят "
                                  + "напротив панели пати - окно в этом режиме не перетаскивается, "
                                  + "это не поломка. Убери пример - и оверлей снова обычный. "
                                  + "Пример строк оплаты напротив панели пати - выдуманные покупатели, "
                                  + "твоя цена. Ничего не записывается. Нужен включённый оверлей и "
                                  + "кнопка \"Calibrate the party panel\" - она в Settings -> Party and "
                                  + "screen, самая первая, НАД передачей пати (не путай с \"Calibrate "
                                  + "invites\" ниже). Без неё строки не встанут напротив портретов.";
            Kit.Note(s, demoNote, x, y, Kit.SectionW, Kit.NoteHeight(demoNote, Kit.SectionW));

            SealWidgetSection(s, null);
        }

        // ---- the standing example's own switch, in one place ------------------------------------
        //
        // A toggle whose button looks identical in both states is a toggle he cannot read, and this
        // one changes the SHAPE of the overlay: with the example up the window is the union of the
        // feed and the list, and the list is anchored to the game's party panel, so a drag of it
        // comes back where it was (OverlayHost.Place / AfterGesture - that anchoring is correct and
        // is not touched here). He pressed it, could not tell, and reported a broken overlay.
        //
        // Named here rather than written twice at the use site so the caption the button is SIZED
        // for and the caption it later SAYS can never be two different strings.

        /// <summary>What the button says while the example is not up: what pressing it will do.</summary>
        internal const string PayDemoOff = "Показать пример";

        /// <summary>And what it says while the example IS up - again what pressing it will do, which
        /// is also the only wording that tells him the mode is on at all.</summary>
        internal const string PayDemoOnText = "Убрать пример";

        /// <summary>The caption for a state. One function, so the build and the click agree.</summary>
        internal static string PayDemoCaption(bool on)
        {
            return on ? PayDemoOnText : PayDemoOff;
        }

        /// <summary>Lit while the example is up. Primary is this kit's LIT lever (Controls.cs:64),
        /// so the mode is legible without reading the caption - the cheap second signal.</summary>
        internal static ShadVariant PayDemoVariant(bool on)
        {
            return on ? ShadVariant.Primary : Kit.VariantOf(KitButton.Quiet);
        }

        // ------------------------------------------------------------------ Лента

        private void BuildWidgetsFeed(Panel s)
        {
            int x = 0;
            int fieldX = Kit.SectionW - ChannelW;
            int y = Kit.PadY;

            // ---- the four check boxes of the brief, in its own order, and the two bulk buttons.
            Kit.Head(s, "What the feed shows", x, y);
            y += Kit.HeadH + Kit.Gap4;

            chkFeedMine = FilterCheck(s, "My own lines, any channel", x, ref y, feedFilter.Mine);
            chkFeedOut = FilterCheck(s, "My whispers out (@To)", x, ref y, feedFilter.WhispersOut);
            chkFeedIn = FilterCheck(s, "Whispers to me (@From)", x, ref y, feedFilter.WhispersIn);
            chkFeedOthers = FilterCheck(s, "Everybody else in the channel below", x, ref y, feedFilter.Others);

            chkFeedMine.CheckedChanged += delegate { SetFilter(feedFilter.WithMine(chkFeedMine.Checked)); };
            chkFeedOut.CheckedChanged += delegate { SetFilter(feedFilter.WithWhispersOut(chkFeedOut.Checked)); };
            chkFeedIn.CheckedChanged += delegate { SetFilter(feedFilter.WithWhispersIn(chkFeedIn.Checked)); };
            chkFeedOthers.CheckedChanged += delegate { SetFilter(feedFilter.WithOthers(chkFeedOthers.Checked)); };

            int allW = Kit.ButtonW("All on", KitButton.Quiet);
            ShadButton allOn = Kit.Button(s, "All on", KitButton.Quiet, x, y, allW);
            allOn.Click += delegate { SetFilter(FeedFilter.AllOn(feedFilter.OthersChannel)); ShowFilter(); };
            ShadButton allOff = Kit.Button(s, "All off", KitButton.Text, x + allW + Kit.Gap8, y,
                                           Kit.ButtonW("All off", KitButton.Text));
            allOff.Click += delegate { SetFilter(FeedFilter.AllOff(feedFilter.OthersChannel)); ShowFilter(); };
            y += Kit.FormPitch;

            // The bubble hangs off the CAPTION, not the field: a field that ends on the section's right edge
            // has no room after it for the badge, and Kit.Help would put it past the edge (the Settings page
            // does the same with the steps pane, Page.Settings.cs:153).
            Label chanCap = Kit.Caption(s, "Channel for everybody else", x, y);
            selFeedChannel = Kit.Select(s, fieldX, y, ChannelW, null);
            selFeedChannel.SetItems(FeedChannels);
            selFeedChannel.SelectedItem = feedFilter.OthersChannel == FeedChannel.Global ? "Global" : "Trade";
            selFeedChannel.SelectedChanged += delegate
            {
                FeedChannel pick = selFeedChannel.SelectedItem == "Global" ? FeedChannel.Global : FeedChannel.Trade;
                SetFilter(feedFilter.WithOthersChannel(pick));
            };
            Kit.Help(s, chanCap,
                "Глобал - пожарный шланг: порядка пятнадцати строк в минуту. "
                + "Трейд спокойнее. Галочка выше включает эти чужие строки, "
                + "этот выбор говорит, из какого они канала.", 440);
            y += Kit.FormPitch + Kit.Gap8;

            // ---- what the overlay has been taught, and the click that takes it back (O23). It lives with
            // the feed and not with the window: a taught word changes how a LINE is classified, which is
            // what this section is about.
            Kit.Head(s, "Learned", x, y);
            y += Kit.HeadH + Kit.Gap4;

            taughtWell = new ShadCard
            {
                Location = new Point(x, y),
                Size = new Size(Kit.SectionW, TaughtRowsVisible * Kit.RowH),
                DrawBorder = true
            };
            s.Controls.Add(taughtWell);
            lblTaughtEmpty = Kit.Note(taughtWell, TaughtEmptyNote, Kit.Gap8, 0,
                                      taughtWell.Width - 2 * Kit.Gap8, Kit.RowH);
            lblTaughtEmpty.ForeColor = Theme.P.Faint;
            y = Kit.Bottom(taughtWell) + Kit.Gap4;
            ShowTaught();

            // The bar belongs to the SECTION, never to the page (docs/REDESIGN.md section 5). ShowTaught
            // re-measures it, because a row added to the well is what makes the section outgrow its 398 px.
            widgetsScroll = SealWidgetSection(s, new Control[] { selFeedChannel });

            // The well SPANS the section, so it ends on the sealed edge like the pinned field does -
            // and everything inside it is measured off its width: the empty note here, and every row
            // ShowTaught lays out (a row is as wide as the well, so a well left at Kit.SectionW clips
            // the note today and clips the first learned word the moment one exists).
            int wellEdge = SectionEdge(widgetsScroll);
            if (taughtWell.Width != wellEdge)
            {
                taughtWell.Width = wellEdge;
                lblTaughtEmpty.Width = wellEdge - 2 * Kit.Gap8;
                ShowTaught();
            }
        }

        // ------------------------------------------------------------------ Окно

        // Transparency, the feed's text size, the character name and "сброс позиции" - the four rows the one
        // long column had pushed off the bottom of the window. The name belongs here and not with the filters:
        // it is what tells the overlay which lines in the chat are his.
        private void BuildWidgetsWindow(Panel s)
        {
            Settings cfg = shellCfg;
            int x = 0;
            int fieldX = Kit.SectionW - Kit.FieldW;
            int y = Kit.PadY;

            Kit.Caption(s, "Transparency (100 = solid)", x, y);
            numGlass = Kit.Numeric(s, fieldX, y, Kit.FieldW, GlassMin, GlassMax, 5);
            numGlass.Value = overlayGlass;
            numGlass.ValueChanged += delegate { overlayGlass = numGlass.Value; PushGlassAndScale(); };
            y += Kit.FormPitch;

            // Three steps, not a free percent (O7): on an "awkward" percent the Cyrillic descenders of
            // «у р ц щ» are cut, and he finds that with his eyes. WidgetsPageTests measures the face's own
            // ink box against each step's row - and against a row one pixel shorter, which must not fit.
            Control sizeCaption = Kit.Caption(s, "Feed text size", x, y);
            y = Kit.Bottom(sizeCaption) + Kit.Gap4;
            // On its own row, not against the right edge: three captions in a track are wider than a field,
            // and with its help bubble beside it the row would end under the scrollbar's column.
            segFeedSize = Kit.Segmented(s, FeedSizeNames, x, y);
            segFeedSize.SelectedIndex = FeedSizeIndex(overlayScale);
            segFeedSize.SelectedChanged += delegate
            {
                int pick = FeedSizePercent(segFeedSize.SelectedIndex);
                if (pick == overlayScale) return;
                overlayScale = pick;
                PushGlassAndScale();
            };
            Kit.Help(s, segFeedSize,
                "Три шага, как в брифе: Small 8 pt, Medium 9 pt, Large 10.5 pt. "
                + "Свободного процента больше нет - на \"неудобном\" проценте "
                + "хвосты у, р, ц, щ режутся.", 420);
            y += Kit.FormPitch;

            // The bubble on the caption, for the reason given in BuildWidgetsFeed.
            Label nameCap = Kit.Caption(s, "Character name", x, y);
            inpCharName = Kit.Input(s, Kit.SectionW - CharNameW, y, CharNameW, "as the game spells it");
            inpCharName.Text = cfg != null && cfg.CharacterName != null ? cfg.CharacterName : characterName;
            inpCharName.Inner.TextChanged += delegate { characterName = inpCharName.Text.Trim(); RefreshOverlay(); };
            Kit.Help(s, nameCap,
                "Оверлею это нужно, чтобы отличить твои собственные строки от "
                + "чужих. Программа дозаполняет имя сама, когда узнаёт в чате "
                + "строку, которую только что напечатала.", 440);
            y += Kit.FormPitch;

            int resetW = Kit.ButtonW("Reset position", KitButton.Quiet);
            ShadButton reset = Kit.Button(s, "Reset position", KitButton.Quiet, x, y, resetW);
            reset.Click += delegate { ResetOverlayPlace(); };
            Kit.Help(s, reset,
                "Возвращает окно на чат игры: x 160-701, y 560-829 - чат при "
                + "минимальной высоте и мелком шрифте.", 420);

            SealWidgetSection(s, new Control[] { numGlass, inpCharName });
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
            overlayGlass = Settings.Clamp(cfg.OverlayGlass, GlassMin, GlassMax, 100);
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

        // The controls, re-read from what the form holds. Since ShadCheck.Checked raises its event,
        // these writes CAN fire the four handlers - but they do not, and the reason is the ORDER, not
        // a guard: every caller writes feedFilter first and calls this second, so the values already
        // agree and Checked's change-only setter raises nothing. (An earlier comment here claimed the
        // handlers carry an "is it already this?" test. They do not - that guard is on the overlay
        // switch.) A caller that reverses the order stays safe but wasteful: each handler would write
        // feedFilter back to an equal value and refresh the overlay once. Keep writing feedFilter first.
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

        // Reload BEFORE Refresh: Refresh only redraws the strip and the player list, and the ROWS are
        // what a tick box changes. Without the Reload a box he unticked took effect only when the next
        // chat line happened to arrive.
        private void RefreshOverlay()
        {
            if (overlay == null || !overlay.Open) return;
            overlay.Reload();
            overlay.Refresh();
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
