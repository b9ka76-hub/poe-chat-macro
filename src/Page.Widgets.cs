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
        public const int ScaleMin = 70, ScaleMax = 200;

        private ShadCheck chkOverlayWidgets;
        private ShadCheck chkFeedMine, chkFeedOut, chkFeedIn, chkFeedOthers;
        private ShadSelect selFeedChannel;
        private ShadNumeric numGlass, numScale;
        private ShadInput inpCharName;

        private static readonly string[] FeedChannels = { "Trade", "Global" };

        // ---------------------------------------------------------------- the page

        private void BuildWidgetsPage(Panel page)
        {
            Settings cfg = shellCfg;
            ReadWidgetSettings(cfg);
            int x = Kit.PadX;
            int fieldX = Kit.PadX + 300;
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
                     x, y, Kit.ClientW - 2 * Kit.PadX, 2 * Kit.LineH);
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
                         + "твоя цена. Ничего не записывается. Нужен включённый оверлей и "
                         + "кнопка \"Calibrate the party panel\" - она в Settings -> Party and "
                         + "screen, самая первая, НАД передачей пати (не путай с \"Calibrate "
                         + "invites\" ниже). Без неё строки не встанут напротив портретов.",
                     x, y, Kit.ClientW - 2 * Kit.PadX, 3 * Kit.LineH);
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

            Kit.Caption(page, "Feed text size (%)", x, y);
            numScale = Kit.Numeric(page, fieldX, y, Kit.FieldW, ScaleMin, ScaleMax, 10);
            numScale.Value = overlayScale;
            numScale.ValueChanged += delegate { overlayScale = numScale.Value; PushGlassAndScale(); };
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
            overlayScale = Settings.Clamp(cfg.OverlayScale, ScaleMin, ScaleMax, 100);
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
            if (numScale != null && numScale.Value != overlayScale) numScale.Value = overlayScale;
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
