using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;

namespace Shapez2Performance;

internal static class AnalyticsExitWait
{
    internal const string OriginalArgument = "--mlj-perf-original-exit-analytics";
    internal const string CallbackType = "GameAnalyticsSDK.GameAnalytics, SPZPluginsAssembly";
    private const string WorkerType = "GameAnalyticsSDK.Net.Threading.GAThreading, GameAnalytics";
    private const string NetType = "GameAnalyticsSDK.Net.GameAnalytics, GameAnalytics";

    private static readonly AutoResetEvent WorkReady = new(false);
    private static readonly ManualResetEventSlim Stopped = new(false);
    private static AccessTools.FieldRef<bool> _endThread = null!;
    private static MethodInfo _sdkQuit = null!;
    private static MethodInfo _sleep = null!;

    internal static void Install(PatchBatch batch)
    {
        Type callback = PatchGuard.RequireType(CallbackType);
        Type worker = PatchGuard.RequireType(WorkerType);
        Type net = PatchGuard.RequireType(NetType);
        MethodInfo onQuit = PatchGuard.RequireMethod(callback, "OnApplicationQuit", Type.EmptyTypes, typeof(void));
        _endThread = AccessTools.StaticFieldRefAccess<bool>(PatchGuard.RequireField(worker, "endThread", typeof(bool)));
        MethodInfo run = PatchGuard.RequireMethod(worker, "Run", Type.EmptyTypes, typeof(void));
        _sdkQuit = PatchGuard.RequireMethod(net, "OnQuit", Type.EmptyTypes, typeof(void));
        _sleep = PatchGuard.RequireMethod(typeof(Thread), nameof(Thread.Sleep), new[] { typeof(int) }, typeof(void));

        batch.Patch(PatchGuard.RequireBody(run, "RunBlocks", "Thread.Sleep"),
            postfix: new HarmonyMethod(typeof(AnalyticsExitWait), nameof(SignalStoppedWorker)),
            transpiler: new HarmonyMethod(typeof(AnalyticsExitWait), nameof(WakeWorkerForQuit)));
        batch.Patch(PatchGuard.RequireBody(onQuit, "OnQuit", "Thread.Sleep"),
            transpiler: new HarmonyMethod(typeof(AnalyticsExitWait), nameof(WaitForWorker)));
    }

    private static IEnumerable<CodeInstruction> WaitForWorker(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        if (code.Count != 4 || !code[0].Calls(_sdkQuit) || code[1].opcode != OpCodes.Ldc_I4 || code[1].operand is not 1500 ||
            !code[2].Calls(_sleep) || code[3].opcode != OpCodes.Ret)
            throw new InvalidOperationException("未找到 GameAnalytics 的退出等待。");

        code[2].operand = PatchGuard.RequireOwnedHook(typeof(AnalyticsExitWait), nameof(WaitForStop));
        return code;
    }

    private static IEnumerable<CodeInstruction> WakeWorkerForQuit(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        int index = code.FindIndex(instruction => instruction.Calls(_sleep));
        if (index < 1 || code[index - 1].opcode != OpCodes.Ldc_I4 || code[index - 1].operand is not 1000 ||
            code.Count(instruction => instruction.Calls(_sleep)) != 1)
            throw new InvalidOperationException("未找到 GameAnalytics 工作线程的轮询等待。");

        code[index].operand = PatchGuard.RequireOwnedHook(typeof(AnalyticsExitWait), nameof(WaitForWork));
        return code;
    }

    // StopThread 只发出停止请求，Run 退出前还会处理剩余工作。
    private static void SignalStoppedWorker()
    {
        if (_endThread())
            Stopped.Set();
    }

    private static void WaitForStop(int timeoutMilliseconds)
    {
        WorkReady.Set();
        Stopped.Wait(timeoutMilliseconds);
    }

    private static void WaitForWork(int timeoutMilliseconds)
    {
        if (!_endThread())
            WorkReady.WaitOne(timeoutMilliseconds);
    }
}
