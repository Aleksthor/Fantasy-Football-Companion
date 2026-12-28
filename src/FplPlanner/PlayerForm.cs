namespace FplPlanner;

/// <summary>
/// How well a player scores, in FPL points per club match. Matches the player missed count as 0 points.
/// </summary>
/// <param name="Matches">How many matches this season the form is based on.</param>
/// <param name="Short">Average of the last 5 matches, or null before the first match.</param>
/// <param name="Long">Average of the last 15 matches, or null before the first match.</param>
/// <param name="PastSeasons">Average of up to 5 past seasons, or null for a player who has none.</param>
/// <param name="FromPrice">What to expect from a player without past seasons, see <see cref="NewPlayerRate"/>. Null for everyone else.</param>
public record PlayerForm(int Matches, double? Short, double? Long, double? PastSeasons, double? FromPrice = null)
{
    // Change these numbers to tune the projections. They were checked against the first 17 gameweeks
    // of 2026/27, for the 200 most owned players, by projecting each player's next 5 matches.

    public const int ShortMatches = 5;
    public const int LongMatches = 15;

    /// <summary>How much of the form comes from the short form. The rest comes from the long form.</summary>
    private const double ShortShare = 0.6;

    /// <summary>After this many matches, form and past seasons count the same. Before that, past seasons count more.</summary>
    private const double EvenAfterMatches = 10;

    /// <summary>
    /// The same for a player without past seasons. A starting price says less than real seasons do, so form
    /// takes over sooner. Checked on the new players of 8 seasons.
    /// </summary>
    private const double NewPlayerEvenAfterMatches = 4;

    /// <summary>How much each past season counts, starting with last season.</summary>
    private static readonly double[] SeasonWeights = [5, 4, 3, 2, 1];

    // Every season has 38 matches for each club.
    private const double MatchesPerSeason = 38;

    /// <summary>Short and long form together, or null before the first match.</summary>
    private double? Recent =>
        Short is double shortForm && Long is double longForm ? double.Lerp(longForm, shortForm, ShortShare) : null;

    /// <summary>The points to expect in each match, or null if there is nothing to base them on yet.</summary>
    public double? PointsPerMatch => Recent is double recent && Start is double start
        ? double.Lerp(start, recent, Matches / (Matches + (PastSeasons is null ? NewPlayerEvenAfterMatches : EvenAfterMatches)))
        : Recent ?? Start;

    /// <summary>What to expect before the first match of the season.</summary>
    private double? Start => PastSeasons ?? FromPrice;

    /// <param name="points">The points in each match this season, oldest first.</param>
    /// <param name="pastSeasons">See <see cref="AverageSeasons"/>.</param>
    public static PlayerForm From(IReadOnlyCollection<int> points, double? pastSeasons) => new(
        points.Count,
        points.Count > 0 ? points.TakeLast(ShortMatches).Average() : null,
        points.Count > 0 ? points.TakeLast(LongMatches).Average() : null,
        pastSeasons);

    /// <summary>A stand-in for a player whose matches have not been downloaded: the same rate as so far this season.</summary>
    public static PlayerForm SameRate(int points, int matches)
    {
        double? rate = new SeasonOutlook(points, matches, 0).PointsPerMatch;
        return new PlayerForm(matches, rate, rate, null);
    }

    /// <summary>
    /// The points per match over the last 5 seasons, where newer seasons count more.
    /// Seasons the player did not play in are skipped. Returns null if that is all of them.
    /// </summary>
    /// <param name="seasonStart">The year this season started.</param>
    public static double? AverageSeasons(IEnumerable<PastSeasonDto> seasons, int seasonStart)
    {
        double points = 0;
        double totalWeight = 0;
        foreach (PastSeasonDto season in seasons.Where(season => season.Minutes > 0))
        {
            // Last season has index 0.
            int index = seasonStart - season.StartYear - 1;
            if (index >= 0 && index < SeasonWeights.Length)
            {
                points += SeasonWeights[index] * season.TotalPoints / MatchesPerSeason;
                totalWeight += SeasonWeights[index];
            }
        }

        return totalWeight > 0 ? points / totalWeight : null;
    }
}
