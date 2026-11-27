using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace Shapez2Performance;

internal static class WindowsAccessibilityOnExit
{
    internal const string OriginalArgument = "--mlj-perf-original-exit-uia";

    private const string UnityPlayerSha256 = "826F0D671C0D3D7C852C32051A6EBD6A3D715D27E5323A5E34DBB33EEF407FDD";
    private const int NotifyUIADestroyRva = 0xB1CB80;
    private const int AccessibilityManagerRva = 0x21533C0;
    private const int WindowStateRva = 0x223D8B0;
    private const int ProviderRegisteredOffset = 0x28;
    private const int WindowHandleOffset = 0xE0;

    private static IntPtr _player;
    private static Task<(bool Matches, TimeSpan Elapsed, string? Error)>? _verification;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void NotifyUIADestroy();

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string moduleName);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint GetModuleFileNameW(IntPtr module, StringBuilder path, int capacity);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr window);

    internal static void Install(PerformanceLog log)
    {
        if (Application.platform != RuntimePlatform.WindowsPlayer || IntPtr.Size != 8 || Application.unityVersion != "6000.3.19f1")
            return;

        try
        {
            IntPtr player = GetModuleHandleW("UnityPlayer.dll");
            if (player == IntPtr.Zero)
                return;

            var path = new StringBuilder(32768);
            uint length = GetModuleFileNameW(player, path, path.Capacity);
            if (length == 0 || length >= path.Capacity)
                return;

            string filename = path.ToString();
            _verification = Task.Run(() => VerifyPlayer(filename));
            _player = player;
            Application.quitting += DisconnectProvider;
        }
        catch (Exception error)
        {
            log.LogWarning($"[exit] 无法接入 Unity 辅助功能清理。{error.GetBaseException().Message}");
        }
    }

    internal static void Uninstall()
    {
        Application.quitting -= DisconnectProvider;
        _verification = null;
        _player = IntPtr.Zero;
    }

    private static (bool Matches, TimeSpan Elapsed, string? Error) VerifyPlayer(string filename)
    {
        var timer = Stopwatch.StartNew();
        try
        {
            using var file = File.OpenRead(filename);
            using var sha256 = SHA256.Create();
            string fingerprint = BitConverter.ToString(sha256.ComputeHash(file)).Replace("-", "");
            return (fingerprint == UnityPlayerSha256, timer.Elapsed, null);
        }
        catch (Exception error)
        {
            return (false, timer.Elapsed, error.GetBaseException().Message);
        }
    }

    private static void DisconnectProvider()
    {
        if (_verification is not { } verification)
            return;

        try
        {
            long started = Stopwatch.GetTimestamp();
            var (matches, elapsed, error) = verification.GetAwaiter().GetResult();
            if (ExitTiming.Enabled)
                ExitTiming.Mark($"UIA 后台校验 {elapsed.TotalMilliseconds:F2} 毫秒，退出等待 {(Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency:F2} 毫秒");
            if (error != null)
                TimingProbe.Log?.LogWarning($"[exit] 无法校验 UnityPlayer.dll。{error}");
            if (!matches)
                return;

            IntPtr manager = Marshal.ReadIntPtr(_player, AccessibilityManagerRva);
            if (manager == IntPtr.Zero || Marshal.ReadByte(manager, ProviderRegisteredOffset) == 0)
                return;
            IntPtr windowState = Marshal.ReadIntPtr(_player, WindowStateRva);
            if (windowState == IntPtr.Zero || !IsWindow(Marshal.ReadIntPtr(windowState, WindowHandleOffset)))
                return;

            // Unity 的原生析构会在窗口状态释放后查找 HWND。提前注销 UIA 会清除注册标记。
            var notifyDestroy = Marshal.GetDelegateForFunctionPointer<NotifyUIADestroy>(IntPtr.Add(_player, NotifyUIADestroyRva));
            var timer = Stopwatch.StartNew();
            notifyDestroy();
            TimingProbe.Log?.LogInfo($"[exit] 已注销 Unity 的 Windows 辅助功能接口，耗时 {timer.Elapsed.TotalMilliseconds:F2} 毫秒。");
        }
        catch (Exception exception)
        {
            TimingProbe.Log?.LogWarning($"[exit] Unity 辅助功能清理失败。{exception.GetBaseException().Message}");
        }
    }
}
