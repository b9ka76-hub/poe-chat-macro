using System;
using System.Collections.Generic;
using System.Text;

namespace PoeChatMacro
{
    // The same physical keys, read by the other keyboard layout.
    //
    // A Russian buyer whose latin layout is still active types "го" and the
    // game receives "uj": the keys are right, the layout is wrong. The same
    // slip happens the other way round - "go" typed on ЙЦУКЕН arrives as
    // "пщ". One table covers both, because ЙЦУКЕН and QWERTY are the same
    // key positions with two letters printed on each cap.
    //
    // The table is letters only, plus the five punctuation caps that carry a
    // Russian letter ([ ] ; ' ` , .). Nothing else is mapped: the digits are
    // the same keys in both layouts, and the remaining punctuation would be
    // ambiguous.
    internal static class Layout
    {
        // latin key cap -> the Russian letter printed on the same cap.
        // Written as two strings in the same order so the pairing is readable
        // at a glance and cannot drift apart silently (the two lengths are
        // checked when the maps are built).
        private const string LatinKeys =
            "qwertyuiop[]asdfghjkl;'zxcvbnm,.`";
        private const string CyrKeys =
            "йцукенгшщзхъфывапролджэячсмитьбю\u0451";

        private static readonly Dictionary<char, char> LatToCyr = BuildLatToCyr();
        private static readonly Dictionary<char, char> CyrToLat = BuildCyrToLat();

        private static Dictionary<char, char> BuildLatToCyr()
        {
            if (LatinKeys.Length != CyrKeys.Length)
                throw new InvalidOperationException("layout table halves differ in length");
            Dictionary<char, char> m = new Dictionary<char, char>();
            for (int i = 0; i < LatinKeys.Length; i++) m[LatinKeys[i]] = CyrKeys[i];
            return m;
        }

        private static Dictionary<char, char> BuildCyrToLat()
        {
            Dictionary<char, char> m = new Dictionary<char, char>();
            for (int i = 0; i < CyrKeys.Length; i++) m[CyrKeys[i]] = LatinKeys[i];
            return m;
        }

        // The message as the other layout would have produced it, lower-cased
        // the way the word list reads everything.
        //
        // Both directions at once, character by character: a line can be half
        // mojibake and half not ("lfdfq инв"), and the half that is already
        // right flips to nothing a word list knows - which is exactly why the
        // caller only ever treats the flip as a SECOND candidate, never as a
        // correction.
        //
        // The latin side wins where a character sits in both maps (the comma
        // and the full stop): without a fixed order the flip would not be a
        // function, and the tokeniser drops both characters anyway.
        public static string Flip(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string low = text.ToLowerInvariant();
            StringBuilder sb = new StringBuilder(low.Length);
            for (int i = 0; i < low.Length; i++)
            {
                char c = low[i];
                char to;
                if (LatToCyr.TryGetValue(c, out to)) sb.Append(to);
                else if (CyrToLat.TryGetValue(c, out to)) sb.Append(to);
                else sb.Append(c);
            }
            return sb.ToString();
        }

        // True when flipping the line changes it at all. A line of digits and
        // emoji flips to itself, and re-reading it would be wasted work.
        public static bool Flips(string text)
        {
            string low = text == null ? "" : text.ToLowerInvariant();
            return Flip(low) != low;
        }
    }
}
