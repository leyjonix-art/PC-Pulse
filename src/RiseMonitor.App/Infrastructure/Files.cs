using System.Text.Json;
using RiseMonitor.Core;

namespace RiseMonitor.Infrastructure;

internal static class Files
{
    public static void AtomicJson<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(value, JsonData.Options));
        File.Move(temporary, path, true);
    }

    public static void Log(string directory, string code, Exception? error = null)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "events.log");
            if (File.Exists(path) && new FileInfo(path).Length > 2_000_000)
                File.Move(path, path + ".previous", true);
            File.AppendAllText(path, $"{DateTimeOffset.UtcNow:O} {code} {error}\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
