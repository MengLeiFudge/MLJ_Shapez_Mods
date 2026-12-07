using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Game.Core.Blueprint;
using Game.Core.Coordinates;
using Game.Interaction.EntitiesPlacement;
using Game.Placement.Data;
using Game.Placement.Processing;
using HarmonyLib;

namespace Shapez2Performance;

internal sealed class PlatformDetailPreview : IPlacementTracker
{
    internal const int MaximumExpandedBuildings = 100_000;
    private static readonly long SettleTicks = Stopwatch.Frequency / 5;
    private static readonly ConditionalWeakTable<BlueprintPlacementInput<GlobalChunkCoordinate>, PlatformDetailPreview> Inputs = new();
    private static readonly ConditionalWeakTable<PlacementBuildingsDrawer, object> ExpandedDrawers = new();
    private static readonly ConditionalWeakTable<IPlacementData, BuildingSelectionRendering.PlatformIndicators> Indicators = new();
    private static AccessTools.FieldRef<BuildingPlacementIndicatorDrawer, IMapModel> _map = null!;
    private readonly IslandBlueprint _blueprint;
    private BlueprintPlacementInput<GlobalChunkCoordinate>? _input;
    private (GlobalChunkCoordinate Start, GlobalChunkCoordinate End, GridRotation Rotation, bool Primary, bool Secondary) _pose;
    private long _changedAt;
    private bool _expanded;

    internal PlatformDetailPreview(IslandBlueprint blueprint) => _blueprint = blueprint;

    internal static void Install(PatchBatch batch)
    {
        BuildingSelectionRendering.PrepareBlueprintDrawing();
        var draw = PatchGuard.RequireMethod(typeof(PlacementBuildingsDrawer), nameof(PlacementBuildingsDrawer.Draw),
            new[] { typeof(FrameDrawOptions) }, typeof(void));
        PatchGuard.RequireBody(draw, "RenderingData", "SmartBuildingBlueprintRenderer.Draw");
        batch.Patch(draw, prefix: new HarmonyMethod(typeof(PlatformDetailPreview), nameof(DrawExpanded)));
        var indicatorType = typeof(BuildingPlacementIndicatorDrawer);
        _map = AccessTools.FieldRefAccess<BuildingPlacementIndicatorDrawer, IMapModel>(
            PatchGuard.RequireField(indicatorType, "Map", typeof(IMapModel)));
        var indicatorDraw = PatchGuard.RequireMethod(indicatorType, nameof(BuildingPlacementIndicatorDrawer.Draw),
            new[] { typeof(FrameDrawOptions) }, typeof(void));
        PatchGuard.RequireBody(indicatorDraw, "GetAllBuildings", "TryGetIsland", "GetPlacementIndicators");
        batch.Patch(indicatorDraw, transpiler: new HarmonyMethod(typeof(PlatformDetailPreview), nameof(FilterIndicators))
        {
            priority = Priority.Last
        });
    }

    internal static bool IsExpanded(BlueprintPlacementInput<GlobalChunkCoordinate> input) =>
        Inputs.TryGetValue(input, out var preview) && preview._expanded;

    internal static void SetExpanded(PlacementBuildingsDrawer drawer, bool expanded)
    {
        if (expanded)
            ExpandedDrawers.GetValue(drawer, static _ => new object());
        else
            ExpandedDrawers.Remove(drawer);
    }

    internal static void SetIndicators(IPlacementData data, bool expanded)
    {
        Indicators.Remove(data);
        if (expanded && data is IFlatPlacementData flat)
            Indicators.Add(data, new BuildingSelectionRendering.PlatformIndicators(flat));
    }

    private static bool DrawExpanded(PlacementBuildingsDrawer __instance, FrameDrawOptions __0,
        List<SmartBuildingBlueprintRenderer.DrawData> ___RenderingData)
    {
        if (!ExpandedDrawers.TryGetValue(__instance, out _))
            return true;
        return __0.LOD.BuildingLOD <= 3 && !BuildingSelectionRendering.TryDrawIndexedBlueprint(__0, ___RenderingData);
    }

    private static IEnumerable<CodeInstruction> FilterIndicators(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var gather = PatchGuard.RequireMethod(typeof(IPlacementData), nameof(IPlacementData.GetAllBuildings),
            new[] { typeof(ICollection<BuildingPlacement>) }, typeof(void));
        var fill = PatchGuard.RequireOwnedHook(typeof(BuildingSelectionRendering), nameof(BuildingSelectionRendering.FillIndicatorPlacements));
        bool IsGather(CodeInstruction op) => op.Calls(gather) || op.Calls(fill);
        int index = body.FindIndex(IsGather);
        if (index < 0 || body.Count(IsGather) != 1)
            throw new InvalidOperationException("找不到建筑放置指示器读取预览建筑的位置。");
        body.Insert(index, new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(body[index]));
        body.Insert(index + 1, new CodeInstruction(OpCodes.Ldarg_1));
        body[index + 2].opcode = OpCodes.Call;
        body[index + 2].operand = PatchGuard.RequireOwnedHook(typeof(PlatformDetailPreview), nameof(GetIndicatorBuildings));
        return body;
    }

    private static void GetIndicatorBuildings(IPlacementData data, ICollection<BuildingPlacement> target,
        BuildingPlacementIndicatorDrawer drawer, FrameDrawOptions options)
    {
        if (Indicators.TryGetValue(data, out var preview) && options.Viewport.MainCamera != null)
            preview.Collect(target, _map(drawer), options);
        else
            BuildingSelectionRendering.FillIndicatorPlacements(data, target);
    }

    public void Track(InputDownstreamContext inputContext, Viewport viewport, PlacementInputHolder placementInput,
        IReadOnlyMapLayoutModel map, IPlacementData placementData, IPlacementErrors placementErrors, out bool inputUpdated)
    {
        var input = placementInput.As<BlueprintPlacementInput<GlobalChunkCoordinate>>();
        var pose = (input.StartPosition, input.EndPosition, input.Rotation, input.MirroredAcrossPrimaryAxis, input.MirroredAcrossSecondaryAxis);
        long now = Stopwatch.GetTimestamp();
        if (!ReferenceEquals(_input, input))
        {
            _input = input;
            Inputs.Add(input, this);
            _changedAt = now;
        }
        if (!_pose.Equals(pose) || !input.StartedPlacement || input.StartedDragging)
            _changedAt = now;
        _pose = pose;

        long copies = PlatformFootprintPreview.CountCopies(input, _blueprint.Dimensions);
        long buildings = copies * _blueprint.BuildingCount;
        bool expanded = buildings > 0 && buildings <= MaximumExpandedBuildings &&
            (buildings >= PlatformFootprintPreview.MinimumBuildings ||
                copies * _blueprint.Entries.Length >= PlatformFootprintPreview.SimplifyAtPlatformCount) &&
            input.StartedPlacement && !input.StartedDragging && !input.Cancelled &&
            now - _changedAt >= SettleTicks;
        inputUpdated = _expanded != expanded;
        _expanded = expanded;
    }
}
