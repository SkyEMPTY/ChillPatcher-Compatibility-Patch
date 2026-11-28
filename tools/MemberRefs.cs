using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

class MemberRefs
{
    static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var asm = AssemblyDefinition.ReadAssembly(args[0]);
        string member = args[1];
        foreach (var t in AllTypes(asm.MainModule.Types))
            foreach (var m in t.Methods)
            {
                if (!m.HasBody) continue;
                var ins = m.Body.Instructions;
                for (int i = 0; i < ins.Count; i++)
                {
                    var mr = ins[i].Operand as MethodReference;
                    if (mr == null || mr.Name != member) continue;
                    Console.WriteLine("=== " + t.FullName + " :: " + m.Name);
                    int from = Math.Max(0, i - 8), to = Math.Min(ins.Count - 1, i + 12);
                    for (int k = from; k <= to; k++) Console.WriteLine((k == i ? " >> " : "    ") + ins[k]);
                    break;
                }
            }
    }

    static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> types)
    {
        foreach (var t in types) { yield return t; foreach (var n in AllTypes(t.NestedTypes)) yield return n; }
    }
}
