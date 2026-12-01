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

    internal static void Install(PatchBatch batch)
    {
        Type system = typeof(SignalNetworkSystem);
        MethodInfo add = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(SignalNetworkSystem), nameof(SignalNetworkSystem.BuildingWasAdded), new[] { typeof(BuildingInstance).MakeByRefType(), typeof(IReadOnlyMapLayout) }, typeof(void)), "TryGetJunctions", "MergeNetworks", "OnSimulationCreated");
        MethodInfo remove = PatchGuard.RequireBody(PatchGuard.RequireMethod(system, nameof(SignalNetworkSystem.BuildingWillBeRemoved), new[] { typeof(BuildingInstance).MakeByRefType(), typeof(IReadOnlyMapLayout) }, typeof(void)), "TryGetJunctions", "SplitNetwork");
        MethodInfo split = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(SignalNetworkSystem), "SplitNetwork", new[] { typeof(SignalNetworkJunction).MakeByRefType() }, typeof(void)), "NetworkByJunctionPivot", "RemoveFromNetwork", "FindNetworkParts");
        Type patch = typeof(SignalBuildingChanges);
        MethodInfo hasJunctions = PatchGuard.RequireOwnedHook(patch, nameof(HasJunctions));
        MethodInfo skip = PatchGuard.RequireOwnedHook(patch, nameof(SimplifySplitSearch));
        MethodInfo search = PatchGuard.RequireBody(PatchGuard.RequireMethod(system, "FindNetworkParts", new[] { PatchGuard.RequireType("SignalNetworkSystem+SearchNetwork, Game.Content").MakeByRefType(), typeof(ConnectableSignalNetwork) }, typeof(void)), "InitialSearchPivots", "TryGetConnectedJunction", "Push");
        MethodInfo skipBackEdge = PatchGuard.RequireOwnedHook(patch, nameof(SkipBackEdge));
        Type network = typeof(ConnectableSignalNetwork);
        MethodInfo compute = PatchGuard.RequireBody(PatchGuard.RequireMethod(network, "ComputeOccupiedChunks", Type.EmptyTypes, typeof(void)), "OccupiedChunks", "Junctions", "ToChunkCoordinate");
        MethodInfo dispose = PatchGuard.RequireBody(PatchGuard.RequireMethod(network, nameof(ConnectableSignalNetwork.Dispose), Type.EmptyTypes, typeof(void)), "Connectors", "JunctionsByPivot", "Clear");
        MethodInfo keepChunks = PatchGuard.RequireOwnedHook(patch, nameof(KeepOccupiedChunks));
        MethodInfo clearChunks = PatchGuard.RequireOwnedHook(patch, nameof(ClearOccupiedChunks));
        batch.Patch(add, prefix: new HarmonyMethod(hasJunctions));
        batch.Patch(remove, prefix: new HarmonyMethod(hasJunctions));
        batch.Patch(split, transpiler: new HarmonyMethod(skip));
        batch.Patch(search, transpiler: new HarmonyMethod(skipBackEdge));
        batch.Patch(compute, postfix: new HarmonyMethod(keepChunks));
        batch.Patch(dispose, prefix: new HarmonyMethod(clearChunks));
    }

    private static IEnumerable<CodeInstruction> SimplifySplitSearch(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var body = instructions.ToList();
        var system = typeof(SignalNetworkSystem);
        var remove = PatchGuard.RequireMethod(system, "RemoveFromNetwork", new[] { typeof(SignalNetworkJunction).MakeByRefType(), typeof(ConnectableSignalNetwork) }, typeof(void));
        var networks = PatchGuard.RequireField(system, "_Networks", typeof(HashSet<ConnectableSignalNetwork>));
        var dispose = PatchGuard.RequireMethod(typeof(ConnectableSignalNetwork), nameof(ConnectableSignalNetwork.Dispose), Type.EmptyTypes, typeof(void));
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
            new CodeInstruction(OpCodes.Call, PatchGuard.RequireOwnedHook(typeof(SignalBuildingChanges), nameof(DisposeEmptyNetwork))),
            new CodeInstruction(OpCodes.Brtrue, finished),
        });
        return body;
    }

    private static void ReplaceSearchDecision(List<CodeInstruction> body)
    {
        var find = PatchGuard.RequireMethod(typeof(ConnectableSignalNetwork), nameof(ConnectableSignalNetwork.TryGetConnectedJunction), new[] { typeof(GlobalTilePivot).MakeByRefType(), typeof(SignalNetworkJunction).MakeByRefType() }, typeof(bool));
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
        PatchGuard.RequireField(search, "Junctions", typeof(ScopedHashSet<SignalNetworkJunction>));
        var check = PatchGuard.RequireOwnedHook(typeof(SignalBuildingChanges), nameof(ShouldSkipSearch)).MakeGenericMethod(search);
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
            var field = PatchGuard.RequireField(typeof(T), "Junctions", typeof(ScopedHashSet<SignalNetworkJunction>));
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
        var push = PatchGuard.RequireMethod(typeof(Stack<GlobalTilePivot>), nameof(Stack<GlobalTilePivot>.Push), new[] { typeof(GlobalTilePivot) }, typeof(void));
        var pop = PatchGuard.RequireMethod(typeof(Stack<GlobalTilePivot>), nameof(Stack<GlobalTilePivot>.Pop), Type.EmptyTypes, typeof(GlobalTilePivot));
        var find = PatchGuard.RequireMethod(typeof(ConnectableSignalNetwork), nameof(ConnectableSignalNetwork.TryGetConnectedJunction), new[] { typeof(GlobalTilePivot).MakeByRefType(), typeof(SignalNetworkJunction).MakeByRefType() }, typeof(bool));
        var pushes = body.Select((op, index) => (op, index)).Where(site => site.op.Calls(push)).ToArray();
        int findAt = body.FindIndex(op => op.Calls(find));
        int popAt = body.FindIndex(op => op.Calls(pop));
        var visit = PatchGuard.RequireMethod(typeof(HashSet<SignalNetworkJunction>), nameof(HashSet<SignalNetworkJunction>.Add), new[] { typeof(SignalNetworkJunction) }, typeof(bool));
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
        body[pushAt].operand = PatchGuard.RequireOwnedHook(typeof(SignalBuildingChanges), nameof(PushUnvisitedDirection));
        var back = generator.DeclareLocal(typeof(GlobalTilePivot));
        body.Insert(pushAt, new CodeInstruction(OpCodes.Ldloc, back));
        body.InsertRange(visitAt + 2, new[]
        {
            body[findAt - 2].Clone(),
            new CodeInstruction(OpCodes.Call, PatchGuard.RequireOwnedHook(typeof(SignalBuildingChanges), nameof(BackEdge))),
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
