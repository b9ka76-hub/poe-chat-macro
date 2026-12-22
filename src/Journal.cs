using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PoeChatMacro
{
    // The journal: one line per thing the program saw or did, one file per
    // day, beside decisions-*.txt. The summary is NOT counted alongside the
    // lines as they are written - it is read back off the file, so there is one
    // source of truth and a crash cannot make the two disagree.
    //
    // Line shape (fixed columns, so a person and the parser read the same line):
    //
    //     HH:mm:ss.f KIND    | detail
    //
    // The details the summary reads (everything else is free text for people):
    //     DECIDE  verdict=<LABEL> src=gw|wl sec=<seconds, -1 when not measured> ...
    //     INVITE  starts with "sent" or "refused"
    //     PARTY   "filled sec=<seconds to fill>" when a party filled
    //     SCREEN  contains "disagree" when the screen and the arrivals differ
    //     TG      contains "fail" when a send, edit or delete did not go through
    // CHAT, SAY, CALIB, SHOT, ERROR are counted by kind alone.
    internal static class Journal
    {
        public const string App = "APP";
        public const string Cycle = "CYCLE";
        public const string Chat = "CHAT";
        public const string Decide = "DECIDE";
        public const string Say = "SAY";
        public const string Invite = "INVITE";
        public const string Party = "PARTY";
        public const string Screen = "SCREEN";
        public const string Calib = "CALIB";
        public const string Shot = "SHOT";
        public const string Tg = "TG";
        public const string Error = "ERROR";

        // The longest kind (INVITE, SCREEN, DECIDE) plus one.
        private const int KindWidth = 7;
        private const string Bar = " | ";

        private static readonly object _file = new object();

        // ---------------------------------------------------------- the file

        public static string FileFor(string dir, DateTime when)
        {
            return Path.Combine(dir,
                "journal-" + when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".txt");
        }

        public static string ShotDir(string dir)
        {
            return Path.Combine(dir, "shots");
        }

        // Named after the moment it was taken; the day prefix is what ZipShots
        // matches on.
        public static string ShotName(DateTime when)
        {
            return "shot-" + when.ToString("yyyy-MM-dd-HHmmss-fff", CultureInfo.InvariantCulture) + ".png";
        }

        public static string Line(DateTime when, string kind, string detail)
        {
            string k = kind == null ? "" : kind;
            return when.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
                 + "." + (when.Millisecond / 100).ToString(CultureInfo.InvariantCulture)
                 + " " + k.PadRight(KindWidth) + Bar + OneLine(detail);
        }

        // One event is one line, whatever a player put in his message.
        private static string OneLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
        }

        // Best effort, by design: a journal that stops the round because a
        // folder is read-only is worse than no journal. Returns false instead
        // of throwing. Several watcher threads land here together; two appends
        // to one file at once is a sharing violation, so one lock covers them.
        public static bool Append(string dir, DateTime when, string kind, string detail)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                string line = Line(when, kind, detail);
                lock (_file)
                {
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.AppendAllText(FileFor(dir, when), line + "\r\n", new UTF8Encoding(false));
                    return true;
                }
            }
            catch (Exception) { return false; }
        }
    }
}
