using System;

namespace Shapez2Performance;

internal sealed class PerformanceLog
{
    internal readonly Action<string> LogDebug;
    internal readonly Action<string> LogInfo;
    internal readonly Action<string> LogWarning;
    internal readonly Action<string> LogError;

    internal PerformanceLog(Action<string> debug, Action<string> info, Action<string> warning, Action<string> error)
    {
        LogDebug = debug;
        LogInfo = info;
        LogWarning = warning;
        LogError = error;
    }
}
