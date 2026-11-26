using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using Unity.Core.Logging;
using System.Reflection;
using Game.Core.Simulation;
using Game.Core.Content.Buildings;
using Game.Core.Coordinates;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BuildingEditOverhead
{
    internal const string DisableArgument = "--mlj-perf-original-building-edit-overhead";
    private const int MaximumQueuedAnimations = 301;
    private static readonly byte[] EmptyStateBlob = { 255, 255 };
    [ThreadStatic] private static UnityLogger? _undoLogger;
    [ThreadStatic] private static PlacementChecks? _placement;

    internal static void Install(Harmony harmony)
    {
        Type player = typeof(BuildingPlacementAnimationPlayer);
        Type patch = typeof(BuildingEditOverhead);
        harmony.Patch(AccessTools.DeclaredMethod(player, "BuildingPlaced"), prefix: new HarmonyMethod(patch, nameof(QueuePlacement)));
        harmony.Patch(AccessTools.DeclaredMethod(player, "BuildingRemoved"), prefix: new HarmonyMethod(patch, nameof(QueueRemoval)));
        var check = AccessTools.DeclaredMethod(typeof(ActionModifyBuildings), nameof(ActionModifyBuildings.CheckPlace));
        harmony.Patch(check, transpiler: new HarmonyMethod(patch, nameof(SkipEmptyRequirements)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ActionModifyBuildings), nameof(ActionModifyBuildings.IsPossible)),
            prefix: new HarmonyMethod(patch, nameof(BeginPlacement)), finalizer: new HarmonyMethod(patch, nameof(EndPlacement)));
        var restore = AccessTools.DeclaredMethod(typeof(ActionModifyBuildings), "DeserializeBuildingState");
        harmony.Patch(restore, prefix: new HarmonyMethod(patch, nameof(RestoreNonEmptyState)),
            transpiler: new HarmonyMethod(patch, nameof(ReuseUndoLogger)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ActionModifyBuildings), "CreateReversePlacement"),
            transpiler: new HarmonyMethod(patch, nameof(ShareEmptyState)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ActionModifyIsland), "ExecuteDelete"),
            transpiler: new HarmonyMethod(patch, nameof(ShareEmptyState)));
    }

    private static bool QueuePlacement(Core.Collections.Queue<QueuedBuildingAnimation> ___QueuedPlacementAnimations) =>
        ___QueuedPlacementAnimations.Count < MaximumQueuedAnimations;

    private static bool QueueRemoval(Core.Collections.Queue<QueuedBuildingAnimation> ___QueuedDeletionAnimations) =>
        ___QueuedDeletionAnimations.Count < MaximumQueuedAnimations;

    private static IEnumerable<CodeInstruction> SkipEmptyRequirements(IEnumerable<CodeInstruction> instructions, System.Reflection.MethodBase __originalMethod)
    {
        var body = instructions.ToList();
        var requirements = AccessTools.PropertyGetter(typeof(IBuildingDefinitionGroup), "PlacementRequirements");
        int loop = body.FindIndex(op => op.Calls(requirements));
        int result = body.FindLastIndex(op => op.opcode == OpCodes.Ldc_I4_1);
        var state = AccessTools.Constructor(typeof(SimulationStateContainer));
        int allocation = body.FindIndex(op => op.opcode == OpCodes.Newobj && Equals(op.operand, state));
        if (loop <= 0 || !body[loop - 1].IsLdloc() || result != body.Count - 2 || allocation < 0 || allocation >= loop ||
            body.Count(op => op.opcode == OpCodes.Newobj && Equals(op.operand, state)) != 1)
            throw new InvalidOperationException("建筑放置条件的检查结构已改变。");

        var group = body[loop - 1];
        int index = group.opcode == OpCodes.Ldloc_0 ? 0 : group.opcode == OpCodes.Ldloc_1 ? 1 :
            group.opcode == OpCodes.Ldloc_2 ? 2 : group.opcode == OpCodes.Ldloc_3 ? 3 :
            group.operand is LocalVariableInfo local ? local.LocalIndex : -1;
        var locals = __originalMethod.GetMethodBody()?.LocalVariables;
        if (locals == null || (uint)index >= (uint)locals.Count || locals[index].LocalType != typeof(IBuildingDefinitionGroup))
            throw new InvalidOperationException("找不到建筑放置条件所在的定义组局部变量。");
        body[allocation].opcode = group.opcode;
        body[allocation].operand = group.operand;
        body.Insert(allocation + 1, new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(BuildingEditOverhead), nameof(CreateStateForRequirements))));
        Replace(AccessTools.DeclaredMethod(typeof(IInteractionMode), nameof(IInteractionMode.AllowBuildingGroup)), nameof(AllowGroup));
        Replace(AccessTools.DeclaredMethod(typeof(IInteractionMode), nameof(IInteractionMode.GetMaximumAllowedBuildingLayer)), nameof(MaximumLayer));
        Replace(AccessTools.DeclaredMethod(typeof(IIslandModelAccessor), nameof(IIslandModelAccessor.TryGetIsland),
            new[] { typeof(GlobalChunkCoordinate), typeof(IslandModel).MakeByRefType() }), nameof(TryGetOccupiedIsland));
        return body;

        void Replace(System.Reflection.MethodInfo original, string name)
        {
            var calls = body.Where(op => op.Calls(original)).ToArray();
            if (calls.Length != 1)
                throw new InvalidOperationException($"找不到建筑放置检查中的 {name} 调用。");
            calls[0].opcode = OpCodes.Call;
            calls[0].operand = AccessTools.DeclaredMethod(typeof(BuildingEditOverhead), name);
        }
    }

    private static void BeginPlacement(ActionModifyBuildings __instance, IInteractionMode __0, out PlacementChecks? __state)
    {
        __state = _placement;
        _placement = __0.GetType() == typeof(BaseMapInteractionMode) && __instance.Map.GetType() == typeof(MapModel) &&
            __instance.Data.Place.Count >= 16 ? new(__instance.Map) : null;
    }

    private static void EndPlacement(PlacementChecks? __state) => _placement = __state;

    private static bool AllowGroup(IInteractionMode mode, Player player, BuildingDefinitionGroupId group, IslandDefinitionId island)
    {
        if (_placement is not { } checks || mode.GetType() != typeof(BaseMapInteractionMode))
            return mode.AllowBuildingGroup(player, group, island);
        var key = (player, group, island);
        if (!checks.Allowed.TryGetValue(key, out bool allowed))
            checks.Allowed.Add(key, allowed = mode.AllowBuildingGroup(player, group, island));
        return allowed;
    }

    private static short MaximumLayer(IInteractionMode mode, Player player)
    {
        if (_placement is not { } checks || mode.GetType() != typeof(BaseMapInteractionMode))
            return mode.GetMaximumAllowedBuildingLayer(player);
        if (!checks.MaxLayers.TryGetValue(player, out short layer))
            checks.MaxLayers.Add(player, layer = mode.GetMaximumAllowedBuildingLayer(player));
        return layer;
    }

    private static bool TryGetOccupiedIsland(IIslandModelAccessor map, GlobalChunkCoordinate position, out IslandModel island)
    {
        if (_placement is not { } checks || !ReferenceEquals(checks.Map, map))
            return map.TryGetIsland(position, out island);
        if (!checks.Occupancy.TryGetValue(position, out var entry))
        {
            bool found = map.TryGetIsland(position, out island) && checks.Map.GetBuildingsCount(island.Id) != 0;
            checks.Occupancy.Add(position, entry = (found, island));
        }
        island = entry.Island;
        return entry.HasBuildings;
    }

    private sealed class PlacementChecks
    {
        internal readonly IMapModel Map;
        internal readonly Dictionary<(Player, BuildingDefinitionGroupId, IslandDefinitionId), bool> Allowed = new();
        internal readonly Dictionary<Player, short> MaxLayers = new();
        internal readonly Dictionary<GlobalChunkCoordinate, (bool HasBuildings, IslandModel Island)> Occupancy = new();

        internal PlacementChecks(IMapModel map) => Map = map;
    }

    internal static bool IsEmptyUndoState(byte[]? state) => ReferenceEquals(state, EmptyStateBlob);

    private static bool RestoreNonEmptyState(BuildingModel __0, PlaceBuildingPayload __1) =>
        !ReferenceEquals(__1.SerializedState, EmptyStateBlob) || __0.State.As<ISimulationState>() != null;

    private static IEnumerable<CodeInstruction> ShareEmptyState(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var toArray = AccessTools.DeclaredMethod(typeof(MemoryStream), nameof(MemoryStream.ToArray));
        var calls = body.Where(op => op.Calls(toArray)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("找不到建筑撤销数据的缓冲区读取调用。");
        calls[0].opcode = OpCodes.Call;
        calls[0].operand = AccessTools.DeclaredMethod(typeof(BuildingEditOverhead), nameof(ReadUndoData));
        return body;
    }

    private static byte[] ReadUndoData(MemoryStream stream)
    {
        // The stock polymorphic serializer writes a signed short -1 for a null state.
        if (stream.Length == EmptyStateBlob.Length && stream.TryGetBuffer(out var data) &&
            data.AsSpan().SequenceEqual(EmptyStateBlob))
            return EmptyStateBlob;
        return stream.ToArray();
    }

    private static IEnumerable<CodeInstruction> ReuseUndoLogger(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var create = AccessTools.Constructor(typeof(UnityLogger), new[] { typeof(Core.Logging.ILoggerConfiguration) });
        var matches = body.Where(op => op.opcode == OpCodes.Newobj && Equals(op.operand, create)).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("找不到还原建筑状态的日志对象。");
        matches[0].opcode = OpCodes.Call;
        matches[0].operand = AccessTools.DeclaredMethod(typeof(BuildingEditOverhead), nameof(UndoLogger));
        return body;
    }

    private static UnityLogger UndoLogger(Core.Logging.ILoggerConfiguration? configuration) =>
        configuration == null ? _undoLogger ??= new UnityLogger() : new UnityLogger(configuration);

    private static SimulationStateContainer? CreateStateForRequirements(IBuildingDefinitionGroup group) =>
        group.PlacementRequirements.Count == 0 ? null : new SimulationStateContainer();
}
