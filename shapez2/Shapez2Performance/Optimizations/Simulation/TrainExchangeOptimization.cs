using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Core.Collections.Scoped;
using Game.Core.Coordinates;
using Game.Core.Trains;
using HarmonyLib;
using Unity.Mathematics;
using FluidCargo = Game.Core.Trains.LayeredWagonCargo<Game.Core.Trains.CargoContainer<Game.Content.Features.Fluids.FluidId>>;
using ShapeCargo = Game.Core.Trains.LayeredWagonCargo<Game.Core.Trains.CargoContainer<ShapeId>>;
using FluidStations = System.Collections.Generic.Dictionary<Game.Core.Coordinates.GlobalChunkCoordinate, Game.Core.Trains.ICargoExchanger<Game.Core.Trains.LayeredWagonCargo<Game.Core.Trains.CargoContainer<Game.Content.Features.Fluids.FluidId>>>>;
using ShapeStations = System.Collections.Generic.Dictionary<Game.Core.Coordinates.GlobalChunkCoordinate, Game.Core.Trains.ICargoExchanger<Game.Core.Trains.LayeredWagonCargo<Game.Core.Trains.CargoContainer<ShapeId>>>>;

namespace Shapez2Performance;

internal static class TrainExchangeOptimization
{
    internal const string DisableArgument = "--mlj-perf-original-train-exchange";

    private static readonly ConditionalWeakTable<TrainsWagonCargo, ExchangeScope> Scopes = new();
    private static LookupFields? _fields;

    internal static void Install(PatchBatch batch)
    {
        Type cargo = typeof(TrainsWagonCargo);
        Type controller = PatchGuard.RequireType("Game.Core.Trains.ICargoDataController, Game.Content");
        Type controllerDefinition = PatchGuard.RequireType("Game.Core.Trains.TrainsWagonCargo`1, Game.Content");
        var fields = new LookupFields(
            PatchGuard.RequireField(cargo, "CargoControllers", typeof(Dictionary<,>).MakeGenericType(typeof(TrainWagonCargoTypeId), controller)),
            RequireStations<ShapeCargo>(controllerDefinition, typeof(ShapeStations)),
            RequireStations<FluidCargo>(controllerDefinition, typeof(FluidStations)),
            AccessTools.FieldRefAccess<ShapeStations, int>(PatchGuard.RequireField(typeof(ShapeStations), "_version", typeof(int))),
            AccessTools.FieldRefAccess<FluidStations, int>(PatchGuard.RequireField(typeof(FluidStations), "_version", typeof(int))));
        PatchGuard.RequireBody(RequireExchangerLookup(), "CargoControllers", "GetEnumerator", "TryGetExchanger");

        Type simulation = typeof(TrainsSimulation);
        MethodInfo exchange = PatchGuard.RequireMethod(simulation, "TryProcessingExchange", new[] { typeof(TrainEventData) }, typeof(bool));
        PatchGuard.RequireBody(exchange, "NavigationEventType", "WagonNavigationData", "UpsideDown", "Moving",
            "TryGetExchanger", nameof(TrainsSimulation.FindTrainWagonByIndex_Slow), "WagonTypeMap", nameof(TrainsWagonCargo.Exchange));
        Type patch = typeof(TrainExchangeOptimization);
        batch.Patch(exchange, transpiler: new HarmonyMethod(patch, nameof(RewriteStationChecks)));
        foreach (string name in new[] { nameof(TrainsSimulation.ClearContent), nameof(TrainsSimulation.Dispose) })
        {
            MethodInfo end = PatchGuard.RequireMethod(simulation, name, Type.EmptyTypes, typeof(void));
            batch.Patch(PatchGuard.RequireBody(end, "TrainWagonMap", name == nameof(TrainsSimulation.Dispose) ? "Dispose" : "DestroyTrain"),
                prefix: new HarmonyMethod(patch, nameof(ReleaseWorld)));
        }
        batch.OnCommit(() => _fields = fields, Release);
    }

    internal static void Release()
    {
        Scopes.Clear();
        _fields = null;
    }

    private static void ReleaseWorld(TrainsSimulation __instance) => Scopes.Remove(__instance.TrainsWagonCargo);

    private static FieldInfo RequireStations<T>(Type controllerDefinition, Type dictionary) where T : IWagonCargoData
    {
        Type controller = controllerDefinition.MakeGenericType(typeof(T));
        Type coordinate = typeof(GlobalChunkCoordinate);
        PatchGuard.RequireBody(PatchGuard.RequireMethod(controller, "AddExchanger",
            new[] { coordinate, typeof(ICargoExchanger<T>) }, typeof(void)), "CargoExchangers", "Add");
        PatchGuard.RequireBody(PatchGuard.RequireMethod(controller, "RemoveExchanger", new[] { coordinate }, typeof(void)),
            "CargoExchangers", "Remove");
        PatchGuard.RequireBody(PatchGuard.RequireMethod(controller, "TryGetExchanger",
            new[] { coordinate, typeof(ICargoExchanger).MakeByRefType() }, typeof(bool)), "CargoExchangers", "TryGetValue");
        return PatchGuard.RequireField(controller, "CargoExchangers", dictionary);
    }

