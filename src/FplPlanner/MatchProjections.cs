namespace FplPlanner;

/// <summary>One player's projection for the rest of the season.</summary>
/// <param name="PointsLeft">The points still to come, or null if there is nothing to base them on yet.</param>
/// <param name="MatchesLeft">How many matches they are shared between.</param>
/// <param name="Share">Works out one remaining match's share of the points.</param>
public record PlayerProjection(double? PointsLeft, int MatchesLeft, Func<Opponent, double?> Share)
{
    /// <summary>The points expected from one match, or null if it has been played.</summary>
    public double? GetPoints(Opponent opponent) => opponent.IsPlayed ? null : Share(opponent);

    /// <summary>The points expected from several matches together, or null if there is nothing to base them on yet.</summary>
    public double? GetTotal(IEnumerable<Opponent> matches) =>
        PointsLeft is null ? null : matches.Sum(match => GetPoints(match) ?? 0);
}

/// <summary>
/// Shares the points a player has left this season between their club's remaining matches. A match
/// against a team you expect to finish low gets a bigger share. The shares always add up to the points left.
/// </summary>
public class MatchProjections
{
    // Change these three numbers to tune the projections.

    /// <summary>How much the opponent matters. 0 makes every opponent equal, and higher numbers spread the matches out more.</summary>
    private const double OpponentEffect = 0.5;
    private const double HomeFactor = 1.1;
    private const double AwayFactor = 0.9;

    // A safety net, so that extreme settings can't give a match a negative share.
    private const double SmallestWeight = 0.05;
    private const int PointsForWin = 3;

    private readonly FixtureList _fixtures;

    // The final points total expected of each team, by team code.
    private readonly Dictionary<int, double> _finishes;
    private readonly double _averageFinish;

    public MatchProjections(LeagueTable table, LeaguePrediction prediction, FixtureList fixtures)
    {
        _fixtures = fixtures;
        _finishes = table.Teams.ToDictionary(
            team => team.Code,
            team => ExpectFinish(team.Outlook, prediction.Ranges.GetValueOrDefault(team.Code)));
        _averageFinish = _finishes.Values.Average();
    }

    /// <param name="player">The player to project.</param>
    /// <param name="estimate">Your own season total for the player, or null to use the same-rate finish.</param>
    public PlayerProjection Project(SquadPlayer player, int? estimate) =>
        Project(player.ClubId, player.Points, player.CanBuy, estimate);

    /// <inheritdoc cref="Project(SquadPlayer, int?)"/>
    public PlayerProjection Project(PlayerStats player, int? estimate) =>
        Project(player.ClubId, player.Points, player.CanBuy, estimate);

    private PlayerProjection Project(int clubId, int points, bool canBuy, int? estimate)
    {
        (int played, int left) = _fixtures.CountMatches(clubId);
        double? finish = estimate ?? new SeasonOutlook(points, played, left).SameRateFinish;

        // Nothing is left for someone who has already passed your estimate, or who has left the league.
        // Null means we can't tell: no estimate, and no matches played to work out a rate from.
        double? pointsLeft = !canBuy ? 0
            : finish is double total ? Math.Max(0, total - points)
            : null;

        double totalWeight = _fixtures.GetMatches(clubId).Where(match => !match.IsPlayed).Sum(GetWeight);
        return new PlayerProjection(pointsLeft, left, match => pointsLeft * GetWeight(match) / totalWeight);
    }

    private double GetWeight(Opponent opponent)
    {
        // Above zero for a team expected to finish below the average, and below zero for a stronger one.
        double weakness = _averageFinish > 0 ? (_averageFinish - _finishes[opponent.Code]) / _averageFinish : 0;
        double weight = (1 + OpponentEffect * weakness) * (opponent.IsHome ? HomeFactor : AwayFactor);
        return Math.Max(SmallestWeight, weight);
    }

    private static double ExpectFinish(SeasonOutlook outlook, PointsRange? range)
    {
        // With only one end of the range filled in, that end is the middle.
        double? middle = (range?.Low + range?.High) / 2.0 ?? range?.Low ?? range?.High;

        // A total the team can't end on, such as a typing mistake, is moved to the closest one it can.
        return middle is double points
            ? Math.Clamp(points, outlook.Points, outlook.Points + PointsForWin * outlook.MatchesLeft)
            : outlook.SameRateFinish ?? 0;
    }
}
