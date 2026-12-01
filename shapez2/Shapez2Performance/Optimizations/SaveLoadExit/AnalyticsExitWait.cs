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

    private static readonly AutoResetEvent WorkReady = new(false);
    private static readonly ManualResetEventSlim Stopped = new(false);

    internal static void Install(Harmony harmony)
    {
        MethodInfo onQuit = FindMethod(CallbackType, "OnApplicationQuit");
        MethodInfo stopThread = FindMethod(WorkerType, "StopThread");
        MethodInfo runWorker = FindMethod(WorkerType, "Run");
        harmony.Patch(runWorker, transpiler: new HarmonyMethod(typeof(AnalyticsExitWait), nameof(WakeWorkerForQuit)));
        harmony.Patch(onQuit, transpiler: new HarmonyMethod(typeof(AnalyticsExitWait), nameof(WaitForWorker)));
        harmony.Patch(stopThread, postfix: new HarmonyMethod(typeof(AnalyticsExitWait), nameof(SignalStop)));
    }

    private static MethodInfo FindMethod(string type, string name) =>
        AccessTools.DeclaredMethod(Type.GetType(type, throwOnError: true), name, Type.EmptyTypes)
        ?? throw new MissingMethodException(type, name);

    private static IEnumerable<CodeInstruction> WaitForWorker(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var onQuit = FindMethod("GameAnalyticsSDK.Net.GameAnalytics, GameAnalytics", "OnQuit");
        var sleep = AccessTools.DeclaredMethod(typeof(Thread), nameof(Thread.Sleep), new[] { typeof(int) });
        if (code.Count != 4 || !code[0].Calls(onQuit) || code[1].opcode != OpCodes.Ldc_I4 || code[1].operand is not 1500 ||
            !code[2].Calls(sleep) || code[3].opcode != OpCodes.Ret)
            throw new InvalidOperationException("未找到 GameAnalytics 的退出等待。");

        code[2].operand = AccessTools.DeclaredMethod(typeof(AnalyticsExitWait), nameof(WaitForStop));
        return code;
    }

    private static IEnumerable<CodeInstruction> WakeWorkerForQuit(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var sleep = AccessTools.DeclaredMethod(typeof(Thread), nameof(Thread.Sleep), new[] { typeof(int) });
        int index = code.FindIndex(instruction => instruction.Calls(sleep));
        if (index < 1 || code[index - 1].opcode != OpCodes.Ldc_I4 || code[index - 1].operand is not 1000 ||
            code.Count(instruction => instruction.Calls(sleep)) != 1)
            throw new InvalidOperationException("未找到 GameAnalytics 工作线程的轮询等待。");

        code[index].operand = AccessTools.DeclaredMethod(typeof(AnalyticsExitWait), nameof(WaitForWork));
        return code;
    }

    // SDK 在会话收尾后调用 StopThread。等待最多持续原版的 1.5 秒。
    private static void SignalStop() => Stopped.Set();

    private static void WaitForStop(int timeoutMilliseconds)
    {
        WorkReady.Set();
        Stopped.Wait(timeoutMilliseconds);
    }

    private static void WaitForWork(int timeoutMilliseconds)
    {
        if (!Stopped.IsSet)
            WorkReady.WaitOne(timeoutMilliseconds);
    }
}
