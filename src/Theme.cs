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
using System.IO;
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
        // AddFontResourceEx with FR_PRIVATE registers them for THIS process only -
        // nothing is installed into Windows, and TextRenderer (GDI) can still see
        // them, which a PrivateFontCollection alone would not give us.
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern int AddFontResourceExW(string file, uint flags, IntPtr reserved);

        private const uint FR_PRIVATE = 0x10;

        private static readonly string Body = Register();
        private static string bodyMedium = "Segoe UI";
        private static FontStyle bodyMediumStyle = FontStyle.Bold;
        private static string bodySemi = "Segoe UI";
        private static FontStyle bodySemiStyle = FontStyle.Bold;
        private static string mono = "Consolas";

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

        private static string Register()
        {
            try
            {
                string dir = Path.Combine(
                    Path.GetDirectoryName(Application.ExecutablePath) ?? ".", "fonts");
                if (Directory.Exists(dir))
                {
                    foreach (string file in Directory.GetFiles(dir, "*.ttf"))
                        AddFontResourceExW(file, FR_PRIVATE, IntPtr.Zero);
                }
            }
            catch { /* fall back to system fonts */ }

            string body = Have("Geist") ? "Geist" : Have("Inter") ? "Inter"
                        : Have("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";

            // Only real weight families go in these lists. "Segoe UI Variable Text" is a
            // regular weight, so using it as "medium" is the very collapse we are fixing.
            Func<string, bool> have = Have;
            ResolveWeight(new[] { "Geist Medium", "Inter Medium" }, body, have,
                          out bodyMedium, out bodyMediumStyle);
            ResolveWeight(new[] { "Geist SemiBold", "Inter SemiBold", "Segoe UI Variable Display Semib" },
                          body, have, out bodySemi, out bodySemiStyle);

            mono = Have("Geist Mono") ? "Geist Mono" : Have("JetBrains Mono") ? "JetBrains Mono" : "Consolas";

            return body;
        }

        private static bool Have(string name)
        {
            try
            {
                using (var f = new Font(name, 9f))
                    return string.Equals(f.FontFamily.Name, name, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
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
            get { return fontSm ?? (fontSm = new Font(Body, 10.5f, FontStyle.Regular, GraphicsUnit.Point)); }
        }
        public static Font FontSmMedium
        {
            get { return fontSmMedium ?? (fontSmMedium = new Font(bodyMedium, 10.5f, bodyMediumStyle, GraphicsUnit.Point)); }
        }
        public static Font FontXs
        {
            get { return fontXs ?? (fontXs = new Font(Body, 9f, FontStyle.Regular, GraphicsUnit.Point)); }
        }
        public static Font FontTitle
        {
            get { return fontTitle ?? (fontTitle = new Font(bodySemi, 12f, bodySemiStyle, GraphicsUnit.Point)); }
        }
        public static Font FontMono
        {
            get { return fontMono ?? (fontMono = new Font(mono, 9.5f, FontStyle.Regular, GraphicsUnit.Point)); }
        }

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
