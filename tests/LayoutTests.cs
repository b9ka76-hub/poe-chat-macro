using System;

namespace PoeChatMacro
{
    // The wrong-keyboard-layout reading, and the phrasings added with it
    // (docs/superpowers/specs/2026-12-24-backlog-from-the-field.md, item 4).
    //
    // The table itself is pinned first, then the one thing that matters about
    // it: that a line read on the other layout can only ever ADD an invite to
    // a line that matched nothing, and never take a verdict away from one
    // that did. The negatives below are the measured half of that claim - 112
    // lines of ordinary English and Russian chat were run through the real
    // classifier and not one of them was invited by the flip; the ones that
    // came closest are kept here so the next edit has to beat them too.
    internal static class LayoutTests
    {
        public static void RunAll()
        {
            TestKit.Suite("Layout");

            Table();
            OnlyAddsNeverTakesAway();
            TheFlipInvites();
            TheFlipDoesNotInvite();
            NewPhrasings();
            RefusalsAndPostponements();
            TheExplanationQuotesTheReading();
            HisOwnWordsComeFirst();
            ReadByTheEngineItself();
        }

        private static void Table()
        {
            TestKit.Eq(Layout.Flip("uj"), "го", "uj is go typed on the latin layout");
            // Every key of every row, both ways. Without this a letter can be
            // swapped with its neighbour and the round-trip below still passes:
            // a bijection is not the same as the RIGHT bijection.
            TestKit.Eq(Layout.Flip("qwertyuiop[]"), "йцукенгшщзхъ", "the top row");
            TestKit.Eq(Layout.Flip("asdfghjkl;'"), "фывапролджэ", "the home row");
            TestKit.Eq(Layout.Flip("zxcvbnm,."), "ячсмитьбю", "the bottom row");
            TestKit.Eq(Layout.Flip("`"), "ё", "and the cap above tab");
            TestKit.Eq(Layout.Flip("йцукенгшщзхъ"), "qwertyuiop[]", "the top row, read back");
            TestKit.Eq(Layout.Flip("фывапролджэ"), "asdfghjkl;'", "the home row, read back");
            TestKit.Eq(Layout.Flip("ячсмить"), "zxcvbnm", "the bottom row, read back");
            TestKit.Eq(Layout.Flip("го"), "uj", "and the other way round");
            TestKit.Eq(Layout.Flip("ujnjd"), "готов", "ujnjd is gotov");
            TestKit.Eq(Layout.Flip("[jxe"), "хочу", "the bracket cap carries х");
            TestKit.Eq(Layout.Flip("пщ"), "go", "go typed on the Russian layout");
            TestKit.Eq(Layout.Flip("UJ"), "го", "case is folded like everywhere else");
            TestKit.Eq(Layout.Flip("лэ"), "k\'", "every Russian letter has a key, ж and э included");
            TestKit.Eq(Layout.Flip("5 div 10"), "5 вшм 10", "digits and spaces are the same keys");
            TestKit.Eq(Layout.Flip(null), "", "null does not crash");
            TestKit.Ok(!Layout.Flips("12345"), "a line of digits flips to itself");
            TestKit.Ok(Layout.Flips("uj"), "a line of letters does not");

            // Flipping twice is the identity over everything the table maps,
            // which is what makes one table enough for both directions.
            string all = "qwertyuiop[]asdfghjkl;\'zxcvbnm,.`";
            TestKit.Eq(Layout.Flip(Layout.Flip(all)), all, "flip is its own inverse on the latin keys");
            string ru = "йцукенгшщзхъфывапролджэячсмить";
            TestKit.Eq(Layout.Flip(Layout.Flip(ru)), ru, "and on the Russian ones");
        }

        // The gate. A line that already earned a verdict is never re-read, so
        // no insult, no thank-you and no refusal can be turned into an invite
        // by a coincidence of the keyboard.
        private static void OnlyAddsNeverTakesAway()
        {
            Label("спс uj", ChatLabel.Thanks, "a thank-you with mojibake in it stays a thank-you");
            Label("не кидай uj", ChatLabel.Junk, "a refusal with mojibake in it stays a refusal");
            Label("сука uj", ChatLabel.Junk, "an insult with mojibake in it stays an insult");
            // Only a Buy is taken from the second reading: this one reads as a
            // question about the level, and a question answered off a guessed
            // layout would put words in his mouth. It stays silent instead.
            Label("rfrjq ehjdtym", ChatLabel.Junk, "a flipped question is not answered");
        }

