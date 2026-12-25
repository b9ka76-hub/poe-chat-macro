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
            TheTextIsMatchedWithTolerance();
            AFaintPlateIsStillRead();
            OneBadGlyphIsStillTheInvite();
            ARefusedReadingOfTheCaptionIsStillTheInvite();
            ARefusedNameIsNotTyped();
            ANameThatCannotBeTypedIsRefused();
            OnTheRealFrames();
            OnTheFaintFrame();
            OnTheBrightFrame();
        }

        private static FakeEyes APlate(int y, string name)
        {
            return APlate(y, name, InviteNotice.Caption, false);
        }

        private static FakeEyes APlate(int y, string name, string caption, bool dim)
        {
            FakeEyes e = new FakeEyes("");
            e.Put("Varnhol#7674", 1567, 1701, y);
            if (dim) e.PutDim(caption, 1716, 1841, y);
            else e.Put(caption, 1716, 1841, y);
            e.Put(name, 1580, 1704, y + 40);
            e.Put("Level 95, Acolyte", 1721, 1902, y + 40);
            return e;
        }

        // The rule, stated once: the caption is matched by a bounded edit
        // distance against the best-matching stretch of the line, so whatever
        // the reader puts in FRONT of it costs nothing and a couple of bad
        // glyphs inside it cost one edit each.
        private static void TheTextIsMatchedWithTolerance()
        {
            TestKit.Ok(InviteNotice.SaysInvite("SENT A PARTY INVITE"), "сама надпись");
            TestKit.Ok(InviteNotice.SaysInvite("Testy#1234 SENT A PARTY INVITE"),
                       "с аккаунтом перед ней - тоже: начало строки бесплатно");
            TestKit.Ok(InviteNotice.SaysInvite("sent a party invite"),
                       "регистр не важен: капитель читается по-разному");
            TestKit.Ok(InviteNotice.SaysInvite("SENT A PARTY INVTTE"), "одна битая буква - всё ещё она");
            TestKit.Ok(InviteNotice.SaysInvite("SENT  A PARTY  INVITE"), "лишние пробелы схлопываются");
            TestKit.Ok(InviteNotice.SaysInvite("SENT A PARTY INVIT"), "съеденная буква - тоже");

            TestKit.Ok(!InviteNotice.SaysInvite("SENT A TRADE REQUEST"),
                       "другая плашка - не приглашение");
            TestKit.Ok(!InviteNotice.SaysInvite("HAS JOINED YOUR PARTY"), "и ещё одна - тоже нет");
            TestKit.Ok(!InviteNotice.SaysInvite(""), "пустая строка - нет");
            TestKit.Ok(!InviteNotice.SaysInvite(null), "ничего - нет");
            TestKit.Check(InviteNotice.Edits(InviteNotice.Caption,
                              InviteNotice.Normalise("SENT A TRADE REQUEST")) > InviteNotice.MaxEdits + 4,
                          "до ближайшей чужой плашки запас больше, чем мы тратим",
                          "правок " + InviteNotice.Edits(InviteNotice.Caption,
                              InviteNotice.Normalise("SENT A TRADE REQUEST")));
        }

        // The blocker the first rewrite did not clear. On another player's
        // real frame the reader READ his caption - one missing space - and
        // then refused the whole reading as "low confidence", so the plate was
        // never found however generous the matching was. The caption is now
        // read even when the reader is unsure of it, because the phrase is
        // known in advance and the bounded edit distance IS the test.
        private static void ARefusedReadingOfTheCaptionIsStillTheInvite()
        {
            FakeEyes e = new FakeEyes("");
            e.Put("Varnhol#7674", 1567, 1701, 667);
            e.PutUnsure("SENT A PARTYINVITE", 1716, 1841, 667, true);
            e.Put("Testy_Buyer", 1580, 1704, 707);
            e.Put("Level 95, Acolyte", 1721, 1902, 707);

            string acc;
            TestKit.Eq(InviteNotice.Find(e, 1920, 1080, out acc, null), "Testy_Buyer",
                       "отказ читателя на надписи - плашка всё равно найдена");
            TestKit.Eq(acc, "Varnhol#7674", "и аккаунт с той же строки");
        }

        // And the other half of the same rule: the NAME keeps the strict path.
        // It is typed into chat as read, with nothing to compare it against,
        // so an unsure reading is a refusal and the journal says so.
        private static void ARefusedNameIsNotTyped()
        {
            FakeEyes e = new FakeEyes("");
            e.Put("Varnhol#7674", 1567, 1701, 667);
            e.PutUnsure("SENT A PARTY INVITE", 1716, 1841, 667, false);
            e.PutUnsure("Testy_Buyer", 1580, 1704, 707, false);

            string acc;
            List<string> log = new List<string>();
            TestKit.Eq(InviteNotice.Find(e, 1920, 1080, out acc, delegate(string t) { log.Add(t); }),
                       null, "ник прочитан неуверенно - /invite не уходит");
            bool said = false;
            for (int i = 0; i < log.Count; i++)
                if (log[i].IndexOf("ник не читается", StringComparison.Ordinal) >= 0) said = true;
            TestKit.Ok(said, "и в журнале написано, что приглашение нашлось, а ник - нет");
        }

        // The bug this whole file was rewritten for: on another player's
        // screen the SAME plate is drawn so faintly that the absolute ink
        // threshold cuts the caption into pieces, and the old code never
        // offered it to the reader at all - his journal has no invite line in
        // the whole life of 1.19.0. The text decides now, so it is read.
        private static void AFaintPlateIsStillRead()
        {
            string acc;
            TestKit.Eq(InviteNotice.Find(APlate(667, "Testy_Buyer", InviteNotice.Caption, true),
                                         1920, 1080, out acc, null), "Testy_Buyer",
                       "тусклая плашка - тот же ник: решает текст, а не яркость");
            TestKit.Eq(acc, "Varnhol#7674", "и аккаунт с неё читается");
        }

        private static void OneBadGlyphIsStillTheInvite()
        {
            string acc;
            TestKit.Eq(InviteNotice.Find(APlate(667, "Testy_Buyer", "SENT A PARTY INVTTE", false),
                                         1920, 1080, out acc, null), "Testy_Buyer",
                       "одна битая буква в надписи - плашка всё равно наша");
            TestKit.Eq(InviteNotice.Find(APlate(667, "Testy_Buyer", "SENT A PARTY INVTTE", true),
                                         1920, 1080, out acc, null), "Testy_Buyer",
                       "и тусклая с битой буквой - тоже");
        }

        private static void TheRowsAreFound()
        {
            byte[] b = new byte[200 * 100];
            for (int y = 20; y < 30; y++) for (int x = 10; x < 80; x++) b[y * 200 + x] = 200;
            for (int y = 60; y < 69; y++) for (int x = 10; x < 80; x++) b[y * 200 + x] = 200;
            for (int y = 90; y < 92; y++) for (int x = 10; x < 80; x++) b[y * 200 + x] = 200;   // a rule, not text

            // The candidates come back LOWEST first and the lonely 2 px rule
            // is left out: it cannot be a line and reading it costs a whole
            // ReadLine. 25 is the first row of text, 64 the second.
            List<int> rows = InviteNotice.CandidateRows(b, 200, 100, 25);
            TestKit.Eq(rows.Count, 2, "две строки текста найдены, одинокая линия-разделитель - нет");
            TestKit.Eq(rows[0] + "," + rows[1], "64,24", "и их центры там, где чернила, нижняя первой");
            TestKit.Ok(InviteNotice.CandidateRows(null, 200, 100, 25).Count > 0,
                       "пустой буфер не роняет: полосу кроют фиксированные срезы");

            // A run two pixels under the next line is part of that line - the
            // dot of an i - and is absorbed instead of dropped.
            byte[] c = new byte[200 * 100];
            for (int y = 18; y < 20; y++) for (int x = 10; x < 80; x++) c[y * 200 + x] = 200;
            for (int y = 22; y < 32; y++) for (int x = 10; x < 80; x++) c[y * 200 + x] = 200;
            List<int[]> abs = InviteNotice.Absorbed(InviteNotice.InkRuns(c, 200, 100), 25);
            TestKit.Eq(abs.Count, 1, "короткий огрызок вплотную - часть соседней строки");
            TestKit.Eq(abs[0][0] + ".." + abs[0][1], "18..31", "и строка считается целиком");

            // The run the OWNER's frame has: 22 rows, which the old 6..20
            // filter threw away. It is one strip now. And a block far taller
            // than a row is sliced, not discarded.
            byte[] d = new byte[200 * 400];
            for (int y = 40; y < 62; y++) for (int x = 10; x < 80; x++) d[y * 200 + x] = 200;
            for (int y = 200; y < 322; y++) for (int x = 10; x < 80; x++) d[y * 200 + x] = 200;
            List<int> sliced = InviteNotice.CandidateRows(d, 200, 400, 25);
            TestKit.Ok(sliced.Contains(50), "строка высотой 22 строки предлагается как есть");
            int inBlock = 0;
            for (int i = 0; i < sliced.Count; i++) if (sliced[i] >= 200 && sliced[i] <= 334) inBlock++;
            TestKit.Ok(inBlock >= 8, "а слипшийся блок в 122 строки нарезан: срезов " + inBlock);
            TestKit.Ok(sliced[0] > sliced[sliced.Count - 1], "и весь список идёт снизу вверх");
        }

        private static void ANameIsAName()
        {
            TestKit.Ok(InviteNotice.LooksLikeAName("grimbletoss"), "латинский ник - ник");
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
            TestKit.Eq(InviteNotice.TakeAccount("Varnhol1#7674"), "Varnhol1#7674", "аккаунт как есть");
            TestKit.Eq(InviteNotice.TakeAccount("4 Varnhol1#7674"), "Varnhol1#7674", "мусор от значка слева отброшен");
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
            TestKit.Eq(acc, "Varnhol#7674", "и аккаунт - для журнала");
            // notices stack: the same plate higher up is still found
            TestKit.Eq(InviteNotice.Find(APlate(420, "BuyerTwo"), 1920, 1080, out acc, null), "BuyerTwo",
                       "плашка в другом месте по высоте тоже находится");
        }

        private static void AnotherCaptionIsNotAnInvite()
        {
            FakeEyes e = new FakeEyes("");
            e.Put("Varnhol#7674", 1567, 1701, 667);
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

        // The other player's own frame of the plate that was never found.
        // It lives outside the repository with every other evidence frame
        // because it carries real players' names: nothing read off it is
        // printed, and the test asserts the LENGTH of the name, never the
        // name. It skips honestly when the frames are not on this machine.
        private static void OnTheFaintFrame()
        {
            if (GameEyesTests.Eyes == null || !GameEyesTests.Eyes.Available)
            { TestKit.Skip("тусклый кадр", "нет model.bin"); return; }

            FrameEyes f = Load("invite-faint-1080.png");
            if (f == null) { TestKit.Skip("тусклый кадр", "нет файла"); return; }

            string acc;
            List<string> log = new List<string>();
            string name = InviteNotice.Find(f, 1920, 1080, out acc, delegate(string t) { log.Add(t); });
            TestKit.Check(name != null, "на тусклом кадре другого игрока приглашение найдено и ник прочитан",
                          name == null ? "не прочитан" : name.Length + " символов");
            TestKit.Ok(name != null && name.Length >= InviteNotice.MinNameLen
                                    && name.Length <= InviteNotice.MaxNameLen,
                       "и его длина - правдоподобная для ника");
            TestKit.Ok(name == null || InviteNotice.LooksLikeAName(name),
                       "и его можно отправить в чат как есть");
        }

        // The owner's OWN frame of the same plate, through the same code path
        // as the faint one. His glyphs are thicker, so at Promote.Ink the
        // caption's row merges with its neighbours and comes out 22 rows tall
        // where the other player's is 20: the old 6..20 height filter decided
        // on two pixels that his plate did not exist. Same rules as every
        // other real-frame test: outside the repository, no name printed, the
        // LENGTH asserted, a clean skip without the file.
        private static void OnTheBrightFrame()
        {
            if (GameEyesTests.Eyes == null || !GameEyesTests.Eyes.Available)
            { TestKit.Skip("яркий кадр", "нет model.bin"); return; }

            FrameEyes f = Load("invite-bright-1080.png");
            if (f == null) { TestKit.Skip("яркий кадр", "нет файла"); return; }

            string acc;
            string name = InviteNotice.Find(f, 1920, 1080, out acc, null);
            TestKit.Check(name != null, "на его собственном кадре приглашение найдено и ник прочитан",
                          name == null ? "не прочитан" : name.Length + " символов");
            TestKit.Ok(name != null && name.Length >= InviteNotice.MinNameLen
                                    && name.Length <= InviteNotice.MaxNameLen,
                       "и его длина - правдоподобная для ника");
            TestKit.Ok(name == null || InviteNotice.LooksLikeAName(name),
                       "и его можно отправить в чат как есть");
        }

        private static FrameEyes Load(string file)
        {
            int w, h;
            byte[] grey = FrameEyes.LoadGrey(Path.Combine(GameEyesTests.FramesDir(), file), out w, out h);
            return grey == null ? null : new FrameEyes(grey, w, h, GameEyesTests.Eyes);
        }
    }
}
