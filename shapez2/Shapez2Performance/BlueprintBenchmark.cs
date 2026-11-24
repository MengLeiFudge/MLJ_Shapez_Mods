using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using BepInEx.Logging;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Importer;
using Game.Core.Coordinates;
using Game.Interaction.EntitiesPlacement;
using Game.Placement.Data;
using Game.Placement.Processing;
using HarmonyLib;

namespace Shapez2Performance;

internal sealed class BlueprintBenchmark
{
    private const int SettleFrames = 60;
    private readonly ManualLogSource _log;
    private readonly string _blueprintPath;
    private readonly ScriptedCursor _cursor = new();
    private readonly Stopwatch _timer = new();
    private Phase _phase;
    private int _frames;
    private int _initialIslands;
    private int _initialBuildings;
    private IBlueprintStarter? _starter;
    private MapModel _map = null!;
    private PlayerActionManager _actions = null!;

    private enum Phase { Start, Preview, Place, Placed, Remove, Removed }

    internal BlueprintBenchmark(ManualLogSource log, string blueprintPath)
    {
        _log = log;
        _blueprintPath = blueprintPath;
    }

    internal bool IsOverdue => _timer.Elapsed.TotalSeconds >= 300;

    internal string? Advance(GameSessionOrchestrator session, string uid)
    {
        _frames++;
        switch (_phase)
        {
            case Phase.Start:
                _map = ReadField<MapModel>(session, "MapModel");
                _actions = ReadField<PlayerActionManager>(session, "PlayerActions");
                _initialIslands = _map.IslandCount;
                _initialBuildings = _map.BuildingCount;
                TimingProbe.ReportTick("放置前");
                StartPreview(session);
                Enter(Phase.Preview);
                break;
            case Phase.Preview when _cursor.PreviewMoves == ScriptedCursor.PreviewPositions:
                TimingProbe.ReportTick("移动预览");
                _cursor.ConfirmRequested = true;
                _log.LogInfo($"[blueprint benchmark] 已移动预览 {_cursor.PreviewMoves} 次，开始确认放置。");
                Enter(Phase.Place);
                break;
            case Phase.Preview when _frames >= SettleFrames:
                throw new InvalidOperationException("游戏未完成蓝图预览。");
            case Phase.Place when _map.IslandCount > _initialIslands:
                TimingProbe.ReportTick("确认放置");
                _starter?.StopBlueprintPlacement();
                _starter = null;
                _log.LogInfo($"[blueprint benchmark] 放置完成，平台 +{_map.IslandCount - _initialIslands}，建筑 +{_map.BuildingCount - _initialBuildings}，耗时 {ElapsedMilliseconds()} 毫秒。");
                Enter(Phase.Placed);
                break;
            case Phase.Place when _frames >= SettleFrames:
                throw new InvalidOperationException("放置后平台数量没有增加。请检查蓝图、坐标和游戏放置限制。");
            case Phase.Placed when _frames >= SettleFrames:
                TimingProbe.ReportTick("放置后");
                if (!_actions.CanUndo())
                    throw new InvalidOperationException("游戏没有记录可撤销的放置动作。");
                _actions.ScheduleUndo();
                _log.LogInfo("[blueprint benchmark] 开始撤销放置。");
                Enter(Phase.Remove);
                break;
            case Phase.Remove when _map.IslandCount == _initialIslands && _map.BuildingCount == _initialBuildings:
                TimingProbe.ReportTick("撤销放置");
                _log.LogInfo($"[blueprint benchmark] 平台和建筑数量已恢复，撤销耗时 {ElapsedMilliseconds()} 毫秒。");
                Enter(Phase.Removed);
                break;
            case Phase.Remove when _frames >= SettleFrames:
                throw new InvalidOperationException("撤销后平台或建筑数量没有恢复。");
            case Phase.Removed when _frames >= SettleFrames:
                TimingProbe.ReportTick("撤销后");
                _timer.Restart();
                if (!session.TrySaveCurrentSync())
                    throw new InvalidOperationException("游戏未能保存撤销后的存档。");
                var savegames = ReadField<SavegameManager>(session, "SavegamesManager");
                string path = savegames.FindMostRecentSavegameEntryByUid(uid)?.FullPath
                    ?? throw new InvalidOperationException("未找到撤销后的存档文件。");
                _log.LogInfo($"[blueprint benchmark] 撤销后存档写入耗时 {ElapsedMilliseconds()} 毫秒。{path}");
                return path;
        }
        return null;
    }

    internal void Stop()
    {
        _starter?.StopBlueprintPlacement();
        _starter = null;
    }

    private void StartPreview(GameSessionOrchestrator session)
    {
        var library = ReadField<BlueprintLibrary>(session, "BlueprintLibrary");
        var importer = ReadField<IBlueprintImporter>(library, "BlueprintImporter");
        _timer.Restart();
        if (!importer.TryImport(File.ReadAllText(_blueprintPath), out IAnnotatedBlueprint blueprint, out _, out var error))
            throw new InvalidOperationException($"蓝图导入失败。{error.Message}");
        if (blueprint is not AnnotatedIslandBlueprint islands)
            throw new InvalidOperationException("本次采样需要平台蓝图。");
        _log.LogInfo($"[blueprint benchmark] 导入 {Path.GetFileName(_blueprintPath)} 耗时 {ElapsedMilliseconds()} 毫秒。蓝图平台 {islands.IslandBlueprint.Entries.Length}，建筑 {islands.IslandBlueprint.BuildingCount}。初始平台 {_initialIslands}，建筑 {_initialBuildings}。");

        object interaction = ReadField<object>(session, "PlayerInteractionOrchestrator");
        _starter = ReadField<IBlueprintStarter>(interaction, "_BlueprintStarter");
        var runner = ReadField<EntityPlacementRunner>(interaction, "EntityPlacementRunner");
        _starter.StartBlueprintPlacement(blueprint);
        if (!runner.TryGetCurrentPlacer(out IEntityPlacer placer) || placer is not ModularEntityPlacer<FlatPlacementData> modular)
            throw new InvalidOperationException("游戏未启动平台蓝图放置。");
        modular.RemoveTracker<MousePlacementTracker<GlobalChunkCoordinate>>();
        modular.RemoveTracker<CompletePlacementTracker>();
        modular.AddTrackerAtEnd(_cursor);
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
        private const int FramesPerPosition = 4;
        private int _frames;
        internal int PreviewMoves { get; private set; }
        internal bool ConfirmRequested { get; set; }
        private bool _confirmed;

        public void Track(InputDownstreamContext inputContext, Viewport viewport, PlacementInputHolder placementInput,
            IReadOnlyMapLayoutModel map, IPlacementData placementData, IPlacementErrors placementErrors, out bool inputUpdated)
        {
            var input = placementInput.As<BlueprintPlacementInput<GlobalChunkCoordinate>>();
            int position = Math.Min(_frames++ / FramesPerPosition, PreviewPositions - 1);
            var anchor = new GlobalChunkCoordinate(80 + position, 80, 0);
            bool confirm = ConfirmRequested && !_confirmed;
            inputUpdated = !input.StartedPlacement || !input.StartPosition.Equals(anchor) || !input.EndPosition.Equals(anchor) || confirm;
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
