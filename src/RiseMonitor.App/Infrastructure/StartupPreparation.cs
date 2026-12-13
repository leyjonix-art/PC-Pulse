using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using RiseMonitor.Core;
using RiseMonitor.Hardware;

namespace RiseMonitor.Infrastructure;

internal sealed record PreparationState(string Message, bool Complete = false, bool Attention = false);

// Runs before hardware is opened. Dependencies are injectable so recovery can be
// checked without installing a real driver or changing the test PC's firewall.
internal sealed class StartupPreparation(string dataDirectory, int port,
    Func<DriverInfo>? inspect = null, Func<CancellationToken, Task<int>>? install = null,
    Func<CancellationToken, Task>? network = null)
{
    private PreparationState state = new("Sistem hazırlanıyor…");
    public PreparationState State => Volatile.Read(ref state);
    private void Set(string message, bool complete = false, bool attention = false) =>
        Volatile.Write(ref state, new(message, complete, attention));

    public async Task RunAsync(CancellationToken cancellation)
    {
        string? warning = null;
        try
        {
            Set("Sensör erişimi kontrol ediliyor…");
            var driver = (inspect ?? DriverProbe.Inspect)();
            if (!driver.Administrator)
                warning = "Tam sensör erişimi için yönetici izni gerekiyor.";
            else if (driver.Status != "accessible")
            {
                Set("Sensör sürücüsü hazırlanıyor…");
                int result = await (install ?? InstallAsync)(cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (result == 3010) warning = "Sensör kurulumu için Windows'u yeniden başlatın.";
                else if (result != 0) warning = "Sensör kurulumu tamamlanamadı. Uygulamayı yeniden açın.";
                else if ((inspect ?? DriverProbe.Inspect)().Status != "accessible")
                    warning = "Tam sensör erişimi için Windows'u yeniden başlatın.";
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            Files.Log(dataDirectory, "automatic-driver", ex);
            warning = "Bazı sensörler hazırlanamadı. Kullanılabilir okumalar devam eder.";
        }
        cancellation.ThrowIfCancellationRequested();
        try
        {
            Set("Yerel bağlantı hazırlanıyor…");
            await (network ?? ConfigureNetworkAsync)(cancellation);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            Files.Log(dataDirectory, "automatic-network", ex);
            warning ??= "Telefon bağlantısı için Windows'ta Özel ağ izni gerekiyor.";
        }
        Set(warning ?? "Hazırlık tamamlandı", complete: true, attention: warning is not null);
    }

    private static async Task<int> InstallAsync(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var installer = DriverProbe.Install() ?? throw new IOException("Sürücü kurulumu başlatılamadı.");
        // Closing the launcher stops waiting, but does not kill an installer
        // halfway through a driver update. Never automatically reboot Windows.
        await installer.WaitForExitAsync(cancellation);
        return installer.ExitCode;
    }

    private async Task ConfigureNetworkAsync(CancellationToken cancellation)
    {
        var executable = Environment.ProcessPath!;
        if (!DriverProbe.IsAdministrator || Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return;
        var name = NetworkRuleName(executable);
        var settings = new[] { "dir=in", "action=allow", "program=" + executable, "enable=yes", "profile=private", "remoteip=localsubnet", "protocol=TCP", "localport=" + port };
        int updated = await Netsh(["advfirewall", "firewall", "set", "rule", "name=" + name, "new", ..settings], cancellation);
        if (updated != 0 && await Netsh(["advfirewall", "firewall", "add", "rule", "name=" + name, ..settings], cancellation) != 0)
            throw new IOException("Yerel ağ kuralı hazırlanamadı.");
    }

    private static string NetworkRuleName(string executable) => "Diviia Monitor - Private LAN " +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(executable.ToUpperInvariant())))[..10];

    // Called by the uninstaller before files are removed. Leave rules for other copies alone.
    internal static Task<int> RemoveNetworkRuleAsync() => Netsh(
        ["advfirewall", "firewall", "delete", "rule", "name=" + NetworkRuleName(Environment.ProcessPath!)], CancellationToken.None);

    private static async Task<int> Netsh(string[] arguments, CancellationToken cancellation)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netsh.exe"))
        { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Ağ hazırlığı başlatılamadı.");
        var output = process.StandardOutput.ReadToEndAsync(cancellation);
        var error = process.StandardError.ReadToEndAsync(cancellation);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        try { await process.WaitForExitAsync(limit.Token); }
        catch { if (!process.HasExited) process.Kill(); throw; }
        await Task.WhenAll(output, error);
        return process.ExitCode;
    }
}
