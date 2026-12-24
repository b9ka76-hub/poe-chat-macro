// Settings -> Pastes: the owner's two blocks of text and the phrases that set the second one off
// (docs/superpowers/specs/2026-12-24-backlog-from-the-field.md, items 1 and 2). Pastes.cs holds what
// they MEAN; this file is only the rows.
//
// Its own section, not a block appended to "Party and screen": that section already overflows its
// panel and carries a scroll bar, two pinned columns and a clipping test built around both, and
// three panes of text would have to be fitted around all of it. A section of its own costs one
// string in SettingsSections and lays out from Kit.PadY with the whole page to itself.
//
// Grammar is the page's own: a Dim head with its help badge, a check, and a pane under its caption.
// The panes are NOT monospace - Kit.Pane's own note says the mono flag is for columnar and
// command-shaped text, and these are sentences of Russian sales copy, which read badly in a stamp
// face. Every handler writes its mirror field; nothing here needs SyncEngineConfig, because the
// pastes are read when they fire and not held by the engine.

using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm
    {
        // This section has NO scroll bar, so every row has to fit inside Kit.PageH (398) or the
        // "Nothing clips the window" sweep catches it. Worked out from the kit's own constants,
        // because a Caption is a full 28 px row and not the 20 px a head is - the first draft of
        // this file read 20, came out at 416 and would have clipped:
        //
        //   12 PadY + 20 HeadH(->+24 HeadStep) = 36
        //   check 36..62   (+ListPitch 30) --> 66
        //   caption 66..94 (+Gap4)         --> 98
        //   brief pane 98..194 (+Gap8)     --> 202
        //   check 202..228 (+ListPitch)    --> 232
        //   boss pane 232..288 (+Gap8)     --> 296
        //   caption 296..324 (+Gap4)       --> 328
        //   trigger pane 328..384                  = 14 px to spare
        //
        // The boss paste has no caption of its own: its check box says what the pane under it is
        // for, which buys the briefing pane the two extra lines it needs to show all of its default.
        // Each pane also carries empty-state text (SetPlaceholder). That is painted INSIDE the box
        // by the kit and sets no bounds, so the arithmetic above is unchanged by it.
        private const int BriefPaneH = 96;
        private const int ShortPaneH = 56;

        private void BuildSettingsPastes(Panel s)
        {
            int y = Kit.PadY;

            Label head = Kit.Head(s, "Pastes", 0, y);
            Kit.Help(s, head,
                "Две пасты, которые программа пишет в чат пати сама.\r\n\r\n"
                + "КАЖДАЯ СТРОКА - ОТДЕЛЬНОЕ СООБЩЕНИЕ. Внутри строки она ещё "
                + "режет по точкам, \"!\" и \"?\", так что вставленный абзац всё "
                + "равно уйдёт предложениями, а не одной стеной. \"3.5 дива\" "
                + "при этом не разрежется - точка между цифрами концом "
                + "предложения не считается.\r\n\r\n"
                + "Больше " + Pastes.MaxLines + " сообщений за одну пасту не "
                + "отправляется: лишнее отбрасывается и пишется в журнал.\r\n\r\n"
                + "Строки идут в канал пати - программа сама ставит % в начало. "
                + "Если ты начал строку с %, $, #, &, @ или / - она твоя, "
                + "трогать не будет.\r\n\r\n"
                + "Пустое поле значит \"ничего не писать\". Обе галочки по "
                + "умолчанию выключены.\r\n\r\n"
                + "Секунды справа от первой галочки - задержка пасты. Когда "
                + "пати собралась, спам останавливается СРАЗУ, а паста уходит "
                + "через это время. 0 - сразу после остановки, но всё равно "
                + "после неё. Если ты нажал Стоп, начал новый набор или закрыл "
                + "окно, пока она ждёт - паста не уйдёт вообще.",
                470);
            y += Kit.HeadStep;

            // ---- the briefing, when the party fills ----------------------------
            chkPastePartyFull = Kit.Check(s, "Say the briefing when the party fills", 0, y);
            chkPastePartyFull.Checked = pastePartyFullOn;
            chkPastePartyFull.CheckedChanged += delegate
            {
                pastePartyFullOn = chkPastePartyFull.Checked;
            };
            // ON THE CHECK'S OWN ROW, right-aligned like every other numeric: this section has no
            // scroll bar and 14 px to spare (the arithmetic above), so a row of its own would clip
            // the window and the sweep would catch it. The delay is what the owner asked for -
            // the spam stops the moment the party fills, the briefing follows x seconds later.
            numPastePartyFullDelay = Kit.Numeric(s, Kit.SectionW - Kit.FieldW, y, Kit.FieldW,
                Pastes.PartyFullDelayMin, Pastes.PartyFullDelayMax, 1);
            numPastePartyFullDelay.Value = Pastes.ClampDelay(pastePartyFullDelaySec);
            numPastePartyFullDelay.ValueChanged += delegate
            {
                pastePartyFullDelaySec = Pastes.ClampDelay(numPastePartyFullDelay.Value);
            };
            Kit.Unit(s, "sec", Kit.SectionW - Kit.FieldW - Kit.Gap8
                - Kit.TextW("sec", Theme.FontBodyMedium), y);
            y += Kit.ListPitch;

            Control briefCap = Kit.Caption(s, "Briefing for newcomers (one sentence a line)", 0, y);
            y = Kit.Bottom(briefCap) + Kit.Gap4;
            panePastePartyFull = Kit.Pane(s, 0, y, Kit.SectionW, BriefPaneH, false, false);
            // A pane over 80 px that says nothing while it is empty is a hole in the page, and the
            // scale sweep refuses one (WiringTests OffScale). This one opens at the built-in
            // briefing, so it is only ever empty because he CLEARED it - and then it has to say what
            // clearing it means, or an empty box reads as a bug rather than as "say nothing".
            panePastePartyFull.SetPlaceholder(
                "по одному предложению в строке - пусто значит \"ничего не писать\"");
            panePastePartyFull.Text = Pastes.TextOr(pastePartyFullText, Pastes.PartyFullDefault);
            panePastePartyFull.Inner.TextChanged += delegate
            {
                pastePartyFullText = panePastePartyFull.Text;
            };
            y = Kit.Bottom(panePastePartyFull) + Kit.Gap8;

            // ---- the boss, once he is down -------------------------------------
            chkPasteBossDead = Kit.Check(s, "Say this when the boss dies (one sentence a line)", 0, y);
            chkPasteBossDead.Checked = pasteBossDeadOn;
            chkPasteBossDead.CheckedChanged += delegate
            {
                pasteBossDeadOn = chkPasteBossDead.Checked;
            };
            y += Kit.ListPitch;

            panePasteBossDead = Kit.Pane(s, 0, y, Kit.SectionW, ShortPaneH, false, false);
            // Under the 80 px the sweep asks about, but an empty box is just as puzzling at 56 px.
            panePasteBossDead.SetPlaceholder(
                "по одному предложению в строке - пусто значит \"ничего не писать\"");
            panePasteBossDead.Text = Pastes.TextOr(pasteBossDeadText, Pastes.BossDeadDefault);
            panePasteBossDead.Inner.TextChanged += delegate
            {
                pasteBossDeadText = panePasteBossDead.Text;
            };
            y = Kit.Bottom(panePasteBossDead) + Kit.Gap8;

            // ---- the phrases that set it off ------------------------------------
            Control linesCap = Kit.Caption(s, "His death lines (one a line, any one fires)", 0, y);
            Kit.Help(s, linesCap,
                "ЗАПОЛНЕНО С ЗАВОДА - КУСКАМИ его предсмертных реплик "
                + "(группа ZarokhBoss_Death с poe2db, шесть строк, английские "
                + "дословно). Пустое поле - твоё \"не срабатывать никогда\"."
                + "\r\n\r\n"
                + "Почему куски, а не целые фразы: одна лишняя запятая - и "
                + "триггер не сработает никогда (у самой GGG там опечатка, "
                + "\"forseen\" через одну \"e\"). И главное - Зарок говорит ещё и "
                + "от песочных часов В УБЕЖИЩЕ (\"The hour grows late.\" и "
                + "прочее); неосторожный кусок отправил бы пасту в пати, пока "
                + "ты стоишь в убежище. Поэтому куски взяты только из "
                + "предсмертной группы и только там, где они больше нигде не "
                + "встречаются. Голого \"Ugh\" в списке нет - с него же "
                + "начинается реплика на сбитие с ног.\r\n\r\n"
                + "Русские шесть - ПЕРЕСКАЗ страницы, не дословные строки "
                + "клиента: замени их первыми же настоящими из Client.txt."
                + "\r\n\r\n"
                + "Как дополнить: убей его, открой Client.txt, найди там его "
                + "последние реплики и вставь сюда - по одной в строку. Хватит "
                + "куска фразы, совпадение идёт по вхождению.\r\n\r\n"
                + "Регистр, \"ё\" и тире не важны: \"Смерть – как дверь\" и "
                + "\"смерть - как дверь\" для неё одно и то же.\r\n\r\n"
                + "Чужую реплику из чата она за босса не примет: строка должна "
                + "быть собственной строкой игры, а не чьим-то сообщением в "
                + "глобале или в пати.\r\n\r\n"
                + "Одна смерть на две минуты: повтор той же фразы второй пасты "
                + "не вызовет.",
                470);
            y = Kit.Bottom(linesCap) + Kit.Gap4;
            paneBossLines = Kit.Pane(s, 0, y, Kit.SectionW, ShortPaneH, false, false);
            paneBossLines.Text = bossLinesText == null ? Pastes.BossLinesDefault : bossLinesText;
            paneBossLines.SetPlaceholder("одна фраза в строку - пусто значит \"не срабатывать никогда\"");
            paneBossLines.Inner.TextChanged += delegate
            {
                bossLinesText = paneBossLines.Text;
            };
        }
    }
}
