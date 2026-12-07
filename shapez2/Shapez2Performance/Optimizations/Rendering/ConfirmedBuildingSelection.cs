using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Core.Collections;
using Core.Collections.Scoped;
using Game.Placement.Data;
using Game.Placement.Processing;
using HarmonyLib;

namespace Shapez2Performance;

internal static partial class BuildingSelectionRendering
{
    internal const string OriginalConfirmedDrawArgument = "--mlj-perf-original-confirmed-selection-draw";
    private static readonly ConditionalWeakTable<HUDBuildingMassSelection, ConfirmedDraw> ConfirmedSelections = new();
    [ThreadStatic] private static ConfirmedDraw? _drawingIndicators;
    private static bool _confirmedDrawEnabled;
    private static AccessTools.FieldRef<BuildingPlacementIndicatorDrawer, IMapModel> _indicatorMap = null!;
    private static AccessTools.FieldRef<MapModel, Map> _rawMap = null!;
    private static AccessTools.FieldRef<Map, Dictionary<BuildingId, BuildingInstance>> _mapBuildings = null!;
    private static AccessTools.FieldRef<Map, Dictionary<IslandId, IslandInstance>> _mapIslands = null!;
    private static AccessTools.FieldRef<Dictionary<BuildingId, BuildingInstance>, int> _mapBuildingsVersion = null!;
    private static AccessTools.FieldRef<Dictionary<IslandId, IslandInstance>, int> _mapIslandsVersion = null!;

