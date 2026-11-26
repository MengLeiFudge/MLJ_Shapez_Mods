namespace Shapez2Performance;

internal static class BulkMapEdits
{
    internal const int MinimumBuildings = 2000;
    private const int MinimumPlatforms = 32;

    internal static bool IsLargeDeletion(IMapModel map, ActionModifyIsland.Payload data)
    {
        if (data.Delete.Count >= MinimumPlatforms)
            return true;
        int count = 0;
        foreach (var target in data.Delete)
        {
            if (map.TryGetIsland(target.IslandId, out _))
                count += map.GetBuildingsCount(target.IslandId);
            if (count >= MinimumBuildings)
                return true;
        }
        return false;
    }

    internal static bool IsLargePlacement(ActionModifyIsland.Payload data)
    {
        if (data.Place.Count >= MinimumPlatforms)
            return true;
        int count = 0;
        foreach (var platform in data.Place)
        {
            count += platform.PlaceBuildings?.Count ?? 0;
            if (count >= MinimumBuildings)
                return true;
        }
        return false;
    }
}
