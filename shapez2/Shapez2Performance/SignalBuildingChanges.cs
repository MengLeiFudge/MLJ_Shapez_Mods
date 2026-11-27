using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Core.Collections.Scoped;
using HarmonyLib;
using Game.Core.Coordinates;

namespace Shapez2Performance;

internal static class SignalBuildingChanges
{
    internal const string DisableArgument = "--mlj-perf-original-signal-building-changes";

    internal static void Install(Harmony harmony)
    {
        Type system = typeof(SignalNetworkSystem);
        MethodInfo add = AccessTools.DeclaredMethod(system, nameof(SignalNetworkSystem.BuildingWasAdded));
        MethodInfo remove = AccessTools.DeclaredMethod(system, nameof(SignalNetworkSystem.BuildingWillBeRemoved));
        MethodInfo split = AccessTools.DeclaredMethod(system, "SplitNetwork");
        Type patch = typeof(SignalBuildingChanges);
        MethodInfo hasJunctions = AccessTools.DeclaredMethod(patch, nameof(HasJunctions));
        MethodInfo skip = AccessTools.DeclaredMethod(patch, nameof(SimplifySplitSearch));
        MethodInfo search = AccessTools.DeclaredMethod(system, "FindNetworkParts");
        MethodInfo skipBackEdge = AccessTools.DeclaredMethod(patch, nameof(SkipBackEdge));
        Type network = typeof(ConnectableSignalNetwork);
        MethodInfo compute = AccessTools.DeclaredMethod(network, "ComputeOccupiedChunks");
        MethodInfo dispose = AccessTools.DeclaredMethod(network, nameof(ConnectableSignalNetwork.Dispose));
        MethodInfo keepChunks = AccessTools.DeclaredMethod(patch, nameof(KeepOccupiedChunks));
        MethodInfo clearChunks = AccessTools.DeclaredMethod(patch, nameof(ClearOccupiedChunks));
        try
        {
            harmony.Patch(add, prefix: new HarmonyMethod(hasJunctions));
            harmony.Patch(remove, prefix: new HarmonyMethod(hasJunctions));
            harmony.Patch(split, transpiler: new HarmonyMethod(skip));
            harmony.Patch(search, transpiler: new HarmonyMethod(skipBackEdge));
            harmony.Patch(compute, postfix: new HarmonyMethod(keepChunks));
            harmony.Patch(dispose, prefix: new HarmonyMethod(clearChunks));
        }
        catch
        {
            if (add != null)
                harmony.Unpatch(add, hasJunctions);
            if (remove != null)
                harmony.Unpatch(remove, hasJunctions);
            if (split != null)
                harmony.Unpatch(split, skip);
            if (search != null)
                harmony.Unpatch(search, skipBackEdge);
            if (compute != null)
                harmony.Unpatch(compute, keepChunks);
            if (dispose != null)
                harmony.Unpatch(dispose, clearChunks);
            throw;
        }
    }

