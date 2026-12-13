using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using LibreHardwareMonitor.PawnIo;
using RiseMonitor.Core;

var now = DateTimeOffset.UtcNow;
var passed = new List<string>();
void Test(string name, Action action) { action(); passed.Add(name); Console.WriteLine("PASS " + name); }
void Require(bool condition, string message = "Assertion failed") { if (!condition) throw new Exception(message); }
RawSensor S(string name, string type, double? value, string hw = "cpu:0", string? id = null, string state = "ok") =>
    new(id ?? hw + "/" + type + "/" + name, hw, "Hardware", name, type, value, now, state);
RawDevice D(string category, params RawSensor[] sensors) => new(category + ":0", category, category.ToUpperInvariant(), sensors, []);
RawSnapshot R(RawDevice[] devices, InventoryDevice[]? inventory = null) => new(now, true, devices, inventory ?? [], [], new(true, "2.2.0", "accessible"), "test");
MonitorSnapshot B(RawDevice d) => SnapshotBuilder.Build(R([d]), now);
Metric M(MonitorSnapshot s, string category, string key) => s.Devices.First(d => d.Category == category).Metrics.First(m => m.Key == key);

Test("CPU package power never substitutes DRAM", () => Require(M(B(D("cpu", S("DRAM", "Power", 8))), "cpu", "power").Value is null));
Test("Inventory identity properties merge without duplicate keys differing only by case",()=>
{
    var device=D("disk",S("Temperature","Temperature",40)) with {Properties=new(){["DeviceId"]=@"\\.\PHYSICALDRIVE0"}};
    var inventory=new InventoryDevice("inventory:disk","disk","DISK",new(){["DeviceID"]=@"\\.\PHYSICALDRIVE0"});
    var result=SnapshotBuilder.Build(R([device],[inventory]),now).Devices.Single(d=>d.Category=="disk");
    Require(result.Properties.Count(p=>p.Key.Equals("DeviceId",StringComparison.OrdinalIgnoreCase))==1);
});
Test("NVMe endurance-used values above 100 remain available up to the specified 255 maximum",()=>
{
    foreach(var value in new[]{101d,255d}) Require(SnapshotBuilder.NormalizeSensor(S("Percentage Used","Level",value,"/nvme/0"),now,false).Value==value);
    Require(SnapshotBuilder.NormalizeSensor(S("Percentage Used","Level",256,"/nvme/0"),now,false).Value is null);
});
Test("NVMe endurance exception never admits invalid load or other percentages",()=>
{
    Require(SnapshotBuilder.NormalizeSensor(S("Percentage Used","Load",101,"/nvme/0"),now,false).Value is null);
    Require(SnapshotBuilder.NormalizeSensor(S("Life","Level",101,"/nvme/0"),now,false).Value is null);
    Require(SnapshotBuilder.NormalizeSensor(S("Percentage Used","Level",101,"/gpu/0"),now,false).Value is null);
});
Test("CPU load never substitutes first core", () => Require(M(B(D("cpu", S("CPU Core #1", "Load", 15), S("CPU Core #2", "Load", 85))), "cpu", "usage").Value is null));
Test("GPU VRAM never substitutes GPU Core", () => Require(M(B(D("gpu", S("GPU Core", "Load", 73, "gpu:0"))), "gpu", "vram").Value is null));
Test("Exact GPU power is preserved", () => Require(M(B(D("gpu", S("GPU Package", "Power", 112.25, "gpu:0"))), "gpu", "power").Value == 112.25));
Test("Sensor selection does not drift when preferred sensor is temporarily null", () => Require(M(B(D("cpu", S("CPU Package", "Temperature", null), S("Core Max", "Temperature", 63))), "cpu", "temperature").Value is null));
Test("Duplicate sensor labels are ambiguous", () => Require(M(B(D("cpu", S("CPU Total", "Load", 13, id:"a"), S("CPU Total", "Load", 88, id:"b"))), "cpu", "usage").State == "ambiguous"));
Test("Child hardware does not contaminate CPU summary", () => Require(M(B(D("cpu", S("CPU Package", "Power", 6, "other:0"))), "cpu", "power").Value is null));
Test("No sensor means no invented CPU watts", () => Require(M(B(D("cpu")), "cpu", "power").Value is null));
Test("No 30W motherboard estimate", () => Require(!B(D("motherboard")).Devices.SelectMany(d => d.Metrics).Any(m => m.Value == 30)));
Test("PSU is not calculated from component powers", () => Require(M(B(D("cpu", S("CPU Package", "Power", 65))), "psu", "input-power").Value is null));
Test("Zero RPM remains a valid measurement", () => Require(SnapshotBuilder.NormalizeSensor(S("CPU Fan", "Fan", 0), now, false) is { Value: 0, State: "ok" }));
Test("Zero power remains a valid measurement", () => Require(M(B(D("cpu", S("CPU Package", "Power", 0))), "cpu", "power").Value == 0));
Test("Negative valid temperature is not discarded", () => Require(SnapshotBuilder.NormalizeSensor(S("Cold plate", "Temperature", -12), now, false).Value == -12));
Test("Non-finite value is unavailable", () => Require(SnapshotBuilder.NormalizeSensor(S("GPU Core", "Power", double.NaN), now, false).State == "invalid"));
Test("Infinity is unavailable", () => Require(SnapshotBuilder.NormalizeSensor(S("GPU Core", "Power", double.PositiveInfinity), now, false).Value is null));
Test("Invalid percentage is not clamped into a believable number", () => Require(SnapshotBuilder.NormalizeSensor(S("CPU Total", "Load", 120), now, false).Value is null));
Test("Failed hardware update clears value", () => Require(SnapshotBuilder.NormalizeSensor(S("CPU Package", "Power", 65, state:"read-error"), now, false).Value is null));
Test("Missing observation timestamp is not live", () => Require(SnapshotBuilder.NormalizeSensor(S("CPU Total", "Load", 23) with { ObservedAt = null }, now, false).Value is null));
Test("Individual stale values are cleared", () => Require(SnapshotBuilder.NormalizeSensor(S("CPU Total", "Load", 23) with { ObservedAt = now.AddSeconds(-6) }, now, false).State == "stale"));
Test("Future timestamps are rejected", () => Require(SnapshotBuilder.NormalizeSensor(S("CPU Total", "Load", 23) with { ObservedAt = now.AddMinutes(1) }, now, false).Value is null));
Test("Disconnected worker clears even recently cached values", () => Require(M(SnapshotBuilder.Build(R([D("cpu", S("CPU Package", "Power", 65))]), now, 1, new("worker-restart", "Restart")), "cpu", "power").Value is null));
Test("Board sensors are separate, never averaged", () => { var d = B(D("motherboard", S("System", "Temperature", 35, "motherboard:0"), S("VRM", "Temperature", 85, "motherboard:0"))).Devices.First(x=>x.Category=="motherboard"); Require(d.Metrics.Length == 2 && d.Metrics.All(m=>m.Value!=60)); });
Test("Generic sensor positions are explicitly unverified", () => Require(SnapshotBuilder.NormalizeSensor(S("Temperature #1", "Temperature", 35), now, false).State == "unverified"));
Test("Second unmatched GPU stays visible", () => { var data=R([D("gpu")],[new("wmi1","gpu","GPU",[]),new("wmi2","gpu","Second GPU",[])]);Require(SnapshotBuilder.Build(data,now).Devices.Any(d=>d.Id=="wmi2"&&d.InventoryOnly)); });
Test("Second unmatched disk stays visible", () => { var data=R([D("disk")],[new("wmi1","disk","DISK",[]),new("wmi2","disk","Second Disk",[])]);Require(SnapshotBuilder.Build(data,now).Devices.Any(d=>d.Id=="wmi2")); });
Test("Inventory name match does not duplicate a device", () => Require(SnapshotBuilder.Build(R([D("gpu")],[new("wmi","gpu"," GPU ",[])]),now).Devices.Count(d=>d.Category=="gpu")==1));
Test("CPU clock average excludes bus and labels calculation", () => { var m=M(B(D("cpu",S("CPU Core #1","Clock",3000),S("CPU Core #2","Clock",4000),S("Bus Speed","Clock",100))),"cpu","frequency");Require(m.Value==3500&&m.Kind=="Calculated"); });
Test("CPU clock average does not hide a missing core", () => Require(M(B(D("cpu",S("CPU Core #1","Clock",3000),S("CPU Core #2","Clock",null))),"cpu","frequency").Value is null));
Test("Provider provenance is retained", () => Require(M(B(D("cpu",S("CPU Total","Load",45) with{Provider="Windows GetSystemTimes"})),"cpu","usage").Source!.StartsWith("Windows GetSystemTimes")));
Test("Computed library sensors retain calculated status",()=>Require(M(B(D("psu",S("Total Output","Power",55,"psu:0") with{Kind="Calculated"})),"psu","output-power").Kind=="Calculated"));
Test("Two identical GPU models do not become four devices",()=>{var first=D("gpu");var second=first with{Id="gpu:1"};var snapshot=SnapshotBuilder.Build(R([first,second],[new("wmi1","gpu","GPU",[]),new("wmi2","gpu","GPU",[])]),now);Require(snapshot.Devices.Count(d=>d.Category=="gpu")==2);});
Test("All invalid values serialize without nonstandard JSON", () => JsonSerializer.Serialize(B(D("cpu",S("CPU Package","Power",double.NaN))),JsonData.Options));

