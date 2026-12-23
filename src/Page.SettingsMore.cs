// Settings sections Party and screen / Auto-invite / Telegram. Contract: docs/REDESIGN.md section 8 (Settings)
// and section 3 (the three screen buttons go through AfterSwitchToGame; lblScreen stays next to them and grows).
// Reference pixels: docs/redesign/mock/4-settings.png - these sections follow the grammar its Chat and timing
// section shows: labels on the left in Dim Medium, fields on the right edge, one 28 px row every 30 px.
//
// Each builder creates the controls it owns with Kit helpers, assigning the fields the legacy BuildAdvanced /
// BuildInvites assigned (gone since phase D), and wires them with the legacy handler code: the same calls and the same
// field reads, so nothing behaves differently. Every "?" text is the legacy one, verbatim; a helper sentence
// that used to sit under a control now opens its bubble. Coordinates are relative to the section panel
// (x 0..Kit.SectionW, first row at Kit.PadY). Page.Settings.cs calls the three builders.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm
    {
        // A wide field (a path, a key, a token, the model) starts here, past the longest label in front of one
        // ("Classifier model", 97 px) and a 16 px gap, so the wide fields of these sections share one left edge.
        private const int SettingsWideX = 112;
        // A runner's account is "Name#1234": about twenty characters, and still clear of its 188 px caption when
        // the section scrolls and the field steps left of the bar.
        private const int RunnerFieldW = 144;
        // The underpaid-buyer reminder sits on its caption's row too, and that caption is the widest of them
        // (155 px incl. the label's 2 px). With the bar out the row ends at 340, so 340 - 155 - Kit.Gap8 = 177 is
        // all the room there is: 176, the widest field that cannot touch its own caption.
        private const int RemindFieldW = 176;
        // The party line he types is a whole sentence, not a nick, and the field has to show its own default.
        // Measured 2026-12-23: "%лидер пати теперь {runner} - платим ему" inks 241 px in the box's own face
        // (IBM Plex Sans 9 pt) and a ShadInput insets 8 px each side, so the 144 px field showed
        // "%лидер пати теперь {г" and nothing more. On the caption's row there is no honest width for it: the
        // caption takes 94 px of the section's 380 and this section really does need its scroll bar, which
        // leaves 238. So it gets a row of its own, from the section's left edge to where the bar begins (340,
        // which is PinPartyRight's own edge with the bar out) - 324 px of text room for 241 px of text.
        private const int SayFieldW = 340;
        // How the screen note and the Telegram note wrap: the flags a Label draws a word-wrapped text with.
        private const TextFormatFlags NoteFlags =
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix;

        // Party and screen scrolls inside its own panel once it is taller than the page. Today it is not (it ends
        // near y 313 of 398, or 358 with the screen note at its longest), but the release window adds rows here.
        private ShadScroll partyScroll;
        // Its controls whose right edge is the section's: while the section scrolls, the bar takes a column at
        // that edge, and these step left of it instead of lying under the thumb.
        private readonly List<Control> partyPinned = new List<Control>();

        // The most Party slots the automatic handover can work with, and the same four
        // HandoverSettings.Ready refuses a fifth over ("мест в пати больше четырёх",
        // src\HandoverRun.cs): the game's party holds six, the sixth seat is the runner's, and he has to be
        // IN the party while the owner still is to be made its leader. Four buyers + the runner + him = six.
        // The two numbers are pinned to each other by a check in the suites, so neither can drift alone.
        private const int HandoverMaxSlots = 4;
        // What the section says after it has lowered the field. One sentence: what it did, and why. Built
        // from the number above, so the sentence cannot say four while the code sets something else.
        private static readonly string HandoverSlotsNote =
            "Поставил Party slots: " + HandoverMaxSlots + " - шестое место в пати нужно бегуну.";
        // Where that sentence is written. Empty until the box is ticked over a bigger number.
        private Label lblHandoverSlots;

        // The first missing row of 7.1, written where he presses: "" when nothing is missing, so an empty
        // line is "ready" and not "no idea".
        private Label lblHandoverMissing;
        internal const string HandoverMissingPrefix = "Не хватает: ";

        /// <summary>Re-read what the automatic handover still lacks and write it under the rows. Called by
        /// every control of the handover and by a profile load; no grab, no thread, no side effect.</summary>
        internal void ShowHandoverMissing()
        {
            if (lblHandoverMissing == null) return;
            string missing = "";
            if (autoHandover)
            {
                missing = HandoverReady(HandoverSettingsNow());
                if (missing.Length == 0)
                {
                    // Armed and watching: the run's own reason (the round is not started, the party has to
                    // gather again) is the one he needs then.
                    HandoverView v = HandoverNow();
                    if (v != null && v.Step == HandoverStep.NotReady) missing = v.NotReady ?? "";
                }
            }
            string text = missing.Length == 0 ? "" : HandoverMissingPrefix + missing;
            if (lblHandoverMissing.Text != text) lblHandoverMissing.Text = text;
        }

        private static int NoteLineH(Font f)
        {
            return TextRenderer.MeasureText("Ag", f, new Size(int.MaxValue, int.MaxValue), NoteFlags).Height;
        }

        // ------------------------------------------------------------------ Party and screen

        // One row after another, each from the y the previous one left. A new row is one more block here:
        // nothing below it is laid out by hand, and FitScreenNote moves whatever sits under the screen note.
        private void BuildSettingsParty(Panel s)
        {
            int right = Kit.SectionW;
            int y = Kit.PadY;
            partyPinned.Clear();

            // ---- what counts as a full party. On, the invite count stops nothing, and the round still ends on the
            // screen count first (InviteEngine.SeeParty), on the game's refusal, or on the arrivals while the screen
            // is not reading. The legacy caption ("Full party = only the game says so") and bubble said only the
            // game's refusal counts, so both say what the switch does instead (the owner, 2026-12-23).
            chkGameFull = Kit.Check(s, "Keep inviting until the party is full", 0, y);
            chkGameFull.Checked = onlyGameFull;
            chkGameFull.CheckedChanged += delegate
            {
                onlyGameFull = chkGameFull.Checked;
                SyncEngineConfig();
            };
            Kit.Help(s, chkGameFull,
                "Что считать полной пати.\r\n\r\n"
                + "Выключено (как было): программа считает свои инвайты и "
                + "на N-м (N - это Party slots на Session) останавливает "
                + "спам и инвайты.\r\n\r\n"
                + "Включено: счёт инвайтов ничего не останавливает. "
                + "Программа зовёт дальше, пока пати не наберётся на самом "
                + "деле. Если включена галочка "
                + "\"Count the party off the screen\", решает экран: он "
                + "видит последнего, кто зашёл, раньше, чем игра успеет "
                + "кому-то отказать. Без экрана - отказ самой игры "
                + "\"your party is already full\" или сколько позванных "
                + "реально зашло.\r\n\r\n"
                + "Зачем: пять инвайтов - это не пять человек. Кто-то "
                + "отказался, кто-то не нажал, и ты остаёшься с неполной "
                + "пати и макросом, который считает, что всё готово.\r\n\r\n"
                + "Каждого зовёт по одному разу, так что лишних инвайтов "
                + "одному и тому же человеку не будет.",
                460);
            y += Kit.ListPitch;

            // ---- the party panel, read off the screen
            chkScreen = Kit.Check(s, "Count the party off the screen", 0, y);
            chkScreen.Checked = screenOn;
            chkScreen.CheckedChanged += delegate { screenOn = chkScreen.Checked; };
            Kit.Help(s, chkScreen,
                "Считает людей в пати прямо по панели участников в левом "
                + "верхнем углу экрана. Это надёжнее лога: в панели виден "
                + "и тот, кого ты позвал руками, и сразу видно, когда "
                + "кто-то вышел.\r\n\r\n"
                + "Работает только в оконном и безрамочном режиме. В "
                + "эксклюзивном полноэкранном снимок экрана приходит "
                + "чёрным - программа это поймёт и скажет, а не будет "
                + "считать, что пати пустая.\r\n\r\n"
                + "Калибровка: собери пати хотя бы из двух человек и нажми "
                + "\"Calibrate\". Программа сама найдёт, где стоят "
                + "строки и какой между ними шаг - под твой монитор и твой "
                + "масштаб интерфейса. Повтори её, если поменяешь "
                + "разрешение или масштаб.\r\n\r\n"
                + "Тебя самого в панели нет, поэтому полная пати из шести - "
                + "это пять строк. Больше пяти в Slots экран показать не "
                + "сможет.",
                480);
            y += Kit.ListPitch;

            // The click puts THIS window in front, so the work waits for the game (docs/REDESIGN.md section 3).
            var btnCal = Kit.Button(s, "Calibrate the party panel", KitButton.Quiet, 0, y, 0);
            btnCal.Click += delegate { AfterSwitchToGame("калибровка", CalibratePanel); };
            y += Kit.RowH + Kit.Gap4;

            // Every vision and hand-over message lands here, right under the button that asked for it. It starts
            // one line tall; FitScreenNote gives it the lines its text needs and moves every row below with it.
            lblScreen = Kit.Note(s, ScreenStatus(), 0, y, right, NoteLineH(Theme.FontBodyMedium));
            y = Kit.Bottom(lblScreen) + Kit.Gap4;

            chkResume = Kit.Check(s, "Refill when somebody leaves", 0, y);
            chkResume.Checked = resumeOnLeave;
            chkResume.CheckedChanged += delegate
            {
                resumeOnLeave = chkResume.Checked;
                SyncEngineConfig();
            };
            Kit.Help(s, chkResume,
                "Если кто-то вышел посреди круга - снова включить спам и "
                + "звать следующего.\r\n\r\n"
                + "По умолчанию - нет: набрали пятерых, остановились. С "
                + "галочкой макрос продолжает круг с того места, где он "
                + "стоял: таймер, счётчики и сообщение в Telegram остаются "
                + "от того же круга, нового не начинается.\r\n\r\n"
                + "Работает по панели участников, так что галочка выше - "
                + "\"Count the party off the screen\" - должна быть включена: "
                + "уход из пати в логе чата не виден.",
                460);
            y += Kit.ListPitch;

            // ---- what the bot may still do once the spam is stopped. Off by default: a Stop means stop,
            // in his own words, and with the box clear an /invite the engine decided on after the press
            // waits in the queue and ages out (handover design v5, Q2).
            chkTypeStopped = Kit.Check(s, "Keep inviting and answering while the spam is stopped", 0, y);
            chkTypeStopped.Checked = typeWhenStopped;
            chkTypeStopped.CheckedChanged += delegate
            {
                typeWhenStopped = chkTypeStopped.Checked;
                SyncTypeWhenStopped();
            };
            Kit.Help(s, chkTypeStopped,
                "Что боту можно, когда спам остановлен.\r\n\r\n"
                + "Выключено (как было и как по умолчанию): стоп - значит стоп. "
                + "Программа дочитывает лог и записывает, кто просился, но в "
                + "чат не печатает ничего: строка, которую она решила отправить "
                + "после нажатия, ждёт в очереди и через полторы минуты "
                + "выбрасывается.\r\n\r\n"
                + "Включено: спам стоит, а инвайты и ответы покупателям идут "
                + "дальше - по одной строке, между делом. Удобно, когда пати "
                + "уже набралась, а люди ещё пишут.\r\n\r\n"
                + "Такая строка печатается ТОЛЬКО когда в игре активно её окно: "
                + "у неё за спиной нет запущенного круга, поэтому галочка "
                + "\"only while the game is in front\" на неё не влияет - "
                + "программа сама проверяет окно перед каждой буквой.",
                470);
            y += Kit.ListPitch;

            // ---- inviting back the people who invite us: the switch that moves the mouse, off until he says so
            chkInviteBack = Kit.Check(s, "Invite back whoever invites me", 0, y);
            chkInviteBack.Checked = inviteBackOn;
            chkInviteBack.CheckedChanged += delegate { inviteBackOn = chkInviteBack.Checked; };
            Kit.Help(s, chkInviteBack,
                "Кто-то зовёт тебя в пати - программа зовёт его в ответ, к "
                + "себе. Принимать его приглашение нельзя: ты окажешься в ЕГО "
                + "пати и перестанешь быть лидером.\r\n\r\n"
                + "КАК ЭТО РАБОТАЕТ ТЕПЕРЬ: программа читает плашку "
                + "приглашения справа (SENT A PARTY INVITE), берёт с неё ник "
                + "персонажа и печатает в чат /invite ник - той же очередью, "
                + "что и ответы покупателям, не останавливая спам. Мышь не "
                + "трогает, соц. панель не открывает, калибровка не нужна. "
                + "Одного и того же игрока зовёт не чаще раза в две минуты.\r\n\r\n"
                + "Всё, что ниже про клики, - запасной путь, он включается "
                + "только если чтение экрана выключено (нет model.bin).\r\n\r\n"
                + "Делает это руками, как ты: жмёт клавишу соц. панели, "
                + "правый клик по строке в \"Invitation Received\", "
                + "\"INVITE TO PARTY\". Ничьё имя при этом не читается - "
                + "программа узнаёт только четыре постоянные надписи самой "
                + "игры.\r\n\r\n"
                + "Это единственное место, где программа двигает мышь. "
                + "Работает только пока идёт круг и игра - активное окно; "
                + "курсор возвращается на место после каждой попытки, даже "
                + "неудачной. Если ты переключился из игры - курсор твой, его "
                + "не трогают.\r\n\r\n"
                + "Ни один клик не идёт в заданную точку: программа кликает "
                + "только туда, где прямо сейчас нашла нужную надпись. Не "
                + "нашла - закрывает панель и пишет в ленту решений, что "
                + "именно не нашлось.\r\n\r\n"
                + "На 1920x1080 работает сразу. На другом разрешении нажми "
                + "\"Calibrate invites\" один раз без приглашения на "
                + "экране и второй раз - когда приглашение висит.",
                470);
            y += Kit.ListPitch;

            Kit.Caption(s, "Social panel key", 0, y);
            inpSocialKey = Kit.Input(s, right - Kit.FieldW, y, Kit.FieldW, null);
            inpSocialKey.Text = socialKey;
            inpSocialKey.Inner.TextChanged += delegate { socialKey = inpSocialKey.Text; };
            partyPinned.Add(inpSocialKey);
            y += Kit.ListPitch;

            var btnCalInv = Kit.Button(s, "Calibrate invites", KitButton.Quiet, 0, y, 0);
            btnCalInv.Click += delegate { AfterSwitchToGame("калибровка приглашений", CalibrateInvites); };
            y += Kit.ListPitch;

            // ---- handing the party over to the runner (the button itself is on Session)
            chkPromote = Kit.Check(s, "Hand the party over to the runner", 0, y);
            chkPromote.Checked = promoteOn;
            chkPromote.CheckedChanged += delegate { promoteOn = chkPromote.Checked; };
            Kit.Help(s, chkPromote,
                "Пати собрана, бегун приглашён пятым - программа делает его "
                + "главой пати, а дальше ты пишешь в чат, кому платить, и "
                + "ливаешь сам.\r\n\r\n"
                + "Впиши ниже АККАУНТ бегуна - то, что стоит в скобках во "
                + "второй строке меню участника: (Имя#1234). Можно целиком, "
                + "можно только часть до решётки. Ник персонажа не подойдёт: "
                + "его строку в меню программа прочитать не может, плашка "
                + "подогнана под него вплотную. Не совпало - в журнале будет "
                + "написано, какой аккаунт она там увидела.\r\n\r\n"
                + "Как она это делает: правый клик по строке участника, потом "
                + "ЧИТАЕТ надпись на плашке и аккаунт в шапке меню. Жмёт "
                + "только если на кнопке написано ровно PROMOTE TO LEADER, "
                + "дважды подряд, и в шапке стоит твой бегун. Любое другое "
                + "чтение - меню закрывается, в журнал пишется, что именно "
                + "прочиталось.\r\n\r\n"
                + "Почему так строго: KICK FROM PARTY - соседняя кнопка, на "
                + "45 пикселей ниже. Клик по позиции когда-нибудь выкинул бы "
                + "покупателя из пати, поэтому по позиции она не кликает "
                + "никогда.\r\n\r\n"
                + "После клика она ждёт до 5 секунд, пока игра сама напишет "
                + "\"... has become a leader of your party\", и говорит, "
                + "подтвердилось или нет.\r\n\r\n"
                + "Проверено на трёх твоих кадрах: кнопка найдена чтением на "
                + "обоих кадрах меню, чужая надпись не принята ни разу, "
                + "оповещение о смене главы прочитано. В живой игре ещё ни "
                + "разу не запускалось - первый раз нажми сам, в хайдауте, и "
                + "смотри на экран.",
                470);
            y += Kit.ListPitch;

            Kit.Caption(s, "Runner's account (Name#1234)", 0, y);
            inpRunner = Kit.Input(s, right - RunnerFieldW, y, RunnerFieldW, null);
            inpRunner.Text = runnerNick;
            inpRunner.Inner.TextChanged += delegate { runnerNick = inpRunner.Text; };
            partyPinned.Add(inpRunner);
            y = Kit.Bottom(inpRunner) + Kit.Gap8;

            // The automatic handover's own rows, beside the two above (handover design v5, section 9).
            BuildHandoverRows(s, ref y);
            BuildCollectRows(s, ref y);
            // The reminder row came in two fields wide (192), which is honest at the section's own right edge
            // (380) but not once the bar is out: PinPartyRight then pins it to 340, so it started at 148 and lay
            // under its own 155 px caption ("Remind an underpaid buyer"). Same answer as the runner's account
            // row above - a caption-sized field, not a full-width one: 340 - 155 - Kit.Gap8 = 177, so 176.
            // Only the width is set here; PinPartyRight puts the left edge where the bar leaves room.
            inpCollectRemind.Width = RemindFieldW;

            // Ticking "Hand it over by itself when the party is full" over five slots armed NOTHING: the
            // party holds six and the sixth seat is the runner's, so HandoverSettings.Ready refuses five and
            // the tick only left a refusal reason behind - and Party slots is five out of the box
            // (src\Program.cs, inviteSlots). The owner's call on 2026-12-23: four buyers is right, so the box
            // LOWERS the field instead of refusing, and says so here. He can put the five back; then it
            // refuses as before, which is the honest answer to "five buyers AND a handover".
            //
            // Through the field, not the variable: numSlots.ValueChanged is what tells the engine
            // (SyncEngineConfig) and what the owner sees. And the watch is asked again, because the box's own
            // handler - added in BuildHandoverRows, which runs before this one - has already been refused by
            // the very five this is about; a handler cannot be put in front of one already subscribed.
            // One row narrower than the section, because this row is what tips it over the page: the bar
            // appears, ShadScroll.Place puts it at SectionW - Ui.PageX - ColumnW, and PinPartyRight gives the
            // screen note everything up to Gap4 before that. The same edge here, fixed, so the note needs no
            // resize of its own and cannot wrap differently once the bar is up (WiringTests "Nothing clips
            // the window" measures against bar.Left, and caught this at 356).
            int slotsNoteW = right - Ui.PageX - Ui.ScrollbarW - Kit.Gap4;
            lblHandoverSlots = Kit.Note(s, "", 0, y, slotsNoteW,
                Kit.NoteHeight(HandoverSlotsNote, slotsNoteW));
            y = Kit.Bottom(lblHandoverSlots) + Kit.Gap4;
            chkAutoHandover.CheckedChanged += delegate
            {
                if (!chkAutoHandover.Checked || numSlots == null) return;
                if (numSlots.Value <= HandoverMaxSlots) return;
                numSlots.Value = HandoverMaxSlots;
                lblHandoverSlots.Text = HandoverSlotsNote;
                J(Journal.Party, "party slots lowered to " + HandoverMaxSlots
                    + ": the automatic handover was ticked");
                ArmHandover("slots lowered to " + HandoverMaxSlots, false);
            };

            // "Чего не хватает - написано под кнопками и в строке пати в оверлее" (the box's own bubble,
            // src\MainForm.Handover.cs). It was written in the decision feed alone: he ticked the box,
            // nothing happened, and the reason was nowhere he was looking. This is the "под кнопками" half -
            // the same first missing row HandoverReady names, under the handover's own rows, refreshed by
            // every control that can change the answer. (The party strip's half is Shell.cs' ReadRail, which
            // has no NotReady branch at all - one line of `needs` in the report.)
            lblHandoverMissing = Kit.Note(s, "", 0, y, slotsNoteW, Kit.RowH);
            y = Kit.Bottom(lblHandoverMissing) + Kit.Gap4;
            chkAutoHandover.CheckedChanged += delegate { ShowHandoverMissing(); };
            if (inpRunnerChar != null) inpRunnerChar.Inner.TextChanged += delegate { ShowHandoverMissing(); };
            if (inpRunner != null) inpRunner.Inner.TextChanged += delegate { ShowHandoverMissing(); };
            if (chkPromote != null) chkPromote.CheckedChanged += delegate { ShowHandoverMissing(); };
            if (numSlots != null) numSlots.ValueChanged += delegate { ShowHandoverMissing(); };
            SettingsLoaded += delegate { ShowHandoverMissing(); };
            ShowHandoverMissing();


            // The bar measures the rows above; FitScreenNote sizes the note and tells the bar what that did.
            partyScroll = Ui.Scroll(s);
            FitScreenNote();
        }

        // FitScreenNote calls this each time the bar has just learnt the section's height. The note is pinned too,
        // by its width: a narrower note can need one more line, so it is fitted again - which settles at once,
        // because a taller section still needs the bar.
        private void PinPartyRight(ShadScroll bar)
        {
            int edge = ShadScroll.Needed(bar.ContentHeight, bar.ViewHeight) ? bar.Left - Kit.Gap4 : Kit.SectionW;
            foreach (Control c in partyPinned) c.Left = edge - c.Width;
            int noteW = edge - lblScreen.Left;
            if (lblScreen.Width == noteW) return;
            lblScreen.Width = noteW;
            FitScreenNote();
        }

        // ------------------------------------------------------------------ Auto-invite

        private void BuildSettingsInvite(Panel s)
        {
            int right = Kit.SectionW;
            int y = Kit.PadY;

            // The caption used to carry "(Path of Exile\logs\Client.txt)": the placeholder shows exactly that.
            Kit.Caption(s, "Game log", 0, y);
            var btnBrowse = Kit.Button(s, "Browse", KitButton.Quiet, 0, y, 0);
            btnBrowse.Left = right - btnBrowse.Width;
            btnBrowse.Click += delegate { BrowseLog(); };
            inpLogPath = Kit.Input(s, SettingsWideX, y, btnBrowse.Left - Kit.Gap8 - SettingsWideX,
                "C:\\...\\Path of Exile\\logs\\Client.txt");
            inpLogPath.Text = gameLogPath;
            inpLogPath.Inner.TextChanged += delegate { gameLogPath = inpLogPath.Text; };
            y += Kit.ListPitch;

            Kit.Caption(s, "Classifier model", 0, y);
            selModel = Kit.Select(s, SettingsWideX, y, right - SettingsWideX, null);
            selModel.SetItems(ApiModels);
            selModel.SelectedItem = apiModel;
            if (selModel.SelectedIndex < 0)
            {
                // A model from a profile this build does not list is still his
                // choice: show it rather than silently swapping it out.
                var merged = new List<string>(ApiModels);
                merged.Insert(0, apiModel);
                selModel.SetItems(merged.ToArray());
                selModel.SelectedItem = apiModel;
            }
            selModel.SelectedChanged += delegate
            {
                if (selModel.SelectedItem.Length == 0) return;
                apiModel = selModel.SelectedItem;
                RebuildModel();
            };
            y += Kit.ListPitch;

            // The caption's parenthesis moves into its bubble (docs/REDESIGN.md section 8, this very example).
            Label keyCaption = Kit.Caption(s, "API key", 0, y);
            Kit.Help(s, keyCaption, "Ключ лежит в poe-chat-macro.json рядом с exe. "
                + "В журнал он не попадает и в обновлениях не передаётся.", 360);
            var btnShowKey = Kit.Button(s, "Show", KitButton.Text, 0, y, Kit.ButtonW("Show", KitButton.Text));
            btnShowKey.Left = right - btnShowKey.Width;
            inpApiKey = Kit.Input(s, SettingsWideX, y, btnShowKey.Left - Kit.Gap8 - SettingsWideX, null);
            inpApiKey.Text = apiKey;
            inpApiKey.Inner.UseSystemPasswordChar = true;
            // After the password style, as the legacy page did: switching it rebuilds the box, cue banner and all.
            inpApiKey.SetPlaceholder("sk-...");
            inpApiKey.Inner.TextChanged += delegate
            {
                apiKey = inpApiKey.Text;
                RebuildModel();
            };
            btnShowKey.Click += delegate
            {
                bool hidden = inpApiKey.Inner.UseSystemPasswordChar;
                inpApiKey.Inner.UseSystemPasswordChar = !hidden;
                btnShowKey.Text = hidden ? "Hide" : "Show";
                btnShowKey.Invalidate();
            };
            y += Kit.ListPitch;

            // Fits on one line in the detail column, and it has no bubble to give its parenthesis to: kept whole.
            chkApi = Kit.Check(s, "Use the model to sort whispers (off = the built-in word list)", 0, y);
            chkApi.Checked = apiOn;
            chkApi.CheckedChanged += delegate
            {
                apiOn = chkApi.Checked;
                RebuildModel();
            };
            y += Kit.ListPitch;

            // A multi-line pane takes its label above (docs/REDESIGN.md section 4.4), on a 20 px line as in the mock.
            // "- one name per line" left the caption for the pane's empty state.
            y += 2;
            Label ignoreCaption = Kit.Caption(s, "Never invite these", 0, y);
            ignoreCaption.Height = Kit.HeadH;
            y += Kit.HeadH + 2;
            int paneH = 3 * NoteLineH(Theme.FontBody) + 2 * Kit.Gap8;     // three names
            inpIgnore = Kit.Pane(s, 0, y, right, paneH, false, false);
            inpIgnore.Text = ignoreList;
            inpIgnore.Inner.TextChanged += delegate
            {
                ignoreList = inpIgnore.Text;
                SyncEngineConfig();
            };
            PaneHint(inpIgnore, "one name per line");
            y += paneH + Kit.Gap12;

            BuildHaggleRows(s, ref y);

            // ---- the vocabulary: his topics, his words, edited in one place. The badge is placed after the head
            // by the kit, so it can no longer sit on top of "nobody" (docs/REDESIGN.md section 13, bug 4).
            Label vocabHead = Kit.Head(s, "Answers and keywords - your words, nobody else's", 0, y);
            Kit.Help(s, vocabHead,
                "Нейросеть не сочиняет текст. Она только определяет, О ЧЁМ спросили, "
                + "а в чат уходит та строка, которую ты написал сам.\r\n\r\n"
                + "Edit topics and words открывает редактор, где лежит всё, по чему "
                + "программа принимает решения:\r\n\r\n"
                + "ТЕМЫ ВОПРОСОВ - можно добавлять свои, переименовывать и удалять. "
                + "У темы есть ключевые слова (по ним её узнают) и два ответа - русский "
                + "и английский. Язык выбирается по сообщению покупателя: есть кириллица "
                + "- уходит русская строка.\r\n\r\n"
                + "СПИСКИ СЛОВ - по каким словам сообщение считается заявкой на инвайт, "
                + "мусором, благодарностью или продажей тебе вещи. Пиши корень, а не "
                + "слово целиком: 'мест' ловит и 'место', и 'места', и 'есть ещё место'.\r\n\r\n"
                + "Оставишь ответ пустым - на эту тему автоответа не будет, сообщение "
                + "уйдёт в 'Needs an answer' и ответишь руками.",
                480);
            y += Kit.HeadStep;

            btnVocab = Kit.Button(s, "Edit topics and words", KitButton.Quiet, 0, y, 0);
            btnVocab.Left = right - btnVocab.Width;
            btnVocab.Click += delegate { EditVocabulary(""); };
            lblVocab = Kit.Caption(s, "", 0, y);
            lblVocab.Width = btnVocab.Left - Kit.Gap8;
            RefreshVocabLine();
        }

        // What an empty pane says. EM_SETCUEBANNER does nothing on a multi-line box, so this is a label laid over
        // the box, gone the moment there is anything in it or the caret is in it. The kit has no pane placeholder.
        private static void PaneHint(ShadInput pane, string text)
        {
            var hint = new Label
            {
                Text = text,
                Font = Theme.FontBodyMedium,
                ForeColor = Theme.P.Faint,
                BackColor = pane.Inner.BackColor,     // whatever the kit fills the box with
                AutoSize = false,
                UseMnemonic = false,
                TextAlign = ContentAlignment.TopLeft,
                Cursor = Cursors.IBeam
            };
            EventHandler place = delegate { hint.Bounds = pane.Inner.Bounds; };
            EventHandler show = delegate { hint.Visible = pane.Inner.TextLength == 0 && !pane.Inner.Focused; };
            hint.Click += delegate { pane.Inner.Focus(); };
            pane.Controls.Add(hint);
            hint.BringToFront();
            pane.Layout += delegate { place(null, EventArgs.Empty); };
            pane.Inner.TextChanged += show;
            pane.Inner.GotFocus += show;
            pane.Inner.LostFocus += show;
            pane.PerformLayout();
            place(null, EventArgs.Empty);
            show(null, EventArgs.Empty);
        }

        // ------------------------------------------------------------------ Telegram

        private void BuildSettingsTelegram(Panel s)
        {
            int right = Kit.SectionW;
            int y = Kit.PadY;

            chkTg = Kit.Check(s, "Telegram when the party is full", 0, y);
            chkTg.Checked = tgOn;
            chkTg.CheckedChanged += delegate { tgOn = chkTg.Checked; };
            Kit.Help(s, chkTg,
                "Пишет тебе в Telegram одну строку, когда пати собралась: "
                + "\"Пати собрана за 1:12\". Ников в нём нет. Вопросы "
                + "покупателей - отдельная галочка ниже.\r\n\r\n"
                + "Как настроить, один раз:\r\n"
                + "1) в Telegram найди @BotFather, /newbot, он выдаст токен "
                + "вида 8123456789:AAH...;\r\n"
                + "2) вставь токен сюда;\r\n"
                + "3) напиши своему боту любое сообщение (иначе он не имеет "
                + "права тебе писать);\r\n"
                + "4) нажми \"Find my chat\" - программа сама подхватит "
                + "твой чат и пришлёт проверочное сообщение.\r\n\r\n"
                + "Телефон получит уведомление, даже если Telegram на компе "
                + "закрыт. Токен лежит в poe-chat-macro.json рядом с ключом "
                + "gateway и в обновлениях не передаётся.",
                480);
            y += Kit.ListPitch;

            Kit.Caption(s, "Bot token", 0, y);
            // Masked, with a Show button beside it - the same row inpApiKey and btnShowKey make in
            // Auto-invite, built the same way. The token is the one secret that hands a stranger the bot:
            // everything sent to it from then on, including the journal "Upload log" sends with nicknames
            // and message text in it. It was in clear here until 2026-12-23, when a screenshot of this page
            // cost a trip to BotFather for a new one. Nothing in this program ever PRINTS the token - not a
            // log line, not a test - so the box is the only place it can leak from.
            var btnShowToken = Kit.Button(s, "Show", KitButton.Text, 0, y, Kit.ButtonW("Show", KitButton.Text));
            btnShowToken.Left = right - btnShowToken.Width;
            inpTgToken = Kit.Input(s, SettingsWideX, y, btnShowToken.Left - Kit.Gap8 - SettingsWideX,
                "8123456789:AAH...");
            inpTgToken.Text = tgToken;
            inpTgToken.Inner.UseSystemPasswordChar = true;
            inpTgToken.Inner.TextChanged += delegate { tgToken = inpTgToken.Text; };
            btnShowToken.Click += delegate
            {
                bool hidden = inpTgToken.Inner.UseSystemPasswordChar;
                inpTgToken.Inner.UseSystemPasswordChar = !hidden;
                btnShowToken.Text = hidden ? "Hide" : "Show";
                btnShowToken.Invalidate();
            };
            y += Kit.ListPitch;

            var btnTgChat = Kit.Button(s, "Find my chat", KitButton.Quiet, 0, y, 0);
            btnTgChat.Click += delegate { FindTgChat(); };
            // The memo, because the help bubble is only found by somebody who already knows to look under the
            // question mark. It sits beside the button, not under it.
            var btnTgHelp = Kit.Button(s, "How to set up", KitButton.Text, Kit.Right(btnTgChat) + Kit.Gap8, y, 0);
            btnTgHelp.Click += delegate
            {
                MessageBox.Show(this, Tg.Howto, "Telegram: как настроить",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            y += Kit.ListPitch;

            chkTgDaily = Kit.Check(s, "Daily summary in Telegram", 0, y);
            chkTgDaily.Checked = tgDaily;
            chkTgDaily.CheckedChanged += delegate { tgDaily = chkTgDaily.Checked; };
            // A whisper is "dm" here as everywhere else (docs/REDESIGN.md section 11, the owner's word).
            Kit.Help(s, chkTgDaily,
                "Вчерашние цифры одним сообщением, без звука. Только числа." + "\r\n\r\n"
                + "Раз в сутки бот присылает одно сообщение с цифрами за "
                + "прошлый день: сколько dm прочитано, кого "
                + "позвали, сколько пати собрано и за какое время, сколько "
                + "ошибок. Приходит без звука - это вчерашние цифры, будить "
                + "ими не нужно.\r\n\r\n"
                + "В сообщении только числа: ни ников, ни текста сообщений. "
                + "Работает, когда включена галочка про Telegram выше и "
                + "запущен авто-инвайт.",
                480);
            y += Kit.ListPitch;

            chkTgQuestions = Kit.Check(s, "Questions to Telegram", 0, y);
            chkTgQuestions.Checked = tgQuestions;
            chkTgQuestions.CheckedChanged += delegate
            {
                tgQuestions = chkTgQuestions.Checked;
                if (tgQuestions) EnsureTgPoller(); else StopTgPoller();
            };
            Kit.Help(s, chkTgQuestions,
                "Вопрос покупателя приходит в чат бота с тремя кнопками." + "\r\n\r\n"
                + "Когда покупатель написал вопрос, на который у программы нет "
                + "готового ответа, бот присылает его текст в твой чат и три "
                + "кнопки:\r\n"
                + "- Ответить и позвать: напиши ответ в чат бота, программа "
                + "шепнёт его игроку и сразу позовёт в пати;\r\n"
                + "- Позвать: позвать без ответа;\r\n"
                + "- Игнор: ничего не делать.\r\n\r\n"
                + "После нажатия вопрос удаляется (и твой ответ тоже), остаётся "
                + "одна строка \"Ответил и позвал ...\", она исчезает через "
                + "минуту. Если не вышло (пати уже полная, нет окна игры) - "
                + "строка про неудачу придёт с уведомлением и тоже исчезнет "
                + "через минуту. Без нажатия вопрос удаляется через 5 минут."
                + "\r\n\r\n"
                + "Работает только пока макрос запущен и включена галочка про "
                + "Telegram выше. Пока идёт раунд, бот постоянно слушает чат, "
                + "поэтому \"Find my chat\" в это время не работает.",
                480);
            y += Kit.ListPitch;

            btnTgUpload = Kit.Button(s, "Upload log", KitButton.Quiet, 0, y, 0);
            btnTgUpload.Click += delegate { UploadLog(); };
            Kit.Help(s, btnTgUpload,
                "Отправляет в чат бота журнал за последние три дня - одним файлом, "
                + "с шапкой и датой перед каждым днём - и, если есть, архив с "
                + "картинками калибровок за те же дни. Период стоит в подписи к "
                + "файлу. Если журнала нет ни за один из этих дней, кнопка так и "
                + "скажет.\r\n\r\n"
                + "ВНИМАНИЕ: в журнале ники других игроков и их сообщения. "
                + "Файл уходит только в твой собственный чат с ботом - "
                + "дальше его пересылаешь сам, кому решишь. Токен бота и "
                + "ключ gateway в журнал не попадают.",
                480);
            y += Kit.RowH + Kit.Gap4;

            // What the bot setup last said. Three lines: TgStatus's longest sentence takes two at this width,
            // and what FindTgChat and UploadLog report can run longer. Nothing sits below it.
            lblTg = Kit.Note(s, TgStatus(), 0, y, right, 3 * NoteLineH(Theme.FontBodyMedium));
        }
    }
}
