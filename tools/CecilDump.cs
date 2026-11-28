using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

class CecilDump
{
    static string Sig(MethodDefinition m)
    {
        var ps = string.Join(", ", m.Parameters.Select(p => p.ParameterType.FullName + " " + p.Name).ToArray());
        return m.ReturnType.FullName + " " + m.Name + "(" + ps + ")";
    }

    static void DumpType(TypeDefinition t, string indent)
    {
        Console.WriteLine(indent + "TYPE " + t.FullName + " (attrs=" + t.Attributes + ")");
        foreach (var f in t.Fields)
            Console.WriteLine(indent + "  FIELD " + f.FieldType.FullName + " " + f.Name + (f.IsStatic ? " [static]" : ""));
        foreach (var m in t.Methods)
            Console.WriteLine(indent + "  METHOD " + Sig(m) + (m.IsStatic ? " [static]" : "") + (m.IsVirtual ? " [virtual]" : ""));
        foreach (var n in t.NestedTypes)
            DumpType(n, indent + "  ");
    }

    static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        string mode = args[0];
        var asm = AssemblyDefinition.ReadAssembly(args[1]);
        var mod = asm.MainModule;

        if (mode == "find")
        {
            string pat = args[2];
            var rx = new System.Text.RegularExpressions.Regex(pat);
            foreach (var t in AllTypes(mod.Types))
                if (rx.IsMatch(t.FullName))
                    DumpType(t, "");
        }
        else if (mode == "il")
        {
            string typeName = args[2];
            var t = AllTypes(mod.Types).FirstOrDefault(x => x.FullName == typeName);
            if (t == null) { Console.WriteLine("type not found: " + typeName); return; }
            foreach (var m in t.Methods)
            {
                Console.WriteLine("=== " + Sig(m) + (m.IsStatic ? " [static]" : ""));
                if (m.HasBody)
                    foreach (var i in m.Body.Instructions)
                        Console.WriteLine("   " + i);
            }
            foreach (var n in t.NestedTypes)
                foreach (var m in n.Methods)
                {
                    Console.WriteLine("=== nested " + n.FullName + " :: " + Sig(m));
                    if (m.HasBody)
                        foreach (var i in m.Body.Instructions)
                            Console.WriteLine("   " + i);
                }
        }
        else if (mode == "harmony")
        {
            foreach (var t in AllTypes(mod.Types))
            {
                var tattrs = t.CustomAttributes.Where(IsHarmonyPatch).ToList();
                bool any = false;
                foreach (var m in t.Methods)
                {
                    var mattrs = m.CustomAttributes.Where(IsHarmonyPatch).ToList();
                    if (tattrs.Count == 0 && mattrs.Count == 0) continue;
                    any = true;
                    Console.WriteLine("CLASS " + t.FullName);
                    foreach (var a in tattrs) Console.WriteLine("   T-ATTR " + Describe(a));
                    foreach (var a in mattrs) Console.WriteLine("   M-ATTR " + Describe(a));
                    var rev = m.CustomAttributes.Any(a => a.AttributeType.Name == "HarmonyReversePatch");
                    var kindAttr = m.CustomAttributes.FirstOrDefault(a => a.AttributeType.Name == "HarmonyPrefix" || a.AttributeType.Name == "HarmonyPostfix" || a.AttributeType.Name == "HarmonyTranspiler" || a.AttributeType.Name == "HarmonyFinalizer");
                    Console.WriteLine("   PATCHER " + Sig(m) + " kind=" + (kindAttr == null ? "?" : kindAttr.AttributeType.Name) + (rev ? " REVERSE" : ""));
                }
                if (any && tattrs.Count > 0 && t.Methods.Count == 0)
                    foreach (var a in tattrs) Console.WriteLine("   T-ATTR " + Describe(a));
            }
        }
    }

    static bool IsHarmonyPatch(CustomAttribute a)
    {
        return a.AttributeType.FullName == "HarmonyLib.HarmonyPatch";
    }

    static string Describe(CustomAttribute a)
    {
        var sb = new StringBuilder();
        sb.Append(a.AttributeType.Name + "(");
        var parts = new List<string>();
        foreach (var ca in a.ConstructorArguments)
        {
            object v = ca.Value;
            if (v == null) { parts.Add("null"); continue; }
            TypeReference tr = v as TypeReference;
            if (tr != null) { parts.Add("typeof(" + tr.FullName + ")"); continue; }
            CustomAttributeArgument[] arr = v as CustomAttributeArgument[];
            if (arr != null) { parts.Add("[" + string.Join(",", arr.Select(x => x.Value is TypeReference ? "typeof(" + ((TypeReference)x.Value).FullName + ")" : x.Value == null ? "null" : x.Value.ToString()).ToArray()) + "]"); continue; }
            parts.Add(v.ToString());
        }
        sb.Append(string.Join(", ", parts.ToArray()) + ")");
        foreach (var na in a.Properties)
            sb.Append(" prop:" + na.Name + "=" + na.Argument.Value);
        return sb.ToString();
    }

    static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> types)
    {
        foreach (var t in types)
        {
            yield return t;
            foreach (var n in AllTypes(t.NestedTypes)) yield return n;
        }
    }
}
