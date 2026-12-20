using System;
using System.Drawing;
using System.Reflection;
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
