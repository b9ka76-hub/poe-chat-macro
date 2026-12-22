// ilshape - the IL of two builds, compared instruction by instruction.
//
//   csc -nologo -target:exe -platform:x64 -out:<a folder outside the tree>\ilshape.exe tools\split\ilshape.cs
//   ilshape.exe members <asm>            -> MainForm's declared members, by kind
//   ilshape.exe dump <asm> <out.txt>     -> every type's members, each method's IL with every
//                                           metadata token resolved to the member or string it
//                                           names, max stack, locals and EH clauses; compiler
//                                           counters masked. Dump both builds and diff the files.
//
// Stronger than ilcompare.ps1, which compares IL sizes: this one sees an order. Metadata and IL
// reading only - the assemblies are loaded with Assembly.LoadFile and never called into. Build
// both assemblies from the same folder: a [CallerFilePath] default bakes the path into the IL.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Text.RegularExpressions;

internal static class IlShape
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic |
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    private static readonly Dictionary<short, OpCode> Ops = new Dictionary<short, OpCode>();

    private static int Main(string[] args)
    {
        foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            OpCode o = (OpCode)f.GetValue(null);
            Ops[o.Value] = o;
        }
        Assembly asm = Assembly.LoadFile(Path.GetFullPath(args[1]));
        if (args[0] == "members") return Members(asm);
        if (args[0] == "dump") return Dump(asm, args[2]);
        return 2;
    }

    private static bool Generated(MemberInfo m)
    {
        return m.Name.IndexOf('<') >= 0 || m.Name.StartsWith("CS$", StringComparison.Ordinal)
            || m.GetCustomAttributes(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false).Length > 0;
    }

    private static int Members(Assembly asm)
    {
        Type t = asm.GetType("PoeChatMacro.MainForm", true);
        List<string> rows = new List<string>();
        foreach (MemberInfo m in t.GetMembers(All))
        {
            string kind;
            if (m is ConstructorInfo) kind = ((ConstructorInfo)m).IsStatic ? "cctor" : "ctor";
            else if (m is MethodInfo)
            {
                MethodInfo mi = (MethodInfo)m;
                if (mi.IsSpecialName) kind = "accessor";
                else if ((mi.Attributes & MethodAttributes.PinvokeImpl) != 0) kind = "extern-method";
                else kind = "method";
            }
            else if (m is FieldInfo) kind = ((FieldInfo)m).IsLiteral ? "const" : "field";
            else if (m is PropertyInfo) kind = "property";
            else if (m is EventInfo) kind = "event";
            else if (m is Type)
            {
                Type n = (Type)m;
                kind = n.IsEnum ? "nested-enum" : n.IsValueType ? "nested-struct" : n.IsInterface ? "nested-interface" : "nested-class";
            }
            else kind = m.MemberType.ToString();
            if (Generated(m)) kind = "generated:" + kind;
            rows.Add(kind + "\t" + m.Name);
        }
        rows.Sort(StringComparer.Ordinal);
        foreach (string r in rows) Console.WriteLine(r);
        return 0;
    }

    private static string Mask(string s)
    {
        s = Regex.Replace(s, @"\{[0-9A-Fa-f-]{36}\}", "{GUID}");
        s = Regex.Replace(s, @"b__[0-9a-f]+", "b__#");
        s = Regex.Replace(s, @"DisplayClass[0-9a-f]+", "DisplayClass#");
        s = Regex.Replace(s, @"CachedAnonymousMethodDelegate[0-9a-f]+", "CachedAnonymousMethodDelegate#");
        s = Regex.Replace(s, @"\$\$method0x[0-9a-f]+-\d+", "$$$$method#");
        s = Regex.Replace(s, @"__locals[0-9a-f]+", "__locals#");
        return s;
    }

    private static string Name(MemberInfo m)
    {
        if (m == null) return "?";
        string owner = m.DeclaringType == null ? "" : m.DeclaringType.FullName + "::";
        return owner + m.ToString();
    }

    private static string Il(MethodBase m)
    {
        MethodBody body = m.GetMethodBody();
        if (body == null) return "il=none";
        byte[] il = body.GetILAsByteArray();
        Module mod = m.Module;
        Type[] targs = m.DeclaringType != null && m.DeclaringType.IsGenericType ? m.DeclaringType.GetGenericArguments() : null;
        Type[] margs = m.IsGenericMethod ? m.GetGenericArguments() : null;
        StringBuilder sb = new StringBuilder();
        int i = 0;
        while (i < il.Length)
        {
            short v = il[i];
            if (v == 0xFE) { v = (short)(0xFE00 | il[i + 1]); i += 2; } else i += 1;
            OpCode op = Ops[v];
            sb.Append(op.Name);
            switch (op.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    sb.Append(' ').Append(il[i]); i += 1; break;
                case OperandType.InlineVar:
                    sb.Append(' ').Append(BitConverter.ToInt16(il, i)); i += 2; break;
                case OperandType.InlineBrTarget:
                case OperandType.InlineI:
                    sb.Append(' ').Append(BitConverter.ToInt32(il, i)); i += 4; break;
                case OperandType.ShortInlineR:
                    sb.Append(' ').Append(BitConverter.ToSingle(il, i).ToString("R")); i += 4; break;
                case OperandType.InlineI8:
                    sb.Append(' ').Append(BitConverter.ToInt64(il, i)); i += 8; break;
                case OperandType.InlineR:
                    sb.Append(' ').Append(BitConverter.ToDouble(il, i).ToString("R")); i += 8; break;
                case OperandType.InlineSwitch:
                    {
                        int n = BitConverter.ToInt32(il, i); i += 4;
                        sb.Append(" [");
                        for (int k = 0; k < n; k++) { sb.Append(BitConverter.ToInt32(il, i)).Append(','); i += 4; }
                        sb.Append(']');
                        break;
                    }
                case OperandType.InlineString:
                    sb.Append(" \"").Append(mod.ResolveString(BitConverter.ToInt32(il, i)).Replace("\n", "\\n").Replace("\r", "\\r")).Append('"');
                    i += 4; break;
                case OperandType.InlineSig:
                    sb.Append(" sig:").Append(BitConverter.ToString(mod.ResolveSignature(BitConverter.ToInt32(il, i))));
                    i += 4; break;
                default: // InlineMethod, InlineField, InlineType, InlineTok
                    {
                        int tok = BitConverter.ToInt32(il, i); i += 4;
                        string nm;
                        try { nm = Name(mod.ResolveMember(tok, targs, margs)); }
                        catch (Exception e) { nm = "unresolved:" + e.GetType().Name; }
                        sb.Append(' ').Append(nm);
                        break;
                    }
            }
            sb.Append("; ");
        }
        sb.Append(" | maxstack=").Append(body.MaxStackSize).Append(" initlocals=").Append(body.InitLocals);
        sb.Append(" | locals=");
        foreach (LocalVariableInfo l in body.LocalVariables) sb.Append(l.LocalType.FullName).Append(l.IsPinned ? "*pinned" : "").Append(',');
        sb.Append(" | eh=");
        foreach (ExceptionHandlingClause c in body.ExceptionHandlingClauses)
        {
            sb.Append(c.Flags).Append('@').Append(c.TryOffset).Append('+').Append(c.TryLength)
              .Append('/').Append(c.HandlerOffset).Append('+').Append(c.HandlerLength);
            if (c.Flags == ExceptionHandlingClauseOptions.Clause) sb.Append(':').Append(c.CatchType.FullName);
            if (c.Flags == ExceptionHandlingClauseOptions.Filter) sb.Append(":f").Append(c.FilterOffset);
            sb.Append(',');
        }
        return sb.ToString();
    }

    private static int Dump(Assembly asm, string outPath)
    {
        List<string> rows = new List<string>();
        foreach (Type t in asm.GetTypes())
        {
            rows.Add(Mask("TYPE " + t.FullName + " : " + (t.BaseType == null ? "" : t.BaseType.FullName) + " attrs=" + t.Attributes));
            foreach (MemberInfo m in t.GetMembers(All))
            {
                string line = t.FullName + " | " + m.MemberType + " | " + m.ToString();
                if (m is MethodBase) line += " | attrs=" + ((MethodBase)m).Attributes + " | " + Il((MethodBase)m);
                if (m is FieldInfo)
                {
                    FieldInfo f = (FieldInfo)m;
                    line += " | attrs=" + f.Attributes;
                    if (f.IsLiteral) line += " | value=" + Convert.ToString(f.GetRawConstantValue(), System.Globalization.CultureInfo.InvariantCulture);
                }
                rows.Add(Mask(line));
            }
        }
        rows.Sort(StringComparer.Ordinal);
        File.WriteAllLines(outPath, rows.ToArray(), new UTF8Encoding(false));
        Console.WriteLine("rows: " + rows.Count);
        return 0;
    }
}
