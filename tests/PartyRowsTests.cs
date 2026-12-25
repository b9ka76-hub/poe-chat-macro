using System;
using System.Collections.Generic;
using System.IO;

namespace PoeChatMacro
{
    // A painted party panel: the band PartyRows grabs, drawn pixel by pixel by
    // the test, plus a script of what the reader would make of each name box.
    //
    // PromoteTests.FakeEyes draws text and nothing else; a party row is three
    // EDGES (the portrait's top line, its bottom line, its right side) and the
    // whole point of PartyRows is that one of them is not enough, so the tests
    // need a surface where each edge can be left out on purpose.
    internal sealed class PanelEyes : IScreenText
    {
        // A real panel's background is dim, not black: an all-zero band is a
        // blank capture (PartyPanel.IsBlank) and means "I cannot see", which is
        // a different answer and has its own test.
        public const byte Dim = 12;
        public const byte Bright = 220;

        private readonly byte[] band;
        private readonly int bw, bh, ox, oy;
        private readonly List<int[]> sayAt = new List<int[]>();
        private readonly List<string> says = new List<string>();
        private readonly List<int[]> refuseAt = new List<int[]>();
        private readonly List<string> refuseNotes = new List<string>();
        private string blind = "";
        private bool refuse;
        private string refusal = "";

        public PanelEyes(int x, int y, int w, int h, byte fill)
        {
            ox = x; oy = y; bw = w; bh = h;
            band = new byte[w * h];
            for (int i = 0; i < band.Length; i++) band[i] = fill;
        }

        /// <summary>The band PartyRows.Read grabs, filled with a dim panel.</summary>
        public static PanelEyes Panel()
        {
            return new PanelEyes(PartyRows.GrabX0, PartyRows.GrabY0,
                                 PartyRows.GrabW, PartyRows.GrabH, Dim);
        }

        /// <summary>The same band, all black - an exclusive-fullscreen capture.</summary>
        public static PanelEyes Black()
        {
            return new PanelEyes(PartyRows.GrabX0, PartyRows.GrabY0,
                                 PartyRows.GrabW, PartyRows.GrabH, 0);
        }

        public void BlindIs(string why) { blind = why; }
        public void RefuseGrab(string why) { refuse = true; refusal = why; }

        public string Blind { get { return blind; } }
        public int Grabs;

        // ---- painting, in screen coordinates ------------------------------

        /// <summary>One bright row: a horizontal edge at y-1 and at y.</summary>
        public void HLine(int y, int x0, int x1, byte v)
        {
            for (int x = x0; x <= x1; x++) Set(x, y, v);
        }

        /// <summary>One bright column: a vertical edge at x-1 and at x.</summary>
        public void VLine(int x, int y0, int y1, byte v)
        {
            for (int y = y0; y <= y1; y++) Set(x, y, v);
        }

        public void Ink(int x0, int x1, int y0, int y1, byte v)
        {
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++) Set(x, y, v);
        }

        /// <summary>A portrait at a slot, with any of its three edges left out.</summary>
        public void Portrait(int slotTop, bool top, bool bottom, bool side)
        {
            if (top) HLine(slotTop, PartyRows.PortraitX0, PartyRows.PortraitX1 - 1, Bright);
            if (bottom) HLine(slotTop + PartyRows.PortraitBottomDy, PartyRows.PortraitX0,
                              PartyRows.PortraitX1 - 1, Bright);
            if (side) VLine(PartyRows.SideX0 + 2, slotTop + PartyRows.SideDy0,
                            slotTop + PartyRows.SideDy1, Bright);
        }

        /// <summary>A name's ink in a slot's name box, from x0 to x1. The reader
        /// scans the box's middle band, which is where this draws.</summary>
        public void NameInk(int slotTop, int x0, int x1)
        {
            Ink(x0, x1, slotTop + 22, slotTop + 28, 200);
        }

        /// <summary>What ReadLine answers for any rectangle that holds this row.</summary>
        public void Says(int slotTop, string text)
        {
            sayAt.Add(new int[] { slotTop + PartyRows.NameDy, slotTop + PartyRows.NameDy + PartyRows.NameH - 1 });
            says.Add(text);
        }

        /// <summary>What ReadLine answers when the reader REFUSES this row:
        /// null, plus its own note. GameEyes.ReadLine builds that note as the
        /// reason AND the text it made of the rectangle - the row itself - so
        /// this is the shape a real name travels in.</summary>
        public void Refuses(int slotTop, string note)
        {
            refuseAt.Add(new int[] { slotTop + PartyRows.NameDy, slotTop + PartyRows.NameDy + PartyRows.NameH - 1 });
            refuseNotes.Add(note);
        }

        private void Set(int x, int y, byte v)
        {
            int bx = x - ox, by = y - oy;
            if (bx < 0 || by < 0 || bx >= bw || by >= bh) return;
            band[by * bw + bx] = v;
        }

        /// <summary>A rectangle of the painted surface, for the pure helpers.</summary>
        public byte[] Strip(int x, int y, int w, int h)
        {
            byte[] s = new byte[w * h];
            for (int ry = 0; ry < h; ry++)
                for (int rx = 0; rx < w; rx++)
                {
                    int bx = x + rx - ox, by = y + ry - oy;
                    s[ry * w + rx] = (bx < 0 || by < 0 || bx >= bw || by >= bh) ? (byte)0 : band[by * bw + bx];
                }
            return s;
        }

        public byte[] Grab(int x, int y, int w, int h, out int gotW, out int gotH, out string note)
        {
            Grabs++;
            note = ""; gotW = 0; gotH = 0;
            if (refuse) { note = refusal; return null; }
            if (w <= 0 || h <= 0) { note = "пустая область"; return null; }
            gotW = w; gotH = h;
            return Strip(x, y, w, h);
        }

        public bool Confirm(int x, int y, int w, int h, string expected, out string note)
        {
            string got = ReadLine(x, y, w, h, out note);
            return got != null && got == expected;
        }

        public string ReadLine(int x, int y, int w, int h, out string note)
        {
            for (int i = 0; i < refuseAt.Count; i++)
                if (refuseAt[i][0] >= y && refuseAt[i][1] <= y + h - 1)
                {
                    note = refuseNotes[i];
                    return null;
                }
            for (int i = 0; i < sayAt.Count; i++)
                if (sayAt[i][0] >= y && sayAt[i][1] <= y + h - 1)
                {
                    note = "conf 0.990";
                    return says[i];
                }
            note = "low confidence";
            return null;
        }

