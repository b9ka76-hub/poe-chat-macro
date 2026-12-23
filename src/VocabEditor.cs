using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // Everything the program decides by, in one window: the question topics
    // with their keywords and answers, and the word lists behind the labels.
    //
    // One topic and one list are on screen at a time, picked from a dropdown.
    // That is on purpose: a table of all of them would need a scrollbar, and
    // the native one renders as a white strip on these dark cards. It also
    // means the number of topics is unlimited without any layout arithmetic.
    internal sealed class VocabEditor : Form
    {
        private const string NewItem = "(new topic)";

        private static readonly string[] ListNames = new string[]
        { "Buy", "Buy - whole words", "Junk", "Thanks", "Thanks - whole words", "Selling to me" };

        private readonly Vocabulary work;

        private ShadSelect selTopic, selList;
        private ShadInput inpId, inpWords, inpRu, inpEn, inpList, inpOffer;
        private Label lblHint, lblListHint, lblOffer;
        private ShadButton btnAdd, btnNever;

        private string current = "";      // the topic id on screen, "" for a new one
        private int listIndex;
        private bool loading;

        // The shipped words he has already turned down. Cleaned on the way in,
        // because it is compared against cleaned words; never null.
        private string[] declined;

        public Vocabulary Result { get { return work; } }

        // What he answered to the offer, for the caller to save. Unchanged
        // unless he pressed "Never offer again".
        public string[] Declined { get { return declined; } }

        public VocabEditor(Vocabulary source, string focusTopic)
            : this(source, focusTopic, null) { }

        public VocabEditor(Vocabulary source, string focusTopic, string[] declinedWords)
        {
            work = (source == null ? Vocabulary.Default() : source).Copy();
            declined = Vocabulary.Clean(declinedWords);

            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            Text = "Topics and words";
            ClientSize = new Size(620, 600);
            BackColor = Theme.P.Background;
            ForeColor = Theme.P.Foreground;
            Font = Theme.FontSm;

            Build();

            string first = TopicId.Norm(focusTopic);
            if (first.Length == 0 || work.Find(first) == null)
                first = work.Topics.Count > 0 ? work.Topics[0].Id : "";
            ShowTopic(first);
            ShowList(0);
        }

        private void Build()
        {
            Controls.Add(Ui.Text("Question topics", 16, 14, 300, false));

            selTopic = new ShadSelect
            {
                Location = new Point(16, 38),
                Width = 240,
                Placeholder = "topic"
            };
            selTopic.SelectedChanged += delegate
            {
                if (loading) return;
                Keep();
                string pick = selTopic.SelectedItem;
                ShowTopic(pick == NewItem ? "" : pick);
            };
            Controls.Add(selTopic);

            var add = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "New",
                Location = new Point(264, 38),
                Size = new Size(70, Theme.ControlHeight)
            };
            add.Click += delegate { Keep(); ShowTopic(""); };
            Controls.Add(add);

            var del = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Delete",
                Location = new Point(342, 38),
                Size = new Size(86, Theme.ControlHeight)
            };
            del.Click += delegate { DeleteTopic(); };
            Controls.Add(del);

            lblHint = Ui.Small("", 436, 46, 170, 18);
            Controls.Add(lblHint);

            Controls.Add(Ui.Small("id", 16, 86, 150, 18));
            inpId = new ShadInput(false) { Location = new Point(16, 106), Size = new Size(170, Theme.ControlHeight) };
            Controls.Add(inpId);

            Controls.Add(Ui.Small("keywords - one per line, roots not whole words", 200, 86, 400, 18));
            inpWords = new ShadInput(true) { Location = new Point(200, 106), Size = new Size(404, 96) };
            Controls.Add(inpWords);

            Controls.Add(Ui.Small("Russian answer", 16, 212, 200, 18));
            inpRu = new ShadInput(false) { Location = new Point(16, 232), Size = new Size(588, Theme.ControlHeight) };
            Controls.Add(inpRu);

            Controls.Add(Ui.Small("English answer", 16, 272, 200, 18));
            inpEn = new ShadInput(false) { Location = new Point(16, 292), Size = new Size(588, Theme.ControlHeight) };
            Controls.Add(inpEn);

            Controls.Add(Ui.Text("Word lists", 16, 344, 300, false));

            selList = new ShadSelect
            {
                Location = new Point(16, 368),
                Width = 240,
                Placeholder = "list"
            };
            selList.SelectedChanged += delegate
            {
                if (loading) return;
                KeepList();
                ShowList(selList.SelectedIndex);
            };
            selList.SetItems(ListNames);
            Controls.Add(selList);

            lblListHint = Ui.Small("", 264, 376, 340, 18);
            Controls.Add(lblListHint);

            inpList = new ShadInput(true) { Location = new Point(16, 404), Size = new Size(588, 120) };
            Controls.Add(inpList);

            // The footer sits under the offer when there is one and directly
            // under the lists when there is not: a band of air with nothing in
            // it is how a window teaches him to ignore that band.
            int y = BuildOffer(inpList.Bottom + Ui.Gap16);

            var reset = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Reset to defaults",
                Location = new Point(16, y),
                Size = new Size(170, Theme.ControlHeight)
            };
            reset.Click += delegate { ResetAll(); };
            Controls.Add(reset);

            var cancel = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Cancel",
                Location = new Point(416, y),
                Size = new Size(90, Theme.ControlHeight)
            };
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            var save = new ShadButton
            {
                Text = "Save",
                Location = new Point(514, y),
                Size = new Size(90, Theme.ControlHeight)
            };
            save.Click += delegate { Commit(); };
            Controls.Add(save);

            ClientSize = new Size(ClientSize.Width, y + Theme.ControlHeight + Ui.Gap16);
        }

        // ---- the words the program gained since he last edited a list

        // Vocabulary.Repaired keeps his saved list WHOLE, so a word added to
        // the code never reaches him once he has edited that list. He is shown
        // how many there are and exactly which they are, and he decides: a
        // silent merge would bring back every word he deleted on purpose, on
        // every start, with nothing on screen to say why.
        private int BuildOffer(int y)
        {
            string words = MissingText();
            if (words.Length == 0) return y;

            lblOffer = Ui.Small("Новых слов в программе: " + MissingTotal()
                + " - в твоих списках их нет", 16, y, 420, Ui.LineH);
            Controls.Add(lblOffer);
            Ui.HelpAfter(this, lblOffer, 0, 320, HelpText);

            inpOffer = new ShadInput(true)
            {
                Location = new Point(16, y + Ui.LineH + Ui.Gap8),
                Size = new Size(588, Ui.PaneSm)
            };
            inpOffer.Inner.ReadOnly = true;      // a record to read, not a box to type in
            inpOffer.Text = words;
            Controls.Add(inpOffer);

            string addCaption = "Add " + MissingTotal() + " words";
            btnAdd = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = addCaption,
                Location = new Point(16, inpOffer.Bottom + Ui.Gap16),
                Size = new Size(Ui.ButtonW(addCaption), Theme.ControlHeight)
            };
            btnAdd.Click += delegate { AddMissing(); };
            Controls.Add(btnAdd);

            btnNever = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Never offer again",
                Location = new Point(btnAdd.Right + Ui.Gap12, btnAdd.Top),
                Size = new Size(Ui.ButtonW("Never offer again"), Theme.ControlHeight)
            };
            btnNever.Click += delegate { DeclineMissing(); };
            Controls.Add(btnNever);

            return btnNever.Bottom + Ui.Gap16;
        }

        private const string HelpText =
            "Списки слов в программе пополняются: кто-то написал «своди», и "
            + "теперь это слово ловится. Твой список главнее - программа его не "
            + "переписывает и сама ничего не добавляет. Add допишет эти слова в "
            + "конец твоих списков, не тронув ни одного твоего. Never offer "
            + "again запомнит, что они тебе не нужны, и больше не предложит.";

        // One line per list, so he sees which list each word is about to join.
        private string MissingText()
        {
            Vocabulary d = Vocabulary.Default();
            List<string> lines = new List<string>();
            for (int i = 0; i < ListNames.Length; i++)
            {
                string[] miss = Vocabulary.MissingParts(Get(i), ListOf(d, i), declined);
                if (miss.Length == 0) continue;
                lines.Add(ListNames[i] + ": " + string.Join(", ", miss));
            }
            return string.Join("\r\n", lines.ToArray());
        }

        private int MissingTotal()
        {
            return Vocabulary.MissingCount(work, Vocabulary.Default(), declined);
        }

        // APPENDS. His entries keep their place and their order, and a word he
        // already has is not written a second time - MissingParts saw to that.
        private void AddMissing()
        {
            KeepList();                       // whatever he has typed stays his
            Vocabulary d = Vocabulary.Default();
            int added = 0;
            for (int i = 0; i < ListNames.Length; i++)
            {
                string[] miss = Vocabulary.MissingParts(Get(i), ListOf(d, i), declined);
                if (miss.Length == 0) continue;
                List<string> all = new List<string>(Vocabulary.Clean(Get(i)));
                all.AddRange(miss);
                Set(i, all.ToArray());
                added += miss.Length;
            }
            ShowList(listIndex);
            Answered("Добавлено слов: " + added
                + " - жми Save, потом сохрани настройки");
        }

        // The other answer: these words are not wanted, and the program must
        // stop asking. Nothing is added to his lists.
        private void DeclineMissing()
        {
            KeepList();
            Vocabulary d = Vocabulary.Default();
            List<string> no = new List<string>(declined);
            for (int i = 0; i < ListNames.Length; i++)
            {
                string[] miss = Vocabulary.MissingParts(Get(i), ListOf(d, i), no.ToArray());
                for (int k = 0; k < miss.Length; k++) if (!no.Contains(miss[k])) no.Add(miss[k]);
            }
            declined = no.ToArray();
            Answered("Больше не предложу - жми Save, потом сохрани настройки");
        }

        // The question is answered: the line says what happened and the two
        // buttons go, so neither can be pressed twice. The words stay on
        // screen as the record of what he just did.
        private void Answered(string said)
        {
            if (lblOffer != null) lblOffer.Text = said;
            if (btnAdd != null) btnAdd.Visible = false;
            if (btnNever != null) btnNever.Visible = false;
        }

        // ---- topics

        private void ShowTopic(string id)
        {
            loading = true;
            current = TopicId.Norm(id);
            TopicDef t = current.Length == 0 ? null : work.Find(current);

            inpId.Text = t == null ? "" : t.Id;
            inpWords.Text = t == null ? "" : string.Join("\r\n", t.Words);
            inpRu.Text = t == null ? "" : t.Ru;
            inpEn.Text = t == null ? "" : t.En;
            // Typing another id over a topic that is on screen renames it;
            // a brand new topic starts with New. Say so, or the two feel the
            // same and one of them quietly surprises him.
            lblHint.Text = t == null ? "new - give it an id" : "id сменить = переименовать";

            RefreshTopicList();
            selTopic.SelectedItem = t == null ? NewItem : t.Id;
            loading = false;
        }

        private void RefreshTopicList()
        {
            List<string> ids = new List<string>();
            for (int i = 0; i < work.Topics.Count; i++) ids.Add(work.Topics[i].Id);
            ids.Add(NewItem);
            selTopic.SetItems(ids.ToArray());
        }

        // Writes what is on screen back into the working copy. Called before
        // the screen changes and before saving, so an edit is never lost by
        // picking another topic.
        private void Keep()
        {
            string id = TopicId.CleanId(inpId.Text);

            // Editing an existing topic and clearing the id box to retype it
            // must not throw the answers away with it: the topic on screen
            // keeps the id it already had.
            TopicDef t = current.Length > 0 ? work.Find(current) : null;
            if (id.Length == 0)
            {
                if (t == null) return;                   // a nameless new topic is not kept
                id = t.Id;
            }

            // Renaming onto an id that already belongs to another topic would
            // write this screen's words onto that one and silently leave this
            // topic behind. Keep the old id instead and let him pick another.
            TopicDef clash = work.Find(id);
            if (clash != null && t != null && !ReferenceEquals(clash, t)) id = t.Id;
            if (t == null) t = clash;

            if (t == null)
            {
                t = new TopicDef(id, new string[0], "", "");
                work.Topics.Add(t);
            }
            t.Id = id;
            t.Words = Vocabulary.Clean(Lines(inpWords.Text));
            t.Ru = inpRu.Text.Trim();
            t.En = inpEn.Text.Trim();
            current = id;
        }

        private void DeleteTopic()
        {
            string id = current.Length > 0 ? current : TopicId.CleanId(inpId.Text);
            TopicDef t = id.Length == 0 ? null : work.Find(id);
            if (t == null) { ShowTopic(""); return; }

            if (MessageBox.Show(this,
                    "Удалить тему '" + t.Id + "'? Её ответы пропадут, и такие вопросы "
                    + "будут уходить в 'Needs an answer'.",
                    "Удалить тему", MessageBoxButtons.YesNo, MessageBoxIcon.Warning)
                != DialogResult.Yes) return;

            work.Topics.Remove(t);
            ShowTopic(work.Topics.Count > 0 ? work.Topics[0].Id : "");
        }

        // ---- word lists

        private void ShowList(int index)
        {
            if (index < 0 || index >= ListNames.Length) index = 0;
            loading = true;
            listIndex = index;
            inpList.Text = string.Join("\r\n", Get(index));
            selList.SelectedIndex = index;
            lblListHint.Text = Hint(index);
            loading = false;
        }

        private void KeepList()
        {
            Set(listIndex, Vocabulary.Clean(Lines(inpList.Text)));
        }

        private string[] Get(int i)
        {
            return ListOf(work, i);
        }

        // The same six lists on any vocabulary, so his copy and the shipped one
        // are read by one index and the offer cannot compare the wrong pair.
        private static string[] ListOf(Vocabulary v, int i)
        {
            switch (i)
            {
                case 0: return v.BuyParts;
                case 1: return v.BuyWords;
                case 2: return v.JunkParts;
                case 3: return v.ThanksParts;
                case 4: return v.ThanksWords;
                default: return v.ItemParts;
            }
        }

        private void Set(int i, string[] v)
        {
            if (v == null || v.Length == 0) return;      // an emptied list keeps its words
            switch (i)
            {
                case 0: work.BuyParts = v; break;
                case 1: work.BuyWords = v; break;
                case 2: work.JunkParts = v; break;
                case 3: work.ThanksParts = v; break;
                case 4: work.ThanksWords = v; break;
                default: work.ItemParts = v; break;
            }
        }

        private static string Hint(int i)
        {
            switch (i)
            {
                case 0: return "кусок слова: 'мест' ловит и 'места', и 'есть ещё место'";
                case 1: return "только слово целиком: 'го' не сработает внутри 'город'";
                case 2: return "оскорбления и спам - такому не отвечаем и не зовём";
                case 3: return "'спасибо' после забега - молчим";
                case 4: return "слово целиком, напр. ty, gg";
                default: return "признаки того, что вещь продают ТЕБЕ, а не просятся в пати";
            }
        }

        // ---- save

        private void ResetAll()
        {
            if (MessageBox.Show(this,
                    "Вернуть все темы, ответы и списки слов к заводским? "
                    + "Твои правки пропадут.",
                    "Сброс", MessageBoxButtons.YesNo, MessageBoxIcon.Warning)
                != DialogResult.Yes) return;

            Vocabulary d = Vocabulary.Default();
            work.BuyParts = d.BuyParts;
            work.BuyWords = d.BuyWords;
            work.JunkParts = d.JunkParts;
            work.ThanksParts = d.ThanksParts;
            work.ThanksWords = d.ThanksWords;
            work.ItemParts = d.ItemParts;
            work.Topics = d.Topics;
            ShowTopic(work.Topics.Count > 0 ? work.Topics[0].Id : "");
            ShowList(listIndex);
        }

        private void Commit()
        {
            // An id typed but never stored would be silently thrown away.
            string typed = TopicId.CleanId(inpId.Text);
            if (typed.Length == 0 && inpId.Text.Trim().Length > 0)
            {
                MessageBox.Show(this,
                    "Id темы может быть только из латиницы, цифр и дефиса: оно уходит "
                    + "в запрос к нейросети. Напиши, например, 'discount'.",
                    "Id темы", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            // Something typed into a brand new topic, with no id to find it
            // by, would vanish without a word.
            if (typed.Length == 0 && current.Length == 0
                && (inpWords.Text.Trim().Length > 0 || inpRu.Text.Trim().Length > 0
                    || inpEn.Text.Trim().Length > 0))
            {
                MessageBox.Show(this,
                    "У новой темы нет id - по нему её узнают и программа, и нейросеть. "
                    + "Напиши id латиницей, иначе всё, что ты сюда вписал, пропадёт.",
                    "Id темы", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            Keep();
            KeepList();
            DialogResult = DialogResult.OK;
            Close();
        }

        // The line is handed on AS TYPED, padding and all: Vocabulary.Clean is
        // what decides whether a space at the edge is meaningful, and it keeps
        // it only on a short fragment. Trimming here first destroyed that
        // decision - " ур" came back as "ур" and answered "да, с любого
        // уровня" to "ты дурак?", and "'s " came back as "'s" and read
        // "let's" as somebody selling to him. Only blank lines are dropped.
        internal static string[] Lines(string text)
        {
            List<string> xs = new List<string>();
            if (string.IsNullOrEmpty(text)) return xs.ToArray();
            string[] raw = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i].Trim().Length > 0) xs.Add(raw[i]);
            }
            return xs.ToArray();
        }
    }
}
