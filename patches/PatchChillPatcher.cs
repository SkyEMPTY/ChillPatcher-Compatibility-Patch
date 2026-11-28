using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class PatchChillPatcher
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
            var t = mod.GetType("ChillPatcher.Patches.UIRearrangePatch");
            if (t == null) { Console.WriteLine("UIRearrangePatch not found"); return; }
            var m = t.Methods.FirstOrDefault(x => x.Name == "RearrangeUI");
            if (m == null || !m.HasBody) { Console.WriteLine("RearrangeUI not found"); return; }

            var fixRef = new AssemblyNameReference("ChillPatcher.NeteaseFix", new Version(0, 0, 0, 0));
            if (!mod.AssemblyReferences.Any(r => r.Name == fixRef.Name)) mod.AssemblyReferences.Add(fixRef);
            var pluginType = new TypeReference("ChillPatcher.NeteaseFix", "NeteaseFixPlugin", mod, fixRef, false);
            var fix = new MethodReference("FixOverlap", mod.TypeSystem.Void, pluginType) { HasThis = false };
            fix.Parameters.Add(new ParameterDefinition("topIcons", ParameterAttributes.None, mod.TypeSystem.Object));
            fix.Parameters.Add(new ParameterDefinition("rightIcons", ParameterAttributes.None, mod.TypeSystem.Object));

            var ins = m.Body.Instructions;
            Instruction anchor = null;
            foreach (var i in ins)
            {
                var mr = i.Operand as MethodReference;
                if (mr != null && mr.Name == "AdjustTopIconsLayout") { anchor = i; break; }
            }
            if (anchor == null) { Console.WriteLine("AdjustTopIconsLayout call not found"); return; }

            var il = m.Body.GetILProcessor();
            var list = new[]
            {
                il.Create(OpCodes.Ldloc, m.Body.Variables[0]),
                il.Create(OpCodes.Ldloc, m.Body.Variables[3]),
                il.Create(OpCodes.Call, fix)
            };
            var cur = anchor;
            foreach (var inst in list) { il.InsertAfter(cur, inst); cur = inst; }
            asm.Write(args[1]);
            Console.WriteLine("patched RearrangeUI -> FixOverlap");
        }
        catch (Exception e) { Console.WriteLine("ERROR " + e.GetType().Name + " " + e.Message); Console.WriteLine(e.StackTrace); }
    }
}