// Private constructor creates only an unloaded wrapper. These tests never open a driver or read hardware.
var ctor=typeof(PawnIo).GetConstructor(BindingFlags.NonPublic|BindingFlags.Instance,null,[typeof(SafeFileHandle)],null)!;
var unloaded=(PawnIo)ctor.Invoke([null]);
Test("Unloaded driver Execute throws instead of fabricating zeros",()=>{bool threw=false;try{unloaded.Execute("test",[],1);}catch(IOException){threw=true;}Require(threw);});
Test("Unloaded driver ExecuteHr reports failure",()=>Require(unloaded.ExecuteHr("test",[],0,new long[1],1,out var read)<0&&read==0));
Test("Unloaded wrapper can close safely",()=>unloaded.Close());
Test("Transport bounds reject undersized buffers",()=>{bool threw=false;try{unloaded.ExecuteHr("test",[],1,[],0,out _);}catch(ArgumentOutOfRangeException){threw=true;}Require(threw);});

// Create a composite around fake rails without constructing or opening physical hardware.
float? Composite(params float?[] values)
{
    var type = typeof(PawnIo).Assembly.GetType("LibreHardwareMonitor.Hardware.CompositeSensor")!;
    var composite = RuntimeHelpers.GetUninitializedObject(type);
    var rails = values.Select(value =>
    {
        var sensor = DispatchProxy.Create<LibreHardwareMonitor.Hardware.ISensor, NullableSensorProxy>();
        ((NullableSensorProxy)(object)sensor).Reading = value;
        return sensor;
    }).ToArray();
    type.GetField("_components", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(composite, rails);
    Func<float, LibreHardwareMonitor.Hardware.ISensor, float> reducer = (sum, sensor) => sum + (sensor.Value ?? 0);
    type.GetField("_reducer", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(composite, reducer);
    return (float?)type.GetProperty("Value")!.GetValue(composite);
}
Test("Missing PSU rail never becomes a partial complete total", () => Require(Composite(30, null, 12) is null));
Test("Complete PSU rails preserve actual zero readings", () => Require(Composite(30, 0, 12) == 42));
Test("Empty composite is unavailable rather than zero watts", () => Require(Composite() is null));

Test("Single CPU inventory suffix never creates a second processor", () => {
    var cpu=D("cpu", S("CPU Total","Load",4)) with {Name="AMD Ryzen 5 3600"};
    var snapshot=SnapshotBuilder.Build(R([cpu],[new("wmi:cpu","cpu","AMD Ryzen 5 3600 6-Core Processor",[])]),now);
    Require(snapshot.Devices.Count(d=>d.Category=="cpu")==1);
});
Test("AMD Cores Average is exposed as CPU frequency",()=>Require(M(B(D("cpu",S("Cores (Average)","Clock",4100))),"cpu","frequency").Value==4100));
Test("AMD Core names work without a CPU prefix",()=>Require(M(B(D("cpu",S("Core #1","Clock",3000),S("Core #2","Clock",4000))),"cpu","frequency").Value==3500));
Test("NVMe composite temperature never selects its warning threshold",()=>Require(M(B(D("disk",S("Composite Temperature","Temperature",53,"disk:0"),S("Warning Temperature","Temperature",82,"disk:0"))),"disk","temperature").Value==53));
Test("RAM DIMMs remain under the aggregate with every raw field preserved",()=>{
    var memory=new RawDevice("/ram","ram","Total Memory",[S("Memory","Load",51,"/ram")],[]);
    var module=new RawDevice("/memory/dimm/0","ram","Corsair",[S("Capacity","Data",8,"/memory/dimm/0")],[]);
    var snapshot=SnapshotBuilder.Build(R([memory,module],[new("wmi:ram","ram","16 GB RAM · 2 modül",[])]),now);
    var cards=snapshot.Devices.Where(d=>d.Category=="ram").ToArray();
    Require(cards.Length==1&&cards[0].Sensors.Length==2&&cards[0].Metrics[0].Value==51&&!cards[0].InventoryOnly);
});
Test("Informational bus probes do not mark working sensors as failed",()=>Require(SnapshotBuilder.Build(R([D("cpu",S("CPU Total","Load",4))]) with{Issues=[new("bus-probe","Not applicable",Severity:"info")]},now).State=="live"));
Test("Unnamed hot motherboard channels stay in detail without becoming summary temperatures",()=>{
    var board=B(D("motherboard",S("Temperature #2","Temperature",115,"motherboard:0"))).Devices.Single(d=>d.Category=="motherboard");
    Require(board.Metrics.Length==0&&board.Sensors.Single().Value==115&&board.Sensors.Single().State=="unverified");
});
Test("Memory families include older DDR and modern DDR5 without guessing unknown codes",()=>Require(InventoryMetadata.MemoryType("18")=="DDR"&&InventoryMetadata.MemoryType("24")=="DDR3"&&InventoryMetadata.MemoryType("26")=="DDR4"&&InventoryMetadata.MemoryType("34")=="DDR5"&&InventoryMetadata.MemoryType("2") is null));
Test("Configured RAM rate takes precedence over advertised maximum",()=>{
    var properties=new Dictionary<string,string>();
    InventoryMetadata.AddMemoryDetails([new(){["SMBIOSMemoryType"]="26",["ConfiguredClockSpeed"]="2400",["Speed"]="3200"}],properties);
    Require(properties["Bellek türü"]=="DDR4"&&properties["Çalışma hızı"]=="2400 MT/s");
});
Test("Unknown configured RAM rate never becomes the advertised speed",()=>{
    var properties=new Dictionary<string,string>();
    InventoryMetadata.AddMemoryDetails([new(){["SMBIOSMemoryType"]="34",["ConfiguredClockSpeed"]="0",["Speed"]="6000"}],properties);
    Require(properties["Bellek türü"]=="DDR5"&&!properties.ContainsKey("Çalışma hızı"));
});
Test("Unequal module rates stay separate instead of averaging",()=>{
    var properties=new Dictionary<string,string>();
    InventoryMetadata.AddMemoryDetails([new(){["SMBIOSMemoryType"]="26",["ConfiguredClockSpeed"]="2400"},new(){["SMBIOSMemoryType"]="26",["ConfiguredClockSpeed"]="2666"}],properties);
    Require(!properties.ContainsKey("Çalışma hızı")&&properties["Modül 2 çalışma hızı"]=="2666 MT/s");
});
Test("A missing module rate prevents a false machine-wide rate",()=>{
    var properties=new Dictionary<string,string>();
    InventoryMetadata.AddMemoryDetails([new(){["SMBIOSMemoryType"]="26",["ConfiguredClockSpeed"]="2400"},new()],properties);
    Require(!properties.ContainsKey("Çalışma hızı")&&!properties.ContainsKey("Bellek türü"));
});
Test("SATA SSD is never inferred to be HDD from the generic Windows media label",()=>{
    var disk=new Dictionary<string,string>{["Index"]="1",["Model"]="SATA disk",["MediaType"]="Fixed hard disk media"};
    InventoryMetadata.AddDiskDetails(disk,[new(){["DeviceId"]="1",["Model"]="SATA disk",["MediaType"]="4",["BusType"]="11"}]);
    Require(disk["Disk türü"]=="SSD"&&disk["Bağlantı"]=="SATA");
});
Test("Duplicate disk models require the correct disk number",()=>{
    var disk=new Dictionary<string,string>{["Index"]="0",["Model"]="Identical"};
    InventoryMetadata.AddDiskDetails(disk,[new(){["DeviceId"]="1",["Model"]="Identical",["MediaType"]="4"},new(){["DeviceId"]="0",["Model"]="Identical",["MediaType"]="3"}]);
    Require(disk["Disk türü"]=="HDD");
});
Test("Mismatched physical disks never create a guessed media type",()=>{
    var disk=new Dictionary<string,string>{["Index"]="0",["Model"]="Expected"};
    InventoryMetadata.AddDiskDetails(disk,[new(){["DeviceId"]="0",["Model"]="Other",["MediaType"]="4"}]);
    Require(!disk.ContainsKey("Disk türü"));
});
Test("Failed RAM load uses Windows within the same device and preserves the original reading",()=>{
    var ram=new RawDevice("/ram","ram","Total Memory",[S("Memory","Load",null,"/ram"),S("Memory Used","Data",8,"/ram"),S("Memory Available","Data",8,"/ram")],[]);
    var devices=new List<RawDevice>{ram};TelemetryFallback.Memory(devices,16UL<<30,8UL<<30,now);
    var projected=SnapshotBuilder.Build(R(devices.ToArray()),now);
    Require(devices.Count==1&&projected.Devices.Count(d=>d.Category=="ram")==1&&M(projected,"ram","usage").Value==50);
    Require(devices[0].Sensors.Any(s=>s.Id==ram.Sensors[0].Id&&s.Value is null));
});
Test("A missing RAM detail can fall back without replacing a healthy load",()=>{
    var devices=new List<RawDevice>{new("/ram","ram","Total Memory",[S("Memory","Load",60,"/ram")],[])};
    TelemetryFallback.Memory(devices,16UL<<30,8UL<<30,now);
    var projected=SnapshotBuilder.Build(R(devices.ToArray()),now);
    Require(M(projected,"ram","usage").Value==60&&M(projected,"ram","available").Value==8);
});
Test("Windows memory fallback and DIMMs produce one aggregate RAM card",()=>{
    var devices=new List<RawDevice>{new("/memory/dimm/0","ram","DIMM 0",[S("Temperature","Temperature",40,"/memory/dimm/0")],[])};
    TelemetryFallback.Memory(devices,16UL<<30,4UL<<30,now);
    var snapshot=SnapshotBuilder.Build(R(devices.ToArray()),now);
    Require(snapshot.Devices.Count(d=>d.Category=="ram")==1&&M(snapshot,"ram","usage").Value==75&&snapshot.Devices.Single(d=>d.Category=="ram").Sensors.Any(s=>s.Value==40));
});
Test("DIMM-only hardware remains one RAM card without inventing usage",()=>{
    var devices=new[]{new RawDevice("/memory/dimm/0","ram","DIMM 0",[S("Temperature","Temperature",40,"/memory/dimm/0")],[]),new RawDevice("/memory/dimm/1","ram","DIMM 1",[S("Temperature","Temperature",42,"/memory/dimm/1")],[])};
    var snapshot=SnapshotBuilder.Build(R(devices),now);
    Require(snapshot.Devices.Count(d=>d.Category=="ram")==1&&M(snapshot,"ram","usage").Value is null&&snapshot.Devices.Single(d=>d.Category=="ram").Sensors.Length==2);
});
Test("Impossible Windows memory totals never create readings",()=>{var devices=new List<RawDevice>();TelemetryFallback.Memory(devices,1024,2048,now);Require(devices.Count==0);});
Test("A DIMM label cannot masquerade as total memory usage",()=>{
    var devices=new List<RawDevice>{new("/memory/dimm/0","ram","DIMM",[S("Memory","Load",90,"/memory/dimm/0")],[])};
    TelemetryFallback.Memory(devices,16UL<<30,8UL<<30,now);Require(M(SnapshotBuilder.Build(R(devices.ToArray()),now),"ram","usage").Value==50);
});
Test("CPU fallback recognizes an existing Total CPU alias",()=>{var devices=new List<RawDevice>{D("cpu",S("Total CPU","Load",12))};TelemetryFallback.Cpu(devices,[],88,now);Require(devices.Single().Sensors.Length==1);});
Test("System CPU load is never attributed to one socket in a two-socket PC",()=>{
    var devices=new List<RawDevice>{D("cpu")};TelemetryFallback.Cpu(devices,[new("cpu0","cpu","CPU 0",[]),new("cpu1","cpu","CPU 1",[])],65,now);Require(devices.Single().Sensors.Length==0);
});
Test("Failed single CPU load uses a distinct Windows source identifier",()=>{
    var devices=new List<RawDevice>{D("cpu",S("CPU Total","Load",null))};TelemetryFallback.Cpu(devices,[],25,now);
    var metric=M(SnapshotBuilder.Build(R(devices.ToArray()),now),"cpu","usage");Require(metric.Value==25&&metric.Source!.Contains("Windows")&&devices.Single().Sensors.Length==2);
});
Test("Physical IDs pair identical GPUs without assigning the wrong driver properties",()=>{
    RawDevice a=D("gpu") with{Id="a",Properties=new(){["DeviceId"]="PCI\\A"}},b=D("gpu") with{Id="b",Properties=new(){["DeviceId"]="PCI\\B"}};
    var snapshot=SnapshotBuilder.Build(R([a,b],[new("wmi:b","gpu","GPU",new(){["DeviceId"]="PCI\\B",["DriverVersion"]="B"}),new("wmi:a","gpu","GPU",new(){["DeviceId"]="PCI\\A",["DriverVersion"]="A"})]),now);
    Require(snapshot.Devices.Count(d=>d.Category=="gpu")==2&&snapshot.Devices.Single(d=>d.Id=="a").Properties["DriverVersion"]=="A"&&snapshot.Devices.Single(d=>d.Id=="b").Properties["DriverVersion"]=="B");
});
Test("Same physical disk ID pairs different provider model spellings",()=>{
    var disk=D("disk") with{Name="Device",Properties=new(){["DeviceId"]=@"\\.\PHYSICALDRIVE0"}};
    var snapshot=SnapshotBuilder.Build(R([disk],[new("wmi:disk","disk","Device SATA Disk",new(){["DeviceID"]=@"\\.\physicaldrive0"})]),now);
    Require(snapshot.Devices.Count(d=>d.Category=="disk")==1);
});
Test("Conflicting physical IDs never match solely by equal names",()=>{
    var gpu=D("gpu") with{Properties=new(){["DeviceId"]="PCI\\A"}};
    var snapshot=SnapshotBuilder.Build(R([gpu],[new("wmi:gpu","gpu","GPU",new(){["DeviceId"]="PCI\\B"})]),now);
    Require(snapshot.Devices.Count(d=>d.Category=="gpu")==2);
});
Test("Unverified channels expire and cannot bypass range checks",()=>{
    Require(SnapshotBuilder.NormalizeSensor(S("Temperature #1","Temperature",40,state:"unverified") with{ObservedAt=now.AddSeconds(-8)},now,false).Value is null);
    Require(SnapshotBuilder.NormalizeSensor(S("Fan #1","Fan",-100,state:"unverified"),now,false).State=="invalid");
});
Test("One failed probe never isolates a hardware group",()=>{var r=new WorkerRecovery();Require(!r.Failed(new("open","gpu",null,null,now))&&r.Plan.Groups.Length==0);});
Test("Repeated group hangs isolate only the failing group",()=>{var r=new WorkerRecovery();var c=new WorkerCheckpoint("open","gpu",null,null,now);r.Failed(c);Require(r.Failed(c)&&r.Plan.Groups.SequenceEqual(["gpu"])&&r.Plan.Devices.Length==0);});
Test("Repeated device hangs preserve other hardware in the same group",()=>{var r=new WorkerRecovery();var c=new WorkerCheckpoint("update","disk","/disk/1","Disk",now);r.Failed(c);Require(r.Failed(c)&&r.Plan.Devices.SequenceEqual(["/disk/1"])&&r.Plan.Groups.Length==0);});
Test("Different failures do not isolate unrelated hardware",()=>{var r=new WorkerRecovery();r.Failed(new("open","gpu",null,null,now));Require(!r.Failed(new("open","ram",null,null,now))&&r.Plan.Groups.Length==0);});
Test("Healthy intervals reset transient failure strikes",()=>{var r=new WorkerRecovery();var c=new WorkerCheckpoint("open","gpu",null,null,now);r.Failed(c);r.Healthy(now);r.Healthy(now.AddSeconds(61));Require(!r.Failed(c));});
Test("Idle exits and invalid checkpoint groups cannot quarantine hardware",()=>{var r=new WorkerRecovery();r.Failed(new("idle","gpu",null,null,now));r.Failed(new("idle","gpu",null,null,now));r.Failed(new("open","unknown",null,null,now));r.Failed(new("open","unknown",null,null,now));Require(r.Plan.Groups.Length==0&&r.Plan.Devices.Length==0);});
Test("Manual rescan clears isolated groups and prior failures",()=>{var r=new WorkerRecovery();var c=new WorkerCheckpoint("open","gpu",null,null,now);r.Failed(c);r.Failed(c);r.Reset();Require(r.Plan.Groups.Length==0&&!r.Failed(c));});
var fixtureFile=args.FirstOrDefault(a=>a.StartsWith("--regression-file="))?[18..];
if(fixtureFile is not null){
    var actual=JsonSerializer.Deserialize<RawSnapshot>(File.ReadAllText(fixtureFile),JsonData.Options)!;
    var projected=SnapshotBuilder.Build(actual,actual.Timestamp);
    Test("User PC regression: one CPU, one aggregate RAM and two disks",()=>Require(projected.Devices.Count(d=>d.Category=="cpu")==1&&projected.Devices.Count(d=>d.Category=="ram")==1&&projected.Devices.Count(d=>d.Category=="disk")==2));
    Test("User PC regression: CPU frequency exactly matches the actual average sensor",()=>Require(M(projected,"cpu","frequency").Value==actual.Devices.Single(d=>d.Category=="cpu").Sensors.Single(s=>s.Name=="Cores (Average)").Value));
    Test("User PC regression: Samsung NVMe temperature preserved",()=>Require(projected.Devices.Single(d=>d.Id=="/nvme/1").Metrics.Single(m=>m.Key=="temperature").Value==actual.Devices.Single(d=>d.Id=="/nvme/1").Sensors.Single(s=>s.Name=="Composite Temperature").Value));
    Test("User PC regression: all original sensor identifiers preserved exactly once",()=>{
        var expected=actual.Devices.SelectMany(d=>d.Sensors).Select(s=>s.Id).Order().ToArray();
        var received=projected.Devices.SelectMany(d=>d.Sensors).Select(s=>s.Id).Order().ToArray();
        Require(expected.SequenceEqual(received));
    });
}

var output=args.FirstOrDefault(a=>a.StartsWith("--output="))?[9..];
if(output is not null)File.WriteAllText(output,JsonSerializer.Serialize(new{passed=passed.Count,tests=passed,scope="Deterministic core and unloaded-driver tests. No live sensor access."},new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine($"{passed.Count} tests passed.");

public class NullableSensorProxy : DispatchProxy
{
    public float? Reading { get; set; }
    protected override object? Invoke(MethodInfo? method, object?[]? arguments) =>
        method?.Name == "get_Value" ? Reading : throw new NotSupportedException(method?.Name);
}
