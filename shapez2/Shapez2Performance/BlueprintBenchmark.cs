using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Core.Blueprint;
using Game.Core.Blueprints;
using Game.Core.Blueprint.Exporter;
using Game.Core.Blueprint.Importer;
using Game.Core.Blueprint.Importer.Deserialization;
using Game.Core.Blueprint.Serialization;
using Game.Core.Coordinates;
using Game.HUD.BlueprintPlacement;
using Game.Interaction.EntitiesPlacement;
using Game.Interaction.EntitiesPlacement.BlueprintPlacement;
using Game.Placement.Data;
using Game.Placement.Processing;
using HarmonyLib;
using Newtonsoft.Json;

namespace Shapez2Performance;

internal sealed class BlueprintBenchmark
{
    private const int SettleFrames = 60;
    private readonly bool _verifyEdits = Environment.GetCommandLineArgs().Contains("--mlj-perf-verify-blueprint-edits", StringComparer.Ordinal);
    private readonly bool _asyncPreview = Environment.GetCommandLineArgs().Contains("--mlj-perf-async-blueprint-preview", StringComparer.Ordinal);
    private readonly bool _clipboardPreview = Environment.GetCommandLineArgs().Contains("--mlj-perf-clipboard-preview", StringComparer.Ordinal);
    private readonly bool _checkPlatformWarning = Environment.GetCommandLineArgs().Contains("--mlj-perf-check-platform-warning", StringComparer.Ordinal);
    internal const string PreviewOnlyArgument = "--mlj-perf-preview-only";
    private readonly bool _previewOnly = Environment.GetCommandLineArgs().Contains(PreviewOnlyArgument, StringComparer.Ordinal);
    private readonly bool _checkDetails = Environment.GetCommandLineArgs().Contains("--mlj-perf-preview-details", StringComparer.Ordinal);
    private readonly bool _checkConveyorRemoval = Environment.GetCommandLineArgs().Contains("--mlj-perf-check-conveyor-delete", StringComparer.Ordinal);
    private readonly bool _checkSignalRemoval = Environment.GetCommandLineArgs().Contains("--mlj-perf-check-signal-delete", StringComparer.Ordinal);
    private readonly bool _checkFluid = Environment.GetCommandLineArgs().Contains("--mlj-perf-check-fluid", StringComparer.Ordinal);
    private readonly bool _checkBulkBuildingRemoval = Environment.GetCommandLineArgs().Contains("--mlj-perf-check-bulk-building-delete", StringComparer.Ordinal);
    private readonly bool _checkPartialRemoval = Environment.GetCommandLineArgs().Contains("--mlj-perf-check-partial-building-delete", StringComparer.Ordinal);
    private readonly bool _checkCodec = Environment.GetCommandLineArgs().Contains("--mlj-perf-check-blueprint-codec", StringComparer.Ordinal);
    private readonly bool _checkPlatformDeletion = Environment.GetCommandLineArgs().Contains("--mlj-perf-check-platform-delete", StringComparer.Ordinal);
    private (IslandId Survivor, BlueprintCurrency Balance)? _expectedPlatformDeletion;
    private const string CollectArgument = "--mlj-perf-benchmark-collect";
    private readonly bool _collectBeforeEdit = Environment.GetCommandLineArgs().Contains(CollectArgument, StringComparer.Ordinal);
    private readonly PerformanceLog _log;
    private readonly string _blueprintPath;
    private readonly ScriptedCursor _cursor = new();
    private readonly Stopwatch _timer = new();
    private readonly Stopwatch _pasteTimer = new();
    private (int Collections, long Bytes) _heapBeforePreview;
    private (int Collections, long Bytes) _heapBeforeEdit;
    private Phase _phase;
    private int _frames;
    private int _initialIslands;
    private int _initialBuildings;
    private HashSet<IslandId>? _originalIslands;
    private int _placedIslands;
    private int _placedBuildings;
    private int _previousBatchedPaths;
    private int _previousBatchedBelts;
    private int _previousIndexedSimulations;
    private int _previousCancelledConnectors;
    private IBlueprintStarter? _starter;
    private MapModel _map = null!;
    private PlayerActionManager _actions = null!;
    private EntityPlacementRunner _runner = null!;
    private bool _checkedConflict;
    private bool _reportedFirstPreview;

    private int _expectedDetails;
    private int _expectedMovingDetails;
    private bool _checkedBulkBuildingRemoval;
    private (GlobalChunkCoordinate Chunk, BuildingId[] Ids)? _survivingBuildings;
    private int _bulkBuildingCount;
    private enum Phase { Start, RemovalChecked, WaitingForPreview, Preview, PreviewDetails, PreviewRefreshed, PreviewResumed, PreviewDone, Place, Placed, Remove, Redo, Redone, DeleteBuildings, RestoreBuildings, Delete, Removed }

    internal BlueprintBenchmark(PerformanceLog log, string blueprintPath)
    {
        _log = log;
        _blueprintPath = blueprintPath;
    }

    internal bool IsOverdue => _timer.Elapsed.TotalSeconds >= 300;
    internal bool PreviewOnlyCompleted { get; private set; }

