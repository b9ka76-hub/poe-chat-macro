// TradeSightTests.cs - every screen test of the trade window, measured on the
// owner's own frames, with both classes wherever the frames hold both.
//
// The shape is PartyRowsTests': a truth table labelled by eye
// (tests\data\trade-sight-truth.tsv) is what sets the constants, this file
// measures every row of it, demands a split with no error, and then pins each
// threshold from BOTH sides - the weakest positive above it and the strongest
// negative below it, per feature, with the image that holds each side. Move a
// constant in either direction and a named check says which image and which
// feature it broke.
//
// No player name, account or tooltip text is printed here, and none may be:
// the frames carry other people's names. Only whether a reading happened,
// how long it was, and whether two readings agree.
using System;
using System.Collections.Generic;
using System.IO;

namespace PoeChatMacro
{
    internal static class TradeSightTests
    {
        public static void RunAll()
        {
            TestKit.Suite("TradeSight");

            TheGeometryIsTheMeasuredOne();
            InkRunsAgreesWithPromote();
            ARefusalIsNeverAnOpenWindow();
            TheSavedImagesSplitPerfectly();
            TheCellsOfTheirHalfSplitPerfectly();
            TheOpenFramesReadAsTheirTruth();
            TheRequestPlateReadsBothNames();
            TheThresholdsArePinnedFromBothSides();
        }

        private static string DataDir()
        {
            string here = AppDomain.CurrentDomain.BaseDirectory;
            string[] tries = new string[]
            {
                Path.Combine(Directory.GetCurrentDirectory(), "tests\\data"),
                Path.Combine(here, "tests\\data"),
                Path.Combine(here, "..\\tests\\data")
            };
            for (int i = 0; i < tries.Length; i++)
                if (Directory.Exists(tries[i])) return tries[i];
            return tries[0];
        }

        // 1 -------------------------------------------------------------------
        // The grid, as measured off the frames. The owner eyeballed it and said
        // so; these are the lines the pixels actually sit on, and the one grab
        // has to contain every rectangle the reading looks at.
        private static void TheGeometryIsTheMeasuredOne()
        {
            TestKit.Eq(TradeSight.ColX(0), 311, "их решётка начинается на x 311");
            TestKit.Eq(TradeSight.ColX(12), 941, "и кончается на x 941 - двенадцать столбцов, не одиннадцать");
            TestKit.Eq(TradeSight.ColX(1), 364, "первая внутренняя линия на 364 (измерено 363.5)");
            TestKit.Eq(TradeSight.ColX(11), 889, "последняя на 889 (измерено 888.5)");
            TestKit.Eq(TradeSight.RowY(TradeSight.TheirY0, 5), 466, "их половина кончается на y 466");
            TestKit.Eq(TradeSight.RowY(TradeSight.OurY0, 0), 534, "наша начинается на y 534");
            TestKit.Eq(TradeSight.RowY(TradeSight.OurY0, 5), 797, "и кончается на y 797");

            // Every rectangle the reading cuts must lie inside the one grab,
            // or it reads zeros and answers "shut" on an open window.
            int x0 = TradeSight.WinX0, y0 = TradeSight.WinY0;
            int x1 = x0 + TradeSight.WinW - 1, y1 = y0 + TradeSight.WinH - 1;
            Inside(x0, y0, x1, y1, TradeSight.TabX, TradeSight.TabY,
                   TradeSight.TabX + TradeSight.TabW, TradeSight.TabY + TradeSight.TabH, "вкладка с именем");
            Inside(x0, y0, x1, y1, TradeSight.ColX(0), TradeSight.RowY(TradeSight.TheirY0, 0),
                   TradeSight.ColX(12), TradeSight.RowY(TradeSight.TheirY0, 5), "их решётка");
            Inside(x0, y0, x1, y1, TradeSight.ColX(0), TradeSight.RowY(TradeSight.OurY0, 0),
                   TradeSight.ColX(12), TradeSight.RowY(TradeSight.OurY0, 5) + TradeSight.LineSlack + 1, "наша решётка");
            Inside(x0, y0, x1, y1, TradeSight.PlaceX, TradeSight.PlaceY,
                   TradeSight.PlaceX + TradeSight.PlaceW, TradeSight.PlaceY + TradeSight.PlaceH, "подсказка нашей половины");
            Inside(x0, y0, x1, y1, TradeSight.AcceptX0, TradeSight.BtnY,
                   TradeSight.CancelX1, TradeSight.BtnY + TradeSight.BtnH, "кнопки");

            // The three bands of the button row may not touch each other: the
            // red hint between them is 269 px wide and would be taken for a
            // button if either band reached it.
            TestKit.Ok(TradeSight.AcceptX1 <= TradeSight.HintX0,
                       "полоса ACCEPT не достаёт до красной подсказки");
            TestKit.Ok(TradeSight.HintX1 <= TradeSight.CancelX0,
                       "и полоса CANCEL тоже");

            // The plate is a second grab, and the BUTTON row of the last
            // caption the scan tries has to be inside it - otherwise the scan
            // quietly reads zeros over its last hundred rows and no plate that
            // sits there is ever found.
            int lastBtn = TradeSight.PlateScanY1 + TradeSight.PlateBtnDy
                        + TradeSight.PlateLineH / 2 + TradeSight.PlateCentreReach;
            TestKit.Check(lastBtn <= TradeSight.PlateGrabY0 + TradeSight.PlateGrabH,
                "полоса оповещений покрывает кнопки самой нижней плашки, какую ищем",
                lastBtn + " <= " + (TradeSight.PlateGrabY0 + TradeSight.PlateGrabH));
            TestKit.Ok(TradeSight.PlateCapX1 <= TradeSight.PlateGrabX0 + TradeSight.PlateGrabW,
                "и подпись плашки тоже внутри этого кадра");
        }

