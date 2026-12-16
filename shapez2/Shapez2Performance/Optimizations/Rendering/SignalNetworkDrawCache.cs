using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game.Content.Features.Signals;
using Game.Core.Coordinates;
using Game.Core.Rendering.Culling;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static class SignalNetworkDrawCache
{
    internal const string DisableArgument = "--mlj-perf-original-signal-network-draw";

    private static readonly ConditionalWeakTable<SignalNetworkRenderer, RendererCache> Renderers = new();
    private static AccessTools.FieldRef<HashSet<SignalNetworkJunction>, int> _version = null!;
    private static Func<VisualThemeBaseResources, ISignal, IMaterialReference> _getMaterial = null!;
    [ThreadStatic] private static RendererCache? _current;

    internal static void Install(PatchBatch batch)
    {
        Type draw = typeof(SignalNetworkRenderer);
        Type hooks = typeof(DrawHook);
        Type parent = typeof(StatelessSimulationRenderer<ConnectableSignalNetwork, SignalNetworkSimulation>);
        MethodInfo drawLayer = PatchGuard.RequireBody(PatchGuard.RequireMethod(parent, "Draw",
            new[] { typeof(FrameDrawOptionsNoLOD), typeof(MapCullResult) }, typeof(void)), "OnDrawDynamic", "TestPlanesAABB", "Chunks");
        Type entity = parent.GetNestedType("Entity", BindingFlags.NonPublic)!.MakeGenericType(typeof(ConnectableSignalNetwork), typeof(SignalNetworkSimulation));
        MethodInfo drawNetwork = PatchGuard.RequireBody(PatchGuard.RequireMethod(draw, "OnDrawDynamic",
            new[] { entity.MakeByRefType(), typeof(FrameDrawOptions) }, typeof(void)),
            "get_LastOutput", "Junctions", "WireIds", "BridgeIds", "DrawWire", "DrawBridge");
        _getMaterial = AccessTools.MethodDelegate<Func<VisualThemeBaseResources, ISignal, IMaterialReference>>(
            PatchGuard.RequireMethod(draw, "GetWireActiveMaterial", new[] { typeof(VisualThemeBaseResources), typeof(ISignal) }, typeof(IMaterialReference)));
        _version = AccessTools.FieldRefAccess<HashSet<SignalNetworkJunction>, int>(
            PatchGuard.RequireField(typeof(HashSet<SignalNetworkJunction>), "_version", typeof(int)));

        batch.Patch(drawLayer, prefix: new HarmonyMethod(typeof(SignalNetworkDrawCache), nameof(BeginDraw)),
            finalizer: new HarmonyMethod(typeof(SignalNetworkDrawCache), nameof(EndDraw)));
        batch.Patch(drawNetwork, prefix: new HarmonyMethod(hooks, "DrawNetwork"));
        batch.OnCommit(static () => { }, Renderers.Clear);
    }

    private static void BeginDraw(object __instance, MapCullResult __1, out RendererCache? __state)
    {
        __state = _current;
        if (__instance is SignalNetworkRenderer renderer)
        {
            var cache = Renderers.GetValue(renderer, static _ => new RendererCache());
            if (cache.Cull == null)
            {
                cache.Cull = __1;
                cache.Indexed = false;
                _current = cache;
                return;
            }
        }
        _current = null;
    }

    private static void EndDraw(RendererCache? __state)
    {
        if (_current != null)
            _current.Cull = null;
        _current = __state;
    }

    private abstract class DrawHook : SignalNetworkRenderer
    {
        private DrawHook() : base(Array.Empty<BuildingDefinitionId>(), Array.Empty<BuildingDefinitionId>()) { }

        private static bool DrawNetwork(in Entity __0, FrameDrawOptions __1,
            HashSet<BuildingDefinitionId> ___WireIds, HashSet<BuildingDefinitionId> ___BridgeIds)
        {
            if (_current is not { } cache)
                return true;
            ISignal? output = __0.Simulation.LastOutput;
            if (output != null)
                cache.Draw(__0.LocalizedSimulation, ___WireIds, ___BridgeIds, output, __1);
            return false;
        }
    }

    private sealed class RendererCache
    {
        internal MapCullResult? Cull;
        internal bool Indexed;
        private readonly HashSet<GlobalChunkCoordinate> _visible = new();
        private readonly List<Bucket> _matches = new();
        private readonly ConditionalWeakTable<ConnectableSignalNetwork, NetworkCache> _networks = new();

        internal void Draw(ConnectableSignalNetwork network, HashSet<BuildingDefinitionId> wireIds,
            HashSet<BuildingDefinitionId> bridgeIds, ISignal output, FrameDrawOptions options)
        {
            var cache = _networks.GetValue(network, static _ => new NetworkCache());
            int version = _version(network.Junctions);
            if (cache.Buckets == null || cache.Version != version)
                cache.Rebuild(network.Junctions, version, wireIds, bridgeIds);
            var buckets = cache.Buckets!;
            if (buckets.Count == 0)
                return;
            if (buckets.Count > 1 && !Indexed)
            {
                _visible.Clear();
                foreach (var chunk in Cull!.Chunks)
                    if (chunk.LOD.ShouldDrawDynamicBuildingSimulations && options.ShouldRenderPlatformContentsAtLayer(chunk.Chunk_G.z))
                        _visible.Add(chunk.Chunk_G);
                Indexed = true;
            }

#pragma warning disable CS0618 // 保留原版绘制使用的当前主题。
            var resources = options.Theme.BaseResources;
#pragma warning restore CS0618
            IMaterialReference active = _getMaterial(resources, output);
            if (buckets.Count > 1 && _visible.Count < buckets.Count)
            {
                // 裁剪顺序随镜头变化，反查后按网络里首次遇到区块的顺序提交。
                try
                {
                    foreach (var chunk in _visible)
                        if (buckets.TryGetValue(chunk, out var match) && match.Items != null)
                            _matches.Add(match);
                    _matches.Sort(static (a, b) => a.Order.CompareTo(b.Order));
                    foreach (var match in _matches)
                        DrawItems(match.Items!);
                }
                finally
                {
                    _matches.Clear();
                }
                return;
            }
            foreach (var bucket in buckets)
                if (bucket.Value.Items is { } items && (buckets.Count == 1 || _visible.Contains(bucket.Key)))
                    DrawItems(items);

            void DrawItems(List<DrawItem> items)
            {
                foreach (var item in items)
                {
                    if (item.Support.TryGet(options.LOD.BuildingLOD, out var mesh))
                    {
                        IMaterialReference material = resources.BuildingMaterial[options.LOD.BuildingMaterialLOD];
                        options.Renderers.Buildings.Add(mesh, material, item.Transform, options.LOD.Shadows, options.LOD.Shadows);
                    }
                    if (item.Active.TryGet(options.LOD.BuildingLOD, out var activeMesh))
                        options.Renderers.DynamicBuildingParts.Add(activeMesh, active, item.Transform, options.LOD.Shadows, options.LOD.Shadows);
                }
            }
        }
    }

    private readonly struct Bucket
    {
        internal readonly int Order;
        internal readonly List<DrawItem>? Items;

        internal Bucket(int order, List<DrawItem>? items) => (Order, Items) = (order, items);
    }

    private sealed class NetworkCache
    {
        internal int Version;
        internal Dictionary<GlobalChunkCoordinate, Bucket>? Buckets;

        internal void Rebuild(HashSet<SignalNetworkJunction> junctions, int version,
            HashSet<BuildingDefinitionId> wireIds, HashSet<BuildingDefinitionId> bridgeIds)
        {
            var buckets = new Dictionary<GlobalChunkCoordinate, Bucket>();
            foreach (var junction in junctions)
            {
                var building = junction.Building;
                var transform = building.Transform;
                var id = building.Definition.Id;
                var chunk = transform.Position.ToChunkCoordinate();
                if (!buckets.TryGetValue(chunk, out var bucket))
                    buckets.Add(chunk, bucket = new Bucket(buckets.Count, null));
                ILODMesh support, active;
                if (wireIds.Contains(id))
                {
                    var wire = building.Definition.CustomDrawDataAs<IWireDrawData>();
                    support = wire.WireSupportMesh;
                    active = wire.WireActiveMesh;
                }
                else if (bridgeIds.Contains(id))
                {
                    var bridge = building.Definition.CustomDrawDataAs<IWireBridgeDrawData>();
                    support = bridge.WireSupportMesh;
                    active = junction.Pivots[0].Direction.Axis == transform.Rotation.ToTileDirection().Axis
                        ? bridge.WireLowerBridgeActiveMesh : bridge.WireUpperBridgeActiveMesh;
                }
                else
                    continue;

                if (bucket.Items == null)
                    buckets[chunk] = bucket = new Bucket(bucket.Order, new List<DrawItem>());
                bucket.Items!.Add(new DrawItem(support, active, FastMatrix.TranslateRotate(transform.Position.ToCenter_W(), transform.Rotation)));
            }
            // The HashSet version changes on add, remove and clear, including during network splits and merges.
            Buckets = buckets;
            Version = version;
        }
    }

    private readonly struct DrawItem
    {
        internal readonly ILODMesh Support;
        internal readonly ILODMesh Active;
        internal readonly Matrix4x4 Transform;

        internal DrawItem(ILODMesh support, ILODMesh active, Matrix4x4 transform)
        {
            Support = support;
            Active = active;
            Transform = transform;
        }
    }
}
