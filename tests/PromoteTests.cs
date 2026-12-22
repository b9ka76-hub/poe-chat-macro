using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;

namespace PoeChatMacro
{
    // Handing the party over: the geometry, the gate, and the one property the
    // whole thing exists for - no point is ever returned unless the caption
    // under it was read and said PROMOTE TO LEADER.
    //
    // Most of this runs against substituted eyes, which is the point: a screen
    // where the button is missing, or carries another caption, or belongs to
    // another player, is a screen nobody can produce on demand in a live game.
    internal static class PromoteTests
    {
        private const string Runner = "RunnerGuy";

        public static void RunAll()
        {
            TestKit.Suite("Promote");

            TheMeasuredGeometry();
            TheGeometryScales();
            TheCandidatesStartAtTheGuess();
            ARememberedOffsetGoesFirst();
            TheGate();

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
            TheButtonWaitsForTheGame();
            OnTheRealFrame();
        }

        // A press puts THIS window in front, so a button that needs the game in
        // front has to wait rather than refuse. Checked on 2026-12-22: the
        // Calibrate button guarded on the foreground and was reached by a
        // mouse click, so it could never pass its own guard.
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

        // The serializer does not run field initialisers, so a profile written
        // before this feature existed has to READ as off, with no runner and no
        // remembered offset. Zero is a legal offset, which is why there is a
        // separate flag saying whether one was ever learned: without it every
        // old profile would claim to know that the menu opens exactly at the
        // cursor.
        private static void AnOldProfileReadsAsOff()
        {
            string json = "{\"InviteOn\":true,\"ScreenOn\":true}";
            var ser = new DataContractJsonSerializer(typeof(Settings));
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                Settings old = (Settings)ser.ReadObject(ms);
                TestKit.Ok(!old.PromoteOn, "старый профиль: передача лидерства выключена");
                TestKit.Ok(string.IsNullOrEmpty(old.RunnerNick), "старый профиль: ника бегуна нет");
                TestKit.Ok(!old.PromoteOffsetKnown, "старый профиль: смещение меню не выучено");
                TestKit.Eq(old.PromoteDx, 0, "и ноль в нём не означает выученный ноль");
            }
        }

        // ---- geometry --------------------------------------------------

        private static void TheMeasuredGeometry()
        {
            int x, y, w, h;
            Promote.ButtonRect(100, 335, 1920, 1080, out x, out y, out w, out h);
            TestKit.Eq(x + "," + y + "," + w + "," + h, "100,324,192,23",
                       "кнопка PROMOTE - ровно тот прямоугольник, на котором мерили");

            Promote.ButtonRect(100, 380, 1920, 1080, out x, out y, out w, out h);
            TestKit.Eq(y, 369, "кнопка KICK - на 45 px ниже");
            TestKit.Eq(Promote.KickCentreY(335, 1080), 380, "KICK строкой ниже PROMOTE");

            Promote.HeaderNameRect(100, 335, 1920, 1080, out x, out y, out w, out h);
            TestKit.Eq(x + "," + y + "," + w + "," + h, "110,247,170,26",
                       "шапка меню - узкий прямоугольник, на котором имя читается");
        }

        private static void TheGeometryScales()
        {
            int x, y, w, h;
            Promote.ButtonRect(200, 670, 3840, 2160, out x, out y, out w, out h);
            TestKit.Eq(w, 384, "ширина кнопки удваивается на удвоенном экране");
            TestKit.Eq(h, 46, "и высота тоже");
            TestKit.Eq(y, 648, "верх считается от центра в тех же долях");
            TestKit.Eq(Promote.Scale(100, 0, 500), 100, "нулевой эталон ничего не ломает");
        }

