// GameText.cs - reads one line of Path of Exile 2 screen text from a grey rectangle.
//
// C# 5, .NET Framework 4.x, mscorlib only: copy this file into the program that needs it,
// load model.bin once with GameTextReader.Load and call Read on a grey rectangle
// (grey = (B+G+R)/3 with integer division, row-major, as ScreenGrab.GreyStrip makes it).
//
// The specification is the Python reference in ocr/model:
//   Preprocess = preprocess.preprocess, step by step in double precision;
//   Forward    = model.CRNN.forward (conv3x3 + folded BatchNorm + ReLU + max-pool, BiLSTM, Linear);
//   Decode     = model.greedy.
// Read adds the refusal rules on top. A GameTextReader holds no per-call state (only the
// MaxThreads setting can change after Load), so one instance may serve several threads.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace PoeOcr
{
    public sealed class ReadResult
    {
        public bool Refused;        // authoritative: true = do not trust Text
        public string Text;         // the reading ("" if there was none); kept on refusals for diagnostics
        public string Reason;       // why it was refused, "" when accepted
        public double MinCharConf;  // lowest per-character probability (0 when there are no characters)
        public double GapRisk;      // largest 1 - p(blank) over the blank frames
        public double MinStemConf;  // lowest probability among the characters I, l and | (1 when there are none)
    }

    public sealed class GameTextReader
    {
        public const int HeightOut = 32;     // preprocess.H_OUT
        public const int MaxWidth = 1600;    // preprocess.MAX_W
        private const double Ink = 0.30;     // preprocess.INK
        private const double Margin = 0.6;   // preprocess.MARGIN
        private const double Side = 0.3;     // preprocess.SIDE
        private const int ConvTile = 16;     // output columns per parallel work item (even)

        private readonly string alphabet;
        private readonly ConvLayer[] convs;
        private readonly int finalHeight;    // feature-map height after the last pool (2)
        private readonly int hidden;
        private readonly LstmDirection forwardDir;
        private readonly LstmDirection backwardDir;
        private readonly double[][] fcW;     // [classes][2*hidden]
        private readonly double[] fcB;
        private readonly float confMin;
        private readonly float gapMax;
        private int maxThreads = Environment.ProcessorCount;

        /// <summary>Class k >= 1 is Alphabet[k-1]; class 0 is the CTC blank.</summary>
        public string Alphabet { get { return alphabet; } }
        /// <summary>General-text profile (more readings, still 0 wrong on the frozen val set):
        /// chosen by calibrate.py's rule on tune half B with val-free rectangles
        /// (runs/calib_r5_safe/calibration.md). Use as Read(grey, w, h, GeneralConfMin, GeneralGapMax).</summary>
        public const double GeneralConfMin = 0.70;
        public const double GeneralGapMax = 0.50;

        /// <summary>The stem characters: a capital I, a lower-case l and a pipe are each one
        /// vertical stroke and differ by one or two pixels of height (at ppem 16 an l is about
        /// 1.3 px taller than an I). They are the reader's commonest confusion between two
        /// letters, and two player names can differ by exactly that.</summary>
        public const string StemCharacters = "Il|";
        /// <summary>Floor of ReadName for the stem characters. Chosen by a rule fixed beforehand -
        /// the lowest floor at which the strict gate accepts no I/l/| swap - on 7500 fresh synthetic
        /// names (runs/probes/stemcal): swaps occur up to 0.983, so the floor is 0.99, and it costs
        /// about 8 % of the correct names. A smaller sample had suggested 0.92.</summary>
        public const double NameStemMin = 0.99;

        public double ConfMin { get { return confMin; } }
        public double GapMax { get { return gapMax; } }

        /// <summary>Threads used inside one Read/Forward. Results do not depend on it.</summary>
        public int MaxThreads
        {
            get { return maxThreads; }
            set { maxThreads = value < 1 ? 1 : value; }
        }

        // ------------------------------------------------------------------ loading

        /// <summary>Parses model.bin (see export.py). Throws InvalidDataException on any mismatch.</summary>
        public static GameTextReader Load(string modelPath)
        {
            if (modelPath == null) throw new ArgumentNullException("modelPath");
            return new GameTextReader(new ModelFile(File.ReadAllBytes(modelPath), modelPath));
        }

        private GameTextReader(ModelFile f)
        {
            f.ExpectTag("POCR", "magic");
            int version = f.ReadInt("version");
            if (version != 1) throw f.Error("version " + version + " is not supported (expected 1)");

            int nbytes = f.ReadCount("alphabet byte count", 1, 1 << 16);
            alphabet = f.ReadUtf8(nbytes, "alphabet");

            int hOut = f.ReadInt("H_OUT");
            if (hOut != HeightOut) throw f.Error("H_OUT is " + hOut + ", the preprocessing makes " + HeightOut);

            int nconv = f.ReadCount("conv layer count", 1, 32);
            convs = new ConvLayer[nconv];
            int channels = 1, height = HeightOut;
            for (int i = 0; i < nconv; i++)
            {
                convs[i] = ReadConv(f, i, channels);
                channels = convs[i].Cout;
                if (convs[i].PoolH > 0) height /= convs[i].PoolH;
                if (height < 1) throw f.Error("conv " + i + ": pooling leaves no rows");
            }
            finalHeight = height;

            int lstmIn = f.ReadInt("lstm input size");
            if (lstmIn != channels * finalHeight)
                throw f.Error("lstm input size is " + lstmIn + ", the conv stack gives " + channels + "x" + finalHeight);
            hidden = f.ReadCount("lstm hidden size", 1, 4096);
            forwardDir = ReadLstm(f, lstmIn, hidden, "lstm forward");
            backwardDir = ReadLstm(f, lstmIn, hidden, "lstm backward");

            int fcIn = f.ReadInt("fc input size");
            int fcOut = f.ReadInt("fc output size");
            if (fcIn != 2 * hidden) throw f.Error("fc input size is " + fcIn + ", expected " + (2 * hidden));
            if (fcOut != alphabet.Length + 1)
                throw f.Error("fc output size is " + fcOut + ", the alphabet needs " + (alphabet.Length + 1));
            fcW = f.ReadMatrix(fcOut, fcIn, "fc weights");
            fcB = f.ReadVector(fcOut, "fc bias");

            confMin = f.ReadFloat("conf_min");
            gapMax = f.ReadFloat("gap_max");
            f.ExpectTag("END!", "end marker");
            if (f.Remaining != 0) throw f.Error(f.Remaining + " unexpected bytes after END!");
        }

        private static ConvLayer ReadConv(ModelFile f, int index, int expectCin)
        {
            string what = "conv " + index;
            ConvLayer c = new ConvLayer();
            c.Cin = f.ReadInt(what + " cin");
            c.Cout = f.ReadCount(what + " cout", 1, 4096);
            c.PoolH = f.ReadInt(what + " pool_h");
            c.PoolW = f.ReadInt(what + " pool_w");
            if (c.Cin != expectCin) throw f.Error(what + ": cin is " + c.Cin + ", expected " + expectCin);
            bool noPool = c.PoolH == 0 && c.PoolW == 0;
            if (!noPool && (c.PoolH < 1 || c.PoolW < 1))
                throw f.Error(what + ": bad pool " + c.PoolH + "x" + c.PoolW);

            // file order w[cout][cin][3][3] -> W[cout][(ky*3+kx)*cin + ci], the order of a patch
            double[] raw = f.ReadVector(c.Cout * c.Cin * 9, what + " weights");
            c.W = new double[c.Cout][];
            for (int co = 0; co < c.Cout; co++)
            {
                double[] row = new double[9 * c.Cin];
                for (int ci = 0; ci < c.Cin; ci++)
                    for (int tap = 0; tap < 9; tap++)
                        row[tap * c.Cin + ci] = raw[(co * c.Cin + ci) * 9 + tap];
                c.W[co] = row;
            }
            c.B = f.ReadVector(c.Cout, what + " bias");
            return c;
        }

        private static LstmDirection ReadLstm(ModelFile f, int input, int hidden, string what)
        {
            LstmDirection d = new LstmDirection();
            d.Wih = f.ReadMatrix(4 * hidden, input, what + " w_ih");
            d.Whh = f.ReadMatrix(4 * hidden, hidden, what + " w_hh");
            d.B = f.ReadVector(4 * hidden, what + " bias");
            return d;
        }

        // ------------------------------------------------------------------ reading

        /// <summary>Reads the one text line in a grey rectangle, or refuses (strict profile:
        /// the thresholds stored in model.bin).</summary>
        public ReadResult Read(byte[] grey, int width, int height)
        {
            return Read(grey, width, height, confMin, gapMax);
        }

        /// <summary>
        /// Menu / known-caption mode: accepted only when the line reads exactly as
        /// <paramref name="expected"/>. Confidence thresholds are not applied - a misread cannot
        /// turn into a whole different caption - but the 1-px stability check is.
        /// </summary>
        public ReadResult ReadExpected(byte[] grey, int width, int height, string expected)
        {
            if (expected == null) throw new ArgumentNullException("expected");
            CheckImage(grey, width, height);
            Reading main = ReadOnce(grey, width, height);
            ReadResult res = ResultOf(main);
            if (main.Why != null) return Refuse(res, "no text: " + main.Why);
            if (main.Text.Trim().Length == 0) return Refuse(res, "empty");
            // A different caption is refused after this one pass: the four stability passes
            // could only refuse it again. (Before the third release they ran first, so such a
            // refusal could carry the reason "unstable: ..."; Refused itself never differed.)
            if (main.Text != expected) return Refuse(res, "not the expected text");
            string other = UnstableReading(grey, width, height, main.Text);
            if (other != null) return Refuse(res, "unstable: " + other);
            return res;
        }

        /// <summary>
        /// Sentence mode: accepted when the line CONTAINS <paramref name="sentence"/> and still
        /// contains it when the rectangle loses one edge column or row. Like ReadExpected, the
        /// confidence thresholds are not applied - a misread cannot turn into a whole different
        /// sentence - so pass a sentence of several words, not a fragment or a short name. For a
        /// line that begins with something unknown (a player's name) or ends in interface
        /// furniture (a dismiss cross). ONLY the sentence is confirmed: the rest of Text is an
        /// unthresholded reading and may differ between the variants.
        /// </summary>
        public ReadResult ReadContaining(byte[] grey, int width, int height, string sentence)
        {
            return ReadContaining(grey, width, height, sentence, false);
        }

        /// <summary>ReadContaining with a choice of comparison: ordinal, or ordinal ignoring case
        /// (small-caps text is returned in upper case, so a caller that knows the wording but not
        /// the face may want the latter).</summary>
        public ReadResult ReadContaining(byte[] grey, int width, int height, string sentence, bool ignoreCase)
        {
            if (sentence == null) throw new ArgumentNullException("sentence");
            if (sentence.Trim().Length == 0) throw new ArgumentException("the sentence is empty", "sentence");
            StringComparison how = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            CheckImage(grey, width, height);
            Reading main = ReadOnce(grey, width, height);
            ReadResult res = ResultOf(main);
            if (main.Why != null) return Refuse(res, "no text: " + main.Why);
            if (main.Text.IndexOf(sentence, how) < 0) return Refuse(res, "does not contain the expected text");
            foreach (int[] b in EdgeVariants(width, height))
            {
                if (b[2] < 4 || b[3] < 6) continue;
                Reading v = ReadOnce(Crop(grey, width, b[0], b[1], b[2], b[3]), b[2], b[3]);
                if (v.Why != null || v.Text.IndexOf(sentence, how) < 0) return Refuse(res, "unstable: " + v.Text);
            }
            return res;
        }

        /// <summary>
        /// Band version of ReadExpected: finds the text that reads exactly as
        /// <paramref name="expected"/> anywhere inside a rectangle that holds several lines and
        /// possibly several columns of text (a context menu with a panel beside it), and returns
        /// the centre of its ink, counted from the rectangle's top left corner. Candidates are
        /// groups of glyphs standing side by side (see TextBoxes); each is cut out with the
        /// margin the single-line reader wants and passed to ReadExpected. So a caption is
        /// confirmed here exactly when ReadExpected confirms that cut - stability check
        /// included, no confidence thresholds - and a candidate that reads as something else
        /// costs one pass. Candidates are tried top to bottom, then left to right; the first
        /// that confirms wins. False when none does.
        /// </summary>
        public bool FindExpected(byte[] grey, int width, int height, string expected, out int centreX, out int centreY)
        {
            if (expected == null) throw new ArgumentNullException("expected");
            CheckImage(grey, width, height);
            centreX = 0;
            centreY = 0;
            if (height < 6 || width < 4 || expected.Trim().Length == 0) return false;
            foreach (int[] box in TextBoxes(grey, width, height))
            {
                // a candidate far too short or too long for the caption cannot be it: a character
                // with its share of spacing is between a quarter of and 1.6 times the glyph height wide
                double perChar = (double)box[6] / (expected.Length * box[7]);
                if (perChar < 0.25 || perChar > 1.6) continue;
                ReadResult r = ReadExpected(Crop(grey, width, box[0], box[1], box[2], box[3]), box[2], box[3], expected);
                if (r.Refused) continue;
                centreX = box[4];
                centreY = box[5];
                return true;
            }
            return false;
        }

        /// <summary>FindExpected for a caller that only needs the row.</summary>
        public bool FindExpected(byte[] grey, int width, int height, string expected, out int centreY)
        {
            int centreX;
            return FindExpected(grey, width, height, expected, out centreX, out centreY);
        }

        private const int MaxGlyphs = 20000;     // a band with more components than this is not a text band
        private const int HatSize = 15;          // top-hat window: wider than any stroke, narrower than a plate

        // Candidate rectangles of a band, top to bottom then left to right, each as
        // { x0, y0, width, height, centreX, centreY, inkWidth, glyphHeight }.
        // Ink here is LOCAL: a pixel brighter than everything a HatSize window can be slid under
        // (a morphological top-hat), not Preprocess's row-wide residual - that one is right for
        // a rectangle holding one line, and in a wide band it loses a dim caption wherever the
        // same rows cross something bright. The cut handed to ReadExpected is normalised by
        // Preprocess as usual, so this only decides WHERE to look.
        // The glyphs are the connected components of the ink. Two glyphs belong to one candidate
        // when their rows overlap by half the lower one, neither is more than 2.5 times as tall
        // as the other, and the gap between them is no wider than 0.8 of the LOWER one's height
        // (a word gap is 0.5-0.6 of a capital's height; the flourish at the end of a menu button
        // stands 0.9 away from the longest caption, and measuring by the lower glyph keeps a tall
        // ornament from pulling a caption into its group). Every measure is relative to
        // the glyphs themselves, so the rule does not depend on the screen resolution or on what
        // else the band holds. Not glyphs: components under five rows (dots, rules, underlines)
        // or over 96 (plates), components more than four times as wide as high (rules, the top
        // of a button) and components that enclose three or more others (a button's frame around
        // its caption). The padding of 1.2 heights to each side and 0.6 above and below brings
        // the dots and commas back into the cut.
        internal static List<int[]> TextBoxes(byte[] grey, int w, int h)
        {
            // 0. polarity as Preprocess decides it (text is the stronger extreme tail), then the
            //    top-hat; the threshold is a quarter of the brightest strokes, kept between 14 and
            //    48 grey levels so that a white label elsewhere cannot hide a grey caption
            int[] hist = new int[256];
            for (int i = 0; i < grey.Length; i++) hist[grey[i]]++;
            int med = HistRank(hist, grey.Length, 0.5);
            bool dark = med - HistRank(hist, grey.Length, 0.01) > 1.15 * (HistRank(hist, grey.Length, 0.99) - med);
            byte[] img = grey;
            if (dark)
            {
                img = new byte[grey.Length];
                for (int i = 0; i < img.Length; i++) img[i] = (byte)(255 - grey[i]);
            }
            byte[] opened = Slide(Slide(img, w, h, HatSize, false), w, h, HatSize, true);
            byte[] r = new byte[img.Length];
            Array.Clear(hist, 0, 256);
            for (int i = 0; i < img.Length; i++)
            {
                int v = img[i] - opened[i];
                r[i] = (byte)(v < 0 ? 0 : v);
                hist[r[i]]++;
            }
            double floor = Math.Min(Math.Max(14.0, 0.25 * HistRank(hist, img.Length, 0.998)), 48.0);

            // 1. connected components, 8 neighbours, two passes with union-find
            int[] label = new int[w * h];
            List<int> parent = new List<int>();
            parent.Add(0);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (!(r[y * w + x] > floor)) continue;
                    int best = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = k == 0 ? x - 1 : x - 2 + k, ny = k == 0 ? y : y - 1;   // W, NW, N, NE
                        if (nx < 0 || nx >= w || ny < 0) continue;
                        int l = label[ny * w + nx];
                        if (l == 0) continue;
                        l = Root(parent, l);
                        if (best == 0) best = l;
                        else if (l != best)
                        {
                            int lo = Math.Min(best, l), hi = Math.Max(best, l);
                            parent[hi] = lo;
                            best = lo;
                        }
                    }
                    if (best == 0)
                    {
                        best = parent.Count;
                        parent.Add(best);
                    }
                    label[y * w + x] = best;
                }
            Dictionary<int, int[]> comp = new Dictionary<int, int[]>();   // root -> minX, minY, maxX, maxY
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int l = label[y * w + x];
                    if (l == 0) continue;
                    l = Root(parent, l);
                    int[] c;
                    if (!comp.TryGetValue(l, out c))
                    {
                        comp[l] = new[] { x, y, x, y };
                        continue;
                    }
                    if (x < c[0]) c[0] = x;
                    if (x > c[2]) c[2] = x;
                    if (y > c[3]) c[3] = y;
                }
            List<int[]> sized = new List<int[]>();
            foreach (int[] c in comp.Values)
            {
                int gh = c[3] - c[1] + 1, gw = c[2] - c[0] + 1;
                if (gh >= 5 && gh <= 96 && gw <= 4 * gh + 4) sized.Add(c);
            }
            List<int[]> boxes = new List<int[]>();
            if (sized.Count == 0 || sized.Count > MaxGlyphs) return boxes;
            sized.Sort((p, q) => p[0] != q[0] ? p[0].CompareTo(q[0]) : p[1].CompareTo(q[1]));
            List<int[]> glyphs = new List<int[]>();
            for (int i = 0; i < sized.Count; i++)
            {
                int[] c = sized[i];
                int inside = 0;
                if (c[2] - c[0] >= 12 && c[3] - c[1] >= 12)       // too small to be a frame otherwise
                    for (int j = i + 1; j < sized.Count && sized[j][0] <= c[2] && inside < 3; j++)
                    {
                        int[] d = sized[j];
                        if (d[0] > c[0] && d[2] < c[2] && d[1] > c[1] && d[3] < c[3]) inside++;
                    }
                if (inside < 3) glyphs.Add(c);
            }
            if (glyphs.Count == 0) return boxes;

            // 2. glyphs side by side -> one candidate
            int[] group = new int[glyphs.Count];
            for (int i = 0; i < group.Length; i++) group[i] = i;
            for (int i = 0; i < glyphs.Count; i++)
            {
                int[] p = glyphs[i];
                int ph = p[3] - p[1] + 1;
                for (int j = i + 1; j < glyphs.Count; j++)
                {
                    int[] q = glyphs[j];
                    int qh = q[3] - q[1] + 1;
                    int lower = Math.Min(ph, qh);
                    if (q[0] - p[2] - 1 > Math.Max(6, (4 * lower + 2) / 5))
                    {
                        if (q[0] - p[2] - 1 > 96) break;      // sorted by left edge: nothing further can touch p
                        continue;
                    }
                    if (2 * Math.Max(ph, qh) > 5 * lower) continue;        // heights differ by more than 2.5 times
                    int overlap = Math.Min(p[3], q[3]) - Math.Max(p[1], q[1]) + 1;
                    if (2 * overlap < lower) continue;
                    int a = i, b = j;
                    while (group[a] != a) a = group[a];
                    while (group[b] != b) b = group[b];
                    if (a != b) group[Math.Max(a, b)] = Math.Min(a, b);
                }
            }
            Dictionary<int, int[]> merged = new Dictionary<int, int[]>();   // minX, minY, maxX, maxY, tallest, count
            for (int i = 0; i < glyphs.Count; i++)
            {
                int g = i;
                while (group[g] != g) g = group[g];
                int[] c = glyphs[i], m;
                int gh = c[3] - c[1] + 1;
                if (!merged.TryGetValue(g, out m))
                {
                    merged[g] = new[] { c[0], c[1], c[2], c[3], gh, 1 };
                    continue;
                }
                m[0] = Math.Min(m[0], c[0]);
                m[1] = Math.Min(m[1], c[1]);
                m[2] = Math.Max(m[2], c[2]);
                m[3] = Math.Max(m[3], c[3]);
                m[4] = Math.Max(m[4], gh);
                m[5]++;
            }
            foreach (int[] m in merged.Values)
            {
                int gh = m[4], inkW = m[2] - m[0] + 1;
                if (inkW < 2 * gh) continue;                  // a speck or a lone letter
                int padX = Math.Max(8, (int)(1.2 * gh + 0.5)), padY = Math.Max(4, (int)(0.6 * gh + 0.5) + 2);
                int x0 = Math.Max(0, m[0] - padX), x1 = Math.Min(w, m[2] + 1 + padX);
                int y0 = Math.Max(0, m[1] - padY), y1 = Math.Min(h, m[3] + 1 + padY);
                if (y1 - y0 < 6) continue;
                boxes.Add(new[] { x0, y0, x1 - x0, y1 - y0, (m[0] + m[2]) / 2, (m[1] + m[3]) / 2, inkW, gh });
            }
            boxes.Sort((p, q) => p[5] != q[5] ? p[5].CompareTo(q[5]) : p[4].CompareTo(q[4]));
            return boxes;
        }

        // rank(v, q) of preprocess.py - sorted[floor(q * (n - 1))] - from a histogram of bytes
        private static int HistRank(int[] hist, int n, double q)
        {
            long index = (long)Math.Floor(q * (n - 1)), seen = 0;
            for (int v = 0; v < 256; v++)
            {
                seen += hist[v];
                if (seen > index) return v;
            }
            return 255;
        }

        // minimum (or maximum) over a size x size window, the window clipped at the borders
        private static byte[] Slide(byte[] a, int w, int h, int size, bool max)
        {
            int rad = size / 2;
            byte[] t = new byte[a.Length], o = new byte[a.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int lo = Math.Max(0, x - rad), hi = Math.Min(w - 1, x + rad);
                    byte m = a[y * w + lo];
                    for (int k = lo + 1; k <= hi; k++)
                    {
                        byte v = a[y * w + k];
                        if (max ? v > m : v < m) m = v;
                    }
                    t[y * w + x] = m;
                }
            for (int y = 0; y < h; y++)
            {
                int lo = Math.Max(0, y - rad), hi = Math.Min(h - 1, y + rad);
                for (int x = 0; x < w; x++)
                {
                    byte m = t[lo * w + x];
                    for (int k = lo + 1; k <= hi; k++)
                    {
                        byte v = t[k * w + x];
                        if (max ? v > m : v < m) m = v;
                    }
                    o[y * w + x] = m;
                }
            }
            return o;
        }

        private static int Root(List<int> parent, int l)
        {
            int root = l;
            while (parent[root] != root) root = parent[root];
            while (parent[l] != root)
            {
                int next = parent[l];
                parent[l] = root;
                l = next;
            }
            return root;
        }

        private static ReadResult ResultOf(Reading main)
        {
            ReadResult res = new ReadResult();
            res.Text = main.Text;
            res.Reason = "";
            res.MinCharConf = main.MinConf;
            res.GapRisk = main.Gap;
            res.MinStemConf = main.MinStem;
            return res;
        }

        // The four rectangles of the stability check: { x0, y0, width, height }.
        private static int[][] EdgeVariants(int width, int height)
        {
            return new[]
            {
                new[] { 1, 0, width - 1, height },   // drop first column
                new[] { 0, 0, width - 1, height },   // drop last column
                new[] { 0, 1, width, height - 1 },   // drop first row
                new[] { 0, 0, width, height - 1 },   // drop last row
            };
        }

        /// <summary>Reads with explicit refusal thresholds (another profile over the same model):
        /// refuse when the lowest character probability is below <paramref name="minCharConf"/>
        /// or a blank frame's non-blank probability exceeds <paramref name="maxGapRisk"/>.</summary>
        public ReadResult Read(byte[] grey, int width, int height, double minCharConf, double maxGapRisk)
        {
            return Read(grey, width, height, minCharConf, maxGapRisk, 0.0);
        }

        /// <summary>
        /// Name mode: the strict profile of model.bin plus NameStemMin as the floor for the
        /// stem characters. For a name that will be ACTED on as typed - sent to chat, compared
        /// with nothing - where I for l is a different player. It refuses more than Read does:
        /// every name with an l or an I the model is not sure of.
        /// </summary>
        public ReadResult ReadName(byte[] grey, int width, int height)
        {
            return Read(grey, width, height, confMin, gapMax, NameStemMin);
        }

        /// <summary>Read with a third threshold: refuse when a stem character (I, l, |) of the
        /// reading has a probability below <paramref name="minStemConf"/>. 0 switches it off,
        /// which is what the two-threshold Read does.</summary>
        public ReadResult Read(byte[] grey, int width, int height, double minCharConf, double maxGapRisk,
                               double minStemConf)
        {
            CheckImage(grey, width, height);
            Reading main = ReadOnce(grey, width, height);
            ReadResult res = ResultOf(main);

            if (main.Why != null) return Refuse(res, "no text: " + main.Why);
            if (main.Text.Trim().Length == 0) return Refuse(res, "empty");
            if (main.MinConf < minCharConf) return Refuse(res, "low confidence");
            if (main.MinStem < minStemConf) return Refuse(res, "uncertain I or l");
            if (main.Gap > maxGapRisk) return Refuse(res, "possible missing character");
            string other = UnstableReading(grey, width, height, main.Text);
            if (other != null) return Refuse(res, "unstable: " + other);
            return res;
        }

        private static ReadResult Refuse(ReadResult res, string reason)
        {
            res.Refused = true;
            res.Reason = reason;
            return res;
        }

        // The reading must survive losing one edge column or row. Returns the first variant's
        // reading that differs (or "" when the variant finds no text), null when all agree.
        private string UnstableReading(byte[] grey, int width, int height, string text)
        {
            foreach (int[] b in EdgeVariants(width, height))
            {
                if (b[2] < 4 || b[3] < 6) continue;
                Reading v = ReadOnce(Crop(grey, width, b[0], b[1], b[2], b[3]), b[2], b[3]);
                if (v.Why != null || v.Text != text) return v.Text;
            }
            return null;
        }

        private Reading ReadOnce(byte[] grey, int width, int height)
        {
            Reading r = new Reading();
            int w, y0, y1;
            string why;
            bool dark;
            double scale;
            float[] pre = Preprocess(grey, width, height, out w, out why, out dark, out y0, out y1, out scale);
            if (pre == null)
            {
                r.Why = why;
                return r;
            }
            int frames, classes;
            float[] logits = Forward(pre, w, out frames, out classes);
            r.Text = FixScripts(Decode(logits, frames, classes, alphabet, out r.MinConf, out r.Gap, out r.MinStem));
            return r;
        }

        // Latin / Cyrillic look-alikes, pairwise by position. The game draws Cyrillic letters
        // in FrizQuadrata and Latin ones in Fontin, so a look-alike differs only by face, and
        // at small sizes the model sometimes picks the wrong script for one letter of a word
        // (tune c01/c03 read "CКАМ" with a Latin C). No dictionary is involved.
        private const string LatinTwins = "ABCEHKMOPTXYaceopxyr";
        private const string CyrillicTwins = "АВСЕНКМОРТХУасеорхуг";

        /// <summary>
        /// Within each word (a run of letters) the script of the look-alike letters follows
        /// the letters that have no look-alike; when there are none, the majority of the
        /// word's own letters; a word holding unique letters of both scripts is a genuinely
        /// mixed nick and is left as read, as is a tie.
        /// </summary>
        public static string FixScripts(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            StringBuilder sb = new StringBuilder(text);
            int i = 0;
            while (i < sb.Length)
            {
                if (!char.IsLetter(sb[i])) { i++; continue; }
                int j = i;
                while (j < sb.Length && char.IsLetter(sb[j])) j++;
                SetWordScript(sb, i, j);
                i = j;
            }
            return sb.ToString();
        }

        private static void SetWordScript(StringBuilder sb, int from, int to)
        {
            int latinOnly = 0, cyrillicOnly = 0, latin = 0, cyrillic = 0;
            for (int k = from; k < to; k++)
            {
                char c = sb[k];
                bool cyr = c >= '\u0400' && c <= '\u04FF';
                if (cyr) cyrillic++; else latin++;
                bool twin = cyr ? CyrillicTwins.IndexOf(c) >= 0 : LatinTwins.IndexOf(c) >= 0;
                if (!twin)
                {
                    if (cyr) cyrillicOnly++; else latinOnly++;
                }
            }
            int target = 0;                                   // 1 = Latin, 2 = Cyrillic
            if (latinOnly > 0 && cyrillicOnly == 0) target = 1;
            else if (cyrillicOnly > 0 && latinOnly == 0) target = 2;
            else if (latinOnly == 0 && cyrillicOnly == 0)
                target = latin > cyrillic ? 1 : (cyrillic > latin ? 2 : 0);
            if (target == 0) return;
            for (int k = from; k < to; k++)
            {
                char c = sb[k];
                int p = target == 1 ? CyrillicTwins.IndexOf(c) : LatinTwins.IndexOf(c);
                if (p >= 0) sb[k] = target == 1 ? LatinTwins[p] : CyrillicTwins[p];
            }
        }

        private static byte[] Crop(byte[] grey, int width, int x0, int y0, int w, int h)
        {
            byte[] outp = new byte[w * h];
            for (int y = 0; y < h; y++) Buffer.BlockCopy(grey, (y0 + y) * width + x0, outp, y * w, w);
            return outp;
        }

        private static void CheckImage(byte[] grey, int width, int height)
        {
            if (grey == null) throw new ArgumentNullException("grey");
            if (width < 0 || height < 0) throw new ArgumentOutOfRangeException("width", "negative size");
            if ((long)width * height != grey.Length)
                throw new ArgumentException("grey has " + grey.Length + " bytes, width*height is " + ((long)width * height));
        }

        // ------------------------------------------------------------------ preprocess.py

        /// <summary>preprocess.preprocess: grey rectangle -> 32 x outW floats, row-major,
        /// or null with why = "too small" / "no text rows" / "core too thin" / "too wide".</summary>
        public static float[] Preprocess(byte[] grey, int width, int height, out int outW, out string why,
                                         out bool dark, out int coreY0, out int coreY1, out double scale)
        {
            CheckImage(grey, width, height);
            outW = 0;
            why = null;
            dark = false;
            coreY0 = 0;
            coreY1 = 0;
            scale = 0.0;
            int h = height, w = width;
            if (h < 6 || w < 4)
            {
                why = "too small";
                return null;
            }

            // 1.-3. polarity, per-row background, contrast scale
            double[] r = Residual(grey, w, h, out dark, out scale);

            // 4. core band = rows with many rising edges of ink
            int[] tr = RisingEdges(r, w, h);
            int trMax = 0;
            for (int y = 0; y < h; y++) trMax = Math.Max(trMax, tr[y]);
            if (trMax < 2)
            {
                why = "no text rows";
                return null;
            }
            PickCore(tr, Math.Max(2.0, 0.5 * trMax), out coreY0, out coreY1);
            int ch = coreY1 - coreY0;
            if (ch < 3)
            {
                why = "core too thin";
                return null;
            }

            // 5.-6. rows y0-mg .. y1+mg, columns -sd .. w+sd, zero outside the rectangle
            int mg = (int)(Margin * ch + 0.5);
            int sd = (int)(Side * ch + 0.5);
            int chh = ch + 2 * mg, cw = w + 2 * sd;
            int wOut = Math.Max(1, (int)Math.Round((double)cw * HeightOut / chh));  // half to even, like round()
            if (wOut > MaxWidth)
            {
                why = "too wide";
                return null;
            }
            outW = wOut;
            return ResizeClip(Cut(r, w, h, coreY0 - mg, chh, -sd, cw), chh, cw, wOut);
        }

        // Steps 1-3: grey -> (g - per-row background) / s, after inverting dark-on-light text.
        private static double[] Residual(byte[] grey, int w, int h, out bool dark, out double scale)
        {
            // 1. polarity from the global distribution: text is the stronger extreme tail
            double[] g = new double[h * w];
            for (int i = 0; i < g.Length; i++) g[i] = grey[i];
            double[] sorted = SortedCopy(g, 0, g.Length);
            double m = RankSorted(sorted, 0.5);
            double hi = RankSorted(sorted, 0.99) - m, lo = m - RankSorted(sorted, 0.01);
            dark = lo > 1.15 * hi;
            if (dark)
                for (int i = 0; i < g.Length; i++) g[i] = 255.0 - g[i];

            // 2. background: per-row 25th percentile
            double[] r = new double[h * w];
            for (int y = 0; y < h; y++)
            {
                double bg = RankSorted(SortedCopy(g, y * w, w), 0.25);
                for (int x = 0; x < w; x++) r[y * w + x] = g[y * w + x] - bg;
            }

            // 3. contrast scale
            double s = Math.Max(RankSorted(SortedCopy(r, 0, r.Length), 0.995), 8.0);
            for (int i = 0; i < r.Length; i++) r[i] = r[i] / s;
            scale = s;
            return r;
        }

        // The chh x cw window of r whose top-left corner is (x0, y0), zero where it leaves r.
        private static double[] Cut(double[] r, int w, int h, int y0, int chh, int x0, int cw)
        {
            double[] crop = new double[chh * cw];
            for (int y = Math.Max(y0, 0); y < Math.Min(y0 + chh, h); y++)
                for (int x = Math.Max(x0, 0); x < Math.Min(x0 + cw, w); x++)
                    crop[(y - y0) * cw + (x - x0)] = r[y * w + x];
            return crop;
        }

        // resize = rows to 32 first, then columns to wOut (via transposes, as in Python),
        // then clip to [-1.5, 1.5] and cast to float.
        private static float[] ResizeClip(double[] crop, int chh, int cw, int wOut)
        {
            double[] rows = ResampleRows(crop, chh, cw, HeightOut);
            double[] cols = ResampleRows(Transpose(rows, HeightOut, cw), cw, HeightOut, wOut);
            float[] outp = new float[HeightOut * wOut];
            for (int y = 0; y < HeightOut; y++)
                for (int x = 0; x < wOut; x++)
                {
                    double v = cols[x * HeightOut + y];
                    if (v < -1.5) v = -1.5;
                    else if (v > 1.5) v = 1.5;
                    outp[y * wOut + x] = (float)v;
                }
            return outp;
        }

        private static double[] SortedCopy(double[] a, int start, int count)
        {
            double[] s = new double[count];
            Array.Copy(a, start, s, 0, count);
            Array.Sort(s);
            return s;
        }

        // rank(v, q) = sorted[floor(q*(n-1))]
        private static double RankSorted(double[] sorted, double q)
        {
            return sorted[(int)Math.Floor(q * (sorted.Length - 1))];
        }

        // transitions(): rising edges of ink (r > INK) per row, a leading ink pixel counts
        private static int[] RisingEdges(double[] r, int w, int h)
        {
            int[] tr = new int[h];
            for (int y = 0; y < h; y++)
            {
                bool prev = false;
                int n = 0;
                for (int x = 0; x < w; x++)
                {
                    bool ink = r[y * w + x] > Ink;
                    if (ink && !prev) n++;
                    prev = ink;
                }
                tr[y] = n;
            }
            return tr;
        }

        // runs of tr >= thr, runs one row apart merged, then the run with the largest tr sum
        // (the first one on ties, like Python's max).
        private static void PickCore(int[] tr, double thr, out int y0, out int y1)
        {
            List<int[]> merged = new List<int[]>();
            int start = -1;
            for (int y = 0; y <= tr.Length; y++)
            {
                bool on = y < tr.Length && tr[y] >= thr;
                if (on && start < 0) start = y;
                if (on || start < 0) continue;
                int last = merged.Count - 1;
                if (last >= 0 && start - merged[last][1] <= 1) merged[last] = new[] { merged[last][0], y };
                else merged.Add(new[] { start, y });
                start = -1;
            }
            y0 = 0;
            y1 = 0;
            long best = -1;
            foreach (int[] run in merged)
            {
                long sum = 0;
                for (int y = run[0]; y < run[1]; y++) sum += tr[y];
                if (sum > best)
                {
                    best = sum;
                    y0 = run[0];
                    y1 = run[1];
                }
            }
        }

        // resample_rows: axis 0 of a (nIn x m) to nOut, area filter when shrinking, pixel-centre
        // linear interpolation when growing. Every element sees the same operations in the same
        // order as numpy does.
        private static double[] ResampleRows(double[] a, int nIn, int m, int nOut)
        {
            double[] outp = new double[nOut * m];
            if (nOut <= nIn)
            {
                double scale = (double)nIn / nOut;
                double[] acc = new double[m];
                for (int o = 0; o < nOut; o++)
                {
                    double lo = o * scale, hi = (o + 1) * scale;
                    int i0 = (int)Math.Floor(lo), i1 = (int)Math.Ceiling(hi);
                    Array.Clear(acc, 0, m);
                    double wsum = 0.0;
                    for (int i = i0; i < Math.Min(i1, nIn); i++)
                    {
                        double wgt = Math.Min(hi, i + 1) - Math.Max(lo, i);
                        if (!(wgt > 0)) continue;
                        for (int j = 0; j < m; j++) acc[j] += wgt * a[i * m + j];
                        wsum += wgt;
                    }
                    for (int j = 0; j < m; j++) outp[o * m + j] = acc[j] / wsum;
                }
            }
            else
            {
                for (int o = 0; o < nOut; o++)
                {
                    double src = (o + 0.5) * nIn / nOut - 0.5;
                    int i0 = (int)Math.Floor(src);
                    double t = src - i0;
                    int ia = Math.Min(Math.Max(i0, 0), nIn - 1), ib = Math.Min(Math.Max(i0 + 1, 0), nIn - 1);
                    for (int j = 0; j < m; j++) outp[o * m + j] = (1 - t) * a[ia * m + j] + t * a[ib * m + j];
                }
            }
            return outp;
        }

        private static double[] Transpose(double[] a, int rows, int cols)
        {
            double[] t = new double[a.Length];
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < cols; x++) t[x * rows + y] = a[y * cols + x];
            return t;
        }

        // ------------------------------------------------------------------ model.py forward

        /// <summary>CRNN forward on a preprocessed 32 x width image (row-major). Returns
        /// logits [frames * classes], frames = width / 2.</summary>
        public float[] Forward(float[] pre, int width, out int frames, out int classes)
        {
            if (pre == null) throw new ArgumentNullException("pre");
            if (width < 1 || (long)width * HeightOut != pre.Length)
                throw new ArgumentException("pre has " + pre.Length + " values, expected 32 x width " + width);
            ParallelOptions po = new ParallelOptions { MaxDegreeOfParallelism = maxThreads };
            classes = fcB.Length;

            // Activations are stored as float, channels-last [y][x][c], like PyTorch's float32
            // tensors; every sum is accumulated in double. pre is only read.
            float[] act = pre;
            int h = HeightOut, w = width;
            foreach (ConvLayer layer in convs)
            {
                act = ConvRelu(act, h, w, layer, po);
                if (layer.PoolH > 0) act = MaxPool(act, ref h, ref w, layer.Cout, layer.PoolH, layer.PoolW);
                if (w == 0) break;
            }
            frames = w;
            if (frames == 0) return new float[0];

            double[][] feat = ColumnFeatures(act, h, w, convs[convs.Length - 1].Cout);
            double[][] seq = new double[frames][];
            for (int t = 0; t < frames; t++) seq[t] = new double[2 * hidden];
            Parallel.Invoke(po,
                () => RunLstm(forwardDir, feat, false, seq, 0, po),
                () => RunLstm(backwardDir, feat, true, seq, hidden, po));

            double[] lin = MatVecAll(fcW, fcB, seq, po);
            float[] logits = new float[lin.Length];
            for (int i = 0; i < lin.Length; i++) logits[i] = (float)lin[i];
            return logits;
        }

        // conv3x3, zero padding 1, + bias (BatchNorm folded in) + ReLU. Each output pixel is one
        // patch (9*cin values, tap-major) dotted with each filter row; pixels go in pairs.
        private static float[] ConvRelu(float[] inp, int h, int w, ConvLayer layer, ParallelOptions po)
        {
            int cin = layer.Cin, cout = layer.Cout, k = 9 * cin;
            float[] outp = new float[h * w * cout];
            int tilesPerRow = (w + ConvTile - 1) / ConvTile;
            Parallel.For(0, h * tilesPerRow, po,
                () => new[] { new double[k], new double[k], new double[2 * cout] },  // 2 patches, sums
                (tile, state, buf) =>
                {
                    int y = tile / tilesPerRow;
                    int xa = (tile % tilesPerRow) * ConvTile, xb = Math.Min(xa + ConvTile, w);
                    for (int x = xa; x < xb; x += 2)
                    {
                        bool pair = x + 1 < xb;
                        FillPatch(inp, h, w, cin, y, x, buf[0]);
                        if (pair)
                        {
                            FillPatch(inp, h, w, cin, y, x + 1, buf[1]);
                            Dot2(layer.W, buf[0], buf[1], buf[2], 0, cout);
                        }
                        else
                        {
                            Dot1(layer.W, buf[0], buf[2], 0);
                        }
                        StoreBiasRelu(buf[2], pair ? 2 : 1, layer.B, outp, (y * w + x) * cout);
                    }
                    return buf;
                },
                buf => { });
            return outp;
        }

        private static void FillPatch(float[] inp, int h, int w, int cin, int y, int x, double[] patch)
        {
            int o = 0;
            for (int yy = y - 1; yy <= y + 1; yy++)
                for (int xx = x - 1; xx <= x + 1; xx++, o += cin)
                {
                    if (yy < 0 || yy >= h || xx < 0 || xx >= w)
                    {
                        Array.Clear(patch, o, cin);
                        continue;
                    }
                    int s = (yy * w + xx) * cin;
                    for (int c = 0; c < cin; c++) patch[o + c] = inp[s + c];
                }
        }

        // n consecutive pixels: out = (float)max(0, sum + bias)
        private static void StoreBiasRelu(double[] sums, int n, double[] bias, float[] outp, int o)
        {
            int cout = bias.Length;
            for (int p = 0; p < n; p++)
                for (int c = 0; c < cout; c++)
                {
                    double v = sums[p * cout + c] + bias[c];
                    outp[o + p * cout + c] = v > 0 ? (float)v : 0f;
                }
        }

        // MaxPool2d(kernel = stride = (ph, pw)), floor semantics.
        private static float[] MaxPool(float[] inp, ref int h, ref int w, int c, int ph, int pw)
        {
            int oh = h / ph, ow = w / pw;
            float[] outp = new float[oh * ow * c];
            for (int y = 0; y < oh; y++)
                for (int x = 0; x < ow; x++)
                {
                    int o = (y * ow + x) * c;
                    for (int dy = 0; dy < ph; dy++)
                        for (int dx = 0; dx < pw; dx++)
                        {
                            int s = ((y * ph + dy) * w + x * pw + dx) * c;
                            bool first = dy == 0 && dx == 0;
                            for (int ch = 0; ch < c; ch++)
                                if (first || inp[s + ch] > outp[o + ch]) outp[o + ch] = inp[s + ch];
                        }
                }
            h = oh;
            w = ow;
            return outp;
        }

        // f.permute(0,3,1,2).reshape(b, w, c*h): the feature of column t is [c0h0, c0h1, c1h0, ...]
        private static double[][] ColumnFeatures(float[] act, int h, int w, int c)
        {
            double[][] feat = new double[w][];
            for (int t = 0; t < w; t++)
            {
                double[] f = new double[c * h];
                for (int ch = 0; ch < c; ch++)
                    for (int y = 0; y < h; y++) f[ch * h + y] = act[(y * w + t) * c + ch];
                feat[t] = f;
            }
            return feat;
        }

        // One LSTM direction, PyTorch gate order i, f, g, o; writes h(t) into seq[t][offset..].
        private void RunLstm(LstmDirection d, double[][] feat, bool reverse, double[][] seq, int offset,
                             ParallelOptions po)
        {
            int frames = feat.Length, hs = hidden;
            double[] xproj = MatVecAll(d.Wih, d.B, feat, po);   // W_ih x(t) + b for every t
            double[] h = new double[hs], c = new double[hs], gates = new double[4 * hs];
            for (int step = 0; step < frames; step++)
            {
                int t = reverse ? frames - 1 - step : step;
                Dot1(d.Whh, h, gates, 0);
                int xo = t * 4 * hs;
                for (int j = 0; j < hs; j++)
                {
                    double ig = Sigmoid(xproj[xo + j] + gates[j]);
                    double fg = Sigmoid(xproj[xo + hs + j] + gates[hs + j]);
                    double gg = Math.Tanh(xproj[xo + 2 * hs + j] + gates[2 * hs + j]);
                    double og = Sigmoid(xproj[xo + 3 * hs + j] + gates[3 * hs + j]);
                    c[j] = fg * c[j] + ig * gg;
                    h[j] = og * Math.Tanh(c[j]);
                }
                Array.Copy(h, 0, seq[t], offset, hs);
            }
        }

        private static double Sigmoid(double x)
        {
            return 1.0 / (1.0 + Math.Exp(-x));
        }

        // out[t*rows + r] = W[r] . x[t] + b[r] for every frame t (frames in pairs, in parallel)
        private static double[] MatVecAll(double[][] wt, double[] b, double[][] x, ParallelOptions po)
        {
            int n = wt.Length, frames = x.Length;
            double[] outp = new double[frames * n];
            Parallel.For(0, (frames + 1) / 2, po, pair =>
            {
                int t = 2 * pair;
                if (t + 1 < frames) Dot2(wt, x[t], x[t + 1], outp, t * n, (t + 1) * n);
                else Dot1(wt, x[t], outp, t * n);
                for (int u = t; u < Math.Min(t + 2, frames); u++)
                    for (int r = 0; r < n; r++) outp[u * n + r] += b[r];
            });
            return outp;
        }

        // y[o + r] = rows[r] . x for every row. Rows are taken four at a time; each output is
        // still one running sum over i = 0..n-1, so the result does not depend on the blocking.
        private static void Dot1(double[][] rows, double[] x, double[] y, int o)
        {
            int r = 0;
            for (; r + 4 <= rows.Length; r += 4)
            {
                double[] w0 = rows[r], w1 = rows[r + 1], w2 = rows[r + 2], w3 = rows[r + 3];
                double s0 = 0, s1 = 0, s2 = 0, s3 = 0;
                for (int i = 0; i < x.Length; i++)
                {
                    double v = x[i];
                    s0 += w0[i] * v;
                    s1 += w1[i] * v;
                    s2 += w2[i] * v;
                    s3 += w3[i] * v;
                }
                y[o + r] = s0;
                y[o + r + 1] = s1;
                y[o + r + 2] = s2;
                y[o + r + 3] = s3;
            }
            for (; r < rows.Length; r++)
            {
                double[] wr = rows[r];
                double s = 0;
                for (int i = 0; i < x.Length; i++) s += wr[i] * x[i];
                y[o + r] = s;
            }
        }

        // y[o0 + r] = rows[r] . x0 and y[o1 + r] = rows[r] . x1, same summation order as Dot1.
        private static void Dot2(double[][] rows, double[] x0, double[] x1, double[] y, int o0, int o1)
        {
            int r = 0;
            for (; r + 4 <= rows.Length; r += 4)
            {
                double[] w0 = rows[r], w1 = rows[r + 1], w2 = rows[r + 2], w3 = rows[r + 3];
                double a0 = 0, a1 = 0, b0 = 0, b1 = 0, c0 = 0, c1 = 0, d0 = 0, d1 = 0;
                for (int i = 0; i < x0.Length; i++)
                {
                    double u = x0[i], v = x1[i], q;
                    q = w0[i]; a0 += q * u; a1 += q * v;
                    q = w1[i]; b0 += q * u; b1 += q * v;
                    q = w2[i]; c0 += q * u; c1 += q * v;
                    q = w3[i]; d0 += q * u; d1 += q * v;
                }
                y[o0 + r] = a0; y[o0 + r + 1] = b0; y[o0 + r + 2] = c0; y[o0 + r + 3] = d0;
                y[o1 + r] = a1; y[o1 + r + 1] = b1; y[o1 + r + 2] = c1; y[o1 + r + 3] = d1;
            }
            for (; r < rows.Length; r++)
            {
                double[] wr = rows[r];
                double s0 = 0, s1 = 0;
                for (int i = 0; i < x0.Length; i++)
                {
                    s0 += wr[i] * x0[i];
                    s1 += wr[i] * x1[i];
                }
                y[o0 + r] = s0;
                y[o1 + r] = s1;
            }
        }

        // ------------------------------------------------------------------ model.greedy

        /// <summary>Greedy CTC decode exactly like model.greedy: softmax per frame, argmax (ties to
        /// the lowest index), a new character when k != 0 and k != prev (confidence p[t][k]), the
        /// same character again keeps the larger confidence, a blank frame raises
        /// gap = max(gap, 1 - p[t][blank]). minCharConf is 0 when no character was read.</summary>
        public static string Decode(float[] logits, int frames, int classes, string alphabet,
                                    out double minCharConf, out double gapRisk)
        {
            double minStemConf;
            return Decode(logits, frames, classes, alphabet, out minCharConf, out gapRisk, out minStemConf);
        }

        /// <summary>Decode that also reports the lowest confidence among the stem characters
        /// (StemCharacters), 1 when the reading holds none.</summary>
        public static string Decode(float[] logits, int frames, int classes, string alphabet,
                                    out double minCharConf, out double gapRisk, out double minStemConf)
        {
            if (logits == null) throw new ArgumentNullException("logits");
            if (alphabet == null) throw new ArgumentNullException("alphabet");
            if (frames < 0 || classes != alphabet.Length + 1 || (long)frames * classes != logits.Length)
                throw new ArgumentException("logits do not match frames x classes or the alphabet");

            StringBuilder text = new StringBuilder();
            List<double> confs = new List<double>();
            double[] p = new double[classes];
            double gap = 0.0;
            int prev = 0;
            for (int t = 0; t < frames; t++)
            {
                Softmax(logits, t * classes, p);
                int k = 0;
                for (int c = 1; c < classes; c++)
                    if (p[c] > p[k]) k = c;
                if (k != 0 && k != prev)
                {
                    text.Append(alphabet[k - 1]);
                    confs.Add(p[k]);
                }
                else if (k != 0)
                {
                    confs[confs.Count - 1] = Math.Max(confs[confs.Count - 1], p[k]);
                }
                else
                {
                    gap = Math.Max(gap, 1.0 - p[0]);
                }
                prev = k;
            }
            double min = confs.Count == 0 ? 0.0 : double.MaxValue;
            foreach (double c in confs) min = Math.Min(min, c);
            double stem = 1.0;
            for (int i = 0; i < confs.Count; i++)
                if (StemCharacters.IndexOf(text[i]) >= 0) stem = Math.Min(stem, confs[i]);
            minCharConf = min;
            gapRisk = gap;
            minStemConf = stem;
            return text.ToString();
        }

        private static void Softmax(float[] logits, int offset, double[] p)
        {
            double max = logits[offset];
            for (int c = 1; c < p.Length; c++) max = Math.Max(max, logits[offset + c]);
            double sum = 0.0;
            for (int c = 0; c < p.Length; c++)
            {
                p[c] = Math.Exp(logits[offset + c] - max);
                sum += p[c];
            }
            for (int c = 0; c < p.Length; c++) p[c] /= sum;
        }

        // ------------------------------------------------------------------ data

        private sealed class Reading
        {
            public string Text = "";
            public string Why;          // non-null = preprocessing found no text
            public double MinConf;
            public double Gap;
            public double MinStem = 1.0;
        }

        private sealed class ConvLayer
        {
            public int Cin, Cout, PoolH, PoolW;
            public double[][] W;        // [cout][(ky*3+kx)*cin + ci]
            public double[] B;          // [cout]
        }

        private sealed class LstmDirection
        {
            public double[][] Wih;      // [4*hidden][input]
            public double[][] Whh;      // [4*hidden][hidden]
            public double[] B;          // [4*hidden] = b_ih + b_hh
        }

        // Little-endian cursor over model.bin; every read checks the remaining length first, so
        // a truncated or corrupt file fails with a message instead of a huge allocation.
        private sealed class ModelFile
        {
            private readonly byte[] data;
            private readonly string path;
            private int pos;

            public ModelFile(byte[] data, string path)
            {
                if (!BitConverter.IsLittleEndian) throw new NotSupportedException("big-endian machine");
                this.data = data;
                this.path = path;
            }

            public int Remaining { get { return data.Length - pos; } }

            public InvalidDataException Error(string message)
            {
                return new InvalidDataException(path + ": " + message + " (at byte " + pos + ")");
            }

            private void Need(long bytes, string what)
            {
                if (bytes < 0 || bytes > Remaining)
                    throw Error("file ends inside " + what + " (needs " + bytes + " bytes, " + Remaining + " left)");
            }

            public void ExpectTag(string tag, string what)
            {
                Need(4, what);
                string got = Encoding.ASCII.GetString(data, pos, 4);
                if (got != tag) throw Error(what + " is not '" + tag + "'");
                pos += 4;
            }

            public int ReadInt(string what)
            {
                Need(4, what);
                int v = BitConverter.ToInt32(data, pos);
                pos += 4;
                return v;
            }

            public int ReadCount(string what, int min, int max)
            {
                int v = ReadInt(what);
                if (v < min || v > max) throw Error(what + " is " + v + ", expected " + min + ".." + max);
                return v;
            }

            public float ReadFloat(string what)
            {
                Need(4, what);
                float v = BitConverter.ToSingle(data, pos);
                if (float.IsNaN(v) || float.IsInfinity(v)) throw Error(what + " is not a finite number");
                pos += 4;
                return v;
            }

            public double[] ReadVector(int count, string what)
            {
                Need(4L * count, what);
                double[] v = new double[count];
                for (int i = 0; i < count; i++)
                {
                    float x = BitConverter.ToSingle(data, pos + 4 * i);
                    if (float.IsNaN(x) || float.IsInfinity(x)) throw Error(what + " holds a non-finite value");
                    v[i] = x;
                }
                pos += 4 * count;
                return v;
            }

            public double[][] ReadMatrix(int rows, int cols, string what)
            {
                Need(4L * rows * cols, what);
                double[][] m = new double[rows][];
                for (int r = 0; r < rows; r++) m[r] = ReadVector(cols, what);
                return m;
            }

            public string ReadUtf8(int count, string what)
            {
                Need(count, what);
                string s;
                try
                {
                    s = new UTF8Encoding(false, true).GetString(data, pos, count);
                }
                catch (ArgumentException ex)
                {
                    throw Error(what + " is not valid UTF-8: " + ex.Message);
                }
                foreach (char ch in s)
                    if (char.IsSurrogate(ch)) throw Error(what + " has a character outside the BMP");
                pos += count;
                return s;
            }
        }
    }
}
