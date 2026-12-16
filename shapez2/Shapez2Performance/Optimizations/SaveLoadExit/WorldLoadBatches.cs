using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Events;
using Game.Core.BunchEditing;
using Game.Core.Map.Simulation;
using Game.Core.Coordinates;
using Game.Core.Serialization;
using Game.Interaction.EntitiesPlacement;
using HarmonyLib;

namespace Shapez2Performance;

internal static class WorldLoadBatches
{
    internal const string DisableArgument = "--mlj-perf-original-load-batches";
    internal const string RestoreModelDisableArgument = "--mlj-perf-original-restore-building-models";
    private const int GroupSize = 16;
    private static readonly HashSet<IConnectableSimulation> NoNotifications = new();
    private const string RevealingType = "Simulator+StepByStepRevealingMapLayout, Game.Core.Map.Simulation";
    [ThreadStatic] private static RestoreBatch? _restore;
    [ThreadStatic] private static PredictionBatch? _prediction;
    private static Action<Simulator> _start = null!;
    private static Action<Simulator> _finish = null!;
    private static AccessTools.FieldRef<MapModel, Map> _map = null!;

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(WorldLoadBatches);
        Type simulator = typeof(Simulator);
        MethodInfo initialize = PatchGuard.RequireMethod(simulator, "InitializeSystemsWithLayoutContent",
            new[] { typeof(IReadOnlyMapLayout) }, typeof(void));
        MethodInfo start = PatchGuard.RequireMethod(simulator, "StartBunchEdit", Type.EmptyTypes, typeof(void));
        MethodInfo finish = PatchGuard.RequireMethod(simulator, "FinishBunchEdit", Type.EmptyTypes, typeof(void));
        MethodInfo restoreLayout = PatchGuard.RequireMethod(typeof(MapSerializer), "<Deserialize_NEW>b__19_0",
            new[] { typeof(BinaryStringLUTSerializationVisitor) }, typeof(void));
        MethodInfo restoreBuildings = PatchGuard.RequireMethod(typeof(IslandLayoutSerializer), "DeserializeBuildings",
            new[] { typeof(ISerializationVisitor), typeof(IMapModel), typeof(IslandModel) }, typeof(void));
        ConstructorInfo revealing = PatchGuard.RequireConstructor(PatchGuard.RequireType(RevealingType),
            new[] { typeof(IReadOnlyMapLayout) });
        _start = AccessTools.MethodDelegate<Action<Simulator>>(PatchGuard.RequireBody(start, "StartBunchEdit"));
        _finish = AccessTools.MethodDelegate<Action<Simulator>>(
            PatchGuard.RequireBody(finish, "FinishBunchEdit", "FinalizeBunchEditMode"));

