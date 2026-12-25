using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // Handing the party over: the geometry, the gate, and the one property the
    // whole thing exists for - no point is ever returned unless the caption
    // under it was read and said PROMOTE TO LEADER.
    //
    // Most of this runs against a substituted screen, which is the point: a
    // menu where the button is missing, or carries another caption, or belongs
    // to another player, is a screen nobody can produce on demand in a live
    // game. The last two suites run the real model over the owner's own frames.
    internal static class PromoteTests
    {
        private const string Runner = "RunnerGuy";

        public static void RunAll()
        {
            TestKit.Suite("Promote");

            TheTextIsFoundByItsOwnInk();
            TheGeometryScales();
            TheOffsetsStartAtTheGuess();
            TheGate();
            TheLeaderNoticeIsRecognised();
            OnlyANewLeaderNoticeCounts();
            TheAccountIsTheKey();
            TheNoticeRowsStackUpward();

            NoEyesNoPoint();
            BlindEyesNoPoint();
            NoRunnerNoPoint();
            ACaptionThatIsNotThereIsNotClicked();
            AnotherCaptionOnTheButtonIsNotClicked();
            AMenuStillMovingIsNotClicked();
            AnotherPlayersMenuIsNotClicked();
            AnUnreadableHeaderIsNotClicked();
            TheRightMenuIsAimedAt();

            AnOldProfileReadsAsOff();
            TheRunnerFieldReachesTheSetting();
            RefillOnlyDuringARun();
            AStoppedRunIsNotResumed();
            NoFieldListensToThePanel();
            TheButtonWaitsForTheGame();
            OnBothRealFrames();
        }

        // ---- the piece everything rests on -------------------------------

        private static byte[] Band(int w, int h, int[][] runs)
        {
            byte[] b = new byte[w * h];
            for (int i = 0; i < runs.Length; i++)
                for (int y = h / 2 - 4; y <= h / 2 + 4; y++)
                    for (int x = runs[i][0]; x <= runs[i][1]; x++)
                        if (x >= 0 && x < w && y >= 0 && y < h) b[y * w + x] = 200;
            return b;
        }

        private static void TheTextIsFoundByItsOwnInk()
        {
            // One caption, nothing else.
            List<int[]> r = Promote.TextRuns(Band(400, 23, new int[][] { new int[] { 100, 268 } }), 400, 23, 60);
            TestKit.Eq(r.Count, 1, "одна надпись - один участок");
            TestKit.Eq(r[0][0] + ".." + r[0][1], "100..268", "и он ровно по её чернилам");

            // Letters are 2-3 px apart and must not split the caption; the
            // plate's own chrome is 13 px away and must not join it.
            byte[] gappy = Band(400, 23, new int[][] {
                new int[] { 100, 140 }, new int[] { 148, 200 },   // 7 px gap: one word
                new int[] { 260, 268 } });                        // 59 px away: not ours
            List<int[]> g = Promote.TextRuns(gappy, 400, 23, 60);
            TestKit.Eq(g[0][0] + ".." + g[0][1], "100..200", "буквенный просвет не рвёт надпись");
            TestKit.Eq(g.Count, 1, "а далёкий кусок плашки к ней не приклеивается");

            // The longest run comes first, so the caption wins over clutter.
            byte[] noisy = Band(400, 23, new int[][] {
                new int[] { 10, 80 }, new int[] { 150, 330 } });
            List<int[]> n = Promote.TextRuns(noisy, 400, 23, 60);
            TestKit.Eq(n[0][0] + ".." + n[0][1], "150..330", "самый длинный участок пробуется первым");

            TestKit.Eq(Promote.TextRuns(new byte[400 * 23], 400, 23, 60).Count, 0,
                       "в пустой полосе текста нет");
            TestKit.Eq(Promote.TextRuns(null, 400, 23, 60).Count, 0, "и в отсутствующей тоже");
            TestKit.Eq(Promote.TextRuns(new byte[10], 400, 23, 60).Count, 0,
                       "обрезанный буфер не роняет программу");
        }

        private static void TheGeometryScales()
        {
            TestKit.Eq(Promote.Scale(23, 1080, 2160), 46, "высота кнопки удваивается на удвоенном экране");
            TestKit.Eq(Promote.Scale(100, 0, 500), 100, "нулевой эталон ничего не ломает");
            TestKit.Eq(Promote.Scale(1889, 1920, 2560), 2519, "полоса оповещений тоже масштабируется");
        }

        private static void TheOffsetsStartAtTheGuess()
        {
            List<int> d = Promote.Offsets(1080, Promote.Unknown);
            TestKit.Eq(d[0], 95, "первым пробуется самый вероятный сдвиг");
            TestKit.Eq(d[1], 90, "потом ближний сосед сверху");
            TestKit.Eq(d[2], 100, "потом снизу");
            TestKit.Ok(d.Contains(60) && d.Contains(130), "и перебор доходит до краёв");

            List<int> known = Promote.Offsets(1080, 112);
            TestKit.Eq(known[0], 112, "запомненный сдвиг пробуется первым");

            List<string> seen = new List<string>();
            int dup = 0;
            for (int i = 0; i < known.Count; i++)
            {
                string k = known[i].ToString();
                if (seen.Contains(k)) dup++; else seen.Add(k);
            }
            TestKit.Eq(dup, 0, "один и тот же сдвиг не читается дважды");
        }

        private static void TheGate()
        {
            DateTime now = new DateTime(2026, 12, 22, 20, 0, 0);
            DateTime old = now.AddSeconds(-30);

            TestKit.Ok(Promote.MayRun(true, true, true, true, true, now, old, 8.0), "всё готово - можно");
            TestKit.Ok(!Promote.MayRun(false, true, true, true, true, now, old, 8.0), "выключено - нельзя");
            TestKit.Ok(!Promote.MayRun(true, false, true, true, true, now, old, 8.0), "без ника бегуна - нельзя");
            TestKit.Ok(!Promote.MayRun(true, true, false, true, true, now, old, 8.0),
                       "глаза слепы - нельзя (это главное: не читаем - не кликаем)");
            TestKit.Ok(!Promote.MayRun(true, true, true, false, true, now, old, 8.0), "игра не впереди - нельзя");
            TestKit.Ok(!Promote.MayRun(true, true, true, true, false, now, old, 8.0), "бегуна нет в пати - нельзя");
            TestKit.Ok(!Promote.MayRun(true, true, true, true, true, now, now.AddSeconds(-2), 8.0),
                       "две секунды назад уже пробовали - рано");
            TestKit.Ok(Promote.MayRun(true, true, true, true, true, now, now.AddSeconds(30), 8.0),
                       "часы ушли назад - не блокируемся на часы");
        }

        private static void TheLeaderNoticeIsRecognised()
        {
            TestKit.Ok(Promote.SaysLeader("RunnerGuy has become a leader of your party.", Runner),
                       "оповещение о смене главы узнано");
            TestKit.Ok(Promote.SaysLeader("runnerguy has become a leader of your party.", Runner),
                       "регистр не мешает");
            TestKit.Ok(!Promote.SaysLeader("SomebodyElse has become a leader of your party.", Runner),
                       "главой стал не тот - не засчитано");
            TestKit.Ok(!Promote.SaysLeader("RunnerGuy has joined your party.", Runner),
                       "зашёл в пати - это не смена главы");
            TestKit.Ok(!Promote.SaysLeader("RunnerGuy has been invited to your party.", Runner),
                       "приглашён - тоже не она");
            TestKit.Ok(!Promote.SaysLeader(null, Runner), "пустая строка ничего не подтверждает");
            TestKit.Ok(!Promote.SaysLeader("has become a leader of your party.", Runner),
                       "без имени впереди - не засчитано");
            TestKit.Ok(Promote.SaysLeader("Anyone has become a leader of your party.", ""),
                       "без указанного бегуна достаточно самого предложения");
        }

        // The confirmation is the count going up across the click. A stale
        // notice - even one naming the very same runner - was there before, so
        // it must not pass for a new one.
        private static void OnlyANewLeaderNoticeCounts()
        {
            FakeEyes none = new FakeEyes("");
            none.Put("Somebody has joined your party.", 1500, 1880, 796);
            TestKit.Eq(Promote.LeaderNotices(none, 1920, 1080, null), 0,
                       "зашёл в пати - не смена главы, счёт 0");

            FakeEyes stale = new FakeEyes("");
            stale.Put("RunnerGuy has become a leader of your party.", 1400, 1880, 796);
            int before = Promote.LeaderNotices(stale, 1920, 1080, null);
            TestKit.Eq(before, 1, "старое оповещение посчитано до клика");

            // nothing new arrived: the count did not go up, so no confirmation
            TestKit.Ok(!(Promote.LeaderNotices(stale, 1920, 1080, null) > before),
                       "то же самое старое оповещение не засчитывается как новое");

            // the stack shifted up and a new line came in at the bottom
            FakeEyes fresh = new FakeEyes("");
            fresh.Put("RunnerGuy has become a leader of your party.", 1400, 1880, 769);
            fresh.Put("RunnerGuy has become a leader of your party.", 1400, 1880, 796);
            List<string> seen = new List<string>();
            int after = Promote.LeaderNotices(fresh, 1920, 1080, delegate(string t) { seen.Add(t); });
            TestKit.Ok(after > before, "появилось новое - счёт вырос, передача подтверждена");
            TestKit.Eq(seen.Count, 2, "и каждая такая строка попала в журнал");

            TestKit.Eq(Promote.LeaderNotices(new FakeEyes("окно игры не впереди"), 1920, 1080, null), 0,
                       "слепые глаза ничего не насчитывают");
            TestKit.Eq(Promote.LeaderNotices(null, 1920, 1080, null), 0, "и отсутствующие тоже");
        }

        private static void TheAccountIsTheKey()
        {
            TestKit.Eq(Promote.Bare("(Varnhol1#7674)"), "Varnhol1#7674", "скобки аккаунта снимаются");
            TestKit.Eq(Promote.Bare("Varnhol1#7674"), "Varnhol1#7674", "и без скобок ничего не ломается");
            TestKit.Eq(Promote.Bare(null), null, "и пустое остаётся пустым");
            TestKit.Ok(Promote.SameAccount("Varnhol1#7674", "Varnhol1#7674"), "полный аккаунт совпадает");
            TestKit.Ok(Promote.SameAccount("Varnhol1#7674", "varnhol1"), "и часть до решётки тоже");
            TestKit.Ok(!Promote.SameAccount("Varnhol1#7674", "Varnhol"), "а похожая - нет");
            TestKit.Ok(!Promote.SameAccount("Varnhol1#7674", "7674"), "и часть после решётки - нет");
            TestKit.Ok(!Promote.SameAccount(null, "x"), "нечего сравнивать - не совпало");
        }

        private static void TheNoticeRowsStackUpward()
        {
            List<int> ys = Promote.NoticeRows(1080);
            TestKit.Eq(ys[0], 796, "нижнее оповещение там, где измерено на его кадрах");
            TestKit.Eq(ys[1], 769, "следующее - на шаг выше");
            TestKit.Eq(ys.Count, Promote.NoticeLines, "читается вся пачка");
            for (int i = 1; i < ys.Count; i++)
                if (ys[i] >= ys[i - 1]) { TestKit.Ok(false, "строки идут снизу вверх"); return; }
            TestKit.Ok(true, "строки идут снизу вверх");
        }

        // ---- the decision, against a substituted screen -------------------

        private static void NoPoint(PromoteAim aim, string what)
        {
            TestKit.Check(!aim.Found && aim.ClickX == 0 && aim.ClickY == 0 && aim.Reason.Length > 0,
                          what, aim.Found ? "ВЕРНУЛ ТОЧКУ " + aim.ClickX + "," + aim.ClickY : aim.Reason);
        }

        // A menu exactly where his own frame has one: the caption's ink at
        // x 610..778, the entry below it, and the header 76 px above.
        private static FakeEyes AMenu()
        {
            FakeEyes e = new FakeEyes("");
            e.Put(Promote.LeaderCaption, 111, 279, 335);
            e.Put(Promote.KickCaption, 123, 266, 380);
            e.Put("(" + Runner + "#1234)", 120, 270, 283);
            return e;
        }

        private static void NoEyesNoPoint()
        {
            NoPoint(Promote.Aim(null, 88, 240, 1920, 1080, Promote.Unknown, Runner, null),
                    "без глаз точка не возвращается");
        }

        private static void BlindEyesNoPoint()
        {
            NoPoint(Promote.Aim(new FakeEyes("окно игры не впереди"), 88, 240, 1920, 1080,
                                Promote.Unknown, Runner, null),
                    "слепые глаза - точка не возвращается");
        }

        private static void NoRunnerNoPoint()
        {
            NoPoint(Promote.Aim(AMenu(), 88, 240, 1920, 1080, 95, "   ", null),
                    "без аккаунта бегуна точка не возвращается, даже если кнопка на месте");
        }

        private static void ACaptionThatIsNotThereIsNotClicked()
        {
            PromoteAim aim = Promote.Aim(new FakeEyes(""), 88, 240, 1920, 1080,
                                         Promote.Unknown, Runner, null);
            NoPoint(aim, "кнопки нет на экране - ни одного клика");
        }

        private static void AnotherCaptionOnTheButtonIsNotClicked()
        {
            // The plate is there, in exactly the right place - and it says
            // KICK FROM PARTY. This is the anti-goal, as a test.
            FakeEyes e = new FakeEyes("");
            e.Put(Promote.KickCaption, 111, 279, 335);
            e.Put("(" + Runner + "#1234)", 120, 270, 283);
            NoPoint(Promote.Aim(e, 88, 240, 1920, 1080, 95, Runner, null),
                    "на кнопке другая надпись (KICK FROM PARTY) - ни одного клика");
        }

        private static void AMenuStillMovingIsNotClicked()
        {
            FakeEyes e = AMenu();
            e.AcceptOnce = true;                 // first frame yes, second no
            PromoteAim aim = Promote.Aim(e, 88, 240, 1920, 1080, 95, Runner, null);
            NoPoint(aim, "меню ещё двигалось - ни одного клика");
            TestKit.Ok(aim.Reason.IndexOf("двигалось", StringComparison.Ordinal) >= 0,
                       "и причина названа: " + aim.Reason);
        }

        private static void AnotherPlayersMenuIsNotClicked()
        {
            FakeEyes e = new FakeEyes("");
            e.Put(Promote.LeaderCaption, 111, 279, 335);
            e.Put("(SomebodyElse#9999)", 120, 270, 283);
            PromoteAim aim = Promote.Aim(e, 88, 240, 1920, 1080, 95, Runner, null);
            NoPoint(aim, "меню чужого игрока - ни одного клика");
            TestKit.Eq(aim.Who, "SomebodyElse#9999", "и в журнал попадает, чьё меню это было");
        }

        private static void AnUnreadableHeaderIsNotClicked()
        {
            FakeEyes e = new FakeEyes("");
            e.Put(Promote.LeaderCaption, 111, 279, 335);   // no account line at all
            NoPoint(Promote.Aim(e, 88, 240, 1920, 1080, 95, Runner, null),
                    "аккаунт в шапке не прочитался - ни одного клика");
        }

        private static void TheRightMenuIsAimedAt()
        {
            List<string> log = new List<string>();
            PromoteAim aim = Promote.Aim(AMenu(), 88, 240, 1920, 1080, 95, Runner,
                                         delegate(string t) { log.Add(t); });
            TestKit.Ok(aim.Found, "правильное меню - точка возвращается");
            TestKit.Eq(aim.ClickX, 195, "клик в середину надписи по горизонтали");
            TestKit.Eq(aim.ClickY, 335, "и ровно в её центр по вертикали");
            TestKit.Eq(aim.Dy, 95, "сдвиг запоминается");
            TestKit.Ok(aim.BoxW >= 169 + 2 * Promote.Pad - 1,
                       "прямоугольник шире надписи на поля с обеих сторон: " + aim.BoxW);
            TestKit.Ok(log.Count >= 2, "в журнал попали и подтверждение, и строка ниже");
        }

        // ---- settings and the focus trap ---------------------------------

        private static void AnOldProfileReadsAsOff()
        {
            string json = "{\"InviteOn\":true,\"ScreenOn\":true}";
            var ser = new DataContractJsonSerializer(typeof(Settings));
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                Settings old = (Settings)ser.ReadObject(ms);
                TestKit.Ok(!old.PromoteOn, "старый профиль: передача лидерства выключена");
                TestKit.Ok(string.IsNullOrEmpty(old.RunnerNick), "старый профиль: ника бегуна нет");
                TestKit.Ok(!old.PromoteOffsetKnown, "старый профиль: сдвиг меню не выучен");
                TestKit.Eq(old.PromoteDy, 0, "и ноль в нём не означает выученный ноль");
            }
        }

        // ---- "Refill when somebody leaves" acts only while a run is on ----
        //
        // His words, 2026-12-22: the refill must work only during F8. Seen
        // twice in his journal of 1.14.0: he pressed Stop, and 0.3 s later the
        // panel read 0, the engine re-opened the round and the spam started
        // again on its own. A stop the ENGINE asked for is when the refill may
        // still work; a stop HE made is not.
        //
        // Since 2026-12-23 that is only half the gate: a stop the engine asked
        // for because the party COUNTED full ends the refill for the round as
        // well (InviteEngine.WasFull), so what is tested below is the other
        // engine stop - the game's own refusal while he is still recruiting.
        private static int Kinds(List<InviteAction> acts, ActionKind kind)
        {
            int n = 0;
            for (int i = 0; i < acts.Count; i++) if (acts[i].Kind == kind) n++;
            return n;
        }

        private static void RefillOnlyDuringARun()
        {
            InviteConfig cfg = new InviteConfig();
            cfg.Slots = 4;
            cfg.OnlyGameFull = true;
            cfg.ResumeOnLeave = true;
            Vocabulary v = cfg.Voc;
            InviteEngine e = new InviteEngine(cfg, delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            DateTime t0 = new DateTime(2026, 12, 22, 22, 0, 0);
            e.NewRound(t0);

            // Пати полная по счёту ИГРЫ, а не по экрану: с 2026-12-23 рефил
            // умирает навсегда, как только пати один раз собралась (WasFull,
            // PartyPanelTests), поэтому проверять ворота runOn можно только на
            // отказе игры - это и есть «ещё набираем».
            List<InviteAction> full = e.Feed(ChatLog.Parse(
                "[INFO Client 1] : Failed to send invitation because your party is already full."),
                t0.AddSeconds(2));
            TestKit.Eq(Kinds(full, ActionKind.StopCycle), 1, "игра сказала, что пати полная - спам стоп");
            TestKit.Ok(!e.WasFull, "но столько людей никто не считал");

            List<InviteAction> stopped = e.SeeParty(0, t0.AddSeconds(4), false);
            TestKit.Eq(Kinds(stopped, ActionKind.ResumeCycle), 0,
                       "он сам остановил запуск - панель опустела, но спам НЕ возобновляется");
            TestKit.Ok(e.PartyFull, "и круг не открывается заново за его спиной");

            List<InviteAction> live = e.SeeParty(2, t0.AddSeconds(6), true);
            TestKit.Eq(Kinds(live, ActionKind.ResumeCycle), 1,
                       "а во время запуска кто-то вышел - рефил работает, как раньше");

            e.Feed(ChatLog.Parse(
                "[INFO Client 1] : Failed to send invitation because your party is already full."),
                t0.AddSeconds(8));
            TestKit.Eq(Kinds(e.SeeParty(1, t0.AddSeconds(10)), ActionKind.ResumeCycle), 1,
                       "старый вызов без признака ведёт себя как во время запуска");
        }

        private static void AStoppedRunIsNotResumed()
        {
            Form f = null;
            try
            {
                f = (Form)Activator.CreateInstance(typeof(MainForm), true);
                FieldInfo runOn = f.GetType().GetField("runOn", BindingFlags.Instance | BindingFlags.NonPublic);
                FieldInfo pending = f.GetType().GetField("stopPending", BindingFlags.Instance | BindingFlags.NonPublic);
                FieldInfo worker = f.GetType().GetField("workerRunning", BindingFlags.Instance | BindingFlags.NonPublic);
                MethodInfo resume = f.GetType().GetMethod("ResumeMacro", BindingFlags.Instance | BindingFlags.NonPublic);
                MethodInfo stopAll = f.GetType().GetMethod("StopAll", BindingFlags.Instance | BindingFlags.NonPublic);
                TestKit.Ok(runOn != null && pending != null && worker != null && resume != null && stopAll != null,
                           "у формы есть признак запуска");
                if (runOn == null || pending == null || worker == null || resume == null || stopAll == null) return;

                // No real sender may start in a test: "alive" is faked, on the
                // core as well as on the form's own mirror, so the resume below
                // finds one alive and launches no thread of its own.
                ChatSender snd = (ChatSender)Field(f, "sender");
                snd.FakeAlive(SenderJob.Cycle);
                snd.StartCycle(new SenderCursor(0, 1, 1));
                snd.EngineStop("0 of 4 on screen");
                worker.SetValue(f, true);

                runOn.SetValue(f, false);
                pending.SetValue(f, true);
                resume.Invoke(f, new object[] { "0 of 4 on screen" });
                TestKit.Eq(pending.GetValue(f), true,
                           "после его остановки просьба движка возобновить спам отклоняется");

                runOn.SetValue(f, true);
                resume.Invoke(f, new object[] { "3 of 4 on screen" });
                TestKit.Eq(pending.GetValue(f), false, "во время запуска возобновление проходит");

                worker.SetValue(f, false);
                stopAll.Invoke(f, null);
                TestKit.Eq(runOn.GetValue(f), false, "Stop и F9 гасят признак запуска");

                // F8 pressed while running stops the run too: the toggle branch
                // in WndProc has to clear the flag before it stops. Read in
                // every file of MainForm (TestKit.FormSource), not Program.cs alone.
                string src = TestKit.FormSource();
                if (src != null)
                {
                    TestKit.Ok(src.IndexOf("else if (running) { runOn = false; StopMacro(); }", StringComparison.Ordinal) >= 0,
                               "повторное F8 тоже гасит признак запуска");
                    TestKit.Ok(src.IndexOf("engine.SeeParty(count, now, runOn)", StringComparison.Ordinal) >= 0,
                               "панель передаёт движку, идёт ли запуск");
                }
                else TestKit.Skip("F8 и панель по исходнику", "не нашёл src\\Program.cs");
            }
            finally { if (f != null) f.Dispose(); }
        }

        // ---- a field that is typed into has to reach its setting ---------
        //
        // ShadInput is a Panel around a real TextBox (Inner). Typing raises
        // Inner.TextChanged; the panel's own TextChanged never fires, because
        // its Text property is overridden to pass straight through. 1.14.0
        // shipped inpRunner hung on the PANEL's event: the account the owner
        // typed never reached runnerNick, was never saved, and the handover
        // could only ever answer "no runner". The earlier tests missed it by
        // setting the field through reflection instead of typing.
        private static object Field(object o, string name)
        {
            FieldInfo fi = o.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return fi == null ? null : fi.GetValue(o);
        }

        private static void TheRunnerFieldReachesTheSetting()
        {
            Form f = null;
            try
            {
                f = (Form)Activator.CreateInstance(typeof(MainForm), true);

                ShadInput runner = Field(f, "inpRunner") as ShadInput;
                TestKit.Ok(runner != null, "поле бегуна существует");
                if (runner == null) return;
                runner.Inner.Text = "Runner#1234";                 // what typing does
                TestKit.Eq(Field(f, "runnerNick"), "Runner#1234",
                           "набранный аккаунт бегуна доходит до настройки");

                MethodInfo capture = f.GetType().GetMethod("CaptureSettings",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                Settings snap = (Settings)capture.Invoke(f, null);
                TestKit.Eq(snap.RunnerNick, "Runner#1234", "и сохраняется в профиль");

                ShadInput key = Field(f, "inpSocialKey") as ShadInput;
                TestKit.Ok(key != null, "поле клавиши соц. панели существует");
                if (key == null) return;
                key.Inner.Text = "o";
                TestKit.Eq(Field(f, "socialKey"), "o",
                           "набранная клавиша соц. панели тоже доходит до настройки");
            }
            finally { if (f != null) f.Dispose(); }
        }

        // The whole class of it, on the source: no input may hang its handler
        // on the panel. Every "inpX.TextChanged +=" without ".Inner" is a
        // field that silently ignores the keyboard. MainForm is partial
        // (Program.cs, the MainForm.*.cs parts, Shell.cs, Page.*.cs): every
        // src file that declares it is read (TestKit.FormFiles), not only
        // Program.cs.
        private static void NoFieldListensToThePanel()
        {
            string[] paths = TestKit.FormFiles();
            if (paths.Length == 0)
            {
                TestKit.Skip("ни одно поле не слушает панель", "не нашёл src\\Program.cs");
                return;
            }

            List<string> bad = new List<string>();
            int files = 0;
            foreach (string path in paths)
            {
                string[] lines = File.ReadAllLines(path);
                files++;
                for (int i = 0; i < lines.Length; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("//", StringComparison.Ordinal)) continue;
                    int at = t.IndexOf(".TextChanged +=", StringComparison.Ordinal);
                    if (at <= 0 || !t.StartsWith("inp", StringComparison.Ordinal)) continue;
                    if (t.IndexOf(".Inner.TextChanged +=", StringComparison.Ordinal) < 0)
                        bad.Add(Path.GetFileName(path) + ":" + (i + 1) + ": " + t.Substring(0, at));
                }
            }
            TestKit.Ok(files >= 2, "прочитаны все файлы формы, а не один Program.cs (" + files + ")");
            TestKit.Check(bad.Count == 0, "ни одно поле ввода не подписано на событие панели",
                          bad.Count == 0 ? "" : string.Join("; ", bad.ToArray()));
        }

        private static void TheButtonWaitsForTheGame()
        {
            TestKit.Ok(GameFocus.WaitFor(delegate { return true; }, 1000, 10),
                       "игра уже впереди - ждать нечего");

            int calls = 0;
            bool came = GameFocus.WaitFor(delegate { calls++; return calls >= 3; }, 2000, 10);
            TestKit.Ok(came, "игра вышла вперёд во время ожидания - работаем");
            TestKit.Ok(calls >= 3, "и проверка повторялась, а не спала вслепую (" + calls + ")");

            int before = Environment.TickCount;
            TestKit.Ok(!GameFocus.WaitFor(delegate { return false; }, 300, 10),
                       "игра так и не вышла вперёд - отказ, а не вечное ожидание");
            int spent = Environment.TickCount - before;
            TestKit.Ok(spent >= 250 && spent < 3000, "и ожидание кончилось вовремя (" + spent + " мс)");

            TestKit.Ok(!GameFocus.WaitFor(null, 100, 10), "без проверки ждать нечего");
        }

        // ---- and against the real model on the owner's own frames ---------
        //
        // Two frames of the SAME menu, taken differently: one plate is 218 px
        // wide, the other 242, and the captions sit at different x in each.
        // Both must work, or the box is still being guessed.
        private static void OnBothRealFrames()
        {
            AimAtAFrame(GameEyesTests.Menu, "кадр из пакета", 335, 75);
            AimAtAFrame(GameEyesTests.Social, "кадр соц-панели", 539, 553);
            TheNoticesAreReadOnTheRealFrames();
        }

        private static void AimAtAFrame(FrameEyes frame, string label, int promoteCentreY, int cursorX)
        {
            if (frame == null) { TestKit.Skip("Aim: " + label, "нет model.bin или кадра"); return; }

            // The runner's name is read off the frame rather than written into
            // this file: it belongs to a real player. The band is the one the
            // right-click point would give, so the name is hunted exactly where
            // Aim hunts it.
            int cursorY = promoteCentreY - Promote.GuessDy;
            int bandX = cursorX - Promote.BandLeft;
            if (bandX < 0) bandX = 0;
            string account = Promote.HeaderAccount(frame, bandX,
                                            Promote.BandLeft + Promote.BandRight,
                                            promoteCentreY, 1920, 1080,
                                            Promote.Pad, Promote.MinRun);
            if (account == null) { TestKit.Skip("Aim: " + label, "аккаунт в шапке не прочитался"); return; }
            string who = Promote.Bare(account);

            List<string> log = new List<string>();
            PromoteAim aim = Promote.Aim(frame, cursorX, cursorY, 1920, 1080, Promote.Unknown, who,
                                         delegate(string t) { log.Add(t); });
            TestKit.Check(aim.Found, "Aim: " + label + " - кнопка найдена чтением",
                          aim.Found ? "прочитано прямоугольников: " + aim.Looks : aim.Reason);
            for (int i = 0; i < log.Count; i++) Console.WriteLine("      " + log[i]);
            if (aim.Found)
            {
                TestKit.Eq(aim.ClickY, promoteCentreY, "Aim: " + label + " - точка клика в центре надписи");
                TestKit.Ok(Promote.SameAccount(aim.Who, who), "Aim: " + label + " - аккаунт в шапке совпал");
            }

            PromoteAim other = Promote.Aim(frame, cursorX, cursorY, 1920, 1080, Promote.GuessDy,
                                           "NotThisPlayer", null);
            // The reason names the account it read, which belongs to a real
            // player, so the check is made here and only the verdict printed.
            TestKit.Check(!other.Found && other.ClickX == 0 && other.Reason.Length > 0,
                          "Aim: " + label + " - в пати не тот игрок, ни одного клика",
                          other.Found ? "ВЕРНУЛ ТОЧКУ" : "отказ назван, аккаунт не печатаем");
        }

        private static void TheNoticesAreReadOnTheRealFrames()
        {
            if (GameEyesTests.Eyes == null || !GameEyesTests.Eyes.Available)
            { TestKit.Skip("оповещения на кадрах", "нет model.bin"); return; }

            CheckNotice("party-leader-notice-1920x1080.png", true);
            CheckNotice("party-join-notices-1920x1080.png", false);
            CountOnFrame("party-leader-notice-1920x1080.png", 1);
            CountOnFrame("party-join-notices-1920x1080.png", 0);
        }

        private static void CountOnFrame(string file, int want)
        {
            int w, h;
            byte[] grey = FrameEyes.LoadGrey(Path.Combine(GameEyesTests.FramesDir(), file), out w, out h);
            if (grey == null) { TestKit.Skip("счёт оповещений: " + file, "нет кадра"); return; }
            FrameEyes eye = new FrameEyes(grey, w, h, GameEyesTests.Eyes);
            TestKit.Eq(Promote.LeaderNotices(eye, w, h, null), want,
                       "счёт оповещений о смене главы: " + file);
        }

        // A refusal note carries what was read, and what was read starts with
        // a real player's name: keep the reason and the sentence, drop the name.
        private static string Masked(string note)
        {
            if (note == null) return "";
            string key = "(прочитано \"";
            int at = note.IndexOf(key, StringComparison.Ordinal);
            if (at < 0) return note;
            string head = note.Substring(0, at + key.Length);
            string rest = note.Substring(at + key.Length);
            int sp = rest.IndexOf(' ');
            return sp > 0 ? head + "<ник>" + rest.Substring(sp) : head + rest;
        }

        private static void CheckNotice(string file, bool expectLeader)
        {
            int w, h;
            byte[] grey = FrameEyes.LoadGrey(
                Path.Combine(GameEyesTests.FramesDir(), file), out w, out h);
            if (grey == null) { TestKit.Skip("оповещения: " + file, "нет кадра"); return; }
            FrameEyes eye = new FrameEyes(grey, w, h, GameEyesTests.Eyes);

            List<int> rows = Promote.NoticeRows(h);
            int read = 0;
            bool leader = false;
            string whoGotIt = null;
            for (int i = 0; i < rows.Count; i++)
            {
                int top = rows[i] - Promote.NoticeH / 2;
                int gw, gh;
                string note;
                byte[] band = eye.Grab(Promote.NoticeX0, top,
                                       Promote.NoticeX1 - Promote.NoticeX0 + 1,
                                       Promote.NoticeH, out gw, out gh, out note);
                if (band == null) continue;
                List<int[]> runs = Promote.TextRuns(band, gw, gh, Promote.MinRun);
                for (int r = 0; r < runs.Count; r++)
                {
                    int x = Promote.NoticeX0 + runs[r][0] - Promote.Pad;
                    int bw = runs[r][1] - runs[r][0] + 1 + 2 * Promote.Pad;
                    string line = eye.ReadLine(x, top, bw, Promote.NoticeH, out note);
                    if (line == null || line.Trim().Length == 0)
                    {
                        Console.WriteLine("      y=" + rows[i] + "  отказ в x " + x + ".." + (x + bw - 1)
                                          + ": " + Masked(note));
                        continue;
                    }
                    read++;
                    // The sentence is printed, the player's name is not.
                    int at = line.IndexOf(' ');
                    Console.WriteLine("      y=" + rows[i] + "  <ник> " +
                                      (at > 0 ? line.Substring(at + 1) : "(без пробела)"));
                    if (Promote.SaysLeader(line, ""))
                    {
                        leader = true;
                        whoGotIt = at > 0 ? line.Substring(0, at) : null;
                    }
                }
            }
            TestKit.Check(read > 0, "оповещения: " + file + " - строки прочитаны", read + " шт.");
            TestKit.Eq(leader, expectLeader,
                       "оповещения: " + file + (expectLeader
                           ? " - смена главы пати найдена" : " - смены главы тут нет"));
            if (expectLeader && whoGotIt != null)
                TestKit.Ok(!Promote.SaysLeader("NotThisPlayer has become a leader of your party.", whoGotIt),
                           "и имя из оповещения не совпадает с посторонним");
        }
    }

    // A screen with text on it, put there by the test. Grab draws the ink, so
    // TextRuns really has to find it; Confirm accepts a rectangle only when it
    // holds the whole line, which is what a too-narrow box would fail.
    internal sealed class FakeEyes : IScreenText
    {
        private sealed class Line
        {
            public int X0;
            public int X1;
            public int CentreY;
            public string Text;
            public bool Dim;
            public bool Unsure;
        }

        private readonly List<Line> lines = new List<Line>();
        private readonly List<string> used = new List<string>();
        private readonly string blind;

        // When true a rectangle confirms the first time it is read and refuses
        // afterwards - a menu caught half-way through its animation.
        public bool AcceptOnce;

        public FakeEyes(string why) { blind = why == null ? "" : why; }

        public string Blind { get { return blind; } }

        public void Put(string text, int x0, int x1, int centreY)
        {
            Line l = new Line();
            l.X0 = x0; l.X1 = x1; l.CentreY = centreY; l.Text = text;
            lines.Add(l);
        }

        // The same line as a dimmer screen draws it. Measured on another
        // player's screenshot of the SAME plate: the caption's ink peaks at
        // 76-84 instead of the owner's 107, and at Promote.Ink (70) the one
        // 126 px run the old code demanded falls apart into runs of 26, 1, 1,
        // 4 and 57 px. Here that is drawn as ink just over the threshold with
        // holes under it wider than Promote.LetterGap, which is the same thing
        // for every piece of code that hunts for a continuous run.
        public void PutDim(string text, int x0, int x1, int centreY)
        {
            Line l = new Line();
            l.X0 = x0; l.X1 = x1; l.CentreY = centreY; l.Text = text; l.Dim = true;
            lines.Add(l);
        }

        // A line the READER refuses, though it read it: "low confidence",
        // "possible missing character", "unstable" - the refusals measured all
        // over another player's real frame, on readings that are plainly
        // correct. A box holding one of these gives nothing to ReadLine and
        // gives the text to ReadLineEvenIfUnsure. dim says it is faintly drawn
        // as well, which is the real frame's case.
        public void PutUnsure(string text, int x0, int x1, int centreY, bool dim)
        {
            Line l = new Line();
            l.X0 = x0; l.X1 = x1; l.CentreY = centreY; l.Text = text;
            l.Dim = dim; l.Unsure = true;
            lines.Add(l);
        }

        public byte[] Grab(int x, int y, int w, int h, out int gotW, out int gotH, out string note)
        {
            note = ""; gotW = 0; gotH = 0;
            if (w <= 0 || h <= 0) { note = "пустая область"; return null; }
            byte[] b = new byte[w * h];
            for (int i = 0; i < lines.Count; i++)
            {
                Line l = lines[i];
                int ly = l.CentreY - y;
                for (int ry = ly - 4; ry <= ly + 4; ry++)
                {
                    if (ry < 0 || ry >= h) continue;
                    for (int lx = l.X0; lx <= l.X1; lx++)
                    {
                        int rx = lx - x;
                        if (rx < 0 || rx >= w) continue;
                        if (!l.Dim) { b[ry * w + rx] = 200; continue; }
                        // 14 px of faint ink, then 12 px under the threshold
                        b[ry * w + rx] = (byte)((lx - l.X0) % 26 < 14 ? 80 : 60);
                    }
                }
            }
            gotW = w; gotH = h;
            return b;
        }

        private Line At(int x, int y, int w, int h)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                Line l = lines[i];
                if (l.CentreY < y || l.CentreY >= y + h) continue;
                if (l.X0 < x || l.X1 > x + w - 1) continue;   // the box must hold it whole
                return l;
            }
            return null;
        }

        public bool Confirm(int x, int y, int w, int h, string expected, out string note)
        {
            Line l = At(x, y, w, h);
            if (l == null) { note = "no text"; return false; }
            if (l.Text != expected)
            {
                note = "not the expected text (прочитано \"" + l.Text + "\")";
                return false;
            }
            string key = x + ":" + y + ":" + w + ":" + h + ":" + expected;
            if (AcceptOnce && used.Contains(key)) { note = "unstable"; return false; }
            used.Add(key);
            note = "подтверждено";
            return true;
        }

        // Everything the box holds, left to right, the way a reader given a
        // rectangle with two words in it returns both: the plate's caption is
        // now read together with the account in front of it, in one reading.
        public string ReadLine(int x, int y, int w, int h, out string note)
        {
            List<Line> inside = Inside(x, y, w, h);
            for (int i = 0; i < inside.Count; i++)
                if (inside[i].Unsure) { note = "low confidence"; return null; }
            return Joined(inside, out note);
        }

        // The same box, and the reading even when the reader refused it.
        public string ReadLineEvenIfUnsure(int x, int y, int w, int h, out string note)
        {
            return Joined(Inside(x, y, w, h), out note);
        }

        private List<Line> Inside(int x, int y, int w, int h)
        {
            List<Line> inside = new List<Line>();
            for (int i = 0; i < lines.Count; i++)
            {
                Line l = lines[i];
                if (l.CentreY < y || l.CentreY >= y + h) continue;
                if (l.X0 < x || l.X1 > x + w - 1) continue;
                inside.Add(l);
            }
            inside.Sort(delegate(Line a, Line b) { return a.X0 - b.X0; });
            return inside;
        }

        private static string Joined(List<Line> inside, out string note)
        {
            if (inside.Count == 0) { note = "low confidence"; return null; }
            string text = "";
            for (int i = 0; i < inside.Count; i++) text += (i > 0 ? " " : "") + inside[i].Text;
            note = "conf 0.990";
            return text;
        }
    }
}
