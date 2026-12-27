namespace FplPlanner.Pages;

/// <summary>One player as drawn in an optimal team.</summary>
/// <param name="Points">What the player adds to the team. All 15 cards add up to its total, before any points hit.</param>
public record OptimalCard(string Name, string ClubAndCost, string Points, string Role, string Details, bool IsNew)
{
    public static OptimalCard For(TeamMember member, int gameweeks)
    {
        Candidate candidate = member.Candidate;
        SquadPlayer player = candidate.Player;
        string captain = member.Captaincies > 0 ? $", C {member.Captaincies}" : "";
        string captainDetails = member.Captaincies > 0 ? $" and is captain in {member.Captaincies}" : "";
        string cost = candidate.IsOwned
            ? $"You own {player.Name}, who sells for {PlayerText.Money(candidate.Cost)}."
            : $"Costs {PlayerText.Money(candidate.Cost)} to buy.";
        return new OptimalCard(
            player.Name,
            $"{player.Club} {PlayerText.Money(candidate.Cost)}",
            $"{PlayerText.PerMatch(member.Points)} pts",
            $"Starts {member.Starts}{captain}",
            $"{player.Name} starts {member.Starts} of {gameweeks} gameweeks{captainDetails}, "
                + $"for {PlayerText.PerMatch(member.Points)} points in this team.\n{cost}",
            IsNew: !candidate.IsOwned);
    }
}

/// <summary>One of the two teams on screen, as text ready to draw. A team that can't be made only has a problem.</summary>
/// <param name="Rows">The goalkeeper, defenders, midfielders and attackers who start the most useful gameweeks.</param>
public record OptimalTeamView(
    string Title,
    string Gameweeks,
    string Points,
    string Summary,
    string Cost,
    string Transfers,
    string Problem,
    IReadOnlyList<IReadOnlyList<OptimalCard>> Rows,
    IReadOnlyList<OptimalCard> Bench)
{
    public bool HasTeam => Problem == "";

    public static OptimalTeamView ForProblem(string title, string gameweeks, string problem) =>
        new(title, gameweeks, "", "", "", "", problem, [], []);

    /// <param name="transfers">The transfers to make, on the tab that shows them.</param>
    public static OptimalTeamView For(
        string title, string gameweeks, int gameweekCount, OptimalTeam team, decimal budget, string summary, string transfers)
    {
        // The eleven can change every gameweek. On the pitch we show the eleven who add the most.
        List<Candidate> squad = team.Members.Select(member => member.Candidate).ToList();
        List<TeamMember> starters = TeamOptimizer.PickStarters(squad, index => team.Members[index].Points)
            .Select(index => team.Members[index])
            .OrderByDescending(member => member.Points)
            .ToList();

        return new OptimalTeamView(
            title,
            gameweeks,
            PlayerText.PerMatch(team.Points),
            summary,
            $"Costs {PlayerText.Money(team.Cost)} of the {PlayerText.Money(budget)} you can spend",
            transfers,
            Problem: "",
            starters
                .GroupBy(member => member.Candidate.Player.Position)
                .OrderBy(group => group.Key)
                .Select(group => (IReadOnlyList<OptimalCard>)group.Select(MakeCard).ToList())
                .ToList(),
            team.Members
                .Except(starters)
                .OrderBy(member => member.Candidate.Player.Position)
                .Select(MakeCard)
                .ToList());

        OptimalCard MakeCard(TeamMember member) => OptimalCard.For(member, gameweekCount);
    }
}