    private static IEnumerable<CodeInstruction> SimplifySplitSearch(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var body = instructions.ToList();
        var system = typeof(SignalNetworkSystem);
        var remove = AccessTools.DeclaredMethod(system, "RemoveFromNetwork");
        var networks = AccessTools.DeclaredField(system, "_Networks");
        var dispose = AccessTools.DeclaredMethod(typeof(ConnectableSignalNetwork), nameof(ConnectableSignalNetwork.Dispose));
        int removedAt = body.FindIndex(op => op.Calls(remove));
        int disposedAt = body.FindIndex(op => op.Calls(dispose));
        if (removedAt < 1 || disposedAt <= removedAt || disposedAt + 4 >= body.Count ||
            !body[removedAt - 1].IsLdloc() || body[removedAt - 1].opcode != body[disposedAt - 1].opcode ||
            !Equals(body[removedAt - 1].operand, body[disposedAt - 1].operand) ||
            body[removedAt + 1].opcode != OpCodes.Newobj || body[removedAt + 1].blocks.Count != 0 ||
            !body[disposedAt + 2].LoadsField(networks) || body[^1].opcode != OpCodes.Ret)
            throw new InvalidOperationException("找不到信号线路拆除后的搜索和注销入口。");

        ReplaceSearchDecision(body);

        Label finished = generator.DefineLabel();
        body[^1].labels.Add(finished);
        body.InsertRange(removedAt + 1, new[]
        {
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Ldfld, networks),
            body[removedAt - 1].Clone(),
            new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(SignalBuildingChanges), nameof(DisposeEmptyNetwork))),
            new CodeInstruction(OpCodes.Brtrue, finished),
        });
        return body;
    }

    private static void ReplaceSearchDecision(List<CodeInstruction> body)
    {
        var find = AccessTools.DeclaredMethod(typeof(ConnectableSignalNetwork), nameof(ConnectableSignalNetwork.TryGetConnectedJunction));
        int at = body.FindIndex(op => op.Calls(find));
        if (at < 7 || at + 8 >= body.Count || body[at - 6].opcode != OpCodes.Newobj ||
            !body[at - 5].IsStloc() || !body[at - 4].IsLdloc() || !body[at + 2].IsLdloc() ||
            body[at - 1].operand is not FieldInfo member || member.FieldType != typeof(SignalNetworkJunction) ||
            body[at + 4].opcode != OpCodes.Ldftn || body[at + 5].opcode != OpCodes.Newobj ||
            body[at + 6].operand is not MethodInfo any || any.DeclaringType != typeof(Enumerable) || any.Name != nameof(Enumerable.Any) ||
            !any.IsGenericMethod || body[at + 1].operand is not Label beginSearch || !body[at + 8].labels.Contains(beginSearch) ||
            (body[at + 1].opcode != OpCodes.Brfalse && body[at + 1].opcode != OpCodes.Brfalse_S) ||
            (body[at + 7].opcode != OpCodes.Brtrue && body[at + 7].opcode != OpCodes.Brtrue_S) ||
            (body[at - 3].opcode != OpCodes.Ldloca && body[at - 3].opcode != OpCodes.Ldloca_S) ||
            body.Skip(at - 6).Take(14).Any(op => op.labels.Count != 0 || op.blocks.Count != 0))
            throw new InvalidOperationException("找不到信号线路拆分的相邻分量检查。");

        Type search = any.GetGenericArguments()[0];
        var junctions = AccessTools.DeclaredField(search, "Junctions");
        if (junctions?.FieldType != typeof(ScopedHashSet<SignalNetworkJunction>))
            throw new InvalidOperationException("找不到信号线路搜索中已访问的接点集合。");
        var check = AccessTools.DeclaredMethod(typeof(SignalBuildingChanges), nameof(ShouldSkipSearch)).MakeGenericMethod(search);
        var replacement = new[] { body[at + 2].Clone(), body[at - 4].Clone(), body[at - 3].Clone(),
            new CodeInstruction(OpCodes.Call, check), body[at + 7].Clone() };
        body.RemoveRange(at - 6, 14);
        body.InsertRange(at - 6, replacement);
    }

    private static bool ShouldSkipSearch<T>(List<T> searches, ConnectableSignalNetwork network, in GlobalTilePivot pivot) where T : struct
    {
        if (!network.TryGetConnectedJunction(in pivot, out var junction))
            return true;
        foreach (var search in searches)
            if (SearchJunctions<T>.Get(search).Contains(junction))
                return true;
        return false;
    }

    private static class SearchJunctions<T> where T : struct
    {
        internal static readonly Func<T, ScopedHashSet<SignalNetworkJunction>> Get = CreateReader();

        private static Func<T, ScopedHashSet<SignalNetworkJunction>> CreateReader()
        {
            var field = AccessTools.DeclaredField(typeof(T), "Junctions");
            var getter = new DynamicMethod("ReadSearchJunctions", field.FieldType, new[] { typeof(T) }, typeof(SignalBuildingChanges), true);
            var il = getter.GetILGenerator();
            il.Emit(OpCodes.Ldarga_S, (byte)0);
            il.Emit(OpCodes.Ldfld, field);
            il.Emit(OpCodes.Ret);
            return (Func<T, ScopedHashSet<SignalNetworkJunction>>)getter.CreateDelegate(typeof(Func<T, ScopedHashSet<SignalNetworkJunction>>));
        }
    }

    private static bool DisposeEmptyNetwork(HashSet<ConnectableSignalNetwork> networks, ConnectableSignalNetwork network)
    {
        // RemoveFromNetwork 已完成；空网仍按原版顺序释放、注销。
        if (network.Junctions.Count != 0)
            return false;
        network.Dispose();
        networks.Remove(network);
        return true;
    }

    private static IEnumerable<CodeInstruction> SkipBackEdge(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var body = instructions.ToList();
        var push = AccessTools.DeclaredMethod(typeof(Stack<GlobalTilePivot>), nameof(Stack<GlobalTilePivot>.Push));
        var pop = AccessTools.DeclaredMethod(typeof(Stack<GlobalTilePivot>), nameof(Stack<GlobalTilePivot>.Pop));
        var find = AccessTools.DeclaredMethod(typeof(ConnectableSignalNetwork), nameof(ConnectableSignalNetwork.TryGetConnectedJunction));
        var pushes = body.Select((op, index) => (op, index)).Where(site => site.op.Calls(push)).ToArray();
        int findAt = body.FindIndex(op => op.Calls(find));
        int popAt = body.FindIndex(op => op.Calls(pop));
        var visit = AccessTools.DeclaredMethod(typeof(HashSet<SignalNetworkJunction>), nameof(HashSet<SignalNetworkJunction>.Add));
        int visitAt = body.FindIndex(op => op.Calls(visit));
        if (pushes.Length != 2 || popAt <= pushes[0].index || findAt != popAt + 5 || visitAt <= findAt || visitAt + 2 >= pushes[1].index ||
            !body[popAt + 1].IsStloc() || (body[findAt - 2].opcode != OpCodes.Ldloca && body[findAt - 2].opcode != OpCodes.Ldloca_S) ||
            !Equals(body[popAt + 1].operand, body[findAt - 2].operand) ||
            (body[visitAt + 1].opcode != OpCodes.Brfalse && body[visitAt + 1].opcode != OpCodes.Brfalse_S) ||
            body[visitAt + 2].labels.Count != 0 || body[visitAt + 2].blocks.Count != 0 ||
            pushes[1].op.labels.Count != 0 || pushes[1].op.blocks.Count != 0)
            throw new InvalidOperationException("找不到信号线路搜索的入边和端口入栈操作。");

        int pushAt = pushes[1].index;
        body[pushAt].opcode = OpCodes.Call;
        body[pushAt].operand = AccessTools.DeclaredMethod(typeof(SignalBuildingChanges), nameof(PushUnvisitedDirection));
        var back = generator.DeclareLocal(typeof(GlobalTilePivot));
        body.Insert(pushAt, new CodeInstruction(OpCodes.Ldloc, back));
        body.InsertRange(visitAt + 2, new[]
        {
            body[findAt - 2].Clone(),
            new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(SignalBuildingChanges), nameof(BackEdge))),
            new CodeInstruction(OpCodes.Stloc, back),
        });
        return body;
    }

    private static GlobalTilePivot BackEdge(in GlobalTilePivot incoming) => incoming.CounterpartConnector();

    private static void PushUnvisitedDirection(Stack<GlobalTilePivot> pending, GlobalTilePivot pivot, GlobalTilePivot back)
    {
        // 回头只会到已访问的接点或刚拆掉的起点，不改变幸存接点的发现顺序。
        if (pivot != back)
            pending.Push(pivot);
    }

    private static bool HasJunctions(SignalNetworkSystem __instance, in BuildingInstance __0) =>
        NetworkBuildingObservers.WasSignalChecked(__instance, in __0) || NetworkBuildingObservers.HasSignalJunction(in __0);

    private static void KeepOccupiedChunks(ref bool ___HasValidChunks) => ___HasValidChunks = true;

    private static void ClearOccupiedChunks(ref bool ___HasValidChunks) => ___HasValidChunks = false;
}
