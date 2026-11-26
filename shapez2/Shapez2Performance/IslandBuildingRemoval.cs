using System;
using System.Collections.Generic;
using System.Linq;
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
    private static AccessTools.FieldRef<MapModel, Map> _map = null!;
    private static AccessTools.FieldRef<Map, ChunkBuildings> _chunks = null!;
    [ThreadStatic] private static Removal? _removal;

    internal static void Install(Harmony harmony)
    {
        Type patch = typeof(IslandBuildingRemoval);
        var deleteBuilding = AccessTools.DeclaredMethod(typeof(Map), nameof(Map.DeleteBuilding));
        var deleteIsland = AccessTools.DeclaredMethod(typeof(Map), nameof(Map.DeleteIsland));
        var action = AccessTools.DeclaredMethod(typeof(ActionModifyBuildings), "ExecuteInternal");
        _map = AccessTools.FieldRefAccess<MapModel, Map>("Map");
        _chunks = AccessTools.FieldRefAccess<Map, ChunkBuildings>("ChunkBuildingsMap");
        harmony.Patch(deleteBuilding, transpiler: new HarmonyMethod(patch, nameof(UseIndexedRemoval)));
        harmony.Patch(deleteIsland, prefix: new HarmonyMethod(patch, nameof(Begin)), finalizer: new HarmonyMethod(patch, nameof(End)));
        harmony.Patch(action, prefix: new HarmonyMethod(patch, nameof(BeginBuildings)), finalizer: new HarmonyMethod(patch, nameof(End)));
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
        var data = __instance.Data;
        if (data.Place.Count != 0 || data.Delete.Count < BulkMapEdits.MinimumBuildings ||
            __instance.Map.GetType() != typeof(MapModel))
            return;

        var map = _map((MapModel)__instance.Map);
        var chunks = _chunks(map);
        var counts = new Dictionary<GlobalChunkCoordinate, int>();
        var ids = new HashSet<BuildingId>();
        foreach (var target in data.Delete)
        {
            if (!ids.Add(target.BuildingId) || !map.TryGetBuilding(in target.BuildingId, out var building))
                return;
            var chunk = building.Transform.Position.ToChunkCoordinate();
            counts.TryGetValue(chunk, out int count);
            counts[chunk] = count + 1;
        }

        var completeChunks = new HashSet<GlobalChunkCoordinate>();
        foreach (var pair in counts)
            if (pair.Value >= MinimumChunkBuildings && chunks.TryGetValuesForKey(pair.Key, out var list) && list.Count == pair.Value)
                completeChunks.Add(pair.Key);
        if (completeChunks.Count != 0)
            _removal = new Removal(chunks, completeChunks);
    }

    private static void End(Removal? __state) => _removal = __state;

    private static IEnumerable<CodeInstruction> UseIndexedRemoval(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var remove = AccessTools.DeclaredMethod(typeof(ChunkBuildings), nameof(ChunkBuildings.RemoveValue));
        var calls = body.Where(op => op.Calls(remove)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("找不到拆除建筑时的区块索引更新。");
        calls[0].opcode = OpCodes.Call;
        calls[0].operand = AccessTools.DeclaredMethod(typeof(IslandBuildingRemoval), nameof(Remove));
        return body;
    }

    private static bool Remove(ChunkBuildings chunks, GlobalChunkCoordinate chunk, BuildingId id)
    {
        if (_removal is not { } removal || !ReferenceEquals(removal.Chunks, chunks) ||
            !removal.Contains(chunk) || !chunks.TryGetValuesForKey(chunk, out var buildings))
            return chunks.RemoveValue(chunk, id);
        if (!removal.Indices.TryGetValue(chunk, out var offsets))
        {
            if (buildings.Count < MinimumChunkBuildings)
                return chunks.RemoveValue(chunk, id);
            offsets = new Dictionary<BuildingId, int>(buildings.Count);
            for (int i = 0; i < buildings.Count; i++)
                offsets.Add(buildings[i], i);
            removal.Indices.Add(chunk, offsets);
        }

        if (offsets.Count != buildings.Count || !offsets.TryGetValue(id, out int position) || buildings[position] != id)
        {
            removal.Indices.Remove(chunk);
            return chunks.RemoveValue(chunk, id);
        }
        offsets.Remove(id);
        int last = buildings.Count - 1;
        if (last == 0)
        {
            removal.Indices.Remove(chunk);
            return chunks.RemoveKey(chunk);
        }
        if (position != last)
        {
            BuildingId moved = buildings[last];
            buildings[position] = moved;
            offsets[moved] = position;
        }
        buildings.RemoveAt(last);
        return true;
    }

    private sealed class Removal
    {
        internal readonly ChunkBuildings Chunks;
        internal readonly Dictionary<GlobalChunkCoordinate, Dictionary<BuildingId, int>> Indices = new();
        private readonly HashSet<GlobalChunkCoordinate> _islandChunks;

        internal Removal(ChunkBuildings chunks, HashSet<GlobalChunkCoordinate> wholeChunks)
        {
            Chunks = chunks;
            _islandChunks = wholeChunks;
        }

        internal Removal(ChunkBuildings chunks, IslandInstance island) : this(chunks, new HashSet<GlobalChunkCoordinate>())
        {
            foreach (var chunk in island.Definition.Layout.GetChunkPositions())
                _islandChunks.Add(chunk.ToGlobal(in island.Transform));
        }

        internal bool Contains(GlobalChunkCoordinate chunk) => _islandChunks.Contains(chunk);
    }
}