    private static MethodInfo RequireExchangerLookup() => PatchGuard.RequireMethod(typeof(TrainsWagonCargo),
        nameof(TrainsWagonCargo.TryGetExchanger), new[] { typeof(GlobalChunkCoordinate), typeof(ICargoExchanger).MakeByRefType() }, typeof(bool));

    private static IEnumerable<CodeInstruction> RewriteStationChecks(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var body = instructions.ToList();
        var originalGet = PatchGuard.RequireMethod(typeof(ScopedHashSet<GlobalChunkCoordinate>), "Get", Type.EmptyTypes,
            typeof(ScopedHashSet<GlobalChunkCoordinate>));
        var originalAdd = PatchGuard.RequireMethod(typeof(HashSet<GlobalChunkCoordinate>), "Add", new[] { typeof(GlobalChunkCoordinate) }, typeof(bool));
        var originalDispose = PatchGuard.RequireMethod(typeof(IDisposable), nameof(IDisposable.Dispose), Type.EmptyTypes, typeof(void));
        int get = FindCall(body, originalGet);
        int add = FindCall(body, originalAdd);
        int lookup = FindCall(body, RequireExchangerLookup());
        int dispose = FindCall(body, originalDispose);
        var cargoField = PatchGuard.RequireField(typeof(TrainsSimulation), nameof(TrainsSimulation.TrainsWagonCargo), typeof(TrainsWagonCargo));
        if (get + 1 >= add || add < 2 || lookup < add + 5 || lookup + 1 >= dispose || dispose < 3 ||
            !body[get + 1].IsStloc() || !body[add - 2].IsLdloc() || !body[add - 1].IsLdloc() ||
            !body[lookup - 4].IsLdarg(0) || !body[lookup - 3].LoadsField(cargoField) || !body[lookup - 2].IsLdloc() ||
            LocalIndex(body[lookup - 2]) != LocalIndex(body[add - 1]) || !LoadsLocalAddress(body[lookup - 1]) ||
            body[add + 1].opcode.FlowControl != FlowControl.Cond_Branch || body[lookup + 1].opcode.FlowControl != FlowControl.Cond_Branch ||
            !body[dispose - 1].IsLdloc() || !body[dispose - 3].IsLdloc())
            throw new InvalidOperationException("列车装卸站位去重、查询或清理指令不匹配。");

        int visited = LocalIndex(body[get + 1]);
        int discarded = LocalIndex(body[lookup - 1]);
        bool UsesLocal(CodeInstruction op, int index) =>
            (op.IsLdloc() || op.IsStloc() || LoadsLocalAddress(op)) && LocalIndex(op) == index;
        var visitedUses = body.Where(op => UsesLocal(op, visited)).ToArray();
        var expectedUses = new[] { body[get + 1], body[add - 2], body[dispose - 3], body[dispose - 1] };
        if (!visitedUses.SequenceEqual(expectedUses) || body.Count(op => UsesLocal(op, discarded)) != 1)
            throw new InvalidOperationException("列车站位集合或被丢弃的车站查询结果存在额外用途。");

        Type patch = typeof(TrainExchangeOptimization);
        var scope = generator.DeclareLocal(typeof(ExchangeScope));
        foreach (var op in visitedUses)
        {
            op.opcode = op.IsStloc() ? OpCodes.Stloc : OpCodes.Ldloc;
            op.operand = scope;
        }
        body[lookup - 1].opcode = OpCodes.Ldloc;
        body[lookup - 1].operand = scope;
        body[lookup].opcode = OpCodes.Call;
        body[lookup].operand = PatchGuard.RequireOwnedHook(patch, nameof(HasExchanger));
        var rent = body[get];
        body.InsertRange(get, new[] { new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(rent).MoveBlocksFrom(rent),
            new CodeInstruction(OpCodes.Ldfld, cargoField) });
        rent.operand = PatchGuard.RequireOwnedHook(patch, nameof(RentScope));
        return body;
    }

    private static int FindCall(List<CodeInstruction> body, MethodInfo method)
    {
        int index = body.FindIndex(op => op.Calls(method));
        if (index < 0 || body.FindIndex(index + 1, op => op.Calls(method)) >= 0)
            throw new InvalidOperationException($"列车装卸入口中找不到唯一调用 {method}。");
        return index;
    }

    private static bool LoadsLocalAddress(CodeInstruction op) => op.opcode == OpCodes.Ldloca || op.opcode == OpCodes.Ldloca_S;

