namespace FplPlanner;

/// <summary>What one player in the squad did in a gameweek.</summary>
/// <param name="Multiplier">How many times the points counted: 2 for the captain, and 0 for someone left on the bench.</param>
/// <param name="MatchIds">The player's matches, for whichever club they played for at the time.</param>
public record PlayerResult(int Points, int Minutes, int Multiplier, IReadOnlySet<int> MatchIds);

/// <summary>The team that played a gameweek, after FPL's automatic substitutions, and the points it got.</summary>
/// <param name="Players">Each of the 15 players' results, by player ID.</param>
/// <param name="Hit">Points taken off for transfers beyond the free ones.</param>
/// <param name="Chip">The chip played, such as "Free Hit", or null.</param>
public record GameweekResult(Lineup Lineup, IReadOnlyDictionary<int, PlayerResult> Players, int Hit, string? Chip)
{
    /// <summary>The team's points, with the hit already taken off.</summary>
    public int Total => Players.Values.Sum(player => player.Points * player.Multiplier) - Hit;
}
