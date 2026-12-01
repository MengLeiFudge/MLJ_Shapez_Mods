using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Collections;
using Core.Collections.Scoped;
using Game.Core.Coordinates;
using HarmonyLib;
using ChunkBuildings = Core.Collections.MultiValueDictionary<Game.Core.Coordinates.GlobalChunkCoordinate, BuildingId, Core.Collections.Scoped.ScopedList<BuildingId>>;

namespace Shapez2Performance;

internal static class IslandBuildingRemoval
{
    internal const string DisableArgument = "--mlj-perf-original-island-building-list";
    private const int MinimumChunkBuildings = 128;
    private static AccessTools.FieldRef<Map, ChunkBuildings> _chunks = null!;
    [ThreadStatic] private static Removal? _removal;

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(IslandBuildingRemoval);
        MethodInfo deleteBuilding = PatchGuard.RequireMethod(typeof(Map), nameof(Map.DeleteBuilding),
            new[] { typeof(BuildingId).MakeByRefType() }, typeof(void));
        MethodInfo deleteIsland = PatchGuard.RequireMethod(typeof(Map), nameof(Map.DeleteIsland),
            new[] { typeof(IslandId).MakeByRefType() }, typeof(void));
        MethodInfo action = PatchGuard.RequireMethod(typeof(ActionModifyBuildings), "ExecuteInternal",
            new[] { typeof(IInteractionMode), typeof(IPlayerAction).MakeByRefType() }, typeof(void));
        _chunks = AccessTools.FieldRefAccess<Map, ChunkBuildings>(
            PatchGuard.RequireField(typeof(Map), "ChunkBuildingsMap", typeof(ChunkBuildings)));

        PatchGuard.RequireBody(deleteBuilding, "ChunkBuildingsMap", "_OnBeforeBuildingRemoved");
        PatchGuard.RequireBody(deleteIsland, "_OnBeforeIslandRemoved", "GetIslandBuildings");
        PatchGuard.RequireBody(action, "CreateReversePlacement", "TryPlaceBuilding");

