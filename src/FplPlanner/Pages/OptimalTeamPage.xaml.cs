using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

namespace FplPlanner.Pages;

public partial class OptimalTeamPage : UserControl
{
    private const int ShortPeriod = 5;

    // More than any 15 players cost, in millions.
    private const decimal UnlimitedBudget = 1000;

    private readonly FplClient _fpl = new(new HttpClient());

    // Null until the first download has finished.
    private SeasonData? _season;
    private int? _loadedFplId;

    // The two teams on each tab.
    private Results? _results;

    // Goes up by one for every update, so a slow one that has been overtaken knows not to draw.
    private int _latestUpdate;

    public OptimalTeamPage()
    {
        InitializeComponent();
        ShowTab();
    }

    private record Results(IReadOnlyList<OptimalTeamView> Free, IReadOnlyList<OptimalTeamView> WithTransfers);

    // Anything the teams depend on may have changed on another page: the shortlist, the estimates,
    // the final table or the FPL ID. So work them out again each time the page is opened.
    private async void Page_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            await UpdateAsync(download: false);
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await UpdateAsync(download: true);

    private void Tab_Click(object sender, RoutedEventArgs e) => ShowTab();

    private void ShowTab()
    {
        bool withTransfers = TransfersTab.IsChecked == true;
        TeamList.ItemsSource = withTransfers ? _results?.WithTransfers : _results?.Free;
        HintText.Text = (withTransfers
            ? "The best team you can reach from your real team, if you make all the transfers before the next deadline. "
                + "Players you own can stay, new ones come from your shortlist, and each transfer beyond your free ones costs 4 points."
            : "The best 15 from your shortlist, as if you could swap your whole team for free.")
            + " The best eleven and captain are picked each gameweek, and the captain counts twice. C is how many times a player is captain. Green outline: not in your team now.";
    }

    private async Task UpdateAsync(bool download)
    {
        int update = ++_latestUpdate;
        if (AppSettings.Load().FplId is not int fplId)
        {
            ShowMessage("Save your FPL ID on the My team page first.");
            return;
        }

        try
        {
            if (download || _season is null || _loadedFplId != fplId)
            {
                StatusText.Text = "Loading from FPL...";
                SeasonData? season = await _fpl.GetSeasonAsync(await _fpl.GetProfileAsync(fplId));
                if (update != _latestUpdate)
                {
                    return;
                }

                _season = season;
                _loadedFplId = fplId;
            }

            if (_season is null)
            {
                ShowMessage("This FPL profile has no team yet this season.");
                return;
            }

            if (_season.Plan.CurrentGameweek >= _season.Plan.LastGameweek)
            {
                ShowMessage("The season has no gameweeks left to plan.");
                return;
            }

            // Players may have been added to the shortlist since last time.
            await FormBook.Current.LoadAsync(_fpl, FindCandidates(_season).Select(player => player.Id), _season.Fixtures, download);
            if (update != _latestUpdate)
            {
                return;
            }

            StatusText.Text = "Finding the best teams...";
            List<Candidate> candidates = MakeCandidates(_season);

            // Swapping the whole team for free only picks from the shortlist. Owned players who left the league are out.
            List<Candidate> shortlisted = candidates
                .Where(candidate => candidate.Player.CanBuy && IsShortlisted(candidate.Player))
                .ToList();

            // The solver works on another thread, so that the window doesn't freeze meanwhile.
            TeamPlan plan = _season.Plan;
            Results results = await Task.Run(() => FindTeams(plan, candidates, shortlisted));
            if (update == _latestUpdate)
            {
                _results = results;
                StatusText.Text = "";
                ShowTab();
            }
        }
        catch (FplException error) when (update == _latestUpdate)
        {
            StatusText.Text = error.Message;
        }
        catch (FplException)
        {
            // A newer update is running, and will show its own result.
        }
        catch (Exception error) when (error is TypeInitializationException or DllNotFoundException)
        {
            ShowMessage("The solver could not start. Install the Microsoft Visual C++ Redistributable (x64) and try again.");
        }
    }

    private void ShowMessage(string message)
    {
        _results = null;
        StatusText.Text = message;
        ShowTab();
    }

    /// <summary>Everyone who can be in a team: the players you own, and the shortlisted ones you can buy.</summary>
    private static IEnumerable<SquadPlayer> FindCandidates(SeasonData season)
    {
        IReadOnlyDictionary<int, decimal> owned = season.Plan.GetOwnedPlayers(season.Plan.CurrentGameweek);
        return season.Plan.AllPlayers
            .Where(player => owned.ContainsKey(player.Id) || (player.CanBuy && IsShortlisted(player)));
    }

    /// <summary>The candidates with their price and their projected points in each gameweek left.</summary>
    private static List<Candidate> MakeCandidates(SeasonData season)
    {
        TeamPlan plan = season.Plan;
        var projections = new MatchProjections(season.Table, LeaguePrediction.Current, season.Fixtures, FormBook.Current);
        IReadOnlyDictionary<int, decimal> owned = plan.GetOwnedPlayers(plan.CurrentGameweek);

        return FindCandidates(season)
            .Select(player => new Candidate(
                player,
                owned.TryGetValue(player.Id, out decimal sellingPrice) ? sellingPrice : player.Price,
                owned.ContainsKey(player.Id),
                GetPoints(player)))
            .ToList();

        List<double> GetPoints(SquadPlayer player)
        {
            PlayerProjection projection = projections.Project(
                player,
                Shortlist.Current.Estimates.TryGetValue(player.Code, out int estimate) ? estimate : null);
            return Enumerable
                .Range(plan.CurrentGameweek + 1, plan.LastGameweek - plan.CurrentGameweek)
                .Select(gameweek => season.Fixtures.GetOpponents(player.ClubId, gameweek)
                    .Sum(opponent => projection.GetPoints(opponent) ?? 0))
                .ToList();
        }
    }

