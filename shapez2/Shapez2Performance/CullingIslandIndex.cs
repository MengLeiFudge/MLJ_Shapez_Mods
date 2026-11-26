using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Game.Core.Rendering.Culling;
using HarmonyLib;

namespace Shapez2Performance;

internal static class CullingIslandIndex
{
    internal const string DisableArgument = "--mlj-perf-original-island-culling-index";
    private static readonly ConditionalWeakTable<List<CachedCullableIsland>, Dictionary<IslandId, int>> Indices = new();

    internal static void Install(Harmony harmony)
    {
        Type culler = typeof(MapCuller);
        Type patch = typeof(CullingIslandIndex);
        var register = AccessTools.DeclaredMethod(culler, nameof(MapCuller.RegisterIsland));
        var unregister = AccessTools.DeclaredMethod(culler, nameof(MapCuller.UnregisterIsland));
        var find = AccessTools.DeclaredMethod(culler, "FindCullableIslandIndex");
        var keep = AccessTools.DeclaredMethod(patch, nameof(Record));
        var remove = AccessTools.DeclaredMethod(patch, nameof(RemoveFromIndex));
        var lookup = AccessTools.DeclaredMethod(patch, nameof(Find));
        try
        {
            harmony.Patch(unregister, transpiler: new HarmonyMethod(remove));
            harmony.Patch(register, postfix: new HarmonyMethod(keep));
            harmony.Patch(find, prefix: new HarmonyMethod(lookup));
        }
        catch
        {
            harmony.Unpatch(unregister, remove);
            harmony.Unpatch(register, keep);
            harmony.Unpatch(find, lookup);
            throw;
        }
    }

    private static Dictionary<IslandId, int> BuildIndex(List<CachedCullableIsland> islands)
    {
        var index = new Dictionary<IslandId, int>(islands.Count);
        for (int i = 0; i < islands.Count; i++)
            index.TryAdd(islands[i].IslandId, i);
        return index;
    }

    private static void Record(IslandModel __0, List<CachedCullableIsland> ___CullableIslands)
    {
        var index = Indices.GetValue(___CullableIslands, BuildIndex);
        index.TryAdd(__0.Id, ___CullableIslands.Count - 1);
    }

    private static bool Find(IslandModel __0, List<CachedCullableIsland> ___CullableIslands, ref int __result)
    {
        var index = Indices.GetValue(___CullableIslands, BuildIndex);
        if (index.Count != ___CullableIslands.Count)
            return true;
        __result = index.TryGetValue(__0.Id, out int position) ? position : -1;
        return false;
    }

    private static IEnumerable<CodeInstruction> RemoveFromIndex(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var removeAt = AccessTools.DeclaredMethod(typeof(List<CachedCullableIsland>), nameof(List<CachedCullableIsland>.RemoveAt));
        var calls = body.Where(op => op.Calls(removeAt)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("找不到平台裁剪列表的唯一删除调用。");
        calls[0].opcode = OpCodes.Call;
        calls[0].operand = AccessTools.DeclaredMethod(typeof(CullingIslandIndex), nameof(SwapRemove));
        return body;
    }

    private static void SwapRemove(List<CachedCullableIsland> islands, int at)
    {
        var index = Indices.GetValue(islands, BuildIndex);
        if (index.Count != islands.Count)
        {
            islands.RemoveAt(at);
            Indices.Remove(islands);
            return;
        }
        int last = islands.Count - 1;
        index.Remove(islands[at].IslandId);
        if (at != last)
        {
            var moved = islands[last];
            islands[at] = moved;
            index[moved.IslandId] = at;
        }
        islands.RemoveAt(last);
    }
}
