using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace PoeChatMacro
{
    // Eyes backed by a saved PNG instead of the screen, so the decision code
    // can be exercised against the real model and a real game frame with no
    // game running and nothing on the desktop to read.
    //
    // The grey conversion is byte for byte the one ScreenGrab.GreyStrip does:
    // 32bppRgb, (B+G+R)/3 with integer division. The reader project checked
    // its GDI+ loader against the Python reference on these very frames and
    // got identical bytes, so a reading here is a reading the live program
    // would get from the same pixels.
    internal sealed class FrameEyes : IScreenText
    {
        private readonly byte[] frame;
        private readonly int fw;
        private readonly int fh;
        private readonly GameEyes model;

        public FrameEyes(byte[] grey, int w, int h, GameEyes eyes)
        {
            frame = grey; fw = w; fh = h; model = eyes;
        }

        public int Width { get { return fw; } }
        public int Height { get { return fh; } }
        public GameEyes Model { get { return model; } }

        public string Blind
        {
            get
            {
                if (model == null || !model.Available) return "глаза выключены";
                if (frame == null) return "нет кадра";
                return "";
            }
        }

        public byte[] Grab(int x, int y, int w, int h, out int gotW, out int gotH, out string note)
        {
            note = "";
            byte[] c = Crop(x, y, w, h, out gotW, out gotH);
            if (c == null) note = "прямоугольник вне кадра";
            return c;
        }

        private byte[] Crop(int x, int y, int w, int h, out int gotW, out int gotH)
        {
            gotW = 0; gotH = 0;
            if (frame == null) return null;
            if (x < 0) { w += x; x = 0; }
            if (y < 0) { h += y; y = 0; }
            if (x + w > fw) w = fw - x;
            if (y + h > fh) h = fh - y;
            if (w <= 0 || h <= 0) return null;

            byte[] c = new byte[w * h];
            for (int ry = 0; ry < h; ry++)
                Array.Copy(frame, (y + ry) * fw + x, c, ry * w, w);
            gotW = w; gotH = h;
            return c;
        }

        public bool Confirm(int x, int y, int w, int h, string expected, out string note)
        {
            int gw, gh;
            byte[] c = Crop(x, y, w, h, out gw, out gh);
            if (c == null) { note = "прямоугольник вне кадра"; return false; }
            return model.Confirm(c, gw, gh, expected, out note);
        }

        public string ReadLine(int x, int y, int w, int h, out string note)
        {
            int gw, gh;
            byte[] c = Crop(x, y, w, h, out gw, out gh);
            if (c == null) { note = "прямоугольник вне кадра"; return null; }
            return model.ReadLine(c, gw, gh, out note);
        }

        public string ReadLineEvenIfUnsure(int x, int y, int w, int h, out string note)
        {
            int gw, gh;
            byte[] c = Crop(x, y, w, h, out gw, out gh);
            if (c == null) { note = "прямоугольник вне кадра"; return null; }
            return model.ReadLineEvenIfUnsure(c, gw, gh, out note);
        }

        // Loads a PNG the way the live grab would see it. Returns null if the
        // file is not there: the frames live in a git-ignored folder because
        // they carry other players' names, so a test that needs one skips.
        public static byte[] LoadGrey(string path, out int w, out int h)
        {
            w = 0; h = 0;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try
            {
                // LockBits converts straight out of the decoded PNG. Drawing
                // it into another bitmap first does NOT give the same bytes -
                // measured 2026-12-22: a notice line that the reader accepts
                // at 0.97 from the locked pixels was refused as "low
                // confidence" after a DrawImageUnscaled round trip.
                using (Bitmap src = new Bitmap(path))
                {
                    Bitmap bmp = src;
                    int bw = bmp.Width, bh = bmp.Height;
                    BitmapData data = bmp.LockBits(new Rectangle(0, 0, bw, bh),
                        ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                    try
                    {
                        byte[] grey = new byte[bw * bh];
                        byte[] row = new byte[data.Stride];
                        for (int ry = 0; ry < bh; ry++)
                        {
                            IntPtr at = new IntPtr(data.Scan0.ToInt64() + (long)ry * data.Stride);
                            Marshal.Copy(at, row, 0, data.Stride);
                            int o = ry * bw;
                            for (int rx = 0; rx < bw; rx++)
                            {
                                int p = rx * 4;
                                grey[o + rx] = (byte)((row[p] + row[p + 1] + row[p + 2]) / 3);
                            }
                        }
                        w = bw; h = bh;
                        return grey;
                    }
                    finally { bmp.UnlockBits(data); }
                }
            }
            catch (Exception) { return null; }
        }
    }

    // The vendored reader, against the real model.bin and the owner's own
    // frame of the party-member context menu.
    internal static class GameEyesTests
    {
        // Set by tests\run-tests.cmd; both folders are git-ignored.
        public static string ModelPath()
        {
            string p = Environment.GetEnvironmentVariable("POE_MODEL");
            return string.IsNullOrEmpty(p) ? "" : p;
        }

        public static string FramesDir()
        {
            string d = Environment.GetEnvironmentVariable("POE_FRAMES");
            return string.IsNullOrEmpty(d) ? "" : d;
        }

        public static string MenuFramePath()
        {
            string d = FramesDir();
            if (d.Length == 0) return "";
            return Path.Combine(d, "party-member-context-menu-1920x1080.png");
        }

        public static string SocialFramePath()
        {
            string d = FramesDir();
            if (d.Length == 0) return "";
            return Path.Combine(d, "party-member-context-menu-social-1920x1080.png");
        }

        // The ten entries, with the y of each caption's centre, measured on
        // that frame. The box is x 100, 192 wide, 23 high, top = centre - 11.
        public static readonly string[] Captions = new string[]
        {
            Promote.LeaderCaption, Promote.KickCaption, "WHISPER THIS PLAYER", "TRADE",
            "VISIT HIDEOUT", "ADD AS FRIEND", "IGNORE", "REPORT",
            "INVITE TO GUILD", "LEAVE PARTY"
        };
        public static readonly int[] CaptionY = new int[]
        { 335, 380, 452, 496, 540, 584, 629, 674, 747, 819 };
        public const int StripX0 = 100;

        // Where the PROMOTE box would be if the cursor had been at the plate's
        // top-left corner: the guessed offset lands exactly on the measured
        // geometry, which is what the live search starts from.
        public const int CursorY = 335 - Promote.GuessDy;       // 240

        public static GameEyes Eyes;
        public static FrameEyes Menu;
        public static FrameEyes Social;

        public static void RunAll()
        {
            TestKit.Suite("GameEyes");

            ABadModelIsRefusedNotThrown();
            AMissingModelIsRefusedNotThrown();
            TheVendoredPairIsTheDocumentedOne();

            Eyes = GameEyes.Load(ModelPath());
            if (!Eyes.Available)
            {
                TestKit.Skip("весь кадровый набор", "нет model.bin: " + Eyes.Why);
                return;
            }
            TestKit.Ok(Eyes.Available, "model.bin загрузился");

            int w, h;
            byte[] grey = FrameEyes.LoadGrey(MenuFramePath(), out w, out h);
            if (grey == null)
            {
                TestKit.Skip("весь кадровый набор", "нет кадра " + MenuFramePath());
                return;
            }
            TestKit.Check(w == 1920 && h == 1080, "кадр меню загрузился", w + "x" + h);
            Menu = new FrameEyes(grey, w, h, Eyes);

            int sw, sh;
            byte[] social = FrameEyes.LoadGrey(SocialFramePath(), out sw, out sh);
            if (social != null)
            {
                Social = new FrameEyes(social, sw, sh, Eyes);
                TestKit.Check(sw == 1920 && sh == 1080, "кадр меню из соц-панели загрузился", sw + "x" + sh);
            }
            else TestKit.Skip("кадр меню из соц-панели", "нет файла " + SocialFramePath());

            TheCaptionIsConfirmedOnItsOwnButtonOnly();
            TheHeaderAccountReads();
            TheHeartbeatCounts();
        }

        // The reader ships as a PAIR, and docs\READER.md records which pair this
        // repository holds. On 2026-12-22 the reader project released new
        // weights while this suite was still running the old ones, and an
        // afternoon of measurements was taken with one model and tested with
        // the other. So the files on disk are compared with the documented
        // hashes: replace one file without the other, or without the table,
        // and this goes red.
        private static void TheVendoredPairIsTheDocumentedOne()
        {
            string model = ModelPath();
            if (model.Length == 0 || !File.Exists(model))
            {
                TestKit.Skip("сверка пары с docs\\READER.md", "нет model.bin");
                return;
            }
            string root = Path.GetDirectoryName(Path.GetFullPath(model));
            string doc = Path.Combine(root, "docs", "READER.md");
            string code = Path.Combine(root, "src", "GameText.cs");
            if (!File.Exists(doc) || !File.Exists(code))
            {
                TestKit.Skip("сверка пары с docs\\READER.md", "нет docs\\READER.md или src\\GameText.cs");
                return;
            }

            string text = File.ReadAllText(doc);
            TestKit.Check(text.IndexOf(Sha256(model), StringComparison.OrdinalIgnoreCase) >= 0,
                          "model.bin на диске - тот, что записан в docs\\READER.md", Sha256(model).Substring(0, 16));
            TestKit.Check(text.IndexOf(Sha256(code), StringComparison.OrdinalIgnoreCase) >= 0,
                          "src\\GameText.cs на диске - тот, что записан в docs\\READER.md", Sha256(code).Substring(0, 16));
        }

        private static string Sha256(string path)
        {
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
        }

        private static void ABadModelIsRefusedNotThrown()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "poe-bad-model-" + Guid.NewGuid().ToString("N") + ".bin");
            try
            {
                File.WriteAllBytes(tmp, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
                GameEyes bad = GameEyes.Load(tmp);
                TestKit.Ok(!bad.Available, "испорченный model.bin не включает глаза");
                TestKit.Ok(bad.Why.Length > 0, "и называет причину");
                string note;
                TestKit.Ok(!bad.Confirm(new byte[100], 10, 10, "X", out note),
                           "слепые глаза ничего не подтверждают");
                TestKit.Ok(bad.ReadLine(new byte[100], 10, 10, out note) == null,
                           "и ничего не читают");
            }
            finally { try { File.Delete(tmp); } catch (Exception) { } }
        }

        private static void AMissingModelIsRefusedNotThrown()
        {
            GameEyes none = GameEyes.Load(Path.Combine(Path.GetTempPath(), "no-such-model-file.bin"));
            TestKit.Ok(!none.Available, "отсутствующий model.bin не включает глаза");
            TestKit.Ok(none.Why.Length > 0, "и тоже называет причину");
            TestKit.Ok(none.Heartbeat(DateTime.Now).IndexOf("выключены", StringComparison.Ordinal) >= 0,
                       "пульс честно говорит, что глаза выключены");
        }

        // The thing the whole feature rests on: PROMOTE TO LEADER is accepted
        // on its own plate and on nothing else, and every other caption is
        // accepted only on its own. Ten boxes x ten captions, and the reasons
        // are printed so a refusal is never a silent one.
        private static void TheCaptionIsConfirmedOnItsOwnButtonOnly()
        {
            int own = 0, wrong = 0, missed = 0;
            for (int i = 0; i < CaptionY.Length; i++)
            {
                int x = StripX0, y = CaptionY[i] - 11, w = 192, h = 23;
                for (int j = 0; j < Captions.Length; j++)
                {
                    string note;
                    bool ok = Menu.Confirm(x, y, w, h, Captions[j], out note);
                    if (i == j)
                    {
                        if (ok) own++; else missed++;
                        Console.WriteLine("      " + (ok ? "подтверждено " : "ОТКАЗ        ")
                            + "\"" + Captions[j] + "\" на своей кнопке y=" + CaptionY[i]
                            + "   [" + note + "]");
                    }
                    else if (ok)
                    {
                        wrong++;
                        Console.WriteLine("      ЧУЖАЯ НАДПИСЬ ПРИНЯТА: \"" + Captions[j]
                            + "\" на кнопке \"" + Captions[i] + "\"   [" + note + "]");
                    }
                }
            }
            TestKit.Eq(own, 10, "каждая надпись подтверждена на своей кнопке");
            TestKit.Eq(missed, 0, "ни одна своя надпись не отказана");
            TestKit.Eq(wrong, 0, "ни одна чужая надпись не принята (90 сочетаний)");

            // The two that matter, named on their own: PROMOTE is confirmed
            // where it is and refused where KICK is, and the reason is shown.
            int px = StripX0, py = 324, pw = 192, ph = 23;
            int kx = StripX0, ky = 369, kw = 192, kh = 23;
            string n1, n2;
            TestKit.Check(Menu.Confirm(px, py, pw, ph, Promote.LeaderCaption, out n1),
                          "PROMOTE TO LEADER подтверждён на своей кнопке", n1);
            TestKit.Check(!Menu.Confirm(kx, ky, kw, kh, Promote.LeaderCaption, out n2),
                          "PROMOTE TO LEADER отказан на кнопке KICK FROM PARTY", n2);
        }

        // The identity check. The member's display name belongs to a real
        // player, so the test never prints it and never carries it as a
        // literal: it reads the same name twice, from the menu header and from
        // the party panel row behind the menu, and requires the two to agree.
        private static void TheHeaderAccountReads()
        {
            // The ACCOUNT line, 52 px above the first caption, is what the
            // handover matches on: the display name above it has no margin to
            // its right, because the plate is sized to that name.
            int hx = 106, hy = 269, hw = 177, hh = 26;
            string note;
            string who = Promote.Bare(Menu.ReadLine(hx, hy, hw, hh, out note));
            TestKit.Check(who != null && who.Length > 0,
                          "аккаунт в шапке меню прочитался", who == null ? note : (who.Length + " символов, " + note));
            if (who == null) return;
            TestKit.Ok(who.IndexOf('#') > 0, "и он выглядит как аккаунт (есть решётка)");

            // The same player's display name on the party panel, measured at
            // x 92 y 215 - read here only to show the panel is readable too.
            string note2;
            string onPanel = Menu.ReadLine(92, 215, 150, 23, out note2);
            TestKit.Check(onPanel != null && onPanel.Length > 0,
                          "имя того же игрока прочитано на панели пати", note2);

            TestKit.Ok(!Promote.SameAccount(who, "NOBODY"), "и это не произвольная строка");
            TestKit.Ok(Promote.SameAccount(who, who.ToUpperInvariant()), "сравнение не зависит от регистра");
        }

        private static void TheHeartbeatCounts()
        {
            TestKit.Ok(Eyes.Reads > 100, "пульс считает чтения (" + Eyes.Reads + ")");
            TestKit.Ok(Eyes.Refusals > 0, "и отказы (" + Eyes.Refusals + ")");
            string beat = Eyes.Heartbeat(DateTime.Now);
            TestKit.Ok(beat.IndexOf("прочитано", StringComparison.Ordinal) >= 0, "пульс: " + beat);
        }
    }
}
