using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Core.Collections;
using Core.Collections.Scoped;
using Game.Core.Coordinates;
using Game.Placement.Data;
using Game.Placement.Processing;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static partial class BuildingSelectionRendering
{
    internal const string DisableArgument = "--mlj-perf-original-building-selection-draw";
    private const int MinimumBuildings = 512;
    // 地面收发口的原版指示器会查找最多五格外的候选收发口。
    private const float IndicatorMargin = 12f;
    private static readonly ConditionalWeakTable<IBuildingDefinition, Ports> PortCache = new();
    private static readonly ConditionalWeakTable<HashSet<BuildingModel>, SpatialIndex<BuildingModel>> Selections = new();
    private static readonly ConditionalWeakTable<List<SmartBuildingBlueprintRenderer.DrawData>, SpatialIndex<SmartBuildingBlueprintRenderer.DrawData>> Blueprints = new();
    private static AccessTools.FieldRef<Selection<BuildingModel>, HashSet<BuildingModel>> _entries = null!;
    private static AccessTools.FieldRef<HashSet<BuildingModel>, int> _selectionVersion = null!;
    private static AccessTools.FieldRef<List<SmartBuildingBlueprintRenderer.DrawData>, int> _blueprintVersion = null!;
    private static AccessTools.FieldRef<BuildingPlacementIndicatorDrawer, ITutorialHighlightProvider> _tutorial = null!;
    private static DrawPart _drawPart = null!;
    private static DrawPort _drawPort = null!;

    private delegate void DrawPart(FrameDrawOptions options, IMeshReference mesh, MaterialReference? material,
        in SmartBuildingBlueprintRenderer.DrawData entry, in GlobalTilePivot pivot);
    private delegate void DrawPort(FrameDrawOptions options, in SmartBuildingBlueprintRenderer.DrawData entry,
        BuildingBaseIO io, MaterialReference? material, HashSet<GlobalTileCoordinate> blockedTiles, ILODMesh mesh);

    internal static void Install(PatchBatch batch)
    {
        Type renderer = typeof(SmartBuildingBlueprintRenderer);
        Type selection = typeof(HUDBuildingMassSelection);
        _entries = AccessTools.FieldRefAccess<Selection<BuildingModel>, HashSet<BuildingModel>>(
            PatchGuard.RequireField(typeof(Selection<BuildingModel>), "_Entries", typeof(HashSet<BuildingModel>)));
        _selectionVersion = AccessTools.FieldRefAccess<HashSet<BuildingModel>, int>(
            PatchGuard.RequireField(typeof(HashSet<BuildingModel>), "_version", typeof(int)));
        _tutorial = AccessTools.FieldRefAccess<BuildingPlacementIndicatorDrawer, ITutorialHighlightProvider>(
            PatchGuard.RequireField(typeof(BuildingPlacementIndicatorDrawer), "TutorialHighlightProvider", typeof(ITutorialHighlightProvider)));
        PrepareBlueprintDrawing();
        var patches = typeof(BuildingSelectionRendering);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(renderer, nameof(SmartBuildingBlueprintRenderer.Draw), new[] { typeof(FrameDrawOptions), typeof(IList<SmartBuildingBlueprintRenderer.DrawData>), typeof(MaterialReference) }, typeof(void)), "BlockedTilesCache", "DrawBlueprintPart", "DrawIO"), prefix: new HarmonyMethod(patches, nameof(DrawBlueprint)));
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(selection, "Draw_ExistingSelection", new[] { typeof(FrameDrawOptions), typeof(IReadOnlyCollection<BuildingModel>) }, typeof(void)), "OverlappingPlacementData", "BuildingPlacementIndicatorDrawer.Draw", "SmartBuildingBlueprintRenderer.Draw"), prefix: new HarmonyMethod(patches, nameof(DrawExisting)));
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(selection, "Draw_PendingSelection", new[] { typeof(FrameDrawOptions), typeof(IReadOnlyCollection<BuildingModel>), typeof(HUDMassSelectionSelectionType) }, typeof(void)), "OverlappingPlacementData", "BuildingPlacementIndicatorDrawer.Draw", "SmartBuildingBlueprintRenderer.Draw"), prefix: new HarmonyMethod(patches, nameof(DrawPending)));
        if (Array.IndexOf(Environment.GetCommandLineArgs(), OriginalConfirmedDrawArgument) < 0)
            InstallConfirmedDraw(batch);
    }

    internal static void PrepareBlueprintDrawing()
    {
        if (_drawPort != null)
            return;
        Type renderer = typeof(SmartBuildingBlueprintRenderer);
        Type byRefEntry = typeof(SmartBuildingBlueprintRenderer.DrawData).MakeByRefType();
        _blueprintVersion = AccessTools.FieldRefAccess<List<SmartBuildingBlueprintRenderer.DrawData>, int>(
            PatchGuard.RequireField(typeof(List<SmartBuildingBlueprintRenderer.DrawData>), "_version", typeof(int)));
        _drawPart = AccessTools.MethodDelegate<DrawPart>(PatchGuard.RequireMethod(renderer, "DrawBlueprintPart",
            new[] { typeof(FrameDrawOptions), typeof(IMeshReference), typeof(MaterialReference), byRefEntry, typeof(GlobalTilePivot).MakeByRefType() }, typeof(void)));
        _drawPort = AccessTools.MethodDelegate<DrawPort>(PatchGuard.RequireMethod(renderer, "DrawIO",
            new[] { typeof(FrameDrawOptions), byRefEntry, typeof(BuildingBaseIO), typeof(MaterialReference), typeof(HashSet<GlobalTileCoordinate>), typeof(ILODMesh) }, typeof(void)));
    }

    private static bool DrawExisting(HUDBuildingMassSelection __instance, FrameDrawOptions __0, IReadOnlyCollection<BuildingModel> __1,
        BuildingPlacementIndicatorDrawer ___BuildingPlacementIndicatorDrawer)
    {
        if (TryDrawConfirmed(__instance, __0, __1, ___BuildingPlacementIndicatorDrawer))
            return false;
        return DrawSelection(__0, __1, PlacementAllowability.ValidPlacement, ___BuildingPlacementIndicatorDrawer);
    }

    private static bool DrawPending(FrameDrawOptions __0, IReadOnlyCollection<BuildingModel> __1, HUDMassSelectionSelectionType __2,
        BuildingPlacementIndicatorDrawer ___BuildingPlacementIndicatorDrawer) =>
        DrawSelection(__0, __1, __2 switch
        {
            HUDMassSelectionSelectionType.Deselect => PlacementAllowability.ValidPlacementButDisplaysWarning,
            HUDMassSelectionSelectionType.Delete => PlacementAllowability.InvalidPlacement,
            _ => PlacementAllowability.ValidPlacement,
        }, ___BuildingPlacementIndicatorDrawer);

    private static bool DrawSelection(FrameDrawOptions options, IReadOnlyCollection<BuildingModel> selection,
        PlacementAllowability allowability, BuildingPlacementIndicatorDrawer drawer)
    {
        var entries = selection is Selection<BuildingModel> current ? _entries(current) : selection as HashSet<BuildingModel>;
        if (entries == null || entries.GetType() != typeof(HashSet<BuildingModel>))
            return true;
        if (entries.Count < MinimumBuildings)
        {
            Selections.Remove(entries);
            AreaSelections.Remove(entries);
            return true;
        }
        if (options.Viewport.MainCamera == null)
            return true;

        bool indicators = options.LOD.BuildingLOD <= 3 && !_tutorial(drawer).IsHUDPartHidden(TutorialHUDPartType.BuildingPlacementIndicators);

        int version = _selectionVersion(entries);
        using var visible = ScopedList<SmartBuildingBlueprintRenderer.DrawData>.Get();
        using var placements = indicators ? new OverlappingPlacementData() : null;
        using var visibleOccupancy = ScopedHashSet.Get<GlobalTileCoordinate>();
        var region = new VisibleRegion(options);
        HashSet<GlobalTileCoordinate>? occupied = null;
        if (AreaSelections.TryGetValue(entries, out var area) && area.Version == version)
        {
            float radius = region.GetMaxRadius(area.Definitions) + (indicators ? IndicatorMargin : 0f);
            foreach (var slice in area.Slices)
            {
                if (!region.IncludesChunk(slice.Bounds, radius))
                    continue;
                int order = slice.FirstIndex;
                foreach (var building in slice.Buildings)
                    AddBuilding(building, order++);
            }
            if (region.DrawPorts)
            {
                FindAreaOccupancy(area.Map, entries, visible, visibleOccupancy);
                occupied = visibleOccupancy;
            }
        }
        else
        {
            var index = Selections.GetValue(entries, static _ => new());
            index.Refresh(entries, version, static building => (building.Definition, building.Transform));
            index.PrepareVisible(region, indicators);
            foreach (int order in index.Visible)
            {
                var building = index.Entries[order];
                visible.Add(new SmartBuildingBlueprintRenderer.DrawData(building.Definition, building.Transform, allowability));
            }
            if (placements != null)
                foreach (int order in index.Indicators)
                    placements.AddBuildingPlacement(new BuildingPlacement(index.Entries[order].ToDescriptor(), allowability, order));
            if (region.DrawPorts)
                occupied = index.GetOccupiedTiles();
        }
        if (placements != null)
        {
            drawer.SetNewPlacementData(placements, default);
            try { drawer.Draw(options); }
            finally { drawer.SetNewPlacementData(null, default); }
        }
        DrawVisible(options, visible, region, occupied);
        return false;

        void AddBuilding(BuildingModel building, int order)
        {
            GlobalTileTransform transform = building.Transform;
            float distance = region.DistanceToEdge(building.Definition, transform.Position);
            if (distance >= 0f)
                visible.Add(new SmartBuildingBlueprintRenderer.DrawData(building.Definition, in transform, allowability));
            if (placements != null && distance >= -IndicatorMargin)
                placements.AddBuildingPlacement(new BuildingPlacement(building.ToDescriptor(), allowability, order));
        }
    }

    private static bool DrawBlueprint(FrameDrawOptions __0, IList<SmartBuildingBlueprintRenderer.DrawData> __1, MaterialReference? __2) =>
        __2 != null || __1.GetType() != typeof(List<SmartBuildingBlueprintRenderer.DrawData>) ||
        !TryDrawIndexedBlueprint(__0, (List<SmartBuildingBlueprintRenderer.DrawData>)__1);

    internal static bool TryDrawIndexedBlueprint(FrameDrawOptions options, List<SmartBuildingBlueprintRenderer.DrawData> entries)
    {
        if (entries.Count < MinimumBuildings)
        {
            Blueprints.Remove(entries);
            return false;
        }
        if (options.Viewport.MainCamera == null)
            return false;
        var index = Blueprints.GetValue(entries, static _ => new());
        index.Refresh(entries, _blueprintVersion(entries), static entry => (entry.Definition, entry.Transform));
        using var visible = ScopedList<SmartBuildingBlueprintRenderer.DrawData>.Get();
        var region = new VisibleRegion(options);
        index.PrepareVisible(region, indicators: false);
        foreach (int order in index.Visible)
            visible.Add(index.Entries[order]);
        DrawVisible(options, visible, region, region.DrawPorts ? index.GetOccupiedTiles() : null);
        return true;
    }

    internal static void DrawMovingBlueprint(FrameDrawOptions options, List<SmartBuildingBlueprintRenderer.DrawData> entries,
        GlobalTileCoordinate anchor)
    {
        var index = Blueprints.GetValue(entries, static _ => new());
        index.Refresh(entries, _blueprintVersion(entries), static entry => (entry.Definition, entry.Transform));
        WorldCoordinate position = anchor.ToCenter_W();
        Vector3 offset = new(position.x, position.z, -position.y);
        var region = new VisibleRegion(options, offset, drawPorts: false);
        index.PrepareVisible(region, indicators: false);
        foreach (int order in index.Visible)
        {
            var entry = index.Entries[order];
            if (region.Lookup(entry.Definition).Mesh is not { } mesh)
                continue;
            var relative = entry.Transform.Position;
            entry.Transform = new GlobalTileTransform(anchor + new TileVector(relative.x, relative.y, relative.z), entry.Transform.Rotation);
            GlobalTilePivot pivot = entry.Transform.ToPivot();
            _drawPart(options, mesh, null, in entry, in pivot);
        }
    }

    private static void FindAreaOccupancy(MapModel map, HashSet<BuildingModel> selection,
        List<SmartBuildingBlueprintRenderer.DrawData> visible, HashSet<GlobalTileCoordinate> occupied)
    {
        // 待选内容每次拖动都在变，只检查可见建筑的接口帽会用到的格子。
        foreach (var entry in visible)
        {
            Ports ports = PortCache.GetValue(entry.Definition, static definition => new Ports(definition.CustomData.Get<IBuildingConnectorData>()));
            Add(ports.Inputs, entry.Transform);
            Add(ports.Outputs, entry.Transform);
            Add(ports.Fluid, entry.Transform);
            Add(ports.Signal, entry.Transform);
        }

        void Add<T>(List<T> ports, GlobalTileTransform transform) where T : BuildingBaseIO
        {
            foreach (var port in ports)
            {
                var pivot = port.Pivot(in transform);
                var position = (pivot + (TileVector)pivot.Direction).Position;
                if (map.TryGetBuilding(position, out var building) && selection.Contains(building))
                    occupied.Add(position);
            }
        }
    }

    private static void DrawVisible(FrameDrawOptions options, IList<SmartBuildingBlueprintRenderer.DrawData> entries,
        VisibleRegion region, HashSet<GlobalTileCoordinate>? occupied)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (region.Lookup(entry.Definition).Mesh is { } mesh)
            {
                GlobalTilePivot pivot = entry.Transform.ToPivot();
                _drawPart(options, mesh, null, in entry, in pivot);
            }
            if (occupied == null)
                continue;
            Ports ports = PortCache.GetValue(entry.Definition, static definition => new Ports(definition.CustomData.Get<IBuildingConnectorData>()));
            foreach (var port in ports.Inputs)
                _drawPort(options, in entry, port, null, occupied, region.BeltInput!);
            foreach (var port in ports.Outputs)
                _drawPort(options, in entry, port, null, occupied, region.BeltOutput!);
            foreach (var port in ports.Fluid)
                _drawPort(options, in entry, port, null, occupied, region.PipeCap!);
            foreach (var port in ports.Signal)
                _drawPort(options, in entry, port, null, occupied, region.WireCap!);
        }
    }

    internal sealed class PlatformIndicators
    {
        private readonly IFlatPlacementData _data;
        private SpatialIndex<BuildingPlacement>? _index;

        internal PlatformIndicators(IFlatPlacementData data) => _data = data;

        internal void Collect(ICollection<BuildingPlacement> target, IMapModel map, FrameDrawOptions options)
        {
            if (_index == null)
            {
                // These indicators use the real map. New platforms have no real island to draw against.
                var realIslands = new Dictionary<GlobalChunkCoordinate, bool>();
                using var candidates = ScopedList<BuildingPlacement>.Get();
                foreach (var building in _data.Buildings)
                {
                    var chunk = building.Descriptor.Transform.Position.ToChunkCoordinate();
                    if (!realIslands.TryGetValue(chunk, out bool present))
                        realIslands.Add(chunk, present = map.TryGetIsland(chunk, out _));
                    if (present)
                        candidates.Add(building);
                }
                _index = new SpatialIndex<BuildingPlacement>();
                _index.Refresh(candidates, 0, static building => (building.Descriptor.Definition, building.Descriptor.Transform));
            }
            if (_index.Entries.Count == 0)
                return;
            _index.PrepareVisible(new VisibleRegion(options), indicators: true);
            foreach (int position in _index.Indicators)
                target.Add(_index.Entries[position]);
        }
    }

    private sealed class VisibleRegion
    {
        private readonly Plane[] _planes;
        internal Plane[] Planes => _planes;
        private readonly int _lod;
        private readonly float _capRadius;
        private readonly Dictionary<IBuildingDefinition, (IMeshReference? Mesh, float Radius)> _definitions = new();
        private IBuildingDefinition? _last;
        private (IMeshReference? Mesh, float Radius) _lastEntry;
        internal bool DrawPorts { get; }
        internal readonly ILODMesh? BeltInput, BeltOutput, PipeCap, WireCap;

        internal VisibleRegion(FrameDrawOptions options, Vector3 offset = default, bool drawPorts = true)
        {
            _planes = GeometryUtility.CalculateFrustumPlanes(options.Viewport.MainCamera);
            if (offset != default)
                for (int i = 0; i < _planes.Length; i++)
                    _planes[i].distance += Vector3.Dot(_planes[i].normal, offset);
            _lod = options.LOD.BuildingLOD;
            DrawPorts = drawPorts && _lod <= 3;
            if (!DrawPorts)
                return;
#pragma warning disable CS0618
            VisualThemeBaseResources theme = options.Theme.BaseResources;
#pragma warning restore CS0618
            BeltInput = theme.BeltCapInputWithBorder[0];
            BeltOutput = theme.BeltCapOutputWithBorder[0];
            PipeCap = theme.PipeStandsAndEndCap[0];
            WireCap = theme.WireStandsAndEndCap[0];
            _capRadius = Math.Max(Math.Max(GetMeshRadius(BeltInput), GetMeshRadius(BeltOutput)),
                Math.Max(GetMeshRadius(PipeCap), GetMeshRadius(WireCap)));
        }

        private float GetMeshRadius(ILODMesh mesh) => mesh.TryGet(_lod, out var reference) ? MeshRadius(reference) : 0;

        private static float MeshRadius(IMeshReference mesh)
        {
            Mesh asset = mesh.GetMeshInternal();
            if (asset == null)
                return float.PositiveInfinity;
            Bounds bounds = asset.bounds;
            return bounds.center.magnitude + bounds.extents.magnitude;
        }

        internal (IMeshReference? Mesh, float Radius) Lookup(IBuildingDefinition definition)
        {
            if (ReferenceEquals(_last, definition))
                return _lastEntry;
            if (!_definitions.TryGetValue(definition, out var entry))
            {
                var lodMesh = definition.CustomData.Get<IBuildingDrawData>().IsolatedBlueprintMesh;
                lodMesh.TryGet(_lod, out var mesh);
                float radius = mesh == null ? 0 : MeshRadius(mesh);
                if (DrawPorts)
                {
                    GlobalTileTransform origin = new(GlobalTileCoordinate.Origin, GridRotation.NoRotate);
                    // 占用格也加上帽子半径。画面边缘可能只露出接口帽，挡住它的建筑仍应进入占地集合。
                    foreach (TileVector tile in definition.CustomData.Get<IBuildingConnectorData>().Tiles)
                        radius = Math.Max(radius, Distance(tile.ToGlobal(in origin)) + _capRadius);
                    Ports ports = PortCache.GetValue(definition, static def => new Ports(def.CustomData.Get<IBuildingConnectorData>()));
                    radius = Math.Max(radius, ports.GetRadius(in origin) + _capRadius);
                }
                _definitions.Add(definition, entry = (mesh, radius + 1f));
            }
            _last = definition;
            return _lastEntry = entry;
        }

        internal bool HasSameRadii(VisibleRegion previous, IEnumerable<IBuildingDefinition> definitions)
        {
            if (_lod != previous._lod)
                return false;
            foreach (var definition in definitions)
                if (Lookup(definition).Radius != previous.Lookup(definition).Radius)
                    return false;
            return true;
        }

        internal float GetMaxRadius(IEnumerable<IBuildingDefinition> definitions)
        {
            float radius = 0f;
            foreach (var definition in definitions)
                radius = Math.Max(radius, Lookup(definition).Radius);
            return radius;
        }

        internal float DistanceToEdge(IBuildingDefinition definition, GlobalTileCoordinate position)
        {
            float radius = Lookup(definition).Radius;
            Vector3 center = position.ToCenter_W();
            float minimum = float.PositiveInfinity;
            foreach (Plane plane in _planes)
            {
                float distance = plane.GetDistanceToPoint(center);
                if (distance < minimum)
                    minimum = distance;
                if (minimum < -radius - IndicatorMargin)
                    break;
            }
            return minimum + radius;
        }

        internal bool IncludesChunk(Bounds bounds, float margin)
        {
            if (float.IsPositiveInfinity(margin))
                return true;
            bounds.Expand(2f * (margin + 1f));
            return GeometryUtility.TestPlanesAABB(_planes, bounds);
        }
    }

    private static float Distance(GlobalTileCoordinate tile) =>
        Vector3.Distance(tile.ToCenter_W(), GlobalTileCoordinate.Origin.ToCenter_W());

    private sealed class Ports
    {
        internal readonly List<BuildingItemInput> Inputs = new();
        internal readonly List<BuildingItemOutput> Outputs = new();
        internal readonly List<BuildingFluidIO> Fluid = new();
        internal readonly List<BuildingSignalIO> Signal = new();

        internal Ports(IBuildingConnectorData data)
        {
            foreach (var port in data.BuildingConnectorsOfType<BuildingItemInput>())
                if (port.IOType != BuildingItemIOType.None) Inputs.Add(port);
            foreach (var port in data.BuildingConnectorsOfType<BuildingItemOutput>())
                if (port.IOType != BuildingItemIOType.None) Outputs.Add(port);
            foreach (var port in data.BuildingConnectorsOfType<BuildingFluidIO>())
                if (port.IOType != BuildingFluidIOType.None) Fluid.Add(port);
            foreach (var port in data.BuildingConnectorsOfType<BuildingSignalIO>())
                if (port.IOType != BuildingSignalIOType.None) Signal.Add(port);
        }

        internal float GetRadius(in GlobalTileTransform origin)
        {
            float radius = 0;
            Accumulate(Inputs, in origin, ref radius);
            Accumulate(Outputs, in origin, ref radius);
            Accumulate(Fluid, in origin, ref radius);
            Accumulate(Signal, in origin, ref radius);
            return radius;
        }

        private static void Accumulate<T>(List<T> ports, in GlobalTileTransform origin, ref float radius) where T : BuildingBaseIO
        {
            foreach (T port in ports)
            {
                var pivot = port.Pivot(in origin);
                radius = Math.Max(radius, Distance((pivot + (TileVector)pivot.Direction).Position));
            }
        }
    }
}
