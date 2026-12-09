using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Core.Collections.Scoped;
using Game.Core.Coordinates;
using Game.Core.Rendering.Culling;
using HarmonyLib;
using Unity.Mathematics;
using UnityEngine;

namespace Shapez2Performance;

internal static class SuperChunkDrawCache
{
    internal const string DisableArgument = "--mlj-perf-original-super-chunk-draw-cache";
    private const float MaxResourceRenderDistanceSq = 30250000f;

    private static ConditionalWeakTable<SuperChunksDrawer, CacheState>? _states;
    private static MethodInfo _draw = null!;
    private static Func<SuperChunksDrawer, MapSuperChunk, VisualTheme, Bounds> _getSuperChunkBounds = null!;
    private static Func<SuperChunksDrawer, IMapResourceSource, Bounds> _getResourceBounds = null!;
    private static Assembly _trainRenderingAssembly = null!;

    internal static void Install(PatchBatch batch)
    {
        Type drawer = typeof(SuperChunksDrawer);
        _draw = PatchGuard.RequireMethod(drawer, nameof(SuperChunksDrawer.Draw),
            new[] { typeof(FrameDrawOptionsNoLOD), typeof(MapCullResult) }, typeof(void));
        MethodInfo scBounds = PatchGuard.RequireMethod(drawer, "GetSuperChunkBounds",
            new[] { typeof(MapSuperChunk), typeof(VisualTheme) }, typeof(Bounds));
        MethodInfo resBounds = PatchGuard.RequireMethod(drawer, "GetResourceBounds",
            new[] { typeof(IMapResourceSource) }, typeof(Bounds));
        PatchGuard.RequireField(drawer, "Map", typeof(IMapModel));
        PatchGuard.RequireField(drawer, "MaxDrawnSuperChunks", typeof(int));
        PatchGuard.RequireField(drawer, "MaxRenderDistanceSq", typeof(float));
        PatchGuard.RequireBody(_draw, "TryGetChunkCoordinate", "GetOrCreateSuperChunkAt_SC", "CullChunk", "DrawSuperChunk");
        PatchGuard.RequireBody(scBounds, "SuperChunkBounds", "GetSuperChunkBounds");
        PatchGuard.RequireBody(resBounds, "ResourceBounds", "ComputeResourceSourceBounds");

        _getSuperChunkBounds = AccessTools.MethodDelegate<Func<SuperChunksDrawer, MapSuperChunk, VisualTheme, Bounds>>(scBounds);
        _getResourceBounds = AccessTools.MethodDelegate<Func<SuperChunksDrawer, IMapResourceSource, Bounds>>(resBounds);
        _trainRenderingAssembly = PatchGuard.RequireType("Game.Content.Rendering.Trains.TrainsDrawer, Game.Content.Rendering").Assembly;

        batch.Patch(_draw, prefix: new HarmonyMethod(typeof(SuperChunkDrawCache), nameof(DrawCached)) { priority = Priority.Low });
        MapDrawerCacheLifetime.Register(batch, () => _states = new(), () => _states = null);
    }

    private static bool DrawCached(SuperChunksDrawer __instance, FrameDrawOptionsNoLOD __0,
        IMapModel ___Map, int ___MaxDrawnSuperChunks, float ___MaxRenderDistanceSq)
    {
        if (_states == null || Application.isEditor || __0.CameraPlanes?.Length != 6)
            return true;

        CacheState state = _states.GetValue(__instance, static _ => new CacheState());
#pragma warning disable CS0618
        if (!state.CanUse(__0.Hooks))
            return true;
#pragma warning restore CS0618

        bool drawShapes = __0.RenderFlags.DrawShapeResources;
        bool drawFluids = __0.RenderFlags.DrawFluidResources;

        if (!state.Matches(__0.CameraPlanes, __0.CameraPosition_W, drawShapes, drawFluids))
        {
            if (!ScreenUtils.TryGetChunkCoordinate(__0.Viewport, ScreenUtils.ScreenCenter, out var chunkCoord))
            {
                state.SetEmpty(__0.CameraPlanes, __0.CameraPosition_W, drawShapes, drawFluids);
                return false;
            }
            Rebuild(__instance, __0, ___Map, ___MaxDrawnSuperChunks, ___MaxRenderDistanceSq, chunkCoord.To_SC(), drawShapes, drawFluids, state);
        }

        Replay(__0, state);
        return false;
    }

