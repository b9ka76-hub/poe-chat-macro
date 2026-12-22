// The Session page: what he watches while selling. Contract: docs/REDESIGN.md section 8 (Session).
// Reference pixels: docs/redesign/mock/1-session-running.png, tools/mock/Mock.cs PageSession().
//
// Every control here takes over a field (or a local) the legacy builders made - BuildInvites, BuildBasic,
// BuildAdvanced, gone since phase D - with their wiring copied as it was: the same handlers, the same mirror
// fields read for the initial values, the same calls. inpDecisions is not on this page: the shell keeps it
// unshown (Shell.cs BuildStatusFields) and it receives the full text the tests read; the visible decisionFeed is fed
// from the same log in RefreshDecisionPane, and the round tally, the queue and the unanswered list in
// RefreshInvitePanes. Starting the watcher of a saved "on" is BuildUi's, after every page exists.
//
// Geometry (page coordinates, the page is 398 tall):
//   12  row 1: Auto-invite ?   Party slots [ 5 ]   Asking price [ 4 ] div          Reset counters
//   52  Decisions ?  позвано 3/5  зашло 2                                          [x] Auto-scroll
//   76  the decisionFeed, 9 lines (174)
//  262  Waiting for a slot ?          | Needs an answer ?
//  286  [ queue, 3 lines ]            | [ unanswered, 3 lines ]
//  358  [ Hand over the party ]       | [ topic v ]  [ Make a topic ]       -> ends at 386, +12 = 398