    internal string? Advance(GameSessionOrchestrator session, string uid)
    {
        _frames++;
        switch (_phase)
        {
            case Phase.Start:
                _map = ReadField<MapModel>(session, "MapModel");
                _actions = ReadField<PlayerActionManager>(session, "PlayerActions");
                if (_checkConveyorRemoval || _checkSignalRemoval)
                {
                    AccessTools.MethodDelegate<Action<GameSessionOrchestrator>>(AccessTools.DeclaredMethod(
                        typeof(GameSessionOrchestrator), "FinalizeLogicUpdate"))(session);
                    var simulator = ReadField<Simulator>(session, "Simulator");
                    var mode = ReadField<GameMode>(session, "Mode");
                    if (_checkConveyorRemoval)
                    {
                        ConveyorRemovalBenchmark.Check(_map, _actions, ReadField<Player>(_actions, "Player"), simulator, mode,
                            ReadField<ShapeRegistry>(session, "ShapeRegistry").GetItem(ReadField<ShapeIdManager>(session, "ShapeIdManager").Resolve("CuCuCuCu")), _log);
                        TimingProbe.ReportTick("传送带拆除校验");
                    }
                    if (_checkSignalRemoval)
                    {
                        SignalRemovalBenchmark.Check(_map, _actions, ReadField<Player>(_actions, "Player"), simulator, mode, _log);
                        TimingProbe.ReportTick("信号线路拆除校验");
                    }
                    Enter(Phase.RemovalChecked);
                    break;
                }
                goto case Phase.RemovalChecked;
            case Phase.RemovalChecked:
                _initialIslands = _map.IslandCount;
                _initialBuildings = _map.BuildingCount;
                if (_verifyEdits || _checkFluid || _checkBulkBuildingRemoval)
                    _originalIslands = _map.Islands.Select(island => island.Id).ToHashSet();
                TimingProbe.ReportTick("放置前");
                _log.LogInfo($"[blueprint benchmark] 开始采样 {Path.GetFileName(_blueprintPath)}。平台建筑批次上限 {PlatformBuildingBatches.BatchSize}。");
                StartPreview(session);
                Enter(StartPreviewPhase());
                break;
            case Phase.WaitingForPreview when _runner.TryGetCurrentPlacer(out IEntityPlacer pendingPlacer):
                if (_frames < 2)
                    throw new InvalidOperationException("大型蓝图没有在后台等待解析。");
                string source = _clipboardPreview ? "粘贴" : "点选";
                _log.LogInfo($"[blueprint benchmark] {source}后经过 {_frames} 次游戏更新启用预览，耗时 {ElapsedMilliseconds()} 毫秒。");
                SetUpCursor(session.Viewport, pendingPlacer);
                Enter(Phase.Preview);
                break;
            case Phase.Preview when _cursor.AtConflictAnchor && !_checkedConflict:
                if (!_runner.TryGetCurrentPlacer(out _, out IPlacementData conflictData) ||
                    conflictData is not IFlatPlacementData conflict || conflict.Islands.Count == 0 ||
                    conflict.Islands[0].PlacementAllowability.WillBePlaced())
                    throw new InvalidOperationException("与沙盒原有平台重叠的蓝图平台没有标为冲突。");
                _checkedConflict = true;
                TimingProbe.ReportTick("平台冲突预览");
                _log.LogInfo("[blueprint benchmark] 已核对平台冲突标记。");
                break;
            case Phase.Preview when !_reportedFirstPreview && _cursor.PreviewMoves == 1:
                if (_clipboardPreview)
                    _log.LogInfo($"[blueprint benchmark] 粘贴到首个可用预览耗时 {_pasteTimer.Elapsed.TotalMilliseconds:F2} 毫秒。");
                ReportHeap(_clipboardPreview ? "粘贴到预览" : "点选到预览", _heapBeforePreview);
                TimingProbe.ReportTick("首帧预览");
                _reportedFirstPreview = true;
                break;
            case Phase.Preview when _cursor.PreviewMoves == ScriptedCursor.PreviewPositions:
                TimingProbe.ReportTick("移动预览");
                if (PlatformFootprintPreview.Enabled && _runner.TryGetCurrentPlacer(out IEntityPlacer active, out IPlacementData visible))
                    CheckConfirmation(active.PlacementInput, visible, hasPreview: true);
                if (_runner.TryGetCurrentPlacer(out _, out IPlacementData data) && data is IFlatPlacementData preview)
                    _log.LogInfo($"[blueprint benchmark] 预览展开了 {preview.Islands.Count} 个平台和 {preview.Buildings.Count} 座建筑。");
                if (_previewOnly)
                {
                    if (_checkDetails)
                    {
                        if (_cursor.DetailSample!.DrawnBuildings != _expectedMovingDetails)
                            throw new InvalidOperationException($"改变落点时绘制了 {_cursor.DetailSample.DrawnBuildings} 座建筑，预期 {_expectedMovingDetails} 座。");
                        Enter(Phase.PreviewDetails);
                        break;
                    }
                    Stop();
                    PreviewOnlyCompleted = true;
                    break;
                }
                BeginEditMeasurement("放置");
                _cursor.ConfirmRequested = true;
                _log.LogInfo($"[blueprint benchmark] 已移动预览 {_cursor.PreviewMoves} 次，开始确认放置。");
                Enter(Phase.Place);
                break;
            case Phase.Preview when _frames >= SettleFrames:
                throw new InvalidOperationException("游戏未完成蓝图预览。");
            case Phase.PreviewDetails when _timer.ElapsedMilliseconds >= 650:
                int drawn = _cursor.DetailSample!.DrawnBuildings;
                if (drawn != _expectedDetails)
                    throw new InvalidOperationException($"停稳后绘制了 {drawn} 座建筑，预期 {_expectedDetails} 座。");
                _log.LogInfo($"[blueprint benchmark] 停稳后绘制了 {drawn} 座建筑。");
                TimingProbe.ReportTick("停稳细节预览");
                _cursor.RefreshPreview = true;
                Enter(Phase.PreviewRefreshed);
                break;
            case Phase.PreviewRefreshed:
                if (_cursor.DetailSample!.DrawnBuildings != _expectedDetails)
                    throw new InvalidOperationException("落点未变时，预览刷新导致建筑细节消失。");
                if (_frames < 4)
                    break;
                _cursor.RefreshPreview = false;
                _log.LogInfo("[blueprint benchmark] 原地刷新四次，建筑细节持续显示。");
                _cursor.ResumeMoving = true;
                Enter(Phase.PreviewResumed);
                break;
            case Phase.PreviewResumed:
                if (_cursor.DetailSample!.DrawnBuildings != _expectedMovingDetails)
                    throw new InvalidOperationException($"重新移动时绘制了 {_cursor.DetailSample.DrawnBuildings} 座建筑，预期 {_expectedMovingDetails} 座。");
                TimingProbe.ReportTick("再次移动预览");
                _log.LogInfo($"[blueprint benchmark] 再次移动时绘制了 {_expectedMovingDetails} 座建筑。");
                Enter(Phase.PreviewDone);
                break;
            case Phase.PreviewDone:
                Stop();
                PreviewOnlyCompleted = true;
                break;
            case Phase.Place when _map.IslandCount > _initialIslands:
                ReportHeap("放置", _heapBeforeEdit);
                TimingProbe.ReportTick("确认放置");
                _starter?.StopBlueprintPlacement();
                _starter = null;
                _placedIslands = _map.IslandCount;
                _placedBuildings = _map.BuildingCount;
                _log.LogInfo($"[blueprint benchmark] 放置完成，平台 +{_map.IslandCount - _initialIslands}，建筑 +{_map.BuildingCount - _initialBuildings}，耗时 {ElapsedMilliseconds()} 毫秒。");
                Enter(Phase.Placed);
                break;
            case Phase.Place when _frames >= SettleFrames:
                throw new InvalidOperationException("放置后平台数量没有增加。请检查蓝图、坐标和游戏放置限制。");
            case Phase.Placed when _frames >= SettleFrames:
                TimingProbe.ReportTick("放置后");
                if (_checkSignalRemoval && _placedIslands == _initialIslands + 1 && _originalIslands != null)
                {
                    IslandId island = _map.Islands.Single(item => !_originalIslands.Contains(item.Id)).Id;
                    SignalRemovalBenchmark.MeasureConnectedSelection(_map, island, _log);
                }
                if (_checkFluid)
                    CheckFluid(session);
                if (!_actions.CanUndo())
                    throw new InvalidOperationException("游戏没有记录可撤销的放置动作。");
                BeginEditMeasurement("撤销放置");
                _actions.ScheduleUndo();
                _log.LogInfo("[blueprint benchmark] 开始撤销放置。");
                Enter(Phase.Remove);
                break;
            case Phase.Remove when _map.IslandCount == _initialIslands && _map.BuildingCount == _initialBuildings:
                ReportHeap("撤销放置", _heapBeforeEdit);
                TimingProbe.ReportTick("撤销放置");
                _log.LogInfo($"[blueprint benchmark] 平台和建筑数量已恢复，撤销耗时 {ElapsedMilliseconds()} 毫秒。");
                if (_verifyEdits || _checkBulkBuildingRemoval)
                {
                    if (!_actions.CanRedo())
                        throw new InvalidOperationException("游戏没有记录可重做的放置动作。");
                    BeginEditMeasurement("重做放置");
                    _actions.ScheduleRedo();
                    Enter(Phase.Redo);
                }
                else
                    Enter(Phase.Removed);
                break;
            case Phase.Remove when _frames >= SettleFrames:
                throw new InvalidOperationException("撤销后平台或建筑数量没有恢复。");
            case Phase.Redo when _map.IslandCount == _placedIslands && _map.BuildingCount == _placedBuildings:
                ReportHeap("重做放置", _heapBeforeEdit);
                TimingProbe.ReportTick("重做放置");
                _log.LogInfo($"[blueprint benchmark] 重做恢复了平台和建筑数量，用时 {ElapsedMilliseconds()} 毫秒。");
                Enter(Phase.Redone);
                break;
            case Phase.Redone when _frames >= SettleFrames:
                if (_checkFluid)
                    CheckFluid(session);
                if (_checkBulkBuildingRemoval && !_checkedBulkBuildingRemoval)
                {
                    StartBulkBuildingRemoval();
                    Enter(Phase.DeleteBuildings);
                    break;
                }
                var targets = _map.Islands.Where(island => !_originalIslands!.Contains(island.Id))
                    .Select(island => new ActionModifyIsland.DeletePayload(island.Id)).ToArray();
                var player = ReadField<Player>(_actions, "Player");
                if (_checkPlatformDeletion)
                    PreparePlatformDeletion(session, player, targets);
                BeginEditMeasurement("整平台拆除");
                if (targets.Length != _placedIslands - _initialIslands ||
                    !_actions.TryScheduleAction(new ActionModifyIsland(_map, player,
                        new ActionModifyIsland.Payload(targets, refundDeletionBlueprintCost: _checkPlatformDeletion))))
                    throw new InvalidOperationException("无法提交平台拆除动作。");
                _previousBatchedPaths = ConveyorPathRemoval.BatchedPaths;
                _previousBatchedBelts = ConveyorPathRemoval.BatchedBuildings;
                _previousIndexedSimulations = RenderRemovalIndex.IndexedSimulations;
                _previousCancelledConnectors = FreeConnectorRegistration.Cancelled;
                Enter(Phase.Delete);
                break;
            case Phase.DeleteBuildings when _map.IslandCount == _placedIslands && _map.BuildingCount == _placedBuildings - _bulkBuildingCount:
                ReportHeap("只拆建筑", _heapBeforeEdit);
                TimingProbe.ReportTick("纯建筑批量拆除");
                _log.LogInfo($"[blueprint benchmark] 已拆除 {_bulkBuildingCount} 座建筑并保留平台，用时 {ElapsedMilliseconds()} 毫秒。");
                ReportCancelledConnectors();
                if (_survivingBuildings is { } survivors)
                {
                    if (!_map.GetChunkBuildings(survivors.Chunk).SequenceEqual(survivors.Ids))
                        throw new InvalidOperationException("局部拆除改变了区块内保留建筑的顺序或内容。");
                    var selection = ReadField<Player>(_actions, "Player").InteractionState.BuildingSelection;
                    if (selection.Count != 1 || selection.Single().Id != survivors.Ids[0])
                        throw new InvalidOperationException("局部拆除后，选区没有只留下保留的那座建筑。");
                    _log.LogInfo("[blueprint benchmark] 已核对剩余建筑的顺序、内容和选区。");
                }
                if (!_actions.CanUndo())
                    throw new InvalidOperationException("纯建筑拆除缺少撤销记录。");
                BeginEditMeasurement("撤销只拆建筑");
                _actions.ScheduleUndo();
                Enter(Phase.RestoreBuildings);
                break;
            case Phase.RestoreBuildings when _map.IslandCount == _placedIslands && _map.BuildingCount == _placedBuildings:
                ReportHeap("撤销只拆建筑", _heapBeforeEdit);
                TimingProbe.ReportTick("撤销纯建筑批量拆除");
                _log.LogInfo($"[blueprint benchmark] 纯建筑拆除撤销后数量已恢复，用时 {ElapsedMilliseconds()} 毫秒。");
                _checkedBulkBuildingRemoval = true;
                Enter(Phase.Redone);
                break;
            case Phase.Delete when _map.IslandCount == _initialIslands && _map.BuildingCount == _initialBuildings:
                ReportHeap("整平台拆除", _heapBeforeEdit);
                TimingProbe.ReportTick("主动拆除");
                _log.LogInfo($"[blueprint benchmark] 主动拆除后平台和建筑数量已恢复，用时 {ElapsedMilliseconds()} 毫秒。");
                if (_expectedPlatformDeletion is { } expected)
                {
                    var interaction = ReadField<Player>(_actions, "Player").InteractionState;
                    if (interaction.IslandSelection.Count != 1 || interaction.IslandSelection.Single().Id != expected.Survivor ||
                        interaction.BuildingSelection.Count != 0 || ReadField<ResearchManager>(session, "Research").BlueprintCurrencyManager.BlueprintCurrency != expected.Balance)
                        throw new InvalidOperationException("整平台拆除后的选区或蓝图积分退款不符。");
                    _log.LogInfo("[blueprint benchmark] 已核对整平台拆除后的选区和蓝图积分退款。");
                }
                _log.LogInfo($"[blueprint benchmark] 批量注销了 {ConveyorPathRemoval.BatchedPaths - _previousBatchedPaths} 条传送带路径，共 {ConveyorPathRemoval.BatchedBuildings - _previousBatchedBelts} 格。");
                _log.LogInfo($"[blueprint benchmark] 通过区块索引移除了 {RenderRemovalIndex.IndexedSimulations - _previousIndexedSimulations} 项模拟渲染记录。");
                ReportCancelledConnectors();
                Enter(Phase.Removed);
                break;
            case Phase.Redo or Phase.Delete or Phase.DeleteBuildings or Phase.RestoreBuildings when _frames >= SettleFrames:
                throw new InvalidOperationException("重做、拆除或撤销后，平台与建筑数量不符合预期。");
            case Phase.Removed when _frames >= SettleFrames:
                TimingProbe.ReportTick("撤销后");
                BeginEditMeasurement("保存");
                _timer.Restart();
                if (!session.TrySaveCurrentSync())
                    throw new InvalidOperationException("游戏未能保存撤销后的存档。");
                ReportHeap("保存", _heapBeforeEdit);
                var savegames = ReadField<SavegameManager>(session, "SavegamesManager");
                string path = savegames.FindMostRecentSavegameEntryByUid(uid)?.FullPath
                    ?? throw new InvalidOperationException("未找到撤销后的存档文件。");
                _log.LogInfo($"[blueprint benchmark] 撤销后存档写入耗时 {ElapsedMilliseconds()} 毫秒。{path}");
                return path;
        }
        return null;
    }

