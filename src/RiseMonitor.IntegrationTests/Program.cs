using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Cpu;
using RiseMonitor.Core;
using RiseMonitor.Hardware;
using RiseMonitor.Infrastructure;
using RiseMonitor.Web;

string? Option(string name) => args.FirstOrDefault(a => a.StartsWith(name + "="))?[(name.Length + 1)..];
if (args.Contains("--test-worker"))
{
    var directory = Option("--worker-dir")!;
    var plan = JsonSerializer.Deserialize<WorkerIsolationPlan>(Option("--plan")!, JsonData.Options)!;
    var mode = Option("--mode");
    if (mode == "hang-gpu" && !plan.Groups.Contains("gpu"))
    {
        Files.AtomicJson(Path.Combine(directory, "progress.json"), new WorkerCheckpoint("open", "gpu", null, "Test GPU", DateTimeOffset.UtcNow));
        await Task.Delay(TimeSpan.FromMinutes(2));
        return;
    }
    if (mode == "crash-disk" && !plan.Devices.Contains("/disk/fault"))
    {
        Files.AtomicJson(Path.Combine(directory, "progress.json"), new WorkerCheckpoint("update", "disk", "/disk/fault", "Test disk", DateTimeOffset.UtcNow));
        Environment.Exit(37);
    }
    if (mode == "malformed")
    {
        File.WriteAllText(Path.Combine(directory, "raw.json"), "{\"ready\":true}");
        await Task.Delay(350);
    }
    while (!File.Exists(Path.Combine(directory, "stop")))
    {
        var now = DateTimeOffset.UtcNow;
        Files.AtomicJson(Path.Combine(directory, "raw.json"), new RawSnapshot(now, true,
            [new("/cpu/test", "cpu", "Test CPU", [new("/cpu/test/load", "/cpu/test", "Test CPU", "CPU Total", "Load", 23, now)], [])], [],
            [new("simulation", "TEST VERİSİ", Severity: "info")], new(false, null, "test"), "Test fixture"));
        Files.AtomicJson(Path.Combine(directory, "progress.json"), new WorkerCheckpoint("idle", null, null, null, now));
        await Task.Delay(75);
    }
    return;
}

var resultPath = Path.GetFullPath(Option("--output") ?? "integration-results.json");
var scratch = Path.Combine(Path.GetDirectoryName(resultPath)!, "integration-sessions", Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(scratch);
var passed = new List<string>();
void Require(bool condition, string message = "Assertion failed") { if (!condition) throw new Exception(message); }
async Task Test(string name, Func<Task> test) { await test(); passed.Add(name); Console.WriteLine("PASS " + name); }
async Task Until(Func<bool> condition, int seconds = 15)
{
    var until = Stopwatch.StartNew();
    while (!condition()) { if (until.Elapsed.TotalSeconds > seconds) throw new TimeoutException("Integration condition timed out"); await Task.Delay(40); }
}
Process Spawn(string directory, WorkerIsolationPlan plan, string mode, ConcurrentQueue<int> ids)
{
    var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
    if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) info.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
    foreach (var arg in new[] { "--test-worker", "--worker-dir=" + directory, "--plan=" + JsonSerializer.Serialize(plan, JsonData.Options), "--mode=" + mode }) info.ArgumentList.Add(arg);
    var p = Process.Start(info)!; ids.Enqueue(p.Id); return p;
}
var timing = new WorkerTiming { StartupTimeout = TimeSpan.FromSeconds(2), StallTimeout = TimeSpan.FromSeconds(1), PollInterval = TimeSpan.FromMilliseconds(30), ShutdownMilliseconds = 70, RetryBase = TimeSpan.FromMilliseconds(40), RetryMaximum = TimeSpan.FromMilliseconds(80) };

