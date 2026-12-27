namespace FplPlanner;

/// <summary>The players the user is keeping an eye on, stored in shortlist.json.</summary>
public class Shortlist
{
    private const string FileName = "shortlist.json";

    /// <summary>The one shortlist that all pages share, so a player added on one page shows up on the others.</summary>
    public static Shortlist Current { get; } = AppFiles.Load<Shortlist>(FileName);

    /// <summary>
    /// FPL's player codes. Prices, points and the rest are not saved: they are downloaded fresh each time.
    /// </summary>
    public HashSet<int> PlayerCodes { get; set; } = [];

    /// <summary>Your own guess at a player's points total at the end of the season, by player code.</summary>
    public Dictionary<int, int> Estimates { get; set; } = [];

    public void Save() => AppFiles.Save(FileName, this);
}