    private void PreparePlatformDeletion(GameSessionOrchestrator session, Player player, ActionModifyIsland.DeletePayload[] targets)
    {
        var survivor = _map.Islands.First(island => _originalIslands!.Contains(island.Id));
        var first = _map.Islands.First(island => targets.Any(target => target.IslandId == island.Id));
        var buildings = new List<BuildingModel>();
        foreach (var target in targets)
            _map.GetIslandBuildings(target.IslandId, buildings);
        player.InteractionState.IslandSelection.Set(new[] { survivor, first });
        player.InteractionState.BuildingSelection.Set(new[] { buildings[0] });
        var research = ReadField<ResearchManager>(session, "Research");
        var difficulty = ReadField<GameMode>(session, "Mode").Parameters.DifficultyParameters;
        var refund = BuildingBlueprintCostExtensions.ComputeCost(buildings.Count(building => building.DefinitionGroup().PlayerBuildable), difficulty);
        _expectedPlatformDeletion = (survivor.Id, research.BlueprintCurrencyManager.BlueprintCurrency + refund);
    }

    private void StartBulkBuildingRemoval()
    {
        var buildings = new List<BuildingModel>();
        foreach (var island in _map.Islands.Where(island => !_originalIslands!.Contains(island.Id)))
            _map.GetIslandBuildings(island.Id, buildings);

        if (buildings.Count != _placedBuildings - _initialBuildings)
            throw new InvalidOperationException("纯建筑批量拆除的输入数量不符。");
        if (_checkPartialRemoval)
        {
            var chunk = buildings.GroupBy(building => building.Tile_G.ToChunkCoordinate())
                .OrderByDescending(group => group.Count()).First().Key;
            var ids = _map.GetChunkBuildings(chunk).ToArray();
            if (ids.Length < 131)
                throw new InvalidOperationException("局部拆除采样需要一个至少有 131 座建筑的区块。");
            var survivors = new[] { ids[0], ids[ids.Length / 2], ids[^1] };
            _survivingBuildings = (chunk, survivors);
            buildings.RemoveAll(building => survivors.Contains(building.Id));
            if (!_map.TryGetBuilding(in survivors[0], out var kept))
                throw new InvalidOperationException("找不到局部拆除校验的保留建筑。");
            ReadField<Player>(_actions, "Player").InteractionState.BuildingSelection.Set(new[] { kept, buildings[0] });
        }

        var targets = buildings.Select(building => new DeleteBuildingPayload(building.Id, forceAllowDelete: true)).ToArray();
        _bulkBuildingCount = targets.Length;
        var player = ReadField<Player>(_actions, "Player");
        _previousCancelledConnectors = FreeConnectorRegistration.Cancelled;
        BeginEditMeasurement("只拆建筑");
        if (targets.Length < BulkMapEdits.MinimumBuildings ||
            !_actions.TryScheduleAction(new ActionModifyBuildings(_map, player, new ModifyBuildingsPayload(targets), useBunchEditMode: true)))
            throw new InvalidOperationException("无法提交纯建筑批量拆除动作。");
    }

