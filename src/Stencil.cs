using System;
using System.Globalization;

namespace PoeChatMacro
{
    // A fixed piece of the game's own UI text, kept as raw greyscale ink and
    // matched pixel-for-pixel against a screen grab.
    //
    // Nobody's name is ever in here: only strings the game itself draws, which
    // are the same on every machine. The buffers are the plain greyscale ones
    // ScreenGrab.GreyStrip returns - grey[y * w + x], one byte per pixel - so
    // everything in this file is testable without a screen and without
    // System.Drawing.
    //
    // W == 0 is the single "no stencil" value: a crop that did not fit, a
    // string that did not decode, a search that found nothing. Nothing in here
    // throws on bad input.
    internal struct Stencil
    {
        public int W;
        public int H;
        public byte[] Ink;

        // A match has to be at least this good, out of 1000, to be believed.
        public const int MatchFloor = 820;

        // Two believable matches this far apart (in either axis) make the
        // frame ambiguous, and an ambiguous frame is refused rather than
        // resolved by taking the first one.
        public const int Apart = 6;

        private static Stencil Nothing()
        {
            Stencil s;
            s.W = 0;
            s.H = 0;
            s.Ink = null;
            return s;
        }

        // Cut a rectangle out of a greyscale buffer. Returns W == 0 when the
        // rectangle does not fit, rather than clipping it to something the
        // caller did not ask for.
        public static Stencil Crop(byte[] grey, int w, int h, int x, int y, int tw, int th)
        {
            if (grey == null || w <= 0 || h <= 0) return Nothing();
            if (grey.Length < w * h) return Nothing();
            if (tw <= 0 || th <= 0) return Nothing();
            if (x < 0 || y < 0 || x + tw > w || y + th > h) return Nothing();

            Stencil s;
            s.W = tw;
            s.H = th;
            s.Ink = new byte[tw * th];
            for (int ty = 0; ty < th; ty++)
            {
                Array.Copy(grey, (y + ty) * w + x, s.Ink, ty * tw, tw);
            }
            return s;
        }

        // "<W>x<H>:<base64 ink>", invariant culture, so it can live in the
        // settings file next to the screen calibration.
        public static string ToText(Stencil s)
        {
            if (s.W <= 0 || s.H <= 0 || s.Ink == null) return "";
            return s.W.ToString(CultureInfo.InvariantCulture) + "x"
                 + s.H.ToString(CultureInfo.InvariantCulture) + ":"
                 + Convert.ToBase64String(s.Ink);
        }

        // The inverse. Anything it cannot read - null, empty, prose, bad
        // base64, a byte count that disagrees with the size - is nothing.
        public static Stencil FromText(string text)
        {
            if (string.IsNullOrEmpty(text)) return Nothing();

            int colon = text.IndexOf(':');
            if (colon <= 0) return Nothing();

            string size = text.Substring(0, colon);
            int ex = size.IndexOf('x');
            if (ex <= 0 || ex >= size.Length - 1) return Nothing();

            int w, h;
            if (!int.TryParse(size.Substring(0, ex), NumberStyles.None,
                              CultureInfo.InvariantCulture, out w)) return Nothing();
            if (!int.TryParse(size.Substring(ex + 1), NumberStyles.None,
                              CultureInfo.InvariantCulture, out h)) return Nothing();
            if (w <= 0 || h <= 0) return Nothing();

            byte[] ink;
            try { ink = Convert.FromBase64String(text.Substring(colon + 1)); }
            catch (FormatException) { return Nothing(); }
            if (ink == null || ink.Length != w * h) return Nothing();

            Stencil s;
            s.W = w;
            s.H = h;
            s.Ink = ink;
            return s;
        }

        // How well the stencil sits at one point: 1000 is identical, 0 is as
        // different as two buffers get. Mean absolute difference, mapped.
        // A stencil that does not fit at that point scores 0 - it is not a
        // partial match, it is not a match at all.
        public static int Score(byte[] grey, int w, int h, Stencil s, int atX, int atY)
        {
            if (grey == null || w <= 0 || h <= 0) return 0;
            if (grey.Length < w * h) return 0;
            if (s.W <= 0 || s.H <= 0 || s.Ink == null) return 0;
            if (s.Ink.Length != s.W * s.H) return 0;
            if (atX < 0 || atY < 0 || atX + s.W > w || atY + s.H > h) return 0;

            long sum = 0;
            for (int ty = 0; ty < s.H; ty++)
            {
                int gi = (atY + ty) * w + atX;
                int si = ty * s.W;
                for (int tx = 0; tx < s.W; tx++)
                {
                    int d = grey[gi + tx] - s.Ink[si + tx];
                    sum += d < 0 ? -d : d;
                }
            }

            long count = (long)s.W * s.H;
            int score = (int)(1000L - (sum * 1000L) / (255L * count));
            if (score < 0) score = 0;
            if (score > 1000) score = 1000;
            return score;
        }

        // Search an inclusive box of top-left positions and return the single
        // best one. False when the best is under MatchFloor, and false as well
        // when a second position at least Apart away is also over the floor -
        // two menus open, or the same word twice, is not something to guess at.
        public static bool Find(byte[] grey, int w, int h, Stencil s,
                                int x0, int y0, int x1, int y1,
                                out int foundX, out int foundY, out int score)
        {
            foundX = -1;
            foundY = -1;
            score = 0;

            if (grey == null || w <= 0 || h <= 0) return false;
            if (s.W <= 0 || s.H <= 0 || s.Ink == null) return false;
            if (s.W > w || s.H > h) return false;

            if (x0 < 0) x0 = 0;
            if (y0 < 0) y0 = 0;
            if (x1 > w - s.W) x1 = w - s.W;
            if (y1 > h - s.H) y1 = h - s.H;
            if (x1 < x0 || y1 < y0) return false;

            int bestX = -1, bestY = -1, best = 0;
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    int sc = Score(grey, w, h, s, x, y);
                    if (sc > best) { best = sc; bestX = x; bestY = y; }
                }
            }

            score = best;
            if (best < MatchFloor || bestX < 0) return false;

            // a second believable match, far enough away to be a different one
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    int dx = x - bestX; if (dx < 0) dx = -dx;
                    int dy = y - bestY; if (dy < 0) dy = -dy;
                    if (dx < Apart && dy < Apart) continue;
                    if (Score(grey, w, h, s, x, y) >= MatchFloor) return false;
                }
            }

            foundX = bestX;
            foundY = bestY;
            return true;
        }
    }
}
