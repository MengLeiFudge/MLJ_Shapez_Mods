using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Shapez2Performance;

internal static class WindowsAccessibilityOnExit
{
    private const string UnityPlayerSha256 = "826F0D671C0D3D7C852C32051A6EBD6A3D715D27E5323A5E34DBB33EEF407FDD";
    private const int NotifyUIADestroyRva = 0xB1CB80;
    private const int AccessibilityManagerRva = 0x21533C0;
    private const int WindowStateRva = 0x223D8B0;
    private const int ProviderRegisteredOffset = 0x28;
    private const int WindowHandleOffset = 0xE0;

    private static IntPtr _player;
    private static NotifyUIADestroy? _notifyDestroy;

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
            using var file = File.OpenRead(path.ToString());
            using var sha256 = SHA256.Create();
            string fingerprint = BitConverter.ToString(sha256.ComputeHash(file)).Replace("-", "");
            if (fingerprint != UnityPlayerSha256)
                return;

            _notifyDestroy = Marshal.GetDelegateForFunctionPointer<NotifyUIADestroy>(IntPtr.Add(player, NotifyUIADestroyRva));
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
        _notifyDestroy = null;
        _player = IntPtr.Zero;
    }

    private static void DisconnectProvider()
    {
        if (_notifyDestroy is not { } notifyDestroy)
            return;

        IntPtr manager = Marshal.ReadIntPtr(_player, AccessibilityManagerRva);
        if (manager == IntPtr.Zero || Marshal.ReadByte(manager, ProviderRegisteredOffset) == 0)
            return;
        IntPtr windowState = Marshal.ReadIntPtr(_player, WindowStateRva);
        if (windowState == IntPtr.Zero || !IsWindow(Marshal.ReadIntPtr(windowState, WindowHandleOffset)))
            return;

        // Unity 的原生析构会在窗口状态释放后查找 HWND。该函数在窗口仍有效时注销 UIA，
        // 并清除注册标记，让后面的析构跳过重复注销。
        var timer = Stopwatch.StartNew();
        notifyDestroy();
        TimingProbe.Log?.LogInfo($"[exit] 已注销 Unity 的 Windows 辅助功能接口，耗时 {timer.Elapsed.TotalMilliseconds:F2} 毫秒。");
    }
}
