using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game.Core.Coordinates;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SignalNetworkTiles
{
    internal const string DisableArgument = "--mlj-perf-original-signal-network-tiles";
    private const int MinimumJunctions = 128;
    private static readonly ConditionalWeakTable<ConnectableSignalNetwork, List<GlobalTileCoordinate>> Tiles = new();

    internal static void Install(Harmony harmony)
    {
        Type network = typeof(ConnectableSignalNetwork);
        Type patch = typeof(SignalNetworkTiles);
        var targets = new (MethodInfo? Original, string Prefix)[]
        {
            (AccessTools.DeclaredPropertyGetter(network, nameof(ConnectableSignalNetwork.NumOccupiedTiles)), nameof(ReadCount)),
            (AccessTools.DeclaredMethod(network, nameof(ConnectableSignalNetwork.GetOccupiedTile)), nameof(ReadTile)),
            (AccessTools.DeclaredMethod(network, nameof(ConnectableSignalNetwork.AddJunction)), nameof(Invalidate)),
            (AccessTools.DeclaredMethod(network, nameof(ConnectableSignalNetwork.RemoveJunction)), nameof(Invalidate)),
            (AccessTools.DeclaredMethod(network, nameof(ConnectableSignalNetwork.Clear)), nameof(Invalidate)),
            (AccessTools.DeclaredMethod(network, nameof(ConnectableSignalNetwork.Dispose)), nameof(Invalidate)),
        };
        foreach (var (original, prefix) in targets)
            if (original == null)
                throw new MissingMethodException(network.FullName, $"target for {prefix}");

        try
        {
            foreach (var (original, prefix) in targets)
                harmony.Patch(original!, prefix: new HarmonyMethod(patch, prefix));
        }
        catch
        {
            foreach (var (original, prefix) in targets)
                harmony.Unpatch(original!, AccessTools.DeclaredMethod(patch, prefix));
            throw;
        }
    }

    // 选中整张线路会连续读取所有下标。按原版顺序展开一次，避免每个下标都从头查找。
    private static List<GlobalTileCoordinate> BuildIndex(ConnectableSignalNetwork network)
    {
        var tiles = new List<GlobalTileCoordinate>(network.Junctions.Count);
        foreach (SignalNetworkJunction junction in network.Junctions)
        {
            var building = junction.Building;
            // 使用游戏原方法读取的占地数据，兼容自定义建筑定义。
#pragma warning disable CS0618
            TileVector[] occupied = building.Definition.ConnectorData.Tiles;
#pragma warning restore CS0618
            foreach (TileVector tile in occupied)
                tiles.Add(tile.ToGlobal(in building.Transform));
        }
        return tiles;
    }

    private static bool ReadCount(ConnectableSignalNetwork __instance, ref int __result)
    {
        if (__instance.Junctions.Count < MinimumJunctions)
            return true;
        __result = Tiles.GetValue(__instance, BuildIndex).Count;
        return false;
    }

    private static bool ReadTile(ConnectableSignalNetwork __instance, int __0, ref GlobalTileCoordinate __result)
    {
        if (__instance.Junctions.Count < MinimumJunctions || __0 < 0)
            return true;
        var tiles = Tiles.GetValue(__instance, BuildIndex);
        if (__0 >= tiles.Count)
            return true;
        __result = tiles[__0];
        return false;
    }

    private static void Invalidate(ConnectableSignalNetwork __instance)
    {
        if (__instance.Junctions.Count >= MinimumJunctions)
            Tiles.Remove(__instance);
    }
}
