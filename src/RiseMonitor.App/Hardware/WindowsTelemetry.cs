using System.Runtime.InteropServices;
using RiseMonitor.Core;

namespace RiseMonitor.Hardware;

internal sealed class WindowsTelemetry
{
    private ulong? previousIdle, previousTotal;
    public void Supplement(List<RawDevice> devices, InventoryDevice[] inventory, List<Issue> issues)
    {
        var now = DateTimeOffset.UtcNow;
        if (GetActiveProcessorCount(0xffff) <= 64 && GetSystemTimes(out var idle, out var kernel, out var user))
        {
            ulong total = kernel + user;
            double? load = previousTotal.HasValue && total > previousTotal && idle >= previousIdle && idle - previousIdle <= total - previousTotal
                ? 100.0 * (1.0 - (double)(idle - previousIdle!.Value) / (total - previousTotal.Value)) : null;
            previousIdle = idle; previousTotal = total;
            TelemetryFallback.Cpu(devices, inventory, load, now);
        }
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (GlobalMemoryStatusEx(ref status)) TelemetryFallback.Memory(devices, status.TotalPhys, status.AvailPhys, now);
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual; }
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll")] private static extern uint GetActiveProcessorCount(ushort group);
}
