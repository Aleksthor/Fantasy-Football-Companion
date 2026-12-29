namespace FplPlanner;

/// <summary>One number in the formula that has its own slider. Min and Max are only the ends of the slider.</summary>
public record FormulaNumber(string Name, double Value, double Min, double Max, string Group = "", string Note = "");

/// <summary>One line of the formula, such as "form = mix(long_form, short_form, short_share)".</summary>
public record FormulaStep(string Name, string Expression, string Note = "");

/// <summary>
/// The projections formula as you edit it: named numbers, and steps that use them. It is only text and numbers.
/// <see cref="CompiledFormula"/> is what can run it. Stored in formula.json, but only if it differs from the default.
/// </summary>
public record FormulaSheet(IReadOnlyList<FormulaNumber> Numbers, IReadOnlyList<FormulaStep> Steps)
{
    private const string FileName = "formula.json";

    /// <summary>The step whose answer is the player's points in one match. Every formula needs it.</summary>
    public const string ResultName = "projection";

    // The default weights were checked against the first 17 gameweeks of 2026/27, for the 200 most
    // owned players, by projecting each player's next 5 matches.

    public static FormulaSheet Default { get; } = new(
        [
            new("short_matches", 5, 1, 15, "Form", "How many matches the short form looks back."),
            new("long_matches", 15, 1, 38, "Form", "How many matches the long form looks back."),
            new("short_share", 0.6, 0, 1, "Form", "How much of the form is short form. The rest is long form."),
            new("even_after", 10, 0, 38, "Form against past seasons", "After this many matches, form and past seasons count the same."),
            new("new_even_after", 4, 0, 38, "Form against past seasons", "The same for players with no past seasons, who start from their price."),
            new("season_1", 5, 0, 10, "Past seasons", "How much last season counts, next to the other past seasons."),
            new("season_2", 4, 0, 10, "Past seasons", "How much the season 2 years ago counts."),
            new("season_3", 3, 0, 10, "Past seasons", "How much the season 3 years ago counts."),
            new("season_4", 2, 0, 10, "Past seasons", "How much the season 4 years ago counts."),
            new("season_5", 1, 0, 10, "Past seasons", "How much the season 5 years ago counts."),
            new("estimate_effect", 1, 0, 3, "Your estimate", "How much your estimate from the Shortlist page counts. It fades as the season goes on. 0 ignores it."),
            new("opponent_effect", 0.5, 0, 3, "Opponents and home advantage", "How much the opponent matters. 0 makes every opponent equal."),
            new("home_factor", 1.1, 0, 2, "Opponents and home advantage", "Home matches are multiplied by this."),
            new("away_factor", 0.9, 0, 2, "Opponents and home advantage", "Away matches are multiplied by this."),
        ],
        [
            new("short_form", "average_last(short_matches, points)", "Points per match lately. Missed matches count as 0."),
            new("long_form", "average_last(long_matches, points)", "The same over more matches."),
            new("form", "mix(long_form, short_form, short_share)", "Short and long form together."),
            new("past", "past_seasons(season_1, season_2, season_3, season_4, season_5)", "Points per match in earlier seasons."),
            new("start", "first(past, price_rate)", "What to expect before the season starts."),
            new("form_share", "matches / (matches + if(has(past), even_after, new_even_after))", "How much form counts by now. 0.5 is half."),
            new("base_rate", "first(mix(start, form, form_share), form, start)", "Points per match without your estimate."),
            new("estimate_rate", "estimate / 38", "Your season total as points per match."),
            new("estimate_share", "clamp(estimate_effect * club_matches_left / (club_matches_played + club_matches_left), 0, 1)", "How much your estimate counts by now."),
            new("rate", "if(has(estimate), mix(first(base_rate, estimate_rate), estimate_rate, estimate_share), base_rate)", "Points per match, before looking at the opponent."),
            new("weakness", "if(average_finish > 0, (average_finish - opponent_finish) / average_finish, 0)", "Above 0 for a weaker opponent, below 0 for a stronger one."),
            new("weight", "max(0.05, (1 + opponent_effect * weakness) * if(home, home_factor, away_factor))", "How good this match is compared with the others."),
            new(ResultName, "rate * weight / average_left(weight)", "The points in this match."),
        ]);

    /// <summary>Two sheets are the same if all their rows are. A record would only compare the list objects.</summary>
    public virtual bool Equals(FormulaSheet? other) =>
        other is not null && Numbers.SequenceEqual(other.Numbers) && Steps.SequenceEqual(other.Steps);

    public override int GetHashCode() => HashCode.Combine(Numbers.Count, Steps.Count);

    /// <summary>The saved formula, or null if there is none.</summary>
    public static FormulaSheet? Load()
    {
        SavedSheet saved = AppFiles.Load<SavedSheet>(FileName);
        return saved.Numbers is null || saved.Steps is null || saved.Numbers.Contains(null!) || saved.Steps.Contains(null!)
            ? null
            : new FormulaSheet(saved.Numbers, saved.Steps);
    }

    public void Save()
    {
        // Without a file, the app follows the default, also if a later version improves it.
        if (Equals(Default))
        {
            AppFiles.Delete(FileName);
        }
        else
        {
            AppFiles.Save(FileName, new SavedSheet { Numbers = [.. Numbers], Steps = [.. Steps] });
        }
    }

    private class SavedSheet
    {
        public List<FormulaNumber>? Numbers { get; set; }
        public List<FormulaStep>? Steps { get; set; }
    }
}
