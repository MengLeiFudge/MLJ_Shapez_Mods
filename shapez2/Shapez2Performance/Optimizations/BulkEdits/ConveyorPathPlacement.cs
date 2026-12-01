using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Content.BuildingPath;
using Game.Content.BuildingPath.Prediction;
using Game.Content.BuildingPath.Simulation;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class ConveyorPathPlacement
{
    internal const string DisableArgument = "--mlj-perf-original-conveyor-placement";
    [ThreadStatic] private static Edit? _edit;

    internal static void Install(PatchBatch batch)
    {
        PathSystem<ConnectableConveyorSimulation>.Bind();
        PathSystem<ConnectablePathPredictionSimulation>.Bind();
        Type simulator = typeof(Simulator);
        Type patch = typeof(ConveyorPathPlacement);
        MethodInfo initialize = PatchGuard.RequireMethod(simulator, "InitializeSystemsWithLayoutContent",
            new[] { typeof(IReadOnlyMapLayout) }, typeof(void));
        MethodInfo start = PatchGuard.RequireMethod(simulator, "StartBunchEdit", Type.EmptyTypes, typeof(void));
        MethodInfo offers = PatchGuard.RequireMethod(simulator, "OfferBuilding",
            new[] { typeof(BuildingInstance), typeof(int), typeof(IReadOnlyMapLayout) }, typeof(void));
        MethodInfo finish = PatchGuard.RequireMethod(simulator, "FinishBunchEdit", Type.EmptyTypes, typeof(void));
        MethodInfo findTile = PatchGuard.RequireMethod(simulator, nameof(Simulator.TryFindTileSimulation),
            new[] { typeof(GlobalTileCoordinate).MakeByRefType(), typeof(ILocalizedTileSimulation).MakeByRefType() }, typeof(bool));
        MethodInfo terminate = PatchGuard.RequireMethod(simulator, "TerminateBuildingOffer",
            new[] { typeof(BuildingInstance), typeof(int), typeof(IReadOnlyMapLayout) }, typeof(void));
        MethodInfo restore = PatchGuard.RequireMethod(typeof(ActionModifyBuildings),
            nameof(ActionModifyBuildings.ApplySerializedState),
            new[] { typeof(IMapModel), typeof(IReadOnlyCollection<PlaceBuildingPayload>) }, typeof(void));

        PatchGuard.RequireBody(initialize, "StartBunchEdit", "FinishBunchEdit", "RevealBuilding");
        PatchGuard.RequireBody(start, "BunchEditSystems");
        PatchGuard.RequireBody(offers, "BuildingIsOffered", "SpecializedBuildingTenantSystemsByType");
        PatchGuard.RequireBody(finish, "BunchEditSystems", "FinalizeBunchEditMode");
        PatchGuard.RequireBody(findTile, "TileBasedSystems", "TryGetTileSimulation");
        PatchGuard.RequireBody(terminate, "BuildingOfferIsTerminated");
        PatchGuard.RequireBody(restore, "DeserializeBuildingState");

        var targets = new (MethodInfo Original, string Name, bool Transpile)[]
        {
            (offers, nameof(CollectOffers), true),
            (finish, nameof(Finish), false),
            (findTile, nameof(FlushBeforeLookup), false),
            (terminate, nameof(FlushBeforeRemove), false),
            (restore, nameof(FlushBeforeRestore), false),
        };
        foreach (var (target, name, transpile) in targets)
        {
            var hook = new HarmonyMethod(patch, name);
            batch.Patch(target, prefix: transpile ? null : hook, transpiler: transpile ? hook : null);
        }
        batch.Patch(start, prefix: new HarmonyMethod(patch, nameof(Begin)),
            finalizer: new HarmonyMethod(patch, nameof(AbortStart)));
        batch.Patch(initialize, finalizer: new HarmonyMethod(patch, nameof(AbortInitialization)));
    }

    private static void Begin(Simulator __instance, out Edit? __state)
    {
        __state = _edit;
        if (_edit?.Simulator != __instance)
            _edit = new Edit(__instance, _edit);
    }

    private static void AbortStart(Edit? __state, Exception? __exception)
    {
        if (__exception != null)
            _edit = __state;
    }

    private static void Finish(Simulator __instance)
    {
        if (_edit is not { } edit || edit.Simulator != __instance)
            return;
        _edit = edit.Previous;
        edit.Flush();
    }

    private static void AbortInitialization(Simulator __instance, Exception? __exception)
    {
        if (__exception != null && _edit is { } edit && edit.Simulator == __instance)
            _edit = edit.Previous;
    }

    private static void FlushBeforeLookup(Simulator __instance, in GlobalTileCoordinate __0)
    {
        if (_edit is { } edit && edit.Simulator == __instance && edit.Contains(__0))
            edit.Flush();
    }

    private static void FlushBeforeRemove(Simulator __instance)
    {
        if (_edit is { } edit && edit.Simulator == __instance && edit.HasPending)
            edit.Flush();
    }

    // Building actions can restore belt slots before their map batch has closed.
    private static void FlushBeforeRestore(IReadOnlyCollection<PlaceBuildingPayload> __1)
    {
        if (_edit is not { HasPending: true } edit)
            return;
        foreach (var building in __1)
        {
            if (building.SerializedState == null)
                continue;
            edit.Flush();
            break;
        }
    }

    private static IEnumerable<CodeInstruction> CollectOffers(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var offer = PatchGuard.RequireMethod(typeof(IBuildingTenantSimulationSystem),
            nameof(IBuildingTenantSimulationSystem.BuildingIsOffered), new[]
            {
                typeof(BuildingInstance).MakeByRefType(), typeof(IReadOnlyMapLayout),
                typeof(SimulationSystemPropagationHandle).MakeByRefType(),
            }, typeof(bool));
        int[] calls = Enumerable.Range(0, body.Count).Where(i => body[i].Calls(offer)).ToArray();
        if (calls.Length != 2)
            throw new InvalidOperationException("找不到传送带的专用模拟注册调用。");
        int at = calls[1];
        body.Insert(at, new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(body[at]).MoveBlocksFrom(body[at]));
        body[at + 1].opcode = OpCodes.Call;
        body[at + 1].operand = PatchGuard.RequireMethod(typeof(ConveyorPathPlacement), nameof(Offer), new[]
        {
            typeof(IBuildingTenantSimulationSystem), typeof(BuildingInstance).MakeByRefType(), typeof(IReadOnlyMapLayout),
            typeof(SimulationSystemPropagationHandle).MakeByRefType(), typeof(Simulator),
        }, typeof(bool));
        return body;
    }

    private static bool Offer(IBuildingTenantSimulationSystem system, in BuildingInstance building, IReadOnlyMapLayout layout,
        in SimulationSystemPropagationHandle propagation, Simulator simulator)
    {
        if (_edit is { } edit && edit.Simulator == simulator && edit.Add(system, in building, layout, in propagation))
            return true;
        return system.BuildingIsOffered(in building, layout, in propagation);
    }

    private sealed class Edit
    {
        internal readonly Simulator Simulator;
        internal readonly Edit? Previous;
        private PathBatch<ConnectableConveyorSimulation>? _world;
        private PathBatch<ConnectablePathPredictionSimulation>? _prediction;

        internal Edit(Simulator simulator, Edit? previous)
        {
            Simulator = simulator;
            Previous = previous;
        }

        internal bool HasPending => _world?.Count > 0 || _prediction?.Count > 0;

        internal bool Contains(GlobalTileCoordinate position) => _world?.Contains(position) == true || _prediction?.Contains(position) == true;

        internal bool Add(IBuildingTenantSimulationSystem system, in BuildingInstance building, IReadOnlyMapLayout layout,
            in SimulationSystemPropagationHandle propagation)
        {
            if (system.GetType() == typeof(ConveyorSimulationSystem))
                return (_world ??= new((ConveyorSimulationSystem)system)).Add((ConveyorSimulationSystem)system, in building, layout, in propagation);
            if (system.GetType() == typeof(ConveyorPredictionSimulationSystem))
                return (_prediction ??= new((ConveyorPredictionSimulationSystem)system)).Add((ConveyorPredictionSimulationSystem)system, in building, layout, in propagation);
            return false;
        }

        internal void Flush()
        {
            _world?.Flush();
            _prediction?.Flush();
        }
    }

    private static class PathSystem<T> where T : class, IConnectablePathSimulation
    {
        internal static AccessTools.FieldRef<BuildingPathSimulationSystem<T, BuildingItemInput, BuildingItemOutput>, Dictionary<GlobalTilePivot, T>> Inputs = null!;
        internal static AccessTools.FieldRef<BuildingPathSimulationSystem<T, BuildingItemInput, BuildingItemOutput>, Dictionary<GlobalTilePivot, T>> Outputs = null!;
        internal static Action<BuildingPathSimulationSystem<T, BuildingItemInput, BuildingItemOutput>, List<BuildingInstance>> Create = null!;
        internal static Action<BuildingPathSimulationSystem<T, BuildingItemInput, BuildingItemOutput>, BuildingInstance> Initialize = null!;
        internal static Func<BuildingInstance, GlobalTilePivot> Input = null!;
        internal static Func<BuildingInstance, GlobalTilePivot> Output = null!;

        internal static void Bind()
        {
            Type type = typeof(BuildingPathSimulationSystem<T, BuildingItemInput, BuildingItemOutput>);
            Inputs = AccessTools.FieldRefAccess<BuildingPathSimulationSystem<T, BuildingItemInput, BuildingItemOutput>, Dictionary<GlobalTilePivot, T>>(
                PatchGuard.RequireField(type, "PathByInputPivot", typeof(Dictionary<GlobalTilePivot, T>)));
            Outputs = AccessTools.FieldRefAccess<BuildingPathSimulationSystem<T, BuildingItemInput, BuildingItemOutput>, Dictionary<GlobalTilePivot, T>>(
                PatchGuard.RequireField(type, "PathByOutputPivot", typeof(Dictionary<GlobalTilePivot, T>)));
            Create = AccessTools.MethodDelegate<Action<BuildingPathSimulationSystem<T, BuildingItemInput, BuildingItemOutput>, List<BuildingInstance>>>(
                RequireCreatePath(type).MakeGenericMethod(typeof(List<BuildingInstance>)));
            Initialize = AccessTools.MethodDelegate<Action<BuildingPathSimulationSystem<T, BuildingItemInput, BuildingItemOutput>, BuildingInstance>>(
                PatchGuard.RequireMethod(type, "OnBeforeIntegrateBuildingIntoPath", new[] { typeof(BuildingInstance) }, typeof(void)));
            Input = AccessTools.MethodDelegate<Func<BuildingInstance, GlobalTilePivot>>(
                PatchGuard.RequireMethod(type, "GetInputPivot", new[] { typeof(BuildingInstance) }, typeof(GlobalTilePivot)));
            Output = AccessTools.MethodDelegate<Func<BuildingInstance, GlobalTilePivot>>(
                PatchGuard.RequireMethod(type, "GetOutputPivot", new[] { typeof(BuildingInstance) }, typeof(GlobalTilePivot)));
        }

        // CreateNewPath 只以泛型定义存在，按闭合后的参数类型核对泛型约束。
        private static MethodInfo RequireCreatePath(Type type)
        {
            MethodInfo[] candidates = type.GetMethods(PatchGuard.Declared)
                .Where(method => method.Name == "CreateNewPath" && method.IsGenericMethodDefinition)
                .ToArray();
            if (candidates.Length != 1 || candidates[0].ReturnType != typeof(void) ||
                candidates[0].GetGenericArguments().Length != 1)
                throw new MissingMethodException($"找不到 {type.FullName} 唯一的泛型 CreateNewPath。");
            MethodInfo definition = candidates[0];
            Type argument = definition.GetGenericArguments()[0];
            ParameterInfo[] parameters = definition.GetParameters();
            if (parameters.Length != 1 || parameters[0].ParameterType != argument ||
                Array.IndexOf(argument.GetGenericParameterConstraints(), typeof(List<BuildingInstance>)) < 0)
                throw new MissingMethodException($"{type.FullName}.CreateNewPath 的参数已改变。");
            return definition;
        }
    }

    private sealed class PathBatch<T> where T : class, IConnectablePathSimulation
    {
        private readonly BuildingPathSimulationSystem<T, BuildingItemInput, BuildingItemOutput> _system;
        private readonly List<Pending> _pending = new();
        private readonly HashSet<GlobalTileCoordinate> _positions = new();
        private bool _flushing;

        internal PathBatch(BuildingPathSimulationSystem<T, BuildingItemInput, BuildingItemOutput> system) => _system = system;
        internal int Count => _pending.Count;
        internal bool Contains(GlobalTileCoordinate position) => _positions.Contains(position);

        internal bool Add(BuildingPathSimulationSystem<T, BuildingItemInput, BuildingItemOutput> system, in BuildingInstance building,
            IReadOnlyMapLayout layout, in SimulationSystemPropagationHandle propagation)
        {
            if (_flushing || !ReferenceEquals(system, _system))
                return false;
            if (!_positions.Add(building.Transform.Position))
            {
                Flush();
                return false;
            }
            _pending.Add(new Pending(building, layout, propagation));
            return true;
        }

        internal void Flush()
        {
            if (_flushing || _pending.Count == 0)
                return;
            _flushing = true;
            try
            {
                if (_pending.Count < 2 || !BuildRuns(out var runs))
                {
                    foreach (var pending in _pending)
                        Replay(pending);
                    return;
                }
                for (int i = 0; i < _pending.Count; i++)
                {
                    if (runs[i] is not { } run)
                        Replay(_pending[i]);
                    else if (run.FirstOffer == i)
                    {
                        var buildings = new List<BuildingInstance>(run.Members.Count);
                        foreach (int member in run.Members)
                        {
                            BuildingInstance building = _pending[member].Building;
                            PathSystem<T>.Initialize(_system, building);
                            buildings.Add(building);
                        }
                        PathSystem<T>.Create(_system, buildings);
                    }
                }
            }
            finally
            {
                _positions.Clear();
                _pending.Clear();
                _flushing = false;
            }
        }

        private bool BuildRuns(out Run?[] at)
        {
            var inputs = new Dictionary<GlobalTilePivot, int>(_pending.Count);
            var outputs = new HashSet<GlobalTilePivot>();
            var pivots = new (GlobalTilePivot Input, GlobalTilePivot Output)[_pending.Count];
            at = new Run?[_pending.Count];
            for (int i = 0; i < _pending.Count; i++)
            {
                var building = _pending[i].Building;
                var input = PathSystem<T>.Input(building);
                var output = PathSystem<T>.Output(building);
                if (!inputs.TryAdd(input, i) || !outputs.Add(output))
                    return false;
                pivots[i] = (input, output);
            }

            var oldInputs = PathSystem<T>.Inputs(_system);
            var oldOutputs = PathSystem<T>.Outputs(_system);
            for (int i = 0; i < pivots.Length; i++)
            {
                var inlet = pivots[i].Input.CounterpartConnector();
                if (outputs.Contains(inlet) || oldOutputs.ContainsKey(inlet))
                    continue;
                if (!inputs.TryGetValue(pivots[i].Output.CounterpartConnector(), out _))
                    continue;
                // Build independent straight or curved chains in belt order. Keep loops and existing joins on the native path.
                var run = new List<int> { i };
                int current = i;
                int firstOffer = i;
                while (inputs.TryGetValue(pivots[current].Output.CounterpartConnector(), out int next))
                {
                    run.Add(next);
                    firstOffer = Math.Min(firstOffer, next);
                    current = next;
                }
                if (oldInputs.ContainsKey(pivots[current].Output.CounterpartConnector()))
                    continue;
                var batch = new Run(firstOffer, run);
                foreach (int index in run)
                    at[index] = batch;
            }
            return true;
        }

        private sealed class Run
        {
            internal readonly int FirstOffer;
            internal readonly List<int> Members;

            internal Run(int firstOffer, List<int> members)
            {
                FirstOffer = firstOffer;
                Members = members;
            }
        }

        private void Replay(Pending pending) => _system.BuildingIsOffered(in pending.Building, pending.Layout, in pending.Propagation);

        private readonly struct Pending
        {
            internal readonly BuildingInstance Building;
            internal readonly IReadOnlyMapLayout Layout;
            internal readonly SimulationSystemPropagationHandle Propagation;

            internal Pending(BuildingInstance building, IReadOnlyMapLayout layout, SimulationSystemPropagationHandle propagation)
            {
                Building = building;
                Layout = layout;
                Propagation = propagation;
            }
        }
    }
}
