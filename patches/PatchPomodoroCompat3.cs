using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class PatchPomodoroCompat3
{
    static void Main(string[] args)
    {
        try
        {
            var resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory("F:\\SteamLibrary\\steamapps\\common\\Chill with You Lo-Fi Story\\Chill With You_Data\\Managed");
            resolver.AddSearchDirectory("F:\\SteamLibrary\\steamapps\\common\\Chill with You Lo-Fi Story\\BepInEx\\core");
            resolver.AddSearchDirectory("F:\\SteamLibrary\\steamapps\\common\\Chill with You Lo-Fi Story\\BepInEx\\plugins\\ChillPatcher\\SDK");
            var asm = AssemblyDefinition.ReadAssembly(args[0], new ReaderParameters { AssemblyResolver = resolver });
            var mod = asm.MainModule;
            var t = mod.GetType("ChillPatcher.Integration.GameApiService");
            var game = resolver.Resolve(new AssemblyNameReference("Assembly-CSharp", new Version(0, 0, 0, 0)));
            var svcDef = game.MainModule.GetType("Bulbul.PomodoroService");
            var timerDef = game.MainModule.GetType("Bulbul.PomodoroTimerService");
            if (svcDef == null || timerDef == null) { Console.WriteLine("pomodoro types not found"); return; }
            var svcRef = mod.ImportReference(svcDef);
            var timerRef = mod.ImportReference(timerDef);
            var timerField = new FieldReference("_pomodoroTimerService", timerRef, svcRef);
            var resolveSvc = t.Methods.First(m => m.Name == "ResolvePomodoroService");

            var ensure = t.Methods.First(m => m.Name == "ensureEventBridge" && m.Parameters.Count == 0);
            var ins = ensure.Body.Instructions;
            for (int i = 0; i < ins.Count; i++)
            {
                var mr = ins[i].Operand as MethodReference;
                if (ins[i].OpCode != OpCodes.Callvirt || mr == null) continue;
                if (mr.Name != "get_OnUpdateWorkHour" && mr.Name != "get_OnPreAddExpAndPointFromCompletePomodoro") continue;
                int start = Math.Max(0, i - 1);
                int end = Math.Min(ins.Count - 1, i + 8);
                for (int k = start; k <= end; k++) { ins[k].OpCode = OpCodes.Nop; ins[k].Operand = null; }
                Console.WriteLine("NOP " + mr.Name + " " + start + ".." + end);
                i = end;
            }

            var state = t.Methods.First(m => m.Name == "getPomodoroStateObject");
            var sil = state.Body.Instructions;
            for (int i = 0; i < sil.Count; i++)
            {
                var sm = sil[i].Operand as MethodReference;
                if (sil[i].OpCode == OpCodes.Call && sm != null && sm.Name == "get_LastPomodoroTotalWorkHours")
                {
                    sil.Insert(i, Instruction.Create(OpCodes.Pop));
                    sil[i + 1].OpCode = OpCodes.Ldc_R4;
                    sil[i + 1].Operand = 0f;
                    Console.WriteLine("state last hours -> 0");
                    break;
                }
            }

            PatchTimer(t, "skipPomodoroPhase", "SkipTimer", resolveSvc, timerField, timerRef);
            PatchTimer(t, "resetPomodoro", "ResetTimer", resolveSvc, timerField, timerRef);

            foreach (var name in new[] { "setWorkMinutes", "setBreakMinutes", "setLoopCount" })
            {
                var m = t.Methods.FirstOrDefault(x => x.Name == name);
                if (m == null) continue;
                var body = new MethodBody(m); body.MaxStackSize = 1;
                var il = body.GetILProcessor();
                il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ret); m.Body = body;
                Console.WriteLine("safe-false " + name);
            }

            asm.Write(args[1]);
            Console.WriteLine("written " + args[1]);
        }
        catch (Exception e) { Console.WriteLine("ERROR " + e.GetType().Name + " " + e.Message); Console.WriteLine(e.StackTrace); }
    }

    static void PatchTimer(TypeDefinition t, string methodName, string timerMethod, MethodReference resolveSvc, FieldReference field, TypeReference timerRef)
    {
        var m = t.Methods.FirstOrDefault(x => x.Name == methodName);
        if (m == null) { Console.WriteLine("not found " + methodName); return; }
        var call = new MethodReference(timerMethod, m.Module.TypeSystem.Void, timerRef) { HasThis = true };
        var body = new MethodBody(m); body.MaxStackSize = 1;
        var il = body.GetILProcessor();
        il.Emit(OpCodes.Call, resolveSvc);
        il.Emit(OpCodes.Ldfld, field);
        il.Emit(OpCodes.Callvirt, call);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);
        m.Body = body;
        Console.WriteLine("patched " + methodName + " -> timer." + timerMethod);
    }
}
