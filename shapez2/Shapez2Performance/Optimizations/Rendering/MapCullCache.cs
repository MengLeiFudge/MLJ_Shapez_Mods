using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game.Core.Rendering;
using Game.Core.Rendering.Culling;
using Game.Core.Rendering.Islands.PlatformDrawers;
using HarmonyLib;
using Unity.Mathematics;
using UnityEngine;

namespace Shapez2Performance;

internal static class MapCullCache
{
    internal const string DisableArgument = "--mlj-perf-original-map-cull-cache";

    private static ConditionalWeakTable<MapDrawer, Consumers>? _consumers;
    private static ConditionalWeakTable<MapCuller, Entry>? _results;
    private static AccessTools.FieldRef<List<IMapSubDrawer>, int> _drawersVersion = null!;
#pragma warning disable CS0618 // 原版仍通过此接口分发平台绘制。
    private static AccessTools.FieldRef<Dictionary<IslandDefinitionId, IIslandPlatformDrawer>, int> _platformDrawersVersion = null!;
#pragma warning restore CS0618
    private static AccessTools.FieldRef<SimulationsDrawer, ISimulationRenderer[]> _simulationRenderers = null!;
#pragma warning disable CS0618 // 原版仍通过此接口分发平台绘制。
    private static AccessTools.FieldRef<CustomPlatformsDrawer, IReadOnlyDictionary<IslandDefinitionId, IIslandPlatformDrawer>> _platformDrawers = null!;
#pragma warning restore CS0618
    private static Assembly _trainRenderingAssembly = null!;
    private static Type _fluidPortRenderer = null!;
    private static MethodInfo _draw = null!;
    private static MethodInfo _cull = null!;
    [ThreadStatic] private static MapCuller? _authorized;

