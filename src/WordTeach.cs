using System;
using System.Collections.Generic;

namespace PoeChatMacro
{
    // Ф4 "РАЗБОР": one word, or two neighbouring words, taught from a line in
    // the overlay into the owner's OWN word lists - the same six lists the
    // vocabulary editor shows him, so a word taught from the overlay is the
    // same word as one typed in the editor.
    //
    // His mapping of the list names (OVERLAY-BRIEF §1):
    //   green  -> Buy (fragment) / Buy - whole words
    //   red    -> Junk / Thanks / Thanks - whole words / Selling to me
    // Add(phrase, green) is the two-button form: green goes to Buy, red to
    // Junk, which is the "don't call" side. The red subdivisions stay in the
    // editor, where he can move a word between them.
    //
    // Nothing here writes into Vocabulary.Default(): the shipped defaults are
    // read-only and his live list replaces them. Apply() returns a NEW
    // vocabulary; the caller publishes it.
    internal static class WordTeach
    {
        // Set once by MainForm (Program.cs) at start-up: it takes the phrase
        // and the side, edits the live vocabulary, and saves the profile.
        // Returns the sentence to show on the row. Null until wired - then
        // Add() refuses instead of silently teaching nothing.
        private static Func<string, bool, string> publisher;

        // The sentence Add() last produced, for a caller that cannot take the
        // return value through its own plumbing.
        private static string lastNote = "";

        public static void Wire(Func<string, bool, string> sink)
        {
            publisher = sink;
        }

        public static bool Wired { get { return publisher != null; } }

        public static string LastNote { get { return lastNote; } }

        // The overlay's entry point. True when the word reached his lists.
        public static bool Add(string phrase, bool green)
        {
            string words = Normalize(phrase);
            if (words == null)
            {
                lastNote = Reason(phrase);
                return false;
            }
            if (publisher == null)
            {
                lastNote = "Teaching is not connected yet - open the main window once.";
                return false;
            }
            string note;
            try { note = publisher(words, green); }
            catch (Exception ex) { note = "Could not save the word: " + ex.Message; }
            lastNote = string.IsNullOrEmpty(note) ? (green ? "Added to Buy: " : "Added to Junk: ") + words : note;
            return true;
        }

        // ---- the pure part, which the publisher uses

        // Lower case, one or two tokens by the tokeniser the classifier uses,
        // one space apart. Null when the selection is empty or longer than two
        // words: a longer phrase is a sentence, not a rule, and one careless
        // sentence must not be able to spoil the lists.
        public static string Normalize(string phrase)
        {
            if (phrase == null) return null;
            List<string> tokens = Classifier.Words(phrase.Trim().ToLowerInvariant());
            if (tokens.Count == 0 || tokens.Count > 2) return null;
            return string.Join(" ", tokens.ToArray());
        }

        public static string Reason(string phrase)
        {
            if (phrase == null) return "Nothing selected.";
            List<string> tokens = Classifier.Words(phrase.Trim().ToLowerInvariant());
            if (tokens.Count == 0) return "Nothing to learn from that - pick a word.";
            if (tokens.Count > 2) return "Pick one word, or two next to each other - not " + tokens.Count + ".";
            return "";
        }

        // Which of the six lists a taught phrase lands in. A single green word
        // goes in whole-words - that is the Ф4 default, so "го" cannot catch
        // "город". A green pair cannot live there (a whole-word entry is one
        // token and would never match), so it goes in Buy as a fragment. Red
        // has no whole-word Junk list, so red is always a Junk fragment.
        public static bool WholeWord(string words, bool green)
        {
            return green && words != null && words.IndexOf(' ') < 0;
        }

        // The list as he reads it in the editor, for the row's note.
        public static string ListName(string words, bool green)
        {
            if (!green) return "Junk";
            return WholeWord(words, green) ? "Buy - whole words" : "Buy";
        }

        // Already in the list it would go to.
        public static bool AlreadyThere(Vocabulary v, string words, bool green)
        {
            return Has(Target(v, words, green), words);
        }

