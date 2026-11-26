#if SHAPEZ2_WORKSHOP
using ILogger = Core.Logging.ILogger;
using UnityEngine;

namespace Shapez2Performance;

public sealed class WorkshopMod : IMod
{
    private readonly GameObject _host;
    private readonly WorkshopUpdate _update;

    public WorkshopMod(ILogger logger)
    {
        var log = new PerformanceLog(message => logger.Debug?.Log(message), message => logger.Info?.Log(message),
            message => logger.Warning?.Log(message), message => logger.Error?.Log(message));
        _host = new GameObject("Shapez 2 Performance");
        Object.DontDestroyOnLoad(_host);
        _update = _host.AddComponent<WorkshopUpdate>();
        try
        {
            _update.StartPerformance(log);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        try
        {
            _update.StopPerformance();
        }
        finally
        {
            Object.Destroy(_host);
        }
    }
}

internal sealed class WorkshopUpdate : MonoBehaviour
{
    private PerformanceRuntime? _runtime;

    internal void StartPerformance(PerformanceLog log)
    {
        _runtime = new PerformanceRuntime(log);
        _runtime.Start();
    }

    internal void StopPerformance()
    {
        var runtime = _runtime;
        _runtime = null;
        runtime?.Dispose();
    }

    private void Update() => _runtime?.Update();
    private void OnDestroy() => StopPerformance();
}
#else
using BepInEx;

namespace Shapez2Performance;

[BepInPlugin("mlj.shapez2.performance", "Shapez 2 Performance", PerformanceVersion.Value)]
public sealed class PerformancePlugin : BaseUnityPlugin
{
    private PerformanceRuntime? _runtime;

    private void Awake()
    {
        var log = new PerformanceLog(Logger.LogDebug, Logger.LogInfo, Logger.LogWarning, Logger.LogError);
        _runtime = new PerformanceRuntime(log);
        try
        {
            _runtime.Start();
        }
        catch
        {
            _runtime.Dispose();
            throw;
        }
    }

    private void Update() => _runtime?.Update();
    private void OnDestroy() => _runtime?.Dispose();
}
#endif