    private void ReportCancelledConnectors()
    {
        int cancelled = FreeConnectorRegistration.Cancelled - _previousCancelledConnectors;
        if (cancelled != 0)
            _log.LogInfo($"[blueprint benchmark] 批量拆除跳过了 {cancelled} 次短暂的空闲端口登记。");
    }

    private void CheckFluid(GameSessionOrchestrator session)
    {
        var simulator = ReadField<Simulator>(session, "Simulator");
        var buildings = new List<BuildingModel>();
        foreach (var island in _map.Islands.Where(island => !_originalIslands!.Contains(island.Id)))
            _map.GetIslandBuildings(island.Id, buildings);

        FluidNetworkSimulation? network = null;
        int pipeCount = 0;
        foreach (var building in buildings)
        {
            if (!building.Definition.Id.ToString().StartsWith("Pipe", StringComparison.Ordinal))
                continue;
            if (!simulator.TryFindTileSimulation(building.Tile_G, out var simulation) ||
                simulation is not ConnectableFluidNetworkSimulation fluid ||
                fluid.Simulation is not FluidNetworkSimulation current ||
                (network != null && !ReferenceEquals(network, current)))
                throw new InvalidOperationException($"管道 {building.Tile_G} 未接进同一张管网。");
            network = current;
            pipeCount++;
        }

        if (network?.Fluid is not { } liquid || !network.Providers.Any())
            throw new InvalidOperationException("放置后的管网没有接到颜色源。");
        _log.LogInfo($"[blueprint benchmark] 已核对 {pipeCount} 座管道接入同一张管网，流体 {liquid}。");
    }

