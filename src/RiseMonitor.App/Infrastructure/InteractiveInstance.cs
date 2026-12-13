using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RiseMonitor.Infrastructure;

internal sealed class InteractiveInstance : IDisposable
{
    private readonly Mutex mutex;
    public bool Acquired { get; }
    public InteractiveInstance(TimeSpan timeout, string name = @"Local\RiseMonitor2.Interactive")
    {
        mutex = new Mutex(false, name);
        try { Acquired = mutex.WaitOne(timeout); }
        catch (AbandonedMutexException) { Acquired = true; }
    }
    public static void ShowExisting()
    {
        foreach (var process in Process.GetProcessesByName("RiseMonitor"))
        {
            using (process)
            {
                try
                {
                    if (process.Id == Environment.ProcessId || process.MainWindowHandle == IntPtr.Zero) continue;
                    if (IsIconic(process.MainWindowHandle)) ShowWindow(process.MainWindowHandle, 9);
                    SetForegroundWindow(process.MainWindowHandle);
                    return;
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }
    }
    public void Dispose() { if (Acquired) mutex.ReleaseMutex(); mutex.Dispose(); }
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
}
