using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Events;
using Game.Content.BuildingPath;
using Game.Content.BuildingPath.Simulation;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class ConveyorPathRemoval
{
    internal const string DisableArgument = "--mlj-perf-original-conveyor-removal";
    private const int MinimumPathLength = 4;
    [ThreadStatic] private static PlatformRemoval? _platform;
    private static Action<ConveyorSimulationSystem, ConnectableConveyorSimulation> _deletePath = null!;
    private static Action<ConveyorSimulationSystem, BuildingInstance> _removeTile = null!;
    private static Func<ConveyorSimulationSystem, Dictionary<GlobalTileCoordinate, ConnectableConveyorSimulation>> _getPaths = null!;

    internal static int BatchedPaths { get; private set; }
    internal static int BatchedBuildings { get; private set; }

    internal static void Install(PatchBatch batch)
    {
        Type pathSystem = typeof(BuildingPathSimulationSystem<ConnectableConveyorSimulation, BuildingItemInput, BuildingItemOutput>);
        MethodInfo deletePath = PatchGuard.RequireMethod(pathSystem, "DeletePath",
            new[] { typeof(ConnectableConveyorSimulation) }, typeof(void));
        MethodInfo removeBuilding = PatchGuard.RequireMethod(pathSystem, "RemoveBuildingFromPath",
            new[] { typeof(BuildingInstance) }, typeof(void));
        _deletePath = AccessTools.MethodDelegate<Action<ConveyorSimulationSystem, ConnectableConveyorSimulation>>(deletePath);
        _removeTile = AccessTools.MethodDelegate<Action<ConveyorSimulationSystem, BuildingInstance>>(removeBuilding);
        var paths = AccessTools.FieldRefAccess<ConveyorSimulationSystem, Dictionary<GlobalTileCoordinate, ConnectableConveyorSimulation>>(
            PatchGuard.RequireField(pathSystem, "PathByPosition",
                typeof(Dictionary<GlobalTileCoordinate, ConnectableConveyorSimulation>)));
        _getPaths = system => paths(system);

        MethodInfo terminate = PatchGuard.RequireMethod(typeof(Simulator), "TerminateBuildingOffer",
            new[] { typeof(BuildingInstance), typeof(int), typeof(IReadOnlyMapLayout) }, typeof(void));
        MethodInfo deleteIsland = PatchGuard.RequireMethod(typeof(Map), nameof(Map.DeleteIsland),
            new[] { typeof(IslandId).MakeByRefType() }, typeof(void));
        MethodInfo deletePlatforms = PatchGuard.RequireMethod(typeof(ActionModifyIsland), "ExecuteDelete",
            new[] { typeof(Core.Logging.ILogger), typeof(List<ActionModifyIsland.PlacePayload>) }, typeof(void));
        MethodInfo editBuildings = PatchGuard.RequireMethod(typeof(ActionModifyBuildings), "ExecuteInternal",
            new[] { typeof(IInteractionMode), typeof(IPlayerAction).MakeByRefType() }, typeof(void));
        MethodInfo findTile = PatchGuard.RequireMethod(typeof(Simulator), nameof(Simulator.TryFindTileSimulation),
            new[] { typeof(GlobalTileCoordinate).MakeByRefType(), typeof(ILocalizedTileSimulation).MakeByRefType() }, typeof(bool));
        MethodInfo addBuilding = PatchGuard.RequireMethod(typeof(MapLayout), nameof(MapLayout.AddBuilding),
            new[] { typeof(BuildingInstance) }, typeof(void));

        PatchGuard.RequireBody(deletePath, "OnBeforeSimulationDestroyed", "PathByPosition");
        PatchGuard.RequireBody(removeBuilding, "PathByPosition", "DeletePath");
        PatchGuard.RequireBody(terminate, "BuildingOfferIsTerminated");
        PatchGuard.RequireBody(deleteIsland, "_OnBeforeIslandRemoved", "IMapLayout.RemoveIsland");
        PatchGuard.RequireBody(deletePlatforms, "GetIslandBuildings", "DeleteIsland");
        PatchGuard.RequireBody(editBuildings, "CreateReversePlacement", "TryPlaceBuilding");
        PatchGuard.RequireBody(findTile, "TileBasedSystems", "TryGetTileSimulation");
        PatchGuard.RequireBody(addBuilding, "BuildingsByPosition", "_OnBuildingAdded");

        Type patch = typeof(ConveyorPathRemoval);
        var targets = new (MethodInfo Original, string? Prefix, string? Transpiler, string? Finalizer)[]
        {
            (terminate, null, nameof(UsePathRemoval), null),
            (deleteIsland, nameof(Begin), nameof(FinishBeforeIslandEvent), nameof(End)),
            (deletePlatforms, nameof(BeginIslandAction), null, nameof(End)),
            (editBuildings, nameof(BeginBuildingAction), null, nameof(End)),
            (findTile, nameof(FlushBeforeLookup), null, null),
            (addBuilding, nameof(FlushBeforeAdd), null, null),
        };
        foreach (var target in targets)
        {
            batch.Patch(target.Original,
                prefix: target.Prefix == null ? null : new HarmonyMethod(patch, target.Prefix),
                transpiler: target.Transpiler == null ? null : new HarmonyMethod(patch, target.Transpiler),
                finalizer: target.Finalizer == null ? null : new HarmonyMethod(patch, target.Finalizer));
        }
    }


    private static void BeginIslandAction(ActionModifyIsland __instance, ActionModifyIsland.Payload ___Data, out PlatformRemoval? __state)
    {
        __state = _platform;
        if (__state != null || ___Data.Delete.Count < 2 || !BulkMapEdits.IsLargeDeletion(__instance.Map, ___Data) ||
            __instance.Map.GetType() != typeof(MapModel))
            return;

        var layout = __instance.Map.Layout;
        var states = new HashSet<SimulationStateContainer>();
        foreach (var target in ___Data.Delete)
            if (__instance.Map.TryGetIsland(target.IslandId, out var island))
                states.Add(island.State);
        _platform = new PlatformRemoval(layout, states);
    }

    private static void BeginBuildingAction(ActionModifyBuildings __instance, bool ___UseBunchEditMode, out PlatformRemoval? __state)
    {
        __state = _platform;
        if (__state == null && ___UseBunchEditMode &&
            BuildingRemovalTargets.For(__instance) is { ConveyorPositions: { Count: >= MinimumPathLength } positions } targets)
            _platform = new PlatformRemoval(targets.Map.Layout, positions);
    }

    private static void Begin(Map __instance, in IslandId __0, out PlatformRemoval? __state)
    {
        __state = _platform;
        if (__state is { SpansAction: true })
            return;
        _platform?.Flush();
        _platform = BlueprintRemoval.IsBulkRemoval && __instance.TryGetIsland(in __0, out var island)
            ? new PlatformRemoval(__instance.Layout, island) : null;
    }

    private static void End(PlatformRemoval? __state, Exception? __exception)
    {
        if (ReferenceEquals(__state, _platform))
            return;
        try
        {
            _platform?.Flush(recovering: __exception != null);
        }
        finally
        {
            _platform = __state;
        }
    }

    private static void FlushBeforeLookup(in GlobalTileCoordinate __0, IReadOnlyMapLayout ___Layout)
    {
        if (_platform is { } platform && ReferenceEquals(___Layout, platform.Layout))
            platform.FlushForLookup(in __0);
    }

    private static void FlushBeforeAdd(MapLayout __instance)
    {
        if (_platform is { } platform && ReferenceEquals(__instance, platform.Layout))
            platform.Flush();
    }

    private static IEnumerable<CodeInstruction> UsePathRemoval(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo original = PatchGuard.RequireMethod(typeof(IBuildingTenantSimulationSystem),
            nameof(IBuildingTenantSimulationSystem.BuildingOfferIsTerminated), new[]
            {
                typeof(BuildingInstance).MakeByRefType(), typeof(IReadOnlyMapLayout),
                typeof(SimulationSystemPropagationHandle).MakeByRefType(),
            }, typeof(bool));
        var sites = body.Where(op => op.Calls(original)).ToArray();
        if (sites.Length != 2)
            throw new InvalidOperationException("找不到建筑模拟系统的注销调用。");
        sites[1].opcode = OpCodes.Call;
        sites[1].operand = PatchGuard.RequireMethod(typeof(ConveyorPathRemoval), nameof(TerminateOffer), new[]
        {
            typeof(IBuildingTenantSimulationSystem), typeof(BuildingInstance).MakeByRefType(), typeof(IReadOnlyMapLayout),
            typeof(SimulationSystemPropagationHandle).MakeByRefType(),
        }, typeof(bool));
        return body;
    }

    private static IEnumerable<CodeInstruction> FinishBeforeIslandEvent(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var removalEvent = PatchGuard.RequireField(typeof(Map), "_OnBeforeIslandRemoved",
            typeof(MultiRegisterEvent<IslandId, IslandInstance>));
        int index = body.FindIndex(op => op.LoadsField(removalEvent));
        if (index < 0 || body.Count(op => op.LoadsField(removalEvent)) != 1)
            throw new InvalidOperationException("找不到平台移除通知的位置。");
        var flush = new CodeInstruction(OpCodes.Call, PatchGuard.RequireMethod(typeof(ConveyorPathRemoval),
            nameof(FinishPlatform), Type.EmptyTypes, typeof(void)));
        flush.labels.AddRange(body[index].labels);
        body[index].labels.Clear();
        body.Insert(index, flush);
        return body;
    }

    private static void FinishPlatform()
    {
        if (_platform is { SpansAction: false } platform)
            platform.Flush();
    }

    private static bool TerminateOffer(IBuildingTenantSimulationSystem system, in BuildingInstance building,
        IReadOnlyMapLayout layout, in SimulationSystemPropagationHandle propagation)
    {
        if (_platform is { } platform && ReferenceEquals(layout, platform.Layout) && system is ConveyorSimulationSystem conveyors &&
            platform.Defer(conveyors, in building))
            return true;
        return system.BuildingOfferIsTerminated(in building, layout, in propagation);
    }

    private sealed class PlatformRemoval
    {
        internal readonly IReadOnlyMapLayout Layout;
        private readonly IslandInstance _island;
        private readonly HashSet<SimulationStateContainer>? _islandStates;
        private readonly HashSet<GlobalTileCoordinate>? _positions;
        private readonly HashSet<ConnectableConveyorSimulation> _excluded = new();
        internal bool SpansAction => _islandStates != null || _positions != null;
        private Dictionary<ConnectableConveyorSimulation, DeferredPath>? _paths;
        private List<(DeferredPath Path, BuildingInstance Building)>? _deferred;
        private bool _flushing;
        private ConveyorSimulationSystem? _system;

        internal PlatformRemoval(IReadOnlyMapLayout layout, IslandInstance island)
        {
            Layout = layout;
            _island = island;
        }

        internal PlatformRemoval(IReadOnlyMapLayout layout, HashSet<SimulationStateContainer> islandStates)
        {
            Layout = layout;
            _islandStates = islandStates;
        }

        internal PlatformRemoval(IReadOnlyMapLayout layout, HashSet<GlobalTileCoordinate> positions)
        {
            Layout = layout;
            _positions = positions;
        }

        private bool Includes(GlobalTileCoordinate position)
        {
            if (_positions != null)
                return _positions.Contains(position);
            GlobalChunkCoordinate chunk = position.ToChunkCoordinate();
            return Layout.TryGetIsland(in chunk, out var owner) &&
                (_islandStates?.Contains(owner.State) ?? ReferenceEquals(owner.State, _island.State));
        }

        internal bool Defer(ConveyorSimulationSystem system, in BuildingInstance building)
        {
            if (_flushing || !_getPaths(system).TryGetValue(building.Transform.Position, out var path) ||
                path.Buildings.Count < MinimumPathLength || _excluded.Contains(path))
                return false;
            _paths ??= new();
            if (!_paths.TryGetValue(path, out var pending))
            {
                foreach (BuildingInstance member in path.Buildings)
                {
                    if (!Includes(member.Transform.Position))
                    {
                        _excluded.Add(path);
                        return false;
                    }
                }
                pending = new DeferredPath(system, path);
                _paths.Add(path, pending);
                _system = system;
            }
            (_deferred ??= new()).Add((pending, building));
            pending.Count++;
            return true;
        }

        internal void FlushForLookup(in GlobalTileCoordinate position)
        {
            if (!_flushing && _system is { } system && _paths is { Count: > 0 } &&
                _getPaths(system).TryGetValue(position, out var path) && _paths.ContainsKey(path))
                Flush();
        }

        internal void Flush(bool recovering = false)
        {
            if (_flushing || _deferred == null || _deferred.Count == 0)
                return;

            _flushing = true;
            try
            {
                // Native observers keep their ordering. A mid-removal lookup replays incomplete paths first.
                foreach (var (pending, building) in _deferred)
                {
                    if (pending.Removed)
                        continue;
                    if (!recovering && pending.Count == pending.Path.Buildings.Count && !pending.Replaying)
                    {
                        _deletePath(pending.System, pending.Path);
                        BatchedPaths++;
                        BatchedBuildings += pending.Count;
                        pending.Removed = true;
                        continue;
                    }
                    if (recovering && Layout.TryGetBuilding(in building.Transform.Position, out var current) &&
                        ReferenceEquals(current.State, building.State))
                        continue;
                    pending.Replaying = true;
                    _removeTile(pending.System, building);
                }
            }
            finally
            {
                _deferred.Clear();
                _paths!.Clear();
                _excluded.Clear();
                _system = null;
                _flushing = false;
            }
        }
    }

    private sealed class DeferredPath
    {
        internal readonly ConveyorSimulationSystem System;
        internal readonly ConnectableConveyorSimulation Path;
        internal int Count;
        internal bool Removed;
        internal bool Replaying;

        internal DeferredPath(ConveyorSimulationSystem system, ConnectableConveyorSimulation path)
        {
            System = system;
            Path = path;
        }
    }
}
