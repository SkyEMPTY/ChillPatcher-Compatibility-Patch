using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class PatchPomodoroCompat2
{
    static void Main(string[] args)
    {
        try
        {
            var resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory("F:\\SteamLibrary\\steamapps\\common\\Chill with You Lo-Fi Story\\Chill With You_Data\\Managed");
            resolver.AddSearchDirectory("F:\\SteamLibrary\\steamapps\\common\\Chill with You Lo-Fi Story\\BepInEx\\core");
            resolver.AddSearchDirectory("F:\\SteamLibrary\\steamapps\\common\\Chill with You Lo-Fi Story\\BepInEx\\plugins\\ChillPatcher\\SDK");
            resolver.AddSearchDirectory(System.IO.Path.GetDirectoryName(args[0]));
            var asm = AssemblyDefinition.ReadAssembly(args[0], new ReaderParameters { AssemblyResolver = resolver });
            var mod = asm.MainModule;
            var t = mod.GetType("ChillPatcher.Integration.GameApiService");
            if (t == null) { Console.WriteLine("GameApiService not found"); return; }

            var fixRef = new AssemblyNameReference("ChillPatcher.NeteaseFix", new Version(0, 0, 0, 0));
            if (!mod.AssemblyReferences.Any(r => r.Name == fixRef.Name)) mod.AssemblyReferences.Add(fixRef);
            var pluginType = new TypeReference("ChillPatcher.NeteaseFix", "NeteaseFixPlugin", mod, fixRef, false);

            var r3 = resolver.Resolve(new AssemblyNameReference("R3", new Version(0, 0, 0, 0)));
            var obsDef = r3.MainModule.GetType("R3.Observable`1");
            var unitDef = r3.MainModule.GetType("R3.Unit");
            var obsUnit = new GenericInstanceType(mod.ImportReference(obsDef));
            obsUnit.GenericArguments.Add(mod.ImportReference(unitDef));
            var obsFloat = new GenericInstanceType(mod.ImportReference(obsDef));
            obsFloat.GenericArguments.Add(mod.TypeSystem.Single);

            var emptyUnit = new MethodReference("EmptyUnitObservable", mod.TypeSystem.Object, pluginType) { HasThis = false };
            var emptyFloat = new MethodReference("EmptyFloatObservable", mod.TypeSystem.Object, pluginType) { HasThis = false };

            var ensure = t.Methods.First(m => m.Name == "ensureEventBridge" && m.Parameters.Count == 0);
            var ins = ensure.Body.Instructions;
            for (int i = 0; i < ins.Count; i++)
            {
                var ci = ins[i];
                var mr = ci.Operand as MethodReference;
                if (ci.OpCode != OpCodes.Callvirt || mr == null) continue;
                bool isUnit = mr.Name == "get_OnUpdateWorkHour";
                bool isFloat = mr.Name == "get_OnPreAddExpAndPointFromCompletePomodoro";
                if (!isUnit && !isFloat) continue;

                var call = Instruction.Create(OpCodes.Call, isUnit ? emptyUnit : emptyFloat);
                var cast = Instruction.Create(OpCodes.Castclass, isUnit ? obsUnit : obsFloat);
                ins.Insert(i, Instruction.Create(OpCodes.Pop));
                var orig = ins[i + 1];
                orig.OpCode = OpCodes.Call;
                orig.Operand = isUnit ? emptyUnit : emptyFloat;
                ins.Insert(i + 2, cast);
                Console.WriteLine("replaced " + mr.Name + " with empty observable");
                i += 2;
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
                    Console.WriteLine("state LastPomodoroTotalWorkHours -> 0");
                    break;
                }
            }

            ReplaceWithPlugin(t, "skipPomodoroPhase", "SkipPomodoroCompat", mod, pluginType);
            ReplaceWithPlugin(t, "resetPomodoro", "ResetPomodoroCompat", mod, pluginType);

            foreach (var name in new[] { "setWorkMinutes", "setBreakMinutes", "setLoopCount" })
            {
                var m = t.Methods.FirstOrDefault(x => x.Name == name);
                if (m == null) continue;
                var body = new MethodBody(m); body.MaxStackSize = 1;
                var il = body.GetILProcessor();
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Ret);
                m.Body = body;
                Console.WriteLine("safe-false " + name);
            }

            foreach (var tr in mod.GetTypeReferences())
            {
                if (tr.Namespace == "ChillPatcher.NeteaseFix" && tr.Name == "NeteaseFixPlugin")
                    tr.Scope = fixRef;
            }

            asm.Write(args[1]);
            Console.WriteLine("written " + args[1]);
        }
        catch (Exception e) { Console.WriteLine("ERROR " + e.GetType().Name + " " + e.Message); Console.WriteLine(e.StackTrace); }
    }

    static void ReplaceWithPlugin(TypeDefinition t, string methodName, string pluginMethod, ModuleDefinition mod, TypeReference pluginType)
    {
        var m = t.Methods.FirstOrDefault(x => x.Name == methodName);
        if (m == null) { Console.WriteLine("not found " + methodName); return; }
        var fm = new MethodReference(pluginMethod, mod.TypeSystem.Boolean, pluginType) { HasThis = false };
        fm.Parameters.Add(new ParameterDefinition("self", ParameterAttributes.None, mod.TypeSystem.Object));
        var body = new MethodBody(m); body.MaxStackSize = 1;
        var il = body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, fm);
        il.Emit(OpCodes.Ret);
        m.Body = body;
        Console.WriteLine("patched " + methodName + " -> " + pluginMethod);
    }
}
