namespace FplPlanner;

/// <summary>Where a built-in name has a value.</summary>
public enum FormulaScope
{
    /// <summary>The same everywhere.</summary>
    Player,

    /// <summary>Different for each match still to come.</summary>
    Match,

    /// <summary>Different for each match that is over. Only works inside average_last and total_last.</summary>
    PastMatch,
}

/// <summary>A built-in name that formulas can use.</summary>
public record FormulaVariable(string Name, FormulaScope Scope, string Details, Func<FormulaContext, double?> Read);

/// <summary>A built-in function. Example is what the Formula page inserts.</summary>
public record FormulaFunction(string Name, string Example, string Details);

/// <summary>Everything a formula can use without defining it first. To add a name, add a line here.</summary>
public static class FormulaNames
{
    public static IReadOnlyList<FormulaVariable> Variables { get; } =
    [
        Player("matches", "The player's matches this season that are over, also the ones they missed.", c => c.Input.History.Matches.Count),
        Player("season_points", "FPL points so far this season.", c => c.Input.Points),
        Player("season_minutes", "Minutes played so far this season.", c => c.Input.Minutes),
        Player("estimate", "Your season total from the Shortlist page. Missing if you haven't typed one.", c => c.Input.Estimate),
        Player("price", "The price now, in millions.", c => (double)c.Input.Price),
        Player("start_price", "The price when FPL added the player, in millions.", c => (double)c.Input.StartPrice),
        Player("price_rate", "Points per match that new players at this position and starting price tend to get.", c => c.Input.History.PriceRate),
        Player("is_goalkeeper", "1 for a goalkeeper, else 0.", c => Is(c, PlayerPosition.Goalkeeper)),
        Player("is_defender", "1 for a defender, else 0.", c => Is(c, PlayerPosition.Defender)),
        Player("is_midfielder", "1 for a midfielder, else 0.", c => Is(c, PlayerPosition.Midfielder)),
        Player("is_attacker", "1 for an attacker, else 0.", c => Is(c, PlayerPosition.Forward)),
        Player("club_matches_played", "How many matches the club has played.", c => c.Input.MatchesPlayed),
        Player("club_matches_left", "How many matches the club has left.", c => c.Input.MatchesLeft),
        Player("own_finish", "The points the player's own club ends the season on, from the Teams page.", c => c.Input.OwnFinish),
        Player("average_finish", "The points an average club ends the season on, from the Teams page.", c => c.Input.AverageFinish),
        Player("average_goals", "Goals an average club scores per match this season.", c => c.Input.AverageGoals),

        Match("home", "1 at home, 0 away.", c => ToNumber(c.Match!.Opponent.IsHome)),
        Match("opponent_finish", "The points the opponent ends the season on, from the Teams page.", c => c.Match!.OpponentFinish),
        Match("opponent_scored", "Goals the opponent scores per match this season.", c => c.Match!.OpponentScored),
        Match("opponent_conceded", "Goals the opponent lets in per match this season.", c => c.Match!.OpponentConceded),
        Match("difficulty", "FPL's own rating of the match, 1 (easy) to 5 (hard).", c => c.Match!.Opponent.Difficulty),
        Match("gameweek", "The gameweek. Missing for a postponed match without a date.", c => c.Match!.Opponent.Gameweek),
        Match("match_number", "1 for the next match, 2 for the one after that, and so on.", c => c.Match!.Number),

        Past("points", "FPL points in that match.", c => c.Past!.TotalPoints),
        Past("minutes", "Minutes played.", c => c.Past!.Minutes),
        Past("started", "1 if the player started, else 0.", c => c.Past!.Starts),
        Past("goals", "Goals scored.", c => c.Past!.GoalsScored),
        Past("assists", "Assists.", c => c.Past!.Assists),
        Past("xg", "Expected goals.", c => c.Past!.ExpectedGoals),
        Past("xa", "Expected assists.", c => c.Past!.ExpectedAssists),
        Past("xgc", "Expected goals conceded while on the pitch.", c => c.Past!.ExpectedGoalsConceded),
        Past("clean_sheets", "1 for a clean sheet, else 0.", c => c.Past!.CleanSheets),
        Past("goals_conceded", "Goals conceded while on the pitch.", c => c.Past!.GoalsConceded),
        Past("saves", "Saves.", c => c.Past!.Saves),
        Past("defcon", "Defensive contributions: clearances, blocks, interceptions, tackles and, further up the pitch, recoveries.", c => c.Past!.DefensiveContribution),
        Past("bonus", "Bonus points.", c => c.Past!.Bonus),
        Past("bps", "The score FPL gives bonus points from.", c => c.Past!.Bps),
        Past("ict", "FPL's influence, creativity and threat index.", c => c.Past!.IctIndex),
        Past("yellow_cards", "Yellow cards.", c => c.Past!.YellowCards),
        Past("was_home", "1 if that match was at home, else 0. Missing if the player's matches aren't downloaded.", c => IsKnown(c) ? ToNumber(c.Past!.WasHome) : null),
        Past("was_opponent_finish", "The points that opponent ends the season on, from the Teams page.", c => c.Input.FindFinish(c.Past!.OpponentTeam)),
        // This one compares a match that is over with one to come, so it needs both.
        new("same_opponent", FormulaScope.PastMatch, "1 if that match was against the coming opponent, else 0.",
            c => IsKnown(c) ? ToNumber(c.Input.FindClubCode(c.Past!.OpponentTeam) == c.Match!.Opponent.Code) : null),
    ];