        private static void Inside(int ox0, int oy0, int ox1, int oy1,
                                   int x0, int y0, int x1, int y1, string what)
        {
            TestKit.Check(x0 >= ox0 && y0 >= oy0 && x1 <= ox1 && y1 <= oy1,
                what + " целиком внутри одного кадра",
                x0 + "," + y0 + ".." + x1 + "," + y1 + " в " + ox0 + "," + oy0 + ".." + ox1 + "," + oy1);
        }

        // 2 -------------------------------------------------------------------
        // InkRuns is a second copy of a question Promote already answers, so it
        // is held to Promote's answer where the two overlap: same ink, same
        // gap, same band - same longest run. A drift between them would mean
        // two different ideas of what a letter is in one program.
        private static void InkRunsAgreesWithPromote()
        {
            // A synthetic band: two words 20 px apart (more than a letter gap)
            // and letters 3 px apart inside each.
            int w = 200, h = 23;
            byte[] band = new byte[w * h];
            Paint(band, w, h, 20, 60);
            Paint(band, w, h, 63, 70);      // 3 px gap - one word
            Paint(band, w, h, 100, 140);    // 30 px gap - a second word

            // Every index below is guarded. A check that FAILS has to leave
            // the next one able to run: the first version of this test indexed
            // mine[0] straight after asserting the count, and the moment the
            // count was wrong the whole invite suite died with an
            // ArgumentOutOfRangeException - 2900 checks that never ran, and a
            // run that looks like a crash instead of like a red test.
            List<int[]> mine = TradeSight.InkRuns(band, w, h, TradeSight.LetterGap, 0);
            TestKit.Eq(mine.Count, 2, "InkRuns: два слова, а не одно и не четыре");
            if (mine.Count >= 1)
            {
                TestKit.Eq(mine[0][0], 20, "первое начинается там, где нарисовано");
                TestKit.Eq(mine[0][1], 70, "и кончается за вторым куском - разрыв 3 меньше зазора букв");
            }
            if (mine.Count >= 2)
                TestKit.Eq(mine[1][0], 100, "второе отделилось: разрыв 30 больше зазора");

            List<int[]> his = Promote.TextRuns(band, w, h, 0);
            TestKit.Ok(his.Count > 0, "Promote.TextRuns видит ту же полосу");
            int[] longest = TradeSight.LongestRun(band, w, h, TradeSight.LetterGap, 0);
            if (his.Count > 0)
                TestKit.Check(longest != null && longest[0] == his[0][0] && longest[1] == his[0][1],
                    "и самый длинный прогон у обоих один и тот же",
                    longest == null ? "null" : longest[0] + ".." + longest[1]
                        + " против " + his[0][0] + ".." + his[0][1]);

            // A tighter gap splits what the letter gap joined: this is the one
            // thing InkRuns is for, and it is what cuts the sender's icon off
            // the account text on the request plate (measured gap there: 9).
            List<int[]> tight = TradeSight.InkRuns(band, w, h, 2, 0);
            TestKit.Eq(tight.Count, 3, "с зазором 2 то же самое распадается на три");
        }

        private static void Paint(byte[] band, int w, int h, int x0, int x1)
        {
            for (int y = h / 2 - 3; y <= h / 2 + 3; y++)
                for (int x = x0; x <= x1; x++) band[y * w + x] = 200;
        }

        // 3 -------------------------------------------------------------------
        // Every way the eyes can fail answers CannotSee and says why - never
        // Open, never an empty our-half, never a button to click. This needs no
        // frames and no model, so it runs everywhere.
        private static void ARefusalIsNeverAnOpenWindow()
        {
            Refuses(TradeSight.Read(null, 1920, 1080), "глаз вообще нет");
            Refuses(TradeSight.Read(new BlindEyes("окно игры не впереди"), 1920, 1080),
                    "игра не впереди");
            Refuses(TradeSight.Read(new BlindEyes(""), 1920, 1080), "кадр не снялся");
            Refuses(TradeSight.Read(new BlackEyes(), 1920, 1080), "кадр чёрный");
            Refuses(TradeSight.Read(new BlindEyes(""), 2560, 1440), "экран не 1920x1080");

            TradeRequest q = TradeSight.ReadRequest(new BlindEyes("окно игры не впереди"), 1920, 1080);
            TestKit.Ok(!q.Found, "плашка: отказ - не находка");
            TestKit.Ok(q.Account == null && q.Character == null, "и ни аккаунта, ни персонажа");
            TestKit.Ok(q.Why.Length > 0, "и причина названа: " + q.Why);
        }

