using System;
using System.Collections.Generic;
using System.IO;

namespace PoeChatMacro
{
    // Inviting back by reading the party-invite plate and typing /invite.
    internal static class InviteNoticeTests
    {
        public static void RunAll()
        {
            TestKit.Suite("InviteNotice");
            TheRowsAreFound();
            ANameIsAName();
            TheSameNameIsNotInvitedTwice();
            TheAccountIsTakenOffTheLine();
            NoPlateNoName();
            ThePlateGivesTheName();
            AnotherCaptionIsNotAnInvite();
            ANameThatCannotBeTypedIsRefused();
            OnTheRealFrames();
        }

        private static FakeEyes APlate(int y, string name)
        {
            FakeEyes e = new FakeEyes("");
            e.Put("Hansken#7674", 1567, 1701, y);
            e.Put(InviteNotice.Caption, 1716, 1841, y);
            e.Put(name, 1580, 1704, y + 40);
            e.Put("Level 95, Acolyte", 1721, 1902, y + 40);
            return e;
        }

        private static void TheRowsAreFound()
        {
            byte[] b = new byte[200 * 100];
            for (int y = 20; y < 30; y++) for (int x = 10; x < 80; x++) b[y * 200 + x] = 200;
            for (int y = 60; y < 69; y++) for (int x = 10; x < 80; x++) b[y * 200 + x] = 200;
            for (int y = 80; y < 82; y++) for (int x = 10; x < 80; x++) b[y * 200 + x] = 200;   // a rule, not text
            List<int> rows = InviteNotice.TextRows(b, 200, 100);
            TestKit.Eq(rows.Count, 2, "две строки текста найдены, линия-разделитель - нет");
            TestKit.Eq(rows[0] + "," + rows[1], "25,64", "и их центры там, где чернила");
            TestKit.Eq(InviteNotice.TextRows(null, 200, 100).Count, 0, "пустой буфер не роняет");
        }

        private static void ANameIsAName()
        {
            TestKit.Ok(InviteNotice.LooksLikeAName("prikoluhaxd"), "латинский ник - ник");
            TestKit.Ok(InviteNotice.LooksLikeAName("МОНИпопо"), "кириллический - тоже");
            TestKit.Ok(InviteNotice.LooksLikeAName("Dan_Illka"), "с подчёркиванием - тоже");
            TestKit.Ok(!InviteNotice.LooksLikeAName("two words"), "с пробелом - нет: /invite съест только первое слово");
            TestKit.Ok(!InviteNotice.LooksLikeAName("Name#1234"), "аккаунт - не ник персонажа");
            TestKit.Ok(!InviteNotice.LooksLikeAName("ab"), "слишком короткое - нет");
            TestKit.Ok(!InviteNotice.LooksLikeAName("/kick someone"), "команда вместо ника - нет");
            TestKit.Ok(!InviteNotice.LooksLikeAName(null), "пустое - нет");
        }

        private static void TheSameNameIsNotInvitedTwice()
        {
            Dictionary<string, DateTime> seen = new Dictionary<string, DateTime>();
            DateTime now = new DateTime(2026, 12, 22, 22, 0, 0);
            TestKit.Ok(InviteNotice.MayRepeat(seen, "Buyer", now), "первый раз - можно");
            seen["buyer"] = now;
            TestKit.Ok(!InviteNotice.MayRepeat(seen, "BUYER", now.AddSeconds(8)), "через 8 секунд того же - нельзя");
            TestKit.Ok(InviteNotice.MayRepeat(seen, "Other", now.AddSeconds(8)), "другого - можно");
            TestKit.Ok(InviteNotice.MayRepeat(seen, "Buyer", now.AddSeconds(121)), "через две минуты - снова можно");
            TestKit.Ok(InviteNotice.MayRepeat(seen, "Buyer", now.AddSeconds(-5)), "часы ушли назад - не блокируемся");
        }

        private static void TheAccountIsTakenOffTheLine()
        {
            TestKit.Eq(InviteNotice.TakeAccount("Hansken1#7674"), "Hansken1#7674", "аккаунт как есть");
            TestKit.Eq(InviteNotice.TakeAccount("4 Hansken1#7674"), "Hansken1#7674", "мусор от значка слева отброшен");
            TestKit.Eq(InviteNotice.TakeAccount("no hash here"), "", "нет решётки - нет аккаунта");
        }

