namespace RiseMonitor.Core;

public static class DeviceIdentity
{
    public static string[] Identifiers(Dictionary<string, string> properties) => properties
        .Where(p => (p.Key.Equals("DeviceId", StringComparison.OrdinalIgnoreCase) || p.Key.Equals("Device Path", StringComparison.OrdinalIgnoreCase)) && !string.IsNullOrWhiteSpace(p.Value))
        .Select(p => p.Value.Trim().ToUpperInvariant()).Distinct().ToArray();
    public static bool Matches(Dictionary<string, string> a, Dictionary<string, string> b) => Identifiers(a).Intersect(Identifiers(b)).Any();
    public static bool Conflicts(Dictionary<string, string> a, Dictionary<string, string> b) => Identifiers(a).Length > 0 && Identifiers(b).Length > 0 && !Matches(a, b);
}
