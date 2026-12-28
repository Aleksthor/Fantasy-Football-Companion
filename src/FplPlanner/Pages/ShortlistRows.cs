using System.Globalization;

namespace FplPlanner.Pages;

/// <summary>One position's list on the Shortlist page.</summary>
public record ShortlistSection(
    PlayerPosition Position,
    string Title,
    string AddText,
    IReadOnlyList<StatHeader> StatHeaders,
    IReadOnlyList<ShortlistRow> Rows)
{
    public bool IsEmpty => Rows.Count == 0;
}

/// <summary>The heading above a column that only some positions have, such as "Saves/90".</summary>
public record StatHeader(string Text, string Details);

/// <summary>One shortlisted player, as text ready to draw.</summary>
public record ShortlistRow(
    int PlayerCode,
    string Name,
    string FullName,
    string Club,
    string ClubName,
    string Price,
    string Points,
    string Minutes,
    IReadOnlyList<string> Stats,
    IReadOnlyList<OpponentTag> NextMatches,
    string ProjectedFinish,
    string ProjectedPerMatch,
    string ProjectedDetails,
    EstimateInput Estimate)
{
    public const int MatchCount = 5;

    public string RemoveText => $"Remove {Name} from the shortlist";

    public string EstimateLabel => $"Your season total for {Name}";

    public string NextPointsDetails =>
        $"{Name}'s projected points in the next {MatchCount} matches, from form, past seasons and your estimate if you typed one.";

    public static ShortlistRow For(PlayerStats player, FixtureList fixtures, MatchProjections projections, int? estimate, DateTimeOffset now)
    {
        List<Opponent> nextMatches = fixtures.GetNextMatches(player.ClubId, MatchCount, now).ToList();
        (int played, int left) = fixtures.CountMatches(player.ClubId);
        PlayerProjection projection = projections.Project(player, null);
        return new ShortlistRow(
            player.Code,
            player.Name,
            player.FullName,
            player.Club,
            player.ClubName,
            PlayerText.Money(player.Price),
            player.Points.ToString(CultureInfo.InvariantCulture),
            player.Minutes.ToString("N0", CultureInfo.InvariantCulture),
            GetStats(player).Select(stat => stat.ToString("0.00", CultureInfo.InvariantCulture)).ToList(),
            nextMatches.Select(opponent => OpponentTag.For(opponent)).ToList(),
            PlayerText.Points(player.Points + projection.PointsLeft),
            PlayerText.PerMatch(projection.PointsPerMatch),
            $"{player.Points} points so far, {left} matches left.\n{PlayerText.Form(projection.Form)}",
            new EstimateInput(
                player.Code,
                new SeasonOutlook(player.Points, played, left),
                points => projections.Project(player, points).GetTotal(nextMatches),
                estimate));
    }

    /// <summary>The columns that belong to a position, in the same order as <see cref="GetStats"/>.</summary>
    public static IReadOnlyList<StatHeader> GetStatHeaders(PlayerPosition position) => position switch
    {
        PlayerPosition.Goalkeeper => [new("Saves/90", "Saves per 90 minutes played.")],
        PlayerPosition.Defender =>
        [
            new("Defcon/90", "Defensive contributions per 90 minutes played: clearances, blocks, interceptions and tackles."),
        ],
        _ =>
        [
            new("xG/90", "Expected goals per 90 minutes played."),
            new("xA/90", "Expected assists per 90 minutes played."),
        ],
    };

    private static double[] GetStats(PlayerStats player) => player.Position switch
    {
        PlayerPosition.Goalkeeper => [player.SavesPer90],
        PlayerPosition.Defender => [player.DefconPer90],
        _ => [player.ExpectedGoalsPer90, player.ExpectedAssistsPer90],
    };
}

/// <summary>One player in the list you add from.</summary>
public record PickerRow(
    int PlayerCode, string Name, string FullName, string Club, string ClubName, string Price, int Points, bool CanAdd)
{
    public static PickerRow For(PlayerStats player, bool canAdd) => new(
        player.Code, player.Name, player.FullName, player.Club, player.ClubName, PlayerText.Money(player.Price), player.Points, canAdd);
}

public static class PlayerText
{
    private const string Unknown = "-";

    public static string Points(double? points) =>
        points?.ToString("0", CultureInfo.InvariantCulture) ?? Unknown;

    public static string PerMatch(double? points) =>
        points?.ToString("0.0", CultureInfo.InvariantCulture) ?? Unknown;

    /// <summary>The averages a projection is made from.</summary>
    public static string Form(PlayerForm form) =>
        $"Points per match: {PerMatch(form.Short)} in the last {PlayerForm.ShortMatches}, "
            + $"{PerMatch(form.Long)} in the last {PlayerForm.LongMatches}, "
            + (form.FromPrice is double rate
                ? $"{PerMatch(rate)} expected from their starting price."
                : $"{PerMatch(form.PastSeasons)} in past seasons.");

    /// <summary>An amount in millions, such as "£7.5m" or "-£0.5m".</summary>
    public static string Money(decimal millions) =>
        string.Create(CultureInfo.InvariantCulture, $"{(millions < 0 ? "-" : "")}£{Math.Abs(millions):0.0}m");
}
