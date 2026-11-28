using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class FindCallers
{
    static void Main(string[] args)
    {
        var asm = AssemblyDefinition.ReadAssembly(args[0]);
        var targets = args.Skip(1).ToArray();
        foreach (var t in asm.MainModule.Types.SelectMany(AllTypes))
        {
            foreach (var m in t.Methods)
            {
                if (!m.HasBody) continue;
                foreach (var i in m.Body.Instructions)
                {
                    var mr = i.Operand as MethodReference;
                    if (mr == null) continue;
                    if (targets.Any(x => mr.Name.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0))
                        Console.WriteLine(t.FullName + "::" + m.Name + " -> " + mr.DeclaringType.Name + "::" + mr.Name);
                }
            }
        }
    }
    static System.Collections.Generic.IEnumerable<TypeDefinition> AllTypes(TypeDefinition t)
    {
        yield return t;
        foreach (var n in t.NestedTypes) foreach (var x in AllTypes(n)) yield return x;
    }
}
