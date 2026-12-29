using System.IO;
using System.Text.Json;

namespace FplPlanner;

/// <summary>Reads and writes the small JSON files the app keeps between runs.</summary>
public static class AppFiles
{
    // On Windows: C:\Users\<you>\AppData\Roaming\FplPlanner
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "FplPlanner");

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Loads a file, or returns a new empty object if it is missing or unreadable.</summary>
    public static T Load<T>(string fileName) where T : new()
    {
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(Folder, fileName))) ?? new T();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return new T();
        }
    }

    public static void Save<T>(string fileName, T value)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, fileName), JsonSerializer.Serialize(value, Options));
    }

    /// <summary>Removes a file, so that the next <see cref="Load"/> starts empty. Does nothing if there is no such file.</summary>
    public static void Delete(string fileName)
    {
        string path = Path.Combine(Folder, fileName);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