    internal static void Install(PatchBatch batch)
    {
        Type culler = typeof(MapCuller);
        Type drawer = typeof(MapDrawer);
        _drawersVersion = AccessTools.FieldRefAccess<List<IMapSubDrawer>, int>(
            PatchGuard.RequireField(typeof(List<IMapSubDrawer>), "_version", typeof(int)));
#pragma warning disable CS0618
        _platformDrawersVersion = AccessTools.FieldRefAccess<Dictionary<IslandDefinitionId, IIslandPlatformDrawer>, int>(
            PatchGuard.RequireField(typeof(Dictionary<IslandDefinitionId, IIslandPlatformDrawer>), "_version", typeof(int)));
        _simulationRenderers = AccessTools.FieldRefAccess<SimulationsDrawer, ISimulationRenderer[]>(
            PatchGuard.RequireField(typeof(SimulationsDrawer), "SimulationRenderers", typeof(ISimulationRenderer[])));
        _platformDrawers = AccessTools.FieldRefAccess<CustomPlatformsDrawer, IReadOnlyDictionary<IslandDefinitionId, IIslandPlatformDrawer>>(
            PatchGuard.RequireField(typeof(CustomPlatformsDrawer), "PlatformDrawerPerDefinition", typeof(IReadOnlyDictionary<IslandDefinitionId, IIslandPlatformDrawer>)));
#pragma warning restore CS0618
        _trainRenderingAssembly = PatchGuard.RequireType("Game.Content.Rendering.Trains.TrainsDrawer, Game.Content.Rendering").Assembly;
        _fluidPortRenderer = typeof(FluidPortRendering).GetNestedType("FluidPortRenderer", BindingFlags.NonPublic)
            ?? throw new MissingMemberException(typeof(FluidPortRendering).FullName, "FluidPortRenderer");
        _draw = PatchGuard.RequireMethod(drawer, nameof(MapDrawer.Draw), new[] { typeof(FrameDrawOptionsNoLOD) }, typeof(void));
        _cull = PatchGuard.RequireMethod(culler, nameof(MapCuller.Cull), new[] { typeof(Plane[]), typeof(float3) }, typeof(MapCullResult));
        batch.Patch(PatchGuard.RequireBody(_draw, "IMapCuller.Cull", "OnDrawMap", "SubDrawers"),
            prefix: new HarmonyMethod(typeof(MapCullCache), nameof(Authorize)),
            finalizer: new HarmonyMethod(typeof(MapCullCache), nameof(EndDraw)));
        // 平台索引的默认优先级前缀先整理批量拆除留下的超级区块。
        batch.Patch(PatchGuard.RequireBody(_cull, "CachedCullResult", "CullSuperChunksAndIslands", "CullChunks"),
            prefix: new HarmonyMethod(typeof(MapCullCache), nameof(TryReuse)) { priority = Priority.Last },
            postfix: new HarmonyMethod(typeof(MapCullCache), nameof(Remember)));
        var invalidate = new HarmonyMethod(typeof(MapCullCache), nameof(Invalidate));
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(culler, nameof(MapCuller.RegisterIsland),
            new[] { typeof(IslandModel) }, typeof(void)), "GetRegisterSuperChunk", "CullableIslands"), prefix: invalidate);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(culler, nameof(MapCuller.UnregisterIsland),
            new[] { typeof(IslandModel) }, typeof(void)), "FindCullableIslandIndex", "CullableSuperChunks"), prefix: invalidate);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(culler, "RecomputeLOD", Type.EmptyTypes, typeof(void)),
            "LODParams", "UpdateCachedLODConfigs"), prefix: invalidate);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(culler, nameof(MapCuller.Dispose), Type.EmptyTypes, typeof(void)),
            "GraphicSettings", "SimulationSettings", "RecomputeLOD"), prefix: invalidate);
        MapDrawerCacheLifetime.Register(batch, () => { _consumers = new(); _results = new(); }, () =>
        {
            _authorized = null;
            _consumers = null;
            _results = null;
        });
    }

    private static void Authorize(MapDrawer __instance, FrameDrawOptionsNoLOD __0, IMapCuller ___Culler,
        List<IMapSubDrawer> ___SubDrawers, out MapCuller? __state)
    {
        __state = _authorized;
        _authorized = null;
        if (_consumers == null || ___Culler is not MapCuller culler || culler.GetType() != typeof(MapCuller) || Application.isEditor)
            return;
#pragma warning disable CS0618 // 原版仍会向此公开回调发送可变裁剪结果。
        if (_consumers.GetValue(__instance, static _ => new Consumers()).AreReadOnly(___SubDrawers, __0.Hooks))
#pragma warning restore CS0618
            _authorized = culler;
    }

    private static void EndDraw(MapCuller? __state) => _authorized = __state;

    private static void Invalidate(MapCuller __instance) => _results?.Remove(__instance);

    private static bool TryReuse(MapCuller __instance, Plane[] __0, float3 __1, ref MapCullResult __result, out Entry? __state)
    {
        __state = null;
        bool authorized = ReferenceEquals(_authorized, __instance);
        _authorized = null;
        if (_results == null)
            return true;
        if (!authorized || __0?.Length != 6)
        {
            Invalidate(__instance);
            return true;
        }

        var entry = _results.GetValue(__instance, static _ => new Entry());
        if (entry.Matches(__0, __1))
        {
            __result = entry.Result!;
            return false;
        }
        entry.SetKey(__0, __1);
        __state = entry;
        return true;
    }

    private static void Remember(MapCullResult __result, Entry? __state)
    {
        if (__state != null)
            __state.Result = __result;
    }

    private static int4 PlaneBits(Plane plane)
    {
        Vector3 normal = plane.normal;
        return math.asint(new float4(normal.x, normal.y, normal.z, plane.distance));
    }

    private sealed class Entry
    {
        private int3 _position;
        private readonly int4[] _planes = new int4[6];
        internal MapCullResult? Result;

        internal bool Matches(Plane[] planes, float3 position)
        {
            if (Result == null || !_position.Equals(math.asint(position)))
                return false;
            for (int i = 0; i < _planes.Length; i++)
                if (!_planes[i].Equals(PlaneBits(planes[i])))
                    return false;
            return true;
        }

        internal void SetKey(Plane[] planes, float3 position)
        {
            Result = null;
            _position = math.asint(position);
            for (int i = 0; i < _planes.Length; i++)
                _planes[i] = PlaneBits(planes[i]);
        }
    }

    private sealed class Consumers
    {
        private const int PatchCheckIntervalFrames = 120;
        private int _version = -1;
        private bool _stockDrawers;
        private bool _stockPlatforms = true;
        private bool _hasExternalPatches;
        private int _framesUntilPatchCheck;
#pragma warning disable CS0618
        private readonly List<(CustomPlatformsDrawer Drawer, Dictionary<IslandDefinitionId, IIslandPlatformDrawer>? Dict, int Version)> _platforms = new();
#pragma warning restore CS0618
        private readonly HashSet<MethodInfo> _drawMethods = new();
        private readonly HashSet<MethodInfo> _platformMethods = new();
        private HookSafety _map, _superChunk, _shape, _fluid, _notch, _train, _final;

#pragma warning disable CS0612, CS0618
        internal bool AreReadOnly(List<IMapSubDrawer> drawers, DrawHooks hooks)
        {
            bool changed = false;
            int version = _drawersVersion(drawers);
            if (_version != version)
            {
                _platforms.Clear();
                _drawMethods.Clear();
                _platformMethods.Clear();
                _stockDrawers = true;
                _stockPlatforms = true;
                foreach (var drawer in drawers)
                {
                    if (!AddReadOnlyDrawer(drawer))
                    {
                        _stockDrawers = false;
                        break;
                    }
                    if (drawer is CustomPlatformsDrawer platforms)
                        _platforms.Add((platforms, null, int.MinValue));
                }
                _version = version;
                changed = true;
            }
            if (!_stockDrawers)
                return false;
            if (RefreshPlatformDrawers())
                changed = true;
            if (!_stockPlatforms)
                return false;
            if (changed || --_framesUntilPatchCheck <= 0)
            {
                _hasExternalPatches = HasPatchedMethods();
                _framesUntilPatchCheck = PatchCheckIntervalFrames;
            }
            return !_hasExternalPatches &&
                _map.IsStock(hooks.OnDrawMap) && _superChunk.IsStock(hooks.OnDrawSuperChunk) &&
                _shape.IsStock(hooks.OnDrawShapeResourceSource) && _fluid.IsStock(hooks.OnDrawFluidResourceSource) &&
                _notch.IsStock(hooks.OnDrawIslandNotch) && _train.IsStock(hooks.OnDrawTrain) && _final.IsStock(hooks.OnDrawFinal);
#pragma warning restore CS0612, CS0618
        }

        private bool HasPatchedMethods()
        {
            if (PerformanceRuntime.HasExternalPatches(_draw) || PerformanceRuntime.HasExternalPatches(_cull))
                return true;
            foreach (var method in _drawMethods)
                if (PerformanceRuntime.HasExternalPatches(method))
                    return true;
            foreach (var method in _platformMethods)
                if (PerformanceRuntime.HasExternalPatches(method))
                    return true;
            return false;
        }

        private bool AddReadOnlyDrawer(IMapSubDrawer drawer)
        {
            Type type = drawer.GetType();
            if (!IsStockRendering(type.Assembly))
                return false;
            _drawMethods.Add(ResolveDraw(type, typeof(IMapSubDrawer)));
            if (drawer is IndependentMapSubDrawer)
            {
                MethodInfo? doDraw = type.GetMethod("DoDraw", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                    null, new[] { typeof(FrameDrawOptionsNoLOD), typeof(MapCullResult) }, null);
                if (doDraw == null)
                    return false;
                _drawMethods.Add(doDraw);
            }
            if (drawer is SimulationsDrawer simulations)
            {
                foreach (var renderer in _simulationRenderers(simulations))
                {
                    Type rendererType = renderer.GetType();
                    if (rendererType != _fluidPortRenderer && !IsStockRendering(rendererType.Assembly))
                        return false;
                    _drawMethods.Add(ResolveDraw(rendererType, typeof(ISimulationRenderer)));
                }
            }
            return true;
        }

#pragma warning disable CS0618 // 平台分发器每帧从此字典取渲染器。
        private bool RefreshPlatformDrawers()
        {
            bool changed = false;
            for (int i = 0; i < _platforms.Count; i++)
            {
                if (_platformDrawers(_platforms[i].Drawer) is not Dictionary<IslandDefinitionId, IIslandPlatformDrawer> drawers ||
                    drawers.GetType() != typeof(Dictionary<IslandDefinitionId, IIslandPlatformDrawer>))
                {
                    _stockPlatforms = false;
                    return true;
                }
                int version = _platformDrawersVersion(drawers);
                if (!ReferenceEquals(drawers, _platforms[i].Dict) || version != _platforms[i].Version)
                    changed = true;
            }
            if (!changed)
                return false;

            _platformMethods.Clear();
            _stockPlatforms = true;
            for (int i = 0; i < _platforms.Count; i++)
            {
                var drawers = (Dictionary<IslandDefinitionId, IIslandPlatformDrawer>)_platformDrawers(_platforms[i].Drawer);
                _platforms[i] = (_platforms[i].Drawer, drawers, _platformDrawersVersion(drawers));
                foreach (var drawer in drawers.Values)
                {
                    if (drawer == null)
                    {
                        _stockPlatforms = false;
                        return true;
                    }
                    Type type = drawer.GetType();
                    if (!IsStockRendering(type.Assembly))
                    {
                        _stockPlatforms = false;
                        return true;
                    }
                    _platformMethods.Add(ResolveDraw(type, typeof(IIslandPlatformDrawer)));
                }
            }
            return true;
        }
#pragma warning restore CS0618
    }

    private static MethodInfo ResolveDraw(Type type, Type contract)
    {
        InterfaceMapping mapping = type.GetInterfaceMap(contract);
        return mapping.TargetMethods[Array.FindIndex(mapping.InterfaceMethods, static method => method.Name == "Draw")];
    }

    private static bool IsStockRendering(Assembly assembly) => assembly == typeof(MapDrawer).Assembly || assembly == _trainRenderingAssembly;

    private struct HookSafety
    {
        private Delegate? _callback;
        private bool _stock;

        internal bool IsStock(Delegate? callback)
        {
            if (!ReferenceEquals(callback, _callback))
            {
                _stock = callback != null && callback.GetInvocationList().All(static method =>
                    method.Method.DeclaringType is { } owner && IsStockRendering(owner.Assembly));
                _callback = callback;
            }
            return _stock;
        }
    }
}
