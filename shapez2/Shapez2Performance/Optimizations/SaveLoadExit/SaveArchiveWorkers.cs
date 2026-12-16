using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace Shapez2Performance;

internal static class SaveArchiveWorkers
{
    internal const string PerformanceCoresArgument = "--mlj-perf-save-archive-p-cores";
    internal const string AllCoresArgument = "--mlj-perf-save-archive-all-cores";

    private static readonly string[] Arguments = Environment.GetCommandLineArgs();
    private static readonly bool PerformanceOnly = Arguments.LastOrDefault(arg => arg is PerformanceCoresArgument or AllCoresArgument)
        == PerformanceCoresArgument;
    internal static readonly bool SerialCompression = Arguments.Contains(SaveCompression.SerialArgument, StringComparer.Ordinal);

    internal static void Run(int count, Action<int> process, int maxWorkers = int.MaxValue)
    {
        int processorCount = Math.Min(Environment.ProcessorCount, maxWorkers);
        uint[]? performanceCores = PerformanceOnly ? GetPerformanceCores() : null;
        if (performanceCores != null && RunWorkers(count, Math.Min(processorCount, performanceCores.Length), process, performanceCores))
            return;
        RunWorkers(count, processorCount, process, null);
    }

    private static bool RunWorkers(int count, int workerCount, Action<int> process, uint[]? cpuSets)
    {
        int next = -1;
        int affinityFailed = 0;
        ExceptionDispatchInfo? failure = null;
        var workers = new Thread[Math.Min(count, workerCount)];
        int started = 0;
        try
        {
            for (; started < workers.Length; started++)
            {
                workers[started] = new Thread(Consume) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
                workers[started].Start();
            }
        }
        finally
        {
            for (int i = 0; i < started; i++)
                workers[i].Join();
        }
        failure?.Throw();
        return affinityFailed == 0;

        void Consume()
        {
            try
            {
                if (cpuSets != null && !SelectCpuSets(cpuSets))
                {
                    Volatile.Write(ref affinityFailed, 1);
                    return;
                }
                while (Volatile.Read(ref failure) == null && Volatile.Read(ref affinityFailed) == 0)
                {
                    int index = Interlocked.Increment(ref next);
                    if (index >= count)
                        return;
                    process(index);
                }
            }
            catch (Exception error)
            {
                Interlocked.CompareExchange(ref failure, ExceptionDispatchInfo.Capture(error), null);
            }
        }
    }

    private static uint[]? GetPerformanceCores()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return null;
        try
        {
            IntPtr process = GetCurrentProcess();
            GetSystemCpuSetInformation(null, 0, out uint required, process, 0);
            if (required == 0 || required > int.MaxValue)
                return null;
            var buffer = new byte[(int)required];
            if (!GetSystemCpuSetInformation(buffer, required, out uint written, process, 0) || written > required)
                return null;

            var fastest = new List<uint>();
            int lowestClass = byte.MaxValue;
            int highestClass = -1;
            for (int offset = 0; offset < written;)
            {
                var record = buffer.AsSpan(offset, (int)written - offset);
                if (record.Length < 8)
                    return null;
                uint size = BinaryPrimitives.ReadUInt32LittleEndian(record);
                uint type = BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(4));
                if (size < 8 || size > record.Length)
                    return null;
                offset += (int)size;
                if (type != 0)
                    continue;
                if (size < 20)
                    return null;

                // SYSTEM_CPU_SET_INFORMATION.CpuSet 的头部位置与处理器组大小无关。
                byte flags = record[19];
                if ((flags & 6) == 2)
                    continue;
                int efficiencyClass = record[18];
                lowestClass = Math.Min(lowestClass, efficiencyClass);
                if (efficiencyClass > highestClass)
                {
                    fastest.Clear();
                    highestClass = efficiencyClass;
                }
                if (efficiencyClass == highestClass)
                    fastest.Add(BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(8)));
            }
            return highestClass > lowestClass ? fastest.ToArray() : null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static bool SelectCpuSets(uint[] cpuSets)
    {
        try { return SetThreadSelectedCpuSets(GetCurrentThread(), cpuSets, (uint)cpuSets.Length); }
        catch (EntryPointNotFoundException) { return false; }
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemCpuSetInformation([Out] byte[]? information, uint length, out uint returnedLength, IntPtr process, uint flags);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetThreadSelectedCpuSets(IntPtr thread, uint[] cpuSets, uint count);
}