        // The same words sitting on the other side, or null. The interface
        // warns with this instead of quietly teaching a contradiction: red
        // always beats green in Classifier.Core, so a word on both sides is
        // a word that does nothing green.
        public static string OtherSide(Vocabulary v, string words, bool green)
        {
            if (v == null || words == null) return null;
            if (green)
            {
                if (Has(v.JunkParts, words)) return "Junk";
                if (Has(v.ThanksParts, words)) return "Thanks";
                if (Has(v.ThanksWords, words)) return "Thanks - whole words";
                if (Has(v.ItemParts, words)) return "Selling to me";
                return null;
            }
            if (Has(v.BuyWords, words)) return "Buy - whole words";
            if (Has(v.BuyParts, words)) return "Buy";
            return null;
        }

        // A NEW vocabulary with the phrase added. The source is left alone, so
        // a vocabulary already handed to the classifying threads never changes
        // under them. `note` is what to show him.
        public static Vocabulary Apply(Vocabulary source, string phrase, bool green, out string note)
        {
            Vocabulary v = (source == null ? Vocabulary.Default() : source).Copy();
            string words = Normalize(phrase);
            if (words == null)
            {
                note = Reason(phrase);
                return v;
            }
            if (AlreadyThere(v, words, green))
            {
                note = "'" + words + "' is already in " + ListName(words, green) + ".";
                return v;
            }
            string other = OtherSide(v, words, green);
            string[] grown = Plus(Target(v, words, green), words);
            Set(v, words, green, grown);
            note = "'" + words + "' -> " + ListName(words, green)
                + (other == null ? "" : " (it is also in " + other + ", and red wins there)");
            return v;
        }

        // Undo: the same phrase taken back out of the list it was put in.
        public static Vocabulary Undo(Vocabulary source, string phrase, bool green)
        {
            Vocabulary v = (source == null ? Vocabulary.Default() : source).Copy();
            string words = Normalize(phrase);
            if (words == null) return v;
            string[] list = Target(v, words, green);
            if (list == null) return v;
            List<string> keep = new List<string>();
            for (int i = 0; i < list.Length; i++)
                if (!SameEntry(list[i], words)) keep.Add(list[i]);
            // An emptied list would fall back to the shipped defaults
            // (Vocabulary.Pick), so a list never goes to zero entries here.
            if (keep.Count > 0) Set(v, words, green, keep.ToArray());
            return v;
        }

        // ---- lists

        private static string[] Target(Vocabulary v, string words, bool green)
        {
            if (v == null) return new string[0];
            if (!green) return v.JunkParts;
            return WholeWord(words, green) ? v.BuyWords : v.BuyParts;
        }

        private static void Set(Vocabulary v, string words, bool green, string[] list)
        {
            if (v == null) return;
            if (!green) { v.JunkParts = list; return; }
            if (WholeWord(words, green)) v.BuyWords = list;
            else v.BuyParts = list;
        }

        // The entry is appended as he would have typed it, and the list is NOT
        // run through Vocabulary.Clean here: Clean trims the padding off every
        // entry it is given, and the padding on his short fragments (" ур") is
        // the whole reason they do not catch "дурак".
        private static string[] Plus(string[] list, string words)
        {
            string[] old = list == null ? new string[0] : list;
            string[] grown = new string[old.Length + 1];
            Array.Copy(old, grown, old.Length);
            grown[old.Length] = words;
            return grown;
        }

        private static bool Has(string[] list, string words)
        {
            if (list == null || words == null) return false;
            for (int i = 0; i < list.Length; i++)
                if (SameEntry(list[i], words)) return true;
            return false;
        }

        // Compared the way Clean() stores them: lower case, and the padding on
        // a short fragment is part of the entry, so " ур" and "ур" are two
        // different entries and neither hides the other.
        private static bool SameEntry(string entry, string words)
        {
            return entry != null && entry.ToLowerInvariant() == words;
        }
    }
}
