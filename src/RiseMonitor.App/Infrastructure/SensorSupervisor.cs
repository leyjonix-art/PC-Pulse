using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using RiseMonitor.Core;

namespace RiseMonitor.Infrastructure;

internal sealed record WorkerTiming
{
    public TimeSpan StartupTimeout { get; init; } = TimeSpan.FromSeconds(75);
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(200);
    public int ShutdownMilliseconds { get; init; } = 2000;
    public TimeSpan RetryBase { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan RetryMaximum { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan IsolatedRetryInterval { get; init; } = TimeSpan.FromMinutes(5);
}

internal sealed class SensorSupervisor(string dataDirectory, string? fixturePath = null,
    WorkerTiming? timing = null, Func<string, WorkerIsolationPlan, Process>? spawn = null) : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly WorkerRecovery recovery = new();
    private readonly WorkerTiming policy = timing ?? new();
    private Task? task;
    private RawSnapshot? last;
    private Issue? hostIssue;
    private int restarts;
    private int restartRequested;

    public MonitorSnapshot Snapshot => SnapshotBuilder.Build(Volatile.Read(ref last), DateTimeOffset.UtcNow, restarts, Volatile.Read(ref hostIssue));
    public RawSnapshot? Raw => Volatile.Read(ref last);
    internal WorkerIsolationPlan Isolation => recovery.Plan;
    public void Start() => task = Task.Run(Run);
    public void Restart(bool retryIsolated = true) => Interlocked.Exchange(ref restartRequested, retryIsolated ? 2 : 1);

    private async Task Run()
    {
        try
        {
            if (fixturePath is not null)
            {
                var original = JsonSerializer.Deserialize<RawSnapshot>(File.ReadAllText(fixturePath), JsonData.Options) ?? throw new InvalidDataException("Empty fixture");
                Validate(original);
                while (!stop.IsCancellationRequested)
                {
                    var now = DateTimeOffset.UtcNow;
                    Volatile.Write(ref last, original with
                    {
                        Timestamp = now,
                        Devices = original.Devices.Select(d => d with { Sensors = d.Sensors.Select(s => s with { ObservedAt = now }).ToArray() }).ToArray(),
                        Issues = [..original.Issues, new("simulation", "TEST VERİSİ — canlı donanım ölçümü değildir.")]
                    });
                    await Task.Delay(1000, stop.Token);
                }
                return;
            }
            while (!stop.IsCancellationRequested)
            {
                bool requested = false;
                var runDirectory = Path.Combine(dataDirectory, "sessions", Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(runDirectory);
                    var rawPath = Path.Combine(runDirectory, "raw.json");
                    using var lifetime = new WorkerLifetime();
                    using var child = (spawn ?? StartChild)(runDirectory, recovery.Plan);
                    try { lifetime.Attach(child); }
                    catch { if (!child.HasExited) child.Kill(true); throw; }
                    var started = DateTimeOffset.UtcNow;
                    var lastReceived = started;
                    var lastWrite = DateTime.MinValue;
                    bool ready = false;
                    WorkerCheckpoint? checkpoint = null;
                    try
                    {
                        while (!stop.IsCancellationRequested && !child.HasExited)
                        {
                            if (ready && (recovery.Plan.Groups.Length > 0 || recovery.Plan.Devices.Length > 0) &&
                                DateTimeOffset.UtcNow - started > policy.IsolatedRetryInterval)
                            {
                                requested = true;
                                recovery.Reset();
                                break;
                            }
                            int restart = Interlocked.Exchange(ref restartRequested, 0);
                            if (restart != 0)
                            {
                                requested = true;
                                if (restart == 2) recovery.Reset();
                                break;
                            }
                            try
                            {
                                var writeTime = File.GetLastWriteTimeUtc(rawPath);
                                if (File.Exists(rawPath) && writeTime != lastWrite && new FileInfo(rawPath).Length < 32_000_000)
                                {
                                    var read = JsonSerializer.Deserialize<RawSnapshot>(File.ReadAllText(rawPath), JsonData.Options);
                                    if (read is not null)
                                    {
                                        Validate(read);
                                        Volatile.Write(ref last, read);
                                        Volatile.Write(ref hostIssue, null);
                                        lastReceived = DateTimeOffset.UtcNow;
                                        lastWrite = writeTime;
                                        ready = read.Ready;
                                        if (ready) recovery.Healthy(lastReceived);
                                    }
                                }
                            }
                            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
                            {
                                Files.Log(dataDirectory, "read-snapshot", ex);
                            }
                            if ((!ready && DateTimeOffset.UtcNow - started > policy.StartupTimeout) ||
                                (ready && DateTimeOffset.UtcNow - lastReceived > policy.StallTimeout)) break;
                            await Task.Delay(policy.PollInterval, stop.Token);
                        }
                        if (!requested && !stop.IsCancellationRequested) checkpoint = ReadCheckpoint(runDirectory);
                    }
                    finally
                    {
                        try { File.WriteAllText(Path.Combine(runDirectory, "stop"), "stop"); }
                        catch (IOException ex) { Files.Log(dataDirectory, "stop-file", ex); }
                        if (!child.HasExited && !child.WaitForExit(policy.ShutdownMilliseconds)) child.Kill(true);
                    }
                    if (stop.IsCancellationRequested) break;
                    if (!requested && recovery.Failed(checkpoint)) Files.Log(dataDirectory, "isolated-repeating-operation:" + JsonSerializer.Serialize(recovery.Plan, JsonData.Options));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (stop.IsCancellationRequested) break;
                    Volatile.Write(ref hostIssue, new("worker-start", "Sensör okuyucu yeniden başlatılıyor.", ex.Message));
                    Files.Log(dataDirectory, "worker-start", ex);
                }
                if (stop.IsCancellationRequested) break;
                Interlocked.Increment(ref restarts);
                Volatile.Write(ref hostIssue, new("worker-restart", requested ? "Sensörler yeniden taranıyor." : "Sensör okuyucu yanıt vermedi; yeniden başlatılıyor."));
                Files.Log(dataDirectory, requested ? "requested-rescan" : "worker-restart");
                TrimSessions(runDirectory);
                if (!requested)
                {
                    var delay = Math.Min(policy.RetryMaximum.TotalMilliseconds, policy.RetryBase.TotalMilliseconds * Math.Pow(2, Math.Min(restarts - 1, 5)));
                    await Task.Delay(TimeSpan.FromMilliseconds(delay), stop.Token);
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Volatile.Write(ref hostIssue, new("supervisor", "Sensör okuyucu başlatılamadı. PC uygulamasını yeniden açın.", ex.Message));
            Files.Log(dataDirectory, "supervisor", ex);
        }
    }

    private static void Validate(RawSnapshot raw)
    {
        if (raw.Devices is null || raw.Inventory is null || raw.Issues is null || raw.Driver is null ||
            raw.Devices.Any(d => d is null || d.Id is null || d.Name is null || d.Category is null || d.Sensors is null || d.Properties is null ||
                d.Sensors.Any(s => s is null || s.Id is null || s.Name is null || s.HardwareId is null || s.Type is null)) ||
            raw.Inventory.Any(d => d is null || d.Id is null || d.Name is null || d.Category is null || d.Properties is null) ||
            raw.Issues.Any(i => i is null || i.Code is null || i.Message is null))
            throw new InvalidDataException("Incomplete sensor snapshot");
    }

    private static WorkerCheckpoint? ReadCheckpoint(string directory)
    {
        try
        {
            var path = Path.Combine(directory, "progress.json");
            return File.Exists(path) && new FileInfo(path).Length < 16_384
                ? JsonSerializer.Deserialize<WorkerCheckpoint>(File.ReadAllText(path), JsonData.Options) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private void TrimSessions(string latest)
    {
        try
        {
            var root = Path.GetFullPath(Path.Combine(dataDirectory, "sessions")).TrimEnd(Path.DirectorySeparatorChar);
            var directories = new DirectoryInfo(root).GetDirectories()
                .Where(d => Guid.TryParseExact(d.Name, "N", out _) && !d.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .OrderByDescending(d => d.CreationTimeUtc).Skip(8);
            foreach (var directory in directories)
            {
                var target = Path.GetFullPath(directory.FullName);
                if (target == latest || !target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                // These directories are owned by the worker. Delete only its known files.
                foreach (var name in new[] { "raw.json", "raw.json.tmp", "progress.json", "progress.json.tmp", "stop", "events.log", "events.log.previous" })
                {
                    var item = new FileInfo(Path.Combine(target, name));
                    if (item.Exists && !item.Attributes.HasFlag(FileAttributes.ReparsePoint)) item.Delete();
                }
                if (!Directory.EnumerateFileSystemEntries(target).Any()) Directory.Delete(target);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Files.Log(dataDirectory, "session-cleanup", ex); }
    }

    private static Process StartChild(string runDirectory, WorkerIsolationPlan isolation)
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Executable path unavailable");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Assembly.GetEntryAssembly()!.Location);
        start.ArgumentList.Add("--sensor-worker");
        start.ArgumentList.Add("--worker-dir=" + runDirectory);
        start.ArgumentList.Add("--parent=" + Environment.ProcessId);
        start.ArgumentList.Add("--isolation=" + JsonSerializer.Serialize(isolation, JsonData.Options));
        return Process.Start(start) ?? throw new InvalidOperationException("Worker could not be started");
    }

    public void Dispose()
    {
        stop.Cancel();
        try { task?.GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { }
        stop.Dispose();
    }
}
