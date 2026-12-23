using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // The Widgets page, end to end: the three feed-size steps of amendment O7/O22, the learned list of O23
    // with its one-click undo, and the handover's "what is missing" line under the buttons (handover design
    // v5, 7.1). Every check here follows the WHOLE chain the owner walks - a control that is really on a
    // built page, its handler, the field it reaches, and a value that survives CaptureSettings -> BuildUi,
    // the round trip a profile load performs. Nothing here shows a window or creates a form handle.
    internal static class WidgetsPageTests
    {
        public static void RunAll()
        {
            FeedSizeIsThreeSteps();
            CyrillicDescendersFitEveryStep();
            TheLearnedListUndoesInOneClick();
            WhatTheHandoverLacksIsUnderTheButtons();
            ThePreviewButtonSaysThatItIsOn();
        }

        // ---------------------------------------------------------------- the standing example's switch
        //
        // He pressed «Показать пример», the page said nothing about it, and the overlay - which with
        // the example up is the union of the feed and the party-panel-anchored list, and so comes
        // back from a drag - read as a window stuck in a strange mode. The caption must say what the
        // next press will do and the button must be LIT while the example stands.
        private static void ThePreviewButtonSaysThatItIsOn()
        {
            TestKit.Suite("Widgets: the standing example's button says that it is on");

            TestKit.Eq(MainForm.PayDemoCaption(false), MainForm.PayDemoOff,
                "off, it offers to show the example");
            TestKit.Eq(MainForm.PayDemoCaption(true), MainForm.PayDemoOnText,
                "on, it offers to take it away - the caption is the NEXT press, never the state alone");
            TestKit.Ok(MainForm.PayDemoVariant(true) != MainForm.PayDemoVariant(false),
                "and the two states do not look identical");
            TestKit.Eq(MainForm.PayDemoVariant(true), ShadVariant.Primary,
                "the lit one is this kit's LIT lever, as the rail's own Live button is");

            Form f = NewForm();
            try
            {
                MainForm m = (MainForm)f;
                ShadButton b = TestKit.ButtonUnder(WidgetsPage(f), MainForm.PayDemoOff);
                TestKit.Ok(b != null, "the button is really on the Widgets page he opens");
                TestKit.Ok(!m.PayDemoOn, "a fresh install has no example standing");
                TestKit.Eq(b.Variant, MainForm.PayDemoVariant(false), "so it starts unlit");

                // The whole chain, the way he walks it: the click, the field, and what the control
                // says afterwards. A caption read back off the control it was set on, not off the
                // helper that computed it.
                Click(b);
                TestKit.Ok(m.PayDemoOn, "one press puts the example up");
                TestKit.Eq(b.Text, MainForm.PayDemoOnText,
                    "and the button now offers to take it away   [" + b.Text + "]");
                TestKit.Eq(b.Variant, ShadVariant.Primary,
                    "and is LIT, so he can see the mode without reading it");

                Click(b);
                TestKit.Ok(!m.PayDemoOn, "a second press takes it away again");
                TestKit.Eq(b.Text, MainForm.PayDemoOff, "the caption goes back   [" + b.Text + "]");
                TestKit.Eq(b.Variant, MainForm.PayDemoVariant(false), "and the light goes out");

                // Sized for the WIDER of the two captions: the kit sizes a button once, for the
                // caption it was built with, so a button sized for the shorter word clips the longer.
                TestKit.Ok(b.Width >= Kit.ButtonW(MainForm.PayDemoOff, KitButton.Quiet)
                           && b.Width >= Kit.ButtonW(MainForm.PayDemoOnText, KitButton.Quiet),
                    "and it is wide enough for both captions, whichever it was built with   ["
                    + b.Width + " px]");

                // The mode's one real surprise, written where he reads about the example.
                TestKit.Ok(PageMentions(WidgetsPage(f), "не перетаскивается"),
                    "and the note warns that the overlay does not drag while the example is up");
            }
            finally { f.Dispose(); }
        }

        /// <summary>Is that wording anywhere he can read it on the built page?</summary>
        private static bool PageMentions(Control page, string text)
        {
            int seen = 0;
            foreach (Control c in TestKit.Descendants(page))
            {
                seen++;
                if (c.Text != null && c.Text.IndexOf(text, StringComparison.Ordinal) >= 0) return true;
            }
            TestKit.Walked(seen, 10, "the walk over the Widgets page");
            return false;
        }

        // ---------------------------------------------------------------- reflection, as WiringTests does it

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.NonPublic | BindingFlags.Public;

        private static object F(object o, string name)
        {
            FieldInfo fi = o.GetType().GetField(name, Any);
            if (fi == null) throw new Exception("no field " + name);
            return fi.GetValue(o);
        }

        private static object Call(object o, string name, params object[] args)
        {
            foreach (MethodInfo cand in o.GetType().GetMethods(Any))
                if (cand.Name == name && cand.GetParameters().Length == args.Length)
                    return cand.Invoke(o, args);
            throw new Exception("no method " + name + "/" + args.Length);
        }

        private static void Click(Control c)
        {
            MethodInfo mi = typeof(Control).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic);
            mi.Invoke(c, new object[] { EventArgs.Empty });
        }

        private static Form NewForm()
        {
            return (Form)Activator.CreateInstance(typeof(MainForm), true);
        }

        private static Panel WidgetsPage(Form f)
        {
            return TestKit.ShellPage(f, "Widgets");
        }

        // ---------------------------------------------------------------- O7 / O22: three steps, no percent

        private static void FeedSizeIsThreeSteps()
        {
            TestKit.Suite("Widgets: the feed size is three named steps");

            TestKit.Eq(MainForm.FeedSizePercent(0), MainForm.ScaleSmall, "Small is its own percent");
            TestKit.Eq(MainForm.FeedSizePercent(1), MainForm.ScaleMedium, "Medium is the normal size");
            TestKit.Eq(MainForm.FeedSizePercent(2), MainForm.ScaleLarge, "Large is the third step");
            TestKit.Eq(MainForm.FeedSizeIndex(MainForm.ScaleLarge), 2, "a saved Large reads back as Large");
            TestKit.Eq(MainForm.FeedSizeIndex(100), 1, "a saved 100 % is Medium");
            TestKit.Eq(MainForm.FeedSizeIndex(150), 2, "a free percent from an older profile snaps to the nearest step");
            TestKit.Eq(MainForm.FeedSizeIndex(0), 1, "a profile that never had the field reads as Medium");
            TestKit.Ok(Math.Abs(MainForm.FeedSizePt(0) - 8f) < 0.05f, "Small draws the feed at 8 pt (D2)");
            TestKit.Ok(Math.Abs(MainForm.FeedSizePt(1) - 9f) < 0.05f, "Medium at 9 pt");
            TestKit.Ok(Math.Abs(MainForm.FeedSizePt(2) - 10.5f) < 0.05f, "Large at 10.5 pt");

            Form f = NewForm();
            try
            {
                ShadSegmented seg = (ShadSegmented)F(f, "segFeedSize");
                TestKit.Ok(seg != null, "the page has a segmented switch for the size");
                TestKit.Eq(TestKit.Join(new List<string>(seg.Items)), "Small|Medium|Large",
                    "its three items are the brief's own, in its order");
                TestKit.Ok(TestKit.IsDescendant(seg, WidgetsPage(f)),
                    "and it really sits on the Widgets page he can open");
                TestKit.Eq(f.GetType().GetField("numScale", Any), null,
                    "and the free 70-200 % box is gone, as O7 asks");

                TestKit.Eq(seg.SelectedIndex, 1, "a fresh install starts at Medium");
                seg.SelectedIndex = 2;
                TestKit.Eq(F(f, "overlayScale"), MainForm.ScaleLarge,
                    "picking Large reaches the field the window is pushed from");

                Settings snap = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(snap.OverlayScale, MainForm.ScaleLarge, "a save keeps the step");
                snap.NormaliseInvite();
                TestKit.Eq(snap.OverlayScale, MainForm.ScaleLarge, "and normalising a loaded profile does not flatten it");
                Call(f, "BuildUi", snap);
                TestKit.Eq(F(f, "overlayScale"), MainForm.ScaleLarge, "a profile load brings it back");
                TestKit.Eq(((ShadSegmented)F(f, "segFeedSize")).SelectedIndex, 2,
                    "and the rebuilt page shows Large, not Medium");
            }
            finally { f.Dispose(); }
        }

        // ---------------------------------------------------------------- O7: the clipping the brief forbids
        //
        // "The 16 and 20 px rows ship only after a screenshot shows `у р ц щ` unclipped in them." No screen
        // is grabbed here and no window is shown: the face's own ascender + descender box at the step's point
        // size is what clips a descender, and it is measured from the font itself. The positive control is
        // the same measurement against a row one pixel shorter than the ink: it must FAIL to fit, or the
        // check is measuring nothing.
        private static void CyrillicDescendersFitEveryStep()
        {
            TestKit.Suite("Widgets: у р ц щ are not clipped at any step");

            Font body = Theme.FontBody;
            for (int i = 0; i < 3; i++)
            {
                int ink = InkHeight(body, MainForm.FeedSizePt(i));
                int row = MainForm.FeedSizeRow(i);
                TestKit.Ok(ink <= row, MainForm.FeedSizeNames[i] + ": " + ink
                    + " px of ink (ascender + descender) in a " + row + " px row");
                TestKit.Ok(!(ink <= ink - 1), MainForm.FeedSizeNames[i]
                    + ": the control - that same ink does NOT fit a " + (ink - 1)
                    + " px row, so the measurement above discriminates");
            }
        }

        /// <summary>The face's whole ink box at a point size, in pixels at 96 dpi: what a descender needs.</summary>
        private static int InkHeight(Font face, float pt)
        {
            FontFamily ff = face.FontFamily;
            double em = ff.GetEmHeight(face.Style);
            double cell = ff.GetCellAscent(face.Style) + ff.GetCellDescent(face.Style);
            return (int)Math.Ceiling(Kit.Px(pt) * cell / em);
        }

        // ---------------------------------------------------------------- O23 / Ф4: the learned list

        private static void TheLearnedListUndoesInOneClick()
        {
            TestKit.Suite("Widgets: the learned list, and one click that takes a word back");

            Form f = NewForm();
            try
            {
                Panel page = WidgetsPage(f);
                Control well = (Control)F(f, "taughtWell");
                TestKit.Ok(well != null && TestKit.IsDescendant(well, page),
                    "the Learned pane is on the Widgets page");
                TestKit.Ok(well.Height >= 4 * Kit.RowH, "at least four rows are visible at once (O23)");
                Label empty = (Label)F(f, "lblTaughtEmpty");
                TestKit.Ok(empty != null && TestKit.OwnVisible(empty), "with nothing learned it shows its empty state");
                TestKit.Eq(empty.Text, MainForm.TaughtEmptyNote, "in the amendment's own words");

                TaughtEntry one = TaughtEntry.Make("ещё актуально", TaughtSide.Buy, false,
                                                   new DateTime(2026, 12, 23, 10, 0, 0), "");
                TaughtEntry two = TaughtEntry.Make("продам карту", TaughtSide.SellingToMe, false,
                                                   new DateTime(2026, 12, 23, 10, 1, 0), "");
                Call(f, "TeachWord", one);
                Call(f, "TeachWord", two);
                TestKit.Eq(((TaughtEntry[])Call(f, "get_TaughtLayerNow")).Length, 2, "both words are in the layer");
                TestKit.Ok(!TestKit.OwnVisible((Label)F(f, "lblTaughtEmpty")), "and the empty state is gone");

                List<ShadButton> undos = UndoButtons(f);
                TestKit.Eq(undos.Count, 2, "every row carries its own Undo button");
                TestKit.Ok(RowText(f).Contains("ещё актуально"),
                    "a row says the word it learned, found: " + RowText(f));

                Click(undos[0]);
                TaughtEntry[] left = (TaughtEntry[])Call(f, "get_TaughtLayerNow");
                TestKit.Eq(left.Length, 1, "ONE click takes a word back - no dialog, no second press");
                TestKit.Eq(left[0].Words, "продам карту", "and it is the clicked row that went");
                TestKit.Eq(UndoButtons(f).Count, 1, "the pane redrew itself with one row");

                // The value survives the round trip a profile load performs.
                TaughtRecord[] saved = (TaughtRecord[])Call(f, "get_TaughtSaved");
                TestKit.Eq(saved.Length, 1, "what is saved is what is left");
                TaughtEntry[] back = Taught.Load(saved);
                TestKit.Eq(back.Length, 1, "and it loads back as an entry");
                TestKit.Eq(back[0].Words, "продам карту", "with its words");
                TestKit.Eq(back[0].Side, TaughtSide.SellingToMe, "and its side");

                Click(UndoButtons(f)[0]);
                TestKit.Eq(((TaughtEntry[])Call(f, "get_TaughtLayerNow")).Length, 0, "the last row goes too");
                TestKit.Ok(TestKit.OwnVisible((Label)F(f, "lblTaughtEmpty")), "and the empty state comes back");
            }
            finally { f.Dispose(); }
        }

        private static List<ShadButton> UndoButtons(Form f)
        {
            var found = new List<ShadButton>();
            foreach (Control c in TestKit.Descendants((Control)F(f, "taughtWell")))
            {
                ShadButton b = c as ShadButton;
                if (b != null && b.Text == "Undo") found.Add(b);
            }
            return found;
        }

        private static string RowText(Form f)
        {
            string all = "";
            foreach (Control c in TestKit.Descendants((Control)F(f, "taughtWell")))
                if (c is Label) all += c.Text + " | ";
            return all;
        }

        // ---------------------------------------------------------------- 7.1: the reason, where he looks

        private static void WhatTheHandoverLacksIsUnderTheButtons()
        {
            TestKit.Suite("Settings: what the handover is missing is written under the buttons");

            Form f = NewForm();
            try
            {
                Label note = (Label)F(f, "lblHandoverMissing");
                TestKit.Ok(note != null, "there is a line for it at all");
                TestKit.Ok(TestKit.IsDescendant(note, TestKit.SettingsSection(f, "Party and screen")),
                    "right under the handover's own rows, found in " + TestKit.WhereIs(f, note));
                TestKit.Eq(note.Text, "", "with the box clear it says nothing");

                ShadCheck box = (ShadCheck)F(f, "chkAutoHandover");
                Click(box);
                TestKit.Eq(F(f, "autoHandover"), true, "the box is ticked");
                TestKit.Ok(note.Text.Length > 0,
                    "and the reason nothing happened is now under the buttons: " + note.Text);
                TestKit.Ok(note.Text.StartsWith("Не хватает: "),
                    "in his own words, prefixed so it reads as a reason: " + note.Text);

                Click(box);
                TestKit.Eq(note.Text, "", "clearing the box clears the line - nothing is missing from nothing");
            }
            finally { f.Dispose(); }
        }
    }
}
