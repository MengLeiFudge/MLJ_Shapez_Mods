using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Core.Collections.Scoped;
using Game.Core.Blueprint;
using Game.Core.Blueprints;
using Game.Core.Coordinates;
using Game.Core.Mode;
using Game.Interaction.EntitiesPlacement;
using Game.Interaction.EntitiesPlacement.BlueprintPlacement;
using Game.Interaction.EntitiesPlacement.PlacerBuilders.Processors;
using Game.Placement.Data;
using Game.Placement.Processing;
using HarmonyLib;

namespace Shapez2Performance;

internal static class PlatformFootprintPreview
{
    internal const string DisableArgument = "--mlj-perf-original-platform-preview";
    internal const int SimplifyAtPlatformCount = 128;
    internal const int MinimumBuildings = 10000;
    internal static bool Enabled { get; private set; }
    [ThreadStatic] private static bool _footprintsOnly;
    [ThreadStatic] private static EntityPlacementRunner? _confirmedRunner;
    private static readonly ConditionalWeakTable<PlacementAllowability[], PlatformBlueprintData> CachedBlueprints = new();
    private static readonly ConditionalWeakTable<BlueprintPlacementInput<GlobalChunkCoordinate>, PreviewClick> PreviewClicks = new();
    private static readonly ConditionalWeakTable<IReadOnlyList<IslandPreviewRenderData>, object> FootprintDraws = new();
    private static readonly AccessTools.FieldRef<ModularEntityPlacer<FlatPlacementData>, List<IPlacementProcessor>> Processors =
        AccessTools.FieldRefAccess<ModularEntityPlacer<FlatPlacementData>, List<IPlacementProcessor>>(
            PatchGuard.RequireField(typeof(ModularEntityPlacer<FlatPlacementData>), "_PlacementProcessors",
                typeof(List<IPlacementProcessor>)));
    private static Func<BlueprintBuildingStaticAllowabilityCacheComputer, BuildingBlueprint.Entry, PlacementAllowability> _checkBuilding = null!;

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(PlatformFootprintPreview);
        Type starter = PatchGuard.RequireType("BlueprintStarter, Game.Orchestration");
        Type processor = typeof(IslandBlueprintProcessor);
        Type cache = typeof(BlueprintBuildingStaticAllowabilityCacheComputer);
        MethodInfo create = PatchGuard.RequireMethod(starter, "CreateBlueprintPlacer",
            new[] { typeof(IAnnotatedBlueprint) }, typeof(IEntityPlacer));
        PatchGuard.RequireBody(create, "ModularEntityPlacer`1", "GeneralIslandPlacementRulesProcessor");
        MethodInfo build = PatchGuard.RequireMethod(processor, "AddIslandBlueprintToPlacementData", new[]
        {
            typeof(IPlacementData), typeof(IslandBlueprint), typeof(IReadOnlyMapLayoutModel), typeof(GlobalChunkTransform),
            typeof(bool), typeof(bool), typeof(ICachedBuildingBlueprintData<PlacementAllowability>),
            typeof(int).MakeByRefType(), typeof(int).MakeByRefType(), typeof(int).MakeByRefType(),
        }, typeof(void));
        PatchGuard.RequireBody(build, "TryGetConfig", "AddIslandPlacement", "AddBuildingBlueprintToPlacementData");
        MethodInfo process = PatchGuard.RequireMethod(processor, nameof(IslandBlueprintProcessor.Process), new[]
        {
            typeof(IPlacementData), typeof(PlacementInputHolder), typeof(IMapModel), typeof(IReadOnlyMapLayoutModel),
            typeof(IPlacementErrors),
        }, typeof(void));
        PatchGuard.RequireBody(process, "AddIslandBlueprintToPlacementData", "TryGetUniqueDataAttached");
        MethodInfo checkBuilding = PatchGuard.RequireMethod(cache, "CheckBuildingAllowability",
            new[] { typeof(BuildingBlueprint.Entry) }, typeof(PlacementAllowability));
        PatchGuard.RequireBody(checkBuilding, "IsBuildingUnlocked", "IsBuildingInsideAvailableLayerRange");
        MethodInfo computeData = PatchGuard.RequireMethod(cache, nameof(BlueprintBuildingStaticAllowabilityCacheComputer.ComputeData),
            new[] { typeof(IBlueprint) }, typeof(ICachedBlueprintData));
        PatchGuard.RequireBody(computeData, "CheckBuildingAllowability", "CachedBuildingBlueprintData`1");
        MethodInfo cost = PatchGuard.RequireMethod(typeof(BlueprintCostPlacementProcessor), nameof(BlueprintCostPlacementProcessor.Process), new[]
        {
            typeof(IPlacementData), typeof(PlacementInputHolder), typeof(IMapModel), typeof(IReadOnlyMapLayoutModel),
            typeof(IPlacementErrors),
        }, typeof(void));
        PatchGuard.RequireBody(cost, "set_CostBlueprintPoints", "WillBePlaced");
        MethodInfo track = PatchGuard.RequireMethod(typeof(CompletePlacementTracker), nameof(CompletePlacementTracker.Track), new[]
        {
            typeof(InputDownstreamContext), typeof(Viewport), typeof(PlacementInputHolder), typeof(IReadOnlyMapLayoutModel),
            typeof(IPlacementData), typeof(IPlacementErrors), typeof(bool).MakeByRefType(),
        }, typeof(void));
        PatchGuard.RequireBody(track, "ConsumeWasDeactivated", "get_Confirmed");
        MethodInfo execute = PatchGuard.RequireMethod(typeof(EntityPlacementRunner), "ExecutePlacementAction",
            Type.EmptyTypes, typeof(IPlayerAction));
        PatchGuard.RequireBody(execute, "get_CanAfford", "TryScheduleAction");
        MethodInfo modify = PatchGuard.RequireMethod(typeof(EntityPlacementRunner), "ModifyLayoutWithPlacementData",
            new[] { typeof(IPlacementData) }, typeof(void));
        PatchGuard.RequireBody(modify, "ComputeBuildingsToModify", "ComputeIslandsToModify");
        MethodInfo update = PatchGuard.RequireMethod(typeof(EntityPlacementRunner), nameof(EntityPlacementRunner.Update),
            new[] { typeof(InputDownstreamContext), typeof(FrameDrawOptions) }, typeof(void));
        PatchGuard.RequireBody(update, "UpdateCurrentPlacer", "OnPlacementDataChange");
        MethodInfo updateDrawers = PatchGuard.RequireMethod(typeof(EntityPlacementDrawer), "UpdatePlacementDataForAllDrawers",
            new[] { typeof(IPlacementData), typeof(PlacementInputHolder) }, typeof(void));
        PatchGuard.RequireBody(updateDrawers, "SetNewPlacementData");
        MethodInfo islands = PatchGuard.RequireMethod(typeof(PlacementIslandsDrawer), nameof(PlacementIslandsDrawer.SetNewPlacementData),
            new[] { typeof(IPlacementData), typeof(PlacementInputHolder) }, typeof(void));
        PatchGuard.RequireBody(islands, "GetAllIslands", "IslandPreviewRenderData");
        MethodInfo preview = PatchGuard.RequireMethod(typeof(IslandsPreviewDrawer), nameof(IslandsPreviewDrawer.Draw), new[]
        {
            typeof(IReadOnlyMapLayout), typeof(FrameDrawOptions), typeof(IReadOnlyList<IslandPreviewRenderData>),
            typeof(bool), typeof(bool), typeof(bool),
        }, typeof(void));
        PatchGuard.RequireBody(preview, "DrawIsland");
        _checkBuilding = AccessTools.MethodDelegate<
            Func<BlueprintBuildingStaticAllowabilityCacheComputer, BuildingBlueprint.Entry, PlacementAllowability>>(checkBuilding);
        batch.Patch(build, transpiler: new HarmonyMethod(patch, nameof(DelayBuildings)));
        batch.Patch(process, prefix: new HarmonyMethod(patch, nameof(Begin)),
            finalizer: new HarmonyMethod(patch, nameof(End)));
        batch.Patch(cost, prefix: new HarmonyMethod(patch, nameof(UseCachedCost)));
        batch.Patch(create, postfix: new HarmonyMethod(patch, nameof(ConfigurePlatformPlacer)));
        batch.Patch(track, prefix: new HarmonyMethod(patch, nameof(RequirePreviewClick)));
        batch.Patch(computeData, prefix: new HarmonyMethod(patch, nameof(CacheBuildingAllowability)));
        batch.Patch(execute, postfix: new HarmonyMethod(patch, nameof(MarkScheduledPlacement)));
        batch.Patch(modify, prefix: new HarmonyMethod(patch, nameof(SkipCommittedPreview)));
        batch.Patch(update, finalizer: new HarmonyMethod(patch, nameof(ClearScheduledPlacement)));
        batch.Patch(updateDrawers, prefix: new HarmonyMethod(patch, nameof(UpdatePlatformDrawer)));
        batch.Patch(islands, prefix: new HarmonyMethod(patch, nameof(ColorPlatformWarnings)));
        batch.Patch(preview, prefix: new HarmonyMethod(patch, nameof(SkipPreviewDecorations)));