        private static void Refuses(TradeView v, string what)
        {
            TestKit.Eq(v.Seen, TradeSeen.CannotSee, what + " -> CannotSee");
            TestKit.Ok(v.Why != null && v.Why.Length > 0, what + " - причина названа: " + v.Why);
            TestKit.Ok(!v.OurSideEmpty, what + " - наша половина НЕ объявлена пустой");
            TestKit.Ok(v.TheirFilled != null && v.TheirFilled.Length == 0, what + " - занятых ячеек нет");
            TestKit.Ok(v.Accept == null && v.Cancel == null, what + " - кликать некуда");
            TestKit.Ok(v.PartnerName == null, what + " - и имя не придумано");
        }

        private sealed class BlindEyes : IScreenText
        {
            private readonly string blind;
            public BlindEyes(string why) { blind = why; }
            public string Blind { get { return blind; } }
            public byte[] Grab(int x, int y, int w, int h, out int gw, out int gh, out string note)
            { gw = 0; gh = 0; note = "кадр не снялся"; return null; }
            public bool Confirm(int x, int y, int w, int h, string e, out string note)
            { note = ""; return false; }
            public string ReadLine(int x, int y, int w, int h, out string note)
            { note = ""; return null; }

            public string ReadLineEvenIfUnsure(int x, int y, int w, int h, out string note)
            { note = ""; return null; }
        }

        private sealed class BlackEyes : IScreenText
        {
            public string Blind { get { return ""; } }
            public byte[] Grab(int x, int y, int w, int h, out int gw, out int gh, out string note)
            { gw = w; gh = h; note = ""; return new byte[w * h]; }
            public bool Confirm(int x, int y, int w, int h, string e, out string note)
            { note = ""; return false; }
            public string ReadLine(int x, int y, int w, int h, out string note)
            { note = ""; return null; }

            public string ReadLineEvenIfUnsure(int x, int y, int w, int h, out string note)
            { note = ""; return null; }
        }

        // ---- the truth table --------------------------------------------------

        private sealed class Split
        {
            public string What;
            public int Floor;
            public bool Loose;          // this feature is NOT expected to split
            public int LowPos = int.MaxValue, HighNeg = int.MinValue;
            public string LowPosAt = "", HighNegAt = "";
            public int Pos, Neg, Rejected, Wrong;

            public Split(string what, int floor) { What = what; Floor = floor; }

            public void Add(bool positive, int v, string where)
            {
                if (positive)
                {
                    Pos++;
                    if (v < LowPos) { LowPos = v; LowPosAt = where; }
                    if (v < Floor) { Wrong++; Say(where, v, "положительный провалился"); }
                }
                else
                {
                    Neg++;
                    if (v > HighNeg) { HighNeg = v; HighNegAt = where; }
                    if (v < Floor) Rejected++;
                    else if (!Loose) { Wrong++; Say(where, v, "отрицательный прошёл"); }
                }
            }

            private void Say(string where, int v, string how)
            {
                Console.WriteLine("      ОШИБКА " + What + " " + where + ": " + how
                                  + " (" + v + " против порога " + Floor + ")");
            }

            public void Report(int keepAbove, int keepBelow)
            {
                if (Pos == 0 || Neg == 0)
                {
                    TestKit.Skip(What, "в таблице нет обеих сторон (+" + Pos + " / -" + Neg + ")");
                    return;
                }
                int above = LowPos - Floor, below = Floor - HighNeg;
                Console.WriteLine("      " + What + ": порог " + Floor
                    + "; слабейший положительный " + LowPos + " (+" + above + ", " + LowPosAt + ")"
                    + "; сильнейший отрицательный " + HighNeg
                    + " (" + (below >= 0 ? "-" + below : "+" + (-below)) + ", " + HighNegAt + ")"
                    + "; отвергает " + Rejected + " из " + Neg);
                TestKit.Eq(Wrong, 0, What + ": разделено без единой ошибки (" + Pos + "/" + Neg + ")");
                TestKit.Ok(above >= keepAbove, What + ": запас сверху " + above + " >= " + keepAbove
                    + " (" + LowPosAt + ")");
                if (keepBelow > 0)
                    TestKit.Ok(below >= keepBelow, What + ": запас снизу " + below + " >= " + keepBelow
                        + " (" + HighNegAt + ")");
                else
                    Console.WriteLine("      " + What
                        + ": снизу эта таблица порог НЕ держит - он стоит на другом свидетеле");
            }
        }

