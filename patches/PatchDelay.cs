using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class PatchDelay
{
    static void Main(string[] args)
    {
        var asm = AssemblyDefinition.ReadAssembly(args[0]);
        var t = asm.MainModule.GetType("ChillPatcher.Patches.UIFramework.PlaybackState_Patches/<DelayedPlaybackRestore>d__2");
        var m = t.Methods.First(x => x.Name == "MoveNext");
        var ins = m.Body.Instructions;
        int n = 0;
        for (int i = 0; i < ins.Count; i++)
        {
            var mr = ins[i].Operand as MethodReference;
            if (ins[i].OpCode == OpCodes.Call && mr != null && mr.Name == "DelayFrame")
            {
                for (int k = i - 1; k >= 0; k--)
                {
                    if (ins[k].OpCode == OpCodes.Ldc_I4_5)
                    {
                        ins[k].OpCode = OpCodes.Ldc_I4;
                        ins[k].Operand = 6000;
                        Console.WriteLine("DelayFrame(5) -> DelayFrame(6000)");
                        n++;
                        break;
                    }
                    if (ins[k].OpCode == OpCodes.Call) break;
                }
                break;
            }
        }
        asm.Write(args[1]);
        Console.WriteLine("written patched=" + n);
    }
}
