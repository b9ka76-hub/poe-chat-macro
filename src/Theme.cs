// Design tokens.
//
// LIGHT values are measured from the linked shadcn/ui Figma kit
// (file HoZuEfLl9w9CxHItm1ELON, Button component, nodes 1872:3173 / 3166 / 3158 / 3127):
//   primary #171717, primary-foreground #fafafa, background #ffffff, foreground #0a0a0a,
//   border #e5e5e5 at 1px, secondary #f5f5f5, muted #f5f5f5, muted-foreground #737373,
//   destructive #e7000b, destructive-subtle #e7000b1a,
//   radius-lg 10px, radius-sm 6px, control height 32px, px-2.5 = 10px, gap-1 = 4px,
//   text sm 14px / line-height 20px / weight 500, text xs 12px / line-height 16px.
//
// DARK values are NOT pulled from the file - the kit's dark variable mode was not
// readable over this connection. They are the same neutral scale swapped end for end,
// which is how shadcn's dark theme is built. Treated as an approximation on purpose.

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

        public static Palette Light()
        {
            return new Palette
            {
                Background = Hex("#ffffff"),
                Foreground = Hex("#0a0a0a"),
                Card = Hex("#ffffff"),
                CardForeground = Hex("#0a0a0a"),
                Primary = Hex("#4f46e5"),
                PrimaryForeground = Hex("#ffffff"),
                PrimaryHover = Hex("#4338ca"),
                Secondary = Hex("#f5f5f5"),
                SecondaryForeground = Hex("#0a0a0a"),
                SecondaryHover = Hex("#ebebeb"),
                Muted = Hex("#f5f5f5"),
                MutedForeground = Hex("#737373"),
                Border = Hex("#e5e5e5"),
                Input = Hex("#ffffff"),
                Ring = Hex("#a1a1a1"),
                Destructive = Hex("#e7000b"),
                DestructiveSubtle = Hex("#fdeaeb"),
                Accent = Hex("#f5f5f5"),
                Success = Hex("#16a34a")
            };
        }

        public static Palette Dark()
        {
            return new Palette
            {
                Background = Hex("#0a0a0a"),
                Foreground = Hex("#fafafa"),
                Card = Hex("#141414"),
                CardForeground = Hex("#fafafa"),
                Primary = Hex("#6366f1"),
                PrimaryForeground = Hex("#ffffff"),
                PrimaryHover = Hex("#4f46e5"),
                Secondary = Hex("#262626"),
                SecondaryForeground = Hex("#fafafa"),
                SecondaryHover = Hex("#333333"),
                Muted = Hex("#1f1f1f"),
                MutedForeground = Hex("#a1a1a1"),
                Border = Hex("#262626"),
                Input = Hex("#171717"),
                Ring = Hex("#737373"),
                Destructive = Hex("#e7000b"),
                DestructiveSubtle = Hex("#2a1113"),
                Accent = Hex("#262626"),
                Success = Hex("#22c55e")
            };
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

        // Inter is what the kit specifies; JetBrains Mono reads better than Consolas
        // for the status line. Both are OFL and ship next to the exe in fonts\.
        //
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

        private static string body = "Segoe UI";
        private static string bodyMedium = "Segoe UI";
        private static FontStyle bodyMediumStyle = FontStyle.Bold;
        private static string bodySemi = "Segoe UI";
        private static FontStyle bodySemiStyle = FontStyle.Bold;
        private static string mono = "Consolas";

        static Theme() { Register(); }

        // Asking for a weight by FAMILY NAME ("Geist Medium") silently hands back the
        // plain weight when that family is not installed, so emphasis just vanishes.
        // Pick the first installed weight family; if none is there, say the weight with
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
            if (File.Exists(Path.Combine(beside, "Inter-Regular.ttf"))) return beside;

            if (!string.IsNullOrEmpty(self))
            {
                string src = Path.GetDirectoryName(self);              // ...\src
                string root = src == null ? null : Path.GetDirectoryName(src);
                if (!string.IsNullOrEmpty(root))
                {
                    string tree = Path.Combine(root, "fonts");
                    if (File.Exists(Path.Combine(tree, "Inter-Regular.ttf"))) return tree;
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

            // Inter over Geist for the body: both carry full Cyrillic, but Inter's is
            // the mature one (2821 glyphs vs 728) and its stems stay even at 9-10.5pt,
            // where Geist's Cyrillic goes visibly uneven. The app's UI is Russian.
            body = Have("Inter") ? "Inter" : Have("Geist") ? "Geist"
                 : Have("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";

            // Only real weight families go in these lists. "Segoe UI Variable Text" is a
            // regular weight, so using it as "medium" is the very collapse we are fixing.
            Func<string, bool> have = Have;
            ResolveWeight(new[] { "Inter Medium", "Geist Medium" }, body, have,
                          out bodyMedium, out bodyMediumStyle);
            ResolveWeight(new[] { "Inter SemiBold", "Geist SemiBold", "Segoe UI Variable Display Semib" },
                          body, have, out bodySemi, out bodySemiStyle);

            mono = Have("JetBrains Mono") ? "JetBrains Mono" : Have("Geist Mono") ? "Geist Mono" : "Consolas";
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

        // text sm = 14px, text xs = 12px. WinForms wants points: px * 72 / 96.
        //
        // These are CACHED, created once and handed out by reference. They used to
        // return `new Font(...)` per access, and OnPaint reads them on every repaint -
        // one leaked GDI font handle per repaint, in an app left running all day.
        //
        // Lifetime rules, which the rest of the drawing layer must respect:
        //   * the cache owns them for the life of the process and NEVER disposes them;
        //   * no control may dispose a font it got from here (WinForms' own
        //     Control.Dispose does not touch Control.Font, so assigning one is safe);
        //   * they do not depend on the palette, so a Light/Dark switch leaves them
        //     untouched - a rebuilt UI gets the same live instances, never a disposed one.
        // Lazy, not static readonly: the family names are only known after Register().
        // UI thread only; a race would at worst build one extra font, never a dead one.
        private static Font fontSm, fontSmMedium, fontXs, fontTitle, fontMono;

        public static Font FontSm
        {
            get { return fontSm ?? (fontSm = new Font(Family(body), 10.5f, FontStyle.Regular, GraphicsUnit.Point)); }
        }
        public static Font FontSmMedium
        {
            get { return fontSmMedium ?? (fontSmMedium = new Font(Family(bodyMedium), 10.5f, bodyMediumStyle, GraphicsUnit.Point)); }
        }
        public static Font FontXs
        {
            get { return fontXs ?? (fontXs = new Font(Family(body), 9f, FontStyle.Regular, GraphicsUnit.Point)); }
        }
        public static Font FontTitle
        {
            get { return fontTitle ?? (fontTitle = new Font(Family(bodySemi), 12f, bodySemiStyle, GraphicsUnit.Point)); }
        }
        public static Font FontMono
        {
            get { return fontMono ?? (fontMono = new Font(Family(mono), 9.5f, FontStyle.Regular, GraphicsUnit.Point)); }
        }

        // ---- redesign type roles: docs/REDESIGN.md section 4.3. New code uses ONLY these.
        // FOUNDATION: built from whatever families the resolver found; the theme agent points them at
        // IBM Plex Sans (body) and Martian Mono (digits) and handles the Medm / SmBld / style-linked Bold names.
        private static Font fBody, fBodyMedium, fBodySemi, fSmall, fHead, fTab, fEditor, fState;
        private static Font fStamp, fDigits, fDigitsSmall, fDigitsBold, fParty;
        /// <summary>9 pt Regular: text in Ink.</summary>
        public static Font FontBody { get { return fBody ?? (fBody = new Font(Family(body), 9f, FontStyle.Regular, GraphicsUnit.Point)); } }
        /// <summary>9 pt Medium: labels, and ALL text drawn in Dim or Faint.</summary>
        public static Font FontBodyMedium { get { return fBodyMedium ?? (fBodyMedium = new Font(Family(bodyMedium), 9f, bodyMediumStyle, GraphicsUnit.Point)); } }
        /// <summary>9 pt SemiBold: emphasis inside body text, the active segment.</summary>
        public static Font FontBodySemi { get { return fBodySemi ?? (fBodySemi = new Font(Family(bodySemi), 9f, bodySemiStyle, GraphicsUnit.Point)); } }
        /// <summary>8 pt Medium: the status bar, key hints, the rail's second row.</summary>
        public static Font FontSmall { get { return fSmall ?? (fSmall = new Font(Family(bodyMedium), 8f, bodyMediumStyle, GraphicsUnit.Point)); } }
        /// <summary>9.5 pt SemiBold: section heads, the active tab, the app name.</summary>
        public static Font FontHead { get { return fHead ?? (fHead = new Font(Family(bodySemi), 9.5f, bodySemiStyle, GraphicsUnit.Point)); } }
        /// <summary>9.5 pt Medium: inactive tabs.</summary>
        public static Font FontTab { get { return fTab ?? (fTab = new Font(Family(bodyMedium), 9.5f, bodyMediumStyle, GraphicsUnit.Point)); } }
        /// <summary>9.5 pt Regular: the advert editor.</summary>
        public static Font FontEditor { get { return fEditor ?? (fEditor = new Font(Family(body), 9.5f, FontStyle.Regular, GraphicsUnit.Point)); } }
        /// <summary>10.5 pt SemiBold: the state word in the rail.</summary>
        public static Font FontState { get { return fState ?? (fState = new Font(Family(bodySemi), 10.5f, bodySemiStyle, GraphicsUnit.Point)); } }
        /// <summary>8 pt mono Regular: time stamps and literal chat templates.</summary>
        public static Font FontStamp { get { return fStamp ?? (fStamp = new Font(Family(mono), 8f, FontStyle.Regular, GraphicsUnit.Point)); } }
        /// <summary>9 pt mono Medium: digits.</summary>
        public static Font FontDigits { get { return fDigits ?? (fDigits = new Font(Family(mono), 9f, FontStyle.Regular, GraphicsUnit.Point)); } }
        /// <summary>8 pt mono Medium: small digits (the rail's second row, the status bar).</summary>
        public static Font FontDigitsSmall { get { return fDigitsSmall ?? (fDigitsSmall = new Font(Family(mono), 8f, FontStyle.Regular, GraphicsUnit.Point)); } }
        /// <summary>9 pt mono Bold: the questions count.</summary>
        public static Font FontDigitsBold { get { return fDigitsBold ?? (fDigitsBold = new Font(Family(mono), 9f, FontStyle.Bold, GraphicsUnit.Point)); } }
        /// <summary>12 pt mono wide Bold: the party fraction in the rail.</summary>
        public static Font FontParty { get { return fParty ?? (fParty = new Font(Family(mono), 12f, FontStyle.Bold, GraphicsUnit.Point)); } }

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

        public static void ApplyWindowChrome(Form form, bool dark)
        {
            try
            {
                int round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(form.Handle, 33, ref round, sizeof(int));
                int useDark = dark ? 1 : 0;
                DwmSetWindowAttribute(form.Handle, 20, ref useDark, sizeof(int));
            }
            catch { /* older Windows - no rounded corners, not fatal */ }
        }
    }
}
