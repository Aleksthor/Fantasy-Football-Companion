namespace FplPlanner;

/// <summary>
/// One player's projection for the rest of the season. The formula decides the points in each match, and
/// everything else here is added up from them.
/// </summary>
public class PlayerProjection
{
    private readonly CompiledFormula _formula;
    private readonly FormulaContext _context;

    // By match ID.
    private readonly Dictionary<int, double?> _points;

    /// <param name="canBuy">False for someone who has left the league, so nothing is left for them.</param>
    public PlayerProjection(CompiledFormula formula, FormulaInput input, bool canBuy)
    {
        _formula = formula;
        _context = new FormulaContext(input);
        _points = _context.Matches.ToDictionary(
            match => match.Match!.Opponent.MatchId,
            match => canBuy ? formula.RunResult(match) : 0);
        PointsLeft = Add(_points.Values);
    }

    /// <summary>The points still to come, or null if there is nothing to base them on yet.</summary>
    public double? PointsLeft { get; }

    /// <summary>How many matches they come from.</summary>
    public int MatchesLeft => _points.Count;

    /// <summary>The average of the points expected in each remaining match, or null if there are none.</summary>
    public double? PointsPerMatch => MatchesLeft > 0 ? PointsLeft / MatchesLeft : null;

    /// <summary>The matches still to come, soonest first.</summary>
    public IEnumerable<Opponent> Matches => _context.Matches.Select(match => match.Match!.Opponent);

    /// <summary>The points expected from one match, or null if it has been played.</summary>
    public double? GetPoints(Opponent opponent) => _points.GetValueOrDefault(opponent.MatchId);

    /// <summary>The points expected from several matches together, or null if there is nothing to base them on yet.</summary>
    public double? GetTotal(IEnumerable<Opponent> matches) =>
        PointsLeft is null ? null : matches.Sum(match => GetPoints(match) ?? 0);

    /// <summary>The answer of one of the formula's steps. For a step that differs from match to match, say which match.</summary>
    public double? GetStep(int step, int? matchId) =>
        !_formula.IsPerMatch(step) ? _formula.Run(step, _context)
        : _context.Matches.FirstOrDefault(match => match.Match!.Opponent.MatchId == matchId) is FormulaContext match ? _formula.Run(step, match)
        : null;

    /// <summary>The steps that are the same for every match, with their answers. Leaves out the missing ones.</summary>
    public IEnumerable<(string Name, double Value)> GetPlayerSteps()
    {
        foreach ((int index, FormulaStep step) in _formula.Sheet.Steps.Index())
        {
            if (!_formula.IsPerMatch(index) && _formula.Run(index, _context) is double value)
            {
                yield return (step.Name, value);
            }
        }
    }

    private static double? Add(IReadOnlyCollection<double?> points) =>
        points.Count > 0 && points.All(item => item is null) ? null : points.Sum(item => item ?? 0);
}

/// <summary>
/// Collects what is known about a player and runs the projections formula on it. The formula itself, with
/// the default numbers, is in <see cref="FormulaSheet"/>.
/// </summary>
public class MatchProjections
{
    private const int PointsForWin = 3;

    private readonly FixtureList _fixtures;
    private readonly FormBook _forms;
    private readonly CompiledFormula _formula;

    // The final points total expected of each team, by team code.
    private readonly Dictionary<int, double> _finishes;
    private readonly double _averageFinish;
    private readonly Dictionary<int, TeamStanding> _teams;

    // Pages ask for the same player many times while they draw.
    private readonly Dictionary<(int PlayerId, int? Estimate), PlayerProjection> _projections = [];

    /// <param name="formula">The formula to use, or null for the saved one.</param>
    public MatchProjections(
        LeagueTable table, LeaguePrediction prediction, FixtureList fixtures, FormBook forms, CompiledFormula? formula = null)
    {
        _forms = forms;
        _fixtures = fixtures;
        _formula = formula ?? CompiledFormula.Current;
        _teams = table.Teams.ToDictionary(team => team.Code);
        _finishes = table.Teams.ToDictionary(
            team => team.Code,
            team => ExpectFinish(team.Outlook, prediction.Ranges.GetValueOrDefault(team.Code)));
        _averageFinish = _finishes.Values.Average();
    }

    /// <param name="player">The player to project.</param>
    /// <param name="estimate">Your own season total for the player, or null to go without one.</param>
    public PlayerProjection Project(SquadPlayer player, int? estimate) => Project(
        player.Id, player.ClubId, player.Position, player.Points, player.Minutes, player.Price, player.StartPrice, player.CanBuy, estimate);

    /// <inheritdoc cref="Project(SquadPlayer, int?)"/>
    public PlayerProjection Project(PlayerStats player, int? estimate) => Project(
        player.Id, player.ClubId, player.Position, player.Points, player.Minutes, player.Price, player.StartPrice, player.CanBuy, estimate);

    private PlayerProjection Project(
        int playerId, int clubId, PlayerPosition position, int points, int minutes, decimal price, decimal startPrice, bool canBuy, int? estimate)
    {
        if (_projections.TryGetValue((playerId, estimate), out PlayerProjection? known))
        {
            return known;
        }

        (int played, _) = _fixtures.CountMatches(clubId);
        var input = new FormulaInput(
            _forms.Find(playerId) ?? PlayerHistory.SameRate(points, played),
            position,
            points,
            minutes,
            estimate,
            price,
            startPrice,
            played,
            FindFinish(clubId),
            _averageFinish,
            _teams.Values.Average(team => team.ScoredPerMatch),
            _fixtures.GetMatches(clubId)
                .Where(match => !match.IsPlayed)
                // Postponed matches without a date come last.
                .OrderBy(match => match.Kickoff ?? DateTimeOffset.MaxValue)
                .Select((match, index) => new ComingMatch(
                    match, index + 1, _finishes[match.Code], _teams[match.Code].ScoredPerMatch, _teams[match.Code].ConcededPerMatch))
                .ToList(),
            _fixtures.FindClubCode,
            FindFinish);
        return _projections[(playerId, estimate)] = new PlayerProjection(_formula, input, canBuy);
    }

    private double? FindFinish(int clubId) =>
        _fixtures.FindClubCode(clubId) is int code && _finishes.TryGetValue(code, out double finish) ? finish : null;

    private static double ExpectFinish(SeasonOutlook outlook, PointsRange? range)
    {
        // With only one end of the range filled in, that end is the middle.
        double? middle = (range?.Low + range?.High) / 2.0 ?? range?.Low ?? range?.High;

        // A total the team can't end on, such as a typing mistake, is moved to the closest one it can.
        return middle is double points
            ? Math.Clamp(points, outlook.Points, outlook.Points + PointsForWin * outlook.MatchesLeft)
            : outlook.SameRateFinish ?? 0;
    }
}
