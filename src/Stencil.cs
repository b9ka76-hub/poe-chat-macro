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
        //
        // MEASURED, not guessed. The plan proposed 820; the four shipped
        // stencils were then scored at every position of the 1920x1080 frames
        // they were cut from. A true match scores 1000. The best WRONG
        // position scored 934 (ListText), 898 (InviteText) and 944
        // (NoticeText) - and at 820 over 1.6 million wrong positions per
        // frame cleared the floor, so every search came back ambiguous and
        // was refused. These are dim strings on a dark panel: the ink is only
        // some 60 grey levels above its background, so a mean-absolute-
        // difference score has very little room between right and wrong.
        // 950 is the lowest value that clears every measured false position.
        // NoticeText sets it, with 6 points to spare - which is thin, and the
        // reason to move to a contrast-normalised score if a live grab ever
        // misses.
        public const int MatchFloor = 950;

        // Two believable matches this far apart (in either axis) make the
        // frame ambiguous, and an ambiguous frame is refused rather than
        // resolved by taking the first one.
        //
        // Measured alongside MatchFloor: a shipped stencil laid over itself
        // one pixel off still scores 798..943, and never reaches the floor,
        // so 6 is comfortable. It was 820 that made near-shifts look like
        // second matches, not this number.
        public const int Apart = 6;

        // ---- the text the invite route needs --------------------------
        //
        // Cut from real 1920x1080 frames, greyscaled with exactly the formula
        // ScreenGrab.GreyStrip uses - (B + G + R) / 3 - because these are
        // compared against what that method returns and nothing else.
        //
        // None of these is anybody's name. They are four strings the game
        // itself draws, identical on every account.

        // "Invitation Received", the list header on the Create Party tab,
        // without the leading count - the count changes with the number of
        // pending invites, the words do not. Cut at (260, 203), 166x19.
        public const string ListText = "166x19:IBohGRoaGhoaGRcVGRsaFxkdHBgUFBIVGRkYGxcaGhMTFBAYExUXGRkXFRMSExQVFxoWEBMXFxMUGBkWFRMSERITFBQUFRYVExERERAQERISEhERDhMUEw8NEBEWExEQEhQWGREUFhUUFRQTFBUVFBMTExQUExITFBcYGBwXFxkbGxYWFRYXFhQTExQZGRgYFxcWFh8XGxoWEgYFBAoBExUUFBIREhISISIaGRkZGhgWFBcaGhcYHBsXEhERFxsQCAwPDxcTFBUOFhETFRcYFxYUEBESExUVEg4VFQsECQwOGBcVExITFBQTExQVFBMREREQERESExISEg8SFxYRDhAWDBIXFhIODQ0RFBYUExQUEhQVFRUUExMUFRQTExUXGBkXDQsMCg8ZGRUXGBcWFRQUGBgYFxcWFhYYFBQVGxEGGB4eABMYGBUREBECAwQVGRkZGRkYFhQWGhsYGBsaFhoUDhMVCQsgDQQUFhQWDxUREhMVFhYWFg4QExYXFxYVDxEHDR4RAxIXFRMTExQUFBITFBQSERAREBESExMTExMSEREHAgMAAAACBQkSGRcQERQVFBITExIUFRUVExMTFBUUExMVFxgYGAgOGgoGGBcVFxgZFxYVFRgYGBcXFhYWFBYWExoSDixNRQgYGhgVEBARQjsGGBkYGBkZGBUTFhscGBcZGRUYEAoREwsfSyIIFhgQFRMaExMTExQUFRUOERUXFBEREhMWDSRGKgYXFhUTEhMUFBQSExQTEhEQERAQERITExMTDxARCRo4OjI2MR0GAAoRDxEUFBIREhIRExQUFBISEhMVExISExUVFRYEJU8vDhYOFRYYGRcWFRUYGBgXFxYWFhgYGREQDAQNUEkAEhUUFBMPEU1QABoZGBgYGRcVExYbHBgXGBgUFhMTGxUDF0ktBAoIAAIHERUUExISExMUEhQWEwoBAAASDgAaSSoAFhUUEhESExQUERITExIQEBEPEBESEhISEhMUEAEcS0w6Nk1QLw0GDhUQExMREBAREBITExMRERESFBMRERITExMaABlLJAAUGhQWGBgXFhUUGRgYGBcWFhYXExoWGB4OAE5MARYXFBMTDxBOTgAbCQAAAwAAAgEGDR0BAAcGGxAMAgIAAAkAAgACAD07AAMDCQUBAAAAAgsQIAAENkAAAAEABgADAhEeBgACAAAADxEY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";

        // "INVITE TO PARTY", the context-menu item that does the whole job.
        // Cut at (456, 345), 144x18.
        public const string InviteText = "144x18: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";

        // "DECLINE", the button that clears a handled invite off the row.
        // Cut at (404, 329), 65x12. NOTE: the same word is drawn a second
        // time on the top-right notification (measured at (1796, 779), which
        // scores 977 against this stencil) - so DECLINE is only ever searched
        // for inside the invite row's own box, never across the frame.
        public const string DeclineText = "65x12:EREZBRMTDwgQDBQQDAgQHBEEHgcWBwYGExcJDxoIFgkYCxISEwoJFRobFQENGRoIDBUKFgEeJw4BHB8HERMUJAFSlMmmmbG6wHohCBR9rruwpcPDEgsUbKevrpy5u72LTKTTnVARESFYo7VuLRhuhzEDFR0GMnrLljBhqbK4m7e/LSJ3vn8VCyODusFwEAuIwngLH3giDV6tizIZCQ0tq5Acis52ExAQByKhwS0CEIDgmS8CFxUBMbibBxOF1WkWNXkYF3LFcRYTEQs0scFaEXm9ehMKOAYYr6g6AhUlEwZ/diGbymUYGBoTC5bKEhcUXtHXpygCIRoYoZ0aE2/HfggBOhEXcdB0FBQmDQ532KUOe8xyEB1FH3HVXhAWGRIVHCMNBJ/VcRcUDh0VmtoSGRpyrojYrTgBFBexnRocdMliHiJCDBNqzm8fCREXEim8shhoyrqozKgWoL8mCCURBiEUERodmMRvEx4SEhSR0RQPDnysHnnZni4TErmYCQ1w1MuavK8eGmzPbBUbFBMUFc+3EnzLbyBwnhWYzFEcEhsdEBUSGReXzXcWDxoSH5fIGhgdY8EbEIfUu2AgrZwcGnDNayl6oA8Hcc5wFgkRFwMayJ4Sa9RyDBoIEYDVjxMGGxQJGQMdB5bSbwwVChQOn8cSDBVmwA8SFFjPwmqumQ8Occ5sDhgSDRJ3xnEKHRYBJ4XMWhRzxncHCh8VH7TSaRMBDRsCPVkflMd0FQsUHAKh0QcVEXWyCg4UIljLw82PGwxx0H0SAhkVHn/EjRYMByqIy4kRFZDKghEkdlINcsW+bycQDh+MfCuWzIcdDneGKZHMJAcPgLcvCwwKG3an25UOFIXLdwwggkdRodfEoKanv6JrGBBerc3StrqsJg0WV6zIura5rpo9Pr7d0Ku2xotcq9yVXXSw0H0oFhcVCjChhClcr9PTt76/JxYfIBVfWSIeDRgNHhghFxoPFC0TIREVHx0VExYbHwUiLAIRHxsaFiAhFxoUFRglJQsTHBcSDC4aBRsVGg4lDiAN";

        // "SENT A PARTY INVITE", the constant part of the top-right
        // notification. Cut at (1712, 658), 144x15. This one ships only as a
        // default: the notification stacks with other notices and moves, and
        // another resolution or UI scale draws it at another size, so the
        // program still harvests its own when asked to.
        public const string NoticeText = "144x15:FxYUFBQUExEREREREBAQEA8QEA8ODhARCgoKCgoKCgoNDg8PDw8ODQ8PDg0NDQ0NDQ0ODw8PDg4ODxAQEBAPDg8PEBAQDw8ODQ0NDQ0NDQ0REA8PEBAPDg4QEREQDw8QDw4NDQ4PDg4NDg8QEA8ODQ8PDw8PDw8PDQ0ODw8QEREQDw8PDw8REQ8PDw8PDw8PFhUUExQUEhESEhIREREREA8QEA8NDA4QDQ0NDQ0NDQ0MDA0NDg0NDQ0MDAsMDA0ODA0ODg4ODQ0QDw4ODg4PEA4ODw8PDg0MEBAQEBAQEBAQDw4OEBAPDg4PEBAODg8QEQ8NDQ4PDw4NDQ0NDQ0NDQ4ODg4ODg4OCwwMDQ8QEREREA8ODQ0ODw4ODg4ODg4OFxUTEhMSERAREREREBAQEBAQEA4NDAwMDg4ODg4ODg4NDQ0NDQ4PDw4ODQ0NDQ0NDAwNDQ0MDAwMDAwMDAwMDAwNDQ0NDQwMEBAQEBAQEBAODg0NDg8ODQ4ODg4NDQ4PDw4NDQ0NDQ0NDAsKCgsMDQwMDQ4ODQwMCwsMDQ8QEBESERAPDg0NDQ0NDQ0NDQ0NFxcVFRYYGBgSEhEREREQEBQTEhITEhAODg4ODg4ODg4ODg8PEBAQEBAQEBAPDgwLERAQDw8PDxAMDQ8QEA8NDBAQDw8PEBERDw8PDw8PDw8QERISERARExMREBAREhIRDxAREQ8ODg4PDw4NDQ4PDw4PEBEREA8ODxAQERISExMREREREA8ODg0NDQ0NDQ0NGRYTERITFBYTEhISEhEREREPDhEUFRAMDw8PDw8PDw8JCw4RERAODAoLDQ8QDw0MEA4MCwoLDQ4QDw0MDA0PEA0MCwsLDRARDw8PDw8PDw8LDhEQDQsOERIOCwsPEQ8MCg4SEQ0KCgwLDA0ODg0MCwsMDQ4ODQwLDAwMDQ0NDg4KCw0PEA8PDg0NDQ0NDQ0NGxYPCAMCAQECAQEBAQAAAAQCAQYMDQgCAQEBAQEBAQEDBgwREQ4JBgACBwwPEA8PBgQBAAABAgQSDAQAAAQMEgMCAQABAwYIAAAAAAAAAAABAwcFAgEDCAgDAQEFBwUCAAULCgQBAQMAAQUICAUBAAEBAgMDAgEBAQEBAQICAgIDBAgMDg4NDA0NDQ0NDQ0NFhgXAjlJTEccAzlaNVRGAAJCRwQBFwIxQgdFSUpPR0lPAw4QDg0FAkw9CgMYARUNDwBDUEJPQwEHAQRHUAEKEAFIUUFHQAAGTzpIXENBVEBSAgoDUDcBEw4DOlIAEgA7QRIBBwIvSwVGTxsHBwUwTwI+UgEVQj1MTE1JSA4rVEVJRgQIFAoQDg0NDQ0NDQ0NGhQYHkULATUYAzxVAQglAwE8Vj0HAgsiRQEYDClKKgUkABMNEgsDI0hZKAASEBILEABCQAEEPzwBASxGVikGEABBQAQHSS4BGQ0qRiQRGgpQMQghRwwJDA4DOlIAEgA7VTgOAwMrPgUcUi8CCwI1QgA8UQILIBQqUiYOHQI/UAIJHgUREAoPDg0NDQ0NDQ0NHhMRIWAxAQIDAjZMAAEJAQI2SFE7BgAtRQQMACZULQMJARYJEgUGQhlOQgEHFwcQEwE3RQMBRT4CBDshQksEDAE2RgoGRUIHBQEnTiQBBQExUiQ/LAEWCg0COVEAEQA6SU06CwIqSAICSEoFCgNFKQA4UQMICAAfVhwEBwE+UAIAAAEPCAsNDg0NDQ0NDQ0NExcVAi9XSx8EAzhVPz4XDQQxNitXPAQwRwQUAi5OJQQODhEKDwAcTAw3TQ0DFQUTCQQ7RgYJQS8DGkEUNlIBBwc7PwQCQDUDCgErVywBCQkKREI+CQIQDQwBOFEAEAA5NC9ROgUkTwEBJVIaAyRICQE2TwMKCAAuUiwFDAI0VzpDHAwZDhIJDA0NDQ0NDQ0NFRQeBAkwVVIjAThQMzQFBQUyOgcnVjkmRwILATBNHwAQFAkRCwE7QTc3Vi0AFAwNCwMyWkBBPQMBPUwuP1MkAgE5UkBQPwYCDgAmUikADhEDLlMzABUGDAwBOFAAEAA5OQUwVDcrPwIHBkk5BEYrAQE4TgILDgEvUCgDDwM5VTYxCgEQCBEJDg0NDQ0NDQ0NGhEaEQIEGElIAj5SAwUAFgE8NgEBMVo8RAIOAixVLAMOEgoXDAtHJCckTEUHBxILCgo4QgMBBwMGSSggLURKAwA3QidGMwEHEAEoUSgBDw8CKUwtABMJEQwBOFAAEAA5PQEDLlNKPQQKAjpQIEwJAwA7UAIMDgElUyACDwA7SQICAgsXCREMDA0NDQ0NDQ0NExMWEQcADUU+BTxQAQEGAAE9MQMHCDBSRQMXAiRNKgEQDREREyM/BwMFJk8aAA4PDwA5Tg0MEhAsPwEIByJWGQBESwUnXToBCAAoTyYBDQoCKkkpAgsTEQwBOFEAEQA5NwMEBTVQSwENAx9RQS4CEAA7UAIPDgAmVCMEEQA3SQgABgIMBw4NDQ0NDQ0NDQ0NGA8TJ0BLQEYCBSxTQ049BwM0OwUNAQNCRgIRAylPKwASBxEGHD43BBAHCU84BAgPEgI/TgAJEBBENQAXAwtSOgM2UQQCLk02AQIsUCUEEQsAK1QjAwsQCA0COVEAEQA6NwUQAQo0TgEPBAZETAgEEQA5TQMQDwEwTygBCwI4WEBKNwcKDw8NDA0NDQ0NDQ0NExkOAQkgGgIEAwIAAAABAQIAAAULDAYAAAMHBQEAAQYPDg0LCQcGBQ0JBAEBBAkNCwYBAAIHCw0AAQYJCQYBAAEBAQEBAQEBBwUCAQMHDA8BAQECBAcKDAgDAAEFBwUBAAUKCQQBAQMMCwoJCQoLDAMBAAMJCgYBAQIEBQQCAAAAAQUKDQ4NDQ4ODg4ODg4O";

        // From the header's matched top-left to the point to right-click on
        // the first invite row. Measured on the frame above: the header's top
        // left is (260, 203) and the row's character name runs x 153..290,
        // y 254..261 - so its centre sits 45 px left and 53 px down.
        public const int RowDownAt1080 = 53;
        public const int RowLeftAt1080 = -45;

        // The offsets scale with the UI: the caller passes the ratio between
        // the frame it is looking at and the 1920x1080 the numbers came from.
        // A nonsense ratio is read as 1:1 rather than throwing.
        public static void RowBelowHeader(int headerX, int headerY, int scaleNum, int scaleDen,
                                          out int nameX, out int nameY)
        {
            if (scaleNum <= 0 || scaleDen <= 0) { scaleNum = 1; scaleDen = 1; }
            nameX = headerX + RowLeftAt1080 * scaleNum / scaleDen;
            nameY = headerY + RowDownAt1080 * scaleNum / scaleDen;
        }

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
