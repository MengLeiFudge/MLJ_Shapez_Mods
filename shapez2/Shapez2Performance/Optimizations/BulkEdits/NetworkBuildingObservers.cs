using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Content.FluidNetwork.Prediction;
using HarmonyLib;

namespace Shapez2Performance;

internal static class NetworkBuildingObservers
{
    internal const string DisableArgument = "--mlj-perf-original-network-building-observers";
    [ThreadStatic] private static Dictionary<IBuildingConnectorData, Junctions>? _byConnectors;
    [ThreadStatic] private static IBuildingConnectorData? _lastConnectors;
    [ThreadStatic] private static Junctions _lastJunctions;
    [ThreadStatic] private static SignalNetworkSystem? _signalObserver;
    [ThreadStatic] private static IBuildingObserverSimulationSystem? _fluidObserver;
    [ThreadStatic] private static (SignalNetworkSystem? System, SimulationStateContainer? State) _checkedSignal;

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(NetworkBuildingObservers);
        MethodInfo reveal = PatchGuard.RequireMethod(typeof(Simulator), "RevealBuilding",
            new[] { typeof(BuildingInstance), typeof(IReadOnlyMapLayout) }, typeof(void));
        MethodInfo conceal = PatchGuard.RequireMethod(typeof(Simulator), "ConcealBuilding",
            new[] { typeof(BuildingInstance), typeof(IReadOnlyMapLayout) }, typeof(void));

        PatchGuard.RequireBody(reveal, "GenericBuildingObserverSystems", "BuildingWasAdded");
        PatchGuard.RequireBody(conceal, "GenericBuildingObserverSystems", "BuildingWillBeRemoved");

