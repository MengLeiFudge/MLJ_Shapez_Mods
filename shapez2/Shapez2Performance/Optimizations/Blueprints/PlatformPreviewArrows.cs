using System.Collections.Generic;
using Game.Core.Coordinates;
using Unity.Mathematics;
using UnityEngine;

namespace Shapez2Performance;

internal sealed class PlatformPreviewArrows
{
    internal const int MaximumLod = 2;
    private readonly HashSet<GlobalTilePivot> _inputs = new();
    private readonly HashSet<GlobalTilePivot> _outputs = new();
    private readonly List<(GlobalTilePivot Pivot, bool Input)> _arrows = new();
    private readonly Dictionary<GlobalChunkCoordinate, List<(GlobalTilePivot Pivot, bool Input)>> _byChunk = new();
    private PlacementIODrawerVisualResources? _resources;
    private MaterialReference? _inputMaterial;
    private MaterialReference? _outputMaterial;

    internal void Rebuild(List<SmartBuildingBlueprintRenderer.DrawData> buildings, bool byChunk = false)
    {
        _inputs.Clear();
        _outputs.Clear();
        _arrows.Clear();
        _byChunk.Clear();
        foreach (var building in buildings)
        {
            var definition = building.Definition;
            var connectors = definition is BuildingDefinition stock ? stock.ConnectorData : definition.CustomData.Get<IBuildingConnectorData>();
            foreach (var input in connectors.BuildingConnectorsOfType<BuildingItemInput>())
                _inputs.Add(input.Pivot(in building.Transform));
            foreach (var output in connectors.BuildingConnectorsOfType<BuildingItemOutput>())
                _outputs.Add(output.Pivot(in building.Transform));
        }

        // Like the placement drawer, leave out ports already joined inside the preview.
        foreach (var pivot in _inputs)
            if (!_outputs.Contains(pivot.CounterpartConnector()))
                Add(pivot, input: true, byChunk);
        foreach (var pivot in _outputs)
            if (!_inputs.Contains(pivot.CounterpartConnector()))
                Add(pivot, input: false, byChunk);
    }

    private void Add(GlobalTilePivot pivot, bool input, bool byChunk)
    {
        var arrows = _arrows;
        if (byChunk)
        {
            var chunk = pivot.Position.ToChunkCoordinate();
            if (!_byChunk.TryGetValue(chunk, out arrows))
                _byChunk.Add(chunk, arrows = new());
        }
        arrows.Add((pivot, input));
    }

    internal void Draw(FrameDrawOptions options, TileVector offset = default, GlobalChunkCoordinate? chunk = null)
    {
        var arrows = _arrows;
        if (chunk is { } tileChunk && !_byChunk.TryGetValue(tileChunk, out arrows))
            return;
        if (arrows.Count == 0)
            return;

#pragma warning disable CS0618 // The placement draw callback supplies the active theme through the frame.
        var resources = options.Theme.BaseResources.PlacementIO;
#pragma warning restore CS0618
        if (!ReferenceEquals(_resources, resources))
        {
            _resources = resources;
            _inputMaterial = _outputMaterial = null;
            foreach (var entry in resources.ConnectorEntries)
            {
                if (entry.ConnectorType.Type == typeof(BuildingItemInput))
                    _inputMaterial = entry.ConnectorData.NotConnectedMaterial;
                else if (entry.ConnectorType.Type == typeof(BuildingItemOutput))
                    _outputMaterial = entry.ConnectorData.NotConnectedMaterial;
            }
        }

        float layer = options.Viewport.InterpolatedBuildingLayer;
        foreach (var arrow in arrows)
        {
            var material = arrow.Input ? _inputMaterial : _outputMaterial;
            if (material == null)
                continue;
            var position = arrow.Pivot.Position + offset;
            var direction = arrow.Pivot.Direction;
            float scale = math.clamp(1f - math.abs(position.BuildingLayer() - layer) * 0.25f, 0.5f, 1f);
            var center = position.ToCenter_W() + 0.8f * (WorldVector)direction + 0.45f * WorldVector.Up;
            options.Renderers.UI.Add(GeometryHelpers.PlaneMesh, material,
                Matrix4x4.TRS((Vector3)center, FastMatrix.RotateByDirection(direction), Vector3.one * (0.5f * scale)));
        }
    }
}
