using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace Shapez2Performance;

internal static class ShapeItemMeshGarbageCollection
{
    internal const string DisableArgument = "--mlj-perf-original-shape-item-gc";

    // Refresh can re-enter on the same thread before the outer collection completes.
    [ThreadStatic] private static IDisposable? _rawSnapshot;

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(ShapeItemMeshGarbageCollection);
        MethodInfo collect = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(ShapeItemRenderer),
            nameof(ShapeItemRenderer.GarbageCollect), Type.EmptyTypes, typeof(void)),
            "RawShapeMeshCache 后直接借用 ScopedList", body => FindRawSnapshot(body) >= 0);
        batch.Patch(collect, prefix: new HarmonyMethod(patch, nameof(Begin)),
            transpiler: new HarmonyMethod(patch, nameof(TrackRawSnapshot)), finalizer: new HarmonyMethod(patch, nameof(ReturnRawSnapshot)));
    }

    private static int FindRawSnapshot(IReadOnlyList<CodeInstruction> body)
    {
        int found = -1;
        for (int i = 1; i + 1 < body.Count; i++)
        {
            if (body[i - 1].operand is not FieldInfo field || field.DeclaringType != typeof(ShapeItemRenderer) || field.Name != "RawShapeMeshCache" ||
                body[i].opcode != OpCodes.Call || body[i].operand is not MethodInfo method || method.Name != "Get" ||
                !typeof(IDisposable).IsAssignableFrom(method.ReturnType) || body[i + 1].operand is not MethodInfo next || next.Name != "GetEnumerator")
                continue;
            if (found >= 0)
                return -1;
            found = i;
        }
        return found;
    }

    private static IEnumerable<CodeInstruction> TrackRawSnapshot(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        int get = FindRawSnapshot(body);
        if (get < 0)
            throw new InvalidOperationException("找不到原始图形网格缓存的借用指令。");
        body.InsertRange(get + 1, new[] { new CodeInstruction(OpCodes.Dup),
            new CodeInstruction(OpCodes.Call, PatchGuard.RequireOwnedHook(typeof(ShapeItemMeshGarbageCollection), nameof(Remember))) });
        return body;
    }

    private static void Remember(IDisposable snapshot) => _rawSnapshot = snapshot;

    private static void Begin(out IDisposable? __state)
    {
        __state = _rawSnapshot;
        _rawSnapshot = null;
    }

    private static void ReturnRawSnapshot(IDisposable? __state)
    {
        IDisposable? snapshot = _rawSnapshot;
        _rawSnapshot = __state;
        snapshot?.Dispose();
    }
}
