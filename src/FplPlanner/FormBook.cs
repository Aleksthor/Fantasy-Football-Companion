namespace FplPlanner;

/// <summary>
/// The form of every player we have needed so far. FPL has a separate download for each player,
/// so each one is only fetched when a page needs it, and then kept until the app closes or you refresh.
/// </summary>
public class FormBook
{
    // Be gentle with FPL: never ask for more players than this at the same time.
    private const int MaxDownloads = 8;

    private readonly Dictionary<int, PlayerForm> _forms = [];

    /// <summary>The one book that all pages share.</summary>
    public static FormBook Current { get; } = new();

    /// <summary>The player's form, or null if it has not been downloaded.</summary>
    public PlayerForm? Find(int playerId) => _forms.GetValueOrDefault(playerId);

    /// <summary>Downloads the form of these players. Unless you refresh, players already in the book are skipped.</summary>
    public async Task LoadAsync(FplClient fpl, IEnumerable<int> playerIds, FixtureList fixtures, bool refresh = false)
    {
        List<int> wanted = playerIds.Distinct().Where(id => refresh || !_forms.ContainsKey(id)).ToList();
        foreach (int[] batch in wanted.Chunk(MaxDownloads))
        {
            PlayerSummaryDto[] summaries = await Task.WhenAll(batch.Select(fpl.GetPlayerSummaryAsync));
            foreach ((int id, PlayerSummaryDto summary) in batch.Zip(summaries))
            {
                _forms[id] = MakeForm(summary, fixtures);
            }
        }
    }

    private static PlayerForm MakeForm(PlayerSummaryDto summary, FixtureList fixtures)
    {
        // A match that is still being played would look like a bad one, so wait until it is over.
        List<int> points = summary.History
            .Where(match => fixtures.IsPlayed(match.Fixture))
            .OrderBy(match => match.KickoffTime)
            .Select(match => match.TotalPoints)
            .ToList();
        return PlayerForm.From(points, PlayerForm.AverageSeasons(summary.HistoryPast, fixtures.SeasonStart));
    }
}