        PlatformDetailPreview.Install(batch);
        batch.OnCommit(() => Enabled = true, () => Enabled = false);
    }

    private static void MarkScheduledPlacement(EntityPlacementRunner __instance, IPlayerAction? __result,
        PlayerActionManager ___PlayerActions, IPlacementData ___CurrentPlacementData)
    {
        if (__result is ActionModifyIsland { Data.Delete.Count: 0 } &&
            ___CurrentPlacementData is IFlatPlacementData data && data.Buildings.Count >= MinimumBuildings &&
            ___PlayerActions.IsActionScheduled(__result))
            _confirmedRunner = __instance;
    }

    private static bool SkipCommittedPreview(EntityPlacementRunner __instance, IPlacementData __0,
        IEntityPlacer? ___CurrentPlacer, StagingPlacementMapExtender ___LazyStagingPlacementMap)
    {
        if (ReferenceEquals(_confirmedRunner, __instance))
            return false;
        if (___CurrentPlacer == null || !IsLargePreview(__0, ___CurrentPlacer.PlacementInput))
            return true;
        ___LazyStagingPlacementMap.Clear();
        return false;
    }

    private static bool IsLargePreview(IPlacementData data, PlacementInputHolder input)
    {
        if (!input.TryAs<BlueprintPlacementInput<GlobalChunkCoordinate>>(out var placement) || placement.Confirmed ||
            GetCachedBlueprint(data) is not { } blueprint)
            return false;

        long copies = CountCopies(placement, blueprint.Dimensions);
        return copies * blueprint.Blueprint.Entries.Length >= SimplifyAtPlatformCount ||
            copies * blueprint.Blueprint.BuildingCount >= MinimumBuildings;
    }

    private static bool UpdatePlatformDrawer(EntityPlacementDrawer __instance, IPlacementData __0, PlacementInputHolder __1,
        IPlacementDrawer[] ___PlacementDrawers, Core.Logging.ILogger ___Logger)
    {
        bool hasPlatformInput = __1.TryAs<BlueprintPlacementInput<GlobalChunkCoordinate>>(out var input);
        bool simplified = IsLargePreview(__0, __1);
        bool expanded = simplified && PlatformDetailPreview.IsExpanded(input);
        bool placed = _confirmedRunner != null && hasPlatformInput && input.Confirmed;
        foreach (IPlacementDrawer drawer in ___PlacementDrawers)
            if (drawer is PlacementBuildingsDrawer buildings)
                PlatformDetailPreview.SetExpanded(buildings, expanded);
        PlatformDetailPreview.SetIndicators(__0, expanded);
        if (!placed && (!simplified || expanded))
            return true;
        using var empty = new FlatPlacementData(___Logger);
        foreach (IPlacementDrawer drawer in ___PlacementDrawers)
        {
            try
            {
                if (drawer is PlacementIslandsDrawer)
                    drawer.SetNewPlacementData(__0, __1);
                else
                    drawer.SetNewPlacementData(empty, default);
            }
            catch (Exception e)
            {
                ___Logger.Exception?.LogException(e);
            }
        }
        return false;
    }

    private static bool ColorPlatformWarnings(IPlacementData __0, PlacementInputHolder __1, List<IslandPreviewRenderData> ___DrawData)
    {
        bool footprints = UsesFootprints(__0, __1);
        if (footprints)
            FootprintDraws.GetValue(___DrawData, static _ => new object());
        else
            FootprintDraws.Remove(___DrawData);
        if (!footprints || !__0.CanAfford ||
            GetCachedBlueprint(__0) is not { PlatformsWithBlockedBuildings: { } blocked } blueprint)
            return true;
        var input = __1.As<BlueprintPlacementInput<GlobalChunkCoordinate>>();

        long blueprintPlacementCount = (long)blocked.Length * CountCopies(input, blueprint.Dimensions);
        ___DrawData.Clear();
        using var islands = ScopedHashSet.Get<IslandPlacement>();
        __0.GetAllIslands(islands);
        foreach (IslandPlacement island in islands)
        {
            // Appended neighbor upgrades are not blueprint entries.
            int index = island.PlacementIndex;
            bool hasBlockedBuildings = index >= 0 && index < blueprintPlacementCount && blocked[index % blocked.Length];
            var color = hasBlockedBuildings ? PlacementAllowability.InvalidPlacement : island.PlacementAllowability;
            ___DrawData.Add(new IslandPreviewRenderData(island.Descriptor, color));
        }
        return false;
    }

    private static void SkipPreviewDecorations(IReadOnlyList<IslandPreviewRenderData> __2, ref bool __3, ref bool __4, ref bool __5)
    {
        if (__2.Count >= SimplifyAtPlatformCount && __3 && __4 && __5 && FootprintDraws.TryGetValue(__2, out _))
            __3 = __4 = __5 = false;
    }

    private static void ClearScheduledPlacement(EntityPlacementRunner __instance)
    {
        if (ReferenceEquals(_confirmedRunner, __instance))
            _confirmedRunner = null;
    }

    private static void Begin(IPlacementData __0, PlacementInputHolder __1, out bool __state)
    {
        __state = _footprintsOnly;
        _footprintsOnly = UsesFootprints(__0, __1);
    }

    private static void End(bool __state) => _footprintsOnly = __state;

    private static bool UsesFootprints(IPlacementData data, PlacementInputHolder input) =>
        IsLargePreview(data, input) && !PlatformDetailPreview.IsExpanded(input.As<BlueprintPlacementInput<GlobalChunkCoordinate>>());

    private static IEnumerable<CodeInstruction> DelayBuildings(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        FieldInfo buildings = PatchGuard.RequireField(typeof(IslandBlueprint.Entry), nameof(IslandBlueprint.Entry.BuildingBlueprint), typeof(BuildingBlueprint));
        int index = body.FindIndex(op => op.LoadsField(buildings));
        if (index < 0 || body.Count(op => op.LoadsField(buildings)) != 2 ||
            (body[index + 1].opcode != OpCodes.Brfalse && body[index + 1].opcode != OpCodes.Brfalse_S))
            throw new InvalidOperationException("找不到平台预览展开建筑的分支。");
        body.Insert(index + 1, new CodeInstruction(OpCodes.Call,
            PatchGuard.RequireOwnedHook(typeof(PlatformFootprintPreview), nameof(IncludeBuildings))));
        return body;
    }

    private static bool IncludeBuildings(BuildingBlueprint? buildings) => buildings != null && !_footprintsOnly;

    private static bool UseCachedCost(IPlacementData __0, PlacementInputHolder __1, DifficultyGameParameters ___GameDifficulty,
        BlueprintCurrencyManager ___BlueprintCurrencyManager)
    {
        if (!UsesFootprints(__0, __1) || GetCachedBlueprint(__0) is not { } blueprint)
            return true;

        int copies = CountCopies(__1.As<BlueprintPlacementInput<GlobalChunkCoordinate>>(), blueprint.Dimensions);
        __0.CostBlueprintPoints = true;
        __0.BlueprintCost = BuildingBlueprintCostExtensions.ComputeCost(blueprint.BuildingCount * copies, ___GameDifficulty);
        __0.CanAffordBlueprintCost = ___BlueprintCurrencyManager.BlueprintCurrency >= __0.BlueprintCost;
        return false;
    }

    internal static int CountCopies(BlueprintPlacementInput<GlobalChunkCoordinate> input, ChunkDimensions dimensions)
    {
        ChunkVector span = input.EndPosition - input.StartPosition;
        bool turn = input.Rotation == GridRotation.RotateCW || input.Rotation == GridRotation.RotateCCW;
        return (Math.Abs(span.x) / (turn ? dimensions.y : dimensions.x) + 1) *
            (Math.Abs(span.y) / (turn ? dimensions.x : dimensions.y) + 1) *
            (Math.Abs(span.z) / dimensions.z + 1);
    }

    private static PlatformBlueprintData? GetCachedBlueprint(IPlacementData data) =>
        data.AdditionalData.TryGetUniqueDataAttached<ICachedBuildingBlueprintData<PlacementAllowability>>(
            MultipleAdditionalDataOutcome.ReturnFirst, out var cached) && CachedBlueprints.TryGetValue(cached.Data, out var blueprint)
            ? blueprint : null;

    private static bool CacheBuildingAllowability(BlueprintBuildingStaticAllowabilityCacheComputer __instance, IBlueprint __0,
        ref ICachedBlueprintData __result)
    {
        if (__0 is not IslandBlueprint blueprint)
            return true;

        // The native check only uses the definition and the local height of the building.
        var byDefinitionAndHeight = blueprint.BuildingCount >= MinimumBuildings
            ? new Dictionary<(IBuildingDefinition, int), PlacementAllowability>() : null;
        var values = new PlacementAllowability[blueprint.BuildingCount];
        bool[]? blocked = null;
        int buildingIndex = 0;
        int allowedBuildings = 0;
        for (int islandIndex = 0; islandIndex < blueprint.Entries.Length; islandIndex++)
        {
            if (blueprint.Entries[islandIndex].BuildingBlueprint is not { } buildings)
                continue;
            foreach (BuildingBlueprint.Entry building in buildings.Entries)
            {
                var key = (building.Definition, building.Tile_L.z);
                if (byDefinitionAndHeight == null || !byDefinitionAndHeight.TryGetValue(key, out var allowability))
                {
                    allowability = _checkBuilding(__instance, building);
                    byDefinitionAndHeight?.Add(key, allowability);
                }
                values[buildingIndex++] = allowability;
                if (allowability.WillBePlaced())
                    allowedBuildings++;
                else
                    (blocked ??= new bool[blueprint.Entries.Length])[islandIndex] = true;
            }
        }
        CachedBlueprints.Add(values, new PlatformBlueprintData(blueprint, allowedBuildings, blocked));
        __result = new CachedBuildingBlueprintData<PlacementAllowability>(values);
        return false;
    }

    private static void ConfigurePlatformPlacer(IAnnotatedBlueprint __0, IEntityPlacer __result, IInteractionMode ___InteractionMode)
    {
        if (__0 is not AnnotatedIslandBlueprint blueprint || __result is not ModularEntityPlacer<FlatPlacementData> placer)
            return;
        var research = PlatformPreviewResearch.Attach(___InteractionMode, placer);
        placer.InsertTracker(new ObservePreviewClick(research), 0);
        placer.AddTrackerAtEnd(new PlatformDetailPreview(blueprint.IslandBlueprint));
        if (placer.PlacementProcessors.FirstOrDefault(processor => processor is IReplacementRulesProcessor) is { } replacement)
            placer.ReplaceProcessor<IReplacementRulesProcessor>(new ReplacementOnConfirm(replacement));

        var processors = Processors(placer);
        for (int i = 0; i < processors.Count; i++)
        {
            IPlacementProcessor processor = processors[i];
            Type type = processor.GetType();
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(NeighborPathUpgradeProcessor<,,,,,,,,,,,,>))
                processors[i] = new NeighborConnectionsOnConfirm(processor, (IPlacementProcessorWorkerGenerator)processor);
        }
    }

    private static bool RequirePreviewClick(InputDownstreamContext __0, PlacementInputHolder __2,
        IPlacementData __4, ref bool __6)
    {
        if (!IsLargePreview(__4, __2) ||
            (PreviewClicks.TryGetValue(__2.As<BlueprintPlacementInput<GlobalChunkCoordinate>>(), out var click) && click.Armed))
            return true;
        var input = __2.As<BlueprintPlacementInput<GlobalChunkCoordinate>>();
        __0.ConsumeWasDeactivated(ObservePreviewClick.Binding);
        __6 = input.Confirmed;
        input.Confirmed = false;
        return false;
    }

    private sealed class PreviewClick
    {
        internal bool Armed;
    }

    private sealed class ObservePreviewClick : IPlacementTracker
    {
        internal const string Binding = "building-placement.confirm-placement";
        private readonly PlatformPreviewResearch? _research;

        internal ObservePreviewClick(PlatformPreviewResearch? research) => _research = research;

        public void Track(InputDownstreamContext inputContext, Viewport viewport, PlacementInputHolder placementInput,
            IReadOnlyMapLayoutModel map, IPlacementData placementData, IPlacementErrors placementErrors, out bool inputUpdated)
        {
            var input = placementInput.As<BlueprintPlacementInput<GlobalChunkCoordinate>>();
            if (IsLargePreview(placementData, placementInput))
            {
                var click = PreviewClicks.GetValue(input, static _ => new PreviewClick());
                if (inputContext.IsActivated(Binding))
                    click.Armed = placementData is IFlatPlacementData { Islands.Count: > 0 };
                else if (!inputContext.IsActive(Binding) && !inputContext.IsDeactivated(Binding))
                    click.Armed = false;
            }
            else
            {
                PreviewClicks.Remove(input);
            }
            inputUpdated = _research?.Refresh() == true;
        }
    }

    internal sealed class PlatformBlueprintData
    {
        internal readonly IslandBlueprint Blueprint;
        internal ChunkDimensions Dimensions => Blueprint.Dimensions;
        internal readonly int BuildingCount;
        internal readonly bool[]? PlatformsWithBlockedBuildings;

        internal PlatformBlueprintData(IslandBlueprint blueprint, int buildingCount, bool[]? platformsWithBlockedBuildings)
        {
            Blueprint = blueprint;
            BuildingCount = buildingCount;
            PlatformsWithBlockedBuildings = platformsWithBlockedBuildings;
        }
    }

    private sealed class NeighborConnectionsOnConfirm : IPlacementProcessor, IPlacementProcessorWorkerGenerator
    {
        private readonly IPlacementProcessor _processor;
        private readonly IPlacementProcessorWorkerGenerator _workers;

        internal NeighborConnectionsOnConfirm(IPlacementProcessor processor, IPlacementProcessorWorkerGenerator workers)
        {
            _processor = processor;
            _workers = workers;
        }

        private static bool Delay(IPlacementData data, PlacementInputHolder input) =>
            UsesFootprints(data, input) && !input.As<BlueprintPlacementInput<GlobalChunkCoordinate>>().UseForce;

        public void Process(IPlacementData data, PlacementInputHolder input, IMapModel realMap,
            IReadOnlyMapLayoutModel virtualMap, IPlacementErrors errors)
        {
            if (!Delay(data, input))
                _processor.Process(data, input, realMap, virtualMap, errors);
        }

        public int JobCount(in PlacementContext context, out int expectedJobTimeInMicroseconds)
        {
            if (!Delay(context.PlacementData, context.PlacementInput))
                return _workers.JobCount(in context, out expectedJobTimeInMicroseconds);
            expectedJobTimeInMicroseconds = 0;
            return 0;
        }

        public void CreateWorkers<TWorkerList>(in PlacementContext context, int workers, TWorkerList outWorkers)
            where TWorkerList : IList<IPlacementProcessingWorker> => _workers.CreateWorkers(in context, workers, outWorkers);

        public void Cleanup() => _workers.Cleanup();
    }

    private sealed class ReplacementOnConfirm : IPlacementProcessor, IReplacementRulesProcessor
    {
        private readonly IPlacementProcessor _replacement;

        internal ReplacementOnConfirm(IPlacementProcessor replacement) => _replacement = replacement;

        public void Process(IPlacementData placementData, PlacementInputHolder placementInput, IMapModel realMap,
            IReadOnlyMapLayoutModel virtualMap, IPlacementErrors placementErrors)
        {
            if (!UsesFootprints(placementData, placementInput) || placementInput.As<BlueprintPlacementInput<GlobalChunkCoordinate>>().UseForce)
                _replacement.Process(placementData, placementInput, realMap, virtualMap, placementErrors);
        }
    }
}
