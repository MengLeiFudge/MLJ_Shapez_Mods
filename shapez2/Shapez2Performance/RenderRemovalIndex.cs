using System;
using System.Collections;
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
using HarmonyLib;

namespace Shapez2Performance;

internal static class RenderRemovalIndex
{
    internal const string DisableArgument = "--mlj-perf-original-render-removal";
    private const int MinimumBucketSize = 24;
    private const int MinimumEditSize = 128;
    [ThreadStatic] private static Batch? _batch;
    private static readonly Dictionary<Type, Action<ISimulationRenderer, ILocalizedSimulation>?> Removers = new();
    internal static int IndexedSimulations { get; private set; }

    internal static void Install(Harmony harmony)
    {
        Type patch = typeof(RenderRemovalIndex);
        var animation = AccessTools.DeclaredMethod(typeof(BuildingSimpleAnimationDrawer), nameof(BuildingSimpleAnimationDrawer.UnregisterBuilding));
        harmony.Patch(animation, transpiler: new HarmonyMethod(patch, nameof(IndexAnimationRemoval)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(SimulationsDrawer), "RemoveSimulation"),
            transpiler: new HarmonyMethod(patch, nameof(IndexRendererRemoval)));
        var end = new HarmonyMethod(patch, nameof(End));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ActionModifyIsland), "ExecuteDelete"),
            prefix: new HarmonyMethod(patch, nameof(BeginPlatforms)), finalizer: end);
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ActionModifyBuildings), "ExecuteInternal"),
            prefix: new HarmonyMethod(patch, nameof(BeginBuildings)), finalizer: end);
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

    private static void End(Batch? __state) => _batch = __state;

    private static IEnumerable<CodeInstruction> IndexAnimationRemoval(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var cache = AccessTools.DeclaredField(typeof(BuildingSimpleAnimationDrawer), "Entries").FieldType;
        var remove = AccessTools.DeclaredMethod(cache, "RemoveValue");
        var matches = body.Where(op => op.Calls(remove)).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("找不到建筑动画缓存的注销调用。");
        matches[0].opcode = OpCodes.Call;
        matches[0].operand = AccessTools.DeclaredMethod(typeof(RenderRemovalIndex), nameof(RemoveAnimation)).MakeGenericMethod(cache.GetGenericArguments()[1]);
        return body;
    }

    private static IEnumerable<CodeInstruction> IndexRendererRemoval(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var remove = AccessTools.DeclaredMethod(typeof(ISimulationRenderer), nameof(ISimulationRenderer.UnregisterSimulation));
        var matches = body.Where(op => op.Calls(remove)).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("找不到模拟渲染器的注销调用。");
        matches[0].opcode = OpCodes.Call;
        matches[0].operand = AccessTools.DeclaredMethod(typeof(RenderRemovalIndex), nameof(UnregisterSimulation));
        return body;
    }

    private static void UnregisterSimulation(ISimulationRenderer renderer, ILocalizedSimulation simulation)
    {
        if (_batch == null)
        {
            renderer.UnregisterSimulation(simulation);
            return;
        }

        Type type = renderer.GetType();
        if (!Removers.TryGetValue(type, out var remove))
            Removers.Add(type, remove = BindRenderer(type));
        if (remove == null)
            renderer.UnregisterSimulation(simulation);
        else
            remove(renderer, simulation);
    }

    // Mono can share the native generic renderer code across types. Copy the closed method into a separate delegate.
    private static Action<ISimulationRenderer, ILocalizedSimulation>? BindRenderer(Type type)
    {
        var original = AccessTools.Method(type, nameof(ISimulationRenderer.UnregisterSimulation));
        if (type.Assembly != typeof(SimulationsDrawer).Assembly || original?.DeclaringType is not { IsGenericType: true } owner)
            return null;
        var family = owner.GetGenericTypeDefinition();
        if (family != typeof(StatelessBuildingSimulationRenderer<,>) && family != typeof(StatefulBuildingSimulationRenderer<,,,>))
            return null;
        var declared = AccessTools.DeclaredMethod(owner, original.Name);
        if (Harmony.GetPatchInfo(declared) != null)
            return null;

        try
        {
            Type cache = AccessTools.DeclaredField(owner, "DataCache").FieldType;
            var native = AccessTools.DeclaredMethod(cache, "UnregisterEntity");
            var indexed = AccessTools.DeclaredMethod(typeof(RenderRemovalIndex), nameof(RemoveSimulationEntity))
                .MakeGenericMethod(cache.GetGenericArguments()[2]);
            var copy = new DynamicMethod("UnregisterIndexedSimulation", typeof(void),
                new[] { typeof(ISimulationRenderer), typeof(ILocalizedSimulation) }, typeof(RenderRemovalIndex), skipVisibility: true);
            var il = copy.GetILGenerator();
            var body = PatchProcessor.GetOriginalInstructions(declared, il);
            if (body.Count(op => op.Calls(native)) != 1 || body.Any(op => op.blocks.Count != 0))
                return null;
            foreach (var op in body)
            {
                foreach (var label in op.labels)
                    il.MarkLabel(label);
                if (op.Calls(native))
                {
                    il.Emit(OpCodes.Call, indexed);
                    continue;
                }
                switch (op.operand)
                {
                    case null: il.Emit(op.opcode); break;
                    case FieldInfo field: il.Emit(op.opcode, field); break;
                    case MethodInfo method: il.Emit(op.opcode, method); break;
                    case Type target: il.Emit(op.opcode, target); break;
                    case LocalBuilder local: il.Emit(op.opcode, local); break;
                    case Label label: il.Emit(op.opcode, label); break;
                    default: return null;
                }
                if (op.opcode == OpCodes.Ldarg_0)
                    il.Emit(OpCodes.Castclass, owner);
            }
            return (Action<ISimulationRenderer, ILocalizedSimulation>)copy.CreateDelegate(typeof(Action<ISimulationRenderer, ILocalizedSimulation>));
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException or MemberAccessException)
        {
            return null;
        }
    }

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
