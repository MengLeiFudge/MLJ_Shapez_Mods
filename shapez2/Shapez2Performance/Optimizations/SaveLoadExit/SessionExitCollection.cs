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
    private const string ListenerType = "Game.Orchestration.EngineShutdownCallback+ShutdownCallbackListenerBehavior, Game.Orchestration";

    [ThreadStatic] private static bool _quitting;

    internal static void Install(PatchBatch batch, bool skipCollect)
    {
        MethodInfo dispose = PatchGuard.RequireMethod(typeof(GameSessionOrchestrator), nameof(GameSessionOrchestrator.Dispose),
            Type.EmptyTypes, typeof(void));
        batch.Patch(PatchGuard.RequireBody(dispose, "Collect", "ReleaseInstance"),
            transpiler: new HarmonyMethod(typeof(SessionExitCollection), nameof(ReplaceCollect)));
        if (skipCollect)
        {
            Type listener = PatchGuard.RequireType(ListenerType);
            MethodInfo onQuit = PatchGuard.RequireMethod(listener, "OnApplicationQuit", Type.EmptyTypes, typeof(void));
            batch.Patch(PatchGuard.RequireBody(onQuit, "OnQuitApplication"),
                prefix: new HarmonyMethod(typeof(SessionExitCollection), nameof(BeginQuit)),
                finalizer: new HarmonyMethod(typeof(SessionExitCollection), nameof(EndQuit)));
        }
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
        MethodInfo collect = PatchGuard.RequireMethod(typeof(GC), nameof(GC.Collect), Type.EmptyTypes, typeof(void));
        if (code.Count < 2 || !code[^2].Calls(collect) || code[^1].opcode != OpCodes.Ret)
            throw new InvalidOperationException("未找到会话清理末尾的 GC.Collect 调用。");

        code[^2].operand = PatchGuard.RequireOwnedHook(typeof(SessionExitCollection), nameof(CollectAfterDispose));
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