    private static bool IsShortlisted(SquadPlayer player) => Shortlist.Current.PlayerCodes.Contains(player.Code);

    private static Results FindTeams(TeamPlan plan, List<Candidate> candidates, List<Candidate> shortlisted)
    {
        decimal budget = plan.GetSellingValue(plan.CurrentGameweek);
        int first = plan.CurrentGameweek + 1;
        int free = plan.GetFreeTransfers(first);
        int remaining = plan.LastGameweek - plan.CurrentGameweek;

        (string Title, int Count)[] periods =
            [("Next 5 gameweeks", Math.Min(ShortPeriod, remaining)), ("Rest of the season", remaining)];
        return new Results(
            periods.Select(period => FindFreeTeam(period.Title, period.Count)).ToList(),
            periods.Select(period => FindTransfers(period.Title, period.Count)).ToList());

        OptimalTeamView FindFreeTeam(string title, int count)
        {
            if (DescribeMissing(shortlisted) is string missing)
            {
                return OptimalTeamView.ForProblem(title, DescribeGameweeks(count), missing);
            }

            List<Candidate> pool = KeepFirst(shortlisted, count);
            if (TeamOptimizer.FindBestTeam(pool, budget) is OptimalTeam team)
            {
                string summary = $"You own {team.Members.Count(member => member.Candidate.IsOwned)} of these 15 players";
                return OptimalTeamView.For(title, DescribeGameweeks(count), count, team, budget, summary, "");
            }

            bool isTooExpensive = TeamOptimizer.FindBestTeam(pool, UnlimitedBudget) is not null;
            return OptimalTeamView.ForProblem(title, DescribeGameweeks(count), isTooExpensive
                ? $"No team from your shortlist fits the {PlayerText.Money(budget)} you can spend. Add some cheaper players."
                : "Too many of your shortlisted players are from the same clubs. A team can have 3 from each.");
        }

        OptimalTeamView FindTransfers(string title, int count)
        {
            List<Candidate> pool = KeepFirst(candidates, count);
            List<Candidate> current = pool.Where(candidate => candidate.IsOwned).ToList();

            // Keeping the current team is always possible, so this always finds one.
            OptimalTeam unchanged = TeamOptimizer.Evaluate(current, hit: 0);
            OptimalTeam team = TeamOptimizer.FindBestTransfers(pool, budget, free) ?? unchanged;

            List<Candidate> squad = team.Members.Select(member => member.Candidate).ToList();
            List<Candidate> bought = squad.Where(candidate => !candidate.IsOwned).ToList();
            string summary = $"{bought.Count} {(bought.Count == 1 ? "transfer" : "transfers")}, {free} free"
                + (team.Hit > 0 ? $", points hit -{team.Hit}" : "")
                + $". {PlayerText.PerMatch(team.Points - unchanged.Points)} points more than keeping your team";
            string transfers = bought.Count == 0
                ? "Keep your team. No transfer from your shortlist is worth it."
                : $"Sell: {ListNames(current.Except(squad))}\nBuy: {ListNames(bought)}";
            return OptimalTeamView.For(title, DescribeGameweeks(count), count, team, budget, summary, transfers);
        }

        string DescribeGameweeks(int count) =>
            count == 1 ? $"Gameweek {first}" : $"Gameweeks {first} to {first + count - 1}";

        static List<Candidate> KeepFirst(List<Candidate> pool, int count) =>
            pool.Select(candidate => candidate with { Points = candidate.Points.Take(count).ToList() }).ToList();

        // In position order, so that the sold and bought players line up.
        static string ListNames(IEnumerable<Candidate> players) =>
            string.Join(", ", players.OrderBy(item => item.Player.Position).Select(item => item.Player.Name));
    }

    // Returns null if the shortlist has enough players in every position.
    private static string? DescribeMissing(List<Candidate> shortlisted)
    {
        List<string> missing = TeamOptimizer.SquadSizes
            .Select(size => (size.Key, Count: size.Value - shortlisted.Count(candidate => candidate.Player.Position == size.Key)))
            .Where(item => item.Count > 0)
            .Select(item => $"{item.Count} more {NameOf(item.Key)}{(item.Count == 1 ? "" : "s")}")
            .ToList();
        return missing.Count == 0
            ? null
            : "Your shortlist can't fill a team of 15 yet (2 goalkeepers, 5 defenders, 5 midfielders and 3 attackers). "
                + $"Add {string.Join(", ", missing)}.";

        static string NameOf(PlayerPosition position) => position switch
        {
            PlayerPosition.Goalkeeper => "goalkeeper",
            PlayerPosition.Defender => "defender",
            PlayerPosition.Midfielder => "midfielder",
            _ => "attacker",
        };
    }
}