        private static void TheCandidatesStartAtTheGuess()
        {
            List<int[]> c = Promote.Candidates(88, 240, 1920, 1080, Promote.Unknown, Promote.Unknown);
            TestKit.Ok(c.Count > 0, "список смещений не пуст (" + c.Count + ")");

            // The first rectangle tried must be the one measured on the
            // owner's frame: x 100, caption centre 335. A box 12 px to the
            // left also confirms, but with no background margin at all, so
            // the order of the search is itself a safety property.
            TestKit.Eq(c[0][0] + "," + c[0][1], "100,335",
                       "первым пробуется измеренный прямоугольник, а не просто какой-то подходящий");
            TestKit.Eq(Promote.Outwards(95, 5, 15).Count, 7, "перебор идёт от догадки наружу");
            TestKit.Eq(Promote.Outwards(95, 5, 15)[1], 90, "сначала ближний сосед снизу");

            bool hasMeasured = false;
            for (int i = 0; i < c.Count; i++)
                if (c[i][0] == 100 && c[i][1] == 335) hasMeasured = true;
            TestKit.Ok(hasMeasured, "измеренная геометрия есть среди кандидатов");

            List<string> seen = new List<string>();
            int dup = 0;
            for (int i = 0; i < c.Count; i++)
            {
                string k = c[i][0] + ":" + c[i][1];
                if (seen.Contains(k)) dup++; else seen.Add(k);
            }
            TestKit.Eq(dup, 0, "один и тот же прямоугольник не читается дважды");
        }

        private static void ARememberedOffsetGoesFirst()
        {
            List<int[]> c = Promote.Candidates(88, 240, 1920, 1080, 12, 95);
            TestKit.Eq(c[0][0] + "," + c[0][1], "100,335",
                       "запомненное смещение пробуется первым");
        }

        private static void TheGate()
        {
            DateTime now = new DateTime(2026, 12, 22, 20, 0, 0);
            DateTime old = now.AddSeconds(-30);

            TestKit.Ok(Promote.MayRun(true, true, true, true, true, now, old, 8.0),
                       "всё готово - можно");
            TestKit.Ok(!Promote.MayRun(false, true, true, true, true, now, old, 8.0),
                       "выключено - нельзя");
            TestKit.Ok(!Promote.MayRun(true, false, true, true, true, now, old, 8.0),
                       "без ника бегуна - нельзя");
            TestKit.Ok(!Promote.MayRun(true, true, false, true, true, now, old, 8.0),
                       "глаза слепы - нельзя (это главное: не читаем - не кликаем)");
            TestKit.Ok(!Promote.MayRun(true, true, true, false, true, now, old, 8.0),
                       "игра не впереди - нельзя");
            TestKit.Ok(!Promote.MayRun(true, true, true, true, false, now, old, 8.0),
                       "бегуна ещё нет в пати - нельзя");
            TestKit.Ok(!Promote.MayRun(true, true, true, true, true, now, now.AddSeconds(-2), 8.0),
                       "две секунды назад уже пробовали - рано");
            TestKit.Ok(Promote.MayRun(true, true, true, true, true, now, now.AddSeconds(30), 8.0),
                       "часы ушли назад - не блокируемся на часы");
        }

        // ---- the decision, against substituted screens -------------------

        private static void NoPoint(PromoteAim aim, string what)
        {
            TestKit.Check(!aim.Found && aim.ClickX == 0 && aim.ClickY == 0 && aim.Reason.Length > 0,
                          what, aim.Found ? "ВЕРНУЛ ТОЧКУ " + aim.ClickX + "," + aim.ClickY
                                          : aim.Reason);
        }

        private static void NoEyesNoPoint()
        {
            NoPoint(Promote.Aim(null, 88, 240, 1920, 1080, Promote.Unknown, Promote.Unknown, Runner, null),
                    "без глаз точка не возвращается");
        }

        private static void BlindEyesNoPoint()
        {
            NoPoint(Promote.Aim(new FakeEyes("окно игры не впереди"), 88, 240, 1920, 1080,
                                Promote.Unknown, Promote.Unknown, Runner, null),
                    "слепые глаза - точка не возвращается");
        }

