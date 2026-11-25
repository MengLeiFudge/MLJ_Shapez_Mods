using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SaveCompression
{
    internal const string DisableArgument = "--mlj-perf-original-save-compression";
    private const int FastDeflateLevel = 3;

    internal static void Install(Harmony harmony)
    {
        MethodInfo write = AccessTools.DeclaredMethod(typeof(SaveFileAccessor), "WriteToStream")
            ?? throw new MissingMethodException(nameof(SaveFileAccessor), "WriteToStream");
        harmony.Patch(write, transpiler: new HarmonyMethod(typeof(SaveCompression), nameof(UseFastDeflate)));
    }

    private static IEnumerable<CodeInstruction> UseFastDeflate(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var constructors = body.Select((op, i) => (op, i)).Where(site => site.op.opcode == OpCodes.Newobj &&
            site.op.operand is ConstructorInfo ctor && ctor.DeclaringType?.FullName == "ICSharpCode.SharpZipLib.Zip.ZipOutputStream").ToArray();
        if (constructors.Length != 1 || constructors[0].op.operand is not ConstructorInfo zip)
            throw new InvalidOperationException("找不到存档 ZIP 输出流的唯一构造位置。");

        MethodInfo setLevel = AccessTools.DeclaredMethod(zip.DeclaringType, "SetLevel", new[] { typeof(int) })
            ?? throw new MissingMethodException(zip.DeclaringType?.FullName, "SetLevel(int)");
        body.InsertRange(constructors[0].i + 1, new[]
        {
            new CodeInstruction(OpCodes.Dup),
            new CodeInstruction(OpCodes.Ldc_I4, FastDeflateLevel),
            new CodeInstruction(OpCodes.Callvirt, setLevel),
        });
        return body;
    }
}
