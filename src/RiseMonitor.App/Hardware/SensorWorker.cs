using System.Diagnostics;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Gpu;
using LibreHardwareMonitor.Hardware.Storage;
using RiseMonitor.Core;
using RiseMonitor.Infrastructure;

namespace RiseMonitor.Hardware;

internal static class SensorWorker
{
    public static int Run(string directory, int parentId, WorkerIsolationPlan? isolation = null)
    {
        isolation ??= WorkerIsolationPlan.Empty;
        var skippedDevices = isolation.Devices.ToHashSet(StringComparer.Ordinal);
        var computer = new Computer();
        var windows = new WindowsTelemetry();
        var startupIssues = new List<Issue>();
        var driver = DriverProbe.Inspect();
        var inventory = Array.Empty<InventoryDevice>();
        bool ready = false;
        const string library = "LibreHardwareMonitor 7faa1af (2026-09-07) · Rise güvenilir okuma düzeltmesi";
        var path = Path.Combine(directory, "raw.json");
        var progressPath = Path.Combine(directory, "progress.json");
        void Progress(string phase, string? group = null, IHardware? hardware = null) => Files.AtomicJson(progressPath,
            new WorkerCheckpoint(phase, group, hardware?.Identifier.ToString(), hardware?.Name, DateTimeOffset.UtcNow));
        foreach (var item in isolation.Groups.Concat(isolation.Devices))
            startupIssues.Add(new("isolated:" + item, "Tekrarlayan bir okuma hatası ayrıldı; diğer sensörler çalışmaya devam ediyor.", item + ". Arka planda otomatik olarak yeniden denenecek."));
        if (!driver.Administrator && driver.Status == "accessible") startupIssues.Add(new("privileges", "Tam sensör erişimi için uygulamanın yönetici izni gerekiyor."));
        if (driver.Status != "accessible") startupIssues.Add(new("pawnio", driver.Status == "access-denied"
            ? "CPU sıcaklığı ve anakart sensörleri için yönetici izni gerekiyor."
            : "Bazı sensörlere erişilemiyor. Otomatik kurulum sonrası gerekirse Windows'u yeniden başlatın.", driver.Status));
        void Publish(RawDevice[] devices, IEnumerable<Issue> issues) => Files.AtomicJson(path,
            new RawSnapshot(DateTimeOffset.UtcNow, ready, devices, inventory, issues.ToArray(), driver, library));
        try
        {
            Publish([], startupIssues);
            // WMI may hang on a damaged provider. Sensor initialization and live updates
            // remain independent of inventory; completed identity data is merged later.
            var inventoryTask = Task.Run(() =>
            {
                var inventoryIssues = new List<Issue>();
                return (Devices: InventoryReader.Read(inventoryIssues), Issues: inventoryIssues);
            });
            bool inventoryCollected = false;
            Progress("open");
            try { computer.Open(); }
            catch (Exception ex) { startupIssues.Add(new("computer-open", "Donanım başlatma kısmen başarısız; kullanılabilir kaynaklarla devam ediliyor.", ex.Message)); }
            Enable("cpu", () => computer.IsCpuEnabled = true);
            Enable("gpu", () => computer.IsGpuEnabled = true);
            Enable("ram", () => computer.IsMemoryEnabled = true);
            Enable("disk", () => computer.IsStorageEnabled = true);
            Enable("motherboard", () => computer.IsMotherboardEnabled = true);
            Enable("psu", () => computer.IsPsuEnabled = true);
            // Controllers and external power meters are also enumerated, with their original sensor names.
            Enable("controller", () => computer.IsControllerEnabled = true);
            Enable("power-meter", () => computer.IsPowerMonitorEnabled = true);
            foreach (var failure in LibreHardwareMonitor.PawnIo.PawnIo.FailedModules)
            {
                var error = LibreHardwareMonitor.PawnIo.PawnIo.FailedModuleErrors.GetValueOrDefault(failure.Key);
                bool optionalBusProbe = IsAbsentBusProbe(failure.Key, error);
                var module = failure.Key.Split('.').Reverse().Skip(1).First();
                startupIssues.Add(new("module:" + failure.Key,
                    optionalBusProbe ? module + " denetleyicisi bu donanım için geçerli değil."
                    : module + " sensör modülü açılamadı: " + failure.Value,
                    failure.Key + ": " + failure.Value + " (Win32 " + error + ")", Severity: optionalBusProbe ? "info" : "warning"));
            }
            ready = true;
            while (ParentAlive(parentId) && !File.Exists(Path.Combine(directory, "stop")))
            {
                var timer = Stopwatch.StartNew();
                if (!inventoryCollected && inventoryTask.IsCompleted)
                {
                    inventoryCollected = true;
                    if (inventoryTask.IsCompletedSuccessfully)
                    {
                        inventory = inventoryTask.Result.Devices;
                        startupIssues.AddRange(inventoryTask.Result.Issues);
                    }
                    else startupIssues.Add(new("inventory", "Donanım kimlikleri okunamadı.", inventoryTask.Exception?.GetBaseException().Message, Severity: "info"));
                }
                var issues = startupIssues.ToList();
                var devices = new List<RawDevice>();
                foreach (var hardware in computer.Hardware)
                {
                    var sensors = new List<RawSensor>();
                    Read(hardware, sensors, issues, h => Progress("update", Category(h.HardwareType.ToString()), h), skippedDevices);
                    var category = hardware.Identifier.ToString() == "/vram" ? "virtual-memory" : Category(hardware.HardwareType.ToString());
                    try
                    {
                        var properties = new Dictionary<string, string>(hardware.Properties, StringComparer.OrdinalIgnoreCase);
                        if (hardware is GenericGpu gpu && !string.IsNullOrWhiteSpace(gpu.DeviceId)) properties["DeviceId"] = gpu.DeviceId;
                        if (hardware is StorageDevice disk && disk.Storage.StorageDeviceNumber.HasValue)
                            properties["DeviceId"] = @"\\.\PHYSICALDRIVE" + disk.Storage.StorageDeviceNumber.Value;
                        devices.Add(new(hardware.Identifier.ToString(), category, hardware.Name, sensors.ToArray(), properties));
                    }
                    catch (Exception ex)
                    {
                        issues.Add(new("device-properties", "Donanım özellikleri okunamadı.", ex.Message, hardware.Identifier.ToString()));
                        devices.Add(new(hardware.Identifier.ToString(), category, hardware.Name, sensors.ToArray(), []));
                    }
                }
                windows.Supplement(devices, inventory, issues);
                Publish(devices.ToArray(), issues);
                Progress("idle");
                var remaining = 1000 - (int)timer.ElapsedMilliseconds;
                if (remaining > 0) Thread.Sleep(remaining);
            }
            return 0;
        }
        catch (Exception ex)
        {
            Files.Log(directory, "worker-fatal", ex);
            startupIssues.Add(new("worker-fatal", "Sensör okuyucu yeniden başlatılacak.", ex.Message));
            Publish([], startupIssues);
            return 1;
        }
        finally
        {
            Progress("close");
            try { computer.Close(); }
            catch (Exception ex) { Files.Log(directory, "close", ex); }
        }

        void Enable(string group, Action action)
        {
            if (isolation.Groups.Contains(group)) return;
            Progress("open", group);
            try { action(); }
            catch (Exception ex)
            {
                startupIssues.Add(new("open:" + group, group + " sensörleri başlatılamadı.", ex.Message));
                Files.Log(directory, "open:" + group, ex);
            }
            Publish([], startupIssues);
        }
    }

