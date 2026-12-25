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
        // Taking hagglers (payment-collection design, section 6). Zero is what a
        // profile written before these existed deserialises to - and zero must
        // mean "the design's default", never "no discount allowed" or "take
        // everybody at once". Normalise() below turns every zero into the
        // default, and the three boxes never offer zero, so nothing of his own
        // is ever mistaken for an old profile.
        [DataMember] public int HaggleDiscountDiv;
        [DataMember] public double HaggleAfterMinutes;
        [DataMember] public int HaggleChancePercent;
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

        // "Keep inviting and answering while the spam is stopped" (handover
        // design v5, Q2). Off on every profile that predates it, and off on a
        // fresh install: a Stop means stop, in his own words, and the box is
        // the only thing that lets a line be typed with no run behind it.
        [DataMember] public bool TypeWhenStopped;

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

        // The AUTOMATIC handover (handover design v5, section 9). Every one of these reads as off or empty
        // out of a profile that predates it, and that is the safe answer: with AutoHandover false nothing
        // watches, nothing is invited and nothing is clicked. HandoverSay is null in an old file, which
        // NormaliseInvite turns into the built-in line - "" is the owner's own "say nothing" and is kept.
        [DataMember] public bool AutoHandover;
        [DataMember] public string RunnerChar = "";
        [DataMember] public string HandoverSay;         // null = the built-in line, "" = say nothing
        [DataMember] public bool AutoNextRound;
        [DataMember] public int NextRoundMinutes;       // wall-clock minutes after leaving; 0 = at once

        // The two pastes (backlog from the field, items 1 and 2) and the key that raises the window
        // (item 3). Every one of these reads out of a profile that predates them as off, empty or
        // unbound, and that is the safe answer: the program has never written in his party chat
        // unasked. The two texts are null in an old file, which Pastes.TextOr turns into the
        // built-in block - "" is the owner's own "say nothing" and is kept, exactly as HandoverSay
        // above does it. BossLines reads the same way as the two texts: null in a profile that
        // predates it, or in one written before the fragments were known, means "the built-in
        // fragments of Zarokh's death lines" (Pastes.BossLinesDefault), while "" is the owner's own
        // "never fire" and is kept. The boss paste's own switch still ships OFF.
        [DataMember] public bool PastePartyFullOn;
        [DataMember] public string PastePartyFull;      // null = the built-in briefing, "" = nothing
        [DataMember] public bool PasteBossDeadOn;
        [DataMember] public string PasteBossDead;       // null = the built-in line, "" = nothing
        [DataMember] public string BossLines;           // null = the built-in fragments; "" = never fires
        // How long the briefing waits after the party fills. 0 is a LEGAL value ("right after the
        // stop"), so 0 cannot also mean "never saved": the flag beside it says which it is, exactly
        // as PromoteOffsetKnown does above. An old profile reads Known=false and is given
        // Pastes.PartyFullDelayDefault.
        [DataMember] public bool PastePartyFullDelayKnown;
        [DataMember] public int PastePartyFullDelaySec;
        [DataMember] public int ShowKey;                // 0 = Keys.None = the bind is off

        // The two pastes by hand. 0 = Keys.None = no bind, which is the default: a key nobody
        // asked for must not be taken from the game.
        [DataMember] public int PastePartyFullKey;
        [DataMember] public int PasteBossDeadKey;

        // The overlay over the game's chat. Off, and with a zero rectangle, on every profile that
        // predates it - and off is the only safe answer: the program has never drawn over his game
        // before. A zero or impossible rectangle means "never placed": NormaliseInvite puts the
        // measured default (the chat box at its minimum height, x 0..701 y 560..829) back.
        [DataMember] public bool OverlayOn;
        [DataMember] public int OverlayX;
        [DataMember] public int OverlayY;
        [DataMember] public int OverlayW;
        [DataMember] public int OverlayH;

        // The Widgets page (overlay brief section 1 point 6). Every field here reads out of a profile that
        // predates it as "exactly what the overlay does today": the four filters are stored INVERTED, so
        // false = the line is SHOWN, FeedOthersGlobal false = Trade, and a glass or a scale of 0 means
        // "never set" - NormaliseInvite puts 100 (solid, normal size) back.
        [DataMember] public bool FeedHideMine;
        [DataMember] public bool FeedHideWhispersOut;
        [DataMember] public bool FeedHideWhispersIn;
        [DataMember] public bool FeedHideOthers;
        [DataMember] public bool FeedOthersGlobal;
        [DataMember] public int OverlayGlass;          // percent, 100 = solid
        [DataMember] public int OverlayScale;          // percent of the feed's normal text size

        // How far he has dragged the overlay's player list from its anchor beside the game's party
        // panel. Zero is the anchor itself, which is also what an old profile deserialises to - and
        // the anchor is the right place to start, so nothing has to repair it.
        // Collecting payment: the bind he presses, how many rounds it walks the unpaid, and the one
        // reminder it whispers. A key of 0 is Keys.None, which is the bind switched off; rounds of 0
        // is "never set" and means 3; a null reminder is the built-in line, "" is "say nothing".
        [DataMember] public int CollectKey;
        [DataMember] public int CollectRounds;
        [DataMember] public string CollectRemind;

        [DataMember] public int PayDx;
        [DataMember] public int PayDy;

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
            if (RunnerChar == null) RunnerChar = "";
            // null = an old profile that never had the field: the owner gets the built-in line, which the
            // box then shows him. "" is his own answer ("say nothing") and survives untouched (K#12).
            if (HandoverSay == null) HandoverSay = MainForm.HandoverSayDefault;
            if (NextRoundMinutes < 0) NextRoundMinutes = 0;
            if (NextRoundMinutes > MainForm.NextRoundMinutesMax) NextRoundMinutes = MainForm.NextRoundMinutesMax;
            if (ApiKey == null) ApiKey = "";
            if (string.IsNullOrEmpty(ApiModel)) ApiModel = DefaultApiModel;
            if (AskPriceDiv <= 0) AskPriceDiv = Classifier.OwnerPriceDiv;
            HaggleDiscountDiv = Clamp(HaggleDiscountDiv,
                InviteConfig.HaggleDiscountMin, InviteConfig.HaggleDiscountMax,
                InviteConfig.DefaultHaggleDiscountDiv);
            if (HaggleAfterMinutes <= 0) HaggleAfterMinutes = InviteConfig.DefaultHaggleAfterMinutes;
            if (HaggleAfterMinutes > InviteConfig.HaggleAfterMinutesMax)
                HaggleAfterMinutes = InviteConfig.HaggleAfterMinutesMax;
            HaggleChancePercent = Clamp(HaggleChancePercent,
                InviteConfig.HaggleChanceMin, InviteConfig.HaggleChanceMax,
                InviteConfig.DefaultHaggleChancePercent);
            if (OverlayW <= 0 || OverlayH <= 0)
            {
                OverlayX = OverlayChatWindow.DefaultX;
                OverlayY = OverlayChatWindow.DefaultY;
                OverlayW = OverlayChatWindow.DefaultW;
                OverlayH = OverlayChatWindow.DefaultH;
            }
            OverlayGlass = Clamp(OverlayGlass, MainForm.GlassMin, MainForm.GlassMax, 100);
            OverlayScale = Clamp(OverlayScale, MainForm.ScaleMin, MainForm.ScaleMax, 100);
            Words = MigrateWords();
            AnswerRu = null;
            AnswerEn = null;
        }

        /// <summary>A percent out of a profile: 0 (or anything impossible) is "never set" and becomes
        /// fallback; everything else is kept inside its range.</summary>
        public static int Clamp(int value, int min, int max, int fallback)
        {
            if (value <= 0) return fallback;
            if (value < min) return min;
            return value > max ? max : value;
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
            // A profile saved before section 6 existed carries zeros here, and
            // DataContractJsonSerializer skips the field initialisers: read the
            // zeros as the design's defaults, exactly as Normalise() does, so an
            // un-normalised Settings cannot quietly disable the haggle rule.
            cfg.AllowedDiscountDiv = Clamp(HaggleDiscountDiv,
                InviteConfig.HaggleDiscountMin, InviteConfig.HaggleDiscountMax,
                InviteConfig.DefaultHaggleDiscountDiv);
            cfg.HaggleAfterMinutes = HaggleAfterMinutes > 0
                ? Math.Min(HaggleAfterMinutes, InviteConfig.HaggleAfterMinutesMax)
                : InviteConfig.DefaultHaggleAfterMinutes;
            cfg.HaggleChancePercent = Clamp(HaggleChancePercent,
                InviteConfig.HaggleChanceMin, InviteConfig.HaggleChanceMax,
                InviteConfig.DefaultHaggleChancePercent);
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

    internal sealed partial class MainForm : Form
    {
        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private const int HK_MACRO_BASE = 10;

        private const int WM_HOTKEY = 0x0312;
        private const int HK_START = 1;
        private const int HK_STOP = 2;
        // Raises this window (backlog item 3). Beside HK_COLLECT (3), in MainForm.Collect.cs.
        private const int HK_SHOW = 4;
        // The two pastes, sent by hand (backlog: "по бинду и по автомату").
        private const int HK_PASTE_FULL = 5;
        private const int HK_PASTE_BOSS = 6;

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
        // His box: with it ticked the bot may keep inviting and answering while
        // the spam is stopped. The core reads its own live copy (5.2); this is
        // the UI's, and SyncTypeWhenStopped is the one road between them.
        private bool typeWhenStopped;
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
        // The whole panel fits in the first 160 columns and the first 900 rows
        // at 1080p; grabbing from the screen's own origin keeps the calibrated
        // numbers in screen coordinates, so they mean the same thing wherever
        // they are stored. Internal, not private: this band is what the overlay's
        // default place has to stay clear of, and its test says so by name.
        internal const int ScreenBandW = 160;
        internal const int ScreenBandH = 900;
        // The owner is not in the panel. One number, kept where the reader
        // lives, so a calibration and a count can never disagree about how
        // many rows a full party is.
        private const int PanelRows = PartyPanel.Slots;
        private int tgStatusId;
        private int tgFullId;
        // Which round the program is in. A push that only lands after the
        // owner has started the next round belongs to a round that is over,
        // and is taken away at once instead of being remembered as this one.
        private int tgRound;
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
        // Taking hagglers (design section 6). Mirrors like every other setting:
        // CaptureSettings reads these, never the controls.
        private int haggleDiscountDiv = InviteConfig.DefaultHaggleDiscountDiv;
        private double haggleAfterMinutes = InviteConfig.DefaultHaggleAfterMinutes;
        private int haggleChancePercent = InviteConfig.DefaultHaggleChancePercent;

        // ---- Invites tab widgets. Every handler below writes into the mirror
        // field above, never only into the control: CaptureSettings reads the
        // mirrors, so a control bound to nothing dies on a theme switch.
        private ShadCheck chkInvite, chkApi;
        private ShadInput inpLogPath, inpIgnore, inpApiKey, inpAskPrice;
        private ShadNumeric numSlots;
        // Taking hagglers - built by Page.SettingsHaggle.cs.
        private ShadNumeric numHaggleDiscount, numHaggleWait, numHaggleChance;
        private ShadCheck chkGameFull;
        private ShadCheck chkScreen;
        private ShadCheck chkResume;
        private ShadCheck chkTypeStopped;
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
        private ShadInput inpTgToken;
        private Label lblTg;
        private ShadSelect selModel, selTopic;
        private ShadButton btnVocab;
        private Label lblVocab;
        private ShadInput inpQueue, inpPending;
#pragma warning disable 169   // unused since phase D; declared until the final merge (docs/REDESIGN.md section 3)
        private Label lblCounters;
#pragma warning restore 169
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
        private volatile bool watcherRunning;
        private InviteEngine engine;
        private readonly object engineLock = new object();

        // The tail has a second reader: the overlay's chat feed. While the
        // overlay is open the log is read even with the auto-invite off, and
        // then the feed is the only one that gets the lines - WatcherLoop keeps
        // the engine out of it. Written on the UI thread, read on the watcher's.
        private volatile bool feedWanted;
        // The chat lines the overlay shows. Made in the constructor, before
        // the UI is built: building the Invites page can start the watcher,
        // and the watcher hands every line it reads to the feed.
        private readonly ChatFeed feed;

        // The engine emits Invite and StopCycle in the same batch for the fifth
        // invite. Stopping at once kills the sender before DrainInbox types
        // that fifth /invite - "invited 5" on screen, four invites in the game.
        // So the stop waits until the inbox is empty.
        private volatile bool stopPending;
        // How many earlier messages from the same person the last verdict saw.

        private string stopReason = "";
        private int activeMacro;
        private ShadButton[] macroChips;
        private ShadInput inpMacroName, inpMacroSteps;
        private HotkeyBox hkMacro;
        private ShadButton[] variantButtons;
#pragma warning disable 169   // unused since phase D; declared until the final merge (docs/REDESIGN.md section 3)
        private Panel pageMacros;
        private Panel pageInvites;
#pragma warning restore 169
        private ShadNumeric numMaxTrade, numTradeStart, numCycle, numOpenDelay,
                            numPreSend, numJitter, numCharDelay, numCounter, numCounterStep;
        private ShadCheck chkManual, chkClipboard, chkClear, chkClose, chkFocus, chkRotate, chkTop;
        private ShadButton btnReset, btnSave, btnLock;
        private bool uiLocked;
#pragma warning disable 169   // unused since phase D; declared until the final merge (docs/REDESIGN.md section 3)
        private ShadCard statusCard;
        private Label lblMaxCap, lblStartCap;
        private Label lblTiming;
#pragma warning restore 169
        private HotkeyBox hkStart, hkStop;
        // The key that raises this window (backlog item 3); see RebindShowHotkey below.
        private HotkeyBox hkShow;
        private ShadButton btnStart, btnStop;
        // The slot row's three buttons: fields, because they are packed from
        // the right edge and the window is resizable.
        private ShadButton btnDup, btnCopy, btnClear;
        private Label lblState, lblDetail;
#pragma warning disable 169   // unused since phase D; declared until the final merge (docs/REDESIGN.md section 3)
        private Panel pageBasic, pageAdvanced;
        // The themed scrollbars of the two pages that are longer than a screen.
        private ShadScroll advScroll, invScroll;
#pragma warning restore 169
        private ShadTitleBar titleBar;
        private volatile bool workerRunning;
        private List<Step> steps = new List<Step>();
        private volatile bool running;
        private int tradeNum = 1;
        private int counter = 1;
        private int cyclesDone;
        private int sentTotal;
        private readonly bool isAdmin;
        private string pendingStatus = "";
        // Set once a stop has written WHY the round stopped, cleared by the next message the owner
        // asked for (a Start, a watcher state, a preset copy - anything that comes through
        // UpdateStatus with text). While it stands, a line echo cannot displace the reason.
        //
        // volatile because PostEcho reads it on the SENDER thread to drop an echo that would be
        // refused anyway. That read decides nothing on its own - the refusal that counts is
        // EchoStatus's, on the UI thread - but a stale cached copy there would be a lie for no
        // reason, and a bool read is free.
        private volatile bool statusPinned;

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
            // One palette since the redesign (docs/REDESIGN.md D3): the light theme and its toggle are gone.
            Theme.P = Palette.Dark();

            Text = "PoE Chat Macro";   // taskbar / alt-tab; the bar itself is drawn
            FormBorderStyle = FormBorderStyle.None;
            // The window is one fixed size (docs/REDESIGN.md section 5): 560 x 518, or 560 x 96 collapsed to the
            // rail. wantedClient is the client size of the current state; a saved width and height are no longer
            // honoured. CreateParams adds WS_THICKFRAME to this borderless form and that frame does not exist until
            // the handle does, so OnHandleCreated applies the size again and pins the window to it.
            wantedClient = new Size(Kit.ClientW, Kit.ClientH);
            ClientSize = wantedClient;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = cfg.AlwaysOnTop;
            KeyPreview = true;
            DoubleBuffered = true;

            // The one sender, before the UI: BuildUi tells it about the "type
            // when stopped" box, and a form the suites build and never show must
            // still have something to post lines at (design v5, 5.1).
            sender = new ChatSender(this);

            feed = new ChatFeed(ChatFeed.DefaultCapacity, PostFeed);

            BuildUi(cfg);

            clockTimer = new System.Windows.Forms.Timer();
            clockTimer.Interval = 500;   // half a second, so a whole second never looks skipped
            // The overlay is NOT refreshed here. It rides the rail's own half-second timer
            // (CreateRailTimer), which runs whether or not a round is going - and during a Start
            // cycle both timers run, so refreshing on each one read the engine twice a tick, under
            // engineLock, for one repaint.
            clockTimer.Tick += delegate
            {
                RefreshDecisionPane();
                TgPushRound(false);
            };
            CreateRailTimer();
            if (DebugStartCollapsed()) { uiLocked = true; ApplyCollapse(); }

            // The handover goes FIRST. Every cancel withdraws what the run had queued; closing is one of the
            // two that withdraw even AFTER the click (M5, MainForm.Handover.cs HandoverWithdraws): the
            // window is going, so nothing is left to type them (7.4).
            FormClosing += delegate { J(Journal.App, "exit version=" + Updater.Version); if (HandoverRunning()) CancelHandover("closing"); DropPartyFullPaste("closing"); CloseOverlay(); StopWatcher(null); StopMacro(); CloseSender(); StopPollerAndWait(); };
        }

        // Shown, not constructed: the suite builds forms it never shows, and
        // they must not write "start" lines into a journal.
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            J(Journal.App, "start version=" + Updater.Version);
            LoadEyes();
            // The saved switch takes effect when the window is really shown, never while a suite
            // builds a form it will not show.
            if (overlayOn) SetOverlayOn(true);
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
            // Windows gives a top-level window that is not WS_POPUP a caption when it creates it (WS_CAPTION), and
            // WinForms takes it away again only in the finally block of Form.CreateHandle ("reset the styles in case
            // Windows tries to set us up with correct styles"). In between, Form.ApplyClientSize compared the client it
            // asked for with the real one, found it short by exactly that transient caption, took the difference for a
            // wrapped menu and added it to the window height: the client came out 560 x 543, 25 px too tall. Dropping
            // the caption here, before anything measures, removes the cause instead of correcting the size afterwards.
            UpdateStyles();
            Theme.ApplyWindowChrome(this, true);
            RebindHotkeys();
            // The frame is real now: apply the size of the current state and pin the window to it.
            ApplyWindowSize();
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
            e.Graphics.Clear(Theme.P.Ground);
        }

        // --------------------------------------------------------- building

        private void BuildUi(Settings cfg)
        {
            // Read back before any control is built: a profile load (and the
            // suites' CaptureSettings round trip) rebuilds the form, so this is
            // the other half of the round-trip that keeps the invite settings alive.
            AdoptInviteSettings(cfg);

            SuspendLayout();
            Controls.Clear();
            // A rebuild (a profile load) takes the same path as the first build.
            shellBuilt = false;

            titleBar = new ShadTitleBar(this)
            {
                Text = "PoE Chat Macro",
                // Elevated = nothing to say (docs/REDESIGN.md 5.1): the harmless
                // word "admin" used to be painted exactly like the warning.
                Subtitle = isAdmin ? "" : "no admin - keys may not reach PoE",
                Dock = DockStyle.Top
            };
            Controls.Add(titleBar);

            // The window: chrome, rail, the pages, the status bar (Shell.cs). Every control field is assigned
            // there or by a page builder (Page.*.cs); the collapse button (btnLock, the old Lock) is in the chrome.
            BuildShell(cfg);

            // A watcher that was on starts with the window, as the Invites tab used to start it. Only now: a new
            // engine is made from CaptureSettings, which reads controls of every page. A rebuild does not restart
            // a watcher that is still alive, and it only starts at all for a log file that exists.
            if (inviteOn) StartWatcher();

            ResumeLayout();
            RefreshChips();
            RefreshMacroChips();
            LayoutPages();
            UpdateStatus(pendingStatus);
        }

        // The status card is gone (docs/REDESIGN.md section 8), so there is nothing to pack any more. Every status
        // write and every decision-pane refresh still ends here: the rail and the status bar re-read their snapshot.
        private void PackStatusCard()
        {
            RailChanged();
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

        private static readonly string[] ApiModels = new string[]
        {
            "deepseek-v4.1-flash-1214",
            "deepseek-v4-flash-1214",
            "deepseek-v4-pro-0813"
        };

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

            // The Session page's feed shows the same log, one row per decision; the hidden pane above
            // keeps the full text the tests read.
            if (decisionFeed != null)
            {
                decisionFeed.Follow = followDecisions;
                decisionFeed.SetRows(FeedList.FromDecisions(decisions));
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

            // The gate is asked along with the counts: while it is shut the
            // decisions carry no mark of the outage at all, and the line would
            // go quiet about it after twenty of them. The overlay's strip reads
            // the same gate (OverlayHost.Snapshot), so the two cannot disagree.
            string health = RuHealth(decisions.Health(apiOn, gatewayGate.Open));
            if (lblHealth.Text != health) lblHealth.Text = health;

            if (lblFill != null)
            {
                string span = RuClock(DecisionLog.Clock(elapsed, clockFull, clockOn));
                if (lblFill.Text != span) lblFill.Text = span;
            }

            PackStatusCard();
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

            if (inpQueue == null || inpPending == null) return;

            string queue, pending;
            int invited, arrived;
            int slots = 0;
            bool haveEngine = false;
            lock (engineLock)
            {
                if (engine == null)
                {
                    queue = "";
                    pending = "";
                    invited = 0;
                    arrived = 0;
                }
                else
                {
                    queue = string.Join("\r\n", engine.Queue.ToArray());
                    pending = string.Join("\r\n", engine.Pending.ToArray());
                    invited = engine.InvitesSent;
                    arrived = engine.Arrived;
                    slots = engine.Config.Slots;
                    haveEngine = true;
                }
            }

            if (inpQueue.Inner.Text != queue) inpQueue.Inner.Text = queue;
            if (inpPending.Inner.Text != pending) inpPending.Inner.Text = pending;

            // The Session page's round tally (the old counters card's two numbers): the invites against the cap,
            // and who arrived. A full party is the rail's to say (docs/REDESIGN.md section 8).
            // No engine (auto-invite never switched on) means there is nothing to count: no tally.
            if (sessionTally != null)
            {
                if (haveEngine)
                    sessionTally.SetParts("позвано",
                        invited.ToString(CultureInfo.InvariantCulture) + "/"
                            + slots.ToString(CultureInfo.InvariantCulture),
                        "зашло", arrived.ToString(CultureInfo.InvariantCulture));
                if (sessionTally.Visible != haveEngine) sessionTally.Visible = haveEngine;
            }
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
            // The active version is a chip like the others (Secondary), never Primary: Primary is the LIT lever and
            // a stopped window holds no Live pixel (docs/REDESIGN.md 4.2). PaintVariantChips does the rest.
            for (int v = 0; v < variantButtons.Length; v++)
            {
                bool on = v == m.ActiveVariant;
                variantButtons[v].Variant = on ? ShadVariant.Secondary : ShadVariant.Ghost;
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
            string[] caps = new string[macroChips.Length];
            bool[] filled = new bool[macroChips.Length];
            for (int i = 0; i < macroChips.Length; i++)
            {
                foreach (MacroVariant v in macros[i].Variants)
                    if (v.Steps.Trim().Length > 0) { filled[i] = true; break; }

                string name = macros[i].Name.Trim();
                caps[i] = name.Length > 0
                    ? name
                    : (i + 1).ToString(CultureInfo.InvariantCulture);
            }
            caps = FitChips(caps, activeMacro);

            int x = Kit.PadX;
            for (int i = 0; i < macroChips.Length; i++)
                PaintChip(macroChips[i], caps[i], i == activeMacro, filled[i], ref x, MsgChipsY);
            PaintVariantChips();
        }

        // ----------------------------------------------------------- engine

        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

#pragma warning disable 169   // unused since the grips went; declared until the final merge (docs/REDESIGN.md section 3)
        private Control gripRight, gripBottom, gripLeft, gripCorner;
#pragma warning restore 169

        // The window is one fixed size per state and the shell owns its geometry (Shell.cs LayoutShell). Before the
        // shell exists there is nothing to lay out.
        private void LayoutPages()
        {
            if (shellBuilt) LayoutShell();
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

            // After the early returns above, so a suppressed event or a re-select of the same profile does
            // not kill a live handover, and before any setting of the new profile is adopted (7.4).
            if (HandoverRunning()) CancelHandover("profile load");

            runOn = false;
            StopMacro("Загружаю профиль");

            currentProfile = name;
            presets = s.Presets;
            macros = s.Macros;
            activePreset = s.ActivePreset;
            TopMost = s.AlwaysOnTop;

            suppressProfileEvents = true;
            try { BuildUi(s); }
            finally { suppressProfileEvents = false; }

            RebindHotkeys();
            UpdateStatus("Profile \"" + name + "\" loaded.");
            RaiseSettingsLoaded();
        }

        private void RebindHotkeys()
        {
            if (!IsHandleCreated) return;

            UnregisterHotKey(Handle, HK_START);
            UnregisterHotKey(Handle, HK_STOP);
            for (int i = 0; i < Settings.MacroCount; i++) UnregisterHotKey(Handle, HK_MACRO_BASE + i);
            UnregisterHotKey(Handle, HK_SHOW);
            UnregisterHotKey(Handle, HK_PASTE_FULL);
            UnregisterHotKey(Handle, HK_PASTE_BOSS);

            Keys ks = hkStart != null ? hkStart.Key : Keys.F8;
            Keys kp = hkStop != null ? hkStop.Key : Keys.F9;

            // His own two bindings, found BEFORE the first RegisterHotKey. Windows refuses a combination THIS
            // window already holds with the same failure as one another program holds (error 1409, measured
            // with the project's own tool), so a key he had put on two levers was counted among "занято
            // чужими" and he was sent to change a key nobody else had taken (window review, finding 39).
            Keys[] mk = MacroKeys();
            string clash = HotkeyClash(ks, kp, mk);

            // A key the owner CLEARED is not a fault. RegisterHotKey is never called for Keys.None,
            // so no other program can be holding it and nothing refused it - it is simply not set.
            // Written as "|| Register..." and not as "!= None && Register...", which short-circuited
            // to false and lit the rail's fault light over a key he had deliberately emptied, and told
            // him another program had taken it (E2E settings S7, hotkey-none-is-a-fault).
            bool a = ks == Keys.None ||
                RegisterHotKey(Handle, HK_START, HotkeyBox.ModifiersOf(ks), HotkeyBox.VirtualKeyOf(ks));
            // The one refusal that can be predicted is never asked for: the second ask for a combination this
            // window already holds. Not asking keeps it out of the counts, and the key is still reported as
            // not bound - because it is not.
            bool b = kp == Keys.None || (kp != ks &&
                RegisterHotKey(Handle, HK_STOP, HotkeyBox.ModifiersOf(kp), HotkeyBox.VirtualKeyOf(kp)));

            int bound = 0, refused = 0;
            for (int i = 0; i < mk.Length; i++)
            {
                Keys k = mk[i];
                if (k == Keys.None || HeldAlready(mk, i, ks, kp)) continue;
                if (RegisterHotKey(Handle, HK_MACRO_BASE + i, HotkeyBox.ModifiersOf(k), HotkeyBox.VirtualKeyOf(k)))
                    bound++;
                else
                    refused++;
            }

            // The two binds that are not levers: the collect key (MainForm.Collect.cs) and the key
            // that raises this window. BOTH used to be built, saved, shown and never registered -
            // RebindCollectHotkey and CollectHotkey existed and had no caller at all, so the collect
            // bind did nothing whatever the owner put in the box. That is this project's own
            // recurring defect (code reachable from the UI but not from the program), and the answer
            // is that every bind is asked for HERE, in the one place that asks.
            bool collectOk = RebindCollectHotkey();
            bool showOk = RebindShowHotkey();
            bool pasteOk = RebindPasteHotkeys();

            // Stored for the rail (docs/REDESIGN.md section 12): a fault on the Start lever.
            hotkeyStartOk = a;
            hotkeyStopOk = b;
            hotkeyMacrosBound = bound;
            hotkeyMacrosRefused = refused;

            string extra = bound > 0 ? "  · макросов " + bound : "";
            if (refused > 0) extra += "  · занято чужими: " + refused;
            // A bind the owner CLEARED is not a fault and is not mentioned; one Windows refused is.
            if (!collectOk) extra += "  · сбор: клавиша занята";
            if (!showOk) extra += "  · окно: клавиша занята";
            if (!pasteOk) extra += "  · паста: клавиша занята";
            UpdateStatus(HotkeyLine(ks, a, kp, b, extra, clash));
        }

        // The keys the macro slots hold, Keys.None for an empty slot: the third set that must not be asked
        // for twice (HotkeyClash, RebindHotkeys).
        private Keys[] MacroKeys()
        {
            int n = macros != null ? Math.Min(macros.Length, Settings.MacroCount) : 0;
            Keys[] keys = new Keys[n];
            for (int i = 0; i < n; i++) keys[i] = (Keys)macros[i].Key;
            return keys;
        }

        // ============================================== the key that raises this window
        //
        // Backlog item 3, in the partner's words: "сделать, чтобы программа могла вызываться через
        // кнопку определенную, чтобы можно было нажать и сразу панель открывалась + бинд настройка".
        // One global key, settable in Settings -> Typing and window beside Start and Stop.
        //
        // It is a GLOBAL hotkey on purpose: the whole point is to press it with the game in front,
        // so a key that only worked while this window already had the focus would be a key that can
        // never be used. (The same trap as the capture button that waited for the game to be in
        // front and then took the focus away by being clicked.)

        private Keys showKey = Keys.None;           // none = the bind is off, which is the default

        /// <summary>What CaptureSettings saves: the box's key once the page is built, the loaded one
        /// before that - a profile saved from a window whose Settings page was never opened must not
        /// come back with the bind cleared.</summary>
        internal int ShowKeySaved { get { return (int)(hkShow != null ? hkShow.Key : showKey); } }

        /// <summary>Called from RebindHotkeys. A key the owner cleared is not a fault: RegisterHotKey
        /// is never called for Keys.None. A key already on Start, Stop or a macro slot is not asked
        /// for either - Windows refuses the second ask for a combination this window already holds
        /// with the same error as one another program holds, and that is how a key nobody else had
        /// taken was once reported as "занято чужими" (finding 39).</summary>
        private bool RebindShowHotkey()
        {
            if (!IsHandleCreated) return true;
            UnregisterHotKey(Handle, HK_SHOW);
            Keys k = hkShow != null ? hkShow.Key : showKey;
            showKey = k;
            if (k == Keys.None) return true;
            if (HeldByALever(k)) return false;
            return RegisterHotKey(Handle, HK_SHOW, HotkeyBox.ModifiersOf(k), HotkeyBox.VirtualKeyOf(k));
        }

        // Is this key already one of the levers' or a macro slot's?
        private bool HeldByALever(Keys k)
        {
            if (k == (hkStart != null ? hkStart.Key : Keys.F8)) return true;
            if (k == (hkStop != null ? hkStop.Key : Keys.F9)) return true;
            Keys[] mk = MacroKeys();
            for (int i = 0; i < mk.Length; i++) if (mk[i] == k) return true;
            return false;
        }

        /// <summary>WndProc's one line: true when this press was ours and has been handled.</summary>
        // ---- the two pastes by hand -----------------------------------------
        //
        // Global hotkeys, for the same reason the window key is one: they are pressed with the
        // GAME in front. A bind sends the paste whatever the automatic switch says - the switch
        // decides whether the program says it BY ITSELF, not whether the owner may say it.

        private Keys pastePartyFullKey = Keys.None;
        private Keys pasteBossDeadKey = Keys.None;

        internal int PastePartyFullKeySaved
        {
            get { return (int)(hkPasteFull != null ? hkPasteFull.Key : pastePartyFullKey); }
        }

        internal int PasteBossDeadKeySaved
        {
            get { return (int)(hkPasteBoss != null ? hkPasteBoss.Key : pasteBossDeadKey); }
        }

        /// <summary>Called from RebindHotkeys, the one place that asks. False when Windows refused
        /// a key the owner really put in a box; a cleared key is not a fault.</summary>
        private bool RebindPasteHotkeys()
        {
            if (!IsHandleCreated) return true;
            UnregisterHotKey(Handle, HK_PASTE_FULL);
            UnregisterHotKey(Handle, HK_PASTE_BOSS);

            Keys kf = hkPasteFull != null ? hkPasteFull.Key : pastePartyFullKey;
            Keys kb = hkPasteBoss != null ? hkPasteBoss.Key : pasteBossDeadKey;
            pastePartyFullKey = kf;
            pasteBossDeadKey = kb;

            bool ok = true;
            // Each other's keys count as taken too: two pastes on one key is a bind that sends
            // whichever Windows happened to give the key to.
            if (kf != Keys.None)
            {
                if (HeldByALever(kf) || kf == showKey) ok = false;
                else if (!RegisterHotKey(Handle, HK_PASTE_FULL,
                             HotkeyBox.ModifiersOf(kf), HotkeyBox.VirtualKeyOf(kf))) ok = false;
            }
            if (kb != Keys.None)
            {
                if (HeldByALever(kb) || kb == showKey || kb == kf) ok = false;
                else if (!RegisterHotKey(Handle, HK_PASTE_BOSS,
                             HotkeyBox.ModifiersOf(kb), HotkeyBox.VirtualKeyOf(kb))) ok = false;
            }
            return ok;
        }

        /// <summary>WndProc's one line: true when this press was ours and has been handled.</summary>
        internal bool PasteHotkey(int id)
        {
            if (id == HK_PASTE_FULL) { SayPasteByHand("party full"); return true; }
            if (id == HK_PASTE_BOSS) { SayPasteByHand("boss dead"); return true; }
            return false;
        }

        internal bool ShowHotkey(int id)
        {
            if (id != HK_SHOW) return false;
            RaiseThisWindow();
            return true;
        }

        /// <summary>Bring the panel to the front, whatever state it was left in. Minimised, hidden to
        /// the tray or merely behind the game - all three are "I cannot see it", so all three are
        /// undone here. Nothing is typed and nothing is clicked.</summary>
        internal void RaiseThisWindow()
        {
            if (IsDisposed) return;
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            // BringToFront alone does not cross processes: with the game in the foreground, Windows
            // gives the Z-order change and withholds the activation. Activate() is the ask that can
            // be refused (the taskbar button flashes instead), and a refused ask is not an error.
            BringToFront();
            try { Activate(); }
            catch (InvalidOperationException) { }
        }

        // Does this window already hold macro slot i's key - on Start, on Stop, or on an earlier slot?
        private static bool HeldAlready(Keys[] macroKeys, int i, Keys start, Keys stop)
        {
            Keys k = macroKeys[i];
            if (k == start || k == stop) return true;
            for (int j = 0; j < i; j++) if (macroKeys[j] == k) return true;
            return false;
        }

        // His own double binding, in his own words, or "" when every key he chose is distinct. Named for the
        // FIRST pair that collides - fix that one and the next rebind names the next - and in the order he
        // reads the levers: Start, Stop, then the macro slots by number. A cleared key is not a binding.
        internal static string HotkeyClash(Keys start, Keys stop, Keys[] macroKeys)
        {
            List<Keys> keys = new List<Keys>();
            List<string> roles = new List<string>();
            if (start != Keys.None) { keys.Add(start); roles.Add("Start"); }
            if (stop != Keys.None) { keys.Add(stop); roles.Add("Stop"); }
            for (int i = 0; macroKeys != null && i < macroKeys.Length; i++)
            {
                if (macroKeys[i] == Keys.None) continue;
                keys.Add(macroKeys[i]);
                roles.Add("макрос " + (i + 1).ToString(CultureInfo.InvariantCulture));
            }
            for (int i = 0; i < keys.Count; i++)
                for (int j = i + 1; j < keys.Count; j++)
                    if (keys[i] == keys[j])
                        return HotkeyBox.KeyName(keys[i]) + " назначена дважды: " + roles[i] + " и " + roles[j];
            return "";
        }

        // What the owner reads after a rebind: first the keys another program holds,
        // because those are the ones he has to change; else the keys that work; else
        // that he has set none - a cleared key is reported as not set, never as taken.
        internal static string HotkeyLine(Keys start, bool startOk, Keys stop, bool stopOk, string extra)
        {
            return HotkeyLine(start, startOk, stop, stopOk, extra, "");
        }

        // The same line, with his own double binding (HotkeyClash) ahead of everything else: while one key
        // sits on two levers there is nothing worth saying about another program, and that one he can fix
        // without guessing. The tail is the same, so the sentence always ends with what to do about it.
        internal static string HotkeyLine(Keys start, bool startOk, Keys stop, bool stopOk, string extra, string clash)
        {
            if (!string.IsNullOrEmpty(clash))
                return clash + " — выбери другую клавишу: Settings -> Typing and window" + extra;
            string taken = HotkeyTaken(start, !startOk, stop, !stopOk);
            if (taken.Length > 0)
                return taken + " — выбери " + (!startOk && !stopOk ? "другие клавиши" : "другую клавишу")
                    + ": Settings -> Typing and window" + extra;
            string set = HotkeyNames(start, start != Keys.None, stop, stop != Keys.None);
            return set.Length > 0
                ? "горячие клавиши " + set + " работают" + extra
                : "горячие клавиши не назначены" + extra;
        }

        // The one sentence about keys another program holds: "F8 занята другой
        // программой", "F8 / F9 заняты другой программой", "" when none was refused -
        // or, when the two levers carry ONE key, his own double binding instead.
        // The rail paints it as its fault word and the status line adds what to do
        // about it, so the two cannot drift apart (docs/REDESIGN.md section 12).
        internal static string HotkeyTaken(Keys start, bool startBad, Keys stop, bool stopBad)
        {
            // One key on both levers is not another program's doing, and the rail reads this sentence too
            // (Shell.cs HotkeyFault): Windows refuses the second ask for a combination this window already
            // holds exactly as it refuses one somebody else holds, so the word for it is his, not theirs.
            if ((startBad || stopBad) && start != Keys.None && start == stop)
                return HotkeyClash(start, stop, null);
            string names = HotkeyNames(start, startBad, stop, stopBad);
            if (names.Length == 0) return "";
            return names + (startBad && stopBad ? " заняты" : " занята") + " другой программой";
        }

        // The names the two flags pick out, in the owner's order: "F8", "F9" or "F8 / F9".
        private static string HotkeyNames(Keys start, bool takeStart, Keys stop, bool takeStop)
        {
            string s = takeStart ? HotkeyBox.KeyName(start) : "";
            if (takeStop) s += (s.Length > 0 ? " / " : "") + HotkeyBox.KeyName(stop);
            return s;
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

        // The old Lock (ApplyLock / LockPage) disabled controls one by one; it is the
        // collapse to the rail now, which hides instead: Shell.cs ApplyCollapse.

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

        private void RefreshTiming()
        {
            RefreshPreview();
            if (inpSteps == null || numCycle == null) return;

            List<Step> st = ParseSteps(inpSteps.Text);
            if (st.Count == 0)
            {
                if (roundEstimate != null) roundEstimate.SetParts("шагов нет - считать нечего.");
                return;
            }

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
            if (roundEstimate != null) roundEstimate.SetParts(EstimateParts(lap, gap));
        }
        private void RefreshChips()
        {
            if (chips == null) return;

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
            caps = FitChips(caps, activePreset);

            // The active slot is the only box; the others are text, Ink when the
            // slot holds an advert and Faint when it is empty (docs/REDESIGN.md 8).
            int x = Kit.PadX;
            for (int i = 0; i < chips.Length; i++)
                PaintChip(chips[i], caps[i], i == activePreset,
                          presets[i].Text.Trim().Length > 0, ref x, MsgChipsY);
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

        private void UpdateStatus(string extra)
        {
            UpdateStatus(extra, true);
        }

        // unpin says what KIND of write this is. true = a deliberate message the owner asked for: it
        // replaces whatever stood there - a stop reason included - and the pin goes with it. false =
        // the writer already owns the pin and is not giving it up (PinStatus below). A repaint (extra
        // empty) writes nothing and changes no pin either way.
        private void UpdateStatus(string extra, bool unpin)
        {
            if (extra != null && extra.Length > 0)
            {
                pendingStatus = extra;
                if (unpin) statusPinned = false;
            }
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
            if (statusBar != null) statusBar.Say(pendingStatus);
            PackStatusCard();
        }

        // WHY the round stopped, and the pin that keeps it there - ONE act, pin FIRST.
        //
        // The order is the whole fix. The old one was: UpdateStatus(reason), which took the pin DOWN
        // and then repainted, and only after the repaint did StopMacro put the pin back up. So there
        // was an instant with the reason standing and the pin down, and that instant contains a
        // repaint - statusBar.Say, PackStatusCard/RailChanged - plus whatever else the tail of
        // StopMacro runs. A WinForms BeginInvoke callback is delivered by a POSTED message, so any
        // nested pump inside that instant dispatches an echo that is already in flight: the echo
        // found the pin down, overwrote the reason, and StopMacro's last line then PINNED THE ECHO.
        // The owner was left reading the line he had just typed, with nothing able to replace it -
        // sometimes, because an echo has to be in flight at that moment for it to happen at all
        // (run5: one extra "/trade 4 en" in flight, the machine 33% busy; run3/run4: no extra line,
        // green).
        //
        // Pinning FIRST removes the instant rather than the pump: from the first statement of this
        // method there is no moment at which a stop reason stands unpinned, so there is no interleaving
        // left to lose. The repaint goes through the non-unpinning overload for the same reason.
        private void PinStatus(string reason)
        {
            statusPinned = true;
            pendingStatus = string.IsNullOrEmpty(reason) ? "Stopped." : reason;
            UpdateStatus("", false);
        }

        private void Post(string text)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action<string>(UpdateStatus), text); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // A message the owner may read, but NOT one that may displace a stop reason: it is shown while
        // nothing is pinned and silently dropped while something is. For a notice that repeats on its
        // own (every refused pass of the sender's gate) this is the only safe door - through Post it
        // would wipe the reason the round stopped, once per pass, until he gave up looking for it.
        private void PostKeeping(string text)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (statusPinned) return;
            try { BeginInvoke(new Action<string>(EchoStatus), text); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // The status as a LINE ECHO - what the sender just typed - as against Post, which carries a
        // message the owner is meant to read. An echo must never displace a stop reason: nothing
        // writes the status again after a stop, so the owner would be left reading an advert and
        // would never learn his round stopped because the party filled up (E2E 2). Refusing to
        // SEND the echo cannot do this - by the time the stop lands the echo is already marshalled
        // and in flight - so the refusal has to be here, where it is applied.
        private void PostEcho(string text)
        {
            if (IsDisposed || !IsHandleCreated) return;
            // Refused at the POSTING end as well: an echo raised after a stop has nothing to say and
            // need not be marshalled at all. This half is an optimisation and nothing rests on it -
            // the pin can go up between this read and the BeginInvoke below, which is exactly the
            // case the applying end exists for.
            if (statusPinned) return;
            try { BeginInvoke(new Action<string>(EchoStatus), text); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void EchoStatus(string text)
        {
            if (statusPinned) return;
            // Never through the unpinning overload: an echo is not a message the owner asked for, so
            // it must not be able to take a pin down - not even the pin it has just been let past.
            UpdateStatus(text, false);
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
        private volatile bool pollerRun;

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

        // What the gate above is handed: is the party full, by any of the
        // readings that mean "no room for one more" (InviteEngine.NoRoom)? It
        // used to answer engine.PartyFull alone, which is only the game's own
        // word and the panel's - so after "Party full - 5 invited." the cap had
        // stopped the cycle, the flag was still false, the round stays open
        // until the Stop button, and the invite-back walked a sixth man in.
        private bool PartyIsFull()
        {
            lock (engineLock)
            {
                if (engine == null) return true;    // no engine: do nothing at all
                return engine.NoRoom;
            }
        }

        private bool StillTheGame()
        {
            // gameProbe: the suites' seam, null in the shipped program (MainForm.Sender.cs says why).
            Func<bool> probe = gameProbe;
            if (probe != null) return probe();
            return ScreenGrab.LooksLike(ScreenGrab.ForegroundTitle(), WindowTitleWanted());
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
        private int promoteDy = Promote.Unknown;

        // The calibration line is one short line most of the time and three
        // long ones right after a refusal. Reserving the most it can need left
        // an empty hole in the middle of the section, so the label takes the
        // height its text needs and every control below it moves with it.
        // Whichever panel holds lblScreen is the one re-laid: the Settings
        // section "Party and screen" (Page.SettingsMore.cs), which scrolls once
        // the release window's rows make it taller than the page.
        private void FitScreenNote()
        {
            if (lblScreen == null || lblScreen.IsDisposed) return;
            Control host = lblScreen.Parent;
            if (host == null) return;

            // At 380 px the longest messages measured - a refusal is the error,
            // " | " and PartyPanel.Describe's numbers - take three lines. The
            // fourth is room for a longer error, so the tail that says WHY (the
            // part he pastes into chat) is never the part that is cut.
            const int maxLines = 4;
            int line = NoteLineH(lblScreen.Font);
            int want = TextRenderer.MeasureText(lblScreen.Text, lblScreen.Font,
                new Size(lblScreen.Width, int.MaxValue), NoteFlags).Height;
            if (want < line) want = line;
            if (want > maxLines * line) want = maxLines * line;

            int delta = want - lblScreen.Height;
            if (delta != 0)
            {
                int below = lblScreen.Bottom;
                lblScreen.Height = want;
                foreach (Control c in host.Controls)
                    if (c != lblScreen && !(c is ShadScroll) && c.Top >= below) c.Top += delta;
            }

            ShadScroll bar = null;
            foreach (Control c in host.Controls)
                if (c is ShadScroll) { bar = (ShadScroll)c; break; }
            if (bar == null) return;

            // The panel just got taller (or shorter) and the scrollbar does not
            // know. Without this the owner cannot reach what moved: a one-line
            // reading is visible, the three-line one a calibration actually
            // writes falls past the last reachable pixel, and the line looks
            // dead - "works, then stops working", in his words, on 2026-12-22.
            int gutter = Kit.PadY;
            bar.AfterLayoutMeasured(gutter);
            if (bar != partyScroll) return;     // a host this method does not know: measured, not pinned
            PinPartyRight(bar);

            // Reachable is not enough: the note is what he looks at after a
            // press, so a note that grew past the visible part is brought into view.
            int hidden = lblScreen.Bottom + gutter - host.ClientSize.Height;
            if (hidden > 0) bar.ScrollBy(hidden);
            else if (lblScreen.Top < 0) bar.ScrollBy(lblScreen.Top);
        }

        // How long a screen note stays pinned on the status bar, as the pin the
        // auto-invite sentence uses (MainForm.Settings.cs AutoInviteOffPinMs).
        private const int ScreenNotePinMs = 12000;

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
                // The note lives in Settings, but "Hand over the party" is on
                // Session: the status bar is on every page, so whatever a screen
                // button reports is seen from where it was pressed. Pinned, so
                // routine chatter cannot push it out (docs/REDESIGN.md 5.2), and
                // through the form's SayPinned so a rebuild cannot drop it.
                SayPinned(lblScreen.Text, ScreenNotePinMs);
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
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
                    // F8 over a handover that has committed anything - the next-round countdown included -
                    // CANCELS it and opens nothing. It cannot be a plain `if` in front of the chain: after a
                    // commit `running` is false, so falling through would reach StartMacro() and open the very
                    // round the press was trying to kill. Keyed on HandoverRunning() so it still reaches the
                    // countdown (B-2), and on !HandoverOnlyWatching() so F8 over a merely watching run keeps
                    // today's path and stops the spam, as it always has (7.4).
                    else if (HandoverRunning() && !HandoverOnlyWatching()) CancelHandover("F8");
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
                else if (CollectHotkey(id)) { }
                else if (ShowHotkey(id)) { }
                else if (PasteHotkey(id)) { }
            }
            base.WndProc(ref m);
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
