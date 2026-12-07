using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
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
    private const string StateType = "GameAnalyticsSDK.Net.State.GAState, GameAnalytics";
    private const string HttpType = "GameAnalyticsSDK.Net.Http.GAHTTPApi, GameAnalytics";
    private const string HttpResponseType = "GameAnalyticsSDK.Net.Http.EGAHTTPApiResponse, GameAnalytics";
    private const string JsonNodeType = "GameAnalyticsSDK.Net.Utilities.JSONNode, GameAnalytics";
    private const string JsonObjectType = "GameAnalyticsSDK.Net.Utilities.JSONObject, GameAnalytics";
    private const int RequestCancellationReserveMilliseconds = 500;

    private static readonly AutoResetEvent WorkReady = new(false);
    private static readonly ManualResetEventSlim Stopped = new(false);
    private static AccessTools.FieldRef<bool> _endThread = null!;
    private static MethodInfo _sdkQuit = null!;
    private static MethodInfo _sleep = null!;
    private static Action<bool> _endSession = null!;
    private static MethodInfo _endSessionMethod = null!;
    private static HttpWebRequest? _activeRequest;
    [ThreadStatic] private static HttpWebRequest? _threadRequest;
    private static bool _quitting;
    private static bool _cancelRequests;

    internal static void Install(PatchBatch batch)
    {
        Type callback = PatchGuard.RequireType(CallbackType);
        Type worker = PatchGuard.RequireType(WorkerType);
        Type net = PatchGuard.RequireType(NetType);
        Type state = PatchGuard.RequireType(StateType);
        Type http = PatchGuard.RequireType(HttpType);
        Type response = PatchGuard.RequireType(HttpResponseType);
        Type jsonNode = PatchGuard.RequireType(JsonNodeType);
        Type jsonObject = PatchGuard.RequireType(JsonObjectType);
        MethodInfo onQuit = PatchGuard.RequireMethod(callback, "OnApplicationQuit", Type.EmptyTypes, typeof(void));
        _endThread = AccessTools.StaticFieldRefAccess<bool>(PatchGuard.RequireField(worker, "endThread", typeof(bool)));
        MethodInfo run = PatchGuard.RequireMethod(worker, "Run", Type.EmptyTypes, typeof(void));
        _sdkQuit = PatchGuard.RequireMethod(net, "OnQuit", Type.EmptyTypes, typeof(void));
        _sleep = PatchGuard.RequireMethod(typeof(Thread), nameof(Thread.Sleep), new[] { typeof(int) }, typeof(void));
        _endSessionMethod = PatchGuard.RequireMethod(state, "EndSessionAndStopQueue", new[] { typeof(bool) }, typeof(void));
        PatchGuard.RequireBody(_endSessionMethod, "AddSessionEndEvent", "StopThread");
        _endSession = (Action<bool>)_endSessionMethod.CreateDelegate(typeof(Action<bool>));
        MethodInfo finalize = PatchGuard.RequireMethod(state, "Finalize", Type.EmptyTypes, typeof(void));
        MethodInfo createRequest = PatchGuard.RequireMethod(http, "CreateRequest",
            new[] { typeof(string), typeof(byte[]), typeof(bool) }, typeof(HttpWebRequest));
        MethodInfo requestInit = PatchGuard.RequireMethod(http, "RequestInitReturningDict", new[] { typeof(string) },
            typeof(KeyValuePair<,>).MakeGenericType(response, jsonObject));
        MethodInfo sendEvents = PatchGuard.RequireMethod(http, "SendEventsInArray",
            new[] { typeof(List<>).MakeGenericType(jsonNode) }, typeof(KeyValuePair<,>).MakeGenericType(response, jsonNode));
        MethodInfo getRequestStream = PatchGuard.RequireMethod(typeof(WebRequest), nameof(WebRequest.GetRequestStream),
            Type.EmptyTypes, typeof(System.IO.Stream));
        MethodInfo getResponse = PatchGuard.RequireMethod(typeof(WebRequest), nameof(WebRequest.GetResponse),
            Type.EmptyTypes, typeof(WebResponse));
        bool HasRequest(IReadOnlyList<CodeInstruction> code) =>
            code.Count(op => op.Calls(createRequest)) == 1 &&
            code.Count(op => op.Calls(getRequestStream)) == 1 && code.Count(op => op.Calls(getResponse)) == 1;
        HarmonyMethod Hook(string name) => new(typeof(AnalyticsExitWait), name);

        batch.Patch(PatchGuard.RequireBody(run, "RunBlocks", "Thread.Sleep"),
            postfix: Hook(nameof(SignalStoppedWorker)), transpiler: Hook(nameof(WakeWorkerForQuit)));
        batch.Patch(PatchGuard.RequireBody(onQuit, "OnQuit", "Thread.Sleep"),
            prefix: Hook(nameof(BeginQuit)), transpiler: Hook(nameof(WaitForWorker)));
        batch.Patch(PatchGuard.RequireBody(finalize, "EndSessionAndStopQueue", "Object.Finalize"),
            transpiler: Hook(nameof(PreventLateSessionEnd)));
        batch.Patch(PatchGuard.RequireBody(createRequest, "WebRequest.Create", "set_ContentLength", "set_ContentType"),
            postfix: Hook(nameof(TrackRequest)));
        batch.Patch(PatchGuard.RequireBody(requestInit, "创建并同步发送一次统计初始化请求", HasRequest),
            finalizer: Hook(nameof(ClearRequest)));
        batch.Patch(PatchGuard.RequireBody(sendEvents, "创建并同步发送一次统计事件请求", HasRequest),
            finalizer: Hook(nameof(ClearRequest)));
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

    private static IEnumerable<CodeInstruction> PreventLateSessionEnd(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        int index = code.FindIndex(op => op.Calls(_endSessionMethod));
        if (index < 1 || code[index - 1].opcode != OpCodes.Ldc_I4_0 || code.Count(op => op.Calls(_endSessionMethod)) != 1)
            throw new InvalidOperationException("未找到 GameAnalytics 终结器的会话结束调用。");

        code[index].operand = PatchGuard.RequireOwnedHook(typeof(AnalyticsExitWait), nameof(EndSessionFromFinalizer));
        return code;
    }

    private static void BeginQuit() => Volatile.Write(ref _quitting, true);

    private static void EndSessionFromFinalizer(bool endThread)
    {
        // OnQuit 已把会话结束交给工作线程。Mono 终结阶段发出的同步请求可能得不到线程池处理。
        if (!Volatile.Read(ref _quitting))
            _endSession(endThread);
    }

    private static void TrackRequest(HttpWebRequest __result)
    {
        _threadRequest = __result;
        Volatile.Write(ref _activeRequest, __result);
        if (Volatile.Read(ref _cancelRequests))
            __result.Abort();
    }

    private static void ClearRequest()
    {
        if (_threadRequest is { } request)
        {
            Interlocked.CompareExchange(ref _activeRequest, null, request);
            _threadRequest = null;
        }
    }

    // StopThread 只发出停止请求，Run 退出前还会处理剩余工作。
    private static void SignalStoppedWorker()
    {
        if (_endThread())
            Stopped.Set();
    }

    private static void WaitForStop(int timeoutMilliseconds)
    {
        var elapsed = Stopwatch.StartNew();
        WorkReady.Set();
        if (Stopped.Wait(Math.Max(0, timeoutMilliseconds - RequestCancellationReserveMilliseconds)))
            return;

        Volatile.Write(ref _cancelRequests, true);
        Volatile.Read(ref _activeRequest)?.Abort();
        int remaining = (int)Math.Max(0, timeoutMilliseconds - elapsed.ElapsedMilliseconds);
        bool stopped = Stopped.Wait(remaining);
        ExitTiming.Mark(stopped ? "GameAnalytics 已在取消退出请求后收尾" : "GameAnalytics 退出等待达到上限");
    }

    private static void WaitForWork(int timeoutMilliseconds)
    {
        if (!_endThread())
            WorkReady.WaitOne(timeoutMilliseconds);
    }
}
