using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading.Tasks;
using Core.Localization;
using Core.Logging;
using HarmonyLib;

namespace Shapez2Performance;

internal static class AsyncAutosaveCompletion
{
    internal const string DisableArgument = "--mlj-perf-original-async-autosave-completion";

    private static readonly Queue<Save> Waiting = new();
    [ThreadStatic] private static Save? _scheduling;
    [ThreadStatic] private static Save? _writing;
    [ThreadStatic] private static HUDAutosave? _autosave;
    private static Func<HUDPart, HUDEvents> _events = null!;
    private static MethodInfo _cleanup = null!;
    private static MethodInfo _startTask = null!;
    private static MethodInfo _safeWrite = null!;
    private static MethodInfo _request = null!;
    private static MethodInfo _writeAsync = null!;

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(AsyncAutosaveCompletion);
        MethodInfo save = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(GameSessionOrchestrator), "TrySaveCurrent",
            new[] { typeof(bool) }, typeof(bool)), "WriteAsynchronously", "WriteSynchronously", "CleanupOldSavegameBackups");
        MethodInfo write = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(SaveFileAccessor), nameof(SaveFileAccessor.WriteAsynchronously),
            new[] { typeof(string), typeof(IReadOnlyDictionary<string, byte[]>) }, typeof(void)), "WaitForAsynchronousOperationToFinish", "StartNew", "AsynchronousOperationTask");
        MethodInfo sequence = PatchGuard.RequireBody(PatchGuard.RequireMethod(typeof(HUDAutosave), "StartSaveSequence", Type.EmptyTypes, typeof(void)),
            "AppendCallback", "AutosaveSequence");
        _request = PatchGuard.RequireMethod(typeof(IGameSessionSaver), nameof(IGameSessionSaver.TrySaveCurrentAsync), Type.EmptyTypes, typeof(bool));
        _cleanup = PatchGuard.RequireMethod(typeof(SavegameManager), nameof(SavegameManager.CleanupOldSavegameBackups), new[] { typeof(string), typeof(int) }, typeof(void));
        _startTask = PatchGuard.RequireMethod(typeof(TaskFactory), nameof(TaskFactory.StartNew), new[] { typeof(Action) }, typeof(Task));
        _safeWrite = PatchGuard.RequireMethod(typeof(SafeFileWrite), nameof(SafeFileWrite.Write), new[] { typeof(string), typeof(string), typeof(Action<FileStream>) }, typeof(void));
        _events = AccessTools.MethodDelegate<Func<HUDPart, HUDEvents>>(PatchGuard.RequireMethod(typeof(HUDPart), "get_Events", Type.EmptyTypes, typeof(HUDEvents)));
        PatchGuard.RequireField(typeof(GameSessionOrchestrator), "Logger", typeof(ILogger));
        _writeAsync = write;
        MethodInfo worker = FindCallback(write, _safeWrite);
        MethodInfo trigger = FindCallback(sequence, _request);
        PatchGuard.RequireField(trigger.DeclaringType!, "<>4__this", typeof(HUDAutosave));

        batch.Patch(save, prefix: new HarmonyMethod(patch, nameof(BeginSave)), transpiler: new HarmonyMethod(patch, nameof(RewriteCleanup)),
            finalizer: new HarmonyMethod(patch, nameof(EndSave)));
        batch.Patch(write, transpiler: new HarmonyMethod(patch, nameof(RewriteTaskStart)));
        batch.Patch(worker, transpiler: new HarmonyMethod(patch, nameof(RewriteSafeWrite)));
        batch.Patch(trigger, transpiler: new HarmonyMethod(patch, nameof(RewriteTrigger)));
    }

    private static MethodInfo FindCallback(MethodInfo parent, MethodInfo call)
    {
        MethodInfo callback = PatchProcessor.GetOriginalInstructions(parent)
            .Where(op => op.opcode == OpCodes.Ldftn && op.operand is MethodInfo)
            .Select(op => (MethodInfo)op.operand)
            .Where(method => method.DeclaringType == parent.DeclaringType || method.DeclaringType?.DeclaringType == parent.DeclaringType)
            .Single(method => PatchProcessor.GetOriginalInstructions(method).Any(op => op.Calls(call)));
        PatchGuard.RequireMethod(callback.DeclaringType!, callback.Name, Type.EmptyTypes, typeof(void));
        return PatchGuard.RequireBody(callback, call.Name, body => body.Count(op => op.Calls(call)) == 1);
    }

    private static void BeginSave(bool __0, ILogger ___Logger, out Save? __state)
    {
        __state = _scheduling;
        _scheduling = __0 ? new Save(_autosave, ___Logger) : null;
    }

    private static void EndSave(Save? __state)
    {
        Save? save = _scheduling;
        _scheduling = __state;
        if (save?.Work != null)
            Waiting.Enqueue(save);
    }

    private static bool Request(IGameSessionSaver saver, HUDAutosave autosave)
    {
        var previous = _autosave;
        _autosave = autosave;
        try
        {
            if (!saver.TrySaveCurrentAsync())
                throw new InvalidOperationException("TrySaveCurrentAsync returned false");
            return true;
        }
        finally { _autosave = previous; }
    }

    private static Task StartTask(TaskFactory factory, Action original)
    {
        if (_scheduling is not { } save)
            return factory.StartNew(original);
        // 原版后台任务继续记录写盘异常。只有写入最终路径并返回后才标记成功。
        save.Work = factory.StartNew(() =>
        {
            Save? previous = _writing;
            _writing = save;
            try { original(); }
            finally { _writing = previous; }
        });
        return save.Work;
    }

    private static void WriteAsync(SaveFileAccessor accessor, string filename, IReadOnlyDictionary<string, byte[]> contents)
    {
        accessor.WriteAsynchronously(filename, contents);
        if (_scheduling is { Work: null })
            throw new InvalidOperationException("The asynchronous save did not start a write task.");
    }

    private static void Write(string filename, string directory, Action<FileStream> writer)
    {
        SafeFileWrite.Write(filename, directory, writer);
        if (_writing is { } save)
            save.Written = true;
    }

    private static void DeferCleanup(SavegameManager manager, string uid, int keepAmount)
    {
        if (_scheduling is not { } save)
        {
            manager.CleanupOldSavegameBackups(uid, keepAmount);
            return;
        }
        save.Manager = manager;
        save.Uid = uid;
        save.KeepAmount = keepAmount;
    }

    internal static void Update()
    {
        while (Waiting.TryPeek(out var save) && save.Work!.IsCompleted)
        {
            Waiting.Dequeue();
            if (save.Written && save.Work.Status == TaskStatus.RanToCompletion)
            {
                try { save.Manager?.CleanupOldSavegameBackups(save.Uid!, save.KeepAmount); }
                catch (Exception error) { save.Logger.Warning?.Log("Failed to cleanup after save: " + error); }
                continue;
            }
            if (save.Work.Exception is { } fault)
                save.Logger.Exception?.LogException(fault);
            if (save.Autosave != null && save.Autosave.isActiveAndEnabled)
                _events(save.Autosave).ShowNotification.Invoke(new HUDNotificationData(HUDNotificationType.Error, "pause-menu.notification-save-failed".T()));
        }
    }

    private static IEnumerable<CodeInstruction> RewriteCleanup(IEnumerable<CodeInstruction> input) =>
        Rewrite(Rewrite(input, _writeAsync, nameof(WriteAsync)), _cleanup, nameof(DeferCleanup));
    private static IEnumerable<CodeInstruction> RewriteTaskStart(IEnumerable<CodeInstruction> input) => Rewrite(input, _startTask, nameof(StartTask));
    private static IEnumerable<CodeInstruction> RewriteSafeWrite(IEnumerable<CodeInstruction> input) => Rewrite(input, _safeWrite, nameof(Write));
    private static IEnumerable<CodeInstruction> RewriteTrigger(IEnumerable<CodeInstruction> input, MethodBase original) =>
        Rewrite(input, _request, nameof(Request), PatchGuard.RequireField(original.DeclaringType!, "<>4__this", typeof(HUDAutosave)));

    private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> input, MethodInfo call, string hook, FieldInfo? hud = null)
    {
        var body = input.ToList();
        int at = body.FindIndex(op => op.Calls(call));
        if (at < 0 || body.FindLastIndex(op => op.Calls(call)) != at)
            throw new InvalidOperationException("自动保存调用位置已改变。" + call.Name);
        body[at].opcode = OpCodes.Call;
        body[at].operand = PatchGuard.RequireOwnedHook(typeof(AsyncAutosaveCompletion), hook);
        if (hud != null)
        {
            var load = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(body[at]).MoveBlocksFrom(body[at]);
            body.InsertRange(at, new[] { load, new CodeInstruction(OpCodes.Ldfld, hud) });
        }
        return body;
    }

    private sealed class Save
    {
        internal readonly HUDAutosave? Autosave;
        internal readonly ILogger Logger;
        internal Task? Work;
        internal bool Written;
        internal SavegameManager? Manager;
        internal string? Uid;
        internal int KeepAmount;

        internal Save(HUDAutosave? autosave, ILogger logger)
        {
            Autosave = autosave;
            Logger = logger;
        }
    }
}
