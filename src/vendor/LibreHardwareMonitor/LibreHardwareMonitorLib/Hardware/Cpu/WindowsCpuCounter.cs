// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
// Rise Monitor: Windows counters bound to the actual group/thread of each CPU package.
using System;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LibreHardwareMonitor.Hardware.Cpu;

internal sealed class WindowsCpuCounter : IDisposable
{
    private readonly QueryHandle _query;
    private readonly IntPtr[] _counters;
    public bool Available { get; }

    public WindowsCpuCounter(CpuId[][] topology)
    {
        var threads = topology.SelectMany(core => core).ToArray();
        _counters = new IntPtr[threads.Length];
        var paths = BuildPaths(topology);
        if (threads.Length == 0 || paths.Distinct().Count() != threads.Length || threads.Any(t => t.Group < 0 || t.Group > ushort.MaxValue || t.Thread < 0 || t.Thread >= 64)) return;
        if (PdhOpenQuery(null, UIntPtr.Zero, out _query) != 0 || _query.IsInvalid) return;
        for (int i = 0; i < threads.Length; i++)
        {
            if (PdhAddEnglishCounter(_query, paths[i], UIntPtr.Zero, out _counters[i]) != 0) return;
        }
        Available = threads.Length > 0 && PdhCollectQueryData(_query) == 0;
    }

    public double?[] Read()
    {
        var values = new double?[_counters.Length];
        if (!Available || PdhCollectQueryData(_query) != 0) return values;
        for (int i = 0; i < values.Length; i++)
        {
            // Do not cap invalid values into a plausible percentage.
            if (PdhGetFormattedCounterValue(_counters[i], 0x200 | 0x8000, out _, out var reading) == 0 &&
                reading.Status <= 1 && !double.IsNaN(reading.Value) && !double.IsInfinity(reading.Value) && reading.Value >= 0 && reading.Value <= 100)
                values[i] = reading.Value;
        }
        return values;
    }

    internal static string[] BuildPaths(CpuId[][] topology) => topology.SelectMany(core => core)
        .Select(t => "\\Processor Information(" + t.Group.ToString(CultureInfo.InvariantCulture) + "," + t.Thread.ToString(CultureInfo.InvariantCulture) + ")\\% Processor Time").ToArray();

    public void Dispose() => _query?.Dispose();
    [StructLayout(LayoutKind.Explicit, Size = 16)] private struct CounterValue
    {
        [FieldOffset(0)] public uint Status;
        [FieldOffset(8)] public double Value;
    }
    private sealed class QueryHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public QueryHandle() : base(true) { }
        protected override bool ReleaseHandle() => PdhCloseQuery(handle) == 0;
    }
    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQuery(string source, UIntPtr data, out QueryHandle query);
    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounter(QueryHandle query, string path, UIntPtr data, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(QueryHandle query);
    [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out CounterValue value);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);
}