    internal void Stop()
    {
        if (_cursor.DetailSample != null)
            PlatformDetailPreview.BenchmarkSample = null;
        _starter?.StopBlueprintPlacement();
        _starter = null;
    }

    private Phase StartPreviewPhase() => (_clipboardPreview || _asyncPreview) && !_runner.TryGetCurrentPlacer(out _)
        ? Phase.WaitingForPreview : Phase.Preview;

    private void StartPreview(GameSessionOrchestrator session)
    {
        var library = ReadField<BlueprintLibrary>(session, "BlueprintLibrary");
        var importer = ReadField<IBlueprintImporter>(library, "BlueprintImporter");
        if (_checkCodec)
            CheckCodec(library, (BlueprintImporter)importer);
        object interaction = ReadField<object>(session, "PlayerInteractionOrchestrator");
        _starter = ReadField<IBlueprintStarter>(interaction, "_BlueprintStarter");
        _runner = ReadField<EntityPlacementRunner>(interaction, "EntityPlacementRunner");
        if (_clipboardPreview)
        {
            string text = File.ReadAllText(_blueprintPath).Trim();
            var history = UnityEngine.Object.FindFirstObjectByType<HUDBlueprintHistory>()
                ?? throw new InvalidOperationException("游戏未启动蓝图历史 HUD。");
            var paste = AccessTools.MethodDelegate<Action<HUDBlueprintHistory, string>>(AccessTools.DeclaredMethod(
                typeof(HUDBlueprintHistory), "HandleBlueprintPaste", new[] { typeof(string) }));
            _heapBeforePreview = SampleHeap();
            _timer.Restart();
            _pasteTimer.Restart();
            paste(history, text);
            _log.LogInfo($"[blueprint benchmark] 粘贴调用返回耗时 {ElapsedMilliseconds()} 毫秒。");
            TimingProbe.ReportTick("粘贴调用");
            if (_runner.TryGetCurrentPlacer(out IEntityPlacer pasted))
                SetUpCursor(session.Viewport, pasted);
            return;
        }
        _heapBeforePreview = SampleHeap();
        _timer.Restart();
        if (_asyncPreview)
        {
            var file = new LibraryBlueprintFile(_blueprintPath, importer, _log);
            _starter.StartBlueprintPlacement(file.Entry.Blueprint);
            return;
        }
        if (!importer.TryImport(File.ReadAllText(_blueprintPath), out IAnnotatedBlueprint blueprint, out _, out var error))
            throw new InvalidOperationException($"蓝图导入失败。{error.Message}");
        _log.LogInfo($"[blueprint benchmark] 导入 {Path.GetFileName(_blueprintPath)} 耗时 {ElapsedMilliseconds()} 毫秒。");
        _starter.StartBlueprintPlacement(blueprint);
        if (!_runner.TryGetCurrentPlacer(out IEntityPlacer placer))
            throw new InvalidOperationException("游戏未启动平台蓝图放置。");
        SetUpCursor(session.Viewport, placer);
    }

