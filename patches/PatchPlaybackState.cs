using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class PatchPlaybackState
{
    static void Main(string[] args)
    {
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory("F:\\SteamLibrary\\steamapps\\common\\Chill with You Lo-Fi Story\\Chill With You_Data\\Managed");
        resolver.AddSearchDirectory("F:\\SteamLibrary\\steamapps\\common\\Chill with You Lo-Fi Story\\BepInEx\\core");
        resolver.AddSearchDirectory("F:\\SteamLibrary\\steamapps\\common\\Chill with You Lo-Fi Story\\BepInEx\\plugins\\ChillPatcher\\SDK");
        var asm = AssemblyDefinition.ReadAssembly(args[0], new ReaderParameters { AssemblyResolver = resolver });
        var t = asm.MainModule.GetType("ChillPatcher.UIFramework.Music.PlaybackStateManager");
        var m = t.Methods.First(x => x.Name == "ApplySavedAudioTag");
        int n = 0;
        foreach (var i in m.Body.Instructions)
        {
            var mr = i.Operand as MethodReference;
            if (i.OpCode == OpCodes.Call && mr != null && mr.Name == "ResetState")
            {
                i.OpCode = OpCodes.Pop;
                i.Operand = null;
                n++;
                Console.WriteLine("NOP ResetState in ApplySavedAudioTag");
            }
        }
        asm.Write(args[1]);
        Console.WriteLine("written, patched=" + n);
    }
}

