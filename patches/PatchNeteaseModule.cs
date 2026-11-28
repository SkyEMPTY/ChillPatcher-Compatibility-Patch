using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class PatchNeteaseModule
{
    static AssemblyNameReference _fixRef;
    static ModuleDefinition _mod;

    static void Main(string[] args)
    {
        try
        {
            string inPath = args[0], outPath = args[1];
            var resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory("F:\\SteamLibrary\\steamapps\\common\\Chill with You Lo-Fi Story\\BepInEx\\plugins\\ChillPatcher\\SDK");
            resolver.AddSearchDirectory("F:\\SteamLibrary\\steamapps\\common\\Chill with You Lo-Fi Story\\BepInEx\\core");
            resolver.AddSearchDirectory("F:\\SteamLibrary\\steamapps\\common\\Chill with You Lo-Fi Story\\Chill With You_Data\\Managed");
            resolver.AddSearchDirectory(System.IO.Path.GetDirectoryName(inPath));
            var rp = new ReaderParameters { AssemblyResolver = resolver };
            var asm = AssemblyDefinition.ReadAssembly(inPath, rp);
            _mod = asm.MainModule;
            var bridge = _mod.GetType("ChillPatcher.Module.Netease.NeteaseBridge");
            if (bridge == null) { Console.WriteLine("NeteaseBridge not found"); return; }

            _fixRef = new AssemblyNameReference("ChillPatcher.NeteaseFix", new Version(0, 0, 0, 0));
            if (!_mod.AssemblyReferences.Any(r => r.Name == _fixRef.Name)) _mod.AssemblyReferences.Add(_fixRef);

            Patch(bridge, "GetLikeSongs", "GetLikeSongsFixed", "self", "getAll", _mod.TypeSystem.Boolean);
            Patch(bridge, "GetPlaylistDetail", "GetPlaylistDetailFixed", "self", "playlistId", _mod.TypeSystem.Int64);
            Patch(bridge, "GetSongLyric", "GetSongLyricFixed", "self", "songId", _mod.TypeSystem.Int64);
            var registry = _mod.GetType("ChillPatcher.Module.Netease.NeteaseSongRegistry");
            if (registry != null) { PatchPlaylistSongs(registry); PatchTagGrouping(registry); } else Console.WriteLine("NeteaseSongRegistry not found");

            asm.Write(outPath);
            Console.WriteLine("written " + outPath);
        }
        catch (Exception e)
        {
            Console.WriteLine("ERROR " + e.GetType().FullName + " : " + e.Message);
            Console.WriteLine(e.StackTrace);
        }
    }

    static void PatchTagGrouping(TypeDefinition registry)
    {
        var gen = registry.Methods.FirstOrDefault(m => m.Name == "GeneratePlaylistTagId");
        if (gen != null && gen.HasBody)
        {
            var body = new MethodBody(gen);
            var il = body.GetILProcessor();
            il.Emit(OpCodes.Ldstr, "netease_playlists");
            il.Emit(OpCodes.Ret);
            gen.Body = body;
            Console.WriteLine("patched GeneratePlaylistTagId -> netease_playlists");
        }
        var reg = registry.Methods.FirstOrDefault(m => m.Name == "RegisterPlaylistTag");
        if (reg != null && reg.HasBody)
        {
            var il = reg.Body.GetILProcessor();
            foreach (var ins in reg.Body.Instructions.ToList())
            {
                if (ins.OpCode == OpCodes.Ldarg_2)
                    il.Replace(ins, Instruction.Create(OpCodes.Ldstr, "网易云歌单"));
            }
            Console.WriteLine("patched RegisterPlaylistTag name -> 网易云歌单");
        }
        var addFav = registry.Methods.FirstOrDefault(m => m.Name == "AddFavoritesAlbumToTag");
        if (addFav != null && addFav.HasBody)
        {
            addFav.Body = new MethodBody(addFav);
            addFav.Body.GetILProcessor().Emit(OpCodes.Ret);
            Console.WriteLine("patched AddFavoritesAlbumToTag -> no-op");
        }
    }

    static void PatchPlaylistSongs(TypeDefinition bridge)
    {
        var m = bridge.Methods.FirstOrDefault(x => x.Name == "RegisterPlaylistSongs");
        if (m == null || !m.HasBody) { Console.WriteLine("RegisterPlaylistSongs not found"); return; }
        var ins = m.Body.Instructions;
        int start = -1, end = -1;
        for (int i = 0; i < ins.Count; i++)
        {
            var mr = ins[i].Operand as MethodReference;
            if (ins[i].OpCode == OpCodes.Newobj && mr != null && mr.DeclaringType.FullName == "ChillPatcher.SDK.Models.MusicInfo") { start = i; break; }
        }
        if (start < 0) { Console.WriteLine("MusicInfo newobj not found"); return; }
        for (int i = start + 1; i < ins.Count; i++) { if (ins[i].OpCode == OpCodes.Br) { end = i; break; } }
        if (end < 0) { Console.WriteLine("branch end not found"); return; }
        var loopEnd = (Instruction)ins[end].Operand;
        var next = ins[end + 1];
        var ctxField = bridge.Fields.First(f => f.Name == "_context");
        var modField = bridge.Fields.First(f => f.Name == "_moduleId");
        MethodReference getRegistry = null, addMusic = null;
        foreach (var i in ins)
        {
            var mr = i.Operand as MethodReference;
            if (mr == null) continue;
            if (mr.Name == "get_MusicRegistry") getRegistry = mr;
            if (mr.Name == "Add" && mr.DeclaringType.Name.StartsWith("List")) addMusic = mr;
        }
        var pluginType = new TypeReference("ChillPatcher.NeteaseFix", "NeteaseFixPlugin", _mod, _fixRef, false);
        var ensure = new MethodReference("EnsurePlaylistTag", _mod.TypeSystem.Void, pluginType) { HasThis = false };
        ensure.Parameters.Add(new ParameterDefinition("music", ParameterAttributes.None, _mod.TypeSystem.Object));
        ensure.Parameters.Add(new ParameterDefinition("tag", ParameterAttributes.None, _mod.TypeSystem.String));
        ensure.Parameters.Add(new ParameterDefinition("registry", ParameterAttributes.None, _mod.TypeSystem.Object));
        ensure.Parameters.Add(new ParameterDefinition("moduleId", ParameterAttributes.None, _mod.TypeSystem.String));
        for (int i = end; i >= start; i--) ins.RemoveAt(i);
        var il = m.Body.GetILProcessor();
        var seq = new System.Collections.Generic.List<Instruction>
        {
            il.Create(OpCodes.Ldloc, m.Body.Variables[8]),
            il.Create(OpCodes.Ldloc, m.Body.Variables[1]),
            il.Create(OpCodes.Ldarg_0),
            il.Create(OpCodes.Ldfld, ctxField),
            il.Create(OpCodes.Callvirt, getRegistry),
            il.Create(OpCodes.Ldarg_0),
            il.Create(OpCodes.Ldfld, modField),
            il.Create(OpCodes.Call, ensure),
            il.Create(OpCodes.Ldloc, m.Body.Variables[0]),
            il.Create(OpCodes.Ldloc, m.Body.Variables[8]),
            il.Create(OpCodes.Callvirt, addMusic),
            il.Create(OpCodes.Br, loopEnd)
        };
        foreach (var x in seq) il.InsertBefore(next, x);
        Console.WriteLine("patched RegisterPlaylistSongs tag fix");
    }

    static void Patch(TypeDefinition bridge, string targetName, string fixName, string p0, string p1, TypeReference p1Type)
    {
        var method = bridge.Methods.FirstOrDefault(m => m.Name == targetName && m.Parameters.Count == 1);
        if (method == null) { Console.WriteLine("not found: " + targetName); return; }

        var pluginType = new TypeReference("ChillPatcher.NeteaseFix", "NeteaseFixPlugin", _mod, _fixRef, false);
        var fixedMethod = new MethodReference(fixName, _mod.TypeSystem.Object, pluginType);
        fixedMethod.HasThis = false;
        fixedMethod.Parameters.Add(new ParameterDefinition(p0, ParameterAttributes.None, _mod.TypeSystem.Object));
        fixedMethod.Parameters.Add(new ParameterDefinition(p1, ParameterAttributes.None, p1Type));

        var body = new MethodBody(method);
        body.MaxStackSize = 2;
        var il = body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, fixedMethod);
        il.Emit(OpCodes.Castclass, method.ReturnType);
        il.Emit(OpCodes.Ret);
        method.Body = body;
        Console.WriteLine("patched " + targetName + " -> " + fixName);
    }
}




