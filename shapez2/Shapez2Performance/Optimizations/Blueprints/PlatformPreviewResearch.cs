using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Game.Interaction.EntitiesPlacement;
using Game.Interaction.EntitiesPlacement.BlueprintPlacement;
using Game.Placement.Data;
using HarmonyLib;

namespace Shapez2Performance;

internal sealed class PlatformPreviewResearch
{
    private static readonly ConditionalWeakTable<ResearchUnlockProgressManager, ResearchRevision> Revisions = new();
    private static readonly AccessTools.FieldRef<BaseMapInteractionMode, ResearchUnlockProgressManager> Progress =
        AccessTools.FieldRefAccess<BaseMapInteractionMode, ResearchUnlockProgressManager>(
            PatchGuard.RequireField(typeof(BaseMapInteractionMode), "Progress", typeof(ResearchUnlockProgressManager)));
    private static readonly AccessTools.FieldRef<GeneralIslandPlacementRulesProcessor, IIslandPlacementRequirement[]> Requirements =
        AccessTools.FieldRefAccess<GeneralIslandPlacementRulesProcessor, IIslandPlacementRequirement[]>(
            PatchGuard.RequireField(typeof(GeneralIslandPlacementRulesProcessor), "IslandPlacementRequirements", typeof(IIslandPlacementRequirement[])));
    private static readonly AccessTools.FieldRef<BlueprintCachedDataProcessor, List<ICachedBlueprintData>> CachedData =
        AccessTools.FieldRefAccess<BlueprintCachedDataProcessor, List<ICachedBlueprintData>>(
            PatchGuard.RequireField(typeof(BlueprintCachedDataProcessor), "CachedData", typeof(List<ICachedBlueprintData>)));
    private static readonly AccessTools.FieldRef<BlueprintCachedDataProcessor, bool> Computed =
        AccessTools.FieldRefAccess<BlueprintCachedDataProcessor, bool>(
            PatchGuard.RequireField(typeof(BlueprintCachedDataProcessor), "Computed", typeof(bool)));

    private readonly BlueprintCachedDataProcessor _buildings;
    private readonly ResearchRevision _revision;
    private readonly CachedPlatformUnlock? _platforms;
    private int _lastRevision;

    internal static PlatformPreviewResearch? Attach(IInteractionMode mode, ModularEntityPlacer<FlatPlacementData> placer)
    {
        if (mode.GetType() != typeof(BaseMapInteractionMode) ||
            placer.PlacementProcessors.OfType<BlueprintCachedDataProcessor>().FirstOrDefault() is not { } buildings)
            return null;

        CachedPlatformUnlock? platforms = null;
        if (placer.PlacementProcessors.OfType<GeneralIslandPlacementRulesProcessor>().FirstOrDefault() is { } rules)
        {
            var requirements = Requirements(rules);
            int index = Array.FindIndex(requirements, static rule => rule.GetType() == typeof(IslandUnlockedPlacementRequirement));
            if (index >= 0)
            {
                platforms = new CachedPlatformUnlock(requirements[index]);
                requirements[index] = platforms;
            }
        }

        var revision = Revisions.GetValue(Progress((BaseMapInteractionMode)mode), static progress => new ResearchRevision(progress));
        return new PlatformPreviewResearch(buildings, revision, platforms);
    }

    private PlatformPreviewResearch(BlueprintCachedDataProcessor buildings, ResearchRevision revision, CachedPlatformUnlock? platforms)
    {
        _buildings = buildings;
        _revision = revision;
        _lastRevision = revision.Value;
        _platforms = platforms;
    }

    internal bool Refresh()
    {
        if (_lastRevision == _revision.Value)
            return false;
        _lastRevision = _revision.Value;
        _platforms?.Clear();
        CachedData(_buildings).Clear();
        Computed(_buildings) = false;
        return true;
    }

    private sealed class ResearchRevision
    {
        internal int Value { get; private set; }

        internal ResearchRevision(ResearchUnlockProgressManager progress)
        {
            progress.OnChanged.Register(() => Value++);
        }
    }

    private sealed class CachedPlatformUnlock : IIslandPlacementRequirement
    {
        private readonly IIslandPlacementRequirement _original;
        private readonly Dictionary<IIslandDefinition, bool> _byDefinition = new();

        internal CachedPlatformUnlock(IIslandPlacementRequirement original) => _original = original;

        public bool Check(IMapModel map, IslandDescriptor island)
        {
            if (!_byDefinition.TryGetValue(island.Definition, out bool unlocked))
            {
                unlocked = _original.Check(map, island);
                _byDefinition.Add(island.Definition, unlocked);
            }
            return unlocked;
        }

        internal void Clear() => _byDefinition.Clear();
    }
}
