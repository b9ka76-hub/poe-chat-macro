// GameEyes.cs - the program's eyes: the vendored PoeOcr reader, loaded once.
//
// src\GameText.cs and model.bin are a PAIR delivered by the reader project and
// vendored here verbatim: GameText.cs is never edited in this repository. Their
// sha256 and the numbers measured for them are in docs\READER.md; an update is
// a replacement of both files and of those hashes, nothing else.
//
// Everything above the reader is here: loading it once without ever throwing,
// the gates a grab has to pass before it is believed, and a heartbeat, because
// eyes that have quietly stopped seeing are worse than no eyes.

using System;
using System.IO;

namespace PoeChatMacro
{
    // Anything that can read one line of game text out of a screen rectangle,
    // or refuse with a reason.
    //
    // There are two implementations: ScreenEyes, which grabs the real screen,
    // and the frame-backed one the tests use. The decision code in Promote
    // talks only to this, which is how a sequence that must never click on a
    // refusal can be tested without a desktop and without the game running.
    internal interface IScreenText
    {
        // True only when the rectangle holds exactly this text. The note is
        // for the journal either way: on a refusal it carries the reason and
        // the reading that was refused.
        bool Confirm(int x, int y, int w, int h, string expected, out string note);

        // The line as read, or null when it was refused. The note is the
        // reason on a refusal, the confidence on a reading.
        string ReadLine(int x, int y, int w, int h, out string note);

        // The line as read EVEN WHEN the reader refused it - its refusal
        // carries the reading it refused, and this hands that reading back
        // instead of dropping it. Only null when there was no text at all.
        //
        // This is safe for ONE job and one only: looking for a phrase that is
        // known in advance. Measured on another player's 1920x1080 frame of
        // the party-invite plate: the reader read his caption as "SENT A
        // PARTYINVITE" - one missing space - and then threw the whole reading
        // away as "low confidence", so the plate was never found however
        // generous the phrase matching above it was. Six of that frame's ten
        // candidate rows came back null the same way, on readings that are
        // plainly correct English.
        //
        // When the phrase is known, a bounded edit distance against it IS the
        // confidence test, and a stricter one than the reader's own: a wrong
        // plate would have to be read as almost exactly this caption. A NAME
        // is the opposite case - it is acted on as typed, nothing to compare
        // it with, and I for l is a different player - so the name keeps the
        // strict path and this call is never used for it.
        string ReadLineEvenIfUnsure(int x, int y, int w, int h, out string note);

        // The raw grey rectangle, or null and a reason. Promote needs the
        // pixels, not a reading: the menu's entries are centred on a plate
        // whose width depends on the member's name, so the rectangle to read
        // has to be built around the caption's own ink.
        byte[] Grab(int x, int y, int w, int h, out int gotW, out int gotH, out string note);

        // Why the eyes are not working, or "" when they are. Checked before a
        // sequence starts, so it can say so instead of silently doing nothing.
        string Blind { get; }
    }

    // The model, loaded once. Pure over grey arrays: it knows nothing about
    // the screen, which is what lets the tests feed it a saved frame.
    internal sealed class GameEyes
    {
        public const string ModelFile = "model.bin";

        // A few threads, not all of them: this runs beside the game.
        public const int Threads = 4;

        private readonly PoeOcr.GameTextReader reader;
        private readonly string why;
        private int reads;
        private int refusals;
        private DateTime lastRead = DateTime.MinValue;
        private readonly object tally = new object();

        private GameEyes(PoeOcr.GameTextReader r, string problem)
        {
            reader = r;
            why = problem == null ? "" : problem;
        }

        public static string DefaultModelPath()
        {
            try
            {
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ModelFile);
            }
            catch (Exception) { return ModelFile; }
        }

        // Never throws and never returns null: a missing or broken model.bin
        // comes back as eyes that are blind and say why.
        public static GameEyes Load(string path)
        {
            string p = string.IsNullOrEmpty(path) ? DefaultModelPath() : path;
            try
            {
                if (!File.Exists(p))
                    return new GameEyes(null, "нет файла " + ModelFile + " рядом с программой");

                PoeOcr.GameTextReader r = PoeOcr.GameTextReader.Load(p);
                r.MaxThreads = Threads;
                return new GameEyes(r, "");
            }
            catch (Exception ex)
            {
                return new GameEyes(null, ModelFile + " не загрузился: " + ex.Message);
            }
        }

