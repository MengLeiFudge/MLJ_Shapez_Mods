using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game.Content.Features.Fluids;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using Game.Core.Rendering.Culling;
using Game.Core.Rendering.Trains;
using Game.Core.Simulation;
using Game.Core.Trains;
using HarmonyLib;
using Unity.Mathematics;
using UnityEngine;

namespace Shapez2Performance;

internal static class CargoExchangerDrawIndex
{
    internal const string DisableArgument = "--mlj-perf-original-cargo-exchanger-draw-index";
    private const int DrawRadius = 900;
    private const int BucketSize = 320;
    private const float BoundsExtent = 20f;
    private const int MinimumStations = 64;

    private delegate void DrawStation<T>(CargoExchangerDrawer drawer, FrameDrawOptionsNoLOD options,
        GlobalChunkCoordinate position, ICargoLoadUnloadStation<T> station, ICargoContainerDrawer<T> container,
        FillingContainerDrawer<T> filling, CargoExchangeVisualResources.HatchDrawData hatch, bool loading,
        IslandId island) where T : unmanaged, IEquatable<T>;

    private static DrawStation<FluidId> _drawFluid = null!;
    private static DrawStation<ShapeId> _drawShape = null!;
    private static ConditionalWeakTable<CargoExchangerDrawer, StationIndex>? _indices;
    [ThreadStatic] private static (CargoExchangerDrawer Drawer, Station Station)? _drawing;

    internal static void Install(PatchBatch batch)
    {
        if (Array.IndexOf(Environment.GetCommandLineArgs(), DisableArgument) >= 0)
            return;

        Type drawer = typeof(CargoExchangerDrawer);
        var draw = PatchGuard.RequireMethod(drawer, "DoDraw", new[] { typeof(FrameDrawOptionsNoLOD), typeof(MapCullResult) }, typeof(void));
        var rotation = PatchGuard.RequireMethod(drawer, "GetIslandRotationWithFlippingEmbed",
            new[] { typeof(GlobalChunkCoordinate), typeof(bool).MakeByRefType() }, typeof(GridRotation));
        PatchGuard.RequireBody(rotation, "GetIsland", "get_Rotation", "TryGet", "get_IsFlipped");
        var definition = drawer.GetMethods(PatchGuard.Declared).Single(method => method.Name == "DrawCargoExchanger" && method.IsGenericMethodDefinition);
        _drawFluid = BindDraw<FluidId>(definition, rotation);
        _drawShape = BindDraw<ShapeId>(definition, rotation);
        PatchGuard.RequireBody(draw, "两种货物各按装载、卸载顺序绘制",
            body => body.Where(op => op.operand is MethodInfo method && method.IsGenericMethod &&
                    method.GetGenericMethodDefinition().Equals(definition))
                .Select(op => ((MethodInfo)op.operand).GetGenericArguments()[0])
                .SequenceEqual(new[] { typeof(FluidId), typeof(FluidId), typeof(ShapeId), typeof(ShapeId) }));
        MapDrawerCacheLifetime.BindIslandRevision();
        DictionaryStamp<GlobalChunkCoordinate, TrainCargoLoaderSimulation<FluidId>>.Bind();
        DictionaryStamp<GlobalChunkCoordinate, TrainCargoUnloaderSimulation<FluidId>>.Bind();
        DictionaryStamp<GlobalChunkCoordinate, TrainCargoLoaderSimulation<ShapeId>>.Bind();
        DictionaryStamp<GlobalChunkCoordinate, TrainCargoUnloaderSimulation<ShapeId>>.Bind();
        batch.Patch(draw, prefix: new HarmonyMethod(typeof(CargoExchangerDrawIndex), nameof(Draw)) { priority = Priority.Low });
        batch.Patch(rotation, prefix: new HarmonyMethod(typeof(CargoExchangerDrawIndex), nameof(ReadRotation)));
        MapDrawerCacheLifetime.Register(batch, () => _indices = new(), Release);
    }

    private static DrawStation<T> BindDraw<T>(MethodInfo definition, MethodInfo rotation) where T : unmanaged, IEquatable<T>
    {
        var method = definition.MakeGenericMethod(typeof(T));
        var parameters = typeof(DrawStation<T>).GetMethod("Invoke")!.GetParameters().Skip(1).Select(p => p.ParameterType);
        if (method.ReturnType != typeof(void) || !method.GetParameters().Select(p => p.ParameterType).SequenceEqual(parameters))
            throw new MissingMethodException(method.DeclaringType?.FullName, method.Name);
        PatchGuard.RequireBody(method, "ShouldRenderPlatformContentsAtLayer", "TestPlanesAABB", "distancesq");
        PatchGuard.RequireBody(method, "原版车站距离与方向判断", body =>
            body.Any(op => Equals(op.operand, DrawRadius * DrawRadius) || Equals(op.operand, (float)(DrawRadius * DrawRadius))) &&
            body.Count(op => Equals(op.operand, BoundsExtent)) >= 3 &&
            body.Count(op => op.Calls(rotation)) == 1);
        return AccessTools.MethodDelegate<DrawStation<T>>(method);
    }