        private static void NoRunnerNoPoint()
        {
            FakeEyes e = new FakeEyes("");
            e.Accept(Promote.LeaderCaption, 100, 335);
            e.Name = Runner;
            NoPoint(Promote.Aim(e, 88, 240, 1920, 1080, 12, 95, "   ", null),
                    "без ника бегуна точка не возвращается, даже если кнопка на месте");
        }

        private static void ACaptionThatIsNotThereIsNotClicked()
        {
            FakeEyes e = new FakeEyes("");       // confirms nothing at all
            e.Name = Runner;
            PromoteAim aim = Promote.Aim(e, 88, 240, 1920, 1080,
                                         Promote.Unknown, Promote.Unknown, Runner, null);
            NoPoint(aim, "кнопки нет на экране - ни одного клика");
            TestKit.Ok(aim.Looks > 10, "и программа честно просмотрела все кандидаты (" + aim.Looks + ")");
        }

        private static void AnotherCaptionOnTheButtonIsNotClicked()
        {
            // The plate is there, in exactly the right place - and it says
            // KICK FROM PARTY. This is the anti-goal, as a test.
            FakeEyes e = new FakeEyes("");
            e.Accept(Promote.KickCaption, 100, 335);
            e.Name = Runner;
            NoPoint(Promote.Aim(e, 88, 240, 1920, 1080, 12, 95, Runner, null),
                    "на кнопке другая надпись (KICK FROM PARTY) - ни одного клика");
        }

        private static void AMenuStillMovingIsNotClicked()
        {
            FakeEyes e = new FakeEyes("");
            e.Accept(Promote.LeaderCaption, 100, 335);
            e.AcceptOnce = true;                 // first frame yes, second no
            e.Name = Runner;
            PromoteAim aim = Promote.Aim(e, 88, 240, 1920, 1080, 12, 95, Runner, null);
            NoPoint(aim, "меню ещё двигалось - ни одного клика");
            TestKit.Ok(aim.Reason.IndexOf("двигалось", StringComparison.Ordinal) >= 0,
                       "и причина названа: " + aim.Reason);
        }

        private static void AnotherPlayersMenuIsNotClicked()
        {
            FakeEyes e = new FakeEyes("");
            e.Accept(Promote.LeaderCaption, 100, 335);
            e.Name = "SomebodyElse";
            PromoteAim aim = Promote.Aim(e, 88, 240, 1920, 1080, 12, 95, Runner, null);
            NoPoint(aim, "меню чужого игрока - ни одного клика");
            TestKit.Eq(aim.Who, "SomebodyElse", "и в журнал попадает, чьё меню это было");
        }

        private static void AnUnreadableHeaderIsNotClicked()
        {
            FakeEyes e = new FakeEyes("");
            e.Accept(Promote.LeaderCaption, 100, 335);
            e.Name = null;                       // header refuses
            NoPoint(Promote.Aim(e, 88, 240, 1920, 1080, 12, 95, Runner, null),
                    "имя в шапке не прочиталось - ни одного клика");
        }

        private static void TheRightMenuIsAimedAt()
        {
            FakeEyes e = new FakeEyes("");
            e.Accept(Promote.LeaderCaption, 100, 335);
            e.Accept(Promote.KickCaption, 100, 380);
            e.Name = Runner;
            List<string> log = new List<string>();
            PromoteAim aim = Promote.Aim(e, 88, 240, 1920, 1080, 12, 95, Runner,
                                         delegate(string s) { log.Add(s); });
            TestKit.Ok(aim.Found, "правильное меню - точка возвращается");
            TestKit.Eq(aim.ClickX, 196, "клик в середину плашки по горизонтали");
            TestKit.Eq(aim.ClickY, 335, "и ровно в центр надписи по вертикали");
            TestKit.Eq(aim.Dx + "," + aim.Dy, "12,95", "смещение запоминается");
            TestKit.Ok(log.Count >= 2, "в журнал попали и подтверждение, и строка ниже");
        }