        private static List<string[]> Truth(string what)
        {
            List<string[]> rows = new List<string[]>();
            string table = Path.Combine(DataDir(), "trade-sight-truth.tsv");
            if (!File.Exists(table)) return rows;
            foreach (string raw in File.ReadAllLines(table))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                string[] f = line.Split('\t');
                if (f.Length < 4 || f[0] == "image") continue;
                if (f[1].Trim() == what) rows.Add(new string[] { f[0].Trim(), f[2].Trim(), f[3].Trim() });
            }
            return rows;
        }

        private static byte[] Window(string file, out int gw, out int gh)
        {
            gw = 0; gh = 0;
            int w, h;
            byte[] grey = FrameEyes.LoadGrey(Path.Combine(GameEyesTests.FramesDir(), file), out w, out h);
            if (grey == null) return null;
            if (w != 1920 || h != 1080) return null;
            gw = TradeSight.WinW; gh = TradeSight.WinH;
            return TradeSight.Cut(grey, w, h, TradeSight.WinX0, TradeSight.WinY0,
                                  TradeSight.WinW, TradeSight.WinH);
        }

        // 4 -------------------------------------------------------------------
        // The window, the placeholder, the two buttons, the name tab and the
        // request plate, each over every labelled image of the table.
        private static void TheSavedImagesSplitPerfectly()
        {
            string dir = GameEyesTests.FramesDir();
            if (dir.Length == 0) { TestKit.Skip("таблица правды трейда", "POE_FRAMES не задан"); return; }
            List<string[]> windows = Truth("window");
            if (windows.Count == 0) { TestKit.Skip("таблица правды трейда", "нет таблицы или строк window"); return; }

            Split cols = new Split("окно: столбцы", TradeSight.ColsMin);
            Split rows = new Split("окно: строки", TradeSight.RowsMin);
            Split place = new Split("наша половина: длина прогона", TradeSight.PlaceMinRun);
            int missing = 0, placeAnchorHeld = 0, placeNegatives = 0;
            int acceptFound = 0, cancelFound = 0, acceptWrong = 0, cancelWrong = 0;
            int tabRead = 0, tabWrong = 0;

            Dictionary<string, string> placeLabel = Labels("placeholder");
            Dictionary<string, string> btnLabel = Labels("buttons");
            Dictionary<string, string> tabLabel = Labels("nametab");
            Dictionary<string, string> hintLabel = Labels("hint");
            int hintRight = 0, hintWrong = 0;

            for (int i = 0; i < windows.Count; i++)
            {
                string file = windows[i][0];
                string label = windows[i][2];
                bool open = label == "open";

                int gw, gh;
                byte[] win = Window(file, out gw, out gh);
                if (win == null) { missing++; continue; }

                int c, r;
                TradeSight.Signature(win, gw, gh, out c, out r);
                cols.Add(open, c, file);
                rows.Add(open, r, file);

                // the placeholder, measured on every image: the longest run in
                // its band, and separately whether the x-anchor held
                int[] run;
                bool found = TradeSight.Placeholder(win, gw, gh, out run);
                int len = run == null ? 0 : run[1] - run[0] + 1;
                string want;
                if (placeLabel.TryGetValue(file, out want))
                {
                    bool present = want == "present";
                    place.Add(present, len, file);
                    TestKit.Check(found == present, "подсказка нашей половины: " + file + " = " + want,
                                  found ? "найдена " + (run == null ? "?" : run[0] + ".." + run[1])
                                        : "не найдена, лучший прогон " + len);
                    if (!present)
                    {
                        placeNegatives++;
                        if (run == null || run[0] < TradeSight.PlaceStartMin || run[0] > TradeSight.PlaceStartMax)
                            placeAnchorHeld++;
                    }
                }

                TradeCell a = TradeSight.Button(win, gw, gh, TradeSight.AcceptX0, TradeSight.AcceptX1);
                TradeCell k = TradeSight.Button(win, gw, gh, TradeSight.CancelX0, TradeSight.CancelX1);
                string bl;
                if (btnLabel.TryGetValue(file, out bl))
                {
                    bool present = bl == "present";
                    if ((a != null) == present) acceptFound++; else acceptWrong++;
                    if ((k != null) == present) cancelFound++; else cancelWrong++;
                    if (!present && (a != null || k != null))
                        Console.WriteLine("      ОШИБКА кнопки " + file + ": найдены там, где окна нет");
                }

                string hl;
                if (hintLabel.TryGetValue(file, out hl))
                {
                    int hi = TradeSight.HintInk(win, gw, gh);
                    bool locked = hi >= TradeSight.HintInkMin;
                    if (locked == (hl == "present")) hintRight++;
                    else
                    {
                        hintWrong++;
                        Console.WriteLine("      ОШИБКА красная строка " + file
                            + " (" + hl + "): чернил " + hi);
                    }
                }

                int nx, ny, nw, nh;
                bool tab = TradeSight.NameRect(win, gw, gh, out nx, out ny, out nw, out nh);
                string tl;
                if (tabLabel.TryGetValue(file, out tl))
                {
                    bool readable = tl == "readable";
                    if (tab == readable) tabRead++;
                    else
                    {
                        tabWrong++;
                        Console.WriteLine("      ОШИБКА вкладка " + file + " (" + tl + "): "
                            + (tab ? "нашлась рамка имени" : "рамка имени потеряна"));
                    }
                }
            }

            if (cols.Pos + cols.Neg == 0)
            {
                TestKit.Skip("таблица правды трейда", "ни одного кадра из таблицы нет на диске");
                return;
            }
            if (missing > 0) TestKit.Skip("часть таблицы правды трейда", missing + " изображений нет в POE_FRAMES");

            cols.Report(3000, 1000);
            rows.Report(8000, 3000);

            // The placeholder is the one test whose NEGATIVE class the frames
            // cannot hold: none of them shows our half with anything in it. So
            // the length is pinned from above only, and what rejects all eight
            // closed screens is the x-anchor, reported here as its own number.
            place.Report(20, 0);
            TestKit.Eq(placeAnchorHeld, placeNegatives,
                "подсказка: якорь по x отверг все " + placeNegatives + " кадра без неё");

            TestKit.Eq(acceptWrong, 0, "ACCEPT найден ровно там, где он есть (" + acceptFound + " кадров)");
            TestKit.Eq(cancelWrong, 0, "CANCEL найден ровно там, где он есть (" + cancelFound + " кадров)");
            TestKit.Eq(tabWrong, 0, "вкладка с именем: " + tabRead + " кадров как в таблице");
            TestKit.Eq(hintWrong, 0, "красная строка \"наведите на предметы\": "
                + hintRight + " кадров как в таблице");

            ThePlateIsOnOneImageOnly();
        }