        public string ReadLineEvenIfUnsure(int x, int y, int w, int h, out string note)
        {
            for (int i = 0; i < refuseAt.Count; i++)
                if (refuseAt[i][0] >= y && refuseAt[i][1] <= y + h - 1)
                {
                    note = refuseNotes[i];
                    return null;
                }
            for (int i = 0; i < sayAt.Count; i++)
                if (sayAt[i][0] >= y && sayAt[i][1] <= y + h - 1)
                {
                    note = "conf 0.990";
                    return says[i];
                }
            note = "low confidence";
            return null;
        }
    }

    // PartyRows: who is on the party panel, by fixed 1920x1080 geometry and no
    // calibration (design v5 sections 6 and 10.2).
    internal static class PartyRowsTests
    {
        private static readonly DateTime When = new DateTime(2026, 12, 23, 21, 0, 0);

        public static void RunAll()
        {
            TestKit.Suite("PartyRows");

            TheSlotsAreTheMeasuredOnes();
            ANameOrAFrameMakeAMember();
            TheRowAboveDoesNotLightTheRowBelow();
            TheRunnerIsFoundOnlyByHisWholeName();
            CannotSeeIsNeverNone();
            TheSavedFramesReadAsTheirTruth();
            TheSavedImagesSplitPerfectly();
            TheOverlayStripIsNotAMember();
            TheNoteNeverCarriesTheNameItRead();
            APanelPushedDownIsStillRead();
        }

        // 1 -----------------------------------------------------------------
        // The five slot tops are the measured ones, and nothing but 1920x1080
        // is read at all: every other size was never measured, and a guess
        // there is a click on somebody else's portrait.
        private static void TheSlotsAreTheMeasuredOnes()
        {
            int[] want = new int[] { 200, 271, 341, 412, 482 };
            for (int k = 0; k < want.Length; k++)
                TestKit.Eq(PartyRows.SlotTop(k, 1080), want[k], "слот " + k + " начинается на измеренной строке");

            string why;
            TestKit.Check(PartyRows.Supported(1920, 1080, out why), "1920x1080 поддержано", why);
            TestKit.Ok(why.Length == 0, "и причины отказа нет");

            int refused = 0;
            int[][] others = new int[][] {
                new int[] { 1920, 1200 }, new int[] { 2560, 1440 }, new int[] { 1600, 900 },
                new int[] { 1919, 1079 }, new int[] { 3840, 2160 }, new int[] { 0, 0 }
            };
            for (int i = 0; i < others.Length; i++)
            {
                string w2;
                bool ok = PartyRows.Supported(others[i][0], others[i][1], out w2);
                if (!ok && w2.Length > 0) refused++;
                else TestKit.Check(false, others[i][0] + "x" + others[i][1] + " должен быть отказан с причиной", w2);
            }
            TestKit.Eq(refused, others.Length, "любой другой размер отказан и назвал причину");

            // The band the grab takes has to HOLD those slots at EVERY offset
            // the grid is searched over, both ends included: x 0..424 and
            // y 198..585. One short on an axis is not cosmetic.
            // PartyPanel.EdgeAt measures the step BETWEEN row y and row y+1 and
            // answers 0 when y+1 is outside the band, so a band that stops on
            // the last row it looks at cannot measure that row's step at all -
            // and that row is slot 4's bottom line at the bottom of the search,
            // 482 + 35 + 65 + 2 = 584. A band one row short there reads 0 on
            // the bottom line of the lowest slot of a pushed-down panel, and
            // that slot is the one that decides whether the party is full. The
            // truth table measures those same slots on the whole 1080-row
            // frame, where every step reads; a band that cannot is a band that
            // answers something else than the table it was set from.
            TestKit.Eq(PartyRows.GrabX0 + PartyRows.GrabW - 1, 424, "полоса захвата доходит до x 424");
            TestKit.Eq(PartyRows.GrabY0 + PartyRows.GrabH - 1, 585, "и до y 585");
            TestKit.Eq(PartyRows.NameX + PartyRows.NameBandW - 1, 424, "окно имени кончается там же, на x 424");
            TestKit.Eq(PartyRows.SlotTop(PartyRows.SlotCount - 1, 1080) + PartyRows.SearchDown
                       + PartyRows.PortraitBottomDy + PartyRows.TopWindow, 584,
                       "последняя строка нижнего слота на дне поиска - 584");
            TestKit.Ok((PartyRows.SearchDown + PartyRows.TopWindow) * 2 < PartyRows.SlotPitch2,
                       "а сам поиск короче шага: слот не дотянется до строки под собой ("
                       + PartyRows.SearchDown + " + " + PartyRows.TopWindow + " из 70,5)");

            // The probe: one bright row at 584 with 585 dim under it. Its only
            // step is 584 -> 585, which is what a band ending at 584 cannot
            // see. On the frames this is the panel's own bottom border.
            PanelEyes edge = PanelEyes.Panel();
            edge.HLine(584, PartyRows.PortraitX0, PartyRows.PortraitX1 - 1, PanelEyes.Bright);
            byte[] band = edge.Strip(PartyRows.GrabX0, PartyRows.GrabY0, PartyRows.GrabW, PartyRows.GrabH);
            TestKit.Ok(PartyPanel.EdgeAt(band, PartyRows.GrabW, PartyRows.GrabH, 584 - PartyRows.GrabY0,
                                         PartyRows.PortraitX0, PartyRows.PortraitX1) > 0,
                       "и шаг на самой нижней строке, 584 -> 585, полоса измеряет");

            // And the lowest slot, with its frame the 2 px low that the window
            // allows, is read as the member it is.
            PanelEyes low = PanelEyes.Panel();
            int t4 = PartyRows.SlotTop(4, 1080);
            low.Portrait(t4 + PartyRows.TopWindow, true, true, true);
            RowsReading rl = PartyRows.Read(low, 1920, 1080, false, When);
            TestKit.Eq(rl.Members, 1, "рамка нижнего слота на 2 px ниже - это участник");
            if (rl.Members == 1)
            {
                TestKit.Eq(rl.Rows[0].Slot, 4, "и это он, пятый");
                TestKit.Ok(rl.Rows[0].Bottom >= PartyRows.BottomMin,
                           "с измеренной нижней линией (" + rl.Rows[0].Bottom + ")");
            }
        }

        // 2 -----------------------------------------------------------------
        // Two features of the game, not one. A framed portrait makes a member
        // even when the name will not read; a name alone does not, because a
        // menu caption, a chat line and the overlay's own strip all put text in
        // that column.
        private static void ANameOrAFrameMakeAMember()
        {
            int t0 = PartyRows.SlotTop(0, 1080);

            // a) a frame and a name at x 98: a member, and he is named.
            PanelEyes a = PanelEyes.Panel();
            a.Portrait(t0, true, true, true);
            a.NameInk(t0, 98, 170);
            a.Says(t0, "Runner1");
            RowsReading ra = PartyRows.Read(a, 1920, 1080, true, When);
            TestKit.Eq(ra.Seen, RowsSeen.Rows, "рамка и имя - это строка пати");
            TestKit.Eq(ra.Members, 1, "и ровно один участник");
            if (ra.Members == 1)
            {
                TestKit.Ok(ra.Rows[0].Member, "слот отмечен участником");
                TestKit.Ok(ra.Rows[0].Framed, "рамка полная");
                TestKit.Ok(ra.Rows[0].NameRun, "и имя начинается в окне x 96..102");
                TestKit.Eq(ra.Rows[0].Name, "Runner1", "имя прочитано");
                TestKit.Eq(ra.Rows[0].ClickX, PartyRows.PortraitCx, "правый клик целит в центр портрета по x");
                TestKit.Eq(ra.Rows[0].ClickY, t0 + PartyRows.PortraitDy, "и по y");
            }
            TestKit.Ok(ra.AllNamed, "все участники названы");

            // b) ink that starts left of the box (a chat line under the panel):
            //    the run begins at the box's own first column, so it is no name.
            PanelEyes b = PanelEyes.Panel();
            b.Ink(60, 200, t0 + 22, t0 + 28, 200);
            TestKit.Ok(!NameRunAt(b, t0), "чат, начинающийся левее окна имени, - не имя");

            PanelEyes b2 = PanelEyes.Panel();
            b2.NameInk(t0, 98, 170);
            TestKit.Ok(NameRunAt(b2, t0), "а прогон, начавшийся на x 98, - имя");

            // c) a framed portrait whose name does not read: a member, unnamed.
            PanelEyes c = PanelEyes.Panel();
            c.Portrait(t0, true, true, true);
            RowsReading rc = PartyRows.Read(c, 1920, 1080, true, When);
            TestKit.Eq(rc.Members, 1, "серый участник (рамка без имени) - всё равно участник");
            if (rc.Members == 1)
            {
                TestKit.Ok(rc.Rows[0].Name == null, "но имени у него нет");
                TestKit.Ok(!rc.Rows[0].NameRun, "и прогона имени тоже");
            }
            TestKit.Ok(!rc.AllNamed, "и пати не считается полностью названной");

            // d) a menu caption at x 100 with no portrait: nobody.
            PanelEyes d = PanelEyes.Panel();
            d.NameInk(t0, 100, 290);
            d.Says(t0, Promote.LeaderCaption);
            RowsReading rd = PartyRows.Read(d, 1920, 1080, true, When);
            TestKit.Eq(rd.Seen, RowsSeen.None, "\"PROMOTE TO LEADER\" без портрета - не участник");
            TestKit.Eq(rd.Members, 0, "и никого не насчитали");

            // e) the top line alone - no bottom, no side: not framed.
            PanelEyes e = PanelEyes.Panel();
            e.Portrait(t0, true, false, false);
            RowsReading re = PartyRows.Read(e, 1920, 1080, true, When);
            TestKit.Eq(re.Seen, RowsSeen.None, "одна горизонтальная граница - не рамка");

            int top, bottom, side;
            PartyRows.Frame(e.Strip(PartyRows.GrabX0, PartyRows.GrabY0, PartyRows.GrabW, PartyRows.GrabH),
                            PartyRows.GrabW, PartyRows.GrabH, t0 - PartyRows.GrabY0, out top, out bottom, out side);
            TestKit.Ok(top >= PartyRows.TopMin, "верхняя линия при этом видна (" + top + ")");
            TestKit.Ok(bottom < PartyRows.BottomMin, "нижней нет (" + bottom + ")");
            TestKit.Ok(side < PartyRows.SideMin, "и боковой нет (" + side + ")");

            // f) BOTH horizontal lines, 65 px apart, and no right edge: still
            //    not a frame. This is the case that holds SideMin up from
            //    below, because the truth table cannot. There the strongest
            //    empty slot (a chat window's border) PASSES the side, and no
            //    empty slot of the table reaches TopMin at all, so none of
            //    them can become a frame whatever the side threshold says -
            //    drop SideMin to nothing and those images stay green. Two
            //    borders that far apart are the window furniture this reading
            //    has to survive: a portrait has a vertical side, furniture
            //    does not.
            PanelEyes f = PanelEyes.Panel();
            f.Portrait(t0, true, true, false);
            RowsReading rf = PartyRows.Read(f, 1920, 1080, true, When);
            int ftop, fbottom, fside;
            PartyRows.Frame(f.Strip(PartyRows.GrabX0, PartyRows.GrabY0, PartyRows.GrabW, PartyRows.GrabH),
                            PartyRows.GrabW, PartyRows.GrabH, t0 - PartyRows.GrabY0, out ftop, out fbottom, out fside);
            TestKit.Ok(ftop >= PartyRows.TopMin && fbottom >= PartyRows.BottomMin,
                       "две горизонтальные границы: обе линии проходят порог (" + ftop + "/" + fbottom + ")");
            TestKit.Ok(fside < PartyRows.SideMin, "но боковой у них нет (" + fside + ")");
            TestKit.Eq(rf.Seen, RowsSeen.None, "и без боковой это не рамка, а мебель окна");
            TestKit.Eq(rf.Members, 0, "и участников в ней нет");
        }

        private static bool NameRunAt(PanelEyes eyes, int slotTop)
        {
            int bandY = slotTop + PartyRows.NameDy;
            byte[] strip = eyes.Strip(PartyRows.NameX, bandY, PartyRows.NameBandW, PartyRows.NameH);
            int x, y, w, h;
            return PartyRows.NameRect(strip, PartyRows.NameBandW, PartyRows.NameH,
                                      PartyRows.NameX, bandY, out x, out y, out w, out h);
        }

        // 3 -----------------------------------------------------------------
        // The row above ends 5-6 px above the next row's top. A window of +-2
        // keeps that line out, or every occupied row would light the empty one
        // under it and the panel would read one member too many for ever.
        private static void TheRowAboveDoesNotLightTheRowBelow()
        {
            int t0 = PartyRows.SlotTop(0, 1080), t1 = PartyRows.SlotTop(1, 1080);

            PanelEyes a = PanelEyes.Panel();
            a.HLine(t1 - 5, PartyRows.PortraitX0, PartyRows.PortraitX1 - 1, PanelEyes.Bright);
            a.Portrait(t1, false, true, true);      // bottom and side, but the top line is 5 px high
            int top, bottom, side;
            PartyRows.Frame(a.Strip(PartyRows.GrabX0, PartyRows.GrabY0, PartyRows.GrabW, PartyRows.GrabH),
                            PartyRows.GrabW, PartyRows.GrabH, t1 - PartyRows.GrabY0, out top, out bottom, out side);
            TestKit.Ok(top < PartyRows.TopMin, "линия на 5 px выше слота не засчитана как его верх (" + top + ")");
            TestKit.Ok(bottom >= PartyRows.BottomMin && side >= PartyRows.SideMin,
                       "хотя низ и бок на месте (" + bottom + "/" + side + ")");
            TestKit.Eq(PartyRows.Read(a, 1920, 1080, false, When).Members, 0, "и участников тут нет");

            // The same thing in real geometry: a whole member at slot 0, whose
            // bottom line sits 6 px above slot 1's top.
            PanelEyes b = PanelEyes.Panel();
            b.Portrait(t0, true, true, true);
            b.NameInk(t0, 98, 170);
            b.Says(t0, "Runner1");
            RowsReading rb = PartyRows.Read(b, 1920, 1080, true, When);
            TestKit.Eq(rb.Members, 1, "один настоящий участник не делает второго под собой");
            if (rb.Members == 1) TestKit.Eq(rb.Rows[0].Slot, 0, "и он в своём слоте");
        }

        // 4 -----------------------------------------------------------------
        // The runner is found by his WHOLE name or not at all: a prefix, a
        // longer name and an unread row are all "not him", and the unread row
        // still counts as somebody else.
        private static void TheRunnerIsFoundOnlyByHisWholeName()
        {
            PanelEyes e = PanelEyes.Panel();
            int[] tops = new int[3];
            for (int k = 0; k < 3; k++)
            {
                tops[k] = PartyRows.SlotTop(k, 1080);
                e.Portrait(tops[k], true, true, true);
            }
            e.NameInk(tops[0], 98, 170); e.Says(tops[0], "Runner1");
            e.NameInk(tops[1], 98, 190); e.Says(tops[1], "Runner12");
            // slot 2 is framed and silent: a greyed member nobody can name.

            RowsReading r = PartyRows.Read(e, 1920, 1080, true, When);
            TestKit.Eq(r.Members, 3, "три участника на панели");
            TestKit.Eq(r.Seen, RowsSeen.Rows, "и панель прочитана");

            PartyRow runner = r.Find("Runner1");
            TestKit.Ok(runner != null, "бегун найден по своему имени");
            if (runner != null) TestKit.Eq(runner.Slot, 0, "в своём слоте");
            PartyRow lower = r.Find("runner1");
            TestKit.Ok(lower != null && lower.Slot == 0, "сравнение не зависит от регистра");
            PartyRow longer = r.Find("Runner12");
            TestKit.Ok(longer != null && longer.Slot == 1, "Runner12 - это другой слот, а не тот же");
            TestKit.Ok(r.Find("Runner") == null, "кусок имени никого не находит");
            TestKit.Ok(r.Find("Runner123") == null, "и чужое длинное имя тоже");
            TestKit.Ok(r.Find("Buyer2") == null, "посторонний не найден");
            TestKit.Ok(r.Find(null) == null && r.Find("") == null, "пустой запрос никого не находит");

            TestKit.Eq(r.Others("Runner1"), 2, "кроме бегуна на панели ещё двое");
            TestKit.Eq(r.Others("Buyer2"), 3, "а без него - все трое чужие");
            TestKit.Ok(!r.AllNamed, "непрочитанный участник не даёт сказать, что пати названа целиком");

            int unread = 0;
            for (int i = 0; i < r.Rows.Length; i++) if (r.Rows[i].Name == null) unread++;
            TestKit.Eq(unread, 1, "и этот непрочитанный ровно один");
        }

        // 5 -----------------------------------------------------------------
        // "I cannot see" is never "there is nobody": a blind reader, a refused
        // grab, a black frame and an unmeasured screen size all have to be
        // told apart from an empty panel, or a handover starts on no evidence.
        private static void CannotSeeIsNeverNone()
        {
            PanelEyes blind = PanelEyes.Panel();
            blind.BlindIs("окно игры не впереди");
            Cannot(PartyRows.Read(blind, 1920, 1080, true, When), "слепые глаза");
            TestKit.Eq(blind.Grabs, 0, "слепые глаза даже не снимают экран");

            PanelEyes refused = PanelEyes.Panel();
            refused.RefuseGrab("не снялся экран");
            Cannot(PartyRows.Read(refused, 1920, 1080, true, When), "снимок не получился");

            Cannot(PartyRows.Read(PanelEyes.Black(), 1920, 1080, true, When), "чёрный кадр");
            Cannot(PartyRows.Read(null, 1920, 1080, true, When), "глаз нет вовсе");
            Cannot(PartyRows.Read(PanelEyes.Panel(), 2560, 1440, true, When), "неизмеренный размер экрана");

            // and the honest empty panel is None, not CannotSee
            RowsReading none = PartyRows.Read(PanelEyes.Panel(), 1920, 1080, true, When);
            TestKit.Eq(none.Seen, RowsSeen.None, "пустая читаемая панель - это None");
            TestKit.Eq(none.Members, 0, "и в ней никого");
        }

        private static void Cannot(RowsReading r, string what)
        {
            TestKit.Eq(r.Seen, RowsSeen.CannotSee, what + " - это CannotSee");
            TestKit.Ok(r.Seen != RowsSeen.None, what + " - и никогда None");
            TestKit.Ok(r.Why != null && r.Why.Length > 0, what + " - причина названа: " + r.Why);
            TestKit.Ok(r.Rows != null && r.Rows.Length == 0 && r.Members == 0,
                       what + " - и никто не подтверждён");
        }

        // 6 -----------------------------------------------------------------
        // The owner's own frames, through the real reader: the counts the
        // design states, and the two names cross-checked against a party
        // notice on the same frame. The names belong to real players, so they
        // are compared and never printed.
        private static void TheSavedFramesReadAsTheirTruth()
        {
            GameEyes model = GameEyesTests.Eyes != null && GameEyesTests.Eyes.Available
                ? GameEyesTests.Eyes : GameEyes.Load(GameEyesTests.ModelPath());
            if (model == null || !model.Available)
            {
                TestKit.Skip("кадры: панель против правды", "нет model.bin");
                return;
            }
            if (GameEyesTests.FramesDir().Length == 0)
            {
                TestKit.Skip("кадры: панель против правды", "POE_FRAMES не задан");
                return;
            }

            Expect(model, "party-leader-notice-1920x1080.png", RowsSeen.Rows, 2, 2);
            Expect(model, "party-join-notices-1920x1080.png", RowsSeen.Rows, 2, 2);
            Expect(model, "party-member-context-menu-1920x1080.png", RowsSeen.Rows, 1, 1);
            Expect(model, "chat-open-min-height-1920x1080.png", RowsSeen.None, 0, 0);
            Expect(model, "chat-open-1920x1080.png", RowsSeen.None, 0, 0);

            TheNamesMatchANoticeOnTheSameFrame(model, "party-leader-notice-1920x1080.png");
        }

        private static void Expect(GameEyes model, string file, RowsSeen seen, int members, int named)
        {
            int w, h;
            string path = Path.Combine(GameEyesTests.FramesDir(), file);
            byte[] grey = FrameEyes.LoadGrey(path, out w, out h);
            if (grey == null) { TestKit.Skip("кадр " + file, "нет файла"); return; }

            RowsReading r = PartyRows.Read(new FrameEyes(grey, w, h, model), w, h, true, When);
            TestKit.Eq(r.Seen, seen, file + ": как и ожидалось, " + seen);
            TestKit.Eq(r.Members, members, file + ": участников");
            // His own frames are all hideout frames, so the search has to
            // settle on the measured row for every one of them. This is what
            // says the tolerance for a pushed-down panel cost nothing here:
            // the grid did not move, so these readings are the old ones.
            TestKit.Eq(r.LockedDy, 0, file + ": сетка осталась на измеренной строке");
            int got = 0;
            for (int i = 0; i < r.Rows.Length; i++) if (r.Rows[i].Name != null) got++;
            TestKit.Eq(got, named, file + ": из них с прочитанным именем");
            TestKit.Eq(r.AllNamed, members == named, file + ": AllNamed");
        }

        // The panel's names, checked against the party notices in the corner of
        // the SAME frame - two different places on the screen, two different
        // rectangles, one answer. Nothing is printed: only whether they agree.
        //
        // When PartyNotices (core 10.3) lands this becomes its Parse; until
        // then the first token of a notice line is enough to compare on.
        private static void TheNamesMatchANoticeOnTheSameFrame(GameEyes model, string file)
        {
            int w, h;
            byte[] grey = FrameEyes.LoadGrey(Path.Combine(GameEyesTests.FramesDir(), file), out w, out h);
            if (grey == null) { TestKit.Skip("имена против оповещений", "нет кадра"); return; }

            FrameEyes eyes = new FrameEyes(grey, w, h, model);
            RowsReading r = PartyRows.Read(eyes, w, h, true, When);

            List<string> onPanel = new List<string>();
            for (int i = 0; i < r.Rows.Length; i++)
                if (r.Rows[i].Name != null) onPanel.Add(r.Rows[i].Name.Trim());
            if (onPanel.Count == 0) { TestKit.Check(false, "имена против оповещений", "панель не дала имён"); return; }

            List<string> inNotices = new List<string>();
            List<int> rows = Promote.NoticeRows(h);
            int nh = Promote.Scale(Promote.NoticeH, Promote.RefH, h);
            int nx0 = Promote.Scale(Promote.NoticeX0, Promote.RefW, w);
            int nx1 = Promote.Scale(Promote.NoticeX1, Promote.RefW, w);
            for (int i = 0; i < rows.Count; i++)
            {
                string note;
                string line = eyes.ReadLine(nx0, rows[i] - nh / 2, nx1 - nx0 + 1, nh, out note);
                if (line == null) continue;
                string[] words = line.Trim().Split(' ');
                if (words.Length > 0 && InviteNotice.LooksLikeAName(words[0])) inNotices.Add(words[0]);
            }

            int matched = 0;
            for (int i = 0; i < onPanel.Count; i++)
                for (int j = 0; j < inNotices.Count; j++)
                    if (string.Equals(onPanel[i], inNotices[j], StringComparison.OrdinalIgnoreCase)) { matched++; break; }

            TestKit.Check(matched > 0, "имя с панели встречено и в оповещении того же кадра",
                          matched + " из " + onPanel.Count + ", оповещений с именем " + inNotices.Count);
        }

        // 7 -----------------------------------------------------------------
        // The three constants are not guessed in the source: this measures
        // every labelled slot of tests\data\party-rows-truth.tsv and demands a
        // split with no error, then pins each feature from BOTH sides - the
        // weakest member above its threshold and the strongest empty slot
        // below it, per feature and not only in the sum (the side is the
        // exception the table itself showed, and it is named below).
        //
        // The one-sided version of this test let a threshold be lowered past
        // the class it is there to reject, as long as some OTHER feature still
        // rejected that slot by a wide margin: the whole-slot guard used the
        // LARGEST of the three shortfalls. Measured: with BottomMin at 2900 -
        // ten below the strongest empty slot, a chat window at minimum height,
        // which the bottom line then admits - the old test stayed green on all
        // of it (split with no error, whole-slot guard 2579, both member-side
        // margins), and only the pin below goes red, naming that image and
        // that slot. Each threshold now has an image and a slot standing
        // against it on each side.
        //
        // Asking the question per feature answered it, too: the SIDE does not
        // separate the two classes here. It rejects most empty slots - an
        // empty slot usually has no portrait at all - but the one that
        // matters, a chat window's border, passes it by 1907, more than the
        // weakest member. So these images cannot hold SideMin up from below
        // and are not read as if they did; the case that holds it up is the
        // synthetic (f) of test 2, and this test says so where it is checked.
        private static void TheSavedImagesSplitPerfectly()
        {
            string table = Path.Combine(DataDir(), "party-rows-truth.tsv");
            if (!File.Exists(table)) { TestKit.Check(false, "таблица правды", "нет файла " + table); return; }
            string dir = GameEyesTests.FramesDir();
            if (dir.Length == 0) { TestKit.Skip("таблица правды: разделение", "POE_FRAMES не задан"); return; }

            int rows = 0, missing = 0, wrong = 0, memberRows = 0, emptyRows = 0;
            int bandWrong = 0, bandOffsets = 0;
            int weakestReject = int.MaxValue;
            string worst = "";

            // 0 = the portrait's top line, 1 = its bottom line, 2 = its right
            // side. Per feature: the weakest member and the strongest empty
            // slot, each with the image and slot it came from, and the margin
            // this table is measured to keep on each side.
            string[] what = new string[] { "верхняя линия", "нижняя линия", "боковая" };
            int[] floor = new int[] { PartyRows.TopMin, PartyRows.BottomMin, PartyRows.SideMin };
            int[] memberKeeps = new int[] { 900, 150, 500 };
            // The empty side, per feature: the top and the bottom line stay
            // above EVERY empty slot of this table, so each of those two is
            // held up from below by an image and a slot. The SIDE is not: the
            // hardest empty slot here beats members on it. A 0 says "this
            // table may not hold this one up" and is checked as such.
            int[] emptyKeeps = new int[] { 900, 150, 0 };
            int[] lowMember = new int[] { int.MaxValue, int.MaxValue, int.MaxValue };
            int[] highEmpty = new int[] { int.MinValue, int.MinValue, int.MinValue };
            int[] rejects = new int[] { 0, 0, 0 };
            string[] lowMemberAt = new string[] { "", "", "" };
            string[] highEmptyAt = new string[] { "", "", "" };

            foreach (string raw in File.ReadAllLines(table))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                string[] f = line.Split('\t');
                if (f.Length < 3 || f[0] == "image") continue;

                string file = f[0];
                int slot = int.Parse(f[1]);
                string label = f[2].Trim();

                int w, h;
                byte[] grey = FrameEyes.LoadGrey(Path.Combine(dir, file), out w, out h);
                if (grey == null) { missing++; continue; }
                rows++;

                int slotTop = PartyRows.SlotTop(slot, h);
                int top, bottom, side;
                PartyRows.Frame(grey, w, h, slotTop, out top, out bottom, out side);

                int nx, ny, nw, nh;
                byte[] strip = Cut(grey, w, h, PartyRows.NameX, slotTop + PartyRows.NameDy,
                                   PartyRows.NameBandW, PartyRows.NameH);
                bool nameRun = PartyRows.NameRect(strip, PartyRows.NameBandW, PartyRows.NameH,
                                                  PartyRows.NameX, slotTop + PartyRows.NameDy,
                                                  out nx, out ny, out nw, out nh);

                bool framed = top >= PartyRows.TopMin && bottom >= PartyRows.BottomMin && side >= PartyRows.SideMin;
                bool member = framed || (nameRun && top >= PartyRows.TopMin);
                bool shouldBe = label != "empty";

                if (member != shouldBe)
                {
                    wrong++;
                    Console.WriteLine("      ОШИБКА " + file + " слот " + slot + " (" + label + "): "
                        + (member ? "посчитан участником" : "участник потерян")
                        + "  top=" + top + " bottom=" + bottom + " side=" + side + " имя=" + nameRun);
                }
                if (label == "member" && !nameRun)
                {
                    wrong++;
                    Console.WriteLine("      ОШИБКА " + file + " слот " + slot + ": имя не найдено у названного участника");
                }
                if (label == "greyed" && nameRun)
                {
                    wrong++;
                    Console.WriteLine("      ОШИБКА " + file + " слот " + slot + ": у серого участника нашлось имя");
                }

                // The grid is SEARCHED over 0..SearchDown now, so the table has
                // to split at every offset of that search and not only at the
                // measured row. An empty slot that becomes a frame 11 px lower
                // is an extra member - the one direction this reader may never
                // be wrong in - and the dy = 0 split above would never see it.
                // Measured over these ten images: no empty slot is framed or
                // named-with-a-top-line at ANY offset of the band.
                for (int dy = 1; dy <= PartyRows.SearchDown; dy++)
                {
                    int t2, b2, s2;
                    PartyRows.Frame(grey, w, h, slotTop + dy, out t2, out b2, out s2);
                    int ax, ay, aw, ah;
                    byte[] shifted = Cut(grey, w, h, PartyRows.NameX, slotTop + dy + PartyRows.NameDy,
                                         PartyRows.NameBandW, PartyRows.NameH);
                    bool run2 = PartyRows.NameRect(shifted, PartyRows.NameBandW, PartyRows.NameH,
                                                   PartyRows.NameX, slotTop + dy + PartyRows.NameDy,
                                                   out ax, out ay, out aw, out ah);
                    bool framed2 = t2 >= PartyRows.TopMin && b2 >= PartyRows.BottomMin && s2 >= PartyRows.SideMin;
                    if (!shouldBe && (framed2 || (run2 && t2 >= PartyRows.TopMin)))
                    {
                        bandWrong++;
                        Console.WriteLine("      ОШИБКА " + file + " слот " + slot + " (" + label
                            + "): на сдвиге +" + dy + " посчитан участником"
                            + "  top=" + t2 + " bottom=" + b2 + " side=" + s2 + " имя=" + run2);
                    }
                    if (dy > bandOffsets) bandOffsets = dy;
                }

                int[] got = new int[] { top, bottom, side };
                string where = file + " слот " + slot;
                if (shouldBe) memberRows++; else emptyRows++;
                for (int i = 0; i < got.Length; i++)
                {
                    if (shouldBe) { if (got[i] < lowMember[i]) { lowMember[i] = got[i]; lowMemberAt[i] = where; } }
                    else
                    {
                        if (got[i] > highEmpty[i]) { highEmpty[i] = got[i]; highEmptyAt[i] = where; }
                        if (got[i] < floor[i]) rejects[i]++;
                    }
                }

                if (!shouldBe)
                {
                    int by = PartyRows.TopMin - top;
                    int d2 = PartyRows.BottomMin - bottom; if (d2 > by) by = d2;
                    int d3 = PartyRows.SideMin - side; if (d3 > by) by = d3;
                    if (by < weakestReject) { weakestReject = by; worst = where; }
                }
            }

            if (rows == 0) { TestKit.Skip("таблица правды: разделение", "ни одного кадра из таблицы нет на диске"); return; }
            if (missing > 0) TestKit.Skip("часть таблицы правды", missing + " изображений нет в POE_FRAMES");

            TestKit.Eq(wrong, 0, "таблица правды разделена без единой ошибки (" + rows + " слотов)");
            TestKit.Ok(rows >= 40, "и таблица не пустая: проверено " + rows + " слотов");
            TestKit.Eq(bandWrong, 0, "и разделена на каждом сдвиге полосы поиска 1.."
                       + bandOffsets + " (" + rows * bandOffsets + " замеров)");
            TestKit.Eq(bandOffsets, PartyRows.SearchDown, "полоса поиска проверена целиком");

            // Both sides below are measured against real rows, and a table
            // that lost one of the two classes would pass them on nothing.
            TestKit.Ok(memberRows > 0 && emptyRows > 0,
                "в таблице есть обе стороны: участников " + memberRows + ", пустых " + emptyRows);

            for (int i = 0; i < what.Length; i++)
            {
                int above = lowMember[i] - floor[i];
                int below = floor[i] - highEmpty[i];
                Console.WriteLine("      " + what[i] + ": порог " + floor[i]
                    + "; слабейший участник " + lowMember[i] + " (+" + above + ", " + lowMemberAt[i] + ")"
                    + "; сильнейший пустой " + highEmpty[i] + " (" + (below >= 0 ? "-" + below : "+" + (-below))
                    + ", " + highEmptyAt[i] + "); отвергает " + rejects[i] + " из " + emptyRows);

                TestKit.Ok(above >= memberKeeps[i], what[i] + ": участники выше порога на >= "
                    + memberKeeps[i] + " (слабейший: " + lowMemberAt[i] + ")");

                if (emptyKeeps[i] > 0)
                    TestKit.Ok(below >= emptyKeeps[i], what[i] + ": пустые слоты ниже порога на >= "
                        + emptyKeeps[i] + " (сильнейший: " + highEmptyAt[i] + ")");
                else
                    TestKit.Ok(below < 0, what[i]
                        + ": этот признак классы НЕ разделяет - сильнейший пустой слот (" + highEmptyAt[i]
                        + ") проходит порог на " + (-below) + ", хотя " + rejects[i] + " из " + emptyRows
                        + " он отвергает; снизу порог держит синтетика (f) теста 2, а не эти кадры."
                        + " Если на новых кадрах он начнёт разделять - перенести его в измеренную группу");
            }

            Console.WriteLine("      слабее всех отвергнут:  " + worst + ", с запасом " + weakestReject);
            TestKit.Ok(weakestReject >= 1000, "а каждый пустой слот отвергнут с запасом >= 1000");
        }

        private static byte[] Cut(byte[] src, int sw, int sh, int x, int y, int w, int h)
        {
            byte[] c = new byte[w * h];
            for (int ry = 0; ry < h; ry++)
                for (int rx = 0; rx < w; rx++)
                {
                    int bx = x + rx, by = y + ry;
                    c[ry * w + rx] = (bx < 0 || by < 0 || bx >= sw || by >= sh) ? (byte)0 : src[by * sw + bx];
                }
            return c;
        }

        private static string DataDir([System.Runtime.CompilerServices.CallerFilePath] string here = "")
        {
            return Path.Combine(Path.GetDirectoryName(here), "data");
        }

        // 8 -----------------------------------------------------------------
        // Our own overlay draws a strip over the same corner, and it reads as
        // words in the name column. Without a portrait under them they are
        // nobody - whatever the reader makes of them.
        private static void TheOverlayStripIsNotAMember()
        {
            PanelEyes e = PanelEyes.Panel();
            e.Ink(PartyRows.NameX, 300, PartyRows.GrabY0, PartyRows.GrabY0 + 1, 200);   // above row 0
            for (int k = 0; k < PartyRows.SlotCount; k++)
            {
                int t = PartyRows.SlotTop(k, 1080);
                e.NameInk(t, 98, 240);
                e.Says(t, "Runner1");
            }

            RowsReading r = PartyRows.Read(e, 1920, 1080, true, When);
            TestKit.Eq(r.Seen, RowsSeen.None, "полоска оверлея - не пати");
            TestKit.Eq(r.Members, 0, "и ни одного участника");
            TestKit.Ok(r.Find("Runner1") == null, "и бегуна там нет");
            TestKit.Eq(r.Others("Runner1"), 0, "и чужих тоже");
        }

        // 9 -----------------------------------------------------------------
        // A note goes to the journal, and a journal is quoted in reports. A
        // refusal note from GameEyes.ReadLine is the reason PLUS the text the
        // reader made of the rectangle - and that rectangle is somebody's
        // name. The row keeps the reason and a character count, the way the
        // "read, but it is not a nick" branch beside it already does, and
        // carries nothing in quotes.
        private static void TheNoteNeverCarriesTheNameItRead()
        {
            PanelEyes e = PanelEyes.Panel();
            int t = PartyRows.SlotTop(0, 1080);
            e.Portrait(t, true, true, true);
            e.NameInk(t, 98, 240);
            e.Refuses(t, "низкая уверенность (прочитано \"Buyer_2\")");

            RowsReading r = PartyRows.Read(e, 1920, 1080, true, When);
            TestKit.Eq(r.Members, 1, "рамка на месте - участник есть");
            TestKit.Ok(r.Rows[0].Name == null, "но имя не прочиталось");

            string note = r.Rows[0].Note;
            TestKit.Ok(note.IndexOf("Buyer_2", StringComparison.Ordinal) < 0,
                       "и прочитанного ника в заметке нет");
            TestKit.Ok(note.IndexOf('"') < 0, "и ничего в кавычках не осталось");
            TestKit.Ok(note.IndexOf("низкая уверенность", StringComparison.Ordinal) >= 0,
                       "причина отказа при этом сохранена");
            TestKit.Ok(note.IndexOf("7 симв.", StringComparison.Ordinal) >= 0,
                       "а вместо текста - его длина: " + note);
        }

        // 10 ----------------------------------------------------------------
        // The panel does not always begin on the row it was measured on. The
        // program's own counter re-locks its grid against EVERY frame, and says
        // why: "the trial's own UI pushes the panel down by about half a row
        // compared with the hideout, and it can do that in the middle of a
        // round - a fixed anchor then lands between two frames" (PartyPanel,
        // by Count). The owner's business is those trials.
        //
        // A fixed grid is blind there, and blind in the worst way: a panel 3 px
        // low reads as None - "a readable panel with nobody on it" - so the
        // watch never arms, two readings 7 s apart either side of a move flip
        // the check back to Watching, and a move after the commit ends the run
        // with the round already held. Nothing in the answer says "the panel is
        // not where I expect it".
        //
        // So the grid is SEARCHED: ONE offset for the whole panel, the one that
        // explains the longest LEADING run of framed slots, and the measured
        // row wins every tie - which is why the saved frames read exactly as
        // they did before (test 6 pins their offset at 0).
        private static void APanelPushedDownIsStillRead()
        {
            // A full party 3 px low - the offset the review measured the old
            // reader going blind at on the owner's own frames. A painted frame
            // line is ONE row, so its step reads on both sides of it and these
            // 3 px are still inside the +-2 window; the grid therefore does not
            // have to move here, and must not, because the measured row keeping
            // every tie is what leaves his frames reading as they did. What is
            // pinned is the answer: the party, and all five of it.
            RowsReading three = PartyRows.Read(Shifted(3, 5), 1920, 1080, false, When);
            TestKit.Eq(three.Seen, RowsSeen.Rows, "панель на 3 px ниже - это пати, а не None");
            TestKit.Eq(three.Members, 5, "и полная пати видна полностью");

            // Past the frame window the grid itself has to move, and the name
            // box and the right-click have to move with it.
            int[] shifts = new int[] { 8, 20, PartyRows.SearchDown };
            for (int i = 0; i < shifts.Length; i++)
            {
                int dy = shifts[i];
                string tag = "панель ниже на " + dy + " px";
                PanelEyes e = Shifted(dy, 2);

                RowsReading r = PartyRows.Read(e, 1920, 1080, true, When);
                TestKit.Eq(r.Seen, RowsSeen.Rows, tag + " - это всё ещё пати");
                TestKit.Eq(r.Members, 2, tag + ": участников");
                TestKit.Ok(Math.Abs(r.LockedDy - dy) <= PartyRows.TopWindow,
                           tag + ": сдвиг назван (" + r.LockedDy + ")");
                TestKit.Ok(r.Why.IndexOf(r.LockedDy.ToString(), StringComparison.Ordinal) >= 0,
                           tag + ": и сдвиг попал в причину - " + r.Why);
                if (r.Members == 2)
                {
                    TestKit.Ok(Math.Abs(r.Rows[0].ClickY
                               - (PartyRows.SlotTop(0, 1080) + dy + PartyRows.PortraitDy))
                               <= PartyRows.TopWindow,
                               tag + ": правый клик идёт за панелью (y " + r.Rows[0].ClickY + ")");
                    TestKit.Ok(Math.Abs(r.Rows[1].ClickY
                               - (PartyRows.SlotTop(1, 1080) + dy + PartyRows.PortraitDy))
                               <= PartyRows.TopWindow,
                               tag + ": и во втором слоте тоже (y " + r.Rows[1].ClickY + ")");
                }
                PartyRow runner = r.Find("Runner1");
                TestKit.Ok(runner != null && runner.Slot == 0, tag + ": бегун найден в своём слоте");
                TestKit.Ok(r.AllNamed, tag + ": и оба имени прочитаны");
            }

            // The measured row still wins: an unshifted panel locks on 0 and
            // reads exactly as it did before the search existed.
            RowsReading home = PartyRows.Read(Shifted(0, 2), 1920, 1080, true, When);
            TestKit.Eq(home.Members, 2, "панель на измеренной строке: участников");
            TestKit.Eq(home.LockedDy, 0, "и сдвига у неё нет");

            // The honest edge of the band. Below it the answer goes back to the
            // old blindness - never a wrong count, which is the only direction
            // this reader is allowed to be wrong in. How far the panel really
            // travels is HIS measurement to make; widening this band on a guess
            // is how the Social panel or the chat window becomes a party.
            RowsReading far = PartyRows.Read(Shifted(PartyRows.SearchDown + 5, 2),
                                             1920, 1080, true, When);
            TestKit.Eq(far.Seen, RowsSeen.None, "дальше полосы поиска панель не читается");
            TestKit.Eq(far.Members, 0, "и никого лишнего там не насчитали");
        }

        // A painted panel of `members` framed and named rows, the whole stack
        // pushed `dy` rows down. The fake reader answers for every rectangle
        // the search may settle on: the lock is only as precise as the frame
        // window around the line it found.
        private static PanelEyes Shifted(int dy, int members)
        {
            PanelEyes e = PanelEyes.Panel();
            for (int k = 0; k < members; k++)
            {
                int t = PartyRows.SlotTop(k, 1080) + dy;
                e.Portrait(t, true, true, true);
                e.NameInk(t, 98, 170);
                for (int d = -PartyRows.TopWindow; d <= PartyRows.TopWindow; d++)
                    e.Says(t + d, k == 0 ? "Runner1" : "Buyer" + k);
            }
            return e;
        }
    }
}