    private void CheckCodec(BlueprintLibrary library, BlueprintImporter importer)
    {
        if (!importer.TryImport(File.ReadAllText(_blueprintPath).Trim(), out var source, out _, out var error) ||
            source is not AnnotatedIslandBlueprint platforms)
            throw new InvalidOperationException($"无法读取用于编码校验的平台蓝图。{error?.Message}");

        var exporter = ReadField<IBlueprintExporter>(library, "BlueprintExporter");
        CheckRoundTrip(platforms, platforms.IslandBlueprint);
        var buildings = platforms.IslandBlueprint.Entries.First(entry => entry.BuildingBlueprint?.BuildingCount > 0).BuildingBlueprint!;
        CheckRoundTrip(new AnnotatedBuildingBlueprint(buildings, platforms.BlueprintMetadata), buildings);

        void CheckRoundTrip(IAnnotatedBlueprint annotated, IBlueprint expected)
        {
            var timer = Stopwatch.StartNew();
            string output = exporter.Export(annotated);
            double elapsed = timer.Elapsed.TotalMilliseconds;
            if (!importer.Disassembler.TryDisassembleBlueprint(output, out var content, out var metadata, out int version, out var disassembleError))
                throw new InvalidOperationException($"无法读取导出蓝图的文件结构。{disassembleError.Message}");
            if (!new GZipBlueprintDecompressor().TryDecompress(content, out var decodeError, out string decoded))
                throw new InvalidOperationException($"原版解压器无法读取导出的蓝图。{decodeError.Message}");
            var stockContainer = JsonConvert.DeserializeObject<SerializableBlueprint>(decoded, BlueprintFormat.JsonConfiguration);
            var stock = stockContainer?.Blueprint;
            if ((expected is IslandBlueprint island && (stock as SerializableIslandBlueprint)?.Entries.Length != island.Entries.Length) ||
                (expected is BuildingBlueprint building && (stock as SerializableBuildingBlueprint)?.Entries.Length != building.Entries.Length))
                throw new InvalidOperationException("原版 JSON 读取的蓝图类型或条目数量不同。");
            string wrapped = JsonConvert.SerializeObject(stockContainer, BlueprintFormat.JsonConfiguration);
            using var stockReader = new StringReader(wrapped);
            var candidate = new BlueprintCandidate(new(), new(), GameVersionEnvironment.CurrentVersion);
            if (!wrapped.Contains("\"$values\"") ||
                !BlueprintEntryJson.TryRead(stockReader, GameVersion.Release_1_0_0_feature_freeze, GameVersionEnvironment.CurrentVersion, candidate) ||
                (expected is IslandBlueprint stockIslands && candidate.CandidateIslands.Count != stockIslands.Entries.Length) ||
                (expected is BuildingBlueprint stockBuildings && candidate.CandidateBuildings.Count != stockBuildings.Entries.Length))
                throw new InvalidOperationException("快速读取未识别原版序列化器生成的蓝图条目。");
            if (!importer.TryImport(output, out var imported, out _, out var importError))
                throw new InvalidOperationException($"导出的蓝图无法重新导入。{importError.Message}");
            IBlueprint actual = imported switch
            {
                AnnotatedIslandBlueprint importedIsland => importedIsland.IslandBlueprint,
                AnnotatedBuildingBlueprint importedBuilding => importedBuilding.BuildingBlueprint,
                _ => throw new InvalidOperationException("导出后重读的蓝图类型发生变化。"),
            };
            bool same = expected is IslandBlueprint before && actual is IslandBlueprint after
                ? before.Entries.SequenceEqual(after.Entries, IslandEntryComparer.Instance)
                : expected.Equals(actual);
            if (!same)
                throw new InvalidOperationException("导出蓝图重读后的平台、建筑或配置不同。");
            if (!importer.Deserializer.TryDeserializeMetadata(metadata, out var parsedMetadata, out var metadataError))
                throw new InvalidOperationException($"无法读取导出蓝图的元数据。{metadataError.Message}");
            if (expected is IslandBlueprint stockIslandBlueprint)
            {
                var fast = (AnnotatedIslandBlueprint)PlatformBlueprintWriter.Write(importer.Writer, candidate, parsedMetadata);
                if (!stockIslandBlueprint.Entries.SequenceEqual(fast.IslandBlueprint.Entries, IslandEntryComparer.Instance))
                    throw new InvalidOperationException("从原版包装直接生成的建筑、配置或边界不同。");
            }
            _log.LogInfo($"[blueprint benchmark] {expected.GetType().Name} 已通过导出和重读校验。版本 {version}，{output.Length} 字符，导出 {elapsed:F2} 毫秒。");
        }
    }

    private sealed class IslandEntryComparer : IEqualityComparer<IslandBlueprint.Entry>
    {
        internal static readonly IslandEntryComparer Instance = new();

        public bool Equals(IslandBlueprint.Entry? a, IslandBlueprint.Entry? b) => ReferenceEquals(a, b) ||
            (a != null && b != null && a.Chunk_L.Equals(b.Chunk_L) && a.Rotation == b.Rotation &&
                a.Definition.Id.Equals(b.Definition.Id) && a.Configuration.AsSpan().SequenceEqual(b.Configuration) &&
                Equals(a.BuildingBlueprint?.Bounds, b.BuildingBlueprint?.Bounds) && Equals(a.BuildingBlueprint, b.BuildingBlueprint));

        public int GetHashCode(IslandBlueprint.Entry entry) => entry.Chunk_L.GetHashCode();
    }

