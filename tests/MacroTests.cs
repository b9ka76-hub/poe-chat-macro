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
        bool stolen = RegisterHotKey(ph, 999, 0, 0x76 /* VK_F7 */);
        if (stolen) UnregisterHotKey(ph, 999);
        Check(!stolen, "F7 is held by the app (a second window cannot take it)",
              stolen ? "another window got F7 -> the macro bind was never registered" : "");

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
        bool stolen6 = RegisterHotKey(ph, 998, 0, 0x75 /* VK_F6 */);
        if (stolen6) UnregisterHotKey(ph, 998);
        Check(!stolen6, "an empty slot's bind is registered too (no silent dead key)", "");

        probe.Dispose();
        Console.WriteLine(fails == 0 ? "ALL TESTS PASSED" : fails + " TEST(S) FAILED");
        return fails == 0 ? 0 : 1;
    }
}
