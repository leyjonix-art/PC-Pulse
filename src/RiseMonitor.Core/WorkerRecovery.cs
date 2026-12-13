namespace RiseMonitor.Core;

public sealed record WorkerCheckpoint(string Phase, string? Group, string? DeviceId, string? Name, DateTimeOffset StartedAt);
public sealed record WorkerIsolationPlan(string[] Groups, string[] Devices)
{
    public static WorkerIsolationPlan Empty => new([], []);
}

public sealed class WorkerRecovery
{
    private static readonly HashSet<string> KnownGroups = ["cpu", "gpu", "ram", "motherboard", "disk", "psu", "controller", "power-meter"];
    private readonly object gate = new();
    private readonly HashSet<string> groups = [], devices = [];
    private string? lastFailure;
    private int repeats;
    private DateTimeOffset? healthySince;

    public WorkerIsolationPlan Plan { get { lock (gate) return new(groups.Order().ToArray(), devices.Order().ToArray()); } }
    public void Reset() { lock (gate) { groups.Clear(); devices.Clear(); lastFailure = null; repeats = 0; healthySince = null; } }
    public void Healthy(DateTimeOffset now)
    {
        lock (gate)
        {
            healthySince ??= now;
            if (now - healthySince > TimeSpan.FromSeconds(60)) { lastFailure = null; repeats = 0; }
        }
    }
    public bool Failed(WorkerCheckpoint? checkpoint)
    {
        lock (gate)
        {
            healthySince = null;
            string? key = checkpoint switch
            {
                { Phase: "open", Group: { } group } when KnownGroups.Contains(group) => "group:" + group,
                { Phase: "update", DeviceId: { Length: > 0 and <= 512 } id } when id.StartsWith('/') => "device:" + id,
                _ => null
            };
            if (key is null) { lastFailure = null; repeats = 0; return false; }
            repeats = key == lastFailure ? repeats + 1 : 1;
            lastFailure = key;
            if (repeats < 2) return false;
            return key.StartsWith("group:") ? groups.Add(key[6..]) : devices.Add(key[7..]);
        }
    }
}
