namespace FplPlanner;

/// <summary>One transfer worth making.</summary>
/// <param name="Points">The projected points the team gains, after taking away <paramref name="Hit"/>.</param>
/// <param name="Hit">The extra points hit. Below zero if the transfer makes the plan's hits smaller.</param>
/// <param name="Bank">The money left after it.</param>
public record SuggestedTransfer(PlannedTransfer Transfer, double Points, int Hit, decimal Bank);

/// <summary>
/// Finds the best single transfers to add to the plan. It scores a team in the same way as the Optimal team
/// page, with the best eleven and captain in every gameweek, but keeps everything that is already planned.
/// </summary>
public class TransferSuggester
{
    // The points are shown with one decimal, so a smaller gain than this would look like +0.0.
    private const double SmallestGain = 0.05;

    private readonly TeamPlan _plan;
    private readonly int _gameweek;
    private readonly int _lastGameweek;
    private readonly Func<SquadPlayer, int, double> _getPoints;
    private readonly Dictionary<(int PlayerId, int Gameweek), Candidate> _candidates = [];

    /// <param name="gameweek">The gameweek to make the transfer in.</param>
    /// <param name="gameweekCount">How many gameweeks to add up the points for.</param>
    /// <param name="getPoints">A player's projected points in one gameweek.</param>
    public TransferSuggester(TeamPlan plan, int gameweek, int gameweekCount, Func<SquadPlayer, int, double> getPoints)
    {
        _plan = plan;
        _gameweek = gameweek;
        _lastGameweek = Math.Min(plan.LastGameweek, gameweek + gameweekCount - 1);
        _getPoints = getPoints;
    }

    /// <summary>
    /// The best transfers that gain points, best first. Each one is judged on its own. No player is in
    /// two of them, so that they don't all sell the same player.
    /// </summary>
    public IReadOnlyList<SuggestedTransfer> FindBest(IEnumerable<SquadPlayer> buyable, int count)
    {
        double pointsBefore = GetPoints(_plan);
        int hitBefore = _plan.GetTotalHit();

        List<SquadPlayer> arriving = buyable.ToList();
        IEnumerable<SuggestedTransfer> bestFirst = _plan.GetOwnedPlayers(_gameweek).Keys
            .SelectMany(outId => arriving.Select(player => new PlannedTransfer(outId, player.Id)))
            .Select(Judge)
            .OfType<SuggestedTransfer>()
            .Where(suggestion => suggestion.Points >= SmallestGain)
            // Selling either of two benched players often gains the same. Then the one that leaves more money is better.
            .OrderByDescending(suggestion => Math.Round(suggestion.Points, 1))
            .ThenByDescending(suggestion => suggestion.Bank);

        List<SuggestedTransfer> best = [];
        foreach (SuggestedTransfer suggestion in bestFirst)
        {
            if (best.Count < count && !best.Exists(better =>
                better.Transfer.OutId == suggestion.Transfer.OutId || better.Transfer.InId == suggestion.Transfer.InId))
            {
                best.Add(suggestion);
            }
        }

        return best;

        // Returns null if the transfer isn't possible.
        SuggestedTransfer? Judge(PlannedTransfer transfer)
        {
            if (_plan.GetTransferProblem(_gameweek, transfer.OutId, transfer.InId) != TransferProblem.None)
            {
                return null;
            }

            // Try it on a copy. That way later transfers, and the free transfers they need, are counted too.
            TeamPlan after = _plan.Copy();
            bool cancelsOthers = after.Transfer(_gameweek, transfer.OutId, transfer.InId).Count > 0;
            if (cancelsOthers || after.FindFirstOverBudget() is not null)
            {
                return null;
            }

            int hit = after.GetTotalHit() - hitBefore;
            return new SuggestedTransfer(transfer, GetPoints(after) - pointsBefore - hit, hit, after.GetBank(_gameweek));
        }
    }

    private double GetPoints(TeamPlan plan)
    {
        double total = 0;
        for (int gameweek = _gameweek; gameweek <= _lastGameweek; gameweek++)
        {
            List<Candidate> squad = plan.GetOwnedPlayers(gameweek).Keys.Select(id => GetCandidate(id, gameweek)).ToList();
            total += TeamOptimizer.Evaluate(squad, hit: 0).Points;
        }

        return total;
    }

    // The same players come back in almost every team we try, so remember their points.
    private Candidate GetCandidate(int playerId, int gameweek)
    {
        if (!_candidates.TryGetValue((playerId, gameweek), out Candidate? candidate))
        {
            SquadPlayer player = _plan.GetPlayer(playerId);
            candidate = new Candidate(player, player.Price, IsOwned: true, [_getPoints(player, gameweek)]);
            _candidates[(playerId, gameweek)] = candidate;
        }

        return candidate;
    }
}