    private static int LocalIndex(CodeInstruction op)
    {
        if (op.opcode == OpCodes.Ldloc_0 || op.opcode == OpCodes.Stloc_0) return 0;
        if (op.opcode == OpCodes.Ldloc_1 || op.opcode == OpCodes.Stloc_1) return 1;
        if (op.opcode == OpCodes.Ldloc_2 || op.opcode == OpCodes.Stloc_2) return 2;
        if (op.opcode == OpCodes.Ldloc_3 || op.opcode == OpCodes.Stloc_3) return 3;
        return op.operand is LocalVariableInfo local ? local.LocalIndex : Convert.ToInt32(op.operand);
    }

    private static ExchangeScope RentScope(TrainsWagonCargo cargo)
    {
        var scope = Scopes.GetValue(cargo, CreateScope);
        if (scope.InUse)
            scope = new ExchangeScope(scope.Stations);
        scope.InUse = true;
        return scope;
    }

    private static ExchangeScope CreateScope(TrainsWagonCargo cargo)
    {
        var fields = _fields;
        if (fields == null || fields.Controllers.GetValue(cargo) is not IDictionary controllers || controllers.Count != 2)
            return new ExchangeScope(null);

        ShapeStations? shapes = null;
        FluidStations? fluids = null;
        foreach (object controller in controllers.Values)
        {
            Type type = controller.GetType();
            if (type == fields.Shapes.DeclaringType)
                shapes = (ShapeStations?)fields.Shapes.GetValue(controller);
            if (type == fields.Fluids.DeclaringType)
                fluids = (FluidStations?)fields.Fluids.GetValue(controller);
        }
        return new ExchangeScope(shapes != null && fluids != null ? new StationIndex(controllers, shapes, fluids, fields) : null);
    }

    private static bool HasExchanger(TrainsWagonCargo cargo, GlobalChunkCoordinate position, ExchangeScope scope) =>
        scope.Stations is { } stations && stations.UsesStockControllers
            ? stations.Contains(position)
            : cargo.TryGetExchanger(position, out _);

    private sealed class ExchangeScope : HashSet<GlobalChunkCoordinate>, IDisposable
    {
        internal readonly StationIndex? Stations;
        internal bool InUse;

        internal ExchangeScope(StationIndex? stations) : base(CoordinateComparer.Instance) => Stations = stations;

        public void Dispose()
        {
            Clear();
            InUse = false;
        }
    }

    private sealed class StationIndex
    {
        private readonly IDictionary _controllers;
        private readonly ShapeStations _shapes;
        private readonly FluidStations _fluids;
        private readonly LookupFields _fields;
        private readonly HashSet<GlobalChunkCoordinate> _positions = new(CoordinateComparer.Instance);
        private (int ShapeVersion, int ShapeCount, int FluidVersion, int FluidCount)? _revision;

        internal StationIndex(IDictionary controllers, ShapeStations shapes, FluidStations fluids, LookupFields fields)
        {
            _controllers = controllers;
            _shapes = shapes;
            _fluids = fluids;
            _fields = fields;
        }

        internal bool UsesStockControllers => _controllers.Count == 2;

        internal bool Contains(GlobalChunkCoordinate position)
        {
            // 删除条目在部分运行时不递增字典版本，数量也参与校验。
            var revision = (_fields.ShapeVersion(_shapes), _shapes.Count, _fields.FluidVersion(_fluids), _fluids.Count);
            if (_revision != revision)
            {
                _positions.Clear();
                _positions.UnionWith(_shapes.Keys);
                _positions.UnionWith(_fluids.Keys);
                _revision = revision;
            }
            return _positions.Contains(position);
        }
    }

    private sealed class LookupFields
    {
        internal readonly FieldInfo Controllers, Shapes, Fluids;
        internal readonly AccessTools.FieldRef<ShapeStations, int> ShapeVersion;
        internal readonly AccessTools.FieldRef<FluidStations, int> FluidVersion;

        internal LookupFields(FieldInfo controllers, FieldInfo shapes, FieldInfo fluids,
            AccessTools.FieldRef<ShapeStations, int> shapeVersion, AccessTools.FieldRef<FluidStations, int> fluidVersion)
        {
            Controllers = controllers;
            Shapes = shapes;
            Fluids = fluids;
            ShapeVersion = shapeVersion;
            FluidVersion = fluidVersion;
        }
    }

    private sealed class CoordinateComparer : IEqualityComparer<GlobalChunkCoordinate>
    {
        internal static readonly CoordinateComparer Instance = new();
        public bool Equals(GlobalChunkCoordinate x, GlobalChunkCoordinate y) => x.Equals(y);
        public int GetHashCode(GlobalChunkCoordinate position) => (int)math.hash((int3)position);
    }
}