    private void SetUpCursor(Viewport viewport, IEntityPlacer placer)
    {
        if (placer is not ModularEntityPlacer<FlatPlacementData> modular ||
            _runner.CurrentBlueprintOrDefault() is not AnnotatedIslandBlueprint islands)
            throw new InvalidOperationException("本次采样需要平台蓝图。");
        if (_checkPlatformWarning)
            CheckPlatformWarning(islands.IslandBlueprint);
        if (_previewOnly)
        {
            IslandBlueprint blueprint = islands.IslandBlueprint;
            bool compact = PlatformDetailPreview.IsCompact(blueprint);
            IslandBlueprint.Entry populated = blueprint.Entries.First(entry => entry.BuildingBlueprint != null);
            int targetBuildings = populated.BuildingBlueprint!.BuildingCount;
            if (_checkDetails && !compact)
            {
                foreach (IslandBlueprint.Entry entry in blueprint.Entries)
                {
                    int count = entry.BuildingBlueprint?.BuildingCount ?? 0;
                    if (count <= 0 || count > 1000 || (targetBuildings <= 1000 && count <= targetBuildings))
                        continue;
                    populated = entry;
                    targetBuildings = count;
                }
            }
            ChunkVector focus = populated.Chunk_L;
            if (_checkDetails)
            {
                var transform = new GlobalChunkTransform(ScriptedCursor.Anchor + focus, populated.Rotation);
                focus = populated.Definition.Layout.GetChunkPositions()[0].ToGlobal(in transform) - ScriptedCursor.Anchor;
                _expectedDetails = compact ? blueprint.BuildingCount : targetBuildings <= 1000 ? targetBuildings : 0;
                _expectedMovingDetails = compact ? _expectedDetails : 0;
                _cursor.DetailOffset = focus;
                _cursor.DetailSample = new PlatformDetailPreview.PreviewSample();
                PlatformDetailPreview.BenchmarkSample = _cursor.DetailSample;
            }
            var position = (ScriptedCursor.Anchor + focus).ToCenter_W();
            var view = viewport.Serialize();
            view.PositionX = position.x;
            view.PositionY = position.z;
            view.Zoom = 24f;
            viewport.Deserialize(view);
            TimingProbe.ReportTick("点选蓝图");
        }
        else if (PlatformFootprintPreview.Enabled && _map.TryGetIsland(GlobalChunkCoordinate.Origin, out _))
        {
            IslandBlueprint.Entry first = islands.IslandBlueprint.Entries[0];
            var transform = new GlobalChunkTransform(GlobalChunkCoordinate.Origin + first.Chunk_L, first.Rotation);
            GlobalChunkCoordinate chunk = first.Definition.Layout.GetChunkPositions()[0].ToGlobal(in transform);
            _cursor.ConflictAnchor = GlobalChunkCoordinate.Origin - (chunk - GlobalChunkCoordinate.Origin);
            using var empty = new FlatPlacementData(ReadField<Core.Logging.ILogger>(_map, "Logger"));
            CheckConfirmation(placer.PlacementInput, empty, hasPreview: false);
        }
        modular.RemoveTracker<MousePlacementTracker<GlobalChunkCoordinate>>();
        modular.RemoveTracker<CompletePlacementTracker>();
        modular.AddTrackerAtEnd(_cursor);
    }

    private void CheckPlatformWarning(IslandBlueprint sample)
    {
        var layers = ReadField<IViewportLayersController>(_starter!, "ViewportLayersController");
        var mode = ReadField<IInteractionMode>(_starter!, "InteractionMode");
        var player = ReadField<Player>(_starter!, "Player");
        var island = sample.Entries.First(entry => entry.BuildingBlueprint is { BuildingCount: > 0 });
        var building = island.BuildingBlueprint.Entries[0];
        var aboveLimit = new TileVector(0, 0, (short)(layers.MaxBuildingLayer + 1));
        var blocked = new BuildingBlueprint(new[] { new BuildingBlueprint.Entry(building.Definition, aboveLimit, building.Rotation, building.AdditionalConfigData) });
        var origin = GlobalChunkCoordinate.Origin;
        var tiles = island.Definition.Layout.GetChunkPositions();
        var offset = new ChunkVector(tiles.Max(tile => tile.x) - tiles.Min(tile => tile.x) + 1, 0, 0);
        var blueprint = new IslandBlueprint(new[]
        {
            new IslandBlueprint.Entry(island.Definition, default, GridRotation.NoRotate, island.Configuration, blocked),
            new IslandBlueprint.Entry(island.Definition, offset, GridRotation.NoRotate, island.Configuration, null),
        });
        var copy = new ChunkVector(blueprint.Dimensions.x, 0, 0);
        var input = new BlueprintPlacementInput<GlobalChunkCoordinate>(GridRotation.NoRotate, false) { StartPosition = origin, EndPosition = origin + copy };
        var holder = new PlacementInputHolder(input);
        var computer = new BlueprintBuildingStaticAllowabilityCacheComputer(layers, mode, player);
        using var data = new FlatPlacementData(ReadField<Core.Logging.ILogger>(_map, "Logger"));
        data.AdditionalData.AttachData(computer.ComputeData(blueprint));
        var positions = new[] { origin, origin + offset, origin + copy, origin + copy + offset, origin + copy + copy };
        for (int i = 0; i < positions.Length; i++)
        {
            var transform = new GlobalChunkTransform(positions[i], GridRotation.NoRotate);
            var descriptor = new IslandDescriptor(island.Definition, in transform, null!, null!);
            data.AddIslandPlacement(new IslandPlacement(descriptor, PlacementAllowability.ValidPlacement, i));
        }
        var drawer = new PlacementIslandsDrawer(_map.Layout, null!);
        drawer.SetNewPlacementData(data, holder);
        var colors = ReadField<List<IslandPreviewRenderData>>(drawer, "DrawData").ToDictionary(entry => entry.Transform.Position, entry => entry.PlacementAllowability);
        if (positions.Where((_, i) => (colors[positions[i]] == PlacementAllowability.InvalidPlacement) != (i is 0 or 2)).Any() ||
            data.Islands.Any(entry => !entry.PlacementAllowability.WillBePlaced()))
            throw new InvalidOperationException("超层建筑的提示没有只标红蓝图副本中受影响的平台。");
        _log.LogInfo("[blueprint benchmark] 已核对超层建筑会标红两个副本中的对应平台，不改变平台的实际放置判定。");
    }

