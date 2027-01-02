namespace FplPlanner;

/// <summary>Everything a formula can know about one player.</summary>
public record FormulaInput(
    PlayerHistory History,
    PlayerPosition Position,
    int Points,
    int Minutes,
    int? Estimate,
    decimal Price,
    decimal StartPrice,
    int MatchesPlayed,
    double? OwnFinish,
    double AverageFinish,
    double? AverageGoals,
    IReadOnlyList<ComingMatch> Matches,
    Func<int, int?> FindClubCode,
    Func<int, double?> FindFinish)
{
    public int MatchesLeft => Matches.Count;
}

/// <summary>One match still to come. Number is 1 for the next one.</summary>
public record ComingMatch(Opponent Opponent, int Number, double OpponentFinish, double? OpponentScored, double? OpponentConceded);

/// <summary>
/// What a formula sees while it runs: the player, and which match it is working on. Match is null for the
/// steps that are the same for every match. It remembers the answer of each step, so each one only runs once.
/// </summary>
public class FormulaContext
{
    // Every season has 38 matches for each club.
    private const double MatchesPerSeason = 38;

    private readonly FormulaContext _player;
    private readonly Dictionary<int, double?> _answers = [];
    private readonly List<FormulaContext> _matches = [];

    public FormulaContext(FormulaInput input)
    {
        Input = input;
        _player = this;
        _matches.AddRange(input.Matches.Select(match => new FormulaContext(this, match)));
    }

    private FormulaContext(FormulaContext player, ComingMatch match)
    {
        Input = player.Input;
        Match = match;
        _player = player;
    }

    public FormulaInput Input { get; }

    public ComingMatch? Match { get; }

    /// <summary>The match that average_last or total_last is looking at right now.</summary>
    public PlayedMatchDto? Past { get; private set; }

    /// <summary>One for each match the player has left, soonest first.</summary>
    public IReadOnlyList<FormulaContext> Matches => _player._matches;

    /// <summary>Runs a step, or returns the answer from last time.</summary>
    public double? Run(int step, bool isPerMatch, Func<FormulaContext, double?> formula)
    {
        FormulaContext owner = isPerMatch ? this : _player;
        if (!owner._answers.TryGetValue(step, out double? answer))
        {
            answer = formula(owner);
            owner._answers[step] = answer;
        }

        return answer;
    }

    /// <summary>The value in each of the last matches, or null if we don't know how many to look at. Skips matches where it is missing.</summary>
    public List<double>? GetLast(double? count, Func<FormulaContext, double?> value)
    {
        if (count is not double wanted)
        {
            return null;
        }

        List<double> values = [];
        PlayedMatchDto? before = Past;
        foreach (PlayedMatchDto match in Input.History.Matches)
        {
            if (values.Count >= Math.Round(wanted, MidpointRounding.AwayFromZero))
            {
                break;
            }

            Past = match;
            if (value(this) is double found)
            {
                values.Add(found);
            }
        }

        Past = before;
        return values;
    }

    /// <summary>The value in each match the player has left. Skips matches where it is missing.</summary>
    public List<double> GetLeft(Func<FormulaContext, double?> value) => Matches.Select(value).OfType<double>().ToList();

    /// <summary>Points per match in one earlier season, where 1 is last season. Null if the player was not in it.</summary>
    public double? GetPastSeason(double? yearsAgo) =>
        yearsAgo is double years and >= 1 and < 100
        && Input.History.PastSeasons.TryGetValue((int)Math.Round(years, MidpointRounding.AwayFromZero), out PastSeasonDto? season)
            ? season.TotalPoints / MatchesPerSeason
            : null;

    /// <summary>The average of earlier seasons. The first weight belongs to last season. Null if the player was in none of them.</summary>
    public double? GetPastSeasons(IEnumerable<double?> weights)
    {
        double points = 0;
        double totalWeight = 0;
        foreach ((int index, double? weight) in weights.Index())
        {
            if (weight is not double counts)
            {
                return null;
            }

            if (GetPastSeason(index + 1) is double rate)
            {
                points += counts * rate;
                totalWeight += counts;
            }
        }

        return totalWeight > 0 ? points / totalWeight : null;
    }
}

/// <summary>A formula that is ready to run, or a list of what is wrong with it.</summary>
public class CompiledFormula
{
    private readonly List<CompiledStep> _steps = [];
    private readonly string?[] _numberErrors;
    private readonly string?[] _stepErrors;
    private int _resultIndex = -1;

    /// <summary>The saved formula, which every page projects with.</summary>
    public static CompiledFormula Current { get; private set; } = LoadCurrent();

    /// <summary>True if there was a saved formula at startup that does not work, so the default is used instead.</summary>
    public static bool SavedWasBroken { get; private set; }

    public CompiledFormula(FormulaSheet sheet)
    {
        Sheet = sheet;
        _numberErrors = new string?[sheet.Numbers.Count];
        _stepErrors = new string?[sheet.Steps.Count];
        Compile();
    }

    public FormulaSheet Sheet { get; }

