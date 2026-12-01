using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Collections;
using Core.Collections.Scoped;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using Game.Core.Rendering.Buildings;
using Game.Core.Rendering.Simulation;
using Game.Interaction.EntitiesPlacement;
using HarmonyLib;

namespace Shapez2Performance;

internal static class RenderRemovalIndex
{
    internal const string DisableArgument = "--mlj-perf-original-render-removal";
    private const int MinimumBucketSize = 24;
    private const int MinimumEditSize = 128;
    [ThreadStatic] private static Batch? _batch;
    private static readonly ConcurrentDictionary<Type, Action<ISimulationRenderer, ILocalizedSimulation>> Removers = new();
    private static MethodInfo _rendererUnregister = null!;
    private static MethodInfo _animationRemoveValue = null!;
    private static Type _animationEntry = null!;
    internal static int IndexedSimulations { get; private set; }

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(RenderRemovalIndex);
        _rendererUnregister = PatchGuard.RequireMethod(typeof(ISimulationRenderer), nameof(ISimulationRenderer.UnregisterSimulation),
            new[] { typeof(ILocalizedSimulation) }, typeof(void));
        _animationEntry = PatchGuard.RequireType("Game.Core.Rendering.Buildings.BuildingSimpleAnimationDrawer+RuntimeEntry, SPZGameAssembly");
        Type cacheType = typeof(MultiValueDictionary<,,>).MakeGenericType(typeof(GlobalChunkCoordinate), _animationEntry,
            typeof(ScopedList<>).MakeGenericType(_animationEntry));
        PatchGuard.RequireField(typeof(BuildingSimpleAnimationDrawer), "Entries", cacheType);
        _animationRemoveValue = PatchGuard.RequireMethod(cacheType, "RemoveValue",
            new[] { typeof(GlobalChunkCoordinate), _animationEntry }, typeof(bool));
        var animation = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(BuildingSimpleAnimationDrawer), nameof(BuildingSimpleAnimationDrawer.UnregisterBuilding), new[] { typeof(BuildingModel) }, typeof(void)), "Entries", "CreateLookupKey", "RemoveValue");
        batch.Patch(animation, transpiler: new HarmonyMethod(patch, nameof(IndexAnimationRemoval)));
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(SimulationsDrawer), "RemoveSimulation", new[] { typeof(ILocalizedSimulation) }, typeof(void)), "TryDetermineRenderer", "ISimulationRenderer.UnregisterSimulation"),
            transpiler: new HarmonyMethod(patch, nameof(IndexRendererRemoval)));
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(PredictionsDrawer), "RemoveSimulation", new[] { typeof(ILocalizedSimulation) }, typeof(void)), "BuildingRenderer", "IslandRenderer", "UnregisterSimulation"),
            transpiler: new HarmonyMethod(patch, nameof(IndexPredictionRemoval)));
        var end = new HarmonyMethod(patch, nameof(End));
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(ActionModifyIsland), "ExecuteDelete", new[] { typeof(Core.Logging.ILogger), typeof(List<ActionModifyIsland.PlacePayload>) }, typeof(void)), "GetIslandBuildings", "DeleteIsland", "SimulationStateContainer.Sync"),
            prefix: new HarmonyMethod(patch, nameof(BeginPlatforms)), finalizer: end);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(ActionModifyBuildings), "ExecuteInternal", new[] { typeof(IInteractionMode), typeof(IPlayerAction).MakeByRefType() }, typeof(void)), "CreateReversePlacement", "TryPlaceBuilding", "ApplySerializedState"),
            prefix: new HarmonyMethod(patch, nameof(BeginBuildings)), finalizer: end);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(LazyEventMapLayout), "ProcessAdditionsAndDeletions", new[] { typeof(int) }, typeof(void)), "RemoveBuildingStep", "AddBuildingStep", "TryProcessAllChanges"),
            prefix: new HarmonyMethod(patch, nameof(BeginPredictions)), finalizer: end);
    }

    internal static void Clear()
    {
        Removers.Clear();
        IndexedSimulations = 0;
    }

    private static void BeginPlatforms(ActionModifyIsland __instance, out Batch? __state)
    {
        __state = _batch;
        if (_batch == null && BulkMapEdits.IsLargeDeletion(__instance.Map, __instance.Data))
            _batch = new();
    }

    private static void BeginBuildings(ModifyBuildingsPayload ___Data, out Batch? __state)
    {
        __state = _batch;
        if (_batch == null && ___Data.Place.Count == 0 && ___Data.Delete.Count >= MinimumEditSize)
            _batch = new();
    }

    private static void BeginPredictions(LazyEventMapLayout __instance, out Batch? __state)
    {
        __state = _batch;
        if (_batch == null && __instance.EntitiesToProcess() >= MinimumEditSize)
            _batch = new();
    }

    private static void End(Batch? __state) => _batch = __state;

    private static IEnumerable<CodeInstruction> IndexAnimationRemoval(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var matches = body.Where(op => op.Calls(_animationRemoveValue)).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("找不到建筑动画缓存的注销调用。");
        matches[0].opcode = OpCodes.Call;
        matches[0].operand = PatchGuard.RequireOwnedHook(typeof(RenderRemovalIndex), nameof(RemoveAnimation)).MakeGenericMethod(_animationEntry);
        return body;
    }

    private static IEnumerable<CodeInstruction> IndexRendererRemoval(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var matches = body.Where(op => op.Calls(_rendererUnregister)).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("找不到模拟渲染器的注销调用。");
        matches[0].opcode = OpCodes.Call;
        matches[0].operand = PatchGuard.RequireOwnedHook(typeof(RenderRemovalIndex), nameof(UnregisterSimulation));
        return body;
    }

    private static IEnumerable<CodeInstruction> IndexPredictionRemoval(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var target = PatchGuard.RequireOwnedHook(typeof(RenderRemovalIndex), nameof(UnregisterSimulation));
        var matches = body.Where(op => op.opcode == OpCodes.Callvirt && op.operand is MethodInfo method &&
            method.Name == nameof(ISimulationRenderer.UnregisterSimulation) &&
            typeof(ISimulationRenderer).IsAssignableFrom(method.DeclaringType)).ToArray();
        if (matches.Length != 2)
            throw new InvalidOperationException("找不到预测渲染器的两处注销调用。");
        foreach (var op in matches)
        {
            op.opcode = OpCodes.Call;
            op.operand = target;
        }
        return body;
    }

    private static void UnregisterSimulation(ISimulationRenderer renderer, ILocalizedSimulation simulation)
    {
        if (_batch is { } batch)
            batch.GetRemover(renderer)(renderer, simulation);
        else
            OriginalUnregister(renderer, simulation);
    }

    private static void OriginalUnregister(ISimulationRenderer renderer, ILocalizedSimulation simulation) =>
        renderer.UnregisterSimulation(simulation);

    // Mono shares some closed generic method bodies. Bind each renderer without detouring its generic methods.
    private static Action<ISimulationRenderer, ILocalizedSimulation> BindRenderer(Type type)
    {
        if (type.Assembly != typeof(SimulationsDrawer).Assembly)
            return OriginalUnregister;
        try
        {
            InterfaceMapping mapping = type.GetInterfaceMap(typeof(ISimulationRenderer));
            MethodInfo original = mapping.TargetMethods[Array.IndexOf(mapping.InterfaceMethods, _rendererUnregister)];
            if (original.DeclaringType is not { IsGenericType: true } owner || Harmony.GetPatchInfo(original) != null)
                return OriginalUnregister;
            Type family = owner.GetGenericTypeDefinition();
            FieldInfo? field = owner.GetField("DataCache", PatchGuard.Declared);
            if (field?.FieldType is not { IsGenericType: true } cache ||
                cache.GetGenericTypeDefinition() != typeof(SimulationDataCache<,,>))
                return OriginalUnregister;
            Type[] cacheTypes = cache.GetGenericArguments();
            if (cacheTypes[0] != typeof(GlobalChunkCoordinate) || cacheTypes[1] != typeof(ILocalizedSimulation))
                return OriginalUnregister;
            PatchGuard.RequireBody(original, "DataCache", "UnregisterEntity");
            Type entity = cacheTypes[2];
            var types = owner.GetGenericArguments();
            if (family == typeof(StatelessBuildingSimulationRenderer<,>) || family == typeof(StatefulBuildingSimulationRenderer<,,,>))
            {
                bool stateful = family == typeof(StatefulBuildingSimulationRenderer<,,,>);
                return stateful
                    ? Bind(nameof(BindBuildingWithState), new[] { owner, entity, types[3] }, field)
                    : Bind(nameof(BindBuilding), new[] { owner, entity }, field);
            }
            if (family == typeof(StatelessSimulationRenderer<,>))
                return Bind(nameof(BindChunks), new[] { owner, entity, types[0] }, field);
            if (family == typeof(StatefulSimulationRenderer<,,>))
                return Bind(nameof(BindChunksWithState), new[] { owner, entity, types[0], types[1], types[2] }, field);
        }
        catch (Exception error) when (error is ArgumentException or IndexOutOfRangeException or InvalidOperationException or NotSupportedException or MemberAccessException or TargetInvocationException)
        {
            return OriginalUnregister;
        }
        return OriginalUnregister;
    }

    private static Action<ISimulationRenderer, ILocalizedSimulation> Bind(string name, Type[] types, FieldInfo cache) =>
        (Action<ISimulationRenderer, ILocalizedSimulation>)PatchGuard.RequireOwnedHook(typeof(RenderRemovalIndex), name)
            .MakeGenericMethod(types).Invoke(null, new object[] { cache });

    private static Action<ISimulationRenderer, ILocalizedSimulation> BindBuilding<TRenderer, T>(FieldInfo field)
        where TRenderer : class, ISimulationRenderer where T : class, IDataWithSimulation<ILocalizedSimulation>
    {
        var cache = CacheField<TRenderer, T>(field);
        return (renderer, simulation) =>
        {
            if (simulation is not ConnectableBuildingSimulation building)
                OriginalUnregister(renderer, simulation);
            else
                RemoveSimulationEntity(cache((TRenderer)renderer), building.GetOccupiedChunk(0), simulation, out _);
        };
    }

    private static Action<ISimulationRenderer, ILocalizedSimulation> BindBuildingWithState<TRenderer, T, TState>(FieldInfo field)
        where TRenderer : class, ISimulationRenderer where T : class, IDataWithSimulation<ILocalizedSimulation> where TState : class
    {
        var cache = CacheField<TRenderer, T>(field);
        var state = AccessTools.FieldRefAccess<T, TState>(
            PatchGuard.RequireField(typeof(T), "Data", typeof(TState)));
        return (renderer, simulation) =>
        {
            if (simulation is not ConnectableBuildingSimulation building)
            {
                OriginalUnregister(renderer, simulation);
                return;
            }
            RemoveSimulationEntity(cache((TRenderer)renderer), building.GetOccupiedChunk(0), simulation, out T entity);
            (state(entity) as IDisposable)?.Dispose();
        };
    }

    private static Action<ISimulationRenderer, ILocalizedSimulation> BindChunks<TRenderer, T, TLocalized>(FieldInfo field)
        where TRenderer : class, ISimulationRenderer where T : class, IDataWithSimulation<ILocalizedSimulation>
        where TLocalized : class, ILocalizedSimulation
    {
        var cache = CacheField<TRenderer, T>(field);
        var occupied = OccupiedChunks<TRenderer, TLocalized>();
        return (renderer, simulation) =>
        {
            var owner = (TRenderer)renderer;
            using var chunks = ScopedHashSet<GlobalChunkCoordinate>.Get();
            occupied(owner, (TLocalized)simulation, chunks);
            foreach (var chunk in chunks)
                RemoveSimulationEntity(cache(owner), chunk, simulation, out _);
        };
    }

    private static Action<ISimulationRenderer, ILocalizedSimulation> BindChunksWithState<TRenderer, T, TLocalized, TSimulation, TState>(FieldInfo field)
        where TRenderer : class, ISimulationRenderer where T : class, IDataWithSimulation<ILocalizedSimulation>
        where TLocalized : class, ILocalizedSimulation where TState : class
    {
        var cache = CacheField<TRenderer, T>(field);
        var occupied = OccupiedChunks<TRenderer, TLocalized>();
        var cleanup = AccessTools.MethodDelegate<Action<TRenderer, TLocalized, TSimulation, TState>>(
            PatchGuard.RequireMethod(typeof(TRenderer), "CleanupDataForSimulation",
                new[] { typeof(TLocalized), typeof(TSimulation), typeof(TState) }, typeof(void)));
        var state = AccessTools.FieldRefAccess<T, TState>(
            PatchGuard.RequireField(typeof(T), "Data", typeof(TState)));
        return (renderer, simulation) =>
        {
            var owner = (TRenderer)renderer;
            var localized = (TLocalized)simulation;
            var value = (TSimulation)simulation.Simulation;
            using var chunks = ScopedHashSet<GlobalChunkCoordinate>.Get();
            occupied(owner, localized, chunks);
            T entity = null!;
            foreach (var chunk in chunks)
                RemoveSimulationEntity(cache(owner), chunk, simulation, out entity);
            var data = state(entity);
            cleanup(owner, localized, value, data);
            (data as IDisposable)?.Dispose();
        };
    }

    private static Action<TRenderer, TLocalized, ICollection<GlobalChunkCoordinate>> OccupiedChunks<TRenderer, TLocalized>() =>
        AccessTools.MethodDelegate<Action<TRenderer, TLocalized, ICollection<GlobalChunkCoordinate>>>(
            PatchGuard.RequireMethod(typeof(TRenderer), "DetermineOccupiedChunks",
                new[] { typeof(TLocalized), typeof(ICollection<GlobalChunkCoordinate>) }, typeof(void)));

    private static AccessTools.FieldRef<TRenderer, SimulationDataCache<GlobalChunkCoordinate, ILocalizedSimulation, T>> CacheField<TRenderer, T>(FieldInfo field)
        where TRenderer : class where T : class, IDataWithSimulation<ILocalizedSimulation> =>
        AccessTools.FieldRefAccess<TRenderer, SimulationDataCache<GlobalChunkCoordinate, ILocalizedSimulation, T>>(field);

    private static void RemoveSimulationEntity<T>(SimulationDataCache<GlobalChunkCoordinate, ILocalizedSimulation, T> cache,
        GlobalChunkCoordinate chunk, ILocalizedSimulation simulation, out T entity) where T : class, IDataWithSimulation<ILocalizedSimulation>
    {
        if (_batch != null && cache.TryGetEntities(chunk, out var list) &&
            _batch.TryRemove(list, simulation, static item => item.LocalizedSimulation, out entity))
        {
            IndexedSimulations++;
            if (list.Count == 0)
                SimulationBuckets<T>.Cache(cache).Remove(chunk);
            return;
        }
        cache.UnregisterEntity(chunk, simulation, out entity);
    }

    private static class SimulationBuckets<T> where T : class, IDataWithSimulation<ILocalizedSimulation>
    {
        internal static readonly AccessTools.FieldRef<SimulationDataCache<GlobalChunkCoordinate, ILocalizedSimulation, T>,
            Dictionary<GlobalChunkCoordinate, List<T>>> Cache = AccessTools.FieldRefAccess<
                SimulationDataCache<GlobalChunkCoordinate, ILocalizedSimulation, T>, Dictionary<GlobalChunkCoordinate, List<T>>>("Cache");
    }

    private static bool RemoveAnimation<T>(MultiValueDictionary<GlobalChunkCoordinate, T, ScopedList<T>> cache,
        GlobalChunkCoordinate chunk, T entry) where T : struct, IEquatable<T>
    {
        if (_batch != null && cache.TryGetValuesForKey(chunk, out var list) &&
            _batch.TryRemove(list, entry, static item => item, out _))
        {
            if (list.Count == 0)
                cache.RemoveKey(chunk);
            return true;
        }
        return cache.RemoveValue(chunk, entry);
    }

    private sealed class Batch
    {
        private readonly Dictionary<IList, object> _indices = new();
        private readonly Dictionary<ISimulationRenderer, Action<ISimulationRenderer, ILocalizedSimulation>> _removers = new();
        private ISimulationRenderer? _lastRenderer;
        private Action<ISimulationRenderer, ILocalizedSimulation> _lastRemover = null!;

        internal Action<ISimulationRenderer, ILocalizedSimulation> GetRemover(ISimulationRenderer renderer)
        {
            if (!ReferenceEquals(renderer, _lastRenderer))
            {
                if (!_removers.TryGetValue(renderer, out var remove))
                    _removers.Add(renderer, remove = Removers.GetOrAdd(renderer.GetType(), BindRenderer));
                _lastRenderer = renderer;
                _lastRemover = remove;
            }
            return _lastRemover;
        }

        internal bool TryRemove<TKey, T>(List<T> list, TKey key, Func<T, TKey> getKey, out T item) where TKey : notnull
        {
            item = default!;
            if (!_indices.TryGetValue(list, out var cached))
            {
                if (list.Count < MinimumBucketSize)
                    return false;
                var index = new Dictionary<TKey, int>(list.Count);
                for (int i = 0; i < list.Count; i++)
                    if (!index.TryAdd(getKey(list[i]), i))
                        return false;
                _indices.Add(list, cached = index);
            }
            var offsets = (Dictionary<TKey, int>)cached;
            if (!offsets.TryGetValue(key, out int at) || offsets.Count != list.Count ||
                (uint)at >= (uint)list.Count || !EqualityComparer<TKey>.Default.Equals(getKey(list[at]), key))
            {
                _indices.Remove(list);
                return false;
            }
            item = list[at];
            int last = list.Count - 1;
            offsets.Remove(key);
            if (at != last)
            {
                list[at] = list[last];
                offsets[getKey(list[at])] = at;
            }
            list.RemoveAt(last);
            if (list.Count == 0)
                _indices.Remove(list);
            return true;
        }
    }
}
