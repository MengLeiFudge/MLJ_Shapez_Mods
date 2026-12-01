using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static class PendingSaveOnExit
{
    internal const string DisableArgument = "--mlj-perf-original-pending-save-on-exit";
    private static SaveFileAccessor? _accessor;
    private static AccessTools.FieldRef<Task> _currentWrite = null!;
    private static Action<SaveFileAccessor> _finishWrite = null!;

    internal static void Install(Harmony harmony)
    {
        Type accessor = typeof(SaveFileAccessor);
        _currentWrite = AccessTools.StaticFieldRefAccess<Task>(AccessTools.DeclaredField(accessor, "AsynchronousOperationTask"));
        _finishWrite = AccessTools.MethodDelegate<Action<SaveFileAccessor>>(AccessTools.DeclaredMethod(accessor, "WaitForAsynchronousOperationToFinish"));
        MethodInfo write = AccessTools.DeclaredMethod(accessor, nameof(SaveFileAccessor.WriteAsynchronously))
            ?? throw new MissingMethodException(accessor.FullName, nameof(SaveFileAccessor.WriteAsynchronously));
        harmony.Patch(write, postfix: new HarmonyMethod(typeof(PendingSaveOnExit), nameof(TrackWrite)));
        Application.wantsToQuit += FinishPendingWrite;
    }

    internal static void Uninstall()
    {
        Application.wantsToQuit -= FinishPendingWrite;
        _accessor = null;
    }

    private static void TrackWrite(SaveFileAccessor __instance) => _accessor = __instance;

    private static bool FinishPendingWrite()
    {
        if (_accessor == null || _currentWrite() is not { IsCompleted: false })
            return true;

        var timer = Stopwatch.StartNew();
        _finishWrite(_accessor);
        TimingProbe.Log?.LogInfo($"[save] 退出前等待进行中的保存 {timer.Elapsed.TotalMilliseconds:F2} 毫秒。");
        return true;
    }
}