await Test("Repeated native-style GPU hangs isolate GPU, keep CPU alive, and manual rescan retries the GPU", async () =>
{
    var ids = new ConcurrentQueue<int>();var plans = new ConcurrentQueue<WorkerIsolationPlan>();
    using (var host = new SensorSupervisor(Path.Combine(scratch,"hang"), timing: timing, spawn: (d,p) => { plans.Enqueue(p); return Spawn(d,p,"hang-gpu",ids); }))
    {
        host.Start(); await Until(() => host.Isolation.Groups.Contains("gpu") && host.Raw?.Ready == true);
        Require(host.Snapshot.Devices.Single(d=>d.Category=="cpu").Metrics.Single(m=>m.Key=="usage").Value==23);
        int before = host.Snapshot.RestartCount; host.Restart(retryIsolated:false);
        await Until(()=>host.Snapshot.RestartCount>before&&host.Raw?.Ready==true);
        Require(host.Isolation.Groups.Contains("gpu"));
        int previousPlans=plans.Count;host.Restart();
        await Until(()=>plans.Count>previousPlans&&plans.Skip(previousPlans).Any(p=>p.Groups.Length==0));
        await Until(()=>host.Isolation.Groups.Contains("gpu")&&host.Raw?.Ready==true);
    }
    foreach (int id in ids) { try { using var p=Process.GetProcessById(id);Require(p.HasExited,"Owned worker still running"); } catch(ArgumentException){} }
});
await Test("Repeated device crashes isolate only that disk and preserve the rest of the device group", async () =>
{
    var ids=new ConcurrentQueue<int>();using var host=new SensorSupervisor(Path.Combine(scratch,"crash"),timing:timing,spawn:(d,p)=>Spawn(d,p,"crash-disk",ids));
    host.Start();await Until(()=>host.Isolation.Devices.Contains("/disk/fault")&&host.Raw?.Ready==true);
    Require(host.Isolation.Groups.Length==0&&host.Snapshot.State=="live");
});
await Test("A transient process creation failure retries instead of permanently stopping monitoring", async () =>
{
    int calls=0;var ids=new ConcurrentQueue<int>();using var host=new SensorSupervisor(Path.Combine(scratch,"start"),timing:timing,spawn:(d,p)=>
    { if(Interlocked.Increment(ref calls)==1)throw new IOException("Injected process start failure");return Spawn(d,p,"healthy",ids); });
    host.Start();await Until(()=>host.Raw?.Ready==true);Require(calls>=2&&host.Snapshot.State=="live");
});
await Test("Incomplete snapshots never reach the UI and a subsequent valid snapshot recovers", async () =>
{
    var ids=new ConcurrentQueue<int>();using var host=new SensorSupervisor(Path.Combine(scratch,"malformed"),timing:timing,spawn:(d,p)=>Spawn(d,p,"malformed",ids));
    host.Start();await Until(()=>host.Raw?.Ready==true);Require(host.Snapshot.State=="live"&&host.Snapshot.RestartCount==0);
});

IHardware FakeHardware(string name, ISensor[] sensors, Action? update = null, IHardware[]? children = null)
{
    var hw=DispatchProxy.Create<IHardware,HardwareProxy>();var proxy=(HardwareProxy)(object)hw;proxy.Label=name;proxy.Readings=sensors;proxy.Update=update;proxy.Children=children??[];return hw;
}
ISensor FakeSensor(string name,float? reading,bool throws=false)
{
    var s=DispatchProxy.Create<ISensor,SensorProxy>();var proxy=(SensorProxy)(object)s;proxy.Label=name;proxy.Reading=reading;proxy.Throws=throws;return s;
}
await Test("A throwing sensor getter clears only that sensor and preserves neighboring readings",()=>
{
    var target=new List<RawSensor>();var issues=new List<Issue>();
    SensorWorker.Read(FakeHardware("CPU",[FakeSensor("Good",42),FakeSensor("Broken",55,true)]),target,issues);
    Require(target.Single(s=>s.Name=="Good").Value==42&&target.Single(s=>s.Name=="Broken").Value is null&&target.Single(s=>s.Name=="Broken").State=="read-error");return Task.CompletedTask;
});
await Test("A failed hardware update clears its cached numbers while child hardware can still update",()=>
{
    var target=new List<RawSensor>();var issues=new List<Issue>();
    SensorWorker.Read(FakeHardware("Parent",[FakeSensor("Cached",99)],()=>throw new IOException("Test update"),[FakeHardware("Child",[FakeSensor("Live child",35)])]),target,issues);
    Require(target.Single(s=>s.Name=="Cached").Value is null&&target.Single(s=>s.Name=="Live child").Value==35);return Task.CompletedTask;
});