using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm
    {
        private FeedList decisionFeed;

        /// <summary>The round tally beside the Decisions head: позвано N/M, зашло N (invites sent against
        /// the cap, buyers arrived). RefreshInvitePanes feeds it and hides it while there is no engine.</summary>
        private ReadoutView sessionTally;

        private const int SessionLeftW = 196;                     // the left column: queue and hand-over
        private const int SessionFeedH = 9 * Kit.LineH + 12;      // nine decisionFeed lines
        private const int SessionPaneH = 3 * Kit.LineH + 10;      // three list lines
        private const int SessionMakeW = 116;                     // "Make a topic"
        private const int SessionNumW = 52;                       // the two short fields of row 1, as mocked
        private const int SessionNumTightW = 44;                  // ... when the measured text leaves no room
        private const string SessionNobody = "Никто не ждёт";

        private void BuildSessionPage(Panel page)
        {
            int y = Kit.PadY;
            BuildSessionRow(page, y);
            y += Kit.RowH + Kit.Gap12;
            BuildSessionDecisions(page, y);
            y += Kit.HeadStep + SessionFeedH + Kit.Gap12;
            BuildSessionLists(page, y);

            // Fill the tally, the two panes and the decisionFeed from the engine and the log as they stand.
            RefreshInvitePanes();
        }

        // ---- row 1: what he sets per session. Built first and placed after (PlaceSessionRow): where
        // each piece goes depends on how wide the others measured.
        private void BuildSessionRow(Panel page, int y)
        {
            // BuildInvites' master switch, under its short caption; its old sentence opens the bubble.
            chkInvite = Kit.Check(page, "Auto-invite", Kit.PadX, y);
            chkInvite.Checked = inviteOn;
            chkInvite.CheckedChanged += delegate
            {
                inviteOn = chkInvite.Checked;
                if (inviteOn) StartWatcher();
                else StopWatcher("Watcher off.");
            };
            HelpBadge helpInvite = Kit.Help(page, chkInvite,
                "Читает лог игры и зовёт покупателей в пати.\r\n\r\n" + SessionInviteHelp, 470);

            Label capSlots = Kit.Caption(page, "Party slots", 0, y);
            numSlots = Kit.Numeric(page, 0, y, SessionNumW, 1, 20, 1);
            numSlots.Value = inviteSlots;
            numSlots.ValueChanged += delegate
            {
                int v = numSlots.Value;
                if (v == inviteSlots) return;
                bool grew = v > inviteSlots;
                inviteSlots = v;
                SyncEngineConfig();
                // Raising the cap frees slots, and the names already waiting in
                // the queue are what fills them.
                if (grew) DrainEngine();
            };

            Label capPrice = Kit.Caption(page, "Asking price", 0, y);
            BuildSessionPrice(page, y);
            Label unit = Kit.Unit(page, "div", 0, y);
            BuildSessionReset(page, y);

            PlaceSessionRow(helpInvite, capSlots, capPrice, unit);
        }

        private void BuildSessionPrice(Panel page, int y)
        {
            inpAskPrice = Kit.Input(page, 0, y, SessionNumW, null);
            inpAskPrice.Text = askPriceDiv.ToString(CultureInfo.InvariantCulture);
            inpAskPrice.Inner.TextChanged += delegate
            {
                double v;
                if (!double.TryParse(inpAskPrice.Text.Trim(), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out v) || v <= 0) return;
                askPriceDiv = v;
                // Through the lock, not straight at the static: the watcher
                // thread reads it, and a double written off-lock is not
                // guaranteed to be seen whole.
                SyncEngineConfig();
            };
        }

        // BuildBasic's reset, as a text button flush with the right edge of the content.
        private void BuildSessionReset(Panel page, int y)
        {
            btnReset = Kit.Button(page, "Reset counters", KitButton.Text, 0, y, 0);
            btnReset.Left = Kit.PadX + Kit.ContentW - btnReset.Width;
            btnReset.Click += delegate
            {
                tradeNum = numTradeStart.Value;
                counter = numCounter.Value;
                cyclesDone = 0;
                sentTotal = 0;
                lock (engineLock) { if (engine != null) engine.ClearQueue(); }
                RefreshInvitePanes();
                UpdateStatus("Счётчики сброшены, очередь ожидающих очищена.");
            };
        }

        // The mock's spacing - 16 after the badge, 20 between the two groups, 52 px fields - when the measured
        // text leaves room for it before Reset counters; otherwise 8 and 12 and 44 px fields. Kit.TextW measures
        // wider than the mock's bitmap did, and the badge after Auto-invite is not in the mock.
        private void PlaceSessionRow(HelpBadge help, Label capSlots, Label capPrice, Label unit)
        {
            int text = Kit.TextW(capSlots.Text, capSlots.Font) + Kit.TextW(capPrice.Text, capPrice.Font);
            int fixedW = Kit.Right(help) + text + 2 * Kit.Gap8 + 6 + unit.Width;
            bool roomy = fixedW + Kit.Gap16 + 20 + 2 * SessionNumW + Kit.Gap12 <= btnReset.Left;
            int fieldW = roomy ? SessionNumW : SessionNumTightW;

            int x = Kit.Right(help) + (roomy ? Kit.Gap16 : Kit.Gap8);
            x = PlaceCaptionAndField(capSlots, numSlots, x, fieldW);
            x += roomy ? 20 : Kit.Gap12;
            x = PlaceCaptionAndField(capPrice, inpAskPrice, x, fieldW);
            unit.Left = x + 6;
        }

        // A caption, 8 px after its text the field; returns the field's right edge.
        private static int PlaceCaptionAndField(Label cap, Control field, int x, int fieldW)
        {
            cap.Left = x;
            field.Left = x + Kit.TextW(cap.Text, cap.Font) + Kit.Gap8;
            field.Width = fieldW;
            return Kit.Right(field);
        }

        // ---- the head of the decisionFeed and the decisionFeed
        private void BuildSessionDecisions(Panel page, int y)
        {
            Label head = Kit.Head(page, "Decisions", Kit.PadX, y);
            helpDecisions = Kit.Help(page, head, SessionDecisionsHelp, 470);

            sessionTally = Kit.Readout(page, Kit.Right(helpDecisions) + Kit.Gap12, y, Kit.HeadH,
                                       "позвано", "0/0", "зашло", "0");
            sessionTally.Visible = false;

            // A check box is a 28 px row; centred on the 20 px head line.
            chkFollow = Kit.Check(page, "Auto-scroll", 0, y - (Kit.RowH - Kit.HeadH) / 2);
            chkFollow.Left = Kit.PadX + Kit.ContentW - chkFollow.Width;
            chkFollow.Checked = followDecisions;
            chkFollow.CheckedChanged += delegate
            {
                followDecisions = chkFollow.Checked;
                if (decisionFeed != null)
                {
                    decisionFeed.Follow = followDecisions;
                    decisionFeed.Invalidate();
                }
                // Ticking it again should take him to the newest line at once,
                // not at whatever moment the next whisper happens to arrive.
                if (followDecisions) ScrollDecisionsToEnd();
            };

            decisionFeed = new FeedList
            {
                Bounds = new Rectangle(Kit.PadX, y + Kit.HeadStep, Kit.ContentW, SessionFeedH),
                EmptyText = SessionDecisionsEmpty,
                Follow = followDecisions
            };
            page.Controls.Add(decisionFeed);
        }

        // ---- the two short lists, and what he does about them
        private void BuildSessionLists(Panel page, int y)
        {
            int right = Kit.PadX + Kit.ContentW;
            int rx = Kit.PadX + SessionLeftW + Kit.Gap12;
            int rw = right - rx;

            Kit.Help(page, Kit.Head(page, "Waiting for a slot", Kit.PadX, y), SessionQueueHelp, 430);
            Kit.Help(page, Kit.Head(page, "Needs an answer", rx, y), SessionPendingHelp, 450);
            y += Kit.HeadStep;

            // Read-only text the engine fills (RefreshInvitePanes). inpPending stays a text box: the line
            // holding its caret is the one MakeTopic takes.
            inpQueue = Kit.Pane(page, Kit.PadX, y, SessionLeftW, SessionPaneH, false, true);
            inpPending = Kit.Pane(page, rx, y, rw, SessionPaneH, false, true);
            SessionEmpty(inpQueue, SessionNobody);
            SessionEmpty(inpPending, SessionNobody);
            y += SessionPaneH + Kit.Gap8;

            // Through AfterSwitchToGame, never the work itself: the click brings OUR window to the front,
            // and the hand-over has to wait for the game (WiringTests.ScreenButtonsWaitForTheGame).
            ShadButton btnPromote = Kit.Button(page, "Hand over the party", KitButton.Quiet,
                                               Kit.PadX, y, SessionLeftW);
            btnPromote.Click += delegate { AfterSwitchToGame("передача лидерства", HandOver); };

            selTopic = Kit.Select(page, rx, y, rw - SessionMakeW - Kit.Gap8, "topic");
            selTopic.SetItems(TopicIds());
            ShadButton btnMake = Kit.Button(page, "Make a topic", KitButton.Quiet,
                                            right - SessionMakeW, y, SessionMakeW);
            btnMake.Click += delegate { MakeTopic(); };
        }

        // What a read-only pane says while it is empty: Faint, where its first line would be. A multiline
        // box ignores EM_SETCUEBANNER, so this is a label over the box, gone the moment there is a line.
        private static void SessionEmpty(ShadInput pane, string text)
        {
            var lbl = new Label
            {
                Text = text,
                Font = Theme.FontBodyMedium,
                ForeColor = Theme.P.Faint,
                BackColor = Color.Transparent,   // the pane's own fill shows through, whatever the kit paints
                AutoSize = false,
                UseMnemonic = false,
                TextAlign = ContentAlignment.TopLeft,
                Cursor = Cursors.IBeam
            };
            EventHandler fit = delegate
            {
                lbl.SetBounds(pane.Inner.Left, pane.Inner.Top, Math.Max(10, pane.Inner.Width), Kit.LineH);
            };
            pane.Inner.Move += fit;
            pane.Inner.Resize += fit;
            pane.Inner.TextChanged += delegate { lbl.Visible = pane.Inner.TextLength == 0; };
            lbl.Click += delegate { pane.Inner.Focus(); };
            pane.Controls.Add(lbl);
            lbl.BringToFront();
            fit(null, EventArgs.Empty);
            lbl.Visible = pane.Inner.TextLength == 0;
        }

        // ---- texts, verbatim from the legacy builders (BuildInvites, BuildBasic)

        // Beside the old Invites page title: what auto-invite does.
        private const string SessionInviteHelp =
            "Читает СОБСТВЕННЫЙ лог игры - не смотрит в экран, не лезет в память "
            + "и сам по себе ничего не пишет, кроме строк, которые ты задал ниже.\r\n\r\n"
            + "Каждое сообщение в dm раскладывается по пяти корзинам: buy, question, "
            + "haggle, thanks, junk. /invite уходит только на buy. Ответ уходит только "
            + "на question, и только если ты написал ответ для его темы. На торг, "
            + "спасибо и мусор программа молчит.\r\n\r\n"
            + "На вопрос она ОТВЕЧАЕТ, но НЕ зовёт. Человек после ответа сам пишет '+', "
            + "и вот этот '+' уже превращается в инвайт.\r\n\r\n"
            + "Party slots - это потолок на ОТПРАВЛЕННЫЕ инвайты, а не на дошедших. На "
            + "последнем спам-цикл останавливается сам, дальше пачка твоя.\r\n\r\n"
            + "Язык ответа выбирает само сообщение: есть хоть одна кириллическая буква "
            + "- уходит русская строка, иначе английская.\r\n\r\n"
            + "Нейросеть только ВЫБИРАЕТ тему. Каждое слово, которое попадёт в чат, "
            + "написано тобой. Если gateway выключен, тормозит или недоступен, решает "
            + "встроенный словарь, и программа продолжает работать.\r\n\r\n"
            + "Вопрос, на который ответа нет, падает в 'Needs an answer'. Выбери рядом "
            + "тему и нажми 'Make a topic', чтобы завести на него ответ.";

        // helpDecisions: the columns of the decision decisionFeed.
        private const string SessionDecisionsHelp =
            "Лента решений: одна строка — одно сообщение в dm и то, что "
            + "программа по нему сделала. Новые внизу, в памяти последние 200.\r\n\r\n"
            + "Колонки слева направо:\r\n"
            + "— время;\r\n"
            + "— пауза с прошлого решения (+28s), чтобы видеть, когда затишье;\r\n"
            + "— сколько думал классификатор (1.3s), «--» значит мерить нечего;\r\n"
            + "— кто решал: gw — твой шлюз (модель), wl — встроенный список слов;\r\n"
            + "— метка и тема: BUY, QUESTION:LEVEL, HAGGLE, THANKS, JUNK;\r\n"
            + "— ник;\r\n"
            + "— само сообщение, обрезанное до 24 знаков;\r\n"
            + "— что сделано: invite N/M, answer ru, answer en, queued, "
            + "needs answer, ignore, stop — пати полная.\r\n\r\n"
            + "[+2 ctx] в конце строки значит, что решение принято не по "
            + "одному сообщению, а вместе с двумя предыдущими от этого же "
            + "человека. Так «есть» / «ещё» / «место?» тремя сообщениями "
            + "читается как одна заявка. Память — последние несколько минут "
            + "и только в пределах одного забега.\r\n\r\n"
            + "То же самое пишется в logs\\decisions-ГГГГ-ММ-ДД.txt рядом с "
            + "exe — вечер можно разобрать потом. Там чужая переписка, в git "
            + "это не едет.";

        // The decision decisionFeed while it is empty.
        private const string SessionDecisionsEmpty =
            "Здесь появятся решения по входящим сообщениям."
            + "\r\nНажми «Start», и каждое сообщение в dm добавит строку: кто написал, "
            + "что программа поняла и что сделала.";

        // helpQueue: the waiting list.
        private const string SessionQueueHelp =
            "Покупатели, которые написали, когда пачка уже была полной.\r\n\r\n"
            + "Это просто запись, а не очередь на инвайт: на новом круге "
            + "программа их НЕ зовёт. Круг достаётся тем, кто пишет сейчас, "
            + "а не тем, кто спрашивал полчаса назад и давно ушёл с другим.\r\n\r\n"
            + "Если кто-то из них всё ещё хочет - он напишет ещё раз и будет "
            + "позван как все, и тогда же пропадёт из этого списка. Позвать "
            + "любого из них руками тебе никто не мешает.\r\n\r\n"
            + "Никому из них ничего не отправлено - они не знают, что записаны. "
            + "Список хранит последние 60 ников и чистится кнопкой Reset counters.";

        // helpPending: the unanswered list and Make a topic.
        private const string SessionPendingHelp =
            "Сообщения, на которые программа отвечать не стала: тему вопроса она не "
            + "распознала, либо ответ для этой темы ты оставил пустым.\r\n\r\n"
            + "Этим людям НИЧЕГО не отправлено - отвечай сам в игре.\r\n\r\n"
            + "Если один и тот же вопрос лезет постоянно: ткни строку, выбери справа "
            + "тему, к которой он относится, и нажми Make a topic - откроется "
            + "редактор на этой теме, напиши ответ, и дальше он будет уходить "
            + "сам.\r\n\r\n"
            + "Нет подходящей темы - выбери (new topic) и заведи свою: id, "
            + "ключевые слова и два ответа.";
    }
}
