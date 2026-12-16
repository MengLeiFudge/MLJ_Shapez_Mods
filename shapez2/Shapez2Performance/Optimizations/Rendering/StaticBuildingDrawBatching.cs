using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Core.Collections.Scoped;
using Game.Core.Rendering.Instancing;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static class StaticBuildingDrawBatching
{
    internal const string DisableArgument = "--mlj-perf-original-static-building-batching";

    private static ConditionalWeakTable<LazyCombinedMesh, CompiledGroups>? _cache;
    private static AccessTools.FieldRef<InstancedMeshManager, Dictionary<ulong, InstancedMeshRenderer>> _renderers = null!;
    private static AccessTools.FieldRef<LazyCombinedMesh, ScopedList<IntermediaryCombineInstance>> _meshes = null!;
    private static MethodInfo _draw = null!;

    internal static void Install(PatchBatch batch)
    {
        Type lazy = typeof(LazyCombinedMesh);
        _draw = PatchGuard.RequireMethod(lazy, nameof(LazyCombinedMesh.Draw), new[]
        {
            typeof(FrameDrawOptionsNoLOD), typeof(IMaterialReference), typeof(RenderCategory),
            typeof(bool), typeof(ShadowToken), typeof(ShadowToken),
        }, typeof(void));
        MethodInfo dispose = PatchGuard.RequireMethod(lazy, nameof(LazyCombinedMesh.Dispose), Type.EmptyTypes, typeof(void));
        _meshes = AccessTools.FieldRefAccess<LazyCombinedMesh, ScopedList<IntermediaryCombineInstance>>(
            PatchGuard.RequireField(lazy, "Meshes", typeof(ScopedList<IntermediaryCombineInstance>)));
        PatchGuard.RequireField(lazy, "CombinedMesh", typeof(CombinedTemporaryMesh));
        PatchGuard.RequireField(lazy, "ShouldCombine", typeof(bool));
        _renderers = AccessTools.FieldRefAccess<InstancedMeshManager, Dictionary<ulong, InstancedMeshRenderer>>(
            PatchGuard.RequireField(typeof(InstancedMeshManager), "Renderers", typeof(Dictionary<ulong, InstancedMeshRenderer>)));

        PatchGuard.RequireBody(_draw, "CombinedMesh", "ShouldCombine", "Meshes", "TestPlanesAABB", "Add");
        PatchGuard.RequireBody(dispose, "Meshes", "CombinedMesh");

        batch.Patch(_draw, prefix: new HarmonyMethod(typeof(StaticBuildingDrawBatching), nameof(DrawGrouped)));
        batch.Patch(dispose, postfix: new HarmonyMethod(typeof(StaticBuildingDrawBatching), nameof(ReleaseMesh)));
        MapDrawerCacheLifetime.Register(batch, () => _cache = new(), () => _cache = null);
    }

    private static void ReleaseMesh(LazyCombinedMesh __instance) => _cache?.Remove(__instance);

    private static bool DrawGrouped(LazyCombinedMesh __instance, FrameDrawOptionsNoLOD __0, IMaterialReference __1,
        bool __3, ShadowToken __4, ShadowToken __5,
        ScopedList<IntermediaryCombineInstance>? ___Meshes, CombinedTemporaryMesh? ___CombinedMesh, bool ___ShouldCombine)
    {
        if (___CombinedMesh != null || ___ShouldCombine || ___Meshes == null || ___Meshes.Count == 0 ||
            __1 == null || __1.Empty || _cache == null)
            return true;

        CompiledGroups compiled = _cache.GetValue(__instance, static mesh => Compile(_meshes(mesh)));
        if (!compiled.Valid)
            return true;

        InstancedMeshManager manager = __0.Renderers.LazyMesh;
        var renderers = _renderers(manager);
        MaterialInstanceId materialId = __1.InstanceId;
        Plane[] planes = __0.CameraPlanes;
        MeshGroup[] groups = compiled.Groups;

        for (int g = 0; g < groups.Length; g++)
        {
            ref readonly MeshGroup group = ref groups[g];
            if (__3 && !GeometryUtility.TestPlanesAABB(planes, group.GroupBounds))
                continue;

            ulong key = DrawCallHash.GenerateHash(group.Mesh.InstanceId, materialId, __4, __5);
            renderers.TryGetValue(key, out InstancedMeshRenderer? renderer);
            Matrix4x4[] transforms = group.Transforms;

            if (!__3)
            {
                int start = 0;
                if (renderer == null)
                {
                    manager.Add(group.Mesh, __1, transforms[0], __4, __5);
                    if (!renderers.TryGetValue(key, out renderer))
                    {
                        for (int i = 1; i < transforms.Length; i++)
                            manager.Add(group.Mesh, __1, transforms[i], __4, __5);
                        continue;
                    }
                    start = 1;
                }
                for (int i = start; i < transforms.Length; i++)
                    renderer.AddInstance(transforms[i]);
            }
            else
            {
                Bounds[] bounds = group.InstanceBounds;
                for (int i = 0; i < transforms.Length; i++)
                {
                    if (!GeometryUtility.TestPlanesAABB(planes, bounds[i]))
                        continue;
                    if (renderer == null)
                    {
                        manager.Add(group.Mesh, __1, transforms[i], __4, __5);
                        renderers.TryGetValue(key, out renderer);
                    }
                    else
                    {
                        renderer.AddInstance(transforms[i]);
                    }
                }
            }
        }
        return false;
    }

    private static CompiledGroups Compile(ScopedList<IntermediaryCombineInstance> source)
    {
        int count = source.Count;
        var byMesh = new Dictionary<MeshInstanceId, GroupBuilder>(Math.Min(count, 16));
        var order = new List<GroupBuilder>(Math.Min(count, 16));

        for (int i = 0; i < count; i++)
        {
            IntermediaryCombineInstance item = source[i];
            IMeshReference mesh = item.Mesh;
            if (mesh == null || mesh.IsEmpty)
                return CompiledGroups.Invalid;

            MeshInstanceId meshId = mesh.InstanceId;
            if (!byMesh.TryGetValue(meshId, out var builder))
            {
                builder = new GroupBuilder(mesh, mesh.GetMeshInternal().bounds);
                byMesh.Add(meshId, builder);
                order.Add(builder);
            }
            else if (!ReferenceEquals(builder.Mesh, mesh))
            {
                return CompiledGroups.Invalid;
            }
            builder.Add(item.Transform);
        }

        var groups = new MeshGroup[order.Count];
        for (int i = 0; i < order.Count; i++)
            groups[i] = order[i].Build();
        return new CompiledGroups(groups);
    }

    private sealed class GroupBuilder
    {
        internal readonly IMeshReference Mesh;
        private readonly Bounds _localBounds;
        private readonly List<Matrix4x4> _transforms = new();
        private readonly List<Bounds> _bounds = new();
        private Bounds _groupBounds;

        internal GroupBuilder(IMeshReference mesh, Bounds localBounds)
        {
            Mesh = mesh;
            _localBounds = localBounds;
        }

        internal void Add(Matrix4x4 transform)
        {
            Bounds world = _localBounds.TransformBounds(transform);
            if (_transforms.Count == 0)
                _groupBounds = world;
            else
                _groupBounds.Encapsulate(world);
            _transforms.Add(transform);
            _bounds.Add(world);
        }

        internal MeshGroup Build() => new(Mesh, _transforms.ToArray(), _bounds.ToArray(), _groupBounds);
    }

    private readonly struct MeshGroup
    {
        internal readonly IMeshReference Mesh;
        internal readonly Matrix4x4[] Transforms;
        internal readonly Bounds[] InstanceBounds;
        internal readonly Bounds GroupBounds;

        internal MeshGroup(IMeshReference mesh, Matrix4x4[] transforms, Bounds[] instanceBounds, Bounds groupBounds)
        {
            Mesh = mesh;
            Transforms = transforms;
            InstanceBounds = instanceBounds;
            GroupBounds = groupBounds;
        }
    }

    private sealed class CompiledGroups
    {
        internal static readonly CompiledGroups Invalid = new(Array.Empty<MeshGroup>(), valid: false);
        internal readonly MeshGroup[] Groups;
        internal readonly bool Valid;

        internal CompiledGroups(MeshGroup[] groups, bool valid = true)
        {
            Groups = groups;
            Valid = valid;
        }
    }
}
