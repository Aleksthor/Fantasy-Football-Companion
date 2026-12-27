namespace FplPlanner;

/// <summary>
/// The sums behind a season projection, for a player's FPL points or a team's league points.
/// A player's matches are the club's matches, so matches the player missed also pull the rate down.
/// </summary>
public record SeasonOutlook(int Points, int MatchesPlayed, int MatchesLeft)
{
    /// <summary>Points per club match so far, or null before the first match.</summary>
    public double? PointsPerMatch => MatchesPlayed > 0 ? (double)Points / MatchesPlayed : null;

    /// <summary>Points at the end of the season if the points keep coming at the same rate.</summary>
    public double? SameRateFinish => Points + PointsPerMatch * MatchesLeft;

    /// <summary>Points needed in each remaining match to end on this total, or null after the last match.</summary>
    public double? GetPointsPerMatchLeft(double finish) =>
        MatchesLeft > 0 ? (finish - Points) / MatchesLeft : null;
}