    private void CheckConfirmation(PlacementInputHolder input, IPlacementData data, bool hasPreview)
    {
        if (!_runner.TryGetCurrentPlacer(out IEntityPlacer placer) || placer is not ModularEntityPlacer<FlatPlacementData> modular)
            throw new InvalidOperationException("找不到蓝图预览输入处理器。");
        var observe = modular.PlacementTrackers[0];
        var complete = new CompletePlacementTracker();
        const string id = "building-placement.confirm-placement";
        var key = new KeySet(UnityEngine.KeyCode.Mouse0);
        var binding = new Keybinding(id, key);
        var context = new InputDownstreamContext(new Dictionary<string, Keybinding> { [id] = binding });
        var active = new[] { (binding, key) };
        var empty = Array.Empty<(Keybinding, KeySet)>();
        context.Update(empty, active, default, default, 0, null);
        observe.Track(context, null!, input, null!, data, null!, out _);
        context.Update(active, empty, default, default, 0, null);
        observe.Track(context, null!, input, null!, data, null!, out _);
        complete.Track(context, null!, input, null!, data, null!, out _);
        var blueprintInput = input.As<BlueprintPlacementInput<GlobalChunkCoordinate>>();
        if (blueprintInput.Confirmed != hasPreview)
            throw new InvalidOperationException("蓝图确认输入没有按预览就绪状态处理。");
        blueprintInput.Confirmed = false;
        _log.LogInfo(hasPreview ? "[blueprint benchmark] 预览就绪后的点击已确认。" : "[blueprint benchmark] 预览出现前的点击已拦截。");
    }

    private void BeginEditMeasurement(string stage)
    {
        if (_collectBeforeEdit)
        {
            var timer = Stopwatch.StartNew();
            GC.Collect();
            _log.LogInfo($"[blueprint benchmark gc] {stage}前主动回收耗时 {timer.Elapsed.TotalMilliseconds:F2} 毫秒。");
        }
        _heapBeforeEdit = SampleHeap();
    }

    private static (int Collections, long Bytes) SampleHeap() => (GC.CollectionCount(0), GC.GetTotalMemory(false));

    private void ReportHeap(string stage, (int Collections, long Bytes) before)
    {
        var after = SampleHeap();
        const double mib = 1024.0 * 1024.0;
        _log.LogInfo($"[blueprint benchmark gc] {stage}，GC(0) {before.Collections} → {after.Collections}（+{after.Collections - before.Collections}），托管内存 {before.Bytes / mib:F1} → {after.Bytes / mib:F1} MiB。");
    }

    private void Enter(Phase phase)
    {
        _phase = phase;
        _frames = 0;
        _timer.Restart();
    }

    private string ElapsedMilliseconds() => _timer.Elapsed.TotalMilliseconds.ToString("F2", CultureInfo.InvariantCulture);

    private static T ReadField<T>(object owner, string name) =>
        AccessTools.Field(owner.GetType(), name)?.GetValue(owner) is T value
            ? value : throw new InvalidOperationException($"无法读取 {owner.GetType().Name}.{name}。");

    private sealed class ScriptedCursor : IPlacementTracker
    {
        internal const int PreviewPositions = 3;
        internal static readonly GlobalChunkCoordinate Anchor = new(80, 80, 0);
        private const int FramesPerPosition = 4;
        private int _frames;
        internal int PreviewMoves { get; private set; }
        internal GlobalChunkCoordinate? ConflictAnchor { get; set; }
        internal bool AtConflictAnchor { get; private set; }
        internal bool ConfirmRequested { get; set; }
        internal ChunkVector DetailOffset { get; set; }
        internal PlatformDetailPreview.PreviewSample? DetailSample { get; set; }
        internal bool RefreshPreview { get; set; }
        internal bool ResumeMoving { get; set; }
        private bool _confirmed;

        public void Track(InputDownstreamContext inputContext, Viewport viewport, PlacementInputHolder placementInput,
            IReadOnlyMapLayoutModel map, IPlacementData placementData, IPlacementErrors placementErrors, out bool inputUpdated)
        {
            var input = placementInput.As<BlueprintPlacementInput<GlobalChunkCoordinate>>();
            int frame = _frames++ - (ConflictAnchor.HasValue ? 1 : 0);
            int position = ResumeMoving ? PreviewPositions : Math.Min(Math.Max(frame, 0) / FramesPerPosition, PreviewPositions - 1);
            AtConflictAnchor = frame < 0;
            var anchor = AtConflictAnchor ? ConflictAnchor!.Value : Anchor + new ChunkVector(position, 0, 0);
            if (DetailSample != null)
                DetailSample.Cursor = anchor + DetailOffset;
            bool confirm = ConfirmRequested && !_confirmed;
            inputUpdated = RefreshPreview || !input.StartedPlacement || !input.StartPosition.Equals(anchor) || !input.EndPosition.Equals(anchor) || confirm;
            if (!AtConflictAnchor)
                PreviewMoves = Math.Max(PreviewMoves, position + 1);
            input.StartPosition = anchor;
            input.EndPosition = anchor;
            input.StartedPlacement = true;
            input.StartedDragging = false;
            input.Confirmed = confirm;
            input.Cancelled = false;
            input.UseForce = false;
            _confirmed |= confirm;
        }
    }
}
