using System;
using System.Collections.Generic;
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

    internal static void Install(PatchBatch batch)
    {
        Type accessor = typeof(SaveFileAccessor);
        MethodInfo wait = PatchGuard.RequireMethod(accessor, "WaitForAsynchronousOperationToFinish", Type.EmptyTypes, typeof(void));
        _currentWrite = AccessTools.StaticFieldRefAccess<Task>(PatchGuard.RequireField(accessor, "AsynchronousOperationTask", typeof(Task)));
        _finishWrite = AccessTools.MethodDelegate<Action<SaveFileAccessor>>(wait);
        MethodInfo write = PatchGuard.RequireMethod(accessor, nameof(SaveFileAccessor.WriteAsynchronously),
            new[] { typeof(string), typeof(IReadOnlyDictionary<string, byte[]>) }, typeof(void));
        PatchGuard.RequireBody(write, "WaitForAsynchronousOperationToFinish", "AsynchronousOperationTask", "StartNew");
        batch.Patch(write, postfix: new HarmonyMethod(typeof(PendingSaveOnExit), nameof(TrackWrite)));
        batch.OnCommit(() => Application.wantsToQuit += FinishPendingWrite, Uninstall);
    }

    internal static void Uninstall()
    {
        try
        {
            FinishPendingWrite();
        }
        catch (AggregateException error)
        {
            TimingProbe.Log?.LogError($"[save] 卸载前等待保存失败。{error}");
        }
        finally
        {
            Application.wantsToQuit -= FinishPendingWrite;
            _accessor = null;
        }
    }

    private static void TrackWrite(SaveFileAccessor __instance) => _accessor = __instance;

    private static bool FinishPendingWrite()
    {
        if (_accessor == null || _currentWrite() is not { IsCompleted: false })
            return true;

        var timer = Stopwatch.StartNew();
        _finishWrite(_accessor);
        TimingProbe.Log?.LogInfo($"[save] 等待进行中的保存 {timer.Elapsed.TotalMilliseconds:F2} 毫秒。");
        return true;
    }
}
