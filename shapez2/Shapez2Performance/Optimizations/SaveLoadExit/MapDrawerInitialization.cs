using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Logging;
using Game.Core.Rendering;
using Game.Core.Rendering.Buildings;
using Game.Core.Rendering.Culling;
using Game.Core.Rendering.Islands.Chunks;
using Game.Core.Rendering.Islands.Notches;
using Game.Core.Rendering.Islands.PlayingField;
using HarmonyLib;

namespace Shapez2Performance;

internal static class MapDrawerInitialization
{
    internal const string DisableArgument = "--mlj-perf-original-map-drawer-initialization";
    private const int MinimumBuildings = 100_000;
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
        _registerBuilding = PatchGuard.RequireBody(PatchGuard.RequireMethod(drawer, "RegisterBuilding", new[] { typeof(BuildingModel) }, typeof(void)),
            "SubDrawers", "IMapSubDrawerBuildingEventListener.RegisterBuilding");
        _registerOriginal = AccessTools.MethodDelegate<Action<MapDrawer, BuildingModel>>(_registerBuilding);
        var constructor = PatchGuard.RequireConstructor(drawer,
            new[] { typeof(IMapModel), typeof(IEnumerable<IMapSubDrawer>), typeof(IMapCuller), typeof(ILogger) });
        batch.Patch(PatchGuard.RequireBody(constructor, "RegisterIsland", "RegisterBuilding", "get_Buildings"),
            transpiler: new HarmonyMethod(typeof(MapDrawerInitialization), nameof(UseBuildingListeners)));
    }

    private static IEnumerable<CodeInstruction> UseBuildingListeners(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var body = instructions.ToList();
        int call = body.FindIndex(op => op.Calls(_registerBuilding));
        if (call < 0 || body.Count(op => op.Calls(_registerBuilding)) != 1)
            throw new InvalidOperationException("找不到地图绘制器初始化的唯一建筑注册调用。");
        var original = body[call];
        var state = new CodeInstruction(OpCodes.Ldloca, generator.DeclareLocal(typeof(ListenerPlan)));
        state.labels.AddRange(original.labels);
        state.blocks.AddRange(original.blocks);
        original.labels.Clear();
        original.blocks.Clear();
        original.opcode = OpCodes.Call;
        original.operand = PatchGuard.RequireOwnedHook(typeof(MapDrawerInitialization), nameof(RegisterInitialBuilding));
        body.Insert(call, state);
        return body;
    }

    private static void RegisterInitialBuilding(MapDrawer drawer, BuildingModel building, ref ListenerPlan plan)
    {
        if (!plan.Initialized)
        {
            plan.Initialized = true;
            if (_map(drawer) is MapModel map && map.GetType() == typeof(MapModel) && map.BuildingCount >= MinimumBuildings &&
                Harmony.GetPatchInfo(_registerBuilding)?.Owners.Count is null or 0)
            {
                var listeners = _drawers(drawer).OfType<IMapSubDrawerBuildingEventListener>().ToArray();
                if (listeners.All(IsBuiltinListener))
                    plan.Listeners = listeners;
            }
        }
        if (plan.Listeners == null)
        {
            _registerOriginal(drawer, building);
            return;
        }
        // 仍以建筑为外层循环，并按游戏原顺序逐个调用监听器。
        foreach (var listener in plan.Listeners)
            listener.RegisterBuilding(building);
    }

    private static bool IsBuiltinListener(IMapSubDrawerBuildingEventListener listener)
    {
        Type type = listener.GetType();
        return type == typeof(BuildingSimpleAnimationDrawer) || type == typeof(IslandStaticBuildingsDrawer) ||
            type == typeof(IslandNotchesDrawer) || type == typeof(IslandPlayingfieldDrawer);
    }

    private struct ListenerPlan
    {
        internal bool Initialized;
        internal IMapSubDrawerBuildingEventListener[]? Listeners;
    }
}
