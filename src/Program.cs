// PoE Chat Macro - rotates Path of Exile trade channels and posts a message.
// Native WinForms, .NET Framework 4.x. Input via SendInput (scancodes).
//
// Send sequence follows awakened-poe-trade (main/src/shortcuts/text-box.ts:18-50):
//   Enter -> [Ctrl+A] -> Ctrl+V (or typed text) -> Enter -> Escape
// Message text travels by clipboard, not synthesized keystrokes - that is the
// pattern with evidence behind it, and the only one proven for non-ASCII.
//
// Delays follow nidark/Poe-Companion (PoeCompanion.ahk:128, 771-776).
// UI tokens come from the shadcn/ui Figma kit - see Theme.cs.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // ------------------------------------------------------------------ input

    internal static class PoeInput
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Explicit, Size = 40)]
        private struct INPUT
        {
            [FieldOffset(0)] public uint type;
            [FieldOffset(8)] public KEYBDINPUT ki;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder s, int max);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;
        private const uint KEYEVENTF_SCANCODE = 0x0008;

        // Scancodes (set 1) - layout independent, unlike virtual keys.
        public const ushort SC_ESC = 0x01;
        public const ushort SC_ENTER = 0x1C;
        public const ushort SC_CTRL = 0x1D;
        public const ushort SC_SHIFT = 0x2A;
        public const ushort SC_A = 0x1E;
        public const ushort SC_V = 0x2F;

        private static void Send(INPUT[] inputs)
        {
            uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
            if (sent != inputs.Length)
            {
                throw new InvalidOperationException(
                    "SendInput was blocked (sent " + sent + " of " + inputs.Length +
                    "). Run as Administrator - PoE may run at a higher integrity level.");
            }
        }

        private static INPUT Scan(ushort scan, bool up)
        {
            INPUT i = new INPUT();
            i.type = INPUT_KEYBOARD;
            i.ki.wScan = scan;
            i.ki.dwFlags = KEYEVENTF_SCANCODE | (up ? KEYEVENTF_KEYUP : 0);
            return i;
        }

        private static INPUT Uni(char c, bool up)
        {
            INPUT i = new INPUT();
            i.type = INPUT_KEYBOARD;
            i.ki.wScan = c;
            i.ki.dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0);
            return i;
        }

        public static void Tap(ushort scan)
        {
            Send(new[] { Scan(scan, false), Scan(scan, true) });
        }

        public static void CtrlTap(ushort scan)
        {
            Send(new[]
            {
                Scan(SC_CTRL, false), Scan(scan, false),
                Scan(scan, true), Scan(SC_CTRL, true)
            });
        }

        // A held physical Shift would turn the line into a modified keypress.
        public static void ReleaseModifiers()
        {
            Send(new[] { Scan(SC_SHIFT, true), Scan(SC_CTRL, true) });
        }

        public static void TypeText(string s, int charDelayMs)
        {
            foreach (char c in s)
            {
                if (c == '\n' || c == '\r') continue;
                Send(new[] { Uni(c, false), Uni(c, true) });
                if (charDelayMs > 0) Thread.Sleep(charDelayMs);
            }
        }

        public static string ActiveWindowTitle()
        {
            StringBuilder sb = new StringBuilder(512);
            GetWindowTextW(GetForegroundWindow(), sb, sb.Capacity);
            return sb.ToString();
        }

        // Panic key: Pause/Break.
        public static bool PanicKeyDown()
        {
            return (GetAsyncKeyState(0x13) & 0x8000) != 0;
        }
    }

    // --------------------------------------------------------------- settings

    [DataContract]
    internal sealed class MessagePreset
    {
        [DataMember] public string Name = "";
        [DataMember] public string Text = "";
        [DataMember] public string Command = "";
        [DataMember] public string Language = "";
    }

    [DataContract]
    internal sealed class MacroVariant
    {
        [DataMember] public string Name = "";
        [DataMember] public string Steps = "";
    }

    [DataContract]
    internal sealed class MacroBind
    {
        [DataMember] public string Name = "";
        [DataMember] public int Key = 0;      // Keys value, modifier flags included
        [DataMember] public string Steps = "";
        [DataMember] public MacroVariant[] Variants = null;
        [DataMember] public int ActiveVariant = 0;
    }

    [DataContract]
    internal sealed class Settings
    {
        [DataMember] public string Message = "$WTS  Испытания схемы 4 этаж / 8 очков восхождения / 3div // ОПЛАТА ПОСЛЕ — СКАМ ГИЛЬД-РЕПОРТ";
        [DataMember] public string Steps = "{cmd} {t} {lang}|1000\r\n{tag}{msg}|2500";
        [DataMember] public int MaxTrade = 10;
        [DataMember] public int TradeStart = 1;
        [DataMember] public int CycleDelayMs = 2500;
        [DataMember] public int JitterMs = 150;
        [DataMember] public int CharDelayMs = 8;
        [DataMember] public int OpenChatDelay = 130;
        [DataMember] public int PreSendDelay = 130;
        [DataMember] public bool UseClipboard = true;
        [DataMember] public bool ClearChatBox = true;
        [DataMember] public bool CloseChatAfter = false;
        [DataMember] public int Counter = 1;
        [DataMember] public int CounterStep = 1;
        [DataMember] public bool OnlyWhenFocused = true;
        [DataMember] public string WindowTitle = "Path of Exile";
        [DataMember] public bool ManualMode = false;
        [DataMember] public bool DarkTheme = true;
        [DataMember] public MessagePreset[] Presets = null;
        [DataMember] public int ActivePreset = 0;
        [DataMember] public bool RotatePool = false;
        [DataMember] public string ChannelCommand = "/trade";
        [DataMember] public string MessageTag = "$";
        [DataMember] public bool AlwaysOnTop = true;
        [DataMember] public int StartKey = 0x77;   // F8
        [DataMember] public int StopKey = 0x78;    // F9
        [DataMember] public string LastProfile = "";
        [DataMember] public MacroBind[] Macros = null;

        // ---- auto-invite (Task 5). DataContractJsonSerializer never runs field
        // initialisers, so a profile written before this feature deserialises
        // with 0 / null / false here; NormaliseInvite() puts the documented
        // defaults back and NormalisePool() calls it on every load path.
        [DataMember] public bool InviteOn = false;
        [DataMember] public int InviteSlots = DefaultSlots;
        [DataMember] public string GameLogPath = "";
        [DataMember] public string CharacterName = "";
        [DataMember] public string IgnoreList = "";          // one name per line
        [DataMember] public string ApiKey = "";              // never committed
        [DataMember] public string ApiModel = DefaultApiModel;
        [DataMember] public bool ApiOn = false;
        // Kept so a profile written before the vocabulary still loads: its
        // six answers are copied onto the matching topics once, then these
        // stay null and the vocabulary is the only copy.
        [DataMember] public string[] AnswerRu;
        [DataMember] public string[] AnswerEn;
        [DataMember] public Vocabulary Words;
        // The shipped words he was offered and turned down. Null is the zero
        // value an old profile deserialises to, and it means "nothing
        // declined" - so the offer appears once, and his "no" is final.
        [DataMember] public string[] WordsDeclined;
        [DataMember] public double AskPriceDiv = Classifier.OwnerPriceDiv;
        // Inverted on purpose: an old profile deserializes every bool as
        // false, and false must mean "follow the newest line", which is how
        // the pane has always behaved.
        [DataMember] public bool DecisionsNoFollow;
        // False = the slot count decides a full party, which is how it has
        // always behaved, so an old profile deserialises to the old behaviour.
        [DataMember] public bool InviteOnlyGameFull;
        // The Telegram notice. Off and empty on an old profile, which is what
        // "not set up" means anyway. The token is a secret and lives only here,
        // in poe-chat-macro.json - never in the repository or a release.
        [DataMember] public bool TgOn;
        [DataMember] public string TgToken = "";
        [DataMember] public string TgChat = "";
        // The two messages the bot keeps in that chat: the round, which is
        // edited in place for ever, and the full-party push, which is deleted
        // when the next round starts. 0 = not sent yet. Saved, or a restart
        // mid-evening would start a second round message and there would be
        // three.
        [DataMember] public int TgStatusId;
        [DataMember] public int TgFullId;
        // The day's numbers, once a day, silently. Off and empty is the zero
        // value an old profile deserialises to, and it is also "never sent":
        // the first tick records today and waits for the day to finish.
        // TgSummaryDay is the last day the check ran, as yyyy-MM-dd.
        [DataMember] public bool TgDaily;
        // The owner's questions on his phone. Off at its zero value, so an
        // old profile reads it as off and nothing leaves the PC until he asks.
        [DataMember] public bool TgQuestions;
        [DataMember] public string TgSummaryDay = "";

        // Counting the party off the screen. Everything zero or false means
        // "not set up", which is what an old profile deserialises to and what
        // a fresh install starts as.
        [DataMember] public bool ScreenOn;
        [DataMember] public int ScreenY0;
        [DataMember] public int ScreenPitch;
        [DataMember] public int ScreenX0;
        [DataMember] public int ScreenX1;
        [DataMember] public int ScreenEdge;
        [DataMember] public bool ResumeOnLeave;

        // Inviting back the people who invite us. Off, no key and no harvested
        // notice is exactly what an old profile deserialises to, and that is
        // the off state: the program has never moved his mouse before, so the
        // zero value has to be "do not".
        [DataMember] public bool InviteBackOn;
        [DataMember] public string SocialKey = "";      // "" means J

        // Handing the party over to the runner. Off, and with no name, on
        // every profile that predates it: the serializer does not run field
        // initialisers, so false and "" are what an old file reads as, which
        // is exactly the safe answer. PromoteOffsetKnown exists because 0 is a
        // legal offset, so 0 cannot also mean "never learned".
        [DataMember] public bool PromoteOn;
        [DataMember] public string RunnerNick = "";
        [DataMember] public bool PromoteOffsetKnown;
        [DataMember] public int PromoteDy;
        [DataMember] public string StencilNotice = "";  // "" means not harvested

        public const int DefaultSlots = 5;
        public const string DefaultApiModel = "deepseek-v4.1-flash-1214";

        // The documented defaults for every invite field, applied to a fresh
        // Settings and to an old profile that predates them alike.
        public void NormaliseInvite()
        {
            if (InviteSlots <= 0) InviteSlots = DefaultSlots;
            if (GameLogPath == null) GameLogPath = "";
            if (CharacterName == null) CharacterName = "";
            if (IgnoreList == null) IgnoreList = "";
            if (TgToken == null) TgToken = "";
            if (TgChat == null) TgChat = "";
            if (TgSummaryDay == null) TgSummaryDay = "";
            if (SocialKey == null) SocialKey = "";
            if (StencilNotice == null) StencilNotice = "";
            if (ApiKey == null) ApiKey = "";
            if (string.IsNullOrEmpty(ApiModel)) ApiModel = DefaultApiModel;
            if (AskPriceDiv <= 0) AskPriceDiv = Classifier.OwnerPriceDiv;
            Words = MigrateWords();
            AnswerRu = null;
            AnswerEn = null;
        }

        // The six answers of an older profile, in the old enum's order:
        // None, Level, Points, When, Price, Reqs, Terms, Other. His friend is
        // running one of those, and losing his answers on upgrade would be
        // the program quietly forgetting his words.
        private static readonly string[] LegacyOrder = new string[]
        { "level", "points", "when", "price", "reqs", "terms" };

        private Vocabulary MigrateWords()
        {
            Vocabulary v = (Words == null ? new Vocabulary() : Words).Repaired();
            for (int i = 0; i < LegacyOrder.Length; i++)
            {
                TopicDef t = v.Find(LegacyOrder[i]);
                if (t == null) continue;
                int old = i + 1;                       // index 0 was Topic.None
                if (AnswerRu != null && old < AnswerRu.Length
                    && !string.IsNullOrEmpty(AnswerRu[old])) t.Ru = AnswerRu[old];
                if (AnswerEn != null && old < AnswerEn.Length
                    && !string.IsNullOrEmpty(AnswerEn[old])) t.En = AnswerEn[old];
            }
            return v;
        }

        // The owner's lists travel as one text box per list, one entry a line.
        public static List<string> SplitLines(string text)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(text)) return result;
            foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                string t = raw.Trim();
                if (t.Length > 0) result.Add(t);
            }
            return result;
        }

        // Everything the engine needs, built from the saved settings.
        public InviteConfig ToInviteConfig()
        {
            var cfg = new InviteConfig();
            cfg.Slots = InviteSlots > 0 ? InviteSlots : DefaultSlots;
            cfg.OnlyGameFull = InviteOnlyGameFull;
            cfg.ResumeOnLeave = ResumeOnLeave;
            cfg.Ignore = SplitLines(IgnoreList);
            cfg.Voc = (Words == null ? new Vocabulary() : Words).Repaired();
            return cfg;
        }

        public const int MacroCount = 5;

        public void NormaliseMacros()
        {
            var list = new System.Collections.Generic.List<MacroBind>();
            if (Macros != null) list.AddRange(Macros);
            while (list.Count < MacroCount) list.Add(new MacroBind());
            if (list.Count > MacroCount) list.RemoveRange(MacroCount, list.Count - MacroCount);
            foreach (MacroBind m in list)
            {
                if (m.Name == null) m.Name = "";
                if (m.Steps == null) m.Steps = "";

                // Two language versions per macro. An older config only had one
                // list of lines - it becomes the first (RU) version.
                var vs = new System.Collections.Generic.List<MacroVariant>();
                if (m.Variants != null) vs.AddRange(m.Variants);
                string[] labels = { "RU", "EN" };
                while (vs.Count < labels.Length) vs.Add(new MacroVariant());
                if (vs.Count > labels.Length) vs.RemoveRange(labels.Length, vs.Count - labels.Length);
                for (int vi = 0; vi < vs.Count; vi++)
                {
                    if (vs[vi].Steps == null) vs[vi].Steps = "";
                    vs[vi].Name = labels[vi];
                }
                if (vs[0].Steps.Length == 0 && m.Steps.Length > 0) vs[0].Steps = m.Steps;
                m.Variants = vs.ToArray();
                if (m.ActiveVariant < 0 || m.ActiveVariant >= labels.Length) m.ActiveVariant = 0;
            }
            Macros = list.ToArray();
        }
        [DataMember] public int WindowWidth = 0;
        [DataMember] public int WindowHeight = 0;

        public const int PoolSize = 5;

        public const string RuTemplate = "$WTS  \u0418\u0441\u043F\u044B\u0442\u0430\u043D\u0438\u044F \u0441\u0445\u0435\u043C\u044B 4 \u044D\u0442\u0430\u0436 / 8 \u043E\u0447\u043A\u043E\u0432 \u0432\u043E\u0441\u0445\u043E\u0436\u0434\u0435\u043D\u0438\u044F / 3div // \u041E\u041F\u041B\u0410\u0422\u0410 \u041F\u041E\u0421\u041B\u0415 \u2014 \u0421\u041A\u0410\u041C \u0413\u0418\u041B\u042C\u0414-\u0420\u0415\u041F\u041E\u0420\u0422";
        public const string DeTemplate = "$WTS Sekhema-Pruefung Carry - Ebene 4 / 8 Aufstiegspunkte / 3div // ZAHLUNG DANACH - BETRUG = GILDEN-REPORT";
        public const string EsTemplate = "$WTS Carry Prueba de los Sekhemas - piso 4 / 8 puntos de ascendencia / 3div // PAGO DESPUES - ESTAFA = REPORTE AL GREMIO";
        public const string PtTemplate = "$WTS Carry Provacao dos Sekhemas - andar 4 / 8 pontos de ascendencia / 3div // GOLPE = REPORTE DE GUILDA, PAGAMENTO DEPOIS";
        public const string EnTemplate = "$WTS Trial of the Sekhemas carry - floor 4 / 8 ascendancy points / 3div // PAYMENT AFTER - SCAMMERS GET GUILD REPORTED";

        // A fresh install and older configs only carry the single Message field.
        public void NormalisePool()
        {
            var list = new System.Collections.Generic.List<MessagePreset>();
            if (Presets != null) list.AddRange(Presets);
            while (list.Count < PoolSize) list.Add(new MessagePreset());
            if (list.Count > PoolSize) list.RemoveRange(PoolSize, list.Count - PoolSize);
            foreach (MessagePreset m in list)
            {
                if (m.Name == null) m.Name = "";
                if (m.Text == null) m.Text = "";
                if (m.Command == null) m.Command = "";
                if (m.Language == null) m.Language = "";
                // The Russian channel code is LATIN "ru". It shipped as
                // Cyrillic "ру" until the owner said so on 2026-12-22, and the
                // game answers that with "That realm does not exist". The
                // fixed default below only reaches a profile nobody ever
                // filled in, so an existing one is repaired right here.
                if (m.Language.Trim().ToLowerInvariant() == "ру") m.Language = "ru";
            }
            // Slots are LANGUAGES, not regions. PoE has no language channels: a
            // channel is league + number + realm, so an EN and a RU client on the
            // same number sit in the same room. Reaching a different audience means
            // posting the same offer in their language, which is what these are for.
            bool blank = true;
            foreach (MessagePreset m in list) if (m.Text.Length > 0 || m.Name.Length > 0) { blank = false; break; }
            if (blank)
            {
                string[] names = { "\u0420\u0443\u0441\u0441\u043A\u0438\u0439", "English", "", "", "" };
                // Only the two codes confirmed in game ship filled in:
                // "/trade 1 ru" and "/trade 1 en". Slots 3-5 are left blank on
                // purpose - a guessed code answers "That realm does not exist".
                // The Russian code is LATIN "ru": it shipped as Cyrillic "\u0440\u0443"
                // until the owner said so on 2026-12-22, and he is the one
                // typing it into the game every day.
                string[] langs = { "ru", "en", "", "", "" };
                string[] bodies = { RuTemplate, EnTemplate, "", "", "" };
                for (int i = 0; i < list.Count && i < names.Length; i++)
                {
                    list[i].Name = names[i];
                    list[i].Text = bodies[i];
                    list[i].Command = "/trade";
                    list[i].Language = langs[i];
                }
            }
            foreach (MessagePreset m in list) if (m.Command.Length == 0) m.Command = "/trade";
            if (!string.IsNullOrEmpty(Message) && Message != RuTemplate) list[0].Text = Message;
            Presets = list.ToArray();
            if (ActivePreset < 0 || ActivePreset >= PoolSize) ActivePreset = 0;
            NormaliseMacros();
            NormaliseInvite();
        }

        public static string Path
        {
            get
            {
                string dir = System.IO.Path.GetDirectoryName(Application.ExecutablePath);
                return System.IO.Path.Combine(dir, "poe-chat-macro.json");
            }
        }

        public static Settings Load()
        {
            try
            {
                if (!File.Exists(Path)) { var d = new Settings(); d.NormalisePool(); return d; }
                // Notepad and PowerShell write UTF-8 with a BOM; the JSON reader
                // treats the BOM bytes as a stray character and throws.
                byte[] raw = File.ReadAllBytes(Path);
                int skip = (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
                using (var fs = new MemoryStream(raw, skip, raw.Length - skip))
                {
                    var ser = new DataContractJsonSerializer(typeof(Settings));
                    var s = (ser.ReadObject(fs) as Settings) ?? new Settings();
                    s.NormalisePool();
                    return s;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Settings file unreadable, using defaults:\r\n" + ex.Message,
                    "PoE Chat Macro");
                return new Settings();
            }
        }

        public void Save()
        {
            using (FileStream fs = File.Create(Path))
            {
                new DataContractJsonSerializer(typeof(Settings)).WriteObject(fs, this);
            }
        }
    }

    // Named setting profiles live in profiles\<name>.json next to the exe.
    // The live config stays in poe-chat-macro.json; a profile is a copy of it.
    internal static class ProfileStore
    {
        public static string Dir
        {
            get
            {
                string exeDir = System.IO.Path.GetDirectoryName(Application.ExecutablePath);
                return System.IO.Path.Combine(exeDir ?? ".", "profiles");
            }
        }

        public static string Sanitise(string name)
        {
            if (name == null) return "";
            name = name.Trim();
            foreach (char bad in System.IO.Path.GetInvalidFileNameChars())
                name = name.Replace(bad.ToString(), "");
            return name.Length > 48 ? name.Substring(0, 48) : name;
        }

        public static string[] List()
        {
            try
            {
                if (!Directory.Exists(Dir)) return new string[0];
                string[] files = Directory.GetFiles(Dir, "*.json");
                var names = new List<string>();
                foreach (string f in files) names.Add(System.IO.Path.GetFileNameWithoutExtension(f));
                names.Sort(StringComparer.OrdinalIgnoreCase);
                return names.ToArray();
            }
            catch { return new string[0]; }
        }

        private static string PathFor(string name)
        {
            return System.IO.Path.Combine(Dir, Sanitise(name) + ".json");
        }

        public static bool Exists(string name)
        {
            string n = Sanitise(name);
            return n.Length > 0 && File.Exists(PathFor(n));
        }

        public static void Save(string name, Settings s)
        {
            string n = Sanitise(name);
            if (n.Length == 0) throw new ArgumentException("Profile name is empty.");
            Directory.CreateDirectory(Dir);
            using (FileStream fs = File.Create(PathFor(n)))
            {
                new DataContractJsonSerializer(typeof(Settings)).WriteObject(fs, s);
            }
        }

        public static Settings Load(string name)
        {
            string n = Sanitise(name);
            if (n.Length == 0 || !File.Exists(PathFor(n))) return null;

            byte[] raw = File.ReadAllBytes(PathFor(n));
            int skip = (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
            using (var ms = new MemoryStream(raw, skip, raw.Length - skip))
            {
                var s = new DataContractJsonSerializer(typeof(Settings)).ReadObject(ms) as Settings;
                if (s != null) s.NormalisePool();
                return s;
            }
        }

        public static void Delete(string name)
        {
            string n = Sanitise(name);
            if (n.Length == 0) return;
            if (File.Exists(PathFor(n))) File.Delete(PathFor(n));
        }
    }

    internal struct Step
    {
        public string Text;
        public int Delay;
    }

    // ------------------------------------------------------------------- form

    internal sealed class MainForm : Form
    {
        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        // Basic is laid out to the budget in docs/FRONTEND.md §0: the page is
        // exactly ContentBudget tall and the decision log is the fill pane that
        // absorbs the remainder, so neither has a number of its own any more.
        private const int BasicHeight = Ui.TabBand + Ui.MinContentBudget;
        // The screen line is three lines tall now: calibration answers with
        // what it measured, and that is the whole point of pressing it.
        private const int ScreenNoteLines = 3;
        // The Advanced page is a page of sections, taller than any screen it
        // opens on; the rest is reached by the wheel. It no longer has a height
        // constant: the one that was here was 1136 while the page had grown to
        // 1401, so the scrollbar clamped 353 px short and the last two sections
        // could not be reached at all. The height is measured off the children.
        // The gutter a page keeps under its lowest control.
        private const int PageBottomGutter = Ui.Gap16;

        // ---- the Advanced page grid ----
        // The wandering rhythm was the bug: one caption column, one control
        // column, one row step. Nothing on that page may place a control by a
        // number of its own.
        private const int AdvPadX = 16;          // captions and switches start here
        private const int AdvColX = 360;         // every control lines up here
        private const int AdvRowStep = 36;       // caption + control row to the next
        private const int AdvCheckStep = 30;     // one switch to the next
        private const int AdvSectionGap = 22;    // blank space before a heading
        // The page scrolls, so the vertical scrollbar eats into the width. A
        // full-width control measured against the whole panel pushed a
        // horizontal scrollbar in as well and cost 14 px of height with it.
        private const int AdvScrollbar = 20;
        private const int MacrosHeight = 520;
        private const int HK_MACRO_BASE = 10;

        private const int WM_HOTKEY = 0x0312;
        private const int HK_START = 1;
        private const int HK_STOP = 2;

        // widgets rebuilt on theme switch
        private ShadInput inpMessage, inpSteps, inpWindow, inpName, inpCommand, inpTag, inpLang;
        private ShadButton[] chips;
        private ShadSelect selProfile;
        private ShadInput inpProfileName;
        private string currentProfile = "";
        // The client size the window asked for, kept so the frame can be
        // argued with once it exists.
        private Size wantedClient;
        private bool suppressProfileEvents;
        private MessagePreset[] presets;
        private int activePreset;
        private MacroBind[] macros;

        // ---- auto-invite state carried across a BuildUi (Task 5).
        // These mirror the Settings fields of the same name. Task 6 binds the
        // Invites tab's controls to them; until then they are the only copy,
        // and CaptureSettings reads them straight back, which is what keeps
        // them alive across a theme switch.
        private volatile bool inviteOn;     // the watcher thread reads it for every log line
        private int inviteSlots = Settings.DefaultSlots;
        private bool onlyGameFull;
        private bool tgOn;
        private string tgToken = "";
        private string tgChat = "";
        private bool screenOn;
        private bool inviteBackOn;
        private string socialKey = "";
        private string stencilNotice = "";
        private bool resumeOnLeave;
        // Written on the UI thread (a calibration, a profile load) and read
        // on the watcher thread every two seconds. A five-field struct is not
        // assigned atomically: without this lock the watcher can read a Y0
        // from one calibration and a Pitch from the next and count a party
        // that is not there, confidently and with readable = true.
        private readonly object panelLock = new object();
        private PanelShape panel;
        // The title to match, kept here because the watcher thread must not
        // touch the text box it comes from.
        private volatile string wantedTitle = "Path of Exile";
        // Written on the UI thread at Start, read on the watcher thread.
        private volatile int screenSeen = -1;
        // Start opens the round, the Stop BUTTON closes it. Deliberately not
        // the fill clock: that stops on the fifth INVITE SENT and on the
        // game's "party is full", both long before the party is actually
        // assembled. Gating the screen poll on the clock froze the count at
        // whatever was on screen back then - "party 3/5" with nobody in the
        // party at all, because three had walked in and left since.
        private volatile bool roundOpen;

        // The owner's run is on: set by Start / F8, cleared by every stop HE
        // makes (Stop, F9, F8 again, the panic key, a theme switch, a profile
        // load). A stop the engine asks for because the party filled leaves
        // it set. "Refill when somebody leaves" acts only while it is set -
        // his rule, 2026-12-22: the refill works only during F8.
        private volatile bool runOn;
        private string screenNote = "";
        private DateTime lastGrab = DateTime.MinValue;
        // Watcher thread only: when the last readable frame was read, and
        // whether the last frame was one the journal already said was bad.
        private DateTime lastReadAt = DateTime.MinValue;
        private bool screenQuiet;
        // The whole panel fits in the first 160 columns and the first 900 rows
        // at 1080p; grabbing from the screen's own origin keeps the calibrated
        // numbers in screen coordinates, so they mean the same thing wherever
        // they are stored.
        private const int ScreenBandW = 160;
        private const int ScreenBandH = 900;
        private const int ScreenEveryMs = 2000;
        private const int PanelRows = 5;      // the owner is not in the panel
        private int tgStatusId;
        private int tgFullId;
        // What the round message should say, and what it is believed to say
        // now. One edit is in flight at a time; the worker keeps going until
        // the two agree, so the LAST thing that happened is always what ends
        // up on his screen - even if the party filled while a slower edit from
        // the ticker was still in the air.
        private readonly object tgLock = new object();
        // Which round the program is in. A push that only lands after the
        // owner has started the next round belongs to a round that is over,
        // and is taken away at once instead of being remembered as this one.
        private int tgRound;
        private string tgWanted;
        private string tgShown = "";
        private bool tgBusy;
        private DateTime tgLastEdit = DateTime.MinValue;
        // Telegram tolerates about one request a second per chat and there is
        // no documented limit for edits, so the round message is rewritten at
        // most this often - and only when it actually says something new.
        private const int TgEditEveryMs = 15000;
        private string gameLogPath = "";
        private volatile string characterName = "";
        private string ignoreList = "";
        private string apiKey = "";
        private string apiModel = Settings.DefaultApiModel;
        private bool apiOn;
        // The live vocabulary: topics, their answers and the word lists.
        // Mirrored here like every other setting so a rebuild of the UI keeps it.
        private Vocabulary vocab = Vocabulary.Default();
        // The shipped words he refused. Never null here, so every reader can
        // hand it straight to MissingCount.
        private string[] wordsDeclined = new string[0];
        private double askPriceDiv = Classifier.OwnerPriceDiv;

        // ---- Invites tab widgets. Every handler below writes into the mirror
        // field above, never only into the control: CaptureSettings reads the
        // mirrors, so a control bound to nothing dies on a theme switch.
        private ShadCheck chkInvite, chkApi;
        private ShadInput inpLogPath, inpIgnore, inpApiKey, inpAskPrice;
        private ShadNumeric numSlots;
        private ShadCheck chkGameFull;
        private ShadCheck chkScreen;
        private ShadCheck chkResume;
        private ShadCheck chkInviteBack;
        private ShadCheck chkPromote;
        private ShadInput inpRunner;
        private ShadInput inpSocialKey;
        private Label lblScreen;
        private ShadCheck chkTg;
        private ShadCheck chkTgDaily;
        private ShadButton btnTgUpload;
        private bool tgDaily;
        private bool tgQuestions;
        private ShadCheck chkTgQuestions;
        private string tgSummaryDay = "";
        private volatile bool uploadBusy;
        private volatile bool summaryBusy;
        private DateTime summaryTried = DateTime.MinValue;
        private ShadInput inpTgToken;
        private Label lblTg;
        private ShadSelect selModel, selTopic;
        private ShadButton btnVocab;
        private Label lblVocab;
        private ShadInput inpQueue, inpPending;
        private Label lblCounters;
        private Label lblFill;
        private Label lblParty;
        // Ticks the run clock under the decision feed. Nothing else in the form
        // needs a timer: everything else is redrawn when a log line arrives, and
        // a clock has to move on its own.
        private System.Windows.Forms.Timer clockTimer;
        private ShadCheck chkFollow;
        private bool followDecisions = true;

        // ---- the decision log, on the Basic tab. The log survives a theme switch
        // because it hangs off the form, not off a control, and it is not a setting:
        // nothing of it goes through CaptureSettings.
        private readonly DecisionLog decisions = new DecisionLog();
        private ShadInput inpDecisions;
        private Label lblHealth;
        private HelpBadge helpDecisions;

        // Written by ClassifyWhisper on the watcher thread and read by the same
        // thread a few lines later, within one Feed. Nothing else looks at them.
        // What one reading cost and what it decided. Ten whispers can now be
        // read at once, so these travel WITH their own line instead of sitting
        // in fields: shared, the decision feed would show one buyer's timing
        // next to another buyer's words.
        private sealed class Reading
        {
            public double TookSec = -1.0;
            public bool Gateway;
            public bool Failed;
            public int Context;
            public Verdict Verdict;
        }

        // The watcher: one background thread tailing the game's own log,
        // feeding the engine and pushing the engine's actions into the
        // sender's inbox. It touches no control except through BeginInvoke.
        private Thread watcher;
        private volatile bool watcherRunning;
        private InviteEngine engine;
        private InviteConfig engineCfg;
        private readonly object engineLock = new object();
        private ModelClassifier model;

        // The tail has a second reader: the overlay's chat feed. While the
        // overlay is open the log is read even with the auto-invite off, and
        // then the feed is the only one that gets the lines - WatcherLoop keeps
        // the engine out of it. Written on the UI thread, read on the watcher's.
        private volatile bool feedWanted;
        internal bool FeedWanted { get { return feedWanted; } }
        // Every watcher thread is started with the next number and leaves once
        // the number has moved on. Stop followed at once by Start - picking a
        // new log file, closing and reopening the overlay - used to wake the
        // old thread up again beside the new one: StopWatcher does not wait
        // for it, and StartWatcher raises the very flag it was told to watch.
        private volatile int watcherGen;
        // The chat lines the overlay shows. Made in the constructor, before
        // the UI is built: building the Invites page can start the watcher,
        // and the watcher hands every line it reads to the feed.
        private readonly ChatFeed feed;
        internal ChatFeed Feed { get { return feed; } }

        // The engine emits Invite and StopCycle in the same batch for the fifth
        // invite. Stopping at once kills the sender before DrainInbox types
        // that fifth /invite - "invited 5" on screen, four invites in the game.
        // So the stop waits until the inbox is empty.
        private volatile bool stopPending;
        // How many earlier messages from the same person the last verdict saw.

        private string stopReason = "";

        // The sender's priority inbox: /invite and answer lines the watcher
        // produced, drained by WorkerLoop between steps. Guarded by its own
        // lock because the watcher thread writes it and the sender reads it.
        private readonly Queue<InboxLine> inbox = new Queue<InboxLine>();
        private readonly object inboxLock = new object();

        // An invite is only worth sending while the buyer is still waiting.
        // DrainInbox holds everything while the game is unfocused, so a long
        // alt-tab would otherwise grow the queue without bound and then type a
        // ten-minute-old /invite at a buyer who has given up.
        private const int InboxMaxAgeMs = 90000;

        private struct InboxLine
        {
            public string Text;
            public DateTime When;

            public InboxLine(string text, DateTime when) { Text = text; When = when; }
        }

        // Test seam. Null in the app, so every line goes through SendChatLine
        // and the real keyboard; the wiring suite sets it to record lines
        // instead, which is how the drain order is proven without typing.
        // Set by the test suite through reflection to record what would be typed;
        // null in the shipped build, so every line goes to the real keyboard.
#pragma warning disable 649
        private Action<string> sendSink;
#pragma warning restore 649
        private int activeMacro;
        private ShadButton[] macroChips;
        private ShadInput inpMacroName, inpMacroSteps;
        private HotkeyBox hkMacro;
        private ShadButton[] variantButtons;
        private Panel pageMacros;
        private Panel pageInvites;
        private List<Step> pendingMacro;
        private ShadNumeric numMaxTrade, numTradeStart, numCycle, numOpenDelay,
                            numPreSend, numJitter, numCharDelay, numCounter, numCounterStep;
        private ShadCheck chkManual, chkClipboard, chkClear, chkClose, chkFocus, chkRotate, chkTop;
        private ShadButton btnReset, btnSave, btnLock;
        private bool uiLocked;
        private ShadCard statusCard;
        private Label lblMaxCap, lblStartCap;
        private Label lblTiming;
        private HotkeyBox hkStart, hkStop;
        private ShadButton btnStart, btnStop;
        // The slot row's three buttons: fields, because they are packed from
        // the right edge and the window is resizable.
        private ShadButton btnDup, btnCopy, btnClear;
        private Label lblState, lblDetail;
        private Panel pageBasic, pageAdvanced;
        // The themed scrollbars of the two pages that are longer than a screen.
        private ShadScroll advScroll, invScroll;
        private ShadTitleBar titleBar;

        private Thread worker;
        private volatile bool workerRunning;
        private List<Step> steps = new List<Step>();
        private volatile bool running;
        private int stepIndex;
        private int tradeNum = 1;
        private int counter = 1;
        private int cyclesDone;
        private int sentTotal;
        private readonly Random rng = new Random(12345);
        private readonly bool isAdmin;
        private bool darkTheme;
        private string pendingStatus = "";

        public MainForm()
        {
            isAdmin = new System.Security.Principal.WindowsPrincipal(
                System.Security.Principal.WindowsIdentity.GetCurrent())
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);

            Settings cfg = Settings.Load();
            cfg.NormalisePool();
            presets = cfg.Presets;
            macros = cfg.Macros;
            activePreset = cfg.ActivePreset;
            currentProfile = cfg.LastProfile ?? "";
            darkTheme = cfg.DarkTheme;
            Theme.P = darkTheme ? Palette.Dark() : Palette.Light();

            Text = "PoE Chat Macro";   // taskbar / alt-tab; the bar itself is drawn
            FormBorderStyle = FormBorderStyle.None;
            // What the window is ASKED for, remembered: CreateParams adds
            // WS_THICKFRAME to this borderless form, and that frame does not
            // exist until the handle does, so the ClientSize set here is
            // quietly short by the frame in BOTH directions. OnHandleCreated
            // asks again once the frame is real.
            wantedClient = new Size(
                Math.Max(cfg.WindowWidth > 600 ? cfg.WindowWidth : 690,
                         Ui.MinClientWidth()),
                // Never shorter than the Basic tab needs: a window saved before the
                // decision pane existed would open with the pane clipped off.
                Math.Max(cfg.WindowHeight, BasicHeight));
            ClientSize = wantedClient;
            // MinimumSize is an OUTER size, and it was a literal 620 - fourteen
            // pixels of frame below it, so the window could be dragged down to a
            // 606 px client and the chrome buttons went under the tab strip.
            // The real floor is the chrome row, measured; the frame is added to
            // it in OnHandleCreated, where the frame is finally known.
            MinimumSize = new Size(Ui.MinClientWidth(), BasicHeight);
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = cfg.AlwaysOnTop;
            KeyPreview = true;
            DoubleBuffered = true;

            feed = new ChatFeed(ChatFeed.DefaultCapacity, PostFeed);

            BuildUi(cfg);

            clockTimer = new System.Windows.Forms.Timer();
            clockTimer.Interval = 500;   // half a second, so a whole second never looks skipped
            clockTimer.Tick += delegate { RefreshDecisionPane(); TgPushRound(false); };

            FormClosing += delegate { J(Journal.App, "exit version=" + Updater.Version); StopWatcher(null); StopMacro(); lock (pollGate) { pollerRun = false; } };
        }

        // Shown, not constructed: the suite builds forms it never shows, and
        // they must not write "start" lines into a journal.
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            J(Journal.App, "start version=" + Updater.Version);
            LoadEyes();
            // Yesterday's numbers are owed whether or not he spams again today.
            // The watcher tick is the usual path, but it only runs while the
            // auto-invite does, so a day he opens the program and closes it
            // would never settle its debt. Safe here: the send is a worker
            // thread and the stored day comes back through BeginInvoke.
            PollDaySummary(DateTime.Now);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyWindowChrome(this, darkTheme);
            RebindHotkeys();
            // The frame is real now, so the sizes can be. Both are re-asserted
            // against what was asked for, not against a floor: the old test was
            // "shorter than Basic needs", which a restored window was not, so
            // it never fired and the window stayed short of its own request.
            if (ClientSize != wantedClient) ClientSize = wantedClient;
            // And the minimum is a client floor plus the frame that was just
            // measured off this very window - no literal 14 anywhere.
            Size frame = new Size(Size.Width - ClientSize.Width,
                                  Size.Height - ClientSize.Height);
            MinimumSize = new Size(Ui.MinClientWidth() + frame.Width,
                                   BasicHeight + frame.Height);
            LayoutPages();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            StopWatcher(null);
            UnregisterHotKey(Handle, HK_START);
            UnregisterHotKey(Handle, HK_STOP);
            base.OnHandleDestroyed(e);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.P.Background);
        }

        // --------------------------------------------------------- building

        private void BuildUi(Settings cfg)
        {
            // Read back before any control is built: ToggleTheme rebuilds the
            // form from CaptureSettings, so this is the other half of the
            // round-trip that keeps the invite settings alive.
            AdoptInviteSettings(cfg);

            SuspendLayout();
            Controls.Clear();
            // Every registration below belongs to the controls that are about
            // to be thrown away; a theme switch rebuilds the lot.
            elastics.Clear();

            titleBar = new ShadTitleBar(this)
            {
                Text = "PoE Chat Macro",
                Subtitle = isAdmin ? "admin" : "no admin - keys may not reach PoE",
                Dock = DockStyle.Top
            };
            Controls.Add(titleBar);

            var tabs = new ShadTabs("Basic", "Advanced", "Macros", "Invites")
            {
                Location = new Point(16, 56),
                Size = new Size(440, 36)
            };
            Controls.Add(tabs);

            btnLock = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Lock",
                Location = new Point(ClientSize.Width - 110 - 88, 58),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Size = new Size(80, 32)
            };
            btnLock.Click += delegate
            {
                uiLocked = !uiLocked;
                ApplyLock();
                UpdateStatus(uiLocked
                    ? "Locked - only Start and Stop respond."
                    : "Unlocked.");
            };
            Controls.Add(btnLock);

            var btnTheme = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = darkTheme ? "Light" : "Dark",
                Location = new Point(ClientSize.Width - 110, 58),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Size = new Size(94, 32)
            };
            btnTheme.Click += delegate { ToggleTheme(); };
            Controls.Add(btnTheme);

            // The chrome is the row that sets the window's minimum width: the
            // tab strip cannot shrink and these two are packed to the right
            // edge, so in a narrower window they slid under the tabs and the
            // owner read "k" where it said "Lock".
            Fits(btnTheme, Fit.PackRight);
            Fits(btnLock, Fit.LeftOf, btnTheme, Ui.Gap8, 0);

            pageBasic = new Panel
            {
                Location = new Point(0, 104),
                Size = new Size(ClientSize.Width, Ui.ContentBudget(ClientSize.Height)),
                BackColor = Color.Transparent
            };
            pageAdvanced = new Panel
            {
                Location = new Point(0, 104),
                Size = new Size(ClientSize.Width, Ui.ContentBudget(ClientSize.Height)),
                BackColor = Color.Transparent,
                Visible = false
            };
            pageMacros = new Panel
            {
                Location = new Point(0, 104),
                Size = new Size(ClientSize.Width, Ui.ContentBudget(ClientSize.Height)),
                BackColor = Color.Transparent,
                Visible = false
            };
            pageInvites = new Panel
            {
                Location = new Point(0, 104),
                Size = new Size(ClientSize.Width, Ui.ContentBudget(ClientSize.Height)),
                BackColor = Color.Transparent,
                Visible = false
            };
            Controls.Add(pageBasic);
            Controls.Add(pageAdvanced);
            Controls.Add(pageMacros);
            Controls.Add(pageInvites);

            // The two pages that are longer than a screen scroll with the
            // themed bar. The native one painted a white column down the right
            // edge of a black window, and a horizontal one along the bottom.
            advScroll = Ui.Scroll(pageAdvanced);
            invScroll = Ui.Scroll(pageInvites);

            tabs.SelectedChanged += delegate
            {
                int idx = tabs.SelectedIndex;
                pageBasic.Visible = idx == 0;
                pageAdvanced.Visible = idx == 1;
                pageMacros.Visible = idx == 2;
                pageInvites.Visible = idx == 3;
                // Each tab is a different length; one fixed height left dead space.
                // Relaying explicitly: OnResize alone clipped the Advanced page,
                // because the panel was not resized yet when it became visible.
                // Only the pages that MUST fit grow the window; Advanced and
                // Invites scroll instead of dragging the window off the screen.
                int want = idx == 0 ? BasicHeight : (idx == 2 ? MacrosHeight : 0);
                // want is a CLIENT height. Height is the OUTER height, and
                // this borderless form adds WS_THICKFRAME, so outer is
                // client + 14. Comparing the two shrank every page by 14 px
                // and made Ui.ContentBudget a number the window never had.
                if (want > 0 && ClientSize.Height < want)
                    ClientSize = new Size(ClientSize.Width, want);
                LayoutPages();
                // The page scrolls now, and showing it put the focus on a
                // control half-way down: the tab opened in its own middle.
                // The scroll has to be reset AFTER that focus settles, so it
                // goes behind the current message rather than inline.
                // Without a window handle there is nothing to post to and
                // nothing has stolen the focus yet either, so do it inline.
                if (idx == 1 || idx == 3)
                {
                    ShadScroll bar = idx == 1 ? advScroll : invScroll;
                    MethodInvoker toTop = delegate
                    {
                        if (bar != null && !bar.IsDisposed) bar.ScrollToTop();
                    };
                    if (IsHandleCreated) BeginInvoke(toTop); else toTop();
                }
            };

            BuildBasic(cfg);
            BuildAdvanced(cfg);
            BuildMacros(cfg);
            BuildInvites(cfg);

            ResumeLayout();
            RefreshChips();
            RefreshMacroChips();
            LayoutPages();
            UpdateStatus(pendingStatus);
        }

        // The y the slot chips sit at. Not a magic number: it is the page
        // gutter plus the first section head, and RefreshChips needs it
        // without re-walking the whole page.
        private const int BasicChipsY = Ui.PageX + Ui.SectionHeadStep;

        // Full-bleed controls on Basic - section captions, hairlines,
        // descriptions, panes. The window is resizable, so their width is set
        // in LayoutBasic rather than frozen at build time (rule 13).
        private readonly List<Control> basicWide = new List<Control>();

        // The caption of the section just built, so a trailing help badge can
        // be placed after it by Ui.HelpAfter instead of a hand-picked x.
        private Label lastSectionCaption;

        private int BasicSection(Panel pg, string caption, int y, int contentW)
        {
            int before = pg.Controls.Count;
            int next = Ui.SectionHead(pg, caption, Ui.PageX, y, contentW);
            lastSectionCaption = (Label)pg.Controls[before];
            for (int i = before; i < pg.Controls.Count; i++) basicWide.Add(pg.Controls[i]);
            return next;
        }

        private void BuildBasic(Settings cfg)
        {
            var pg = pageBasic;
            basicWide.Clear();
            int contentW = Ui.ContentW(ClientSize.Width, false);
            int y = Ui.PageX;

            // ---- the pool -------------------------------------------------
            y = BasicSection(pg, "MESSAGE POOL", y, contentW);

            // Five fixed slots. Each chip is as wide as its own caption and the
            // next one starts a Gap4 later; RefreshChips owns the captions and
            // the packing, because both change as he types a name.
            chips = new ShadButton[Settings.PoolSize];
            for (int i = 0; i < Settings.PoolSize; i++)
            {
                int slot = i;
                var chip = new ShadButton
                {
                    Location = new Point(Ui.PageX, BasicChipsY),
                    Size = new Size(Ui.ButtonMinW, Ui.ChipH),
                    Radius = Theme.RadiusMd
                };
                chip.Click += delegate { SelectPreset(slot); };
                chips[i] = chip;
                pg.Controls.Add(chip);
            }
            y += Ui.ControlStep;

            // ---- the slot's name, and what can be done to the slot ----------
            var lblNameCap = Ui.RowLabel("Slot name", Ui.PageX, y, contentW);
            pg.Controls.Add(lblNameCap);
            basicWide.Add(lblNameCap);
            int rowY = y + Ui.LineH + Ui.Gap8;

            // Sized from their own text and packed from the right edge first;
            // the input then takes whatever is left. Never the other way round.
            btnClear = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Clear slot",
                Size = new Size(Ui.ButtonW("Clear slot"), Theme.ControlHeight)
            };
            btnCopy = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Copy",
                Size = new Size(Ui.ButtonW("Copy"), Theme.ControlHeight)
            };
            btnDup = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Duplicate",
                Size = new Size(Ui.ButtonW("Duplicate"), Theme.ControlHeight)
            };

            inpName = new ShadInput(false);
            inpName.Inner.Text = presets[activePreset].Name;
            inpName.SetPlaceholder("Slot name (optional)");
            inpName.Inner.TextChanged += delegate
            {
                presets[activePreset].Name = inpName.Inner.Text;
                RefreshChips();
                RefreshMacroChips();
            };
            pg.Controls.Add(inpName);

            btnDup.Click += delegate { DuplicatePreset(); };
            pg.Controls.Add(btnDup);

            btnCopy.Click += delegate
            {
                try
                {
                    if (inpMessage.Text.Length > 0)
                    {
                        Clipboard.SetText(inpMessage.Text);
                        UpdateStatus("Слот " + (activePreset + 1) + " скопирован в буфер.");
                    }
                }
                catch (Exception)
                {
                    UpdateStatus("Буфер занят другой программой, попробуй ещё раз.");
                }
            };
            pg.Controls.Add(btnCopy);

            btnClear.Click += delegate
            {
                presets[activePreset].Text = "";
                presets[activePreset].Name = "";
                inpMessage.Text = "";
                inpName.Inner.Text = "";
                RefreshChips();
                RefreshMacroChips();
                UpdateStatus("Слот " + (activePreset + 1) + " очищен.");
            };
            pg.Controls.Add(btnClear);

            PackNameRow(contentW, rowY);
            y += Ui.RowStep;

            // ---- the message itself ----------------------------------------
            inpMessage = new ShadInput(true);
            inpMessage.SetBounds(Ui.PageX, y, contentW, Ui.PaneSm);
            inpMessage.Text = presets[activePreset].Text;
            inpMessage.Inner.TextChanged += delegate { presets[activePreset].Text = inpMessage.Text; };
            pg.Controls.Add(inpMessage);
            basicWide.Add(inpMessage);
            Ui.Empty(inpMessage,
                "Напиши сюда сообщение для трейд-чата. {t} — номер канала, {n} — счётчик.");
            y += Ui.PaneSm + Ui.Gap16;

            y += Ui.SectionBreak;

            // ---- how and where it goes out ----------------------------------
            y = BasicSection(pg, "SENDING", y, contentW);

            chkRotate = new ShadCheck { Text = "Rotate the pool", Checked = cfg.RotatePool };
            int beforeRotate = pg.Controls.Count;
            Ui.SettingRow(pg, chkRotate,
                "На каждом канале берёт следующий заполненный слот.", contentW, ref y);
            for (int i = beforeRotate + 1; i < pg.Controls.Count; i++) basicWide.Add(pg.Controls[i]);

            int colW = Ui.ColW(contentW);
            int colRightX = Ui.ColRightX(contentW);
            int colRightW = Ui.ColRightW(contentW);

            lblMaxCap = Ui.RowLabel("Max trade channel", Ui.PageX, y, colW);
            pg.Controls.Add(lblMaxCap);
            lblStartCap = Ui.RowLabel("Start at channel", colRightX, y, colRightW);
            pg.Controls.Add(lblStartCap);

            numMaxTrade = new ShadNumeric { Minimum = 1, Maximum = 999 };
            numMaxTrade.SetBounds(Ui.PageX, y + Ui.LineH + Ui.Gap8, colW, Theme.ControlHeight);
            numMaxTrade.Value = cfg.MaxTrade;
            pg.Controls.Add(numMaxTrade);

            numTradeStart = new ShadNumeric { Minimum = 1, Maximum = 999 };
            numTradeStart.SetBounds(colRightX, y + Ui.LineH + Ui.Gap8, colRightW, Theme.ControlHeight);
            numTradeStart.Value = cfg.TradeStart;
            pg.Controls.Add(numTradeStart);
            y += Ui.RowStep;

            chkManual = new ShadCheck { Text = "Manual mode", Checked = cfg.ManualMode };
            chkManual.CheckedChanged += delegate { UpdateStatus(""); };
            int beforeManual = pg.Controls.Count;
            Ui.SettingRow(pg, chkManual,
                "F8 отправляет один круг и переходит к следующему каналу.", contentW, ref y);
            for (int i = beforeManual + 1; i < pg.Controls.Count; i++) basicWide.Add(pg.Controls[i]);

            // ---- the controls, ending in the one primary action -------------
            btnStart = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Start   F8",
                Size = new Size(Ui.ButtonW("Start   F8"), Theme.ControlHeight)
            };
            btnStart.Click += delegate { if (chkManual.Checked) ManualCycle(); else StartMacro(); };

            btnStop = new ShadButton
            {
                Variant = ShadVariant.Destructive,
                Text = "Stop   F9",
                Size = new Size(Ui.ButtonW("Stop   F9"), Theme.ControlHeight),
                Enabled = false
            };
            btnStop.Click += delegate { StopAll(); };

            btnReset = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Reset counters",
                Size = new Size(Ui.ButtonW("Reset counters"), Theme.ControlHeight)
            };
            btnReset.Click += delegate
            {
                tradeNum = numTradeStart.Value;
                counter = numCounter.Value;
                cyclesDone = 0;
                sentTotal = 0;
                lock (engineLock) { if (engine != null) engine.ClearQueue(); }
                RefreshInvitePanes();
                UpdateStatus("Счётчики сброшены, очередь ожидающих очищена.");
            };

            // Basic is the page that writes the settings file, so by §2 its one
            // accent control is Сохранить - not Старт, which used to take it and
            // left two accents fighting with the selected pool chip.
            btnSave = new ShadButton
            {
                Variant = ShadVariant.Primary,
                Text = "Save",
                Size = new Size(Ui.ButtonW("Save"), Theme.ControlHeightLg)
            };
            btnSave.Click += delegate { SaveSettings(); };

            Ui.ButtonRow(pg, contentW, ref y, btnStart, btnStop, btnReset, btnSave);

            // ---- the status card: two mono lines, and that is the limit -----
            statusCard = new ShadCard();
            statusCard.SetBounds(Ui.PageX, y, contentW, Ui.StatusCardH);
            lblState = MonoLine(Theme.P.Foreground);
            lblParty = MonoLine(Theme.P.MutedForeground);
            lblFill = MonoLine(Theme.P.MutedForeground);
            lblDetail = MonoLine(Theme.P.MutedForeground);
            lblHealth = MonoLine(Theme.P.MutedForeground);
            lblParty.TextAlign = ContentAlignment.TopRight;
            lblFill.TextAlign = ContentAlignment.TopRight;
            lblHealth.TextAlign = ContentAlignment.TopRight;
            statusCard.Controls.Add(lblState);
            statusCard.Controls.Add(lblParty);
            statusCard.Controls.Add(lblFill);
            statusCard.Controls.Add(lblDetail);
            statusCard.Controls.Add(lblHealth);
            pg.Controls.Add(statusCard);
            basicWide.Add(statusCard);
            PackStatusCard(contentW);
            y += Ui.StatusCardH + Ui.Gap16;

            y += Ui.SectionBreak;

            // ---- the decision log. This is the tab he watches while he spams,
            // so this is where the classifier has to account for itself. The
            // gateway's health is the status card's second line now, visible
            // from whichever section he is looking at.
            int headY = y;
            y = BasicSection(pg, "DECISIONS", y, contentW);

            chkFollow = new ShadCheck { Text = "Auto-scroll", Checked = followDecisions };
            Ui.FitCheck(chkFollow);
            chkFollow.Height = Ui.CheckH;
            chkFollow.Location = new Point(Ui.PageX + contentW - chkFollow.Width,
                                           headY + (Ui.LineH - Ui.CheckH) / 2);
            chkFollow.CheckedChanged += delegate
            {
                followDecisions = chkFollow.Checked;
                // Ticking it again should take him to the newest line at once,
                // not at whatever moment the next whisper happens to arrive.
                if (followDecisions) ScrollDecisionsToEnd();
            };
            pg.Controls.Add(chkFollow);
            // The section caption spans the whole content width, and in a
            // WinForms z-order the control added first sits on top: without
            // this the switch was painted over by the caption's own rectangle.
            chkFollow.BringToFront();

            helpDecisions = Ui.HelpAfter(pg, lastSectionCaption, 0, 470,
                "Лента решений: одна строка — одно сообщение в личку и то, что "
                + "программа по нему сделала. Новые внизу, в памяти последние 200.\r\n\r\n"
                + "Колонки слева направо:\r\n"
                + "— время;\r\n"
                + "— пауза с прошлого решения (+28s), чтобы видеть, когда затишье;\r\n"
                + "— сколько думал классификатор (1.3s), «--» значит мерить нечего;\r\n"
                + "— кто решал: gw — твой шлюз (модель), wl — встроенный список слов;\r\n"
                + "— метка и тема: BUY, QUESTION:LEVEL, HAGGLE, THANKS, JUNK;\r\n"
                + "— ник;\r\n"
                + "— само сообщение, обрезанное до 24 знаков;\r\n"
                + "— что сделано: invite N/M, answer ru, answer en, queued, "
                + "needs answer, ignore, stop — пати полная.\r\n\r\n"
                + "[+2 ctx] в конце строки значит, что решение принято не по "
                + "одному сообщению, а вместе с двумя предыдущими от этого же "
                + "человека. Так «есть» / «ещё» / «место?» тремя сообщениями "
                + "читается как одна заявка. Память — последние несколько минут "
                + "и только в пределах одного забега.\r\n\r\n"
                + "То же самое пишется в logs\\decisions-ГГГГ-ММ-ДД.txt рядом с "
                + "exe — вечер можно разобрать потом. Там чужая переписка, в git "
                + "это не едет.");
            helpDecisions.BringToFront();

            // The fill pane: last control on the page, and the only one whose
            // height is not a token. It is what makes Basic end on the budget.
            inpDecisions = MonoPane(Ui.PageX, y, contentW,
                Ui.FillPaneHeight(y, Ui.ContentBudget(ClientSize.Height)));
            pg.Controls.Add(inpDecisions);
            basicWide.Add(inpDecisions);
            Ui.Empty(inpDecisions,
                "Здесь появятся решения по входящим сообщениям."
                + "\r\nНажми «Start», и каждая личка добавит строку: кто написал, "
                + "что программа поняла и что сделала.");

            RefreshDecisionPane();
        }

        private static Label MonoLine(Color colour)
        {
            return new Label
            {
                Font = Theme.FontMono,
                ForeColor = colour,
                BackColor = Color.Transparent,
                Size = new Size(Ui.ButtonMinW, Ui.LineH)
            };
        }

        // The three buttons are packed from the right edge and the name box
        // takes what is left (§2 "an input with trailing buttons").
        private void PackNameRow(int contentW, int rowY)
        {
            if (btnClear == null) return;
            btnClear.Location = new Point(Ui.PageX + contentW - btnClear.Width, rowY);
            btnCopy.Location = new Point(btnClear.Left - Ui.Gap12 - btnCopy.Width, rowY);
            btnDup.Location = new Point(btnCopy.Left - Ui.Gap12 - btnDup.Width, rowY);
            inpName.SetBounds(Ui.PageX, rowY,
                Math.Max(Ui.ButtonMinW, btnDup.Left - Ui.Gap16 - Ui.PageX),
                Theme.ControlHeight);
        }

        // Two mono lines, five fields. Line 1 is the state and the party; line
        // 2 is the last thing that happened and the gateway's health. The
        // right-hand fields are measured, so none of them can run over another.
        private void PackStatusCard(int contentW)
        {
            if (statusCard == null || lblState == null) return;
            int inner = contentW - 2 * Ui.CardPad;
            int line1 = Ui.CardPad;
            int line2 = Ui.CardPad + Ui.LineH + Ui.Gap4;
            int right = Ui.CardPad + inner;

            int fillW = MonoWidth(lblFill);
            lblFill.SetBounds(right - fillW, line1, fillW, Ui.LineH);
            int partyW = MonoWidth(lblParty);
            int partyRight = fillW > 0 ? lblFill.Left - Ui.Gap12 : right;
            lblParty.SetBounds(partyRight - partyW, line1, partyW, Ui.LineH);
            int stateRight = partyW > 0 ? lblParty.Left - Ui.Gap12 : partyRight;
            lblState.SetBounds(Ui.CardPad, line1,
                Math.Max(Ui.ButtonMinW, stateRight - Ui.CardPad), Ui.LineH);

            int healthW = MonoWidth(lblHealth);
            lblHealth.SetBounds(right - healthW, line2, healthW, Ui.LineH);
            int detailRight = healthW > 0 ? lblHealth.Left - Ui.Gap12 : right;
            lblDetail.SetBounds(Ui.CardPad, line2,
                Math.Max(Ui.ButtonMinW, detailRight - Ui.CardPad), Ui.LineH);
        }

        private static int MonoWidth(Label l)
        {
            if (l == null || l.Text.Length == 0) return 0;
            return TextRenderer.MeasureText(l.Text, Theme.FontMono).Width + Ui.Gap4;
        }


        private void BuildAdvanced(Settings cfg)
        {
            var pg = pageAdvanced;
            int w = ClientSize.Width - 32 - AdvScrollbar;

            // ---- profiles ----
            pg.Controls.Add(Ui.Small("Profile", AdvPadX, 12, 90, 18));

            selProfile = new ShadSelect
            {
                Location = new Point(16, 32),
                Size = new Size(220, Theme.ControlHeight),
                Placeholder = "(unsaved)"
            };
            selProfile.SetItems(ProfileStore.List());
            selProfile.SelectedItem = currentProfile;
            selProfile.SelectedChanged += delegate { LoadProfile(selProfile.SelectedItem); };
            pg.Controls.Add(selProfile);

            inpProfileName = new ShadInput(false) { Location = new Point(248, 32), Size = new Size(160, Theme.ControlHeight) };
            inpProfileName.Text = currentProfile;
            inpProfileName.SetPlaceholder("new profile name");
            pg.Controls.Add(inpProfileName);

            var btnProfSave = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Save as",
                Location = new Point(416, 32),
                Size = new Size(126, Theme.ControlHeight)
            };
            btnProfSave.Click += delegate { SaveProfile(); };
            pg.Controls.Add(btnProfSave);

            var btnProfDel = new ShadButton
            {
                Variant = ShadVariant.Ghost,
                Text = "Delete",
                Location = new Point(550, 32),
                Size = new Size(80, Theme.ControlHeight)
            };
            btnProfDel.Click += delegate { DeleteProfile(); };
            pg.Controls.Add(btnProfDel);

            // Delete sat at a literal 550 and walked off the page as soon as
            // the window was narrower than the constructor assumed; the name
            // field is what gives way instead.
            Fits(btnProfDel, Fit.PackRight);
            Fits(btnProfSave, Fit.LeftOf, btnProfDel, Ui.Gap8, 0);
            Fits(inpProfileName, Fit.FillTo, btnProfSave, Ui.Gap8, 80);

            // ---- channel ----
            pg.Controls.Add(Ui.Small("Channel command", AdvPadX, 84, 200, 18));
            inpCommand = new ShadInput(false) { Location = new Point(AdvPadX, 104), Size = new Size(200, Theme.ControlHeight) };
            inpCommand.Text = presets[activePreset].Command;
            inpCommand.Inner.TextChanged += delegate { presets[activePreset].Command = inpCommand.Text; };
            pg.Controls.Add(inpCommand);

            pg.Controls.Add(Ui.Small("Chat language", 232, 84, 160, 18));
            inpLang = new ShadInput(false) { Location = new Point(232, 104), Size = new Size(190, Theme.ControlHeight) };
            inpLang.Text = presets[activePreset].Language;
            inpLang.SetPlaceholder("en");
            inpLang.Inner.TextChanged += delegate { presets[activePreset].Language = inpLang.Text; };
            pg.Controls.Add(inpLang);

            pg.Controls.Add(Ui.Small("Message tag", 438, 84, 140, 18));
            inpTag = new ShadInput(false) { Location = new Point(438, 104), Size = new Size(80, Theme.ControlHeight) };
            inpTag.Text = cfg.MessageTag;
            pg.Controls.Add(inpTag);

            // ---- ОТПРАВКА ----
            int y = Ui.Section(pg, "SENDING", AdvPadX, 152, w);

            numCycle = AddRow(pg, "Delay between channels (ms)", ref y, 0, 600000, cfg.CycleDelayMs, 500);
            numOpenDelay = AddRow(pg, "Delay after opening chat (ms)", ref y, 0, 5000, cfg.OpenChatDelay, 10);
            numPreSend = AddRow(pg, "Delay before pressing Enter (ms)", ref y, 0, 5000, cfg.PreSendDelay, 10);
            numJitter = AddRow(pg, "Random jitter added to each wait (ms)", ref y, 0, 2000, cfg.JitterMs, 10);
            numCharDelay = AddRow(pg, "Typing mode: per-character delay (ms)", ref y, 0, 200, cfg.CharDelayMs, 1);
            numCounter = AddRow(pg, "Counter {n} start value", ref y, -99999, 99999, cfg.Counter, 1);
            numCounterStep = AddRow(pg, "Counter {n} step per cycle", ref y, -999, 999, cfg.CounterStep, 1);

            // ---- the steps themselves, each line "text|delay in ms" ----
            pg.Controls.Add(Ui.Small("Delay between steps  (text|ms)", AdvPadX, y + 2, 300, 18));
            y += 24;

            inpSteps = new ShadInput(true, true) { Location = new Point(AdvPadX, y), Size = new Size(w, 74) };
            inpSteps.Text = cfg.Steps;
            pg.Controls.Add(inpSteps);
            y += 86;

            // ---- the sum of it all ----
            var btnTiming = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Total delay",
                Location = new Point(AdvPadX, y),
                Size = new Size(140, Theme.ControlHeight)
            };
            btnTiming.Click += delegate { RefreshTiming(); };
            pg.Controls.Add(btnTiming);

            lblTiming = Ui.Small("", AdvPadX + 152, y - 2, w - 168, 40);
            lblTiming.Font = Theme.FontMono;
            pg.Controls.Add(lblTiming);
            y += 44;

            chkClipboard = AddCheck(pg, "Send text via clipboard + Ctrl+V (needed for Cyrillic)", ref y, cfg.UseClipboard);
            chkClear = AddCheck(pg, "Ctrl+A first (clears text the chat box kept)", ref y, cfg.ClearChatBox);
            chkClose = AddCheck(pg, "Escape after sending (leave the chat box closed)", ref y, cfg.CloseChatAfter);

            // ---- ОКНО И КЛАВИШИ ----
            y = Ui.Section(pg, "WINDOW AND KEYS", AdvPadX, y + AdvSectionGap, w);

            chkFocus = new ShadCheck
            {
                Text = "Only send while this window is active",
                Location = new Point(AdvPadX, y + 5),
                Checked = cfg.OnlyWhenFocused
            };
            Ui.FitCheck(chkFocus);
            pg.Controls.Add(chkFocus);

            inpWindow = new ShadInput(false) { Location = new Point(AdvColX, y), Size = new Size(240, Theme.ControlHeight) };
            inpWindow.Inner.TextChanged += delegate { RememberWantedTitle(); };
            inpWindow.Text = cfg.WindowTitle;
            RememberWantedTitle();
            pg.Controls.Add(inpWindow);
            y += 40;

            // ---- hotkeys ----
            pg.Controls.Add(Ui.Small("Start", AdvPadX, y + 8, 44, 18));
            hkStart = new HotkeyBox { Location = new Point(AdvPadX + 46, y), Width = 92, Key = (Keys)cfg.StartKey };
            hkStart.KeyChanged += delegate { RebindHotkeys(); };
            pg.Controls.Add(hkStart);

            pg.Controls.Add(Ui.Small("Stop", AdvPadX + 156, y + 8, 44, 18));
            hkStop = new HotkeyBox { Location = new Point(AdvPadX + 196, y), Width = 92, Key = (Keys)cfg.StopKey };
            hkStop.KeyChanged += delegate { RebindHotkeys(); };
            pg.Controls.Add(hkStop);

            chkTop = new ShadCheck
            {
                Text = "Always on top",
                Location = new Point(AdvColX, y + 5),
                Checked = cfg.AlwaysOnTop
            };
            Ui.FitCheck(chkTop);
            chkTop.CheckedChanged += delegate { TopMost = chkTop.Checked; };
            pg.Controls.Add(chkTop);

            y += 36;

            // ---- ПАТИ ----
            y = Ui.Section(pg, "PARTY", AdvPadX, y + AdvSectionGap, w);

            // ---- what counts as a full party ----
            chkGameFull = new ShadCheck
            {
                Text = "Full party = only the game says so",
                Location = new Point(AdvPadX, y + 4),
                Checked = onlyGameFull
            };
            Ui.FitCheck(chkGameFull);
            chkGameFull.CheckedChanged += delegate
            {
                onlyGameFull = chkGameFull.Checked;
                SyncEngineConfig();
            };
            pg.Controls.Add(chkGameFull);

            Ui.HelpAfter(pg, chkGameFull, Ui.CheckTextStart, 460,
                "Что считать полной пати.\r\n\r\n"
                + "Выключено (как было): программа считает свои инвайты и "
                + "на пятом (сколько стоит в Slots на вкладке Invites) "
                + "останавливает спам и инвайты.\r\n\r\n"
                + "Включено: счёт инвайтов больше ничего не останавливает. "
                + "Программа зовёт дальше, пока игра сама не ответит "
                + "\"your party is already full\" - только это и считается "
                + "полной пати.\r\n\r\n"
                + "Зачем: пять инвайтов - это не пять человек. Кто-то "
                + "отказался, кто-то не нажал, и ты остаёшься с неполной "
                + "пати и макросом, который считает, что всё готово.\r\n\r\n"
                + "Каждого зовёт по одному разу, так что лишних инвайтов "
                + "одному и тому же человеку не будет. Таймер и строка "
                + "PARTY FULL тоже ждут слова игры.");

            y += AdvCheckStep;

            // ---- the party panel, read off the screen ----
            chkScreen = new ShadCheck
            {
                Text = "Count the party off the screen",
                Location = new Point(AdvPadX, y + 4),
                Checked = screenOn
            };
            Ui.FitCheck(chkScreen);
            chkScreen.CheckedChanged += delegate { screenOn = chkScreen.Checked; };
            pg.Controls.Add(chkScreen);

            Ui.HelpAfter(pg, chkScreen, Ui.CheckTextStart, 480,
                "Считает людей в пати прямо по панели участников в левом "
                + "верхнем углу экрана. Это надёжнее лога: в панели виден "
                + "и тот, кого ты позвал руками, и сразу видно, когда "
                + "кто-то вышел.\r\n\r\n"
                + "Работает только в оконном и безрамочном режиме. В "
                + "эксклюзивном полноэкранном снимок экрана приходит "
                + "чёрным - программа это поймёт и скажет, а не будет "
                + "считать, что пати пустая.\r\n\r\n"
                + "Калибровка: собери пати хотя бы из двух человек и нажми "
                + "\"Calibrate\". Программа сама найдёт, где стоят "
                + "строки и какой между ними шаг - под твой монитор и твой "
                + "масштаб интерфейса. Повтори её, если поменяешь "
                + "разрешение или масштаб.\r\n\r\n"
                + "Тебя самого в панели нет, поэтому полная пати из шести - "
                + "это пять строк. Больше пяти в Slots экран показать не "
                + "сможет.");

            y += 28;

            // The button and the status line belong to the switch above, so
            // they are indented under it instead of sharing its row.
            var btnCal = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Calibrate",
                Location = new Point(AdvPadX + 26, y),
                Size = new Size(120, Theme.ControlHeight)
            };
            btnCal.Click += delegate { AfterSwitchToGame("калибровка", CalibratePanel); };
            pg.Controls.Add(btnCal);

            y += 38;

            lblScreen = Ui.Text(ScreenStatus(), AdvPadX, y, w, true);
            // Calibrating now answers with what the detector measured on the
            // frame, which is a long line on purpose - he pastes it into chat
            // when it refuses. Three lines of room so it wraps instead of
            // being cut off in the middle of the numbers that matter.
            lblScreen.Size = new Size(w, ScreenNoteLines * 18);
            pg.Controls.Add(lblScreen);

            y += ScreenNoteLines * 18 + 8;

            chkResume = new ShadCheck
            {
                Text = "Refill when somebody leaves",
                Location = new Point(AdvPadX, y + 4),
                Checked = resumeOnLeave
            };
            Ui.FitCheck(chkResume);
            chkResume.CheckedChanged += delegate
            {
                resumeOnLeave = chkResume.Checked;
                SyncEngineConfig();
            };
            pg.Controls.Add(chkResume);

            Ui.HelpAfter(pg, chkResume, Ui.CheckTextStart, 460,
                "Если кто-то вышел посреди круга - снова включить спам и "
                + "звать следующего.\r\n\r\n"
                + "По умолчанию - нет: набрали пятерых, остановились. С "
                + "галочкой макрос продолжает круг с того места, где он "
                + "стоял: таймер, счётчики и сообщение в Telegram остаются "
                + "от того же круга, нового не начинается.\r\n\r\n"
                + "Работает по панели участников, так что галочка выше - "
                + "\"Count the party off the screen\" - должна быть включена: "
                + "уход из пати в логе чата не виден.");

            y += AdvCheckStep;

            // ---- inviting back the people who invite us ----
            //
            // The one switch in this program that makes it move the mouse, so
            // it sits under ПАТИ with the rest of the party rules and it is
            // off until he turns it on.
            chkInviteBack = new ShadCheck
            {
                Text = "Invite back whoever invites me",
                Location = new Point(AdvPadX, y + 4),
                Checked = inviteBackOn
            };
            Ui.FitCheck(chkInviteBack);
            chkInviteBack.CheckedChanged += delegate { inviteBackOn = chkInviteBack.Checked; };
            pg.Controls.Add(chkInviteBack);

            Ui.HelpAfter(pg, chkInviteBack, Ui.CheckTextStart, 470,
                "Кто-то зовёт тебя в пати - программа зовёт его в ответ, к "
                + "себе. Принимать его приглашение нельзя: ты окажешься в ЕГО "
                + "пати и перестанешь быть лидером.\r\n\r\n"
                + "КАК ЭТО РАБОТАЕТ ТЕПЕРЬ: программа читает плашку "
                + "приглашения справа (SENT A PARTY INVITE), берёт с неё ник "
                + "персонажа и печатает в чат /invite ник - той же очередью, "
                + "что и ответы покупателям, не останавливая спам. Мышь не "
                + "трогает, соц. панель не открывает, калибровка не нужна. "
                + "Одного и того же игрока зовёт не чаще раза в две минуты.\r\n\r\n"
                + "Всё, что ниже про клики, - запасной путь, он включается "
                + "только если чтение экрана выключено (нет model.bin).\r\n\r\n"
                + "Делает это руками, как ты: жмёт клавишу соц. панели, "
                + "правый клик по строке в \"Invitation Received\", "
                + "\"INVITE TO PARTY\". Ничьё имя при этом не читается - "
                + "программа узнаёт только четыре постоянные надписи самой "
                + "игры.\r\n\r\n"
                + "Это единственное место, где программа двигает мышь. "
                + "Работает только пока идёт круг и игра - активное окно; "
                + "курсор возвращается на место после каждой попытки, даже "
                + "неудачной. Если ты переключился из игры - курсор твой, его "
                + "не трогают.\r\n\r\n"
                + "Ни один клик не идёт в заданную точку: программа кликает "
                + "только туда, где прямо сейчас нашла нужную надпись. Не "
                + "нашла - закрывает панель и пишет в ленту решений, что "
                + "именно не нашлось.\r\n\r\n"
                + "На 1920x1080 работает сразу. На другом разрешении нажми "
                + "\"Calibrate invites\" один раз без приглашения на "
                + "экране и второй раз - когда приглашение висит.");

            y += AdvCheckStep;

            pg.Controls.Add(Ui.Text("Social panel key", AdvPadX, y + 6,
                AdvColX - AdvPadX - 8, true));
            inpSocialKey = new ShadInput(false)
            {
                Location = new Point(AdvColX, y),
                Size = new Size(60, Theme.ControlHeight),
                Text = socialKey
            };
            inpSocialKey.Inner.TextChanged += delegate { socialKey = inpSocialKey.Text; };
            pg.Controls.Add(inpSocialKey);

            y += 36;

            var btnCalInv = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Calibrate invites",
                Location = new Point(AdvPadX + 26, y),
                Size = new Size(200, Theme.ControlHeight)
            };
            btnCalInv.Click += delegate { AfterSwitchToGame("калибровка приглашений", CalibrateInvites); };
            pg.Controls.Add(btnCalInv);

            y += 38;

            // ---- handing the party over to the runner ----
            //
            // The second place in the program that moves the mouse, and the
            // one with something to lose, so it is off until he turns it on
            // and it does nothing at all without a name to hand the party to.
            chkPromote = new ShadCheck
            {
                Text = "Hand the party over to the runner",
                Location = new Point(AdvPadX, y + 4),
                Checked = promoteOn
            };
            Ui.FitCheck(chkPromote);
            chkPromote.CheckedChanged += delegate { promoteOn = chkPromote.Checked; };
            pg.Controls.Add(chkPromote);

            Ui.HelpAfter(pg, chkPromote, Ui.CheckTextStart, 470,
                "Пати собрана, бегун приглашён пятым - программа делает его "
                + "главой пати, а дальше ты пишешь в чат, кому платить, и "
                + "ливаешь сам.\r\n\r\n"
                + "Впиши ниже АККАУНТ бегуна - то, что стоит в скобках во "
                + "второй строке меню участника: (Имя#1234). Можно целиком, "
                + "можно только часть до решётки. Ник персонажа не подойдёт: "
                + "его строку в меню программа прочитать не может, плашка "
                + "подогнана под него вплотную. Не совпало - в журнале будет "
                + "написано, какой аккаунт она там увидела.\r\n\r\n"
                + "Как она это делает: правый клик по строке участника, потом "
                + "ЧИТАЕТ надпись на плашке и аккаунт в шапке меню. Жмёт "
                + "только если на кнопке написано ровно PROMOTE TO LEADER, "
                + "дважды подряд, и в шапке стоит твой бегун. Любое другое "
                + "чтение - меню закрывается, в журнал пишется, что именно "
                + "прочиталось.\r\n\r\n"
                + "Почему так строго: KICK FROM PARTY - соседняя кнопка, на "
                + "45 пикселей ниже. Клик по позиции когда-нибудь выкинул бы "
                + "покупателя из пати, поэтому по позиции она не кликает "
                + "никогда.\r\n\r\n"
                + "После клика она ждёт до 5 секунд, пока игра сама напишет "
                + "\"... has become a leader of your party\", и говорит, "
                + "подтвердилось или нет.\r\n\r\n"
                + "Проверено на трёх твоих кадрах: кнопка найдена чтением на "
                + "обоих кадрах меню, чужая надпись не принята ни разу, "
                + "оповещение о смене главы прочитано. В живой игре ещё ни "
                + "разу не запускалось - первый раз нажми сам, в хайдауте, и "
                + "смотри на экран.");

            y += AdvCheckStep;

            pg.Controls.Add(Ui.Text("Runner's account (Name#1234)", AdvPadX, y + 6,
                AdvColX - AdvPadX - 8, true));
            inpRunner = new ShadInput(false)
            {
                Location = new Point(AdvColX, y),
                Size = new Size(200, Theme.ControlHeight),
                Text = runnerNick
            };
            inpRunner.Inner.TextChanged += delegate { runnerNick = inpRunner.Text; };
            pg.Controls.Add(inpRunner);

            y += 36;

            var btnPromote = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Hand over the party",
                Location = new Point(AdvPadX + 26, y),
                Size = new Size(200, Theme.ControlHeight)
            };
            btnPromote.Click += delegate { AfterSwitchToGame("передача лидерства", HandOver); };
            pg.Controls.Add(btnPromote);

            y += 38;

            // ---- ТЕЛЕГРАМ ----
            y = Ui.Section(pg, "TELEGRAM", AdvPadX, y + AdvSectionGap, w);

            chkTg = new ShadCheck
            {
                Text = "Telegram when the party is full",
                Location = new Point(AdvPadX, y + 4),
                Checked = tgOn
            };
            Ui.FitCheck(chkTg);
            chkTg.CheckedChanged += delegate { tgOn = chkTg.Checked; };
            pg.Controls.Add(chkTg);

            Ui.HelpAfter(pg, chkTg, Ui.CheckTextStart, 480,
                "Пишет тебе в Telegram одну строку, когда пати собралась: "
                + "\"Пати собрана за 1:12\". Ников в нём нет. Вопросы "
                + "покупателей - отдельная галочка ниже.\r\n\r\n"
                + "Как настроить, один раз:\r\n"
                + "1) в Telegram найди @BotFather, /newbot, он выдаст токен "
                + "вида 8123456789:AAH...;\r\n"
                + "2) вставь токен сюда;\r\n"
                + "3) напиши своему боту любое сообщение (иначе он не имеет "
                + "права тебе писать);\r\n"
                + "4) нажми \"Find my chat\" - программа сама подхватит "
                + "твой чат и пришлёт проверочное сообщение.\r\n\r\n"
                + "Телефон получит уведомление, даже если Telegram на компе "
                + "закрыт. Токен лежит в poe-chat-macro.json рядом с ключом "
                + "gateway и в обновлениях не передаётся.");

            y += AdvCheckStep;

            pg.Controls.Add(Ui.Text("Bot token", AdvPadX, y + 6, AdvColX - AdvPadX - 8, true));
            inpTgToken = new ShadInput(false)
            {
                Location = new Point(AdvColX, y),
                Size = new Size(240, Theme.ControlHeight)
            };
            inpTgToken.Text = tgToken;
            inpTgToken.SetPlaceholder("8123456789:AAH...");
            inpTgToken.Inner.TextChanged += delegate { tgToken = inpTgToken.Text; };
            pg.Controls.Add(inpTgToken);

            y += AdvRowStep + 4;

            var btnTgChat = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Find my chat",
                Location = new Point(AdvPadX, y),
                Size = new Size(140, Theme.ControlHeight)
            };
            btnTgChat.Click += delegate { FindTgChat(); };
            pg.Controls.Add(btnTgChat);

            // The memo, because the help bubble is only found by somebody who
            // already knows to look under the question mark. It sits beside
            // the button, not under it.
            var btnTgHelp = new ShadButton
            {
                Variant = ShadVariant.Ghost,
                Text = "How to set up",
                Location = new Point(AdvPadX + 148, y),
                Size = new Size(130, Theme.ControlHeight)
            };
            btnTgHelp.Click += delegate
            {
                MessageBox.Show(this, Tg.Howto, "Telegram: как настроить",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            pg.Controls.Add(btnTgHelp);

            y += 38;

            // The journal's two controls. This page is still label-left, so
            // these two rows use the token scale (FRONTEND.md section 2:
            // a setting with a description, a button row) and nothing legacy:
            // checkbox and button at PageX, description at the caption's x.
            chkTgDaily = new ShadCheck
            {
                Text = "Daily summary in Telegram",
                Checked = tgDaily
            };
            chkTgDaily.CheckedChanged += delegate { tgDaily = chkTgDaily.Checked; };
            int dailyY = y;
            Ui.SettingRow(pg, chkTgDaily,
                "Вчерашние цифры одним сообщением, без звука. Только числа.",
                w, ref y);
            Ui.HelpAfter(pg, chkTgDaily, Ui.CheckTextStart, 480,
                "Раз в сутки бот присылает одно сообщение с цифрами за "
                + "прошлый день: сколько личных сообщений прочитано, кого "
                + "позвали, сколько пати собрано и за какое время, сколько "
                + "ошибок. Приходит без звука - это вчерашние цифры, будить "
                + "ими не нужно.\r\n\r\n"
                + "В сообщении только числа: ни ников, ни текста сообщений. "
                + "Работает, когда включена галочка про Telegram выше и "
                + "запущен авто-инвайт.");

            // Questions on the phone. Same shape as the row above: the token
            // scale, caption English, description and bubble Russian.
            chkTgQuestions = new ShadCheck
            {
                Text = "Questions to Telegram",
                Checked = tgQuestions
            };
            chkTgQuestions.CheckedChanged += delegate
            {
                tgQuestions = chkTgQuestions.Checked;
                if (tgQuestions) EnsureTgPoller(); else StopTgPoller();
            };
            Ui.SettingRow(pg, chkTgQuestions,
                "Вопрос покупателя приходит в чат бота с тремя кнопками.",
                w, ref y);
            Ui.HelpAfter(pg, chkTgQuestions, Ui.CheckTextStart, 480,
                "Когда покупатель написал вопрос, на который у программы нет "
                + "готового ответа, бот присылает его текст в твой чат и три "
                + "кнопки:\r\n"
                + "- Ответить и позвать: напиши ответ в чат бота, программа "
                + "шепнёт его игроку и сразу позовёт в пати;\r\n"
                + "- Позвать: позвать без ответа;\r\n"
                + "- Игнор: ничего не делать.\r\n\r\n"
                + "После нажатия вопрос удаляется (и твой ответ тоже), остаётся "
                + "одна строка \"Ответил и позвал ...\", она исчезает через "
                + "минуту. Если не вышло (пати уже полная, нет окна игры) - "
                + "строка про неудачу придёт с уведомлением и тоже исчезнет "
                + "через минуту. Без нажатия вопрос удаляется через 5 минут."
                + "\r\n\r\n"
                + "Работает только пока макрос запущен и включена галочка про "
                + "Telegram выше. Пока идёт раунд, бот постоянно слушает чат, "
                + "поэтому \"Find my chat\" в это время не работает.");

            btnTgUpload = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Upload log",
                Size = new Size(Ui.ButtonW("Upload log"), Theme.ControlHeight)
            };
            btnTgUpload.Click += delegate { UploadLog(); };
            int uploadY = y;
            Ui.ButtonRow(pg, w, ref y, btnTgUpload);
            var uploadHelp = new HelpBadge
            {
                Location = new Point(btnTgUpload.Right + Ui.Gap8,
                    uploadY + (Theme.ControlHeight - 18) / 2),
                BubbleWidth = 480,
                Help = "Отправляет в чат бота сегодняшний журнал (с шапкой) и, "
                    + "если есть, архив с картинками калибровок за сегодня.\r\n\r\n"
                    + "ВНИМАНИЕ: в журнале ники других игроков и их сообщения. "
                    + "Файл уходит только в твой собственный чат с ботом - "
                    + "дальше его пересылаешь сам, кому решишь. Токен бота и "
                    + "ключ gateway в журнал не попадают."
            };
            pg.Controls.Add(uploadHelp);

            lblTg = Ui.Text(TgStatus(), AdvPadX, y, w, true);
            pg.Controls.Add(lblTg);

            y += 24;

            // ---- ОБНОВЛЕНИЯ ----
            // Not a setting, so it no longer sits in the middle of the ones
            // that are: its own block, at the bottom of the page.
            y = Ui.Section(pg, "UPDATES", AdvPadX, y + AdvSectionGap, w);

            Label lblVersion = Ui.Text("Version " + Updater.Version, AdvPadX, y + 7, 110, true);
            pg.Controls.Add(lblVersion);

            btnUpdate = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Check for updates",
                Location = new Point(AdvPadX + 140, y),
                Size = new Size(160, Theme.ControlHeight)
            };
            btnUpdate.Click += delegate { CheckForUpdate(); };
            pg.Controls.Add(btnUpdate);

            lblUpdate = Ui.Text("", AdvPadX + 312, y + 7, w - 328, true);
            pg.Controls.Add(lblUpdate);

            Ui.HelpAfter(pg, lblVersion, 0, 460,
                "\"Check for updates\" спрашивает у GitHub, есть ли сборка новее "
                + "этой, и если есть - качает её и ставит.\r\n\r\n"
                + "Как это проходит: программа закрывается, поверх папки "
                + "распаковывается новый exe со шрифтами, программа "
                + "запускается снова. Твои настройки, профили и ключ от "
                + "gateway лежат в poe-chat-macro.json - этого файла в "
                + "обновлении нет, его не трогают.\r\n\r\n"
                + "Пока макрос или авто-инвайт работают, кнопка ничего не "
                + "делает: перезапуск в середине спама оборвал бы цикл.");

            y += 48;
            // keep the total honest as soon as anything feeding it changes
            foreach (ShadNumeric n in new[] { numCycle, numOpenDelay, numPreSend, numJitter,
                                              numCharDelay, numMaxTrade, numTradeStart })
                n.ValueChanged += delegate { RefreshTiming(); };
            inpSteps.Inner.TextChanged += delegate { RefreshTiming(); };
            chkClipboard.CheckedChanged += delegate { RefreshTiming(); };
            chkClose.CheckedChanged += delegate { RefreshTiming(); };
            RefreshTiming();
            FitScreenNote();
        }


        // ---- self-update over GitHub releases ----

        private ShadButton btnUpdate;
        private Label lblUpdate;
        private volatile bool updateBusy;

        private void SayUpdate(string text)
        {
            if (lblUpdate == null || lblUpdate.IsDisposed) return;
            // The window can close while the worker is still talking to
            // GitHub; a handle that dies between the check and the call would
            // throw on a thread with nobody to catch it.
            try
            {
                if (lblUpdate.InvokeRequired)
                {
                    lblUpdate.BeginInvoke((MethodInvoker)delegate { SayUpdate(text); });
                    return;
                }
                lblUpdate.Text = text;
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void EndUpdate(string text)
        {
            if (btnUpdate == null || btnUpdate.IsDisposed) return;
            try
            {
                if (btnUpdate.InvokeRequired)
                {
                    btnUpdate.BeginInvoke((MethodInvoker)delegate { EndUpdate(text); });
                    return;
                }
                updateBusy = false;
                btnUpdate.Enabled = true;
                SayUpdate(text);
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void CheckForUpdate()
        {
            if (updateBusy) return;

            // Restarting mid-run would cut the spam cycle off and drop the
            // invites still queued, so the button simply declines while
            // anything is live.
            if (UpdateWouldInterrupt())
            {
                SayUpdate("Сначала останови макрос и авто-инвайт.");
                return;
            }

            updateBusy = true;
            btnUpdate.Enabled = false;
            SayUpdate("Спрашиваю GitHub...");

            Thread t = new Thread(UpdateWorker);
            t.IsBackground = true;
            t.Start();
        }

        // What a restart would cut off: the spam cycle, a line being typed, or
        // the auto-invite reading the log. Not the tail by itself - that now
        // also runs for the overlay alone, which has nothing a restart would
        // lose, and "stop the auto-invite first" is no help to somebody who
        // has not got it on. A method of its own so that the suite can ask
        // without pressing the button, which goes out to GitHub.
        internal bool UpdateWouldInterrupt()
        {
            return running || workerRunning || (watcherRunning && inviteOn);
        }

        private void UpdateWorker()
        {
            string error;
            Release latest = Updater.Fetch(Updater.Repo, Updater.TimeoutMs, out error);
            if (latest == null)
            {
                EndUpdate("Не вышло: " + error);
                return;
            }
            if (!Updater.IsNewer(latest.Tag))
            {
                EndUpdate("Уже последняя версия (" + Updater.Version + ").");
                return;
            }

            string answer = Ask(latest);
            if (answer != "yes")
            {
                EndUpdate("Есть " + latest.Tag + ". Обновление отложено.");
                return;
            }

            SayUpdate("Качаю " + latest.Tag + "...");
            string zip = Updater.Download(latest.Url, Updater.TimeoutMs * 4, out error);
            if (zip == null)
            {
                EndUpdate("Не скачалось: " + error);
                return;
            }

            // Unpacked here, while there is still a window to say so in. The
            // script used to do it after the program had closed, and when it
            // failed on somebody else's machine nobody ever found out.
            SayUpdate("Распаковываю...");
            string unpacked = Updater.Unpack(zip, out error);
            if (unpacked == null)
            {
                EndUpdate("Не распаковалось: " + error);
                return;
            }

            string exe = Application.ExecutablePath;
            string dir = Path.GetDirectoryName(exe);

            // If the folder cannot be written to, the copy would fail after
            // the program has already closed. Find that out now.
            if (!CanWriteTo(dir))
            {
                EndUpdate("Папку " + dir + " нельзя изменить - запусти от администратора "
                    + "или перенеси программу из Program Files.");
                return;
            }

            string script = Updater.WriteScript(unpacked, dir, exe,
                Process.GetCurrentProcess().Id, out error);
            if (script == null)
            {
                EndUpdate("Не записать скрипт обновления: " + error);
                return;
            }
            if (!Updater.Launch(script, out error))
            {
                EndUpdate("Не запустить обновление: " + error);
                return;
            }

            SayUpdate("Обновляюсь, программа сейчас перезапустится...");
            try { BeginInvoke((MethodInvoker)delegate { Close(); }); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // A folder the program cannot write to is the one failure that would
        // otherwise happen after it has closed, with nobody watching.
        private static bool CanWriteTo(string dir)
        {
            try
            {
                string probe = Path.Combine(dir, "update-write-test.tmp");
                File.WriteAllText(probe, "x");
                File.Delete(probe);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // Asked from the worker thread, answered on the UI thread.
        private string Ask(Release latest)
        {
            string answer = "no";
            string notes = latest.Notes;
            if (notes != null && notes.Length > 600) notes = notes.Substring(0, 600) + "...";
            try
            {
            Invoke((MethodInvoker)delegate
            {
                DialogResult r = MessageBox.Show(this,
                    "Есть версия " + latest.Tag + ", у тебя " + Updater.Version + ".\r\n\r\n"
                    + (string.IsNullOrEmpty(notes) ? "" : notes + "\r\n\r\n")
                    + "Обновиться сейчас? Программа закроется и запустится заново. "
                    + "Настройки, профили и ключ останутся на месте.",
                    "Обновление", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r == DialogResult.Yes) answer = "yes";
            });
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
            return answer;
        }

        // ---- custom macros: own hotkey, own list of chat lines with own delays ----

        private void BuildMacros(Settings cfg)
        {
            var pg = pageMacros;
            int w = ClientSize.Width - 32;

            pg.Controls.Add(Ui.Small("Macro", 16, 12, 70, 18));

            macroChips = new ShadButton[Settings.MacroCount];
            for (int i = 0; i < Settings.MacroCount; i++)
            {
                int slot = i;
                var chip = new ShadButton
                {
                    Text = (i + 1).ToString(CultureInfo.InvariantCulture),
                    Location = new Point(16 + i * 66, 32),
                    Size = new Size(60, Theme.ControlHeight),
                    Radius = Theme.RadiusMd
                };
                chip.Click += delegate { SelectMacro(slot); };
                macroChips[i] = chip;
                pg.Controls.Add(chip);
            }

            inpMacroName = new ShadInput(false) { Location = new Point(16, 76), Size = new Size(220, Theme.ControlHeight) };
            inpMacroName.Text = macros[activeMacro].Name;
            inpMacroName.SetPlaceholder("macro name");
            inpMacroName.Inner.TextChanged += delegate
            {
                macros[activeMacro].Name = inpMacroName.Text;
                RefreshMacroChips();
            };
            pg.Controls.Add(inpMacroName);

            pg.Controls.Add(Ui.Small("Bind", 248, 83, 44, 18));
            hkMacro = new HotkeyBox
            {
                Location = new Point(292, 76),
                Width = 150,
                Key = (Keys)macros[activeMacro].Key
            };
            hkMacro.KeyChanged += delegate
            {
                macros[activeMacro].Key = (int)hkMacro.Key;
                RefreshMacroChips();
                RebindHotkeys();
            };
            pg.Controls.Add(hkMacro);

            var btnRun = new ShadButton
            {
                Variant = ShadVariant.Primary,
                Text = "Run now",
                Location = new Point(456, 76),
                Size = new Size(110, Theme.ControlHeight)
            };
            btnRun.Click += delegate { RunMacro(activeMacro); };
            pg.Controls.Add(btnRun);

            var btnClearMacro = new ShadButton
            {
                Variant = ShadVariant.Ghost,
                Text = "Clear",
                Location = new Point(574, 76),
                Size = new Size(80, Theme.ControlHeight)
            };
            btnClearMacro.Click += delegate
            {
                macros[activeMacro].Name = "";
                foreach (MacroVariant v in macros[activeMacro].Variants) v.Steps = "";
                macros[activeMacro].Key = 0;
                inpMacroName.Inner.Text = "";
                inpMacroSteps.Text = "";
                hkMacro.Key = Keys.None;
                RefreshMacroChips();
                RebindHotkeys();
                UpdateStatus("Macro " + (activeMacro + 1) + " cleared.");
            };
            pg.Controls.Add(btnClearMacro);

            pg.Controls.Add(Ui.Small("Lines to send  (text|delay in ms)", 16, 124, 200, 18));

            var help = new HelpBadge
            {
                Location = new Point(236, 125),
                BubbleWidth = 460,
                Help =
                    "Одна строка - одно сообщение в чат. Число после | это пауза ПОСЛЕ неё, "
                    + "в миллисекундах. Строка, начинающаяся с #, это комментарий.\r\n\r\n"
                    + "Чат выбирается тегом в начале строки:\r\n"
                    + "$ trade    # global    % party    & guild    @ник - личка\r\n"
                    + "Пример:   %заходите|500\r\n\r\n"
                    + "{msg} подставляет ВЕСЬ текст активного слота со вкладки Basic. Это "
                    + "замена, а не пустое место, куда можно дописать.\r\n\r\n"
                    + "{cmd} {t} {lang} {tag} - из цикла Basic, тут тоже работают, но {t} это "
                    + "тот канал, до которого цикл дошёл последним. Сам макрос номер канала "
                    + "не крутит.\r\n\r\n"
                    + "Срабатывает ОДИН раз на нажатие - это макрос, а не цикл. Не трогает "
                    + "номер канала, счётчик и пул слотов. Задержки применяются у всех строк, "
                    + "включая последнюю."
            };
            pg.Controls.Add(help);
            help.BringToFront();

            // one macro, two language versions - the active one is what the bind sends
            variantButtons = new ShadButton[macros[activeMacro].Variants.Length];
            for (int v = 0; v < variantButtons.Length; v++)
            {
                int which = v;
                var vb = new ShadButton
                {
                    Text = macros[activeMacro].Variants[v].Name,
                    Location = new Point(170 + v * 52, 330),
                    Size = new Size(48, Theme.ControlHeight),
                    Radius = Theme.RadiusMd
                };
                vb.Click += delegate { SelectVariant(which); };
                variantButtons[v] = vb;
                pg.Controls.Add(vb);
            }
            RefreshVariantButtons();   // ShadButton defaults to Primary - paint the real state

            var btnTemplate = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Base template",
                Location = new Point(16, 330),
                Size = new Size(134, Theme.ControlHeight)
            };
            btnTemplate.Click += delegate { FillMacroTemplate(); };
            pg.Controls.Add(btnTemplate);

            inpMacroSteps = new ShadInput(true, true) { Location = new Point(16, 146), Size = new Size(w, 170) };
            inpMacroSteps.Text = CurrentVariant().Steps;
            inpMacroSteps.Inner.TextChanged += delegate
            {
                CurrentVariant().Steps = inpMacroSteps.Text;
                RefreshVariantButtons();
                RefreshMacroChips();
            };
            pg.Controls.Add(inpMacroSteps);

            // Clear was pinned at a literal 574 and lost its caption to the
            // window edge; Run now follows it.
            Fits(btnClearMacro, Fit.PackRight);
            Fits(btnRun, Fit.LeftOf, btnClearMacro, Ui.Gap8, 0);
            Fits(inpMacroSteps, Fit.Wide);
        }

        // ------------------------------------------------------- Invites tab

        // The gateway the owner pays for. The URL is not a secret; the key is,
        // and it lives in the config file only - never in the repository.
        private const string ApiBaseUrl = "https://api.aikeysforyou.com";
        // 4000 was too tight: the flash model medians ~1.3 s and its slow
        // tail ran past the deadline, so healthy calls were counted as
        // outages and the tab read "gateway unreachable". 9 s still answers
        // long before the median whisper-to-arrival gap of 16 s.
        // Measured again on 2026-12-18, after the prompt grew to carry his own
        // topics: five calls came back in 2.4-6.6 s, median ~4 s, where the
        // first measurement had a 1.3 s median. 12 s covers that spread; much
        // more than that and a slow gateway would delay the invite itself,
        // and buyers arrive a median 16 s after they write. A call that does
        // time out is not lost - the word list answers it.
        private const int ApiTimeoutMs = 12000;
        private const int WatcherPollMs = 300;

        private static readonly string[] ApiModels = new string[]
        {
            "deepseek-v4.1-flash-1214",
            "deepseek-v4-flash-1214",
            "deepseek-v4-pro-0813"
        };

        private void BuildInvites(Settings cfg)
        {
            var pg = pageInvites;
            // This page scrolls, and the vertical scrollbar eats the right
            // margin: laying it out to the full width adds a horizontal bar.
            int w = ClientSize.Width - 50;

            pg.Controls.Add(Ui.Text("Auto-invite", 16, 4, 120, false));

            var help = new HelpBadge
            {
                Location = new Point(110, 5),
                BubbleWidth = 470,
                Help =
                    "Читает СОБСТВЕННЫЙ лог игры - не смотрит в экран, не лезет в память "
                    + "и сам по себе ничего не пишет, кроме строк, которые ты задал ниже.\r\n\r\n"
                    + "Каждое сообщение в личку раскладывается по пяти корзинам: buy, question, "
                    + "haggle, thanks, junk. /invite уходит только на buy. Ответ уходит только "
                    + "на question, и только если ты написал ответ для его темы. На торг, "
                    + "спасибо и мусор программа молчит.\r\n\r\n"
                    + "На вопрос она ОТВЕЧАЕТ, но НЕ зовёт. Человек после ответа сам пишет '+', "
                    + "и вот этот '+' уже превращается в инвайт.\r\n\r\n"
                    + "Party slots - это потолок на ОТПРАВЛЕННЫЕ инвайты, а не на дошедших. На "
                    + "последнем спам-цикл останавливается сам, дальше пачка твоя.\r\n\r\n"
                    + "Язык ответа выбирает само сообщение: есть хоть одна кириллическая буква "
                    + "- уходит русская строка, иначе английская.\r\n\r\n"
                    + "Нейросеть только ВЫБИРАЕТ тему. Каждое слово, которое попадёт в чат, "
                    + "написано тобой. Если gateway выключен, тормозит или недоступен, решает "
                    + "встроенный словарь, и программа продолжает работать.\r\n\r\n"
                    + "Вопрос, на который ответа нет, падает в 'Needs an answer'. Выбери рядом "
                    + "тему и нажми 'Make a topic', чтобы завести на него ответ."
            };
            pg.Controls.Add(help);
            help.BringToFront();

            chkInvite = new ShadCheck
            {
                Text = "Watch the game log and invite buyers",
                Location = new Point(16, 30),
                Width = w,
                Checked = inviteOn
            };
            chkInvite.CheckedChanged += delegate
            {
                inviteOn = chkInvite.Checked;
                if (inviteOn) StartWatcher();
                else StopWatcher("Watcher off.");
            };
            pg.Controls.Add(chkInvite);

            pg.Controls.Add(Ui.Small("Game log  (Path of Exile\\logs\\Client.txt)", 16, 58, 320, 18));

            inpLogPath = new ShadInput(false)
            {
                Location = new Point(16, 78),
                Size = new Size(Math.Max(200, w - 132), Theme.ControlHeight)
            };
            inpLogPath.Text = gameLogPath;
            inpLogPath.SetPlaceholder("C:\\...\\Path of Exile\\logs\\Client.txt");
            inpLogPath.Inner.TextChanged += delegate { gameLogPath = inpLogPath.Text; };
            pg.Controls.Add(inpLogPath);

            var btnBrowse = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Browse",
                Location = new Point(16 + Math.Max(200, w - 132) + 8, 78),
                Size = new Size(108, Theme.ControlHeight)
            };
            btnBrowse.Click += delegate { BrowseLog(); };
            pg.Controls.Add(btnBrowse);

            pg.Controls.Add(Ui.Small("Party slots", 16, 120, 100, 18));
            pg.Controls.Add(Ui.Small("Asking price, div", 124, 120, 120, 18));
            pg.Controls.Add(Ui.Small("Classifier model", 256, 120, 200, 18));

            numSlots = new ShadNumeric
            {
                Location = new Point(16, 138),
                Width = 100,
                Minimum = 1,
                Maximum = 20
            };
            numSlots.Value = inviteSlots;
            numSlots.ValueChanged += delegate
            {
                int v = numSlots.Value;
                if (v == inviteSlots) return;
                bool grew = v > inviteSlots;
                inviteSlots = v;
                SyncEngineConfig();
                // Raising the cap frees slots, and the names already waiting in
                // the queue are what fills them.
                if (grew) DrainEngine();
            };
            pg.Controls.Add(numSlots);

            inpAskPrice = new ShadInput(false)
            {
                Location = new Point(124, 138),
                Size = new Size(124, Theme.ControlHeight)
            };
            inpAskPrice.Text = askPriceDiv.ToString(CultureInfo.InvariantCulture);
            inpAskPrice.Inner.TextChanged += delegate
            {
                double v;
                if (!double.TryParse(inpAskPrice.Text.Trim(), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out v) || v <= 0) return;
                askPriceDiv = v;
                // Through the lock, not straight at the static: the watcher
                // thread reads it, and a double written off-lock is not
                // guaranteed to be seen whole.
                SyncEngineConfig();
            };
            pg.Controls.Add(inpAskPrice);

            selModel = new ShadSelect
            {
                Location = new Point(256, 138),
                Width = Math.Max(200, w - 256)
            };
            selModel.SetItems(ApiModels);
            selModel.SelectedItem = apiModel;
            if (selModel.SelectedIndex < 0)
            {
                // A model from a profile this build does not list is still his
                // choice: show it rather than silently swapping it out.
                var merged = new List<string>(ApiModels);
                merged.Insert(0, apiModel);
                selModel.SetItems(merged.ToArray());
                selModel.SelectedItem = apiModel;
            }
            selModel.SelectedChanged += delegate
            {
                if (selModel.SelectedItem.Length == 0) return;
                apiModel = selModel.SelectedItem;
                RebuildModel();
            };
            pg.Controls.Add(selModel);

            pg.Controls.Add(Ui.Small("API key  (stored in the config file, never in the repo)",
                16, 178, 360, 18));

            inpApiKey = new ShadInput(false)
            {
                Location = new Point(16, 198),
                Size = new Size(Math.Max(200, w - 124), Theme.ControlHeight)
            };
            inpApiKey.Text = apiKey;
            inpApiKey.Inner.UseSystemPasswordChar = true;
            inpApiKey.SetPlaceholder("sk-...");
            inpApiKey.Inner.TextChanged += delegate
            {
                apiKey = inpApiKey.Text;
                RebuildModel();
            };
            pg.Controls.Add(inpApiKey);

            var btnShowKey = new ShadButton
            {
                Variant = ShadVariant.Ghost,
                Text = "Show",
                Location = new Point(16 + Math.Max(200, w - 124) + 8, 198),
                Size = new Size(108, Theme.ControlHeight)
            };
            btnShowKey.Click += delegate
            {
                bool hidden = inpApiKey.Inner.UseSystemPasswordChar;
                inpApiKey.Inner.UseSystemPasswordChar = !hidden;
                btnShowKey.Text = hidden ? "Hide" : "Show";
                btnShowKey.Invalidate();
            };
            pg.Controls.Add(btnShowKey);

            chkApi = new ShadCheck
            {
                Text = "Use the model to sort whispers (off = the built-in word list)",
                Location = new Point(16, 238),
                Width = w,
                Checked = apiOn
            };
            chkApi.CheckedChanged += delegate
            {
                apiOn = chkApi.Checked;
                RebuildModel();
            };
            pg.Controls.Add(chkApi);

            pg.Controls.Add(Ui.Small("Never invite these - one name per line", 16, 266, 300, 18));
            inpIgnore = new ShadInput(true) { Location = new Point(16, 286), Size = new Size(300, 54) };
            inpIgnore.Text = ignoreList;
            inpIgnore.Inner.TextChanged += delegate
            {
                ignoreList = inpIgnore.Text;
                SyncEngineConfig();
            };
            pg.Controls.Add(inpIgnore);

            // ---- the vocabulary: his topics, his words, edited in one place
            pg.Controls.Add(Ui.Text("Answers and keywords - your words, nobody else's", 16, 352, 400, false));

            var helpAnswers = new HelpBadge
            {
                Location = new Point(300, 353),
                BubbleWidth = 480,
                Help =
                    "Нейросеть не сочиняет текст. Она только определяет, О ЧЁМ спросили, "
                    + "а в чат уходит та строка, которую ты написал сам.\r\n\r\n"
                    + "Edit topics and words открывает редактор, где лежит всё, по чему "
                    + "программа принимает решения:\r\n\r\n"
                    + "ТЕМЫ ВОПРОСОВ - можно добавлять свои, переименовывать и удалять. "
                    + "У темы есть ключевые слова (по ним её узнают) и два ответа - русский "
                    + "и английский. Язык выбирается по сообщению покупателя: есть кириллица "
                    + "- уходит русская строка.\r\n\r\n"
                    + "СПИСКИ СЛОВ - по каким словам сообщение считается заявкой на инвайт, "
                    + "мусором, благодарностью или продажей тебе вещи. Пиши корень, а не "
                    + "слово целиком: 'мест' ловит и 'место', и 'места', и 'есть ещё место'.\r\n\r\n"
                    + "Оставишь ответ пустым - на эту тему автоответа не будет, сообщение "
                    + "уйдёт в 'Needs an answer' и ответишь руками."
            };
            pg.Controls.Add(helpAnswers);
            helpAnswers.BringToFront();

            lblVocab = Ui.Small("", 16, 386, Math.Max(200, w - 240), 18);
            pg.Controls.Add(lblVocab);

            btnVocab = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Edit topics and words",
                Location = new Point(Math.Max(220, w - 216), 378),
                Size = new Size(216, Theme.ControlHeight)
            };
            btnVocab.Click += delegate { EditVocabulary(""); };
            pg.Controls.Add(btnVocab);
            RefreshVocabLine();

            // ---- the three read-only panes
            int paneTop = 424;
            pg.Controls.Add(Ui.Small("Waiting for a slot", 16, paneTop, 118, 18));

            var helpQueue = new HelpBadge
            {
                Location = new Point(136, paneTop - 2),
                BubbleWidth = 430,
                Help =
                    "Покупатели, которые написали, когда пачка уже была полной.\r\n\r\n"
                    + "Это просто запись, а не очередь на инвайт: на новом круге "
                    + "программа их НЕ зовёт. Круг достаётся тем, кто пишет сейчас, "
                    + "а не тем, кто спрашивал полчаса назад и давно ушёл с другим.\r\n\r\n"
                    + "Если кто-то из них всё ещё хочет - он напишет ещё раз и будет "
                    + "позван как все, и тогда же пропадёт из этого списка. Позвать "
                    + "любого из них руками тебе никто не мешает.\r\n\r\n"
                    + "Никому из них ничего не отправлено - они не знают, что записаны. "
                    + "Список хранит последние 60 ников и чистится кнопкой Reset counters."
            };
            pg.Controls.Add(helpQueue);
            helpQueue.BringToFront();
            pg.Controls.Add(Ui.Small("Counters", 330, paneTop, 200, 18));

            inpQueue = ReadOnlyPane(16, paneTop + 20, 300, 72);
            pg.Controls.Add(inpQueue);

            var card = new ShadCard
            {
                Location = new Point(330, paneTop + 20),
                Size = new Size(Math.Max(200, w - 314), 72)
            };
            lblCounters = Ui.Text("invited 0, arrived 0", 14, 12, Math.Max(180, w - 342), false);
            card.Controls.Add(lblCounters);
            Label lblCardNote = Ui.Small("the cap counts invites sent",
                14, 38, Math.Max(180, w - 342), 30);
            card.Controls.Add(lblCardNote);
            pg.Controls.Add(card);

            int askTop = paneTop + 100;
            var helpPending = new HelpBadge
            {
                Location = new Point(440, askTop - 2),
                BubbleWidth = 450,
                Help =
                    "Сообщения, на которые программа отвечать не стала: тему вопроса она не "
                    + "распознала, либо ответ для этой темы ты оставил пустым.\r\n\r\n"
                    + "Этим людям НИЧЕГО не отправлено - отвечай сам в игре.\r\n\r\n"
                    + "Если один и тот же вопрос лезет постоянно: ткни строку, выбери справа "
                    + "тему, к которой он относится, и нажми Make a topic - откроется "
                    + "редактор на этой теме, напиши ответ, и дальше он будет уходить "
                    + "сам.\r\n\r\n"
                    + "Нет подходящей темы - выбери (new topic) и заведи свою: id, "
                    + "ключевые слова и два ответа."
            };
            pg.Controls.Add(helpPending);
            helpPending.BringToFront();

            pg.Controls.Add(Ui.Small("Needs an answer - click a line, pick its topic, make a topic",
                16, askTop, 420, 18));

            inpPending = ReadOnlyPane(16, askTop + 20, Math.Max(200, w - 224), 78);
            pg.Controls.Add(inpPending);

            selTopic = new ShadSelect
            {
                Location = new Point(16 + Math.Max(200, w - 224) + 8, askTop + 20),
                Width = 208,
                Placeholder = "topic"
            };
            selTopic.SetItems(TopicIds());
            pg.Controls.Add(selTopic);

            var btnMake = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Text = "Make a topic",
                Location = new Point(16 + Math.Max(200, w - 224) + 8, askTop + 60),
                Size = new Size(208, Theme.ControlHeight)
            };
            btnMake.Click += delegate { MakeTopic(); };
            pg.Controls.Add(btnMake);

            // Everything on this page was sized off a `w` frozen at build time.
            // Same shapes, re-applied against the running width at layout.
            Fits(chkInvite, Fit.Wide);
            Fits(btnBrowse, Fit.PackRight);
            Fits(inpLogPath, Fit.FillTo, btnBrowse, Ui.Gap8, 200);
            Fits(selModel, Fit.Wide);
            Fits(btnShowKey, Fit.PackRight);
            Fits(inpApiKey, Fit.FillTo, btnShowKey, Ui.Gap8, 200);
            Fits(chkApi, Fit.Wide);
            Fits(btnVocab, Fit.PackRight);
            Fits(card, Fit.Wide);
            Fits(lblCounters, Fit.InParent, null, 0, 180);
            Fits(lblCardNote, Fit.InParent, null, 0, 180);
            Fits(selTopic, Fit.PackRight);
            Fits(btnMake, Fit.PackRight);
            Fits(inpPending, Fit.FillTo, selTopic, Ui.Gap8, 200);

            RefreshInvitePanes();

            // A theme switch rebuilds this page; the watcher is not restarted,
            // and it only starts at all for a log file that exists.
            if (inviteOn) StartWatcher();

        }

        private static ShadInput ReadOnlyPane(int x, int y, int w, int h)
        {
            var pane = new ShadInput(true) { Location = new Point(x, y), Size = new Size(w, h) };
            pane.Inner.ReadOnly = true;
            pane.Inner.ScrollBars = ScrollBars.None;   // ugly, off-theme; the wheel still works
            pane.Inner.WordWrap = true;
            return pane;
        }

        // The decision log is columnar: wrapping it would destroy the columns, and
        // a horizontal scrollbar is not an option here, so it is plain mono text
        // clipped at the right edge. The wheel still scrolls it vertically.
        private static ShadInput MonoPane(int x, int y, int w, int h)
        {
            var pane = new ShadInput(true, true) { Location = new Point(x, y), Size = new Size(w, h) };
            pane.Inner.ReadOnly = true;
            pane.Inner.ScrollBars = ScrollBars.None;
            pane.Inner.WordWrap = false;
            return pane;
        }

        private void BrowseLog()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "Pick the game's Client.txt";
                dlg.Filter = "Client log (Client.txt)|Client.txt|Text files (*.txt)|*.txt|All files (*.*)|*.*";
                try
                {
                    string dir = System.IO.Path.GetDirectoryName(gameLogPath);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
                }
                catch (ArgumentException) { /* an unusable path is not a reason to refuse the dialog */ }

                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                gameLogPath = dlg.FileName;
                inpLogPath.Inner.Text = gameLogPath;
                StopWatcher(null);
                if (inviteOn) StartWatcher();
                else if (feedWanted) StartWatcher();
            }
        }

        // The ids he can pick from, plus the one that means "a topic I am
        // about to invent".
        private const string NewTopicItem = "(new topic)";

        private string[] TopicIds()
        {
            List<string> ids = new List<string>();
            if (vocab != null && vocab.Topics != null)
                for (int i = 0; i < vocab.Topics.Count; i++)
                    if (vocab.Topics[i] != null && vocab.Topics[i].Id.Length > 0)
                        ids.Add(vocab.Topics[i].Id);
            ids.Add(NewTopicItem);
            return ids.ToArray();
        }

        private void RefreshVocabLine()
        {
            if (lblVocab == null) return;
            int topics = vocab == null || vocab.Topics == null ? 0 : vocab.Topics.Count;
            int words = 0;
            if (vocab != null)
            {
                words += Count(vocab.BuyParts) + Count(vocab.BuyWords) + Count(vocab.JunkParts)
                    + Count(vocab.ThanksParts) + Count(vocab.ThanksWords) + Count(vocab.ItemParts);
                if (vocab.Topics != null)
                    for (int i = 0; i < vocab.Topics.Count; i++)
                        if (vocab.Topics[i] != null) words += Count(vocab.Topics[i].Words);
            }
            lblVocab.Text = topics + (topics == 1 ? " topic, " : " topics, ") + words + " keywords";
        }

        private static int Count(string[] xs) { return xs == null ? 0 : xs.Length; }

        // Opens the editor on a topic, applies what comes back and makes it
        // live without restarting the watcher.
        private void EditVocabulary(string focusTopic)
        {
            if (vocab == null) vocab = Vocabulary.Default();
            using (VocabEditor dlg = new VocabEditor(vocab, focusTopic, wordsDeclined))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                vocab = dlg.Result;
                wordsDeclined = dlg.Declined;
            }
            SyncEngineConfig();
            RefreshVocabLine();
            if (selTopic != null)
            {
                string keep = selTopic.SelectedItem;
                selTopic.SetItems(TopicIds());
                selTopic.SelectedItem = keep;
            }
            UpdateStatus("Topics and words saved. Save settings to keep them for next time.");
        }

        // The owner's own question, turned into a topic he can answer. The
        // program still says nothing until he types the words.
        private void MakeTopic()
        {
            if (inpPending == null || selTopic == null) return;

            string picked = SelectedPendingLine();
            if (picked.Length == 0)
            {
                UpdateStatus("Click the line in 'Needs an answer' first.");
                return;
            }

            string topic = selTopic.SelectedItem;
            if (string.IsNullOrEmpty(topic))
            {
                UpdateStatus("Pick the topic this question belongs to, or '" + NewTopicItem + "'.");
                return;
            }

            lock (engineLock)
            {
                if (engine != null) engine.Pending.Remove(picked);
            }
            RefreshInvitePanes();

            EditVocabulary(topic == NewTopicItem ? "" : topic);
        }

        private string SelectedPendingLine()
        {
            string[] lines = inpPending.Inner.Lines;
            if (lines.Length == 0) return "";
            int i = inpPending.Inner.GetLineFromCharIndex(inpPending.Inner.SelectionStart);
            if (i < 0 || i >= lines.Length) i = 0;
            if (lines[i].Trim().Length == 0) i = 0;
            return lines[i].Trim();
        }

        // ---- the engine and its watcher thread

        // One config object, mutated in place from the mirror fields, so a
        // changed answer or a changed ignore list reaches a running engine
        // without restarting the watcher.
        private void SyncEngineConfig()
        {
            lock (engineLock)
            {
                // The statics first and unconditionally: the engine does not
                // exist until the watcher starts, and the word list is read
                // through them from the moment the window opens.
                Classifier.Active = vocab;
                Classifier.AskPriceDiv = askPriceDiv > 0 ? askPriceDiv : Classifier.OwnerPriceDiv;

                if (engineCfg == null) return;
                engineCfg.Slots = inviteSlots > 0 ? inviteSlots : Settings.DefaultSlots;
                engineCfg.OnlyGameFull = onlyGameFull;
                engineCfg.ResumeOnLeave = resumeOnLeave;
                engineCfg.Ignore = Settings.SplitLines(ignoreList);
                engineCfg.Voc = vocab;
            }
        }

        private void RebuildModel()
        {
            if (!apiOn || apiKey.Trim().Length == 0) { model = null; return; }
            model = new ModelClassifier(
                Classifier.HttpTransport(ApiBaseUrl, apiKey.Trim(), apiModel, ApiTimeoutMs));
        }

        // The one place where either the model or the word list decides, so the one
        // place that can time it and name who answered. Called on the watcher thread,
        // from inside InviteEngine.Feed; the fields it writes are read by that same
        // thread right after Feed returns.
        // history is what this same person wrote in the last few minutes,
        // oldest first - the engine keeps it, because the engine is the layer
        // that knows who is speaking.
        private Verdict ClassifyWhisper(string[] history, string text)
        {
            Reading ignored;
            return ClassifyWhisper(history, text, out ignored);
        }

        private Verdict ClassifyWhisper(string[] history, string text, out Reading read)
        {
            read = new Reading();
            read.Context = history == null ? 0 : history.Length;

            ModelClassifier m = model;
            if (m == null)
            {
                read.Verdict = Classifier.ByWords(history, text);
                return read.Verdict;
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            Verdict v = m.Classify(history, text);
            sw.Stop();

            // ModelClassifier falls back to the word list on its own and leaves the
            // reason in LastError: that is the only way a gateway failure shows.
            bool failed = !string.IsNullOrEmpty(m.LastError);
            read.Gateway = !failed;
            read.Failed = failed;
            read.TookSec = failed ? -1.0 : sw.Elapsed.TotalSeconds;
            read.Verdict = v;
            return v;
        }

        private void StartWatcher()
        {
            // The tail may already be running for the overlay alone when the
            // auto-invite is ticked. The thread is left as it is, but the
            // engine still has to be made ready: returning here, as this used
            // to, left it null and every whisper was dropped without a word.
            bool alive = watcher != null && watcher.IsAlive;

            string path = gameLogPath == null ? "" : gameLogPath.Trim();
            // Left as it is - unless he has since pointed the program at
            // another log, and that log is there. Then the tail starts again
            // on it, and the old thread goes by its number. A path that names
            // no file moves nothing: a tail that works is worth more than a
            // typo.
            LogTail running = tail;
            if (alive && running != null && path.Length > 0
                && !string.Equals(running.Path, path, StringComparison.OrdinalIgnoreCase)
                && File.Exists(path))
                alive = false;

            if (!alive && (path.Length == 0 || !File.Exists(path)))
            {
                UpdateStatus("Point 'Game log' at the game's Client.txt first.");
                return;
            }

            // The overlay alone only reads: no engine and no gateway model
            // until the auto-invite is asked for.
            if (inviteOn)
            {
                lock (engineLock)
                {
                    if (engine == null)
                    {
                        engineCfg = CaptureSettings().ToInviteConfig();
                        engine = new InviteEngine(engineCfg, ClassifyWhisper);
                    }
                }
                SyncEngineConfig();
                RebuildModel();
            }

            if (alive)
            {
                // StopWatcher may have left its "still reading for the
                // overlay" line on screen, and with the auto-invite back on
                // that is no longer what is happening.
                if (inviteOn && running != null && pendingStatus == FeedOnlyStatus)
                    UpdateStatus("Watching " + running.Path);
                return;
            }

            tail = new LogTail(path);
            LogTail own = tail;
            int gen = ++watcherGen;
            watcherRunning = true;
            watcher = new Thread(delegate() { WatcherLoop(gen, own); });
            watcher.IsBackground = true;
            watcher.Start();
            UpdateStatus("Watching " + path);
        }

        private void StopWatcher(string reason)
        {
            // A reason means the owner switched the auto-invite off. With the
            // overlay open that must not take the log away from it: the tail
            // goes on, and WatcherLoop already keeps the engine out of it once
            // inviteOn is false. The rule sits here and not in the switch's
            // handler so that it holds however the Invites page is built.
            if (!string.IsNullOrEmpty(reason) && feedWanted && !inviteOn)
            {
                // The tail may be dead by now - an exception on its thread
                // ends it for the session - and the overlay has then had
                // nobody reading for it. This is the moment to put it back.
                if (!watcherRunning || watcher == null || !watcher.IsAlive)
                {
                    watcher = null;
                    StartWatcher();
                }
                if (watcherRunning)
                {
                    UpdateStatus(FeedOnlyStatus);
                    return;
                }
                // No log to read for it either: on to the plain stop below,
                // which then says what is true.
            }

            watcherRunning = false;
            watcher = null;
            if (!string.IsNullOrEmpty(reason)) UpdateStatus(reason);
        }

        private LogTail tail;

        // mine is the number this thread was started with (see watcherGen), and
        // own is the one LogTail it was started with. The `tail` field belongs
        // to whichever thread was started last, and LogTail keeps its place in
        // the file unguarded - a thread that read the field instead could end
        // up reading beside its successor.
        private void WatcherLoop(int mine, LogTail own)
        {
            while (watcherRunning)
            {
                // Replaced by a later Start: leave, and touch nothing on the way.
                if (watcherGen != mine) break;
                try
                {
                    LogTail t = own;
                    if (t == null) break;

                    List<string> lines = t.ReadNew();
                    for (int i = 0; i < lines.Count && watcherRunning; i++)
                    {
                        if (watcherGen != mine) break;      // replaced in mid-batch
                        HearLine(lines[i], DateTime.UtcNow);
                    }
                    if (watcherGen != mine) break;
                    if (lines.Count > 0) PostInviteRefresh();
                    // Counting the party off the screen and inviting back are
                    // the auto-invite's, as they always were: without it this
                    // loop did not run at all, and now it runs for the overlay.
                    // The three calls keep their old indentation on purpose -
                    // another branch is editing them, and re-indenting them
                    // here would turn that merge into a conflict.
                    if (inviteOn)
                    {
                    PollPanel(DateTime.UtcNow);
                    PollInvites(DateTime.UtcNow);
                    PollDaySummary(DateTime.Now);
                    }
                }
                catch (Exception ex)
                {
                    // A thread that has already been replaced must not switch
                    // off the one that took over.
                    if (watcherGen != mine)
                    {
                        J(Journal.Error, "a replaced watcher failed: " + ex);
                        break;
                    }
                    // Lowered here, in the same breath as that check. It used
                    // to come last, after the status post and the journal
                    // line, and a tail restarted while those were written had
                    // its flag lowered by the very thread it replaced.
                    if (watcherGen == mine) watcherRunning = false;
                    Post("Watcher stopped: " + ex.Message);
                    J(Journal.Error, "watcher stopped: " + ex);
                    break;
                }

                for (int slept = 0; slept < WatcherPollMs && watcherRunning; slept += 50)
                    Thread.Sleep(50);
            }
        }

        // One line of the log, start to finish: the overlay's feed gets it,
        // and the engine gets what it may be told. Its own method, off the
        // loop, so that this - the one road a line of the log takes - can be
        // walked in a test without a thread.
        //
        // Parse finds its phrases anywhere in a line, so a stranger's words in
        // a public channel used to pass for a whisper, an arrival, a level
        // load or the game's refusal: one line of chat could have anybody
        // invited, or stop the cycle. ChatLog.Trusted holds every kind to the
        // one shape the game itself writes it in, and that is all the engine
        // hears. Parse is still asked, but only to notice when the two differ.
        internal void HearLine(string raw, DateTime now)
        {
            ChatLine heard = ChatLog.Parse(raw);
            ChatLine parsed = ChatLog.Trusted(raw);
            if (heard.Kind != ChatKind.None && parsed.Kind != heard.Kind)
                NoteDistrust(raw, heard.Kind, parsed.Kind, now);

            // The switch is read once per line, so the feed and the engine
            // cannot disagree about whether a verdict is on its way.
            bool engineOn = inviteOn;
            parsed.FeedId = FeedOffer(raw, now,
                engineOn && parsed.Kind == ChatKind.Whisper && !string.IsNullOrEmpty(parsed.Name));
            if (parsed.Kind == ChatKind.None) return;
            // The overlay alone: the feed has the line, and the engine never
            // hears of it.
            if (!engineOn) return;
            OfferLine(parsed, now);
        }

        // ---- a line the engine was not told the way Parse read it ----------
        //
        // Mostly that is a stranger trying it on. But it can also be a real
        // line of the game in a shape nobody has seen yet - the party-full
        // refusal has not turned up in the owner's log even once - and that
        // one must show itself instead of vanishing. So it is written down;
        // not more than once in ten seconds, or a flood of fakes would fill
        // the journal, and the next note says how many went unwritten.
        private const int DistrustEveryMs = 10000;

        // Watcher thread only.
        private DateTime distrustSaid = DateTime.MinValue;
        private int distrustSkipped;
        private string distrustLast = "";

        // Nothing in here may throw into the watcher's loop: a note is not
        // worth the tail.
        private void NoteDistrust(string raw, ChatKind heard, ChatKind told, DateTime now)
        {
            try
            {
                double since = (now - distrustSaid).TotalMilliseconds;
                // A clock that went backwards must not silence this for hours.
                if (since >= 0 && since < DistrustEveryMs)
                {
                    distrustSkipped++;
                    return;
                }

                string note = DistrustNote(raw, heard, told, distrustSkipped);
                distrustSaid = now;
                distrustSkipped = 0;
                distrustLast = note;
                // APP, not ERROR: the day's summary counts ERROR lines as
                // failures, and somebody else's forgery is not one of ours.
                J(Journal.App, note);
            }
            catch (Exception) { }
        }

        // What the journal is told: how Parse read the line, what the engine
        // was told instead, the channel and the header's level. Every one of
        // them a word of ours - never the name, never a word of the message.
        // The line may be a stranger's, written to be read in this file.
        internal static string DistrustNote(string raw, ChatKind heard, ChatKind told, int skipped)
        {
            return "distrust parse=" + heard
                + " engine=" + told
                + " channel=" + ChatLog.ParseFeed(raw).Channel
                + " header=" + HeaderLevel(raw)
                + " skipped=" + skipped.ToString(CultureInfo.InvariantCulture);
        }

        // The level in the client's own header - "[INFO Client 15528]" - as
        // one of a few fixed words. What stands in brackets on a line that is
        // not the client's can be anything a player typed, so nothing is
        // copied out of it.
        internal static string HeaderLevel(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "none";
            // Read the way ChatLog reads it: the first "] " closes the header.
            int close = raw.IndexOf("] ", StringComparison.Ordinal);
            if (close < 0) return "none";
            int open = raw.LastIndexOf('[', close);
            if (open < 0) return "other";

            string word = raw.Substring(open + 1, close - open - 1);
            int blank = word.IndexOf(' ');
            if (blank >= 0) word = word.Substring(0, blank);
            switch (word)
            {
                case "INFO": return "INFO";
                case "DEBUG": return "DEBUG";
                case "WARN": return "WARN";
                case "CRIT": return "CRIT";
                default: return "other";
            }
        }

        // ---- the overlay's half of the tail --------------------------------

        // What the status line says while the tail runs for the overlay alone.
        internal const string FeedOnlyStatus =
            "Auto-invite off. Still reading the log for the overlay.";

        // The overlay opening (true) and closing (false). UI thread only, like
        // every other caller of StartWatcher: it writes the status line.
        internal void SetFeedWanted(bool on)
        {
            if (on)
            {
                feedWanted = true;
                StartWatcher();
                return;
            }

            feedWanted = false;
            if (inviteOn) return;       // the auto-invite still wants the log
            bool was = watcherRunning;
            StopWatcher(null);
            // Said only when something did stop, so the line he reads does not
            // go on claiming that the log is being read.
            if (was) UpdateStatus("Watcher off.");
        }

        // Whether the log is in fact being read. Wanted is not the same as
        // running: a path that is not there starts nothing, and says so only
        // on the status line.
        internal bool TailRunning { get { return watcherRunning; } }

        // The feed's one road to its listeners: the UI thread, or nowhere. A
        // change made on the watcher thread or in the classifier pool must not
        // run a window's code there, and a form that has no handle, or has
        // been closed, has no window to tell - the change is simply not
        // delivered, and what the feed holds is read from the feed itself.
        private void PostFeed(Action change)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(change); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // His own character, as the game log spells it; "" until it is known.
        internal string CharacterName { get { return characterName; } }

        // Every raw line of the log, in file order, before the engine sees
        // any of it. Answers with the id of the feed line it became, or 0
        // when it became none. awaitVerdict says the auto-invite is about to
        // classify this whisper, so its feed line has a verdict coming.
        //
        // Only the watcher thread calls this, so only the watcher thread ever
        // ADDS to the feed, one line at a time and in the order of the log -
        // the overlay's window relies on that. (The classifier pool settles
        // lines that are already there; it never adds one.) The feed fills
        // whenever the tail runs, overlay open or not: that is the history
        // the overlay opens onto.
        //
        // It never throws. An exception on the watcher thread stops the tail
        // for the rest of the session, and a fault in the overlay's feed must
        // not cost the auto-invite its log.
        internal long FeedOffer(string rawLine, DateTime now, bool awaitVerdict)
        {
            try
            {
                FeedParse seen = ChatLog.ParseFeed(rawLine);
                if (seen.Channel == FeedChannel.None) return 0;

                // The game's echo of a line this program typed is the one
                // honest witness to what the owner's character is called, so
                // it outranks a name already held: he may have changed
                // character. Nothing is saved from here - the name goes to
                // disk with the next ordinary save.
                if (!string.IsNullOrEmpty(seen.Name) && TakeEcho(seen.Channel, seen.Text, now))
                    characterName = seen.Name;

                // The game's own stamp when the line carries one - local time,
                // as it wrote it - and otherwise the moment the line was read.
                DateTime when = seen.HasStamp ? seen.Stamp : now.ToLocalTime();
                FeedLine line = feed.Add(when, seen.Channel, seen.Name, seen.Tag, seen.Text, awaitVerdict);
                feedQuiet = false;
                return line == null ? 0 : line.Id;
            }
            catch (Exception ex)
            {
                // Once per run of failures, not once per line of chat: trade
                // chat alone can be several lines a second.
                if (!feedQuiet) J(Journal.Error, "overlay feed: " + ex);
                feedQuiet = true;
                return 0;
            }
        }

        // Watcher thread only: the last line offered to the feed failed, and
        // the journal has been told about this run of failures already.
        private bool feedQuiet;

        // ---- what was typed lately -----------------------------------------
        //
        // The game echoes a line sent to a chat channel back into its own log
        // under the sender's character name. Remembering the last few lines
        // this program typed is what lets that echo name the owner's
        // character without asking him. The memory is short on purpose: an
        // echo arrives within a poll or two, and an old line that happens to
        // match somebody else's words would name the wrong man.
        //
        // Nothing calls NoteTyped yet. The send path is being reworked on its
        // own, and the one call it needs is added there once that lands.
        internal const int EchoWindowMs = 15000;
        private const int TypedCap = 8;

        private struct TypedLine
        {
            public string Text;
            public DateTime At;
        }

        // Its own lock: the sender's thread writes, and the watcher's reads
        // and uses up.
        private readonly object typedLock = new object();
        private readonly List<TypedLine> typed = new List<TypedLine>();

        internal void NoteTyped(string text, DateTime now)
        {
            if (string.IsNullOrEmpty(text)) return;
            lock (typedLock)
            {
                for (int i = typed.Count - 1; i >= 0; i--)
                    if (!EchoFresh(typed[i].At, now)) typed.RemoveAt(i);
                typed.Add(new TypedLine { Text = text, At = now });
                if (typed.Count > TypedCap) typed.RemoveAt(0);
            }
        }

        // What an echo arriving at `now` may still be matched against, oldest
        // first. Reading takes nothing out.
        internal string[] TypedLately(DateTime now)
        {
            List<string> fresh = new List<string>();
            lock (typedLock)
            {
                for (int i = 0; i < typed.Count; i++)
                    if (EchoFresh(typed[i].At, now)) fresh.Add(typed[i].Text);
            }
            return fresh.ToArray();
        }

        private static bool EchoFresh(DateTime at, DateTime now)
        {
            return (now - at).TotalMilliseconds <= EchoWindowMs;
        }

        // True when (channel, text) is the echo of a line typed lately - and
        // that line is then used up: one echo for one typed line. Without
        // that, the same words from somebody else a moment later would pass
        // for a second echo and take the name.
        private bool TakeEcho(FeedChannel channel, string text, DateTime now)
        {
            lock (typedLock)
            {
                for (int i = 0; i < typed.Count; i++)
                {
                    if (!EchoFresh(typed[i].At, now)) continue;
                    if (!EchoOf(typed[i].Text, channel, text)) continue;
                    typed.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        // Whether a line of chat can be the game's echo of a line that was
        // typed. A leading channel mark sends the line to that channel and is
        // not part of what comes back; with no mark it went to whichever
        // channel was open in the game. A whisper and a command are never
        // echoed into a channel at all, so "@..." and "/..." match nothing -
        // whoever repeats them.
        internal static bool EchoOf(string typedLine, FeedChannel channel, string text)
        {
            if (string.IsNullOrEmpty(typedLine)) return false;
            char first = typedLine[0];
            if (first == '@' || first == '/') return false;

            string sent;
            FeedChannel marked = MarkedBy(first);
            if (marked != FeedChannel.None)
            {
                if (channel != marked) return false;
                sent = typedLine.Substring(1).Trim();
            }
            else
            {
                if (channel != FeedChannel.Trade && channel != FeedChannel.Global
                    && channel != FeedChannel.Party && channel != FeedChannel.Guild
                    && channel != FeedChannel.Local) return false;
                sent = typedLine.Trim();
            }
            return sent.Length > 0 && string.Equals(sent, text, StringComparison.Ordinal);
        }

        // The four marks ChatLog reads a channel by.
        private static FeedChannel MarkedBy(char first)
        {
            switch (first)
            {
                case '$': return FeedChannel.Trade;
                case '#': return FeedChannel.Global;
                case '%': return FeedChannel.Party;
                case '&': return FeedChannel.Guild;
                default: return FeedChannel.None;
            }
        }

        // ---- reading several buyers at once -------------------------------
        //
        // His words: "если прямо сейчас напишет 2 человека, 1ого человека
        // иишка пропустит". Classifying on the watcher thread meant the second
        // buyer waited out the first one's gateway call - a median 4 s, up to
        // the 12 s timeout - and a buyer kept waiting goes with somebody else.
        //
        // So whispers are handed to a small pool. Two rules keep it honest:
        // one person's lines are never read at the same time or out of order,
        // because they are one conversation; and everything that is not a
        // whisper (a join, a leave, the game's refusal) stays on the watcher
        // thread, where it is cheap and its order matters.
        private const int ClassifyThreads = 10;
        private const int PendingCap = 200;

        private sealed class PendingLine
        {
            public ChatLine Line;
            public DateTime At;
        }

        private readonly object poolLock = new object();
        private readonly List<PendingLine> pending = new List<PendingLine>();
        private readonly List<string> classifying = new List<string>();
        private int poolThreads;

        private void OfferLine(ChatLine parsed, DateTime now)
        {
            if (parsed.Kind != ChatKind.Whisper || string.IsNullOrEmpty(parsed.Name))
            {
                ProcessLine(parsed, now);
                return;
            }

            lock (poolLock)
            {
                if (pending.Count >= PendingCap)   // a flood is not worth a queue
                {
                    feed.Drop(parsed.FeedId, "queue full");
                    return;
                }
                pending.Add(new PendingLine { Line = parsed, At = now });
                if (poolThreads >= ClassifyThreads) return;
                poolThreads++;
            }

            var t = new Thread(ClassifyLoop);
            t.IsBackground = true;
            t.Start();
        }

        private void ClassifyLoop()
        {
            try
            {
                while (true)
                {
                    PendingLine item;
                    lock (poolLock)
                    {
                        int at = NextFree();
                        if (at < 0) return;
                        item = pending[at];
                        pending.RemoveAt(at);
                        classifying.Add(item.Line.Name);
                    }

                    try { ProcessLine(item.Line, item.At); }
                    catch (Exception ex)
                    {
                        Post("Reading a whisper failed: " + ex.Message);
                        J(Journal.Error, "reading a whisper failed: " + ex);
                    }
                    finally
                    {
                        lock (poolLock) { Remove(classifying, item.Line.Name); }
                        // However that went, this whisper is done with. A feed
                        // line that got its verdict ignores this; one that did
                        // not stops looking as if somebody were still reading.
                        feed.Drop(item.Line.FeedId, "no verdict");
                        PostInviteRefresh();
                    }
                }
            }
            finally
            {
                lock (poolLock) { poolThreads--; }
            }
        }

        // The oldest waiting line whose writer is not already being read.
        // Called under poolLock.
        private int NextFree()
        {
            for (int i = 0; i < pending.Count; i++)
            {
                bool busy = false;
                for (int k = 0; k < classifying.Count; k++)
                    if (string.Equals(classifying[k], pending[i].Line.Name,
                            StringComparison.OrdinalIgnoreCase))
                    { busy = true; break; }
                if (!busy) return i;
            }
            return -1;
        }

        private static void Remove(List<string> names, string name)
        {
            for (int i = 0; i < names.Count; i++)
                if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase))
                { names.RemoveAt(i); return; }
        }

        // One log line, start to finish. Split out of the watcher loop so the
        // slow part can be measured and tested on its own.
        //
        // The classification is deliberately NOT inside the lock. It can take
        // the full gateway timeout, and the UI thread waits on the same lock
        // to refresh its panes or to save an edited vocabulary - holding it
        // across a network call froze the window for as long as the gateway
        // felt like taking. Only the watcher thread feeds the engine, so
        // nothing else can touch its state between the two locked sections.
        private void ProcessLine(ChatLine parsed, DateTime now)
        {
            Verdict verdict = new Verdict(ChatLabel.Junk, TopicId.None);
            bool classified = false;
            Reading read = null;

            if (parsed.Kind == ChatKind.Whisper && !string.IsNullOrEmpty(parsed.Name))
            {
                J(Journal.Chat, parsed.Name + ": " + parsed.Text);
                string[] history;
                lock (engineLock)
                {
                    if (engine == null) return;
                    // The overlay shows that nobody is going to read this one, and why.
                    if (engine.IsIgnored(parsed.Name)) feed.Drop(parsed.FeedId, "ignore list");
                    // An ignored name never costs a gateway call.
                    if (engine.IsIgnored(parsed.Name)) return;
                    history = engine.ContextFor(parsed.Name, now);
                }

                verdict = ClassifyWhisper(history, parsed.Text, out read);
                classified = true;
            }

            List<InviteAction> acts;
            int sent, slots, arrivedNow, onScreen;
            bool queued;
            lock (engineLock)
            {
                if (engine == null) return;
                acts = classified
                    ? engine.FeedClassified(parsed, now, verdict)
                    : engine.Feed(parsed, now);
                sent = engine.InvitesSent;
                slots = engine.Config.Slots;
                queued = QueueHolds(engine, parsed.Name);
                arrivedNow = engine.Arrived;
                onScreen = engine.ScreenFresh(now) ? engine.Seen : -1;
            }

            // Both counts side by side, so a later disagreement can be traced
            // to the arrival that preceded it.
            if (parsed.Kind == ChatKind.Joined || parsed.Kind == ChatKind.Left)
                J(Journal.Party, (parsed.Kind == ChatKind.Joined ? "arrived " : "left ")
                    + parsed.Name + " arrived=" + arrivedNow + " screen="
                    + (onScreen >= 0 ? onScreen.ToString(CultureInfo.InvariantCulture) : "none"));

            // Composing and storing the line is a string build, a list append
            // and one short file append - no UI, no lock the UI thread holds,
            // so the watcher keeps its 300 ms rhythm.
            if (parsed.Kind == ChatKind.Whisper)
                LogDecision(parsed, acts, sent, slots, queued, read);
            else if (parsed.Kind == ChatKind.PartyFull && acts.Count > 0)
            {
                LogGameSaid("party full", "stop - the game refused an invite");
                J(Journal.Invite, InviteDetail(false, "the game said the party is full"));
            }

            for (int k = 0; k < acts.Count; k++) ApplyInviteAction(acts[k]);
        }

        private void PostInviteRefresh()
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action(RefreshInvitePanes)); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // Carry-over 1: Drain() hands out the names that were waiting for a
        // slot. Called after NewRound and whenever the cap is raised.
        private void DrainEngine()
        {
            List<InviteAction> acts;
            lock (engineLock)
            {
                if (engine == null) return;
                acts = engine.Drain(DateTime.UtcNow);
            }
            for (int i = 0; i < acts.Count; i++) ApplyInviteAction(acts[i]);
            RefreshInvitePanes();
        }

        // logs\decisions-YYYY-MM-DD.txt beside the exe. It holds strangers' chat,
        // so the folder is git-ignored and nothing from it goes into the repository.
        private static string DecisionLogDir
        {
            get
            {
                return System.IO.Path.Combine(
                    System.IO.Path.GetDirectoryName(Application.ExecutablePath), "logs");
            }
        }

        // ---- the journal --------------------------------------------------
        //
        // One line per thing seen or done, in logs\journal-YYYY-MM-DD.txt (see
        // Journal.cs). Called from the UI thread, the watcher, the classifier
        // pool and the Telegram threads alike, so it touches no control and no
        // clipboard - only a file - and it can not throw: a journal that took
        // the watcher down would cost the owner the whole session's log.
        // Neither secret may reach it, not even a piece of one.
        private void J(string kind, string detail)
        {
            try
            {
                string text = detail == null ? "" : detail;
                text = Scrub(text, tgToken);
                text = Scrub(text, apiKey);
                Journal.Append(DecisionLogDir, DateTime.Now, kind, text);
            }
            catch (Exception) { }
        }

        private static string Scrub(string text, string secret)
        {
            if (string.IsNullOrEmpty(secret) || secret.Length < 8) return text;
            return text.Replace(secret, "***");
        }

        // The detail shapes below are READ BACK by Journal.Summarize. A call site
        // that wrote another shape would make its count read zero with no error
        // anywhere, so every shape lives here, once, and the suite feeds each
        // one through the real summary.
        internal static string DecideDetail(string label, string src, bool failed,
                                            double sec, string action)
        {
            string l = string.IsNullOrEmpty(label) ? "?" : label.Replace(' ', '_');
            return "verdict=" + l
                + " src=" + src
                + " sec=" + (sec >= 0 ? sec.ToString("0.0", CultureInfo.InvariantCulture) : "-1")
                + (failed ? " failed=yes" : "")
                + " action=" + (action ?? "");
        }

        internal static string PartyFilledDetail(string span)
        {
            int n;
            if (!string.IsNullOrEmpty(span)
                && int.TryParse(span, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n >= 0)
                return "filled sec=" + n.ToString(CultureInfo.InvariantCulture);
            return "filled sec=-1";
        }

        // The disagreement that was reported twice: the screen says one number,
        // the people who walked into the zone say another.
        internal static bool Disagrees(int count, int arrived)
        {
            return count != arrived;
        }

        internal static string ScreenDetail(int row, int pitch, int count, int arrived,
                                            double sinceLastSec, bool fresh)
        {
            return "row=" + row.ToString(CultureInfo.InvariantCulture)
                + " pitch=" + pitch.ToString(CultureInfo.InvariantCulture)
                + " count=" + count.ToString(CultureInfo.InvariantCulture)
                + " arrived=" + arrived.ToString(CultureInfo.InvariantCulture)
                + " since_last=" + (sinceLastSec >= 0
                    ? sinceLastSec.ToString("0.0", CultureInfo.InvariantCulture) + "s" : "none")
                + " fresh=" + (fresh ? "yes" : "no")
                + (Disagrees(count, arrived) ? " disagree" : " agree");
        }

        // "fail" appears in the detail only when it did not go through.
        internal static string TgDetail(string what, bool ok, string error)
        {
            return ok ? what + " ok" : what + " failed: " + (error ?? "");
        }

        internal static string InviteDetail(bool sent, string who)
        {
            return sent ? "sent " + (who ?? "") : "refused: " + (who ?? "");
        }

        // ---- the pictures -------------------------------------------------
        //
        // A number in a log cannot settle whether the panel was read right; the
        // strip can. Kept on every Калибровать press and on a reading that
        // disagrees with the arrivals - twenty a day, and the refusal is
        // journaled, because a silent cap reads as "nothing went wrong".
        private readonly ShotBudget shotBudget = new ShotBudget();

        private bool KeepShot(string why, byte[] grey, int w, int h)
        {
            return KeepShotTo(DecisionLogDir, shotBudget, DateTime.Now, why, grey, w, h);
        }

        // Static and given its folder so the suite can drive it. Never throws:
        // the watcher calls it.
        internal static bool KeepShotTo(string dir, ShotBudget budget, DateTime when,
                                        string why, byte[] grey, int w, int h)
        {
            try
            {
                if (grey == null || w <= 0 || h <= 0 || grey.Length < w * h)
                {
                    Journal.Append(dir, when, Journal.Error, "shot not kept (" + why + "): no capture");
                    return false;
                }
                if (!budget.TryTake(when))
                {
                    Journal.Append(dir, when, Journal.App,
                        "shot refused (" + why + "): daily cap of " + ShotBudget.PerDay + " reached");
                    return false;
                }

                string name = Journal.ShotName(when);
                try
                {
                    string shots = Journal.ShotDir(dir);
                    Directory.CreateDirectory(shots);
                    WriteGreyPng(System.IO.Path.Combine(shots, name), grey, w, h);
                }
                catch (Exception ex)
                {
                    budget.GiveBack(when);
                    Journal.Append(dir, when, Journal.Error,
                        "shot not written (" + why + "): " + ex.Message);
                    return false;
                }
                Journal.Append(dir, when, Journal.Shot, name + " " + why);
                return true;
            }
            catch (Exception) { return false; }
        }

        private static void WriteGreyPng(string path, byte[] grey, int w, int h)
        {
            using (Bitmap bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            {
                System.Drawing.Imaging.BitmapData d = bmp.LockBits(new Rectangle(0, 0, w, h),
                    System.Drawing.Imaging.ImageLockMode.WriteOnly,
                    System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                try
                {
                    byte[] row = new byte[d.Stride];
                    for (int y = 0; y < h; y++)
                    {
                        for (int x = 0; x < w; x++)
                        {
                            byte v = grey[y * w + x];
                            row[x * 3] = v;
                            row[x * 3 + 1] = v;
                            row[x * 3 + 2] = v;
                        }
                        Marshal.Copy(row, 0, new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), d.Stride);
                    }
                }
                finally { bmp.UnlockBits(d); }
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        private static bool QueueHolds(InviteEngine e, string name)
        {
            if (e == null || string.IsNullOrEmpty(name)) return false;
            for (int i = 0; i < e.Queue.Count; i++)
                if (string.Equals(e.Queue[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // What the program did with this whisper, in the owner's words. Only the
        // actions carrying this sender's own name count: a drained invite for
        // somebody else rode along in the same batch and is not this decision.
        internal static string DescribeActions(ChatLine line, List<InviteAction> acts,
                                               int sent, int slots, bool queued)
        {
            List<string> parts = new List<string>();
            bool mine = false, stop = false;

            for (int i = 0; acts != null && i < acts.Count; i++)
            {
                InviteAction a = acts[i];
                if (a.Kind == ActionKind.StopCycle) { stop = true; continue; }
                if (!string.Equals(a.Name, line.Name, StringComparison.OrdinalIgnoreCase)) continue;

                mine = true;
                if (a.Kind == ActionKind.Invite)
                    parts.Add("invite " + sent + "/" + slots);
                else if (a.Kind == ActionKind.Say)
                    parts.Add(Classifier.IsCyrillic(line.Text) ? "answer ru" : "answer en");
                else if (a.Kind == ActionKind.NeedsAnswer)
                    parts.Add("needs answer");
            }

            if (!mine) parts.Add(queued ? "queued" : "ignore");
            if (stop) parts.Add("stop - party full");
            return string.Join(", ", parts.ToArray());
        }

        // A decision the game made rather than the classifier: no whisper, no
        // verdict, no gateway call to time. It belongs in the same feed,
        // because what he reads there is "why did it stop".
        private void LogGameSaid(string what, string action)
        {
            DateTime when = DateTime.Now;
            string rendered = decisions.Add(when, -1.0, false, false,
                "GAME", "", what, action);
            DecisionLog.Append(DecisionLogDir, when, rendered);

            // Telegram has its own line with its own outcome (TG), and the
            // invite-back feature is invites; everything else here is a
            // decision the game or the screen made.
            if (what == "telegram") { }
            else if (what == "invite-back") J(Journal.Invite, "back: " + action);
            else J(Journal.Decide, DecideDetail("GAME", "-", false, -1.0, what + ": " + action));
            // The watcher refreshes the panes once per batch of lines anyway.
        }

        private void LogDecision(ChatLine line, List<InviteAction> acts,
                                 int sent, int slots, bool queued, Reading read)
        {
            if (read == null) read = new Reading();
            DateTime when = DateTime.Now;      // wall clock: he reads it against his own
            // The context marker is in the action column on purpose: it is
            // the one place he reads per decision, and the columns either
            // side are pinned by their own tests.
            string what = DescribeActions(line, acts, sent, slots, queued);
            // The overlay's copy: the action before the marker goes on, the context as a number.
            feed.Decide(line.FeedId, read.Verdict.Label, read.Verdict.Topic, read.Gateway, read.Failed, what, read.Context);
            if (read.Context > 0) what += " [+" + read.Context + " ctx]";

            string rendered = decisions.Add(when, read.TookSec, read.Gateway, read.Failed,
                DecisionLog.LabelText(read.Verdict.Label, read.Verdict.Topic),
                line.Name, line.Text, what);

            // A folder that cannot be written is not a reason to stop inviting.
            DecisionLog.Append(DecisionLogDir, when, rendered);

            J(Journal.Decide, DecideDetail(
                DecisionLog.LabelText(read.Verdict.Label, read.Verdict.Topic),
                read.Gateway ? "gw" : "wl", read.Failed, read.TookSec, what));
        }

        private const int EM_LINESCROLL = 0x00B6;
        private const int EM_GETFIRSTVISIBLELINE = 0x00CE;

        private static int FirstVisibleLine(TextBox box)
        {
            if (box == null || !box.IsHandleCreated) return 0;
            return SendMessage(box.Handle, EM_GETFIRSTVISIBLELINE, 0, 0).ToInt32();
        }

        private static void ScrollLines(TextBox box, int lines)
        {
            if (box == null || !box.IsHandleCreated || lines == 0) return;
            SendMessage(box.Handle, EM_LINESCROLL, 0, lines);
        }

        private bool FollowingDecisions()
        {
            return chkFollow != null && !chkFollow.IsDisposed
                ? chkFollow.Checked : followDecisions;
        }

        // Newest line last, and no scrollbar to drag: park the caret at the end
        // so the pane shows the bottom of the log.
        private void ScrollDecisionsToEnd()
        {
            if (inpDecisions == null) return;
            inpDecisions.Inner.SelectionStart = inpDecisions.Inner.TextLength;
            inpDecisions.Inner.SelectionLength = 0;
            inpDecisions.Inner.ScrollToCaret();
        }

        private void RefreshDecisionPane()
        {
            if (inpDecisions == null || lblHealth == null) return;

            string text = decisions.Text;
            if (inpDecisions.Inner.Text != text)
            {
                if (FollowingDecisions())
                {
                    inpDecisions.Inner.Text = text;
                    ScrollDecisionsToEnd();
                }
                else
                {
                    // Assigning Text scrolls the box back to the top, which
                    // would throw him off the line he is reading. Remember
                    // which line was at the top and put it back there.
                    //
                    // ScrollToCaret is no good here: it scrolls the minimum
                    // needed, so if the caret is already on screen it does
                    // nothing and the view stays at the top. EM_LINESCROLL
                    // moves the view itself, by lines, which is exactly the
                    // thing being restored.
                    int first = FirstVisibleLine(inpDecisions.Inner);
                    inpDecisions.Inner.Text = text;
                    if (first > 0) ScrollLines(inpDecisions.Inner, first);
                }
            }

            double elapsed = -1.0;
            bool clockFull = false, clockOn = false;
            int seenNow = -1, arrivedNow = 0, slots = 0;
            bool full = false;
            lock (engineLock)
            {
                if (engine != null)
                {
                    elapsed = engine.Elapsed(DateTime.UtcNow);
                    clockFull = engine.FillSeconds >= 0;
                    clockOn = engine.ClockRunning;
                    // These are NOT the same number and must not be shown
                    // under the same word. The screen says how many are in
                    // the party right now. Arrived says how many walked into
                    // his zone this round: it only ever grows, it misses
                    // anyone invited by hand, and it misses anyone who joined
                    // while he was somewhere else. Labelled "party" it read
                    // "3/5" with nobody in the party at all.
                    seenNow = engine.ScreenFresh(DateTime.UtcNow) ? engine.Seen : -1;
                    arrivedNow = engine.Arrived;
                    slots = engine.Config.Slots;
                    full = engine.PartyFull;
                }
            }

            if (lblParty != null)
            {
                string party;
                if (slots <= 0) party = "";
                else if (full || (seenNow >= 0 && seenNow >= slots))
                    party = "ПАТИ ПОЛНАЯ";
                else if (seenNow >= 0)
                    party = "пати " + seenNow.ToString(CultureInfo.InvariantCulture)
                        + "/" + slots.ToString(CultureInfo.InvariantCulture);
                else if (arrivedNow > 0)
                    // Without a live reading, the only true word for it.
                    party = "зашло " + arrivedNow.ToString(CultureInfo.InvariantCulture);
                else party = "";
                if (lblParty.Text != party) lblParty.Text = party;
                Color want = full || (seenNow >= 0 && slots > 0 && seenNow >= slots)
                    ? Theme.P.Success : Theme.P.MutedForeground;
                if (lblParty.ForeColor != want) lblParty.ForeColor = want;
            }

            string health = RuHealth(decisions.Health(apiOn));
            if (lblHealth.Text != health) lblHealth.Text = health;

            if (lblFill != null)
            {
                string span = RuClock(DecisionLog.Clock(elapsed, clockFull, clockOn));
                if (lblFill.Text != span) lblFill.Text = span;
            }

            // The card's right-hand fields are measured, so they have to be
            // re-packed whenever one of them changes length.
            PackStatusCard(Ui.ContentW(ClientSize.Width, false));
        }

        // DecisionLog is the engine's own vocabulary and the log file's; the
        // interface speaks Russian, so the two words it hands up are mapped
        // here rather than in the engine, which the tests read directly.
        private static string RuHealth(string health)
        {
            if (health == "word list (gateway off)")
                return "решения по словам, шлюз выключен";
            if (health == "gateway on - no decisions yet")
                return "шлюз включён, решений ещё не было";
            if (health == "gateway unreachable - using the word list")
                return "шлюз не отвечает, решаю по словам";

            // "gateway ok - 1.3s avg - 2 errors"
            if (health.StartsWith("gateway ok - ", StringComparison.Ordinal))
            {
                string rest = health.Substring("gateway ok - ".Length);
                int cut = rest.IndexOf("s avg - ", StringComparison.Ordinal);
                if (cut > 0)
                {
                    string avg = rest.Substring(0, cut).Replace('.', ',');
                    string errs = rest.Substring(cut + "s avg - ".Length);
                    int n = 0;
                    int sp = errs.IndexOf(' ');
                    if (sp > 0) int.TryParse(errs.Substring(0, sp), NumberStyles.Integer,
                                             CultureInfo.InvariantCulture, out n);
                    return "шлюз отвечает, " + avg
                        + " с · ошибок "
                        + n.ToString(CultureInfo.InvariantCulture);
                }
            }
            return health;
        }

        private static string RuClock(string clock)
        {
            if (clock.StartsWith("party full in ", StringComparison.Ordinal))
                return "пати за " + clock.Substring("party full in ".Length);
            if (clock.StartsWith("running ", StringComparison.Ordinal))
                return "идёт " + clock.Substring("running ".Length);
            if (clock.StartsWith("stopped at ", StringComparison.Ordinal))
                return "остановлен " + clock.Substring("stopped at ".Length);
            return clock;
        }
        private void RefreshInvitePanes()
        {
            RefreshDecisionPane();

            if (inpQueue == null || lblCounters == null || inpPending == null) return;

            string queue, pending;
            int invited, arrived;
            bool full;
            lock (engineLock)
            {
                if (engine == null)
                {
                    queue = "";
                    pending = "";
                    invited = 0;
                    arrived = 0;
                    full = false;
                }
                else
                {
                    queue = string.Join("\r\n", engine.Queue.ToArray());
                    pending = string.Join("\r\n", engine.Pending.ToArray());
                    invited = engine.InvitesSent;
                    arrived = engine.Arrived;
                    full = engine.PartyFull;
                }
            }

            if (inpQueue.Inner.Text != queue) inpQueue.Inner.Text = queue;
            if (inpPending.Inner.Text != pending) inpPending.Inner.Text = pending;
            // The state the game put us in is the first thing he needs to see:
            // it explains why nothing is being invited and why the spam died.
            lblCounters.Text = "invited " + invited + ", arrived " + arrived
                + (full ? "  -  PARTY FULL, press START for the next one" : "");
        }

        // A working starting point: join the channel of the active slot, post its
        // message, then a follow-up line. Edit the text and the numbers to taste.
        private void FillMacroTemplate()
        {
            string tpl =
                "# one line = one chat message, the number after | is the pause after it\r\n"
                + "# tags: $ trade   # global   % party   & guild   @name whisper\r\n"
                + "%come on in|500\r\n"
                + "%still open|0";

            if (inpMacroSteps.Text.Trim().Length > 0 &&
                MessageBox.Show("Replace the lines in macro " + (activeMacro + 1) + "?",
                                "PoE Chat Macro", MessageBoxButtons.YesNo) != DialogResult.Yes)
                return;

            inpMacroSteps.Text = tpl;
            CurrentVariant().Steps = tpl;
            RefreshMacroChips();
            UpdateStatus("Template written into macro " + (activeMacro + 1) + ".");
        }

        private MacroVariant CurrentVariant()
        {
            MacroBind m = macros[activeMacro];
            return m.Variants[m.ActiveVariant];
        }

        private void SelectVariant(int which)
        {
            MacroBind m = macros[activeMacro];
            if (which < 0 || which >= m.Variants.Length) return;

            m.Variants[m.ActiveVariant].Steps = inpMacroSteps.Text;   // keep what was typed
            m.ActiveVariant = which;
            inpMacroSteps.Text = m.Variants[which].Steps;
            RefreshVariantButtons();
            RefreshMacroChips();
            RebindHotkeys();
            UpdateStatus("Macro " + (activeMacro + 1) + ": " + m.Variants[which].Name + " version.");
        }

        private void RefreshVariantButtons()
        {
            if (variantButtons == null) return;
            MacroBind m = macros[activeMacro];
            for (int v = 0; v < variantButtons.Length; v++)
            {
                bool on = v == m.ActiveVariant;
                bool filled = m.Variants[v].Steps.Trim().Length > 0;
                variantButtons[v].Variant = on ? ShadVariant.Primary
                                              : (filled ? ShadVariant.Outline : ShadVariant.Ghost);
                variantButtons[v].Invalidate();
            }
        }

        private void SelectMacro(int slot)
        {
            if (macros == null || slot < 0 || slot >= macros.Length) return;
            activeMacro = slot;
            inpMacroName.Inner.Text = macros[slot].Name;
            inpMacroSteps.Text = CurrentVariant().Steps;
            hkMacro.Key = (Keys)macros[slot].Key;
            RefreshVariantButtons();
            RefreshMacroChips();
            UpdateStatus("Macro " + (slot + 1) + " selected.");
        }

        private void RefreshMacroChips()
        {
            if (macroChips == null) return;
            for (int i = 0; i < macroChips.Length; i++)
            {
                bool filled = false;
                foreach (MacroVariant v in macros[i].Variants)
                    if (v.Steps.Trim().Length > 0) { filled = true; break; }
                macroChips[i].Variant = i == activeMacro
                    ? ShadVariant.Primary
                    : (filled ? ShadVariant.Outline : ShadVariant.Ghost);

                string name = macros[i].Name.Trim();
                macroChips[i].Text = name.Length > 0
                    ? name
                    : (i + 1).ToString(CultureInfo.InvariantCulture);
                macroChips[i].Invalidate();
            }
        }

        // A macro is a one-shot sequence: it does not touch the channel number,
        // the counter or the pool - only the lines you wrote, with your delays.
        private void RunMacro(int index)
        {
            if (macros == null || index < 0 || index >= macros.Length) return;
            if (worker != null && worker.IsAlive)
            {
                UpdateStatus("Busy - stop the current run first.");
                return;
            }

            MacroBind mb = macros[index];
            List<Step> st = ParseSteps(mb.Variants[mb.ActiveVariant].Steps);
            if (st.Count == 0)
            {
                UpdateStatus("Macro " + (index + 1) + " has no lines.");
                return;
            }

            pendingMacro = st;
            StashClipboard();
            workerRunning = true;
            running = true;
            btnStart.Enabled = false;
            btnStop.Enabled = true;

            worker = new Thread(MacroWorker);
            worker.IsBackground = true;
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();

            string label = macros[index].Name.Trim();
            UpdateStatus("Macro " + (label.Length > 0 ? label : (index + 1).ToString(CultureInfo.InvariantCulture)) + " running.");
        }

        private void MacroWorker()
        {
            try
            {
                RunCfg c = Snapshot();
                List<Step> st = pendingMacro;
                if (c == null || st == null) { PostStop(null); return; }

                for (int i = 0; i < st.Count && workerRunning; i++)
                {
                    if (PoeInput.PanicKeyDown()) { runOn = false; PostStop("Panic key pressed."); return; }

                    if (!GameFocused(c))
                    {
                        Post("Waiting for '" + c.WindowTitle + "'");
                        if (!SleepUnlessStopped(300)) break;
                        i--;                       // retry the same line once the game is back
                        continue;
                    }

                    string text = Expand(st[i].Text, c);
                    SendChatLine(text, c);
                    sentTotal++;
                    Post(text);

                    if (!SleepUnlessStopped(st[i].Delay + Jitter(c))) break;
                }
                PostStop(null);
            }
            catch (Exception ex)
            {
                J(Journal.Error, "macro failed: " + ex);
                PostStop("Macro failed: " + ex.Message);
            }
        }

        private ShadNumeric AddRow(Panel pg, string label, ref int y, int min, int max, int val, int step)
        {
            pg.Controls.Add(Ui.Text(label, AdvPadX, y + 6, AdvColX - AdvPadX - 8, true));
            var n = new ShadNumeric
            {
                Location = new Point(AdvColX, y),
                Width = 140,
                Minimum = min,
                Maximum = max,
                Step = step
            };
            n.Value = val;
            pg.Controls.Add(n);
            y += AdvRowStep;
            return n;
        }

        private ShadCheck AddCheck(Panel pg, string label, ref int y, bool value)
        {
            var c = new ShadCheck
            {
                Text = label,
                Location = new Point(AdvPadX, y),
                Size = new Size(ClientSize.Width - 32, 22),
                Checked = value
            };
            pg.Controls.Add(c);
            y += AdvCheckStep;
            return c;
        }

        private void ToggleTheme()
        {
            runOn = false;
            StopMacro();
            Settings snapshot = CaptureSettings();
            darkTheme = !darkTheme;
            snapshot.DarkTheme = darkTheme;
            Theme.P = darkTheme ? Palette.Dark() : Palette.Light();
            Theme.ApplyWindowChrome(this, darkTheme);
            BuildUi(snapshot);
            Invalidate(true);
        }

        // ----------------------------------------------------------- engine

        // The window is resizable, so the Basic tab reflows: fixed blocks keep their
        // height and the message box absorbs whatever vertical slack is left.
        private const int AdvancedContentHeight = 1010;

        [DllImport("user32.dll")] private static extern bool ReleaseCapture();
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
        private const int WM_NCLBUTTONDOWN = 0x00A1;

        private Control gripRight, gripBottom, gripLeft, gripCorner;

        // The pages cover the client area edge to edge, so WM_NCHITTEST on the form
        // never sees the pointer - a child window gets it instead and the frame is
        // unreachable. These thin strips sit on top of everything and hand the drag
        // straight to the window manager.
        private Control MakeGrip(Cursor cursor, int hitCode)
        {
            var strip = new Control { Cursor = cursor, BackColor = Theme.P.Background, TabStop = false };
            strip.MouseDown += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                ReleaseCapture();
                SendMessage(Handle, WM_NCLBUTTONDOWN, hitCode, 0);
            };
            Controls.Add(strip);
            strip.BringToFront();
            return strip;
        }

        private void BuildGrips()
        {
            gripRight = MakeGrip(Cursors.SizeWE, HTRIGHT);
            gripLeft = MakeGrip(Cursors.SizeWE, HTLEFT);
            gripBottom = MakeGrip(Cursors.SizeNS, HTBOTTOM);
            gripCorner = MakeGrip(Cursors.SizeNWSE, HTBOTTOMRIGHT);
        }

        private void LayoutGrips()
        {
            if (gripRight == null) return;
            int w = ClientSize.Width, h = ClientSize.Height;
            const int g = GripSize;

            gripLeft.SetBounds(0, 104, g, Math.Max(0, h - 104 - g));
            gripRight.SetBounds(w - g, 104, g, Math.Max(0, h - 104 - g));
            gripBottom.SetBounds(0, h - g, Math.Max(0, w - 14), g);
            gripCorner.SetBounds(w - 14, h - 14, 14, 14);

            gripLeft.BringToFront();
            gripRight.BringToFront();
            gripBottom.BringToFront();
            gripCorner.BringToFront();
        }

        // ---- rule 13, made mechanical (docs/FRONTEND.md) -------------------
        // "No control's width is derived from ClientSize at build time." The
        // rule was there; the code froze a width anyway, on every page, and a
        // window narrower than the constructor assumed packed Lock, Delete and
        // Clear off their own right edge. So a control that depends on the
        // window width now records HOW it depends, once, and LayoutElastic
        // re-applies that against the RUNNING client width.
        private enum Fit
        {
            Wide,        // full-bleed from its own left to the content right edge
            PackRight,   // keeps its width, flush to the content right edge
            LeftOf,      // keeps its width, sits a gap left of another control
            FillTo,      // grows up to a gap before another control
            InParent     // full-bleed inside its own parent, minus the card padding
        }

        private sealed class Elastic
        {
            public Control C;
            public Fit How;
            public Control Other;
            public int Gap;
            public int MinW;
        }

        private readonly List<Elastic> elastics = new List<Elastic>();

        private void Fits(Control c, Fit how) { Fits(c, how, null, 0, 0); }

        private void Fits(Control c, Fit how, Control other, int gap, int minW)
        {
            elastics.Add(new Elastic { C = c, How = how, Other = other, Gap = gap, MinW = minW });
        }

        // Registered right-to-left, applied in the same order, so a control
        // that fills up to another one reads a Left that is already correct.
        private void LayoutElastic(int pw)
        {
            for (int i = 0; i < elastics.Count; i++)
            {
                Elastic e = elastics[i];
                Control c = e.C;
                if (c == null || c.IsDisposed || c.Parent == null) continue;

                if (e.How == Fit.InParent)
                {
                    c.Width = Math.Max(e.MinW, c.Parent.Width - Ui.CardPad - c.Left);
                    continue;
                }

                bool scrolling = c.Parent == pageAdvanced || c.Parent == pageInvites;
                int right = Ui.PageX + Ui.ContentW(pw, scrolling);
                switch (e.How)
                {
                    case Fit.Wide:
                        c.Width = Math.Max(e.MinW, right - c.Left);
                        break;
                    case Fit.PackRight:
                        c.Left = Math.Max(Ui.PageX, right - c.Width);
                        break;
                    case Fit.LeftOf:
                        if (e.Other != null)
                            c.Left = Math.Max(Ui.PageX, e.Other.Left - e.Gap - c.Width);
                        break;
                    case Fit.FillTo:
                        if (e.Other != null)
                            c.Width = Math.Max(e.MinW, e.Other.Left - e.Gap - c.Left);
                        break;
                }
            }
        }

        private void LayoutPages()
        {
            if (pageBasic == null) return;

            int pw = ClientSize.Width;
            int ph = Ui.ContentBudget(ClientSize.Height);
            pageBasic.SetBounds(0, 104, pw, ph);
            pageAdvanced.SetBounds(0, 104, pw, ph);
            pageMacros.SetBounds(0, 104, pw, ph);
            pageInvites.SetBounds(0, 104, pw, ph);

            // Content taller than the window scrolls instead of being cut off.
            LayoutBasic(pw, ph);
            LayoutAdvanced(pw);
            LayoutElastic(pw);

            // The two bars measure the page they own rather than trusting a
            // constant: a row added to a page used to make its last sections
            // unreachable until someone remembered to bump a number.
            if (advScroll != null)
            {
                advScroll.BringToFront();
                advScroll.AfterLayoutMeasured(PageBottomGutter);
            }
            if (invScroll != null)
            {
                invScroll.BringToFront();
                invScroll.AfterLayoutMeasured(PageBottomGutter);
            }
        }

        private void LayoutBasic(int pw, int ph)
        {
            if (inpMessage == null || statusCard == null) return;

            int contentW = Ui.ContentW(pw, false);

            // Everything full-bleed follows the window; the vertical rhythm is
            // fixed by the steps in Ui and is never recomputed here.
            for (int i = 0; i < basicWide.Count; i++)
            {
                Control c = basicWide[i];
                if (c == null || c.IsDisposed) continue;
                // Full-bleed means "to the content right edge", which for a
                // description indented under its checkbox is NOT the whole
                // column: they were all given contentW and hung 26 px over.
                c.Width = Math.Max(1, contentW - (c.Left - Ui.PageX));
            }

            RefreshChips();
            PackNameRow(contentW, inpName.Top);

            int colW = Ui.ColW(contentW);
            int colRightX = Ui.ColRightX(contentW);
            int colRightW = Ui.ColRightW(contentW);
            lblMaxCap.SetBounds(Ui.PageX, lblMaxCap.Top, colW, Ui.LineH);
            lblStartCap.SetBounds(colRightX, lblStartCap.Top, colRightW, Ui.LineH);
            numMaxTrade.SetBounds(Ui.PageX, numMaxTrade.Top, colW, Theme.ControlHeight);
            numTradeStart.SetBounds(colRightX, numTradeStart.Top, colRightW, Theme.ControlHeight);

            // The one primary is packed to the right edge; the other three keep
            // the places Ui.ButtonRow gave them.
            btnSave.Location = new Point(Ui.PageX + contentW - btnSave.Width, btnSave.Top);

            PackStatusCard(contentW);

            if (chkFollow != null)
                chkFollow.Left = Ui.PageX + contentW - chkFollow.Width;

            if (inpDecisions != null)
                inpDecisions.SetBounds(Ui.PageX, inpDecisions.Top, contentW,
                    Ui.FillPaneHeight(inpDecisions.Top, ph));
        }

        private void LayoutAdvanced(int pw)
        {
            if (inpSteps == null) return;
            int w = Ui.ContentW(pw, true);
            inpSteps.Width = w;
            foreach (Control c in pageAdvanced.Controls)
            {
                if (c.Left != Ui.PageX) continue;
                // A section hairline is a 1 px panel; it was built against the
                // constructor's width and stuck out of every narrower window.
                var rule = c as Panel;
                if (rule != null && rule.Height == 1) { rule.Width = w; continue; }
                // A control sized to the whole column - a description, or a
                // switch whose hit box spans the row - is re-sized to the
                // column the window actually has. A text-sized one (FitCheck,
                // a caption) is left alone: shrinking it would cut the words.
                if (c.Width > 400 && (c is Label || c is ShadCheck)) c.Width = w;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutPages();
        }

        // ---- setting profiles ----

        private void RefreshProfiles()
        {
            if (selProfile == null) return;
            suppressProfileEvents = true;
            try
            {
                selProfile.SetItems(ProfileStore.List());
                selProfile.SelectedItem = currentProfile;
            }
            finally { suppressProfileEvents = false; }
        }

        private void SaveProfile()
        {
            string name = ProfileStore.Sanitise(inpProfileName.Text);
            if (name.Length == 0) name = ProfileStore.Sanitise(selProfile.SelectedItem);
            if (name.Length == 0)
            {
                UpdateStatus("Type a profile name first.");
                return;
            }
            try
            {
                currentProfile = name;
                ProfileStore.Save(name, CaptureSettings());
                RefreshProfiles();
                UpdateStatus("Profile \"" + name + "\" saved.");
            }
            catch (Exception ex)
            {
                J(Journal.Error, "could not save profile: " + ex.Message);
                UpdateStatus("Could not save profile: " + ex.Message);
            }
        }

        private void LoadProfile(string name)
        {
            if (suppressProfileEvents) return;
            name = ProfileStore.Sanitise(name);
            if (name.Length == 0 || name == currentProfile) return;

            Settings s;
            try { s = ProfileStore.Load(name); }
            catch (Exception ex)
            {
                J(Journal.Error, "profile unreadable: " + ex.Message);
                UpdateStatus("Profile unreadable: " + ex.Message);
                return;
            }
            if (s == null) { UpdateStatus("Profile \"" + name + "\" not found."); return; }

            runOn = false;
            StopMacro("Загружаю профиль");

            currentProfile = name;
            presets = s.Presets;
            macros = s.Macros;
            activePreset = s.ActivePreset;
            darkTheme = s.DarkTheme;
            Theme.P = darkTheme ? Palette.Dark() : Palette.Light();
            Theme.ApplyWindowChrome(this, darkTheme);
            TopMost = s.AlwaysOnTop;

            suppressProfileEvents = true;
            try { BuildUi(s); }
            finally { suppressProfileEvents = false; }

            RebindHotkeys();
            UpdateStatus("Profile \"" + name + "\" loaded.");
        }

        private void DeleteProfile()
        {
            string name = ProfileStore.Sanitise(selProfile.SelectedItem);
            if (name.Length == 0) name = ProfileStore.Sanitise(inpProfileName.Text);
            if (name.Length == 0 || !ProfileStore.Exists(name))
            {
                UpdateStatus("Pick an existing profile to delete.");
                return;
            }
            if (MessageBox.Show("Delete profile \"" + name + "\"?", "PoE Chat Macro",
                                MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            try
            {
                ProfileStore.Delete(name);
                if (string.Equals(currentProfile, name, StringComparison.OrdinalIgnoreCase)) currentProfile = "";
                RefreshProfiles();
                UpdateStatus("Profile \"" + name + "\" deleted.");
            }
            catch (Exception ex)
            {
                J(Journal.Error, "could not delete profile: " + ex.Message);
                UpdateStatus("Could not delete profile: " + ex.Message);
            }
        }

        private void RebindHotkeys()
        {
            if (!IsHandleCreated) return;

            UnregisterHotKey(Handle, HK_START);
            UnregisterHotKey(Handle, HK_STOP);
            for (int i = 0; i < Settings.MacroCount; i++) UnregisterHotKey(Handle, HK_MACRO_BASE + i);

            Keys ks = hkStart != null ? hkStart.Key : Keys.F8;
            Keys kp = hkStop != null ? hkStop.Key : Keys.F9;

            bool a = ks != Keys.None &&
                RegisterHotKey(Handle, HK_START, HotkeyBox.ModifiersOf(ks), HotkeyBox.VirtualKeyOf(ks));
            bool b = kp != Keys.None &&
                RegisterHotKey(Handle, HK_STOP, HotkeyBox.ModifiersOf(kp), HotkeyBox.VirtualKeyOf(kp));

            int bound = 0, refused = 0;
            if (macros != null)
            {
                for (int i = 0; i < macros.Length && i < Settings.MacroCount; i++)
                {
                    Keys k = (Keys)macros[i].Key;
                    if (k == Keys.None) continue;
                    if (RegisterHotKey(Handle, HK_MACRO_BASE + i, HotkeyBox.ModifiersOf(k), HotkeyBox.VirtualKeyOf(k)))
                        bound++;
                    else
                        refused++;
                }
            }

            string names = HotkeyBox.KeyName(ks) + " / " + HotkeyBox.KeyName(kp);
            string extra = bound > 0 ? "  · макросов " + bound : "";
            if (refused > 0) extra += "  · занято чужими: " + refused;
            UpdateStatus(a && b
                ? "горячие клавиши " + names + " работают" + extra
                : names + " заняты другой программой — выбери другие клавиши на вкладке «Дополнительно»" + extra);
        }

        private string CurrentMessage()
        {
            return presets[activePreset].Text;
        }

        private void SelectPreset(int slot)
        {
            if (slot < 0 || slot >= presets.Length) return;
            activePreset = slot;
            inpMessage.Text = presets[slot].Text;
            inpName.Inner.Text = presets[slot].Name;
            if (inpCommand != null) inpCommand.Text = presets[slot].Command;
            if (inpLang != null) inpLang.Text = presets[slot].Language;
            RefreshChips();
            RefreshMacroChips();
            RefreshTiming();
            UpdateStatus("Слот " + (slot + 1) + " выбран.");
        }

        // The lock freezes the whole interface except Start/Stop (and the title bar,
        // so the window can still be closed). Hotkeys keep working - they are
        // registered with the OS, not with these controls.
        private void ApplyLock()
        {
            if (btnLock == null) return;

            foreach (Control c in Controls)
            {
                if (c == btnLock) continue;
                if (c is ShadTitleBar) continue;
                if (c == pageBasic || c == pageAdvanced || c == pageMacros || c == pageInvites)
                { LockPage((Panel)c); continue; }
                c.Enabled = !uiLocked;
            }

            btnLock.Text = uiLocked ? "Locked" : "Lock";
            btnLock.Variant = uiLocked ? ShadVariant.Destructive : ShadVariant.Outline;
            btnLock.Invalidate();
        }

        private void LockPage(Panel page)
        {
            foreach (Control c in page.Controls)
            {
                if (c == btnStart) { c.Enabled = true; continue; }
                if (c == btnStop) { c.Enabled = running; continue; }
                if (c is ShadCard) { c.Enabled = true; continue; }   // status read-out
                // The decision log is the thing he locks the UI to watch.
                if (c == inpDecisions) { c.Enabled = true; continue; }
                if (c == helpDecisions) { c.Enabled = true; continue; }
                c.Enabled = !uiLocked;
            }
        }

        // What one pass actually costs, from the same numbers the worker uses.
        // Jitter is random 0..N per wait, so its mean N/2 is what gets counted.
        private int EstimateSendMs(string text)
        {
            int ms = numOpenDelay.Value + numPreSend.Value + numJitter.Value;  // two jitter draws
            if (chkClipboard.Checked) ms += 160;        // 40 before Ctrl+V, 120 clipboard window
            else ms += numCharDelay.Value * Math.Max(1, text.Length);
            if (chkClose.Checked) ms += 60;
            return ms;
        }

        private static string FormatSpan(double ms)
        {
            double sec = ms / 1000.0;
            if (sec < 60) return sec.ToString("0.0", CultureInfo.InvariantCulture) + " с";
            int min = (int)(sec / 60);
            double rest = sec - min * 60;
            return min + " мин " + rest.ToString("0", CultureInfo.InvariantCulture) + " с";
        }

        private void RefreshTiming()
        {
            if (lblTiming == null || inpSteps == null || numCycle == null) return;

            List<Step> st = ParseSteps(inpSteps.Text);
            if (st.Count == 0) { lblTiming.Text = "шагов нет - считать нечего."; return; }

            // The engine replaces the LAST step's own delay with the channel gap,
            // so one lap on its own does not include that gap.
            string msg = CurrentMessage();
            int lap = 0;
            for (int i = 0; i < st.Count; i++)
            {
                lap += EstimateSendMs(st[i].Text.Replace("{msg}", msg));
                if (i < st.Count - 1) lap += st[i].Delay + numJitter.Value / 2;
            }

            int gap = numCycle.Value + numJitter.Value / 2;
            double ten = 10.0 * lap + 9.0 * gap;   // nine gaps sit between ten laps

            lblTiming.Text = string.Format(CultureInfo.InvariantCulture,
                "1 круг   ~ {0}   (без паузы между каналами){1}10 кругов ~ {2}   (плюс 9 пауз по {3})",
                FormatSpan(lap), "\r\n", FormatSpan(ten), FormatSpan(gap));
        }
        private void RefreshChips()
        {
            if (chips == null) return;

            int contentW = Ui.ContentW(ClientSize.Width, false);
            string[] caps = new string[chips.Length];
            for (int i = 0; i < chips.Length; i++)
            {
                string name = presets[i].Name.Trim();
                // A nameless slot reads as its number. A bare digit does not
                // read as a thing you can write into.
                caps[i] = name.Length > 0
                    ? name
                    : "Slot " + (i + 1).ToString(CultureInfo.InvariantCulture);
            }

            // Chips never wrap and the pitch is fixed, so a name too long for
            // the row is shortened ON SCREEN. The stored name is untouched.
            for (int guard = 0; guard < 400 && ChipRowWidth(caps) > contentW; guard++)
            {
                int widest = 0;
                for (int i = 1; i < caps.Length; i++)
                    if (Ui.ChipW(caps[i]) > Ui.ChipW(caps[widest])) widest = i;
                string cut = Shorten(caps[widest]);
                if (cut == caps[widest]) break;
                caps[widest] = cut;
            }

            int x = Ui.PageX;
            for (int i = 0; i < chips.Length; i++)
            {
                bool filled = presets[i].Text.Trim().Length > 0;
                bool active = i == activePreset;

                // The selected chip is a raised surface, not the accent: the
                // page's one accent is the Save button.
                chips[i].Variant = active
                    ? ShadVariant.Secondary
                    : (filled ? ShadVariant.Outline : ShadVariant.Ghost);

                chips[i].Text = caps[i];
                chips[i].Visible = true;
                chips[i].SetBounds(x, BasicChipsY, Ui.ChipW(caps[i]), Ui.ChipH);
                x = chips[i].Right + Ui.Gap4;
                chips[i].Invalidate();
            }
        }

        private static int ChipRowWidth(string[] caps)
        {
            int total = 0;
            for (int i = 0; i < caps.Length; i++)
            {
                if (i > 0) total += Ui.Gap4;
                total += Ui.ChipW(caps[i]);
            }
            return total;
        }

        private static string Shorten(string s)
        {
            if (s.Length <= 2) return s;
            int cut = s[s.Length - 1] == '…' ? s.Length - 2 : s.Length - 1;
            return s.Substring(0, cut) + "…";
        }

        private void DuplicatePreset()
        {
            int free = -1;
            for (int i = 0; i < presets.Length; i++)
                if (presets[i].Text.Trim().Length == 0) { free = i; break; }

            if (free < 0) { UpdateStatus("Все слоты заняты — очисти один."); return; }

            presets[free].Text = presets[activePreset].Text;
            string n = presets[activePreset].Name.Trim();
            presets[free].Name = n.Length > 0 ? n + " copy" : "";
            SelectPreset(free);
            UpdateStatus("Скопировано в слот " + (free + 1) + ".");
        }

        // Advances to the next filled slot; stays put if this is the only one.
        private void AdvancePool()
        {
            for (int step = 1; step <= presets.Length; step++)
            {
                int i = (activePreset + step) % presets.Length;
                if (presets[i].Text.Trim().Length > 0) { SelectPreset(i); return; }
            }
        }

        private void UpdateStatus(string extra)
        {
            if (extra != null && extra.Length > 0) pendingStatus = extra;
            if (lblState == null) return;

            // A state, not a sentence, and the fields read the way he says
            // them out loud. The separator is the one the status card uses.
            string state = running
                ? "РАБОТАЕТ"
                : (chkManual != null && chkManual.Checked
                    ? "ПО КНОПКЕ"
                    : "ОЖИДАНИЕ");
            lblState.Text = string.Format(CultureInfo.InvariantCulture,
                "{0} · канал {1} · n {2} · кругов {3} · отправлено {4}",
                state, tradeNum, counter, cyclesDone, sentTotal);
            lblState.ForeColor = running ? Theme.P.Success : Theme.P.Foreground;
            lblDetail.Text = pendingStatus;
            PackStatusCard(Ui.ContentW(ClientSize.Width, false));
        }

        private static List<Step> ParseSteps(string text)
        {
            var list = new List<Step>();
            foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("#", StringComparison.Ordinal)) continue;

                int delay = 1000;
                string body = l;
                int idx = l.LastIndexOf('|');
                if (idx >= 0)
                {
                    int n;
                    if (int.TryParse(l.Substring(idx + 1).Trim(), NumberStyles.Integer,
                                     CultureInfo.InvariantCulture, out n))
                    {
                        body = l.Substring(0, idx);
                        delay = Math.Max(0, n);
                    }
                }
                if (body.Length == 0) continue;
                list.Add(new Step { Text = body, Delay = delay });
            }
            return list;
        }

        // ---- sending runs on its own thread ----
        //
        // Every send sleeps for roughly half a second (open chat, paste, send).
        // On the UI thread that froze the window, so delays could not be edited
        // while the macro ran. The worker owns the sleeping; the UI only reads
        // controls when the worker asks for a fresh snapshot, which is cheap.

        private sealed class RunCfg
        {
            public List<Step> Steps;
            public int MaxTrade, TradeStart, CycleDelay, JitterMs, OpenDelay, PreSend, CharDelay, CounterStep;
            public bool UseClipboard, ClearFirst, CloseAfter, OnlyFocused, Rotate;
            public string WindowTitle, Tag, Cmd, Lang, Msg;
            public double Price;
        }

        // Called from the worker; hops to the UI thread to read the controls.
        private RunCfg Snapshot()
        {
            if (InvokeRequired)
            {
                try { return (RunCfg)Invoke(new Func<RunCfg>(Snapshot)); }
                catch (ObjectDisposedException) { return null; }
                catch (InvalidOperationException) { return null; }
            }
            if (IsDisposed || inpSteps == null) return null;

            return new RunCfg
            {
                Steps = ParseSteps(inpSteps.Text),
                MaxTrade = numMaxTrade.Value,
                TradeStart = numTradeStart.Value,
                CycleDelay = numCycle.Value,
                JitterMs = numJitter.Value,
                OpenDelay = numOpenDelay.Value,
                PreSend = numPreSend.Value,
                CharDelay = numCharDelay.Value,
                CounterStep = numCounterStep.Value,
                UseClipboard = chkClipboard.Checked,
                ClearFirst = chkClear.Checked,
                CloseAfter = chkClose.Checked,
                OnlyFocused = chkFocus.Checked,
                Rotate = chkRotate.Checked,
                WindowTitle = inpWindow.Text.Trim(),
                Tag = inpTag.Text.Trim(),
                Cmd = presets[activePreset].Command.Trim(),
                Lang = presets[activePreset].Language.Trim(),
                Msg = CurrentMessage().Replace("\r\n", " ").Replace("\n", " ").Trim(),
                Price = askPriceDiv
            };
        }

        private void Post(string text)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action<string>(UpdateStatus), text); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // ResumeCycle is raised on the watcher thread, and ResumeMacro writes
        // the status labels and takes the clipboard - both of which belong to
        // the UI thread. Done directly it threw, the watcher's catch set
        // watcherRunning = false, and the log stopped being read for the rest
        // of the session. StopMacro has always hopped; this is its twin.
        private void PostResume(string reason)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action<string>(ResumeMacro), reason); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void PostStop(string reason)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action<string>(StopMacro), reason); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // The price written in the advert, in divines, or -1 when it names no
        // price at all. Deliberately the same shapes the classifier accepts
        // from a buyer ("4d", "4 div", "4 дива"), so the advert and the haggle
        // check read a price the same way.
        internal static double AdvertPrice(string advert)
        {
            if (string.IsNullOrEmpty(advert)) return -1.0;
            string low = advert.ToLowerInvariant();
            int i = 0;
            while (i < low.Length)
            {
                if (!char.IsDigit(low[i])) { i++; continue; }
                int start = i;
                while (i < low.Length && char.IsDigit(low[i])) i++;
                double n;
                if (!double.TryParse(low.Substring(start, i - start),
                        NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                    continue;
                while (i < low.Length && low[i] == ' ') i++;
                int w = i;
                while (i < low.Length && char.IsLetter(low[i])) i++;
                string unit = low.Substring(w, i - w);
                if (unit == "d" || unit == "\u0434" || unit.StartsWith("\u0434\u0438\u0432") || unit.StartsWith("div"))
                    return n;
            }
            return -1.0;
        }

        // Says so when the advert and the Asking price field name different
        // numbers. Silence here is what let the program treat a div less than
        // he charges as the full price, every round, with nothing to see.
        internal static string PriceWarning(string advert, double asking)
        {
            if (advert != null && advert.Contains("{price}")) return "";
            double adv = AdvertPrice(advert);
            if (adv < 0.0 || asking <= 0.0) return "";
            if (Math.Abs(adv - asking) < 0.001) return "";
            return "\u0412 \u043e\u0431\u044a\u044f\u0432\u043b\u0435\u043d\u0438\u0438 \u0446\u0435\u043d\u0430 " + PriceText(adv)
                 + ", \u0430 \u0432 \u043f\u043e\u043b\u0435 Asking price - " + PriceText(asking)
                 + ". \u0422\u043e\u0440\u0433 \u0441\u0447\u0438\u0442\u0430\u0435\u0442\u0441\u044f \u043e\u0442 " + PriceText(asking)
                 + " - \u043f\u043e\u0441\u0442\u0430\u0432\u044c {price} \u0432 \u043e\u0431\u044a\u044f\u0432\u043b\u0435\u043d\u0438\u0435 \u0438\u043b\u0438 \u043f\u043e\u043f\u0440\u0430\u0432\u044c \u043f\u043e\u043b\u0435.";
        }

        // "4", not "4.0", and "3.5" when he really does charge halves.
        internal static string PriceText(double div)
        {
            if (div <= 0.0) return "";
            if (Math.Abs(div - Math.Round(div)) < 0.001)
                return ((int)Math.Round(div)).ToString(CultureInfo.InvariantCulture);
            return div.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private int Jitter(RunCfg c)
        {
            return c.JitterMs <= 0 ? 0 : rng.Next(0, c.JitterMs + 1);
        }

        private string Expand(string t, RunCfg c)
        {
            // Literal replacements only - the payload is never treated as a pattern.
            t = t.Replace("{cmd}", c.Cmd);
            t = t.Replace("{lang}", c.Lang);
            t = t.Replace("{tag}", c.Tag);
            t = t.Replace("{msg}", c.Msg);
            // After {msg} on purpose: the price is usually typed inside the
            // advert, not in the step. The point is that the number he charges
            // lives in ONE place - the Asking price field - so the advert and
            // the haggle check can no longer drift apart, which is how the
            // program came to treat 3 div as full price while he charged 4.
            t = t.Replace("{price}", PriceText(c.Price));
            t = t.Replace("{t}", tradeNum.ToString(CultureInfo.InvariantCulture));
            t = t.Replace("{n}", counter.ToString(CultureInfo.InvariantCulture));
            t = t.Replace("{max}", c.MaxTrade.ToString(CultureInfo.InvariantCulture));
            // An empty {lang} would otherwise leave "/trade 1 " with a trailing space.
            while (t.Contains("  ")) t = t.Replace("  ", " ");
            return t.Trim();
        }

        private void SendChatLine(string text, RunCfg c)
        {
            PoeInput.ReleaseModifiers();
            PoeInput.Tap(PoeInput.SC_ENTER);                   // open chat
            Thread.Sleep(c.OpenDelay + Jitter(c));

            if (c.ClearFirst) PoeInput.CtrlTap(PoeInput.SC_A);

            // Ctrl+V is asynchronous: the game reads the clipboard whenever it gets
            // round to processing the keystroke. The old code restored the previous
            // contents 120 ms later, which races that read - a stuttering client
            // then pastes what was there before, and a Path of Building code once
            // went into trade chat that way.
            //
            // So the clipboard is borrowed for the whole run, not per line: saved
            // once in StashClipboard() at start, given back once in RestoreClipboard()
            // at stop. Per line this costs nothing, and nothing can race it.
            bool pasted = false;

            if (c.UseClipboard && TrySetClipboard(text))
            {
                PoeInput.CtrlTap(PoeInput.SC_V);
                pasted = true;
            }

            if (!pasted)
            {
                // Only when the clipboard could not be proved to hold our own line.
                // Slower, but it can never publish somebody else's clipboard.
                PoeInput.TypeText(text, c.CharDelay);
            }

            Thread.Sleep(c.PreSend + Jitter(c));
            PoeInput.Tap(PoeInput.SC_ENTER);                   // send

            if (c.CloseAfter)
            {
                Thread.Sleep(60);
                PoeInput.Tap(PoeInput.SC_ESC);
            }
        }

        // The owner's clipboard, borrowed for the duration of a run.
        private string clipboardStash;
        private bool clipboardBorrowed;

        internal void StashClipboard()
        {
            if (clipboardBorrowed) return;
            clipboardStash = null;
            try { if (Clipboard.ContainsText()) clipboardStash = Clipboard.GetText(); }
            catch { /* owned by another process; nothing to give back */ }
            clipboardBorrowed = true;
        }

        internal void RestoreClipboard()
        {
            if (!clipboardBorrowed) return;
            clipboardBorrowed = false;
            if (clipboardStash == null) return;
            try { Clipboard.SetText(clipboardStash); }
            catch { /* best effort */ }
            clipboardStash = null;
        }

        // Puts text on the clipboard and reads it back to be sure it took. The
        // clipboard is a shared, lockable resource: another process can own it,
        // and SetText can throw or quietly lose. Returns false when we cannot
        // prove our own text is there, and the caller then types instead.
        internal static bool TrySetClipboard(string text)
        {
            if (text == null) return false;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    Clipboard.SetText(text);
                    Thread.Sleep(40);
                    if (ClipboardHolds(text)) return true;
                }
                catch (ExternalException) { /* another process owns it; try again */ }
                catch (ArgumentException) { return false; }
                Thread.Sleep(60);
            }
            return false;
        }

        internal static bool ClipboardHolds(string text)
        {
            try { return Clipboard.ContainsText() && Clipboard.GetText() == text; }
            catch { return false; }
        }

        private static bool GameFocused(RunCfg c)
        {
            if (!c.OnlyFocused) return true;
            if (c.WindowTitle.Length == 0) return true;
            return PoeInput.ActiveWindowTitle().IndexOf(c.WindowTitle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Returns true when the cycle wrapped (channel advanced).
        private bool OneStep(RunCfg c)
        {
            Step step = c.Steps[stepIndex];
            string text = Expand(step.Text, c);
            Emit(text, c);

            stepIndex++;
            if (stepIndex >= c.Steps.Count)
            {
                stepIndex = 0;
                cyclesDone++;
                counter += c.CounterStep;
                tradeNum++;
                if (tradeNum > c.MaxTrade) tradeNum = c.TradeStart;
                if (c.Rotate && IsHandleCreated)
                {
                    try { BeginInvoke(new Action(AdvancePool)); }
                    catch (InvalidOperationException) { }
                }
                return true;
            }
            return false;
        }

        // Sleeps in slices so Stop and the panic key are honoured promptly.
        private bool SleepUnlessStopped(int ms)
        {
            int left = Math.Max(0, ms);
            while (left > 0)
            {
                if (!workerRunning) return false;
                if (PoeInput.PanicKeyDown()) return false;
                int slice = Math.Min(50, left);
                Thread.Sleep(slice);
                left -= slice;
            }
            return workerRunning;
        }

        // One place where a chat line leaves this app, so the inbox and the
        // spam cycle cannot interleave inside a single line.
        private void Emit(string text, RunCfg c)
        {
            Action<string> sink = sendSink;
            if (sink != null) sink(text);
            else SendChatLine(text, c);
            sentTotal++;
            Post(text);
        }

        // Called from the watcher thread (Task 6). It only enqueues: the
        // existing sender thread stays the only code that synthesizes keys.
        private void PostChatLine(string line)
        {
            PostChatLine(line, DateTime.UtcNow);
        }

        // The overload exists for the suite: ageing cannot be proven without
        // handing the queue a line that is already old.
        private void PostChatLine(string line, DateTime when)
        {
            if (string.IsNullOrEmpty(line)) return;
            lock (inboxLock) inbox.Enqueue(new InboxLine(line, when));
        }

        // A method, not a property: the wiring suite reaches it by reflection
        // and a property would hide behind get_InboxCount.
        private int InboxCount()
        {
            lock (inboxLock) { PruneInboxLocked(DateTime.UtcNow); return inbox.Count; }
        }

        // Caller holds inboxLock. Stale lines are dropped from the head; the
        // queue is in arrival order, so the first fresh entry ends the scan.
        private void PruneInboxLocked(DateTime now)
        {
            int dropped = 0;
            while (inbox.Count > 0)
            {
                if ((now - inbox.Peek().When).TotalMilliseconds <= InboxMaxAgeMs) break;
                inbox.Dequeue();
                dropped++;
            }
            if (dropped > 0) Post(dropped + " queued line(s) went stale and were dropped.");
        }

        // Drained by WorkerLoop AFTER a line has been sent and before the next
        // step begins. Splicing an /invite into the middle of "/trade 12 ру"
        // would corrupt the line and break the channel hop, so this is never
        // called from inside SendChatLine.
        private void DrainInbox(RunCfg c)
        {
            while (true)
            {
                string line;
                double waited;
                lock (inboxLock)
                {
                    PruneInboxLocked(DateTime.UtcNow);
                    if (inbox.Count == 0) return;
                    if (!GameFocused(c)) return; // keep them queued, do not type elsewhere
                    InboxLine got = inbox.Dequeue();
                    line = got.Text;
                    waited = (DateTime.UtcNow - got.When).TotalSeconds;
                }
                Emit(line, c);
                // The decision was journalled the moment it was made; this is
                // the moment it actually reached the game. The owner asked why
                // an answer sometimes takes forty seconds and neither of us
                // could tell, because only the first half was ever recorded.
                J(Journal.Say, "typed after " + waited.ToString("0.0",
                    CultureInfo.InvariantCulture) + "s in the queue: " + line);
            }
        }

        // Drain, then honour a stop that was waiting for the queue to empty.
        // Returns true when the cycle must not continue. This is the whole fix
        // for the fifth invite: StopCycle arrives in the same batch as the
        // Invite it caps, and the invite must be typed first.
        private bool ServeInbox(RunCfg c)
        {
            DrainInbox(c);
            if (!stopPending) return false;
            if (InboxCount() > 0) return false;
            FlushStop();
            return true;
        }

        private void FlushStop()
        {
            if (!stopPending) return;
            stopPending = false;
            string reason = stopReason;
            stopReason = "";
            PostStop(reason);
        }

        // The engine's actions, turned into app behaviour. Invite and Say are
        // chat lines; NeedsAnswer is the owner's problem and only the Invites
        // tab shows it (Task 6); StopCycle stops the spam macro.
        private void ApplyInviteAction(InviteAction a)
        {
            switch (a.Kind)
            {
                case ActionKind.Invite:
                    J(Journal.Invite, InviteDetail(true, a.Name));
                    PostChatLine(a.Text);
                    break;
                case ActionKind.Say:
                    J(Journal.Say, a.Name + ": " + a.Text);
                    PostChatLine("@" + a.Name + " " + a.Text);
                    break;
                case ActionKind.NeedsAnswer:
                    AskOnPhone(a);
                    break;
                case ActionKind.ResumeCycle:
                    PostResume(a.Text);
                    break;
                case ActionKind.PartyFilled:
                    J(Journal.Party, PartyFilledDetail(a.Text));
                    AnnouncePartyFull(a.Text);
                    break;
                case ActionKind.StopCycle:
                    J(Journal.Cycle, "stop asked: " + a.Text);
                    stopReason = a.Text;
                    stopPending = true;
                    // Nothing is going to drain the inbox if the cycle is not
                    // running, so there is nothing to wait for.
                    if (!workerRunning) FlushStop();
                    break;
            }
        }

        // The party is full. Says so in the decision feed, and - if he set it
        // up - on his phone. The send goes on its own thread: this runs on the
        // watcher's path, and Telegram answering slowly must not hold up the
        // log reader or the invite that is still being typed.
        private void AnnouncePartyFull(string span)
        {
            double seconds = -1.0;
            if (!string.IsNullOrEmpty(span))
            {
                int parsed;
                if (int.TryParse(span, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                    seconds = parsed;
            }

            if (!tgOn) return;

            // The round message freezes on the result; the push below is the
            // one notification he gets.
            TgPushRound(true);

            string token = tgToken, chat = tgChat;
            string text = seconds >= 0 ? Tg.Filled(seconds) : "Пати собрана";

            int round = tgRound;
            var t = new Thread(delegate()
            {
                string error;
                int id;
                if (Tg.Send(token, chat, text, Tg.TimeoutMs, out id, out error))
                {
                    if (round != tgRound)
                    {
                        // The owner started the next round while this was in
                        // the air. It is last round's news: take it away now,
                        // or it stays in the chat and the next full party
                        // makes three messages.
                        string gone;
                        if (!Tg.Delete(token, chat, id, Tg.TimeoutMs, out gone) && !Tg.Gone(gone))
                        {
                            LogGameSaid("telegram", "stale push, delete failed: " + gone);
                            J(Journal.Tg, TgDetail("delete (stale push)", false, gone));
                        }
                        else J(Journal.Tg, TgDetail("delete (stale push)", true, ""));
                    }
                    else
                    {
                        // Kept so the next round can take it away again.
                        KeepTgId(false, id);
                        LogGameSaid("telegram", "sent: " + text);
                        J(Journal.Tg, TgDetail("send (party full)", true, ""));
                    }
                }
                else
                {
                    LogGameSaid("telegram", "NOT sent: " + error);
                    J(Journal.Tg, TgDetail("send (party full)", false, error));
                }
                PostInviteRefresh();
            });
            t.IsBackground = true;
            t.Start();
        }

        // What the round message says right now, read off the engine.
        private string TgRoundText()
        {
            double sec = -1.0;
            bool run = false, full = false;
            int invited = 0, slots = 0, arrived = 0;
            lock (engineLock)
            {
                if (engine != null)
                {
                    sec = engine.Elapsed(DateTime.UtcNow);
                    run = engine.ClockRunning;
                    full = engine.FillSeconds >= 0;
                    invited = engine.InvitesSent;
                    slots = engine.Config.Slots;
                    arrived = engine.Arrived;
                }
            }
            return Tg.Status(sec, run, full, invited, slots, arrived, onlyGameFull);
        }

        private bool TgReady()
        {
            return tgOn && tgToken.Trim().Length > 0 && tgChat.Trim().Length > 0;
        }

        // Rewrites the round message. Silent on purpose: an edit raises no
        // notification, and he said he does not need telling that he pressed
        // START himself. force skips the throttle, for the moments that matter
        // - the round starting, the party filling, the owner stopping.
        private void TgPushRound(bool force)
        {
            if (!TgReady()) return;

            string text = TgRoundText();
            string token = tgToken, chat = tgChat;

            lock (tgLock)
            {
                if (!force)
                {
                    // Compared against what is ON SCREEN, never against what
                    // was merely wanted: an attempt that failed would latch
                    // its own text out and the message would stop updating.
                    if (text == tgShown) return;
                    if ((DateTime.UtcNow - tgLastEdit).TotalMilliseconds < TgEditEveryMs) return;
                }
                tgWanted = text;
                // An edit is already on its way; it will pick this up when it
                // lands, so the newest text is never simply dropped.
                if (tgBusy) return;
                tgBusy = true;
            }

            var t = new Thread(delegate() { TgWorker(token, chat); });
            t.IsBackground = true;
            t.Start();
        }

        // Keeps writing until the message says what it should. Runs on its own
        // thread; the only shared state it touches is guarded by tgLock.
        private void TgWorker(string token, string chat)
        {
            int created = 0;
            try
            {
                while (true)
                {
                    string text;
                    lock (tgLock)
                    {
                        if (tgWanted == null || tgWanted == tgShown) return;
                        text = tgWanted;
                    }

                    // The id of a message this worker created itself: it reaches
                    // tgStatusId only through BeginInvoke, which cannot have run
                    // yet, and reading 0 again would send a SECOND round message
                    // that nothing could ever edit or delete.
                    int id = created > 0 ? created : tgStatusId;
                    string error = "";
                    bool done = false;
                    bool gone = false;

                    if (id > 0)
                    {
                        // Twice, because a timeout is a moment's trouble and
                        // losing the state of the message is not.
                        for (int attempt = 0; attempt < 2 && !done && !gone; attempt++)
                        {
                            if (attempt > 0) Thread.Sleep(Tg.RetryMs);
                            if (Tg.Edit(token, chat, id, text, Tg.SlowMs, out error)) done = true;
                            else if (Tg.Unchanged(error)) done = true;
                            else if (Tg.Gone(error)) gone = true;
                        }
                        if (!done && !gone)
                        {
                            // Leave tgShown alone: the next tick tries again.
                            LogGameSaid("telegram", "edit failed: " + error);
                            J(Journal.Tg, TgDetail("edit", false, error));
                            return;
                        }
                        if (done) J(Journal.Tg, TgDetail("edit", true, ""));
                        else J(Journal.Tg, "edit: the message is gone, sending a new one");
                        // Gone: he deleted it by hand, or it aged out - start a new one.
                    }

                    if (!done)
                    {
                        int fresh;
                        // silent: the round message must never buzz, not even
                        // on the round it is created.
                        if (Tg.Send(token, chat, text, Tg.SlowMs, true, out fresh, out error))
                        {
                            created = fresh;
                            KeepTgId(true, fresh);
                            done = true;
                            J(Journal.Tg, TgDetail("send (round message)", true, ""));
                        }
                        else
                        {
                            LogGameSaid("telegram", "NOT sent: " + error);
                            J(Journal.Tg, TgDetail("send (round message)", false, error));
                            return;
                        }
                    }

                    lock (tgLock)
                    {
                        tgShown = text;
                        tgLastEdit = DateTime.UtcNow;
                    }
                }
            }
            finally
            {
                lock (tgLock) { tgBusy = false; }
            }
        }

        // Stores one of the two message ids, from whichever thread found it,
        // and writes it to disk: a restart must edit the same message rather
        // than start a third.
        private void KeepTgId(bool status, int id)
        {
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (status) tgStatusId = id; else tgFullId = id;
                    SaveQuietly();
                });
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void SaveQuietly()
        {
            try { CaptureSettings().Save(); }
            catch (Exception ex) { J(Journal.Error, "settings not saved: " + ex.Message); }
        }

        // A new round: the full-party push from the last one goes away, and the
        // round message is rewritten from zero.
        private void TgNewRound()
        {
            tgRound++;
            lock (tgLock)
            {
                tgWanted = null;
                tgShown = "";
                tgLastEdit = DateTime.MinValue;
            }
            if (!TgReady()) return;

            int old = tgFullId;
            tgFullId = 0;
            if (old > 0)
            {
                string token = tgToken, chat = tgChat;
                var t = new Thread(delegate()
                {
                    string error;
                    if (!Tg.Delete(token, chat, old, Tg.TimeoutMs, out error) && !Tg.Gone(error))
                    {
                        LogGameSaid("telegram", "delete failed: " + error);
                        J(Journal.Tg, TgDetail("delete (last round's push)", false, error));
                    }
                    else J(Journal.Tg, TgDetail("delete (last round's push)", true, ""));
                });
                t.IsBackground = true;
                t.Start();
            }
            TgPushRound(true);
        }

        // ---- the day's numbers, and the log on demand ---------------------
        //
        // Both are Telegram work, so both run on a thread of their own and
        // tell the window through BeginInvoke. Neither touches a control or
        // the clipboard from here, and neither can throw into the watcher.

        private const int SummaryRetryMs = 600000;   // a failed send is tried again in 10 min

        // Called on every watcher tick, so the common case is two field reads
        // and one string compare. A file is read only when DueDay names a day.
        private void PollDaySummary(DateTime now)
        {
            try
            {
                if (!tgOn || !tgDaily || summaryBusy) return;
                string stored = tgSummaryDay;
                if (string.IsNullOrEmpty(stored))
                {
                    // Never sent: a day already half over would make a
                    // misleading first message. Remember today, wait for it.
                    RememberSummaryDay(now);
                    return;
                }
                string due = Journal.DueDay(stored, now);
                if (due.Length == 0) return;
                if ((now - summaryTried).TotalMilliseconds < SummaryRetryMs) return;
                if (!TgReady()) return;
                summaryTried = now;
                summaryBusy = true;

                string token = tgToken, chat = tgChat;
                string dir = DecisionLogDir;
                DateTime day = DateTime.ParseExact(due, "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture);
                var t = new Thread(delegate() { SummaryWorker(token, chat, dir, day, now); });
                t.IsBackground = true;
                t.Start();
            }
            catch (Exception ex)
            {
                summaryBusy = false;
                J(Journal.Error, "day summary: " + ex.Message);
            }
        }

        private void SummaryWorker(string token, string chat, string dir, DateTime day, DateTime now)
        {
            try
            {
                string file = Journal.FileFor(dir, day);
                string text;
                if (File.Exists(file))
                    text = "Сводка за " + day.ToString("yyyy-MM-dd",
                        System.Globalization.CultureInfo.InvariantCulture) + "\r\n"
                        + Journal.Summarize(ReadShared(file));
                else
                    text = "";

                if (text.Length > 0)
                {
                    string error;
                    int id;
                    // Silent: it is yesterday's numbers and must not wake him.
                    if (!Tg.Send(token, chat, text, Tg.SlowMs, true, out id, out error))
                    {
                        J(Journal.Tg, TgDetail("send (day summary)", false, error));
                        return;
                    }
                    J(Journal.Tg, TgDetail("send (day summary)", true, ""));
                }
                // No journal for that day is a day with nothing to say; the
                // check still moves on or it would look again every ten minutes.
                RememberSummaryDay(now);
            }
            catch (Exception ex)
            {
                J(Journal.Error, "day summary: " + ex.Message);
            }
            finally { summaryBusy = false; }
        }

        private void RememberSummaryDay(DateTime now)
        {
            string today = now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    tgSummaryDay = today;
                    SaveQuietly();
                });
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // The journal is being appended to while we read it: share the file.
        private static string[] ReadShared(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs, new System.Text.UTF8Encoding(false)))
                return sr.ReadToEnd().Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        }

        // "Upload log": today's journal, then the day's pictures as one
        // archive when there are any. A deliberate press, so it notifies.
        private void UploadLog()
        {
            if (uploadBusy) return;
            string token = inpTgToken != null ? inpTgToken.Text : tgToken;
            if (token.Trim().Length == 0) { SayTg("Telegram: сначала вставь токен бота."); return; }
            if (tgChat.Trim().Length == 0)
            {
                SayTg("Telegram: чат не найден - напиши боту и нажми \"Find my chat\".");
                return;
            }
            uploadBusy = true;
            if (btnTgUpload != null) btnTgUpload.Enabled = false;
            SayTg("Telegram: отправляю журнал...");

            string chat = tgChat;
            string dir = DecisionLogDir;
            DateTime today = DateTime.Now;
            var t = new Thread(delegate() { UploadWorker(token, chat, dir, today); });
            t.IsBackground = true;
            t.Start();
        }

        private void UploadWorker(string token, string chat, string dir, DateTime today)
        {
            string say;
            try { say = UploadSteps(token, chat, dir, today); }
            catch (Exception ex)
            {
                say = "Telegram: журнал не ушёл - " + ex.Message;
                J(Journal.Error, "upload log: " + ex.Message);
            }
            EndUpload(say);
        }

        // Returns what to tell him; every path ends in one, so the button is
        // always given back.
        private string UploadSteps(string token, string chat, string dir, DateTime today)
        {
            string say;
            string copyDir = null, zip = "";
            try
            {
                string day = today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                string file = Journal.FileFor(dir, today);
                if (!File.Exists(file))
                {
                    say = "Telegram: журнала за сегодня ещё нет.";
                    J(Journal.Tg, TgDetail("send (log)", false, "no journal today"));
                    return say;
                }

                // A copy, read with sharing: the program keeps appending, and
                // a reader holding the live file would make it drop lines.
                copyDir = Path.Combine(Path.GetTempPath(), "poe-log-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(copyDir);
                string copy = Path.Combine(copyDir, Path.GetFileName(file));
                using (var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var dst = new FileStream(copy, FileMode.Create, FileAccess.Write))
                    src.CopyTo(dst);

                string error;
                if (!Tg.SendDocument(token, chat, copy, "Журнал PoE Chat Macro за " + day,
                        Tg.SlowMs * 3, out error))
                {
                    say = "Telegram: журнал не ушёл - " + error;
                    J(Journal.Tg, TgDetail("send (log)", false, error));
                    return say;
                }
                J(Journal.Tg, TgDetail("send (log)", true, ""));

                zip = Journal.ZipShots(dir, today, out error);
                if (error.Length > 0)
                {
                    say = "Telegram: журнал ушёл, картинки нет - " + error;
                    J(Journal.Tg, TgDetail("zip (pictures)", false, error));
                    return say;
                }
                if (zip.Length == 0)
                {
                    say = "Telegram: журнал отправлен (картинок за сегодня нет).";
                    return say;
                }
                if (!Tg.SendDocument(token, chat, zip, "Картинки за " + day, Tg.SlowMs * 3, out error))
                {
                    say = "Telegram: журнал ушёл, архив с картинками - нет: " + error;
                    J(Journal.Tg, TgDetail("send (pictures)", false, error));
                    return say;
                }
                J(Journal.Tg, TgDetail("send (pictures)", true, ""));
                say = "Telegram: журнал и картинки отправлены.";
            }
            catch (Exception ex)
            {
                say = "Telegram: журнал не ушёл - " + ex.Message;
                J(Journal.Error, "upload log: " + ex.Message);
            }
            finally
            {
                try { if (zip != null && zip.Length > 0 && File.Exists(zip)) File.Delete(zip); } catch (Exception) { }
                try { if (copyDir != null && Directory.Exists(copyDir)) Directory.Delete(copyDir, true); } catch (Exception) { }
            }
            return say;
        }


        // ---- the owner's questions, on his phone ------------------------------
        //
        // A question the macro has no answer for goes to the bot chat with three
        // buttons. One background thread (the poller) is the only caller of
        // getUpdates; it hands every press and every typed line to
        // HandleTgUpdate, which is also what the suite calls. Nothing here
        // touches a control or the clipboard: the whisper and the invite go
        // through the inbox (a lock and a queue), and the status line through
        // SayTg (BeginInvoke). Every entry point is wrapped, because a poller
        // that dies is a feature that silently stops.

        private readonly Questions questions = new Questions();
        private readonly object pollGate = new object();
        private Thread poller;                    // under pollGate
        private volatile bool pollerRun;
        private long tgOffset;                    // the poller thread only
        private bool tgDrained;                   // the poller thread only
        private sealed class TgLine { public int Id; public DateTime At; }
        private readonly List<TgLine> tgLines = new List<TgLine>();   // under its own lock
        // The suite's seam: "" = the macro could type, else why it could not.
        private Func<string> tgTypeProbe;

        private const int QuestionMaxChars = 300;
        private const int DoneLineSeconds = 60;
        private const int PollMs = 15000;
        private const int ConflictBackoffMs = 30000;
        private const int ErrorBackoffMs = 10000;

        // Questions go out only while the switch is on, the bot is set up and a
        // round is on - the same gate the party counter uses.
        private bool QuestionsLive()
        {
            return tgQuestions && TgReady() && RoundLive();
        }

        private void AskOnPhone(InviteAction a)
        {
            try
            {
                if (!QuestionsLive()) return;
                string text = (a.Text ?? "").Trim();
                if (text.Length == 0) return;
                if (text.Length > QuestionMaxChars) text = text.Substring(0, QuestionMaxChars) + "...";

                string token = tgToken, chat = tgChat;
                string id = questions.Add(a.Name, text, DateTime.UtcNow);
                EnsureTgPoller();

                // The send is a network call: not on the watcher's path.
                var t = new Thread(delegate()
                {
                    try
                    {
                        string keyboard = Tg.Keyboard(
                            Questions.CallbackFor(id, Questions.ActAnswer),
                            Questions.CallbackFor(id, Questions.ActInvite),
                            Questions.CallbackFor(id, Questions.ActIgnore));
                        int messageId;
                        string error;
                        if (Tg.SendWithKeyboard(token, chat, text, keyboard, Tg.TimeoutMs,
                                out messageId, out error))
                        {
                            questions.SetMessageId(id, messageId);
                            J(Journal.Tg, TgDetail("send (question)", true, ""));
                            // Pressed or swept while it was still in the air:
                            // nobody knew its id, so take it away now.
                            if (questions.Find(id) == null) DeleteQuiet(messageId, "question (handled in flight)");
                        }
                        else
                        {
                            questions.Remove(id);
                            J(Journal.Tg, TgDetail("send (question)", false, error));
                            SayTg("Telegram: вопрос не ушёл - " + error);
                        }
                    }
                    catch (Exception ex)
                    {
                        questions.Remove(id);
                        J(Journal.Error, "question send: " + ex.Message);
                    }
                });
                t.IsBackground = true;
                t.Start();
            }
            catch (Exception ex)
            {
                J(Journal.Error, "question: " + ex.Message);
            }
        }

        private void EnsureTgPoller()
        {
            try
            {
                bool live = QuestionsLive();
                lock (pollGate)
                {
                    if (!live) return;
                    if (poller != null) { pollerRun = true; return; }
                    if (tgChatBusy) return;       // "Find my chat" is on getUpdates
                    pollerRun = true;
                    poller = new Thread(PollerLoop);
                    poller.IsBackground = true;
                    poller.Name = "tg-poller";
                    poller.Start();
                }
            }
            catch (Exception ex)
            {
                J(Journal.Error, "poller start: " + ex.Message);
            }
        }

        // The round ended or the switch went off: stop listening and take the
        // unanswered questions off his phone. The deletes are network, so they
        // run on a thread of their own, not on the click that asked.
        private void StopTgPoller()
        {
            try
            {
                lock (pollGate) { pollerRun = false; }
                if (!HasPhoneLeftovers()) return;
                var t = new Thread(delegate() { TgDropAll("round ended"); });
                t.IsBackground = true;
                t.Start();
            }
            catch (Exception ex)
            {
                J(Journal.Error, "poller stop: " + ex.Message);
            }
        }

        private bool HasPhoneLeftovers()
        {
            if (questions.Expired(DateTime.MaxValue).Length > 0) return true;
            lock (tgLines) { return tgLines.Count > 0; }
        }

        private void TgDropAll(string why)
        {
            try
            {
                Questions.Pending[] all = questions.Expired(DateTime.MaxValue);
                for (int i = 0; i < all.Length; i++)
                {
                    if (!questions.Remove(all[i].Id)) continue;
                    DeleteQuiet(all[i].MessageId, "question (" + why + ")");
                }
                List<int> ids = new List<int>();
                lock (tgLines)
                {
                    for (int i = 0; i < tgLines.Count; i++) ids.Add(tgLines[i].Id);
                    tgLines.Clear();
                }
                for (int i = 0; i < ids.Count; i++) DeleteQuiet(ids[i], "done line (" + why + ")");
            }
            catch (Exception ex)
            {
                J(Journal.Error, "tg drop: " + ex.Message);
            }
        }

        private void PollerLoop()
        {
            J(Journal.Tg, "poller: start");
            try
            {
                while (true)
                {
                    bool live = QuestionsLive();
                    lock (pollGate)
                    {
                        if (!pollerRun || !live)
                        {
                            pollerRun = false;
                            poller = null;
                            break;
                        }
                    }
                    PollOnce();
                }
            }
            catch (Exception ex)
            {
                lock (pollGate) { pollerRun = false; poller = null; }
                J(Journal.Error, "poller died: " + ex);
            }
            J(Journal.Tg, "poller: stop");
            TgDropAll("poller stopped");
        }

        private void PollOnce()
        {
            string token = tgToken;
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            int got = 0;
            try
            {
                // The first poll of this run only drains what piled up while
                // nothing listened (Telegram keeps updates 24 h): a stale press
                // or an old typed line must not act on a new run.
                bool first = !tgDrained;
                string raw, error;
                if (!Tg.Poll(token, tgOffset, first ? 3000 : PollMs, out raw, out error))
                {
                    J(Journal.Tg, TgDetail("poll", false, error));
                    bool conflict = Tg.Conflicted(error);
                    if (conflict) SayTg("Telegram: кто-то ещё читает этого бота (Conflict) - вопросы не придут, пока он не уйдёт.");
                    TgSweep(DateTime.UtcNow);
                    PollSleep(conflict ? ConflictBackoffMs : ErrorBackoffMs);
                    return;
                }

                long next;
                TgUpdate[] ups = Tg.ParseUpdates(raw, tgOffset, out next);
                got = ups.Length;
                if (first)
                {
                    tgDrained = true;
                    tgOffset = next;
                    J(Journal.Tg, "poller: dropped " + ups.Length + " update(s) from before this run");
                }
                else
                {
                    for (int i = 0; i < ups.Length; i++)
                    {
                        try
                        {
                            int replyId = ups[i].CallbackId.Length > 0 ? 0 : MessageIdOf(raw, ups[i].UpdateId);
                            HandleTgUpdate(ups[i], replyId);
                        }
                        catch (Exception ex)
                        {
                            J(Journal.Error, "update: " + ex.Message);
                        }
                    }
                    // Only now: an update below the offset never comes again.
                    tgOffset = next;
                }
            }
            catch (Exception ex)
            {
                J(Journal.Error, "poll: " + ex.Message);
                PollSleep(ErrorBackoffMs);
            }

            TgSweep(DateTime.UtcNow);
            // Telegram holds an empty poll for its timeout; an answer that came
            // back at once with nothing in it must not become a hot loop.
            if (got == 0 && sw.ElapsedMilliseconds < 1000) PollSleep(1000);
        }

        private void PollSleep(int ms)
        {
            for (int slept = 0; slept < ms && pollerRun; slept += 100) Thread.Sleep(100);
        }

        // The message_id of the update's own message. TgUpdate does not carry
        // it, and the typed reply has to be deleted. Read from the same raw
        // answer, inside this update's own slice only.
        internal static int MessageIdOf(string raw, long updateId)
        {
            try
            {
                if (string.IsNullOrEmpty(raw)) return 0;
                string key = "\"update_id\":" + updateId.ToString(CultureInfo.InvariantCulture);
                int at = raw.IndexOf(key, StringComparison.Ordinal);
                while (at >= 0)
                {
                    int after = at + key.Length;
                    if (after >= raw.Length || raw[after] < '0' || raw[after] > '9') break;
                    at = raw.IndexOf(key, after, StringComparison.Ordinal);
                }
                if (at < 0) return 0;
                int end = raw.IndexOf("\"update_id\":", at + key.Length, StringComparison.Ordinal);
                if (end < 0) end = raw.Length;
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(
                    raw.Substring(at, end - at), "\"message_id\":(\\d+)");
                int id;
                if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out id)) return id;
            }
            catch (Exception) { }
            return 0;
        }

        // One press or one typed line. Runs on the poller thread (or the
        // suite's), never throws to its caller's caller.
        internal void HandleTgUpdate(TgUpdate u, int replyId)
        {
            string token = tgToken, chat = tgChat;
            bool press = !string.IsNullOrEmpty(u.CallbackId);
            try
            {
                // A bot answers anybody who finds it; only his own chat counts.
                if (!string.Equals(u.ChatId ?? "", (chat ?? "").Trim(), StringComparison.Ordinal))
                {
                    J(Journal.Tg, (press ? "press" : "text") + " from another chat ignored");
                    return;
                }
                if (press) OnPress(u, token, chat);
                else OnReply(u.Text, replyId, token, chat);
            }
            catch (Exception ex)
            {
                J(Journal.Error, "tg update: " + ex.Message);
            }
        }

        private void OnPress(TgUpdate u, string token, string chat)
        {
            string id;
            char act;
            bool ours = Questions.ParseCallback(u.Data, out id, out act);
            Questions.Pending p = ours ? questions.Find(id) : null;

            // First, always: otherwise the phone spins on the button for ever.
            string error;
            string toast = p == null ? "Этот вопрос уже не актуален." : "";
            if (!Tg.AnswerCallback(token, u.CallbackId, toast, Tg.TimeoutMs, out error))
                J(Journal.Tg, TgDetail("answer press", false, error));

            if (p == null)
            {
                J(Journal.Tg, "press dropped: no such question (old or already handled)");
                return;
            }

            if (act == Questions.ActAnswer)
            {
                if (p.Waiting) return;           // the same press, delivered again
                questions.BeginWaiting(id, DateTime.UtcNow);
                J(Journal.Tg, "press: answer and invite, waiting for his text");
                string waiting = p.Text + "\r\n\r\nЖду ответ: напиши его сюда, у тебя 5 минут.";
                if (!Tg.Edit(token, chat, p.MessageId, waiting, Tg.TimeoutMs, out error) && !Tg.Unchanged(error))
                    J(Journal.Tg, TgDetail("edit (waiting line)", false, error));
                // The text edit takes the keyboard with it; say so explicitly.
                if (!Tg.EditMarkup(token, chat, p.MessageId, "", Tg.TimeoutMs, out error) && !Tg.Unchanged(error))
                    J(Journal.Tg, TgDetail("edit (buttons off)", false, error));
                return;
            }

            // Invite or ignore end the question. Whoever removes it first owns
            // the press: a second delivery finds it gone and does nothing.
            if (!questions.Remove(id)) return;
            DeleteQuiet(p.MessageId, "question (pressed)");

            if (act == Questions.ActIgnore)
            {
                J(Journal.Tg, "press: ignore");
                return;
            }

            J(Journal.Tg, "press: invite");
            string why = InviteFromPhone(p.Name, null);
            if (why.Length == 0) PhoneLine("Позвал " + p.Name, true, token, chat);
            else PhoneLine("Не позвал " + p.Name + ": " + why + ".", false, token, chat);
        }

        private void OnReply(string raw, int replyId, string token, string chat)
        {
            string text = (raw ?? "").Trim();
            if (text.Length == 0 || text[0] == '/')
            {
                J(Journal.Tg, "text ignored (empty or a command)");
                return;
            }
            Questions.Pending p = questions.WaitingOne();
            if (p == null)
            {
                J(Journal.Tg, "text ignored: no question is waiting");
                return;
            }
            if (!questions.Remove(p.Id)) return;     // a double delivery

            J(Journal.Tg, "answer typed");
            string why = InviteFromPhone(p.Name, text);
            DeleteQuiet(p.MessageId, "question (answered)");
            if (why.Length == 0)
            {
                DeleteQuiet(replyId, "his reply");
                PhoneLine("Ответил и позвал " + p.Name, true, token, chat);
            }
            else
            {
                // His reply stays: it is the only copy of what he wrote.
                PhoneLine("Не ответил и не позвал " + p.Name + ": " + why + ". Ответ не ушёл.", false, token, chat);
            }
        }

        // Why the macro cannot type right now, or "".
        private string TgTypingBlocked()
        {
            Func<string> seam = tgTypeProbe;
            if (seam != null) return seam();
            if (!workerRunning) return "цикл макроса остановлен, набирать нечем";
            if (!ScreenGrab.LooksLike(ScreenGrab.ForegroundTitle(), WindowTitleWanted()))
                return "окно игры не найдено или не в фокусе";
            return "";
        }

        // The whisper (if any) and then the invite, through the ordinary path:
        // the slot count, the ignore list and the full party all still apply,
        // and are checked at this moment, not when the question was sent.
        // "" = done; otherwise the reason, in words. Nothing is queued on a no.
        private string InviteFromPhone(string name, string answer)
        {
            lock (engineLock)
            {
                if (engine == null) return "программа ещё не готова";
                if (engine.IsIgnored(name)) return "он в списке игнора";
                if (engine.PartyFull || (!engine.Config.OnlyGameFull && engine.InvitesSent >= engine.Config.Slots))
                    return "пати уже полная";
            }
            string blocked = TgTypingBlocked();
            if (blocked.Length > 0) return blocked;

            List<InviteAction> acts;
            lock (engineLock)
            {
                if (engine == null) return "программа ещё не готова";
                ChatLine line = new ChatLine();
                line.Kind = ChatKind.Whisper;
                line.Name = name;
                line.Text = "+";
                acts = engine.FeedClassified(line, DateTime.UtcNow, new Verdict(ChatLabel.Buy, TopicId.None));
            }

            bool invited = false;
            for (int i = 0; i < acts.Count; i++)
                if (acts[i].Kind == ActionKind.Invite && string.Equals(acts[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    invited = true;
            if (!invited)
            {
                // The engine said no (full in the meantime, or he is already
                // invited). The other actions still apply - a stop is a stop.
                for (int i = 0; i < acts.Count; i++)
                    if (acts[i].Kind != ActionKind.NeedsAnswer) ApplyInviteAction(acts[i]);
                return "пати уже полная или он уже приглашён";
            }

            // The player hears the answer first, then gets the invite.
            if (!string.IsNullOrEmpty(answer))
                ApplyInviteAction(new InviteAction(ActionKind.Say, name, answer));
            for (int i = 0; i < acts.Count; i++)
                if (acts[i].Kind != ActionKind.NeedsAnswer) ApplyInviteAction(acts[i]);
            PostInviteRefresh();
            return "";
        }

        // One line in the bot chat about what just happened. A done line is
        // silent and deletes itself after a minute; a failure is loud and stays.
        // Two separate things, and they used to be one flag. "silent" is
        // whether his phone buzzes: a success should not, a failure should.
        // "fades" is whether the line is taken away a minute later - and the
        // owner asked on 2026-12-22 for the failures to go too, after a
        // handful of them piled up in his chat. His chat stays empty either
        // way; the journal keeps the record.
        private void PhoneLine(string text, bool ok, string token, string chat)
        {
            int id;
            string error;
            if (Tg.Send(token, chat, text, Tg.TimeoutMs, ok, out id, out error))
            {
                J(Journal.Tg, TgDetail(ok ? "send (done line)" : "send (failure line)", true, ""));
                lock (tgLines)
                {
                    TgLine l = new TgLine();
                    l.Id = id;
                    l.At = DateTime.UtcNow;
                    tgLines.Add(l);
                }
            }
            else
            {
                J(Journal.Tg, TgDetail("send (line)", false, error));
                SayTg("Telegram: " + text + " (в чат не ушло - " + error + ")");
            }
        }

        private void DeleteQuiet(int messageId, string what)
        {
            if (messageId <= 0) return;
            string error;
            if (Tg.Delete(tgToken, tgChat, messageId, Tg.TimeoutMs, out error))
                J(Journal.Tg, TgDetail("delete (" + what + ")", true, ""));
            else
                J(Journal.Tg, TgDetail("delete (" + what + ")", false, error));
        }

        // Expired questions and finished done-lines come off the phone. The
        // record goes first, and goes whatever Telegram says: a message too old
        // to delete must not keep a record alive for ever.
        internal void TgSweep(DateTime nowUtc)
        {
            try
            {
                Questions.Pending[] gone = questions.Expired(nowUtc);
                for (int i = 0; i < gone.Length; i++)
                {
                    if (!questions.Remove(gone[i].Id)) continue;    // a press got there first
                    DeleteQuiet(gone[i].MessageId, "question (expired)");
                }

                List<int> due = new List<int>();
                lock (tgLines)
                {
                    for (int i = tgLines.Count - 1; i >= 0; i--)
                    {
                        if ((nowUtc - tgLines[i].At).TotalSeconds < DoneLineSeconds) continue;
                        due.Add(tgLines[i].Id);
                        tgLines.RemoveAt(i);
                    }
                }
                for (int i = 0; i < due.Count; i++) DeleteQuiet(due[i], "done line");
            }
            catch (Exception ex)
            {
                J(Journal.Error, "tg sweep: " + ex.Message);
            }
        }

        private void EndUpload(string text)
        {
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    uploadBusy = false;
                    if (btnTgUpload != null && !btnTgUpload.IsDisposed) btnTgUpload.Enabled = true;
                    SayTg(text);
                });
            }
            catch (ObjectDisposedException) { uploadBusy = false; }
            catch (InvalidOperationException) { uploadBusy = false; }
        }

        private string TgStatus()
        {
            if (tgToken.Trim().Length == 0) return "Telegram: токен не заполнен.";
            if (tgChat.Trim().Length == 0) return "Telegram: чат не найден - напиши боту и нажми \"Найти мой чат\".";
            return "Telegram: чат " + tgChat + ", готово.";
        }

        private void SayTg(string text)
        {
            if (lblTg == null || lblTg.IsDisposed) return;
            try
            {
                if (lblTg.InvokeRequired)
                {
                    lblTg.BeginInvoke((MethodInvoker)delegate { SayTg(text); });
                    return;
                }
                lblTg.Text = text;
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // "Найти мой чат": asks the bot who wrote to it last - him, because he
        // was just told to - and sends one test message, so he finds out here
        // and not in the middle of a run that nothing works.
        // One at a time. Telegram allows a bot only one getUpdates in flight,
        // and this button used to start a thread per press: two presses close
        // together collided, and the owner's own journal caught the second one
        // coming back as "Conflict: terminated by other getUpdates request".
        // He read that as a second program using his bot. It was this button.
        private volatile bool tgChatBusy;

        private void FindTgChat()
        {
            string token = inpTgToken != null ? inpTgToken.Text : tgToken;
            tgToken = token;
            if (token.Trim().Length == 0)
            {
                SayTg("Telegram: сначала вставь токен бота.");
                return;
            }
            // The poller is the only caller of getUpdates while it runs, and
            // this button is the other one: two of them kill each other with
            // "Conflict" and a press can be eaten. So the button waits.
            lock (pollGate)
            {
                if (poller != null)
                {
                    SayTg("Telegram: идёт раунд с вопросами, бот сейчас слушает чат - найти чат можно после остановки макроса.");
                    return;
                }
                if (tgChatBusy)
                {
                    SayTg("Telegram: уже ищу, подожди.");
                    return;
                }
                tgChatBusy = true;
            }

            SayTg("Telegram: ищу чат...");
            var t = new Thread(delegate()
            {
                try
                {
                string error;
                if (!Tg.FindChat(token, Tg.TimeoutMs, out error))
                {
                    J(Journal.Tg, TgDetail("find chat", false, error));
                    SayTg("Telegram: не нашёл - " + error);
                    return;
                }
                string chat = Tg.Chat;
                if (!Tg.Send(token, chat, "PoE Chat Macro на связи. Напишу, когда пати соберётся.",
                        Tg.TimeoutMs, out error))
                {
                    J(Journal.Tg, TgDetail("send (test message)", false, error));
                    SayTg("Telegram: чат " + chat + ", но сообщение не ушло - " + error);
                    return;
                }
                J(Journal.Tg, TgDetail("send (test message)", true, ""));
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (!string.Equals(tgChat ?? "", chat, StringComparison.Ordinal))
                        {
                            // Another chat: the ids from the old one point at
                            // messages this one has never seen.
                            tgStatusId = 0;
                            tgFullId = 0;
                        }
                        tgChat = chat;
                        SayTg("Telegram: чат " + chat + ", проверочное сообщение ушло.");
                    });
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
                }
                finally { tgChatBusy = false; }
            });
            t.IsBackground = true;
            t.Start();
        }

        // ---- the party panel, read off the screen -------------------------
        //
        // The log can only count people the program invited and saw walk into
        // the area. The panel knows who is actually in the party: somebody he
        // invited by hand is in it, and somebody who leaves disappears from it.
        // Reading it is passive - a screenshot - and costs about 14 ms.
        // The window the macro types into is the window the panel belongs to.
        // On the UI thread only, from the text box's own event.
        private void RememberWantedTitle()
        {
            string t = inpWindow == null ? "" : inpWindow.Text.Trim();
            wantedTitle = t.Length > 0 ? t : "Path of Exile";
        }

        // Read on the watcher thread, which is why it reads the field and not
        // the control: touching inpWindow.Text from there threw and killed the
        // watcher, taking the whole log reader down with it.
        private string WindowTitleWanted()
        {
            return wantedTitle;
        }

        private PanelShape PanelNow()
        {
            lock (panelLock) { return panel; }
        }

        private void SetPanel(PanelShape shape)
        {
            lock (panelLock) { panel = shape; }
        }

        private bool PanelReady()
        {
            PanelShape p = PanelNow();
            return screenOn && p.Pitch > 0 && p.Edge > 0;
        }

        // Only while a round is actually on. Sitting in somebody else's party
        // with the program idle must not fire "Пати собрана" at his phone -
        // and the window has to stay open AFTER the party fills, or nobody
        // would ever see the player who leaves.
        private bool RoundLive()
        {
            lock (engineLock)
            {
                if (engine == null) return false;
                return roundOpen || engine.ClockRunning || engine.PartyFull;
            }
        }

        private void PollPanel(DateTime now)
        {
            if (!PanelReady()) return;
            if ((now - lastGrab).TotalMilliseconds < ScreenEveryMs) return;
            if (!RoundLive()) return;

            // The capture takes whatever is on screen. With the game behind
            // another window the panel is simply not in the picture, and
            // reading that frame would say the party emptied.
            if (!ScreenGrab.LooksLike(ScreenGrab.ForegroundTitle(), WindowTitleWanted())) return;
            lastGrab = now;

            int w, h;
            string error;
            byte[] grey = ScreenGrab.GreyStrip(0, 0, ScreenBandW, ScreenBandH,
                out w, out h, out error);
            if (grey == null)
            {
                SayScreen("экран не читается: " + error);
                if (!screenQuiet) J(Journal.Screen, "capture failed: " + error);
                screenQuiet = true;
                return;
            }

            bool readable;
            PanelShape shape = PanelNow();
            int count = PartyPanel.Count(grey, w, h, shape, PanelRows, out readable);
            if (!readable)
            {
                // Said once per stretch of bad frames, not every two seconds.
                if (!screenQuiet)
                    J(Journal.Screen, "unreadable frame, the last count is kept (row="
                        + shape.Y0 + " pitch=" + shape.Pitch + ")");
                screenQuiet = true;
                // A black capture (exclusive fullscreen) or a window covering
                // the panel. Keep the last count rather than believe a wrong
                // one - saying "nobody is in the party" here would restart a
                // round that is running fine.
                return;
            }

            screenQuiet = false;
            double sinceLast = lastReadAt == DateTime.MinValue
                ? -1.0 : (now - lastReadAt).TotalSeconds;
            lastReadAt = now;

            if (count == screenSeen) return;
            screenSeen = count;

            List<InviteAction> acts;
            int arrived;
            bool fresh;
            lock (engineLock)
            {
                if (engine == null) return;
                acts = engine.SeeParty(count, now, runOn);
                arrived = engine.Arrived;
                fresh = engine.ScreenFresh(now);
            }

            // Every change of the count, with what it was compared with and
            // whether the engine took it as the party's witness. When it
            // disagrees with the arrivals the strip itself is kept: a number
            // cannot say which of the two was wrong, the picture can.
            J(Journal.Screen, ScreenDetail(shape.Y0, shape.Pitch, count, arrived, sinceLast, fresh));
            if (Disagrees(count, arrived))
                KeepShot("screen " + count + " vs arrived " + arrived, grey, w, h);

            if (acts.Count > 0)
                LogGameSaid("screen", count + " in the party");
            for (int i = 0; i < acts.Count; i++) ApplyInviteAction(acts[i]);
            if (acts.Count > 0) PostInviteRefresh();
        }

        // "Калибровать": finds the panel's geometry on whatever monitor and UI
        // scale this is, so nothing is hardcoded to the owner's 1920x1080.
        // Every press answers, and every answer is different from the last one:
        // a refusal used to repeat the same sentence word for word, so from his
        // side the button looked dead. The counter is what proves it fired, and
        // Describe is what tells us WHY it refused on a machine we cannot see.
        private int calPresses;

        private void CalibratePanel()
        {
            calPresses++;
            string tag = " #" + calPresses;

            // The game, and nothing else. GreyStrip takes the top-left corner
            // of the SCREEN, so with another window in front it measures that
            // window - and on 2026-12-22 it did: a press that reported "row
            // 264, pitch 57, 3 in the party" had measured Visual Studio Code,
            // and SetPanel then saved that geometry for the round to count
            // people by. PollPanel has always checked this; calibration, which
            // is the one that writes the setting down, never did.
            if (!StillTheGame())
            {
                string wrong = "окно игры не впереди - переключись в "
                    + WindowTitleWanted() + " и нажми ещё раз" + tag;
                SayScreen(wrong);
                LogGameSaid("screen", "calibrate" + tag + " refused: not the game");
                J(Journal.Calib, "press" + tag + " refused: foreground is \""
                    + ScreenGrab.ForegroundTitle() + "\", not the game");
                return;
            }

            int w, h;
            string error;
            byte[] grey = ScreenGrab.GreyStrip(0, 0, ScreenBandW, ScreenBandH,
                out w, out h, out error);
            if (grey == null)
            {
                string dead = "не вышло снять экран: " + error + tag;
                SayScreen(dead);
                LogGameSaid("screen", "calibrate" + tag + ": " + dead);
                J(Journal.Calib, "press" + tag + " no capture: " + error);
                return;
            }

            string seen = PartyPanel.Describe(grey, w, h);
            PanelShape got = PartyPanel.Calibrate(grey, w, h, out error);
            // Every press keeps its strip, whatever came of it: a calibration
            // that locked onto scenery is only provable from the picture.
            KeepShot("calibrate" + tag, grey, w, h);
            if (got.Pitch <= 0)
            {
                J(Journal.Calib, "press" + tag + " refused: " + error + " | " + seen);
                string refused = error + tag + " | " + seen;
                SayScreen(refused);
                // Into the decision feed as well, so it survives the next press
                // and he can scroll back to the reading that explains it.
                LogGameSaid("screen", "calibrate" + tag + " refused: " + seen);
                return;
            }

            SetPanel(got);
            bool readable;
            int count = PartyPanel.Count(grey, w, h, got, PanelRows, out readable);
            J(Journal.Calib, "press" + tag + " settled: row=" + got.Y0 + " pitch=" + got.Pitch
                + " x=" + got.X0 + ".." + got.X1 + " edge=" + got.Edge
                + " count=" + (readable ? count.ToString(CultureInfo.InvariantCulture) : "?")
                + " | " + seen);
            SayScreen("готово: строка " + got.Y0 + ", шаг " + got.Pitch
                + ", сейчас в пати " + (readable ? count.ToString() : "?")
                + tag + " | " + seen);
            SaveQuietly();
        }



        // ---- inviting back whoever invites us -----------------------------
        //
        // The one part of this program that moves the owner's mouse. It runs
        // on the watcher thread next to the party count, at most once every
        // InviteBackEverySeconds, and only while he is actually recruiting.
        //
        // Three rules hold the whole thing up:
        //   1. nothing is clicked at a number anybody typed - every click goes
        //      to a point a stencil matched on the frame being looked at;
        //   2. the gate is asked again in the instant before the invite goes
        //      out, because the party can fill while the menu is opening;
        //   3. the cursor goes back on every way out, including a throw - and
        //      is left alone on the one path where it is his again, because he
        //      alt-tabbed and has moved it himself since.
        private DateTime lastInviteTry = DateTime.MinValue;
        private int invitesBack;

        private bool PartyIsFull()
        {
            lock (engineLock)
            {
                if (engine == null) return true;    // no engine: do nothing at all
                return engine.PartyFull;
            }
        }

        private bool StillTheGame()
        {
            return ScreenGrab.LooksLike(ScreenGrab.ForegroundTitle(), WindowTitleWanted());
        }

        // Everything this feature does or refuses to do, in the feed he reads
        // when he asks why it did nothing.
        private void SayInviteBack(string what)
        {
            LogGameSaid("invite-back", what);
        }

        // Close the Social panel on the way out. Best effort: if the key
        // itself will not send there is nothing further to try, and leaving
        // the panel open is a cosmetic problem, not a dangerous one.
        private void ClosePanel(int scan)
        {
            if (scan == 0) return;
            // Not if he has alt-tabbed: the key would be typed into whatever
            // he switched to. Checked here rather than at every call site, so
            // there is one place that can get it wrong.
            if (!StillTheGame()) return;
            try { PoeInput.Tap((ushort)scan); }
            catch (Exception) { }
        }

        private void GiveUp(int scan, string why)
        {
            ClosePanel(scan);
            SayInviteBack(why);
        }

        // Wait until a piece of text is on screen, by looking again - not by
        // sleeping for however long the game usually takes. Re-grabs the box
        // every LookEveryMs until the deadline, and the box is small because
        // a whole-frame search is about 1.6 thousand million comparisons.
        //
        // The box is in screen pixels; what comes back is in screen pixels
        // too, so the caller never has to add an origin back on and get it
        // wrong.
        private bool WaitForText(Stencil want, int bx, int by, int bw, int bh, int msMax,
                                 out int foundX, out int foundY, out int score)
        {
            foundX = 0;
            foundY = 0;
            score = 0;
            if (want.W <= 0 || bw <= 0 || bh <= 0) return false;

            int deadline = Environment.TickCount + msMax;
            while (true)
            {
                int w, h;
                string error;
                byte[] grey = ScreenGrab.GreyStrip(bx, by, bw, bh, out w, out h, out error);
                if (grey != null)
                {
                    int fx, fy, sc;
                    if (Stencil.Find(grey, w, h, want, 0, 0, w - 1, h - 1, out fx, out fy, out sc))
                    {
                        foundX = bx + fx;
                        foundY = by + fy;
                        score = sc;
                        return true;
                    }
                }

                // Out of time, or he left: either way stop looking.
                if (Environment.TickCount >= deadline) return false;
                if (!StillTheGame()) return false;
                Thread.Sleep(InviteBack.LookEveryMs);
            }
        }

        // Inviting back by reading: the plate is found by its caption, the
        // inviter's character is read off it, and "/invite <name>" goes into
        // the ordinary chat queue - the one writer types it between the lines
        // of the cycle. No mouse, no social panel, no calibration. The click
        // sequence below stays only for a program whose eyes are shut.
        private readonly Dictionary<string, DateTime> invitedBack = new Dictionary<string, DateTime>();

        private bool PollInvitesByReading(DateTime now)
        {
            if (screenEyes == null || screenEyes.Blind.Length > 0) return false;
            if (!InviteBack.MayRun(inviteBackOn, RoundLive(), PartyIsFull(), StillTheGame(),
                                   true, now, lastInviteTry,
                                   InviteBack.InviteBackEverySeconds)) return true;
            lastInviteTry = now;

            string account;
            string name = InviteNotice.Find(screenEyes, ScreenGrab.ScreenWidth, ScreenGrab.ScreenHeight,
                out account, delegate(string line) { J(Journal.Screen, "invite notice: " + line); });
            if (name == null) return true;      // nobody is inviting us; the common case

            if (!InviteNotice.MayRepeat(invitedBack, name, now)) return true;
            invitedBack[name.ToLowerInvariant()] = now;

            lock (engineLock)
            {
                if (engine != null && engine.IsIgnored(name))
                {
                    J(Journal.Invite, "refused back: " + name + " is on the ignore list");
                    return true;
                }
            }

            PostChatLine("/invite " + name);
            invitesBack++;
            J(Journal.Invite, "sent back by /invite to " + name
                + (account.Length > 0 ? " (" + account + ")" : "") + " #" + invitesBack);
            SayInviteBack("позвал в ответ через /invite (#" + invitesBack + ")");
            return true;
        }

        private void PollInvites(DateTime now)
        {
            if (PollInvitesByReading(now)) return;

            if (!InviteBack.MayRun(inviteBackOn, RoundLive(), PartyIsFull(), StillTheGame(),
                                   NoticeStencil().W > 0, now, lastInviteTry,
                                   InviteBack.InviteBackEverySeconds)) return;

            // Stamped here, before any work: a sequence that fails, or throws,
            // still waits out the interval before it is tried again.
            lastInviteTry = now;

            // Is an invite actually pending? Only the right-hand band is read,
            // and only this one stencil, which is cheap enough to do on every
            // pass that gets this far.
            int bx, by, bw, bh;
            if (!NoticeBand(out bx, out by, out bw, out bh)) return;

            int gw, gh;
            string grabError;
            byte[] band = ScreenGrab.GreyStrip(bx, by, bw, bh, out gw, out gh, out grabError);
            if (band == null) return;

            Stencil notice = NoticeStencil();
            int nx, ny, ns;
            if (!Stencil.Find(band, gw, gh, notice, 0, 0, gw - 1, gh - 1, out nx, out ny, out ns))
                return;      // nobody is inviting us; the common case, and silent

            InviteBackSequence(now);
        }

        private void InviteBackSequence(DateTime now)
        {
            int backX, backY;
            bool haveCursor = PoeMouse.Where(out backX, out backY);
            int scan = 0;
            string error = "";

            try
            {
                scan = InviteBack.ScanForKey(socialKey);
                if (scan == 0)
                {
                    SayInviteBack("не понял клавишу соц. панели: \"" + socialKey + "\"");
                    return;
                }

                int sw = ScreenGrab.ScreenWidth, sh = ScreenGrab.ScreenHeight;

                // Open the panel. If he already has it open this closes it,
                // which is why the next step OBSERVES the header rather than
                // assuming the panel is up: a closed panel simply misses and
                // the next pass, four seconds later, opens it again.
                try { PoeInput.Tap((ushort)scan); }
                catch (Exception ex)
                {
                    SayInviteBack("не нажалась клавиша соц. панели: " + ex.Message);
                    return;
                }

                // 1. the list header. Everything else is measured from it.
                int lx0 = InviteBack.Scale(InviteBack.ListBoxX0, InviteBack.RefW, sw);
                int ly0 = InviteBack.Scale(InviteBack.ListBoxY0, InviteBack.RefH, sh);
                int lx1 = InviteBack.Scale(InviteBack.ListBoxX1, InviteBack.RefW, sw);
                int ly1 = InviteBack.Scale(InviteBack.ListBoxY1, InviteBack.RefH, sh);

                Stencil listText = Stencil.FromText(Stencil.ListText);
                int headerX, headerY, headerScore;
                if (!WaitForText(listText, lx0, ly0,
                                 lx1 - lx0 + 1, ly1 - ly0 + 1, InviteBack.PanelWaitMs,
                                 out headerX, out headerY, out headerScore))
                {
                    GiveUp(scan, "не нашёл \"Invitation Received\" - панель не открылась?");
                    return;
                }

                // 2. the first invite row, a measured offset below the header.
                //    Only the FIRST row, ever: a second pending invite is the
                //    next pass's problem, and counting rows is how a party
                //    member gets right-clicked instead.
                int rowX, rowY;
                Stencil.RowBelowHeader(headerX, headerY, sh, InviteBack.RefH, out rowX, out rowY);

                if (!PoeMouse.ClickAt(rowX, rowY, true, out error))
                {
                    GiveUp(scan, "не вышло нажать по строке: " + error);
                    return;
                }

                // 3. INVITE TO PARTY, in the menu that just opened at the
                //    cursor. Hunted around the point we clicked, not at a
                //    fixed place: the menu follows the cursor.
                int mx0 = rowX - InviteBack.MenuLeftOfClick;
                int my0 = rowY - InviteBack.MenuAboveClick;
                if (mx0 < 0) mx0 = 0;
                if (my0 < 0) my0 = 0;
                int mw = InviteBack.MenuLeftOfClick + InviteBack.MenuRightOfClick;
                int mh = InviteBack.MenuAboveClick + InviteBack.MenuBelowClick;

                Stencil inviteText = Stencil.FromText(Stencil.InviteText);
                int inviteX, inviteY, inviteScore;
                if (!WaitForText(inviteText, mx0, my0, mw, mh,
                                 InviteBack.MenuWaitMs,
                                 out inviteX, out inviteY, out inviteScore))
                {
                    GiveUp(scan, "не нашёл \"INVITE TO PARTY\" в меню");
                    return;
                }

                // 4. THE gate, again, in the instant before the invite goes
                //    out. Everything above took time; the party may be full by
                //    now, and a sixth invite is a slot he paid for.
                if (!InviteBack.MayRun(inviteBackOn, RoundLive(), PartyIsFull(), StillTheGame(),
                                       true, now, DateTime.MinValue, 0))
                {
                    GiveUp(scan, "пати заполнилась, пока открывалось меню - не зову");
                    return;
                }

                if (!PoeMouse.ClickAt(inviteX, inviteY, false, out error))
                {
                    GiveUp(scan, "не вышло нажать \"INVITE TO PARTY\": " + error);
                    return;
                }

                invitesBack++;
                SayInviteBack("позвал в ответ (#" + invitesBack + ")");

                // 5. DECLINE, so the handled invite leaves the list and does
                //    not push every row below it down next time. Scoped to the
                //    row's own box: DECLINE is on screen twice while a notice
                //    is up, and a whole-frame search would refuse.
                int dx0 = headerX + InviteBack.DeclineRightOfHeader;
                int dy0 = headerY + InviteBack.DeclineBelowHeader;
                Stencil declineText = Stencil.FromText(Stencil.DeclineText);
                int declineX, declineY, declineScore;
                if (!WaitForText(declineText, dx0, dy0,
                                 InviteBack.DeclineSpanX, InviteBack.DeclineSpanY,
                                 InviteBack.RowWaitMs,
                                 out declineX, out declineY, out declineScore))
                {
                    GiveUp(scan, "позвал, но не нашёл \"DECLINE\" - приглашение осталось в списке");
                    return;
                }

                if (!PoeMouse.ClickAt(declineX, declineY, false, out error))
                {
                    GiveUp(scan, "позвал, но не вышло убрать приглашение: " + error);
                    return;
                }

                ClosePanel(scan);
            }
            catch (Exception ex)
            {
                // The watcher thread must survive anything that happens here.
                J(Journal.Error, "invite-back sequence failed: " + ex);
                SayInviteBack("сорвалось: " + ex.Message);
            }
            finally
            {
                // The cursor goes back on every way out of this method,
                // including a throw - except one: the moment the game stopped
                // being the window in front, the cursor is his again. He
                // alt-tabbed and has moved it himself since, so putting it
                // back where it was would be fighting him. That exception is
                // decided here, once, and this is the only place in the
                // program that moves the cursor without clicking.
                if (haveCursor && StillTheGame())
                    PoeMouse.MoveTo(backX, backY, out error);
            }
        }

        // ---- handing the party over to the runner --------------------------
        //
        // His own flow: four buyers are recruited, the runner is invited as the
        // fifth, the runner is made leader, the owner says so in chat and
        // leaves. The dangerous step is the middle one, because KICK FROM
        // PARTY sits 45 pixels under PROMOTE TO LEADER on the same plate.
        //
        // Nothing here decides where to click. Promote.Aim does, from two
        // independent readings - the caption on the plate, twice in a row, and
        // the player's name in the menu's header - and this code only carries
        // out a point Aim returned. On any refusal it closes the menu and
        // writes down why.
        private bool promoteOn;
        private string runnerNick = "";
        private GameEyes eyes;
        private ScreenEyes screenEyes;
        private int promoteDy = Promote.Unknown;
        private DateTime lastPromoteTry = DateTime.MinValue;
        private volatile bool promoteBusy;
        private int handovers;

        // The reader is loaded exactly once, at start-up, and a failure is
        // visible rather than fatal: no model.bin means the program runs with
        // its eyes shut and says so, it does not fall over.
        private void LoadEyes()
        {
            try
            {
                eyes = GameEyes.Load(GameEyes.DefaultModelPath());
                screenEyes = new ScreenEyes(eyes, StillTheGame);
                if (eyes.Available)
                    J(Journal.Screen, "eyes loaded from " + GameEyes.DefaultModelPath());
                else
                {
                    J(Journal.Error, "eyes off: " + eyes.Why);
                    SayScreen("чтение экрана выключено: " + eyes.Why);
                }
            }
            catch (Exception ex)
            {
                eyes = null;
                screenEyes = null;
                J(Journal.Error, "eyes failed to load: " + ex);
                SayScreen("чтение экрана выключено: " + ex.Message);
            }
        }

        // The heartbeat, so eyes that quietly stopped seeing are visible as
        // such instead of looking like a party that never fills.
        private string EyesNote()
        {
            return eyes == null ? "глаза не созданы" : eyes.Heartbeat(DateTime.Now);
        }

        // Somebody other than him is on the panel. It does NOT mean the runner
        // is there - only reading the name can say that, and that is what Aim
        // does before anything is clicked.
        private bool PartyHasOthers()
        {
            return PanelReady() && screenSeen > 0;
        }

        private void SayPromote(string what)
        {
            LogGameSaid("promote", what);
        }

        // Every button that has to look at the screen goes through here: the
        // press itself put this window in front, so the work waits until he
        // has switched back to the game, and is abandoned if he does not.
        private void AfterSwitchToGame(string what, Action work)
        {
            if (StillTheGame()) { work(); return; }

            SayScreen(what + ": переключись в " + WindowTitleWanted()
                + " - жду " + (GameFocus.WaitMs / 1000) + " с");
            J(Journal.Calib, what + ": waiting for the game to come forward");

            var wait = new Thread(delegate()
            {
                bool came = GameFocus.WaitFor(StillTheGame, GameFocus.WaitMs, GameFocus.StepMs);
                try
                {
                    BeginInvoke(new Action(delegate()
                    {
                        if (came) work();
                        else
                        {
                            SayScreen(what + ": игра так и не вышла вперёд - ничего не делал");
                            J(Journal.Calib, what + ": the game never came forward");
                        }
                    }));
                }
                catch (Exception) { }
            });
            wait.IsBackground = true;
            wait.Start();
        }

        private void HandOver()
        {
            if (promoteBusy) { SayPromote("передача уже идёт"); return; }

            if (!promoteOn)
            {
                SayPromote("передача лидерства выключена - поставь галочку");
                return;
            }
            string who = runnerNick == null ? "" : runnerNick.Trim();
            if (who.Length == 0)
            {
                SayPromote("не указан аккаунт бегуна - впиши его в поле рядом");
                return;
            }
            string blind = screenEyes == null ? "глаза не загружены" : screenEyes.Blind;
            if (blind.Length > 0)
            {
                SayPromote("не могу читать экран: " + blind);
                return;
            }
            if (!PanelReady())
            {
                SayPromote("панель пати не откалибрована - нажми Calibrate");
                return;
            }
            if (!PartyHasOthers())
            {
                SayPromote("на панели никого нет, некому передавать");
                return;
            }

            promoteBusy = true;
            var t = new Thread(delegate() { HandOverWorker(who); });
            t.IsBackground = true;
            t.Start();
        }

        private void HandOverWorker(string who)
        {
            int backX = 0, backY = 0;
            bool haveCursor = PoeMouse.Where(out backX, out backY);
            string error = "";

            try
            {
                PanelShape p = PanelNow();
                int rows = screenSeen;
                if (rows > PanelRows) rows = PanelRows;

                // How many "has become a leader" notices are on screen BEFORE
                // anything is clicked. The handover is confirmed by this
                // number going up, so a stale notice from an earlier round
                // cannot pass for this one.
                int leadersBefore = Promote.LeaderNotices(screenEyes,
                    ScreenGrab.ScreenWidth, ScreenGrab.ScreenHeight, null);
                J(Journal.Screen, "handover: " + leadersBefore + " leader notice(s) on screen before the click");

                J(Journal.Party, "handover: looking for \"" + who + "\" among "
                    + rows + " row(s), panel row=" + p.Y0 + " pitch=" + p.Pitch);

                for (int row = 0; row < rows; row++)
                {
                    if (!StillTheGame())
                    {
                        SayPromote("игра перестала быть активным окном - остановился");
                        return;
                    }

                    // Only occupied rows are right-clicked. An empty slot is
                    // not part of the panel's picture, so a click there would
                    // land in the game world, where the right button is a
                    // skill.
                    int cx = (p.X0 + p.X1) / 2;
                    int cy = p.Y0 + row * p.Pitch + p.Pitch / 2;

                    if (!PoeMouse.ClickAt(cx, cy, true, out error))
                    {
                        SayPromote("не вышло открыть меню участника: " + error);
                        return;
                    }
                    J(Journal.Party, "handover: right-clicked row " + row + " at " + cx + "," + cy);

                    int sw = ScreenGrab.ScreenWidth, sh = ScreenGrab.ScreenHeight;
                    int atRow = row;
                    PromoteAim aim = Promote.Aim(screenEyes, cx, cy, sw, sh, promoteDy, who,
                        delegate(string line) { J(Journal.Screen, "handover row " + atRow + ": " + line); });

                    if (!aim.Found)
                    {
                        J(Journal.Party, "handover: row " + row + " refused - " + aim.Reason
                            + " (прочитано прямоугольников: " + aim.Looks + ")");
                        CloseMenu();
                        continue;
                    }

                    // The gate again, in the instant before the click: every
                    // reading above took time, and he may have alt-tabbed.
                    if (!Promote.MayRun(promoteOn, who.Length > 0,
                                        screenEyes.Blind.Length == 0, StillTheGame(),
                                        true, DateTime.Now, DateTime.MinValue, 0))
                    {
                        J(Journal.Party, "handover: gate closed while the menu was opening");
                        CloseMenu();
                        return;
                    }

                    if (!PoeMouse.ClickAt(aim.ClickX, aim.ClickY, false, out error))
                    {
                        SayPromote("нашёл кнопку, но не вышло нажать: " + error);
                        CloseMenu();
                        return;
                    }

                    handovers++;
                    lastPromoteTry = DateTime.Now;

                    // The offset from the right-click to the plate is now
                    // known: the next handover costs a couple of readings
                    // instead of up to a hundred.
                    if (promoteDy != aim.Dy)
                    {
                        promoteDy = aim.Dy;
                        J(Journal.Screen, "handover: menu offset learned, dy=" + aim.Dy);
                        try { BeginInvoke(new Action(SaveQuietly)); }
                        catch (Exception) { }
                    }

                    J(Journal.Party, "handover: clicked PROMOTE TO LEADER at "
                        + aim.ClickX + "," + aim.ClickY + " for \"" + aim.Who
                        + "\" (#" + handovers + ")");
                    // The notice arrives after a server round trip, so the
                    // stack is read again until the count has gone up or the
                    // time is out - the notice itself is the only thing there
                    // is to wait on.
                    bool told = false;
                    int until = Environment.TickCount + HandoverCheckMs;
                    while (!told && Environment.TickCount - until < 0)
                    {
                        int now = Promote.LeaderNotices(screenEyes, sw, sh,
                            delegate(string line) { J(Journal.Screen, "handover notice " + line); });
                        told = now > leadersBefore;
                    }
                    J(Journal.Party, told
                        ? "handover CONFIRMED by a new leader notice"
                        : "handover NOT confirmed: no new leader notice within "
                          + (HandoverCheckMs / 1000) + " s");
                    SayPromote(told
                        ? "передал лидерство (#" + handovers + ") - игра подтвердила"
                        : "нажал \"" + Promote.LeaderCaption + "\" (#" + handovers
                          + "), но подтверждения в оповещениях не увидел - проверь сам");
                    return;
                }

                SayPromote("ни у кого из " + rows + " в пати аккаунт не \"" + who + "\" - ничего не нажимал");
                J(Journal.Party, "handover: nobody on the panel is the runner, nothing clicked");
            }
            catch (Exception ex)
            {
                J(Journal.Error, "handover failed: " + ex);
                SayPromote("сорвалось: " + ex.Message);
            }
            finally
            {
                promoteBusy = false;
                if (haveCursor && StillTheGame())
                    PoeMouse.MoveTo(backX, backY, out error);
            }
        }

        // Escape, and only after a right-click that was meant to open a menu.
        // Whether it closes PoE's context menu rather than opening the game's
        // own menu has NOT been checked in a live game - it is written down
        // here so the first run can check it.
        private void CloseMenu()
        {
            try
            {
                PoeInput.Tap(PoeInput.SC_ESC);
                J(Journal.Party, "handover: Escape sent to close the menu");
            }
            catch (Exception ex) { J(Journal.Error, "handover: Escape failed: " + ex); }
        }

        // How long the notice stack is watched after the click. The check
        // itself is Promote.LeaderNotices, before and after.
        public const int HandoverCheckMs = 5000;

        // ---- learning the invite notification -----------------------------
        //
        // The notification sits in the top-right band, above the minimap, and
        // notices stack there - so where it lands depends on what else just
        // happened. Nothing can be baked for it. The button below is pressed
        // twice: once with no invite on screen, which remembers the band, and
        // once with an invite up, which diffs the two and keeps what appeared.
        //
        // The baseline is deliberately NOT saved to the profile: a background
        // from last week is a background of another zone, another time of day
        // and another notice stack. One press to take it costs him nothing.
        private const int NoticeBandW = 560;
        private const int NoticeBandH = 320;

        private byte[] noticeBaseline;
        private int noticeBaseW, noticeBaseH;
        private int invCalPresses;

        // The right-hand band, in screen pixels. Taken from the real screen
        // size rather than 1920 so another monitor samples its own corner.
        private bool NoticeBand(out int x, out int y, out int w, out int h)
        {
            int sw = ScreenGrab.ScreenWidth, sh = ScreenGrab.ScreenHeight;
            w = NoticeBandW;
            h = NoticeBandH;
            x = sw - w;
            y = 0;
            if (sw <= 0 || sh <= 0 || x < 0) { x = 0; y = 0; w = 0; h = 0; return false; }
            if (h > sh) h = sh;
            return true;
        }

        private void CalibrateInvites()
        {
            invCalPresses++;
            string tag = " #" + invCalPresses;

            int bx, by, bw, bh;
            if (!NoticeBand(out bx, out by, out bw, out bh))
            {
                SayScreen("не видно экрана" + tag);
                return;
            }

            int w, h;
            string error;
            byte[] grey = ScreenGrab.GreyStrip(bx, by, bw, bh, out w, out h, out error);
            if (grey == null)
            {
                string dead = "не вышло снять экран: " + error + tag;
                SayScreen(dead);
                LogGameSaid("invite-back", "calibrate" + tag + ": " + dead);
                return;
            }

            if (noticeBaseline == null || noticeBaseW != w || noticeBaseH != h)
            {
                noticeBaseline = grey;
                noticeBaseW = w;
                noticeBaseH = h;
                string said = "запомнил фон " + w + "x" + h
                    + ". Теперь пусть кто-нибудь позовёт тебя в пати - и нажми ещё раз"
                    + tag;
                SayScreen(said);
                LogGameSaid("invite-back", "calibrate" + tag + ": baseline taken");
                return;
            }

            Stencil got = InviteBack.Harvest(noticeBaseline, grey, w, h,
                InviteBack.NoticeChange, out error);
            if (got.W == 0)
            {
                // The baseline is kept: he can press again with the invite up
                // without re-taking the background.
                string refused = error + tag;
                SayScreen(refused);
                LogGameSaid("invite-back", "calibrate" + tag + " refused: " + error);
                return;
            }

            stencilNotice = Stencil.ToText(got);
            noticeBaseline = null;      // the next press starts a fresh pair
            SayScreen("приглашение запомнено: " + got.W + "x" + got.H + tag);
            LogGameSaid("invite-back", "calibrate" + tag + ": learnt "
                + got.W + "x" + got.H);
            SaveQuietly();
        }

        // The notice the program actually looks for: the one he harvested if
        // there is one, otherwise the one baked in at 1920x1080. The baked one
        // is what makes the feature work out of the box - he should not have
        // to press anything before it does its job on the owner's own monitor.
        private Stencil NoticeStencil()
        {
            if (!string.IsNullOrEmpty(stencilNotice))
            {
                Stencil mine = Stencil.FromText(stencilNotice);
                if (mine.W > 0) return mine;
            }
            return Stencil.FromText(Stencil.NoticeText);
        }

        // The calibration line is one short line most of the time and three
        // long ones right after a refusal. Reserving three lines left an empty
        // hole in the middle of the section, so the label takes the height it
        // needs and everything below it moves with it.
        private void FitScreenNote()
        {
            if (lblScreen == null || pageAdvanced == null) return;

            int want = TextRenderer.MeasureText(
                lblScreen.Text, lblScreen.Font,
                new Size(lblScreen.Width, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 4;

            if (want < 20) want = 20;
            if (want > ScreenNoteLines * 18) want = ScreenNoteLines * 18;

            int delta = want - lblScreen.Height;
            if (delta == 0) return;

            int below = lblScreen.Bottom;
            lblScreen.Height = want;
            foreach (Control c in pageAdvanced.Controls)
                if (c != lblScreen && c.Top >= below) c.Top += delta;

            // The page just got taller (or shorter) and the scrollbar does not
            // know. Without this the owner cannot reach what moved: a one-line
            // reading is visible, the three-line one a calibration actually
            // writes falls past the last reachable pixel, and the line looks
            // dead - "works, then stops working", in his words, on 2026-12-22.
            if (advScroll != null) advScroll.AfterLayoutMeasured(PageBottomGutter);
        }

        private void SayScreen(string text)
        {
            screenNote = text;
            if (lblScreen == null || lblScreen.IsDisposed) return;
            try
            {
                if (lblScreen.InvokeRequired)
                {
                    lblScreen.BeginInvoke((MethodInvoker)delegate { SayScreen(text); });
                    return;
                }
                lblScreen.Text = "Экран: " + text;
                FitScreenNote();
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private string ScreenStatus()
        {
            if (screenNote.Length > 0) return "Экран: " + screenNote;
            if (panel.Pitch <= 0) return "Экран: не откалибровано.";
            return "Экран: строка " + panel.Y0 + ", шаг " + panel.Pitch + ", готово.";
        }

        // Somebody left and the owner asked for the round to carry on. The
        // round itself is NOT restarted - the clock, the counters and the
        // Telegram message all belong to the round that is still running - only
        // the spam cycle is put back to work.
        private void ResumeMacro(string why)
        {
            // The engine decided on the watcher thread; he may have pressed
            // Stop in the same instant. His stop wins.
            if (!runOn)
            {
                J(Journal.Cycle, "resume refused - the owner stopped the run: " + why);
                return;
            }
            stopPending = false;
            stopReason = "";
            J(Journal.Cycle, "resume: " + why);
            UpdateStatus("Running again - " + why);
            if (!workerRunning) LaunchWorker(false);
        }

        // Settings -> live state, including the one value the classifier reads
        // from a static. Called by BuildUi, so the ctor, a theme switch and a
        // profile load all go through it.
        private void AdoptInviteSettings(Settings cfg)
        {
            if (cfg == null) return;
            cfg.NormaliseInvite();
            inviteOn = cfg.InviteOn;
            if (!inviteOn && !feedWanted && watcherRunning) StopWatcher(null);   // nobody is left who wants the log
            inviteSlots = cfg.InviteSlots;
            onlyGameFull = cfg.InviteOnlyGameFull;
            // The two message ids belong to one bot and one chat. A profile
            // saved on another evening carries ids that may point at nothing,
            // or at somebody else's chat - so they are only adopted when the
            // bot or the chat actually changes, or when there is nothing live
            // to keep.
            bool sameChat = string.Equals(tgToken ?? "", cfg.TgToken ?? "", StringComparison.Ordinal)
                         && string.Equals(tgChat ?? "", cfg.TgChat ?? "", StringComparison.Ordinal);
            tgOn = cfg.TgOn;
            tgDaily = cfg.TgDaily;
            tgQuestions = cfg.TgQuestions;
            tgSummaryDay = cfg.TgSummaryDay == null ? "" : cfg.TgSummaryDay;
            tgToken = cfg.TgToken;
            tgChat = cfg.TgChat;
            if (!sameChat || (tgStatusId == 0 && tgFullId == 0))
            {
                tgStatusId = cfg.TgStatusId;
                tgFullId = cfg.TgFullId;
            }
            screenOn = cfg.ScreenOn;
            resumeOnLeave = cfg.ResumeOnLeave;
            inviteBackOn = cfg.InviteBackOn;
            promoteOn = cfg.PromoteOn;
            runnerNick = cfg.RunnerNick == null ? "" : cfg.RunnerNick;
            promoteDy = cfg.PromoteOffsetKnown ? cfg.PromoteDy : Promote.Unknown;
            socialKey = cfg.SocialKey == null ? "" : cfg.SocialKey;
            stencilNotice = cfg.StencilNotice == null ? "" : cfg.StencilNotice;
            PanelShape shape = new PanelShape();
            shape.Y0 = cfg.ScreenY0;
            shape.Pitch = cfg.ScreenPitch;
            shape.X0 = cfg.ScreenX0;
            shape.X1 = cfg.ScreenX1;
            shape.Edge = cfg.ScreenEdge;
            SetPanel(shape);
            gameLogPath = cfg.GameLogPath;
            characterName = cfg.CharacterName;
            ignoreList = cfg.IgnoreList;
            apiKey = cfg.ApiKey;
            apiModel = cfg.ApiModel;
            apiOn = cfg.ApiOn;
            vocab = (cfg.Words == null ? new Vocabulary() : cfg.Words).Repaired();
            wordsDeclined = Vocabulary.Clean(cfg.WordsDeclined);
            askPriceDiv = cfg.AskPriceDiv;
            followDecisions = !cfg.DecisionsNoFollow;

            // Loading a profile used to set the live vocabulary but leave the
            // running engine holding the previous one, so a whisper was
            // LABELLED by the new topics and ANSWERED from the old: a topic
            // the new profile has and the old one does not came back with no
            // answer at all. SyncEngineConfig puts both behind the same lock.
            SyncEngineConfig();
        }

        private void WorkerLoop(object state)
        {
            bool once = (bool)state;
            try
            {
                while (workerRunning)
                {
                    RunCfg c = Snapshot();
                    if (c == null || c.Steps.Count == 0) { PostStop("No steps defined."); return; }

                    if (PoeInput.PanicKeyDown()) { runOn = false; PostStop("Panic key pressed."); return; }

                    if (!GameFocused(c))
                    {
                        Post("Waiting for '" + c.WindowTitle + "'");
                        if (!SleepUnlessStopped(300)) break;
                        continue;
                    }

                    bool wrapped = OneStep(c);

                    // Between lines, never inside one. A stop the engine asked
                    // for is honoured here, after the queue has emptied.
                    if (ServeInbox(c)) return;

                    if (once && wrapped) { PostStop(null); return; }

                    int wait = wrapped ? c.CycleDelay : c.Steps[stepIndex].Delay;
                    if (!SleepUnlessStopped(wait + Jitter(c))) break;
                }
                PostStop(PoeInput.PanicKeyDown() ? "Panic key pressed." : null);
            }
            catch (Exception ex)
            {
                J(Journal.Error, "send failed: " + ex);
                PostStop("Send failed: " + ex.Message);
            }
        }

        private bool InitRun()
        {
            List<Step> parsed = ParseSteps(inpSteps.Text);
            if (parsed.Count == 0)
            {
                UpdateStatus("No steps defined on the Advanced tab.");
                return false;
            }
            // Editing the channel numbers must take effect without a Reset first.
            if (tradeNum < numTradeStart.Value || tradeNum > numMaxTrade.Value)
                tradeNum = numTradeStart.Value;

            if (CurrentMessage().Trim().Length == 0 && inpSteps.Text.Contains("{msg}"))
            {
                UpdateStatus("Слот " + (activePreset + 1) + " пустой — напиши в него сообщение.");
                return false;
            }
            return true;
        }

        private void LaunchWorker(bool once)
        {
            if (worker != null && worker.IsAlive) return;

            StashClipboard();          // borrowed for the whole run, given back on stop
            workerRunning = true;
            running = true;
            btnStart.Enabled = false;
            btnStop.Enabled = true;

            worker = new Thread(WorkerLoop);
            worker.IsBackground = true;
            // STA or the clipboard calls throw - OLE clipboard needs an STA thread.
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start(once);
        }

        private void StartMacro()
        {
            if (!InitRun()) return;
            stepIndex = 0;
            tradeNum = numTradeStart.Value;
            counter = numCounter.Value;

            // A new round: the invite counter resets here and nowhere else, and
            // the names that were waiting for a slot are the first ones out.
            stopPending = false;
            stopReason = "";
            lock (engineLock) { if (engine != null) engine.NewRound(DateTime.UtcNow); }
            J(Journal.Cycle, "start");
            string priceSays = PriceWarning(CurrentMessage(), askPriceDiv);
            if (priceSays.Length > 0)
            {
                Post(priceSays);
                J(Journal.App, "price mismatch: advert "
                    + PriceText(AdvertPrice(CurrentMessage()))
                    + " vs asking " + PriceText(askPriceDiv));
            }
            // Without this the second round never hears from the screen at
            // all: the poll reports only when the count CHANGES, so starting
            // a round with the same five people still in the party reads 5,
            // sees 5 again, says nothing, and the macro spams a full party
            // for the whole round.
            screenSeen = -1;
            roundOpen = true;
            runOn = true;
            EnsureTgPoller();
            DrainEngine();
            if (clockTimer != null) clockTimer.Start();
            TgNewRound();
            // Clear the last round's fill time straight away: without this it
            // stays on screen until the next log line arrives, and reads as
            // this round's.
            RefreshInvitePanes();

            LaunchWorker(false);
            UpdateStatus("Работает");
        }

        private void StopMacro()
        {
            StopMacro("Остановлен");
        }

        // The visible Stop, and F9. It stops the spam cycle and nothing else.
        //
        // It used to stop the watcher and untick the switch as well, which looked
        // like the checkbox turning itself off while buyers were writing. That
        // bought no safety: an invite or an answer only ever reaches the game
        // through the send inbox, and the inbox is drained by the cycle worker.
        // With the cycle stopped nothing can be typed at all, so the watcher may
        // keep reading the log, and the switch keeps meaning what the owner set
        // it to. Anything queued meanwhile ages out on its own.
        private void StopAll()
        {
            // Only the button closes the round. StopMacro alone must not:
            // the cycle stops by itself at the fifth invite, and that is the
            // moment the party is still filling and most needs watching.
            roundOpen = false;
            runOn = false;
            StopTgPoller();
            StopMacro();
        }

        // Never joins the worker: it calls Invoke, so waiting here would deadlock.
        private void StopMacro(string reason)
        {
            workerRunning = false;
            running = false;
            J(Journal.Cycle, "stop: " + (string.IsNullOrEmpty(reason) ? "Stopped." : reason));
            // Freeze the run clock where it stands, then redraw once and let the
            // ticker go: a frozen number needs no timer behind it.
            lock (engineLock) { if (engine != null) engine.StopRound(DateTime.UtcNow); }
            if (clockTimer != null) clockTimer.Stop();
            RefreshDecisionPane();
            TgPushRound(true);
            RestoreClipboard();        // give the owner his clipboard back, once
            if (btnStart != null) btnStart.Enabled = true;
            if (btnStop != null) btnStop.Enabled = false;
            UpdateStatus(string.IsNullOrEmpty(reason) ? "Stopped." : reason);
        }

        // One hotkey press = one full cycle (join channel + post), then advance.
        private void ManualCycle()
        {
            if (!InitRun()) return;
            stepIndex = 0;
            LaunchWorker(true);
            UpdateStatus("Отправляю круг");
        }

        // The form is borderless, so Windows draws no resize frame. Report the
        // outer few pixels as frame edges and the OS handles the drag itself.
        // FormBorderStyle.None strips WS_THICKFRAME, and without it Windows will not
        // resize the window at all - neither a hit-test result nor WM_NCLBUTTONDOWN
        // does anything. Put the sizing frame back; it stays invisible on a
        // borderless form, but the window manager will now honour a drag.
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style |= 0x00040000;   // WS_SIZEBOX / WS_THICKFRAME
                return cp;
            }
        }

        private const int WM_NCHITTEST = 0x0084;
        private const int HTCLIENT = 1;
        private const int HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13,
                          HTTOPRIGHT = 14, HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;
        private const int GripSize = 6;

        private int HitTestEdge(Point screenPoint)
        {
            Point p = PointToClient(screenPoint);
            bool left = p.X <= GripSize;
            bool right = p.X >= ClientSize.Width - GripSize;
            bool top = p.Y <= GripSize;
            bool bottom = p.Y >= ClientSize.Height - GripSize;

            if (top && left) return HTTOPLEFT;
            if (top && right) return HTTOPRIGHT;
            if (bottom && left) return HTBOTTOMLEFT;
            if (bottom && right) return HTBOTTOMRIGHT;
            if (left) return HTLEFT;
            if (right) return HTRIGHT;
            if (top) return HTTOP;
            if (bottom) return HTBOTTOM;
            return HTCLIENT;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                if ((int)m.Result == HTCLIENT)
                {
                    int lp = m.LParam.ToInt32();
                    var screen = new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF));
                    m.Result = (IntPtr)HitTestEdge(screen);
                }
                return;
            }

            if (m.Msg == WM_HOTKEY)
            {
                // A rebind in progress must not also trigger the macro.
                if ((hkStart != null && hkStart.Capturing) || (hkStop != null && hkStop.Capturing)
                    || (hkMacro != null && hkMacro.Capturing))
                {
                    base.WndProc(ref m);
                    return;
                }

                int id = m.WParam.ToInt32();
                if (id == HK_START)
                {
                    if (chkManual.Checked) ManualCycle();
                    else if (running) { runOn = false; StopMacro(); }
                    else StartMacro();
                }
                else if (id == HK_STOP)
                {
                    StopAll();
                }
                else if (id >= HK_MACRO_BASE && id < HK_MACRO_BASE + Settings.MacroCount)
                {
                    RunMacro(id - HK_MACRO_BASE);
                }
            }
            base.WndProc(ref m);
        }

        private Settings CaptureSettings()
        {
            return new Settings
            {
                Message = presets[0].Text,
                Presets = presets,
                ActivePreset = activePreset,
                RotatePool = chkRotate.Checked,
                ChannelCommand = inpCommand.Text,
                MessageTag = inpTag.Text,
                AlwaysOnTop = chkTop.Checked,
                StartKey = (int)hkStart.Key,
                StopKey = (int)hkStop.Key,
                Steps = inpSteps.Text,
                MaxTrade = numMaxTrade.Value,
                TradeStart = numTradeStart.Value,
                CycleDelayMs = numCycle.Value,
                JitterMs = numJitter.Value,
                CharDelayMs = numCharDelay.Value,
                OpenChatDelay = numOpenDelay.Value,
                PreSendDelay = numPreSend.Value,
                UseClipboard = chkClipboard.Checked,
                ClearChatBox = chkClear.Checked,
                CloseChatAfter = chkClose.Checked,
                Counter = numCounter.Value,
                CounterStep = numCounterStep.Value,
                OnlyWhenFocused = chkFocus.Checked,
                WindowTitle = inpWindow.Text,
                WindowWidth = ClientSize.Width,
                WindowHeight = ClientSize.Height,
                LastProfile = currentProfile,
                Macros = macros,
                ManualMode = chkManual.Checked,
                DarkTheme = darkTheme,

                // Anything added above and forgotten here is lost on a theme
                // switch - WiringTests asserts every one of these round-trips.
                InviteOn = inviteOn,
                InviteSlots = inviteSlots,
                InviteOnlyGameFull = onlyGameFull,
                TgOn = tgOn,
                TgDaily = tgDaily,
                TgQuestions = tgQuestions,
                TgSummaryDay = tgSummaryDay ?? "",
                TgToken = inpTgToken != null ? inpTgToken.Text : tgToken,
                TgChat = tgChat,
                TgStatusId = tgStatusId,
                TgFullId = tgFullId,
                ScreenOn = screenOn,
                ResumeOnLeave = resumeOnLeave,
                InviteBackOn = inviteBackOn,
                PromoteOn = promoteOn,
                RunnerNick = runnerNick,
                PromoteOffsetKnown = promoteDy != Promote.Unknown,
                PromoteDy = promoteDy == Promote.Unknown ? 0 : promoteDy,
                SocialKey = socialKey,
                StencilNotice = stencilNotice,
                ScreenY0 = panel.Y0,
                ScreenPitch = panel.Pitch,
                ScreenX0 = panel.X0,
                ScreenX1 = panel.X1,
                ScreenEdge = panel.Edge,
                GameLogPath = gameLogPath,
                CharacterName = characterName,
                IgnoreList = ignoreList,
                ApiKey = apiKey,
                ApiModel = apiModel,
                ApiOn = apiOn,
                Words = vocab,
                WordsDeclined = wordsDeclined,
                DecisionsNoFollow = !FollowingDecisions(),
                AskPriceDiv = askPriceDiv
            };
        }

        private void SaveSettings()
        {
            try
            {
                CaptureSettings().Save();
                UpdateStatus("Настройки сохранены");
            }
            catch (Exception ex)
            {
                J(Journal.Error, "settings not saved: " + ex.Message);
                UpdateStatus("Не удалось сохранить настройки: " + ex.Message);
            }
        }
    }

    // The day's picture allowance. A bad evening must not fill the owner's disk,
    // so a day keeps twenty; the counter starts again when the date changes.
    internal sealed class ShotBudget
    {
        public const int PerDay = 120;
        private readonly object gate = new object();
        private string day = "";
        private int kept;

        private static string DayOf(DateTime when)
        {
            return when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public bool TryTake(DateTime when)
        {
            lock (gate)
            {
                string d = DayOf(when);
                if (d != day) { day = d; kept = 0; }
                if (kept >= PerDay) return false;
                kept++;
                return true;
            }
        }

        // A picture that could not be written did not use up the allowance.
        public void GiveBack(DateTime when)
        {
            lock (gate)
            {
                if (DayOf(when) == day && kept > 0) kept--;
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
