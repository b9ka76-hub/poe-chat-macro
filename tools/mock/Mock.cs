// Mockup painter for the poe-chat-macro redesign.
// Draws with the SAME pipeline the app uses: GDI+ for shapes, TextRenderer (GDI, ClearType) for every glyph,
// fonts loaded from .ttf files and registered both ways. C# 5 only. Output: PNG files.
//
// usage: mock.exe <fontRoot> <outDir> <beforePng|-> <body: plex|plexm|fira|golos|inter> <mono: martian|jb|plexmono>
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class Mock
{
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    static extern int AddFontResourceExW(string file, uint flags, IntPtr reserved);

    const TextFormatFlags TF = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    // ---------------------------------------------------------------- tokens
    static Color H(string hex)
    {
        return Color.FromArgb(Convert.ToInt32(hex.Substring(0, 2), 16), Convert.ToInt32(hex.Substring(2, 2), 16), Convert.ToInt32(hex.Substring(4, 2), 16));
    }
    static readonly Color Ground = H("0C0B0A");   // the only background
    static readonly Color Well = H("131110");     // recessed: things you type into, and the feed
    static readonly Color Raised = H("1A1713");   // the one raised thing: an armed lever, the active segment
    static readonly Color Line = H("26221C");     // 1px strokes
    static readonly Color LineHi = H("3D362C");   // stroke of something you can press
    static readonly Color Ink = H("C8C8C8");      // text. PoE's own Normal-item colour
    static readonly Color Dim = H("857F74");      // labels, settings, the past
    static readonly Color Faint = H("5C574F");    // disabled, placeholders, time stamps
    static readonly Color Ledger = H("AA9E82");   // digits only. PoE currency tan
    static readonly Color LedgerLo = H("87785A"); // bottom of the currency ramp: channels already visited
    static readonly Color Live = H("F0C896");     // top of the ramp: happening right now
    static readonly Color Await = H("FFFF77");    // PoE Rare yellow: a person is waiting for you
    static readonly Color Fault = H("D2693C");    // broken
    static readonly Color OnLive = H("1B1611");   // text on a lit lever
    static readonly Color Hi = H("E4E1DA");       // the one row in a list that wants a second look (never a state colour)

    static Color Mix(Color a, Color b, double t)
    {
        return Color.FromArgb((int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    // ---------------------------------------------------------------- fonts
    static string fontRoot;
    static readonly List<PrivateFontCollection> keep = new List<PrivateFontCollection>();
    static readonly Dictionary<string, FontFamily> fams = new Dictionary<string, FontFamily>();
    static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();

    // one file per role; a Bold file that is style-linked to its Regular family must be asked for as Bold
    static string bodyR, bodyM, bodyS, monoR, monoM, monoB, wideB;
    static FontStyle monoBStyle = FontStyle.Regular, wideBStyle = FontStyle.Regular;

    static void PickFonts(string body, string mono)
    {
        const string bundled = @"c:\Users\user\Desktop\projects\poe-chat-macro\fonts\";
        if (body == "plex") { bodyR = @"ibm-plex-sans\IBMPlexSans-Regular.ttf"; bodyM = @"ibm-plex-sans\IBMPlexSans-Medium.ttf"; bodyS = @"ibm-plex-sans\IBMPlexSans-SemiBold.ttf"; }
        else if (body == "plexm") { bodyR = @"ibm-plex-sans\IBMPlexSans-Medium.ttf"; bodyM = @"ibm-plex-sans\IBMPlexSans-Medium.ttf"; bodyS = @"ibm-plex-sans\IBMPlexSans-SemiBold.ttf"; }
        else if (body == "fira") { bodyR = @"fira-sans\FiraSans-Regular.ttf"; bodyM = @"fira-sans\FiraSans-Medium.ttf"; bodyS = @"fira-sans\FiraSans-SemiBold.ttf"; }
        else if (body == "golos") { bodyR = @"golos-text\GolosText-Regular.ttf"; bodyM = @"golos-text\GolosText-Medium.ttf"; bodyS = @"golos-text\GolosText-SemiBold.ttf"; }
        else if (body == "inter") { bodyR = bundled + "Inter-Regular.ttf"; bodyM = bundled + "Inter-Medium.ttf"; bodyS = bundled + "Inter-SemiBold.ttf"; }
        else throw new ArgumentException("body: " + body);

        if (mono == "martian")
        {
            monoR = @"martian-mono\MartianMono-CnRg.ttf"; monoM = @"martian-mono\MartianMono-CnMd.ttf";
            monoB = @"martian-mono\MartianMono-CnBd.ttf"; monoBStyle = FontStyle.Bold;
            wideB = @"martian-mono\MartianMono-NrBd.ttf"; wideBStyle = FontStyle.Bold;
        }
        else if (mono == "jb")
        {
            monoR = @"jetbrains-mono\JetBrainsMono-Regular.ttf"; monoM = @"jetbrains-mono\JetBrainsMono-Medium.ttf";
            monoB = @"jetbrains-mono\JetBrainsMono-SemiBold.ttf"; wideB = monoB;
        }
        else if (mono == "plexmono")
        {
            monoR = @"ibm-plex-mono\IBMPlexMono-Regular.ttf"; monoM = @"ibm-plex-mono\IBMPlexMono-Medium.ttf";
            monoB = @"ibm-plex-mono\IBMPlexMono-SemiBold.ttf"; wideB = monoB;
        }
        else throw new ArgumentException("mono: " + mono);
    }

    static FontFamily Fam(string rel)
    {
        FontFamily ff;
        if (fams.TryGetValue(rel, out ff)) return ff;
        string file = Path.IsPathRooted(rel) ? rel : Path.Combine(fontRoot, rel);
        if (!File.Exists(file)) throw new FileNotFoundException(file);
        AddFontResourceExW(file, 0x10, IntPtr.Zero);
        PrivateFontCollection p = new PrivateFontCollection();
        p.AddFontFile(file);
        keep.Add(p);
        ff = p.Families[0];
        fams[rel] = ff;
        return ff;
    }
    static Font Mk(string rel, float pt, FontStyle st)
    {
        string key = rel + "|" + pt.ToString(CultureInfo.InvariantCulture) + "|" + st;
        Font f;
        if (fonts.TryGetValue(key, out f)) return f;
        f = new Font(Fam(rel), pt, st, GraphicsUnit.Point);
        fonts[key] = f;
        return f;
    }
    static Font B(float pt) { return Mk(bodyR, pt, FontStyle.Regular); }
    static Font BM(float pt) { return Mk(bodyM, pt, FontStyle.Regular); }
    static Font BD(float pt) { return Mk(bodyM, pt, FontStyle.Regular); }   // body text in Dim / Faint
    static Font BS(float pt) { return Mk(bodyS, pt, FontStyle.Regular); }
    static Font M(float pt) { return Mk(monoR, pt, FontStyle.Regular); }
    static Font MM(float pt) { return Mk(monoM, pt, FontStyle.Regular); }
    static Font MB(float pt) { return Mk(monoB, pt, monoBStyle); }
    static Font WB(float pt) { return Mk(wideB, pt, wideBStyle); }

    // ---------------------------------------------------------------- canvas
    static Bitmap bmp;
    static Graphics g;
    static int OX, OY;

    static void Begin(int w, int h, Color bg)
    {
        bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        g = Graphics.FromImage(bmp);
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(bg);
        OX = 0; OY = 0;
    }
    static void End(string path)
    {
        g.Dispose();
        bmp.Save(path, ImageFormat.Png);
        bmp.Dispose();
        Console.WriteLine("wrote " + path);
    }

    static void Fill(int x, int y, int w, int h, Color c)
    {
        g.SmoothingMode = SmoothingMode.None;
        g.PixelOffsetMode = PixelOffsetMode.None;
        using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, OX + x, OY + y, w, h);
    }
    static GraphicsPath RR(float x, float y, float w, float h, float r)
    {
        GraphicsPath p = new GraphicsPath();
        if (r <= 0f) { p.AddRectangle(new RectangleF(x, y, w, h)); return p; }
        float d = r * 2f;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
    static void Round(int x, int y, int w, int h, int r, Color fill)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using (GraphicsPath p = RR(OX + x, OY + y, w, h, r))
        using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
    }
    static void Stroke(int x, int y, int w, int h, int r, Color c)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using (GraphicsPath p = RR(OX + x + 0.5f, OY + y + 0.5f, w - 1, h - 1, Math.Max(0f, r - 0.5f)))
        using (Pen pen = new Pen(c, 1f)) g.DrawPath(pen, p);
    }
    static void LineSeg(float x1, float y1, float x2, float y2, Color c, float width)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using (Pen pen = new Pen(c, width))
        {
            pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
            g.DrawLine(pen, OX + x1, OY + y1, OX + x2, OY + y2);
        }
    }
    static void Poly(Color c, params float[] xy)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        PointF[] pts = new PointF[xy.Length / 2];
        for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(OX + xy[i * 2], OY + xy[i * 2 + 1]);
        using (SolidBrush b = new SolidBrush(c)) g.FillPolygon(b, pts);
    }
    static void Dot(float cx, float cy, float d, Color fill, bool hollow)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        if (hollow) { using (Pen pen = new Pen(fill, 1f)) g.DrawEllipse(pen, OX + cx - d / 2f + 0.5f, OY + cy - d / 2f + 0.5f, d - 1f, d - 1f); }
        else { using (SolidBrush b = new SolidBrush(fill)) g.FillEllipse(b, OX + cx - d / 2f, OY + cy - d / 2f, d, d); }
    }

    // ---------------------------------------------------------------- text
    static int Px(float pt) { return (int)Math.Ceiling(pt * 96.0 / 72.0 - 0.0001); }     // GDI's own rounding
    static int Wd(string s, Font f) { return TextRenderer.MeasureText(g, s, f, new Size(int.MaxValue, int.MaxValue), TF).Width; }
    static int Asc(Font f)
    {
        FontFamily ff = f.FontFamily;
        return (int)Math.Round((double)Px(f.SizeInPoints) * ff.GetCellAscent(f.Style) / ff.GetEmHeight(f.Style));
    }
    static int Cap(float pt) { return (int)Math.Round(Px(pt) * 0.70); }
    // the baseline that centres cap-height text of size pt in a box top..top+h
    static int Base(int top, int h, float pt) { return top + (int)Math.Round((h + Cap(pt)) / 2.0); }
    // draw with the BASELINE at y; returns the advance
    static int T(string s, Font f, Color c, int x, int baseline)
    {
        TextRenderer.DrawText(g, s, f, new Point(OX + x, OY + baseline - Asc(f)), c, TF);
        return Wd(s, f);
    }
    static int TR(string s, Font f, Color c, int right, int baseline)
    {
        int w = Wd(s, f);
        T(s, f, c, right - w, baseline);
        return w;
    }
    static string Fit(string s, Font f, int max)
    {
        if (Wd(s, f) <= max) return s;
        string e = "...";
        int n = s.Length;
        while (n > 1 && Wd(s.Substring(0, n).TrimEnd() + e, f) > max) n--;
        return s.Substring(0, n).TrimEnd() + e;
    }

    // ---------------------------------------------------------------- controls
    const int RowH = 28;          // one control row
    const float Pt = 9f;          // body: 12 px - the Windows desktop size, not the 14 px web size
    const float Sm = 8f;          // 11 px: time stamps, key hints, the status bar
    const float Hd = 9.5f;        // 13 px: tabs and section heads
    const int Rad = 3;

    static void Lbl(string s, int x, int top) { T(s, BM(Pt), Dim, x, Base(top, RowH, Pt)); }
    static void Head(string s, int x, int top) { T(s, BS(Hd), Ink, x, Base(top, 20, Hd)); }

    static void Field(int x, int top, int w, int h)
    {
        Round(x, top, w, h, Rad, Well);
        Stroke(x, top, w, h, Rad, Line);
    }
    static void Input(int x, int top, int w, string text, bool placeholder)
    {
        Field(x, top, w, RowH);
        Font tf = placeholder ? BD(Pt) : B(Pt);
        T(Fit(text, tf, w - 16), tf, placeholder ? Faint : Ink, x + 8, Base(top, RowH, Pt));
    }
    static void MonoInput(int x, int top, int w, string text)
    {
        Field(x, top, w, RowH);
        T(Fit(text, M(Sm), w - 16), M(Sm), Ink, x + 8, Base(top, RowH, Sm));
    }
    static void Numeric(int x, int top, int w, string digits)
    {
        Field(x, top, w, RowH);
        int cx = x + w - 10, cy = top + RowH / 2;
        Poly(Faint, cx - 3, cy - 3, cx + 3, cy - 3, cx, cy - 7);      // up
        Poly(Faint, cx - 3, cy + 3, cx + 3, cy + 3, cx, cy + 7);      // down
        TR(digits, MM(Pt), Ledger, x + w - 20, Base(top, RowH, Pt));
    }
    static void Select(int x, int top, int w, string text, bool placeholder)
    {
        Field(x, top, w, RowH);
        Font sf = placeholder ? BD(Pt) : B(Pt);
        T(Fit(text, sf, w - 30), sf, placeholder ? Faint : Ink, x + 8, Base(top, RowH, Pt));
        float cx = x + w - 13, cy = top + RowH / 2f;
        LineSeg(cx - 3.5f, cy - 1.5f, cx, cy + 2f, Dim, 1.3f);
        LineSeg(cx, cy + 2f, cx + 3.5f, cy - 1.5f, Dim, 1.3f);
    }
    static int Check(int x, int top, string text, bool on)
    {
        int by = top + (RowH - 14) / 2;
        Round(x, by, 14, 14, 2, on ? Raised : Well);
        Stroke(x, by, 14, 14, 2, on ? LineHi : Line);
        if (on)
        {
            LineSeg(x + 3.5f, by + 7.2f, x + 6f, by + 9.8f, Ink, 1.5f);
            LineSeg(x + 6f, by + 9.8f, x + 10.5f, by + 4.4f, Ink, 1.5f);
        }
        int w = T(text, B(Pt), Ink, x + 22, Base(top, RowH, Pt));
        return 22 + w;
    }
    static void Help(int x, int top)
    {
        float cx = x + 7, cy = top + RowH / 2f;
        Dot(cx, cy, 14, LineHi, true);
        Font f = BM(7.5f);
        T("?", f, Dim, x + 7 - Wd("?", f) / 2, Base(top, RowH, 7.5f));
    }
    // kinds: 0 quiet (stroke), 1 text only, 2 disabled
    static int Btn(int x, int top, int w, string text, int kind)
    {
        Font f = BM(Pt);
        if (w <= 0) w = Wd(text, f) + 24;
        if (kind == 0) Stroke(x, top, w, RowH, Rad, LineHi);
        if (kind == 2) Stroke(x, top, w, RowH, Rad, Line);
        Color c = kind == 2 ? Faint : (kind == 1 ? Dim : Ink);
        T(text, f, c, x + (w - Wd(text, f)) / 2, Base(top, RowH, Pt));
        return w;
    }

    // ---------------------------------------------------------------- chrome: title + tabs in one 36 px row
    const int W = 560;
    const int PadX = 16;
    const int ChromeH = 36;
    const int RailH = 60;
    const int StatusH = 24;

    static void Chrome(int activeTab, bool collapsed, string collapsedNote)
    {
        int bl = Base(0, ChromeH, Hd);
        int x = PadX;
        x += T("PoE Chat Macro", BS(Hd), Dim, x, bl) + 24;
        if (!collapsed)
        {
            string[] tabs = { "Session", "Messages", "Settings" };
            for (int i = 0; i < tabs.Length; i++)
            {
                bool on = i == activeTab;
                int tw = T(tabs[i], on ? BS(Hd) : BM(Hd), on ? Ink : Dim, x, bl);
                if (on) Fill(x, ChromeH - 2, tw, 2, Ink);
                x += tw + 22;
            }
        }
        else if (collapsedNote != null)
        {
            T(Fit(collapsedNote, M(Sm), W - x - 110), M(Sm), Faint, x, Base(0, ChromeH, Sm));
        }
        // window buttons: collapse / minimise / close, 28 px cells
        float cy = ChromeH / 2f;
        float c3 = W - 8 - 14, c2 = c3 - 28, c1 = c2 - 28;
        if (collapsed)
        {
            LineSeg(c1 - 4, cy - 2, c1, cy + 2, Dim, 1.3f); LineSeg(c1, cy + 2, c1 + 4, cy - 2, Dim, 1.3f);   // v : expand
        }
        else
        {
            LineSeg(c1 - 4, cy + 2, c1, cy - 2, Dim, 1.3f); LineSeg(c1, cy - 2, c1 + 4, cy + 2, Dim, 1.3f);   // ^ : collapse to the rail
        }
        LineSeg(c2 - 4.5f, cy + 0.5f, c2 + 4.5f, cy + 0.5f, Dim, 1.3f);
        LineSeg(c3 - 4, cy - 4, c3 + 4, cy + 4, Dim, 1.3f); LineSeg(c3 - 4, cy + 4, c3 + 4, cy - 4, Dim, 1.3f);
    }

    // ---------------------------------------------------------------- the rail: the one loud thing
    sealed class RailState
    {
        public bool Running;
        public string Word;          // Работает / Ожидание / По кнопке / Ждёт окно игры
        public Color WordColor;
        public string Clock;         // m:ss of the round, or null
        public string ClockLabel = "идёт";
        public int Awaiting;         // questions open on the phone right now
        public int ChStart = 1, ChMax = 25, ChNow = 1;
        public int Slots = 5, InParty = -1;      // -1 = not known
        public bool PartyFull;
        public bool StartKeyTaken;   // F8 could not be registered
    }

    static void Rail(RailState s)
    {
        int top = ChromeH;
        int ay = top + 6;                         // row A: the lever, the state, the party
        int bl = Base(ay, RowH, 10.5f);

        // Start: lit while the loop runs, like a transport button
        int sx = PadX, sw = 92;
        if (s.Running) Round(sx, ay, sw, RowH, Rad, Live);
        else { Round(sx, ay, sw, RowH, Rad, Raised); Stroke(sx, ay, sw, RowH, Rad, LineHi); }
        Color sc = s.Running ? OnLive : Ink;
        Font bf = BS(Pt), kf = BM(Sm);
        Font sbf = s.Running ? BM(Pt) : bf, skf = kf;
        string sk = "F8";
        int cw = 8 + 8 + Wd("Start", sbf) + 8 + Wd(sk, skf);
        int cx = sx + (sw - cw) / 2;
        float my = ay + RowH / 2f;
        Poly(sc, cx, my - 4.5f, cx, my + 4.5f, cx + 8, my);
        cx += 16;
        cx += T("Start", sbf, sc, cx, Base(ay, RowH, Pt)) + 8;
        T(sk, skf, s.StartKeyTaken ? Fault : (s.Running ? Mix(OnLive, Live, 0.45) : Dim), cx, Base(ay, RowH, Sm));

        // Stop: only alive while something runs
        int tx = sx + sw + 6, tw = 84;
        Stroke(tx, ay, tw, RowH, Rad, s.Running ? LineHi : Line);
        Color tc = s.Running ? Ink : Faint;
        cw = 8 + 8 + Wd("Stop", bf) + 8 + Wd("F9", kf);
        cx = tx + (tw - cw) / 2;
        Round(cx, (int)(my - 4), 8, 8, 1, tc);
        cx += 16;
        cx += T("Stop", bf, tc, cx, Base(ay, RowH, Pt)) + 8;
        T("F9", kf, s.Running ? Dim : Faint, cx, Base(ay, RowH, Sm));

        // state word, round clock, the one thing that may be yellow
        int x = tx + tw + 16;
        x += T(s.Word, BS(10.5f), s.WordColor, x, bl) + 14;
        int leftEnd = x;
        if (s.Awaiting > 0)
        {
            x += T("вопросы", BS(Pt), Await, x, bl) + 6;
            x += T(s.Awaiting.ToString(), MB(Pt), Await, x, bl);
            leftEnd = x + 14;
        }

        // party: what he is actually selling
        int right = W - PadX;
        if (s.InParty >= 0)
        {
            Color pc = s.PartyFull ? Live : Ledger;
            string frac = s.InParty + "/" + s.Slots;
            int fw = TR(frac, WB(12f), pc, right, Base(ay, RowH, 12f));
            int px = right - fw - 10;
            if (s.Slots <= 8)
            {
                for (int i = s.Slots - 1; i >= 0; i--)
                {
                    px -= 8;
                    bool seated = i < s.InParty;
                    Dot(px + 4, my, 8, seated ? pc : LineHi, !seated);
                    px -= 4;
                }
                px -= 4;
            }
            if (px - Wd("пати", BM(Pt)) >= leftEnd) TR("пати", BM(Pt), Dim, px, Base(ay, RowH, Pt));
        }

        // row B: the channel sequencer
        int by = ay + RowH + 6, bh = 14;
        Font lf = BD(Sm), df = MM(Sm);
        string num = s.ChNow + "/" + s.ChMax;
        int nw = TR(num, df, Ledger, right, Base(by, bh, Sm));
        int lw = TR("канал", lf, Dim, right - nw - 6, Base(by, bh, Sm));
        if (s.Clock != null)
        {
            int cr = right - nw - 6 - lw - 16;
            cr -= TR(s.Clock, df, Ledger, cr, Base(by, bh, Sm)) + 6;
            TR(s.ClockLabel, lf, Dim, cr, Base(by, bh, Sm));
        }
        int areaRight = W - PadX - 184;          // fixed, so the strip does not jump when the clock appears
        int n = s.ChMax - s.ChStart + 1;
        int areaW = areaRight - PadX;
        int ty = by + (bh - 6) / 2;
        if (n >= 1 && n <= 60)
        {
            int pitch = areaW / n;
            int gap = pitch >= 8 ? 3 : (pitch >= 5 ? 2 : 1);
            int tick = pitch - gap;
            for (int i = 0; i < n; i++)
            {
                int ch = s.ChStart + i;
                Color c = Line;
                if (ch < s.ChNow) c = s.Running ? LedgerLo : Mix(Line, LedgerLo, 0.55);
                else if (ch == s.ChNow) c = s.Running ? Live : Dim;
                Round(PadX + i * pitch, ty, tick, 6, 1, c);
            }
        }
        else
        {
            Round(PadX, ty + 1, areaW, 4, 2, Line);
            int fw2 = (int)Math.Round(areaW * (double)(s.ChNow - s.ChStart) / Math.Max(1, n));
            if (fw2 > 0) Round(PadX, ty + 1, fw2, 4, 2, s.Running ? LedgerLo : Mix(Line, LedgerLo, 0.55));
            Round(PadX + fw2, ty - 1, 3, 8, 1, s.Running ? Live : Dim);
        }
        Fill(0, top + RailH - 1, W, 1, Line);
    }

    static void StatusBar(int top, string left, string right)
    {
        Fill(0, top, W, 1, Line);
        int bl = Base(top + 1, StatusH - 1, Sm);
        int rw = TR(right, BD(Sm), Faint, W - PadX, bl);
        T(Fit(left, BD(Sm), W - PadX * 2 - rw - 24), BD(Sm), Dim, PadX, bl);
    }

    static void Frame(int h)
    {
        g.SmoothingMode = SmoothingMode.None;
        g.PixelOffsetMode = PixelOffsetMode.None;
        using (Pen p = new Pen(Line, 1f)) g.DrawRectangle(p, OX, OY, W - 1, h - 1);
    }

    // ---------------------------------------------------------------- page: Session
    // Language follows the owner's own rule (docs/FRONTEND.md, commit 2c3e7a8): a control CAPTION is English;
    // the PROSE he reads - status, the feed, empty states, help - is Russian.
    static void FeedRow(int y, string time, string who, bool game, string said, string act, string digits, Color actColor)
    {
        int bl = y + 13;
        T(time, M(Sm), Faint, PadX + 10, bl);
        T(Fit(who, BM(Pt), 104), BM(Pt), game ? Dim : Ink, PadX + 76, bl);
        T(Fit(said, BD(Pt), 170), BD(Pt), Dim, PadX + 188, bl);
        int ax = PadX + 370;
        ax += T(act, actColor == Hi ? BS(Pt) : (actColor == Faint ? BD(Pt) : B(Pt)), actColor, ax, bl);
        if (digits != null) T(" " + digits, MM(Pt), Ledger, ax, bl);
    }

    static int PageSession(int top)
    {
        int y = top + 12;
        int right = W - PadX;

        // what he sets per session
        int x = PadX;
        x += Check(x, y, "Auto-invite", true) + 22;
        Lbl("Party slots", x, y); x += Wd("Party slots", BM(Pt)) + 8;
        Numeric(x, y, 52, "5"); x += 52 + 20;
        Lbl("Asking price", x, y); x += Wd("Asking price", BM(Pt)) + 8;
        Numeric(x, y, 52, "4"); x += 52 + 6;
        T("div", BD(Pt), Dim, x, Base(y, RowH, Pt));
        Btn(right + 12 - (Wd("Reset counters", BM(Pt)) + 24), y, 0, "Reset counters", 1);
        y += RowH + 12;

        // the feed: what came in and what the program did about it, with the round's tally beside its name
        Head("Decisions", PadX, y);
        int hbl = Base(y, 20, Hd);
        x = PadX + Wd("Decisions", BS(Hd)) + 18;
        x += T("позвано", BD(Pt), Dim, x, hbl) + 5;
        x += T("3/5", MM(Pt), Ledger, x, hbl) + 14;
        x += T("зашло", BD(Pt), Dim, x, hbl) + 5;
        T("2", MM(Pt), Ledger, x, hbl);
        int hx = right - (22 + Wd("Auto-scroll", B(Pt)));
        Check(hx, y - 4, "Auto-scroll", true);
        y += 24;
        int feedH = 9 * 18 + 12;
        Round(PadX, y, right - PadX, feedH, Rad, Well);
        int ry = y + 6;
        FeedRow(ry, "21:02:10", "Shama__", false, "«го»", "приглашён", "1/5", Ink); ry += 18;
        FeedRow(ry, "21:02:41", "Asker", false, "«can i pay after?»", "нужен ответ", null, Hi); ry += 18;
        FeedRow(ry, "21:03:05", "Kaelan_RU", false, "«сколько по времени?»", "ответил, ru", null, Ink); ry += 18;
        FeedRow(ry, "21:03:30", "Buyer5", false, "«+»", "приглашён", "2/5", Ink); ry += 18;
        FeedRow(ry, "21:03:52", "Spammer", false, "«wts mirror»", "пропущен", null, Faint); ry += 18;
        FeedRow(ry, "21:04:12", "Xanthe_RU", false, "«беру, инвайт»", "приглашён", "3/5", Ink); ry += 18;
        FeedRow(ry, "21:04:20", "игра", true, "экран", "в пати", "3", Ink); ry += 18;
        y += feedH + 12;

        // two short lists side by side
        int lw = 196, gapc = 12, rx = PadX + lw + gapc, rw = right - rx;
        Head("Waiting for a slot", PadX, y);
        Head("Needs an answer", rx, y);
        Help(rx + Wd("Needs an answer", BS(Hd)) + 8, y - 4);
        y += 24;
        int ph = 3 * 18 + 10;
        Round(PadX, y, lw, ph, Rad, Well);
        T("Никто не ждёт", BD(Pt), Faint, PadX + 10, y + 5 + 13);
        Round(rx, y, rw, ph, Rad, Well);
        int qx = rx + 10;
        qx += T("Asker", BM(Pt), Ink, qx, y + 5 + 13) + 8;
        T(Fit("can i pay after?", BD(Pt), rw - (qx - rx) - 10), BD(Pt), Dim, qx, y + 5 + 13);
        y += ph + 8;
        Btn(PadX, y, lw, "Hand over the party", 0);          // a live action: today it sits 1183 px down the Advanced tab
        Select(rx, y, rw - 124, "topic", true);
        Btn(rx + rw - 116, y, 116, "Make a topic", 0);
        y += RowH + 12;
        return y;
    }

    // ---------------------------------------------------------------- page: Messages
    static void Segmented(int x, int top, string[] items, int active)
    {
        Font f = BM(Pt);
        int w = 0;
        int[] ws = new int[items.Length];
        for (int i = 0; i < items.Length; i++) { ws[i] = Wd(items[i], f) + 32; w += ws[i]; }
        Round(x, top, w + 4, RowH, Rad, Well);
        Stroke(x, top, w + 4, RowH, Rad, Line);
        int cx = x + 2;
        for (int i = 0; i < items.Length; i++)
        {
            Font tf = i == active ? BS(Pt) : f;
            if (i == active) { Round(cx, top + 2, ws[i], RowH - 4, Rad - 1, Raised); Stroke(cx, top + 2, ws[i], RowH - 4, Rad - 1, LineHi); }
            T(items[i], tf, i == active ? Ink : Dim, cx + (ws[i] - Wd(items[i], tf)) / 2, Base(top, RowH, Pt));
            cx += ws[i];
        }
    }

    static int PageMessages(int top)
    {
        int y = top + 12;
        int right = W - PadX;
        Segmented(PadX, y, new string[] { "Pool", "Macros" }, 0);
        Btn(right - 96, y, 96, "Save", 0);
        y += RowH + 12;

        // five slots: filled ones in ink, empty ones faint; the active one is the only box
        string[] slots = { "Русский", "English", "Slot 3", "Slot 4", "Slot 5" };
        bool[] filled = { true, true, false, false, false };
        int x = PadX;
        for (int i = 0; i < slots.Length; i++)
        {
            Font f = i == 0 ? BS(Pt) : BM(Pt);
            int w = Wd(slots[i], f) + 24;
            if (i == 0) { Round(x, y, w, RowH, Rad, Raised); Stroke(x, y, w, RowH, Rad, LineHi); }
            T(slots[i], f, i == 0 ? Ink : (filled[i] ? Ink : Faint), x + 12, Base(y, RowH, Pt));
            x += w + 4;
        }
        y += RowH + 8;

        Lbl("Slot name", PadX, y);
        Input(PadX + 80, y, 168, "Русский", false);
        int bx = right + 12;
        bx -= Btn(bx - (Wd("Clear slot", BM(Pt)) + 24), y, 0, "Clear slot", 1);
        bx -= Btn(bx - (Wd("Copy", BM(Pt)) + 24), y, 0, "Copy", 1);
        Btn(bx - (Wd("Duplicate", BM(Pt)) + 24), y, 0, "Duplicate", 1);
        y += RowH + 8;

        // the advert itself
        int th = 76;
        Field(PadX, y, right - PadX, th);
        T("$WTS  Испытания схемы 4 этаж / 8 очков восхождения / 5div // ОПЛАТА ПОСЛЕ —", B(Hd), Ink, PadX + 10, y + 8 + 13);
        T("СКАМ ГИЛЬД-РЕПОРТ", B(Hd), Ink, PadX + 10, y + 8 + 13 + 18);
        y += th + 12;

        Lbl("Trade channels", PadX, y);
        x = PadX + 104;
        Numeric(x, y, 58, "1"); x += 58 + 8;
        T("to", BD(Pt), Dim, x, Base(y, RowH, Pt)); x += Wd("to", BD(Pt)) + 8;
        Numeric(x, y, 58, "25"); x += 58 + 24;
        x += Check(x, y, "Rotate the pool", false) + 6; Help(x, y); x += 14 + 16;
        x += Check(x, y, "Manual mode", false) + 6; Help(x, y);
        y += RowH + 16;

        // what one round really types - the preview is the product
        Head("Typed into chat each round", PadX, y);
        y += 24;
        int ph = 3 * 16 + 14;
        Round(PadX, y, right - PadX, ph, Rad, Well);
        int ly = y + 7 + 11;
        T("/trade 7 ru", B(Pt), Ink, PadX + 10, ly); ly += 16;
        T("$WTS  Испытания схемы 4 этаж / 8 очков восхождения / 5div // ОПЛАТА ПОСЛЕ —", B(Pt), Ink, PadX + 10, ly); ly += 16;
        T("СКАМ ГИЛЬД-РЕПОРТ", B(Pt), Ink, PadX + 10, ly);
        y += ph + 10;
        int bl = Base(y, 16, Pt);
        x = PadX;
        x += T("круг", BD(Pt), Dim, x, bl) + 6;
        x += T("1,4", MM(Pt), Ledger, x, bl) + 4;
        x += T("с", BD(Pt), Dim, x, bl) + 20;
        x += T("все 25 каналов", BD(Pt), Dim, x, bl) + 6;
        x += T("1", MM(Pt), Ledger, x, bl) + 4;
        x += T("мин", BD(Pt), Dim, x, bl) + 6;
        x += T("13", MM(Pt), Ledger, x, bl) + 4;
        T("с", BD(Pt), Dim, x, bl);
        y += 16 + 12;
        return y;
    }

    // ---------------------------------------------------------------- page: Settings (section list + one section)
    static int PageSettings(int top)
    {
        int y = top + 12;
        int right = W - PadX;
        string[] nav = { "Profile", "Chat and timing", "Window and keys", "Party and screen", "Auto-invite", "Telegram", "Updates" };
        int ny = y;
        for (int i = 0; i < nav.Length; i++)
        {
            bool on = i == 1;
            if (on) Fill(PadX, ny + 6, 2, RowH - 12, Ink);
            T(nav[i], on ? BS(Pt) : BM(Pt), on ? Ink : Dim, PadX + 12, Base(ny, RowH, Pt));
            ny += RowH;
        }
        Btn(PadX, top + 12 + 7 * RowH + 146, 116, "Save", 0);    // one Save for the whole tab, always in the same place
        int dx = PadX + 148;                      // detail column
        Fill(dx - 16, top + 12, 1, 7 * RowH, Line);
        int fx = right - 96;                      // every field lines up on the right edge
        const int step = RowH + 2;

        string[] tnames = { "Channel command", "Chat language", "Message tag" };
        string[] tvals = { "/trade", "ru", "$" };
        for (int i = 0; i < tnames.Length; i++)
        {
            Lbl(tnames[i], dx, y);
            MonoInput(fx, y, 96, tvals[i]);
            y += step;
        }
        string[] names = { "Delay between channels (ms)", "Delay after opening chat (ms)", "Delay before pressing Enter (ms)",
                           "Random jitter added to each wait (ms)", "Typing mode: per-character delay (ms)",
                           "Counter {n} start value", "Counter {n} step per cycle" };
        string[] vals = { "1500", "130", "130", "150", "8", "0", "1" };
        for (int i = 0; i < names.Length; i++)
        {
            Lbl(names[i], dx, y);
            Numeric(fx, y, 96, vals[i]);
            y += step;
        }
        y += 2;
        T("Delay between steps (text|ms)", BM(Pt), Dim, dx, Base(y, 20, Pt));
        Help(dx + Wd("Delay between steps (text|ms)", BM(Pt)) + 8, y - 4);
        y += 22;
        int th = 44;
        Field(dx, y, right - dx, th);
        T("{cmd} {t} {lang}|150", M(Sm), Ink, dx + 10, y + 6 + 11);
        T("{tag}{msg}|2500", M(Sm), Ink, dx + 10, y + 6 + 11 + 16);
        y += th + 12;
        return y;
    }

    // ---------------------------------------------------------------- scenes
    static RailState Running()
    {
        RailState s = new RailState();
        s.Running = true; s.Word = "Работает"; s.WordColor = Live; s.Clock = "4:12"; s.Awaiting = 1;
        s.ChStart = 1; s.ChMax = 25; s.ChNow = 7; s.Slots = 5; s.InParty = 3;
        return s;
    }
    static RailState Idle()
    {
        RailState s = new RailState();
        s.Running = false; s.Word = "Ожидание"; s.WordColor = Ink; s.Clock = null; s.Awaiting = 0;
        s.ChStart = 1; s.ChMax = 25; s.ChNow = 1; s.Slots = 5; s.InParty = -1;
        return s;
    }

    static int Window(int ox, int oy, int tab, RailState rs)
    {
        OX = ox; OY = oy;
        Chrome(tab, false, null);
        Rail(rs);
        int top = ChromeH + RailH;
        return tab == 0 ? PageSession(top) : (tab == 1 ? PageMessages(top) : PageSettings(top));
    }

    static void Scene(string path, int tab, RailState rs, int h, string statusLeft, string statusRight)
    {
        Begin(W, h, Ground);
        int bottom = Window(0, 0, tab, rs);
        Console.WriteLine("  tab " + tab + ": content ends at y=" + bottom + ", page region ends at " + (h - StatusH));
        StatusBar(h - StatusH, statusLeft, statusRight);
        Frame(h);
        End(path);
    }

    static void Collapsed(string path, RailState rs, string note)
    {
        int h = ChromeH + RailH;
        Begin(W, h, Ground);
        Chrome(0, true, note);
        Rail(rs);
        Frame(h);
        End(path);
    }

    // zoom <in.png> <out.png> x y w h scale  - nearest-neighbour crop, for judging hinting
    static void Zoom(string[] a)
    {
        int x = int.Parse(a[3]), y = int.Parse(a[4]), w = int.Parse(a[5]), h = int.Parse(a[6]), s = int.Parse(a[7]);
        using (Bitmap src = new Bitmap(a[1]))
        using (Bitmap dst = new Bitmap(w * s, h * s, PixelFormat.Format24bppRgb))
        using (Graphics gg = Graphics.FromImage(dst))
        {
            gg.InterpolationMode = InterpolationMode.NearestNeighbor;
            gg.PixelOffsetMode = PixelOffsetMode.Half;
            gg.DrawImage(src, new Rectangle(0, 0, w * s, h * s), new Rectangle(x, y, w, h), GraphicsUnit.Pixel);
            dst.Save(a[2], ImageFormat.Png);
        }
        Console.WriteLine("wrote " + a[2]);
    }

    // stack <out.png> <label1> <in1.png> <label2> <in2.png> ...  - same crop of several variants, one under another
    static void Stack(string[] a)
    {
        int n = (a.Length - 2) / 2;
        Bitmap[] imgs = new Bitmap[n];
        int w = 0, h = 0;
        for (int i = 0; i < n; i++) { imgs[i] = new Bitmap(a[3 + i * 2]); w = Math.Max(w, imgs[i].Width); h += imgs[i].Height + 22; }
        using (Bitmap dst = new Bitmap(w, h, PixelFormat.Format24bppRgb))
        using (Graphics gg = Graphics.FromImage(dst))
        using (Font lf = new Font("Consolas", 9f))
        {
            gg.Clear(Color.FromArgb(40, 40, 40));
            int y = 0;
            for (int i = 0; i < n; i++)
            {
                TextRenderer.DrawText(gg, a[2 + i * 2], lf, new Point(6, y + 3), Color.FromArgb(230, 230, 230), TF);
                y += 22;
                gg.DrawImageUnscaled(imgs[i], 0, y);
                y += imgs[i].Height;
                imgs[i].Dispose();
            }
            dst.Save(a[1], ImageFormat.Png);
        }
        Console.WriteLine("wrote " + a[1]);
    }

    static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "zoom") { Zoom(args); return; }
        if (args.Length > 0 && args[0] == "stack") { Stack(args); return; }
        fontRoot = args[0];
        string outDir = args[1];
        string before = args.Length > 2 ? args[2] : "-";
        PickFonts(args.Length > 3 ? args[3] : "plexm", args.Length > 4 ? args[4] : "martian");
        Directory.CreateDirectory(outDir);

        // measure the tallest page first so every tab shares one window height
        Begin(W, 900, Ground);
        int b0 = PageSession(ChromeH + RailH);
        int b1 = PageMessages(ChromeH + RailH);
        int b2 = PageSettings(ChromeH + RailH);
        g.Dispose(); bmp.Dispose();
        int pageBottom = Math.Max(b0, Math.Max(b1, b2));
        int HWin = pageBottom + StatusH;
        Console.WriteLine("natural page bottoms: session " + b0 + ", messages " + b1 + ", settings " + b2 + "  -> window " + W + " x " + HWin);

        string adv = "$WTS  Испытания схемы 4 этаж / 8 очков восхождения / 5div // ОПЛАТА ПОСЛЕ — СКАМ ГИЛЬД-РЕПОРТ";
        Scene(Path.Combine(outDir, "1-session-running.png"), 0, Running(), HWin, adv, "шлюз отвечает, 2,1 с");
        Scene(Path.Combine(outDir, "2-session-idle.png"), 0, Idle(), HWin, "горячие клавиши F8 / F9 работают", "шлюз включён, решений ещё не было");
        Scene(Path.Combine(outDir, "3-messages.png"), 1, Idle(), HWin, "Слот 1 выбран.", "шлюз включён, решений ещё не было");
        Scene(Path.Combine(outDir, "4-settings.png"), 2, Idle(), HWin, "горячие клавиши F8 / F9 работают", "шлюз включён, решений ещё не было");
        Collapsed(Path.Combine(outDir, "5-collapsed-running.png"), Running(), "/trade 7 ru");
        Collapsed(Path.Combine(outDir, "6-collapsed-idle.png"), Idle(), null);

        // side by side with the real window, 1:1
        if (before != "-" && File.Exists(before))
        {
            using (Image old = Image.FromFile(before))
            {
                int m = 40, capH = 34;
                int cw = m + old.Width + m + W + m;
                int chh = capH + Math.Max(old.Height, HWin + m + capH + ChromeH + RailH) + m;
                Color back = H("1C1B19");
                Color capC = H("B4AFA6");
                Begin(cw, chh, back);
                Font cf = BM(10.5f);
                T("Сейчас   " + old.Width + " × " + old.Height, cf, capC, m, 24);
                g.DrawImageUnscaled(old, m, capH);
                int nx = m + old.Width + m;
                T("Будет   " + W + " × " + HWin, cf, capC, nx, 24);
                Fill(nx, capH, W, HWin, Ground);
                Window(nx, capH, 0, Running());
                StatusBar(HWin - StatusH, adv, "шлюз отвечает, 2,1 с");
                Frame(HWin);
                int cy = capH + HWin + m;
                OX = 0; OY = 0;
                T("Свёрнуто   " + W + " × " + (ChromeH + RailH), cf, capC, nx, cy + 24);
                Fill(nx, cy + capH, W, ChromeH + RailH, Ground);
                OX = nx; OY = cy + capH;
                Chrome(0, true, "/trade 7 ru");
                Rail(Running());
                Frame(ChromeH + RailH);
                OX = 0; OY = 0;
                double a0 = (double)old.Width * old.Height, a1 = (double)W * HWin, a2 = (double)W * (ChromeH + RailH);
                Console.WriteLine("area: before " + a0 + ", after " + a1 + " (" + Math.Round(100 - a1 / a0 * 100) + "% smaller), collapsed " + a2 + " (" + Math.Round(100 - a2 / a0 * 100) + "% smaller)");
                End(Path.Combine(outDir, "0-compare.png"));
            }
        }
    }
}
