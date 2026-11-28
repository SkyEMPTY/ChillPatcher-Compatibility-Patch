using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class PatchGameApiBridge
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
            if (t == null) { Console.WriteLine("GameApiService not found"); return; }
            var m = t.Methods.FirstOrDefault(x => x.Name == "ensureEventBridge" && x.Parameters.Count == 0);
            if (m == null) { Console.WriteLine("ensureEventBridge not found"); return; }
            var body = new MethodBody(m);
            body.MaxStackSize = 1;
            var il = body.GetILProcessor();
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Ret);
            m.Body = body;
            asm.Write(args[1]);
            Console.WriteLine("patched GameApiService.ensureEventBridge -> return true");
        }
        catch (Exception e) { Console.WriteLine("ERROR " + e.GetType().Name + " " + e.Message); Console.WriteLine(e.StackTrace); }
    }
}
