using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using RiseMonitor.Core;

namespace RiseMonitor.Hardware;

internal static class DriverProbe
{
    public const string InstallerSha256 = "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";
    public static bool IsAdministrator => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public static DriverInfo Inspect()
    {
        string? version = null;
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
            version = key?.GetValue("DisplayVersion") as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException) { }
        // This checks that the device can actually be opened, beyond the uninstall registry entry.
        // It does not issue hardware commands or install/start a service.
        using var device = CreateFile(@"\\?\GLOBALROOT\Device\PawnIO", 3, 3, 0, 3, 0x80, 0);
        var status = !device.IsInvalid ? "accessible" : Marshal.GetLastWin32Error() == 5 ? "access-denied" : "unavailable";
        return new(IsAdministrator, version, status);
    }

    public static Process? Install()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Drivers", "PawnIO_setup_2.2.0.exe");
        using (var stream = File.OpenRead(path))
            if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(InstallerSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("PawnIO kurucusunun bütünlüğü doğrulanamadı.");
        return Process.Start(new ProcessStartInfo(path)
        {
            UseShellExecute = false, CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden, Arguments = "-install -silent"
        });
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);
}
