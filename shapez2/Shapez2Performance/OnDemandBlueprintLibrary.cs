using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using Core.Events;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Importer;
using Game.Core.Coordinates;
using HarmonyLib;

namespace Shapez2Performance;

internal static class OnDemandBlueprintLibrary
{
    internal const string DisableArgument = "--mlj-perf-original-blueprint-library";
    private const int MaxDepth = 3;
    private static readonly ConditionalWeakTable<BlueprintLibraryFolder, Folder> Folders = new();
    private static readonly ConditionalWeakTable<IEnumerable<IBlueprintLibraryEntry>, Folder> ChildLists = new();
    private static readonly ConditionalWeakTable<GroupToolbarElement, ToolbarFolder> ToolbarFolders = new();
    private static readonly AccessTools.FieldRef<BlueprintLibraryFolder, List<IBlueprintLibraryEntry>> Children =
        AccessTools.FieldRefAccess<BlueprintLibraryFolder, List<IBlueprintLibraryEntry>>("_Children");
    private static readonly AccessTools.FieldRef<BlueprintLibraryEntryBase, MultiRegisterEvent> FolderMetadataChanged =
        AccessTools.FieldRefAccess<BlueprintLibraryEntryBase, MultiRegisterEvent>("_MetadataChanged");
    private static readonly AccessTools.FieldRef<BlueprintLibrary, IBlueprintImporter> Importer =
        AccessTools.FieldRefAccess<BlueprintLibrary, IBlueprintImporter>("BlueprintImporter");
    private static readonly AccessTools.FieldRef<BlueprintLibraryEntry, int> EntryVersion =
        AccessTools.FieldRefAccess<BlueprintLibraryEntry, int>("<Version>k__BackingField");
    private static Action<BlueprintLibrary, BlueprintLibraryFolder> _setRoot = null!;
    private static Action<BlueprintLibrary> _restoreToolbar = null!;
    private static Action<HUDBlueprintLibrary> _rerender = null!;
    private static Action<BlueprintsToolbarBuilder, IParentToolbarElement, IEnumerable<IBlueprintLibraryEntry>, bool, bool> _buildToolbar = null!;
    private static ManualLogSource _log = null!;