        private static Dictionary<string, string> Labels(string what)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            List<string[]> rows = Truth(what);
            for (int i = 0; i < rows.Count; i++) d[rows[i][0]] = rows[i][2];
            return d;
        }

        // The plate's geometric gate, over every image: the caption-sized run
        // and the two buttons 117 px below it, 190..220 apart. Without the
        // separation bound a party-join notice passes at y 436 (separation
        // 162), which is why the bound is there and why this says so.
        private static void ThePlateIsOnOneImageOnly()
        {
            List<string[]> rows = Truth("plate");
            if (rows.Count == 0) { TestKit.Skip("плашка трейда", "нет строк plate в таблице"); return; }

            int wrong = 0, seen = 0, hitsOnThePlate = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                string file = rows[i][0];
                bool present = rows[i][2] == "present";
                int w, h;
                byte[] grey = FrameEyes.LoadGrey(Path.Combine(GameEyesTests.FramesDir(), file), out w, out h);
                if (grey == null || w != 1920) continue;
                seen++;

                byte[] band = TradeSight.Cut(grey, w, h, TradeSight.PlateGrabX0, TradeSight.PlateGrabY0,
                                             TradeSight.PlateGrabW, TradeSight.PlateGrabH);
                List<int> hits = TradeSight.PlateRows(band, TradeSight.PlateGrabW, TradeSight.PlateGrabH);
                if (present) hitsOnThePlate = hits.Count;
                if ((hits.Count > 0) != present)
                {
                    wrong++;
                    Console.WriteLine("      ОШИБКА плашка " + file + " (" + rows[i][2] + "): "
                        + hits.Count + " совпадений геометрии");
                }
            }
            if (seen == 0) { TestKit.Skip("плашка трейда", "кадров нет"); return; }
            TestKit.Eq(wrong, 0, "геометрия плашки: " + seen + " кадров разделены без ошибки");
            TestKit.Eq(hitsOnThePlate, 1, "и на кадре с плашкой она ровно одна");
        }

        // 5 -------------------------------------------------------------------
        // Every cell of both halves of both open frames: 120 cells, 2 of them
        // occupied, and among the 118 empty ones the two hard negatives the
        // frames happen to hold - the placeholder line crossing six cells of
        // our row 2, and the item tooltip bleeding into their row 0 cell 1.
        private static void TheCellsOfTheirHalfSplitPerfectly()
        {
            string dir = GameEyesTests.FramesDir();
            if (dir.Length == 0) { TestKit.Skip("ячейки трейда", "POE_FRAMES не задан"); return; }
            List<string[]> rows = Truth("cells");
            if (rows.Count == 0) { TestKit.Skip("ячейки трейда", "нет строк cells в таблице"); return; }

            Split core = new Split("ячейка: ядро", TradeSight.CellCoreMin);
            Split ink = new Split("ячейка: чернила", TradeSight.CellInkMin);
            ink.Loose = true;   // measured: text over the grid gives 175, so this
                                // feature does not separate and is not asked to
            int wrong = 0, counted = 0, textCells = 0;

            for (int i = 0; i < rows.Count; i++)
            {
                string file = rows[i][0];
                string where = rows[i][1];
                string mask = rows[i][2];
                if (mask.Length != TradeSight.Cols)
                {
                    TestKit.Check(false, "маска строки " + where + " в " + file,
                                  "длина " + mask.Length + ", а столбцов " + TradeSight.Cols);
                    continue;
                }

                int halfY0 = where.StartsWith("their") ? TradeSight.TheirY0 : TradeSight.OurY0;
                int row;
                if (where.Length < 2 || !int.TryParse(where.Substring(where.Length - 1), out row)
                    || row < 0 || row >= TradeSight.Rows)
                {
                    TestKit.Check(false, "строка таблицы ячеек " + where + " в " + file,
                                  "ожидалось their0..their4 или our0..our4");
                    continue;
                }

                int gw, gh;
                byte[] win = Window(file, out gw, out gh);
                if (win == null) continue;

                for (int c = 0; c < TradeSight.Cols; c++)
                {
                    TradeCell cell = TradeSight.CellAt(halfY0, row, c);
                    int co, nk;
                    TradeSight.CellInk(win, gw, gh, cell, out co, out nk);
                    bool full = mask[c] == '#';
                    string at = file + " " + where + ":" + c;
                    core.Add(full, co, at);
                    ink.Add(full, nk, at);
                    counted++;
                    if (!full && nk > 0) textCells++;

                    bool got = TradeSight.CellFilled(win, gw, gh, cell);
                    if (got != full)
                    {
                        wrong++;
                        Console.WriteLine("      ОШИБКА ячейка " + at + ": "
                            + (got ? "посчитана занятой" : "занятая потеряна")
                            + " ядро=" + co + " чернила=" + nk);
                    }
                }
            }

            if (counted == 0) { TestKit.Skip("ячейки трейда", "кадров нет"); return; }
            TestKit.Eq(wrong, 0, "ячейки разделены без единой ошибки (" + counted + " ячеек)");
            TestKit.Ok(counted >= 100, "и это не три ячейки: проверено " + counted);
            TestKit.Ok(textCells >= 6, "среди пустых есть трудные - текст поверх решётки: " + textCells);

            // The core separates; the ink count does not, and that is the
            // point of asking per feature. 0 below means "this table does not
            // hold this threshold up from below".
            core.Report(10, 5);
            ink.Report(200, 0);
        }

        // 6 -------------------------------------------------------------------
        // The whole reading, through the real reader, on the two open frames
        // and on one closed one - what Read() answers, not what a helper does.
        private static void TheOpenFramesReadAsTheirTruth()
        {
            GameEyes model = GameEyesTests.Eyes != null && GameEyesTests.Eyes.Available
                ? GameEyesTests.Eyes : GameEyes.Load(GameEyesTests.ModelPath());
            if (model == null || !model.Available) { TestKit.Skip("кадры трейда", "нет model.bin"); return; }
            if (GameEyesTests.FramesDir().Length == 0) { TestKit.Skip("кадры трейда", "POE_FRAMES не задан"); return; }

            TradeView one = Look(model, "trade-window-their-offer-1920x1080.png");
            if (one != null)
            {
                TestKit.Eq(one.Seen, TradeSeen.Open, "кадр 1: окно трейда открыто");
                TestKit.Eq(one.TheirFilled.Length, 1, "кадр 1: на их половине одна занятая ячейка");
                TestKit.Ok(one.OurSideEmpty, "кадр 1: наша половина подтверждена пустой подсказкой");
                TestKit.Ok(one.Accept != null && one.Cancel != null, "кадр 1: обе кнопки найдены");
                if (one.Accept != null)
                    TestKit.Check(one.Accept.Cx >= 360 && one.Accept.Cx <= 396 && one.Accept.Cy == 834,
                        "кадр 1: ACCEPT там, где измерен", one.Accept.Cx + "," + one.Accept.Cy);
                if (one.Cancel != null)
                    TestKit.Check(one.Cancel.Cx >= 859 && one.Cancel.Cx <= 895 && one.Cancel.Cy == 834,
                        "кадр 1: CANCEL там, где измерен", one.Cancel.Cx + "," + one.Cancel.Cy);
                TestKit.Ok(one.AcceptLocked,
                    "кадр 1: игра сама говорит, что ACCEPT ещё заблокирован (красная строка на месте)");
                TestKit.Check(one.PartnerName != null, "кадр 1: имя партнёра прочитано",
                    one.PartnerName == null ? "не прочитано: " + one.Why : one.PartnerName.Length + " симв.");

                // the occupied cell is the first one of their grid
                if (one.TheirFilled.Length == 1)
                {
                    TradeCell c = one.TheirFilled[0];
                    TestKit.Check(c.X0 == TradeSight.ColX(0) && c.Y0 == TradeSight.RowY(TradeSight.TheirY0, 0),
                        "кадр 1: занята первая ячейка их решётки", c.X0 + "," + c.Y0);
                    TestKit.Check(c.Cx > 311 && c.Cx < 364 && c.Cy > 203 && c.Cy < 256,
                        "и наводиться надо внутрь неё", c.Cx + "," + c.Cy);
                }
            }

            TradeView two = Look(model, "trade-window-hover-divine-tooltip-1920x1080.png");
            if (two != null)
            {
                TestKit.Eq(two.Seen, TradeSeen.Open,
                    "кадр 2: окно открыто, хотя тултип закрыл заголовок и вкладку");
                TestKit.Eq(two.TheirFilled.Length, 1,
                    "кадр 2: тултип поверх соседней ячейки не стал предметом");
                TestKit.Ok(two.OurSideEmpty, "кадр 2: наша половина всё ещё подтверждена");
                TestKit.Ok(!two.AcceptLocked, "кадр 2: красной строки нет - игра разрешила ACCEPT");
                TestKit.Check(two.PartnerName == null,
                    "кадр 2: вкладка закрыта тултипом - имя НЕ придумано",
                    two.PartnerName == null ? "null, как и надо" : "прочиталось, чего быть не должно");
            }

            TradeView shut = Look(model, "party-member-context-menu-1920x1080.png");
            if (shut != null)
            {
                TestKit.Eq(shut.Seen, TradeSeen.Closed, "кадр с меню пати: окна трейда нет");
                TestKit.Ok(!shut.OurSideEmpty, "и наша половина не объявлена пустой на закрытом окне");
                TestKit.Ok(shut.TheirFilled.Length == 0 && shut.Accept == null && shut.Cancel == null,
                    "и ни ячеек, ни кнопок");
            }
        }

        private static TradeView Look(GameEyes model, string file)
        {
            int w, h;
            byte[] grey = FrameEyes.LoadGrey(Path.Combine(GameEyesTests.FramesDir(), file), out w, out h);
            if (grey == null) { TestKit.Skip("кадр " + file, "нет файла"); return null; }
            return new TradeEyes(new FrameEyes(grey, w, h, model), w, h).Look();
        }

        // 7 -------------------------------------------------------------------
        // The incoming request plate: the caption confirmed by the reader, the
        // ACCOUNT off the first line and that account's CHARACTER off the
        // second - the pair the owner corrected an earlier reading about. The
        // two strings are never printed; only that they read, that they differ,
        // and that each passed its own validator.
        private static void TheRequestPlateReadsBothNames()
        {
            GameEyes model = GameEyesTests.Eyes != null && GameEyesTests.Eyes.Available
                ? GameEyesTests.Eyes : GameEyes.Load(GameEyesTests.ModelPath());
            if (model == null || !model.Available) { TestKit.Skip("плашка трейда", "нет model.bin"); return; }
            if (GameEyesTests.FramesDir().Length == 0) { TestKit.Skip("плашка трейда", "POE_FRAMES не задан"); return; }

            int w, h;
            byte[] grey = FrameEyes.LoadGrey(Path.Combine(GameEyesTests.FramesDir(),
                "trade-request-plate-and-cancelled-1920x1080.png"), out w, out h);
            if (grey == null) { TestKit.Skip("плашка трейда", "нет кадра"); return; }

            FrameEyes eyes = new FrameEyes(grey, w, h, model);
            TradeRequest q = TradeSight.ReadRequest(eyes, w, h);

            TestKit.Check(q.Found, "плашка входящего трейда найдена и подпись подтверждена", q.Why);
            if (!q.Found) return;

            TestKit.Check(q.CaptionY >= 655 && q.CaptionY <= 672,
                "подпись там, где измерена (y 667)", "y " + q.CaptionY);
            TestKit.Check(q.Account != null, "первая строка дала АККАУНТ",
                q.Account == null ? "не прочитан" : q.Account.Length + " симв., решётка есть");
            TestKit.Check(q.Character != null, "вторая строка дала ПЕРСОНАЖА этого аккаунта",
                q.Character == null ? "не прочитан" : q.Character.Length + " симв.");
            if (q.Account != null && q.Character != null)
                TestKit.Ok(q.Account != q.Character, "и это две разные строки, а не одна дважды");
            if (q.Account != null)
                TestKit.Ok(q.Account.IndexOf('#') > 0, "аккаунт прошёл свой валидатор: в нём есть '#'");
            if (q.Character != null)
                TestKit.Ok(InviteNotice.LooksLikeAName(q.Character),
                    "персонаж прошёл свой: буквы, цифры и подчёркивание");

            TestKit.Ok(TradeSight.PlateNamePadLeft < TradeSight.PlateNamePad,
                "слева отступ меньше: иконка отправителя кончается в 9 px от текста, "
                + "а с иконкой в кадре чтение отказывается (измерено: 14 -> 0.468, 7 -> 0.997)");
            TestKit.Ok(q.AcceptAt != null && q.DeclineAt != null, "и обе кнопки плашки найдены");
            if (q.AcceptAt != null)
                TestKit.Check(q.AcceptAt.Cx >= 1605 && q.AcceptAt.Cx <= 1645 && q.AcceptAt.Cy >= 779 && q.AcceptAt.Cy <= 789,
                    "ACCEPT плашки там, где измерен", q.AcceptAt.Cx + "," + q.AcceptAt.Cy);
            if (q.DeclineAt != null)
                TestKit.Check(q.DeclineAt.Cx >= 1810 && q.DeclineAt.Cx <= 1850 && q.DeclineAt.Cy >= 779 && q.DeclineAt.Cy <= 789,
                    "DECLINE плашки там, где измерен", q.DeclineAt.Cx + "," + q.DeclineAt.Cy);
            if (q.AcceptAt != null && q.DeclineAt != null)
                TestKit.Ok(q.DeclineAt.Cx - q.AcceptAt.Cx >= TradeSight.PlateSepMin,
                    "и они разнесены не меньше измеренного");

            // On a frame with no plate the same call finds nothing and says so.
            byte[] other = FrameEyes.LoadGrey(Path.Combine(GameEyesTests.FramesDir(),
                "trade-window-their-offer-1920x1080.png"), out w, out h);
            if (other != null)
            {
                TradeRequest none = TradeSight.ReadRequest(new FrameEyes(other, w, h, model), w, h);
                TestKit.Ok(!none.Found, "на кадре без плашки её нет");
                TestKit.Ok(none.Account == null && none.Character == null, "и ничего не придумано");
            }
        }

        // 8 -------------------------------------------------------------------
        // Every threshold, from both sides, as a statement about the constant
        // itself: this is what makes moving one break a NAMED check even if a
        // frame is missing and the measured tests above skipped.
        private static void TheThresholdsArePinnedFromBothSides()
        {
            Between(TradeSight.ColsMin, 752, 8787, "окно: столбцы",
                "сильнейший закрытый кадр 751, слабейший открытый 8787");
            Between(TradeSight.RowsMin, 2965, 23251, "окно: строки",
                "сильнейший закрытый 2964, слабейший открытый 23251");
            Between(TradeSight.PlaceMinRun, 217, 266, "подсказка: длина прогона",
                "самый длинный чужой прогон в той же полосе 216, измеренный 266");
            Between(TradeSight.CellCoreMin, 1, 26, "ячейка: ядро",
                "любая пустая ячейка 0, слабейшая занятая 26");
            Between(TradeSight.CellInkMin, 1, 357, "ячейка: чернила",
                "слабейшая занятая 357; снизу эта таблица порог не держит - текст даёт 175");
            Between(TradeSight.BtnRunMin, 1, 57, "кнопка: минимум",
                "ACCEPT измерен 57, CANCEL 59");
            Between(TradeSight.BtnRunMax, 59, 180, "кнопка: максимум",
                "CANCEL 59, а на закрытом экране полоса чата даёт 181 - его и режет");
            Between(TradeSight.HintInkMin, 1, 688, "красная строка",
                "с заблокированным ACCEPT 688 чернил, с разрешённым 0");
            Between(TradeSight.PlateSepMin, 163, 205, "плашка: разнос кнопок",
                "ложное совпадение на оповещении пати 162, измеренное 205");
            Between(TradeSight.PlateCapMax, 141, 1000, "плашка: длина подписи",
                "измеренная подпись 141");
            Between(TradeSight.PlateCentreReach, 5, 15, "плашка: окно центрирования",
                "при 16 верхняя рамка плашки утаскивает центр подписи с 667 на 663, "
                + "при 10 он приходит 667 с любого затравочного ряда кластера");

            TestKit.Ok(TradeSight.PlaceStartMin <= 495 && 495 <= TradeSight.PlaceStartMax,
                "подсказка: измеренное начало 495 внутри якоря");
            TestKit.Ok(TradeSight.PlaceEndMin <= 760 && 760 <= TradeSight.PlaceEndMax,
                "подсказка: измеренный конец 760 внутри якоря");
            TestKit.Ok(TradeSight.TabStartMin <= 306 && 306 <= TradeSight.TabStartMax,
                "вкладка: измеренное начало 306 внутри якоря");
            TestKit.Ok(TradeSight.TabStartMin > TradeSight.TabX,
                "и якорь вкладки строго правее первого столбца полосы - "
                + "прогон, пришедший слева, не ник (на кадре 2 тултип даёт именно такой)");
        }

        private static void Between(int value, int moreThan, int lessThan, string what, string why)
        {
            TestKit.Check(value > moreThan && value < lessThan,
                what + ": порог " + value + " строго между " + moreThan + " и " + lessThan,
                why);
        }
    }
}
