namespace FplPlanner;

/// <summary>What the book needs to know about a player. Both <see cref="SquadPlayer"/> and <see cref="PlayerStats"/> have it.</summary>
public interface IFormPlayer
{
    int Id { get; }
    PlayerPosition Position { get; }
    decimal StartPrice { get; }
}

/// <summary>
/// The matches and past seasons of every player we have needed so far. FPL has a separate download for each player,
/// so each one is only fetched when a page needs it, and then kept until the app closes or you refresh.
/// </summary>
public class FormBook
{
    // Be gentle with FPL: never ask for more players than this at the same time.
    private const int MaxDownloads = 8;

    private readonly Dictionary<int, PlayerHistory> _histories = [];

    /// <summary>The one book that all pages share.</summary>
    public static FormBook Current { get; } = new();

    /// <summary>The player's history, or null if it has not been downloaded.</summary>
    public PlayerHistory? Find(int playerId) => _histories.GetValueOrDefault(playerId);

    /// <summary>Downloads the history of these players. Unless you refresh, players already in the book are skipped.</summary>
    public async Task LoadAsync(FplClient fpl, IEnumerable<IFormPlayer> players, FixtureList fixtures, bool refresh = false)
    {
        List<IFormPlayer> wanted = players.DistinctBy(player => player.Id).Where(player => refresh || !_histories.ContainsKey(player.Id)).ToList();
        foreach (IFormPlayer[] batch in wanted.Chunk(MaxDownloads))
        {
            PlayerSummaryDto[] summaries = await Task.WhenAll(batch.Select(player => fpl.GetPlayerSummaryAsync(player.Id)));
            foreach ((IFormPlayer player, PlayerSummaryDto summary) in batch.Zip(summaries))
            {
                _histories[player.Id] = MakeHistory(player, summary, fixtures);
            }
        }
    }

    private static PlayerHistory MakeHistory(IFormPlayer player, PlayerSummaryDto summary, FixtureList fixtures) => new(
        // A match that is still being played would look like a bad one, so wait until it is over.
        summary.History
            .Where(match => fixtures.IsPlayed(match.Fixture))
            .OrderByDescending(match => match.KickoffTime)
            .ToList(),
        summary.HistoryPast
            .Where(season => season.Minutes > 0)
            .GroupBy(season => fixtures.SeasonStart - season.StartYear)
            .ToDictionary(group => group.Key, group => group.First()),
        NewPlayerRate.GetPointsPerMatch(player.Position, player.StartPrice));
}
