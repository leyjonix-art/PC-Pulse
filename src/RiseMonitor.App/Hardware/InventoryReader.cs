using System.Globalization;
using System.Management;
using RiseMonitor.Core;

namespace RiseMonitor.Hardware;

internal static class InventoryReader
{
    public static InventoryDevice[] Read(List<Issue> issues)
    {
        var result = new List<InventoryDevice>();
        Add("Win32_Processor", "cpu", "DeviceID", "Name", ["Manufacturer", "NumberOfCores", "NumberOfLogicalProcessors"]);
        Add("Win32_VideoController", "gpu", "PNPDeviceID", "Name", ["DriverVersion", "DeviceID"]);
        Add("Win32_BaseBoard", "motherboard", "Tag", "Product", ["Manufacturer", "Version"]);
        Add("Win32_DiskDrive", "disk", "DeviceID", "Model", ["InterfaceType", "MediaType", "Size", "Index"]);
        var physicalDisks = Query("MSFT_PhysicalDisk", ["DeviceId", "Model", "MediaType", "BusType"], issues, @"root\Microsoft\Windows\Storage", optional: true);
        foreach (var disk in result.Where(d => d.Category == "disk")) InventoryMetadata.AddDiskDetails(disk.Properties, physicalDisks);
        var modules = Query("Win32_PhysicalMemory", ["Capacity", "Manufacturer", "PartNumber", "ConfiguredClockSpeed", "Speed", "SMBIOSMemoryType"], issues);
        if (modules.Count > 0)
        {
            double capacity = modules.Sum(m => Number(m.GetValueOrDefault("Capacity"))) / 1073741824.0;
            var properties = new Dictionary<string, string>
            {
                ["Kaynak"] = "Windows WMI / SMBIOS (donanım bilgisi)",
                ["Kapasite"] = $"{capacity:0.#} GiB", ["Modül sayısı"] = modules.Count.ToString(CultureInfo.InvariantCulture)
            };
            for (var i = 0; i < modules.Count; i++)
            {
                var m = modules[i];
                properties[$"Modül {i + 1}"] = string.Join(" · ", new[] { m.GetValueOrDefault("Manufacturer"), m.GetValueOrDefault("PartNumber"), $"{Number(m.GetValueOrDefault("Capacity"))/1073741824:0.#} GiB" }.Where(s => !string.IsNullOrWhiteSpace(s) && !s.Equals("Unknown", StringComparison.OrdinalIgnoreCase)));
            }
            InventoryMetadata.AddMemoryDetails(modules, properties);
            result.Add(new("inventory:memory", "ram", $"{capacity:0.#} GB RAM · {modules.Count} modül", properties));
        }
        return result.ToArray();

        void Add(string table, string category, string id, string name, string[] extra)
        {
            foreach (var row in Query(table, new[] { id, name }.Concat(extra).Distinct().ToArray(), issues))
            {
                var label = row.GetValueOrDefault(name, category);
                if (category == "gpu" && (label.Contains("Remote", StringComparison.OrdinalIgnoreCase) || label.Contains("Indirect Display", StringComparison.OrdinalIgnoreCase))) continue;
                if (category == "motherboard") label = (row.GetValueOrDefault("Manufacturer") + " " + label).Trim();
                row["Kaynak"] = "Windows WMI (donanım bilgisi)";
                row["DeviceId"] = row.GetValueOrDefault(id, "");
                result.Add(new("inventory:" + category + ":" + row.GetValueOrDefault(id, result.Count.ToString()), category, label, row));
            }
        }
    }

    private static double Number(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;
    private static List<Dictionary<string, string>> Query(string table, string[] columns, List<Issue> issues, string scope = @"root\cimv2", bool optional = false)
    {
        var rows = new List<Dictionary<string, string>>();
        try
        {
            using var searcher = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery("SELECT " + string.Join(',', columns) + " FROM " + table),
                new System.Management.EnumerationOptions { ReturnImmediately = false, Timeout = TimeSpan.FromSeconds(8) });
            using var collection = searcher.Get();
            foreach (ManagementObject item in collection)
            {
                using (item)
                {
                    var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var column in columns)
                        if (item[column]?.ToString()?.Trim() is { Length: > 0 } text) row[column] = text;
                    rows.Add(row);
                }
            }
        }
        catch (Exception ex)
        {
            issues.Add(new("inventory:" + table, "Bazı donanım kimlikleri Windows'tan okunamadı.", ex.Message, Severity: optional ? "info" : "warning"));
        }
        return rows;
    }
}
