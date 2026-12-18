using System;
using System.Collections.Generic;
using System.Text;

namespace PoeChatMacro
{
    // What a whisper is. The classifier never produces text that reaches the
    // game: it returns a label and, for a question, a topic. The app looks the
    // owner's own answer up by that topic.
    // NOTE: the plan calls this enum Label. It cannot be: Program.cs and
    // Controls.cs use the unqualified name Label for System.Windows.Forms.Label
    // hundreds of times, and a namespace member beats a using-import, so an
    // enum called Label breaks the whole app. Hence ChatLabel.
    internal enum ChatLabel { Buy, Question, Haggle, Thanks, Junk }

    // The question topics measured in the sample. Anything else is Other, which
    // the program answers with silence and hands to the owner.
    internal enum Topic { None, Level, Points, When, Price, Reqs, Terms, Other }

    internal struct Verdict
    {
        public ChatLabel Label;
        public Topic Topic;

        public Verdict(ChatLabel label, Topic topic)
        {
            Label = label;
            Topic = topic;
        }
    }

    // Offline, deterministic classification over the phrases measured in
    // samples/seller-hansken.txt. Ordered rules, first match wins:
    // thanks, junk, haggle, question, buy. Anything unmatched is Junk, so
    // silence is the default - missing a buyer costs less than talking to a
    // stranger.
    internal static class Classifier
    {
        // The owner's advertised price, in divine orbs. A smaller offer is
        // haggling; the same price in a question is a question about the price.
        public const double OwnerPriceDiv = 3.0;

        // Rough divine-per-chaos rate. Only its order of magnitude matters: it
        // decides whether a chaos-denominated offer undercuts the asking price.
        private const double ChaosPerDiv = 150.0;

        private static readonly string[] ThanksParts = new string[]
        {
            "спасиб", "спс", "благодар", "гг", "умер", "збс"
        };

        private static readonly string[] ThanksWords = new string[]
        {
            "ty", "thx", "thanks", "tnx", "gg"
        };

        private static readonly string[] JunkParts = new string[]
        {
            "сучар", "сука", "пидор", "даун", "лох", "иди спать", "долбо",
            "мраз", "хуй", "нищеб", "еблан", "idiot", "noob"
        };

        // Gear and uniques carry a possessive or a base-type word; the currency
        // the advert asks buyers to link ("Divine Orb") carries neither. So a
        // link with either marker is somebody selling to him, not buying.
        private static readonly string[] ItemParts = new string[]
        {
            "'s ", "'s\t", "ring", "amulet", "belt", "helmet", "boots", "glove",
            "flask", "jewel", "wand", "sceptre", "quiver", "waystone",
            "catalyst", "essence", "tablet", "bow,"
        };

        private static readonly string[] BuyParts = new string[]
        {
            "+", "инв", "inv", "пати", "part", "сехем", "сахем", "сехэм",
            "sekhem", "sanctum", "купить", "покупа", "куплю", "беру", "возьму",
            "есть место", "места есть", "место есть", "свободно", "gotov",
            "готов", "ready", "запиши", "собираеш", "хочу",
            // His advert asks buyers to link currency, so the link is the request.
            "orb", "divine", "exalt", "annul", "дивайн"
        };

        private static readonly string[] BuyWords = new string[]
        {
            "я", "го", "me", "go", "да", "+", "ya"
        };

        public static Verdict ByWords(string text)
        {
            string t = text == null ? "" : text.Trim();
            string low = t.ToLowerInvariant();
            List<string> words = Words(low);

            if (HasAnyPart(low, ThanksParts) || HasAnyWord(words, ThanksWords))
                return new Verdict(ChatLabel.Thanks, Topic.None);

            if (HasAnyPart(low, JunkParts) || HasAnyPart(low, ItemParts))
                return new Verdict(ChatLabel.Junk, Topic.None);

            if (IsUnderAsk(low))
                return new Verdict(ChatLabel.Haggle, Topic.None);

            bool buying = HasAnyPart(low, BuyParts) || HasAnyWord(words, BuyWords);

            if (low.IndexOf('?') >= 0)
            {
                Topic topic = TopicOf(low);
                if (topic != Topic.None) return new Verdict(ChatLabel.Question, topic);
                if (!buying) return new Verdict(ChatLabel.Question, Topic.Other);
            }

            if (buying) return new Verdict(ChatLabel.Buy, Topic.None);

            return new Verdict(ChatLabel.Junk, Topic.None);
        }

