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
    // (-1, -1), which Send refuses long before SendInput, and the only real
    // grab is two pixels by two: it reads the screen and touches nothing.
    internal static class SeamTests
    {
        public static void RunAll()
        {
            TestKit.Suite("Seam: the hooks");
            NobodyListeningIsNothing();
            TheListenerHearsWhatWasSaid();
            AListenerThatThrowsIsKeptAsText();

            TestKit.Suite("Seam: the mouse, without the mouse");
            ARefusedSendIsStillAPair();
            AThrowingListenerChangesNoSend();

            TestKit.Suite("Seam: the grab");
            AGrabThatNeverHappensIsNotAnnounced();
            ARealGrabIsAPair();

            TestKit.Suite("Seam: the shape of the source");
            TheGrabPairSitsOnTheCopy();
            TheSendPairWrapsTheMethod();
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

        // The pair wraps the whole of Send, refusals included, and that is
        // what lets it be RUN here: (-1, -1) is turned away before SendInput,
        // so the cursor never moves and both halves are still heard.
        private static void ARefusedSendIsStillAPair()
        {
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

                int past = ScreenGrab.ScreenWidth + 10;
                grey = ScreenGrab.GreyStrip(past, 0, 5, 5, out w, out h, out error);
                TestKit.Ok(grey == null, "a region past the edge of the screen is refused");
                TestKit.Eq(Joined(said), "", "without a word to the listener either");
            }
            finally { Quiet(); }
        }

        // The real thing, as small as it gets: four pixels off the corner of
        // the screen. Reading them moves nothing and types nothing. Whether
        // the copy itself works is the machine's business - a locked desktop
        // refuses it - so what is pinned is that the pair is said either way,
        // and that listening, well or badly, does not change the outcome.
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

                int w, h;
                string error;
                byte[] plain = ScreenGrab.GreyStrip(0, 0, 2, 2, out w, out h, out error);

                var said = new List<string>();
                ScreenGrab.GrabHook = delegate(Rectangle r, bool done) { said.Add(Said(r, done)); };
                byte[] heard = ScreenGrab.GreyStrip(0, 0, 2, 2, out w, out h, out error);
                TestKit.Eq(Joined(said), "0,0,2,2 before | 0,0,2,2 after",
                    "a real grab is said twice: before the copy, then after it");
                TestKit.Eq(heard == null, plain == null,
                    "and being listened to does not change whether it works");

                int told = 0;
                ScreenGrab.GrabHook = delegate(Rectangle r, bool done)
                {
                    told++;
                    throw new InvalidOperationException("grab listener broke");
                };
                byte[] broken = null;
                string threw = Thrown(delegate
                {
                    broken = ScreenGrab.GreyStrip(0, 0, 2, 2, out w, out h, out error);
                });
                string fault = ScreenGrab.GrabHookFault ?? "";
                TestKit.Eq(threw, "", "a listener that throws does not throw through GreyStrip");
                TestKit.Eq(broken == null, plain == null, "and does not cost the grab");
                TestKit.Eq(told, 2, "both halves were still said");
                TestKit.Check(Has(fault, "InvalidOperationException"),
                    "and the throw is kept as text", "fault: " + fault);
            }
            finally { Quiet(); }
        }

        // ---- the shape of the source --------------------------------------
        //
        // Running Send as far as SendInput would move somebody's mouse, so the
        // one thing the tests above cannot show - that the pair is around the
        // real call and not merely somewhere in the method - is read off the
        // source instead. The three helpers are WiringTests' own, copied: they
        // are private there, and that file is not this one's to edit.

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
    }
}
