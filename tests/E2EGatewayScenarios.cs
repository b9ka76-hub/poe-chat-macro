using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // End-to-end rounds for the one part of the program the owner pays money
    // for: the classifier gateway. The real window, its real watcher, its real
    // classifier pool, its real engine and its real sender - and at the far end
    // of the wire a listener of our own on 127.0.0.1, answering the way a
    // gateway answers when it is healthy, when it is confused, when the key is
    // wrong and when it has simply stopped talking.
    //
    // WHAT IS REAL HERE. Everything between the whisper and the chat line:
    // ChatLog, the pool, MainForm.ClassifyWhisper, the GatewayGate's two-failure
    // pause and its probe, ModelClassifier (including its fall back to the word
    // list), Classifier.HttpTransport (the request it builds, its timeouts, the
    // one field it reads out of the answer), InviteEngine, the DecisionLog, the
    // journal and the health line the owner reads.
    //
    // WHAT IS NOT. One line: MainForm.RebuildModel, where the URL comes from
    //
    //     private const string ApiBaseUrl = "https://api.aikeysforyou.com";   (MainForm.LogEngine.cs)
    //
    // A const is compiled into RebuildModel, so nothing outside the program can
    // move it, and the owner's paid gateway must never be called from a test.
    // So the scenario replaces the ModelClassifier itself - the object that
    // HOLDS the transport - and the transport is the program's own
    // Classifier.HttpTransport, pointed at the local listener. The day
    // ApiBaseUrl becomes an internal static field (as Tg.Api already is), the
    // "gateway on" step should instead set that field, tick the real switch and
    // let RebuildModel build the transport; then this last line is covered too.
    // The gateway is otherwise reached nowhere else: ClassifyWhisper is the only
    // reader of MainForm.model, which is why "gateway calls = n" can say exactly
    // how many whispers cost a call.
    //
    // Every name and every message below is invented.
    internal static class E2EGatewayScenarios
    {
        public static void RunAll()
        {
            TestKit.Suite("E2E: the paid gateway, answered on 127.0.0.1");
            string station = E2EHarness.StationName();
            if (Environment.UserInteractive)
            {
                TestKit.Skip("every gateway scenario", "this process is on an interactive window station ("
                    + station + "): the window would open on the owner's desktop - run the suites through "
                    + "tools\\quiet\\quiet.ps1");
                return;
            }

            StepItself();

            foreach (E2EScenario sc in Scenarios())
            {
                try { E2EScript.Run(sc, Bugs); }
                finally { Shut(); }           // the listener never outlives its scenario
            }
        }

        private static E2EScenario[] Scenarios()
        {
            return new E2EScenario[]
            {
                new E2EScenario("G1. the gateway's own label decides: JUNK where the word list says BUY",
                    null, false, TheLabelDecides),
                new E2EScenario("G2. two answers it cannot use shut the gateway out, and the buyers are invited anyway",
                    null, false, GarbageShutsTheGate),
                new E2EScenario("G3. the gateway answers 401: the key is wrong, the buyers are not",
                    null, false, UnauthorizedShutsTheGate),
                new E2EScenario("G4. the pause ends: one probe, not one call a whisper, and a gateway that answers is believed again",
                    EightSlots, false, TheProbeAndTheRecovery),
                new E2EScenario("G5. twenty quiet decisions later the health line still names the outage",
                    null, false, HealthNamesTheOutage),
                // Last on purpose, and it must stay last: it is the only scenario
                // that can be interrupted with a call still on the wire, and a
                // call that comes back after the next scenario has begun writes
                // its gate's line into the journal that scenario is tailing. The
                // red round found exactly that (2026-12-23): cut short at its
                // red line, this one left two classifier threads waiting, and
                // the probe scenario after it read a "2 failures in a row" line
                // it had not earned.
                new E2EScenario("G6. the gateway takes the call and never answers: two buyers wait out the timeout, the third does not",
                    null, false, TheTimeout)
            };
        }

        // Five buyers are needed below - two to shut the gate, one for the probe
        // that fails, one to prove the probe was the only call, one for the probe
        // that answers - and with the five slots of a default party the fifth
        // invite would stop the cycle itself and disable the Stop this scenario
        // ends with. Eight slots keep the round about the gateway.
        private static void EightSlots(Settings s)
        {
            s.InviteSlots = 8;
        }

        // The program's bugs these scenarios found. A "known" step names one;
        // it is reported, never counted, and fails the day it passes.
        //
        // Empty since gateway-health-forgets was fixed. That one said: twenty
        // quiet decisions after the gateway was shut out, the health line went
        // back to "шлюз включён, решений ещё не было". A shut-out gateway
        // leaves no mark in the decisions on purpose (ClassifyWhisper reports
        // neither an answer nor a failure, so the feed does not read
        // "failed=yes" on every whisper for five minutes), and
        // DecisionLog.Health counted the last HealthWindow (20) decisions and
        // nothing else - so the owner's one indicator that the gateway he pays
        // for is dead said, falsely, that nothing had happened yet. Health now
        // takes the gate's own state as well (DecisionLog.Health(apiOn, shut),
        // given GatewayGate.Open by RefreshDecisionPane), which is what the
        // overlay's strip has always read; G5's last step holds it to that.
        private static readonly Dictionary<string, string> Bugs = new Dictionary<string, string>();

        // ------------------------------------------------------------------ G1
        //
        // The cheapest proof that the gateway is really in the decision and not
        // merely measured beside it: it is given a label that DISAGREES with the
        // word list. "+" is BUY to the word list (scenario 1 invites on it); the
        // gateway says JUNK, and nobody is invited.

        private static readonly string[] TheLabelDecides =
        {
            "gateway   on junk",
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "mark",
            "log       @From Buyer1: +",
            "journal   DECIDE verdict=JUNK src=gw       within 8000",
            "red:      count /invite Buyer1 = 1",
            "count     /invite Buyer1 = 0",
            "gateway   calls = 1",
            "// the same word, with the gateway answering BUY",
            "gateway   answers good",
            "log       @From Buyer2: +",
            "journal   DECIDE verdict=BUY src=gw        within 8000",
            "typed     /invite Buyer2                   within 8000",
            "gateway   calls = 2",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ G2
        //
        // A gateway that answers with a sentence instead of a label. Measured on
        // his friend's PC: 133 of 133 decisions waited the whole timeout for a
        // gateway that never answered. Two failures in a row shut it out, the
        // word list decides from then on - and no buyer is lost on the way.

        private static readonly string[] GarbageShutsTheGate =
        {
            "gateway   on garbage",
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "// asked, could not answer, and the buyer is invited by the word list all the same",
            "journal   DECIDE verdict=BUY src=wl sec=-1 failed=yes action=invite 1/5   within 8000",
            "typed     /invite Buyer1                   within 8000",
            "log       @From Buyer2: +",
            "journal   DECIDE verdict=BUY src=wl sec=-1 failed=yes action=invite 2/5   within 8000",
            "typed     /invite Buyer2                   within 8000",
            "// twice in a row is enough",
            "journal   APP gateway: 2 failures in a row within 8000",
            "field     gatewayGate.Open = True",
            "gateway   calls = 2",
            "// the third buyer does not pay for the outage: no call at all, and his",
            "// invite goes out in well under the 12 s a dead gateway costs",
            "mark",
            "log       @From Buyer3: +",
            "typed     /invite Buyer3                   within 3000",
            "red:      gateway calls = 3",
            "gateway   calls = 2",
            "journal   DECIDE verdict=BUY src=wl sec=-1 action=invite 3/5   within 4000",
            "nojournal DECIDE failed=yes",
            "gateway   health шлюз не отвечает, решаю по словам   within 6000",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ G3
        //
        // The same gate, reached by the other common failure: a key the gateway
        // refuses. The reason travels into the journal line, so the owner can
        // tell a wrong key from a dead host without opening anything.

        private static readonly string[] UnauthorizedShutsTheGate =
        {
            "gateway   on unauthorized",
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "log       @From Buyer2: +",
            "journal   APP gateway: 2 failures in a row within 10000",
            "red:      journal APP (403) Forbidden      within 2000",
            "journal   APP (401) Unauthorized           within 10000",
            "typed     /invite Buyer1                   within 10000",
            "typed     /invite Buyer2                   within 10000",
            "field     gatewayGate.Open = True",
            "gateway   calls = 2",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ G4
        //
        // What happens five minutes later. Exactly one call goes out as a probe,
        // however many whispers arrive; a probe that fails starts another pause
        // and says so once; a probe that answers lets everybody ask again. The
        // five minutes themselves are the one thing no scenario can wait out:
        // the gate takes its clock from its caller (DateTime.Now in
        // ClassifyWhisper), so "gateway due" winds the gate's own retry time
        // back instead, which is the state the program would be in at 05:00.

        private static readonly string[] TheProbeAndTheRecovery =
        {
            "gateway   on garbage",
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "log       @From Buyer2: +",
            "journal   APP gateway: 2 failures in a row within 10000",
            "gateway   calls = 2",
            "// five minutes on, with the gateway still broken",
            "gateway   due",
            "mark",
            "log       @From Buyer3: +",
            "journal   APP gateway: still not answering within 10000",
            "red:      gateway calls = 4",
            "gateway   calls = 3",
            "// a whisper during the new pause costs nothing: the probe was the one call",
            "log       @From Buyer4: +",
            "journal   DECIDE verdict=BUY src=wl sec=-1 action=invite 4/8   within 8000",
            "gateway   calls = 3",
            "// five minutes on again, and this time it answers",
            "gateway   answers good",
            "gateway   due",
            "mark",
            "log       @From Buyer5: +",
            "journal   APP gateway: answering again     within 10000",
            "journal   DECIDE verdict=BUY src=gw        within 10000",
            "field     gatewayGate.Open = False",
            "gateway   health шлюз отвечает             within 6000",
            "press     btnStop",
            "stopped                                    within 4000"
        };

        // ------------------------------------------------------------------ G5
        //
        // The health line is the owner's only sign that the gateway he pays for
        // is dead. It used to be read off the last DecisionLog.HealthWindow
        // decisions and nothing else, and a shut-out gateway leaves no mark in
        // them - so twenty quiet whispers later it said that nothing had
        // happened yet. The twenty are built from the constant, so the day the
        // window changes the scenario follows it.
        //
        // The twenty whispers all come from one man on purpose: the pool reads
        // one person's lines one at a time and in order, so the twenty-first
        // line being READ proves the twentieth was DECIDED - which is what makes
        // the health line below current rather than merely stale.
        private static readonly string[] HealthNamesTheOutage = BuildHealthNamesTheOutage();

        private static string[] BuildHealthNamesTheOutage()
        {
            List<string> s = new List<string>();
            s.Add("gateway   on garbage");
            s.Add("press     btnStart");
            s.Add("typed     /trade 1 en                      within 4000");
            s.Add("log       @From Buyer1: +");
            s.Add("log       @From Buyer2: +");
            s.Add("journal   APP gateway: 2 failures in a row within 10000");
            s.Add("gateway   health шлюз не отвечает, решаю по словам   within 6000");
            s.Add("// twenty whispers nobody has to answer, and the gate still shut");
            for (int i = 0; i < DecisionLog.HealthWindow; i++) s.Add("log       @From Probe1: zzz");
            s.Add("log       @From Probe1: zzz tail");
            s.Add("journal   CHAT Probe1: zzz tail            within 20000");
            s.Add("red:      field gatewayGate.Open = False");
            s.Add("field     gatewayGate.Open = True");
            s.Add("gateway   calls = 2");
            s.Add("// What he is shown: the same sentence as before the twenty, because");
            s.Add("// nothing about the outage has changed - the gate is still shut and every");
            s.Add("// one of those twenty was decided by the word list. It used to read");
            s.Add("// \"шлюз включён, решений ещё не было\" here (gateway-health-forgets).");
            s.Add("gateway   health шлюз не отвечает, решаю по словам   within 6000");
            return s.ToArray();
        }

        // ------------------------------------------------------------------ G6
        //
        // The expensive one, and the only scenario that pays the real price: the
        // listener accepts the call and never answers, so each of the first two
        // whispers waits out MainForm.ApiTimeoutMs (12 s) before the word list
        // is asked - and the buyer waits with it. That is what the gate exists
        // to stop happening a third time.
        //
        // What makes this a stall and not merely another failure is the reason
        // in the gate's own line ("timed out"); what it costs is the timing the
        // "typed /invite Buyer1" step prints beside itself - 12794 ms the day
        // this was written, against 749 ms for the buyer after the gate shut.
        //
        // Its red line is the LAST step on purpose: a red line any earlier cuts
        // the scenario off with two calls still on the wire, and that is what
        // the comment in Scenarios() is about.

        private static readonly string[] TheTimeout =
        {
            "gateway   on stall",
            "press     btnStart",
            "typed     /trade 1 en                      within 4000",
            "log       @From Buyer1: +",
            "log       @From Buyer2: +",
            "typed     /invite Buyer1                   within 25000",
            "typed     /invite Buyer2                   within 25000",
            "journal   APP gateway: 2 failures in a row within 25000",
            "journal   APP timed out                    within 2000",
            "field     gatewayGate.Open = True",
            "gateway   calls = 2",
            "// and the third buyer is not made to wait for it",
            "mark",
            "log       @From Buyer3: +",
            "typed     /invite Buyer3                   within 3000",
            "press     btnStop",
            "stopped                                    within 4000",
            "red:      gateway calls = 3",
            "gateway   calls = 2"
        };

        // ==================================================================
        // The "gateway" step
        //
        //   gateway on <answer>        the window's gateway on, pointed at a listener of ours
        //   gateway answers <answer>   the listener answers differently from now on
        //   gateway calls = <n>        it has served exactly n calls, each the program's own request
        //   gateway due                the five-minute pause is over (the gate's own retry clock)
        //   gateway health <text> within <ms>   the health line the owner reads holds that text
        //
        // <answer> is one of: good (BUY), junk (JUNK), garbage (a sentence, not a
        // label), unauthorized (401), stall (accepted, never answered).
        //
        // No other area needs any of this, which is why it is one verb at the end
        // of the step list rather than five.
        // ==================================================================

        private const string Good = "good";
        private const string Junk = "junk";
        private const string Garbage = "garbage";
        private const string Unauthorized = "unauthorized";
        private const string Stall = "stall";

        private static readonly string[] KnownAnswers = { Good, Junk, Garbage, Unauthorized, Stall };

        private static readonly Regex Within = new Regex(@"\s+within\s+(\d+)\s*$");

        private static FakeGateway stub;

        internal static bool GatewayStep(E2EHarness h, string arg, out string detail)
        {
            detail = "";
            string rest = (arg ?? "").Trim();
            int sp = rest.IndexOf(' ');
            string what = sp < 0 ? rest : rest.Substring(0, sp);
            string tail = sp < 0 ? "" : rest.Substring(sp + 1).Trim();

            switch (what)
            {
                case "on": return On(h, tail, out detail);
                case "answers": return AnswersWith(tail, out detail);
                case "calls": return Calls(tail, out detail);
                case "due": return Due(h, out detail);
                case "health": return Health(h, tail, out detail);
            }
            detail = "no gateway step \"" + what + "\": on <answer> | answers <answer> | calls = <n> "
                + "| due | health <text> within <ms>";
            return false;
        }

        // The listener up, and the window's own gateway pointed at it. apiOn is
        // what the health line and the overlay read; model is what
        // ClassifyWhisper asks. Both are set the way a profile load sets them,
        // and the key stays empty - the listener asks for none, and nothing
        // leaves 127.0.0.1.
        private static bool On(E2EHarness h, string answer, out string detail)
        {
            detail = "";
            if (Array.IndexOf(KnownAnswers, answer) < 0)
            {
                detail = "no such answer \"" + answer + "\": " + string.Join(", ", KnownAnswers);
                return false;
            }
            if (stub == null)
            {
                string why;
                stub = FakeGateway.Start(answer, out why);
                if (stub == null) { detail = E2EHarness.SkipMark + why; return false; }
            }
            else stub.Answers(answer);

            MainForm f = Window(h);
            if (f == null) { detail = "the window is gone"; return false; }
            int timeout = (int)E2EHarness.F(f, "ApiTimeoutMs");
            string model = (string)E2EHarness.F(f, "apiModel");
            E2EHarness.SetF(f, "model", new ModelClassifier(
                Classifier.HttpTransport(stub.Url, "", model, timeout)));
            E2EHarness.SetF(f, "apiOn", true);
            detail = "the window asks " + stub.Url + " (" + answer + "), giving it " + timeout + " ms to answer";
            return true;
        }

        private static bool AnswersWith(string answer, out string detail)
        {
            detail = "";
            if (Array.IndexOf(KnownAnswers, answer) < 0)
            {
                detail = "no such answer \"" + answer + "\": " + string.Join(", ", KnownAnswers);
                return false;
            }
            if (stub == null) { detail = "no listener yet: \"gateway on <answer>\" comes first"; return false; }
            stub.Answers(answer);
            detail = "from now on it answers " + answer;
            return true;
        }

        private static bool Calls(string tail, out string detail)
        {
            detail = "";
            string n = tail.StartsWith("=", StringComparison.Ordinal) ? tail.Substring(1).Trim() : tail;
            int want;
            if (!int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out want))
            {
                detail = "\"gateway calls\" wants \"= <n>\", not \"" + tail + "\"";
                return false;
            }
            if (stub == null) { detail = "no listener yet: \"gateway on <answer>\" comes first"; return false; }
            int got = stub.Calls;
            if (got != want)
            {
                detail = "it was asked " + got + " time(s), not " + want;
                return false;
            }
            string odd = stub.Strange;
            if (odd.Length > 0) { detail = "asked " + got + " time(s), but: " + odd; return false; }
            detail = got + " call(s), each a POST to /v1/chat/completions carrying an Authorization header "
                + "and the program's own body";
            return true;
        }

        // The pause the gate started is over. Nothing in the program takes a
        // clock, so the gate's own retry time is moved instead of the world's;
        // a gate that is not shut has no pause, and a scenario that pretends
        // otherwise is asking the wrong question.
        private static bool Due(E2EHarness h, out string detail)
        {
            detail = "";
            MainForm f = Window(h);
            if (f == null) { detail = "the window is gone"; return false; }
            object gate = E2EHarness.F(f, "gatewayGate");
            if (gate == null) { detail = "MainForm.gatewayGate is gone"; return false; }
            if (!(bool)E2EHarness.F(gate, "_open"))
            {
                detail = "the gateway is not shut out: there is no pause to be over";
                return false;
            }
            DateTime was = (DateTime)E2EHarness.F(gate, "_retryAt");
            E2EHarness.SetF(gate, "_retryAt", DateTime.Now.AddSeconds(-1.0));
            detail = "the pause that had another "
                + Math.Max(0.0, (was - DateTime.Now).TotalSeconds).ToString("0", CultureInfo.InvariantCulture)
                + " s to run is over: the next whisper is the probe";
            return true;
        }

        private static bool Health(E2EHarness h, string tail, out string detail)
        {
            detail = "";
            Match m = Within.Match(tail);
            if (!m.Success) { detail = "\"gateway health\" wants a limit (within <ms>)"; return false; }
            string want = tail.Substring(0, m.Index).Trim();
            if (want.Length == 0) { detail = "\"gateway health\" wants the text the line should hold"; return false; }
            int ms = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);

            MainForm f = Window(h);
            if (f == null) { detail = "the window is gone"; return false; }
            Control line = E2EHarness.F(f, "lblHealth") as Control;
            if (line == null) { detail = "MainForm.lblHealth is gone: the health line cannot be read"; return false; }

            string seen = "";
            bool ok = h.WaitUntil(delegate
            {
                seen = TextOf(f, line);
                return seen.IndexOf(want, StringComparison.Ordinal) >= 0;
            }, ms);
            detail = "the health line says \"" + seen + "\"";
            return ok;
        }

        // The label belongs to the window's thread: RefreshDecisionPane writes
        // it there, off the clock timer, while this runs on the suite's thread.
        private static string TextOf(Form f, Control c)
        {
            if (f == null || f.IsDisposed) return "";
            string text = "";
            try
            {
                IAsyncResult r = f.BeginInvoke((MethodInvoker)delegate { text = c.Text ?? ""; });
                if (!r.AsyncWaitHandle.WaitOne(2000)) return "";
            }
            catch (Exception) { return ""; }
            return text;
        }

        private static MainForm Window(E2EHarness h)
        {
            return h == null ? null : E2EHarness.F(h, "form") as MainForm;
        }

        internal static void Shut()
        {
            FakeGateway g = stub;
            stub = null;
            if (g != null) g.Stop();
        }

        // ==================================================================
        // The step's own test: it is new, so the format it is written in is
        // proven here rather than only in the scenarios that use it.
        // ==================================================================

        private static void StepItself()
        {
            TestKit.Suite("E2E gateway: the \"gateway\" step itself");
            string[] lines =
            {
                "// a comment",
                "gateway   on garbage",
                "red:      gateway calls = 9",
                "gateway   calls = 2",
                "gateway   health шлюз не отвечает within 4000"
            };

            string error;
            List<E2EStep> steps = E2EScript.Compile(lines, false, out error);
            TestKit.Check(steps != null && error.Length == 0, "the gateway steps compile", error);
            if (steps == null) return;
            TestKit.Eq(steps.Count, 3, "the comment and the red line are left out");
            TestKit.Eq(steps[0].Verb, "gateway", "the verb is read");
            TestKit.Eq(steps[0].Arg, "on garbage", "and the rest of the line is the step's own to read");
            TestKit.Eq(steps[2].Arg, "health шлюз не отвечает within 4000",
                "a limit is the step's own too: \"gateway\" is not one of the timed verbs");

            List<E2EStep> red = E2EScript.Compile(lines, true, out error);
            TestKit.Check(red != null && error.Length == 0, "and they compile in red mode", error);
            if (red != null && red.Count == 3)
                TestKit.Eq(red[1].Arg, "calls = 9", "where the red line stands in for the step after it");

            // Each form refuses what it cannot do instead of passing quietly,
            // and none of them touches the window to say so.
            string detail;
            TestKit.Ok(!GatewayStep(null, "nonsense", out detail) && detail.IndexOf("no gateway step") >= 0,
                "a step nobody wrote fails: " + detail);
            TestKit.Ok(!GatewayStep(null, "on sideways", out detail) && detail.IndexOf("no such answer") >= 0,
                "an answer the listener cannot give fails: " + detail);
            TestKit.Ok(!GatewayStep(null, "calls = x", out detail) && detail.IndexOf("wants") >= 0,
                "\"calls\" without a number fails: " + detail);
            TestKit.Ok(!GatewayStep(null, "health nothing at all", out detail) && detail.IndexOf("limit") >= 0,
                "\"health\" without a limit fails: " + detail);
            TestKit.Ok(!GatewayStep(null, "calls = 2", out detail) && detail.IndexOf("no listener") >= 0,
                "a count asked before anything listens fails: " + detail);
            TestKit.Ok(!GatewayStep(null, "due", out detail) && detail.IndexOf("window") >= 0,
                "and so does a pause wound on with no window: " + detail);
        }

        // ==================================================================
        // The listener
        //
        // An OpenAI-shaped answer on 127.0.0.1, the way tests\WiringTests.cs
        // stands in for Telegram. It reads the request to the end before it
        // answers - the program writes a body and waits for one - and it counts
        // what it was asked, which is the only exact way to say that a shut-out
        // gateway was not asked again. Nothing of the body is ever kept: the
        // whisper is in there.
        // ==================================================================

        private sealed class FakeGateway
        {
            // 8781-8795 are the Telegram fakes' (tests\TelegramTests.cs,
            // tests\WiringTests.cs). A port left behind by a run that was
            // killed is why there is more than one.
            private const int FirstPort = 8796;
            private const int LastPort = 8799;

            private readonly HttpListener listener;
            private readonly object gate = new object();
            // Answered never, and held so that the connection stays open: that
            // is what a gateway that has stopped talking looks like.
            private readonly List<HttpListenerContext> held = new List<HttpListenerContext>();
            private readonly List<string> strange = new List<string>();
            private string answer;
            private int calls;

            public readonly string Url;

            private FakeGateway(HttpListener l, string url, string a)
            {
                listener = l;
                Url = url;
                answer = a;
            }

            public static FakeGateway Start(string answer, out string why)
            {
                why = "";
                for (int port = FirstPort; port <= LastPort; port++)
                {
                    string url = "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + "/";
                    HttpListener l = new HttpListener();
                    l.Prefixes.Add(url);
                    try { l.Start(); }
                    catch (Exception ex)
                    {
                        why = "no local port for a fake gateway (" + url + "): " + ex.Message;
                        continue;
                    }
                    FakeGateway g = new FakeGateway(l, url, answer);
                    Thread serve = new Thread(g.Serve);
                    serve.IsBackground = true;
                    serve.Name = "e2e-gateway";
                    serve.Start();
                    return g;
                }
                return null;
            }

            public int Calls
            {
                get { lock (gate) { return calls; } }
            }

            // "" while every call looked like the program's own.
            public string Strange
            {
                get { lock (gate) { return string.Join("; ", strange.ToArray()); } }
            }

            public void Answers(string a)
            {
                lock (gate) { answer = a; }
            }

            public void Stop()
            {
                lock (gate)
                {
                    for (int i = 0; i < held.Count; i++)
                        try { held[i].Response.Abort(); } catch (Exception) { }
                    held.Clear();
                }
                try { listener.Stop(); } catch (Exception) { }
                try { listener.Close(); } catch (Exception) { }
            }

            private void Serve()
            {
                while (true)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (Exception) { return; }        // Stop(): the scenario is over

                    string mine;
                    try
                    {
                        string body;
                        using (StreamReader r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                            body = r.ReadToEnd();
                        string odd = Odd(ctx.Request, body);
                        body = null;                      // the whisper is in it: it is not kept
                        lock (gate)
                        {
                            calls++;
                            mine = answer;
                            if (odd.Length > 0 && strange.Count < 4) strange.Add(odd);
                        }
                    }
                    catch (Exception ex)
                    {
                        lock (gate) { calls++; if (strange.Count < 4) strange.Add("unreadable: " + ex.Message); }
                        continue;
                    }

                    if (mine == Stall) { lock (gate) held.Add(ctx); continue; }
                    try { Answer(ctx, mine); } catch (Exception) { }
                }
            }

            // What the owner's own program sends, named without quoting any of
            // it: the shape only. Anything else means the scenario proved
            // nothing, and "gateway calls" says so instead of passing.
            private static string Odd(HttpListenerRequest req, string body)
            {
                List<string> bad = new List<string>();
                if (req.HttpMethod != "POST") bad.Add("a " + req.HttpMethod + ", not a POST");
                if (req.Url.AbsolutePath != "/v1/chat/completions")
                    bad.Add("the path was " + req.Url.AbsolutePath);
                string auth = req.Headers["Authorization"];
                if (auth == null || !auth.StartsWith("Bearer", StringComparison.Ordinal))
                    bad.Add("no Bearer authorization");
                if (body == null || body.IndexOf("\"messages\"", StringComparison.Ordinal) < 0
                    || body.IndexOf("\"model\"", StringComparison.Ordinal) < 0)
                    bad.Add("the body is not a chat completion");
                return string.Join(", ", bad.ToArray());
            }

            private static void Answer(HttpListenerContext ctx, string answer)
            {
                string json;
                if (answer == Unauthorized)
                {
                    ctx.Response.StatusCode = 401;
                    ctx.Response.StatusDescription = "Unauthorized";
                    json = "{\"error\":{\"message\":\"no key\",\"type\":\"invalid_request_error\"}}";
                }
                else if (answer == Garbage)
                {
                    // A chatty model: ModelClassifier.TryMap refuses it, which
                    // is the commonest failure there is after a dead host.
                    json = Choice("I think he wants to buy");
                }
                else json = Choice(answer == Junk ? "JUNK" : "BUY");

                byte[] data = Encoding.UTF8.GetBytes(json);
                ctx.Response.ContentType = "application/json";
                ctx.Response.ContentLength64 = data.Length;
                ctx.Response.OutputStream.Write(data, 0, data.Length);
                ctx.Response.OutputStream.Close();
            }

            private static string Choice(string content)
            {
                return "{\"id\":\"e2e\",\"object\":\"chat.completion\",\"choices\":[{\"index\":0,"
                    + "\"message\":{\"role\":\"assistant\",\"content\":\"" + content + "\"},"
                    + "\"finish_reason\":\"stop\"}]}";
            }
        }
    }
}
