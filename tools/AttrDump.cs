using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Mono.Cecil;

class AttrDump
{
    static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var asm = AssemblyDefinition.ReadAssembly(args[0]);
        string filter = args[1];
        foreach (var t in AllTypes(asm.MainModule.Types))
        {
            if (!t.FullName.Contains(filter)) continue;
            Console.WriteLine("TYPE " + t.FullName);
            Print(t.CustomAttributes, "  ");
            foreach (var m in t.Methods)
            {
                if (m.CustomAttributes.Count == 0) continue;
                Console.WriteLine(" METHOD " + m.Name + "(" + string.Join(",", m.Parameters.Select(p => p.ParameterType.FullName).ToArray()) + ")");
                Print(m.CustomAttributes, "   ");
            }
        }
    }

    static void Print(IEnumerable<CustomAttribute> attrs, string ind)
    {
        foreach (var a in attrs)
        {
            string head;
            try { head = a.AttributeType.FullName; } catch (Exception e) { head = "<err " + e.GetType().Name + ">"; }
            Console.WriteLine(ind + "ATTR " + head);
            foreach (var ca in a.ConstructorArguments)
            {
                object v = ca.Value;
                string desc;
                try
                {
                    if (v == null) desc = "null";
                    else if (v is string) desc = "\"" + v + "\"";
                    else if (v is TypeReference) desc = "typeof(" + ((TypeReference)v).FullName + ")";
                    else if (v is CustomAttributeArgument[]) desc = "[" + string.Join(",", ((CustomAttributeArgument[])v).Select(x => x.Value == null ? "null" : x.Value.ToString()).ToArray()) + "]";
                    else desc = v.GetType().Name + ":" + v.ToString();
                }
                catch (Exception e) { desc = "<err " + e.GetType().Name + ">"; }
                Console.WriteLine(ind + "  arg " + ca.Type.FullName + " = " + desc);
            }
        }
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
