using System.Globalization;

namespace RiseMonitor.Core;

public static class InventoryMetadata
{
    // SMBIOS Type 17, also used by LibreHardwareMonitor's MemoryType enum.
    public static string? MemoryType(string? code) => code switch
    {
        "18" => "DDR", "19" => "DDR2", "20" => "DDR2 FB-DIMM", "24" => "DDR3",
        "26" => "DDR4", "27" => "LPDDR", "28" => "LPDDR2", "29" => "LPDDR3",
        "30" => "LPDDR4", "34" => "DDR5", "35" => "LPDDR5", _ => null
    };

    public static void AddMemoryDetails(IReadOnlyList<Dictionary<string, string>> modules, Dictionary<string, string> properties)
    {
        var types = modules.Select(m => MemoryType(m.GetValueOrDefault("SMBIOSMemoryType"))).ToArray();
        if (types.Length > 0 && types.All(t => t is not null))
            properties["Bellek türü"] = string.Join(" / ", types.Distinct());
        var configured = modules.Select(m => Rate(m.GetValueOrDefault("ConfiguredClockSpeed"))).ToArray();
        // Do not substitute the module's advertised maximum (Speed) for its configured rate.
        // SMBIOS reports DDR transfer rate in MT/s, not the physical oscillator frequency.
        if (configured.Length > 0 && configured.All(s => s > 0) && configured.Distinct().Count() == 1)
            properties["Çalışma hızı"] = configured[0].ToString(CultureInfo.InvariantCulture) + " MT/s";
        for (int i = 0; i < modules.Count; i++)
        {
            if (types[i] is not null) properties[$"Modül {i + 1} türü"] = types[i]!;
            if (configured[i] > 0) properties[$"Modül {i + 1} çalışma hızı"] = configured[i].ToString(CultureInfo.InvariantCulture) + " MT/s";
        }
    }

    public static void AddDiskDetails(Dictionary<string, string> disk, IReadOnlyList<Dictionary<string, string>> physicalDisks)
    {
        // Require both OS disk number and model; matching only the model can mislabel identical disks.
        var matches = physicalDisks.Where(p => !string.IsNullOrEmpty(disk.GetValueOrDefault("Index")) &&
            disk.GetValueOrDefault("Index") == p.GetValueOrDefault("DeviceId") &&
            !string.IsNullOrWhiteSpace(p.GetValueOrDefault("Model")) &&
            string.Equals(disk.GetValueOrDefault("Model")?.Trim(), p.GetValueOrDefault("Model")?.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length != 1) return;
        var physical = matches[0];
        var type = physical.GetValueOrDefault("MediaType") switch { "3" => "HDD", "4" => "SSD", _ => null };
        if (type is not null) disk["Disk türü"] = type;
        var bus = physical.GetValueOrDefault("BusType") switch { "17" => "NVMe", "11" => "SATA", "7" => "USB", "8" => "RAID", "10" => "SAS", _ => null };
        if (bus is not null) disk["Bağlantı"] = bus;
    }

    private static uint Rate(string? value) => uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var rate) && rate < 65535 ? rate : 0;
}