        // ---- and against the real model on the real frame ----------------

        private static void OnTheRealFrame()
        {
            if (GameEyesTests.Menu == null)
            {
                TestKit.Skip("Aim на настоящем кадре", "нет model.bin или кадра");
                return;
            }

            // The runner's name is read off the frame rather than written into
            // this file: it belongs to a real player.
            int hx, hy, hw, hh;
            Promote.HeaderNameRect(GameEyesTests.StripX0, 335, 1920, 1080, out hx, out hy, out hw, out hh);
            string note;
            string who = GameEyesTests.Menu.ReadLine(hx, hy, hw, hh, out note);
            if (who == null) { TestKit.Skip("Aim на настоящем кадре", "имя не прочиталось: " + note); return; }

            List<string> log = new List<string>();
            PromoteAim aim = Promote.Aim(GameEyesTests.Menu,
                                         GameEyesTests.CursorX, GameEyesTests.CursorY,
                                         1920, 1080, Promote.Unknown, Promote.Unknown,
                                         who, delegate(string s) { log.Add(s); });
            TestKit.Check(aim.Found, "на настоящем кадре кнопка найдена чтением",
                          aim.Found ? "прочитано прямоугольников: " + aim.Looks : aim.Reason);
            for (int i = 0; i < log.Count; i++) Console.WriteLine("      " + log[i]);
            if (aim.Found)
            {
                TestKit.Eq(aim.ClickY, 335, "точка клика - центр PROMOTE TO LEADER");
                TestKit.Ok(aim.ClickX > 100 && aim.ClickX < 292, "и внутри плашки: x=" + aim.ClickX);
                TestKit.Ok(Promote.SameName(aim.Who, who), "имя в шапке совпало с тем, кому передаём");
            }

            // Same frame, same menu, a different runner: nothing is clicked.
            PromoteAim other = Promote.Aim(GameEyesTests.Menu,
                                           GameEyesTests.CursorX, GameEyesTests.CursorY,
                                           1920, 1080, 12, 95, "NotThisPlayer", null);
            NoPoint(other, "настоящий кадр, но в пати не тот игрок - ни одного клика");
        }
    }

    // Eyes that confirm exactly what the test tells them to confirm.
    internal sealed class FakeEyes : IScreenText
    {
        private readonly string blind;
        private readonly List<string> accepted = new List<string>();
        private readonly List<string> used = new List<string>();

        // The display name the header returns; null means it refuses.
        public string Name = "";

        // When true a rectangle confirms the first time it is read and refuses
        // afterwards - a menu caught half-way through its animation.
        public bool AcceptOnce;

        public FakeEyes(string why) { blind = why == null ? "" : why; }

        public string Blind { get { return blind; } }

        // "this caption is on the button whose caption centre is at centreY"
        public void Accept(string caption, int stripX0, int centreY)
        {
            int x, y, w, h;
            Promote.ButtonRect(stripX0, centreY, 1920, 1080, out x, out y, out w, out h);
            accepted.Add(Key(x, y, w, h, caption));
        }

        private static string Key(int x, int y, int w, int h, string caption)
        {
            return x + ":" + y + ":" + w + ":" + h + ":" + caption;
        }

        public bool Confirm(int x, int y, int w, int h, string expected, out string note)
        {
            string k = Key(x, y, w, h, expected);
            if (!accepted.Contains(k)) { note = "not the expected text"; return false; }
            if (AcceptOnce && used.Contains(k)) { note = "unstable"; return false; }
            used.Add(k);
            note = "подтверждено";
            return true;
        }

        public string ReadLine(int x, int y, int w, int h, out string note)
        {
            note = Name == null ? "low confidence" : "conf 0.990";
            return Name;
        }
    }
}
