namespace FplPlanner;

/// <summary>The players the user is keeping an eye on, stored in shortlist.json.</summary>
public class Shortlist
{
    private const string FileName = "shortlist.json";

    /// <summary>
    /// FPL's player codes. Only these are saved: prices, points and the rest are downloaded fresh each time.
    /// </summary>
    public HashSet<int> PlayerCodes { get; set; } = [];

    public static Shortlist Load() => AppFiles.Load<Shortlist>(FileName);

    public void Save() => AppFiles.Save(FileName, this);
}
