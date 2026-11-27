using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using Core.Collections;
using Core.Collections.Scoped;
using Core.Logging;
using Game.Core;
using Game.Core.Blueprint;
using Game.Core.Blueprints;
using Game.Core.Coordinates;
using Game.Core.Serialization;
using HarmonyLib;

namespace Shapez2Performance;

internal static class PlatformActionOverhead
{
    internal const string DisableArgument = "--mlj-perf-original-platform-action-overhead";
    private static AccessTools.FieldRef<MapModel, Map> _map = null!;
    private static Func<PlayerAction, PlayerAction, IInteractionMode, bool> _executeChild = null!;
    private delegate bool PlaceBuilding(ActionModifyBuildings action, PlaceBuildingPayload payload, out BuildingId id);
    private static PlaceBuilding _placeBuilding = null!;
    [ThreadStatic] private static ActionModifyBuildings? _placementChild;
    [ThreadStatic] private static int _islandRevision;

    internal static void Install(Harmony harmony)
    {
        var island = typeof(ActionModifyIsland);
        var building = typeof(ActionModifyBuildings);
        var patch = typeof(PlatformActionOverhead);
        _map = AccessTools.FieldRefAccess<MapModel, Map>("Map");
        _executeChild = AccessTools.MethodDelegate<Func<PlayerAction, PlayerAction, IInteractionMode, bool>>(
            AccessTools.DeclaredMethod(typeof(PlayerAction), "ExecuteChildAction"));
        _placeBuilding = AccessTools.MethodDelegate<PlaceBuilding>(AccessTools.DeclaredMethod(building, "TryPlaceBuilding"));
        harmony.Patch(AccessTools.DeclaredMethod(island, "TryPlaceBuildings"),
            transpiler: new HarmonyMethod(patch, nameof(TrackPlacementChild)));
        harmony.Patch(AccessTools.DeclaredMethod(building, "ExecuteInternal"),
            transpiler: new HarmonyMethod(patch, nameof(SkipChildUndo)) { priority = Priority.Last });
        harmony.Patch(AccessTools.DeclaredMethod(island, "PreparePlacePayloadWithIslandIdAndRemoveData"),
            prefix: new HarmonyMethod(patch, nameof(PreparePlacement)));
        harmony.Patch(AccessTools.DeclaredMethod(island, "ExecuteDelete"),
            prefix: new HarmonyMethod(patch, nameof(DeletePlatforms)) { priority = Priority.Last });
        var movedIsland = new HarmonyMethod(patch, nameof(InvalidateIslandOrigin));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Map), nameof(Map.CreateIsland),
            new[] { typeof(IIslandDefinition), typeof(GlobalChunkTransform), typeof(IslandId), typeof(IIslandConfiguration) }), prefix: movedIsland);
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Map), nameof(Map.DeleteIsland)), prefix: movedIsland);
    }

    private static bool UsesStockMap(IMapModel map) => map.GetType() == typeof(MapModel) && map.Layout.GetType() == typeof(MapLayout);

    private static IEnumerable<CodeInstruction> TrackPlacementChild(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var call = AccessTools.DeclaredMethod(typeof(PlayerAction), "ExecuteChildAction");
        var matches = body.Where(op => op.Calls(call)).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("找不到平台建筑子动作的执行调用。");
        matches[0].opcode = OpCodes.Call;
        matches[0].operand = AccessTools.DeclaredMethod(typeof(PlatformActionOverhead), nameof(ExecutePlacementChild));
        return body;
    }

    private static bool ExecutePlacementChild(PlayerAction parent, PlayerAction action, IInteractionMode mode)
    {
        var previous = _placementChild;
        _placementChild = parent.GetType() == typeof(ActionModifyIsland) && UsesStockMap(parent.Map) &&
            ReferenceEquals(parent.Map, action.Map) && action.GetType() == typeof(ActionModifyBuildings)
            ? (ActionModifyBuildings)action : null;
        try
        {
            return _executeChild(parent, action, mode);
        }
        finally
        {
            _placementChild = previous;
        }
    }

    private static IEnumerable<CodeInstruction> SkipChildUndo(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var body = instructions.ToList();
        if (body.Count == 0 || !body[0].IsLdarg(0) || body[0].blocks.Count != 0)
            throw new InvalidOperationException("找不到建筑动作进入批次前的入口。");
        var original = generator.DefineLabel();
        body[0].labels.Add(original);
        body.InsertRange(0, new[]
        {
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Ldarg_2),
            new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(PlatformActionOverhead), nameof(PlaceChildBuildings))),
            new CodeInstruction(OpCodes.Brfalse, original),
            new CodeInstruction(OpCodes.Ret),
        });
        return body;
    }

    private static bool PlaceChildBuildings(ActionModifyBuildings action, ref IPlayerAction? reverse)
    {
        if (!ReferenceEquals(action, _placementChild) || action.Data.Delete.Count != 0 ||
            action.Data.BlueprintCurrencyModification != BlueprintCurrency.Zero)
            return false;

        // 平台动作持有撤销数据，等批次提交后再恢复原始建筑状态。
        var map = _map((MapModel)action.Map);
        var island = new IslandOrigin();
        using (action.Map.StartBunchEdit())
            foreach (var payload in action.Data.Place)
                PlaceOnPlatform(action, map, in payload, ref island);
        reverse = null;
        return true;
    }

    private static void PlaceOnPlatform(ActionModifyBuildings action, Map map, in PlaceBuildingPayload payload, ref IslandOrigin island)
    {
        // 常规建筑占据原点格，可省去 MapModel 创建后再次构造模型的查询。
        if (payload.Definition is not BuildingDefinition definition || !MapBuildingModels.HasOrigin(definition) ||
            !island.TryGet(map, in payload.IslandId))
        {
            _placeBuilding(action, payload, out _);
            return;
        }

        var transform = payload.Transform_I.ToGlobal(in island.Position);
        try
        {
            if (payload.BuildingId is { } id)
                map.CreateBuilding(definition, in transform, in id, payload.Configuration);
            else
                map.CreateBuilding(definition, in transform, payload.Configuration);
        }
        catch (MapCannotCreateBuildingException exception)
        {
            Core.DebugLogger.Error?.LogException(exception);
        }
    }

    private static void InvalidateIslandOrigin() => _islandRevision++;

    private struct IslandOrigin
    {
        internal GlobalChunkCoordinate Position;
        private IslandId? _id;
        private int _revision;

        internal bool TryGet(Map map, in IslandId id)
        {
            if (_revision == _islandRevision && _id == id)
                return true;
            if (!map.TryGetIsland(in id, out var island))
                return false;
            _id = id;
            _revision = _islandRevision;
            Position = island.Transform.Position;
            return true;
        }
    }

    private static bool PreparePlacement(IEnumerable<PlaceBuildingPayload> __0, IslandId __1, ref List<PlaceBuildingPayload> __result)
    {
        if (__0 is not IReadOnlyCollection<PlaceBuildingPayload> source)
            return true;
        if (source is List<PlaceBuildingPayload> list && CanReuse(list, __1))
            __result = list;
        else
        {
            __result = new List<PlaceBuildingPayload>(source.Count);
            foreach (var item in source)
                __result.Add(new PlaceBuildingPayload(__1, item.Definition, item.Configuration, in item.Transform_I, item.ForceAllowPlace));
        }
        return false;
    }

    private static bool CanReuse(List<PlaceBuildingPayload> source, IslandId island)
    {
        foreach (var item in source)
            if (item.IslandId != island || item.BuildingId.HasValue || item.SerializedState != null || item.AdditionalDataSavegameVersion != default)
                return false;
        return true;
    }

    private static bool DeletePlatforms(ActionModifyIsland __instance, ILogger __0, List<ActionModifyIsland.PlacePayload> __1)
    {
        var map = __instance.Map;
        var data = __instance.Data;
        if (data.Delete.Count == 0 || __instance.GetType() != typeof(ActionModifyIsland) || !UsesStockMap(map))
            return true;
#pragma warning disable CS0618
        var session = StaticGameCoreAccessor.G;
#pragma warning restore CS0618
        var interaction = session.LocalPlayer.InteractionState;
        if (interaction.GetType() != typeof(PlayerInteractionStateManager) ||
            interaction.BuildingSelection.GetType() != typeof(Selection<BuildingModel>) ||
            interaction.IslandSelection.GetType() != typeof(Selection<IslandModel>))
            return true;

        using var islands = ScopedList<IslandModel>.Get(data.Delete.Count);
        var rawMap = _map((MapModel)map);
        using var buildingIds = ScopedList<BuildingId>.Get();
        using var stream = new MemoryStream();
        var visitor = new BinarySerializationVisitor(true, false, GameVersionEnvironment.CurrentVersion, stream, session.DataSerializers, __0);
        int refundedBuildings = 0;
        foreach (var target in data.Delete)
        {
            if (!map.TryGetIsland(target.IslandId, out var island))
                throw new InvalidOperationException("Cannot find island to delete by id");

            islands.Add(island);
            rawMap.GetIslandBuildings(island.Id, buildingIds);
            var undo = new List<PlaceBuildingPayload>(buildingIds.Count);
            foreach (var id in buildingIds)
            {
                var building = rawMap.TryGetBuilding(in id, out var instance) &&
                    instance.Definition is BuildingDefinition definition && MapBuildingModels.HasOrigin(definition)
                    ? new BuildingModel(in id, new BuildingInstanceModel(instance, island.Instance), island)
                    : ((MapModel)map).GetBuilding(id);
                if (data.RefundDeletionBlueprintCost && building.DefinitionGroup().PlayerBuildable)
                    refundedBuildings++;
                var state = BuildingEditOverhead.SerializeUndoState(building, stream, visitor);
                undo.Add(new PlaceBuildingPayload(building, state, visitor.Version, forceAllowPlace: true));
            }
            buildingIds.Clear();
            __1.Add(new ActionModifyIsland.PlacePayload(island, undo));
        }
        using (map.StartBunchEdit())
            foreach (var island in islands)
                map.DeleteIsland(island.Id);

        if (data.RefundDeletionBlueprintCost)
        {
            var amount = BuildingBlueprintCostExtensions.ComputeCost(refundedBuildings, session.Mode.Parameters.DifficultyParameters);
            session.Research.BlueprintCurrencyManager.AddBlueprintCurrency(amount);
        }
        if (interaction.IslandSelection.Count != 0)
            interaction.IslandSelection.Remove(islands);
        RemoveSelectedBuildings(interaction.BuildingSelection, __1);
        return false;
    }

    private static void RemoveSelectedBuildings(ISelection<BuildingModel> selection, List<ActionModifyIsland.PlacePayload> removedIslands)
    {
        if (selection.Count == 0)
            return;
        var selected = new Dictionary<BuildingId, BuildingModel>(selection.Count);
        foreach (var building in selection)
            selected.Add(building.Id, building);
        using var removed = ScopedList<BuildingModel>.Get();
        foreach (var island in removedIslands)
        {
            foreach (var building in island.PlaceBuildings)
                if (building.BuildingId is { } buildingId && selected.TryGetValue(buildingId, out var model))
                    removed.Add(model);
        }
        if (removed.Count != 0)
            selection.Remove(removed);
    }
}
