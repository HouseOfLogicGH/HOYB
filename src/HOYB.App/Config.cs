using System.Text.Json;

namespace HOYB.App;

public sealed class AppConfig
{
    public bool InvertLookX { get; init; } = false;
    public bool InvertLookY { get; init; } = false;

    public static AppConfig Load()
    {
        string path = ResolvePath();
        try
        {
            if (!File.Exists(path))
            {
                var defaults = new AppConfig();
                WriteDefault(path, defaults);
                return defaults;
            }

            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<AppConfig>(json) ?? new AppConfig();
        }
        catch
        {
            // Malformed file, permission error, etc. — fall back to
            // defaults rather than crashing startup or clobbering a file
            // the user might be mid-editing.
            return new AppConfig();
        }
    }

    private static string ResolvePath()
    {
        if (OperatingSystem.IsWindows())
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "HOYB", "config.json");
        }

        string configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(configHome, "hoyb", "config.json");
    }

    private static void WriteDefault(string path, AppConfig defaults)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        string json = JsonSerializer.Serialize(defaults, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }
}
