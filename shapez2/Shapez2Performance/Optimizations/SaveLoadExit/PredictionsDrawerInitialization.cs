using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Collections.Scoped;
using Core.Pooling;
using ILogger = Core.Logging.ILogger;
using Game.Content.Features.Predictions;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using Game.Core.Rendering.Simulation;
using Game.Core.Research;
using Game.Core.Simulation;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static class PredictionsDrawerInitialization
{
    internal const string DisableArgument = "--mlj-perf-original-predictions-drawer-registration";
    private static MethodInfo _addPrediction = null!;
    private static MethodInfo _addSimulation = null!;
    private static AccessTools.FieldRef<SimulationsDrawer, Dictionary<(Type, Type), ISimulationRenderer>> _renderers = null!;
    private static (Type Localized, Type Simulation) _conveyorTypes;
    private static Action<ISimulationRenderer, ILocalizedTileSimulation> _registerConveyor = null!;
    private static AccessTools.FieldRef<PredictionsDrawer, BuildingPredictionRenderer> _buildingRenderer = null!;
    private static HashSet<(Module Module, int Token)> _registrationMethods = null!;
    private static Assembly _features = null!;
    private static Assembly _content = null!;

    internal static void Install(PatchBatch batch)
    {
        var drawer = typeof(PredictionsDrawer);
        var localized = typeof(ConnectableBuildingPredictionSimulation);
        _features = localized.Assembly;
        _content = PatchGuard.RequireType("ItemProducerPredictionSimulation, Game.Content").Assembly;
        _buildingRenderer = AccessTools.FieldRefAccess<PredictionsDrawer, BuildingPredictionRenderer>(
            PatchGuard.RequireField(drawer, "BuildingRenderer", typeof(BuildingPredictionRenderer)));
        _addPrediction = PatchGuard.RequireBody(
            PatchGuard.RequireMethod(drawer, "AddSimulation", new[] { typeof(ILocalizedSimulation) }, typeof(void)),
            "BuildingRenderer", "IslandRenderer", "RegisterSimulation");
        var predictions = RequireConstructor(drawer, _addPrediction, typeof(ISimulator), typeof(IItemPredictionRenderingFilter),
            typeof(IResearchShapeClassifier), typeof(ITutorialHighlightProvider));

        var simulationsDrawer = typeof(SimulationsDrawer);
        _addSimulation = PatchGuard.RequireBody(
            PatchGuard.RequireMethod(simulationsDrawer, "AddSimulation", new[] { typeof(ILocalizedSimulation) }, typeof(void)),
            "TryDetermineRenderer", "RegisterSimulation");
        var simulations = RequireConstructor(simulationsDrawer, _addSimulation, typeof(IEnumerable<ISimulationRenderer>),
            typeof(ISimulator), typeof(ILogger));
        _renderers = AccessTools.FieldRefAccess<SimulationsDrawer, Dictionary<(Type, Type), ISimulationRenderer>>(
            PatchGuard.RequireField(simulationsDrawer, "RenderersBySimulationTypeTuple", typeof(Dictionary<(Type, Type), ISimulationRenderer>)));
        var conveyor = typeof(ConveyorSimulationRenderer).BaseType!;
        Type[] types = conveyor.GetGenericArguments();
        _conveyorTypes = (types[0], types[1]);
        var conveyorRegistration = typeof(TileRegistration<,>).MakeGenericType(types);
        var register = conveyorRegistration.GetMethod(nameof(TileRegistration<IConnectableTileSimulation, IItemPredictionSimulation>.Register), PatchGuard.Declared)!;
        _registerConveyor = AccessTools.MethodDelegate<Action<ISimulationRenderer, ILocalizedTileSimulation>>(register);
        var methods = new List<MethodBase>();
        TileRegistration<IConnectableTileSimulation, IItemPredictionSimulation>.Bind(methods);
        conveyorRegistration.GetMethod(nameof(TileRegistration<IConnectableTileSimulation, IItemPredictionSimulation>.Bind), PatchGuard.Declared)!
            .Invoke(null, new object[] { methods });
        var path = _conveyorTypes.Localized.BaseType!;
        methods.Add(PatchGuard.RequireProperty(path, "NumOccupiedChunks", typeof(int)).GetMethod!);
        methods.Add(PatchGuard.RequireMethod(path, "GetOccupiedChunk", new[] { typeof(int) }, typeof(GlobalChunkCoordinate)));

        MethodInfo count = PatchGuard.RequireProperty(localized, nameof(ConnectableBuildingPredictionSimulation.NumOccupiedChunks), typeof(int)).GetMethod!;
        PatchGuard.RequireBody(count, "占用区块数恒为 1", body => body.Where(op => op.opcode != OpCodes.Nop)
            .Select(op => op.opcode).SequenceEqual(new[] { OpCodes.Ldc_I4_1, OpCodes.Ret }));
        MethodInfo chunk = PatchGuard.RequireBody(PatchGuard.RequireMethod(localized, nameof(ConnectableBuildingPredictionSimulation.GetOccupiedChunk),
            new[] { typeof(int) }, typeof(GlobalChunkCoordinate)), "get_Transform", "ToChunkCoordinate");
        var pool = typeof(ScopedHashSet<GlobalChunkCoordinate>);
        _registrationMethods = methods.Concat(new MethodBase[]
        {
            predictions, simulations, _addPrediction, _addSimulation, count, chunk,
            PatchGuard.RequireMethod(pool, nameof(ScopedHashSet<GlobalChunkCoordinate>.Get), Type.EmptyTypes, pool),
            PatchGuard.RequireMethod(pool, nameof(IDisposable.Dispose), Type.EmptyTypes, typeof(void)),
            PatchGuard.RequireMethod(typeof(Pool<ScopedHashSet<GlobalChunkCoordinate>>), "Retrieve", Type.EmptyTypes, pool),
            PatchGuard.RequireMethod(typeof(Pool<ScopedHashSet<GlobalChunkCoordinate>>), "Return", new[] { pool }, typeof(void))
        }).Select(method => (method.Module, method.MetadataToken)).ToHashSet();

        var transpiler = new HarmonyMethod(typeof(PredictionsDrawerInitialization), nameof(UseSingleChunkRegistration));
        batch.Patch(predictions, transpiler: transpiler);
        batch.Patch(simulations, transpiler: transpiler);
    }

    private static ConstructorInfo RequireConstructor(Type drawer, MethodInfo register, params Type[] parameters)
    {
        return PatchGuard.RequireBody(PatchGuard.RequireConstructor(drawer, parameters),
            "按原序注册已有实体，再订阅增删事件", body =>
            {
                int add = RegistrationCall(body, register);
                int create = body.ToList().FindIndex(op => op.operand is MethodInfo method && method.Name == "get_OnSimulationCreated");
                return add >= 0 && add < create && body.Count(op => op.operand is MethodInfo method && method.Name == "Register") == 2;
            });
    }

    private static int RegistrationCall(IReadOnlyList<CodeInstruction> body, MethodInfo register)
    {
        int found = -1;
        for (int i = 0; i < body.Count; i++)
        {
            if (!body[i].Calls(register))
                continue;
            if (found != -1 || body[i].blocks.Count != 0 || i + 1 == body.Count)
                return -1;
            found = i;
        }
        return found;
    }

    private static IEnumerable<CodeInstruction> UseSingleChunkRegistration(IEnumerable<CodeInstruction> instructions, ILGenerator generator,
        MethodBase __originalMethod)
    {
        Type type = __originalMethod.DeclaringType!;
        bool predictions = type == typeof(PredictionsDrawer);
        var body = instructions.ToList();
        int call = RegistrationCall(body, predictions ? _addPrediction : _addSimulation);
        if (call < 0)
            throw new InvalidOperationException("找不到绘制器构造函数中的唯一注册调用。");
        var drawer = generator.DeclareLocal(type);
        var simulation = generator.DeclareLocal(typeof(ILocalizedSimulation));
        var plan = generator.DeclareLocal(typeof(RegistrationPlan));
        string hook = predictions ? nameof(TryRegisterPrediction) : nameof(TryRegisterSimulation);
        var done = generator.DefineLabel();
        body[call + 1].labels.Add(done);
        body.InsertRange(call, new[]
        {
            new CodeInstruction(OpCodes.Stloc, simulation).MoveLabelsFrom(body[call]),
            new CodeInstruction(OpCodes.Stloc, drawer),
            new CodeInstruction(OpCodes.Ldloc, drawer),
            new CodeInstruction(OpCodes.Ldloc, simulation),
            new CodeInstruction(OpCodes.Ldloca, plan),
            new CodeInstruction(OpCodes.Call, PatchGuard.RequireOwnedHook(typeof(PredictionsDrawerInitialization), hook)),
            new CodeInstruction(OpCodes.Brtrue, done),
            new CodeInstruction(OpCodes.Ldloc, drawer),
            new CodeInstruction(OpCodes.Ldloc, simulation)
        });
        return body;
    }

    private static BuildingPredictionRenderer? GetStockRenderer(PredictionsDrawer drawer)
    {
        var renderer = _buildingRenderer(drawer);
        return drawer.GetType() == typeof(PredictionsDrawer) && renderer?.GetType() == typeof(BuildingPredictionRenderer) &&
            !HasExternalRegistrationPatches() ? renderer : null;
    }

    private static bool HasExternalRegistrationPatches()
    {
        // Mono 会共享闭泛型的机器码，其他闭合类型上的补丁也须检查。
        foreach (var method in Harmony.GetAllPatchedMethods())
            if (method.DeclaringType != null && _registrationMethods.Contains((method.Module, method.MetadataToken)) &&
                PerformanceRuntime.HasExternalPatches(method))
                return true;
        return false;
    }

    private static bool TryRegisterPrediction(PredictionsDrawer drawer, ILocalizedSimulation simulation, ref RegistrationPlan plan)
    {
        if (!plan.Initialized)
        {
            plan.Renderer = GetStockRenderer(drawer);
            plan.Initialized = true;
        }
        if (plan.Renderer == null || simulation?.GetType() != typeof(ConnectableBuildingPredictionSimulation))
            return false;
        var building = (ConnectableBuildingPredictionSimulation)simulation;
        Assembly assembly = building.Simulation.GetType().Assembly;
        if (assembly != _features && assembly != _content && assembly != typeof(BuildingPredictionRenderer).Assembly)
            return false;
        TileRegistration<IConnectableTileSimulation, IItemPredictionSimulation>.Register(plan.Renderer, building);
        return true;
    }

    private static bool TryRegisterSimulation(SimulationsDrawer drawer, ILocalizedSimulation simulation, ref RegistrationPlan plan)
    {
        if (!plan.Initialized)
        {
            if (drawer.GetType() == typeof(SimulationsDrawer) && !HasExternalRegistrationPatches() &&
                _renderers(drawer).TryGetValue(_conveyorTypes, out var renderer) && renderer.GetType() == typeof(ConveyorSimulationRenderer))
                plan.Renderer = renderer;
            plan.Initialized = true;
        }
        if (plan.Renderer == null || simulation?.GetType() != _conveyorTypes.Localized ||
            simulation.Simulation.GetType() != _conveyorTypes.Simulation ||
            simulation is not ILocalizedTileSimulation tile || tile.NumOccupiedChunks != 1)
            return false;
        _registerConveyor(plan.Renderer, tile);
        return true;
    }

    private struct RegistrationPlan
    {
        internal bool Initialized;
        internal ISimulationRenderer? Renderer;
    }

    private abstract class TileRegistration<TLocalized, TSimulation> : StatelessSimulationRenderer<TLocalized, TSimulation>
        where TLocalized : class, ILocalizedTileSimulation where TSimulation : ISimulation
    {
        private static AccessTools.FieldRef<StatelessSimulationRenderer<TLocalized, TSimulation>,
            SimulationDataCache<GlobalChunkCoordinate, ILocalizedSimulation, Entity>> _cache = null!;
        private static Func<StatelessTileSimulationRenderer<TLocalized, TSimulation>, TLocalized, Bounds> _bounds = null!;

        internal static void Bind(List<MethodBase> methods)
        {
            var renderer = typeof(StatelessSimulationRenderer<TLocalized, TSimulation>);
            var tileRenderer = typeof(StatelessTileSimulationRenderer<TLocalized, TSimulation>);
            var cache = typeof(SimulationDataCache<GlobalChunkCoordinate, ILocalizedSimulation, Entity>);
            _cache = AccessTools.FieldRefAccess<StatelessSimulationRenderer<TLocalized, TSimulation>,
                SimulationDataCache<GlobalChunkCoordinate, ILocalizedSimulation, Entity>>(PatchGuard.RequireField(renderer, "DataCache", cache));
            MethodInfo bounds = PatchGuard.RequireBody(PatchGuard.RequireMethod(tileRenderer, "ComputeBounds",
                new[] { typeof(TLocalized) }, typeof(Bounds)), "get_TileBounds", "ToWorldBounds");
            _bounds = AccessTools.MethodDelegate<Func<StatelessTileSimulationRenderer<TLocalized, TSimulation>, TLocalized, Bounds>>(bounds);
            MethodInfo occupied = PatchGuard.RequireBody(PatchGuard.RequireMethod(tileRenderer, "DetermineOccupiedChunks",
                new[] { typeof(TLocalized), typeof(ICollection<GlobalChunkCoordinate>) }, typeof(void)),
                "get_NumOccupiedChunks", "GetOccupiedChunk", "Add");
            MethodInfo register = PatchGuard.RequireBody(PatchGuard.RequireMethod(renderer, nameof(RegisterSimulation),
                new[] { typeof(ILocalizedSimulation) }, typeof(void)), "ComputeBounds", "DetermineOccupiedChunks", "DataCache", "RegisterEntity", "Dispose");
            MethodInfo append = PatchGuard.RequireBody(PatchGuard.RequireMethod(cache, "RegisterEntity",
                new[] { typeof(GlobalChunkCoordinate), typeof(Entity) }, typeof(void)), "Cache", "TryGetValue", "Add");
            methods.AddRange(new MethodBase[] { register, occupied, bounds, append, PatchGuard.RequireConstructor(typeof(Entity),
                new[] { typeof(TLocalized), typeof(Bounds) }) });
        }

        internal static void Register(ISimulationRenderer renderer, ILocalizedTileSimulation simulation)
        {
            var tiles = (StatelessTileSimulationRenderer<TLocalized, TSimulation>)renderer;
            var localized = (TLocalized)simulation;
            Bounds bounds = _bounds(tiles, localized);
            var entity = new Entity(localized, bounds);
            _cache(tiles).RegisterEntity(localized.GetOccupiedChunk(0), entity);
        }
    }
}
