using System.Text.RegularExpressions;

namespace RiseMonitor.Core;

public static partial class SnapshotBuilder
{
    public static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(5);

    public static MonitorSnapshot Build(RawSnapshot? raw, DateTimeOffset now, int restarts = 0, Issue? hostIssue = null)
    {
        if (raw is null)
            return new(now, null, "starting", [], hostIssue is null ? [] : [hostIssue],
                new(false, null, "unknown"), "LibreHardwareMonitor 0.9.6", restarts);

        var issues = raw.Issues.ToList();
        if (hostIssue is not null) issues.Add(hostIssue);
        bool stale = hostIssue is not null || now - raw.Timestamp > StaleAfter || raw.Timestamp > now.AddSeconds(2);
        if (stale) issues.Add(new("stale", "Sensör verileri güncel değil. Bağlantı yeniden kuruluyor."));

        var devices = GroupMemory(raw.Devices).Select(d => Project(d, now, stale)).ToList();
        var unpaired = devices.ToList();
        var representedIdenticalModels = raw.Inventory.GroupBy(i => (i.Category, Name: Normalize(i.Name)))
            .Where(g => g.Count() > 1 && devices.Count(d => d.Category == g.Key.Category && Normalize(d.Name) == g.Key.Name) == g.Count())
            .Select(g => g.Key).ToHashSet();
        foreach (var item in raw.Inventory)
        {
            // Equal model counts already represent all devices, but do not invent a mapping
            // between indistinguishable sensor entries and per-device WMI identifiers.
            var byId = unpaired.Where(d => d.Category == item.Category && DeviceIdentity.Matches(d.Properties, item.Properties)).ToArray();
            if (byId.Length == 0 && representedIdenticalModels.Contains((item.Category, Normalize(item.Name))) &&
                !unpaired.Any(d => d.Category == item.Category && DeviceIdentity.Identifiers(d.Properties).Length > 0)) continue;
            // Pair one physical inventory entry with at most one sensor device. Never discard
            // the remaining devices merely because this category already has a reading.
            var matches = byId.Length > 0 ? byId : unpaired.Where(d => d.Category == item.Category &&
                Normalize(d.Name) == Normalize(item.Name) && !DeviceIdentity.Conflicts(d.Properties, item.Properties)).ToArray();
            if (matches.Length == 0 && item.Category is "motherboard" or "ram" or "cpu" or "gpu" &&
                raw.Inventory.Count(i => i.Category == item.Category) == 1)
                matches = unpaired.Where(d => d.Category == item.Category && !DeviceIdentity.Conflicts(d.Properties, item.Properties)).ToArray();
            if (matches.Length == 1)
            {
                var found = matches[0];
                var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var property in item.Properties) properties[property.Key] = property.Value;
                foreach (var property in found.Properties) properties[property.Key] = property.Value;
                devices[devices.IndexOf(found)] = found with
                {
                    Name = item.Category is "ram" or "motherboard" ? item.Name : found.Name,
                    Properties = properties
                };
                unpaired.Remove(found);
            }
            else
            {
                devices.Add(new(item.Id, item.Category, item.Name, MissingMetrics(item.Category), [], item.Properties, true));
            }
        }

        if (!devices.Any(d => d.Category == "psu"))
            devices.Add(new("no-psu-sensor", "psu", "Toplam güç", [Missing("input-power", "Prizden çekilen güç", "W")], [], [], true));