        private static void NoPlateNoName()
        {
            string acc;
            TestKit.Eq(InviteNotice.Find(new FakeEyes(""), 1920, 1080, out acc, null), null,
                       "плашки нет - звать некого");
            TestKit.Eq(InviteNotice.Find(new FakeEyes("окно игры не впереди"), 1920, 1080, out acc, null), null,
                       "слепые глаза никого не зовут");
            TestKit.Eq(InviteNotice.Find(null, 1920, 1080, out acc, null), null, "и отсутствующие тоже");
        }

        private static void ThePlateGivesTheName()
        {
            string acc;
            TestKit.Eq(InviteNotice.Find(APlate(667, "BuyerOne"), 1920, 1080, out acc, null), "BuyerOne",
                       "с плашки прочитан ник персонажа");
            TestKit.Eq(acc, "Hansken#7674", "и аккаунт - для журнала");
            // notices stack: the same plate higher up is still found
            TestKit.Eq(InviteNotice.Find(APlate(420, "BuyerTwo"), 1920, 1080, out acc, null), "BuyerTwo",
                       "плашка в другом месте по высоте тоже находится");
        }

        private static void AnotherCaptionIsNotAnInvite()
        {
            FakeEyes e = new FakeEyes("");
            e.Put("Hansken#7674", 1567, 1701, 667);
            e.Put("SENT A TRADE REQUEST", 1716, 1841, 667);
            e.Put("BuyerOne", 1580, 1704, 707);
            string acc;
            TestKit.Eq(InviteNotice.Find(e, 1920, 1080, out acc, null), null,
                       "плашка с другой надписью - не приглашение в пати");
        }

        private static void ANameThatCannotBeTypedIsRefused()
        {
            string acc;
            List<string> log = new List<string>();
            TestKit.Eq(InviteNotice.Find(APlate(667, "two words"), 1920, 1080, out acc,
                                         delegate(string t) { log.Add(t); }), null,
                       "ник с пробелом в чат не уходит");
            TestKit.Ok(log.Count >= 2, "и причина записана");
        }

        // The owner's own frame with a real invite on it, and three of his
        // frames with none. Names are never printed.
        private static void OnTheRealFrames()
        {
            if (GameEyesTests.Eyes == null || !GameEyesTests.Eyes.Available)
            { TestKit.Skip("приглашение на кадрах", "нет model.bin"); return; }

            string acc;
            FrameEyes inv = Load("social-panel-friends-tab-and-invite-notice-1919x1079.png");
            if (inv == null) TestKit.Skip("кадр с приглашением", "нет файла");
            else
            {
                List<string> log = new List<string>();
                string name = InviteNotice.Find(inv, 1920, 1080, out acc, delegate(string t) { log.Add(t); });
                for (int i = 0; i < log.Count; i++) Console.WriteLine("      " + log[i]);
                TestKit.Check(name != null, "на кадре с приглашением ник прочитан",
                              name == null ? "не прочитан" : name.Length + " символов");
                TestKit.Eq(name == null ? -1 : name.Length, 18, "и в нём ровно столько символов, сколько в нике на кадре");
                TestKit.Ok(acc.IndexOf('#') > 0, "аккаунт пригласившего тоже прочитан");
            }

            string[] none = { "party-member-context-menu-1920x1080.png", "party-leader-notice-1920x1080.png",
                              "party-join-notices-1920x1080.png", "chat-open-min-height-1920x1080.png" };
            for (int i = 0; i < none.Length; i++)
            {
                FrameEyes f = Load(none[i]);
                if (f == null) { TestKit.Skip("кадр без приглашения: " + none[i], "нет файла"); continue; }
                TestKit.Eq(InviteNotice.Find(f, 1920, 1080, out acc, null), null,
                           "на кадре без приглашения никого не зовём: " + none[i]);
            }
        }

        private static FrameEyes Load(string file)
        {
            int w, h;
            byte[] grey = FrameEyes.LoadGrey(Path.Combine(GameEyesTests.FramesDir(), file), out w, out h);
            return grey == null ? null : new FrameEyes(grey, w, h, GameEyesTests.Eyes);
        }
    }
}