    private static void Rebuild(SuperChunksDrawer drawer, FrameDrawOptionsNoLOD options, IMapModel map,
        int maxDrawn, float maxRenderDistSq, SuperChunkCoordinate originCoord, bool drawShapes, bool drawFluids, CacheState state)
    {
        state.BeginRebuild(options.CameraPlanes, options.CameraPosition_W, drawShapes, drawFluids);
        MapSuperChunk origin = map.GetOrCreateSuperChunkAt_SC(in originCoord);
        using var queue = ScopedQueue<MapSuperChunk>.Get();
        using var visited = ScopedHashSet<MapSuperChunk>.Get();
        visited.Add(origin);
        queue.Enqueue(origin);

        Plane[] planes = options.CameraPlanes;
        float3 camPos = options.CameraPosition_W;
#pragma warning disable CS0618
        VisualTheme theme = options.Theme;
#pragma warning restore CS0618

        if (CullSuperChunk(drawer, origin, theme, planes, camPos, maxRenderDistSq))
            CollectSuperChunk(drawer, origin, planes, camPos, drawShapes, drawFluids, state);

        int remaining = maxDrawn;
        while (queue.Count > 0 && remaining-- > 0)
        {
            MapSuperChunk current = queue.Dequeue();
            SuperChunkCoordinate baseCoord = current.Origin_SC;
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0)
                        continue;
                    MapSuperChunk neighbor = map.GetOrCreateSuperChunkAt_SC(baseCoord + new SuperChunkVector(dx, dy));
                    if (!visited.Add(neighbor))
                        continue;
                    if (CullSuperChunk(drawer, neighbor, theme, planes, camPos, maxRenderDistSq))
                    {
                        CollectSuperChunk(drawer, neighbor, planes, camPos, drawShapes, drawFluids, state);
                        queue.Enqueue(neighbor);
                    }
                }
            }
        }
    }

    private static bool CullSuperChunk(SuperChunksDrawer drawer, MapSuperChunk superChunk, VisualTheme theme,
        Plane[] planes, float3 camPos, float maxRenderDistSq)
    {
        Bounds bounds = _getSuperChunkBounds(drawer, superChunk, theme);
        if (math.distancesq(camPos, bounds.center) > maxRenderDistSq)
            return false;
        return GeometryUtility.TestPlanesAABB(planes, bounds);
    }

    private static void CollectSuperChunk(SuperChunksDrawer drawer, MapSuperChunk chunk, Plane[] planes, float3 camPos,
        bool drawShapes, bool drawFluids, CacheState state)
    {
        state.SuperChunks.Add(chunk);
        if (drawShapes)
        {
            var shapes = chunk.ResourcesOfType<IShapeMapResourceSource>();
            for (int i = 0; i < shapes.Count; i++)
            {
                IShapeMapResourceSource src = shapes[i];
                if (math.distancesq(camPos, src.Origin_GC.ToCenter_W()) > MaxResourceRenderDistanceSq)
                    continue;
                if (GeometryUtility.TestPlanesAABB(planes, _getResourceBounds(drawer, src)))
                    state.ShapeResources.Add(src);
            }
        }
        if (drawFluids)
        {
            var fluids = chunk.ResourcesOfType<IFluidMapResourceSource>();
            for (int i = 0; i < fluids.Count; i++)
            {
                IFluidMapResourceSource src = fluids[i];
                if (math.distancesq(camPos, src.Origin_GC.ToCenter_W()) > MaxResourceRenderDistanceSq)
                    continue;
                if (GeometryUtility.TestPlanesAABB(planes, _getResourceBounds(drawer, src)))
                    state.FluidResources.Add(src);
            }
        }
    }

    private static void Replay(FrameDrawOptionsNoLOD options, CacheState state)
    {
        var superChunks = state.SuperChunks;
        int scCount = superChunks.Count;
        options.RenderStats.SuperChunksRendered += scCount;
#pragma warning disable CS0612, CS0618
        var onSuperChunk = options.Hooks.OnDrawSuperChunk;
        if (onSuperChunk != null)
        {
            for (int i = 0; i < scCount; i++)
                onSuperChunk(options, superChunks[i]);
        }

        var shapes = state.ShapeResources;
        int shapeCount = shapes.Count;
        if (shapeCount > 0)
        {
            options.RenderStats.ResourcesRendered += shapeCount;
            var onShape = options.Hooks.OnDrawShapeResourceSource;
    #pragma warning disable CS0618
        VisualTheme theme = options.Theme;
#pragma warning restore CS0618
            for (int i = 0; i < shapeCount; i++)
            {
                IShapeMapResourceSource src = shapes[i];
                onShape?.Invoke(options, src);
                theme.Draw_ShapeResourceSource(options, src);
            }
        }

        var fluids = state.FluidResources;
        int fluidCount = fluids.Count;
        if (fluidCount > 0)
        {
            options.RenderStats.ResourcesRendered += fluidCount;
#pragma warning disable CS0612, CS0618
            var onFluid = options.Hooks.OnDrawFluidResourceSource;
            VisualTheme theme = options.Theme;
#pragma warning restore CS0612, CS0618
            for (int i = 0; i < fluidCount; i++)
            {
                IFluidMapResourceSource src = fluids[i];
                onFluid?.Invoke(options, src);
                theme.Draw_FluidResourceSource(options, src);
            }
        }
#pragma warning restore CS0612, CS0618
    }

    private static int4 PlaneBits(Plane plane)
    {
        Vector3 n = plane.normal;
        return math.asint(new float4(n.x, n.y, n.z, plane.distance));
    }

    private static bool IsStockRendering(Assembly assembly) =>
        assembly == typeof(SuperChunksDrawer).Assembly || assembly == _trainRenderingAssembly;

    private sealed class CacheState
    {
        private const int PatchCheckInterval = 120;
        private bool _valid;
        private int3 _camPos;
        private readonly int4[] _planes = new int4[6];
        private bool _drawShapes;
        private bool _drawFluids;
        private int _patchCheckCountdown;
        private bool _hasExternalPatch;
        private HookCheck _scHook, _shapeHook, _fluidHook;

        internal readonly List<MapSuperChunk> SuperChunks = new();
        internal readonly List<IShapeMapResourceSource> ShapeResources = new();
        internal readonly List<IFluidMapResourceSource> FluidResources = new();

#pragma warning disable CS0612, CS0618
        internal bool CanUse(DrawHooks hooks)
        {
            if (--_patchCheckCountdown <= 0)
            {
                _hasExternalPatch = PerformanceRuntime.HasExternalPatches(_draw);
                _patchCheckCountdown = PatchCheckInterval;
            }
            return !_hasExternalPatch &&
                _scHook.IsStock(hooks.OnDrawSuperChunk) &&
                _shapeHook.IsStock(hooks.OnDrawShapeResourceSource) &&
                _fluidHook.IsStock(hooks.OnDrawFluidResourceSource);
        }
#pragma warning restore CS0612, CS0618

        internal bool Matches(Plane[] planes, float3 pos, bool drawShapes, bool drawFluids)
        {
            if (!_valid || _drawShapes != drawShapes || _drawFluids != drawFluids || !_camPos.Equals(math.asint(pos)))
                return false;
            for (int i = 0; i < 6; i++)
                if (!_planes[i].Equals(PlaneBits(planes[i])))
                    return false;
            return true;
        }

        internal void SetEmpty(Plane[] planes, float3 pos, bool drawShapes, bool drawFluids) =>
            BeginRebuild(planes, pos, drawShapes, drawFluids);

        internal void BeginRebuild(Plane[] planes, float3 pos, bool drawShapes, bool drawFluids)
        {
            _valid = true;
            _camPos = math.asint(pos);
            for (int i = 0; i < 6; i++)
                _planes[i] = PlaneBits(planes[i]);
            _drawShapes = drawShapes;
            _drawFluids = drawFluids;
            SuperChunks.Clear();
            ShapeResources.Clear();
            FluidResources.Clear();
        }
    }

    private struct HookCheck
    {
        private Delegate? _last;
        private bool _stock;

        internal bool IsStock(Delegate? callback)
        {
            if (!ReferenceEquals(callback, _last))
            {
                _stock = callback == null || callback.GetInvocationList().All(static d =>
                    d.Method.DeclaringType is { } owner && IsStockRendering(owner.Assembly));
                _last = callback;
            }
            return _stock;
        }
    }
}
