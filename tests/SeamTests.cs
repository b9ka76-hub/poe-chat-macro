using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

namespace PoeChatMacro
{
    // The seam an overlay window will hang off. The program copies the screen
    // and clicks the mouse by itself, and a window lying over the game would
    // be in the copy and under the click - so both places say "about to" and
    // "done" to whoever listens. Nobody listens yet; this pins the saying.
    //
    // Nothing here moves the mouse. The only point ever handed to PoeMouse is
    // (-1, -1), which Send refuses before SendInput - and the way there is
    // read first, as it is written, so that this does not rest on the code
    // under test. There is one real grab, two pixels by two: it reads the
    // screen and touches nothing.
    internal static class SeamTests
    {
        public static void RunAll()
        {
            TestKit.Suite("Seam: the hooks");
            NobodyListeningIsNothing();
            TheListenerHearsWhatWasSaid();
            AListenerThatThrowsIsKeptAsText();

            TestKit.Suite("Seam: the mouse, without the mouse");
            TheGateKnowsARefusalFromItsAbsence();
            TheGateKnowsADoorwayFromADetour();
            TheGateShutsOnTheFileItself();
            ARefusedSendIsStillAPair();
            AThrowingListenerChangesNoSend();

            TestKit.Suite("Seam: the grab");
            AGrabThatNeverHappensIsNotAnnounced();
            ARealGrabIsAPair();

            TestKit.Suite("Seam: the shape of the source");
            TheGrabPairSitsOnTheCopy();
            TheSendPairWrapsTheMethod();
            TheRefillSaysSoBeforeItTouchesTheClipboard();
        }

        // Statics outlive a suite, and a listener left behind would be told
        // about every grab made by whatever runs after this.
        private static void Quiet()
        {
            ScreenGrab.GrabHook = null;
            ScreenGrab.GrabHookFault = "";
            PoeMouse.SendHook = null;
            PoeMouse.SendHookFault = "";
        }

        private static string Said(Rectangle r, bool done)
        {
            return r.X + "," + r.Y + "," + r.Width + "," + r.Height + (done ? " after" : " before");
        }

        private static string Said(int x, int y, bool click, bool done)
        {
            return x + "," + y + (click ? " click" : " move") + (done ? " after" : " before");
        }

        private static string Joined(List<string> said)
        {
            return string.Join(" | ", said.ToArray());
        }

        // The name of whatever came flying out, or "" when nothing did. Left
        // to fly, it would take the whole run down instead of failing a line.
        private static string Thrown(Action act)
        {
            try { act(); return ""; }
            catch (Exception ex) { return ex.GetType().Name; }
        }

        private static bool Has(string text, string what)
        {
            return text.IndexOf(what, StringComparison.Ordinal) >= 0;
        }

        // ---- the hooks ----------------------------------------------------

        // The app runs with nobody listening - for now, always. The helpers
        // must then be nothing at all.
        private static void NobodyListeningIsNothing()
        {
            try
            {
                Quiet();

                string threw = Thrown(delegate
                {
                    ScreenGrab.TellGrab(1, 2, 3, 4, false);
                    ScreenGrab.TellGrab(1, 2, 3, 4, true);
                });
                TestKit.Eq(threw, "", "TellGrab with nobody listening does nothing");
                TestKit.Eq(ScreenGrab.GrabHookFault, "", "and leaves no fault behind");

                threw = Thrown(delegate
                {
                    PoeMouse.TellSend(1, 2, true, false);
                    PoeMouse.TellSend(1, 2, true, true);
                });
                TestKit.Eq(threw, "", "TellSend with nobody listening does nothing");
                TestKit.Eq(PoeMouse.SendHookFault, "", "and leaves no fault behind either");
            }
            finally { Quiet(); }
        }

        // No two numbers the same and the flags opposite, so a swapped pair
        // of arguments cannot pass.
        private static void TheListenerHearsWhatWasSaid()
        {
            try
            {
                Quiet();

                var grabs = new List<string>();
                ScreenGrab.GrabHook = delegate(Rectangle r, bool done) { grabs.Add(Said(r, done)); };
                ScreenGrab.TellGrab(7, 11, 13, 17, false);
                ScreenGrab.TellGrab(7, 11, 13, 17, true);
                TestKit.Eq(Joined(grabs), "7,11,13,17 before | 7,11,13,17 after",
                    "the grab listener hears the rectangle and the phase it was told");
                TestKit.Eq(ScreenGrab.GrabHookFault, "",
                    "and a listener that behaves leaves no fault");

                var sends = new List<string>();
                PoeMouse.SendHook = delegate(int x, int y, bool click, bool done)
                {
                    sends.Add(Said(x, y, click, done));
                };
                PoeMouse.TellSend(7, 11, true, false);
                PoeMouse.TellSend(7, 11, false, true);
                TestKit.Eq(Joined(sends), "7,11 click before | 7,11 move after",
                    "the send listener hears the point, the click and the phase");
                TestKit.Eq(PoeMouse.SendHookFault, "", "and leaves no fault either");
            }
            finally { Quiet(); }
        }

