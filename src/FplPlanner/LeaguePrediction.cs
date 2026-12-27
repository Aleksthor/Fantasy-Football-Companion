namespace FplPlanner;

/// <summary>The lowest and highest points total you think a team ends on. Null means not filled in.</summary>
public record PointsRange(int? Low, int? High);

/// <summary>Your own final league table, stored in league-prediction.json.</summary>
public class LeaguePrediction
{
    private const string FileName = "league-prediction.json";

    /// <summary>The one prediction that all pages share.</summary>
    public static LeaguePrediction Current { get; } = AppFiles.Load<LeaguePrediction>(FileName);

    /// <summary>FPL's team codes, from first place to last. Empty until you move a team for the first time.</summary>
    public List<int> TeamCodes { get; set; } = [];

    /// <summary>Your points range for each team, by team code.</summary>
    public Dictionary<int, PointsRange> Ranges { get; set; } = [];

    /// <summary>
    /// Puts the teams in your order. Teams you have not placed, such as all of them the first time or
    /// newly promoted ones next season, come last in the order of the real table.
    /// </summary>
    public IEnumerable<TeamStanding> Sort(LeagueTable table) => table.Teams.OrderBy(team =>
    {
        int place = TeamCodes.IndexOf(team.Code);
        return place >= 0 ? place : int.MaxValue;
    });

    public void Save() => AppFiles.Save(FileName, this);
}
