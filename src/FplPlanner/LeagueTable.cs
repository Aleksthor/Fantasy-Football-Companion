namespace FplPlanner;

/// <summary>One team's row in the league table, and where it is heading.</summary>
public record TeamStanding(
    int Code,
    string Name,
    int Position,
    int Won,
    int Drawn,
    int Lost,
    int GoalDifference,
    int Scored,
    SeasonOutlook Outlook,
    int ProjectedPosition)
{
    /// <summary>Goals scored per match, or null before the first match.</summary>
    public double? ScoredPerMatch => Outlook.MatchesPlayed > 0 ? (double)Scored / Outlook.MatchesPlayed : null;

    /// <summary>Goals let in per match, or null before the first match.</summary>
    public double? ConcededPerMatch => Outlook.MatchesPlayed > 0 ? (double)(Scored - GoalDifference) / Outlook.MatchesPlayed : null;
}

/// <summary>
/// The Premier League table. FPL does not send one that is up to date, so we add up the results ourselves.
/// Points the league has deducted from a team are not in FPL's data, so they are not counted.
/// </summary>
public class LeagueTable
{
    /// <summary>Every team, from first place to last.</summary>
    public IReadOnlyList<TeamStanding> Teams { get; }

    public LeagueTable(IReadOnlyCollection<FixtureDto> fixtures, IReadOnlyCollection<ClubDto> clubs)
    {
        // Each match is stored twice, once from each team's side.
        ILookup<int, (bool IsPlayed, int Scored, int Conceded)> matches = fixtures
            .SelectMany(match =>
            {
                int home = match.TeamHScore ?? 0;
                int away = match.TeamAScore ?? 0;
                return new[]
                {
                    (Club: match.TeamH, Result: (match.FinishedProvisional, home, away)),
                    (Club: match.TeamA, Result: (match.FinishedProvisional, away, home)),
                };
            })
            .ToLookup(item => item.Club, item => item.Result);

        // The league's own order: points, then goal difference, then goals scored.
        var table = clubs
            .Select(club =>
            {
                var played = matches[club.Id].Where(match => match.IsPlayed).ToList();
                int won = played.Count(match => match.Scored > match.Conceded);
                int drawn = played.Count(match => match.Scored == match.Conceded);
                int scored = played.Sum(match => match.Scored);
                return new
                {
                    Club = club,
                    Won = won,
                    Drawn = drawn,
                    Lost = played.Count - won - drawn,
                    Scored = scored,
                    GoalDifference = scored - played.Sum(match => match.Conceded),
                    Outlook = new SeasonOutlook(
                        3 * won + drawn, played.Count, matches[club.Id].Count() - played.Count),
                };
            })
            .OrderByDescending(team => team.Outlook.Points)
            .ThenByDescending(team => team.GoalDifference)
            .ThenByDescending(team => team.Scored)
            .ThenBy(team => team.Club.Name)
            .ToList();

        // Only differs from the table when some teams have played more matches than others.
        // OrderBy keeps the table's order for teams that are level.
        List<int> projectedOrder = table
            .OrderByDescending(team => team.Outlook.SameRateFinish)
            .Select(team => team.Club.Id)
            .ToList();

        Teams = table
            .Select((team, index) => new TeamStanding(
                team.Club.Code,
                team.Club.Name,
                index + 1,
                team.Won,
                team.Drawn,
                team.Lost,
                team.GoalDifference,
                team.Scored,
                team.Outlook,
                projectedOrder.IndexOf(team.Club.Id) + 1))
            .ToList();
    }
}
