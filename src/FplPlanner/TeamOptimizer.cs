using Google.OrTools.LinearSolver;

namespace FplPlanner;

/// <summary>A player the optimizer may pick.</summary>
/// <param name="Cost">What the player takes out of the budget, in millions.</param>
/// <param name="Points">The projected points in each gameweek, soonest first.</param>
public record Candidate(SquadPlayer Player, decimal Cost, bool IsOwned, IReadOnlyList<double> Points);

/// <summary>One of the 15 players in a finished team, and what they add to its total.</summary>
/// <param name="Points">Points from the gameweeks the player starts, counted twice as captain.</param>
public record TeamMember(Candidate Candidate, double Points, int Starts, int Captaincies);

/// <summary>Fifteen players and the points they score when the best eleven and captain play each gameweek.</summary>
public record OptimalTeam(IReadOnlyList<TeamMember> Members, int Hit)
{
    /// <summary>Projected points, after taking away the points hit.</summary>
    public double Points => Members.Sum(member => member.Points) - Hit;

    public decimal Cost => Members.Sum(member => member.Candidate.Cost);
}

/// <summary>
/// Finds the 15 players who score the most projected points within the budget and the FPL rules.
/// We describe the rules as sums, such as "all defenders picked = 5", and the solver finds the
/// combination that no other can beat, without having to try them all.
/// </summary>
public static class TeamOptimizer
{
    /// <summary>How many players of each position a squad has.</summary>
    public static IReadOnlyDictionary<PlayerPosition, int> SquadSizes { get; } = new Dictionary<PlayerPosition, int>
    {
        [PlayerPosition.Goalkeeper] = 2,
        [PlayerPosition.Defender] = 5,
        [PlayerPosition.Midfielder] = 5,
        [PlayerPosition.Forward] = 3,
    };

    // The fewest that must start. There is no need for a maximum, except for the goalkeeper: the squad sets it.
    private static readonly Dictionary<PlayerPosition, int> FewestStarters = new()
    {
        [PlayerPosition.Goalkeeper] = 1,
        [PlayerPosition.Defender] = 3,
        [PlayerPosition.Midfielder] = 2,
        [PlayerPosition.Forward] = 1,
    };

    // These only decide between teams that are level: fewer transfers first, then the stronger bench.
    // They are far too small to beat a real difference in points.
    private const double TransferTieBreak = 0.001;
    private const double BenchTieBreak = 0.00001;

    /// <summary>Finds the best team when transfers cost nothing, or null if no legal team fits the budget.</summary>
    public static OptimalTeam? FindBestTeam(IReadOnlyList<Candidate> candidates, decimal budget) =>
        Solve(candidates, budget, freeTransfers: null);

    /// <summary>
    /// Finds the best team to reach from the players we own, when all transfers are made at once and each
    /// one beyond the free ones costs points. Returns null if no legal team fits the budget.
    /// </summary>
    public static OptimalTeam? FindBestTransfers(IReadOnlyList<Candidate> candidates, decimal budget, int freeTransfers) =>
        Solve(candidates, budget, freeTransfers);

    /// <summary>Picks the best eleven and captain for every gameweek, and adds up who scores what.</summary>
    public static OptimalTeam Evaluate(IReadOnlyList<Candidate> squad, int hit)
    {
        var points = new double[squad.Count];
        var starts = new int[squad.Count];
        var captaincies = new int[squad.Count];
        int gameweeks = squad.Count > 0 ? squad[0].Points.Count : 0;

        for (int gameweek = 0; gameweek < gameweeks; gameweek++)
        {
            List<int> starters = PickStarters(squad, player => squad[player].Points[gameweek]);
            foreach (int player in starters)
            {
                points[player] += squad[player].Points[gameweek];
                starts[player]++;
            }

            int captain = starters.MaxBy(player => squad[player].Points[gameweek]);
            points[captain] += squad[captain].Points[gameweek];
            captaincies[captain]++;
        }

        List<TeamMember> members = squad
            .Select((candidate, index) => new TeamMember(candidate, points[index], starts[index], captaincies[index]))
            .ToList();
        return new OptimalTeam(members, hit);
    }

    /// <summary>Picks the legal eleven with the highest score.</summary>
    /// <returns>Places in the squad list, not player IDs.</returns>
    public static List<int> PickStarters(IReadOnlyList<Candidate> squad, Func<int, double> getScore)
    {
        List<int> bestFirst = Enumerable.Range(0, squad.Count).OrderByDescending(getScore).ToList();

        // First the ones every line-up needs, then the best of the rest. Only one goalkeeper can play.
        List<int> starters = FewestStarters
            .SelectMany(rule => bestFirst.Where(player => PositionOf(player) == rule.Key).Take(rule.Value))
            .ToList();
        starters.AddRange(bestFirst
            .Except(starters)
            .Where(player => PositionOf(player) != PlayerPosition.Goalkeeper)
            .Take(Lineup.StarterCount - starters.Count)
            .ToList());
        return starters;

        PlayerPosition PositionOf(int player) => squad[player].Player.Position;
    }

