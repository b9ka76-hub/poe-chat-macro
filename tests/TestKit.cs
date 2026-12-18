using System;
using System.Collections.Generic;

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
    }
}
