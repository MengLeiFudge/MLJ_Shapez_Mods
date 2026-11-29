using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Core.Collections.Scoped;
using Game.Core.Coordinates;
using Game.Placement.Data;
using Game.Placement.Processing;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static class BuildingSelectionRendering
{
    internal const string DisableArgument = "--mlj-perf-original-building-selection-draw";
    private const int MinimumBuildings = 512;
    // 地面收发口的原版指示器会查找最多五格外的候选收发口。
    private const float IndicatorMargin = 12f;
    private static readonly ConditionalWeakTable<IBuildingDefinition, Ports> PortCache = new();
    private static AccessTools.FieldRef<BuildingPlacementIndicatorDrawer, ITutorialHighlightProvider> _tutorial = null!;
    private static DrawPart _drawPart = null!;
    private static DrawPort _drawPort = null!;

    private delegate void DrawPart(FrameDrawOptions options, IMeshReference mesh, MaterialReference? material,
        in SmartBuildingBlueprintRenderer.DrawData entry, in GlobalTilePivot pivot);
    private delegate void DrawPort(FrameDrawOptions options, in SmartBuildingBlueprintRenderer.DrawData entry,
        BuildingBaseIO io, MaterialReference? material, HashSet<GlobalTileCoordinate> blockedTiles, ILODMesh mesh);

    internal static void Install(Harmony harmony)
    {
        Type renderer = typeof(SmartBuildingBlueprintRenderer);
        Type selection = typeof(HUDBuildingMassSelection);
        Type byRefEntry = typeof(SmartBuildingBlueprintRenderer.DrawData).MakeByRefType();
        _tutorial = AccessTools.FieldRefAccess<BuildingPlacementIndicatorDrawer, ITutorialHighlightProvider>("TutorialHighlightProvider");
        _drawPart = AccessTools.MethodDelegate<DrawPart>(AccessTools.DeclaredMethod(renderer, "DrawBlueprintPart",
            new[] { typeof(FrameDrawOptions), typeof(IMeshReference), typeof(MaterialReference), byRefEntry, typeof(GlobalTilePivot).MakeByRefType() }));
        _drawPort = AccessTools.MethodDelegate<DrawPort>(AccessTools.DeclaredMethod(renderer, "DrawIO",
            new[] { typeof(FrameDrawOptions), byRefEntry, typeof(BuildingBaseIO), typeof(MaterialReference), typeof(HashSet<GlobalTileCoordinate>), typeof(ILODMesh) }));
        var patches = typeof(BuildingSelectionRendering);
        harmony.Patch(AccessTools.DeclaredMethod(renderer, nameof(SmartBuildingBlueprintRenderer.Draw)), prefix: new HarmonyMethod(patches, nameof(DrawBlueprint)));
        harmony.Patch(AccessTools.DeclaredMethod(selection, "Draw_ExistingSelection"), prefix: new HarmonyMethod(patches, nameof(DrawExisting)));
        harmony.Patch(AccessTools.DeclaredMethod(selection, "Draw_PendingSelection"), prefix: new HarmonyMethod(patches, nameof(DrawPending)));
    }

    private static bool DrawExisting(FrameDrawOptions __0, IReadOnlyCollection<BuildingModel> __1,
        BuildingPlacementIndicatorDrawer ___BuildingPlacementIndicatorDrawer) =>
        DrawSelection(__0, __1, PlacementAllowability.ValidPlacement, ___BuildingPlacementIndicatorDrawer);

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
        bool indicators = options.LOD.BuildingLOD <= 3 && !_tutorial(drawer).IsHUDPartHidden(TutorialHUDPartType.BuildingPlacementIndicators);
        if (selection.Count < MinimumBuildings && indicators)
            return true;
        if (selection.Count == 0)
            return false;
        if (options.Viewport.MainCamera == null)
            return true;

        using var visible = ScopedList<SmartBuildingBlueprintRenderer.DrawData>.Get();
        using var placements = indicators ? new OverlappingPlacementData() : null;
        var region = new VisibleRegion(options);
        int index = 0;
        foreach (BuildingModel building in selection)
        {
            GlobalTileTransform transform = building.Transform;
            if (region.Includes(building.Definition, transform.Position))
                visible.Add(new SmartBuildingBlueprintRenderer.DrawData(building.Definition, in transform, allowability));
            if (placements != null && region.Includes(building.Definition, transform.Position, IndicatorMargin))
            {
                var descriptor = new BuildingDescriptor(building.Definition, transform, building.Configuration, building.State);
                placements.AddBuildingPlacement(new BuildingPlacement(descriptor, allowability, index));
            }
            index++;
        }
        if (placements != null)
        {
            drawer.SetNewPlacementData(placements, default);
            try { drawer.Draw(options); }
            finally { drawer.SetNewPlacementData(null, default); }
        }
        DrawVisible(options, visible, region);
        return false;
    }

    private static bool DrawBlueprint(FrameDrawOptions __0, IList<SmartBuildingBlueprintRenderer.DrawData> __1, MaterialReference? __2)
    {
        if (__1.Count < MinimumBuildings || __2 != null || __0.Viewport.MainCamera == null)
            return true;
        using var visible = ScopedList<SmartBuildingBlueprintRenderer.DrawData>.Get();
        var region = new VisibleRegion(__0);
        for (int i = 0; i < __1.Count; i++)
        {
            var entry = __1[i];
            if (region.Includes(entry.Definition, entry.Transform.Position))
                visible.Add(entry);
        }
        DrawVisible(__0, visible, region);
        return false;
    }

    private static void DrawVisible(FrameDrawOptions options, IList<SmartBuildingBlueprintRenderer.DrawData> entries, VisibleRegion region)
    {
        using var occupied = region.DrawPorts ? ScopedHashSet.Get<GlobalTileCoordinate>() : null;
        if (occupied != null)
        {
            foreach (var entry in entries)
                foreach (TileVector tile in entry.Definition.CustomData.Get<IBuildingConnectorData>().Tiles)
                    occupied.Add(tile.ToGlobal(in entry.Transform));
        }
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

    private sealed class VisibleRegion
    {
        private readonly Plane[] _planes;
        private readonly int _lod;
        private readonly float _capRadius;
        private readonly Dictionary<IBuildingDefinition, (IMeshReference? Mesh, float Radius)> _definitions = new();
        private IBuildingDefinition? _last;
        private (IMeshReference? Mesh, float Radius) _lastEntry;
        internal bool DrawPorts => _lod <= 3;
        internal readonly ILODMesh? BeltInput, BeltOutput, PipeCap, WireCap;

        internal VisibleRegion(FrameDrawOptions options)
        {
            _planes = GeometryUtility.CalculateFrustumPlanes(options.Viewport.MainCamera);
            _lod = options.LOD.BuildingLOD;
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

        internal bool Includes(IBuildingDefinition definition, GlobalTileCoordinate position, float margin = 0)
        {
            float radius = Lookup(definition).Radius + margin;
            Vector3 center = position.ToCenter_W();
            foreach (Plane plane in _planes)
                if (plane.GetDistanceToPoint(center) < -radius)
                    return false;
            return true;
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
