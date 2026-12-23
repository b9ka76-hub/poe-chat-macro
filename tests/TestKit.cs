using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // Shared assertion helpers for the offline suites. Every suite returns the
    // number of failures from RunAll(); TestMain adds them up and sets the exit code.
    internal static class TestKit
    {
        public static int Fails;
        private static string _suite = "";

        public static void Suite(string name)
        {
            _suite = name;
            Console.WriteLine();
            Console.WriteLine("=== " + name);
        }

        public static void Check(bool ok, string what, string detail)
        {
            Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what
                + (detail.Length > 0 ? "   [" + detail + "]" : ""));
            if (!ok) Fails++;
        }

        public static void Eq(object got, object want, string what)
        {
            bool ok = got == null ? want == null : got.Equals(want);
            Check(ok, what, ok ? "" : "want " + Show(want) + ", got " + Show(got));
        }

        public static void Ok(bool got, string what) { Check(got, what, ""); }

        public static void Skip(string what, string why)
        {
            Console.WriteLine("SKIP  " + what + "   [" + why + "]");
        }

        private static string Show(object o)
        {
            if (o == null) return "null";
            string s = o.ToString();
            return s.Length > 60 ? "\"" + s.Substring(0, 60) + "...\"" : "\"" + s + "\"";
        }

        // Convenience for list assertions used across suites.
        public static string Join(List<string> xs)
        {
            return xs == null ? "null" : string.Join("|", xs.ToArray());
        }

        // ==================================================================
        // MainForm's source, for the suites that pin its wiring in the text.
        //
        // MainForm is a partial class: src\Program.cs, the redesign's Shell.cs
        // and Page.*.cs, and the MainForm.*.cs files tools\split moved out of
        // Program.cs by theme. FormFiles are those files - Program.cs first,
        // then every other src\*.cs that declares 'partial class MainForm', by
        // file name - and FormSource is their texts one after another. Code
        // moves between them without a pin noticing, which is the point: a pin
        // is about what the form does, not about which file holds it. The src
        // folder is the one beside the tests folder this file was compiled
        // from, so a worktree reads its own tree. Without src\Program.cs:
        // no files, and a null source.
        // ==================================================================

        private static readonly System.Text.RegularExpressions.Regex FormPart =
            new System.Text.RegularExpressions.Regex(
                @"^[ \t]*(?:(?:internal|public|private|protected|sealed|abstract|static|unsafe)[ \t]+)*partial[ \t]+class[ \t]+MainForm\b",
                System.Text.RegularExpressions.RegexOptions.Multiline);

        private static string SrcDir([System.Runtime.CompilerServices.CallerFilePath] string here = "")
        {
            return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(here),
                ".." + System.IO.Path.DirectorySeparatorChar + "src");
        }

        public static string[] FormFiles()
        {
            string dir = SrcDir();
            string program = System.IO.Path.Combine(dir, "Program.cs");
            if (!System.IO.File.Exists(program)) return new string[0];

            List<string> parts = new List<string>();
            foreach (string f in System.IO.Directory.GetFiles(dir, "*.cs"))
                if (!string.Equals(System.IO.Path.GetFileName(f), "Program.cs", StringComparison.OrdinalIgnoreCase)
                    && FormPart.IsMatch(System.IO.File.ReadAllText(f)))
                    parts.Add(f);
            parts.Sort(delegate(string a, string b)
            {
                return string.CompareOrdinal(System.IO.Path.GetFileName(a), System.IO.Path.GetFileName(b));
            });
            parts.Insert(0, program);
            return parts.ToArray();
        }

        public static string FormSource()
        {
            string[] files = FormFiles();
            if (files.Length == 0) return null;
            System.Text.StringBuilder all = new System.Text.StringBuilder();
            foreach (string f in files) all.Append(System.IO.File.ReadAllText(f)).Append('\n');
            return all.ToString();
        }

        // ==================================================================
        // The redesigned window (docs/REDESIGN.md sections 5, 8 and 15).
        //
        // The wiring suite reaches a control by its private field name. These
        // say WHERE it lives without the two lookups that went blind under
        // the redesign: a direct-child Controls.Contains, which is false as
        // soon as a row sits in a container, and a position, which moves with
        // every layout. They only read the form; nothing here shows it.
        // ==================================================================

        private const BindingFlags AnyField = BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.NonPublic | BindingFlags.Public;

        // A field of o, instance or static, by name. A missing one is an
        // error that names it, the way the suites' own F() reports it.
        private static object FieldOf(object o, string name)
        {
            FieldInfo fi = o.GetType().GetField(name, AnyField);
            if (fi == null) throw new Exception("no field " + name + " on " + o.GetType().Name);
            return fi.GetValue(o);
        }

        /// <summary>The shell's page table in tab order, caption -> page panel
        /// (MainForm.shellPages; ShellPage.Caption and ShellPage.Panel in Shell.cs).</summary>
        public static List<KeyValuePair<string, Panel>> ShellPageTable(Form f)
        {
            var table = new List<KeyValuePair<string, Panel>>();
            IEnumerable pages = FieldOf(f, "shellPages") as IEnumerable;
            if (pages == null) return table;
            foreach (object p in pages)
                table.Add(new KeyValuePair<string, Panel>((string)FieldOf(p, "Caption"), FieldOf(p, "Panel") as Panel));
            return table;
        }

        /// <summary>The page panel whose tab says caption ("Session", "Messages", "Settings");
        /// null when no tab does.</summary>
        public static Panel ShellPage(Form f, string caption)
        {
            foreach (KeyValuePair<string, Panel> kv in ShellPageTable(f))
                if (kv.Key == caption) return kv.Value;
            return null;
        }

        /// <summary>Every page panel of the shell, in tab order.</summary>
        public static List<Panel> ShellPagePanels(Form f)
        {
            var list = new List<Panel>();
            foreach (KeyValuePair<string, Panel> kv in ShellPageTable(f))
                if (kv.Value != null) list.Add(kv.Value);
            return list;
        }

        /// <summary>The Settings sections in list order (MainForm.SettingsSections).</summary>
        public static string[] SettingsSectionNames(Form f)
        {
            return FieldOf(f, "SettingsSections") as string[] ?? new string[0];
        }

        /// <summary>The panel of the Settings section called name ("Party and screen");
        /// null when there is no such section.</summary>
        public static Panel SettingsSection(Form f, string name)
        {
            string[] names = SettingsSectionNames(f);
            Panel[] panels = FieldOf(f, "settingsPanels") as Panel[];
            int i = Array.IndexOf(names, name);
            return i < 0 || panels == null || i >= panels.Length ? null : panels[i];
        }

        /// <summary>True when c sits anywhere under ancestor, however deep. Replaces
        /// page.Controls.Contains(c), which only sees direct children.</summary>
        public static bool IsDescendant(Control c, Control ancestor)
        {
            if (c == null || ancestor == null) return false;
            for (Control p = c.Parent; p != null; p = p.Parent)
                if (p == ancestor) return true;
            return false;
        }

        /// <summary>Every control under root, depth first, root excluded - the insides of a
        /// composite control included. Parts is the walk a layout check wants.</summary>
        public static List<Control> Descendants(Control root)
        {
            var all = new List<Control>();
            if (root == null) return all;
            foreach (Control c in root.Controls)
            {
                all.Add(c);
                all.AddRange(Descendants(c));
            }
            return all;
        }

        /// <summary>The controls a page is built from: depth first through the boxes a builder
        /// lays rows into (IsBox), never into a composite control's own insides (the TextBox of a
        /// ShadInput, the label over an empty pane).</summary>
        public static List<Control> Parts(Control root)
        {
            var all = new List<Control>();
            if (root == null) return all;
            foreach (Control c in root.Controls)
            {
                all.Add(c);
                if (IsBox(c)) all.AddRange(Parts(c));
            }
            return all;
        }

        /// <summary>A plain container a builder puts controls into (a Panel, a ShadCard), as opposed
        /// to a control that owns its children (ShadInput, ShadNumeric).</summary>
        public static bool IsBox(Control c)
        {
            return c is Panel && !(c is ShadInput) && !(c is ShadNumeric);
        }

        /// <summary>c's rectangle in the coordinates of ancestor, one of its parents.</summary>
        public static Rectangle BoundsIn(Control c, Control ancestor)
        {
            Rectangle r = c.Bounds;
            for (Control p = c.Parent; p != null && p != ancestor; p = p.Parent)
                r.Offset(p.Left, p.Top);
            return r;
        }

        private static MethodInfo getState;

        /// <summary>The control's OWN Visible setting. Control.Visible reads false for every child
        /// of a form that was never shown - every form these suites build - so it cannot tell a
        /// parked or switched-off view from a live one. WinForms keeps the setting per control as
        /// a state bit (STATE_VISIBLE = 0x2); this reads that bit.</summary>
        public static bool OwnVisible(Control c)
        {
            if (getState == null)
                getState = typeof(Control).GetMethod("GetState", BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new Type[] { typeof(int) }, null);
            if (getState == null) throw new Exception("Control.GetState is gone: cannot read a control's own Visible bit");
            return (bool)getState.Invoke(c, new object[] { 0x2 });
        }

        /// <summary>The help badge that belongs to owner: of the badges in owner's parent, the
        /// nearest one to its right whose middle lies within owner's row (Kit.Help puts it 6 px
        /// after). Null when the owner has none.</summary>
        public static HelpBadge BadgeBeside(Control owner)
        {
            if (owner == null || owner.Parent == null) return null;
            HelpBadge best = null;
            foreach (Control c in owner.Parent.Controls)
            {
                HelpBadge hb = c as HelpBadge;
                if (hb == null || hb.Left <= owner.Left) continue;
                int mid = hb.Top + hb.Height / 2;
                if (mid < owner.Top - 4 || mid > owner.Bottom + 4) continue;
                if (best == null || Math.Abs(hb.Left - owner.Right) < Math.Abs(best.Left - owner.Right)) best = hb;
            }
            return best;
        }

        /// <summary>The first help badge under root whose bubble text contains text; null when none.</summary>
        public static HelpBadge BadgeMentioning(Control root, string text)
        {
            foreach (Control c in Descendants(root))
            {
                HelpBadge hb = c as HelpBadge;
                if (hb != null && hb.Help != null && hb.Help.IndexOf(text, StringComparison.Ordinal) >= 0) return hb;
            }
            return null;
        }

        /// <summary>The first ShadButton under root whose caption is exactly caption; null when none.</summary>
        public static ShadButton ButtonUnder(Control root, string caption)
        {
            foreach (Control c in Descendants(root))
            {
                ShadButton b = c as ShadButton;
                if (b != null && b.Text == caption) return b;
            }
            return null;
        }

        /// <summary>The guard every loop over controls ends with. A loop that asserts per child goes
        /// green while checking nothing once the children move into a container it does not enter;
        /// this line goes red instead.</summary>
        public static void Walked(int seen, int atLeast, string what)
        {
            Check(seen >= atLeast, what + ": the walk saw " + seen + " controls",
                seen >= atLeast ? "" : "want at least " + atLeast + " - the loop checked next to nothing");
        }

        /// <summary>Where a control lives, in words, for messages: "Session", "Settings > Telegram",
        /// or where it is instead when it is not on a page of the shell.</summary>
        public static string WhereIs(Form f, Control c)
        {
            if (c == null) return "nowhere: the field is null";
            foreach (KeyValuePair<string, Panel> kv in ShellPageTable(f))
            {
                if (!IsDescendant(c, kv.Value)) continue;
                // Two pages are built as a section list plus one panel per section: Settings, and since
                // 2026-12-23 Widgets. Name the section the control really sits in, for either of them.
                string where = InSection(c, kv.Key, SettingsSectionNames(f), FieldOf(f, "settingsPanels") as Panel[]);
                if (where != null) return where;
                where = InSection(c, kv.Key, FieldOf(f, "WidgetSections") as string[], FieldOf(f, "widgetPanels") as Panel[]);
                if (where != null) return where;
                return kv.Key;
            }
            if (c.Parent == null) return "no parent at all";
            return "outside the shell's pages, in a " + c.Parent.GetType().Name;
        }

        /// <summary>"&lt;page&gt; &gt; &lt;section&gt;" when c sits in one of those section panels, else null.</summary>
        private static string InSection(Control c, string page, string[] names, Panel[] panels)
        {
            if (names == null || panels == null) return null;
            for (int i = 0; i < panels.Length && i < names.Length; i++)
                if (IsDescendant(c, panels[i])) return page + " > " + names[i];
            return null;
        }
    }
}
