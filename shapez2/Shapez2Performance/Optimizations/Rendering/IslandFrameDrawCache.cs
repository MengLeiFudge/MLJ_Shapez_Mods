using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Game.Core.Coordinates;
using Game.Core.Rendering;
using Game.Core.Rendering.Culling;
using Game.Core.Rendering.Islands.Frames;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static class IslandFrameDrawCache
{
    internal const string DisableArgument = "--mlj-perf-original-island-frame-draw-cache";
    private static AccessTools.FieldRef<IslandChunkPlatformFramesCache, HashSet<GlobalChunkCoordinate>> _dirty = null!;
    private static ConditionalWeakTable<IslandFramesDrawer, FrameCache>? _frames;
    [ThreadStatic] private static FrameMesh _drawnMesh;
    [ThreadStatic] private static bool _capture;

    internal static void Install(PatchBatch batch)
    {
        if (Array.IndexOf(Environment.GetCommandLineArgs(), DisableArgument) >= 0)
            return;

        var drawer = PatchGuard.RequireMethod(typeof(IslandFramesDrawer), nameof(IslandFramesDrawer.Draw),
            new[] { typeof(FrameDrawOptionsNoLOD), typeof(MapCullResult) }, typeof(void));
        PatchGuard.RequireBody(drawer, "get_InOverviewMode", "UpdateDirtyChunks", "GetEntry", "IslandUpperFramesGenerator.DrawFrameMesh", "IslandLowerFramesGenerator.DrawFrameMesh");
        var upper = PatchGuard.RequireMethod(typeof(IslandUpperFramesGenerator), nameof(IslandUpperFramesGenerator.DrawFrameMesh),
            new[] { typeof(FrameDrawOptionsNoLOD), typeof(ChunkVector), typeof(GridRotation), typeof(GlobalChunkCoordinate),
                typeof(IIslandDefinition), typeof(IMaterialReference), typeof(LODRenderConfig), typeof(bool), typeof(bool),
                typeof(bool), typeof(bool), typeof(bool) }, typeof(void));
        var lower = PatchGuard.RequireMethod(typeof(IslandLowerFramesGenerator), nameof(IslandLowerFramesGenerator.DrawFrameMesh),
            new[] { typeof(FrameDrawOptionsNoLOD), typeof(GridRotation), typeof(GlobalChunkCoordinate), typeof(IMaterialReference),
                typeof(LODRenderConfig), typeof(IslandPlatformChunkFrameDepth), typeof(IslandPlatformChunkConnection),
                typeof(IslandPlatformChunkConnection), typeof(bool) }, typeof(void));
        PatchGuard.RequireBody(upper, "MeshCache", "TranslateRotate", "DrawInstanced");
        PatchGuard.RequireBody(lower, "MeshCache", "Translate", "DrawInstanced");
        _dirty = AccessTools.FieldRefAccess<IslandChunkPlatformFramesCache, HashSet<GlobalChunkCoordinate>>(
            PatchGuard.RequireField(typeof(IslandChunkPlatformFramesCache), "DirtyChunks", typeof(HashSet<GlobalChunkCoordinate>)));

        var patch = typeof(IslandFrameDrawCache);
        batch.Patch(drawer, prefix: new HarmonyMethod(patch, nameof(DrawFrames)) { priority = Priority.Low });
        var capture = new HarmonyMethod(patch, nameof(CaptureMesh));
        batch.Patch(upper, transpiler: capture);
        batch.Patch(lower, transpiler: capture);
        MapDrawerCacheLifetime.Register(batch, () => _frames = new(), Release);
    }

    private static void Release()
    {
        _frames = null;
        _drawnMesh = default;
        _capture = false;
    }

    private static IEnumerable<CodeInstruction> CaptureMesh(IEnumerable<CodeInstruction> instructions)
    {
        var draw = PatchGuard.RequireMethod(typeof(LazyCombinedMesh), nameof(LazyCombinedMesh.DrawInstanced),
            new[] { typeof(FrameDrawOptionsNoLOD), typeof(IMaterialReference), typeof(Matrix4x4), typeof(bool),
                typeof(ShadowToken), typeof(ShadowToken) }, typeof(void));
        var body = instructions.ToList();
        var match = body.Single(op => op.Calls(draw));
        match.opcode = OpCodes.Call;
        match.operand = PatchGuard.RequireOwnedHook(typeof(IslandFrameDrawCache), nameof(DrawAndRemember));
        return body;
    }

    private static void DrawAndRemember(LazyCombinedMesh mesh, FrameDrawOptionsNoLOD options, IMaterialReference material,
        Matrix4x4 transform, bool culling, ShadowToken castShadows, ShadowToken receiveShadows)
    {
        mesh.DrawInstanced(options, material, transform, culling, castShadows, receiveShadows);
        if (_capture)
            _drawnMesh = new FrameMesh(mesh, transform);
    }

    private static bool DrawFrames(IslandFramesDrawer __instance, FrameDrawOptionsNoLOD __0, MapCullResult __1,
        IslandChunkPlatformFramesCache ___PlatformFramesCache, GraphicSettings ___GraphicSettings,
        IslandUpperFramesGenerator ___UpperFramesGenerator, IslandLowerFramesGenerator ___LowerFramesGenerator)
    {
        if (_frames == null)
            return true;
        if (__0.InOverviewMode)
            return false;

        var chunks = __1.Chunks;
        var cache = _frames.GetValue(__instance, static _ => new FrameCache());
        bool fullDetail = (GraphicsIslandDetails)___GraphicSettings.IslandDetails >= GraphicsIslandDetails.Medium;
        cache.Prepare(chunks.Count, fullDetail, _dirty(___PlatformFramesCache).Count != 0);
        ___PlatformFramesCache.UpdateDirtyChunks();
#pragma warning disable CS0618 // 材质仍由当前帧主题和 LOD 决定。
        var materials = __0.Theme.BaseResources.IslandMaterial;
#pragma warning restore CS0618
        try
        {
            for (int i = 0; i < chunks.Count; i++)
            {
                var chunk = chunks[i];
                var lod = chunk.LOD;
                var material = materials[lod.IslandMaterialLOD];
                bool culling = !chunk.FullyVisibleInFrustum;
                ref var frame = ref cache.Frames[i];
                if (frame.Matches(chunk))
                {
                    frame.Upper.Mesh?.DrawInstanced(__0, material, frame.Upper.Transform, culling, lod.IslandShadows, lod.IslandShadows);
                    frame.Lower.Mesh?.DrawInstanced(__0, material, frame.Lower.Transform, culling, lod.IslandDecorationShadows, lod.IslandShadows);
                    continue;
                }

                short layer = chunk.Chunk_G.z;
                var entry = ___PlatformFramesCache.GetEntry(chunk.Chunk_G);
                // 原版生成器决定网格是否存在。保留惰性组合和它使用的当帧预算。
                _capture = true;
                _drawnMesh = default;
                ___UpperFramesGenerator.DrawFrameMesh(__0, chunk.Chunk_L, chunk.IslandRotation, chunk.Chunk_G, chunk.Definition,
                    material, lod, entry.RenderLayer1, entry.RenderLayer2 && layer <= 1,
                    fullDetail && entry.RenderLayer3 && layer <= 0, fullDetail, culling);
                var upper = _drawnMesh;
                _drawnMesh = default;
                if (fullDetail && entry.FrameDepth != IslandPlatformChunkFrameDepth.None && layer <= 0)
                    ___LowerFramesGenerator.DrawFrameMesh(__0, chunk.IslandRotation, chunk.Chunk_G, material, lod,
                        entry.FrameDepth, entry.ConnectionTop, entry.ConnectionRight, culling);
                frame = new Frame(chunk, upper, _drawnMesh);
                _capture = false;
            }
        }
        finally
        {
            _drawnMesh = default;
            _capture = false;
        }
        return false;
    }

    private readonly struct FrameMesh
    {
        internal readonly LazyCombinedMesh? Mesh;
        internal readonly Matrix4x4 Transform;

        internal FrameMesh(LazyCombinedMesh mesh, Matrix4x4 transform) => (Mesh, Transform) = (mesh, transform);
    }

    private readonly struct Frame
    {
        private readonly GlobalChunkCoordinate _chunk;
        private readonly IslandId _island;
        private readonly IIslandDefinition? _definition;
        private readonly ChunkVector _local;
        private readonly GridRotation _rotation;
        private readonly int _lod;
        internal readonly FrameMesh Upper;
        internal readonly FrameMesh Lower;

        internal Frame(ChunkCullResult chunk, FrameMesh upper, FrameMesh lower)
        {
            _chunk = chunk.Chunk_G;
            _island = chunk.IslandId;
            _definition = chunk.Definition;
            _local = chunk.Chunk_L;
            _rotation = chunk.IslandRotation;
            _lod = chunk.LOD.IslandLOD;
            Upper = upper;
            Lower = lower;
        }

        internal bool Matches(ChunkCullResult chunk) => _definition != null &&
            _chunk == chunk.Chunk_G && _island == chunk.IslandId && ReferenceEquals(_definition, chunk.Definition) &&
            _local.Equals(chunk.Chunk_L) && _rotation.Equals(chunk.IslandRotation) && _lod == chunk.LOD.IslandLOD;
    }

    private sealed class FrameCache
    {
        private bool _fullDetail;
        internal Frame[] Frames = Array.Empty<Frame>();

        internal void Prepare(int count, bool fullDetail, bool dirty)
        {
            if (Frames.Length < count)
                Array.Resize(ref Frames, Math.Max(count, Frames.Length * 2));
            if (!dirty && _fullDetail == fullDetail)
                return;
            Array.Clear(Frames, 0, Frames.Length);
            _fullDetail = fullDetail;
        }
    }
}
