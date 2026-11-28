using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class PatchQQModule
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
            var bridge = mod.GetType("ChillPatcher.Module.QQMusic.QQMusicBridge");
            if (bridge == null) { Console.WriteLine("QQMusicBridge not found"); return; }
            var method = bridge.Methods.FirstOrDefault(m => m.Name == "GetSongLyric" && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "System.String");
            if (method == null) { Console.WriteLine("GetSongLyric not found"); return; }

            var fixRef = new AssemblyNameReference("ChillPatcher.NeteaseFix", new Version(0, 0, 0, 0));
            if (!mod.AssemblyReferences.Any(r => r.Name == fixRef.Name)) mod.AssemblyReferences.Add(fixRef);
            var pluginType = new TypeReference("ChillPatcher.NeteaseFix", "NeteaseFixPlugin", mod, fixRef, false);
            var fix = new MethodReference("GetQQLyricFixed", mod.TypeSystem.Object, pluginType) { HasThis = false };
            fix.Parameters.Add(new ParameterDefinition("self", ParameterAttributes.None, mod.TypeSystem.Object));
            fix.Parameters.Add(new ParameterDefinition("songMid", ParameterAttributes.None, mod.TypeSystem.String));

            var body = new MethodBody(method);
            body.MaxStackSize = 2;
            var il = body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Call, fix);
            il.Emit(OpCodes.Castclass, mod.TypeSystem.String);
            il.Emit(OpCodes.Ret);
            method.Body = body;

            asm.Write(args[1]);
            Console.WriteLine("patched QQMusicBridge.GetSongLyric -> GetQQLyricFixed");
        }
        catch (Exception e)
        {
            Console.WriteLine("ERROR " + e.GetType().Name + " " + e.Message);
            Console.WriteLine(e.StackTrace);
        }
    }
}