        var finalize = PatchGuard.RequireMethod(simulator, "FinalizeBunchEditMode", Type.EmptyTypes, typeof(void));
        batch.Patch(PatchGuard.RequireBody(finalize, "StartBunchEdit", "OnSimulationCreated", "InvokeSafe", "Clear"),
            transpiler: new HarmonyMethod(patch, nameof(SkipUnobservedNotifications)));
        batch.Patch(PatchGuard.RequireBody(revealing, "get_Buildings", "get_Islands"),
            transpiler: new HarmonyMethod(patch, nameof(ReusePredictionBuildings)));
        batch.Patch(PatchGuard.RequireBody(initialize, "StartBunchEdit", "FinishBunchEdit", "RevealIsland", "RevealBuilding"),
            prefix: new HarmonyMethod(patch, nameof(BeginPrediction)),
            transpiler: new HarmonyMethod(patch, nameof(GroupPredictionChunks)),
            finalizer: new HarmonyMethod(patch, nameof(EndPrediction)));
        batch.Patch(PatchGuard.RequireBody(restoreLayout, "Deserialize", "ReadInt_4"),
            prefix: new HarmonyMethod(patch, nameof(BeginRestore)),
            finalizer: new HarmonyMethod(patch, nameof(EndRestore)));
        batch.Patch(PatchGuard.RequireBody(restoreBuildings, "StartBunchEdit", "DeserializeBuilding"),
            prefix: new HarmonyMethod(patch, nameof(BeginPlatform)));
    }

    private static IEnumerable<CodeInstruction> SkipUnobservedNotifications(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var pending = PatchGuard.RequireField(typeof(Simulator), "SimulationsCreatedDuringBunchEditMode", typeof(HashSet<IConnectableSimulation>));
        var created = PatchGuard.RequireField(typeof(Simulator), "OnSimulationCreated", typeof(MultiRegisterEvent<ILocalizedSimulation>));
        int[] reads = Enumerable.Range(0, body.Count).Where(i => body[i].LoadsField(pending)).ToArray();
        int notify = body.FindIndex(op => op.LoadsField(created));
        if (reads.Length != 3 || reads[1] >= notify || notify >= reads[2] || reads[2] + 1 >= body.Count ||
            body[reads[1] + 1].operand is not MethodInfo { Name: "GetEnumerator" } ||
            body[reads[2] + 1].operand is not MethodInfo { Name: "Clear" })
            throw new InvalidOperationException("模拟对象的登记、通知或清空顺序已改变。");

        // 保留第一次遍历的入图顺序和最后的 Clear，仅替换第二次遍历的通知来源。
        body.InsertRange(reads[1] + 1, new[]
        {
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Ldfld, created),
            new CodeInstruction(OpCodes.Call, PatchGuard.RequireOwnedHook(typeof(WorldLoadBatches), nameof(NotificationSource))),
        });
        return body;
    }

    private static HashSet<IConnectableSimulation> NotificationSource(HashSet<IConnectableSimulation> pending,
        MultiRegisterEvent<ILocalizedSimulation> created) =>
        (_restore != null || _prediction != null) && created.RegisterCount == 0 ? NoNotifications : pending;

    internal static void InstallRestorePlacement(PatchBatch batch)
    {
        _map = AccessTools.FieldRefAccess<MapModel, Map>(
            PatchGuard.RequireField(typeof(MapModel), "Map", typeof(Map)));
        MethodInfo deserialize = PatchGuard.RequireMethod(typeof(IslandLayoutSerializer), "DeserializeBuilding",
            new[] { typeof(ISerializationVisitor), typeof(IMapModel), typeof(BuildingDefinitionId), typeof(GlobalTileTransform) },
            typeof(void));
        MethodInfo restoreState = PatchGuard.RequireMethod(typeof(MapSerializer), "<Deserialize_NEW>b__19_1",
            new[] { typeof(BinaryStringLUTSerializationVisitor) }, typeof(void));

        batch.Patch(PatchGuard.RequireBody(deserialize, "CreateBuilding", "TryGetBuilding"),
            transpiler: new HarmonyMethod(typeof(WorldLoadBatches), nameof(OmitUnusedBuildingModel)));
        batch.Patch(PatchGuard.RequireBody(restoreState, "TryGetBuilding", "ReadBlob", "SkipBlob"),
            transpiler: new HarmonyMethod(typeof(WorldLoadBatches), nameof(RestoreStateWithoutBuildingModel)));
    }

    internal static bool IsRestoring(MapModel model) => ReferenceEquals(_restore?.Map, model);

    private static IEnumerable<CodeInstruction> OmitUnusedBuildingModel(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo create = PatchGuard.RequireMethod(typeof(IMapModel), nameof(IMapModel.CreateBuilding),
            new[] { typeof(IBuildingDefinition), typeof(GlobalTileTransform).MakeByRefType(), typeof(IBuildingConfiguration) },
            typeof(BuildingModel));
        MethodInfo restore = PatchGuard.RequireMethod(typeof(WorldLoadBatches), nameof(RestoreBuilding),
            new[] { typeof(IMapModel), typeof(IBuildingDefinition), typeof(GlobalTileTransform).MakeByRefType(),
                typeof(IBuildingConfiguration) }, typeof(void));
        int index = body.FindIndex(op => op.Calls(create));
        if (index < 0 || index + 1 >= body.Count || body[index + 1].opcode != OpCodes.Pop ||
            body.FindLastIndex(op => op.Calls(create)) != index)
            throw new InvalidOperationException("存档恢复建筑的创建调用已改变。");

        body[index].opcode = OpCodes.Call;
        body[index].operand = restore;
        body[index + 1].opcode = OpCodes.Nop;
        return body;
    }

    private static void RestoreBuilding(IMapModel model, IBuildingDefinition definition,
        in GlobalTileTransform transform, IBuildingConfiguration configuration)
    {
        // The loader discards the model returned by CreateBuilding. The underlying map still sends the normal notifications.
        if (model.GetType() == typeof(MapModel) && _map((MapModel)model) is { } map && map.Layout.GetType() == typeof(MapLayout))
            map.CreateBuilding(definition, in transform, configuration);
        else
            model.CreateBuilding(definition, in transform, configuration);
    }

    private static IEnumerable<CodeInstruction> RestoreStateWithoutBuildingModel(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo lookup = PatchGuard.RequireMethod(typeof(IBuildingModelAccessor), nameof(IBuildingModelAccessor.TryGetBuilding),
            new[] { typeof(GlobalTileCoordinate), typeof(BuildingModel).MakeByRefType() }, typeof(bool));
        MethodInfo read = PatchGuard.RequireMethod(typeof(BinarySerializationVisitor), nameof(BinarySerializationVisitor.ReadBlob),
            new[] { typeof(Action<ISerializationVisitor>) }, typeof(void));
        MethodInfo restore = PatchGuard.RequireMethod(typeof(WorldLoadBatches), nameof(RestoreBuildingState),
            new[] { typeof(IMapModel), typeof(GlobalTileCoordinate), typeof(BuildingDefinitionId),
                typeof(BinaryStringLUTSerializationVisitor) }, typeof(void));
        int at = body.FindIndex(op => op.Calls(lookup));
        int end = at < 0 ? -1 : body.FindIndex(at, op => op.Calls(read));
        // Keep the loop and the two deserialized locals. Replace just the building lookup and blob read/skip.
        if (at < 5 || end != at + 28 || body.FindLastIndex(op => op.Calls(lookup)) != at ||
            body[at - 4].opcode != OpCodes.Ldarg_0 || body[at - 3].operand is not FieldInfo field ||
            field.DeclaringType != typeof(MapSerializer) || field.Name != "Map" ||
            !body[at - 2].IsLdloc() || (body[at - 1].opcode != OpCodes.Ldloca && body[at - 1].opcode != OpCodes.Ldloca_S) ||
            !body[at + 8].IsLdloc() || !body[at + 17].IsLdloc() ||
            !Equals(body[at + 17].operand, body[at - 2].operand))
            throw new InvalidOperationException("存档建筑状态的读取步骤已改变。");

        var definition = new CodeInstruction(body[at + 8].opcode, body[at + 8].operand);
        body.RemoveRange(at - 1, end - at + 2);
        body.InsertRange(at - 1, new[]
        {
            definition, new CodeInstruction(OpCodes.Ldarg_1),
            new CodeInstruction(OpCodes.Call, restore),
        });
        return body;
    }

    private static void RestoreBuildingState(IMapModel model, GlobalTileCoordinate position, BuildingDefinitionId definition,
        BinaryStringLUTSerializationVisitor visitor)
    {
        if (model.GetType() == typeof(MapModel) && _map((MapModel)model).Layout is { } layout && layout.GetType() == typeof(MapLayout))
        {
            if (layout.TryGetBuilding(in position, out var instance) && instance.Definition.Id == definition && instance.Transform.Position == position)
            {
                visitor.ReadBlob(instance.State.Sync);
                return;
            }
        }
        else if (model.TryGetBuilding(position, out var building) && building.Definition.Id == definition && building.Transform.Position == position)
        {
            visitor.ReadBlob(building.State.Sync);
            return;
        }
        visitor.SkipBlob();
    }

    private static void BeginRestore(IMapModel ___Map, out RestoreBatch? __state)
    {
        __state = _restore;
        _restore = new RestoreBatch(___Map);
    }

    private static void BeginPlatform(IMapModel __1)
    {
        if (_restore is { } batch && ReferenceEquals(batch.Map, __1))
            batch.BeginPlatform();
    }

    private static void EndRestore(RestoreBatch? __state)
    {
        RestoreBatch? batch = _restore;
        _restore = __state;
        batch?.Flush();
    }

    private static void BeginPrediction(Simulator __instance, IReadOnlyMapLayout __0, out PredictionBatch? __state)
    {
        __state = _prediction;
        _prediction = __0.GetType() == typeof(LazyEventMapLayout) ? new PredictionBatch(__instance, __0) : null;
    }

    private static void EndPrediction(PredictionBatch? __state, Exception? __exception)
    {
        PredictionBatch? batch = _prediction;
        _prediction = __state;
        if (__exception == null && batch is { Chunks: > 0 })
            _finish(batch.Simulator);
    }

    private static IEnumerable<CodeInstruction> GroupPredictionChunks(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo start = PatchGuard.RequireMethod(typeof(Simulator), "StartBunchEdit", Type.EmptyTypes, typeof(void));
        MethodInfo finish = PatchGuard.RequireMethod(typeof(Simulator), "FinishBunchEdit", Type.EmptyTypes, typeof(void));
        MethodInfo beginChunk = PatchGuard.RequireMethod(typeof(WorldLoadBatches), nameof(BeginChunk),
            new[] { typeof(Simulator) }, typeof(void));
        MethodInfo endChunk = PatchGuard.RequireMethod(typeof(WorldLoadBatches), nameof(EndChunk),
            new[] { typeof(Simulator) }, typeof(void));
        var starts = body.Where(op => op.Calls(start)).ToArray();
        var finishes = body.Where(op => op.Calls(finish)).ToArray();
        if (starts.Length != 2 || finishes.Length != 2)
            throw new InvalidOperationException("模拟器初始化中的平台和建筑批次结构已改变。");
        starts[1].opcode = OpCodes.Call;
        starts[1].operand = beginChunk;
        finishes[1].opcode = OpCodes.Call;
        finishes[1].operand = endChunk;
        return ReusePredictionBuildings(body);
    }

    private static IEnumerable<CodeInstruction> ReusePredictionBuildings(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo getter = PatchGuard.RequireMethod(typeof(IReadOnlyMapLayout), "get_Buildings", Type.EmptyTypes,
            typeof(IEnumerable<BuildingInstance>));
        MethodInfo reuse = PatchGuard.RequireMethod(typeof(WorldLoadBatches), nameof(GetPredictionBuildings),
            new[] { typeof(IReadOnlyMapLayout) }, typeof(IEnumerable<BuildingInstance>));
        var sites = body.Where(op => op.Calls(getter)).ToArray();
        if (sites.Length != 1)
            throw new InvalidOperationException("找不到预测初始化的建筑列表。");
        sites[0].opcode = OpCodes.Call;
        sites[0].operand = reuse;
        return body;
    }

    private static IEnumerable<BuildingInstance> GetPredictionBuildings(IReadOnlyMapLayout layout)
    {
        if (_prediction is not { } batch || !ReferenceEquals(batch.Layout, layout))
            return layout.Buildings;
        if (PredictionBuildingReveal.UsesChunkReveal(layout))
            return PredictionLayoutCopy.InitialBuildings((LazyEventMapLayout)layout);

        // BuildingCount also enumerates Distinct on this layout. Retain the first enumeration until the grouping pass.
        if (batch.Buildings == null)
            return batch.Buildings = layout.Buildings.ToList();
        var buildings = batch.Buildings;
        batch.Buildings = null;
        return buildings;
    }

    private static void BeginChunk(Simulator simulator)
    {
        if (_prediction is not { } batch || !ReferenceEquals(batch.Simulator, simulator) || batch.Chunks == 0)
            _start(simulator);
    }

    private static void EndChunk(Simulator simulator)
    {
        if (_prediction is not { } batch || !ReferenceEquals(batch.Simulator, simulator))
            _finish(simulator);
        else if (++batch.Chunks == GroupSize)
        {
            batch.Chunks = 0;
            _finish(simulator);
        }
    }

    private sealed class PredictionBatch
    {
        internal readonly Simulator Simulator;
        internal readonly IReadOnlyMapLayout Layout;
        internal List<BuildingInstance>? Buildings;
        internal int Chunks;

        internal PredictionBatch(Simulator simulator, IReadOnlyMapLayout layout)
        {
            Simulator = simulator;
            Layout = layout;
        }
    }

    private sealed class RestoreBatch
    {
        internal readonly IMapModel Map;
        private BunchEditScope _scope;
        private int _platforms;

        internal RestoreBatch(IMapModel map) => Map = map;

        internal void BeginPlatform()
        {
            if (_platforms == GroupSize)
                Flush();
            if (_platforms == 0)
                _scope = Map.StartBunchEdit();
            _platforms++;
        }

        internal void Flush()
        {
            if (_platforms == 0)
                return;
            _platforms = 0;
            _scope.Dispose();
        }
    }
}
