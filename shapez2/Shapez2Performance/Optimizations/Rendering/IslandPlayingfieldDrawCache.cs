using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection.Emit;
using Core.Collections.Disposables;
using System.Reflection;
using System.Runtime.CompilerServices;
using Core.Collections.Scoped;
using Game.Core.Coordinates;
using Game.Core.Rendering.Culling;
using Game.Core.Rendering.Islands.PlayingField;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static class IslandPlayingfieldDrawCache
{
    internal const string DisableArgument = "--mlj-perf-original-island-playingfield-draw";

    private static readonly ConditionalWeakTable<IslandPlayingfieldDrawer, Dictionary<IslandId, Geometry>> Geometries = new();
    private static Func<IslandPlayingfieldDrawer, IslandId, object> _customEntry = null!;
    private static Func<object, bool> _cached = null!;
    private static Func<object, IMeshReference> _fieldMesh = null!;
    private static Func<object, ICombinedTemporaryMesh> _decorations = null!;
    private static Action<object, TemporaryMeshReference, CombinedTemporaryMesh> _assign = null!;
    private static MethodInfo _draw = null!;

    internal static void Install(PatchBatch batch)
    {
        Type type = typeof(IslandPlayingfieldDrawer);
        Type patch = typeof(IslandPlayingfieldDrawCache);
        _draw = PatchGuard.RequireBody(PatchGuard.RequireMethod(type, nameof(IslandPlayingfieldDrawer.Draw),
            new[] { typeof(FrameDrawOptionsNoLOD), typeof(MapCullResult) }, typeof(void)), "Renderers", "TryGetTilesWithVoid",
            "get_IsCached", "GenerateLocal", "Assign", "TransformBounds", "Draw_RenderVoid", "DrawInstanced");
        Type entry = PatchGuard.RequireType("Game.Core.Rendering.Islands.PlayingField.IslandPlayingfieldDrawer+CustomCacheEntry, SPZGameAssembly");
        Type dictionary = typeof(Core.Collections.Disposables.DisposableDictionary<,>).MakeGenericType(typeof(IslandId), entry);
        FieldInfo cache = PatchGuard.RequireField(type, "Cache", dictionary);
        MethodInfo index = PatchGuard.RequireMethod(dictionary.BaseType!, "get_Item", new[] { typeof(IslandId) }, entry);
        var drawer = Expression.Parameter(type, "drawer");
        var id = Expression.Parameter(typeof(IslandId), "id");
        _customEntry = Expression.Lambda<Func<IslandPlayingfieldDrawer, IslandId, object>>(
            Expression.Convert(Expression.Call(Expression.Field(drawer, cache), index, id), typeof(object)), drawer, id).Compile();
        _cached = BindGetter<bool>(entry, "get_IsCached");
        _fieldMesh = BindGetter<IMeshReference>(entry, "get_CachedFieldMesh");
        _decorations = BindGetter<ICombinedTemporaryMesh>(entry, "get_CachedDecorationsMesh");
        MethodInfo assign = PatchGuard.RequireBody(PatchGuard.RequireMethod(entry, "Assign",
            new[] { typeof(TemporaryMeshReference), typeof(CombinedTemporaryMesh) }, typeof(void)), "Clear", "set_IsCached");
        var item = Expression.Parameter(typeof(object), "entry");
        var mesh = Expression.Parameter(typeof(TemporaryMeshReference), "mesh");
        var details = Expression.Parameter(typeof(CombinedTemporaryMesh), "details");
        _assign = Expression.Lambda<Action<object, TemporaryMeshReference, CombinedTemporaryMesh>>(
            Expression.Call(Expression.Convert(item, entry), assign, mesh, details), item, mesh, details).Compile();

        MethodInfo unregister = PatchGuard.RequireBody(PatchGuard.RequireMethod(type, nameof(IslandPlayingfieldDrawer.UnregisterIsland),
            new[] { typeof(IslandModel) }, typeof(void)), "Cache", "Remove", "Dispose");
        MethodInfo dispose = PatchGuard.RequireBody(PatchGuard.RequireMethod(type, nameof(IDisposable.Dispose),
            Type.EmptyTypes, typeof(void)), "Cache", "Dispose");
        batch.Patch(_draw, prefix: new HarmonyMethod(patch, nameof(Draw)) { priority = Priority.Last });
        batch.Patch(unregister, postfix: new HarmonyMethod(patch, nameof(Unregister)));
        batch.Patch(dispose, transpiler: new HarmonyMethod(patch, nameof(ReplaceCacheDisposal)),
            postfix: new HarmonyMethod(patch, nameof(Dispose)));
        batch.OnCommit(static () => { }, Geometries.Clear);
    }

    private static IEnumerable<CodeInstruction> ReplaceCacheDisposal(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        Type entry = PatchGuard.RequireType("Game.Core.Rendering.Islands.PlayingField.IslandPlayingfieldDrawer+CustomCacheEntry, SPZGameAssembly");
        Type dictionary = typeof(DisposableDictionary<,>).MakeGenericType(typeof(IslandId), entry);
        var dispose = PatchGuard.RequireMethod(dictionary, nameof(IDisposable.Dispose), Type.EmptyTypes, typeof(void));
        var cache = PatchGuard.RequireField(typeof(IslandPlayingfieldDrawer), "Cache", dictionary);
        int at = body.FindIndex(op => op.Calls(dispose));
        if (at < 1 || !body[at - 1].LoadsField(cache) || at != body.FindLastIndex(op => op.Calls(dispose)))
            throw new InvalidOperationException("平台地面缓存的释放调用已改变。");
        body[at].opcode = OpCodes.Call;
        body[at].operand = PatchGuard.RequireOwnedHook(typeof(IslandPlayingfieldDrawCache), nameof(DisposeEntries)).MakeGenericMethod(entry);
        return body;
    }

    private static void DisposeEntries<T>(DisposableDictionary<IslandId, T> cache) where T : class, IDisposable
    {
        // 原版每次删除后都从第一个槽位重新扫描。私有条目只释放自己的网格，按同一键序逐项删除。
        if (cache.Count < 256)
        {
            cache.Dispose();
            return;
        }
        var keys = new IslandId[cache.Count];
        cache.Keys.CopyTo(keys, 0);
        AggregateException? error = null;
        foreach (var key in keys)
        {
            try { cache[key]?.Dispose(); }
            catch (Exception exception) { error = new AggregateException(error ?? exception); }
            cache.Remove(key);
        }
        if (error != null)
            throw error.Flatten();
    }

    private static Func<object, T> BindGetter<T>(Type entry, string name)
    {
        MethodInfo getter = PatchGuard.RequireMethod(entry, name, Type.EmptyTypes, typeof(T));
        var item = Expression.Parameter(typeof(object), "entry");
        return Expression.Lambda<Func<object, T>>(Expression.Call(Expression.Convert(item, entry), getter), item).Compile();
    }

    private static void Unregister(IslandPlayingfieldDrawer __instance, IslandModel __0)
    {
        if (Geometries.TryGetValue(__instance, out var entries))
            entries.Remove(__0.Id);
    }

    private static void Dispose(IslandPlayingfieldDrawer __instance) => Geometries.Remove(__instance);

    private static bool Draw(IslandPlayingfieldDrawer __instance, FrameDrawOptionsNoLOD __0, MapCullResult __1,
        MapPlayingfieldVoidTileTracker ___VoidTileTracker, IslandPlayingfieldMeshGenerator ___Generator,
        IslandPlayingfieldLayoutCache ___LayoutCache, IslandPlayingFieldLayersDrawer ___PlayingFieldLayersDrawer, GraphicSettings ___GraphicSettings)
    {
        if (PerformanceRuntime.HasExternalPatches(_draw) || Application.isEditor)
            return true;
        if (__0.InOverviewMode)
            return false;

#pragma warning disable CS0618 // 保留原版绘制使用的当前主题。
        var theme = __0.Theme;
#pragma warning restore CS0618
        var resources = theme.BaseResources;
        var entries = Geometries.GetValue(__instance, static _ => new Dictionary<IslandId, Geometry>());
        bool renderContours = ___GraphicSettings.ShaderQuality.Value >= GraphicsShaderQuality.Medium;
        bool extremeShadows = (GraphicsShadowQuality)___GraphicSettings.ShadowQuality >= GraphicsShadowQuality.Extreme;
        bool drawLayers = __0.Player.InteractionState.BaseState == PlayerInteractionBaseState.Buildings && __0.Viewport.InterpolatedBuildingLayer > 0.001f;
        foreach (var island in __1.Islands)
        {
            if (!entries.TryGetValue(island.IslandId, out var geometry) || !geometry.Transform.Equals(island.Transform) ||
                !ReferenceEquals(geometry.Definition, island.Definition))
                entries[island.IslandId] = geometry = new Geometry(island);
            if (!geometry.RenderPlayingfield)
                continue;

            var lod = island.LOD;
            var material = resources.PlayingFieldMaterial[lod.IslandMaterialLOD];
            var islandMaterial = resources.IslandMaterial[lod.IslandMaterialLOD];
            bool drawDetails = lod.IslandLOD <= 2 || island.CameraDistanceSquare < 10000f;
            if (drawLayers && __0.Viewport.IslandLayer == island.Transform.Position.z)
                ___PlayingFieldLayersDrawer.Draw(__0, island.Definition, island.Transform, lod, renderContours);
            var shadows = lod.IslandShadows.And(extremeShadows);
            bool cull = !island.FullyVisibleInFrustum;
            Matrix4x4 matrix = geometry.Matrix;

            if (!lod.ShouldRenderBuildingsAsPlanesOnly && ___VoidTileTracker.TryGetTilesWithVoid(island.IslandId, out var tiles))
            {
                object custom = _customEntry(__instance, island.IslandId);
                if (!_cached(custom))
                {
                    using var local = ScopedHashSet<IslandTileCoordinate>.Get();
                    foreach (var tile in tiles)
                        local.Add(tile.RotateAroundCenter(-island.Transform.Rotation));
                    ___Generator.GenerateLocal(island.Definition, local, out var field, out var details);
                    _assign(custom, field, details);
                }
                IMeshReference mesh = _fieldMesh(custom);
                if (cull && !GeometryUtility.TestPlanesAABB(__0.CameraPlanes, geometry.Bounds(mesh)))
                    continue;
                __0.Renderers.RegularNonInstanced.DrawMesh(mesh, material, matrix, RenderCategory.Playingfield, null, shadows, lod.Shadows);
                if (drawDetails)
                    _decorations(custom).Draw(__0, islandMaterial, matrix, RenderCategory.Playingfield, cull, null, ShadowToken.Off, ShadowToken.Off);
                if (lod.IslandLOD <= 2)
                    theme.Draw_RenderVoid(__0, island.Transform.Position, tiles);
                continue;
            }

            if (island.Definition.CustomData.TryGet<IOptimizedPlayingFieldMeshProvider>(out var optimized))
            {
                __0.Renderers.Playingfield.Add(optimized.OptimizedPlayingfieldMesh, material, matrix, shadows, lod.Shadows);
                continue;
            }
            var entry = ___LayoutCache.GetEntry(island.Definition.Id);
            if (entry.FieldMesh == null || (cull && !GeometryUtility.TestPlanesAABB(__0.CameraPlanes, geometry.Bounds(entry.FieldMesh))))
                continue;
            __0.Renderers.Playingfield.Add(entry.FieldMesh, material, matrix, shadows, lod.Shadows);
            if (drawDetails && entry.DecorationsMesh != null)
                entry.DecorationsMesh.DrawInstanced(__0, islandMaterial, __0.Renderers.Playingfield, matrix, cull, ShadowToken.Off, ShadowToken.Off);
        }
        return false;
    }

    private sealed class Geometry
    {
        internal readonly GlobalChunkTransform Transform;
        internal readonly IIslandDefinition Definition;
        internal readonly bool RenderPlayingfield;
        internal readonly Matrix4x4 Matrix;
        private IMeshReference? _mesh;
        private Bounds _worldBounds;

        internal Geometry(IslandCullResult island)
        {
            Transform = island.Transform;
            Definition = island.Definition;
            RenderPlayingfield = Definition.CustomData.Has<DrawPlayingFieldFlag>();
            Matrix = FastMatrix.TranslateRotate(Transform.Position.ToCenter_W(), Transform.Rotation);
        }

        internal Bounds Bounds(IMeshReference mesh)
        {
            if (!ReferenceEquals(mesh, _mesh))
            {
                _worldBounds = mesh.GetMeshInternal().bounds.TransformBounds(Matrix);
                _mesh = mesh;
            }
            return _worldBounds;
        }
    }
}
