using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Orchestration;
using HarmonyLib;

namespace Shapez2Performance;

internal static class SessionExitCollection
{
    internal const string OriginalArgument = "--mlj-perf-original-exit-gc";

    [ThreadStatic] private static bool _quitting;

    internal static void Install(Harmony harmony, bool skipCollect)
    {
        MethodInfo dispose = AccessTools.DeclaredMethod(typeof(GameSessionOrchestrator), nameof(GameSessionOrchestrator.Dispose), Type.EmptyTypes)
            ?? throw new MissingMethodException(nameof(GameSessionOrchestrator), nameof(GameSessionOrchestrator.Dispose));
        harmony.Patch(dispose, transpiler: new HarmonyMethod(typeof(SessionExitCollection), nameof(ReplaceCollect)));
        if (!skipCollect)
            return;

        Type listener = AccessTools.Inner(typeof(EngineShutdownCallback), "ShutdownCallbackListenerBehavior")
            ?? throw new TypeLoadException("EngineShutdownCallback.ShutdownCallbackListenerBehavior");
        MethodInfo onQuit = AccessTools.DeclaredMethod(listener, "OnApplicationQuit", Type.EmptyTypes)
            ?? throw new MissingMethodException(listener.FullName, "OnApplicationQuit");
        harmony.Patch(onQuit, prefix: new HarmonyMethod(typeof(SessionExitCollection), nameof(BeginQuit)),
            finalizer: new HarmonyMethod(typeof(SessionExitCollection), nameof(EndQuit)));
    }

    private static void BeginQuit(out bool __state)
    {
        __state = _quitting;
        _quitting = true;
    }

    private static void EndQuit(bool __state) => _quitting = __state;

    private static IEnumerable<CodeInstruction> ReplaceCollect(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var collect = AccessTools.DeclaredMethod(typeof(GC), nameof(GC.Collect), Type.EmptyTypes);
        if (code.Count < 2 || !code[^2].Calls(collect) || code[^1].opcode != OpCodes.Ret)
            throw new InvalidOperationException("未找到会话清理末尾的 GC.Collect 调用。");

        code[^2].operand = AccessTools.DeclaredMethod(typeof(SessionExitCollection), nameof(CollectAfterDispose));
        return code;
    }

    private static void CollectAfterDispose()
    {
        // 返回主菜单和切换存档也调用 Dispose，只有 Unity 的退出回调内才省略强制回收。
        if (_quitting)
            return;

        TimingProbe.Sample sample = TimingProbe.StartStage(Stage.DisposeSessionGc);
        try
        {
            GC.Collect();
        }
        finally
        {
            TimingProbe.Finish(sample, null);
        }
    }
}