    private static OptimalTeam? Solve(IReadOnlyList<Candidate> candidates, decimal budget, int? freeTransfers)
    {
        using Solver solver = Solver.CreateSolver("SCIP")
            ?? throw new InvalidOperationException("The SCIP solver is missing from OR-Tools.");
        Objective total = solver.Objective();
        total.SetMaximization();

        // One yes/no answer per player: is this player in the squad?
        Variable[] picked = candidates.Select(candidate => solver.MakeBoolVar($"pick {candidate.Player.Id}")).ToArray();

        foreach ((PlayerPosition position, int size) in SquadSizes)
        {
            Constraint rule = solver.MakeConstraint(size, size);
            AddAll(rule, picked, candidate => candidate.Player.Position == position);
        }

        foreach (IGrouping<int, Candidate> club in candidates.GroupBy(candidate => candidate.Player.ClubId))
        {
            // FPL lets you keep a fourth player from a club if one you already own moves there.
            int owned = freeTransfers is null ? 0 : club.Count(candidate => candidate.IsOwned);
            Constraint rule = solver.MakeConstraint(0, Math.Max(TeamPlan.MaxPlayersPerClub, owned));
            AddAll(rule, picked, candidate => candidate.Player.ClubId == club.Key);
        }

        // Prices go up in steps of 0.1, so counting in tenths keeps the sum in whole numbers.
        Constraint money = solver.MakeConstraint(double.NegativeInfinity, (double)(budget * 10));
        for (int i = 0; i < candidates.Count; i++)
        {
            money.SetCoefficient(picked[i], (double)(candidates[i].Cost * 10));
            total.SetCoefficient(picked[i], candidates[i].Points.Sum() * BenchTieBreak);
        }

        if (freeTransfers is int free)
        {
            // Paid transfers = players bought - free ones, but never below zero.
            Variable paid = solver.MakeNumVar(0, double.PositiveInfinity, "paid transfers");
            total.SetCoefficient(paid, -TeamPlan.PointsPerExtraTransfer);
            Constraint rule = solver.MakeConstraint(double.NegativeInfinity, free);
            rule.SetCoefficient(paid, -1);
            for (int i = 0; i < candidates.Count; i++)
            {
                if (!candidates[i].IsOwned)
                {
                    rule.SetCoefficient(picked[i], 1);
                    total.SetCoefficient(picked[i], total.GetCoefficient(picked[i]) - TransferTieBreak);
                }
            }
        }

        for (int gameweek = 0; gameweek < candidates[0].Points.Count; gameweek++)
        {
            AddGameweek(solver, candidates, picked, gameweek);
        }

        // By default the solver stops when it is within 0.01% of the best answer. We want the best one.
        using var settings = new MPSolverParameters();
        settings.SetDoubleParam(MPSolverParameters.DoubleParam.RELATIVE_MIP_GAP, 1e-7);
        if (solver.Solve(settings) != Solver.ResultStatus.OPTIMAL)
        {
            return null;
        }

        List<Candidate> squad = candidates.Where((_, i) => picked[i].SolutionValue() > 0.5).ToList();
        int bought = squad.Count(candidate => !candidate.IsOwned);
        int hit = freeTransfers is int allowed
            ? Math.Max(0, bought - allowed) * TeamPlan.PointsPerExtraTransfer
            : 0;
        return Evaluate(squad, hit);

        void AddAll(Constraint rule, Variable[] variables, Func<Candidate, bool> include)
        {
            for (int i = 0; i < variables.Length; i++)
            {
                if (include(candidates[i]))
                {
                    rule.SetCoefficient(variables[i], 1);
                }
            }
        }
    }

    // Lets the solver choose eleven starters and a captain from the squad in one gameweek.
    // These are not yes/no variables: once the squad is chosen, no mix of players can beat the
    // best eleven and captain, so whole numbers would only make the solver slower.
    private static void AddGameweek(Solver solver, IReadOnlyList<Candidate> candidates, Variable[] picked, int gameweek)
    {
        Constraint eleven = solver.MakeConstraint(Lineup.StarterCount, Lineup.StarterCount);
        Constraint oneCaptain = solver.MakeConstraint(1, 1);
        Dictionary<PlayerPosition, Constraint> formation = FewestStarters.ToDictionary(
            rule => rule.Key,
            rule => solver.MakeConstraint(
                rule.Value,
                rule.Key == PlayerPosition.Goalkeeper ? rule.Value : SquadSizes[rule.Key]));

        for (int i = 0; i < candidates.Count; i++)
        {
            double points = candidates[i].Points[gameweek];
            Variable starts = solver.MakeNumVar(0, 1, "");
            Variable captain = solver.MakeNumVar(0, 1, "");
            solver.Objective().SetCoefficient(starts, points);
            solver.Objective().SetCoefficient(captain, points);

            eleven.SetCoefficient(starts, 1);
            oneCaptain.SetCoefficient(captain, 1);
            formation[candidates[i].Player.Position].SetCoefficient(starts, 1);

            // Only players in the squad can start or be captain.
            foreach (Variable role in new[] { starts, captain })
            {
                Constraint needsPlace = solver.MakeConstraint(double.NegativeInfinity, 0);
                needsPlace.SetCoefficient(role, 1);
                needsPlace.SetCoefficient(picked[i], -1);
            }
        }
    }
}
