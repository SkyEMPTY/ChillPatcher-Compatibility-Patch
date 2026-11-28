using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

class PatchMod
{
    const string HARMONY_PATCH = "HarmonyLib.HarmonyPatch";
    const string HARMONY_PREFIX = "HarmonyLib.HarmonyPrefix";
    const string HARMONY_REVERSE = "HarmonyLib.HarmonyReversePatch";

    static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        string inPath = args[0];
        string outPath = args[1];

        var asm = AssemblyDefinition.ReadAssembly(inPath);
        var mod = asm.MainModule;

        // 1. GameAudioInfo_Patches.GetAudioType_Prefix : retarget old local function ordinal 20 -> 25
        var gai = mod.GetType("ChillPatcher.Patches.UIFramework.GameAudioInfo_Patches");
        if (gai == null) { Console.WriteLine("GameAudioInfo_Patches not found"); return; }

        var getAudioType = gai.Methods.First(m => m.Name == "GetAudioType_Prefix");
        RetargetHarmony(getAudioType, "<DownloadAudioFile>g__GetAudioType|25_0");

        // 2. Drop DownloadAudioFile_Prefix: its __result type (ValueTuple<AudioClip,string,string>)
        //    no longer matches the new UniTask<LocalAudioLoadResult> return type of the target.
        var download = gai.Methods.First(m => m.Name == "DownloadAudioFile_Prefix");
        int removedDownload = RemoveAttrs(download, HARMONY_PATCH, HARMONY_PREFIX);

        // 3. SteamManager.IsInstalledDLC no longer exists (DLC handling moved to Bulbul.SteamDLCState).
        var dlc = mod.GetType("ChillPatcher.Patches.SteamManager_IsInstalledDLC_Patch");
        int removedDlc = 0;
        if (dlc != null)
        {
            removedDlc += RemoveAttrs(dlc, HARMONY_PATCH);
            foreach (var m in dlc.Methods) removedDlc += RemoveAttrs(m, HARMONY_PATCH, HARMONY_PREFIX);
        }

        // 4. Reverse patch stub of the old DownloadAudioFile signature is unusable now.
        var rev = mod.GetType("ChillPatcher.Patches.UIFramework.GameAudioInfo_ReversePatch");
        int refs = CountRefs(mod, rev);
        int removedRev = 0;
        if (rev != null && refs == 0)
        {
            removedRev += RemoveAttrs(rev, HARMONY_PATCH);
            foreach (var m in rev.Methods) removedRev += RemoveAttrs(m, HARMONY_PATCH, HARMONY_REVERSE);
        }

        asm.Write(outPath);
        Console.WriteLine("written: " + outPath);
        Console.WriteLine("removed attrs: DownloadAudioFile_Prefix=" + removedDownload + ", DLC=" + removedDlc + ", ReversePatch=" + removedRev + " (refs=" + refs + ")");

        // verify
        var check = AssemblyDefinition.ReadAssembly(outPath, new ReaderParameters { ReadSymbols = false });
        var gai2 = check.MainModule.GetType("ChillPatcher.Patches.UIFramework.GameAudioInfo_Patches");
        foreach (var m in gai2.Methods)
        {
            var attrs = m.CustomAttributes.Select(a => a.AttributeType.Name).ToArray();
            Console.WriteLine("VERIFY " + m.Name + " attrs=[" + string.Join(",", attrs) + "]");
            foreach (var a in m.CustomAttributes.Where(a => a.AttributeType.FullName == HARMONY_PATCH))
                foreach (var ca in a.ConstructorArguments)
                    Console.WriteLine("   target " + ca.Type.Name + " = " + (ca.Value is TypeReference ? ((TypeReference)ca.Value).FullName : ca.Value));
        }
    }

    static int CountRefs(ModuleDefinition mod, TypeDefinition target)
    {
        if (target == null) return 0;
        int n = 0;
        foreach (var t in AllTypes(mod.Types))
            foreach (var m in t.Methods)
            {
                if (!m.HasBody) continue;
                foreach (var i in m.Body.Instructions)
                {
                    var mr = i.Operand as MethodReference;
                    if (mr != null && mr.DeclaringType != null && mr.DeclaringType.FullName == target.FullName) n++;
                }
            }
        return n;
    }

    static int RemoveAttrs(ICustomAttributeProvider p, params string[] names)
    {
        var list = p.CustomAttributes;
        var toRemove = list.Where(a => names.Contains(a.AttributeType.FullName)).ToList();
        foreach (var a in toRemove) list.Remove(a);
        return toRemove.Count;
    }

    static void RetargetHarmony(MethodDefinition m, string newMethodName)
    {
        for (int i = 0; i < m.CustomAttributes.Count; i++)
        {
            var a = m.CustomAttributes[i];
            if (a.AttributeType.FullName != HARMONY_PATCH) continue;
            if (a.ConstructorArguments.Count != 2) continue;
            var old = a.ConstructorArguments[1].Value as string;
            if (old == null || !old.Contains("GetAudioType")) continue;

            var fresh = new CustomAttribute(a.Constructor);
            fresh.ConstructorArguments.Add(new CustomAttributeArgument(a.ConstructorArguments[0].Type, a.ConstructorArguments[0].Value));
            fresh.ConstructorArguments.Add(new CustomAttributeArgument(a.ConstructorArguments[1].Type, newMethodName));
            m.CustomAttributes[i] = fresh;
            Console.WriteLine("retargeted " + old + " -> " + newMethodName);
        }
    }

    static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> types)
    {
        foreach (var t in types)
        {
            yield return t;
            foreach (var n in AllTypes(t.NestedTypes)) yield return n;
        }
    }
}
