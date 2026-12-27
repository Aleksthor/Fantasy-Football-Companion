using System.IO;
using System.Text.Json;

namespace FplPlanner;

/// <summary>What the app remembers between runs, stored as a small JSON file.</summary>
public class AppSettings
{
    // On Windows: C:\Users\<you>\AppData\Roaming\FplPlanner\settings.json
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "FplPlanner",
        "settings.json");

    public int? FplId { get; set; }

    public static AppSettings Load()
    {
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // First run, or an unreadable file: start with empty settings.
            return new AppSettings();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
    }
}