    internal static void Install(Harmony harmony, ManualLogSource log)
    {
        _log = log;
        Type library = typeof(BlueprintLibrary);
        Type hud = typeof(HUDBlueprintLibrary);
        MethodInfo toolbar = Method(typeof(BlueprintsToolbarBuilder), "BuildSlotsForBlueprintEntry");
        _setRoot = AccessTools.MethodDelegate<Action<BlueprintLibrary, BlueprintLibraryFolder>>(Method(library, "set_RootEntry"));
        _restoreToolbar = AccessTools.MethodDelegate<Action<BlueprintLibrary>>(Method(library, "DeserializeBlueprintToolbarUnsafe"));
        _rerender = AccessTools.MethodDelegate<Action<HUDBlueprintLibrary>>(Method(hud, "Rerender"));
        _buildToolbar = AccessTools.MethodDelegate<Action<BlueprintsToolbarBuilder, IParentToolbarElement, IEnumerable<IBlueprintLibraryEntry>, bool, bool>>(toolbar);
        var patches = new[]
        {
            (Method(hud, "Run"), nameof(Initialize)),
            (Method(hud, "Show"), nameof(Open)),
            (Method(hud, "Hide"), nameof(CancelPendingPlacement)),
            (Method(library, "Dispose"), nameof(CancelPendingPlacement)),
            (Method(typeof(EntityPlacementRunner), "StopCurrentPlacement"), nameof(CancelPendingPlacement)),
            (AccessTools.DeclaredMethod(typeof(EntityPlacementRunner), nameof(EntityPlacementRunner.StartPlacement),
                new[] { typeof(IEntityPlacer), typeof(bool), typeof(GridRotation) })
                ?? throw new MissingMethodException(nameof(EntityPlacementRunner.StartPlacement)), nameof(CancelPendingPlacement)),
            (Method(typeof(EntityPlacementRunner), "Update"), nameof(CancelOnEscape)),
            (Method(hud, "Rerender"), nameof(MarkRendered)),
            (Method(hud, "OnBlueprintAddToLibraryRequest"), nameof(Open)),
            (Method(hud, "RequestDelete"), nameof(PrepareDelete)),
            (Method(hud, "RequestEdit"), nameof(PrepareEdit)),
            (Method(library, "TryScanDirectory"), nameof(ScanRoot)),
            (Method(library, "TryFindEntryByRelativePath"), nameof(FindShortcut)),
            (Method(library, "TrySaveEntry"), nameof(PrepareSave)),
            (Method(library, "TryMoveEntry"), nameof(PrepareMove)),
            (Method(typeof(HUDBlueprintLibraryFolderNavigator), "set_Folder"), nameof(OpenFolder)),
            (Method(typeof(HUDEditBlueprintLibraryEntryDialog), "UpdateFolderDropdown"), nameof(IndexForEditDialog)),
            (Method(typeof(HUDEditBlueprintLibraryEntryDialog), "HandleSaveAs"), nameof(IndexForEditDialog)),
            (Method(typeof(BlueprintLibraryEntry), "get_BlueprintIcon"), nameof(ReadIcon)),
            (toolbar, nameof(DeferToolbarFolder)),
            (Method(typeof(GroupToolbarElement), "get_IsUnlocked"), nameof(AllowToolbarFolderSelection)),
            (Method(typeof(GroupToolbarElement), "Select"), nameof(OpenToolbarFolder)),
            (Method(AccessTools.TypeByName("BlueprintStarter") ?? throw new TypeLoadException("BlueprintStarter"), "StartBlueprintPlacement"), nameof(SelectBlueprint)),
        };
        MethodInfo navEntry = Method(typeof(HUDBlueprintLibraryNavEntry), "RebuildView");
        MethodInfo folderIcon = Method(typeof(OnDemandBlueprintLibrary), nameof(ShowUnlistedFolderIcon));
        int installed = 0;
        try
        {
            foreach (var (target, prefix) in patches)
            {
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(OnDemandBlueprintLibrary), prefix));
                installed++;
            }
            harmony.Patch(navEntry, postfix: new HarmonyMethod(folderIcon));
        }
        catch
        {
            for (int i = 0; i < installed; i++)
                harmony.Unpatch(patches[i].Item1, Method(typeof(OnDemandBlueprintLibrary), patches[i].Item2));
            throw;
        }
        log.LogInfo("[blueprint library] 已启用按需读取。");
    }

    private static MethodInfo Method(Type type, string name) => AccessTools.DeclaredMethod(type, name)
        ?? throw new MissingMethodException(type.FullName, name);

    internal static void CheckInGame(string relativePath)
    {
        var hud = UnityEngine.Object.FindFirstObjectByType<HUDBlueprintLibrary>(UnityEngine.FindObjectsInactive.Include);
        var library = Traverse.Create(hud).Field("BlueprintLibrary").GetValue<IBlueprintLibrary>();
        if (library.RootEntry is not { } root || !Folders.TryGetValue(root, out var folder) || folder.Listed)
            throw new InvalidOperationException("进入世界时蓝图库目录应当尚未读取。");

        var timer = Stopwatch.StartNew();
        Method(typeof(HUDBlueprintLibrary), "Show").Invoke(hud, null);
        _log.LogInfo($"[blueprint library] 打开库并生成根目录界面，用时 {timer.Elapsed.TotalMilliseconds:F2} 毫秒。");
        if (!folder.Listed || root.Children.Count == 0)
            throw new InvalidOperationException("打开蓝图库后应列出根目录中的条目。");
        var navigators = Traverse.Create(hud).Field("UIFolderNavigators").GetValue<HUDBlueprintLibraryFolderNavigator[]>();
        BlueprintLibraryFolder current = root;
        string[] parts = relativePath.Split(new[] { '/', '\\' });
        for (int i = 0; i < parts.Length - 1; i++)
        {
            current = current.Children.OfType<BlueprintLibraryFolder>().First(item => item.Filename == parts[i]);
            navigators[i + 1].Folder = current;
        }
        var entry = current.Children.OfType<BlueprintLibraryEntry>().First(item => item.Filename == parts[parts.Length - 1]);
        if (entry.Blueprint is not LibraryBlueprintFile)
            throw new InvalidOperationException("打开目录后应当尚未解析蓝图。");
        var icon = entry.BlueprintIcon;
        bool hasSeparateIcon = entry.Version >= 5;
        MethodInfo select = AccessTools.DeclaredMethod(typeof(HUDBlueprintLibrary), "SelectBlueprint", new[] { typeof(BlueprintLibraryEntry) });
        select.Invoke(hud, new object[] { entry });
        if (entry.Blueprint is LibraryBlueprintFile || (hasSeparateIcon && !icon.Equals(entry.BlueprintIcon)))
            throw new InvalidOperationException("选中蓝图后应导入内容并保留列表图标。");
        _log.LogInfo($"[blueprint library] 游戏内验证通过。进档未扫描，点选后导入一项。文件版本 {entry.Version}。");

        if (!library.Shortcuts.OfType<BlueprintLibraryFolder>().Any(item => item.Filename == parts[0]))
            return;
        Type toolbarType = AccessTools.TypeByName("HUDToolbarView") ?? throw new TypeLoadException("HUDToolbarView");
        var toolbarView = UnityEngine.Object.FindFirstObjectByType(toolbarType, UnityEngine.FindObjectsInactive.Include);
        var toolbar = Traverse.Create(toolbarView).Field("Toolbar").GetValue<IToolbar>();
        var category = toolbar.RootElement.GetChildren().OfType<BlueprintCategoryToolbarElement>().Single();
        var group = category.GetChildren().OfType<GroupToolbarElement>().First(item =>
            ToolbarFolders.TryGetValue(item, out var slot) && slot.Folder.Entry.Filename == parts[0]);
        Method(toolbarType, "Select").Invoke(toolbarView, new object[] { category });
        Method(toolbarType, "Select").Invoke(toolbarView, new object[] { group });
        if (group.GetChildren().Count == 0 || ToolbarFolders.TryGetValue(group, out _))
            throw new InvalidOperationException("点选快捷栏文件夹后应当列出其中的蓝图。");
        _log.LogInfo("[blueprint library] 快捷栏按需展开验证通过。");
    }

    private static bool Initialize(IBlueprintLibrary ___BlueprintLibrary)
    {
        if (___BlueprintLibrary is not BlueprintLibrary library)
            return true;
#pragma warning disable CS0618
        string path = GameEnvironmentManager.BlueprintLibraryPath;
#pragma warning restore CS0618
        try
        {
            Directory.CreateDirectory(path);
            _setRoot(library, new Folder(path, 0, Importer(library)).Entry);
            _restoreToolbar(library);
        }
        catch (Exception e)
        {
            _log.LogWarning($"[blueprint library] 无法初始化蓝图库或快捷栏。{e.GetBaseException().Message}");
            if (library.RootEntry == null)
                _setRoot(library, new BlueprintLibraryFolder("", path, Array.Empty<IBlueprintLibraryEntry>()));
        }
        return false;
    }

    private static void Open(HUDBlueprintLibrary __instance, IBlueprintLibrary ___BlueprintLibrary)
    {
        if (___BlueprintLibrary.RootEntry is { } root && Folders.TryGetValue(root, out var folder) && !folder.Rendered)
            _rerender(__instance);
    }

    private static void MarkRendered(IBlueprintLibrary ___BlueprintLibrary)
    {
        if (___BlueprintLibrary.RootEntry is { } root && Folders.TryGetValue(root, out var folder))
        {
            folder.List();
            folder.Rendered = true;
        }
    }

    private static bool ScanRoot(string __0, int __1, BlueprintLibrary __instance, ref BlueprintLibraryFolder __2, ref bool __result)
    {
        var folder = new Folder(__0, __1, Importer(__instance));
        folder.List();
        __2 = folder.Entry;
        __result = true;
        return false;
    }

    private static bool FindShortcut(BlueprintLibraryFolder __0, string __1, ref IBlueprintLibraryEntry? __2, ref bool __result)
    {
        if (!Folders.TryGetValue(__0, out var folder))
            return true;
        string[] parts = __1.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar });
        __2 = folder.Find(parts, 0);
        __result = __2 != null;
        return false;
    }

    private static void OpenFolder(BlueprintLibraryFolder? __0)
    {
        if (__0 != null && Folders.TryGetValue(__0, out var folder))
            folder.List();
    }

    private static void ShowUnlistedFolderIcon(IBlueprintLibraryEntry ____Entry,
        UnityEngine.UI.Image ___UIFolderIcon, UnityEngine.Sprite ___UISpriteFolder)
    {
        if (____Entry is BlueprintLibraryFolder folder && Folders.TryGetValue(folder, out var pending) && !pending.Listed)
            ___UIFolderIcon.sprite = ___UISpriteFolder;
    }

    private static bool PrepareDelete(IBlueprintLibraryEntry __0, IUISoundPlayer ___UISoundPlayer)
    {
        if (__0 is not BlueprintLibraryFolder folder || !Folders.TryGetValue(folder, out var pending) || pending.List())
            return true;
        ___UISoundPlayer.PlayError();
        return false;
    }

    private static void IndexForEditDialog(IBlueprintLibrary ___BlueprintLibrary)
    {
        if (Folders.TryGetValue(___BlueprintLibrary.RootEntry, out var folder))
            folder.ListTree();
    }

    private static bool PrepareEdit(IBlueprintLibraryEntry __0, IUISoundPlayer ___UISoundPlayer)
    {
        if (__0 is not BlueprintLibraryEntry { Blueprint: LibraryBlueprintFile file } || file.Load() != null)
            return true;
        ___UISoundPlayer.PlayError();
        return false;
    }

    private static void PrepareSave(BlueprintLibraryFolder __2) => OpenFolder(__2);

    private static bool PrepareMove(IBlueprintLibraryEntry __0, BlueprintLibraryFolder __1)
    {
        OpenFolder(__1);
        return __0 is not BlueprintLibraryEntry { Blueprint: LibraryBlueprintFile file } || file.Load() != null;
    }

    private static void ReadIcon(BlueprintLibraryEntry __instance, IAnnotatedBlueprint ____Blueprint, ref BlueprintIcon ____BlueprintIcon)
    {
        if (____Blueprint is LibraryBlueprintFile file)
            file.ReadHeader(ref ____BlueprintIcon, ref EntryVersion(__instance));
    }

    private static void CancelPendingPlacement() => BlueprintSelectionLoad.Cancel();

    private static void CancelOnEscape(InputDownstreamContext __0)
    {
        if (BlueprintSelectionLoad.IsPending && (__0.IsActivated("global.cancel") || __0.IsActivated("building-placement.cancel-placement")))
            BlueprintSelectionLoad.Cancel();
    }

    private static bool SelectBlueprint(IBlueprintStarter __instance, ref IAnnotatedBlueprint __0, GridRotation? __1)
    {
        BlueprintSelectionLoad.Cancel();
        if (__0 is not LibraryBlueprintFile file)
            return true;
        if (file.ShouldPrepareInBackground())
        {
            __instance.StopBlueprintPlacement();
            BlueprintSelectionLoad.RequestPreview(file, __instance, __1, _log);
            return false;
        }
        if (file.Load() is not { } blueprint)
            return false;
        __0 = blueprint;
        return true;
    }

    private static bool DeferToolbarFolder(BlueprintsToolbarBuilder __instance, IParentToolbarElement __0,
        IEnumerable<IBlueprintLibraryEntry> __1, bool __2, bool __3)
    {
        if (__0 is not GroupToolbarElement group || !ChildLists.TryGetValue(__1, out var folder) || folder.Listed)
            return true;
        ToolbarFolders.Add(group, new ToolbarFolder(__instance, folder, __2, __3));
        return false;
    }

    private static bool AllowToolbarFolderSelection(GroupToolbarElement __instance, ref bool __result)
    {
        if (!ToolbarFolders.TryGetValue(__instance, out _))
            return true;
        __result = true;
        return false;
    }

    private static bool OpenToolbarFolder(GroupToolbarElement __instance)
    {
        if (!ToolbarFolders.TryGetValue(__instance, out var slot))
            return true;
        ToolbarFolders.Remove(__instance);
        slot.Folder.List();
        _buildToolbar(slot.Builder, __instance, slot.Folder.Entry.Children, slot.AssignIndices, slot.IgnoreEmpty);
        IToolbarElement node = __instance;
        while (node.TryGetParent(out var parent))
        {
            if (parent is BlueprintCategoryToolbarElement category)
            {
                category.OnChangeStructure();
                break;
            }
            node = parent;
        }
        return __instance.GetChildren().Count != 0;
    }

    private sealed class ToolbarFolder
    {
        internal readonly BlueprintsToolbarBuilder Builder;
        internal readonly Folder Folder;
        internal readonly bool AssignIndices;
        internal readonly bool IgnoreEmpty;

        internal ToolbarFolder(BlueprintsToolbarBuilder builder, Folder folder, bool assignIndices, bool ignoreEmpty)
        {
            Builder = builder;
            Folder = folder;
            AssignIndices = assignIndices;
            IgnoreEmpty = ignoreEmpty;
        }
    }

    private sealed class Folder
    {
        internal BlueprintLibraryFolder Entry { get; }
        internal bool Listed { get; private set; }
        internal bool Rendered { get; set; }
        private readonly int _depth;
        private readonly IBlueprintImporter _importer;

        internal Folder(string path, int depth, IBlueprintImporter importer)
        {
            _depth = depth;
            _importer = importer;
            Entry = new BlueprintLibraryFolder(Path.GetFileName(path), path, Array.Empty<IBlueprintLibraryEntry>());
            Folders.Add(Entry, this);
            ChildLists.Add(Children(Entry), this);
        }

        internal bool List()
        {
            if (Listed)
                return true;
            var timer = Stopwatch.StartNew();
            var children = Children(Entry);
            var previous = children.ToDictionary(entry => entry.Filename, StringComparer.Ordinal);
            try
            {
                var directory = new DirectoryInfo(Entry.SourcePath);
                var listed = new List<IBlueprintLibraryEntry>();
                foreach (FileInfo file in directory.EnumerateFiles())
                {
                    if (file.Name.EndsWith(BlueprintLibrary.FilenameSuffix, StringComparison.Ordinal))
                        listed.Add(previous.TryGetValue(file.Name, out var entry) ? entry : new LibraryBlueprintFile(file.FullName, _importer, _log).Entry);
                }
                if (_depth < MaxDepth)
                {
                    foreach (DirectoryInfo subfolder in directory.EnumerateDirectories())
                    {
                        if (!subfolder.Name.StartsWith(".", StringComparison.Ordinal))
                            listed.Add(previous.TryGetValue(subfolder.Name, out var entry) ? entry : new Folder(subfolder.FullName, _depth + 1, _importer).Entry);
                    }
                }
                children.Clear();
                children.AddRange(listed);
                children.Sort();
                Listed = true;
                _log.LogInfo($"[blueprint library] 列出 {children.Count} 项，用时 {timer.Elapsed.TotalMilliseconds:F2} 毫秒。{Entry.Title}");
            }
            catch (Exception e)
            {
                _log.LogWarning($"[blueprint library] 无法列出目录。{Entry.Title}。{e.GetBaseException().Message}");
                return false;
            }
            FolderMetadataChanged(Entry).Invoke();
            return true;
        }

        internal void ListTree()
        {
            List();
            foreach (var entry in Entry.Children)
            {
                if (entry is BlueprintLibraryFolder child && Folders.TryGetValue(child, out var folder))
                    folder.ListTree();
            }
        }

        internal IBlueprintLibraryEntry? Find(string[] parts, int index)
        {
            string name = parts[index];
            if (string.IsNullOrEmpty(name) || name[0] == '.' || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return null;
            bool last = index == parts.Length - 1;
            var children = Children(Entry);
            var entry = children.Find(child => child.Filename.Equals(name, StringComparison.Ordinal));
            if (entry == null && !Listed)
            {
                string path = Path.Join(Entry.SourcePath, name);
                if (last && name.EndsWith(BlueprintLibrary.FilenameSuffix, StringComparison.Ordinal) && File.Exists(path))
                    entry = new LibraryBlueprintFile(path, _importer, _log).Entry;
                else if (_depth < MaxDepth && Directory.Exists(path))
                    entry = new Folder(path, _depth + 1, _importer).Entry;
                if (entry != null)
                {
                    children.Add(entry);
                    children.Sort();
                }
            }
            return last ? entry : entry is BlueprintLibraryFolder childFolder && Folders.TryGetValue(childFolder, out var folder)
                ? folder.Find(parts, index + 1) : null;
        }
    }
}
