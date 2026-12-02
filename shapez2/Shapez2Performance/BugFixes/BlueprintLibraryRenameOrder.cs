using System.Collections.Generic;
using System.Reflection;
using Core.Events;
using HarmonyLib;

namespace Shapez2Performance;

internal static class BlueprintLibraryRenameOrder
{
    internal const string DisableArgument = "--mlj-perf-original-blueprint-rename-order";

    private static readonly AccessTools.FieldRef<BlueprintLibraryFolder, List<IBlueprintLibraryEntry>> Children =
        AccessTools.FieldRefAccess<BlueprintLibraryFolder, List<IBlueprintLibraryEntry>>(
            PatchGuard.RequireField(typeof(BlueprintLibraryFolder), "_Children", typeof(List<IBlueprintLibraryEntry>)));
    private static readonly AccessTools.FieldRef<BlueprintLibraryFolder, MultiRegisterEvent> ChildListChanged =
        AccessTools.FieldRefAccess<BlueprintLibraryFolder, MultiRegisterEvent>(
            PatchGuard.RequireField(typeof(BlueprintLibraryFolder), "_ChildListChanged", typeof(MultiRegisterEvent)));

    internal static void Install(PatchBatch batch)
    {
        MethodInfo rename = PatchGuard.RequireMethod(typeof(BlueprintLibrary), "TryRenameEntry",
            new[] { typeof(IBlueprintLibraryEntry), typeof(string) }, typeof(bool));
        batch.Patch(PatchGuard.RequireBody(rename, "HandleRenameInternalRecursive", "RefreshToolbarIfEntryIsContained"),
            postfix: new HarmonyMethod(typeof(BlueprintLibraryRenameOrder), nameof(ReorderParent)));
    }

    private static void ReorderParent(BlueprintLibrary __instance, IBlueprintLibraryEntry __0, ref bool __result)
    {
        if (!__result || __instance.RootEntry is not { } root || !root.TryFindParentFolder(__0, out var folder))
            return;
        Children(folder).Sort();
        ChildListChanged(folder).Invoke();
    }
}