        // Which pre-written answer a question asks for. Checked in a fixed
        // order, so a message that mentions two subjects resolves the same way
        // every time.
        private static Topic TopicOf(string low)
        {
            if (HasAnyPart(low, new string[] { "уровн", "лвл", "lvl", "level", " ур", "ур." }))
                return Topic.Level;
            if (HasAnyPart(low, new string[] { "вознесен", "очк", "поинт", "point", "ascend", "ascens" }))
                return Topic.Points;
            if (HasAnyPart(low, new string[] { "через скольк", "когда", "скоро", "сколько ждать", "when", "сколько по времени" }))
                return Topic.When;
            if (HasAnyPart(low, new string[] { "цена", "почем", "стоит", "див", "div", "хаус", "chaos", "price", "за скольк" }))
                return Topic.Price;
            if (HasAnyPart(low, new string[] { "требован", "хп", " hp", "шмот", "гир", "резист", "gear", "requir", "билд" }))
                return Topic.Reqs;
            if (HasAnyPart(low, new string[] { "скам", "репорт", "гильд", "scam", "report", "кидал", "кинеш" }))
                return Topic.Terms;
            return Topic.None;
        }

        // True when the message names a price below the asking price. The
        // asking price itself is not haggling - that is a question about it.
        private static bool IsUnderAsk(string low)
        {
            double div = 0.0;
            double chaos = 0.0;
            bool found = false;

            int i = 0;
            while (i < low.Length)
            {
                if (!char.IsDigit(low[i])) { i++; continue; }

                int start = i;
                while (i < low.Length && char.IsDigit(low[i])) i++;
                double n;
                if (!double.TryParse(low.Substring(start, i - start),
                        System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out n))
                    continue;

                while (i < low.Length && low[i] == ' ') i++;
                int wordStart = i;
                while (i < low.Length && char.IsLetter(low[i])) i++;
                string unit = low.Substring(wordStart, i - wordStart);

                if (unit == "д" || unit.StartsWith("див") || unit.StartsWith("div"))
                {
                    div += n;
                    found = true;
                }
                else if (unit.StartsWith("хаус") || unit.StartsWith("хао")
                    || unit == "хс" || unit.StartsWith("chaos") || unit == "c")
                {
                    chaos += n;
                    found = true;
                }
            }

            if (!found) return false;
            return div + chaos / ChaosPerDiv < OwnerPriceDiv;
        }

        // Answer language is decided by the message, never by a model.
        public static bool IsCyrillic(string text)
        {
            if (text == null) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= 'Ѐ' && c <= 'ӿ') return true;
            }
            return false;
        }

        private static bool HasAnyPart(string low, string[] parts)
        {
            for (int i = 0; i < parts.Length; i++)
                if (low.IndexOf(parts[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        private static bool HasAnyWord(List<string> words, string[] wanted)
        {
            for (int i = 0; i < words.Count; i++)
                for (int j = 0; j < wanted.Length; j++)
                    if (words[i] == wanted[j]) return true;
            return false;
        }

        // Words for the short tokens ("я", "го") that must not match inside a
        // longer word. '+' is kept because it is a word of its own here.
        private static List<string> Words(string low)
        {
            List<string> result = new List<string>();
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < low.Length; i++)
            {
                char c = low[i];
                if (char.IsLetterOrDigit(c) || c == '+') sb.Append(c);
                else if (sb.Length > 0) { result.Add(sb.ToString()); sb.Length = 0; }
            }
            if (sb.Length > 0) result.Add(sb.ToString());
            return result;
        }
    }
}
