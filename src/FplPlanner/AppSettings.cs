namespace FplPlanner;

/// <summary>What the app remembers between runs, stored in settings.json.</summary>
public class AppSettings
{
    private const string FileName = "settings.json";

    public int? FplId { get; set; }

    public static AppSettings Load() => AppFiles.Load<AppSettings>(FileName);

    public void Save() => AppFiles.Save(FileName, this);
}