CpuId FakeCpu(int group,int thread)
{
    var cpu=(CpuId)RuntimeHelpers.GetUninitializedObject(typeof(CpuId));
    typeof(CpuId).GetField("<Group>k__BackingField",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(cpu,group);
    typeof(CpuId).GetField("<Thread>k__BackingField",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(cpu,thread);
    return cpu;
}
var counterType=typeof(CpuId).Assembly.GetType("LibreHardwareMonitor.Hardware.Cpu.WindowsCpuCounter")!;
await Test("CPU counter paths preserve group IDs, nonzero socket thread offsets and numeric locale",()=>
{
    CpuId[][] topology=[[FakeCpu(0,63)],[FakeCpu(1,0),FakeCpu(1,1)]];
    var paths=(string[])counterType.GetMethod("BuildPaths",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[topology])!;
    Require(paths.SequenceEqual([@"\Processor Information(0,63)\% Processor Time",@"\Processor Information(1,0)\% Processor Time",@"\Processor Information(1,1)\% Processor Time"]));return Task.CompletedTask;
});
await Test("Windows CPU performance counters read real per-thread load without a sensor driver",async()=>
{
    int count=Math.Min(Environment.ProcessorCount,2);
    CpuId[][] topology=Enumerable.Range(0,count).Select(i=>new[]{FakeCpu(0,i)}).ToArray();
    using var counter=(IDisposable)Activator.CreateInstance(counterType,[topology])!;
    Require((bool)counterType.GetProperty("Available")!.GetValue(counter)!);
    await Task.Delay(1100);
    var values=(double?[])counterType.GetMethod("Read")!.Invoke(counter,null)!;
    Require(values.Length==count&&values.All(v=>v.HasValue&&v>=0&&v<=100),"PDH readings unavailable");
});
await Test("Duplicate topology entries are rejected instead of double-counting CPU usage",()=>
{
    CpuId[][] topology=[[FakeCpu(0,0),FakeCpu(0,0)]];using var counter=(IDisposable)Activator.CreateInstance(counterType,[topology])!;
    Require(!(bool)counterType.GetProperty("Available")!.GetValue(counter)!);return Task.CompletedTask;
});

await Test("Interactive instance ownership blocks a second reader and releases cleanly on shutdown",()=>
{
    var name=@"Local\RiseMonitor.Test."+Guid.NewGuid().ToString("N");
    bool competing=false,after=false;
    using(var owner=new InteractiveInstance(TimeSpan.Zero,name))
    {
        Require(owner.Acquired);
        var thread=new Thread(()=>{using var other=new InteractiveInstance(TimeSpan.FromMilliseconds(50),name);competing=other.Acquired;});
        thread.Start();Require(thread.Join(2000));Require(!competing);
    }
    var next=new Thread(()=>{using var other=new InteractiveInstance(TimeSpan.FromMilliseconds(50),name);after=other.Acquired;});
    next.Start();Require(next.Join(2000));Require(after);return Task.CompletedTask;
});
await Test("Absent optional Intel bus is informational, while access and unrelated module errors remain failures",()=>
{
    Require(SensorWorker.IsAbsentBusProbe("LibreHardwareMonitor.Resources.PawnIo.SmbusIntelSkylakeIMC.bin",1168));
    Require(!SensorWorker.IsAbsentBusProbe("LibreHardwareMonitor.Resources.PawnIo.SmbusIntelSkylakeIMC.bin",5));
    Require(!SensorWorker.IsAbsentBusProbe("LibreHardwareMonitor.Resources.PawnIo.Nvidia.bin",1168));
    Require(!SensorWorker.IsAbsentBusProbe("LibreHardwareMonitor.Resources.PawnIo.SmbusIntelSkylakeIMC.bin",577));
    return Task.CompletedTask;
});

await Test("Working driver skips installation, while network preparation still runs", async () =>
{
    int installs = 0, networks = 0;
    var startup = new StartupPreparation(scratch, 5177, () => new(true, "2.2.0", "accessible"),
        _ => { installs++; return Task.FromResult(0); }, _ => { networks++; return Task.CompletedTask; });
    await startup.RunAsync(CancellationToken.None);
    Require(installs == 0 && networks == 1 && startup.State.Complete && !startup.State.Attention);
});
await Test("Missing driver installs once and verifies device access before declaring readiness", async () =>
{
    int probes = 0, installs = 0;
    var startup = new StartupPreparation(scratch, 5177, () => new(true, null, ++probes > 1 ? "accessible" : "unavailable"),
        _ => { installs++; return Task.FromResult(0); }, _ => Task.CompletedTask);
    await startup.RunAsync(CancellationToken.None);
    Require(installs == 1 && probes == 2 && startup.State.Complete && !startup.State.Attention);
});
await Test("Installer reboot and failure results remain visible without repeated installations", async () =>
{
    foreach (int result in new[] { 3010, 5 })
    {
        int calls = 0;
        var startup = new StartupPreparation(scratch, 5177, () => new(true, null, "unavailable"),
            _ => { calls++; return Task.FromResult(result); }, _ => Task.CompletedTask);
        await startup.RunAsync(CancellationToken.None);
        Require(calls == 1 && startup.State.Complete && startup.State.Attention);
    }
});
await Test("Installer or network failures preserve a usable launcher and an actionable status", async () =>
{
    var driverFailure = new StartupPreparation(scratch, 5177, () => new(true, null, "unavailable"),
        _ => throw new InvalidDataException("Injected integrity failure"), _ => Task.CompletedTask);
    await driverFailure.RunAsync(CancellationToken.None);
    Require(driverFailure.State.Complete && driverFailure.State.Attention);
    var networkFailure = new StartupPreparation(scratch, 5177, () => new(true, null, "accessible"),
        _ => Task.FromResult(0), _ => throw new IOException("Injected firewall failure"));
    await networkFailure.RunAsync(CancellationToken.None);
    Require(networkFailure.State.Complete && networkFailure.State.Attention);
});
await Test("Closing during preparation cancels without proceeding to network setup", async () =>
{
    int networks = 0;
    using var cancel = new CancellationTokenSource();
    var startup = new StartupPreparation(scratch, 5177, () => new(true, null, "unavailable"),
        async ct => { cancel.Cancel(); await Task.Delay(100, ct); return 0; },
        _ => { networks++; return Task.CompletedTask; });
    bool canceled = false;
    try { await startup.RunAsync(cancel.Token); } catch (OperationCanceledException) { canceled = true; }
    Require(canceled && networks == 0 && !startup.State.Complete);
});
await Test("Isolated hardware is automatically retried without a launcher rescan button", async () =>
{
    var ids = new ConcurrentQueue<int>(); var plans = new ConcurrentQueue<WorkerIsolationPlan>();
    using var host = new SensorSupervisor(Path.Combine(scratch, "auto-retry"), timing: timing with { IsolatedRetryInterval = TimeSpan.FromMilliseconds(400) },
        spawn: (d,p) => { plans.Enqueue(p); return Spawn(d,p,"hang-gpu",ids); });
    host.Start(); await Until(() => host.Isolation.Groups.Contains("gpu") && host.Raw?.Ready == true);
    int before = plans.Count;
    await Until(() => plans.Skip(before).Any(p => p.Groups.Length == 0));
});
await Test("Short QR link serves dashboard and API, rejects wrong keys, and exposes no diagnostic report", async () =>
{
    using var host = new SensorSupervisor(scratch);
    await using var server = new DashboardServer(host);
    await server.StartAsync(0);
    using var client = new HttpClient();
    var key = new Uri(server.LocalUrl).AbsolutePath.Trim('/');
    Require(key.Length == 11 && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));
    var page = await client.GetAsync(server.LocalUrl);
    Require(page.IsSuccessStatusCode && page.Headers.Contains("Content-Security-Policy"));
    var html = await page.Content.ReadAsStringAsync();
    Require(html.Contains("const token='" + key + "'") && !html.Contains("__NONCE__"));
    Require((await client.GetAsync(server.ApiUrl)).IsSuccessStatusCode);
    var origin = new Uri(server.LocalUrl).GetLeftPart(UriPartial.Authority);
    foreach (var path in new[] { "/wrong-key", "/api/wrong-key", "/api/" + key + "x", "/diagnostics/" + key })
        Require((await client.GetAsync(origin + path)).StatusCode == System.Net.HttpStatusCode.NotFound);
    await using var second = new DashboardServer(host);
    await second.StartAsync(server.Port);
    Require(second.Port != server.Port && new Uri(second.LocalUrl).AbsolutePath != new Uri(server.LocalUrl).AbsolutePath);
});

File.WriteAllText(resultPath,JsonSerializer.Serialize(new{passed=passed.Count,tests=passed,scope="Process recovery, automatic startup with injected driver/network operations, short-link HTTP routes, Windows CPU counters and single-instance ownership. No driver was installed by these tests."},new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine($"{passed.Count} integration tests passed.");

public class HardwareProxy:DispatchProxy
{
    public string Label="";public ISensor[] Readings=[];public IHardware[] Children=[];public Action? Update;
    protected override object? Invoke(MethodInfo? method,object?[]? args)=>method?.Name switch
    {
        "get_Name"=>Label,"get_Identifier"=>new Identifier("test",Label),"get_HardwareType"=>HardwareType.Cpu,
        "get_Sensors"=>Readings,"get_SubHardware"=>Children,"Update"=>Run(),_=>null
    };
    private object? Run(){Update?.Invoke();return null;}
}
public class SensorProxy:DispatchProxy
{
    public string Label="";public float? Reading;public bool Throws;
    protected override object? Invoke(MethodInfo? method,object?[]? args)=>method?.Name switch
    {
        "get_Name"=>Label,"get_Identifier"=>new Identifier("test","sensor",Label),"get_SensorType"=>SensorType.Temperature,
        "get_Value"=>Throws?throw new IOException("Injected sensor failure"):Reading,_=>null
    };
}
