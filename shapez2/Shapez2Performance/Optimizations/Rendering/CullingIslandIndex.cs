using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Game.Core.Rendering.Culling;
using HarmonyLib;
using UnityEngine;
using Unity.Mathematics;

namespace Shapez2Performance;

internal static class CullingIslandIndex
{
    internal const string DisableArgument = "--mlj-perf-original-island-culling-index";
    private static readonly ConditionalWeakTable<List<CachedCullableIsland>, Dictionary<IslandId, int>> Indices = new();
    [ThreadStatic] private static Dictionary<List<CachedCullableIsland>, Dictionary<IslandId, int>>? _batch;

    internal static void Install(PatchBatch batch)
    {
        Type culler = typeof(MapCuller);
        Type patch = typeof(CullingIslandIndex);
        MethodInfo register = PatchGuard.RequireMethod(culler, nameof(MapCuller.RegisterIsland),
            new[] { typeof(IslandModel) }, typeof(void));
        PatchGuard.RequireBody(register, "GetRegisterSuperChunk", "CullableIslands");
        MethodInfo unregister = PatchGuard.RequireMethod(culler, nameof(MapCuller.UnregisterIsland),
            new[] { typeof(IslandModel) }, typeof(void));
        PatchGuard.RequireBody(unregister, "FindCullableIslandIndex", "CullableSuperChunks");
        MethodInfo find = PatchGuard.RequireMethod(culler, "FindCullableIslandIndex",
            new[] { typeof(IslandModel) }, typeof(int));
        PatchGuard.RequireBody(find, "CullableIslands", "get_Id");
        MethodInfo action = PatchGuard.RequireMethod(typeof(ActionModifyIsland), "ExecuteInternal",
            new[] { typeof(IInteractionMode), typeof(IPlayerAction).MakeByRefType() }, typeof(void));
        PatchGuard.RequireBody(action, "ExecuteDelete", "ExecutePlace");
        MethodInfo cull = PatchGuard.RequireMethod(culler, nameof(MapCuller.Cull),
            new[] { typeof(Plane[]), typeof(float3) }, typeof(MapCullResult));
        PatchGuard.RequireBody(cull, "CullSuperChunksAndIslands", "CullChunks");
        batch.Patch(unregister, transpiler: new HarmonyMethod(patch, nameof(RemoveFromIndex)));
        batch.Patch(register, prefix: new HarmonyMethod(patch, nameof(FlushSuperChunks)),
            postfix: new HarmonyMethod(patch, nameof(Record)));
        batch.Patch(find, prefix: new HarmonyMethod(patch, nameof(Find)));
        batch.Patch(cull, prefix: new HarmonyMethod(patch, nameof(FlushSuperChunks)));
        batch.Patch(action, prefix: new HarmonyMethod(patch, nameof(Begin)),
            finalizer: new HarmonyMethod(patch, nameof(End)));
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
        var removeAt = PatchGuard.RequireMethod(typeof(List<CachedCullableIsland>), nameof(List<CachedCullableIsland>.RemoveAt), new[] { typeof(int) }, typeof(void));
        var calls = body.Where(op => op.Calls(removeAt)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("找不到平台裁剪列表的唯一删除调用。");
        calls[0].opcode = OpCodes.Call;
        calls[0].operand = PatchGuard.RequireOwnedHook(typeof(CullingIslandIndex), nameof(SwapRemove));

        var remove = PatchGuard.RequireMethod(typeof(List<CachedCullableIsland>), nameof(List<CachedCullableIsland>.Remove), new[] { typeof(CachedCullableIsland) }, typeof(bool));
        var chunkCalls = body.Where(op => op.Calls(remove)).ToArray();
        if (chunkCalls.Length != 1)
            throw new InvalidOperationException("找不到超级区块裁剪列表的唯一删除调用。");
        chunkCalls[0].opcode = OpCodes.Call;
        chunkCalls[0].operand = PatchGuard.RequireOwnedHook(typeof(CullingIslandIndex), nameof(RemoveFromSuperChunk));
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

    private static void Begin(ActionModifyIsland.Payload ___Data, out bool __state)
    {
        __state = _batch == null && ___Data.Delete.Count >= 32;
        if (__state)
            _batch = new();
    }

    private static void End(bool __state)
    {
        if (!__state)
            return;
        try
        {
            FlushSuperChunks();
        }
        finally
        {
            _batch = null;
        }
    }

    private static bool RemoveFromSuperChunk(List<CachedCullableIsland> islands, CachedCullableIsland island)
    {
        if (_batch == null || islands.Count < 32)
            return islands.Remove(island);

        if (!_batch.TryGetValue(islands, out var offsets))
        {
            offsets = BuildIndex(islands);
            if (offsets.Count != islands.Count)
                return islands.Remove(island);
            _batch.Add(islands, offsets);
        }
        if (!offsets.TryGetValue(island.IslandId, out int position) || !ReferenceEquals(islands[position], island))
            return false;

        // Keep culling order for the survivors and compact only once per edited superchunk.
        offsets.Remove(island.IslandId);
        islands[position] = null!;
        if (offsets.Count == 0)
        {
            islands.Clear();
            _batch.Remove(islands);
        }
        return true;
    }

    private static void FlushSuperChunks()
    {
        if (_batch == null)
            return;
        foreach (var islands in _batch.Keys)
            islands.RemoveAll(static island => island == null);
        _batch.Clear();
    }
}