        public bool Available { get { return reader != null; } }
        public string Why { get { return why; } }

        public int Reads { get { lock (tally) { return reads; } } }
        public int Refusals { get { lock (tally) { return refusals; } } }
        public DateTime LastRead { get { lock (tally) { return lastRead; } } }

        // The heartbeat, for the journal and for the owner's screen line.
        public string Heartbeat(DateTime now)
        {
            int r, bad;
            DateTime at;
            lock (tally) { r = reads; bad = refusals; at = lastRead; }
            if (!Available) return "глаза выключены: " + why;
            if (r == 0) return "глаза загружены, ещё ничего не читали";
            double ago = (now - at).TotalSeconds;
            if (ago < 0) ago = 0;
            return "прочитано " + r + ", отказов " + bad
                 + ", последнее чтение " + ago.ToString("0") + " с назад";
        }

        private void Counted(bool refused)
        {
            lock (tally)
            {
                reads++;
                if (refused) refusals++;
                lastRead = DateTime.Now;
            }
        }

        // ---- the two calls, straight onto the frozen surface ---------------

        public bool Confirm(byte[] grey, int w, int h, string expected, out string note)
        {
            note = "";
            if (!Available) { note = why; return false; }
            if (grey == null) { note = "нет картинки"; return false; }
            if (string.IsNullOrEmpty(expected)) { note = "нечего подтверждать"; return false; }

            try
            {
                PoeOcr.ReadResult r = reader.ReadExpected(grey, w, h, expected);
                Counted(r.Refused);
                if (r.Refused)
                {
                    note = r.Reason + " (прочитано \"" + Short(r.Text) + "\")";
                    return false;
                }
                note = "подтверждено, conf " + r.MinCharConf.ToString("0.000");
                return true;
            }
            catch (Exception ex)
            {
                Counted(true);
                note = "чтение сорвалось: " + ex.Message;
                return false;
            }
        }

        public string ReadLine(byte[] grey, int w, int h, out string note)
        {
            note = "";
            if (!Available) { note = why; return null; }
            if (grey == null) { note = "нет картинки"; return null; }

            try
            {
                PoeOcr.ReadResult r = reader.Read(grey, w, h,
                    PoeOcr.GameTextReader.GeneralConfMin, PoeOcr.GameTextReader.GeneralGapMax);
                Counted(r.Refused);
                if (r.Refused)
                {
                    note = r.Reason + " (прочитано \"" + Short(r.Text) + "\")";
                    return null;
                }
                note = "conf " + r.MinCharConf.ToString("0.000");
                return r.Text;
            }
            catch (Exception ex)
            {
                Counted(true);
                note = "чтение сорвалось: " + ex.Message;
                return null;
            }
        }

        // The reading the reader refused, handed back instead of dropped.
        // See IScreenText.ReadLineEvenIfUnsure for when this may be used.
        public string ReadLineEvenIfUnsure(byte[] grey, int w, int h, out string note)
        {
            note = "";
            if (!Available) { note = why; return null; }
            if (grey == null) { note = "нет картинки"; return null; }

            try
            {
                PoeOcr.ReadResult r = reader.Read(grey, w, h,
                    PoeOcr.GameTextReader.GeneralConfMin, PoeOcr.GameTextReader.GeneralGapMax);
                bool empty = r.Text == null || r.Text.Trim().Length == 0;
                // The heartbeat counts a reading we USE as a reading: eyes
                // that keep returning text are not the eyes it watches for.
                Counted(empty);
                if (empty)
                {
                    note = (r.Refused ? r.Reason : "пусто");
                    return null;
                }
                note = r.Refused
                    ? "несмотря на отказ (" + r.Reason + "), conf " + r.MinCharConf.ToString("0.000")
                    : "conf " + r.MinCharConf.ToString("0.000");
                return r.Text;
            }
            catch (Exception ex)
            {
                Counted(true);
                note = "чтение сорвалось: " + ex.Message;
                return null;
            }
        }

