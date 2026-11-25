using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.BunchEditing;
using HarmonyLib;

namespace Shapez2Performance;

internal static class PlatformBuildingBatches
{
    internal const string Argument = "--mlj-perf-platform-batches";
    private const int PlatformsPerBatch = 16;
    [ThreadStatic] private static BuildingBatch? _active;

    internal static void Install(Harmony harmony)
    {
        Type action = typeof(ActionModifyIsland);
        MethodInfo place = AccessTools.DeclaredMethod(action, "ExecutePlace",
            new[] { typeof(IInteractionMode), typeof(List<ActionModifyIsland.DeletePayload>) })
            ?? throw new MissingMethodException(action.FullName, "ExecutePlace");
        harmony.Patch(place, prefix: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(Begin)),
            transpiler: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(FlushBeforeRestore)),
            finalizer: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(End)));
        MethodInfo child = AccessTools.DeclaredMethod(action, "TryPlaceBuildings",
            new[] { typeof(IInteractionMode), typeof(IReadOnlyList<PlaceBuildingPayload>), typeof(int).MakeByRefType() })
            ?? throw new MissingMethodException(action.FullName, "TryPlaceBuildings");
        harmony.Patch(child, prefix: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(BeginChild)));
        MethodInfo state = AccessTools.DeclaredMethod(action, "PreparePlacePayloadWithIslandId")
            ?? throw new MissingMethodException(action.FullName, "PreparePlacePayloadWithIslandId");
        harmony.Patch(state, prefix: new HarmonyMethod(typeof(PlatformBuildingBatches), nameof(CollectStates)));
    }

    private static void Begin(ActionModifyIsland __instance, ActionModifyIsland.Payload ___Data, out BuildingBatch? __state)
    {
        __state = _active;
        _active = ___Data.Delete.Count == 0 && ___Data.Place.Count >= PlatformsPerBatch
            ? new BuildingBatch(__instance) : null;
    }

    private static void BeginChild(ActionModifyIsland __instance)
    {
        if (_active is { } batch && ReferenceEquals(batch.Action, __instance))
            batch.BeginPlatform();
    }

    private static void End(BuildingBatch? __state)
    {
        BuildingBatch? batch = _active;
        _active = __state;
        batch?.Flush();
    }

    private static IEnumerable<CodeInstruction> FlushBeforeRestore(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo apply = AccessTools.DeclaredMethod(typeof(ActionModifyBuildings), nameof(ActionModifyBuildings.ApplySerializedState));
        int index = body.FindIndex(op => op.Calls(apply));
        if (index < 0 || body.Count(op => op.Calls(apply)) != 1)
            throw new InvalidOperationException("找不到平台蓝图恢复建筑状态的调用。");
        body[index].operand = AccessTools.DeclaredMethod(typeof(PlatformBuildingBatches), nameof(RestoreState));
        return body;
    }

    private static void RestoreState(IMapModel map, IReadOnlyCollection<PlaceBuildingPayload> payload)
    {
        _active?.Flush();
        ActionModifyBuildings.ApplySerializedState(map, payload);
    }

    private static bool CollectStates(ActionModifyIsland __instance, IEnumerable<PlaceBuildingPayload> __0, IslandId __1,
        ref List<PlaceBuildingPayload> __result)
    {
        if (_active is not { } batch || !ReferenceEquals(batch.Action, __instance))
            return true;

        var states = new List<PlaceBuildingPayload>();
        foreach (PlaceBuildingPayload building in __0)
        {
            if (building.SerializedState != null)
                states.Add(new PlaceBuildingPayload(__1, building.Definition, building.Configuration, in building.Transform_I,
                    building.SerializedState, building.AdditionalDataSavegameVersion, building.ForceAllowPlace));
        }
        __result = states;
        return false;
    }

    private sealed class BuildingBatch
    {
        internal readonly ActionModifyIsland Action;
        private BunchEditScope _scope;
        private int _platforms;

        internal BuildingBatch(ActionModifyIsland action) => Action = action;

        internal void BeginPlatform()
        {
            if (_platforms == PlatformsPerBatch)
                Flush();
            if (_platforms == 0)
                _scope = ((IBunchEditor)Action.Map).StartBunchEdit();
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