        batch.Patch(reveal, transpiler: new HarmonyMethod(patch, nameof(ForwardAddition)));
        batch.Patch(conceal, transpiler: new HarmonyMethod(patch, nameof(ForwardRemoval)));
    }

    private static IEnumerable<CodeInstruction> ForwardAddition(IEnumerable<CodeInstruction> instructions) =>
        Forward(instructions, nameof(IBuildingObserverSimulationSystem.BuildingWasAdded), nameof(OnAdded), genericFirst: true);

    private static IEnumerable<CodeInstruction> ForwardRemoval(IEnumerable<CodeInstruction> instructions) =>
        Forward(instructions, nameof(IBuildingObserverSimulationSystem.BuildingWillBeRemoved), nameof(OnRemoved), genericFirst: false);

    private static IEnumerable<CodeInstruction> Forward(IEnumerable<CodeInstruction> instructions, string name, string replacement, bool genericFirst)
    {
        var body = instructions.ToList();
        var original = PatchGuard.RequireMethod(typeof(IBuildingObserverSimulationSystem), name,
            new[] { typeof(BuildingInstance).MakeByRefType(), typeof(IReadOnlyMapLayout) }, typeof(void));
        var generic = PatchGuard.RequireField(typeof(Simulator), "GenericBuildingObserverSystems",
            typeof(List<IBuildingObserverSimulationSystem>));
        var specialized = PatchGuard.RequireField(typeof(Simulator), "SpecializedBuildingObserverSystemsByType",
            typeof(Dictionary<BuildingDefinitionId, List<ISpecializedBuildingObserverSimulationSystem>>));
        int genericAt = body.FindIndex(op => op.LoadsField(generic));
        int specializedAt = body.FindIndex(op => op.LoadsField(specialized));
        var calls = body.Select((op, index) => (op, index)).Where(site => site.op.Calls(original)).ToArray();
        if (calls.Length != 2 || genericAt < 0 || specializedAt < 0 ||
            (genericFirst ? genericAt >= calls[0].index || specializedAt <= calls[0].index :
                specializedAt >= calls[0].index || genericAt <= calls[0].index || genericAt >= calls[1].index))
            throw new InvalidOperationException($"找不到模拟器的通用建筑观察器 {name} 调用。");
        var call = calls[genericFirst ? 0 : 1].op;
        call.opcode = OpCodes.Call;
        call.operand = PatchGuard.RequireMethod(typeof(NetworkBuildingObservers), replacement,
            new[] { typeof(IBuildingObserverSimulationSystem), typeof(BuildingInstance).MakeByRefType(), typeof(IReadOnlyMapLayout) },
            typeof(void));
        return body;
    }

    private static void OnAdded(IBuildingObserverSimulationSystem system, in BuildingInstance building, IReadOnlyMapLayout layout)
    {
        if (IsSignalObserver(system))
        {
            if (HasSignalJunction(in building))
                NotifySignal((SignalNetworkSystem)system, in building, layout, added: true);
            else if (SignalNetworkRemoval.HasPending)
                system.BuildingWasAdded(in building, layout);
        }
        else if (ShouldNotifyFluid(system, in building))
            system.BuildingWasAdded(in building, layout);
    }

    private static void OnRemoved(IBuildingObserverSimulationSystem system, in BuildingInstance building, IReadOnlyMapLayout layout)
    {
        if (IsSignalObserver(system))
        {
            if (HasSignalJunction(in building))
                NotifySignal((SignalNetworkSystem)system, in building, layout, added: false);
        }
        else if (ShouldNotifyFluid(system, in building))
            system.BuildingWillBeRemoved(in building, layout);
    }

    private static bool IsSignalObserver(IBuildingObserverSimulationSystem system)
    {
        if (ReferenceEquals(system, _signalObserver))
            return true;
        if (system is not SignalNetworkSystem signal || signal.GetType() != typeof(SignalNetworkSystem))
            return false;
        _signalObserver = signal;
        return true;
    }

    private static bool ShouldNotifyFluid(IBuildingObserverSimulationSystem system, in BuildingInstance building)
    {
        if (!ReferenceEquals(system, _fluidObserver))
        {
            if (system is not (FluidNetworkSimulationSystem or FluidNetworkPredictionSimulationSystem))
                return true;
            Type type = system.GetType();
            if (type != typeof(FluidNetworkSimulationSystem) && type != typeof(FluidNetworkPredictionSimulationSystem))
                return true;
            _fluidObserver = system;
        }
        return building.Definition is not BuildingDefinition definition || (GetJunctions(definition.ConnectorData) & Junctions.Fluid) != 0;
    }

    internal static bool HasSignalJunction(in BuildingInstance building) =>
        building.Definition is not BuildingDefinition definition || (GetJunctions(definition.ConnectorData) & Junctions.Signal) != 0;

    private static void NotifySignal(SignalNetworkSystem system, in BuildingInstance building, IReadOnlyMapLayout layout, bool added)
    {
        var previous = _checkedSignal;
        _checkedSignal = (system, building.State);
        try
        {
            if (added)
                system.BuildingWasAdded(in building, layout);
            else
                system.BuildingWillBeRemoved(in building, layout);
        }
        finally
        {
            _checkedSignal = previous;
        }
    }

    internal static bool WasSignalChecked(SignalNetworkSystem system, in BuildingInstance building) =>
        ReferenceEquals(_checkedSignal.System, system) && ReferenceEquals(_checkedSignal.State, building.State);

    private static Junctions GetJunctions(IBuildingConnectorData data)
    {
        if (!ReferenceEquals(_lastConnectors, data))
        {
            var cache = _byConnectors ??= new Dictionary<IBuildingConnectorData, Junctions>();
            if (!cache.TryGetValue(data, out _lastJunctions))
            {
                _lastJunctions = Junctions.Signal | Junctions.Fluid;
                if (data.GetType() == typeof(BuildingConnectorData))
                {
                    _lastJunctions = 0;
                    foreach (var connector in data.AllBuildingConnectors)
                    {
                        if (connector is BuildingSignalJunction) _lastJunctions |= Junctions.Signal;
                        if (connector is BuildingFluidJunction) _lastJunctions |= Junctions.Fluid;
                    }
                }
                if (cache.Count == 1024)
                    cache.Clear();
                cache.Add(data, _lastJunctions);
            }
            _lastConnectors = data;
        }
        return _lastJunctions;
    }

    [Flags]
    private enum Junctions : byte { Signal = 1, Fluid = 2 }
}
