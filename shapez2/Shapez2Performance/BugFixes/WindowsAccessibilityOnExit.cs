using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Shapez2Performance;

internal static class WindowsAccessibilityOnExit
{
    internal const string OriginalArgument = "--mlj-perf-original-exit-uia";

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentProcessId();

    [DllImport("UIAutomationCore.dll", ExactSpelling = true)]
    private static extern int UiaDisconnectAllProviders();

    [DllImport("UIAutomationCore.dll", ExactSpelling = true)]
    private static extern IntPtr UiaReturnRawElementProvider(IntPtr window, IntPtr wParam, IntPtr lParam, IntPtr provider);

    internal static bool IsApplicable => Application.platform == RuntimePlatform.WindowsPlayer &&
        RuntimeInformation.ProcessArchitecture == Architecture.X64;

    internal static void Install(PatchBatch batch)
    {
        batch.OnCommit(() => Application.quitting += DisconnectProvider, Uninstall);
    }

    internal static void Uninstall()
    {
        Application.quitting -= DisconnectProvider;
    }

    private static void DisconnectProvider()
    {
        if (WindowsAccessibilityLayout.GetModuleHandleW("UIAutomationCore.dll") == IntPtr.Zero)
            return;

        var timer = Stopwatch.StartNew();
        try
        {
            if (!WindowsAccessibilityLayout.TryFind(out var layout))
            {
                TimingProbe.Log?.LogInfo("[exit] Unity 的 Windows 辅助功能清理结构未通过校验，沿用引擎清理。");
                return;
            }
            if (!WindowsAccessibilityLayout.TryReadPointer(layout.Manager, out var manager) ||
                manager == IntPtr.Zero || !WindowsAccessibilityLayout.TryReadByte(IntPtr.Add(manager, layout.RegisteredOffset), out byte registered) ||
                registered != 1)
                return;

            IntPtr flag = IntPtr.Add(manager, layout.RegisteredOffset);
            if (!WindowsAccessibilityLayout.TryReadPointer(layout.WindowState, out var windowState) ||
                windowState == IntPtr.Zero || !WindowsAccessibilityLayout.TryReadPointer(IntPtr.Add(windowState, layout.WindowOffset), out var window) ||
                window == IntPtr.Zero || GetWindowThreadProcessId(window, out uint processId) != GetCurrentThreadId() ||
                processId != GetCurrentProcessId() || !WindowsAccessibilityLayout.TryClearRegistration(flag))
            {
                TimingProbe.Log?.LogWarning("[exit] 无法确认 Unity 辅助功能窗口或注册字段，沿用引擎清理。");
                return;
            }

            // 与 Unity 的清理顺序一致。提前清零让原生退出跳过整段清理，避免嵌套消息循环访问已释放的状态。
            int result = UiaDisconnectAllProviders();
            UiaReturnRawElementProvider(window, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (result < 0)
                TimingProbe.Log?.LogWarning($"[exit] Windows 辅助功能断开返回 0x{result:X8}。");
            else
                TimingProbe.Log?.LogInfo($"[exit] 已提前注销 Unity 的 Windows 辅助功能接口，含结构校验 {timer.Elapsed.TotalMilliseconds:F2} 毫秒。");
        }
        catch (Exception exception)
        {
            TimingProbe.Log?.LogWarning($"[exit] Unity 辅助功能清理失败。{exception.GetBaseException().Message}");
        }
    }
}
