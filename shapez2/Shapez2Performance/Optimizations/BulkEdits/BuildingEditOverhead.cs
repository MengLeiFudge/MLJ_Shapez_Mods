using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using Unity.Core.Logging;
using System.Reflection;
using Core.Collections;
using Core.Collections.Scoped;
using Game.Core;
using Game.Core.Serialization;
using Game.Core.Simulation;
using Game.Core.Content.Buildings;
using Game.Core.Coordinates;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BuildingEditOverhead
{
    internal const string DisableArgument = "--mlj-perf-original-building-edit-overhead";
    private const int MaximumQueuedAnimations = 301;
    private const int MinimumBulkDeletion = 128;
    private static readonly byte[] EmptyStateBlob = { 255, 255 };
    private static AccessTools.FieldRef<MapModel, Map> _map = null!;
    [ThreadStatic] private static UnityLogger? _undoLogger;
    [ThreadStatic] private static PlacementChecks? _placement;

    internal static void Install(PatchBatch batch)
    {
        Type player = typeof(BuildingPlacementAnimationPlayer);
        Type buildings = typeof(ActionModifyBuildings);
        Type patch = typeof(BuildingEditOverhead);
        _map = AccessTools.FieldRefAccess<MapModel, Map>(PatchGuard.RequireField(typeof(MapModel), "Map", typeof(Map)));
        MethodInfo placed = PatchGuard.RequireMethod(player, "BuildingPlaced", new[] { typeof(BuildingModel) }, typeof(void));
        MethodInfo removed = PatchGuard.RequireMethod(player, "BuildingRemoved", new[] { typeof(BuildingModel) }, typeof(void));
        MethodInfo check = PatchGuard.RequireMethod(buildings, nameof(ActionModifyBuildings.CheckPlace), new[]
        {
            typeof(PlaceBuildingPayload), typeof(HashSet<GlobalTileCoordinate>), typeof(Player), typeof(IslandDescriptor),
            typeof(IInteractionMode), typeof(ICollection<BuildingId>), typeof(bool),
        }, typeof(bool));
        MethodInfo possible = PatchGuard.RequireMethod(buildings, nameof(ActionModifyBuildings.IsPossible),
            new[] { typeof(IInteractionMode) }, typeof(bool));
        MethodInfo deleteCheck = PatchGuard.RequireMethod(buildings, "CheckDelete",
            new[] { typeof(DeleteBuildingPayload) }, typeof(bool));
        MethodInfo execute = PatchGuard.RequireMethod(buildings, "ExecuteInternal",
            new[] { typeof(IInteractionMode), typeof(IPlayerAction).MakeByRefType() }, typeof(void));
        MethodInfo restore = PatchGuard.RequireMethod(buildings, "DeserializeBuildingState",
            new[] { typeof(BuildingModel), typeof(PlaceBuildingPayload) }, typeof(void));
        MethodInfo reverse = PatchGuard.RequireMethod(buildings, "CreateReversePlacement",
            new[] { typeof(IReadOnlyList<DeleteBuildingPayload>) }, typeof(List<PlaceBuildingPayload>));
        MethodInfo deleteIsland = PatchGuard.RequireMethod(typeof(ActionModifyIsland), "ExecuteDelete",
            new[] { typeof(Core.Logging.ILogger), typeof(List<ActionModifyIsland.PlacePayload>) }, typeof(void));

        PatchGuard.RequireBody(placed, "QueuedPlacementAnimations");
        PatchGuard.RequireBody(removed, "QueuedDeletionAnimations");
        PatchGuard.RequireBody(check, "AllowBuildingGroup", "GetMaximumAllowedBuildingLayer", "TryGetIsland", "get_PlacementRequirements");
        PatchGuard.RequireBody(possible, "CheckPlace", "CheckDelete");
        PatchGuard.RequireBody(deleteCheck, "AllowBuildingDelete");
        PatchGuard.RequireBody(execute, "CreateReversePlacement", "ApplySerializedState", "TryPlaceBuilding");
        PatchGuard.RequireBody(restore, "Sync");
        PatchGuard.RequireBody(reverse, "Sync");
        PatchGuard.RequireBody(deleteIsland, "GetIslandBuildings", "DeleteIsland");

        Type animations = typeof(EntityPlacementAnimationPlayer<QueuedBuildingAnimation, BuildingAnimation>);
        PatchGuard.RequireField(animations, "QueuedPlacementAnimations", typeof(Core.Collections.Queue<QueuedBuildingAnimation>));
        PatchGuard.RequireField(animations, "QueuedDeletionAnimations", typeof(Core.Collections.Queue<QueuedBuildingAnimation>));

        batch.Patch(placed, prefix: new HarmonyMethod(patch, nameof(QueuePlacement)));
        batch.Patch(removed, prefix: new HarmonyMethod(patch, nameof(QueueRemoval)));
        batch.Patch(check, transpiler: new HarmonyMethod(patch, nameof(SkipEmptyRequirements)));
        batch.Patch(possible, prefix: new HarmonyMethod(patch, nameof(BeginPlacement)),
            transpiler: new HarmonyMethod(patch, nameof(SkipPlacementValidation)),
            finalizer: new HarmonyMethod(patch, nameof(EndPlacement)));
        batch.Patch(deleteCheck, prefix: new HarmonyMethod(patch, nameof(CheckForcedDeletion)),
            transpiler: new HarmonyMethod(patch, nameof(ReuseDeletePermission)));
        batch.Patch(execute, transpiler: new HarmonyMethod(patch, nameof(DeleteBulkById)));
        batch.Patch(restore, prefix: new HarmonyMethod(patch, nameof(RestoreNonEmptyState)),
            transpiler: new HarmonyMethod(patch, nameof(ReuseUndoLogger)));
        batch.Patch(reverse, prefix: new HarmonyMethod(patch, nameof(PrepareBulkUndo)),
            transpiler: new HarmonyMethod(patch, nameof(ShareEmptyState)));
        batch.Patch(deleteIsland, transpiler: new HarmonyMethod(patch, nameof(ShareEmptyState)));
    }

    private static bool QueuePlacement(Core.Collections.Queue<QueuedBuildingAnimation> ___QueuedPlacementAnimations) =>
        ___QueuedPlacementAnimations.Count < MaximumQueuedAnimations;

    private static bool QueueRemoval(Core.Collections.Queue<QueuedBuildingAnimation> ___QueuedDeletionAnimations) =>
        ___QueuedDeletionAnimations.Count < MaximumQueuedAnimations;

    private static IEnumerable<CodeInstruction> SkipEmptyRequirements(IEnumerable<CodeInstruction> instructions, System.Reflection.MethodBase __originalMethod)
    {
        var body = instructions.ToList();
        var requirements = PatchGuard.RequireMethod(typeof(IBuildingDefinitionGroup), "get_PlacementRequirements",
            Type.EmptyTypes, typeof(IReadOnlyList<IBuildingPlacementRequirement>));
        int loop = body.FindIndex(op => op.Calls(requirements));
        int result = body.FindLastIndex(op => op.opcode == OpCodes.Ldc_I4_1);
        var state = PatchGuard.RequireConstructor(typeof(SimulationStateContainer), Type.EmptyTypes);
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
        body.Insert(allocation + 1, new CodeInstruction(OpCodes.Call, PatchGuard.RequireOwnedHook(typeof(BuildingEditOverhead), nameof(CreateStateForRequirements))));
        Replace(PatchGuard.RequireMethod(typeof(IInteractionMode), nameof(IInteractionMode.AllowBuildingGroup),
            new[] { typeof(Player), typeof(BuildingDefinitionGroupId), typeof(IslandDefinitionId) }, typeof(bool)), nameof(AllowGroup));
        Replace(PatchGuard.RequireMethod(typeof(IInteractionMode), nameof(IInteractionMode.GetMaximumAllowedBuildingLayer),
            new[] { typeof(Player) }, typeof(short)), nameof(MaximumLayer));
        Replace(PatchGuard.RequireMethod(typeof(IIslandModelAccessor), nameof(IIslandModelAccessor.TryGetIsland),
            new[] { typeof(GlobalChunkCoordinate), typeof(IslandModel).MakeByRefType() }, typeof(bool)), nameof(TryGetOccupiedIsland));
        return body;

        void Replace(System.Reflection.MethodInfo original, string name)
        {
            var calls = body.Where(op => op.Calls(original)).ToArray();
            if (calls.Length != 1)
                throw new InvalidOperationException($"找不到建筑放置检查中的 {name} 调用。");
            calls[0].opcode = OpCodes.Call;
            calls[0].operand = PatchGuard.RequireOwnedHook(typeof(BuildingEditOverhead), name);
        }
    }

    private static void BeginPlacement(ActionModifyBuildings __instance, IInteractionMode __0, out PlacementChecks? __state)
    {
        __state = _placement;
        _placement = __0.GetType() == typeof(BaseMapInteractionMode) && __instance.Map.GetType() == typeof(MapModel) &&
            (__instance.Data.Place.Count >= 16 || __instance.Data.Delete.Count >= MinimumBulkDeletion) ? new(__instance.Map) : null;
    }

    private static void EndPlacement(PlacementChecks? __state) => _placement = __state;

    private static IEnumerable<CodeInstruction> SkipPlacementValidation(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var body = instructions.ToList();
        var scratch = PatchGuard.RequireMethod(typeof(ScopedHashSet<GlobalTileCoordinate>), "Get", Type.EmptyTypes,
            typeof(ScopedHashSet<GlobalTileCoordinate>));
        int placement = body.FindIndex(op => op.Calls(scratch));
        if (placement < 1 || body[placement].blocks.Count != 0 ||
            (body[placement - 1].opcode != OpCodes.Blt && body[placement - 1].opcode != OpCodes.Blt_S))
            throw new InvalidOperationException("找不到建筑拆除检查后开始验证放置的位置。");
        var begin = body[placement];
        var hasPlacement = generator.DefineLabel();
        var loadAction = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(begin);
        begin.labels.Add(hasPlacement);
        body.InsertRange(placement, new[]
        {
            loadAction,
            new CodeInstruction(OpCodes.Call, PatchGuard.RequireOwnedHook(typeof(BuildingEditOverhead), nameof(HasPlacements))),
            new CodeInstruction(OpCodes.Brtrue, hasPlacement),
            new CodeInstruction(OpCodes.Ldc_I4_1),
            new CodeInstruction(OpCodes.Ret),
        });
        return body;
    }

    private static bool HasPlacements(ActionModifyBuildings action) => action.Data.Place.Count != 0;

    private static bool CheckForcedDeletion(ActionModifyBuildings __instance, DeleteBuildingPayload __0, ref bool __result)
    {
        if (!__0.ForceAllowDelete || _placement == null || __instance.Data.Place.Count != 0 ||
            __instance.Map is not MapModel map || map.GetType() != typeof(MapModel) || map.Layout.GetType() != typeof(MapLayout))
            return true;
        __result = _map(map).TryGetBuilding(in __0.BuildingId, out _);
        return false;
    }

    private static IEnumerable<CodeInstruction> ReuseDeletePermission(IEnumerable<CodeInstruction> instructions) =>
        ReplaceCall(instructions, PatchGuard.RequireMethod(typeof(BaseMapInteractionMode), nameof(BaseMapInteractionMode.AllowBuildingDelete),
            new[] { typeof(Player), typeof(BuildingDefinitionGroupId), typeof(IslandDefinitionId) }, typeof(bool)), nameof(AllowDelete));

    private static IEnumerable<CodeInstruction> DeleteBulkById(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var body = instructions.ToList();
        var action = typeof(ActionModifyBuildings);
        var reverse = PatchGuard.RequireMethod(action, "CreateReversePlacement",
            new[] { typeof(IReadOnlyList<DeleteBuildingPayload>) }, typeof(List<PlaceBuildingPayload>));
        var list = PatchGuard.RequireConstructor(typeof(List<DeleteBuildingPayload>), Type.EmptyTypes);
        var selection = PatchGuard.RequireMethod(typeof(ISelection<BuildingModel>), nameof(ISelection<BuildingModel>.Remove),
            new[] { typeof(IEnumerable<BuildingModel>) }, typeof(int));
        int afterUndo = body.FindIndex(op => op.Calls(reverse)) + 2;
        int afterDelete = body.FindIndex(op => op.opcode == OpCodes.Newobj && Equals(op.operand, list));
        int remove = body.FindIndex(op => op.Calls(selection));
        if (afterUndo < 2 || afterDelete <= afterUndo || remove <= afterDelete || body[afterUndo - 1].opcode != OpCodes.Stloc_2 ||
            body[afterUndo].opcode != OpCodes.Ldarg_0 || body[afterUndo].labels.Count != 0 || body[afterUndo].blocks.Count != 0 ||
            body[afterDelete].blocks.Count != 0 || !body[remove - 1].IsLdloc() || body.Count(op => op.Calls(selection)) != 1)
            throw new InvalidOperationException("找不到建筑拆除循环或更新选区的调用。");

        var bulk = generator.DeclareLocal(typeof(bool));
        var removed = generator.DefineLabel();
        body[afterDelete].labels.Add(removed);
        var removeSelection = body[remove];
        body.InsertRange(remove, new[] { new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(removeSelection), new CodeInstruction(OpCodes.Ldloc, bulk) });
        removeSelection.opcode = OpCodes.Call;
        removeSelection.operand = PatchGuard.RequireOwnedHook(typeof(BuildingEditOverhead), nameof(RemoveSelected));
        body.InsertRange(afterUndo, new[]
        {
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Call, PatchGuard.RequireOwnedHook(typeof(BuildingEditOverhead), nameof(TryDeleteBulk))),
            new CodeInstruction(OpCodes.Dup),
            new CodeInstruction(OpCodes.Stloc, bulk),
            new CodeInstruction(OpCodes.Brtrue, removed),
        });
        return body;
    }

    private static IEnumerable<CodeInstruction> ReplaceCall(IEnumerable<CodeInstruction> instructions, MethodInfo original, string replacement)
    {
        var body = instructions.ToList();
        var calls = body.Where(op => op.Calls(original)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException($"找不到建筑操作中的 {original.Name} 调用。");
        calls[0].opcode = OpCodes.Call;
        calls[0].operand = PatchGuard.RequireOwnedHook(typeof(BuildingEditOverhead), replacement);
        return body;
    }

    private static bool TryDeleteBulk(ActionModifyBuildings action)
    {
        if (action.Data.Delete.Count < MinimumBulkDeletion || action.Data.Place.Count != 0 ||
            action.GetType() != typeof(ActionModifyBuildings) || action.Map.GetType() != typeof(MapModel) ||
            action.Map.Layout.GetType() != typeof(MapLayout))
            return false;

#pragma warning disable CS0618
        var interaction = StaticGameCoreAccessor.G.LocalPlayer.InteractionState;
#pragma warning restore CS0618
        if (interaction.GetType() != typeof(PlayerInteractionStateManager) ||
            interaction.BuildingSelection.GetType() != typeof(Selection<BuildingModel>))
            return false;

        foreach (var item in action.Data.Delete)
        {
            try
            {
                action.Map.DeleteBuilding(in item.BuildingId);
            }
            catch (ArgumentException error) when (error.ParamName == "buildingId")
            {
                throw new InvalidOperationException($"Could not find building {item.BuildingId} for deletion.", error);
            }
        }
        return true;
    }

    private static int RemoveSelected(ISelection<BuildingModel> selection, ScopedList<BuildingModel> removed, ActionModifyBuildings action, bool bulk)
    {
        if (selection.GetType() != typeof(Selection<BuildingModel>))
            return selection.Remove(removed);
        if (selection.Count == 0)
            return 0;
        if (bulk)
        {
            if (selection.Count <= action.Data.Delete.Count)
            {
                var selected = new Dictionary<BuildingId, BuildingModel>(selection.Count);
                foreach (var building in selection)
                    selected.Add(building.Id, building);
                foreach (var item in action.Data.Delete)
                    if (selected.TryGetValue(item.BuildingId, out var building))
                        removed.Add(building);
            }
            else
            {
                var deleted = new HashSet<BuildingId>(action.Data.Delete.Select(item => item.BuildingId));
                foreach (var building in selection)
                    if (deleted.Contains(building.Id))
                        removed.Add(building);
            }
        }
        return removed.Count == 0 ? 0 : selection.Remove(removed);
    }

    private static bool AllowDelete(BaseMapInteractionMode mode, Player player, BuildingDefinitionGroupId group, IslandDefinitionId island)
    {
        if (_placement is not { } checks || mode.GetType() != typeof(BaseMapInteractionMode))
            return mode.AllowBuildingDelete(player, group, island);
        var key = (player, group, island);
        if (!checks.AllowedDelete.TryGetValue(key, out bool allowed))
            checks.AllowedDelete.Add(key, allowed = mode.AllowBuildingDelete(player, group, island));
        return allowed;
    }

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
        internal readonly Dictionary<(Player, BuildingDefinitionGroupId, IslandDefinitionId), bool> AllowedDelete = new();
        internal readonly Dictionary<Player, short> MaxLayers = new();
        internal readonly Dictionary<GlobalChunkCoordinate, (bool HasBuildings, IslandModel Island)> Occupancy = new();

        internal PlacementChecks(IMapModel map) => Map = map;
    }

    internal static bool IsEmptyUndoState(byte[]? state) => ReferenceEquals(state, EmptyStateBlob);

    private static bool PrepareBulkUndo(ActionModifyBuildings __instance, IReadOnlyList<DeleteBuildingPayload> __0, ref List<PlaceBuildingPayload> __result)
    {
        if (__0.Count < MinimumBulkDeletion || __instance.GetType() != typeof(ActionModifyBuildings) ||
            __instance.Map.GetType() != typeof(MapModel))
            return true;

        var entries = new List<PlaceBuildingPayload>(__0.Count);
        using var stream = new MemoryStream();
#pragma warning disable CS0618
        var visitor = new BinarySerializationVisitor(true, false, GameVersionEnvironment.CurrentVersion, stream,
            StaticGameCoreAccessor.G.DataSerializers, UndoLogger(null));
#pragma warning restore CS0618
        foreach (var item in __0)
        {
            if (!__instance.Map.TryGetBuilding(in item.BuildingId, out var building))
                throw new InvalidOperationException($"Could not find building {item.BuildingId} for deletion.");
            var state = SerializeUndoState(building, stream, visitor);
            entries.Add(new PlaceBuildingPayload(building, state, visitor.Version, forceAllowPlace: true));
        }
        __result = entries;
        return false;
    }

    internal static byte[] SerializeUndoState(BuildingModel building, MemoryStream stream, BinarySerializationVisitor visitor)
    {
        if (building.State.As<ISimulationState>() == null)
            return EmptyStateBlob;
        building.State.Sync(visitor);
        var state = ReadUndoData(stream);
        stream.SetLength(0);
        return state;
    }

    private static bool RestoreNonEmptyState(BuildingModel __0, PlaceBuildingPayload __1) =>
        !ReferenceEquals(__1.SerializedState, EmptyStateBlob) || __0.State.As<ISimulationState>() != null;

    private static IEnumerable<CodeInstruction> ShareEmptyState(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var toArray = PatchGuard.RequireMethod(typeof(MemoryStream), nameof(MemoryStream.ToArray), Type.EmptyTypes, typeof(byte[]));
        var calls = body.Where(op => op.Calls(toArray)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("找不到建筑撤销数据的缓冲区读取调用。");
        calls[0].opcode = OpCodes.Call;
        calls[0].operand = PatchGuard.RequireOwnedHook(typeof(BuildingEditOverhead), nameof(ReadUndoData));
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
        var create = PatchGuard.RequireConstructor(typeof(UnityLogger), new[] { typeof(Core.Logging.ILoggerConfiguration) });
        var matches = body.Where(op => op.opcode == OpCodes.Newobj && Equals(op.operand, create)).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("找不到还原建筑状态的日志对象。");
        matches[0].opcode = OpCodes.Call;
        matches[0].operand = PatchGuard.RequireOwnedHook(typeof(BuildingEditOverhead), nameof(UndoLogger));
        return body;
    }

    private static UnityLogger UndoLogger(Core.Logging.ILoggerConfiguration? configuration) =>
        configuration == null ? _undoLogger ??= new UnityLogger() : new UnityLogger(configuration);

    private static SimulationStateContainer? CreateStateForRequirements(IBuildingDefinitionGroup group) =>
        group.PlacementRequirements.Count == 0 ? null : new SimulationStateContainer();
}
