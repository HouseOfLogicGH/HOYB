using System.Text.Json;

namespace HOYB.App;

public sealed class AppConfig
{
    public bool InvertLookX { get; set; } = false;
    public bool InvertLookY { get; set; } = true;

    public static AppConfig Load()
    {
        string path = ResolvePath();
        try
        {
            if (!File.Exists(path))
            {
                var defaults = new AppConfig();
                defaults.Save();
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

    public void Save()
    {
        string path = ResolvePath();
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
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
}