    internal static void Read(IHardware hardware, List<RawSensor> target, List<Issue> issues, Action<IHardware>? progress = null, HashSet<string>? skipped = null)
    {
        if (skipped?.Contains(hardware.Identifier.ToString()) == true) return;
        progress?.Invoke(hardware);
        Exception? failure = null;
        try { hardware.Update(); }
        catch (Exception ex)
        {
            failure = ex;
            issues.Add(new("update", hardware.Name + " sensörleri bu turda okunamadı.", ex.Message, hardware.Identifier.ToString()));
        }
        var observedAt = DateTimeOffset.UtcNow;
        ISensor[] enumerated;
        try { enumerated = hardware.Sensors; }
        catch (Exception ex)
        {
            issues.Add(new("sensor-enumeration", hardware.Name + " sensör listesi okunamadı.", ex.Message, hardware.Identifier.ToString()));
            enumerated = [];
        }
        foreach (var sensor in enumerated)
        {
            var readingFailure = failure;
            bool sleeping = hardware is StorageDevice storage && storage.Storage.IsDevicePowerOn == false &&
                sensor.SensorType is SensorType.Temperature or SensorType.Level;
            float? value = null;
            try { if (readingFailure is null) value = sensor.Value; }
            catch (Exception ex)
            {
                readingFailure = ex;
                issues.Add(new("sensor-read:" + sensor.Identifier, sensor.Name + " okunamadı.", ex.Message, hardware.Identifier.ToString()));
            }
            string state = readingFailure is not null ? "read-error" : sleeping ? "sleeping" : !value.HasValue ? "missing" : !float.IsFinite(value.Value) ? "invalid" : "ok";
            target.Add(new(sensor.Identifier.ToString(), hardware.Identifier.ToString(), hardware.Name, sensor.Name,
                sensor.SensorType.ToString(), state == "ok" ? value : null, readingFailure is null && !sleeping ? observedAt : null, state,
                sleeping ? "Disk uyku durumunda; güncel SMART ölçümü alınmadı." : readingFailure?.Message,
                Kind: hardware.Identifier.ToString().StartsWith("/memory/dimm/") && (sensor.SensorType == SensorType.Timing || sensor.Name == "Capacity")
                    || sensor.Name is "Warning Temperature" or "Critical Temperature" or "Available Spare Threshold" or "Total Space" ? "Specification"
                    : sensor.GetType().Name == "CompositeSensor" || sensor.Name is "Cores (Average)" or "Cores (Average Effective)" ? "Calculated" : "Measured"));
        }
        try { foreach (var sub in hardware.SubHardware) Read(sub, target, issues, progress, skipped); }
        catch (Exception ex) { issues.Add(new("subhardware", hardware.Name + " alt sensör listesi okunamadı.", ex.Message, hardware.Identifier.ToString())); }
    }

    // RAMSPDToolkit probes these alternatives on every platform. The Intel IMC module
    // reads a fixed PCI address at startup; ERROR_NOT_FOUND means that device is absent.
    // Access-denied, signature and transport errors must remain visible failures.
    internal static bool IsAbsentBusProbe(string module, int error) =>
        error == 50 && (module.EndsWith(".SmbusI801.bin", StringComparison.Ordinal) || module.EndsWith(".SmbusPIIX4.bin", StringComparison.Ordinal)) ||
        error is 50 or 1168 && module.EndsWith(".SmbusIntelSkylakeIMC.bin", StringComparison.Ordinal);

    private static bool ParentAlive(int id)
    {
        try { using var process = Process.GetProcessById(id); return !process.HasExited; }
        catch (ArgumentException) { return false; }
    }
    private static string Category(string type) => type switch
    {
        "Cpu" => "cpu", "Memory" => "ram", "Motherboard" or "SuperIO" or "EmbeddedController" => "motherboard",
        "Storage" => "disk", "Psu" => "psu", _ => type.StartsWith("Gpu", StringComparison.Ordinal) ? "gpu" : "other"
    };
}
