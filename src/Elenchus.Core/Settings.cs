using System.Text.Json;

namespace Elenchus;

/// Remembers choices between runs.
public class Settings
{
    public string LastHost { get; set; } = "";
    public bool Fahrenheit { get; set; }
    public int PowerDropPercent { get; set; } = AlarmLimits.Default;
    public int ReflectedRisePercent { get; set; } = AlarmLimits.Default;
    public DateTime LastLogReminder { get; set; }

    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create),
        "Elenchus", "settings.json");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