    private static void InstallConfirmedDraw(PatchBatch batch)
    {
        _indicatorMap = AccessTools.FieldRefAccess<BuildingPlacementIndicatorDrawer, IMapModel>(
            PatchGuard.RequireField(typeof(BuildingPlacementIndicatorDrawer), "Map", typeof(IMapModel)));
        _rawMap = AccessTools.FieldRefAccess<MapModel, Map>(
            PatchGuard.RequireField(typeof(MapModel), "Map", typeof(Map)));
        _mapBuildings = AccessTools.FieldRefAccess<Map, Dictionary<BuildingId, BuildingInstance>>(
            PatchGuard.RequireField(typeof(Map), "BuildingsById", typeof(Dictionary<BuildingId, BuildingInstance>)));
        _mapIslands = AccessTools.FieldRefAccess<Map, Dictionary<IslandId, IslandInstance>>(
            PatchGuard.RequireField(typeof(Map), "IslandsById", typeof(Dictionary<IslandId, IslandInstance>)));
        _mapBuildingsVersion = AccessTools.FieldRefAccess<Dictionary<BuildingId, BuildingInstance>, int>(
            PatchGuard.RequireField(typeof(Dictionary<BuildingId, BuildingInstance>), "_version", typeof(int)));
        _mapIslandsVersion = AccessTools.FieldRefAccess<Dictionary<IslandId, IslandInstance>, int>(
            PatchGuard.RequireField(typeof(Dictionary<IslandId, IslandInstance>), "_version", typeof(int)));
        var patch = typeof(BuildingSelectionRendering);
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(BuildingPlacementIndicatorDrawer), nameof(BuildingPlacementIndicatorDrawer.Draw), new[] { typeof(FrameDrawOptions) }, typeof(void)), "GetAllBuildings", "GetPlacementIndicators", "IBuildingPlacementIndicator.Draw"),
            transpiler: new HarmonyMethod(patch, nameof(ReuseIndicatorPlacements)));
        batch.Patch(PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(HUDBuildingMassSelection), "OnDispose", Type.EmptyTypes, typeof(void)), "RequestBuildingMassSelectDeleteSelection", "Unregister"),
            prefix: new HarmonyMethod(patch, nameof(DisposeConfirmedDraw)));
        batch.OnCommit(() => _confirmedDrawEnabled = true, () => _confirmedDrawEnabled = false);
    }

    private static bool TryDrawConfirmed(HUDBuildingMassSelection hud, FrameDrawOptions options, IReadOnlyCollection<BuildingModel> selection,
        BuildingPlacementIndicatorDrawer drawer)
    {
        if (!_confirmedDrawEnabled || selection is not Selection<BuildingModel> current)
            return false;
        if (current.Count < MinimumBuildings || options.Viewport.MainCamera == null ||
            _indicatorMap(drawer) is not MapModel model || model.GetType() != typeof(MapModel))
        {
            if (ConfirmedSelections.TryGetValue(hud, out var previous) && ReferenceEquals(previous.Selection, current))
                DisposeConfirmedDraw(hud);
            return false;
        }

        var entries = _entries(current);
        if (entries.GetType() != typeof(HashSet<BuildingModel>))
            return false;
        var index = Selections.GetValue(entries, static _ => new());
        index.Refresh(entries, _selectionVersion(entries), static building => (building.Definition, building.Transform));
        bool indicators = options.LOD.BuildingLOD <= 3 && !_tutorial(drawer).IsHUDPartHidden(TutorialHUDPartType.BuildingPlacementIndicators);
        var region = new VisibleRegion(options);
        index.PrepareVisible(region, indicators);
        var cache = ConfirmedSelections.GetValue(hud, static _ => new());
        var map = _rawMap(model);
        cache.Prepare(index, map, indicators);
        cache.Selection = current;
        if (cache.Placements != null)
        {
            var previous = _drawingIndicators;
            drawer.SetNewPlacementData(cache.Placements, default);
            _drawingIndicators = cache;
            try { drawer.Draw(options); }
            finally
            {
                _drawingIndicators = previous;
                drawer.SetNewPlacementData(null, default);
            }
        }
        DrawVisible(options, cache.Visible, region, region.DrawPorts ? index.GetOccupiedTiles() : null);
        return true;
    }

    internal static void DetachConfirmedDraw()
    {
        _confirmedDrawEnabled = false;
        foreach (var pair in ConfirmedSelections)
            pair.Value.DisposePlacements();
        ConfirmedSelections.Clear();
    }

    private static void DisposeConfirmedDraw(HUDBuildingMassSelection __instance)
    {
        if (ConfirmedSelections.TryGetValue(__instance, out var cache))
        {
            cache.DisposePlacements();
            ConfirmedSelections.Remove(__instance);
        }
    }

    private static IEnumerable<CodeInstruction> ReuseIndicatorPlacements(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var setType = typeof(ScopedHashSet<BuildingPlacement>);
        var getAll = PatchGuard.RequireMethod(typeof(IPlacementData), nameof(IPlacementData.GetAllBuildings), new[] { typeof(ICollection<BuildingPlacement>) }, typeof(void));
        var dispose = PatchGuard.RequireMethod(typeof(IDisposable), nameof(IDisposable.Dispose), Type.EmptyTypes, typeof(void));
        var type = typeof(BuildingSelectionRendering);
        int rented = 0, filled = 0, returned = 0;
        for (int i = 0; i < body.Count; i++)
        {
            var instruction = body[i];
            string? replacement = null;
            if (instruction.operand is MethodInfo get && get.IsStatic && get.Name == "Get" && get.ReturnType == setType && get.GetParameters().Length == 0)
            {
                body.InsertRange(i, new[]
                {
                    new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction),
                    new CodeInstruction(OpCodes.Ldfld, PatchGuard.RequireField(typeof(BuildingPlacementIndicatorDrawer), "PlacementData", typeof(IPlacementData))),
                });
                i += 2;
                replacement = nameof(RentIndicatorPlacements);
                rented++;
            }
            else if (instruction.Calls(getAll))
            {
                replacement = nameof(FillIndicatorPlacements);
                filled++;
            }
            else if (i > 0 && body[i - 1].opcode == OpCodes.Ldloc_0 && instruction.Calls(dispose))
            {
                replacement = nameof(ReturnIndicatorPlacements);
                returned++;
            }
            if (replacement != null)
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = PatchGuard.RequireOwnedHook(type, replacement);
            }
        }
        if (rented != 1 || filled != 1 || returned != 1)
            throw new InvalidOperationException("找不到原版箭头绘制的占地集合租借、填充与归还调用。");
        return body;
    }

    private static ScopedHashSet<BuildingPlacement> RentIndicatorPlacements(IPlacementData data) =>
        _drawingIndicators is { } cache && ReferenceEquals(data, cache.Placements)
            ? cache.OrderedPlacements! : ScopedHashSet.Get<BuildingPlacement>();

    internal static void FillIndicatorPlacements(IPlacementData placementData, ICollection<BuildingPlacement> destination)
    {
        if (!ReferenceEquals(destination, _drawingIndicators?.OrderedPlacements))
            placementData.GetAllBuildings(destination);
    }

    private static void ReturnIndicatorPlacements(ScopedHashSet<BuildingPlacement> placements)
    {
        if (!ReferenceEquals(placements, _drawingIndicators?.OrderedPlacements))
            placements.Dispose();
    }

    private sealed class ConfirmedDraw
    {
        internal readonly List<SmartBuildingBlueprintRenderer.DrawData> Visible = new();
        internal OverlappingPlacementData? Placements { get; private set; }
        internal ScopedHashSet<BuildingPlacement>? OrderedPlacements { get; private set; }
        internal Selection<BuildingModel>? Selection;
        private SpatialIndex<BuildingModel>? _index;
        private int _revision;
        private Map? _map;
        private (int Buildings, int Islands) _mapVersion;

        internal void Prepare(SpatialIndex<BuildingModel> index, Map map, bool indicators)
        {
            var version = (_mapBuildingsVersion(_mapBuildings(map)), _mapIslandsVersion(_mapIslands(map)));
            if (ReferenceEquals(_index, index) && _revision == index.VisibilityRevision && ReferenceEquals(_map, map) && _mapVersion == version)
                return;
            _index = null;
            Visible.Clear();
            foreach (int order in index.Visible)
            {
                var building = index.Entries[order];
                Visible.Add(new SmartBuildingBlueprintRenderer.DrawData(building.Definition, building.Transform, PlacementAllowability.ValidPlacement));
            }
            DisposePlacements();
            if (indicators)
            {
                Placements = new OverlappingPlacementData();
                OrderedPlacements = ScopedHashSet.Get<BuildingPlacement>();
                foreach (int order in index.Indicators)
                    Placements.AddBuildingPlacement(new BuildingPlacement(index.Entries[order].ToDescriptor(), PlacementAllowability.ValidPlacement, order));
                // 原版绘制仍读取配置对象与地图。这里复用的集合只保存选区的位置和原枚举顺序。
                Placements.GetAllBuildings(OrderedPlacements);
            }
            _map = map;
            _mapVersion = version;
            _revision = index.VisibilityRevision;
            _index = index;
        }

        internal void DisposePlacements()
        {
            Placements?.Dispose();
            Placements = null;
            OrderedPlacements?.Dispose();
            OrderedPlacements = null;
        }
    }
}
