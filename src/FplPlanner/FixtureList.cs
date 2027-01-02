namespace FplPlanner;

/// <summary>
/// One match seen from one club's side. MatchId is FPL's ID for the match, and Code is the other club's code. Gameweek is null while a postponed
/// match has no new date. Difficulty is FPL's own rating, 1 (easy) to 5 (hard).
/// </summary>
public record Opponent(
    int MatchId,
    int Code,
    string Name,
    string ShortName,
    bool IsHome,
    int Difficulty,
    int? Gameweek,
    DateTimeOffset? Kickoff,
    bool IsPlayed);

/// <summary>Answers "who does this club play in this gameweek?".</summary>
public class FixtureList
{
    // Every match of the season, by club.
    private readonly ILookup<int, Opponent> _matches;

    private readonly HashSet<int> _playedMatchIds;

    private readonly Dictionary<int, int> _clubCodes;

    /// <summary>The year the season started, such as 2026 for 2026/27.</summary>
    public int SeasonStart { get; }

    public FixtureList(IReadOnlyCollection<FixtureDto> fixtures, IEnumerable<ClubDto> clubs)
    {
        Dictionary<int, ClubDto> clubsById = clubs.ToDictionary(club => club.Id);

        _clubCodes = clubsById.Values.ToDictionary(club => club.Id, club => club.Code);
        _playedMatchIds = fixtures.Where(match => match.FinishedProvisional).Select(match => match.Id).ToHashSet();
        SeasonStart = (fixtures.Min(match => match.KickoffTime) ?? DateTimeOffset.Now).Year;

        // Each match is stored twice, once for the home club and once for the away club.
        _matches = fixtures
            .OrderBy(match => match.KickoffTime)
            .SelectMany(match => new[]
            {
                (Club: match.TeamH, Opponent: See(match.TeamA, true, match.TeamHDifficulty, match)),
                (Club: match.TeamA, Opponent: See(match.TeamH, false, match.TeamADifficulty, match)),
            })
            .ToLookup(item => item.Club, item => item.Opponent);

        Opponent See(int clubId, bool isHome, int difficulty, FixtureDto match)
        {
            ClubDto club = clubsById[clubId];
            return new Opponent(
                match.Id,
                club.Code,
                club.Name,
                club.ShortName,
                isHome,
                difficulty,
                match.Event,
                match.KickoffTime,
                match.FinishedProvisional);
        }
    }

    /// <summary>All the club's matches this season, including postponed ones without a gameweek.</summary>
    public IEnumerable<Opponent> GetMatches(int clubId) => _matches[clubId];

    /// <summary>The club's code, or null for an ID that isn't in the league.</summary>
    public int? FindClubCode(int clubId) => _clubCodes.TryGetValue(clubId, out int code) ? code : null;

    public bool IsPlayed(int matchId) => _playedMatchIds.Contains(matchId);

    /// <summary>
    /// The club's next matches that have not kicked off yet, soonest first. These are matches, not
    /// gameweeks: a double gameweek counts as two, and a blank gameweek is skipped.
    /// </summary>
    public IEnumerable<Opponent> GetNextMatches(int clubId, int count, DateTimeOffset now) => _matches[clubId]
        .Where(opponent => opponent.Gameweek is not null && opponent.Kickoff > now)
        .Take(count);

    /// <summary>How many matches the club has played this season, and how many are left.</summary>
    public (int Played, int Left) CountMatches(int clubId)
    {
        int played = _matches[clubId].Count(opponent => opponent.IsPlayed);
        return (played, _matches[clubId].Count() - played);
    }

    /// <summary>Usually one opponent, two in a double gameweek, and none in a blank gameweek.</summary>
    public IEnumerable<Opponent> GetOpponents(int clubId, int gameweek) =>
        _matches[clubId].Where(opponent => opponent.Gameweek == gameweek);
}