        batch.Patch(deleteBuilding, transpiler: new HarmonyMethod(patch, nameof(UseIndexedRemoval)));
        batch.Patch(deleteIsland, prefix: new HarmonyMethod(patch, nameof(Begin)),
            finalizer: new HarmonyMethod(patch, nameof(End)));
        batch.Patch(action, prefix: new HarmonyMethod(patch, nameof(BeginBuildings)),
            finalizer: new HarmonyMethod(patch, nameof(End)));
    }

    private static void Begin(ChunkBuildings ___ChunkBuildingsMap, in IslandId __0, Map __instance, out Removal? __state)
    {
        __state = _removal;
        _removal = __instance.TryGetIsland(in __0, out var island) && __instance.GetBuildingsCount(__0) >= MinimumChunkBuildings
            ? new Removal(___ChunkBuildingsMap, island) : null;
    }

    private static void BeginBuildings(ActionModifyBuildings __instance, out Removal? __state)
    {
        __state = _removal;
        _removal = null;
        if (BuildingRemovalTargets.For(__instance) is not { ChunkCounts: { } counts } targets)
            return;

        var chunks = _chunks(targets.Map);
        var denseChunks = new HashSet<GlobalChunkCoordinate>();
        foreach (var pair in counts)
            if (pair.Value >= MinimumChunkBuildings && chunks.TryGetValuesForKey(pair.Key, out _))
                denseChunks.Add(pair.Key);
        if (denseChunks.Count != 0)
            _removal = new Removal(chunks, denseChunks);
    }

    private static void End(Removal? __state)
    {
        var removal = _removal;
        _removal = __state;
        removal?.RestoreOrder();
    }

    private static IEnumerable<CodeInstruction> UseIndexedRemoval(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var remove = PatchGuard.RequireMethod(typeof(ChunkBuildings), nameof(ChunkBuildings.RemoveValue),
            new[] { typeof(GlobalChunkCoordinate), typeof(BuildingId) }, typeof(bool));
        var calls = body.Where(op => op.Calls(remove)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("找不到拆除建筑时的区块索引更新。");
        calls[0].opcode = OpCodes.Call;
        calls[0].operand = PatchGuard.RequireMethod(typeof(IslandBuildingRemoval), nameof(Remove),
            new[] { typeof(ChunkBuildings), typeof(GlobalChunkCoordinate), typeof(BuildingId) }, typeof(bool));
        return body;
    }

    private static bool Remove(ChunkBuildings chunks, GlobalChunkCoordinate chunk, BuildingId id)
    {
        if (_removal is not { } removal || !ReferenceEquals(removal.Chunks, chunks) ||
            !removal.Contains(chunk) || !chunks.TryGetValuesForKey(chunk, out var buildings))
            return chunks.RemoveValue(chunk, id);
        if (!removal.Indices.TryGetValue(chunk, out var index))
        {
            if (buildings.Count < MinimumChunkBuildings)
                return chunks.RemoveValue(chunk, id);
            index = new ChunkRemoval(buildings);
            removal.Indices.Add(chunk, index);
        }

        var offsets = index.Offsets;
        if (!index.Valid || offsets.Count != buildings.Count || !offsets.TryGetValue(id, out var entry) || buildings[entry.Current] != id)
        {
            index.Valid = false;
            return chunks.RemoveValue(chunk, id);
        }
        int last = buildings.Count - 1;
        if (last == 0)
        {
            removal.Indices.Remove(chunk);
            return chunks.RemoveKey(chunk);
        }
        if (entry.Current != last)
        {
            BuildingId moved = buildings[last];
            if (!offsets.TryGetValue(moved, out var tail))
            {
                index.Valid = false;
                return chunks.RemoveValue(chunk, id);
            }
            buildings[entry.Current] = moved;
            offsets[moved] = (entry.Current, tail.Original);
        }
        offsets.Remove(id);
        buildings.RemoveAt(last);
        return true;
    }

    private sealed class Removal
    {
        internal readonly ChunkBuildings Chunks;
        internal readonly Dictionary<GlobalChunkCoordinate, ChunkRemoval> Indices = new();
        private readonly HashSet<GlobalChunkCoordinate> _islandChunks;

        internal Removal(ChunkBuildings chunks, HashSet<GlobalChunkCoordinate> denseChunks)
        {
            Chunks = chunks;
            _islandChunks = denseChunks;
        }

        internal Removal(ChunkBuildings chunks, IslandInstance island) : this(chunks, new HashSet<GlobalChunkCoordinate>())
        {
            foreach (var chunk in island.Definition.Layout.GetChunkPositions())
                _islandChunks.Add(chunk.ToGlobal(in island.Transform));
        }

        internal bool Contains(GlobalChunkCoordinate chunk) => _islandChunks.Contains(chunk);

        internal void RestoreOrder()
        {
            foreach (var (chunk, index) in Indices)
            {
                if (!Chunks.TryGetValuesForKey(chunk, out var list) || list.Count < 2)
                    continue;
                // Empty chunks need no snapshot. Preserve the order of any survivors, including after a failed action.
                var ordered = list.OrderBy(id => index.Offsets.TryGetValue(id, out var entry) ? entry.Original : int.MaxValue).ToArray();
                for (int i = 0; i < ordered.Length; i++)
                    list[i] = ordered[i];
            }
        }
    }

    private sealed class ChunkRemoval
    {
        internal readonly Dictionary<BuildingId, (int Current, int Original)> Offsets;
        internal bool Valid = true;

        internal ChunkRemoval(List<BuildingId> buildings)
        {
            Offsets = new(buildings.Count);
            for (int i = 0; i < buildings.Count; i++)
                Offsets.Add(buildings[i], (i, i));
        }
    }
}
