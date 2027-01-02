namespace FplPlanner;

/// <summary>What a player has done so far: the raw material the projections formula works with.</summary>
/// <param name="Matches">The club matches that are over this season, newest first. Missed matches are in it, with 0 points.</param>
/// <param name="PastSeasons">Earlier seasons the player was in, by how long ago they were. Last season is 1.</param>
/// <param name="PriceRate">What new players at this position and starting price tend to score, see <see cref="NewPlayerRate"/>.</param>
public record PlayerHistory(
    IReadOnlyList<PlayedMatchDto> Matches,
    IReadOnlyDictionary<int, PastSeasonDto> PastSeasons,
    double? PriceRate)
{
    /// <summary>
    /// A stand-in for a player whose matches have not been downloaded: every match gave the season's average.
    /// Nothing else is known about those matches.
    /// </summary>
    public static PlayerHistory SameRate(int points, int matches)
    {
        var average = new PlayedMatchDto(
            0, default, 0, false, matches > 0 ? (double)points / matches : null,
            null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);
        return new PlayerHistory(Enumerable.Repeat(average, matches).ToList(), new Dictionary<int, PastSeasonDto>(), null);
    }
}
