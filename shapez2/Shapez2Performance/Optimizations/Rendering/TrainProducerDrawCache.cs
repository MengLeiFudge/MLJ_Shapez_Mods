using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Core.Collections.Scoped;
using Game.Core.Coordinates;
using Game.Core.Rendering;
using Game.Core.Rails;
using Game.Core.Rendering.Culling;
using Game.Core.Trains;
using Game.Core.Trains.Production;
using HarmonyLib;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Shapez2Performance;

internal static class TrainProducerDrawCache
{
    internal const string DisableArgument = "--mlj-perf-original-train-producer-draw";

    private static readonly ConditionalWeakTable<TrainsProductionSimulator, ProductionCache> Productions = new();
    private static readonly Dictionary<TrainWagonProducersDynamicDrawer, (IIslandModelAccessor Accessor, Action<IslandModel> Removed)> Listeners = new();
    private static Func<IndependentMapSubDrawer, FrameDrawOptionsNoLOD, float, FrameDrawOptions> _getLod = null!;
    private static Func<TrainProducersDynamicDrawer, IReadOnlyList<TrainId>, float> _doors = null!;
    private static Func<StatelessAnimationFloatInterpolator<IslandId>, IDictionary> _interpolatorEntries = null!;
    private static MethodInfo _drawProducers = null!;
    private static MethodInfo _drawWagons = null!;

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(TrainProducerDrawCache);
        Type producers = typeof(TrainProducersDynamicDrawer);
        Type wagons = typeof(TrainWagonProducersDynamicDrawer);
        _drawProducers = PatchGuard.RequireBody(PatchGuard.RequireMethod(producers, "DoDraw",
            new[] { typeof(FrameDrawOptionsNoLOD), typeof(MapCullResult) }, typeof(void)), "TrainProducerPositions", "TestPlanesAABB", "DrawProducerCountdown");
        MethodInfo wagonLayer = PatchGuard.RequireBody(PatchGuard.RequireMethod(wagons, "DoDraw",
            new[] { typeof(FrameDrawOptionsNoLOD), typeof(MapCullResult) }, typeof(void)), "DrawDynamicWagonPlatforms");
        _drawWagons = PatchGuard.RequireBody(PatchGuard.RequireMethod(wagons, "DrawDynamicWagonPlatforms",
            new[] { typeof(FrameDrawOptionsNoLOD) }, typeof(void)), "TrainWagonFactoryPositions", "TestPlanesAABB", "ActiveInterpolator");
        PatchGuard.RequireField(typeof(TrainsSimulation), "TrainsProductionSimulator", typeof(TrainsProductionSimulator));
        _getLod = AccessTools.MethodDelegate<Func<IndependentMapSubDrawer, FrameDrawOptionsNoLOD, float, FrameDrawOptions>>(
            PatchGuard.RequireMethod(typeof(IndependentMapSubDrawer), "GetTempLODDrawOptions",
                new[] { typeof(FrameDrawOptionsNoLOD), typeof(float) }, typeof(FrameDrawOptions)));
        _doors = AccessTools.MethodDelegate<Func<TrainProducersDynamicDrawer, IReadOnlyList<TrainId>, float>>(
            PatchGuard.RequireMethod(producers, "CalculateDoorsNormalizedState", new[] { typeof(IReadOnlyList<TrainId>) }, typeof(float)));
        Type interpolator = typeof(StatelessAnimationFloatInterpolator<IslandId>);
        Type entry = typeof(StatelessAnimationFloatInterpolator<>).GetNestedType("CacheEntry", BindingFlags.NonPublic)!.MakeGenericType(typeof(IslandId));
        FieldInfo entries = PatchGuard.RequireField(interpolator, "Cache", typeof(Dictionary<,>).MakeGenericType(typeof(IslandId), entry));
        var parameter = Expression.Parameter(interpolator, "interpolator");
        _interpolatorEntries = Expression.Lambda<Func<StatelessAnimationFloatInterpolator<IslandId>, IDictionary>>(
            Expression.Convert(Expression.Field(parameter, entries), typeof(IDictionary)), parameter).Compile();