        var state = !raw.Ready ? "starting" : stale || hostIssue is not null ? "stale" :
            devices.Any(d => d.Sensors.Any(s => s.State == "ok")) ? (issues.All(i => i.Severity == "info") ? "live" : "partial") : "unavailable";
        return new(now, raw.Timestamp, state, devices.OrderBy(d => Order(d.Category)).ThenBy(d => d.Name).ToArray(),
            issues.DistinctBy(i => (i.Code, i.DeviceId)).ToArray(), raw.Driver, raw.LibraryVersion, restarts);
    }

    private static DeviceSnapshot Project(RawDevice d, DateTimeOffset now, bool stale)
    {
        var sensors = d.Sensors.Select(s => NormalizeSensor(s, now, stale)).ToArray();
        var main = sensors.Where(s => d.Sensors.Any(r => r.Id == s.Id && r.HardwareId == d.Id)).ToArray();
        Metric[] metrics = d.Category switch
        {
            "cpu" => [Select(main, "usage", "Toplam kullanım", "Load", "%", "Windows CPU Total", "CPU Total", "Total CPU"),
                Select(main, "temperature", "İşlemci sıcaklığı", "Temperature", "°C", "CPU Package", "Core (Tctl/Tdie)", "CPU (Tctl/Tdie)", "CPU Die (average)", "Core (Tdie)", "Core Max"),
                Select(main, "power", "Paket gücü", "Power", "W", "CPU Package", "Package"),
                CpuFrequency(main)],
            "gpu" => [Select(main, "usage", "GPU kullanımı", "Load", "%", "GPU Core", "D3D 3D"),
                Select(main, "temperature", "GPU sıcaklığı", "Temperature", "°C", "GPU Core"),
                Select(main, "power", "GPU gücü", "Power", "W", "GPU Board", "GPU Package", "Board Power", "GPU Power"),
                Select(main, "frequency", "GPU frekansı", "Clock", "MHz", "GPU Core"),
                Select(main, "vram", "Bellek kullanımı", "Load", "%", "D3D Dedicated Memory Usage", "GPU Memory")],
            "ram" or "virtual-memory" => [Select(main, "usage", "Bellek kullanımı", "Load", "%", "Windows Memory", "Memory"),
                Select(main, "used", "Kullanılan bellek", "Data", "GB", "Windows Memory Used", "Memory Used"),
                Select(main, "available", "Kullanılabilir bellek", "Data", "GB", "Windows Memory Available", "Memory Available")],
            "disk" => [Select(main, "temperature", "Disk sıcaklığı", "Temperature", "°C", "Composite Temperature", "Temperature", "Composite"),
                Select(main, "usage", "Disk etkinliği", "Load", "%", "Total Activity"),
                Select(main, "read-rate", "Okuma", "Throughput", "B/s", "Read Rate"),
                Select(main, "write-rate", "Yazma", "Throughput", "B/s", "Write Rate")],
            "psu" => [Select(main, "input-power", "Giriş gücü", "Power", "W", "PSU Power Input", "Input Power", "Power Input", "Total Input"),
                Select(main, "output-power", "Çıkış gücü", "Power", "W", "PSU Power Output", "PSU Out", "Output Power", "Power Output", "Total Output"),
                Select(main, "reported-power", "PSU'nun bildirdiği güç", "Power", "W", "Total watts")],
            // There is no universal single motherboard temperature. Display actual sensors separately.
            "motherboard" => sensors.Where(s => (s.State == "ok" && s.Type is "Temperature" or "Fan" or "Voltage") ||
                (s.State == "unverified" && s.Type == "Fan" && s.Value > 0)).Take(6)
                .Select(s => FromSensor("sensor:" + s.Id, s)).ToArray(),
            _ => []
        };
        return new(d.Id, d.Category, d.Name, metrics, sensors, d.Properties, false);
    }

    public static Metric Select(SensorReading[] sensors, string key, string missingLabel, string type, string unit, params string[] names)
    {
        foreach (var name in names)
        {
            var matches = sensors.Where(s => s.Type == type && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length > 1) return Missing(key, missingLabel, unit) with { State = "ambiguous", Source = "Birden fazla eşleşen sensör" };
            // Preserve the selected sensor's identity even when it becomes temporarily unavailable.
            if (matches.Length == 1) return FromSensor(key, matches[0]);
        }
        return Missing(key, missingLabel, unit);
    }

    private static Metric FromSensor(string key, SensorReading s) => new(key, s.Name, s.Value, s.Unit,
        s.Value.HasValue ? s.Kind : "Unavailable", s.State, s.Id, s.Provider + " · " + s.HardwareName + " / " + s.Name, s.ObservedAt);
    public static Metric Missing(string key, string label, string unit) => new(key, label, null, unit, "Unavailable", "missing", null, null, null);
    private static Metric[] MissingMetrics(string category) => category switch
    {
        "cpu" or "gpu" => [Missing("usage", "Kullanım", "%"), Missing("temperature", "Sıcaklık", "°C"), Missing("power", "Güç", "W")],
        "ram" => [Missing("usage", "Bellek kullanımı", "%")],
        "disk" => [Missing("temperature", "Disk sıcaklığı", "°C")],
        _ => []
    };

    public static SensorReading NormalizeSensor(RawSensor sensor, DateTimeOffset now, bool forceStale)
    {
        string state = sensor.State;
        string? detail = sensor.Detail;
        double? value = sensor.Value;
        // NVMe's endurance-used field can exceed 100; 255 represents values above 254.
        // This exception must not weaken validation of load or other percentage sensors.
        bool valid = value.HasValue && (sensor.Type == "Level" && sensor.Name == "Percentage Used" && sensor.HardwareId.StartsWith("/nvme/", StringComparison.Ordinal)
            ? double.IsFinite(value.Value) && value.Value is >= 0 and <= 255 : ValidNumber(sensor.Type, value.Value));
        if (state is "ok" or "unverified" && value.HasValue && !valid)
        { state = "invalid"; detail = "Değer bu ölçüm türünün geçerli aralığı dışında."; }
        if (state is "ok" or "unverified" && (!value.HasValue || !sensor.ObservedAt.HasValue)) state = "missing";
        if (state is "ok" or "unverified" && (forceStale || now - sensor.ObservedAt > StaleAfter || sensor.ObservedAt > now.AddSeconds(2))) state = "stale";
        if (state == "ok" && GenericName().IsMatch(sensor.Name))
        { state = "unverified"; detail = "Genel sensör adı; fiziksel konumu doğrulanmadı."; }
        if (state is not ("ok" or "unverified")) value = null;
        return new(sensor.Id, sensor.HardwareName, sensor.Name, sensor.Type, Unit(sensor.Type), value, state, sensor.ObservedAt, detail, sensor.Provider, sensor.Kind);
    }

    private static Metric CpuFrequency(SensorReading[] sensors)
    {
        var direct = Select(sensors, "frequency", "Çekirdek frekansı", "Clock", "MHz", "Cores (Average)", "CPU Core", "Core Average");
        if (direct.SensorId is not null) return direct;
        var cores = sensors.Where(s => s.Type == "Clock" && CoreClock().IsMatch(s.Name)).ToArray();
        if (cores.Length == 0 || cores.Any(s => s.State != "ok" || !s.Value.HasValue) || cores.Select(s => s.Id).Distinct().Count() != cores.Length) return direct;
        return new("frequency", "Çekirdek saatleri ortalaması", cores.Average(s => s.Value!.Value), "MHz", "Calculated", "ok", null,
            "LibreHardwareMonitor · " + string.Join(", ", cores.Select(s => s.Name)), cores.Min(s => s.ObservedAt));
    }

    public static bool ValidNumber(string type, double value) => double.IsFinite(value) && (type switch
    {
        "Load" or "Control" or "Level" => value is >= 0 and <= 100,
        "Temperature" => value is >= -100 and <= 200,
        "Power" or "Fan" or "Clock" or "Data" or "SmallData" or "Throughput" or "Voltage" or "Current" => value >= 0,
        _ => true
    });

    public static string Unit(string type) => type switch
    {
        "Temperature" => "°C", "Power" => "W", "Voltage" => "V", "Current" => "A", "Clock" => "MHz",
        "Load" or "Control" or "Level" => "%", "Fan" => "RPM", "Data" => "GB", "SmallData" => "MB",
        "Throughput" => "B/s", "Frequency" => "Hz", "Flow" => "L/h", "TimeSpan" => "s", "Energy" => "mWh", "Timing" => "ns", _ => ""
    };
    private static string Normalize(string text) => Space().Replace(text.Trim().ToUpperInvariant(), " ");
    private static int Order(string c) => c switch { "cpu" => 0, "gpu" => 1, "ram" => 2, "motherboard" => 3, "disk" => 4, "psu" => 5, _ => 6 };
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
    [GeneratedRegex(@"^(CPU )?Core #\d+$", RegexOptions.IgnoreCase)] private static partial Regex CoreClock();
    [GeneratedRegex(@"^(Temperature|Voltage|Fan|Control) #?\d+$", RegexOptions.IgnoreCase)] private static partial Regex GenericName();

    private static IEnumerable<RawDevice> GroupMemory(RawDevice[] devices)
    {
        var aggregate = devices.Where(TelemetryFallback.IsAggregateMemory).ToArray();
        var modules = devices.Where(TelemetryFallback.IsMemoryModule).ToArray();
        if (aggregate.Length > 1 || modules.Length == 0) return devices;
        var root = aggregate.SingleOrDefault() ?? new RawDevice("system:memory", "ram", "Bellek", [], []);
        var properties = new Dictionary<string, string>(root.Properties);
        foreach (var module in modules.OrderBy(d => d.Id))
        {
            properties["RAM " + module.Id.Split('/').Last()] = module.Name;
            foreach (var property in module.Properties)
                properties["SPD " + module.Id.Split('/').Last() + " · " + property.Key] = property.Value;
        }
        var combined = root with { Sensors = [..root.Sensors, ..modules.SelectMany(d => d.Sensors)], Properties = properties };
        var remaining = devices.Where(d => !modules.Contains(d));
        return aggregate.Length == 0 ? remaining.Append(combined) : remaining.Select(d => d == root ? combined : d);
    }
}
