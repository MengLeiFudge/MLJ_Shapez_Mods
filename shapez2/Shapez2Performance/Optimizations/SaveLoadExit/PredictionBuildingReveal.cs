using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.Coordinates;
using Game.Interaction.EntitiesPlacement;
using HarmonyLib;

namespace Shapez2Performance;

internal static class PredictionBuildingReveal
{
    internal const string DisableArgument = "--mlj-perf-original-prediction-building-reveal";
    [ThreadStatic] private static RevealState? _active;
    private static MethodInfo _initialize = null!;
    private static MethodInfo _buildings = null!;
    private static MethodInfo _reuseBuildings = null!;

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(PredictionBuildingReveal);
        Type layout = PatchGuard.RequireType("Simulator+StepByStepRevealingMapLayout, Game.Core.Map.Simulation");
        _initialize = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(Simulator), "InitializeSystemsWithLayoutContent",
            new[] { typeof(IReadOnlyMapLayout) }, typeof(void)), "RegisterIsland", "RegisterBuilding", "RevealBuilding", "AddValue");
        _buildings = PatchGuard.RequireMethod(typeof(IReadOnlyMapLayout), "get_Buildings", Type.EmptyTypes, typeof(IEnumerable<BuildingInstance>));
        _reuseBuildings = PatchGuard.RequireOwnedHook(typeof(WorldLoadBatches), "GetPredictionBuildings");
        ConstructorInfo ctor = PatchGuard.RequireConstructor(layout, new[] { typeof(IReadOnlyMapLayout) });
        MethodInfo reveal = PatchGuard.RequireBody(PatchGuard.RequireMethod(layout, "RevealBuilding", new[] { typeof(BuildingInstance) }, typeof(void)),
            "HiddenBuildings", "Remove");
        MethodInfo get = PatchGuard.RequireBody(PatchGuard.RequireMethod(layout, "TryGetBuilding",
            new[] { typeof(GlobalTileCoordinate).MakeByRefType(), typeof(BuildingInstance).MakeByRefType() }, typeof(bool)),
            "OriginalLayout", "TryGetBuilding", "HiddenBuildings", "Contains");
        MethodInfo count = PatchGuard.RequireBody(PatchGuard.RequireMethod(layout, "get_BuildingCount", Type.EmptyTypes, typeof(int)),
            "get_BuildingCount", "HiddenBuildings", "get_Count");
        MethodInfo enumerate = PatchGuard.RequireBody(PatchGuard.RequireMethod(layout, "get_Buildings", Type.EmptyTypes, typeof(IEnumerable<BuildingInstance>)),
            "get_Buildings", "HiddenBuildings", "Except");

        batch.Patch(_initialize, prefix: new HarmonyMethod(patch, nameof(Begin)), finalizer: new HarmonyMethod(patch, nameof(End)));
        batch.Patch(PatchGuard.RequireBody(ctor, "HiddenBuildings", "HiddenIslands", "get_Islands"),
            transpiler: new HarmonyMethod(patch, nameof(SkipHiddenSet)) { priority = Priority.Last },
            postfix: new HarmonyMethod(patch, nameof(BindLayout)));
        batch.Patch(reveal, prefix: new HarmonyMethod(patch, nameof(Reveal)));
        batch.Patch(get, prefix: new HarmonyMethod(patch, nameof(TryGet)));
        batch.Patch(count, prefix: new HarmonyMethod(patch, nameof(Count)));
        batch.Patch(enumerate, prefix: new HarmonyMethod(patch, nameof(Enumerate)));
    }

    private static void Begin(IReadOnlyMapLayout __0, out RevealState? __state)
    {
        __state = _active;
        _active = __0.GetType() == typeof(LazyEventMapLayout) && !PerformanceRuntime.HasExternalPatches(_initialize)
            ? new RevealState(__0) : null;
    }

    private static void End(RevealState? __state) => _active = __state;

    internal static bool UsesChunkReveal(IReadOnlyMapLayout layout) =>
        _active is { Revealer: not null } state && ReferenceEquals(state.Source, layout);

    private static IEnumerable<CodeInstruction> SkipHiddenSet(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        int at = body.FindIndex(op => op.Calls(_buildings) || op.Calls(_reuseBuildings));
        if (at < 0 || body.FindLastIndex(op => op.Calls(_buildings) || op.Calls(_reuseBuildings)) != at || at + 2 >= body.Count ||
            body[at + 1].opcode != OpCodes.Newobj || body[at + 1].operand is not ConstructorInfo ctor || ctor.DeclaringType != typeof(HashSet<BuildingInstance>) ||
            body[at + 2].opcode != OpCodes.Stfld || body[at + 2].operand is not FieldInfo field || field.Name != "HiddenBuildings")
            throw new InvalidOperationException("预测布局的 HiddenBuildings 构造已改变。");
        body[at].opcode = OpCodes.Call;
        body[at].operand = PatchGuard.RequireOwnedHook(typeof(PredictionBuildingReveal), nameof(HiddenSource));
        return body;
    }

    private static IEnumerable<BuildingInstance> HiddenSource(IReadOnlyMapLayout layout) =>
        _active is { Revealer: null } state && ReferenceEquals(state.Source, layout) ? Array.Empty<BuildingInstance>() : layout.Buildings;

    private static void BindLayout(object __instance, IReadOnlyMapLayout __0, HashSet<BuildingInstance> ___HiddenBuildings)
    {
        if (_active is { Revealer: null } state && ReferenceEquals(state.Source, __0) && ___HiddenBuildings.Count == 0)
            state.Revealer = __instance;
    }

    private static bool Reveal(object __instance, BuildingInstance __0)
    {
        if (_active is not { } state || !ReferenceEquals(state.Revealer, __instance))
            return true;
        // RevealBuilding is called after RegisterBuilding. The target tile can belong to a different chunk than this anchor.
        var anchor = __0.Transform.Position;
        var chunk = anchor.ToChunkCoordinate();
        if (!state.HasCurrent || !state.Current.Equals(chunk))
        {
            if (state.HasCurrent)
                state.Completed.Add(state.Current);
            state.Current = chunk;
            state.HasCurrent = true;
            state.Revealed.Clear();
        }
        if (state.Revealed.Add(anchor))
            state.Count++;
        return false;
    }

    private static bool TryGet(object __instance, in GlobalTileCoordinate __0, out BuildingInstance __1, ref bool __result)
    {
        __1 = default;
        if (_active is not { } state || !ReferenceEquals(state.Revealer, __instance))
            return true;
        __result = state.Source.TryGetBuilding(in __0, out __1) && state.IsVisible(__1);
        if (!__result)
            __1 = default;
        return false;
    }

    private static bool Count(object __instance, ref int __result)
    {
        if (_active is not { } state || !ReferenceEquals(state.Revealer, __instance))
            return true;
        __result = state.Count;
        return false;
    }

    private static bool Enumerate(object __instance, ref IEnumerable<BuildingInstance> __result)
    {
        if (_active is not { } state || !ReferenceEquals(state.Revealer, __instance))
            return true;
        __result = state.Enumerate();
        return false;
    }

    private sealed class RevealState
    {
        internal readonly IReadOnlyMapLayout Source;
        internal readonly HashSet<GlobalChunkCoordinate> Completed = new();
        internal readonly HashSet<GlobalTileCoordinate> Revealed = new();
        internal object? Revealer;
        internal bool HasCurrent;
        internal GlobalChunkCoordinate Current;
        internal int Count;

        internal RevealState(IReadOnlyMapLayout source) => Source = source;

        internal bool IsVisible(BuildingInstance building)
        {
            var anchor = building.Transform.Position;
            var chunk = anchor.ToChunkCoordinate();
            return Current.Equals(chunk) && HasCurrent ? Revealed.Contains(anchor) : Completed.Contains(chunk);
        }

        internal IEnumerable<BuildingInstance> Enumerate()
        {
            // Except snapshots the exclusion set at the start of enumeration.
            var completed = new HashSet<GlobalChunkCoordinate>(Completed);
            var revealed = new HashSet<GlobalTileCoordinate>(Revealed);
            foreach (var building in Source.Buildings)
            {
                var anchor = building.Transform.Position;
                if (completed.Contains(anchor.ToChunkCoordinate()) || revealed.Contains(anchor))
                    yield return building;
            }
        }
    }
}
