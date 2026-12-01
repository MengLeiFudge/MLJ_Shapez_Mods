using System;
using System.Collections.Generic;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Importer;
using Game.Core.Blueprint.Importer.Writing;
using Game.Core.Logic;
using HarmonyLib;

namespace Shapez2Performance;

internal static class PlatformBlueprintWriter
{
    private static readonly AccessTools.FieldRef<BlueprintWriter, IEntityResolver> EntityResolver =
        AccessTools.FieldRefAccess<BlueprintWriter, IEntityResolver>(
            PatchGuard.RequireField(typeof(BlueprintWriter), "EntityResolver", typeof(IEntityResolver)));

    [ThreadStatic] internal static bool WritingBuildings;

    internal static IAnnotatedBlueprint Write(IBlueprintWriter writer, BlueprintCandidate candidate, IBlueprintMetadata metadata)
    {
        if (candidate.CandidateIslands.Count == 0 || writer.GetType() != typeof(BlueprintWriter))
            return writer.Write(candidate, metadata);

        IEntityResolver resolver = EntityResolver((BlueprintWriter)writer);
        var definitions = new Dictionary<BuildingDefinitionId, IBuildingDefinition>();
        var groupedBuildings = new List<BuildingBlueprint.Entry>?[candidate.CandidateIslands.Count];
        foreach (BuildingCandidateData building in candidate.CandidateBuildings)
        {
            if (building.ParentIslandIndex is not int index || (uint)index >= (uint)groupedBuildings.Length)
                return writer.Write(candidate, metadata);
            if (!definitions.TryGetValue(building.DefinitionId, out var definition))
            {
                if (!resolver.TryGetDefinition(building.DefinitionId, out definition))
                    return writer.Write(candidate, metadata);
                definitions.Add(building.DefinitionId, definition);
            }
            var entry = new BuildingBlueprint.Entry(definition, building.Transform.Position, building.Transform.Rotation, building.Configuration);
            (groupedBuildings[index] ??= new List<BuildingBlueprint.Entry>()).Add(entry);
        }

        var islands = new IslandBlueprint.Entry[groupedBuildings.Length];
        for (int i = 0; i < islands.Length; i++)
        {
            IslandCandidateData island = candidate.CandidateIslands[i];
            if (!resolver.TryGetDefinition(island.DefinitionId, out var definition))
                return writer.Write(candidate, metadata);
            BuildingBlueprint? buildings = groupedBuildings[i] is { } entries ? BuildBuildings(entries) : null;
            islands[i] = new IslandBlueprint.Entry(definition, island.Transform.Position, island.Transform.Rotation, island.Configuration, buildings);
        }
        return new AnnotatedIslandBlueprint(new IslandBlueprint(islands), metadata);
    }

    private static BuildingBlueprint BuildBuildings(List<BuildingBlueprint.Entry> entries)
    {
        bool previous = WritingBuildings;
        WritingBuildings = true;
        try
        {
            return new BuildingBlueprint(entries);
        }
        finally
        {
            WritingBuildings = previous;
        }
    }
}
