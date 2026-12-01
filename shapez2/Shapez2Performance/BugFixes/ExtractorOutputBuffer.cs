using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Core.Simulation;
using HarmonyLib;

namespace Shapez2Performance;

internal static class ExtractorOutputBuffer
{
    internal const string DisableArgument = "--mlj-perf-original-extractor-buffer";
    private static Action<ExtractorSimulation, Ticks> _startMining = null!;

    internal static void Install(PatchBatch batch)
    {
        var extractor = typeof(ExtractorSimulation);
        MethodInfo startMining = PatchGuard.RequireMethod(extractor, "TryCreateItemOnProcessingLane",
            new[] { typeof(Ticks) }, typeof(void));
        MethodInfo update = PatchGuard.RequireMethod(extractor, nameof(ExtractorSimulation.Update),
            new[] { typeof(Ticks), typeof(Ticks) }, typeof(void));
        MethodInfo clear = PatchGuard.RequireMethod(extractor, nameof(ExtractorSimulation.ClearContent), Type.EmptyTypes,
            typeof(void));
        PatchGuard.RequireField(extractor, "ExtractionLane", typeof(BeltLane));
        PatchGuard.RequireField(extractor, "OutputLane", typeof(BeltLane));
        PatchGuard.RequireBody(update, "ExtractionLane", "OutputLane", "TryCreateItemOnProcessingLane");
        PatchGuard.RequireBody(clear, "TraverseLanes", "TryCreateItemOnProcessingLane");
        _startMining = AccessTools.MethodDelegate<Action<ExtractorSimulation, Ticks>>(startMining);

        var patch = typeof(ExtractorOutputBuffer);
        batch.Patch(update, prefix: new HarmonyMethod(patch, nameof(Update)) { priority = Priority.Low });
        batch.Patch(clear, prefix: new HarmonyMethod(patch, nameof(Clear)));
    }

    private static bool Update(ExtractorSimulation __instance, Ticks deltaTicks)
    {
        var extraction = __instance.ExtractionLane;
        var output = __instance.OutputLane;
        var buffer = extraction.NextLane as OutputBuffer;
        if (deltaTicks <= Ticks.Zero || (buffer == null && !ReferenceEquals(extraction.NextLane, output)))
            return true;

        var oldProgress = output.Progress_S;
        output.Update(deltaTicks);
        bool blocked = output.NextLane != null && output.HasItem &&
            output.Progress_S < oldProgress + deltaTicks * output.Speed.StepsPerTick;
        if (buffer == null && blocked)
        {
            buffer = new OutputBuffer(output);
            extraction.NextLane = buffer;
        }

        buffer?.BeginUpdate(blocked);
        extraction.Update(deltaTicks);
        if (extraction.IsEmpty)
            _startMining(__instance, buffer?.RemainingMiningTime ?? deltaTicks);
        if (buffer is { Count: 0 } && !blocked)
            extraction.NextLane = output;
        return false;
    }

    private static void Clear(ExtractorSimulation __instance)
    {
        if (__instance.ExtractionLane.NextLane is OutputBuffer buffer)
        {
            buffer.Clear();
            __instance.ExtractionLane.NextLane = __instance.OutputLane;
        }
    }

    private sealed class OutputBuffer : IItemReceiver
    {
        private const int Capacity = 3;
        private readonly BeltLane _output;
        private readonly Queue<IBeltItem> _items = new(Capacity);
        private bool _blocked;
        private bool _forwardToOutput;

        internal OutputBuffer(BeltLane output) => _output = output;
        internal int Count => _items.Count;
        internal void Clear() => _items.Clear();
        internal Ticks? RemainingMiningTime { get; private set; }
        private bool CanBuffer => _output.NextLane != null && (_blocked || Count != 0) && Count < Capacity;

        public Steps MaxStep_S => CanBuffer ? Steps.Zero :
            Count == 0 ? _output.MaxStep_S : Steps.Zero - LaneConstants.ItemSpacing;

        internal void BeginUpdate(bool blocked)
        {
            RemainingMiningTime = null;
            _blocked = blocked;

            // The visible output lane holds the oldest shape. Once it empties, ready shapes
            // can enter the receiver at the current tick without crossing the mining lane again.
            if (Count != 0 && _output.IsEmpty && _output.NextLane is { } receiver && receiver.CanAcceptItem(_items.Peek()))
                receiver.HandOverItem(_items.Dequeue(), Ticks.Zero);
        }

        public bool CanAcceptItem(IBeltItem item)
        {
            _forwardToOutput = Count == 0 && _output.CanAcceptItem(item);
            return _forwardToOutput || CanBuffer;
        }

        public void HandOverItem(IBeltItem item, Ticks remainingTicks)
        {
            RemainingMiningTime = remainingTicks;
            if (_forwardToOutput)
                _output.HandOverItem(item, remainingTicks);
            else
                _items.Enqueue(item);
        }
    }
}