        // A broken listener must not cost a grab or a click, and must not
        // vanish without a trace either: the last throw is kept as text.
        private static void AListenerThatThrowsIsKeptAsText()
        {
            try
            {
                Quiet();

                ScreenGrab.GrabHook = delegate(Rectangle r, bool done)
                {
                    if (!done) throw new InvalidOperationException("grab listener broke");
                    throw new NotSupportedException("and broke again");
                };

                string threw = Thrown(delegate { ScreenGrab.TellGrab(1, 2, 3, 4, false); });
                string fault = ScreenGrab.GrabHookFault ?? "";
                TestKit.Eq(threw, "", "a grab listener that throws does not throw through TellGrab");
                TestKit.Ok(fault.Length > 0, "the throw is kept as text");
                TestKit.Check(Has(fault, "InvalidOperationException"),
                    "which names the kind of exception", "fault: " + fault);
                TestKit.Ok(Has(fault, "grab listener broke"), "and carries what it said");

                threw = Thrown(delegate { ScreenGrab.TellGrab(1, 2, 3, 4, true); });
                fault = ScreenGrab.GrabHookFault ?? "";
                TestKit.Eq(threw, "", "nor on the way out");
                TestKit.Check(
                    Has(fault, "NotSupportedException") && !Has(fault, "InvalidOperationException"),
                    "and the last throw is the one kept", "fault: " + fault);

                PoeMouse.SendHook = delegate(int x, int y, bool click, bool done)
                {
                    if (!done) throw new InvalidOperationException("send listener broke");
                    throw new NotSupportedException("and broke again");
                };

                threw = Thrown(delegate { PoeMouse.TellSend(1, 2, true, false); });
                fault = PoeMouse.SendHookFault ?? "";
                TestKit.Eq(threw, "", "a send listener that throws does not throw through TellSend");
                TestKit.Ok(fault.Length > 0, "the throw is kept as text");
                TestKit.Check(Has(fault, "InvalidOperationException"),
                    "which names the kind of exception", "fault: " + fault);
                TestKit.Ok(Has(fault, "send listener broke"), "and carries what it said");

                threw = Thrown(delegate { PoeMouse.TellSend(1, 2, true, true); });
                fault = PoeMouse.SendHookFault ?? "";
                TestKit.Eq(threw, "", "nor on the way out");
                TestKit.Check(
                    Has(fault, "NotSupportedException") && !Has(fault, "InvalidOperationException"),
                    "and the last throw is the one kept", "fault: " + fault);
            }
            finally { Quiet(); }
        }

        // ---- the mouse ----------------------------------------------------
        //
        // Two tests below call the real MoveTo and ClickAt, and all that stands
        // between (-1, -1) and somebody's cursor is one refusal inside Send -
        // in a file that is not this suite's and is being edited. A test must
        // not lean on the code it tests for its own safety: lose that refusal
        // in a merge, or teach Send about a second monitor, and a run beside a
        // live game would click. So the way down is read first, as it is
        // written: MoveTo and ClickAt must lead straight to Send, and Send
        // must refuse ahead of everything that moves the mouse. Only then is
        // the mouse called.

        private const string NoBody = "there is no Send to read";
        private const string NoSendInput = "no SendInput( in Send: cannot tell what moves the mouse";
        private const string NoRefusal = "no 'if (x < 0 || y < 0' in Send";
        private const string NotARefusal = "the negative point is not answered with 'return false'";
        private const string MovesFirst = "the mouse is moved before the negative point is refused";
        private const string LeavesFirst = "Send can hand the point on before it gets to the refusal";
        private const string NotStraight = "it is no longer just 'return Send(x, y, ...);'";

        // What moves a mouse on Windows. Send uses only the first today; the
        // other two are named so that one of them slipped in ahead of the
        // refusal shuts the gate as well.
        private static readonly string[] Movers = { "SendInput(", "SetCursorPos(", "mouse_event(" };

