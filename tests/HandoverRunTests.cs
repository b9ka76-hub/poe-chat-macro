using System;
using System.Collections.Generic;

namespace PoeChatMacro
{
    // The automatic handover's controller (design v5, section 10.4), driven off
    // a fake clock and a fake world: no game, no thread, no screen, no sleep.
    //
    // Every name here is invented (Runner1, Buyer2...). Nothing is read from a
    // log, a sample or a frame, and nothing read anywhere is printed.
    //
    // The two tests the blockers are about are 24-26: the next-round countdown
    // keeps Finished FALSE and Token unchanged while it ticks (D2), which is
    // what lets the form's HandoverRunning() deliver a cancel to it - a stop
    // means stop (B-2).
    internal static class HandoverRunTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 12, 23, 21, 0, 0, DateTimeKind.Utc);
        private const string Runner = "Runner1";
        private const string Account = "Runner#1234";
        private const string Token = "token-1";
        private const int AimX = 300, AimY = 400;

        public static void RunAll()
        {
            TheHandoverWalksItsTable();
            EveryStepThatCannotConfirmStopsThere();
            ACancelStopsBeforeTheNextEffect();
            PanicInsideTheBlockStopsTheClick();
            TimeRunsOnlyWhileItCanBeSeen();
            AFlappingPanelIsNotFull();
            NoSeatForTheRunner();
            TheGameSaysNo();
            ABuyerLeftWhileTheRunnerWasComing();
            AWrongLeaderIsNotConfirmed();
            NoticesMustBeSeenBeforeTheClick();
            TheRunnerAlreadyInIsNotInvitedAgain();
            AfterTheClickNothingIsWithdrawnOnTime();
            TheSayTextIsChecked();
            ACommitRefusedEndsBeforeAnything();
            TheMenuRetryReadsTheRowsAgain();
            ALeaveNeedsANoticeOrTwoReadings();
            AnyNoticeThisRoundOpensTheGate();
            TheLeaderCountIsTakenAtTheClick();
            TheBaselineMustHaveSeenTheWholeStack();
            TheGameIsAskedForAgainAfterTheRead();
            TheLeaveHasABaselineToo();
            TheButtonWorksFromTheAccountAlone();
            EveryReplyHasAWhy();
            TheRunnerAlreadyInArmsAtSlots();
            EscapeAfterACancelClosesOurMenu();
            NoLeaderNoticeSilences();
            TheNextRoundWaitsHisMinutes();
            AStopCancelsTheCountdown();
            TheCountdownIsWallClockAndNotObservable();
            TheShortPartyGateIsSlotsAndNotTheArm();
            NothingReadOffTheScreenIsJournalled();
        }

        // ============================================================ 1. the table

        private static void TheHandoverWalksItsTable()
        {
            TestKit.Suite("Handover: the table, start to finish");

            Scene s = Start(Cfg());
            s.Notices.Add(N(NoticeKind.Joined, "Buyer4"));          // the gate's notice, read while watching
            s.W.AfterSay = delegate(string line)
            {
                if (line.StartsWith("/invite", StringComparison.Ordinal)) s.People.Add(Runner);
            };

            Until(s, delegate { return Said(s, "click"); }, 400);
            TestKit.Eq(s.Run.View.Phase, HandoverPhase.AfterClick, "после клика фаза AfterClick");
            s.Notices.Add(N(NoticeKind.BecameLeader, Runner));      // the game answers the promote

            Until(s, delegate { return Said(s, "say:%"); }, 400);
            // The echo of the party line, as ChatLog really hands one over: the leading "%" is the channel
            // prefix we TYPE, and the reader consumes it as the channel ("%Name: text" -> Party / "text").
            // Fed whole, this step was green on a line the game can never write, and the e2e round that goes
            // through the real reader stopped at NotAnnounced.
            s.W.Heard.Add(PartyLine("Owner1", EchoOf(s.Say)));

            Until(s, delegate { return Said(s, "say:/leave"); }, 400);
            Tick(s, 2);                                             // the leave is typed, then confirmed
            s.Notices.Add(N(NoticeKind.YouLeft, ""));
            Drive(s, 400);

            TestKit.Eq(Acts(s.W),
                "commit|say:/invite Runner1|lease|rightclick:" + Row(4) + "|aim:" + Row(4)
                + "|click:" + AimX + "," + AimY + "|release|"
                + "say:" + s.Say + "|say:/leave|ended:Done/None",
                "порядок действий: коммит, инвайт, аренда ввода, правый клик, прицел, клик, строка, /leave");
            TestKit.Eq(s.W.EndedCount, 1, "Ended ровно один раз");
            TestKit.Eq(s.W.End.Step, HandoverStep.Done, "кончилось Done");
            TestKit.Eq(s.W.End.Why, HandoverWhy.None, "и без причины отказа");
            TestKit.Eq(s.W.EndToken, Token, "Ended пришёл с токеном этого запуска");
            TestKit.Eq(s.W.SaidToken, Token,
                       "и каждая сказанная строка - со своим, а не с тем, что окно держит сейчас");
            TestKit.Ok(s.Run.Finished, "без следующего набора запуск закончен");
            TestKit.Eq(s.Run.View.NextRoundIn, -1, "обратного отсчёта нет");
            TestKit.Eq(s.W.NextRoundCount, 0, "и следующий раунд не открывался");
            int before = s.W.Did.Count;
            TestKit.Eq(s.Run.Tick(), -1, "после конца Tick отвечает -1");
            TestKit.Eq(s.W.Did.Count, before, "и ничего больше не делает");
        }

        // ============================================================ 2. give-ups

        private static void EveryStepThatCannotConfirmStopsThere()
        {
            TestKit.Suite("Handover: что не подтвердилось - там и встало");

            // the invite is never typed
            Scene s = Start(Cfg());
            s.Notices.Add(N(NoticeKind.Joined, "Buyer4"));
            s.W.TypeAtOnce = false;
            Drive(s, 400);
            TestKit.Eq(s.W.End.Why, HandoverWhy.InviteNotTyped, "инвайт не напечатан - InviteNotTyped");
            TestKit.Eq(s.W.End.Phase, HandoverPhase.BeforeClick, "до клика");
            TestKit.Ok(Did(s, "withdraw:InviteNotTyped"), "строки отозваны (до клика)");
            TestKit.Ok(!Did(s, "rightclick"), "правого клика не было");
            TestKit.Ok(!Did(s, "escape"), "и Escape не нужен: меню не открывали");
            TestKit.Ok(Did(s, "keep:InviteNotTyped"), "кадр сохранён");

            // the runner never comes
            s = Start(Cfg());
            s.Notices.Add(N(NoticeKind.Joined, "Buyer4"));
            Drive(s, 2000);
            TestKit.Eq(s.W.End.Why, HandoverWhy.RunnerDidNotJoin, "бегун не пришёл - RunnerDidNotJoin");
            TestKit.Ok(!Did(s, "lease"), "аренда ввода не бралась");

            // the menu never shows the caption: one retry, then PromoteNotFound
            s = AtTheMenu(Cfg());
            s.W.Aimed = NotFound("caption not found", "");
            Drive(s, 400);
            TestKit.Eq(s.W.End.Why, HandoverWhy.PromoteNotFound, "кнопки лидерки нет - PromoteNotFound");
            TestKit.Ok(!Did(s, "click:"), "клика не было");
            TestKit.Eq(Count(s, "aim"), 2, "прицел пробовали дважды (один повтор)");

            // the party line is typed but never echoes
            s = AfterTheClick(Cfg());
            s.Notices.Add(N(NoticeKind.BecameLeader, Runner));
            Until(s, delegate { return Said(s, "say:%"); }, 400);
            Drive(s, 400);
            TestKit.Eq(s.W.End.Why, HandoverWhy.NotAnnounced, "эха не было - NotAnnounced");
            TestKit.Eq(s.W.End.Phase, HandoverPhase.AfterClick, "после клика");
            TestKit.Ok(!Did(s, "say:/leave"), "/leave до эха не печатается");
            TestKit.Ok(!Did(s, "withdraw:NotAnnounced"), "после клика по лимиту ничего не отзывается");

            // /leave is typed but nothing confirms it
            s = AfterTheClick(Cfg());
            s.Notices.Add(N(NoticeKind.BecameLeader, Runner));
            Until(s, delegate { return Said(s, "say:%"); }, 400);
            s.W.Heard.Add(PartyLine("Owner1", EchoOf(s.Say)));
            Until(s, delegate { return Said(s, "say:/leave"); }, 400);
            Drive(s, 400);
            TestKit.Eq(s.W.End.Why, HandoverWhy.DidNotLeave, "выход не подтверждён - DidNotLeave");
            TestKit.Eq(s.W.EndedCount, 1, "Ended всё равно один раз");
            TestKit.Ok(Did(s, "keep:DidNotLeave"), "и кадр сохранён");
        }

        // ============================================================ 3-4. cancel, panic

        private static void ACancelStopsBeforeTheNextEffect()
        {
            TestKit.Suite("Handover: отмена останавливает до следующего действия");

            // while only watching: no failure at all
            Scene s = Start(Cfg());
            Tick(s, 1);
            s.Run.Cancel(HandoverWhy.StoppedByOwner, "Stop");
            Drive(s, 10);
            TestKit.Eq(s.W.End.Step, HandoverStep.NotReady, "во время наблюдения отмена - не провал");
            TestKit.Eq(s.W.End.Why, HandoverWhy.None, "без причины");
            TestKit.Eq(s.W.End.Detail, "запуск остановлен", "и словами владельца");
            TestKit.Ok(!Did(s, "withdraw"), "отзывать нечего: ничего не печаталось");

            // before the click: Failed, and the lines go back
            s = Start(Cfg());
            s.Notices.Add(N(NoticeKind.Joined, "Buyer4"));
            Until(s, delegate { return Said(s, "say:/invite"); }, 400);
            s.Run.Cancel(HandoverWhy.StoppedByOwner, "Stop");
            Drive(s, 10);
            TestKit.Eq(s.W.End.Step, HandoverStep.Failed, "после коммита отмена - провал");
            TestKit.Eq(s.W.End.Why, HandoverWhy.StoppedByOwner, "StoppedByOwner");
            TestKit.Ok(Did(s, "withdraw:StoppedByOwner"), "строки отозваны");
            TestKit.Ok(!Did(s, "keep:StoppedByOwner"), "его же стоп улик не копит");

            // between the right-click and the click, inside the lease
            s = AtTheMenu(Cfg());
            s.W.AfterAim = delegate { s.Run.Cancel(HandoverWhy.StoppedByOwner, "Stop"); };
            Drive(s, 20);
            TestKit.Ok(!Did(s, "click:"), "клика после отмены нет");
            TestKit.Eq(Count(s, "escape"), 1, "наше меню закрыто одним Escape");
            TestKit.Ok(Did(s, "cursorback"), "курсор возвращён");
            TestKit.Ok(Index(s, "release") > Index(s, "escape"), "аренда ввода отпущена последней");

            // after the click: the waiting stops, the lines stay
            s = AfterTheClick(Cfg());
            s.Run.Cancel(HandoverWhy.StoppedByOwner, "Stop");
            Drive(s, 10);
            TestKit.Eq(s.W.End.Why, HandoverWhy.StoppedByOwnerAfterClick, "после клика - StoppedByOwnerAfterClick");
            TestKit.Ok(!Did(s, "withdraw"), "и строки не отзываются (иначе он остался бы рядовым в пати)");
        }

        private static void PanicInsideTheBlockStopsTheClick()
        {
            TestKit.Suite("Handover: паника внутри блока клика");

            Scene s = AtTheMenu(Cfg());
            s.W.AfterAim = delegate { s.W.Panic = true; };
            Drive(s, 20);
            TestKit.Ok(!Did(s, "click:"), "клика нет");
            TestKit.Eq(s.W.End.Why, HandoverWhy.Panic, "причина - Panic");
            TestKit.Ok(Did(s, "withdraw:Panic"), "паника отзывает строки");
            TestKit.Eq(Count(s, "escape"), 0, "Escape при панике не шлём");

            // and after the click the panic still takes the lines back
            s = AfterTheClick(Cfg());
            s.W.Panic = true;
            Drive(s, 10);
            TestKit.Eq(s.W.End.Why, HandoverWhy.Panic, "после клика тоже Panic");
            TestKit.Ok(Did(s, "withdraw:Panic"), "и только паника (или закрытие) их отзывает");
        }

        // ============================================================ 5. observable time

        private static void TimeRunsOnlyWhileItCanBeSeen()
        {
            TestKit.Suite("Handover: время идёт только пока видно");

            Scene s = Start(Cfg());
            s.Notices.Add(N(NoticeKind.Joined, "Buyer4"));
            Until(s, delegate { return s.Run.View.Step == HandoverStep.RunnerComing; }, 400);

            s.W.InFront = false;
            for (int i = 0; i < 300; i++) { s.Run.Tick(); s.W.At = s.W.At.AddMilliseconds(2000); }
            TestKit.Ok(!s.Run.Finished, "10 минут за чужим окном - ни один лимит не истёк");
            TestKit.Ok(s.Run.View.WaitingForGame, "вид говорит: жду окно игры");
            TestKit.Ok(s.Run.View.Waited < 3.0,
                       "и наблюдаемое время стоит (только один интервал на переход): " + s.Run.View.Waited);

            s.W.InFront = true;
            s.W.Held = true;
            for (int i = 0; i < 300; i++) { s.Run.Tick(); s.W.At = s.W.At.AddMilliseconds(2000); }
            TestKit.Ok(!s.Run.Finished, "и пока печать удержана - тоже");
            TestKit.Ok(s.Run.View.Held, "вид говорит: печать удержана");

            s.W.Held = false;
            Drive(s, 2000);
            TestKit.Eq(s.W.End.Why, HandoverWhy.RunnerDidNotJoin, "как только стало видно - лимит отработал");
            TestKit.Ok(s.W.End.Waited >= 120.0, "и это ровно его 120 наблюдаемых секунд");
        }

        // ============================================================ 6-7. the readings

        private static void AFlappingPanelIsNotFull()
        {
            TestKit.Suite("Handover: мигающая панель - не полная пати");

            // 4, 3, 4 a reading apart: the middle one sends it back to watching
            Scene s = Start(Cfg(), "Buyer1", "Buyer2", "Buyer3", "Buyer4");
            Tick(s, 1);
            TestKit.Eq(s.Run.View.Step, HandoverStep.Checking, "первое полное чтение - проверяю");
            s.People.RemoveAt(3);
            Tick(s, 1);
            TestKit.Eq(s.Run.View.Step, HandoverStep.Watching, "несогласное чтение - назад к наблюдению");
            s.People.Add("Buyer4");
            Tick(s, 1);
            TestKit.Eq(s.Run.View.Step, HandoverStep.Checking, "снова полная - снова проверяю");
            TestKit.Ok(!Did(s, "commit"), "и коммита за эти 3 чтения не было");

            // two agreeing readings FullApartMs apart: the commit
            Until(s, delegate { return Did(s, "commit"); }, 400);
            TestKit.Ok(Did(s, "commit"), "два согласных чтения через " + HandoverRun.FullApartMs + " мс - коммит");
            TestKit.Eq(s.W.CommitToken, Token, "коммит пришёл с токеном запуска");

            // an unread name is never a full party, and says so after 5 readings
            s = Start(Cfg(), "Buyer1", "Buyer2", "Buyer3", null);
            Tick(s, 8);
            TestKit.Ok(!Did(s, "commit"), "нечитаемое имя - не коммитим");
            TestKit.Eq(s.Run.View.Step, HandoverStep.Watching, "остаёмся в наблюдении");
            TestKit.Eq(s.Run.View.NotReady, "не читаются ники", "после 5 чтений это показано, а не провалено");
            TestKit.Ok(!s.Run.Finished, "запуск жив");
        }

        private static void NoSeatForTheRunner()
        {
            TestKit.Suite("Handover: бегуну некуда сесть");

            // five strangers before the commit: never armed
            Scene s = Start(Cfg(), "Buyer1", "Buyer2", "Buyer3", "Buyer4", "Buyer5");
            Tick(s, 10);
            TestKit.Ok(!Did(s, "commit"), "5 чужих в пати - места нет, коммита нет");
            TestKit.Eq(s.Run.View.Step, HandoverStep.Watching, "это просто наблюдение");

            // the fifth seat is taken while the runner is coming
            s = Start(Cfg());
            s.Notices.Add(N(NoticeKind.Joined, "Buyer4"));
            Until(s, delegate { return s.Run.View.Step == HandoverStep.RunnerComing; }, 400);
            s.People.Add("Buyer5");
            Drive(s, 60);
            TestKit.Eq(s.W.End.Why, HandoverWhy.NoSeat, "пятое место занял покупатель - NoSeat");
            TestKit.Eq(s.W.End.Phase, HandoverPhase.BeforeClick, "до клика");
        }

        // ============================================================ 8. the game's answers

        private static void TheGameSaysNo()
        {
            TestKit.Suite("Handover: игра отвечает отказом");

            Scene s = Inviting(Cfg());
            s.W.Heard.Add(Sys("That character is not online."));
            Drive(s, 20);
            TestKit.Eq(s.W.End.Why, HandoverWhy.RunnerOffline, "не в сети - RunnerOffline");
            TestKit.Eq(s.W.End.Phase, HandoverPhase.BeforeClick, "до клика");

            s = Inviting(Cfg());
            s.W.Heard.Add(Sys("Failed to send invitation because your party is already full."));
            Drive(s, 20);
            TestKit.Eq(s.W.End.Why, HandoverWhy.PartyFullForRunner, "игра: пати полная - PartyFullForRunner");

            // busy: invite again every 30 s for up to 10 minutes
            s = Inviting(Cfg());
            DateTime first = s.W.At;
            s.W.Heard.Add(Sys("Party invite failed. That character is already in a party."));
            Until(s, delegate { return Count(s, "say:/invite") >= 2; }, 400);
            TestKit.Eq(Count(s, "say:/invite"), 2, "бегун занят - зовём ещё раз");
            TestKit.Ok(!s.Run.Finished, "и запуск продолжается");
            TestKit.Ok((s.W.At - first).TotalMilliseconds >= 30000, "повтор не раньше его 30 секунд");
            TestKit.Eq(s.Run.View.Step, HandoverStep.Inviting, "и шаг всё ещё Inviting, а не ожидание бегуна");

            // with the window set to zero, the old behaviour: stop at once
            HandoverSettings cfg = Cfg();
            cfg.ReinviteBusyEveryMs = 0;
            cfg.ReinviteBusyForMs = 0;
            s = Inviting(cfg);
            s.W.Heard.Add(Sys("Party invite failed. That character is already in a party."));
            Drive(s, 20);
            TestKit.Eq(s.W.End.Why, HandoverWhy.RunnerBusy, "с нулевым окном - RunnerBusy сразу");
            TestKit.Eq(Count(s, "say:/invite"), 1, "и второго инвайта нет");
        }

        // ============================================================ 9. a buyer left

        private static void ABuyerLeftWhileTheRunnerWasComing()
        {
            TestKit.Suite("Handover: покупатель вышел, пока шёл бегун");

            Scene s = Start(Cfg());
            s.Notices.Add(N(NoticeKind.Joined, "Buyer4"));
            Until(s, delegate { return s.Run.View.Step == HandoverStep.RunnerComing; }, 400);
            s.People.RemoveAt(3);
            s.Notices.Add(N(NoticeKind.Left, "Buyer4"));
            Drive(s, 40);
            TestKit.Eq(s.W.End.Why, HandoverWhy.PartyChanged, "оповещение об уходе - PartyChanged");
            TestKit.Eq(s.W.End.Phase, HandoverPhase.BeforeClick, "до клика: ничего не изменилось в игре");
            TestKit.Ok(Did(s, "withdraw:PartyChanged"), "строки отозваны");

            // Q5's other option: hand over short
            HandoverSettings cfg = Cfg();
            cfg.ShortPartyHandsOver = true;
            s = Start(cfg);
            s.Notices.Add(N(NoticeKind.Joined, "Buyer4"));
            Until(s, delegate { return s.Run.View.Step == HandoverStep.RunnerComing; }, 400);
            s.People.RemoveAt(3);
            s.Notices.Add(N(NoticeKind.Left, "Buyer4"));
            s.People.Add(Runner);
            Until(s, delegate { return Said(s, "click"); }, 400);
            TestKit.Ok(Did(s, "click:" + AimX + "," + AimY), "с его галкой передаём и неполную пати");
        }

        // ============================================================ 10-12

        private static void AWrongLeaderIsNotConfirmed()
        {
            TestKit.Suite("Handover: лидером стал не бегун");

            Scene s = AfterTheClick(Cfg());
            s.Notices.Add(N(NoticeKind.BecameLeader, "Buyer2"));
            Drive(s, 40);
            TestKit.Eq(s.W.End.Why, HandoverWhy.WrongLeader, "чужое имя в оповещении - WrongLeader");
            TestKit.Eq(s.W.End.Phase, HandoverPhase.AfterClick, "после клика");
            TestKit.Ok(!Did(s, "say:%"), "строка в пати не пишется");
            TestKit.Ok(!Did(s, "say:/leave"), "и из пати мы не выходим");
        }

        private static void NoticesMustBeSeenBeforeTheClick()
        {
            TestKit.Suite("Handover: без оповещений не кликаем");

            Scene s = Start(Cfg());                 // no notice at all, ever
            s.W.AfterSay = delegate(string line)
            {
                if (line.StartsWith("/invite", StringComparison.Ordinal)) s.People.Add(Runner);
            };
            Drive(s, 400);
            TestKit.Eq(s.W.End.Why, HandoverWhy.NoticesNotReadable, "ни одного оповещения - NoticesNotReadable");
            TestKit.Eq(s.W.End.Phase, HandoverPhase.BeforeClick, "до клика - безопасно");
            TestKit.Ok(!Did(s, "rightclick"), "правого клика не было");
        }

        private static void TheRunnerAlreadyInIsNotInvitedAgain()
        {
            TestKit.Suite("Handover: бегун уже в пати - второй раз не зовём");

            Scene s = Start(Cfg(), "Buyer1", "Buyer2", "Buyer3", Runner);
            s.Notices.Add(N(NoticeKind.Joined, "Buyer3"));
            Until(s, delegate { return Said(s, "click"); }, 400);
            TestKit.Ok(!Did(s, "say:/invite"), "инвайта нет");
            TestKit.Ok(Did(s, "click:" + AimX + "," + AimY), "а лидерку передали");
        }

        // ============================================================ 13-16

        private static void AfterTheClickNothingIsWithdrawnOnTime()
        {
            TestKit.Suite("Handover: после клика строки не отзываются по времени");

            Scene s = AfterTheClick(Cfg());
            s.Notices.Add(N(NoticeKind.BecameLeader, Runner));
            s.W.TypeAtOnce = false;                             // the game window is gone
            Until(s, delegate { return Said(s, "say:%"); }, 400);
            s.W.InFront = false;
            for (int i = 0; i < 1200; i++) { s.Run.Tick(); s.W.At = s.W.At.AddMilliseconds(500); }

            TestKit.Ok(!s.Run.Finished, "10 минут ненапечатанной строки - запуск жив");
            TestKit.Ok(!Did(s, "withdraw"), "и ничего не отозвано");
            TestKit.Ok(s.Run.View.Detail.IndexOf("waiting", StringComparison.OrdinalIgnoreCase) >= 0,
                       "вид говорит, что строки ждут окно игры");
            TestKit.Eq(Logged(s, "ждут окно игры"), 1, "телефону сказано ровно один раз");
        }

        private static void TheSayTextIsChecked()
        {
            TestKit.Suite("Handover: строка в пати проверяется");

            TestKit.Eq(HandoverSettings.SayLine("", Runner), "", "пустая строка - шаг пропускается");
            TestKit.Eq(HandoverSettings.SayLine(null, Runner), "", "null - тоже");
            TestKit.Eq(HandoverSettings.SayLine("платите бегуну", Runner), null, "без % - не годится");
            TestKit.Eq(HandoverSettings.SayLine("%/exit", Runner), null, "%/ - это команда, не строка");
            TestKit.Eq(HandoverSettings.SayLine("%одна\r\nстрока", Runner), "%одна строка", "перенос строки сплющен");
            TestKit.Eq(HandoverSettings.SayLine("%платите {runner}", Runner), "%платите Runner1", "{runner} подставлен");
            TestKit.Eq(HandoverSettings.SayLine("%" + new string('a', 200), Runner), null, "длиннее 200 - не годится");
            TestKit.Eq(HandoverSettings.SayLine("%" + new string('a', 199), Runner).Length, 200, "ровно 200 - годится");

            HandoverSettings cfg = Cfg();
            cfg.Say = "%/exit";
            TestKit.Eq(HandoverSettings.Ready(cfg), "строка в пати не годится", "негодная строка = не готово");
            Scene s = Start(cfg);
            Drive(s, 10);
            TestKit.Eq(s.W.End.Step, HandoverStep.NotReady, "и запуск сразу кончается NotReady");
            TestKit.Eq(s.W.End.NotReady, "строка в пати не годится", "с тем же словом в виде");
            TestKit.Ok(!Did(s, "rows"), "панель даже не читалась");

            cfg = Cfg();
            cfg.RunnerAccount = "";
            TestKit.Eq(HandoverSettings.Ready(cfg), "нет аккаунта бегуна", "без аккаунта - не готово");
            cfg = Cfg();
            cfg.RunnerChar = "two words";
            TestKit.Eq(HandoverSettings.Ready(cfg), "ник бегуна не похож на ник", "ник с пробелом - не готово");
            cfg = Cfg();
            cfg.Slots = 5;
            TestKit.Eq(HandoverSettings.Ready(cfg), "мест в пати больше четырёх", "Slots 5 - бегуну нет места");
            TestKit.Eq(HandoverSettings.Ready(Cfg()), "", "а полные настройки готовы");

            // an empty line skips the step and goes straight to /leave
            cfg = Cfg();
            cfg.Say = "";
            s = AfterTheClick(cfg);
            s.Notices.Add(N(NoticeKind.BecameLeader, Runner));
            Until(s, delegate { return Said(s, "say:/leave"); }, 400);
            TestKit.Ok(!Did(s, "say:%"), "пустая строка - в пати ничего не пишем");
            TestKit.Ok(Did(s, "say:/leave"), "и сразу выходим");
        }

        private static void ACommitRefusedEndsBeforeAnything()
        {
            TestKit.Suite("Handover: окно не дало коммит");

            Scene s = Start(Cfg(), "Buyer1", "Buyer2", "Buyer3", "Buyer4");
            s.W.AckOk = false;
            s.W.AckWhy = "запуск остановлен";
            Drive(s, 400);
            TestKit.Eq(s.W.End.Why, HandoverWhy.RunStopped, "отказ в коммите - RunStopped");
            TestKit.Ok(!Did(s, "say:"), "ни одной строки не напечатано");
            TestKit.Ok(!Did(s, "lease"), "и ввод не брался");

            // and the same when the window never answers at all
            s = Start(Cfg(), "Buyer1", "Buyer2", "Buyer3", "Buyer4");
            s.W.AckAuto = false;
            Drive(s, 400);
            TestKit.Eq(s.W.End.Why, HandoverWhy.RunStopped, "молчание окна - тоже RunStopped");
            TestKit.Ok(s.W.End.Waited >= HandoverRun.AckMs / 1000.0, "через его 5 секунд");
        }

        private static void TheMenuRetryReadsTheRowsAgain()
        {
            TestKit.Suite("Handover: повтор меню читает панель заново");

            Scene s = AtTheMenu(Cfg());
            int aims = 0;
            s.W.AfterAim = delegate { aims++; if (aims >= 2) s.W.Aimed = Found(Account); };
            s.W.Aimed = NotFound("caption not found", "");
            Until(s, delegate { return Said(s, "click"); }, 100);

            string acts = Acts(s.W);
            TestKit.Ok(acts.IndexOf("aim:" + Row(3) + "|escape|release", StringComparison.Ordinal) >= 0,
                       "после отказа прицела - Escape и аренда отпущена");
            TestKit.Eq(Between(s, "escape", "rightclick", "rows+names"), 1,
                       "перед вторым правым кликом панель прочитана заново");
            TestKit.Eq(Count(s, "rightclick"), 2, "правых кликов ровно два");
            TestKit.Eq(Count(s, "click:" + AimX + "," + AimY), 1, "а клик лидерки - один");

            // and a menu that belongs to somebody else is never retried
            s = AtTheMenu(Cfg());
            s.W.Aimed = NotFound("another account", "Someone#9999");
            Drive(s, 40);
            TestKit.Eq(s.W.End.Why, HandoverWhy.WrongMenu, "чужой аккаунт в шапке - WrongMenu");
            TestKit.Eq(Count(s, "rightclick"), 1, "без повтора");
            TestKit.Ok(s.W.End.Detail.IndexOf("Someone", StringComparison.Ordinal) < 0,
                       "и чужого имени в журнале нет");
        }

        // ============================================================ 17-20

        private static void ALeaveNeedsANoticeOrTwoReadings()
        {
            TestKit.Suite("Handover: уход - это оповещение или два чтения");

            // one short reading alone proves nothing
            Scene s = Start(Cfg());
            s.Notices.Add(N(NoticeKind.Joined, "Buyer4"));
            Until(s, delegate { return s.Run.View.Step == HandoverStep.RunnerComing; }, 400);
            s.People.RemoveAt(3);
            Tick(s, 1);
            s.People.Add("Buyer4");
            Tick(s, 1);
            TestKit.Ok(!s.Run.Finished, "3/4 потом 4/4 - никакого PartyChanged");

            // a reading with no rows at all is CannotSee, never a change
            s.W.RowsFn = delegate(bool names) { return names ? None(s.W.At) : None(s.W.At); };
            Tick(s, 2);
            TestKit.Ok(!s.Run.Finished, "пустое чтение при известных 4 - не изменение");
            TestKit.Eq(Logged(s, "cannot see"), 2, "а журнал говорит, что панель не видно");
            s.W.RowsFn = delegate(bool names) { return names ? Full(s.W.At, s.People) : Cheap(s.W.At, s.People.Count); };

            // two agreeing short readings, ChangedApartMs apart
            s.People.RemoveAt(3);
            for (int i = 0; i < 12; i++) { s.Run.Tick(); s.W.At = s.W.At.AddMilliseconds(2000); }
            TestKit.Eq(s.W.End.Why, HandoverWhy.PartyChanged,
                       "два согласных коротких чтения через " + HandoverRun.ChangedApartMs + " мс - PartyChanged");
        }

        private static void AnyNoticeThisRoundOpensTheGate()
        {
            TestKit.Suite("Handover: любое оповещение этого раунда открывает ворота");

            Scene s = Start(Cfg());
            s.Notices.Add(N(NoticeKind.Joined, "Buyer4"));          // read during the watch
            s.W.AfterSay = delegate(string line)
            {
                if (line.StartsWith("/invite", StringComparison.Ordinal))
                {
                    s.People.Add(Runner);
                    s.Notices.Clear();                              // and now he alt-tabs: nothing more is read
                }
            };
            Until(s, delegate { return Said(s, "rightclick"); }, 400);
            TestKit.Ok(Did(s, "rightclick:" + Row(4)), "оповещение покупателя из наблюдения засчитано");
            TestKit.Ok(!Did(s, "withdraw:NoticesNotReadable"), "NoticesNotReadable не сработал");
        }

        private static void TheLeaderCountIsTakenAtTheClick()
        {
            TestKit.Suite("Handover: счёт оповещений о лидере берётся у клика");

            // a leader notice that was already there while Aim was looking is not our answer
            Scene s = AtTheMenu(Cfg());
            s.W.AfterAim = delegate { if (s.Notices.Count < 2) s.Notices.Add(N(NoticeKind.BecameLeader, Runner)); };
            Drive(s, 60);
            TestKit.Eq(s.W.End.Why, HandoverWhy.LeaderNotConfirmed,
                       "оповещение, появившееся во время прицела, за наше не считается");
            TestKit.Ok(Did(s, "click:" + AimX + "," + AimY), "клик при этом был");

            // one that arrives after the click is
            s = AtTheMenu(Cfg());
            s.W.AfterClick = delegate { s.Notices.Add(N(NoticeKind.BecameLeader, Runner)); };
            Until(s, delegate { return Said(s, "say:%"); }, 60);
            TestKit.Ok(Did(s, "say:" + s.Say), "а оповещение после клика - считается");
        }

        // I5, the other half. The count taken immediately before the promote click is the BASELINE the
        // click is confirmed against, and a reading that did not cover the whole stack counts a plate that
        // was already on it as 0 - exactly as a readable empty stack does. A stale «<бегун> has become a
        // leader» would then confirm a click that changed nothing: «платите <бегуну>» goes to four paying
        // buyers and /leave to a party whose leader never changed.
        private static void TheBaselineMustHaveSeenTheWholeStack()
        {
            TestKit.Suite("Handover: счёт перед кликом берётся только с полного чтения стопки");

            // (a) the whole band is refused at the baseline - what ScreenEyes answers when the game is no
            // longer in front - with a leader plate for the runner already on the stack.
            Scene s = AtTheMenu(Cfg());
            s.Notices.Add(N(NoticeKind.BecameLeader, Runner));
            bool once = false;
            s.W.AfterAim = delegate { once = true; };
            s.W.NoticeFn = delegate
            {
                if (!once) return Seen(s.W.At, s.Notices);
                once = false;                                   // the baseline alone is refused
                return Refused(s.W.At, "окно игры не впереди");
            };
            Drive(s, 400);
            TestKit.Ok(!Did(s, "click:"), "отказанное чтение - клика нет");
            TestKit.Ok(!Said(s, "say:%"), "и ничего не сказано в пати");
            TestKit.Ok(!Said(s, "say:/leave"), "и пати не покинута");

            // (b) the dangerous one: SOME bands came back, the row holding the stale plate did not. Seen is
            // true, the reading is short by one row, and the plate is simply absent from it.
            s = AtTheMenu(Cfg());
            List<Notice> stale = new List<Notice>();
            stale.Add(N(NoticeKind.BecameLeader, Runner));
            bool partly = false;
            s.W.AfterAim = delegate { partly = true; };
            s.W.NoticeFn = delegate
            {
                if (!partly) return Seen(s.W.At, stale);
                partly = false;
                return Partly(s.W.At, new List<Notice>(), Promote.NoticeLines - 1);
            };
            Drive(s, 400);
            TestKit.Ok(!Did(s, "click:"), "Seen, но стопка прочитана не вся - клика нет");
            TestKit.Ok(!Said(s, "say:%"), "и ничего не сказано в пати");

            // (c) it is a refusal to CLICK, not a crash: a stack that never reads whole ends the run for a
            // named reason, before the click, with the queued lines withdrawn.
            s = AtTheMenu(Cfg());
            s.W.NoticeFn = delegate { return Partly(s.W.At, new List<Notice>(), 1); };
            Drive(s, 2000);
            TestKit.Eq(s.W.End.Why, HandoverWhy.NoticesNotReadable,
                       "стопка так и не прочиталась целиком - NoticesNotReadable");
            TestKit.Eq(s.W.End.Phase, HandoverPhase.BeforeClick, "и это ДО клика");
            TestKit.Ok(!Did(s, "click:"), "клика не было ни разу");
            TestKit.Ok(Did(s, "withdraw:NoticesNotReadable"), "строки этого запуска отозваны");

            // (d) the positive control, twice over. A whole reading of an EMPTY stack is the normal case and
            // must click; a whole reading that already HOLDS the plate must click too, and then wait for a
            // second one - which is what makes this a baseline and not a veto.
            s = AtTheMenu(Cfg());
            Until(s, delegate { return Did(s, "click:"); }, 400);
            TestKit.Ok(Did(s, "click:" + AimX + "," + AimY), "полное чтение пустой стопки - клик идёт");

            s = AtTheMenu(Cfg());
            s.Notices.Add(N(NoticeKind.BecameLeader, Runner));
            Until(s, delegate { return Did(s, "click:"); }, 400);
            TestKit.Ok(Did(s, "click:" + AimX + "," + AimY), "и полное чтение со старой плашкой - тоже");
            Drive(s, 60);
            TestKit.Eq(s.W.End.Why, HandoverWhy.LeaderNotConfirmed,
                       "но подтверждает её только НОВАЯ плашка");
        }

        // The band read takes hundreds of milliseconds on the owner's own frames, and the click that
        // follows it is an absolute ClickAt: it must not be the first thing to notice the game has gone, or
        // it lands in whatever window is in front now.
        private static void TheGameIsAskedForAgainAfterTheRead()
        {
            TestKit.Suite("Handover: игру спрашивают ещё раз между чтением и кликом");

            // He alt-tabs DURING the band read, which is the window this is about: the step's own front
            // test one line above it has already passed by then, and the click that follows has none of its
            // own. (Set from AfterAim instead, this check is vacuous: the existing test between Aim and the
            // read catches it and the click never happens either way - the red run proved exactly that.)
            Scene s = AtTheMenu(Cfg());
            s.W.NoticeFn = delegate
            {
                if (Did(s, "aim:")) s.W.InFront = false;          // the reading is the baseline's own
                return Seen(s.W.At, s.Notices);
            };
            Drive(s, 20);
            TestKit.Ok(!Did(s, "click:"), "игра ушла во время чтения - клика нет");

            // and it is a wait, not a give-up: the game comes back and the click goes in
            s.W.NoticeFn = delegate { return Seen(s.W.At, s.Notices); };
            s.W.InFront = true;
            Until(s, delegate { return Did(s, "click:"); }, 400);
            TestKit.Ok(Did(s, "click:" + AimX + "," + AimY), "вернулся - клик идёт");
        }

        // The same asymmetry one step further on: /leave was confirmed by Count(YouLeft) > 0 outright, so a
        // plate already on the stack confirmed it on the FIRST tick - before /leave had even been typed -
        // and started his «через 4 минуты» from a leave that had not happened.
        private static void TheLeaveHasABaselineToo()
        {
            TestKit.Suite("Handover: уход тоже меряется от базового счёта");

            Scene s = AfterTheClick(Cfg());
            s.Notices.Add(N(NoticeKind.BecameLeader, Runner));
            Until(s, delegate { return Said(s, "say:%"); }, 400);

            // a "You have left the party." that is ALREADY on the stack when /leave is posted - so it has
            // to go on BEFORE StartLeave takes its baseline, which is the tick the echo below releases.
            // (Added after the /leave instead, it is a NEW plate and confirming is then correct - which is
            // what the helper `Left` does and what this test used to assert the opposite of.)
            s.Notices.Add(N(NoticeKind.YouLeft, ""));
            s.W.Heard.Add(PartyLine("Owner1", EchoOf(s.Say)));
            Until(s, delegate { return Said(s, "say:/leave"); }, 400);
            Tick(s, 2);
            TestKit.Eq(s.W.EndedCount, 0, "старая плашка ухода ничего не подтверждает");
            TestKit.Ok(s.Run.View.Step != HandoverStep.Done, "и Done не наступил");

            // a second one, after it: that is our answer
            s.Notices.Add(N(NoticeKind.YouLeft, ""));
            Until(s, delegate { return s.W.EndedCount > 0; }, 400);
            TestKit.Eq(s.W.End.Step, HandoverStep.Done, "новая - подтверждает");
        }

        // The compatibility break an upgrade walks into: a 1.15.0 profile carries no RunnerChar key at all,
        // NormaliseInvite leaves it "", and the by-hand «Передать пати» - which at 1.15.0 needed the
        // ACCOUNT and nothing else - was refused outright with «нет ника бегуна». It works from the account
        // alone again, by reading the menu header of one row after another, and the character stays the
        // better path when he has filled it in.
        private static void TheButtonWorksFromTheAccountAlone()
        {
            TestKit.Suite("Handover: кнопка работает от одного аккаунта (профиль 1.15.0)");

            // the readiness rows themselves, in the order a test pins
            HandoverSettings old = Cfg();
            old.PromoteOnly = true;
            old.RunnerChar = "";                              // what an updated 1.15.0 profile reads as
            TestKit.Eq(HandoverSettings.Ready(old), "", "нажатие по кнопке готово и без ника персонажа");

            HandoverSettings auto = Cfg();
            auto.RunnerChar = "";
            TestKit.Eq(HandoverSettings.Ready(auto), "нет ника бегуна",
                       "а автоматический запуск без ника по-прежнему не готов");

            HandoverSettings noAcc = Cfg();
            noAcc.PromoteOnly = true;
            noAcc.RunnerChar = "";
            noAcc.RunnerAccount = "";
            TestKit.Eq(HandoverSettings.Ready(noAcc), "нет аккаунта бегуна",
                       "аккаунт остаётся первым в списке и без него нельзя");

            HandoverSettings junk = Cfg();
            junk.PromoteOnly = true;
            junk.RunnerChar = "не ник вовсе!";
            TestKit.Eq(HandoverSettings.Ready(junk), "ник бегуна не похож на ник",
                       "а заполненный мусором ник всё так же отвергается");

            // and the run itself: the runner sits in the third slot, and his row is found by the ACCOUNT in
            // the menu header. The two rows above him are tried and struck off, one per tick.
            Scene s = Start(old, "Buyer1", "Buyer2", Runner);
            s.Notices.Add(N(NoticeKind.Joined, "Buyer2"));
            s.W.Aimed = Found("SomebodyElse#1");
            s.W.AfterRightClick = delegate
            {
                // the seam answers the menu of whichever row was just right-clicked
                string where = Last(s, "rightclick:");
                s.W.Aimed = Found(where == "rightclick:" + Row(2) ? Account : "SomebodyElse#1");
            };
            Until(s, delegate { return Did(s, "click:"); }, 400);

            TestKit.Ok(Did(s, "rightclick:" + Row(0)), "первая строка опрошена");
            TestKit.Ok(Did(s, "rightclick:" + Row(1)), "вторая тоже");
            TestKit.Ok(Did(s, "rightclick:" + Row(2)), "и третья - его");
            TestKit.Eq(Count(s, "click:" + AimX + "," + AimY), 1, "клик ровно один");
            TestKit.Eq(Count(s, "escape"), 2, "и чужие меню закрыты - по одному Escape на строку");
            TestKit.Ok(!Did(s, "withdraw:WrongMenu"),
                       "чужое меню при поиске по аккаунту - не отказ, а следующая строка");

            // nobody's menu names him: that ends the press, before any click
            Scene none = Start(old, "Buyer1", "Buyer2", Runner);
            none.Notices.Add(N(NoticeKind.Joined, "Buyer2"));
            none.W.Aimed = Found("SomebodyElse#1");
            Drive(none, 400);
            TestKit.Eq(none.W.End.Why, HandoverWhy.RunnerNotOnPanel,
                       "ни одно меню его не назвало - RunnerNotOnPanel");
            TestKit.Ok(!Did(none, "click:"), "и ни одного клика");

            // the named path is untouched: one right-click, on his row, and a wrong menu is still a refusal
            Scene named = AtTheMenu(Cfg());
            named.W.Aimed = Found("SomebodyElse#1");
            Drive(named, 60);
            TestKit.Eq(named.W.End.Why, HandoverWhy.WrongMenu,
                       "с известным ником чужое меню - по-прежнему WrongMenu");
        }

        private static void EveryReplyHasAWhy()
        {
            TestKit.Suite("Handover: у каждого ответа игры своя причина");

            Array kinds = Enum.GetValues(typeof(ReplyKind));
            int mapped = 0;
            foreach (object o in kinds)
            {
                ReplyKind k = (ReplyKind)o;
                HandoverWhy why = HandoverRun.WhyOf(k);
                if (k == ReplyKind.None) { TestKit.Eq(why, HandoverWhy.None, "None - не причина"); continue; }
                TestKit.Ok(why != HandoverWhy.None, "у " + k + " есть причина (" + why + ")");
                mapped++;
            }
            TestKit.Eq(mapped, 10, "все 10 ответов игры разобраны");
            TestKit.Eq(HandoverRun.WhyOf(ReplyKind.NotLeader), HandoverWhy.NotLeader, "NotLeader - NotLeader");
            TestKit.Eq(HandoverRun.WhyOf(ReplyKind.RateLimited), HandoverWhy.RateLimited, "RateLimited - RateLimited");
            TestKit.Eq(HandoverRun.WhyOf(ReplyKind.NotInParty), HandoverWhy.NotInParty, "NotInParty - NotInParty");
            TestKit.Eq(HandoverRun.WhyOf(ReplyKind.NoCharacterGiven), HandoverWhy.NoSuchRunner,
                       "NoCharacterGiven - NoSuchRunner (готовность делает его недостижимым)");

            // the whole chain, from a log line to the Why
            Scene s = Inviting(Cfg());
            s.W.Heard.Add(Sys("You cannot perform this operation because you are not the party leader"));
            Drive(s, 20);
            TestKit.Eq(s.W.End.Why, HandoverWhy.NotLeader, "строка из лога доходит до причины");

            // a lease nobody gives us for 10 observable seconds
            s = Start(Cfg(), "Buyer1", "Buyer2", "Buyer3", Runner);
            s.Notices.Add(N(NoticeKind.Joined, "Buyer3"));
            s.W.LeaseOk = false;
            Drive(s, 400);
            TestKit.Eq(s.W.End.Why, HandoverWhy.InputBusy, "ввод занят 10 секунд - InputBusy");
            TestKit.Ok(!Did(s, "rightclick"), "правого клика не было");
            TestKit.Ok(Count(s, "lease-refused") >= 2, "аренду пробовали несколько раз");
        }

        // ============================================================ 21-23

        private static void TheRunnerAlreadyInArmsAtSlots()
        {
            TestKit.Suite("Handover: бегун уже внутри - порог по Slots");

            Scene s = Start(Cfg(), "Buyer1", "Buyer2", "Buyer3", Runner);
            s.Notices.Add(N(NoticeKind.Joined, "Buyer3"));
            Until(s, delegate { return Did(s, "commit"); }, 400);
            TestKit.Ok(Did(s, "commit"), "бегун + Slots-1 покупателей - коммит");
            Until(s, delegate { return Said(s, "click"); }, 400);
            TestKit.Ok(!Did(s, "say:/invite"), "инвайта нет");
            TestKit.Ok(Did(s, "click:" + AimX + "," + AimY), "и лидерка передана");
        }

        private static void EscapeAfterACancelClosesOurMenu()
        {
            TestKit.Suite("Handover: Escape после отмены закрывает наше меню");

            Scene s = AtTheMenu(Cfg());
            s.W.AfterRightClick = delegate { s.Run.Cancel(HandoverWhy.StoppedByOwner, "Stop"); };
            Drive(s, 20);
            TestKit.Ok(!Did(s, "click:"), "клика нет");
            TestKit.Eq(Count(s, "escape"), 1, "ровно один Escape");
            TestKit.Eq(Count(s, "cursorback"), 1, "и курсор возвращён один раз");
            TestKit.Ok(Did(s, "aim"), "прицел (одно чтение) успел отработать: отмена читается перед кликом");

            // with the game gone there is nothing to close and nowhere to put the cursor
            s = AtTheMenu(Cfg());
            s.W.AfterRightClick = delegate { s.W.InFront = false; s.Run.Cancel(HandoverWhy.StoppedByOwner, "Stop"); };
            Drive(s, 20);
            TestKit.Eq(Count(s, "escape"), 0, "за чужим окном Escape не шлём");
            TestKit.Eq(Count(s, "cursorback"), 0, "и курсор не двигаем");
        }

        private static void NoLeaderNoticeSilences()
        {
            TestKit.Suite("Handover: без подтверждения лидерки печать молчит");

            Scene s = AfterTheClick(Cfg());
            Drive(s, 60);
            TestKit.Eq(s.W.End.Why, HandoverWhy.LeaderNotConfirmed, "нет оповещения - LeaderNotConfirmed");
            TestKit.Ok(s.W.End.Detail.IndexOf("silence", StringComparison.OrdinalIgnoreCase) >= 0,
                       "в виде стоит просьба замолчать до старта");
            TestKit.Ok(Did(s, "keep:LeaderNotConfirmed"), "и кадр сохранён");

            s = AfterTheClick(Cfg());
            s.Notices.Add(N(NoticeKind.BecameLeader, "Buyer2"));
            Drive(s, 60);
            TestKit.Ok(s.W.End.Detail.IndexOf("silence", StringComparison.OrdinalIgnoreCase) >= 0,
                       "WrongLeader - тоже молчим");
            TestKit.Ok(Did(s, "keep:WrongLeader"), "и тоже с кадром");
        }

        // ============================================================ 24-26. the countdown

        private static void TheNextRoundWaitsHisMinutes()
        {
            TestKit.Suite("Handover: следующий набор ждёт его минуты");

            HandoverSettings cfg = Cfg();
            cfg.NextRound = true;
            cfg.NextRoundMinutes = 4;
            Scene s = Left(cfg);

            TestKit.Eq(s.W.EndedCount, 1, "Ended вызван один раз - и сразу на подтверждённом выходе");
            TestKit.Eq(s.W.End.Step, HandoverStep.Done, "с видом Done");
            TestKit.Eq(s.Run.View.Step, HandoverStep.NextRoundWaiting, "а запуск уже считает");
            TestKit.Eq(s.Run.View.NextRoundIn, 240, "4:00 осталось");
            TestKit.Eq(Logged(s, "next round in 4:00"), 1, "журнал записал начало отсчёта");

            // D2: not finished, same token, at EVERY tick of the countdown
            int ticks = 0, worst = 0;
            bool everFinished = false, tokenMoved = false;
            while (!s.Run.Finished && ticks < 2000)
            {
                int want = s.Run.Tick();
                if (want < 0) break;
                if (want > worst) worst = want;
                if (s.Run.Finished) everFinished = true;
                if (!ReferenceEquals(s.Run.Token, Token)) tokenMoved = true;
                if (s.W.NextRoundCount == 0)
                {
                    int left = s.Run.View.NextRoundIn;
                    if (left < 0 || left > 240) { TestKit.Ok(false, "NextRoundIn вышел за 0..240: " + left); break; }
                }
                s.W.At = s.W.At.AddMilliseconds(want);
                ticks++;
            }
            TestKit.Ok(!everFinished, "пока идёт отсчёт, Finished остаётся false (D2)");
            TestKit.Ok(!tokenMoved, "и Token тот же самый (D2)");
            TestKit.Ok(worst <= HandoverRun.NextRoundTickMs,
                       "ни один тик не длиннее " + HandoverRun.NextRoundTickMs + " мс (отсчёт - не сон)");
            TestKit.Eq(s.W.NextRoundCount, 1, "через 240 с следующий раунд запрошен ровно один раз");
            TestKit.Eq(s.W.NextToken, Token, "с токеном этого запуска");
            TestKit.Ok((s.W.At - T0).TotalSeconds >= 240, "и не раньше 240 секунд");
            TestKit.Ok(s.Run.Finished, "а теперь запуск закончен");
            TestKit.Eq(s.W.EndedCount, 1, "Ended второй раз не звали");
            TestKit.Eq(Logged(s, "next round starting"), 1, "журнал записал и срабатывание");

            // the countdown counts down in the view
            cfg = Cfg();
            cfg.NextRound = true;
            cfg.NextRoundMinutes = 4;
            s = Left(cfg);
            TestKit.Eq(s.Run.View.NextRoundIn, 240, "240 на подтверждённом выходе");
            s.Run.Tick();                                   // one second of the fake clock has gone by now
            TestKit.Eq(s.Run.View.NextRoundIn, 239, "239");
            s.W.At = s.W.At.AddMilliseconds(1000);
            s.Run.Tick();
            TestKit.Eq(s.Run.View.NextRoundIn, 238, "238 - по фальшивым часам");

            // 0 minutes: at once, which is what the plain switch used to do
            cfg = Cfg();
            cfg.NextRound = true;
            cfg.NextRoundMinutes = 0;
            s = Left(cfg);
            TestKit.Eq(s.W.NextRoundCount, 1, "0 минут - следующий раунд на первом же тике");
            TestKit.Eq(s.W.EndedCount, 1, "Ended всё равно один");
            TestKit.Ok(s.Run.Finished, "и запуск закончен");

            // the switch off: finish at Done, no countdown at all
            s = Left(Cfg());
            TestKit.Ok(s.Run.Finished, "выключатель выключен - запуск кончился на Done");
            TestKit.Eq(s.W.NextRoundCount, 0, "никакого следующего раунда");
            TestKit.Eq(s.Run.View.NextRoundIn, -1, "и NextRoundIn = -1");
        }

        private static void AStopCancelsTheCountdown()
        {
            TestKit.Suite("Handover: стоп во время отсчёта - значит стоп (B-2)");

            HandoverWhy[] sources =
            {
                HandoverWhy.StoppedByOwner,      // Stop / F9
                HandoverWhy.StoppedByOwner,      // F8
                HandoverWhy.Panic,               // the panic key
                HandoverWhy.StoppedByOwner,      // a profile load
                HandoverWhy.Closing              // the form closing
            };
            string[] names = { "Stop/F9", "F8", "паника", "профиль", "закрытие" };

            for (int i = 0; i < sources.Length; i++)
            {
                HandoverSettings cfg = Cfg();
                cfg.NextRound = true;
                cfg.NextRoundMinutes = 4;
                Scene s = Left(cfg);
                Tick(s, 60);                                   // a minute of the countdown has gone

                TestKit.Ok(!s.Run.Finished, names[i] + ": до отмены запуск НЕ Finished - форма его видит");
                TestKit.Eq(s.Run.Token, Token, names[i] + ": и токен тот же");
                int before = s.W.Did.Count;
                s.Run.Cancel(sources[i], names[i]);
                Drive(s, 400);                                 // long past the four minutes, had it lived

                TestKit.Eq(s.W.NextRoundCount, 0, names[i] + ": следующий раунд не открыт");
                TestKit.Eq(s.Run.View.Step, HandoverStep.Done, names[i] + ": запуск кончился на Done");
                TestKit.Eq(s.Run.View.Detail, "следующий набор отменён", names[i] + ": и сказал об этом");
                TestKit.Eq(s.W.EndedCount, 1, names[i] + ": Ended всё ещё один раз (он был на Done)");
                TestKit.Ok(s.Run.Finished, names[i] + ": и теперь Finished");
                List<string> after = s.W.Did.GetRange(before, s.W.Did.Count - before);
                TestKit.Eq(string.Join("|", after.ToArray()), "", names[i] + ": после отмены - ни одного действия");
            }

            // control 1: a countdown that ignores the cancel flag opens the round
            HandoverSettings c2 = Cfg();
            c2.NextRound = true;
            c2.NextRoundMinutes = 4;
            Scene run2 = Left(c2);
            Drive(run2, 2000);
            TestKit.Eq(run2.W.NextRoundCount, 1,
                       "контроль: без отмены тот же отсчёт действительно открывает раунд");

            // control 2: "Finished as soon as Ended(Done) is posted" would hide the
            // run from every cancel path keyed on handoverRun != null && !Finished
            HandoverSettings c3 = Cfg();
            c3.NextRound = true;
            c3.NextRoundMinutes = 4;
            Scene run3 = Left(c3);
            TestKit.Ok(!run3.Run.Finished,
                       "контроль: сразу после Ended(Done) запуск НЕ Finished - иначе F8 его не достанет");
            TestKit.Ok(run3.Run.View.Step == HandoverStep.NextRoundWaiting,
                       "и вид уже NextRoundWaiting");
        }

        private static void TheCountdownIsWallClockAndNotObservable()
        {
            TestKit.Suite("Handover: отсчёт идёт по настенным часам");

            HandoverSettings cfg = Cfg();
            cfg.NextRound = true;
            cfg.NextRoundMinutes = 4;
            Scene s = Left(cfg);
            s.W.InFront = false;                 // he is away from the game for the whole four minutes
            s.W.Held = true;
            Drive(s, 2000);
            TestKit.Eq(s.W.NextRoundCount, 1, "за чужим окном и с удержанной печатью отсчёт всё равно сработал");
            TestKit.Ok((s.W.At - T0).TotalSeconds >= 240, "ровно через его 4 настоящие минуты");

            // while in the same run a step limit measured in observable time did not
            Scene other = Start(Cfg());
            other.Notices.Add(N(NoticeKind.Joined, "Buyer4"));
            Until(other, delegate { return other.Run.View.Step == HandoverStep.RunnerComing; }, 400);
            other.W.InFront = false;
            for (int i = 0; i < 200; i++) { other.Run.Tick(); other.W.At = other.W.At.AddMilliseconds(2000); }
            TestKit.Ok(!other.Run.Finished, "а лимит шага за те же 400 секунд не истёк");
        }

        // ============================================================ 27-28. the review round

        // F1. "The party went short" is the design's own line and not the buyer
        // count the ARM happened to see: Slots buyers while the runner is still
        // outside the party (7.2), Slots-1 once he is a member (7.5's B1 arm rule
        // read back). A panel that was over-full when the run armed must not
        // carry the bar up with it.
        private static void TheShortPartyGateIsSlotsAndNotTheArm()
        {
            TestKit.Suite("Handover: порог неполной пати - Slots, а не то, что увидел арм");

            // Slots 3, four buyers on the panel when it arms. The fourth leaves
            // and the party is STILL full by the design's rule (3 >= Slots), so
            // the handover goes on. THIS is the case that tells the two readings
            // apart: keyed on the arm's own count (4) the run gives the round
            // back here.
            HandoverSettings cfg = Cfg();
            cfg.Slots = 3;
            Scene s = Start(cfg, "Buyer1", "Buyer2", "Buyer3", "Buyer4");
            s.Notices.Add(N(NoticeKind.Joined, "Buyer4"));
            Until(s, delegate { return s.Run.View.Step == HandoverStep.RunnerComing; }, 400);
            s.People.RemoveAt(3);                              // 4 buyers -> 3 = Slots
            for (int i = 0; i < 12; i++) { s.Run.Tick(); s.W.At = s.W.At.AddMilliseconds(2000); }
            TestKit.Ok(!s.Run.Finished, "арм на четырёх при Slots=3: уход четвёртого - не изменение");
            TestKit.Ok(!Did(s, "withdraw:PartyChanged"), "строки не отозваны");
            s.People.Add(Runner);
            Until(s, delegate { return Said(s, "click"); }, 400);
            TestKit.Ok(Did(s, "click:" + AimX + "," + AimY), "и лидерка передана");

            // the same Slots, armed on exactly Slots buyers: one leaving IS the
            // change, so the gate is a real gate and not just "never short"
            cfg = Cfg();
            cfg.Slots = 3;
            s = Start(cfg, "Buyer1", "Buyer2", "Buyer3");
            s.Notices.Add(N(NoticeKind.Joined, "Buyer3"));
            Until(s, delegate { return s.Run.View.Step == HandoverStep.RunnerComing; }, 400);
            s.People.RemoveAt(2);                              // 3 buyers -> 2 < Slots
            for (int i = 0; i < 12; i++) { s.Run.Tick(); s.W.At = s.W.At.AddMilliseconds(2000); }
            TestKit.Eq(s.W.End.Why, HandoverWhy.PartyChanged, "а уход ниже Slots - PartyChanged");
            TestKit.Eq(s.W.End.Phase, HandoverPhase.BeforeClick, "до клика");

            // inside the lease the runner IS a member, so the bar is Slots-1
            // buyers - the arm rule read back. Armed over-full with him already
            // in, a buyer leaving before the click still leaves a party the
            // design hands over (the arm's own count would refuse it).
            cfg = Cfg();
            cfg.Slots = 3;
            s = Start(cfg, "Buyer1", "Buyer2", "Buyer3", Runner);
            s.Notices.Add(N(NoticeKind.Joined, "Buyer3"));
            Until(s, delegate { return s.Run.View.Step == HandoverStep.Promoting; }, 400);
            TestKit.Eq(Count(s, "rightclick"), 0, "до аренды правого клика ещё не было");
            s.People.Remove("Buyer3");                         // runner + Slots-1 buyers
            Drive(s, 40);
            TestKit.Ok(Did(s, "click:" + AimX + "," + AimY), "бегун + Slots-1 покупателей - кликаем");

            // and one buyer fewer than that is the change, before any click
            cfg = Cfg();
            cfg.Slots = 3;
            s = Start(cfg, "Buyer1", "Buyer2", "Buyer3", Runner);
            s.Notices.Add(N(NoticeKind.Joined, "Buyer3"));
            Until(s, delegate { return s.Run.View.Step == HandoverStep.Promoting; }, 400);
            s.People.Remove("Buyer3");
            s.People.Remove("Buyer2");                         // runner + Slots-2 buyers
            Drive(s, 40);
            TestKit.Eq(s.W.End.Why, HandoverWhy.PartyChanged, "на одного меньше - PartyChanged");
            TestKit.Eq(s.W.End.Phase, HandoverPhase.BeforeClick, "и это ещё до клика");
            TestKit.Eq(Count(s, "rightclick"), 0, "правого клика не было");
        }

        // F2. Promote builds PromoteAim.Reason out of the menu as it READ it -
        // the header account and the second frame's text are quoted into it
        // (Promote.cs:274, :295, :320) - so no journal line and no view may carry
        // it: shapes and counts only, the invariant at the top of HandoverRun.cs.
        // The marker below is invented, like every name in this file.
        private static void NothingReadOffTheScreenIsJournalled()
        {
            TestKit.Suite("Handover: прочитанное с экрана в журнал не попадает");

            const string Read = "Zqx-menu-text-Nobody#4242";

            // the retry line, and the give-up detail after it: both exits used to
            // print the reason verbatim
            Scene s = AtTheMenu(Cfg());
            s.W.Aimed = NotFound("меню ещё двигалось: второй кадр дал \"" + Read + "\"", "");
            Drive(s, 60);
            TestKit.Eq(s.W.End.Why, HandoverWhy.PromoteNotFound, "прицел не нашёл - PromoteNotFound");
            TestKit.Eq(Count(s, "rightclick"), 2, "с одним повтором");
            TestKit.Eq(Logged(s, "menu retry"), 1, "строка о повторе в журнале есть");
            TestKit.Eq(Logged(s, Read), 0, "но ни одна строка журнала не несёт прочитанного текста");
            TestKit.Ok(s.W.End.Detail.IndexOf(Read, StringComparison.Ordinal) < 0,
                       "и в виде его тоже нет");
            TestKit.Ok(Logged(s, "looks=") >= 1, "вместо текста - форма: сколько прямоугольников прочитано");
            TestKit.Ok(Logged(s, "reason=") >= 1, "и длина причины, а не сама причина");

            // the account read in the header is a name too, on both its branches
            s = AtTheMenu(Cfg());
            s.W.Aimed = NotFound("в шапке меню \"" + Read + "\", а передаём \"" + Account + "\"", Read);
            Drive(s, 40);
            TestKit.Eq(s.W.End.Why, HandoverWhy.WrongMenu, "чужой аккаунт в шапке - WrongMenu");
            TestKit.Eq(Logged(s, Read), 0, "прочитанного ника в журнале нет");
            TestKit.Ok(s.W.End.Detail.IndexOf(Read, StringComparison.Ordinal) < 0, "и в виде нет");

            // a reason read on the LAST look, with no header at all
            s = AtTheMenu(Cfg());
            s.W.Aimed = NotFound("не нашёл \"PROMOTE TO LEADER\" в меню: прочитано 4 прямоугольника, "
                                 + Read, "");
            Drive(s, 60);
            TestKit.Eq(Logged(s, Read), 0, "и здесь журнал чист");
            TestKit.Ok(s.W.End.Detail.IndexOf(Read, StringComparison.Ordinal) < 0, "и вид тоже");
        }

        // ============================================================ the fake world

        private sealed class Scene
        {
            public World W;
            public HandoverRun Run;
            public List<string> People;
            public List<Notice> Notices;
            public string Say;
        }

        private sealed class World : IHandoverWorld
        {
            public DateTime At = T0;
            public bool InFront = true, Held, Panic;
            public readonly List<string> Did = new List<string>();
            public readonly List<string> Log = new List<string>();
            public Func<bool, RowsReading> RowsFn;
            public Func<NoticeReading> NoticeFn;
            public readonly List<FeedParse> Heard = new List<FeedParse>();
            public bool LeaseOk = true;
            public string LeaseWhy = "занято печатью";
            public bool RightClickOk = true, ClickOk = true;
            public string RightClickError = "меню не открылось", ClickError = "клик не прошёл";
            public PromoteAim Aimed;
            public bool TypeAtOnce = true;
            public bool AckAuto = true, AckOk = true;
            public string AckWhy = "";
            public HandoverRun Run;
            public Action AfterRightClick, AfterAim, AfterClick;
            public Action<string> AfterSay;
            public int EndedCount, NextRoundCount;
            public HandoverView End;
            public object EndToken, NextToken, CommitToken;
            public readonly List<LineTicket> Said = new List<LineTicket>();

            public DateTime Now { get { return At; } }
            public bool GameInFront() { return InFront; }
            public bool TypingHeld() { return Held; }
            public bool PanicDown() { return Panic; }

            public RowsReading ReadRows(bool names)
            {
                Did.Add(names ? "rows+names" : "rows");
                return RowsFn == null ? null : RowsFn(names);
            }

            public NoticeReading ReadNotices()
            {
                Did.Add("notices");
                return NoticeFn == null ? null : NoticeFn();
            }

            public List<FeedParse> TakeHeard()
            {
                List<FeedParse> xs = new List<FeedParse>(Heard);
                Heard.Clear();
                return xs;
            }

            // The token it was asked with, so a line can be proved to name the run that decided it - the
            // same proof Withdraw already carries. A line posted under another run's token is what the
            // window now refuses outright.
            public object SaidToken;
            public LineTicket Say(object token, string line)
            {
                SaidToken = token;
                Did.Add("say:" + line);
                // The real LineTicket (src\ChatSender.cs) is immutable but for Set, which is
                // how the sender itself moves one: the fake says a line the same way.
                LineTicket t = new LineTicket(Said.Count + 1, LineSource.Handover, line, this, At,
                    TypeAtOnce ? TicketState.Typed : TicketState.Queued, "");
                Said.Add(t);
                if (AfterSay != null) AfterSay(line);
                return t;
            }

            // The token comes with it, so a withdraw can be proved to name the run that asked for it even
            // after the window has let that run go.
            public object WithdrewToken;
            public void Withdraw(object token, string why)
            {
                WithdrewToken = token;
                Did.Add("withdraw:" + why);
            }

            public InputLease EnterInput(int timeoutMs)
            {
                if (!LeaseOk) { Did.Add("lease-refused"); return new InputLease((Action)null, false, LeaseWhy); }
                Did.Add("lease");
                return new InputLease(delegate { Did.Add("release"); }, true, "");
            }

            public bool RightClick(int x, int y, out string error)
            {
                Did.Add("rightclick:" + x + "," + y);
                error = RightClickOk ? "" : RightClickError;
                if (AfterRightClick != null) AfterRightClick();
                return RightClickOk;
            }

            public PromoteAim Aim(int x, int y)
            {
                Did.Add("aim:" + x + "," + y);
                if (AfterAim != null) AfterAim();
                return Aimed;
            }

            public bool Click(int x, int y, out string error)
            {
                Did.Add("click:" + x + "," + y);
                error = ClickOk ? "" : ClickError;
                if (AfterClick != null) AfterClick();
                return ClickOk;
            }

            public void Escape() { Did.Add("escape"); }
            public void CursorBack() { Did.Add("cursorback"); }
            public void Keep(string why) { Did.Add("keep:" + why); }
            public void Journal(string line) { Log.Add(line); }

            public void Commit(object token)
            {
                Did.Add("commit");
                CommitToken = token;
                if (AckAuto && Run != null) Run.Acked(AckOk, AckWhy);
            }

            public void Ended(object token, HandoverView end)
            {
                Did.Add("ended:" + end.Step + "/" + end.Why);
                EndedCount++;
                End = end;
                EndToken = token;
            }

            public void StartNextRound(object token)
            {
                Did.Add("nextround");
                NextRoundCount++;
                NextToken = token;
            }
        }

        // ============================================================ scenes

        private static HandoverSettings Cfg()
        {
            HandoverSettings s = new HandoverSettings();
            s.RunnerChar = Runner;
            s.RunnerAccount = Account;
            s.Say = "%передаю пати, платите {runner}";
            s.Slots = 4;
            s.NextRound = false;
            s.NextRoundMinutes = 0;
            s.ReinviteBusyEveryMs = 30000;
            s.ReinviteBusyForMs = 600000;
            s.ShortPartyHandsOver = false;
            s.RunnerWaitMs = 120000;
            return s;
        }

        // A world with four buyers on the panel (or whoever is named), the
        // runner's menu ready, and the run already built.
        private static Scene Start(HandoverSettings cfg, params string[] people)
        {
            Scene s = new Scene();
            s.W = new World();
            s.People = new List<string>();
            if (people.Length == 0) s.People.AddRange(new string[] { "Buyer1", "Buyer2", "Buyer3", "Buyer4" });
            else s.People.AddRange(people);
            s.Notices = new List<Notice>();
            s.Say = HandoverSettings.SayLine(cfg.Say, cfg.RunnerChar);
            s.W.RowsFn = delegate(bool names) { return names ? Full(s.W.At, s.People) : Cheap(s.W.At, s.People.Count); };
            s.W.NoticeFn = delegate { return Seen(s.W.At, s.Notices); };
            s.W.Aimed = Found(cfg.RunnerAccount);
            s.Run = new HandoverRun(s.W, cfg, Token, s.W.At);
            s.W.Run = s.Run;
            return s;
        }

        /// <summary>A run that has committed and typed its /invite.</summary>
        private static Scene Inviting(HandoverSettings cfg)
        {
            Scene s = Start(cfg);
            s.Notices.Add(N(NoticeKind.Joined, "Buyer4"));
            Until(s, delegate { return Said(s, "say:/invite"); }, 400);
            return s;
        }

        /// <summary>A run standing in the runner's context menu, before the promote click.</summary>
        private static Scene AtTheMenu(HandoverSettings cfg)
        {
            Scene s = Start(cfg, "Buyer1", "Buyer2", "Buyer3", Runner);
            s.Notices.Add(N(NoticeKind.Joined, "Buyer3"));
            Until(s, delegate { return s.Run.View.Step == HandoverStep.Promoting; }, 400);
            return s;
        }

        /// <summary>A run whose promote click has landed: phase AfterClick, waiting for the notice.</summary>
        private static Scene AfterTheClick(HandoverSettings cfg)
        {
            Scene s = AtTheMenu(cfg);
            Until(s, delegate { return Said(s, "click"); }, 400);
            return s;
        }

        /// <summary>A run that has said its line, left the party and had its leave confirmed.</summary>
        private static Scene Left(HandoverSettings cfg)
        {
            Scene s = AfterTheClick(cfg);
            s.Notices.Add(N(NoticeKind.BecameLeader, Runner));
            Until(s, delegate { return Said(s, "say:%"); }, 400);
            s.W.Heard.Add(PartyLine("Owner1", EchoOf(s.Say)));
            Until(s, delegate { return Said(s, "say:/leave"); }, 400);
            Tick(s, 1);
            s.Notices.Add(N(NoticeKind.YouLeft, ""));
            Until(s, delegate { return s.W.EndedCount > 0; }, 400);
            return s;
        }

        // ============================================================ driving

        private static void Tick(Scene s, int times)
        {
            for (int i = 0; i < times; i++)
            {
                int ms = s.Run.Tick();
                if (ms < 0) return;
                s.W.At = s.W.At.AddMilliseconds(ms <= 0 ? 1 : ms);
            }
        }

        private static void Drive(Scene s, int maxTicks)
        {
            for (int i = 0; i < maxTicks; i++)
            {
                int ms = s.Run.Tick();
                if (ms < 0) return;
                s.W.At = s.W.At.AddMilliseconds(ms <= 0 ? 1 : ms);
            }
        }

        private static void Until(Scene s, Func<bool> stop, int maxTicks)
        {
            for (int i = 0; i < maxTicks; i++)
            {
                if (stop()) return;
                int ms = s.Run.Tick();
                if (ms < 0) return;
                s.W.At = s.W.At.AddMilliseconds(ms <= 0 ? 1 : ms);
                if (stop()) return;
            }
        }

        // ============================================================ reading the log of effects

        // The effects, without the readings: what the run DID, in order.
        private static string Acts(World w)
        {
            List<string> xs = new List<string>();
            for (int i = 0; i < w.Did.Count; i++)
            {
                string d = w.Did[i];
                if (d.StartsWith("rows", StringComparison.Ordinal) || d == "notices") continue;
                xs.Add(d);
            }
            return string.Join("|", xs.ToArray());
        }

        private static bool Did(Scene s, string what)
        {
            for (int i = 0; i < s.W.Did.Count; i++)
                if (s.W.Did[i].StartsWith(what, StringComparison.Ordinal)) return true;
            return false;
        }

        private static bool Said(Scene s, string what) { return Did(s, what); }

        // The last thing the world was asked to do that begins with `what`, or "" - how a scene answers the
        // menu of whichever row was just right-clicked.
        private static string Last(Scene s, string what)
        {
            for (int i = s.W.Did.Count - 1; i >= 0; i--)
                if (s.W.Did[i].StartsWith(what, StringComparison.Ordinal)) return s.W.Did[i];
            return "";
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

        // How many `what` sit between the first `from` and the next `to` after it.
        private static int Between(Scene s, string from, string to, string what)
        {
            int a = Index(s, from);
            if (a < 0) return -1;
            int n = 0;
            for (int i = a + 1; i < s.W.Did.Count; i++)
            {
                if (s.W.Did[i].StartsWith(to, StringComparison.Ordinal)) return n;
                if (s.W.Did[i].StartsWith(what, StringComparison.Ordinal)) n++;
            }
            return -1;
        }

        private static int Logged(Scene s, string what)
        {
            int n = 0;
            for (int i = 0; i < s.W.Log.Count; i++)
                if (s.W.Log[i].IndexOf(what, StringComparison.OrdinalIgnoreCase) >= 0) n++;
            return n;
        }

        // ============================================================ builders

        // A names reading: every entry a member row, null = a member whose name
        // was not read.
        private static RowsReading Full(DateTime at, List<string> people)
        {
            RowsReading r = new RowsReading();
            List<PartyRow> rows = new List<PartyRow>();
            for (int i = 0; i < people.Count; i++)
            {
                PartyRow row = new PartyRow();
                row.Slot = i;
                row.Framed = true;
                row.Member = true;
                row.Name = people[i];
                row.NameRun = people[i] != null;
                row.ClickX = 44;
                row.ClickY = 200 + i * 70 + 33;
                rows.Add(row);
            }
            r.Rows = rows.ToArray();
            r.Members = rows.Count;
            r.Seen = rows.Count > 0 ? RowsSeen.Rows : RowsSeen.None;
            r.AllNamed = true;
            for (int i = 0; i < rows.Count; i++) if (rows[i].Name == null) r.AllNamed = false;
            r.At = at;
            return r;
        }

        // The cheap watch: frames and name runs, no names at all.
        private static RowsReading Cheap(DateTime at, int members)
        {
            RowsReading r = new RowsReading();
            List<PartyRow> rows = new List<PartyRow>();
            for (int i = 0; i < members; i++)
            {
                PartyRow row = new PartyRow();
                row.Slot = i;
                row.Framed = true;
                row.Member = true;
                row.NameRun = true;
                row.ClickX = 44;
                row.ClickY = 200 + i * 70 + 33;
                rows.Add(row);
            }
            r.Rows = rows.ToArray();
            r.Members = rows.Count;
            r.Seen = rows.Count > 0 ? RowsSeen.Rows : RowsSeen.None;
            r.AllNamed = false;
            r.At = at;
            return r;
        }

        private static RowsReading None(DateTime at)
        {
            RowsReading r = new RowsReading();
            r.Seen = RowsSeen.None;
            r.Rows = new PartyRow[0];
            r.At = at;
            return r;
        }

        // A reading that covered the whole stack: every row came back, which is what the promote step
        // demands of the reading it measures its own click against (NoticeReading.Whole).
        private static NoticeReading Seen(DateTime at, List<Notice> ns)
        {
            NoticeReading nr = new NoticeReading();
            nr.Seen = true;
            nr.Notices = new List<Notice>(ns);
            nr.Lines = ns.Count;
            nr.Rows = Promote.NoticeLines;
            nr.Grabbed = Promote.NoticeLines;
            nr.At = at;
            return nr;
        }

        // The game is not in front, or the band does not fit: nothing was grabbed and nothing is claimed.
        // This is what ScreenEyes.Blind -> PartyNotices.Read answers, verbatim.
        private static NoticeReading Refused(DateTime at, string why)
        {
            NoticeReading nr = new NoticeReading();
            nr.Why = why;
            nr.Rows = Promote.NoticeLines;
            nr.At = at;
            return nr;
        }

        // The dangerous one: some bands came back, others did not. Seen is true, the notices that WERE read
        // are in it, and the rows that were never looked at are simply absent - indistinguishable, by count
        // alone, from rows that held nothing.
        private static NoticeReading Partly(DateTime at, List<Notice> ns, int grabbed)
        {
            NoticeReading nr = Seen(at, ns);
            nr.Grabbed = grabbed;
            nr.Unreadable = Promote.NoticeLines - grabbed;
            return nr;
        }

        private static Notice N(NoticeKind kind, string name)
        {
            Notice n = new Notice();
            n.Kind = kind;
            n.Name = name;
            return n;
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

        // A typed party line as the log echoes it back: without the channel marker.
        private static string EchoOf(string said)
        {
            return said != null && said.Length > 0 && said[0] == '%' ? said.Substring(1) : said;
        }

        private static FeedParse PartyLine(string name, string text)
        {
            FeedParse f = new FeedParse();
            f.Channel = FeedChannel.Party;
            f.Name = name;
            f.Tag = "";
            f.Text = text;
            return f;
        }

        private static PromoteAim Found(string who)
        {
            PromoteAim a = new PromoteAim();
            a.Found = true;
            a.ClickX = AimX;
            a.ClickY = AimY;
            a.Who = who;
            return a;
        }

        // Where PartyRows puts the portrait of the row in that slot, as the fake
        // panel above builds it: the point the run right-clicks.
        private static string Row(int slot) { return "44," + (200 + slot * 70 + 33); }

        private static PromoteAim NotFound(string reason, string who)
        {
            PromoteAim a = new PromoteAim();
            a.Found = false;
            a.Reason = reason;
            a.Who = who;
            return a;
        }
    }
}
