using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using RiseMonitor.Infrastructure;

namespace RiseMonitor.Web;

internal sealed class DashboardServer(SensorSupervisor sensors) : IAsyncDisposable
{
    private WebApplication? app;
    private readonly string token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(8)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public int Port { get; private set; }
    public string LocalUrl => Url("127.0.0.1");
    public string Url(string address) => $"http://{address}:{Port}/{token}";
    public string ApiUrl => $"http://127.0.0.1:{Port}/api/{token}";

    public async Task StartAsync(int preferredPort = 5177)
    {
        try { await Bind(preferredPort); }
        catch (IOException) when (preferredPort != 0)
        {
            if (app is not null) await app.DisposeAsync();
            await Bind(0);
        }
    }

    private async Task Bind(int port)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [], ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.ListenAnyIP(port);
            options.Limits.MaxConcurrentConnections = 64;
            options.Limits.MaxRequestBodySize = 1024;
        });
        app = builder.Build();
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["X-Frame-Options"] = "DENY";
            context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), fullscreen=(self)";
            await next(context);
        });
        app.MapGet("/", () => Results.Text("Diviia Monitör · Bağlanmak için PC ekranındaki QR kodunu okutun.", "text/plain; charset=utf-8"));
        app.MapGet("/health", () => Results.Json(new { application = "Diviia Monitör", version = "1", state = sensors.Snapshot.State }));
        app.MapGet("/assets/anton.ttf", () => Results.File(Path.Combine(AppContext.BaseDirectory, "Assets", "Anton-Regular.ttf"), "font/ttf"));
        app.MapGet("/assets/presentation.js", () => Results.Text(Presentation, "text/javascript; charset=utf-8"));
        app.MapGet("/assets/themes.css", () => Results.Text(Themes, "text/css; charset=utf-8"));
        app.MapGet("/{key}", (HttpContext context, string key) =>
        {
            if (!Authorized(key)) return Results.NotFound();
            var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));
            context.Response.Headers["Content-Security-Policy"] = $"default-src 'self'; script-src 'nonce-{nonce}'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'";
            return Results.Text(Page.Replace("__TOKEN__", token, StringComparison.Ordinal).Replace("__NONCE__", nonce, StringComparison.Ordinal), "text/html; charset=utf-8");
        });
        app.MapGet("/api/{key}", (string key) => Authorized(key) ? Results.Json(sensors.Snapshot, Core.JsonData.Options) : Results.NotFound());
        await app.StartAsync();
        Port = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()).Port;
    }

    private bool Authorized(string key) => key.Length == token.Length && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(key), Encoding.ASCII.GetBytes(token));
    private static readonly string Page = ReadPage();
    private static readonly string Presentation = ReadResource("presentation.js");
    private static readonly string Themes = ReadResource("themes.css");
    private static string ReadResource(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("RiseMonitor.Web." + name) ??
            Assembly.GetExecutingAssembly().GetManifestResourceStream("RiseMonitor.App.Web." + name) ?? throw new InvalidDataException(name + " is missing");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
    private static string ReadPage()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("RiseMonitor.Web.dashboard.html") ??
            Assembly.GetExecutingAssembly().GetManifestResourceStream("RiseMonitor.App.Web.dashboard.html") ?? throw new InvalidDataException("Dashboard is missing");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static (string Address, string Name)[] NetworkAddresses()
    {
        var addresses = new List<(string Address, string Name, bool Gateway, bool Physical)>();
        NetworkInterface[] adapters;
        try { adapters = NetworkInterface.GetAllNetworkInterfaces(); }
        catch (NetworkInformationException) { return []; }
        foreach (var adapter in adapters)
        {
            try
            {
                if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var properties = adapter.GetIPProperties();
                var gateway = properties.GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any));
                bool physical = adapter.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
                    && !new[] { "virtual", "vpn", "hyper-v", "vmware", "virtualbox", "tap-", "tailscale", "zerotier", "wireguard" }
                        .Any(hint => (adapter.Description + " " + adapter.Name).Contains(hint, StringComparison.OrdinalIgnoreCase));
                foreach (var address in properties.UnicastAddresses)
                    if (address.Address.AddressFamily == AddressFamily.InterNetwork && !address.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                        addresses.Add((address.Address.ToString(), adapter.Name, gateway, physical));
            }
            catch (NetworkInformationException) { } // An unplugged adapter must not take down the local dashboard.
        }
        return addresses.OrderByDescending(a => a.Physical).ThenByDescending(a => a.Gateway)
            .ThenBy(a => a.Name, StringComparer.Ordinal).ThenBy(a => a.Address, StringComparer.Ordinal)
            .DistinctBy(a => a.Address).Select(a => (a.Address, a.Name)).ToArray();
    }

    public async ValueTask DisposeAsync()
    {
        if (app is not null)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try { await app.StopAsync(limit.Token); } catch (OperationCanceledException) { }
            await app.DisposeAsync();
        }
    }
}