        private static void TheFlipInvites()
        {
            // Each of these is a request the vocabulary knows nothing about in
            // its mojibake form - the rule that answers has to be "buy-layout",
            // not the handful of latin spellings hardcoded in BuyWords.
            ByLayout("pjdb", "зови");
            ByLayout("ghbvb vtyz", "прими меня");
            ByLayout("pfgbib", "запиши");
            ByLayout("djpmvb vtyz", "возьми меня");
            ByLayout("pf,thb vtyz", "забери меня");
            ByLayout("pfghsuye", "запрыгну");
            ByLayout("pfgkfxe gjckt", "заплачу после");
            ByLayout("jr", "ок");
            ByLayout("ble", "иду");
            // And the Russian layout left on while typing English.
            ByLayout("пщ", "go");
            ByLayout("штм", "inv");
            ByLayout("шь шт", "im in");
            ByLayout("ещфлу ьу", "take me");
        }

        // The measured negatives: ordinary chat that must not be invited. The
        // ones that came closest to firing in the 112-line sweep.
        private static void TheFlipDoesNotInvite()
        {
            NotBuy("hi");
            NotBuy("gl hf");
            NotBuy("gotta run");
            NotBuy("one sec");
            NotBuy("maybe later");
            NotBuy("not now");
            NotBuy("leave me alone");
            NotBuy("my cat is on keyboard");
            NotBuy("asdf");
            NotBuy("qwerty");
            NotBuy("blablabla");
            NotBuy("i will join later");
            NotBuy("join a guild first");
            NotBuy("nice carry man");
            NotBuy("that run me cost 5 div");
            NotBuy("not sure");
            NotBuy("no deal");
            NotBuy("never mind man");
            NotBuy("привет");
            NotBuy("как дела");
            NotBuy("ошибся окном");
            NotBuy("фыва");
            NotBuy("йцукен");
            NotBuy("кот на клавиатуре");
            // The same spelling as "I pay", in the sense people actually use
            // it in chat. This is why the bare "плачу" is not in the buy list.
            NotBuy("я плачу с тебя");
            NotBuy("плачу от смеха");
        }

        private static void NewPhrasings()
        {
            Buy("возьми меня");
            Buy("возми плиз");
            Buy("забери меня тоже");
            Buy("присоединиться можно?");
            Buy("запрыгну?");
            Buy("заплачу после босса");
            Buy("оплачу сразу");
            Buy("can i join");
            Buy("take me please");
            Buy("count me in");
            Buy("sign me up");
            Buy("carry me pls");
            Buy("run me through it");
            Buy("i want in");
            Buy("im in");
            Buy("lf carry");
            Buy("need carry");
            Buy("yep");
            Buy("sure");
            Buy("deal");
            Buy("конечно");
        }

        // The defect this project keeps repeating is code that works and is
        // reachable from nothing. The flip has no setting and no control: what
        // it needs instead is proof that the function the game's log reader
        // calls is the function the tests above call.
        private static void ReadByTheEngineItself()
        {
            string src = TestKit.FormSource();
            if (src == null) { TestKit.Skip("the form's own source", "src\\Program.cs not beside tests"); return; }
            TestKit.Ok(src.IndexOf("Classifier.ByWords(history, text)", StringComparison.Ordinal) >= 0,
                "the log reader judges a whisper with the very ByWords these tests call");
            // ...and that ByWords is the function the flip hangs off, not a
            // second path beside it.
            TestKit.Eq(Classifier.ByWords("pjdb").Label, ChatLabel.Buy,
                "ByWords itself, with no vocabulary handed in, reads the other layout");
        }

        // A refusal is a refusal whichever list the buy word sits in. Each of
        // these was INVITED before (measured against the pristine classifier,
        // 2026-12-24): the negation and put-off guards covered the weak-word
        // list alone, and every one of these lines matched a fragment or a
        // whole word instead.
        private static void RefusalsAndPostponements()
        {
            NotBuy("не возьму");
            NotBuy("возьму потом подумаю");
            NotBuy("не куплю");
            NotBuy("не беру");
            NotBuy("не хочу");
            NotBuy("не готов");
            NotBuy("не нужен инв");
            NotBuy("возьму завтра");
            NotBuy("куплю позже");
            NotBuy("инв потом");
            NotBuy("кинь инв завтра");
            NotBuy("давай потом");
            NotBuy("готов но позже");

            // The hole the first draft of that guard opened: a line turned
            // down by the buy lists matches "nothing", and the second reading
            // on the other layout walked straight back in - "не хочу" flips to
            // "yt [jxe", and "jxe" is the latin spelling of "хочу". Six
            // refusals were invited that way. The flip now asks the same
            // question before it re-reads anything.
            NotReadByLayout("не хочу");
            NotReadByLayout("не готов");
            NotReadByLayout("давай потом");
            NotReadByLayout("кинь инв завтра");

            // ...and the requests that keep the guard honest. Russian asks a
            // favour in the negative, and those lines are built from the very
            // words a refusal is built from: what tells them apart is that the
            // verb is addressed to HIM ("-шь"), or that the line asks outright.
            // Without that exception both of these are turned down.
            Buy("не примешь в пати");
            Buy("нет места?");
        }

