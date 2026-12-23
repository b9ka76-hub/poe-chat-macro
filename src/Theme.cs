// Design tokens: docs/REDESIGN.md section 4.
//
// One palette (decision D3 removed the light theme). Ground ... OnLive are the redesign tokens and
// the only colours new code may name. The shadcn-era fields (Background, Primary, Success, ...) are
// still read by the kit and by the engine's unshown status labels, so Dark() maps each of them onto a token:
// whatever still paints through an old name already paints in the redesign's colours, and there is
// no accent, no indigo, no green and no red left to leak.
//
// Type (decision D5): IBM Plex Sans for text, Martian Mono for digits, both bundled in fonts\ with
// their OFL texts and resolved by the family names the files really register under.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed class Palette
    {
        // ---- legacy names: each is one of the tokens below (see Dark()). New code does not use them.
        public Color Background;
        public Color Foreground;
        public Color Card;
        public Color CardForeground;
        public Color Primary;
        public Color PrimaryForeground;
        public Color PrimaryHover;
        public Color Secondary;
        public Color SecondaryForeground;
        public Color SecondaryHover;
        public Color Muted;
        public Color MutedForeground;
        public Color Border;
        public Color Input;
        public Color Ring;
        public Color Destructive;
        public Color DestructiveSubtle;
        public Color Accent;
        public Color Success;

        // ---- redesign tokens: docs/REDESIGN.md section 4.1. New code uses ONLY these.
        // There is one palette; these do not change between Light() and Dark().
        public Color Ground = Hex("#0C0B0A");     // the only background
        public Color Well = Hex("#131110");       // recessed: things you type into, list panes
        public Color Raised = Hex("#1A1713");     // the armed lever, the active segment or chip, a ticked box
        public Color Line = Hex("#26221C");       // 1 px strokes and dividers
        public Color LineHi = Hex("#3D362C");     // the stroke of something you can press
        public Color Ink = Hex("#C8C8C8");        // text: PoE's own Normal-item colour
        public Color Hi = Hex("#E4E1DA");         // the one row in a list that wants a second look
        public Color Dim = Hex("#857F74");        // labels, units, the past
        public Color Faint = Hex("#5C574F");      // disabled, placeholders, time stamps
        public Color Ledger = Hex("#AA9E82");     // digits only: PoE currency tan
        public Color LedgerLo = Hex("#87785A");   // channels already visited in the sweep
        public Color Live = Hex("#F0C896");       // happening right now - never while stopped
        public Color Await = Hex("#FFFF77");      // a person is waiting for you (PoE Rare yellow)
        public Color Fault = Hex("#D2693C");      // broken, while it is broken
        public Color OnLive = Hex("#1B1611");     // text on the lit lever

        // There is one palette. Light() stays because callers still ask for it by name (the settings
        // load, ToggleTheme, the theme tests); it hands back exactly what Dark() does.
        public static Palette Light()
        {
            return Dark();
        }

        // The legacy names, each pointed at a token. Section 4.2: there is no accent and no
        // "primary" fill (Primary, Accent -> Raised), hover is a stroke step (the *Hover names ->
        // LineHi), there is no red (Destructive -> Fault, the broken-state colour; its subtle fill
        // -> Raised), and the old green only ever said "running" or "party full" (lblState,
        // lblParty), which is exactly what Live says.
        public static Palette Dark()
        {
            Palette p = new Palette();
            p.Background = p.Ground;
            p.Foreground = p.Ink;
            p.Card = p.Well;
            p.CardForeground = p.Ink;
            p.Primary = p.Raised;
            p.PrimaryForeground = p.Ink;
            p.PrimaryHover = p.LineHi;
            p.Secondary = p.Raised;
            p.SecondaryForeground = p.Ink;
            p.SecondaryHover = p.LineHi;
            p.Muted = p.Well;
            p.MutedForeground = p.Dim;
            p.Border = p.Line;
            p.Input = p.Well;
            p.Ring = p.LineHi;
            p.Destructive = p.Fault;
            p.DestructiveSubtle = p.Raised;
            p.Accent = p.Raised;
            p.Success = p.Live;
            return p;
        }

        private static Color Hex(string s)
        {
            s = s.TrimStart('#');
            return Color.FromArgb(
                int.Parse(s.Substring(0, 2), System.Globalization.NumberStyles.HexNumber),
                int.Parse(s.Substring(2, 2), System.Globalization.NumberStyles.HexNumber),
                int.Parse(s.Substring(4, 2), System.Globalization.NumberStyles.HexNumber));
        }
    }

    internal static class Theme
    {
        // Spacing / sizing tokens from the kit.
        public const int RadiusLg = 10;
        public const int RadiusMd = 8;
        public const int RadiusSm = 6;
        public const int ControlHeight = 32;
        public const int ControlHeightLg = 36;
        public const int BorderWidth = 1;

        public static Palette P = Palette.Dark();

        // TWO mechanisms draw text in this app and they see different font worlds:
        //   * GDI   - TextRenderer (Theme.DrawText, and every WinForms control's own
        //             painting). Sees only faces registered with AddFontResourceEx.
        //   * GDI+  - Graphics.DrawString, and `new Font("name", ...)` family lookup.
        //             Sees only installed faces plus a PrivateFontCollection's own.
        //
        // The old code did the GDI half (AddFontResourceEx with FR_PRIVATE) and then
        // asked GDI+ whether the family existed. GDI+ cannot see a privately registered
        // GDI font, so the probe answered "no" for every bundled family and the whole
        // app silently fell back to Segoe UI with FontStyle.Bold standing in for both
        // weights. Nobody has ever run this program on the fonts it ships.
        //
        // So: register BOTH ways, and probe the PrivateFontCollection - the one that
        // decides what GDI+ can render - rather than a third, disagreeing mechanism.
        // Fonts are built from the collection's FontFamily so GDI+ renders them, and
        // AddFontResourceEx makes GDI resolve the same face name for TextRenderer.
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern int AddFontResourceExW(string file, uint flags, IntPtr reserved);

        private const uint FR_PRIVATE = 0x10;

        // Never disposed: a FontFamily taken from a PrivateFontCollection dies with it,
        // and the cached Fonts below hold those families for the life of the process.
        private static readonly PrivateFontCollection Bundled = new PrivateFontCollection();

        // The family each bundled file registers under: its name ID 1, which is what GDI's face
        // lookup and the collection both go by. Measured with GetTextFace and the files' own name
        // tables (poe-redesign/font-specimen/measurements.txt), because three of them are traps:
        //   * Plex abbreviates its weight families. "IBM Plex Sans Medium" does not exist; asked
        //     for, it misses, and the fallback below then has GDI embolden the Regular file - a
        //     fake weight that looks nearly right.
        //   * MartianMono-CnBd.ttf is not a family of its own but the Bold style of "Martian Mono
        //     Cn Rg" (style-linked). Asked for at FontStyle.Regular that name silently draws the
        //     Regular file; the bold digits are "Martian Mono Cn Rg" + FontStyle.Bold.
        //   * MartianMono-NrBd.ttf is "Martian Mono Nr Rg" + FontStyle.Bold the same way, and it
        //     is the only Nr file shipped, so that family exists only in Bold.
        private const string PlexSans = "IBM Plex Sans";
        private const string PlexSansMedium = "IBM Plex Sans Medm";
        private const string PlexSansSemiBold = "IBM Plex Sans SmBld";
        private const string MartianCn = "Martian Mono Cn Rg";        // Regular, and Bold by style link
        private const string MartianCnMedium = "Martian Mono Cn Md";
        private const string MartianNr = "Martian Mono Nr Rg";        // Bold only

        // FontDir's probe for "this folder holds our fonts". It must name a file that ships today:
        // pointed at a file that is gone, every face silently falls back to Segoe UI.
        private const string FontSentinel = "IBMPlexSans-Regular.ttf";

        // What Register() settled on. The initial values are the no-fonts\ fallback.
        private static string body = "Segoe UI";
        private static string bodyMedium = "Segoe UI";
        private static FontStyle bodyMediumStyle = FontStyle.Bold;
        private static string bodySemi = "Segoe UI";
        private static FontStyle bodySemiStyle = FontStyle.Bold;
        private static string mono = "Consolas";
        private static string monoMedium = "Consolas";
        private static FontStyle monoMediumStyle = FontStyle.Bold;
        private static string monoWide = "Consolas";                   // always asked for in Bold

        static Theme() { Register(); }

        // Asking for a weight by FAMILY NAME ("IBM Plex Sans Medm") silently hands back the
        // plain weight when that family is not there, so emphasis just vanishes.
        // Pick the first available weight family; if none is there, say the weight with
        // FontStyle.Bold on the family we do have. Pure and static so it is testable
        // without uninstalling fonts: `have` is the family probe.
        public static void ResolveWeight(string[] candidates, string fallback,
                                         Func<string, bool> have,
                                         out string family, out FontStyle style)
        {
            if (candidates != null)
            {
                for (int i = 0; i < candidates.Length; i++)
                {
                    if (candidates[i] == null || candidates[i].Length == 0) continue;
                    if (have(candidates[i]))
                    {
                        family = candidates[i];
                        style = FontStyle.Regular;   // the family IS the weight
                        return;
                    }
                }
            }
            family = fallback;
            style = FontStyle.Bold;                  // explicit, visible fallback
        }

        // Where the .ttf files are. Beside the exe when shipped; the test suites compile
        // to %TEMP%, so fall back to the source tree the file was compiled from, which
        // is the only way a TEMP-built test can see the fonts it is asserting about.
        private static string FontDir([CallerFilePath] string self = null)
        {
            string beside = Path.Combine(
                Path.GetDirectoryName(Application.ExecutablePath) ?? ".", "fonts");
            if (File.Exists(Path.Combine(beside, FontSentinel))) return beside;

            if (!string.IsNullOrEmpty(self))
            {
                string src = Path.GetDirectoryName(self);              // ...\src
                string root = src == null ? null : Path.GetDirectoryName(src);
                if (!string.IsNullOrEmpty(root))
                {
                    string tree = Path.Combine(root, "fonts");
                    if (File.Exists(Path.Combine(tree, FontSentinel))) return tree;
                }
            }
            return beside;
        }

        private static void Register()
        {
            try
            {
                string dir = FontDir();
                if (Directory.Exists(dir))
                {
                    foreach (string file in Directory.GetFiles(dir, "*.ttf"))
                    {
                        // GDI, for TextRenderer and the WinForms controls.
                        AddFontResourceExW(file, FR_PRIVATE, IntPtr.Zero);
                        // GDI+, for Graphics.DrawString and for the family lookup below.
                        try { Bundled.AddFontFile(file); } catch { }
                    }
                }
            }
            catch { /* fall back to system fonts */ }

            // Every role names its family outright, so a stale file an older release left in
            // fonts\ (Inter, Geist, JetBrains Mono) is registered but never chosen.
            Func<string, bool> have = Have;

            // Text. Only real weight families go in the weight lists: "Segoe UI Variable Text"
            // is a regular weight, so using it as "medium" is the very collapse being avoided.
            body = Have(PlexSans) ? PlexSans
                 : Have("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
            ResolveWeight(new[] { PlexSansMedium }, body, have, out bodyMedium, out bodyMediumStyle);
            ResolveWeight(new[] { PlexSansSemiBold, "Segoe UI Variable Display Semib" }, body, have,
                          out bodySemi, out bodySemiStyle);

            // Digits. The bold weights are styles of the Regular families (see above), so they
            // need no names of their own: the roles ask for them with FontStyle.Bold.
            mono = Have(MartianCn) ? MartianCn : "Consolas";
            ResolveWeight(new[] { MartianCnMedium }, mono, have, out monoMedium, out monoMediumStyle);
            monoWide = Have(MartianNr) ? MartianNr : mono;
        }

        // True if `name` will really render under BOTH mechanisms: it is either a face
        // we bundled (registered into GDI and into the collection together) or a family
        // GDI+ already resolves to itself. The old version only asked GDI+, which cannot
        // see a privately registered GDI font, so it said "no" to everything we ship.
        private static bool Have(string name)
        {
            if (IsBundled(name)) return true;
            try
            {
                using (var f = new Font(name, 9f))
                    return string.Equals(f.FontFamily.Name, name, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        // Did this family come out of fonts\, rather than off the machine? The test for
        // "we are not silently on a system fallback" needs exactly this question.
        public static bool IsBundled(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            FontFamily[] families = Bundled.Families;
            for (int i = 0; i < families.Length; i++)
                if (string.Equals(families[i].Name, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // The FontFamily to build a Font from. Taking it out of the collection is what
        // lets GDI+ draw the face; a Font built from the NAME alone would silently be
        // Microsoft Sans Serif, because GDI+ cannot resolve a private GDI registration.
        private static FontFamily Family(string name)
        {
            FontFamily[] families = Bundled.Families;
            for (int i = 0; i < families.Length; i++)
                if (string.Equals(families[i].Name, name, StringComparison.OrdinalIgnoreCase)) return families[i];
            try { return new FontFamily(name); }
            catch { return FontFamily.GenericSansSerif; }
        }

        private static Font Make(string family, float points, FontStyle style)
        {
            return new Font(Family(family), points, style, GraphicsUnit.Point);
        }

        // Sizes in points; TextRenderer draws -ceil(pt * 96 / 72) px: 8 -> 11, 9 -> 12, 9.5 -> 13,
        // 10.5 -> 14, 12 -> 16 (docs/REDESIGN.md section 4.3).
        //
        // These are CACHED, created once and handed out by reference. They used to
        // return `new Font(...)` per access, and OnPaint reads them on every repaint -
        // one leaked GDI font handle per repaint, in an app left running all day.
        //
        // Lifetime rules, which the rest of the drawing layer must respect:
        //   * the cache owns them for the life of the process and NEVER disposes them;
        //   * no control may dispose a font it got from here (WinForms' own
        //     Control.Dispose does not touch Control.Font, so assigning one is safe);
        //   * they do not depend on the palette, so a palette swap leaves them
        //     untouched - a rebuilt UI gets the same live instances, never a disposed one.
        // Lazy, not static readonly: the family names are only known after Register().
        // UI thread only; a race would at worst build one extra font, never a dead one.

        // ---- legacy roles: still read by the kit and the unshown status fields. Re-pointed at the
        // redesign faces so whatever is still built through them already looks right.
        private static Font fontSm, fontSmMedium, fontXs, fontTitle, fontMono;

        /// <summary>9 pt Plex Regular (was the 10.5 pt body).</summary>
        public static Font FontSm
        {
            get { return fontSm ?? (fontSm = Make(body, 9f, FontStyle.Regular)); }
        }
        /// <summary>9 pt Plex Medium.</summary>
        public static Font FontSmMedium
        {
            get { return fontSmMedium ?? (fontSmMedium = Make(bodyMedium, 9f, bodyMediumStyle)); }
        }
        /// <summary>8 pt Plex Medium: small text is drawn in Dim or Faint, which takes Medium.</summary>
        public static Font FontXs
        {
            get { return fontXs ?? (fontXs = Make(bodyMedium, 8f, bodyMediumStyle)); }
        }
        /// <summary>9.5 pt Plex SemiBold.</summary>
        public static Font FontTitle
        {
            get { return fontTitle ?? (fontTitle = Make(bodySemi, 9.5f, bodySemiStyle)); }
        }
        /// <summary>8 pt Martian Mono Cn Regular: the step editors and the decision text.</summary>
        public static Font FontMono
        {
            get { return fontMono ?? (fontMono = Make(mono, 8f, FontStyle.Regular)); }
        }

        // ---- redesign type roles: docs/REDESIGN.md section 4.3, as tools/mock/Mock.cs draws them.
        // New code uses ONLY these.
        private static Font fBody, fBodyMedium, fBodySemi, fSmall, fHead, fTab, fEditor, fState;
        private static Font fStamp, fDigits, fDigitsSmall, fDigitsBold, fParty, fBadge, fStripDigits;
        /// <summary>9 pt Regular: text in Ink.</summary>
        public static Font FontBody { get { return fBody ?? (fBody = Make(body, 9f, FontStyle.Regular)); } }
        /// <summary>9 pt Medium: labels, and ALL text drawn in Dim or Faint.</summary>
        public static Font FontBodyMedium { get { return fBodyMedium ?? (fBodyMedium = Make(bodyMedium, 9f, bodyMediumStyle)); } }
        /// <summary>9 pt SemiBold: emphasis inside body text, the active segment.</summary>
        public static Font FontBodySemi { get { return fBodySemi ?? (fBodySemi = Make(bodySemi, 9f, bodySemiStyle)); } }
        /// <summary>8 pt Medium: the status bar, key hints, the rail's second row.</summary>
        public static Font FontSmall { get { return fSmall ?? (fSmall = Make(bodyMedium, 8f, bodyMediumStyle)); } }
        /// <summary>9.5 pt SemiBold: section heads, the active tab, the app name.</summary>
        public static Font FontHead { get { return fHead ?? (fHead = Make(bodySemi, 9.5f, bodySemiStyle)); } }
        /// <summary>9.5 pt Medium: inactive tabs.</summary>
        public static Font FontTab { get { return fTab ?? (fTab = Make(bodyMedium, 9.5f, bodyMediumStyle)); } }
        /// <summary>9.5 pt Regular: the advert editor.</summary>
        public static Font FontEditor { get { return fEditor ?? (fEditor = Make(body, 9.5f, FontStyle.Regular)); } }
        /// <summary>10.5 pt SemiBold: the state word in the rail.</summary>
        public static Font FontState { get { return fState ?? (fState = Make(bodySemi, 10.5f, bodySemiStyle)); } }
        /// <summary>8 pt mono (Martian Mono Cn) Regular: time stamps and literal chat templates.</summary>
        public static Font FontStamp { get { return fStamp ?? (fStamp = Make(mono, 8f, FontStyle.Regular)); } }
        /// <summary>9 pt mono Medium: digits.</summary>
        public static Font FontDigits { get { return fDigits ?? (fDigits = Make(monoMedium, 9f, monoMediumStyle)); } }
        /// <summary>8 pt mono Medium: small digits (the rail's second row, the status bar).</summary>
        public static Font FontDigitsSmall { get { return fDigitsSmall ?? (fDigitsSmall = Make(monoMedium, 8f, monoMediumStyle)); } }
        /// <summary>9 pt mono Bold: the questions count. Bold is a style of the Regular family.</summary>
        public static Font FontDigitsBold { get { return fDigitsBold ?? (fDigitsBold = Make(mono, 9f, FontStyle.Bold)); } }
        /// <summary>8 pt mono Medium: the OVERLAY STRIP's digits, and nothing else yet.
        /// A point size is not an optical size. Rendered and measured on 2026-12-23: at 9 pt the mono
        /// face inks a capital 10 px and a figure 10 px, where the 9 pt body face inks both 8 - a
        /// quarter taller, which is why the strip's numbers shouted over its words and the line read
        /// as noise. At 8 pt the same figures ink 9 px and keep a 7 px advance, the body face's own,
        /// so the strip wraps exactly as before. The strip's emphasis is carried by colour and weight.
        /// The main window still pairs 9 pt mono with 9 pt body the old way (Bands, FeedList,
        /// Kit.ReadoutView - listed with their measurements in docs/overlay/HANDOFF.md section 9);
        /// that is a separate pass and his call, so this role stays the strip's.</summary>
        public static Font FontStripDigits { get { return fStripDigits ?? (fStripDigits = Make(monoMedium, 8f, monoMediumStyle)); } }
        /// <summary>12 pt mono wide (Martian Mono Nr) Bold: the party fraction in the rail.</summary>
        public static Font FontParty { get { return fParty ?? (fParty = Make(monoWide, 12f, FontStyle.Bold)); } }
        /// <summary>7.5 pt Medium: the "?" inside a help badge (Mock.cs Help()).</summary>
        public static Font FontBadge { get { return fBadge ?? (fBadge = Make(bodyMedium, 7.5f, bodyMediumStyle)); } }

        public static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            if (radius <= 0 || r.Width <= 0 || r.Height <= 0)
            {
                path.AddRectangle(r);
                return path;
            }
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRound(Graphics g, Rectangle r, int radius, Color fill)
        {
            using (var p = RoundRect(r, radius))
            using (var b = new SolidBrush(fill))
            {
                g.FillPath(b, p);
            }
        }

        public static void DrawRound(Graphics g, Rectangle r, int radius, Color stroke, int width)
        {
            var rr = new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1);
            using (var p = RoundRect(rr, radius))
            using (var pen = new Pen(stroke, width))
            {
                g.DrawPath(pen, p);
            }
        }

        // Centres on the measured glyph box. TextFormatFlags.VerticalCenter centres the
        // font line box including internal leading, which reads as "slightly too high".
        public static void DrawText(Graphics g, string text, Font font, Rectangle r,
                                    Color color, bool centerH)
        {
            const TextFormatFlags measure = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix
                                          | TextFormatFlags.SingleLine;
            Size sz = TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue), measure);
            int x = centerH ? r.X + (r.Width - sz.Width) / 2 : r.X;
            int y = r.Y + (int)Math.Round((r.Height - sz.Height) / 2.0);
            TextRenderer.DrawText(g, text, font, new Point(x, y), color, measure);
        }

        public static void Smooth(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        // Windows 11 rounded window corners + dark title bar for any OS-drawn chrome.
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        // There is one palette, so the OS-drawn chrome is always dark. `dark` is ignored on
        // purpose: the callers that still pass a theme flag must not be able to turn it light.
        public static void ApplyWindowChrome(Form form, bool dark)
        {
            try
            {
                int round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(form.Handle, 33, ref round, sizeof(int));
                int useDark = 1; // DWMWA_USE_IMMERSIVE_DARK_MODE
                DwmSetWindowAttribute(form.Handle, 20, ref useDark, sizeof(int));
            }
            catch { /* older Windows - no rounded corners, not fatal */ }
        }
    }
}
