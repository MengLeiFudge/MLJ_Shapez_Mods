using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Game.Content.FluidNetwork.Prediction;
using HarmonyLib;

namespace Shapez2Performance;

internal static class NetworkBuildingObservers
{
    internal const string DisableArgument = "--mlj-perf-original-network-building-observers";
    private static readonly ConditionalWeakTable<BuildingDefinition, Junctions> ByDefinition = new();
    [ThreadStatic] private static BuildingDefinition? _lastDefinition;
    [ThreadStatic] private static Junctions? _lastJunctions;

    internal static void Install(Harmony harmony)
    {
        var reveal = AccessTools.DeclaredMethod(typeof(Simulator), "RevealBuilding");
        var conceal = AccessTools.DeclaredMethod(typeof(Simulator), "ConcealBuilding");
        var patch = typeof(NetworkBuildingObservers);
        var add = AccessTools.DeclaredMethod(patch, nameof(ForwardAddition));
        var remove = AccessTools.DeclaredMethod(patch, nameof(ForwardRemoval));
        try
        {
            harmony.Patch(reveal, transpiler: new HarmonyMethod(add));
            harmony.Patch(conceal, transpiler: new HarmonyMethod(remove));
        }
        catch
        {
            harmony.Unpatch(reveal, add);
            harmony.Unpatch(conceal, remove);
            throw;
        }
    }

    private static IEnumerable<CodeInstruction> ForwardAddition(IEnumerable<CodeInstruction> instructions) =>
        Forward(instructions, nameof(IBuildingObserverSimulationSystem.BuildingWasAdded), nameof(OnAdded), genericFirst: true);

    private static IEnumerable<CodeInstruction> ForwardRemoval(IEnumerable<CodeInstruction> instructions) =>
        Forward(instructions, nameof(IBuildingObserverSimulationSystem.BuildingWillBeRemoved), nameof(OnRemoved), genericFirst: false);

    private static IEnumerable<CodeInstruction> Forward(IEnumerable<CodeInstruction> instructions, string name, string replacement, bool genericFirst)
    {
        var body = instructions.ToList();
        var original = AccessTools.DeclaredMethod(typeof(IBuildingObserverSimulationSystem), name);
        var generic = AccessTools.DeclaredField(typeof(Simulator), "GenericBuildingObserverSystems");
        var specialized = AccessTools.DeclaredField(typeof(Simulator), "SpecializedBuildingObserverSystemsByType");
        int genericAt = body.FindIndex(op => op.LoadsField(generic));
        int specializedAt = body.FindIndex(op => op.LoadsField(specialized));
        var calls = body.Select((op, index) => (op, index)).Where(site => site.op.Calls(original)).ToArray();
        if (calls.Length != 2 || genericAt < 0 || specializedAt < 0 ||
            (genericFirst ? genericAt >= calls[0].index || specializedAt <= calls[0].index :
                specializedAt >= calls[0].index || genericAt <= calls[0].index || genericAt >= calls[1].index))
            throw new InvalidOperationException($"找不到模拟器的通用建筑观察器 {name} 调用。");
        var call = calls[genericFirst ? 0 : 1].op;
        call.opcode = OpCodes.Call;
        call.operand = AccessTools.DeclaredMethod(typeof(NetworkBuildingObservers), replacement);
        return body;
    }

    private static void OnAdded(IBuildingObserverSimulationSystem system, in BuildingInstance building, IReadOnlyMapLayout layout)
    {
        if (ShouldNotify(system, in building) || (system.GetType() == typeof(SignalNetworkSystem) && SignalNetworkRemoval.HasPending))
            system.BuildingWasAdded(in building, layout);
    }

    private static void OnRemoved(IBuildingObserverSimulationSystem system, in BuildingInstance building, IReadOnlyMapLayout layout)
    {
        if (ShouldNotify(system, in building))
            system.BuildingWillBeRemoved(in building, layout);
    }

    private static bool ShouldNotify(IBuildingObserverSimulationSystem system, in BuildingInstance building)
    {
        var type = system.GetType();
        if (type == typeof(SignalNetworkSystem))
            return HasSignalJunction(in building);
        if (type == typeof(FluidNetworkSimulationSystem) || type == typeof(FluidNetworkPredictionSimulationSystem))
            return building.Definition is not BuildingDefinition definition || definition.GetType() != typeof(BuildingDefinition) || GetJunctions(definition).Fluid;
        return true;
    }

    internal static bool HasSignalJunction(in BuildingInstance building) =>
        building.Definition is not BuildingDefinition definition || definition.GetType() != typeof(BuildingDefinition) || GetJunctions(definition).Signal;

    private static Junctions GetJunctions(BuildingDefinition definition)
    {
        if (!ReferenceEquals(_lastDefinition, definition))
        {
            _lastJunctions = ByDefinition.GetValue(definition, static owner => new Junctions(owner.ConnectorData));
            _lastDefinition = definition;
        }
        return _lastJunctions!;
    }

    private sealed class Junctions
    {
        internal readonly bool Signal;
        internal readonly bool Fluid;

        internal Junctions(IBuildingConnectorData data)
        {
            if (data.GetType() != typeof(BuildingConnectorData))
            {
                Signal = Fluid = true;
                return;
            }
            foreach (var connector in data.AllBuildingConnectors)
            {
                Signal |= connector is BuildingSignalJunction;
                Fluid |= connector is BuildingFluidJunction;
            }
        }
    }
}