    /// <summary>What is wrong with each number's name, or null. In the same order as the sheet.</summary>
    public IReadOnlyList<string?> NumberErrors => _numberErrors;

    /// <summary>What is wrong with each step, or null. In the same order as the sheet.</summary>
    public IReadOnlyList<string?> StepErrors => _stepErrors;

    /// <summary>True if the formula can run.</summary>
    public bool IsValid => _resultIndex >= 0 && _numberErrors.Concat(_stepErrors).All(error => error is null);

    /// <summary>Whether a step has its own answer for each match.</summary>
    public bool IsPerMatch(int step) => _steps[step].IsPerMatch;

    /// <summary>The answer of a step. Only use this on a valid formula.</summary>
    public double? Run(int step, FormulaContext context) => _steps[step].Run(context);

    /// <summary>The points in the context's match.</summary>
    public double? RunResult(FormulaContext context) => Run(_resultIndex, context);

    /// <summary>Saves a valid formula and uses it on every page from now on.</summary>
    public static void Use(CompiledFormula formula)
    {
        formula.Sheet.Save();
        Current = formula;
        SavedWasBroken = false;
    }

    private static CompiledFormula LoadCurrent()
    {
        if (FormulaSheet.Load() is FormulaSheet saved)
        {
            var formula = new CompiledFormula(saved);
            if (formula.IsValid)
            {
                return formula;
            }

            SavedWasBroken = true;
        }

        return new CompiledFormula(FormulaSheet.Default);
    }

    private void Compile()
    {
        // The formula's own names. If a name is used twice, the first one keeps it.
        Dictionary<string, Func<FormulaContext, double?>> names = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> stepIndexes = new(StringComparer.OrdinalIgnoreCase);

        foreach ((int index, FormulaNumber number) in Sheet.Numbers.Index())
        {
            _numberErrors[index] = CheckName(number.Name)
                ?? (double.IsFinite(number.Value) ? null : "Type a number.");
            double value = number.Value;
            names.TryAdd(number.Name ?? "", _ => value);
        }

        foreach ((int index, FormulaStep item) in Sheet.Steps.Index())
        {
            var step = new CompiledStep(index);
            _steps.Add(step);
            _stepErrors[index] = CheckName(item.Name);
            if (names.TryAdd(item.Name ?? "", step.Run))
            {
                stepIndexes[item.Name ?? ""] = index;
            }
        }

        foreach ((int index, FormulaStep item) in Sheet.Steps.Index())
        {
            try
            {
                var parser = new FormulaParser(item.Expression ?? "", name => names.GetValueOrDefault(name));
                CompiledStep step = _steps[index];
                step.Formula = parser.Parse();
                step.IsPerMatch = parser.UsesMatch;
                foreach ((string name, bool isOutsideLeft) in parser.UsedNames)
                {
                    if (stepIndexes.TryGetValue(name, out int used))
                    {
                        step.Uses.Add((used, isOutsideLeft));
                    }
                }
            }
            catch (FormulaException error)
            {
                _stepErrors[index] ??= error.Message;
            }
        }

        FindCircles();

        // A step that uses a per-match step is per match too. Repeat until nothing changes, to follow long chains.
        bool hasChanged = true;
        while (hasChanged)
        {
            hasChanged = false;
            foreach (CompiledStep step in _steps.Where(step => !step.IsPerMatch))
            {
                if (step.Uses.Any(use => use.IsOutsideLeft && _steps[use.Step].IsPerMatch))
                {
                    step.IsPerMatch = true;
                    hasChanged = true;
                }
            }
        }

        _resultIndex = stepIndexes.GetValueOrDefault(FormulaSheet.ResultName, -1);

        string? CheckName(string? name) =>
            string.IsNullOrEmpty(name) ? "Give it a name."
            : !FormulaParser.IsName(name) ? "A name can only have letters a to z, digits and _, and can't start with a digit."
            : FormulaNames.Variables.Any(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                || FormulaNames.Functions.Any(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                ? $"\"{name}\" is built in. Pick another name."
            : names.ContainsKey(name) ? $"There is already something called \"{name}\"."
            : null;
    }

    // A step can't wait for its own answer, not even by way of other steps.
    private void FindCircles()
    {
        foreach ((int start, CompiledStep step) in _steps.Index())
        {
            HashSet<int> seen = [];
            Stack<int> open = new(step.Uses.Select(use => use.Step));
            while (open.TryPop(out int index))
            {
                if (index == start)
                {
                    _stepErrors[start] ??= "This goes in a circle: the step needs its own answer first.";
                    break;
                }

                if (seen.Add(index))
                {
                    foreach ((int used, _) in _steps[index].Uses)
                    {
                        open.Push(used);
                    }
                }
            }
        }
    }

    private class CompiledStep(int index)
    {
        public Func<FormulaContext, double?> Formula { get; set; } = _ => null;

        public bool IsPerMatch { get; set; }

        /// <summary>The steps this one needs, and whether each is used outside average_left and total_left.</summary>
        public List<(int Step, bool IsOutsideLeft)> Uses { get; } = [];

        public double? Run(FormulaContext context) => context.Run(index, IsPerMatch, Formula);
    }
}
