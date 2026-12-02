using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Core.Blueprint;
using Game.Core.Coordinates;
using Game.Interaction.EntitiesPlacement;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BlueprintToolbarIdentity
{
    internal const string DisableArgument = "--mlj-perf-original-blueprint-toolbar-identity";
    private static WeakReference<object>? _origin;
    internal static WeakReference<object>? RequestOrigin { get; private set; }

    internal static void Install(PatchBatch batch)
    {
        Type patch = typeof(BlueprintToolbarIdentity);
        Type element = PatchGuard.RequireType("BlueprintEntryToolbarElement, Game.Hud.View.Model");
        var select = PatchGuard.RequireMethod(element, "Select", Type.EmptyTypes, typeof(void));
        PatchGuard.RequireBody(select, "BlueprintEntry", "StartBlueprintPlacement");
        batch.Patch(select, prefix: new HarmonyMethod(patch, nameof(BeginSelect)),
            finalizer: new HarmonyMethod(patch, nameof(EndSelect)));
        Type starter = PatchGuard.RequireType("BlueprintStarter, Game.Orchestration");
        MethodInfo start = PatchGuard.RequireMethod(starter, nameof(IBlueprintStarter.StartBlueprintPlacement),
            new[] { typeof(IAnnotatedBlueprint), typeof(GridRotation?) }, typeof(void));
        PatchGuard.RequireBody(start, "CreateBlueprintPlacer", "StartPlacement");
        batch.Patch(start, prefix: new HarmonyMethod(patch, nameof(RecordOrigin)) { priority = Priority.First });
        var compare = new HarmonyMethod(patch, nameof(CompareOrigin));
        foreach (var target in new[]
        {
            PatchGuard.RequireMethod(element, "get_IsActive", Type.EmptyTypes, typeof(bool)),
            PatchGuard.RequireMethod(element, "OnStateChange", new[] { typeof(IEntityPlacer) }, typeof(void)),
        })
        {
            PatchGuard.RequireBody(target, "BlueprintEntry", "CurrentBlueprintOrDefault", "Equals");
            batch.Patch(target, transpiler: compare);
        }
    }

    private static void BeginSelect(object __instance, out WeakReference<object>? __state)
    {
        __state = RequestOrigin;
        RequestOrigin = new WeakReference<object>(__instance);
    }

    private static void EndSelect(WeakReference<object>? __state) => RequestOrigin = __state;

    private static void RecordOrigin() => _origin = RequestOrigin;

    internal static void StartPrepared(IBlueprintStarter starter, IAnnotatedBlueprint blueprint, GridRotation? rotation,
        WeakReference<object>? origin)
    {
        WeakReference<object>? previous = RequestOrigin;
        RequestOrigin = origin;
        try
        {
            starter.StartBlueprintPlacement(blueprint, rotation);
        }
        finally
        {
            RequestOrigin = previous;
        }
    }

    private static IEnumerable<CodeInstruction> CompareOrigin(IEnumerable<CodeInstruction> instructions)
    {
        var body = instructions.ToList();
        MethodInfo equals = PatchGuard.RequireMethod(typeof(IEquatable<IBlueprint>), nameof(IEquatable<IBlueprint>.Equals),
            new[] { typeof(IBlueprint) }, typeof(bool));
        int call = body.FindIndex(op => op.Calls(equals));
        if (call < 0 || body.FindLastIndex(op => op.Calls(equals)) != call)
            throw new InvalidOperationException("找不到唯一的工具栏蓝图内容比较。");
        body.Insert(call, new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(body[call]).MoveBlocksFrom(body[call]));
        body[call + 1].opcode = OpCodes.Call;
        body[call + 1].operand = PatchGuard.RequireOwnedHook(typeof(BlueprintToolbarIdentity), nameof(IsOrigin));
        return body;
    }

    private static bool IsOrigin(IBlueprint entry, IBlueprint? held, object element)
    {
        if (held == null || _origin?.TryGetTarget(out var origin) != true || !ReferenceEquals(origin, element))
            return false;
        if (entry is LibraryBlueprintFile file)
            entry = file.Entry.Blueprint.Blueprint;
        return ReferenceEquals(entry, held);
    }
}
