using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

class StrRefs
{
    static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var asm = AssemblyDefinition.ReadAssembly(args[0]);
        string needle = args[1];
        foreach (var t in AllTypes(asm.MainModule.Types))
            foreach (var m in t.Methods)
            {
                if (!m.HasBody) continue;
                foreach (var i in m.Body.Instructions)
                {
                    if (i.OpCode.Code != Code.Ldstr) continue;
                    string s = i.Operand as string;
                    if (s != null && s.Contains(needle))
                    {
                        Console.WriteLine("=== " + t.FullName + " :: " + m.Name + " : \"" + s + "\"");
                        int idx = 0; for (int z = 0; z < m.Body.Instructions.Count; z++) { if (m.Body.Instructions[z] == i) { idx = z; break; } }
                        int from = Math.Max(0, idx - 12), to = Math.Min(m.Body.Instructions.Count - 1, idx + 12);
                        for (int k = from; k <= to; k++)
                            Console.WriteLine((k == idx ? " >> " : "    ") + m.Body.Instructions[k]);
                        break;
                    }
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

