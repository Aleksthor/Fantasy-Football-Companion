namespace FplPlanner;

/// <summary>One match seen from one club's side. Difficulty is FPL's own rating, 1 (easy) to 5 (hard).</summary>
public record Opponent(string Name, string ShortName, bool IsHome, int Difficulty, DateTimeOffset? Kickoff);

/// <summary>Answers "who does this club play in this gameweek?".</summary>
public class FixtureList
{
    private readonly ILookup<(int Club, int Gameweek), Opponent> _opponents;

    // For each club, one true or false per match in the season: has it been played?
    private readonly ILookup<int, bool> _isPlayed;

    public FixtureList(IReadOnlyCollection<FixtureDto> fixtures, IEnumerable<ClubDto> clubs)
    {
        Dictionary<int, ClubDto> clubsById = clubs.ToDictionary(club => club.Id);

        // Each match is stored twice, once for the home club and once for the away club.
        _opponents = fixtures
            .Where(match => match.Event is not null)
            .OrderBy(match => match.KickoffTime)
            .SelectMany(match => new[]
            {
                (Key: (match.TeamH, match.Event!.Value), Opponent: See(match.TeamA, true, match.TeamHDifficulty, match)),
                (Key: (match.TeamA, match.Event!.Value), Opponent: See(match.TeamH, false, match.TeamADifficulty, match)),
            })
            .ToLookup(item => item.Key, item => item.Opponent);

        // Unlike above, postponed matches without a gameweek count here: they are still to be played.
        _isPlayed = fixtures
            .SelectMany(match => new[] { (Club: match.TeamH, match.FinishedProvisional), (Club: match.TeamA, match.FinishedProvisional) })
            .ToLookup(item => item.Club, item => item.FinishedProvisional);

        Opponent See(int club, bool isHome, int difficulty, FixtureDto match) =>
            new(clubsById[club].Name, clubsById[club].ShortName, isHome, difficulty, match.KickoffTime);
    }

    /// <summary>
    /// The club's next matches that have not kicked off yet, soonest first. These are matches, not
    /// gameweeks: a double gameweek counts as two, and a blank gameweek is skipped.
    /// </summary>
    public IEnumerable<Opponent> GetNextMatches(int clubId, int count, DateTimeOffset now) => _opponents
        .Where(group => group.Key.Club == clubId)
        .SelectMany(group => group)
        .Where(opponent => opponent.Kickoff > now)
        .OrderBy(opponent => opponent.Kickoff)
        .Take(count);

    /// <summary>How many matches the club has played this season, and how many are left.</summary>
    public (int Played, int Left) CountMatches(int clubId)
    {
        int played = _isPlayed[clubId].Count(isPlayed => isPlayed);
        return (played, _isPlayed[clubId].Count() - played);
    }

    /// <summary>Usually one opponent, two in a double gameweek, and none in a blank gameweek.</summary>
    public IEnumerable<Opponent> GetOpponents(int clubId, int gameweek) => _opponents[(clubId, gameweek)];
}
