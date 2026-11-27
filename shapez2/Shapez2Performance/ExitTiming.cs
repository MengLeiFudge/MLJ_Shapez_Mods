using System;

namespace Shapez2Performance;

internal static class ExitTiming
{
    internal const string Argument = "--mlj-perf-exit-timing";
    internal static bool Enabled { get; set; }

    internal static void Mark(string stage)
    {
        if (Enabled)
            TimingProbe.Log?.LogInfo($"[exit timing] {DateTimeOffset.UtcNow:O} {stage}");
    }
}