        // Why Send must NOT be handed a point off the screen, or "" when it
        // may be. Pure: the text of the method body in, the verdict out. It
        // errs towards "no" - a gate shut for nothing fails one line, a gate
        // open for nothing right-clicks in somebody's game.
        private static string WhyNotSafeToSend(string sendBody)
        {
            string code = OneSpaced(CodeOnly(sendBody ?? ""));
            if (code.Length == 0) return NoBody;
            if (code.IndexOf("SendInput(", StringComparison.Ordinal) < 0) return NoSendInput;

            int guard = code.IndexOf("if (x < 0 || y < 0", StringComparison.Ordinal);
            if (guard < 0) return NoRefusal;

            // The refusal's own return. A closing brace before it means the
            // condition did something else and the return is somebody else's.
            int ret = code.IndexOf("return false", guard, StringComparison.Ordinal);
            if (ret < 0 || code.IndexOf('}', guard, ret - guard) >= 0) return NotARefusal;

            for (int i = 0; i < Movers.Length; i++)
            {
                int at = code.IndexOf(Movers[i], StringComparison.Ordinal);
                if (at >= 0 && at < ret) return MovesFirst;
            }

            // Nothing may leave Send ahead of the refusal but another
            // refusal: an early hand-off to some other method goes round it.
            string ahead = code.Substring(0, guard);
            if (Count(ahead, "return") != Count(ahead, "return false")) return LeavesFirst;
            return "";
        }

