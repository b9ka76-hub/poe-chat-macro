using System;
using System.Collections.Generic;

namespace PoeChatMacro
{
    // Stage 2 of the payment design, section 11: the program takes the trades.
    // src\Collector.cs is the controller; this suite drives it off a fake clock,
    // fake eyes and a fake item reader. No game, no thread, no screen, no sleep,
    // no clipboard.
    //
    // Every name here is invented (Buyer1, Buyer2, Testy_One). Nothing is read
    // from a log, a sample or a frame, and nothing read anywhere is printed.
    //
    // The geometry the fakes hand over is NOT invented: the cell rectangles, the
    // ACCEPT and CANCEL boxes come from the owner's own frames and are measured
    // against them in TheFramesSettleTheFixture below, with his empty cells as
    // the negative class.
    //
    // The two rules the suite exists to keep, in his words:
    //   * ACCEPT is pressed only when divines were SEEN - an unread cell is not
    //     a divine, and a reading that refuses is not a divine either;
    //   * CANCEL is the cautious click. A trade the buyer has already paid into
    //     is never cancelled, so no cancel is sent while the last reading still
    //     showed something in his half.
    internal static class CollectorTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 12, 23, 22, 0, 0, DateTimeKind.Utc);
        private const string Token = "collect-1";

        // The trade window, as his frames show it (OWNER-FRAMES.md, measured in
        // TheFramesSettleTheFixture). Their grid starts at x 318, y 205; a cell
        // is 44 x 45. ACCEPT and CANCEL are the two boxes along the bottom.
        private const int Cell0X = 318, Cell0Y = 205, CellW = 44, CellH = 45;
        private const string AcceptClick = "click:377,834";
        private const string CancelClick = "click:875,834";
        private const string PlateClick = "click:1622,785";

        public static void RunAll()
        {
            TheLoopTakesTheMoney();
            NoWindowIsNoAnswer();
            AnEmptyHalfIsCancelledAfterTheWait();
            AnUnreadCellIsNotADivine();
            TheClickAndTheLogMustAgree();
            UnderpaidGetsOneReminderAndStaysInTheQueue();
            ThreeRoundsThenItStops();
            AnIncomingRequestJumpsTheQueue();
            ThreeRequestsAtOnceAreAllTaken();
            AManWhoTradedIsNeverSentAgain();
            AWindowHeOpenedHimselfIsCreditedToo();
            AStopInEveryState();
            AReadingThatRefusesWhileTheWindowIsOpen();
            OurSideMustBeProvablyEmpty();
            NeverCancelWhileHisMoneyIsInTheWindow();
            TheReminderTextIsChecked();
            NothingReadOffTheScreenIsJournalled();
            TheFramesSettleTheFixture();
        }

        // ======================================================== 1, 4, 5: the money

        private static void TheLoopTakesTheMoney()
        {
            TestKit.Suite("Collector: круг целиком - трейд, чтение, accept, подтверждение");

            Scene s = Start(Cfg(), R("Buyer1", 4), R("Buyer2", 3));
            Divines(s, 4);
            OpenOn(s, "/tradewith Buyer1", "Buyer1", Cell(0));

            Until(s, delegate { return Did(s, AcceptClick); }, 400);
            TestKit.Ok(Did(s, "read:" + Box(0)), "ячейку с его стороны навестили и прочитали");
            TestKit.Eq(Count(s, "credit"), 0, "до строки чата никому ничего не записано");

            s.W.Heard.Add(Sys("Trade accepted."));
            Until(s, delegate { return Count(s, "credit") > 0; }, 400);
            TestKit.Eq(First(s, "credit"), "credit:Buyer1:4", "строка чата - и тогда 4 дивайна записаны");
            TestKit.Ok(Index(s, "lease") < Index(s, AcceptClick), "клик был внутри аренды ввода");
            TestKit.Ok(Index(s, "release") > Index(s, AcceptClick), "аренда отпущена после клика");
            TestKit.Ok(Did(s, "mark:Buyer1:RequestSent"), "строке проставлен \"запрос отправлен\"");
            TestKit.Ok(Did(s, "mark:Buyer1:TradeOpen"), "и \"трейд открыт\"");
        }

        // ======================================================== 2: no answer

        private static void NoWindowIsNoAnswer()
        {
            TestKit.Suite("Collector: окно не открылось - \"не ответил\", следующий");

            Scene s = Start(Cfg(), R("Buyer1", 4), R("Buyer2", 3));
            s.W.LookFn = delegate { return Closed(); };
            Until(s, delegate { return Did(s, "say:/tradewith Buyer2"); }, 2000);
            TestKit.Ok(Did(s, "mark:Buyer1:NoAnswer"), "первая строка - не ответил");
            TestKit.Ok(Did(s, "say:/tradewith Buyer2"), "и очередь пошла дальше");
            TestKit.Eq(Count(s, CancelClick), 0, "отменять нечего: окна не было");
            TestKit.Eq(Count(s, "credit"), 0, "и никому ничего не записано");
        }

        // ======================================================== 3: an empty half

        private static void AnEmptyHalfIsCancelledAfterTheWait()
        {
            TestKit.Suite("Collector: его половина пуста - ждём лимит и жмём cancel");

            Scene s = Start(Cfg1(), R("Buyer1", 4));
            OpenOn(s, "/tradewith Buyer1", "Buyer1");               // open, nothing in his half
            Until(s, delegate { return s.C.View.Step == CollectStep.Waiting; }, 400);

            Tick(s, 10);
            TestKit.Eq(Count(s, CancelClick), 0, "до лимита cancel не жмём");

            Until(s, delegate { return Did(s, CancelClick); }, 2000);
            TestKit.Ok(Did(s, CancelClick), "после лимита - cancel");
            TestKit.Eq(Count(s, AcceptClick), 0, "accept не нажимали ни разу");
            TestKit.Ok(Did(s, "mark:Buyer1:NoAnswer"), "строка - \"не ответил\"");
            s.W.LookFn = delegate { return Closed(); };
            s.W.Heard.Add(Sys("Trade cancelled."));
            Drive(s, 400);
            TestKit.Eq(Count(s, "credit"), 0, "ничего не записано");
            TestKit.Ok(s.C.Finished, "и круг закончился");
        }

        // ======================================================== 4: unread is not a divine

        private static void AnUnreadCellIsNotADivine()
        {
            TestKit.Suite("Collector: непрочитанная ячейка - не дивайн");

            // one cell, and the clipboard gave nothing twice
            Scene s = Start(Cfg(), R("Buyer1", 4));
            s.W.ReadFn = delegate { return Unread("буфер пуст дважды"); };
            OpenOn(s, "/tradewith Buyer1", "Buyer1", Cell(0));
            Until(s, delegate { return Did(s, CancelClick); }, 2000);
            TestKit.Eq(Count(s, AcceptClick), 0, "accept не нажат: дивайнов не видели");
            TestKit.Ok(Did(s, CancelClick), "вместо этого - отмена после лимита");

            // something that is not a divine at all
            s = Start(Cfg(), R("Buyer1", 4));
            s.W.ReadFn = delegate { return Other(); };
            OpenOn(s, "/tradewith Buyer1", "Buyer1", Cell(0));
            Until(s, delegate { return Did(s, CancelClick); }, 2000);
            TestKit.Eq(Count(s, AcceptClick), 0, "чужой предмет - тоже не accept");

            // a divine AND an unread cell: the divine is seen, so accept, and the
            // sum is the divine alone with the row marked "?"
            s = Start(Cfg(), R("Buyer1", 4));
            s.W.ReadFn = delegate(TradeCell c) { return c.X0 == Cell(0).X0 ? Divine(4) : Unread("пусто"); };
            OpenOn(s, "/tradewith Buyer1", "Buyer1", Cell(0), Cell(1));
            Until(s, delegate { return Did(s, AcceptClick); }, 400);
            TestKit.Ok(s.C.View.Unread, "вид говорит, что одна ячейка не прочитана");
            TestKit.Eq(s.C.View.Seen, 4, "и что видели 4 дивайна");
            s.W.Heard.Add(Sys("Trade accepted."));
            Until(s, delegate { return Count(s, "credit") > 0; }, 400);
            TestKit.Eq(First(s, "credit"), "credit:Buyer1:4", "записан только прочитанный дивайн");
        }

        // ======================================================== 5: the click and the log

        private static void TheClickAndTheLogMustAgree()
        {
            TestKit.Suite("Collector: клик и строка чата должны сойтись");

            // the log says cancelled after our accept: nothing is credited
            Scene s = Start(Cfg(), R("Buyer1", 4));
            Divines(s, 4);
            OpenOn(s, "/tradewith Buyer1", "Buyer1", Cell(0));
            Until(s, delegate { return Did(s, AcceptClick); }, 400);
            s.W.Heard.Add(Sys("Trade cancelled."));
            s.W.LookFn = delegate { return Closed(); };
            Drive(s, 2000);
            TestKit.Eq(Count(s, "credit"), 0, "трейд отменён - ничего не записано");
            TestKit.Ok(Did(s, "mark:Buyer1:Queued"), "строка вернулась в очередь");

            // the log says accepted with no accept of ours in flight: still only
            // the row the window was identified as
            s = Start(Cfg(), R("Buyer1", 4));
            s.W.Heard.Add(Sys("Trade accepted."));
            Tick(s, 4);
            TestKit.Eq(Count(s, "credit"), 0, "строка чата без трейда никому ничего не пишет");
        }

        // ======================================================== 6: underpaid

        private static void UnderpaidGetsOneReminderAndStaysInTheQueue()
        {
            TestKit.Suite("Collector: недоплатил - одно напоминание и остаётся в очереди");

            Scene s = Start(Cfg(), R("Buyer1", 4));
            Divines(s, 2);
            OpenOn(s, "/tradewith Buyer1", "Buyer1", Cell(0));
            Until(s, delegate { return Did(s, AcceptClick); }, 400);
            TestKit.Ok(Did(s, AcceptClick), "что положили - то и принимаем");
            s.W.Heard.Add(Sys("Trade accepted."));
            Until(s, delegate { return Count(s, "credit") > 0; }, 400);
            TestKit.Eq(First(s, "credit"), "credit:Buyer1:2", "записано 2 из 4");
            Until(s, delegate { return Did(s, "say:@Buyer1"); }, 400);
            TestKit.Eq(Count(s, "say:@Buyer1"), 1, "ровно одно напоминание");

            // His ruling (9) over section 11's "stays in the queue": the row goes on saying 2/4 and never
            // becomes a tick, but a man who has already traded is NOT sent a second trade. So the next
            // rounds pass him by, and no second reminder is ever written either.
            s.W.LookFn = delegate { return Closed(); };
            Drive(s, 4000);
            TestKit.Eq(Count(s, "say:@Buyer1"), 1, "и дальше - ни одного второго");
            TestKit.Eq(Count(s, "say:/tradewith Buyer1"), 1, "и второго трейда он не получит");
            TestKit.Ok(!Did(s, "mark:Buyer1:Paid"), "галочку строка не получила");
        }

        // ======================================================== 7: the rounds

        private static void ThreeRoundsThenItStops()
        {
            TestKit.Suite("Collector: три круга и стоп");

            Scene s = Start(Cfg(), R("Buyer1", 4), R("Buyer2", 3));
            s.W.LookFn = delegate { return Closed(); };            // nobody ever answers
            Drive(s, 20000);
            TestKit.Ok(s.C.Finished, "круги кончились");
            TestKit.Eq(Count(s, "say:/tradewith Buyer1"), 3, "трижды позвали первого");
            TestKit.Eq(Count(s, "say:/tradewith Buyer2"), 3, "и трижды второго");
            TestKit.Eq(s.W.End.Step, CollectStep.Done, "кончилось Done");
            TestKit.Eq(s.W.EndedCount, 1, "Ended ровно один раз");
            TestKit.Eq(Count(s, "credit"), 0, "недособранное так и осталось несобранным");
        }

        // ======================================================== 8: incoming requests

        private static void AnIncomingRequestJumpsTheQueue()
        {
            TestKit.Suite("Collector: входящий трейд встаёт первым в очередь");

            Scene s = Start(Cfg(), R("Buyer1", 4), R("Buyer2", 3));
            s.W.LookFn = delegate { return Closed(); };
            Tick(s, 2);                                            // the /tradewith to Buyer1 is out
            TestKit.Ok(Did(s, "say:/tradewith Buyer1"), "первый уже позван");
            s.W.Plates.Add(Plate("Buyer2"));
            Divines(s, 3);

            Until(s, delegate { return Did(s, PlateClick); }, 400);
            TestKit.Ok(Did(s, "withdraw"), "наш висящий запрос отозван");
            s.W.LookFn = delegate { return OpenView("Buyer2", true, Cell(0)); };
            Until(s, delegate { return Did(s, AcceptClick); }, 400);
            s.W.Heard.Add(Sys("Trade accepted."));
            Until(s, delegate { return Count(s, "credit") > 0; }, 400);
            TestKit.Eq(First(s, "credit"), "credit:Buyer2:3", "деньги записаны тому, кто кинул трейд");

            // a sender who is in no row at all is left alone
            s = Start(Cfg(), R("Buyer1", 4));
            s.W.LookFn = delegate { return Closed(); };
            s.W.Plates.Add(Plate("Testy_One"));
            Tick(s, 6);
            TestKit.Eq(Count(s, PlateClick), 0, "чужого в тетради нет - плашку не трогаем");
        }

        private static void ThreeRequestsAtOnceAreAllTaken()
        {
            TestKit.Suite("Collector: три трейда подряд - разбираем все, по очереди");

            Scene s = Start(Cfg(), R("Buyer1", 4), R("Buyer2", 4), R("Buyer3", 4));
            s.W.LookFn = delegate { return Closed(); };
            Divines(s, 4);
            s.W.Plates.Add(Plate("Buyer3"));
            s.W.Plates.Add(Plate("Buyer1"));
            s.W.Plates.Add(Plate("Buyer2"));

            // each plate: accept it, the window opens with his orbs, we accept, the
            // game says so, and only then is the next plate touched.
            for (int i = 0; i < 3; i++)
            {
                string who = s.W.Plates.Count > 0 ? s.W.Plates[0].Sender : "";
                Until(s, delegate { return Count(s, PlateClick) == i + 1; }, 600);
                TestKit.Eq(Count(s, PlateClick), i + 1, "взята плашка " + (i + 1));
                s.W.LookFn = delegate { return OpenView(who, true, Cell(0)); };
                Until(s, delegate { return Count(s, AcceptClick) == i + 1; }, 600);
                s.W.Heard.Add(Sys("Trade accepted."));
                s.W.LookFn = delegate { return Closed(); };
                Until(s, delegate { return Count(s, "credit") == i + 1; }, 600);
            }
            TestKit.Eq(Credits(s), "Buyer3:4|Buyer1:4|Buyer2:4",
                "все три записаны, и в том порядке, в котором кидали");
            TestKit.Eq(Count(s, "say:/tradewith"), 0,
                "пока разбирали кучу, своих запросов не слали");
        }

        // ======================================================== 9: he already traded

        private static void AManWhoTradedIsNeverSentAgain()
        {
            TestKit.Suite("Collector: кто уже торговал - второго трейда не получит");

            Scene s = Start(Cfg(), R("Buyer1", 4));
            Divines(s, 2);
            OpenOn(s, "/tradewith Buyer1", "Buyer1", Cell(0));
            Until(s, delegate { return Did(s, AcceptClick); }, 400);
            s.W.Heard.Add(Sys("Trade accepted."));
            s.W.LookFn = delegate { return Closed(); };
            Drive(s, 8000);
            TestKit.Eq(Count(s, "say:/tradewith Buyer1"), 1, "позвали его ровно один раз");
            TestKit.Eq(First(s, "credit"), "credit:Buyer1:2", "и строка так и говорит 2 из 4");
            TestKit.Ok(!Did(s, "mark:Buyer1:Paid"), "галочки она не получила");
            TestKit.Ok(s.C.Finished, "круг закончен");
        }

        // ======================================================== 10: his own trades

        private static void AWindowHeOpenedHimselfIsCreditedToo()
        {
            TestKit.Suite("Collector: окно, открытое его рукой, тоже считается");

            Scene s = Start(Cfg(), R("Buyer1", 4), R("Buyer2", 3));
            Divines(s, 3);
            // Before anything of ours is typed, a window with Buyer2 is simply there.
            s.W.LookFn = delegate { return OpenView("Buyer2", true, Cell(0)); };
            Until(s, delegate { return Did(s, AcceptClick); }, 400);
            s.W.Heard.Add(Sys("Trade accepted."));
            Until(s, delegate { return Count(s, "credit") > 0; }, 400);
            TestKit.Eq(First(s, "credit"), "credit:Buyer2:3", "записано второму, с кем окно и было");
            TestKit.Eq(Count(s, "say:/tradewith Buyer2"), 0, "мы ему ничего не слали");

            // a window we cannot put a name to: nothing is clicked and nobody is credited
            s = Start(Cfg(), R("Buyer1", 4));
            s.W.LookFn = delegate { return OpenView(null, true, Cell(0)); };
            Drive(s, 60);
            TestKit.Eq(Count(s, AcceptClick), 0, "безымянное окно не трогаем");
            TestKit.Eq(Count(s, CancelClick), 0, "и не отменяем - это его собственный трейд");
            TestKit.Eq(Count(s, "credit"), 0, "и никому ничего не пишем");
        }

        // ======================================================== the stop

        private static void AStopInEveryState()
        {
            TestKit.Suite("Collector: стоп посреди каждого состояния");

            // picking / asking
            Scene s = Start(Cfg(), R("Buyer1", 4));
            s.W.LookFn = delegate { return Closed(); };
            Tick(s, 2);
            s.C.Cancel(CollectWhy.StoppedByOwner, "Stop");
            Drive(s, 10);
            TestKit.Ok(s.C.Finished, "в ожидании окна стоп останавливает");
            TestKit.Ok(Did(s, "withdraw"), "и забирает свою строку из очереди печати");

            // waiting for his orbs: the window stays open, and we do NOT cancel it
            s = Start(Cfg(), R("Buyer1", 4));
            OpenOn(s, "/tradewith Buyer1", "Buyer1");
            Until(s, delegate { return s.C.View.Step == CollectStep.Waiting; }, 400);
            s.C.Cancel(CollectWhy.StoppedByOwner, "Stop");
            Drive(s, 10);
            TestKit.Eq(Count(s, CancelClick), 0, "открытое окно оставлено ему, а не отменено за спиной");
            TestKit.Eq(s.W.End.Why, CollectWhy.StoppedByOwner, "причина - его стоп");

            // inside the reading block, between two cells
            s = Start(Cfg(), R("Buyer1", 4));
            Divines(s, 4);
            s.W.AfterRead = delegate { s.C.Cancel(CollectWhy.StoppedByOwner, "Stop"); };
            OpenOn(s, "/tradewith Buyer1", "Buyer1", Cell(0), Cell(1));
            Drive(s, 40);
            TestKit.Eq(Count(s, AcceptClick), 0, "accept после стопа не жмём");
            TestKit.Eq(Count(s, "read"), 1, "и вторую ячейку уже не читаем");
            TestKit.Ok(Index(s, "release") > Index(s, "read:" + Box(0)), "аренда ввода отпущена");

            // the panic key inside the same block
            s = Start(Cfg(), R("Buyer1", 4));
            Divines(s, 4);
            s.W.AfterRead = delegate { s.W.Panic = true; };
            OpenOn(s, "/tradewith Buyer1", "Buyer1", Cell(0), Cell(1));
            Drive(s, 40);
            TestKit.Eq(Count(s, AcceptClick), 0, "паника - клика нет");
            TestKit.Eq(s.W.End.Why, CollectWhy.Panic, "причина - паника");

            // waiting for the game's own line after our accept
            s = Start(Cfg(), R("Buyer1", 4));
            Divines(s, 4);
            OpenOn(s, "/tradewith Buyer1", "Buyer1", Cell(0));
            Until(s, delegate { return Did(s, AcceptClick); }, 400);
            s.C.Cancel(CollectWhy.StoppedByOwner, "Stop");
            Drive(s, 10);
            TestKit.Eq(Count(s, "credit"), 0, "без строки чата деньги не записываются даже на стопе");
            TestKit.Ok(s.C.Finished, "и запуск кончился");

            // typing held is a PAUSE, not a stop: the sender is busy with somebody else's line, and the
            // collection waits for it instead of giving up on the party.
            s = Start(Cfg(), R("Buyer1", 4));
            Divines(s, 4);
            OpenOn(s, "/tradewith Buyer1", "Buyer1", Cell(0));
            Until(s, delegate { return s.C.View.Step == CollectStep.Waiting; }, 400);
            s.W.Held = true;
            Tick(s, 60);
            TestKit.Ok(!s.C.Finished, "печать удержана - сбор не встал");
            TestKit.Ok(s.C.View.Held, "и вид говорит, что печать удержана");
            TestKit.Eq(Count(s, AcceptClick), 0, "и ничего не нажато");
            s.W.Held = false;
            Until(s, delegate { return Did(s, AcceptClick); }, 400);
            TestKit.Ok(Did(s, AcceptClick), "отпустили - и сбор пошёл дальше");

            // the game window goes away
            s = Start(Cfg(), R("Buyer1", 4));
            s.W.LookFn = delegate { return Closed(); };
            Tick(s, 2);
            s.W.InFront = false;
            Drive(s, 20);
            TestKit.Ok(s.C.Finished, "окно игры ушло - сбор встал");
            TestKit.Eq(s.W.End.Why, CollectWhy.NoGame, "причина - нет окна игры");
        }

        // ======================================================== the eyes refuse

        private static void AReadingThatRefusesWhileTheWindowIsOpen()
        {
            TestKit.Suite("Collector: чтение отказалось, а окно открыто");

            Scene s = Start(Cfg(), R("Buyer1", 4));
            Divines(s, 4);
            OpenOn(s, "/tradewith Buyer1", "Buyer1", Cell(0));
            Until(s, delegate { return s.C.View.Step == CollectStep.Reading; }, 400);
            s.W.LookFn = delegate { return Blind("окно не разобрать"); };
            Drive(s, 200);
            TestKit.Eq(Count(s, AcceptClick), 0, "по слепому чтению accept не жмём");
            TestKit.Eq(Count(s, CancelClick), 0, "и cancel тоже: в прошлый раз там лежали дивайны");
            TestKit.Eq(s.W.End.Why, CollectWhy.EyesRefused, "встали и сказали, почему");
            TestKit.Eq(Count(s, "credit"), 0, "ничего не записано");
        }

        private static void OurSideMustBeProvablyEmpty()
        {
            TestKit.Suite("Collector: наша половина должна быть доказанно пустой");

            Scene s = Start(Cfg(), R("Buyer1", 4));
            Divines(s, 4);
            s.W.LookFn = delegate { return OpenView("Buyer1", false, Cell(0)); };   // no placeholder
            Drive(s, 200);
            TestKit.Eq(Count(s, AcceptClick), 0, "без надписи-заглушки accept не жмём");
            TestKit.Eq(Count(s, CancelClick), 0, "и его деньги не отменяем");
            TestKit.Eq(s.W.End.Why, CollectWhy.OurSideNotEmpty, "встали и сказали, почему");
        }

        private static void NeverCancelWhileHisMoneyIsInTheWindow()
        {
            TestKit.Suite("Collector: пока в его половине лежат дивайны - никаких cancel");

            // the orbs are there, the reading says so, and the wait runs out: the
            // run stops with the window open rather than cancelling a paid trade.
            Scene s = Start(Cfg(), R("Buyer1", 4));
            Divines(s, 4);
            OpenOn(s, "/tradewith Buyer1", "Buyer1", Cell(0));
            Until(s, delegate { return Did(s, AcceptClick); }, 400);
            Drive(s, 4000);                                         // no log line ever comes
            TestKit.Eq(Count(s, CancelClick), 0, "лимит вышел, но отменять его оплату мы не стали");
            TestKit.Eq(s.W.End.Why, CollectWhy.NotConfirmed, "встали на \"не подтверждено\"");
            TestKit.Eq(Count(s, "credit"), 0, "и без строки чата ничего не записали");

            // but when his half has gone empty again, the cancel is allowed
            s = Start(Cfg(), R("Buyer1", 4));
            Divines(s, 4);
            OpenOn(s, "/tradewith Buyer1", "Buyer1", Cell(0));
            Until(s, delegate { return Did(s, AcceptClick); }, 400);
            s.W.LookFn = delegate { return OpenView("Buyer1", true); };   // he took them back
            Until(s, delegate { return Did(s, CancelClick); }, 4000);
            TestKit.Ok(Did(s, CancelClick), "он забрал орбы - окно можно закрыть");
        }

        // ======================================================== the words

        private static void TheReminderTextIsChecked()
        {
            TestKit.Suite("Collector: текст напоминания");

            TestKit.Eq(Collector.RemindLine("@{name} оплати {left} div", "Buyer1", 4, 2),
                "@Buyer1 оплати 2 div", "подстановка имени и остатка");
            TestKit.Eq(Collector.RemindLine("@{name} {paid} из {price}", "Buyer1", 4, 2),
                "@Buyer1 2 из 4", "уплачено и цена");
            TestKit.Eq(Collector.RemindLine("", "Buyer1", 4, 2), "", "пустая строка - молчим");
            TestKit.Eq(Collector.RemindLine("оплати {left} div", "Buyer1", 4, 2), null,
                "строка не в шёпот - не годится");
            TestKit.Eq(Collector.RemindLine("@{name} /leave", "Buyer1", 4, 2), null,
                "команду под видом шёпота не шлём");

            CollectSettings cfg = Cfg();
            cfg.Rounds = 0;
            TestKit.Eq(CollectSettings.Ready(cfg), "кругов не задано", "ноль кругов - не готово");
            cfg = Cfg();
            cfg.WindowMs = 0;
            TestKit.Eq(CollectSettings.Ready(cfg), "нет времени ожидания окна", "нулевой лимит - не готово");
            cfg = Cfg();
            cfg.Remind = "оплати";
            TestKit.Eq(CollectSettings.Ready(cfg), "напоминание не похоже на шёпот", "и текст проверен");
        }

        private static void NothingReadOffTheScreenIsJournalled()
        {
            TestKit.Suite("Collector: прочитанное с экрана в журнал не попадает");

            const string Read = "Testy_One";
            Scene s = Start(Cfg(), R("Buyer1", 4));
            Divines(s, 4);
            s.W.ReadFn = delegate { return Unread("в буфере \"" + Read + "\""); };
            s.W.LookFn = delegate { return OpenView(Read, true, Cell(0)); };
            Drive(s, 400);
            TestKit.Eq(Logged(s, Read), 0, "прочитанного с экрана ника в журнале нет");
            TestKit.Ok(s.C.View.Detail.IndexOf(Read, StringComparison.Ordinal) < 0, "и в виде нет");
            TestKit.Eq(Logged(s, "буфер"), 0, "и текста из буфера обмена в журнале нет");
        }

        // ======================================================== the frames

        // The one measured test of this suite. The geometry the fakes above hand
        // the loop is HIS, so it is checked against his own frames - and the
        // negative class is in the same frames: the empty cells beside the full
        // one, and a frame with no trade window at all.
        //
        // Grey is FrameEyes.LoadGrey's own (R+G+B)/3, so these numbers are the
        // bytes the live grab would hand the eyes.
        private static void TheFramesSettleTheFixture()
        {
            TestKit.Suite("Collector: кадры владельца подтверждают геометрию");

            string dir = GameEyesTests.FramesDir();
            if (dir.Length == 0)
            {
                TestKit.Skip("геометрия окна трейда", "POE_FRAMES не задан");
                return;
            }

            int w, h;
            byte[] offer = FrameEyes.LoadGrey(
                System.IO.Path.Combine(dir, "trade-window-their-offer-1920x1080.png"), out w, out h);
            if (offer == null || w != 1920 || h != 1080)
            {
                TestKit.Skip("геометрия окна трейда", "нет кадра trade-window-their-offer-1920x1080.png");
                return;
            }
            int w2, h2;
            byte[] plate = FrameEyes.LoadGrey(
                System.IO.Path.Combine(dir, "trade-request-plate-and-cancelled-1920x1080.png"), out w2, out h2);

            // 1. the window is open: the TRADE title band is lit in the frame that
            //    has the window and holds not one bright pixel in the frame that
            //    has none.
            double titleOpen = Ink(offer, w, h, 560, 82, 700, 106, 110);
            TestKit.Ok(titleOpen > 0.20, "шапка TRADE горит на кадре с окном: " + Pc(titleOpen));
            if (plate != null && w2 == 1920)
            {
                double titleShut = Ink(plate, w2, h2, 560, 82, 700, 106, 110);
                TestKit.Ok(titleShut < 0.01,
                    "и на кадре без окна её нет: " + Pc(titleShut) + " против " + Pc(titleOpen));
                double acceptShut = Ink(plate, w2, h2, 300, 818, 455, 850, 110);
                TestKit.Ok(acceptShut < 0.01, "кнопки ACCEPT там тоже нет: " + Pc(acceptShut));
            }
            else TestKit.Skip("отрицательный класс окна", "нет кадра trade-request-plate-and-cancelled");

            // 2. the cell the fakes call filled really holds something, and the
            //    cells beside it in the SAME frame really do not.
            double full = Lit(offer, w, h, Cell(0), 60);
            TestKit.Ok(full > 0.15, "первая ячейка его половины занята: " + Pc(full));
            double[] empties = new double[]
            {
                Lit(offer, w, h, Cell(1), 60), Lit(offer, w, h, Cell(2), 60),
                Lit(offer, w, h, Below(0), 60), Lit(offer, w, h, Below(1), 60)
            };
            double worst = 0;
            for (int i = 0; i < empties.Length; i++) if (empties[i] > worst) worst = empties[i];
            TestKit.Ok(worst < 0.02, "а соседние - пусты, худшая из них " + Pc(worst));
            TestKit.Ok(full / Math.Max(worst, 0.0001) > 10,
                "запас между занятой и пустой: " + ((int)(full / Math.Max(worst, 0.0001))) + "x");

            // 3. our side: the placeholder line is there. There is NO frame with
            //    anything on our side, so this has no negative class - which is
            //    exactly why the loop treats a missing placeholder as "not empty"
            //    and refuses to press ACCEPT (OurSideMustBeProvablyEmpty above).
            double ours = Ink(offer, w, h, 450, 650, 800, 682, 110);
            TestKit.Ok(ours > 0.01, "надпись-заглушка на нашей половине видна: " + Pc(ours));
            TestKit.Skip("наша половина с предметом", "такого кадра нет - отсутствие заглушки = отказ");
        }

        private static string Pc(double x) { return ((int)(x * 10000) / 100.0) + "%"; }

        private static double Ink(byte[] g, int w, int h, int x0, int y0, int x1, int y1, int over)
        {
            if (g == null || x0 < 0 || y0 < 0 || x1 > w || y1 > h || x1 <= x0 || y1 <= y0) return -1;
            int n = 0, all = 0;
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    all++;
                    if (g[y * w + x] > over) n++;
                }
            return all == 0 ? -1 : (double)n / all;
        }

        private static double Lit(byte[] g, int w, int h, TradeCell c, int over)
        {
            return Ink(g, w, h, c.X0, c.Y0, c.X1, c.Y1, over);
        }

        // ======================================================== the fake world

        private sealed class Scene
        {
            public World W;
            public Collector C;
        }

        private sealed class World : ICollectWorld, ITradeEyes, IItemReader
        {
            public DateTime At = T0;
            public bool InFront = true, Held, Panic;
            public readonly List<string> Did = new List<string>();
            public readonly List<string> Log = new List<string>();
            public readonly List<FeedParse> Heard = new List<FeedParse>();
            public readonly List<TradeRequest> Plates = new List<TradeRequest>();
            public Func<TradeView> LookFn;
            public Func<TradeCell, ItemText> ReadFn;
            public bool TypeAtOnce = true, LeaseOk = true, ClickOk = true;
            public string ClickError = "клик не прошёл";
            public Action<string> AfterSay;
            public Action AfterRead;
            public int EndedCount;
            public CollectView End;
            public object EndToken;
            private int said;

            public DateTime Now { get { return At; } }
            public bool GameInFront() { return InFront; }
            public bool TypingHeld() { return Held; }
            public bool PanicDown() { return Panic; }

            public TradeView Look()
            {
                return LookFn == null ? Closed() : LookFn();
            }

            public ItemText Read(TradeCell cell)
            {
                Did.Add("read:" + cell.X0 + "," + cell.Y0);
                ItemText t = ReadFn == null ? Unread("нет чтения") : ReadFn(cell);
                if (AfterRead != null) AfterRead();
                return t;
            }

            public TradeRequest[] Requests() { return Plates.ToArray(); }

            public void TookRequest(TradeRequest r)
            {
                for (int i = 0; i < Plates.Count; i++)
                    if (Plates[i] == r) { Plates.RemoveAt(i); return; }
            }

            public List<FeedParse> TakeHeard()
            {
                List<FeedParse> xs = new List<FeedParse>(Heard);
                Heard.Clear();
                return xs;
            }

            public LineTicket Say(string line)
            {
                Did.Add("say:" + line);
                said++;
                LineTicket t = new LineTicket(said, LineSource.Handover, line, this, At,
                    TypeAtOnce ? TicketState.Typed : TicketState.Queued, "");
                if (AfterSay != null) AfterSay(line);
                return t;
            }

            public void Withdraw(object token, string why) { Did.Add("withdraw:" + why); }

            public InputLease EnterInput(int timeoutMs)
            {
                if (!LeaseOk) { Did.Add("lease-refused"); return new InputLease((Action)null, false, "занято"); }
                Did.Add("lease");
                return new InputLease(delegate { Did.Add("release"); }, true, "");
            }

            public bool Click(int x, int y, out string error)
            {
                Did.Add("click:" + x + "," + y);
                error = ClickOk ? "" : ClickError;
                return ClickOk;
            }

            public void CursorBack() { Did.Add("cursorback"); }
            public void Journal(string line) { Log.Add(line); }

            public void Credit(string name, int divines)
            {
                Did.Add("credit:" + name + ":" + divines);
            }

            public void Mark(string name, PayState state)
            {
                Did.Add("mark:" + name + ":" + state);
            }

            public void Ended(object token, CollectView end)
            {
                Did.Add("ended:" + end.Step + "/" + end.Why);
                EndedCount++;
                End = end;
                EndToken = token;
            }
        }

        // ======================================================== scenes

        private static CollectSettings Cfg()
        {
            CollectSettings c = new CollectSettings();
            c.Rounds = 3;
            c.WindowMs = 12000;
            c.ItemsMs = 25000;
            c.AcceptMs = 30000;
            c.Remind = "@{name} ты закинул {paid} из {price} div, добрось {left}";
            return c;
        }

        // One round, for the cases that are about a single window.
        private static CollectSettings Cfg1()
        {
            CollectSettings c = Cfg();
            c.Rounds = 1;
            return c;
        }

        private static CollectRow R(string name, int price)
        {
            CollectRow r = new CollectRow();
            r.Name = name;
            r.Price = price;
            r.Paid = 0;
            return r;
        }

        private static Scene Start(CollectSettings cfg, params CollectRow[] rows)
        {
            Scene s = new Scene();
            s.W = new World();
            s.C = new Collector(s.W, s.W, s.W, cfg, rows, Token, s.W.At);
            return s;
        }

        // Every cell reads the same stack of divines.
        private static void Divines(Scene s, int stack)
        {
            s.W.ReadFn = delegate { return Divine(stack); };
        }

        // When `line` is typed, the window opens with those cells filled.
        private static void OpenOn(Scene s, string line, string partner, params TradeCell[] filled)
        {
            s.W.LookFn = delegate { return Closed(); };
            s.W.AfterSay = delegate(string typed)
            {
                if (!string.Equals(typed, line, StringComparison.Ordinal)) return;
                s.W.LookFn = delegate { return OpenView(partner, true, filled); };
            };
        }

        // ======================================================== driving

        private static void Tick(Scene s, int times)
        {
            for (int i = 0; i < times; i++)
            {
                int ms = s.C.Tick();
                if (ms < 0) return;
                s.W.At = s.W.At.AddMilliseconds(ms <= 0 ? 1 : ms);
            }
        }

        private static void Drive(Scene s, int maxTicks) { Tick(s, maxTicks); }

        private static void Until(Scene s, Func<bool> stop, int maxTicks)
        {
            for (int i = 0; i < maxTicks; i++)
            {
                if (stop()) return;
                int ms = s.C.Tick();
                if (ms < 0) return;
                s.W.At = s.W.At.AddMilliseconds(ms <= 0 ? 1 : ms);
                if (stop()) return;
            }
        }

        // ======================================================== reading the effects

        private static bool Did(Scene s, string what)
        {
            for (int i = 0; i < s.W.Did.Count; i++)
                if (s.W.Did[i].StartsWith(what, StringComparison.Ordinal)) return true;
            return false;
        }

        private static int Count(Scene s, string what)
        {
            int n = 0;
            for (int i = 0; i < s.W.Did.Count; i++)
                if (s.W.Did[i].StartsWith(what, StringComparison.Ordinal)) n++;
            return n;
        }

        private static int Index(Scene s, string what)
        {
            for (int i = 0; i < s.W.Did.Count; i++)
                if (s.W.Did[i].StartsWith(what, StringComparison.Ordinal)) return i;
            return -1;
        }

        private static string First(Scene s, string what)
        {
            int i = Index(s, what);
            return i < 0 ? "" : s.W.Did[i];
        }

        // Every credit in order, without the word: "Buyer1:4|Buyer2:3".
        private static string Credits(Scene s)
        {
            List<string> xs = new List<string>();
            for (int i = 0; i < s.W.Did.Count; i++)
                if (s.W.Did[i].StartsWith("credit:", StringComparison.Ordinal))
                    xs.Add(s.W.Did[i].Substring("credit:".Length));
            return string.Join("|", xs.ToArray());
        }

        private static int Logged(Scene s, string what)
        {
            int n = 0;
            for (int i = 0; i < s.W.Log.Count; i++)
                if (s.W.Log[i].IndexOf(what, StringComparison.OrdinalIgnoreCase) >= 0) n++;
            return n;
        }

        // ======================================================== builders

        // Cell i of the top row of their grid, and the cell under it.
        private static TradeCell Cell(int i)
        {
            TradeCell c = new TradeCell();
            c.X0 = Cell0X + i * CellW;
            c.Y0 = Cell0Y;
            c.X1 = c.X0 + CellW;
            c.Y1 = c.Y0 + CellH;
            return c;
        }

        private static TradeCell Below(int i)
        {
            TradeCell c = Cell(i);
            c.Y0 += CellH;
            c.Y1 += CellH;
            return c;
        }

        private static string Box(int i) { return Cell(i).X0 + "," + Cell(i).Y0; }

        private static TradeCell Button(int x0, int y0, int x1, int y1)
        {
            TradeCell c = new TradeCell();
            c.X0 = x0; c.Y0 = y0; c.X1 = x1; c.Y1 = y1;
            return c;
        }

        private static TradeView OpenView(string partner, bool ourSideEmpty, params TradeCell[] filled)
        {
            TradeView v = new TradeView();
            v.Seen = TradeSeen.Open;
            v.OurSideEmpty = ourSideEmpty;
            v.TheirFilled = filled == null ? new TradeCell[0] : filled;
            v.Accept = Button(300, 818, 455, 850);
            v.Cancel = Button(800, 818, 950, 850);
            v.PartnerName = partner;
            return v;
        }

        private static TradeView Closed()
        {
            TradeView v = new TradeView();
            v.Seen = TradeSeen.Closed;
            v.TheirFilled = new TradeCell[0];
            return v;
        }

        private static TradeView Blind(string why)
        {
            TradeView v = new TradeView();
            v.Seen = TradeSeen.CannotSee;
            v.Why = why;
            v.TheirFilled = new TradeCell[0];
            return v;
        }

        private static ItemText Divine(int stack)
        {
            ItemText t = new ItemText();
            t.IsDivine = true;
            t.Stack = stack;
            return t;
        }

        private static ItemText Unread(string why)
        {
            ItemText t = new ItemText();
            t.Unread = true;
            t.Why = why;
            return t;
        }

        private static ItemText Other()
        {
            ItemText t = new ItemText();
            t.IsDivine = false;
            t.Stack = 0;
            return t;
        }

        private static TradeRequest Plate(string sender)
        {
            TradeRequest r = new TradeRequest();
            r.Sender = sender;
            r.Accept = Button(1545, 770, 1700, 800);
            return r;
        }

        private static FeedParse Sys(string text)
        {
            FeedParse f = new FeedParse();
            f.Channel = FeedChannel.System;
            f.Name = "";
            f.Tag = "";
            f.Text = text;
            return f;
        }
    }
}
