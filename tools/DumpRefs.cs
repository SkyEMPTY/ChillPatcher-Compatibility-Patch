using System;
using System.Linq;
using Mono.Cecil;

class DumpRefs
{
    static void Main(string[] args)
    {
        var asm = AssemblyDefinition.ReadAssembly(args[0]);
        Console.WriteLine("refs:");
        foreach (var r in asm.MainModule.AssemblyReferences) Console.WriteLine("  " + r.FullName);
        Console.WriteLine("typerefs:");
        foreach (var tr in asm.MainModule.GetTypeReferences().Where(x => x.Name == "NeteaseFixPlugin" || x.Namespace == "ChillPatcher.NeteaseFix"))
            Console.WriteLine("  " + tr.FullName + " scope=" + tr.Scope + " scopeType=" + tr.Scope.GetType().Name + " scopeName=" + tr.Scope.Name);
    }
}