    private static void Release()
    {
        _indices = null;
        _drawing = null;
    }

    private static bool ReadRotation(CargoExchangerDrawer __instance, GlobalChunkCoordinate __0, ref bool __1, ref GridRotation __result)
    {
        if (_drawing is not { } draw || !ReferenceEquals(draw.Drawer, __instance) || draw.Station.Position != __0)
            return true;
        __1 = draw.Station.Flipped;
        __result = draw.Station.Rotation;
        return false;
    }

    private static bool Draw(CargoExchangerDrawer __instance, FrameDrawOptionsNoLOD __0,
        CargoExchangingOrchestrator ___CargoExchanger, IIslandModelAccessor ___IslandAccessor,
        ShapeCargoContainerDrawer ___ShapeCargoContainerDrawer, FluidCargoContainerDrawer ___FluidCargoContainerDrawer,
        FillingContainerDrawer<ShapeId> ___ShapeFillingContainerDrawer, FillingContainerDrawer<FluidId> ___FluidFillingContainerDrawer)
    {
        if (_indices == null || ___IslandAccessor is not MapModel map || __0.InOverviewMode)
            return true;

        var fluid = ___CargoExchanger.FluidCargoLoaderUnloader;
        var shape = ___CargoExchanger.ShapeCargoLoaderUnloader;
        var inputs = new StationMaps(fluid.CargoLoaderMap, fluid.CargoUnloaderMap, shape.CargoLoaderMap, shape.CargoUnloaderMap);
        if (inputs.Count < MinimumStations)
            return true;

        float3 camera = __0.CameraPosition_W;
        if (!math.all(math.isfinite(camera)) || math.any(math.abs(camera.xz) > 3_000_000_000f))
            return true;
        var index = _indices.GetOrCreateValue(__instance);
        if (!index.Refresh(map, inputs))
            return true;

#pragma warning disable CS0618 // 世界图层仍使用当前帧主题。
        var cargo = __0.Theme.BaseResources.Trains.Cargo;
#pragma warning restore CS0618
        var previous = _drawing;
        try
        {
            foreach (int slot in index.Select(__0, camera))
            {
                var station = index.Stations[slot];
                _drawing = (__instance, station);
                if (station.Simulation is ICargoLoadUnloadStation<FluidId> fluidStation)
                    _drawFluid(__instance, __0, station.Position, fluidStation, ___FluidCargoContainerDrawer,
                        ___FluidFillingContainerDrawer, cargo.FluidHatchData, station.Loading, station.Island);
                else
                    _drawShape(__instance, __0, station.Position, (ICargoLoadUnloadStation<ShapeId>)station.Simulation,
                        ___ShapeCargoContainerDrawer, ___ShapeFillingContainerDrawer, cargo.ShapeHatchData, station.Loading, station.Island);
            }
        }
        finally
        {
            _drawing = previous;
        }
        return false;
    }

    private readonly struct StationMaps
    {
        internal readonly IReadOnlyDictionary<GlobalChunkCoordinate, TrainCargoLoaderSimulation<FluidId>> FluidLoaders;
        internal readonly IReadOnlyDictionary<GlobalChunkCoordinate, TrainCargoUnloaderSimulation<FluidId>> FluidUnloaders;
        internal readonly IReadOnlyDictionary<GlobalChunkCoordinate, TrainCargoLoaderSimulation<ShapeId>> ShapeLoaders;
        internal readonly IReadOnlyDictionary<GlobalChunkCoordinate, TrainCargoUnloaderSimulation<ShapeId>> ShapeUnloaders;

        internal StationMaps(IReadOnlyDictionary<GlobalChunkCoordinate, TrainCargoLoaderSimulation<FluidId>> fluidLoaders,
            IReadOnlyDictionary<GlobalChunkCoordinate, TrainCargoUnloaderSimulation<FluidId>> fluidUnloaders,
            IReadOnlyDictionary<GlobalChunkCoordinate, TrainCargoLoaderSimulation<ShapeId>> shapeLoaders,
            IReadOnlyDictionary<GlobalChunkCoordinate, TrainCargoUnloaderSimulation<ShapeId>> shapeUnloaders)
        {
            FluidLoaders = fluidLoaders;
            FluidUnloaders = fluidUnloaders;
            ShapeLoaders = shapeLoaders;
            ShapeUnloaders = shapeUnloaders;
        }

        internal int Count => FluidLoaders.Count + FluidUnloaders.Count + ShapeLoaders.Count + ShapeUnloaders.Count;
    }

