namespace RiseMonitor.Core;

public static class TelemetryFallback
{
    public static bool IsMemoryModule(RawDevice d) => d.Category == "memory-module" || d.Id.StartsWith("/memory/dimm/", StringComparison.Ordinal);
    public static bool IsAggregateMemory(RawDevice d) => d.Category == "ram" && !IsMemoryModule(d) &&
        (d.Id is "/ram" or "windows:memory" or "system:memory" || d.Sensors.Any(s => s.HardwareId == d.Id && s.Type == "Load" && s.Name is "Memory" or "Windows Memory"));

    public static bool HasLive(RawDevice d, string type, DateTimeOffset now, params string[] names) =>
        d.Sensors.Any(s => s.HardwareId == d.Id && s.Type == type && names.Contains(s.Name) && s.State == "ok" &&
            s.Value.HasValue && SnapshotBuilder.ValidNumber(type, s.Value.Value) && s.ObservedAt.HasValue &&
            now - s.ObservedAt <= SnapshotBuilder.StaleAfter && s.ObservedAt <= now.AddSeconds(2));

    public static void Memory(List<RawDevice> devices, ulong total, ulong available, DateTimeOffset now)
    {
        if (total == 0 || available > total) return;
        var roots = devices.Where(IsAggregateMemory).ToArray();
        if (roots.Length > 1) return; // Never guess between inconsistent aggregate providers.
        var root = roots.SingleOrDefault() ?? new RawDevice("windows:memory", "ram", "RAM", [], []);
        var added = new List<RawSensor>();
        Add("load", "Windows Memory", "Load", 100.0 * (total - available) / total, "Memory");
        Add("used", "Windows Memory Used", "Data", (total - available) / 1073741824.0, "Memory Used");
        Add("available", "Windows Memory Available", "Data", available / 1073741824.0, "Memory Available");
        if (roots.Length == 0) devices.Add(root with { Sensors = added.ToArray() });
        else if (added.Count > 0) devices[devices.IndexOf(root)] = root with { Sensors = [..root.Sensors, ..added] };

        void Add(string id, string name, string type, double value, string nativeName)
        {
            if (HasLive(root, type, now, nativeName, name)) return;
            added.Add(new(root.Id + "/windows/" + id, root.Id, root.Name, name, type, value, now, Provider: "Windows GlobalMemoryStatusEx"));
        }
    }

    public static void Cpu(List<RawDevice> devices, InventoryDevice[] inventory, double? load, DateTimeOffset now)
    {
        var cpus = devices.Where(d => d.Category == "cpu").ToArray();
        var identities = inventory.Where(d => d.Category == "cpu").ToArray();
        // A system-wide percentage must never be attributed to one package of a multi-socket PC.
        if (cpus.Length > 1 || identities.Length > 1) return;
        var cpu = cpus.SingleOrDefault() ?? new RawDevice("windows:cpu", "cpu", identities.SingleOrDefault()?.Name ?? "İşlemci (Windows toplamı)", [], []);
        if (HasLive(cpu, "Load", now, "CPU Total", "Total CPU", "Windows CPU Total")) return;
        var sensor = new RawSensor(cpu.Id + "/windows/load/total", cpu.Id, cpu.Name, "Windows CPU Total", "Load", load, now,
            load.HasValue ? "ok" : "missing", Provider: "Windows GetSystemTimes");
        if (cpus.Length == 0) devices.Add(cpu with { Sensors = [sensor] });
        else devices[devices.IndexOf(cpu)] = cpu with { Sensors = [..cpu.Sensors, sensor] };
    }
}
