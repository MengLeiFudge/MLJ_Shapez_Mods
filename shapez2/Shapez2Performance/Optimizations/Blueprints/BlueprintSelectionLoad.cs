using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Importer;
using Game.Core.Coordinates;

namespace Shapez2Performance;

internal static class BlueprintSelectionLoad
{
    private static Request? _current;
    private static Request? _queued;
    private static Task<BlueprintCandidate>? _working;
    private static string _metadata = "";
    private static int _version;

    internal static bool IsPending => _current != null || _queued != null;

    internal static void RequestPreview(LibraryBlueprintFile file, IBlueprintStarter starter, GridRotation? rotation, PerformanceLog log)
    {
        Cancel();
        _queued = new Request(file, starter, rotation, log);
        StartQueued();
    }

    internal static void Cancel()
    {
        _current = null;
        _queued = null;
    }

    private static void StartQueued()
    {
        if (_working != null || _queued is not { } request)
            return;
        _queued = null;
        try
        {
            _working = request.File.Prepare(out _metadata, out _version);
            _current = request;
        }
        catch (Exception e)
        {
            Fail(request, e);
        }
    }

    internal static void Update()
    {
        if (_working is not { IsCompleted: true } completed)
            return;
        Request? request = _current;
        _working = null;
        _current = null;
        try
        {
            BlueprintCandidate candidate = completed.GetAwaiter().GetResult();
            if (request != null)
            {
                IAnnotatedBlueprint blueprint = request.File.AcceptPrepared(candidate, _metadata, _version);
                BlueprintToolbarIdentity.StartPrepared(request.Starter, blueprint, request.Rotation, request.ToolbarOrigin);
                request.Log.LogInfo($"[blueprint library] 点选到启动预览 {request.Timer.Elapsed.TotalMilliseconds:F2} 毫秒。{request.File.Entry.Title}");
            }
        }
        catch (Exception e)
        {
            if (request != null)
                Fail(request, e);
        }
        finally
        {
            StartQueued();
        }
    }

    private static void Fail(Request request, Exception error)
    {
        request.Log.LogWarning($"[blueprint library] 无法加载蓝图。{request.File.Entry.Title}。{error.GetBaseException().Message}");
        OnDemandBlueprintLibrary.ShowLoadError(request.Starter, error);
    }

    private sealed class Request
    {
        internal readonly LibraryBlueprintFile File;
        internal readonly IBlueprintStarter Starter;
        internal readonly GridRotation? Rotation;
        internal readonly WeakReference<object>? ToolbarOrigin = BlueprintToolbarIdentity.RequestOrigin;
        internal readonly PerformanceLog Log;
        internal readonly Stopwatch Timer = Stopwatch.StartNew();

        internal Request(LibraryBlueprintFile file, IBlueprintStarter starter, GridRotation? rotation, PerformanceLog log)
        {
            File = file;
            Starter = starter;
            Rotation = rotation;
            Log = log;
        }
    }
}