    /// <summary>The past-match name that also depends on the coming match.</summary>
    public const string SameOpponent = "same_opponent";

    public static IReadOnlyList<FormulaFunction> Functions { get; } =
    [
        new("average_last", "average_last(5, points)", "The average over the last matches. The second part can be any sum of past-match names, such as goals * 4 + assists * 3. Matches where it is missing are skipped, so average_last(5, if(was_home, points)) is the last 5 home matches."),
        new("total_last", "total_last(5, minutes)", "The same as average_last, but added up."),
        new("average_left", "average_left(weight)", "The average over all the matches the player has left."),
        new("total_left", "total_left(weight)", "The same as average_left, but added up."),
        new("past_seasons", "past_seasons(5, 4, 3, 2, 1)", "Points per match in earlier seasons, and how much each one counts. Last season is first. Seasons the player wasn't in are skipped."),
        new("past_season", "past_season(1)", "Points per match in one earlier season. 1 is last season. Missing if the player wasn't in it."),
        new("mix", "mix(form, past, 0.5)", "A blend of the first two. 0 gives the first, 1 gives the second, and 0.5 is halfway."),
        new("if", "if(home, 1.1, 0.9)", "The second part if the first one is true (not 0), else the third. Leave out the third to get missing."),
        new("first", "first(past, price_rate)", "The first one that isn't missing."),
        new("has", "has(estimate)", "1 if the value is there, 0 if it is missing."),
        new("min", "min(form, 8)", "The smallest."),
        new("max", "max(form, 0)", "The largest."),
        new("clamp", "clamp(form, 0, 8)", "Keeps the first one between the other two."),
        new("round", "round(form)", "The nearest whole number."),
        new("abs", "abs(weakness)", "Drops the minus sign."),
        new("sqrt", "sqrt(form)", "The square root."),
    ];

    private static FormulaVariable Player(string name, string details, Func<FormulaContext, double?> read) =>
        new(name, FormulaScope.Player, details, read);

    private static FormulaVariable Match(string name, string details, Func<FormulaContext, double?> read) =>
        new(name, FormulaScope.Match, details, read);

    private static FormulaVariable Past(string name, string details, Func<FormulaContext, double?> read) =>
        new(name, FormulaScope.PastMatch, details, read);

    private static double Is(FormulaContext context, PlayerPosition position) => ToNumber(context.Input.Position == position);

    // The stand-in from PlayerHistory.SameRate has no opponent.
    private static bool IsKnown(FormulaContext context) => context.Past!.OpponentTeam != 0;

    private static double ToNumber(bool value) => value ? 1 : 0;
}