        // A refused reading goes into the journal only as evidence, so it is
        // kept short and kept on one line.
        public static string Short(string s)
        {
            if (s == null) return "";
            string t = s.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
            return t.Length <= 60 ? t : t.Substring(0, 60) + "...";
        }
    }

    // Pressing a button in this program makes THIS window the foreground one -
    // which is exactly the state every screen-reading step refuses to work in.
    // Checked on 2026-12-22: "Calibrate" guards on the game being in front and
    // is reached by a mouse click, so the guard could never pass. A press that
    // needs the game in front therefore does not refuse on the spot; it
    // watches the foreground for a few seconds while he switches back.
    //
    // Observed, not slept through: it returns the moment the game is there.
    internal static class GameFocus
    {
        public const int WaitMs = 10000;
        public const int StepMs = 100;

        public static bool WaitFor(Func<bool> ready, int limitMs, int stepMs)
        {
            if (ready == null) return false;
            if (ready()) return true;
            if (limitMs <= 0) return false;
            if (stepMs < 1) stepMs = 1;

            int start = Environment.TickCount;
            while (Environment.TickCount - start < limitMs)
            {
                System.Threading.Thread.Sleep(stepMs);
                if (ready()) return true;
            }
            return false;
        }
    }

    // The live eyes: the real screen, with the gates in front of it.
    //
    // Three things are checked before any rectangle is believed, because a
    // reviewer found all three missing from the design that failed: the game
    // has to be the window in front, the grab has to succeed, and an all-black
    // frame means exclusive fullscreen and is refused rather than read.
    internal sealed class ScreenEyes : IScreenText
    {
        private readonly GameEyes eyes;
        private readonly Func<bool> gameInFront;
        private string lastGrabError = "";

        public ScreenEyes(GameEyes model, Func<bool> foreground)
        {
            eyes = model;
            gameInFront = foreground;
        }

        public GameEyes Model { get { return eyes; } }

        public string Blind
        {
            get
            {
                if (eyes == null) return "глаза не созданы";
                if (!eyes.Available) return eyes.Why;
                if (gameInFront != null && !gameInFront()) return "окно игры не впереди";
                return "";
            }
        }

        // null plus a reason, never an exception: this runs on the watcher
        // thread and on the UI thread, and neither may die of a screen grab.
        public byte[] Grab(int x, int y, int w, int h, out int gotW, out int gotH, out string reason)
        {
            gotW = 0; gotH = 0; reason = "";

            string blind = Blind;
            if (blind.Length > 0) { reason = blind; return null; }

            byte[] grey = ScreenGrab.GreyStrip(x, y, w, h, out gotW, out gotH, out lastGrabError);
            if (grey == null)
            {
                reason = "не снялся экран: " + lastGrabError;
                return null;
            }
            if (PartyPanel.IsBlank(grey, gotW, gotH))
            {
                reason = "кадр чёрный - игра в эксклюзивном полноэкранном режиме";
                return null;
            }
            return grey;
        }

        public bool Confirm(int x, int y, int w, int h, string expected, out string note)
        {
            int gw, gh;
            byte[] grey = Grab(x, y, w, h, out gw, out gh, out note);
            if (grey == null) return false;
            return eyes.Confirm(grey, gw, gh, expected, out note);
        }

        public string ReadLine(int x, int y, int w, int h, out string note)
        {
            int gw, gh;
            byte[] grey = Grab(x, y, w, h, out gw, out gh, out note);
            if (grey == null) return null;
            return eyes.ReadLine(grey, gw, gh, out note);
        }

        public string ReadLineEvenIfUnsure(int x, int y, int w, int h, out string note)
        {
            int gw, gh;
            byte[] grey = Grab(x, y, w, h, out gw, out gh, out note);
            if (grey == null) return null;
            return eyes.ReadLineEvenIfUnsure(grey, gw, gh, out note);
        }
    }
}