        // An invite the owner cannot account for is the complaint the whole
        // feature exists to answer, so an entry named off the other-layout
        // reading has to arrive WITH that reading. "vtcnokay" was explained as
        // the entry "мест", which is nowhere in the line he typed - it is in
        // "местщлфн", which he never saw.
        private static void TheExplanationQuotesTheReading()
        {
            WhyWords w = Classifier.Explain(Vocabulary.Default(), null, "vtcnokay");
            TestKit.Eq(w.Rule, Classifier.RuleLayout, "\"vtcnokay\" is decided on the other layout");
            TestKit.Eq(w.ReadAs, Layout.Flip("vtcnokay"), "...and the explanation quotes that reading");
            TestKit.Ok(w.ReadAs.IndexOf(w.Entry, StringComparison.Ordinal) >= 0,
                "the entry it names is in the reading it quotes");
            TestKit.Ok("vtcnokay".IndexOf(w.Entry, StringComparison.Ordinal) < 0,
                "...and is NOT in the line as he typed it, which is why the reading is shown");

            // A line decided on its own words quotes nothing: there is nothing
            // to explain beyond the line itself.
            TestKit.Eq(Classifier.Explain(Vocabulary.Default(), null, "пати").ReadAs, "",
                "a plain buy quotes no other reading");

            // The earlier messages are a reading too, and the entry may sit in
            // one of them - so they are quoted on the same terms.
            WhyWords h = Classifier.Explain(Vocabulary.Default(), new string[] { "хочу" }, "сейчас");
            TestKit.Eq(h.ReadAs, "хочу сейчас", "a verdict from the history quotes the joined reading");
            TestKit.Ok(h.UsedHistory, "...and says it came from the history");
        }

        // The order of resort. The layout reading is a GUESS about which
        // keyboard he had on; his own words, alone or in sequence, are not.
        // The flip used to run inside the single-message pass and pre-empted
        // the history: a question the earlier messages were answering was
        // invited instead.
        private static void HisOwnWordsComeFirst()
        {
            string[] about = new string[] { "сколько поинтов дают" };

            // Alone, this line is only an invite because of the layout.
            WhyWords alone = Classifier.Explain(Vocabulary.Default(), null, "аujnjd");
            TestKit.Eq(alone.Rule, Classifier.RuleLayout, "alone, the mojibake line is an invite");

            // With what he wrote a moment earlier, it is the question it
            // belongs to - and the layout never gets a say.
            WhyWords with = Classifier.Explain(Vocabulary.Default(), about, "аujnjd");
            TestKit.Eq(with.Verdict.Label, ChatLabel.Question, "with his earlier message it is a question");
            TestKit.Eq(with.Verdict.Topic, "points", "...about the one topic he named");
            TestKit.Ok(with.Rule != Classifier.RuleLayout, "the history answered it, not the layout");
            TestKit.Ok(with.UsedHistory, "...and the explanation says so");
        }

        private static void NotReadByLayout(string text)
        {
            WhyWords w = Classifier.Explain(Classifier.Active, null, text);
            TestKit.Check(w.Rule != Classifier.RuleLayout,
                "\"" + text + "\" is not re-read on the other layout once it is turned down",
                w.Verdict.Label + "/" + w.Rule);
        }

        private static void ByLayout(string text, string means)
        {
            WhyWords w = Classifier.Explain(Classifier.Active, null, text);
            TestKit.Check(w.Verdict.Label == ChatLabel.Buy && w.Rule == Classifier.RuleLayout,
                "\"" + text + "\" (" + means + ") is an invite, decided by the layout reading",
                w.Verdict.Label + "/" + w.Rule);
        }

        private static void Label(string text, ChatLabel want, string what)
        {
            TestKit.Eq(Classifier.ByWords(text).Label, want, what);
        }

        private static void Buy(string text)
        {
            TestKit.Eq(Classifier.ByWords(text).Label, ChatLabel.Buy, "\"" + text + "\" is an invite");
        }

        private static void NotBuy(string text)
        {
            Verdict v = Classifier.ByWords(text);
            TestKit.Check(v.Label != ChatLabel.Buy, "\"" + text + "\" is not an invite",
                v.Label == ChatLabel.Buy ? "got Buy" : "");
        }
    }
}
