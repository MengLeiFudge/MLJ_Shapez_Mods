using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using Unity.Core.Logging;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BuildingEditOverhead
{
    internal const string DisableArgument = "--mlj-perf-original-building-edit-overhead";
    private const int MaximumQueuedAnimations = 301;
    private static readonly byte[] EmptyStateBlob = { 255, 255 };
    [ThreadStatic] private static UnityLogger? _undoLogger;

    internal static void Install(Harmony harmony)
    {
        Type player = typeof(BuildingPlacementAnimationPlayer);
        Type patch = typeof(BuildingEditOverhead);
        harmony.Patch(AccessTools.DeclaredMethod(player, "BuildingPlaced"), prefix: new HarmonyMethod(patch, nameof(QueuePlacement)));
        harmony.Patch(AccessTools.DeclaredMethod(player, "BuildingRemoved"), prefix: new HarmonyMethod(patch, nameof(QueueRemoval)));
        var check = AccessTools.DeclaredMethod(typeof(ActionModifyBuildings), nameof(ActionModifyBuildings.CheckPlace));
        harmony.Patch(check, transpiler: new HarmonyMethod(patch, nameof(SkipEmptyRequirements)));
        var restore = AccessTools.DeclaredMethod(typeof(ActionModifyBuildings), "DeserializeBuildingState");
        harmony.Patch(restore, prefix: new HarmonyMethod(patch, nameof(RestoreNonEmptyState)),
            transpiler: new HarmonyMethod(patch, nameof(ReuseUndoLogger)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ActionModifyBuildings), "CreateReversePlacement"),
            transpiler: new HarmonyMethod(patch, nameof(ShareEmptyState)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ActionModifyIsland), "ExecuteDelete"),
            transpiler: new HarmonyMethod(patch, nameof(ShareEmptyState)));
    }

    private static bool QueuePlacement(Core.Collections.Queue<QueuedBuildingAnimation> ___QueuedPlacementAnimations) =>
        ___QueuedPlacementAnimations.Count < MaximumQueuedAnimations;

    private static bool QueueRemoval(Core.Collections.Queue<QueuedBuildingAnimation> ___QueuedDeletionAnimations) =>
        ___QueuedDeletionAnimations.Count < MaximumQueuedAnimations;

    private static IEnumerable<CodeInstruction> SkipEmptyRequirements(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var requirements = AccessTools.PropertyGetter(typeof(IBuildingDefinitionGroup), "PlacementRequirements");
        int loop = body.FindIndex(op => op.Calls(requirements));
        int result = body.FindLastIndex(op => op.opcode == OpCodes.Ldc_I4_1);
        var state = AccessTools.Constructor(typeof(SimulationStateContainer));
        int allocation = body.FindIndex(op => op.opcode == OpCodes.Newobj && Equals(op.operand, state));
        if (loop < 0 || result != body.Count - 2 || allocation < 0 || allocation >= loop ||
            body.Count(op => op.opcode == OpCodes.Newobj && Equals(op.operand, state)) != 1)
            throw new InvalidOperationException("建筑放置条件的检查结构已改变。");

        // This avoids allocating a container when the original requirement loop has nothing to inspect.
        body[allocation].opcode = OpCodes.Ldloc_1;
        body[allocation].operand = null;
        body.Insert(allocation + 1, new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(BuildingEditOverhead), nameof(CreateStateForRequirements))));
        return body;
    }

    private static bool RestoreNonEmptyState(BuildingModel __0, PlaceBuildingPayload __1) =>
        !ReferenceEquals(__1.SerializedState, EmptyStateBlob) || __0.State.As<ISimulationState>() != null;

    private static IEnumerable<CodeInstruction> ShareEmptyState(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var toArray = AccessTools.DeclaredMethod(typeof(MemoryStream), nameof(MemoryStream.ToArray));
        var calls = body.Where(op => op.Calls(toArray)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("找不到建筑撤销数据的缓冲区读取调用。");
        calls[0].opcode = OpCodes.Call;
        calls[0].operand = AccessTools.DeclaredMethod(typeof(BuildingEditOverhead), nameof(ReadUndoData));
        return body;
    }

    private static byte[] ReadUndoData(MemoryStream stream)
    {
        // The stock polymorphic serializer writes a signed short -1 for a null state.
        if (stream.Length == EmptyStateBlob.Length && stream.TryGetBuffer(out var data) &&
            data.AsSpan().SequenceEqual(EmptyStateBlob))
            return EmptyStateBlob;
        return stream.ToArray();
    }

    private static IEnumerable<CodeInstruction> ReuseUndoLogger(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var create = AccessTools.Constructor(typeof(UnityLogger), new[] { typeof(Core.Logging.ILoggerConfiguration) });
        var matches = body.Where(op => op.opcode == OpCodes.Newobj && Equals(op.operand, create)).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("找不到还原建筑状态的日志对象。");
        matches[0].opcode = OpCodes.Call;
        matches[0].operand = AccessTools.DeclaredMethod(typeof(BuildingEditOverhead), nameof(UndoLogger));
        return body;
    }

    private static UnityLogger UndoLogger(Core.Logging.ILoggerConfiguration? configuration) =>
        configuration == null ? _undoLogger ??= new UnityLogger() : new UnityLogger(configuration);

    private static SimulationStateContainer? CreateStateForRequirements(IBuildingDefinitionGroup group) =>
        group.PlacementRequirements.Count == 0 ? null : new SimulationStateContainer();
}
