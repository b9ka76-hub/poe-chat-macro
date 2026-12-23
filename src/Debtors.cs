using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PoeChatMacro
{
    // One unpaid round of one player. Immutable: every change makes a new row.
    internal sealed class DebtorRow
    {
        public readonly string Name;    // as first written by the game
        public readonly DateTime When;  // the day the ledger closed on this row
        public readonly int Price;      // whole Divine Orbs owed
        public readonly int Paid;       // whole Divine Orbs taken, 0..Price-1

        public DebtorRow(string name, DateTime when, int price, int paid)
        {
            Name = Clean(name);
            When = when;
            Price = price < 0 ? 0 : price;
            Paid = paid < 0 ? 0 : paid;
        }

        public int Left { get { return Price - Paid > 0 ? Price - Paid : 0; } }

        public DebtorRow WithPaid(int paid) { return new DebtorRow(Name, When, Price, paid); }

        // A name is the only thing of a player's that this file holds, and the
        // line shape owns the tab and the newline, so they never get in.
        internal static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            bool space = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\t' || c == '\r' || c == '\n' || c == ' ')
                {
                    space = sb.Length > 0;   // runs collapse, the lead is dropped
                    continue;
                }
                if (space) { sb.Append(' '); space = false; }
                sb.Append(c);
            }
            return sb.ToString();
        }
    }

    // The permanent debtor list (design section 7): who ended a round without
    // paying, so the decision feed can say so when that player whispers again.
    //
    // Pure on purpose - rows in, a verdict out. Nothing here invites, types,
    // kicks or decides anything: the owner reads the note and judges. It is
    // deliberately only advice, because a character name is NOT an identity:
    // names are reused, renamed and spelled in another case, so two rows under
    // one name may be two people. That is why a repeat is kept as a second
    // dated row instead of being merged, and why nothing automatic hangs off it.
    //
    // The file, beside the journals, is three columns a line:
    //
    //     2026-12-23<TAB>Zapvolt<TAB>0/4
    //
    // It holds names and whole numbers and nothing else - no message text, no
    // token, no id - and the owner can wipe it with Erase or edit it in Notepad.
    internal static class Debtors
    {
        public const string FileName = "debtors.txt";

        // A year of carries must not grow a file without end. The newest rows
        // win, because an old debt is the one that matters least.
        public const int MaxPerName = 20;
        public const int MaxRows = 500;

        private static readonly object _file = new object();

        // ---------------------------------------------------------- names

        // Case and spaces are not identity: PoE shows a name as the player typed
        // it, and a whisper may arrive in any case.
        public static string Key(string name)
        {
            string s = DebtorRow.Clean(name);
            return s.Length == 0 ? "" : s.ToLowerInvariant();
        }

        // ---------------------------------------------------------- lines

        public static string Line(DebtorRow r)
        {
            if (r == null) return "";
            return r.When.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                 + "\t" + r.Name
                 + "\t" + r.Paid.ToString(CultureInfo.InvariantCulture)
                 + "/" + r.Price.ToString(CultureInfo.InvariantCulture);
        }

        // Never throws: a file a person edited is normal, not an error. A line
        // that is not a debt (no name, no price, already settled) is not a row.
        public static bool TryParseLine(string line, out DebtorRow row)
        {
            row = null;
            if (string.IsNullOrEmpty(line)) return false;
            if (line.TrimStart().StartsWith("#", StringComparison.Ordinal)) return false;

            string[] parts = line.Split('\t');
            if (parts.Length != 3) return false;

            DateTime when;
            if (!DateTime.TryParseExact(parts[0].Trim(), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out when)) return false;

            string name = DebtorRow.Clean(parts[1]);
            if (name.Length == 0) return false;

            string[] sum = parts[2].Trim().Split('/');
            if (sum.Length != 2) return false;

            int paid, price;
            if (!int.TryParse(sum[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out paid)) return false;
            if (!int.TryParse(sum[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out price)) return false;
            if (price <= 0 || paid < 0 || paid >= price) return false;

            row = new DebtorRow(name, when, price, paid);
            return true;
        }

        public static List<DebtorRow> Parse(string[] lines)
        {
            List<DebtorRow> xs = new List<DebtorRow>();
            if (lines == null) return xs;
            for (int i = 0; i < lines.Length; i++)
            {
                DebtorRow r;
                if (TryParseLine(lines[i], out r)) xs.Add(r);
            }
            return xs;
        }

        public static string Render(IList<DebtorRow> rows)
        {
            StringBuilder sb = new StringBuilder();
            if (rows != null)
                for (int i = 0; i < rows.Count; i++)
                {
                    if (rows[i] == null) continue;
                    sb.Append(Line(rows[i])).Append("\r\n");
                }
            return sb.ToString();
        }

        // ---------------------------------------------------------- the list

        // Every one of these returns a new list; the list handed in is never
        // touched, so a caller can keep the old one without a copy of its own.

        public static List<DebtorRow> Add(IList<DebtorRow> rows, string name, DateTime when, int price, int paid)
        {
            List<DebtorRow> xs = Copy(rows);
            string key = Key(name);
            if (key.Length == 0) return xs;
            if (price <= 0) return xs;      // nothing was owed
            if (paid >= price) return xs;   // paid in full is not a debt
            if (paid < 0) paid = 0;

            xs.Add(new DebtorRow(name, when, price, paid));
            return Trim(xs, key);
        }

        // The player paid, later, by hand or in a next round. The oldest debt
        // goes first; a row that reaches its price leaves the list.
        public static List<DebtorRow> Settle(IList<DebtorRow> rows, string name, int div)
        {
            List<DebtorRow> xs = Copy(rows);
            string key = Key(name);
            if (key.Length == 0 || div <= 0) return xs;

            int left = div;
            List<int> mine = new List<int>();
            for (int i = 0; i < xs.Count; i++)
                if (Key(xs[i].Name) == key) mine.Add(i);
            mine.Sort(delegate(int a, int b) { return xs[a].When.CompareTo(xs[b].When); });

            List<DebtorRow> dropped = new List<DebtorRow>();
            for (int i = 0; i < mine.Count && left > 0; i++)
            {
                DebtorRow r = xs[mine[i]];
                int take = left < r.Left ? left : r.Left;
                left -= take;
                DebtorRow paid = r.WithPaid(r.Paid + take);
                if (paid.Left <= 0) dropped.Add(r); else xs[mine[i]] = paid;
            }
            for (int i = 0; i < dropped.Count; i++) xs.Remove(dropped[i]);
            return xs;
        }

        // The owner forgives a name, or corrects a wrong row.
        public static List<DebtorRow> Forget(IList<DebtorRow> rows, string name)
        {
            List<DebtorRow> xs = new List<DebtorRow>();
            string key = Key(name);
            if (rows == null) return xs;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i] == null) continue;
                if (key.Length > 0 && Key(rows[i].Name) == key) continue;
                xs.Add(rows[i]);
            }
            return xs;
        }

        public static List<DebtorRow> Owed(IList<DebtorRow> rows, string name)
        {
            List<DebtorRow> xs = new List<DebtorRow>();
            string key = Key(name);
            if (rows == null || key.Length == 0) return xs;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i] != null && Key(rows[i].Name) == key) xs.Add(rows[i]);
            return xs;
        }

        public static bool Owes(IList<DebtorRow> rows, string name)
        {
            return Owed(rows, name).Count > 0;
        }

        public static int OwedDiv(IList<DebtorRow> rows, string name)
        {
            List<DebtorRow> mine = Owed(rows, name);
            int sum = 0;
            for (int i = 0; i < mine.Count; i++) sum += mine[i].Left;
            return sum;
        }

        // ---------------------------------------------------------- the note

        // What the decision feed shows when this player whispers again. null
        // means "nothing to say" - the caller shows no note at all. Russian,
        // like the rest of the read-out; no message text, only the facts.
        public static string Note(IList<DebtorRow> rows, string name)
        {
            List<DebtorRow> mine = Owed(rows, name);
            if (mine.Count == 0) return null;

            DebtorRow last = mine[0];
            for (int i = 1; i < mine.Count; i++)
                if (mine[i].When > last.When) last = mine[i];
            string day = last.When.ToString("dd.MM", CultureInfo.InvariantCulture);

            if (mine.Count == 1)
            {
                if (last.Paid > 0)
                    return "недоплатил " + day + ": "
                         + last.Paid.ToString(CultureInfo.InvariantCulture) + " из "
                         + last.Price.ToString(CultureInfo.InvariantCulture) + " div";
                return "кинул " + day + " на " + last.Price.ToString(CultureInfo.InvariantCulture) + " div";
            }

            return "кинул " + mine.Count.ToString(CultureInfo.InvariantCulture)
                 + " " + Times(mine.Count) + ", последний " + day
                 + ", долг " + OwedDiv(rows, name).ToString(CultureInfo.InvariantCulture) + " div";
        }

        // «2 раза», «5 раз», «11 раз», «21 раз», «22 раза». The count used to be
        // pasted in front of a hard-coded «раза», so from the fifth debt on the
        // note he reads while deciding whether to invite somebody said «кинул 5
        // раза» - and with MaxPerName = 20 the wrong form covered 5 through 20.
        // This is the rule PayPanelModel.Unattributed already uses two files
        // away, for its own word.
        private static string Times(int n)
        {
            int hundred = n % 100;
            int ten = n % 10;
            if (hundred >= 11 && hundred <= 14) return "раз";
            if (ten == 1) return "раз";
            if (ten >= 2 && ten <= 4) return "раза";
            return "раз";
        }

        // ---------------------------------------------------------- the file

        public static string FileIn(string dir)
        {
            return string.IsNullOrEmpty(dir) ? FileName : Path.Combine(dir, FileName);
        }

        // Best effort, like the journal: a debtor list that stops a round
        // because a folder is read-only is worse than no debtor list.
        //
        // This file is the ONLY copy of a debt - unlike the journal next door,
        // which is append-only - so the write is made twice over:
        //   * to a temp file first, then moved over the live one, so a write
        //     that is interrupted leaves the old list whole instead of half of
        //     the new one;
        //   * the list it replaces is kept as debtors.txt.bak, so an overwrite
        //     he did not mean (or that a program did not mean) can be undone by
        //     hand with the file he can already read in Notepad.
        public static bool Save(string dir, IList<DebtorRow> rows)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            string path = FileIn(dir);
            string tmp = path + ".tmp";
            try
            {
                string text = Render(rows);
                lock (_file)
                {
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(tmp, text, new UTF8Encoding(false));
                    if (File.Exists(path)) File.Replace(tmp, path, path + ".bak", true);
                    else File.Move(tmp, path);
                }
                return true;
            }
            catch (Exception)
            {
                try { lock (_file) { if (File.Exists(tmp)) File.Delete(tmp); } }
                catch (Exception) { }
                return false;
            }
        }

        // The list in the file, or NULL when the file is there and could not be
        // read. The two are not the same thing and used to answer the same way:
        // an empty list said both "nobody owes anything" and "a scan, an editor
        // or a second copy of the program is holding the file". A caller that
        // believed the empty one and saved afterwards replaced every debt in the
        // file with whatever it had just added (measured 2026-12-23). Nothing to
        // read - no folder, no file - is still an empty list, because a first run
        // owes nobody an error.
        public static List<DebtorRow> Load(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return new List<DebtorRow>();
            try
            {
                string path = FileIn(dir);
                lock (_file)
                {
                    if (!File.Exists(path)) return new List<DebtorRow>();
                    return Parse(File.ReadAllLines(path, Encoding.UTF8));
                }
            }
            catch (Exception) { return null; }
        }

        // The owner's "clear the list". Nothing to clear is success too.
        public static bool Erase(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                lock (_file)
                {
                    string path = FileIn(dir);
                    if (File.Exists(path)) File.Delete(path);
                }
                return true;
            }
            catch (Exception) { return false; }
        }

        // ---------------------------------------------------------- helpers

        private static List<DebtorRow> Copy(IList<DebtorRow> rows)
        {
            List<DebtorRow> xs = new List<DebtorRow>();
            if (rows == null) return xs;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i] != null) xs.Add(rows[i]);
            return xs;
        }

        // Caps, oldest first: per name, then over the whole file.
        private static List<DebtorRow> Trim(List<DebtorRow> xs, string key)
        {
            int mine = 0;
            for (int i = 0; i < xs.Count; i++) if (Key(xs[i].Name) == key) mine++;
            for (int i = 0; i < xs.Count && mine > MaxPerName; )
            {
                if (Key(xs[i].Name) == key) { xs.RemoveAt(i); mine--; }
                else i++;
            }
            while (xs.Count > MaxRows) xs.RemoveAt(0);
            return xs;
        }
    }
}
