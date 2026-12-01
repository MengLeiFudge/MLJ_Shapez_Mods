using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Events;
using Core.Events.Logging;
using Core.Logging;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BuildingCountNotifications
{
    internal const string DisableArgument = "--mlj-perf-original-building-count-notifications";
    [ThreadStatic] private static Batch? _active;

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(BuildingCountNotifications);
        MethodInfo added = PatchGuard.RequireMethod(typeof(MapStructureCountTracker), "BuildingAdded",
            new[] { typeof(BuildingModel) }, typeof(void));
        MethodInfo removed = PatchGuard.RequireMethod(typeof(MapStructureCountTracker), "BuildingRemoved",
            new[] { typeof(BuildingModel) }, typeof(void));
        MethodInfo islands = PatchGuard.RequireMethod(typeof(ActionModifyIsland), "ExecuteInternal",
            new[] { typeof(IInteractionMode), typeof(IPlayerAction).MakeByRefType() }, typeof(void));
        MethodInfo buildings = PatchGuard.RequireMethod(typeof(ActionModifyBuildings), "ExecuteInternal",
            new[] { typeof(IInteractionMode), typeof(IPlayerAction).MakeByRefType() }, typeof(void));

        PatchGuard.RequireBody(added, "BuildingCounts", "Emit", "InvokeSafe");
        PatchGuard.RequireBody(removed, "BuildingCounts", "Emit", "InvokeSafe");
        PatchGuard.RequireBody(islands, "ExecuteDelete", "ExecutePlace");
        PatchGuard.RequireBody(buildings, "CreateReversePlacement", "ApplySerializedState", "TryPlaceBuilding");

        var transpiler = new HarmonyMethod(patch, nameof(CollectNotifications));
        batch.Patch(added, transpiler: transpiler);
        batch.Patch(removed, transpiler: transpiler);
        var end = new HarmonyMethod(patch, nameof(End));
        batch.Patch(islands, prefix: new HarmonyMethod(patch, nameof(BeginIslands)), finalizer: end);
        batch.Patch(buildings, prefix: new HarmonyMethod(patch, nameof(BeginBuildings)), finalizer: end);
    }

    private static void BeginIslands(ActionModifyIsland __instance, out Batch? __state)
    {
        __state = _active;
        if (_active != null)
            return;
        var data = __instance.Data;
        _active = (data.Delete.Count == 0 && BulkMapEdits.IsLargePlacement(data)) ||
            (data.Place.Count == 0 && BulkMapEdits.IsLargeDeletion(__instance.Map, data)) ? new() : null;
    }

    private static void BeginBuildings(ActionModifyBuildings __instance, out Batch? __state)
    {
        __state = _active;
        if (_active != null)
            return;
        var data = __instance.Data;
        _active = (data.Delete.Count == 0 && data.Place.Count >= BulkMapEdits.MinimumBuildings) ||
            (data.Place.Count == 0 && data.Delete.Count >= BulkMapEdits.MinimumBuildings) ? new() : null;
    }

    private static void End(Batch? __state)
    {
        Batch? batch = _active;
        _active = __state;
        if (batch == null || ReferenceEquals(batch, __state))
            return;
        foreach (var pair in batch.Counts)
            pair.Key.Sender.Emit(pair.Value);
        foreach (var pair in batch.Changed)
            pair.Key.InvokeSafe(pair.Value);
    }

    private static IEnumerable<CodeInstruction> CollectNotifications(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var emit = SymbolExtensions.GetMethodInfo(() => ((IEventSender)null!).Emit(default(MapStructureBuildingGroupCountChangeEvent)));
        var invoke = SymbolExtensions.GetMethodInfo(() => ((MultiRegisterEvent)null!).InvokeSafe((ILogger)null!));
        Replace(emit, nameof(Emit));
        Replace(invoke, nameof(Changed));
        return body;

        void Replace(System.Reflection.MethodInfo original, string hook)
        {
            var calls = body.Where(op => op.Calls(original)).ToArray();
            if (calls.Length != 1)
                throw new InvalidOperationException($"建筑计数通知 {original.Name} 的调用已改变。");
            calls[0].opcode = OpCodes.Call;
            calls[0].operand = PatchGuard.RequireOwnedHook(typeof(BuildingCountNotifications), hook);
        }
    }

    private static void Emit(IEventSender sender, MapStructureBuildingGroupCountChangeEvent change)
    {
        if (_active == null)
            sender.Emit(change);
        else
            _active.Counts[(sender, change.MapStructureCountReadonly, change.DefinitionId)] = change;
    }

    private static void Changed(MultiRegisterEvent changed, ILogger logger)
    {
        if (_active == null)
            changed.InvokeSafe(logger);
        else
            _active.Changed[changed] = logger;
    }

    private sealed class Batch
    {
        internal readonly Dictionary<(IEventSender Sender, IReadOnlyMapStructureCounter Tracker, BuildingDefinitionId Definition), MapStructureBuildingGroupCountChangeEvent> Counts = new();
        internal readonly Dictionary<MultiRegisterEvent, ILogger> Changed = new();
    }
}
