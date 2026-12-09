using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Game.Core.Coordinates;
using Game.Core.Rendering;
using Game.Core.Rendering.Culling;
using HarmonyLib;
using Unity.Mathematics;
using UnityEngine;

namespace Shapez2Performance;

internal static class IslandShadowDrawCache
{
    internal const string DisableArgument = "--mlj-perf-original-island-shadow-draw-cache";
    private static AccessTools.FieldRef<InstancedMeshManager, Dictionary<ulong, InstancedMeshRenderer>> _renderers = null!;
    private static ConditionalWeakTable<IslandShadowsDrawer, ShadowCache>? _caches;

    internal static void Install(PatchBatch batch)
    {
        if (Array.IndexOf(Environment.GetCommandLineArgs(), DisableArgument) >= 0)
            return;

        Type drawer = typeof(IslandShadowsDrawer);
        var draw = PatchGuard.RequireMethod(drawer, nameof(IslandShadowsDrawer.Draw),
            new[] { typeof(FrameDrawOptionsNoLOD), typeof(MapCullResult) }, typeof(void));
        PatchGuard.RequireBody(draw, "get_InOverviewMode", "TryGetIsland", "ShouldRenderPlatformContentsAtLayer",
            "ShadowOffsetPlatform", "ShadowOffsetNormal", "TranslateScale", "InstancedMeshManager.Add");
        var add = PatchGuard.RequireMethod(typeof(InstancedMeshManager), nameof(InstancedMeshManager.Add),
            new[] { typeof(IMeshReference), typeof(IMaterialReference), typeof(Matrix4x4), typeof(ShadowToken), typeof(ShadowToken) }, typeof(void));
        PatchGuard.RequireBody(add, "Renderers", "GenerateHash", "AddInstance");
        _renderers = AccessTools.FieldRefAccess<InstancedMeshManager, Dictionary<ulong, InstancedMeshRenderer>>(
            PatchGuard.RequireField(typeof(InstancedMeshManager), "Renderers", typeof(Dictionary<ulong, InstancedMeshRenderer>)));
        MapDrawerCacheLifetime.BindIslandRevision();
        batch.Patch(draw, prefix: new HarmonyMethod(typeof(IslandShadowDrawCache), nameof(Draw)) { priority = Priority.Low });
        MapDrawerCacheLifetime.Register(batch, () => _caches = new(), Release);
    }

    private static void Release() => _caches = null;

    private static bool Draw(IslandShadowsDrawer __instance, FrameDrawOptionsNoLOD __0, MapCullResult __1,
        IIslandModelAccessor ___Map, GraphicSettings ___GraphicSettings)
    {
        if (_caches == null || ___Map is not MapModel map)
            return true;
        if (__0.InOverviewMode || ___GraphicSettings.ShaderQuality.Value <= GraphicsShaderQuality.Low)
            return false;

        var cache = _caches.GetValue(__instance, static _ => new ShadowCache());
        var chunks = __1.Chunks;
        short layer = __0.Viewport.IslandLayer;
        cache.Prepare(MapDrawerCacheLifetime.IslandRevision(map), layer, chunks.Count);
        var mesh = GeometryHelpers.PlaneMesh;
#pragma warning disable CS0618 // 沿用当前帧的主题及渲染器。
        var material = __0.Theme.BaseResources.IslandShadowsMaterial;
#pragma warning restore CS0618
        var manager = __0.Renderers.UI;
        InstancedMeshRenderer? renderer = null;
        for (int i = 0; i < chunks.Count; i++)
        {
            var chunk = chunks[i];
            GlobalChunkCoordinate source = chunk.Chunk_G;
            if (source.z <= layer || !__0.ShouldRenderPlatformContentsAtLayer(source.z))
                continue;
            ref var slot = ref cache.Slots[i];
            if (!slot.Valid || slot.Source != source || slot.Island != chunk.IslandId)
                slot = FindShadow(map, source, chunk.IslandId, layer);
            if (!slot.Visible)
                continue;

            if (renderer == null)
            {
                // 首个实例沿用原版注册次序，后续实例追加到同一渲染器和原版批次。
                manager.Add(mesh, material, slot.Transform, ShadowToken.Off, ShadowToken.Off);
                ulong key = DrawCallHash.GenerateHash(mesh.InstanceId, material.InstanceId, ShadowToken.Off, ShadowToken.Off);
                _renderers(manager).TryGetValue(key, out renderer);
            }
            else
            {
                renderer.AddInstance(slot.Transform);
            }
        }
        return false;
    }

    private static Shadow FindShadow(MapModel map, GlobalChunkCoordinate source, IslandId island, short layer)
    {
        var position = source;
        float offset = IslandShadowsDrawer.ShadowOffsetNormal;
        for (short z = (short)(source.z - 1); z >= layer; z--)
        {
            position.z = z;
            if (!map.TryGetIsland(position, out var below))
                continue;
            if (below.Id == island)
                return new Shadow(source, island, false, default);
            offset = IslandShadowsDrawer.ShadowOffsetPlatform;
            break;
        }
        var transform = FastMatrix.TranslateScale(position.ToCenter_W(offset), new float3(IslandShadowsDrawer.ShadowRadius));
        return new Shadow(source, island, true, transform);
    }

    private readonly struct Shadow
    {
        internal readonly GlobalChunkCoordinate Source;
        internal readonly IslandId Island;
        internal readonly bool Valid;
        internal readonly bool Visible;
        internal readonly Matrix4x4 Transform;

        internal Shadow(GlobalChunkCoordinate source, IslandId island, bool visible, Matrix4x4 transform)
        {
            Source = source;
            Island = island;
            Valid = true;
            Visible = visible;
            Transform = transform;
        }
    }

    private sealed class ShadowCache
    {
        internal Shadow[] Slots = Array.Empty<Shadow>();
        private long _revision;
        private short _layer;

        internal void Prepare(long revision, short layer, int count)
        {
            if (Slots.Length < count)
                Array.Resize(ref Slots, Math.Max(count, Slots.Length * 2));
            if (_revision == revision && _layer == layer)
                return;
            Array.Clear(Slots, 0, Slots.Length);
            _revision = revision;
            _layer = layer;
        }
    }
}