        Type production = typeof(TrainsProductionSimulator);
        var invalidate = new HarmonyMethod(patch, nameof(Invalidate));
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(production, nameof(TrainsProductionSimulator.AddTrainProducer),
            new[] { typeof(GlobalChunkCoordinate), typeof(GlobalChunkPivot), typeof(GlobalChunkPivot), typeof(RailColor) }, typeof(void)), "TrainProducerData", "Add"), prefix: invalidate);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(production, nameof(TrainsProductionSimulator.RemoveTrainProducer),
            new[] { typeof(GlobalChunkCoordinate) }, typeof(void)), "TrainProducerData", "Remove"), prefix: invalidate);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(production, nameof(TrainsProductionSimulator.AddCargoWagonFactory),
            new[] { typeof(GlobalChunkCoordinate), typeof(ChunkDirection), typeof(TrainWagonCargoTypeId) }, typeof(void)), "TrainCargoFactoryMap", "Add"), prefix: invalidate);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(production, nameof(TrainsProductionSimulator.RemoveCargoWagonFactory),
            new[] { typeof(GlobalChunkCoordinate) }, typeof(void)), "TrainCargoFactoryMap", "Remove"), prefix: invalidate);
        batch.Patch(_drawProducers, prefix: new HarmonyMethod(patch, nameof(DrawProducers)) { priority = Priority.Last });
        batch.Patch(wagonLayer, prefix: new HarmonyMethod(patch, nameof(DrawWagons)) { priority = Priority.Last });
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireConstructor(wagons,
            new[] { typeof(IIslandModelAccessor), typeof(TrainsSimulation), typeof(VisualThemeBaseResources), typeof(IEnumerable<IslandDefinitionId>) }),
            "ActiveInterpolator", "get_OnIslandAdded"), postfix: new HarmonyMethod(patch, nameof(TrackRemovedIslands)));
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(wagons, nameof(IDisposable.Dispose), Type.EmptyTypes, typeof(void)),
            "get_OnIslandAdded", "Unregister"), prefix: new HarmonyMethod(patch, nameof(Release)));
        MapDrawerCacheLifetime.Register(batch, static () => { }, ReleaseAll);
    }

    private static void Invalidate(TrainsProductionSimulator __instance) => Productions.Remove(__instance);

    private static void TrackRemovedIslands(TrainWagonProducersDynamicDrawer __instance, IIslandModelAccessor __0,
        StatelessAnimationFloatInterpolator<IslandId> ___ActiveInterpolator)
    {
        void Remove(IslandModel island) => _interpolatorEntries(___ActiveInterpolator).Remove(island.Id);
        Action<IslandModel> callback = Remove;
        __0.OnBeforeIslandRemoved.Register(callback);
        Listeners.Add(__instance, (__0, callback));
    }

    private static void Release(TrainWagonProducersDynamicDrawer __instance)
    {
        if (Listeners.Remove(__instance, out var listener))
            listener.Accessor.OnBeforeIslandRemoved.Unregister(listener.Removed);
    }

    private static void ReleaseAll()
    {
        foreach (var listener in Listeners.Values)
            listener.Accessor.OnBeforeIslandRemoved.Unregister(listener.Removed);
        Listeners.Clear();
        Productions.Clear();
    }

    private static bool DrawProducers(TrainProducersDynamicDrawer __instance, FrameDrawOptionsNoLOD __0,
        IIslandModelAccessor ___IslandAccessor, TrainsSimulation ___TrainsSimulator, LODMaterialAsset ___Material)
    {
        if (PerformanceRuntime.HasExternalPatches(_drawProducers))
            return true;
        var cache = Productions.GetValue(___TrainsSimulator.TrainsProductionSimulator, static _ => new ProductionCache());
        if (cache.Producers == null)
        {
            using var positions = ___TrainsSimulator.TrainProducerPositions(Allocator.Temp);
            cache.Producers = positions.ToArray();
        }
        using var trains = ScopedList<TrainId>.Get();
#pragma warning disable CS0618 // 保留原版绘制使用的资源入口。
        var resources = __0.Theme.BaseResources.Trains.Production;
        var plane = Globals.Resources.UXPlaneMeshUVMapped;
#pragma warning restore CS0618
        var bounds = new Bounds { extents = new Vector3(30f, 30f, 30f) };
        foreach (var position in cache.Producers)
        {
            WorldCoordinate center = position.ToCenter_W();
            bounds.center = center;
            if (!GeometryUtility.TestPlanesAABB(__0.CameraPlanes, bounds))
                continue;
            if (!___TrainsSimulator.TryGetTrainProducerData(position, out var data))
                throw new InvalidOperationException("Producer position advertised has no data associated with");
            if (!___IslandAccessor.TryGetIsland(position, out var island))
            {
                Debug.LogError("Island does not exist, but a train producer is registered in the train simulation. Something went wrong. Skipping");
                continue;
            }
            var lod = _getLod(__instance, __0, math.distancesq(center, __0.CameraPosition_W));
            trains.Clear();
            ___TrainsSimulator.GetTrainsProducedByProducerAt(position, trains);
            float doors = _doors(__instance, trains);
            var transform = new GlobalChunkTransform(position, island.Rotation);
            Matrix4x4 matrix = FastMatrix.TranslateRotate(center, transform.Rotation);
            var visuals = island.Definition.CustomDrawDataAs<ITrainProducerCustomDrawData>();
            if (visuals.ColoredMesh.TryGet(lod.LOD.IslandLOD, out var tintMesh))
                lod.Renderers.Islands.AddWithPerInstanceData(tintMesh, visuals.ColoredMaterial[lod.LOD.IslandMaterialLOD], matrix, new BaseColorPerInstanceData(data.Color.Tint));
            var displacement = (WorldCoordinate)new float3(resources.DoorDisplacement, resources.VerticalOffset, 0f);
            DrawDoor(lod, visuals.LeftDoor, ___Material, matrix, displacement, doors * -90f);
            DrawDoor(lod, visuals.RightDoor, ___Material, matrix, displacement, doors * 90f);
            if (!__0.ShouldRenderPlatformContentsAtLayer(position.z) || lod.LOD.IslandLOD > 3)
                continue;

            var indicator = Matrix4x4.TRS((Vector3)(position.ToCenter_W(resources.VerticalOffset) + visuals.TrainProducerIndicatorOffset.Rotate(transform.Rotation)),
                FastMatrix.RotateY(transform.Rotation + GridRotation.RotateCCW), (Vector3)visuals.TrainProducerIndicatorScale);
            if (!___TrainsSimulator.IsProducerConfiguredCorrectly(position))
            {
                lod.Draw3DPlane(visuals.IncorrectConfigurationMaterial, indicator);
                continue;
            }
            float alpha = 1f - data.TimeBeforeNextSpawn / ___TrainsSimulator.TimeBetweenTrainSpawns();
            if (cache.Alpha == null || alpha != cache.LastAlpha)
            {
                cache.Alpha ??= new MaterialPropertyBlock();
                cache.Alpha.SetFloat(MaterialPropertyHelpers.SHADER_ID_Alpha, alpha);
                cache.LastAlpha = alpha;
            }
            lod.Renderers.RegularNonInstanced.DrawMesh(plane, visuals.TrainCooldownMaterial, indicator, RenderCategory.Trains, cache.Alpha);
        }
        return false;
    }

    private static void DrawDoor(FrameDrawOptions lod, LODMeshAsset mesh, LODMaterialAsset material,
        Matrix4x4 matrix, WorldCoordinate displacement, float degrees)
    {
        if (mesh.TryGet(lod.LOD.IslandLOD, out var handle))
            lod.Renderers.Islands.Add(handle, material[lod.LOD.IslandMaterialLOD], matrix * FastMatrix.TranslateRotateDegrees(displacement, Angle.FromDegrees(degrees)));
    }

    private static bool DrawWagons(TrainWagonProducersDynamicDrawer __instance, FrameDrawOptionsNoLOD __0,
        IIslandModelAccessor ___IslandAccessor, TrainsSimulation ___TrainsSimulator, LODMaterialAsset ___Material,
        StatelessAnimationFloatInterpolator<IslandId> ___ActiveInterpolator)
    {
        if (PerformanceRuntime.HasExternalPatches(_drawWagons))
            return true;
        var cache = Productions.GetValue(___TrainsSimulator.TrainsProductionSimulator, static _ => new ProductionCache());
        if (cache.Wagons == null)
        {
            using var positions = ___TrainsSimulator.TrainWagonFactoryPositions(Allocator.Temp);
            cache.Wagons = positions.ToArray();
        }
        var bounds = new Bounds { extents = new Vector3(30f, 30f, 30f) };
        foreach (var position in cache.Wagons)
        {
            WorldCoordinate center = position.ToCenter_W();
            bounds.center = center;
            if (!GeometryUtility.TestPlanesAABB(__0.CameraPlanes, bounds))
                continue;

            if (!cache.Connectivity.TryGetValue(position, out var data))
            {
                if (!___TrainsSimulator.TryGetWagonFactoryData(position, out var factory))
                    throw new InvalidOperationException("Coordinate was returned as valid");
                cache.Connectivity.Add(position, data = factory.ConnectivityData);
            }
            var island = ___IslandAccessor.GetIsland(position);
            var lod = _getLod(__instance, __0, math.distancesq(center, __0.CameraPosition_W));
            Matrix4x4 matrix = FastMatrix.TranslateRotate(center, island.Rotation);
            var visuals = island.Definition.CustomDrawDataAs<ITrainWagonProducerCustomDrawData>();
            bool connected = data.IsConnectedToAnyTrainProducer;
            float progress = ___ActiveInterpolator.Update(island.Id, connected ? 1f : 0f);
            int materialLod = lod.LOD.IslandMaterialLOD;
            if (visuals.SlidingMesh.TryGet(lod.LOD.IslandLOD, out var slide))
            {
                var movement = FastMatrix.Translate(math.lerp(visuals.InitialSlidePosition, visuals.FinalSlidePosition, progress));
                lod.Renderers.Islands.Add(slide, ___Material[materialLod], matrix * movement);
            }
            if (connected)
            {
                var material = visuals.ConnectedMaterial[materialLod];
                if (visuals.ColoredMesh.TryGet(lod.LOD.IslandLOD, out var mesh))
                    lod.Renderers.Islands.AddWithPerInstanceData(mesh, material, matrix, new BaseColorPerInstanceData(data.ProducerColor.Tint));
            }
            else
            {
                var material = visuals.DisconnectedMaterial[materialLod];
                if (visuals.ColoredMesh.TryGet(lod.LOD.IslandLOD, out var mesh))
                    lod.Renderers.Islands.Add(mesh, material, matrix);
            }
        }
        return false;
    }

    private sealed class ProductionCache
    {
        internal GlobalChunkCoordinate[]? Producers;
        internal GlobalChunkCoordinate[]? Wagons;
        internal MaterialPropertyBlock? Alpha;
        internal float LastAlpha;
        internal readonly Dictionary<GlobalChunkCoordinate, ChainConnectivityData> Connectivity = new();
    }
}
