using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading.Tasks;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Exporter;
using Game.HUD.BlueprintPlacement;
using HarmonyLib;
using UnityEngine;

namespace Shapez2Performance;

internal static class BlueprintAutoCopy
{
    private const int BackgroundBuildingCount = 10000;
    private static Task<string>? _working;
    private static Request? _current;
    private static Request? _queued;
    private static PerformanceLog? _log;

    internal static void Install(PatchBatch batch, PerformanceLog log)
    {
        MethodInfo history = PatchGuard.RequireMethod(typeof(HUDBlueprintHistory), "OnPlacementChange",
            new[] { typeof(IEntityPlacer) }, typeof(void));
        PatchGuard.RequireBody(history,  "CurrentBlueprintOrDefault", nameof(IBlueprintExporter.Export), "set_systemCopyBuffer");
        MethodInfo dispose = PatchGuard.RequireMethod(typeof(HUDBlueprintHistory), "OnDispose", Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(dispose, "get_OnStartPlacement", "RequestStartPastedBlueprintPlacement");
        batch.Patch(history, transpiler: new HarmonyMethod(typeof(BlueprintAutoCopy), nameof(DeferExport)));
        batch.Patch(dispose, prefix: new HarmonyMethod(typeof(BlueprintAutoCopy), nameof(Cancel)));

        _log = log;
    }

    private static IEnumerable<CodeInstruction> DeferExport(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var export = PatchGuard.RequireMethod(typeof(IBlueprintExporter), nameof(IBlueprintExporter.Export), new[] { typeof(IAnnotatedBlueprint) }, typeof(string));
        var clipboard = PatchGuard.RequireMethod(typeof(GUIUtility), "set_systemCopyBuffer", new[] { typeof(string) }, typeof(void));
        int index = body.FindIndex(op => op.Calls(export));
        if (index < 0 || index + 1 >= body.Count || !body[index + 1].Calls(clipboard))
            throw new InvalidOperationException("找不到选择蓝图后自动复制的调用。");
        body[index].opcode = OpCodes.Call;
        body[index].operand = PatchGuard.RequireOwnedHook(typeof(BlueprintAutoCopy), nameof(Copy));
        body[index + 1].opcode = OpCodes.Nop;
        body[index + 1].operand = null;
        return body;
    }

    internal static void Cancel()
    {
        _queued = null;
        _current = null;
    }

    private static void Copy(IBlueprintExporter exporter, IAnnotatedBlueprint blueprint)
    {
        Cancel();
        int count = blueprint switch
        {
            AnnotatedIslandBlueprint islands => islands.IslandBlueprint.BuildingCount,
            AnnotatedBuildingBlueprint buildings => buildings.BuildingBlueprint.Entries.Length,
            _ => 0,
        };
        if (count < BackgroundBuildingCount || exporter.GetType() != typeof(BlueprintExporter))
        {
            GUIUtility.systemCopyBuffer = exporter.Export(blueprint);
            return;
        }
        _queued = new Request(exporter, blueprint, GUIUtility.systemCopyBuffer);
        StartQueued();
    }

    private static void StartQueued()
    {
        if (_working != null || _queued is not { } request)
            return;
        _queued = null;
        _current = request;
        _working = Task.Run(() => request.Exporter.Export(request.Blueprint));
    }

    internal static void Update()
    {
        if (_working is not { IsCompleted: true } completed)
            return;
        try
        {
            string result = completed.GetAwaiter().GetResult();
            if (_current is { } request && GUIUtility.systemCopyBuffer == request.PreviousClipboard)
                GUIUtility.systemCopyBuffer = result;
        }
        catch (Exception e)
        {
            _log?.LogWarning($"[blueprint preview] 自动复制蓝图失败。{e.GetBaseException().Message}");
        }
        finally
        {
            _working = null;
            _current = null;
            StartQueued();
        }
    }

    private sealed class Request
    {
        internal readonly IBlueprintExporter Exporter;
        internal readonly IAnnotatedBlueprint Blueprint;
        internal readonly string PreviousClipboard;

        internal Request(IBlueprintExporter exporter, IAnnotatedBlueprint blueprint, string previousClipboard)
        {
            Exporter = exporter;
            Blueprint = blueprint;
            PreviousClipboard = previousClipboard;
        }
    }
}