        // Runs of blanks, line ends included, down to one space each: a
        // condition is the same condition however it is wrapped.
        private static string OneSpaced(string text)
        {
            StringBuilder sb = new StringBuilder(text.Length);
            bool gap = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsWhiteSpace(text[i])) { gap = true; continue; }
                if (gap && sb.Length > 0) sb.Append(' ');
                gap = false;
                sb.Append(text[i]);
            }
            return sb.ToString();
        }

        // Why a caller of Send is more than a doorway to it, or "" when it is
        // just that. MoveTo and ClickAt are what the tests really call, and a
        // refusal inside Send is worth nothing if one of them stops going
        // there - or pulls the point onto the screen before it does.
        private static string WhyNotStraightToSend(string callerBody)
        {
            const string head = "{ return Send(x, y, ";
            const string tail = "); }";
            string code = OneSpaced(CodeOnly(callerBody ?? ""));
            if (code.Length < head.Length + tail.Length) return NotStraight;
            if (!code.StartsWith(head, StringComparison.Ordinal)) return NotStraight;
            if (!code.EndsWith(tail, StringComparison.Ordinal)) return NotStraight;

            // One statement and one call: whatever else is handed to Send,
            // nothing more is done here and nothing is worked out on the way.
            string rest = code.Substring(head.Length, code.Length - head.Length - tail.Length);
            return rest.IndexOfAny(new char[] { '(', ')', ';', '{', '}' }) >= 0 ? NotStraight : "";
        }

        // The whole way down, from the two calls the tests make to SendInput:
        // the text of InviteBack.cs in, the verdict out.
        private static string WhyNotSafeToCall(string source)
        {
            string code = CodeOnly(source ?? "");

            string why = WhyNotStraightToSend(Body(code, "public static bool MoveTo("));
            if (why.Length > 0) return "MoveTo: " + why;
            why = WhyNotStraightToSend(Body(code, "public static bool ClickAt("));
            if (why.Length > 0) return "ClickAt: " + why;

            return WhyNotSafeToSend(Body(code, "private static bool Send("));
        }

        // The gate itself. False, with a failed line and not one call to the
        // mouse, unless the way down as written beside the suite refuses
        // first. It judges the text the build was made from a moment ago, not
        // the binary - which is the right aim for a merge or a rewrite.
        private static bool TheMouseMayBeCalled(string what)
        {
            string src = Src("InviteBack.cs");
            string why = src == null
                ? "InviteBack.cs is not beside the suite"
                : WhyNotSafeToCall(src);
            if (why.Length == 0)
            {
                TestKit.Ok(true,
                    what + ": the way to SendInput was read first, and the refusal still bars it");
                return true;
            }
            TestKit.Check(false,
                what + " not run: the refusal before SendInput is not where it must be", why);
            return false;
        }

        // Method bodies for the gate to judge. They are text: nothing in them
        // is ever run.
        private const string Refusal =
            "    if (x < 0 || y < 0 || x >= sw || y >= sh)\n" +
            "    {\n" +
            "        error = \"off the screen: \" + x + \",\" + y;\n" +
            "        return false;\n" +
            "    }\n";
        private const string Inject =
            "    uint sent = SendInput((uint)inputs.Length, inputs, size);\n" +
            "    return sent == inputs.Length;\n";

        // Send as it stands today, seam and all, in miniature.
        private const string SendAsWritten =
            "{\n" +
            "    error = \"\";\n" +
            "    TellSend(x, y, click, false);\n" +
            "    try\n" +
            "    {\n" +
            "    int sw = ScreenGrab.ScreenWidth, sh = ScreenGrab.ScreenHeight;\n" +
            "    if (sw <= 1 || sh <= 1) { error = \"no screen\"; return false; }\n" +
            Refusal + Inject +
            "    }\n" +
            "    finally { TellSend(x, y, click, true); }\n" +
            "}\n";

        private static string Commented(string lines)
        {
            return "//" + lines.TrimEnd('\n').Replace("\n", "\n//") + "\n";
        }

        // The gate's judgement of Send. Each body that must be turned away is
        // turned away for its own reason, so none can pass by tripping
        // another rule.
        private static void TheGateKnowsARefusalFromItsAbsence()
        {
            const string wrapped =
                "{\n" +
                "    if (x < 0 ||\n" +
                "        y < 0)\n" +
                "        return false;\n" +
                Inject + "}\n";
            const string onlyWords =
                "{\n" +
                "    error = \"if (x < 0 || y < 0) return false;\";\n" +
                Inject + "}\n";
            // The second-monitor way of going wrong: the point is pulled back
            // onto the screen instead of being turned away.
            const string pulledBack =
                "    if (x < 0 || y < 0 || x >= sw || y >= sh)\n" +
                "    {\n" +
                "        x = 0; y = 0;\n" +
                "    }\n";
            const string notItsOwn =
                "{\n" + pulledBack + "    if (!ready) return false;\n" + Inject + "}\n";
            const string warpedFirst =
                "{\n    SetCursorPos(x, y);\n" + Refusal + Inject + "}\n";
            const string noSendInput =
                "{\n" + Refusal + "    return Deliver(inputs);\n}\n";
            const string handedOn =
                "{\n    if (right) return SendRight(x, y, out error);\n" + Refusal + Inject + "}\n";

            TestKit.Eq(WhyNotSafeToSend(SendAsWritten), "",
                "a Send that refuses before SendInput may be called");
            TestKit.Eq(WhyNotSafeToSend(wrapped), "",
                "and so may one whose refusal is wrapped another way");

            TestKit.Eq(WhyNotSafeToSend("{\n" + Inject + Refusal + "}\n"), MovesFirst,
                "a refusal that comes after SendInput is too late");
            TestKit.Eq(WhyNotSafeToSend("{\n" + Inject + "}\n"), NoRefusal,
                "no refusal at all is no");
            TestKit.Eq(WhyNotSafeToSend("{\n" + Commented(Refusal) + Inject + "}\n"), NoRefusal,
                "a refusal that is commented out is no refusal");
            TestKit.Eq(WhyNotSafeToSend(""), NoBody,
                "an empty body is no");
            TestKit.Eq(WhyNotSafeToSend(null), NoBody,
                "and so is no body at all");

            TestKit.Eq(WhyNotSafeToSend(onlyWords), NoRefusal,
                "a refusal that is only words in a string is no refusal");
            TestKit.Eq(WhyNotSafeToSend("{\n" + pulledBack + Inject + "}\n"), NotARefusal,
                "a condition that pulls the point back onto the screen is not a refusal");
            TestKit.Eq(WhyNotSafeToSend(notItsOwn), NotARefusal,
                "not even with somebody else's 'return false' further down");
            TestKit.Eq(WhyNotSafeToSend(warpedFirst), MovesFirst,
                "another way of moving the mouse ahead of the refusal is no");
            TestKit.Eq(WhyNotSafeToSend(handedOn), LeavesFirst,
                "so is a way round it: the point handed on before the refusal is reached");
            TestKit.Eq(WhyNotSafeToSend(noSendInput), NoSendInput,
                "and a Send with no SendInput in it cannot be vouched for");
        }

        // The gate's judgement of the two doors, and of the three together.
        // What the tests call is MoveTo and ClickAt; Send is only where those
        // are supposed to lead.
        private static void TheGateKnowsADoorwayFromADetour()
        {
            const string moveBody = "{\n    return Send(x, y, false, false, out error);\n}\n";
            const string clickBody = "{\n    return Send(x, y, true, right, out error);\n}\n";
            const string pulledIn =
                "{\n    return Send(Math.Max(0, x), Math.Max(0, y), false, false, out error);\n}\n";
            const string somethingFirst =
                "{\n    SetCursorPos(x, y);\n    return Send(x, y, false, false, out error);\n}\n";
            const string elsewhere = "{\n    return Warp(x, y, out error);\n}\n";
            string commentedOut = "{\n" + Commented(moveBody) + "    return true;\n}\n";

            TestKit.Eq(WhyNotStraightToSend(moveBody), "",
                "a caller that only hands the point on to Send is a doorway");
            TestKit.Eq(WhyNotStraightToSend(clickBody), "",
                "with a click as much as without");
            TestKit.Eq(WhyNotStraightToSend(pulledIn), NotStraight,
                "one that pulls the point onto the screen on the way is not");
            TestKit.Eq(WhyNotStraightToSend(somethingFirst), NotStraight,
                "nor one that does something of its own first");
            TestKit.Eq(WhyNotStraightToSend(elsewhere), NotStraight,
                "nor one that goes somewhere else altogether");
            TestKit.Eq(WhyNotStraightToSend(commentedOut), NotStraight,
                "nor one whose way to Send is commented out");
            TestKit.Eq(WhyNotStraightToSend(""), NotStraight, "an empty caller is no doorway");
            TestKit.Eq(WhyNotStraightToSend(null), NotStraight, "and neither is none");

            // The file in miniature: the two doors, then Send.
            const string moveTo =
                "public static bool MoveTo(int x, int y, out string error)\n" + moveBody;
            const string clickAt =
                "public static bool ClickAt(int x, int y, bool right, out string error)\n" +
                clickBody;
            const string sendHead =
                "private static bool Send(int x, int y, bool click, bool right,\n" +
                "                         out string error)\n";
            const string send = sendHead + SendAsWritten;
            string detour = clickAt.Replace("Send(x", "Warp(x");

            TestKit.Eq(WhyNotSafeToCall(moveTo + clickAt + send), "",
                "both doors and a Send that refuses first: the mouse may be called");
            TestKit.Eq(WhyNotSafeToCall(clickAt + send), "MoveTo: " + NotStraight,
                "a MoveTo that cannot be found cannot be vouched for");
            TestKit.Eq(WhyNotSafeToCall(moveTo + detour + send), "ClickAt: " + NotStraight,
                "a ClickAt that goes elsewhere shuts the gate, whatever Send does");
            TestKit.Eq(WhyNotSafeToCall(moveTo + clickAt + sendHead + "{\n" + Inject + "}\n"),
                NoRefusal,
                "and two good doors do not make up for a Send that refuses nothing");
            TestKit.Eq(WhyNotSafeToCall(null), "MoveTo: " + NotStraight,
                "no source at all is no");
        }

        // The same judgement on the file itself instead of a miniature: as it
        // stands, and then with a piece of its TEXT swapped for another.
        // Nothing is built from the swapped text and nothing is run; it is
        // only read back, which is the one safe way to watch the gate shut on
        // the real thing.
        private static void TheGateShutsOnTheFileItself()
        {
            string src = Src("InviteBack.cs");
            if (src == null)
            {
                TestKit.Skip("InviteBack.cs beside the suite", "source tree not next to the tests");
                return;
            }

            const string refusal = "if (x < 0 || y < 0 || x >= sw || y >= sh)";
            const string before = "TellSend(x, y, click, false);";
            const string clickDoor = "return Send(x, y, true, right, out error);";

            TestKit.Eq(WhyNotSafeToCall(src), "",
                "InviteBack.cs as it stands lets the mouse be called");
            Swapped(src, refusal, "if (x >= sw || y >= sh)", NoRefusal,
                "with the negative half of its refusal gone it does not");
            Swapped(src, refusal, "// " + refusal, NoRefusal,
                "nor with the refusal commented out");
            Swapped(src, before, before + " SetCursorPos(x, y);", MovesFirst,
                "nor with the cursor set ahead of the refusal");
            Swapped(src, before, before + " if (right) return Other(x, y);", LeavesFirst,
                "nor with a hand-off ahead of it");
            Swapped(src, clickDoor, "return Send(0, 0, true, right, out error);",
                "ClickAt: " + NotStraight,
                "nor with ClickAt sending the point to the corner instead");
        }

        // The file with one piece of its text swapped, judged. A piece that is
        // not there to swap is skipped out loud: with it gone the gate has
        // already said its own "no" above.
        private static void Swapped(string src, string piece, string instead, string want,
                                    string what)
        {
            if (!Has(src, piece))
            {
                TestKit.Skip(what, "the file no longer reads: " + piece);
                return;
            }
            TestKit.Eq(WhyNotSafeToCall(src.Replace(piece, instead)), want, what);
        }

        // The pair wraps the whole of Send, refusals included, and that is
        // what lets it be RUN here: (-1, -1) is turned away before SendInput,
        // so the cursor never moves and both halves are still heard.
        private static void ARefusedSendIsStillAPair()
        {
            if (!TheMouseMayBeCalled("a refused send")) return;

            try
            {
                Quiet();

                var said = new List<string>();
                PoeMouse.SendHook = delegate(int x, int y, bool click, bool done)
                {
                    said.Add(Said(x, y, click, done));
                };

                string err;
                bool ok = PoeMouse.MoveTo(-1, -1, out err);
                TestKit.Ok(!ok, "a move to a point off the screen is refused");
                TestKit.Ok(!string.IsNullOrEmpty(err), "with a reason");
                TestKit.Eq(Joined(said), "-1,-1 move before | -1,-1 move after",
                    "and the listener heard it twice: before, then after");

                said.Clear();
                ok = PoeMouse.ClickAt(-1, -1, true, out err);
                TestKit.Ok(!ok, "a click at a point off the screen is refused");
                TestKit.Ok(!string.IsNullOrEmpty(err), "with a reason");
                TestKit.Eq(Joined(said), "-1,-1 click before | -1,-1 click after",
                    "and heard twice, as a click");

                TestKit.Eq(PoeMouse.SendHookFault, "", "a listener that behaves leaves no fault");
            }
            finally { Quiet(); }
        }

        // A listener that throws on both halves: the answer and the reason
        // are the ones Send gives with nobody listening at all.
        private static void AThrowingListenerChangesNoSend()
        {
            if (!TheMouseMayBeCalled("a send with a broken listener")) return;

            try
            {
                Quiet();

                string plainMoveErr, plainClickErr;
                bool plainMove = PoeMouse.MoveTo(-1, -1, out plainMoveErr);
                bool plainClick = PoeMouse.ClickAt(-1, -1, true, out plainClickErr);
                TestKit.Ok(!plainMove && !string.IsNullOrEmpty(plainMoveErr),
                    "with nobody listening a move off the screen is refused with a reason");
                TestKit.Ok(!plainClick && !string.IsNullOrEmpty(plainClickErr),
                    "and so is a click");

                int told = 0;
                PoeMouse.SendHook = delegate(int x, int y, bool click, bool done)
                {
                    told++;
                    throw new InvalidOperationException("send listener broke");
                };

                string err = null;
                bool ok = true;
                string threw = Thrown(delegate { ok = PoeMouse.MoveTo(-1, -1, out err); });
                string fault = PoeMouse.SendHookFault ?? "";
                TestKit.Eq(threw, "", "a listener that throws does not throw through MoveTo");
                TestKit.Eq(ok, plainMove, "the answer is the one given with nobody listening");
                TestKit.Eq(err, plainMoveErr, "and so is the reason");
                TestKit.Eq(told, 2, "both halves were still said");
                TestKit.Check(Has(fault, "InvalidOperationException"),
                    "and the throw is kept as text", "fault: " + fault);

                told = 0;
                PoeMouse.SendHookFault = "";
                err = null;
                ok = true;
                threw = Thrown(delegate { ok = PoeMouse.ClickAt(-1, -1, true, out err); });
                fault = PoeMouse.SendHookFault ?? "";
                TestKit.Eq(threw, "", "nor through ClickAt");
                TestKit.Eq(ok, plainClick, "the answer is the one given with nobody listening");
                TestKit.Eq(err, plainClickErr, "and so is the reason");
                TestKit.Eq(told, 2, "both halves were still said");
                TestKit.Check(Has(fault, "InvalidOperationException"),
                    "and the throw is kept as text", "fault: " + fault);
            }
            finally { Quiet(); }
        }

        // ---- the grab -----------------------------------------------------

        // A grab refused before it starts is no business of the listener's:
        // an overlay hidden for a copy that never comes blinks for nothing.
        // Zero pixels wide on purpose: whatever GreyStrip does with it, there
        // is nothing in such a region to copy.
        private static void AGrabThatNeverHappensIsNotAnnounced()
        {
            try
            {
                Quiet();

                var said = new List<string>();
                ScreenGrab.GrabHook = delegate(Rectangle r, bool done) { said.Add(Said(r, done)); };

                int w, h;
                string error;
                byte[] grey = ScreenGrab.GreyStrip(0, 0, 0, 5, out w, out h, out error);
                TestKit.Ok(grey == null, "an empty region is refused");
                TestKit.Eq(Joined(said), "",
                    "and the listener is not told about a grab that never happens");
            }
            finally { Quiet(); }
        }

        // The one real grab in the whole suite, as small as it gets: four
        // pixels off the corner of the screen, read once. Reading them moves
        // nothing and types nothing. The listener writes both halves down and
        // breaks on the first, which is the worst it can do - and the grab
        // must still say both, must not throw, and must not pass the
        // listener's trouble off as its own. Whether the copy itself works is
        // the machine's business: a locked desktop refuses it.
        private static void ARealGrabIsAPair()
        {
            // Two pixels each way, or the screen would clip the rectangle
            // and the listener would rightly be told a smaller one.
            if (ScreenGrab.ScreenWidth < 2 || ScreenGrab.ScreenHeight < 2)
            {
                TestKit.Skip("a real two-by-two grab", "no screen to grab from");
                return;
            }

            try
            {
                Quiet();

                var said = new List<string>();
                ScreenGrab.GrabHook = delegate(Rectangle r, bool done)
                {
                    said.Add(Said(r, done));
                    if (!done) throw new InvalidOperationException("grab listener broke");
                };

                int w = 0, h = 0;
                string error = null;
                byte[] grey = null;
                string threw = Thrown(delegate
                {
                    grey = ScreenGrab.GreyStrip(0, 0, 2, 2, out w, out h, out error);
                });
                string fault = ScreenGrab.GrabHookFault ?? "";

                TestKit.Eq(threw, "", "a listener that throws does not throw through GreyStrip");
                TestKit.Eq(Joined(said), "0,0,2,2 before | 0,0,2,2 after",
                    "the grab is said once each way: before the copy, then after it");
                TestKit.Check(
                    Has(fault, "InvalidOperationException") && Has(fault, "grab listener broke"),
                    "the throw is kept as text, its kind and its words", "fault: " + fault);

                // An empty grab has to be the machine's doing, in the
                // machine's words - never the listener's exception relabelled.
                bool blamed = grey == null && Has(error ?? "", "grab listener broke");
                TestKit.Check(!blamed, "and the listener's trouble is not the grab's error",
                    blamed ? "error: " + error : "");
                TestKit.Ok(grey == null || (grey.Length == 4 && w == 2 && h == 2),
                    "a grab that did work is whole: four pixels");
            }
            finally { Quiet(); }
        }

        // ---- the shape of the source --------------------------------------
        //
        // Running Send as far as SendInput would move somebody's mouse, so the
        // one thing the tests above cannot show - that the pair is around the
        // real call and not merely somewhere in the method - is read off the
        // source instead. The three helpers, which the gate above reads with
        // too, are WiringTests' own, copied: they are private there, and that
        // file is not this one's to edit.

        private static string TestsDir([CallerFilePath] string here = "")
        {
            return Path.GetDirectoryName(here);
        }

        private static string Src(string name)
        {
            string path = Path.Combine(Path.Combine(TestsDir(), ".." + Path.DirectorySeparatorChar + "src"), name);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        // The text of one method body, from its signature to the brace that
        // closes it.
        private static string Body(string src, string signature)
        {
            int at = src.IndexOf(signature);
            if (at < 0) return null;
            int open = src.IndexOf('{', at);
            if (open < 0) return null;
            int depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}')
                {
                    depth--;
                    if (depth == 0) return src.Substring(open, i - open + 1);
                }
            }
            return null;
        }

        // Comments and string literals blanked out, so a word in prose is not
        // mistaken for code.
        private static string CodeOnly(string src)
        {
            StringBuilder sb = new StringBuilder(src.Length);
            bool inStr = false, inChar = false, inLineComment = false;
            for (int i = 0; i < src.Length; i++)
            {
                char c = src[i];
                if (inLineComment)
                {
                    if (c == '\n') { inLineComment = false; sb.Append(c); }
                    else sb.Append(' ');
                    continue;
                }
                if (inStr || inChar)
                {
                    sb.Append(' ');
                    if (c == '\\') { if (i + 1 < src.Length) { sb.Append(' '); i++; } continue; }
                    if (inStr && c == '"') inStr = false;
                    if (inChar && c == '\'') inChar = false;
                    continue;
                }
                if (c == '/' && i + 1 < src.Length && src[i + 1] == '/')
                { inLineComment = true; sb.Append("  "); i++; continue; }
                if (c == '"') { inStr = true; sb.Append(' '); continue; }
                if (c == '\'') { inChar = true; sb.Append(' '); continue; }
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static int Count(string text, string what)
        {
            int n = 0, from = 0;
            while (true)
            {
                int at = text.IndexOf(what, from, StringComparison.Ordinal);
                if (at < 0) break;
                n++;
                from = at + what.Length;
            }
            return n;
        }

        // Whether the call at "after" is the first thing a finally block does:
        // nothing between the keyword and the call but the opening brace.
        private static bool FirstInFinally(string code, int fin, int after)
        {
            if (fin < 0 || after <= fin) return false;
            int from = fin + "finally".Length;
            return code.Substring(from, after - from).Trim() == "{";
        }

        // Narrow on purpose: the listener hides an overlay for the copy, not
        // for the grey conversion after it, and one copy in the whole file
        // means one pair covers every grab the program makes.
        private static void TheGrabPairSitsOnTheCopy()
        {
            string src = Src("ScreenGrab.cs");
            if (src == null)
            {
                TestKit.Skip("ScreenGrab.cs beside the suite", "source tree not next to the tests");
                return;
            }

            string code = CodeOnly(src);
            TestKit.Eq(Count(code, "CopyFromScreen("), 1,
                "one place in the file copies off the screen");

            string body = Body(code, "public static byte[] GreyStrip(") ?? "";
            TestKit.Ok(body.Length > 0, "GreyStrip is there to read");

            int before = body.IndexOf("TellGrab(x, y, w, h, false)", StringComparison.Ordinal);
            int copy = body.IndexOf("CopyFromScreen(", StringComparison.Ordinal);
            int after = body.IndexOf("TellGrab(x, y, w, h, true)", StringComparison.Ordinal);
            int fin = after < 0 ? -1 : body.LastIndexOf("finally", after, StringComparison.Ordinal);

            TestKit.Ok(before >= 0, "GreyStrip says a copy is about to start");
            TestKit.Ok(before >= 0 && copy > before, "and says so before the copy");
            TestKit.Ok(copy >= 0 && after > copy, "it says the copy is over after the copy");
            TestKit.Ok(copy >= 0 && fin > copy && FirstInFinally(body, fin, after),
                "from a finally, so a copy that throws is still followed by its 'done'");
            TestKit.Eq(Count(body, "TellGrab("), 2, "one before and one after, and no third");
        }

        // Wide on purpose: the pair is around everything Send does, which is
        // what lets ARefusedSendIsStillAPair run it without a SendInput.
        private static void TheSendPairWrapsTheMethod()
        {
            string src = Src("InviteBack.cs");
            if (src == null)
            {
                TestKit.Skip("InviteBack.cs beside the suite", "source tree not next to the tests");
                return;
            }

            string body = Body(CodeOnly(src), "private static bool Send(") ?? "";
            TestKit.Ok(body.Length > 0, "Send is there to read");
            TestKit.Eq(Count(body, "SendInput("), 1, "Send reaches SendInput in one place");

            int before = body.IndexOf("TellSend(x, y, click, false)", StringComparison.Ordinal);
            int send = body.IndexOf("SendInput(", StringComparison.Ordinal);
            int after = body.IndexOf("TellSend(x, y, click, true)", StringComparison.Ordinal);
            int fin = after < 0 ? -1 : body.LastIndexOf("finally", after, StringComparison.Ordinal);

            TestKit.Ok(before >= 0, "Send says the mouse is about to be sent");
            TestKit.Ok(before >= 0 && send > before, "and says so before SendInput");
            TestKit.Ok(send >= 0 && fin > send, "a finally follows SendInput");
            TestKit.Ok(fin >= 0 && after > fin && FirstInFinally(body, fin, after),
                "and that finally is what says 'done', so every way out of Send says it");
            TestKit.Eq(Count(body, "TellSend("), 2, "one before and one after, and no third");
        }

        // The refill's own record goes down BEFORE the refill borrows the clipboard, for the reason
        // StopMacro's comment gives about its status line: StashClipboard goes to the Windows
        // clipboard, and another process owning it blocks the UI thread for seconds. Measured
        // 2026-12-25 under load: Sender.Resume() came back in under a millisecond and
        // ContainsText/GetText then sat for 4013 ms, so the journal line that says the refill
        // happened - which is all the owner and e2e P5 have to go on - landed four seconds late and
        // P5 read it as "the refill never ran". Read off the SOURCE, not off a clock: a timing test
        // for this would be the very flake it is meant to pin.
        private static void TheRefillSaysSoBeforeItTouchesTheClipboard()
        {
            string src = Src("MainForm.Typing.cs");
            if (src == null)
            {
                TestKit.Skip("MainForm.Typing.cs beside the suite", "source tree not next to the tests");
                return;
            }

            string body = Body(CodeOnly(src), "private void ResumeMacro(") ?? "";
            TestKit.Ok(body.Length > 0, "ResumeMacro is there to read");

            // CodeOnly blanks every string literal, so the lines are counted and placed by their
            // CALLS, never by their text: three journal lines in the method - the owner's stop won,
            // the sender refused, and the resume itself - and the resume's is the last of them.
            TestKit.Eq(Count(body, "J(Journal.Cycle,"), 3,
                "the method still writes its three lines: two refusals and the resume");
            TestKit.Eq(Count(body, "StashClipboard()"), 1, "it borrows in one place, and no second");

            int said = body.LastIndexOf("J(Journal.Cycle,", StringComparison.Ordinal);
            int status = body.LastIndexOf("UpdateStatus(", StringComparison.Ordinal);
            int stash = body.IndexOf("StashClipboard()", StringComparison.Ordinal);

            TestKit.Ok(said >= 0, "the refill writes its own journal line");
            TestKit.Ok(stash >= 0, "and it does borrow the clipboard, as a Start does");
            TestKit.Ok(said >= 0 && stash >= 0 && said < stash,
                "and the line is written BEFORE the borrow, so a busy clipboard cannot delay the record");
            TestKit.Ok(status >= 0 && stash >= 0 && status < stash,
                "and so is the status he reads, for the same reason");
        }
    }
}
