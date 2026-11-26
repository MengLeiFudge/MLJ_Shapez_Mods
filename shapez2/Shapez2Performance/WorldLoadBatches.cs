using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.BunchEditing;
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
    [ThreadStatic] private static RestoreBatch? _restore;
    [ThreadStatic] private static PredictionBatch? _prediction;
    private static Action<Simulator> _start = null!;
    private static Action<Simulator> _finish = null!;
    private static AccessTools.FieldRef<MapModel, Map> _map = null!;

    internal static void Install(Harmony harmony)
    {
        Type patch = typeof(WorldLoadBatches);
        Type simulator = typeof(Simulator);
        MethodInfo initialize = Method(simulator, "InitializeSystemsWithLayoutContent");
        _start = AccessTools.MethodDelegate<Action<Simulator>>(Method(simulator, "StartBunchEdit"));
        _finish = AccessTools.MethodDelegate<Action<Simulator>>(Method(simulator, "FinishBunchEdit"));
        MethodInfo restoreLayout = Method(typeof(MapSerializer), "<Deserialize_NEW>b__19_0");
        MethodInfo restoreBuildings = Method(typeof(IslandLayoutSerializer), "DeserializeBuildings");
        var revealing = simulator.GetNestedType("StepByStepRevealingMapLayout", BindingFlags.NonPublic)
            ?? throw new MissingMemberException(simulator.FullName, "StepByStepRevealingMapLayout");
        harmony.Patch(AccessTools.DeclaredConstructor(revealing, new[] { typeof(IReadOnlyMapLayout) }),
            transpiler: new HarmonyMethod(patch, nameof(ReusePredictionBuildings)));
        harmony.Patch(initialize, prefix: new HarmonyMethod(patch, nameof(BeginPrediction)),
            transpiler: new HarmonyMethod(patch, nameof(GroupPredictionChunks)),
            finalizer: new HarmonyMethod(patch, nameof(EndPrediction)));
        harmony.Patch(restoreLayout, prefix: new HarmonyMethod(patch, nameof(BeginRestore)),
            finalizer: new HarmonyMethod(patch, nameof(EndRestore)));
        harmony.Patch(restoreBuildings, prefix: new HarmonyMethod(patch, nameof(BeginPlatform)));
    }

    internal static void InstallRestorePlacement(Harmony harmony)
    {
        _map = AccessTools.FieldRefAccess<MapModel, Map>("Map");
        var deserialize = Method(typeof(IslandLayoutSerializer), "DeserializeBuilding");
        harmony.Patch(deserialize, transpiler: new HarmonyMethod(typeof(WorldLoadBatches), nameof(OmitUnusedBuildingModel)));
        harmony.Patch(Method(typeof(MapSerializer), "<Deserialize_NEW>b__19_1"),
            transpiler: new HarmonyMethod(typeof(WorldLoadBatches), nameof(RestoreStateWithoutBuildingModel)));
    }

    private static IEnumerable<CodeInstruction> OmitUnusedBuildingModel(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var create = AccessTools.DeclaredMethod(typeof(IMapModel), nameof(IMapModel.CreateBuilding),
            new[] { typeof(IBuildingDefinition), typeof(GlobalTileTransform).MakeByRefType(), typeof(IBuildingConfiguration) })
            ?? throw new MissingMethodException(nameof(IMapModel), nameof(IMapModel.CreateBuilding));
        int index = body.FindIndex(op => op.Calls(create));
        if (index < 0 || index + 1 >= body.Count || body[index + 1].opcode != OpCodes.Pop ||
            body.FindLastIndex(op => op.Calls(create)) != index)
            throw new InvalidOperationException("存档恢复建筑的创建调用已改变。");

        body[index].opcode = OpCodes.Call;
        body[index].operand = Method(typeof(WorldLoadBatches), nameof(RestoreBuilding));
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
        var lookup = AccessTools.DeclaredMethod(typeof(IBuildingModelAccessor), nameof(IBuildingModelAccessor.TryGetBuilding),
            new[] { typeof(GlobalTileCoordinate), typeof(BuildingModel).MakeByRefType() });
        int at = body.FindIndex(op => op.Calls(lookup));
        var read = AccessTools.DeclaredMethod(typeof(BinarySerializationVisitor), nameof(BinarySerializationVisitor.ReadBlob),
            new[] { typeof(Action<ISerializationVisitor>) });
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
            new CodeInstruction(OpCodes.Call, Method(typeof(WorldLoadBatches), nameof(RestoreBuildingState))),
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

    private static MethodInfo Method(Type type, string name) => AccessTools.DeclaredMethod(type, name)
        ?? throw new MissingMethodException(type.FullName, name);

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
        var starts = body.Where(op => op.Calls(Method(typeof(Simulator), "StartBunchEdit"))).ToArray();
        var finishes = body.Where(op => op.Calls(Method(typeof(Simulator), "FinishBunchEdit"))).ToArray();
        if (starts.Length != 2 || finishes.Length != 2)
            throw new InvalidOperationException("模拟器初始化中的平台和建筑批次结构已改变。");
        starts[1].opcode = OpCodes.Call;
        starts[1].operand = Method(typeof(WorldLoadBatches), nameof(BeginChunk));
        finishes[1].opcode = OpCodes.Call;
        finishes[1].operand = Method(typeof(WorldLoadBatches), nameof(EndChunk));
        return ReusePredictionBuildings(body);
    }

    private static IEnumerable<CodeInstruction> ReusePredictionBuildings(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var getter = AccessTools.PropertyGetter(typeof(IReadOnlyMapLayout), nameof(IReadOnlyMapLayout.Buildings));
        var sites = body.Where(op => op.Calls(getter)).ToArray();
        if (sites.Length != 1)
            throw new InvalidOperationException("找不到预测初始化的建筑列表。");
        sites[0].opcode = OpCodes.Call;
        sites[0].operand = Method(typeof(WorldLoadBatches), nameof(GetPredictionBuildings));
        return body;
    }

    private static IEnumerable<BuildingInstance> GetPredictionBuildings(IReadOnlyMapLayout layout)
    {
        if (_prediction is not { } batch || !ReferenceEquals(batch.Layout, layout))
            return layout.Buildings;

        // Both consumers need the existing order; only drop a second full-map Distinct pass.
        if (batch.Buildings == null || batch.Buildings.Count != layout.BuildingCount)
        {
            var snapshot = new List<BuildingInstance>(layout.BuildingCount);
            snapshot.AddRange(layout.Buildings);
            return batch.Buildings = snapshot;
        }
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
