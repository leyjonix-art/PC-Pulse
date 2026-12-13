using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using RiseMonitor.Hardware;
using RiseMonitor.Infrastructure;
using RiseMonitor.Ui;
using RiseMonitor.Web;

namespace RiseMonitor;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string? Option(string name) => args.FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..];
        if (args.Contains("--remove-network-rule"))
        {
            if (!DriverProbe.IsAdministrator) return 1;
            try { return StartupPreparation.RemoveNetworkRuleAsync().GetAwaiter().GetResult(); }
            catch (Exception) { return 1; }
        }
        if (args.Contains("--sensor-worker"))
            return SensorWorker.Run(Option("--worker-dir") ?? throw new ArgumentException("worker-dir"), int.Parse(Option("--parent") ?? "0"),
                Option("--isolation") is { } plan ? JsonSerializer.Deserialize<Core.WorkerIsolationPlan>(plan, Core.JsonData.Options) : null);
        var data = Option("--data-dir") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RiseMonitor2");
        Directory.CreateDirectory(data);
        try
        {
            var interactive = Option("--fixture") is null && Option("--headless-seconds") is null && Option("--capture-window") is null;
            // The manifest covers EXE launches. Also cover development launches through dotnet.
            if (interactive && !DriverProbe.IsAdministrator)
            {
                var elevate = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
                if (Path.GetFileNameWithoutExtension(elevate.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                    elevate.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
                foreach (var argument in args) elevate.ArgumentList.Add(argument);
                if (Option("--data-dir") is null) elevate.ArgumentList.Add("--data-dir=" + data);
                try { Process.Start(elevate); return 0; }
                catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { return 0; }
            }
            using var instance = interactive ? new InteractiveInstance(TimeSpan.FromSeconds(args.Contains("--elevation-handoff") ? 10 : 1)) : null;
            if (instance is { Acquired: false }) { InteractiveInstance.ShowExisting(); return 0; }
            ApplicationConfiguration.Initialize();
            using var supervisor = new SensorSupervisor(data, Option("--fixture"));
            var server = new DashboardServer(supervisor);
            using var startupStop = new CancellationTokenSource();
            Task? startup = null;
            try
            {
                server.StartAsync(int.TryParse(Option("--port"), out var port) ? port : 5177).GetAwaiter().GetResult();
                var connection = Option("--connection-file") ?? (interactive ? Path.Combine(data, "current-connection.json") : null);
                void SaveConnection()
                {
                    if (connection is null) return;
                    try { Files.AtomicJson(Path.GetFullPath(connection), new { url = server.LocalUrl, api = server.ApiUrl,
                        lan = DashboardServer.NetworkAddresses().Select(a => server.Url(a.Address)), processId = Environment.ProcessId }); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Files.Log(data, "connection-file", ex); }
                }
                SaveConnection();
                var preparation = interactive ? new StartupPreparation(data, server.Port) : null;
                if (preparation is null) supervisor.Start();
                else startup = Task.Run(async () =>
                {
                    try
                    {
                        await preparation.RunAsync(startupStop.Token);
                        if (!startupStop.IsCancellationRequested) supervisor.Start();
                    }
                    catch (OperationCanceledException) when (startupStop.IsCancellationRequested) { }
                });
                if (int.TryParse(Option("--headless-seconds"), out var seconds) && seconds > 0)
                {
                    Thread.Sleep(TimeSpan.FromSeconds(seconds));
                    if (Option("--snapshot-file") is { } snapshot) Files.AtomicJson(Path.GetFullPath(snapshot), supervisor.Snapshot);
                }
                else
                {
                    using var form = new MainForm(server, supervisor, preparation, SaveConnection);
                    if (Option("--capture-window") is { } image)
                    {
                        form.StartPosition = FormStartPosition.Manual;
                        form.Location = new(-10000, -10000);
                        form.ShowInTaskbar = false;
                        form.Show();
                        var wait = Stopwatch.StartNew();
                        while (supervisor.Snapshot.State == "starting" && wait.Elapsed < TimeSpan.FromSeconds(3))
                        { Application.DoEvents(); Thread.Sleep(30); }
                        Application.DoEvents();
                        form.RefreshState();
                        using var bitmap = new Bitmap(form.Width, form.Height);
                        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                        bitmap.Save(Path.GetFullPath(image));
                        form.Close();
                    }
                    else Application.Run(form);
                }
            }
            finally
            {
                startupStop.Cancel();
                startup?.GetAwaiter().GetResult();
                server.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            return 0;
        }
        catch (Exception ex)
        {
            Files.Log(data, "startup", ex);
            if (!args.Any(a => a.StartsWith("--headless", StringComparison.Ordinal)))
                MessageBox.Show("Diviia Monitör açılamadı.\n\n" + ex.Message + "\n\nAyrıntılar: " + Path.Combine(data, "events.log"), "Rise Monitor", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}
