using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Logging;
using Game.Core.Rendering;
using Game.Core.Rendering.Culling;
using HarmonyLib;

namespace Shapez2Performance;

internal static class MapDrawerInitialization
{
    internal const string DisableArgument = "--mlj-perf-original-map-drawer-initialization";
    private const int MinimumBuildings = 100_000;
    private static MethodInfo _registerIsland = null!;
    private static Action<MapDrawer, IslandModel> _registerIslandOriginal = null!;
    private static AccessTools.FieldRef<MapDrawer, IMapCuller> _culler = null!;
    private static MethodInfo _registerBuilding = null!;
    private static Action<MapDrawer, BuildingModel> _registerOriginal = null!;
    private static AccessTools.FieldRef<MapDrawer, IMapModel> _map = null!;
    private static AccessTools.FieldRef<MapDrawer, List<IMapSubDrawer>> _drawers = null!;

    internal static void Install(PatchBatch batch)
    {
        Type drawer = typeof(MapDrawer);
        _map = AccessTools.FieldRefAccess<MapDrawer, IMapModel>(PatchGuard.RequireField(drawer, "Map", typeof(IMapModel)));
        _drawers = AccessTools.FieldRefAccess<MapDrawer, List<IMapSubDrawer>>(
            PatchGuard.RequireField(drawer, "SubDrawers", typeof(List<IMapSubDrawer>)));
        _culler = AccessTools.FieldRefAccess<MapDrawer, IMapCuller>(PatchGuard.RequireField(drawer, "Culler", typeof(IMapCuller)));
        _registerIsland = PatchGuard.RequireBody(PatchGuard.RequireMethod(drawer, "RegisterIsland", new[] { typeof(IslandModel) }, typeof(void)),
            "SubDrawers", "IMapCuller.RegisterIsland", "IMapSubDrawerIslandEventListener.RegisterIsland");
        _registerIslandOriginal = AccessTools.MethodDelegate<Action<MapDrawer, IslandModel>>(_registerIsland);
        _registerBuilding = PatchGuard.RequireBody(PatchGuard.RequireMethod(drawer, "RegisterBuilding", new[] { typeof(BuildingModel) }, typeof(void)),
            "SubDrawers", "IMapSubDrawerBuildingEventListener.RegisterBuilding");
        _registerOriginal = AccessTools.MethodDelegate<Action<MapDrawer, BuildingModel>>(_registerBuilding);
        var constructor = PatchGuard.RequireConstructor(drawer,
            new[] { typeof(IMapModel), typeof(IEnumerable<IMapSubDrawer>), typeof(IMapCuller), typeof(ILogger) });
        batch.Patch(PatchGuard.RequireBody(constructor, "RegisterIsland", "RegisterBuilding", "get_Buildings"),
            transpiler: new HarmonyMethod(typeof(MapDrawerInitialization), nameof(UseInitialListeners)));
    }

    private static IEnumerable<CodeInstruction> UseInitialListeners(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var body = instructions.ToList();
        Replace(_registerIsland, typeof(ListenerPlan<IMapSubDrawerIslandEventListener>), nameof(RegisterInitialIsland));
        Replace(_registerBuilding, typeof(ListenerPlan<IMapSubDrawerBuildingEventListener>), nameof(RegisterInitialBuilding));
        return body;

        void Replace(MethodInfo original, Type plan, string hook)
        {
            int call = body.FindIndex(op => op.Calls(original));
            if (call < 0 || body.FindLastIndex(op => op.Calls(original)) != call)
                throw new InvalidOperationException($"无法确认地图绘制器的 {original.Name} 注册调用。");
            var state = new CodeInstruction(OpCodes.Ldloca, generator.DeclareLocal(plan))
                .MoveLabelsFrom(body[call]).MoveBlocksFrom(body[call]);
            body[call].opcode = OpCodes.Call;
            body[call].operand = PatchGuard.RequireOwnedHook(typeof(MapDrawerInitialization), hook);
            body.Insert(call, state);
        }
    }

    private static void RegisterInitialIsland(MapDrawer drawer, IslandModel island, ref ListenerPlan<IMapSubDrawerIslandEventListener> plan)
    {
        if (!plan.Initialized)
            plan.Initialize(drawer, _registerIsland);
        if (plan.Listeners == null)
        {
            _registerIslandOriginal(drawer, island);
            return;
        }
        _culler(drawer).RegisterIsland(island);
        foreach (var listener in plan.Listeners)
            listener.RegisterIsland(island);
    }

    private static void RegisterInitialBuilding(MapDrawer drawer, BuildingModel building, ref ListenerPlan<IMapSubDrawerBuildingEventListener> plan)
    {
        if (!plan.Initialized)
            plan.Initialize(drawer, _registerBuilding);
        if (plan.Listeners == null)
        {
            _registerOriginal(drawer, building);
            return;
        }
        // 仍以建筑为外层循环，并按游戏原顺序逐个调用监听器。
        foreach (var listener in plan.Listeners)
            listener.RegisterBuilding(building);
    }

    private struct ListenerPlan<T> where T : class
    {
        internal bool Initialized;
        internal T[]? Listeners;

        internal void Initialize(MapDrawer drawer, MethodInfo register)
        {
            Initialized = true;
            if (_map(drawer) is not MapModel map || map.GetType() != typeof(MapModel) || map.BuildingCount < MinimumBuildings ||
                Harmony.GetPatchInfo(register)?.Owners.Count > 0)
                return;
            var listeners = _drawers(drawer).OfType<T>().ToArray();
            if (listeners.All(listener => listener.GetType().Assembly == typeof(MapDrawer).Assembly))
                Listeners = listeners;
        }
    }
}
