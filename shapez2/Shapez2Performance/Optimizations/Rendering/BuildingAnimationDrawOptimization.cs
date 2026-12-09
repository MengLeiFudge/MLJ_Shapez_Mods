using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Core.Collections;
using Core.Collections.Scoped;
using Core.Math;
using Game.Core.Coordinates;
using Game.Core.Effects;
using Game.Core.Rendering.Buildings;
using Game.Core.Rendering.Culling;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static class BuildingAnimationDrawOptimization
{
    internal const string DisableArgument = "--mlj-perf-original-building-animation-draw";

    private static Type _runtimeEntryType = null!;
    private static FieldInfo _entryTransform = null!;
    private static FieldInfo _entryOffsets = null!;
    private static FieldInfo _entrySpeeds = null!;
    private static FieldInfo _entryModules = null!;
    private static Action<BuildingSimpleAnimationDrawer, FrameDrawOptionsNoLOD, MapCullResult, float, WorldDimension>? _drawTyped;

    internal static void Install(PatchBatch batch)
    {
        Type drawer = typeof(BuildingSimpleAnimationDrawer);
        _runtimeEntryType = drawer.GetNestedType("RuntimeEntry", BindingFlags.NonPublic)
            ?? throw new MissingMemberException(drawer.FullName, "RuntimeEntry");
        _entryTransform = PatchGuard.RequireField(_runtimeEntryType, "Transform", typeof(GlobalTileTransform));
        _entryOffsets = PatchGuard.RequireField(_runtimeEntryType, "PlaybackOffsets", typeof(float[]));
        _entrySpeeds = PatchGuard.RequireField(_runtimeEntryType, "PlaybackSpeeds", typeof(float[]));
        _entryModules = PatchGuard.RequireField(_runtimeEntryType, "Modules", typeof(BuildingSimpleAnimationDrawer.Module[]));

        Type scopedListType = typeof(ScopedList<>).MakeGenericType(_runtimeEntryType);
        Type dictType = typeof(MultiValueDictionary<,,>).MakeGenericType(typeof(GlobalChunkCoordinate), _runtimeEntryType, scopedListType);
        FieldInfo entriesField = PatchGuard.RequireField(drawer, "Entries", dictType);
        FieldInfo versionField = PatchGuard.RequireField(typeof(List<>).MakeGenericType(_runtimeEntryType), "_version", typeof(int));

        PatchGuard.RequireField(drawer, "MaxZ", typeof(float));
        PatchGuard.RequireField(drawer, "ChunkCullingDimensions", typeof(WorldDimension));
        MethodInfo draw = PatchGuard.RequireMethod(drawer, nameof(BuildingSimpleAnimationDrawer.Draw),
            new[] { typeof(FrameDrawOptionsNoLOD), typeof(MapCullResult) }, typeof(void));
        PatchGuard.RequireBody(draw, "Entries", "TryGetValuesForKey", "ByTransform", "Evaluate");

        Type helper = typeof(TypedHelper<>).MakeGenericType(_runtimeEntryType);
        MethodInfo bind = helper.GetMethod("Bind", BindingFlags.NonPublic | BindingFlags.Static)!;
        var drawDelegate = (Action<BuildingSimpleAnimationDrawer, FrameDrawOptionsNoLOD, MapCullResult, float, WorldDimension>)
            bind.Invoke(null, new object[] { entriesField, versionField })!;
        Action init = (Action)Delegate.CreateDelegate(typeof(Action), helper.GetMethod("Enable", BindingFlags.NonPublic | BindingFlags.Static)!);
        Action release = (Action)Delegate.CreateDelegate(typeof(Action), helper.GetMethod("Disable", BindingFlags.NonPublic | BindingFlags.Static)!);

        batch.Patch(draw, prefix: new HarmonyMethod(typeof(BuildingAnimationDrawOptimization), nameof(DrawBaked)));
        MapDrawerCacheLifetime.Register(batch, () =>
        {
            init();
            _drawTyped = drawDelegate;
        }, () =>
        {
            _drawTyped = null;
            release();
        });
    }

    private static bool DrawBaked(BuildingSimpleAnimationDrawer __instance, FrameDrawOptionsNoLOD __0, MapCullResult __1,
        float ___MaxZ, WorldDimension ___ChunkCullingDimensions)
    {
        var draw = _drawTyped;
        if (draw == null)
            return true;
        if (__0.InOverviewMode)
            return false;
        draw(__instance, __0, __1, ___MaxZ, ___ChunkCullingDimensions);
        return false;
    }

    private readonly struct BakedModule
    {
        internal readonly Matrix4x4 BaseMatrix;
        internal readonly float Speed;
        internal readonly float OffsetScaled;
        internal readonly float CycleDuration;
        internal readonly float InvDuration;
        internal readonly int MaxLOD;
        internal readonly IReadOnlyList<ISimpleAnimationElementDefinition> Elements;

        internal BakedModule(Matrix4x4 baseMatrix, float speed, float offsetScaled, float cycleDuration,
            float invDuration, int maxLod, IReadOnlyList<ISimpleAnimationElementDefinition> elements)
        {
            BaseMatrix = baseMatrix;
            Speed = speed;
            OffsetScaled = offsetScaled;
            CycleDuration = cycleDuration;
            InvDuration = invDuration;
            MaxLOD = maxLod;
            Elements = elements;
        }
    }

    private static class TypedHelper<TEntry> where TEntry : struct, IEquatable<TEntry>
    {
        private static AccessTools.FieldRef<BuildingSimpleAnimationDrawer, MultiValueDictionary<GlobalChunkCoordinate, TEntry, ScopedList<TEntry>>> _entries = null!;
        private static AccessTools.FieldRef<List<TEntry>, int> _listVersion = null!;
        private static ConditionalWeakTable<ScopedList<TEntry>, BakedChunk>? _chunks;

        internal static Action<BuildingSimpleAnimationDrawer, FrameDrawOptionsNoLOD, MapCullResult, float, WorldDimension> Bind(
            FieldInfo entriesField, FieldInfo versionField)
        {
            _entries = AccessTools.FieldRefAccess<BuildingSimpleAnimationDrawer, MultiValueDictionary<GlobalChunkCoordinate, TEntry, ScopedList<TEntry>>>(entriesField);
            _listVersion = AccessTools.FieldRefAccess<List<TEntry>, int>(versionField);
            return Draw;
        }

        internal static void Enable() => _chunks = new();
        internal static void Disable() => _chunks = null;

        private static void Draw(BuildingSimpleAnimationDrawer drawer, FrameDrawOptionsNoLOD options, MapCullResult cullResult,
            float maxZ, WorldDimension cullDimensions)
        {
            var chunkCache = _chunks;
            if (chunkCache == null)
                return;

            var entries = _entries(drawer);
            List<ChunkCullResult> chunks = cullResult.Chunks;
            int chunkCount = chunks.Count;
            float animTime = options.AnimationSimulationTime_G;
            InstancedMeshManager dynamicParts = options.Renderers.DynamicBuildingParts;
            Plane[] planes = options.CameraPlanes;
            float halfZ = maxZ * 0.5f;
            Vector3 cullSize = (Vector3)cullDimensions;

            for (int c = 0; c < chunkCount; c++)
            {
                ChunkCullResult chunk = chunks[c];
                if (!chunk.LOD.ShouldDrawDynamicBuildingSimulations ||
                    !options.ShouldRenderPlatformContentsAtLayer(chunk.Chunk_G.z) ||
                    !entries.TryGetValuesForKey(chunk.Chunk_G, out ScopedList<TEntry>? values) ||
                    values == null)
                    continue;

                int version = _listVersion(values);
                BakedChunk baked = chunkCache.GetValue(values, static _ => new BakedChunk());
                if (baked.Version != version)
                    baked.Rebuild(values, version);

                int buildingLod = chunk.LOD.BuildingLOD;
                if (baked.Modules.Length == 0 || buildingLod > baked.MaxLodInChunk)
                    continue;

                if (!chunk.FullyVisibleInFrustum &&
                    !GeometryUtility.TestPlanesAABB(planes, new Bounds((Vector3)chunk.Chunk_G.ToCenter_W(halfZ), cullSize)))
                    continue;

                int materialLod = chunk.LOD.BuildingMaterialLOD;
                BakedModule[] modules = baked.Modules;
                for (int m = 0; m < modules.Length; m++)
                {
                    ref readonly BakedModule mod = ref modules[m];
                    if (buildingLod > mod.MaxLOD)
                        continue;

                    float phase = (animTime * mod.Speed + mod.OffsetScaled) % mod.CycleDuration * mod.InvDuration;
                    if (phase > 1f)
                        continue;

                    var elements = mod.Elements;
                    int elemCount = elements.Count;
                    for (int e = 0; e < elemCount; e++)
                    {
                        ISimpleAnimationElementDefinition elem = elements[e];
                        Vector3 pos = elem.PositionCurve.Evaluate(phase);
                        Vector3 euler = elem.RotationEulerCurve.Evaluate(phase);
                        Vector3 scale = elem.ScaleCurve.Evaluate(phase);
                        Matrix4x4 transform = mod.BaseMatrix * Matrix4x4.TRS(pos, Quaternion.Euler(euler), scale);
                        var meshMats = elem.MeshMaterials;
                        int mmCount = meshMats.Count;
                        for (int k = 0; k < mmCount; k++)
                        {
                            if (meshMats[k].TryGet(buildingLod, materialLod, out var mesh, out var material))
                                dynamicParts.Add(mesh, material, transform);
                        }
                    }
                }
            }
        }

        private sealed class BakedChunk
        {
            internal int Version = int.MinValue;
            internal int MaxLodInChunk = -1;
            internal BakedModule[] Modules = Array.Empty<BakedModule>();

            internal void Rebuild(ScopedList<TEntry> list, int version)
            {
                int count = list.Count;
                if (count == 0)
                {
                    Modules = Array.Empty<BakedModule>();
                    MaxLodInChunk = -1;
                    Version = version;
                    return;
                }

                var baked = new List<BakedModule>(count);
                int maxLod = -1;
                for (int i = 0; i < count; i++)
                {
                    object boxed = list[i];
                    var transform = (GlobalTileTransform)_entryTransform.GetValue(boxed);
                    var offsets = (float[])_entryOffsets.GetValue(boxed);
                    var speeds = (float[])_entrySpeeds.GetValue(boxed);
                    var modules = (BuildingSimpleAnimationDrawer.Module[])_entryModules.GetValue(boxed);
                    for (int m = 0; m < modules.Length; m++)
                    {
                        var module = modules[m];
                        ISimpleAnimationDefinition def = module.AnimationDefinition;
                        Range<float> offsetRange = def.PlaybackOffset;
                        Range<float> speedRange = def.PlaybackSpeed;
                        float effOffset = offsetRange.Min + offsets[m] * (offsetRange.Max - offsetRange.Min);
                        float effSpeed = speedRange.Min + speeds[m] * (speedRange.Max - speedRange.Min);
                        float cycle = def.Duration * def.PlaybackInterval;
                        Matrix4x4 baseMatrix = FastMatrix.ByTransform(module.Transform * transform);
                        if (def.MaxLOD > maxLod)
                            maxLod = def.MaxLOD;
                        baked.Add(new BakedModule(baseMatrix, effSpeed, cycle * effOffset, cycle, 1f / def.Duration, def.MaxLOD, def.Elements));
                    }
                }
                Modules = baked.ToArray();
                MaxLodInChunk = maxLod;
                Version = version;
            }
        }
    }
}
