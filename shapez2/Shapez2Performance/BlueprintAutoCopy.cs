using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Threading.Tasks;
using BepInEx.Logging;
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
    private static ManualLogSource? _log;

    internal static void Install(Harmony harmony, ManualLogSource log)
    {
        var history = AccessTools.DeclaredMethod(typeof(HUDBlueprintHistory), "OnPlacementChange")
            ?? throw new MissingMethodException(nameof(HUDBlueprintHistory), "OnPlacementChange");
        var dispose = AccessTools.DeclaredMethod(typeof(HUDBlueprintHistory), "OnDispose")
            ?? throw new MissingMethodException(nameof(HUDBlueprintHistory), "OnDispose");
        _log = log;
        harmony.Patch(history, transpiler: new HarmonyMethod(typeof(BlueprintAutoCopy), nameof(DeferExport)));
        harmony.Patch(dispose, prefix: new HarmonyMethod(typeof(BlueprintAutoCopy), nameof(Cancel)));
    }

    private static IEnumerable<CodeInstruction> DeferExport(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        var export = AccessTools.DeclaredMethod(typeof(IBlueprintExporter), nameof(IBlueprintExporter.Export));
        var clipboard = AccessTools.PropertySetter(typeof(GUIUtility), nameof(GUIUtility.systemCopyBuffer));
        int index = body.FindIndex(op => op.Calls(export));
        if (index < 0 || index + 1 >= body.Count || !body[index + 1].Calls(clipboard))
            throw new InvalidOperationException("找不到选择蓝图后自动复制的调用。");
        body[index].opcode = OpCodes.Call;
        body[index].operand = AccessTools.DeclaredMethod(typeof(BlueprintAutoCopy), nameof(Copy));
        body[index + 1].opcode = OpCodes.Nop;
        body[index + 1].operand = null;
        return body;
    }

    private static void Cancel()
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
