using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // The drawing layer's three defects, each pinned by a test that fails on the
    // code as it was: fonts handed out fresh per access (read inside OnPaint),
    // a weight asked for by family name that collapsed to regular when the family
    // was missing, and a monospace face chosen by the multiline flag.
    internal static class ThemeTests
    {
        private static object F(object o, string name)
        {
            FieldInfo fi = o.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null) throw new Exception("no field " + name);
            return fi.GetValue(o);
        }

        public static void RunAll()
        {
            TestKit.Suite("Theme");
            FontsAreCached();
            AThemeSwitchKeepsTheFontsAlive();
            DisposingAControlDoesNotKillTheCache();
            MissingWeightFallsBackToBold();
            TheLiveWeightsAreNeverSilentlyRegular();
            EveryRoleRunsOnABundledFace();
            GdiAndGdiPlusAgreeOnTheFace();
            CyrillicComesFromTheFaceItself();
            MediumIsActuallyHeavierThanBody();
            MonospaceIsIndependentOfMultiline();
            TheRealCallSitesGetTheRightFace();
        }

        // Defect 1. The properties used to `return new Font(...)`, so every repaint
        // built five more - this is the assertion that fails on the old code.
        private static void FontsAreCached()
        {
            TestKit.Ok(object.ReferenceEquals(Theme.FontSm, Theme.FontSm), "FontSm is the same instance twice");
            TestKit.Ok(object.ReferenceEquals(Theme.FontSmMedium, Theme.FontSmMedium), "FontSmMedium is the same instance twice");
            TestKit.Ok(object.ReferenceEquals(Theme.FontXs, Theme.FontXs), "FontXs is the same instance twice");
            TestKit.Ok(object.ReferenceEquals(Theme.FontTitle, Theme.FontTitle), "FontTitle is the same instance twice");
            TestKit.Ok(object.ReferenceEquals(Theme.FontMono, Theme.FontMono), "FontMono is the same instance twice");

            // 500 "repaints" worth of reads must not build anything new.
            Font first = Theme.FontSm;
            bool stable = true;
            for (int i = 0; i < 500; i++) if (!object.ReferenceEquals(Theme.FontSm, first)) stable = false;
            TestKit.Ok(stable, "500 reads of FontSm return one instance");
            TestKit.Ok(Usable(Theme.FontSm), "the cached FontSm still measures text");
        }

        // The cache is palette-independent on purpose, so the Light/Dark toggle -
        // which rebuilds every control - must hand the rebuilt UI live fonts.
        private static void AThemeSwitchKeepsTheFontsAlive()
        {
            Palette saved = Theme.P;
            try
            {
                Theme.P = Palette.Dark();
                Font darkSm = Theme.FontSm;
                Font darkMedium = Theme.FontSmMedium;

                Theme.P = Palette.Light();
                TestKit.Ok(object.ReferenceEquals(Theme.FontSm, darkSm), "a theme switch hands out the same FontSm");
                TestKit.Ok(object.ReferenceEquals(Theme.FontSmMedium, darkMedium), "a theme switch hands out the same FontSmMedium");
                TestKit.Ok(Usable(Theme.FontSm), "FontSm is not disposed after a theme switch");
                TestKit.Ok(Usable(Theme.FontSmMedium), "FontSmMedium is not disposed after a theme switch");
                TestKit.Ok(Usable(Theme.FontTitle), "FontTitle is not disposed after a theme switch");
                TestKit.Ok(Usable(Theme.FontMono), "FontMono is not disposed after a theme switch");

                // A control built after the switch paints with a live font.
                using (var b = new ShadButton())
                    TestKit.Ok(Usable(b.Font), "a control built after the switch has a live font");
            }
            finally { Theme.P = saved; }
        }

        // A Font in a static cache must outlive the controls it was handed to.
        private static void DisposingAControlDoesNotKillTheCache()
        {
            Font medium = Theme.FontSmMedium;
            Font sm = Theme.FontSm;
            Font mono = Theme.FontMono;

            var button = new ShadButton();
            var tabs = new ShadTabs("a", "b");
            var prose = new ShadInput(true);
            var code = new ShadInput(true, true);
            button.Dispose();
            tabs.Dispose();
            prose.Dispose();
            code.Dispose();

            TestKit.Ok(Usable(medium), "FontSmMedium survives disposing a button and the tabs");
            TestKit.Ok(Usable(sm), "FontSm survives disposing an input");
            TestKit.Ok(Usable(mono), "FontMono survives disposing a code input");
            TestKit.Ok(object.ReferenceEquals(Theme.FontSmMedium, medium), "the cache still holds the same FontSmMedium");
        }

        // Defect 2. Asking for "Geist Medium" on a machine without it used to give
        // plain Segoe UI and no warning, so the emphasis just disappeared.
        private static void MissingWeightFallsBackToBold()
        {
            string family;
            FontStyle style;

            Theme.ResolveWeight(new[] { "Geist Medium", "Inter Medium" }, "Segoe UI",
                                delegate { return false; }, out family, out style);
            TestKit.Eq(family, "Segoe UI", "no weight family -> the body family");
            TestKit.Eq(style, FontStyle.Bold, "no weight family -> Bold, not Regular");

            Theme.ResolveWeight(new[] { "Geist Medium", "Inter Medium" }, "Segoe UI",
                                delegate(string n) { return n == "Geist Medium"; }, out family, out style);
            TestKit.Eq(family, "Geist Medium", "the first installed weight family wins");
            TestKit.Eq(style, FontStyle.Regular, "a real weight family needs no Bold");

            Theme.ResolveWeight(new[] { "Geist Medium", "Inter Medium" }, "Segoe UI",
                                delegate(string n) { return n == "Inter Medium"; }, out family, out style);
            TestKit.Eq(family, "Inter Medium", "the second candidate is tried too");
            TestKit.Eq(style, FontStyle.Regular, "the second candidate needs no Bold");

            Theme.ResolveWeight(null, "Inter", delegate { return true; }, out family, out style);
            TestKit.Eq(family, "Inter", "no candidates at all -> the body family");
            TestKit.Eq(style, FontStyle.Bold, "no candidates at all -> Bold");
        }

        // Whatever is installed on THIS machine, a weight font must differ from the
        // body font: either a real weight family, or the body family in Bold.
        private static void TheLiveWeightsAreNeverSilentlyRegular()
        {
            TestKit.Ok(Distinct(Theme.FontSmMedium, Theme.FontSm),
                "FontSmMedium is not plain regular body ["
                + Theme.FontSmMedium.FontFamily.Name + " / " + Theme.FontSmMedium.Style + "]");
            TestKit.Ok(Distinct(Theme.FontTitle, Theme.FontSm),
                "FontTitle is not plain regular body ["
                + Theme.FontTitle.FontFamily.Name + " / " + Theme.FontTitle.Style + "]");
        }

        // Either the family IS a weight ("Geist Medium") or the style says the weight
        // out loud. A different family at regular weight is the silent collapse.
        private static bool Distinct(Font weight, Font body)
        {
            string name = weight.FontFamily.Name;
            bool weightFamily = name.IndexOf("Medium", StringComparison.OrdinalIgnoreCase) >= 0
                             || name.IndexOf("Semib", StringComparison.OrdinalIgnoreCase) >= 0
                             || name.IndexOf("Bold", StringComparison.OrdinalIgnoreCase) >= 0;
            return weightFamily || (weight.Style & FontStyle.Bold) == FontStyle.Bold;
        }

        // Defect 3. Multiline said "this is code", so the Russian message pool came
        // out in a monospace face.
        private static void MonospaceIsIndependentOfMultiline()
        {
            using (var prose = new ShadInput(true))
            {
                TestKit.Ok(prose.Inner.Multiline, "a prose pane is still multiline");
                TestKit.Ok(!prose.Monospace, "a prose pane is not monospace");
                TestKit.Ok(object.ReferenceEquals(prose.Inner.Font, Theme.FontSm), "a prose pane gets the body font");
            }
            using (var code = new ShadInput(true, true))
            {
                TestKit.Ok(code.Inner.Multiline, "a code pane is multiline");
                TestKit.Ok(code.Monospace, "a code pane is monospace");
                TestKit.Ok(object.ReferenceEquals(code.Inner.Font, Theme.FontMono), "a code pane gets the mono font");
            }
            using (var line = new ShadInput(false))
            {
                TestKit.Ok(!line.Inner.Multiline, "a single-line field is not multiline");
                TestKit.Ok(object.ReferenceEquals(line.Inner.Font, Theme.FontSm), "a single-line field keeps the body font");
            }
            using (var monoLine = new ShadInput(false, true))
            {
                TestKit.Ok(!monoLine.Inner.Multiline, "monospace does not imply multiline");
                TestKit.Ok(object.ReferenceEquals(monoLine.Inner.Font, Theme.FontMono), "a single-line command field is monospace");
            }
        }

        // The wiring itself: the boxes on the real form, not just the constructor.
        private static void TheRealCallSitesGetTheRightFace()
        {
            Form f = null;
            try
            {
                f = (Form)Activator.CreateInstance(typeof(MainForm), true);

                Prose(f, "inpMessage", "the message pool");
                Prose(f, "inpIgnore", "the ignore list");
                Prose(f, "inpQueue", "the queue pane");
                Code(f, "inpSteps", "the step/delay editor");
                Code(f, "inpMacroSteps", "the macro step editor");
                Code(f, "inpDecisions", "the decision log");
            }
            finally { if (f != null) f.Dispose(); }
        }

        private static void Prose(Form f, string field, string what)
        {
            var box = (ShadInput)F(f, field);
            TestKit.Check(!box.Monospace && object.ReferenceEquals(box.Inner.Font, Theme.FontSm),
                what + " renders in the body font", box.Inner.Font.FontFamily.Name);
        }

        private static void Code(Form f, string field, string what)
        {
            var box = (ShadInput)F(f, field);
            TestKit.Check(box.Monospace && object.ReferenceEquals(box.Inner.Font, Theme.FontMono),
                what + " stays monospace", box.Inner.Font.FontFamily.Name);
        }

        // ---- Defect 4: the app never actually ran on the fonts it ships. ------------
        //
        // Theme registered the bundled .ttf files with AddFontResourceEx (GDI) and then
        // probed for them by constructing a GDI+ Font. GDI+ cannot see a privately
        // registered GDI font, so the probe said "missing" for every bundled family and
        // the whole UI silently fell back to Segoe UI, with FontStyle.Bold standing in
        // for both the medium and the semibold weight. These four tests fail on that
        // code: they pin the family per role, check GDI and GDI+ agree, and check the
        // Russian captions come out of the face itself rather than a substitute.

        // The roles, and the family each one must land on. Expected names, not "not
        // Segoe UI": a fallback that happened to be pretty would still be a bug.
        private static readonly string[,] Roles = {
            { "body   FontSm",       "Inter"           },
            { "medium FontSmMedium", "Inter Medium"    },
            { "small  FontXs",       "Inter"           },
            { "title  FontTitle",    "Inter SemiBold"  },
            { "mono   FontMono",     "JetBrains Mono"  },
        };

        private static Font RoleFont(int i)
        {
            switch (i)
            {
                case 0: return Theme.FontSm;
                case 1: return Theme.FontSmMedium;
                case 2: return Theme.FontXs;
                case 3: return Theme.FontTitle;
                default: return Theme.FontMono;
            }
        }

        // None of these families is installed on a normal machine, so landing on one
        // proves the bundled files were loaded and the probe reported the truth.
        private static void EveryRoleRunsOnABundledFace()
        {
            for (int i = 0; i < Roles.GetLength(0); i++)
            {
                string what = Roles[i, 0], want = Roles[i, 1];
                Font f = RoleFont(i);
                TestKit.Check(f.FontFamily.Name == want,
                    what + " resolves to " + want, f.FontFamily.Name);
                TestKit.Ok(Theme.IsBundled(f.FontFamily.Name),
                    what + " came out of fonts\\, not off the machine [" + f.FontFamily.Name + "]");
            }
            TestKit.Ok(!Theme.IsBundled("Segoe UI"), "Segoe UI is not one of ours");
            TestKit.Ok(!Theme.IsBundled("Consolas"), "Consolas is not one of ours");
        }

        // The failure being fixed was two mechanisms disagreeing. GDI+ owns
        // Font.FontFamily.Name and Graphics.DrawString; GDI owns TextRenderer and every
        // WinForms control. Ask GDI, through a DC, which face it really selected.
        private static void GdiAndGdiPlusAgreeOnTheFace()
        {
            for (int i = 0; i < Roles.GetLength(0); i++)
            {
                Font f = RoleFont(i);
                string gdi = GdiFaceOf(f);
                TestKit.Check(string.Equals(gdi, f.FontFamily.Name, StringComparison.OrdinalIgnoreCase),
                    Roles[i, 0] + ": GDI selects the same face GDI+ reports",
                    "GDI=" + gdi + " GDI+=" + f.FontFamily.Name);
            }
        }

        // The app's UI is Russian. If a face has no Cyrillic, Windows substitutes it
        // glyph by glyph and the line comes out half in one typeface and half in
        // another. GetGlyphIndices with GGI_MARK_NONEXISTING_GLYPHS answers this
        // directly: 0xFFFF means the SELECTED face does not have that character.
        private static void CyrillicComesFromTheFaceItself()
        {
            string[] captions = {
                "Сбросить счётчики",
                "Название слота",
                "ПУЛ СООБЩЕНИЙ",
                "Здесь появятся решения по входящим сообщениям",
                "Дублировать",
            };

            for (int i = 0; i < Roles.GetLength(0); i++)
            {
                Font f = RoleFont(i);
                int missing = 0;
                string worst = "";
                foreach (string s in captions)
                {
                    int m = MissingGlyphs(f, s);
                    if (m > 0 && worst.Length == 0) worst = s;
                    missing += m;
                }
                TestKit.Check(missing == 0,
                    Roles[i, 0] + " draws the Russian captions from its own glyphs",
                    missing == 0 ? f.FontFamily.Name : missing + " substituted in \"" + worst + "\"");
            }
        }

        // "Medium" must be visible. Same string, same size, more ink on the page -
        // this is what collapsed silently when the weight family was not found.
        private static void MediumIsActuallyHeavierThanBody()
        {
            const string s = "Дублировать Reset";
            double bodyInk = Ink(Theme.FontSm, s);
            double mediumInk = Ink(Theme.FontSmMedium, s);
            double titleInk = Ink(Theme.FontTitle, s);

            TestKit.Ok(bodyInk > 0, "the body font puts ink on the page");
            TestKit.Check(mediumInk > bodyInk * 1.05,
                "FontSmMedium is visibly heavier than FontSm at the same size",
                "body=" + (int)bodyInk + " medium=" + (int)mediumInk);
            // FontTitle is both larger and heavier, so it must clear the body easily.
            TestKit.Check(titleInk > mediumInk,
                "FontTitle is heavier still", "medium=" + (int)mediumInk + " title=" + (int)titleInk);
        }

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetTextFaceW(IntPtr hdc, int count, System.Text.StringBuilder face);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetGlyphIndicesW(IntPtr hdc, string text, int count,
                                                   [Out] ushort[] indices, uint flags);
        private const uint GGI_MARK_NONEXISTING_GLYPHS = 1;

        // Runs `probe` with `font` selected into a real device context, the way GDI
        // sees it when TextRenderer draws.
        private static T WithGdiFont<T>(Font font, Func<IntPtr, T> probe)
        {
            using (var bmp = new Bitmap(8, 8))
            using (var g = Graphics.FromImage(bmp))
            {
                IntPtr hdc = g.GetHdc();
                IntPtr hfont = font.ToHfont();
                IntPtr prev = SelectObject(hdc, hfont);
                try { return probe(hdc); }
                finally
                {
                    SelectObject(hdc, prev);
                    DeleteObject(hfont);
                    g.ReleaseHdc(hdc);
                }
            }
        }

        private static string GdiFaceOf(Font font)
        {
            return WithGdiFont(font, delegate(IntPtr hdc)
            {
                var sb = new System.Text.StringBuilder(64);
                GetTextFaceW(hdc, sb.Capacity, sb);
                return sb.ToString();
            });
        }

        private static int MissingGlyphs(Font font, string text)
        {
            return WithGdiFont(font, delegate(IntPtr hdc)
            {
                var gi = new ushort[text.Length];
                int n = GetGlyphIndicesW(hdc, text, text.Length, gi, GGI_MARK_NONEXISTING_GLYPHS);
                if (n == -1) return text.Length;   // GDI_ERROR - treat as all missing
                int missing = 0;
                for (int i = 0; i < text.Length; i++)
                    if (text[i] != ' ' && gi[i] == 0xFFFF) missing++;
                return missing;
            });
        }

        // Total luminance of white text on black: a direct measure of stroke weight.
        private static double Ink(Font font, string text)
        {
            Size sz = TextRenderer.MeasureText(text, font);
            using (var bmp = new Bitmap(Math.Max(1, sz.Width + 8), Math.Max(1, sz.Height + 8)))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Black);
                    TextRenderer.DrawText(g, text, font, new Point(4, 4), Color.White);
                }
                double sum = 0;
                for (int y = 0; y < bmp.Height; y++)
                    for (int x = 0; x < bmp.Width; x++)
                        sum += bmp.GetPixel(x, y).R;
                return sum;
            }
        }

        // A disposed Font throws from anything that touches its handle.
        private static bool Usable(Font font)
        {
            try
            {
                using (var bmp = new Bitmap(8, 8))
                using (var g = Graphics.FromImage(bmp))
                    return TextRenderer.MeasureText(g, "Ag", font).Width > 0;
            }
            catch (ArgumentException) { return false; }
            catch (ObjectDisposedException) { return false; }
        }
    }
}