    private readonly struct Station
    {
        internal readonly GlobalChunkCoordinate Position;
        internal readonly object Simulation;
        internal readonly bool Loading;
        internal readonly IslandId Island;
        internal readonly GridRotation Rotation;
        internal readonly bool Flipped;
        internal readonly Bounds Bounds;

        internal Station(GlobalChunkCoordinate position, object simulation, bool loading, IslandModel island, bool flipped)
        {
            Position = position;
            Simulation = simulation;
            Loading = loading;
            Island = island.Id;
            Rotation = flipped ? island.Rotation + GridRotation.Rotate180 : island.Rotation;
            Flipped = flipped;
            Bounds = new Bounds { center = position.ToCenter_W(), extents = Vector3.one * BoundsExtent };
        }
    }

    private sealed class StationIndex
    {
        internal readonly List<Station> Stations = new();
        private readonly Dictionary<(int, int), List<int>> _buckets = new();
        private readonly List<int> _selected = new();
        private (long, long, long, long, long) _stamp;
        private bool _ready;

        public StationIndex() { }

        internal bool Refresh(MapModel map, StationMaps inputs)
        {
            if (!DictionaryStamp<GlobalChunkCoordinate, TrainCargoLoaderSimulation<FluidId>>.TryRead(inputs.FluidLoaders, out long fl) ||
                !DictionaryStamp<GlobalChunkCoordinate, TrainCargoUnloaderSimulation<FluidId>>.TryRead(inputs.FluidUnloaders, out long fu) ||
                !DictionaryStamp<GlobalChunkCoordinate, TrainCargoLoaderSimulation<ShapeId>>.TryRead(inputs.ShapeLoaders, out long sl) ||
                !DictionaryStamp<GlobalChunkCoordinate, TrainCargoUnloaderSimulation<ShapeId>>.TryRead(inputs.ShapeUnloaders, out long su))
                return false;
            var stamp = (fl, fu, sl, su, MapDrawerCacheLifetime.IslandRevision(map));
            if (_ready && _stamp == stamp)
                return true;

            _ready = false;
            Stations.Clear();
            _buckets.Clear();
            if (!Add(map, inputs.FluidLoaders, true) || !Add(map, inputs.FluidUnloaders, false) ||
                !Add(map, inputs.ShapeLoaders, true) || !Add(map, inputs.ShapeUnloaders, false))
                return false;
            _stamp = stamp;
            _ready = true;
            return true;
        }

        private bool Add<T>(MapModel map, IReadOnlyDictionary<GlobalChunkCoordinate, T> source, bool loading) where T : class
        {
            foreach (var pair in source)
            {
                if (!map.TryGetIsland(pair.Key, out var island) || !island.Definition.CustomData.TryGet<FlippableDefinition>(out var flip))
                    return false;
                var station = new Station(pair.Key, pair.Value, loading, island, flip.IsFlipped);
                var center = station.Bounds.center;
                var bucket = (Bucket(center.x), Bucket(center.z));
                if (!_buckets.TryGetValue(bucket, out var slots))
                    _buckets.Add(bucket, slots = new());
                slots.Add(Stations.Count);
                Stations.Add(station);
            }
            return true;
        }

        internal List<int> Select(FrameDrawOptionsNoLOD options, float3 camera)
        {
            _selected.Clear();
            // 多留一单位覆盖浮点舍入。每个候选仍由原版执行完整的楼层、视锥和距离判断。
            int minX = Bucket((double)camera.x - (DrawRadius + 1));
            int maxX = Bucket((double)camera.x + (DrawRadius + 1));
            int minZ = Bucket((double)camera.z - (DrawRadius + 1));
            int maxZ = Bucket((double)camera.z + (DrawRadius + 1));
            for (int x = minX; x <= maxX; x++)
            for (int z = minZ; z <= maxZ; z++)
            {
                if (!_buckets.TryGetValue((x, z), out var slots))
                    continue;
                foreach (int slot in slots)
                {
                    var station = Stations[slot];
                    if (options.ShouldRenderPlatformContentsAtLayer(station.Position.z) &&
                        math.distancesq(camera, (float3)station.Bounds.center) <= DrawRadius * DrawRadius &&
                        GeometryUtility.TestPlanesAABB(options.CameraPlanes, station.Bounds))
                        _selected.Add(slot);
                }
            }
            // 槽号来自四张原版字典的实际枚举顺序，包含删除后重用的槽。
            _selected.Sort();
            return _selected;
        }

        private static int Bucket(double coordinate) => (int)Math.Floor(coordinate / BucketSize);
    }

    private static class DictionaryStamp<TKey, TValue> where TKey : notnull
    {
        private static AccessTools.FieldRef<Dictionary<TKey, TValue>, int> _version = null!;

        internal static void Bind() => _version = AccessTools.FieldRefAccess<Dictionary<TKey, TValue>, int>(
            PatchGuard.RequireField(typeof(Dictionary<TKey, TValue>), "_version", typeof(int)));

        internal static bool TryRead(IReadOnlyDictionary<TKey, TValue> source, out long stamp)
        {
            if (source is Dictionary<TKey, TValue> dictionary)
            {
                stamp = ((long)_version(dictionary) << 32) | (uint)dictionary.Count;
                return true;
            }
            stamp = 0;
            return false;
        }
    }
}
