using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.BunchEditing;
using Game.Core.Coordinates;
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
        _prediction = __0 is LazyEventMapLayout ? new PredictionBatch(__instance) : null;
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
        return body;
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
        internal int Chunks;

        internal PredictionBatch(Simulator simulator) => Simulator = simulator;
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
