namespace FplPlanner;

/// <summary>
/// The sums behind a season projection. Matches are counted for the player's club, so matches the
/// player missed also pull the rate down.
/// </summary>
public record SeasonOutlook(int Points, int MatchesPlayed, int MatchesLeft)
{
    /// <summary>Points per club match so far, or null before the first match.</summary>
    public double? PointsPerMatch => MatchesPlayed > 0 ? (double)Points / MatchesPlayed : null;

    /// <summary>Points at the end of the season if the player keeps scoring at the same rate.</summary>
    public double? SameRateFinish => Points + PointsPerMatch * MatchesLeft;

    /// <summary>Points needed in each remaining match to end on this total, or null after the last match.</summary>
    public double? GetPointsPerMatchLeft(double finish) =>
        MatchesLeft > 0 ? (finish - Points) / MatchesLeft : null;
}
