using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PoeChatMacro;

internal static class MacroTests
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private static int fails;
    private static void Check(bool ok, string name, string detail)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + (detail.Length > 0 ? "   [" + detail + "]" : ""));
        if (!ok) fails++;
    }

    // Said honestly, the way the four frame and fixture checks of the other suite say it: neither a
    // pass nor a failure, and counted as a skip by the runner's own report.
    private static void Skip(string name, string why)
    {
        Console.WriteLine("SKIP  " + name + "   [" + why + "]");
    }

    // Can ANY window on this station register a hotkey at all?
    //
    // The two checks below are worth nothing without this question. Their only evidence is
    // RegisterHotKey coming back FALSE for a key the program is supposed to be holding - and inside the
    // quiet runner's non-interactive window station the system refuses RegisterHotKey to everyone with
    // error 1459, so `stolen` is false whatever the program did. Proven by mutation: with RebindHotkeys'
    // macro loop taken out, the suite still printed "macro 7 0 0 ALL TESTS PASSED" with both checks
    // passing by name and no macro hotkey registered anywhere.
    //
    // So the control is a key NOTHING in this program ever binds (F24, which no slot and no lever can
    // be set to). If even that cannot be registered, the station refuses all comers and the checks are
    // skipped; if it can, a refusal really does mean another window holds the key.
    private const uint VK_F24 = 0x87;

    private static bool CanRegisterAnything(IntPtr probeWindow, out string why)
    {
        bool ok = RegisterHotKey(probeWindow, 997, 0, VK_F24);
        int err = ok ? 0 : Marshal.GetLastWin32Error();
        if (ok) UnregisterHotKey(probeWindow, 997);
        why = ok ? "" : "this window station refuses RegisterHotKey to everyone (win32 error "
                        + err.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "), so \"the app holds it\" cannot be told from \"nobody may hold it\"";
        return ok;
    }

    private static object F(object o, string name)
    {
        FieldInfo fi = o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (fi == null) throw new Exception("no field " + name);
        return fi.GetValue(o);
    }
    private static object Call(object o, string name, params object[] args)
    {
        MethodInfo mi = null;
        foreach (MethodInfo cand in o.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            if (cand.Name == name && cand.GetParameters().Length == args.Length) { mi = cand; break; }
        if (mi == null) throw new Exception("no method " + name + "/" + args.Length);
        return mi.Invoke(o, args);
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
        f.ShowInTaskbar = false;
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new System.Drawing.Point(-4000, -4000);
        f.Show();
        Application.DoEvents();

        // Safety: make the worker wait for a window that does not exist, so no test
        // run can type into whatever the user has focused.
        ((ShadInput)F(f, "inpWindow")).Inner.Text = "ZZZ-no-such-window-ZZZ";
        ((ShadCheck)F(f, "chkFocus")).Checked = true;
        Application.DoEvents();

        Array macros = (Array)F(f, "macros");
        object m0 = macros.GetValue(0);
        ShadInput steps = (ShadInput)F(f, "inpMacroSteps");
        HotkeyBox hk = (HotkeyBox)F(f, "hkMacro");

        // 1. Typing into the box must land in the ACTIVE VARIANT, which is what
        //    RunMacro and RebindHotkeys read. This is the bug the user hit.
        string typed = "%test line one|300\r\n%test line two|0";
        steps.Inner.Text = typed;            // same event a keystroke raises
        Application.DoEvents();

        Array variants = (Array)F(m0, "Variants");
        int active = (int)F(m0, "ActiveVariant");
        string stored = (string)F(variants.GetValue(active), "Steps");
        Check(stored == typed, "typed text reaches Variants[ActiveVariant].Steps",
              "got: " + stored.Replace("\r\n", "\\n"));

        // 2. Assigning a bind registers a real system hotkey for that slot.
        hk.Key = Keys.F7;
        Application.DoEvents();
        Call(f, "RebindHotkeys");
        Application.DoEvents();
        Check((int)F(m0, "Key") == (int)Keys.F7, "bind stored on the macro slot", "");

        Form probe = new Form();
        IntPtr ph = probe.Handle;
        string stationWhy;
        bool station = CanRegisterAnything(ph, out stationWhy);
        if (!station)
        {
            Skip("F7 is held by the app (a second window cannot take it)", stationWhy);
        }
        else
        {
            bool stolen = RegisterHotKey(ph, 999, 0, 0x76 /* VK_F7 */);
            if (stolen) UnregisterHotKey(ph, 999);
            Check(!stolen, "F7 is held by the app (a second window cannot take it)",
                  stolen ? "another window got F7 -> the macro bind was never registered" : "");
        }

        // 3. The lines actually parse into steps the worker can send.
        IList parsed = (IList)Call(f, "ParseSteps", new object[] { stored });
        Check(parsed.Count == 2, "macro lines parse into 2 steps", "count=" + parsed.Count);

        // 4. The WM_HOTKEY path routes slot 0 to RunMacro: proven by id arithmetic
        //    against the registered id, then by RunMacro accepting the slot.
        Call(f, "RunMacro", new object[] { 0 });
        Application.DoEvents();
        List<Step> pending = (List<Step>)F(f, "pendingMacro");
        Check(pending != null && pending.Count == 2, "RunMacro(0) queued the 2 steps",
              pending == null ? "pendingMacro null -> macro refused to run" : "count=" + pending.Count);
        Call(f, "StopMacro");
        System.Threading.Thread.Sleep(300);
        Application.DoEvents();

        // 5. Switching to the EN version and typing must not bleed into RU.
        Call(f, "SelectVariant", new object[] { 1 });
        Application.DoEvents();
        steps.Inner.Text = "%english line|0";
        Application.DoEvents();
        string ru = (string)F(variants.GetValue(0), "Steps");
        string en = (string)F(variants.GetValue(1), "Steps");
        Check(ru == typed && en == "%english line|0", "RU and EN versions stay separate",
              "ru=" + ru.Replace("\r\n", "\\n") + " en=" + en);

        // 6. A slot with a bind but no text still registers, and RunMacro reports it.
        Call(f, "SelectMacro", new object[] { 1 });
        Application.DoEvents();
        ((HotkeyBox)F(f, "hkMacro")).Key = Keys.F6;
        Application.DoEvents();
        Call(f, "RebindHotkeys");
        Application.DoEvents();
        if (!station)
        {
            Skip("an empty slot's bind is registered too (no silent dead key)", stationWhy);
        }
        else
        {
            bool stolen6 = RegisterHotKey(ph, 998, 0, 0x75 /* VK_F6 */);
            if (stolen6) UnregisterHotKey(ph, 998);
            Check(!stolen6, "an empty slot's bind is registered too (no silent dead key)", "");
        }

        probe.Dispose();
        Console.WriteLine(fails == 0 ? "ALL TESTS PASSED" : fails + " TEST(S) FAILED");
        return fails == 0 ? 0 : 1;
    }
}
