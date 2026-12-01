using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Importer;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BlueprintReplaceVersion
{
    internal const string DisableArgument = "--mlj-perf-original-blueprint-replace-version";

    internal static void Install(PatchBatch batch)
    {
        MethodInfo target = PatchGuard.RequireMethod(typeof(HUDEditBlueprintLibraryEntryDialog),
            "TryExtractBlueprintFromClipboard",
            new[] { typeof(IAnnotatedBlueprint).MakeByRefType(), typeof(int).MakeByRefType() }, typeof(bool));
        PatchGuard.RequireBody(target, "TryImport", "get_systemCopyBuffer");

        batch.Patch(target,
            transpiler: new HarmonyMethod(typeof(BlueprintReplaceVersion), nameof(ForwardImportedVersion)));
    }

    private static IEnumerable<CodeInstruction> ForwardImportedVersion(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var import = PatchGuard.RequireMethod(typeof(IBlueprintImporter), nameof(IBlueprintImporter.TryImport),
            new[]
            {
                typeof(string), typeof(IAnnotatedBlueprint).MakeByRefType(), typeof(int).MakeByRefType(),
                typeof(BlueprintException).MakeByRefType(),
            }, typeof(bool));
        int call = body.FindIndex(op => op.Calls(import));
        if (call < 3 || body.Count(op => op.Calls(import)) != 1 || !body[call - 3].IsLdarg(1) ||
            !LoadsLocalAddress(body[call - 2], typeof(int)) || !LoadsLocalAddress(body[call - 1], typeof(Game.Core.Blueprint.BlueprintException)))
            throw new InvalidOperationException("找不到蓝图库替换时被丢弃的导入版本。");

        var version = body[call - 2];
        version.opcode = OpCodes.Ldarg_2;
        version.operand = null;
        return body;
    }

    private static bool LoadsLocalAddress(CodeInstruction instruction, Type type) =>
        (instruction.opcode == OpCodes.Ldloca || instruction.opcode == OpCodes.Ldloca_S) &&
        instruction.operand is LocalBuilder local && local.LocalType == type;
}
