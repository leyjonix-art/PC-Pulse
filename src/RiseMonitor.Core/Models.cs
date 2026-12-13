using System.Text.Json;
using System.Text.Json.Serialization;

namespace RiseMonitor.Core;

public sealed record Issue(string Code, string Message, string? Detail = null, string? DeviceId = null, string Severity = "warning");
public sealed record DriverInfo(bool Administrator, string? InstalledVersion, string Status);
public sealed record InventoryDevice(string Id, string Category, string Name, Dictionary<string, string> Properties);
public sealed record RawSensor(string Id, string HardwareId, string HardwareName, string Name,
    string Type, double? Value, DateTimeOffset? ObservedAt, string State = "ok", string? Detail = null, string Provider = "LibreHardwareMonitor", string Kind = "Measured");
public sealed record RawDevice(string Id, string Category, string Name, RawSensor[] Sensors,
    Dictionary<string, string> Properties);
public sealed record RawSnapshot(DateTimeOffset Timestamp, bool Ready, RawDevice[] Devices,
    InventoryDevice[] Inventory, Issue[] Issues, DriverInfo Driver, string LibraryVersion);

public sealed record SensorReading(string Id, string HardwareName, string Name, string Type, string Unit,
    double? Value, string State, DateTimeOffset? ObservedAt, string? Detail, string Provider = "LibreHardwareMonitor", string Kind = "Measured");
public sealed record Metric(string Key, string Label, double? Value, string Unit, string Kind,
    string State, string? SensorId, string? Source, DateTimeOffset? ObservedAt);
public sealed record DeviceSnapshot(string Id, string Category, string Name, Metric[] Metrics,
    SensorReading[] Sensors, Dictionary<string, string> Properties, bool InventoryOnly);
public sealed record MonitorSnapshot(DateTimeOffset Timestamp, DateTimeOffset? SampledAt, string State,
    DeviceSnapshot[] Devices, Issue[] Issues, DriverInfo Driver, string LibraryVersion,
    int RestartCount, int PollIntervalMs = 1000);

public static class JsonData
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };
}
