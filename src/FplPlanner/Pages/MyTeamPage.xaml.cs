using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FplPlanner.Pages;

public partial class MyTeamPage : UserControl
{
    private const int SuggestionCount = 3;

    // The same as the short period on the Optimal team page.
    private const int SuggestionGameweeks = 5;

    private readonly FplClient _fpl = new(new HttpClient());
    private readonly AppSettings _settings = AppSettings.Load();

    // The page only draws these; TeamPlan holds the rules and the planned line-ups.
    private SeasonData? _season;
    private MatchProjections? _projections;
    private int _loadedFplId;
    private int _gameweek;

    // The points in the gameweek on screen, or null if its deadline has not passed.
    private GameweekResult? _result;
    private bool _isLoadingResult;
    private int? _selectedPlayerId;
    private bool _hasStarted;

    /// <summary>Raised when the user wants to go to the Shortlist page. The window owns the menu, so it does the switching.</summary>
    public event EventHandler? ShortlistRequested;

    public MyTeamPage()
    {
        // Builds the page described in MyTeamPage.xaml.
        InitializeComponent();
    }

    // Reload the team we saved last time. WPF can raise Loaded more than once, so only the first one counts.
    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (_hasStarted)
        {
            return;
        }

        _hasStarted = true;
        FplIdBox.Focus();
        if (_settings.FplId is int savedId)
        {
            FplIdBox.Text = savedId.ToString();
            await LoadTeamAsync(savedId);
        }
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(FplIdBox.Text.Trim(), out int fplId) || fplId <= 0)
        {
            StatusText.Text = "An FPL ID is a whole number, for example 1234567.";
            return;
        }

        await LoadTeamAsync(fplId);
    }

    private async void PreviousButton_Click(object sender, RoutedEventArgs e) => await GoToGameweekAsync(_gameweek - 1);

    private async void NextButton_Click(object sender, RoutedEventArgs e) => await GoToGameweekAsync(_gameweek + 1);

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        ApplyTransferChange(_season!.Plan.Reset(_gameweek));
    }

    // The shortlist, the estimates or the final table may have changed while another page was open.
    private async void Page_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible && _season is SeasonData season)
        {
            ShowGameweek();
            if (await LoadFormAsync(season, refresh: false) && season == _season)
            {
                ShowGameweek();
            }
        }
    }

    private void TransferRow_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedPlayerId is int selling)
        {
            int buying = ((TransferRow)((Button)sender).DataContext).PlayerId;
            ApplyTransferChange(_season!.Plan.Transfer(_gameweek, selling, buying));
        }
    }

    private void OpenShortlistButton_Click(object sender, RoutedEventArgs e) =>
        ShortlistRequested?.Invoke(this, EventArgs.Empty);

    private void UndoTransferButton_Click(object sender, RoutedEventArgs e)
    {
        PlannedTransfer transfer = ((PlannedTransferRow)((Button)sender).DataContext).Transfer;
        ApplyTransferChange(_season!.Plan.UndoTransfer(_gameweek, transfer));
    }

    private void SuggestionButton_Click(object sender, RoutedEventArgs e)
    {
        PlannedTransfer transfer = ((SuggestionRow)((Button)sender).DataContext).Transfer;
        ApplyTransferChange(_season!.Plan.Transfer(_gameweek, transfer.OutId, transfer.InId));
    }

    private void ApplyTransferChange(IReadOnlyList<PlannedTransfer> removed)
    {
        _selectedPlayerId = null;
        if (SavePlan())
        {
            StatusText.Text = DescribeRemoved(removed);
        }

        ShowGameweek();
    }

    // First click selects a player. Second click swaps, if the rules allow it.
    private void PlayerCard_Click(object sender, RoutedEventArgs e)
    {
        TeamPlan plan = _season!.Plan;
        int clicked = ((PlayerCard)((Button)sender).DataContext).PlayerId;

        if (_selectedPlayerId is int selected && plan.CanSwap(_gameweek, selected, clicked))
        {
            plan.Swap(_gameweek, selected, clicked);
            _selectedPlayerId = null;
            SavePlan();
        }
        else
        {
            // Clicking the selected player again lets go of them.
            _selectedPlayerId = _selectedPlayerId == clicked ? null : clicked;
        }

        ShowGameweek();
    }

    private async Task LoadTeamAsync(int fplId)
    {
        SaveButton.IsEnabled = false;
        ProfilePanel.Visibility = Visibility.Collapsed;
        ValuePanel.Visibility = Visibility.Collapsed;
        SquadPanel.Visibility = Visibility.Collapsed;
        StatusText.Text = "Loading from FPL...";

        try
        {
            EntryDto profile = await _fpl.GetProfileAsync(fplId);
            ShowProfile(profile);

            // The profile exists, so this ID is worth remembering.
            if (_settings.FplId != fplId)
            {
                _settings.FplId = fplId;
                _settings.Save();
            }

            SeasonData? season = await _fpl.GetSeasonAsync(profile);
            if (season is null)
            {
                StatusText.Text = "Profile found, but it has no team yet this season.";
                return;
            }

            IReadOnlyList<PlannedTransfer> removed = season.Plan.Restore(
                AppFiles.Load<Dictionary<int, Lineup>>(PlanFileName(fplId)),
                AppFiles.Load<Dictionary<int, List<PlannedTransfer>>>(TransfersFileName(fplId)));
            _season = season;
            _loadedFplId = fplId;
            if (removed.Count == 0 || SavePlan())
            {
                StatusText.Text = DescribeRemoved(removed);
            }

            await LoadFormAsync(season, refresh: true);

            // Open on the gameweek that comes next, because that is the one to plan.
            await GoToGameweekAsync(season.Plan.CurrentGameweek + 1);
        }
        catch (FplException error)
        {
            StatusText.Text = error.Message;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"Could not save your FPL ID: {error.Message}";
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    /// <summary>
    /// Downloads the form of the shortlist and of everyone in the team, now or in the plan. If that fails, there is
    /// a message on screen, and the players that are missing show the same-rate projection.
    /// </summary>
    private async Task<bool> LoadFormAsync(SeasonData season, bool refresh)
    {
        TeamPlan plan = season.Plan;
        HashSet<int> team = Enumerable
            .Range(plan.CurrentGameweek, plan.LastGameweek - plan.CurrentGameweek + 1)
            .SelectMany(gameweek => plan.GetLineup(gameweek).PlayerIds)
            .ToHashSet();
        IEnumerable<SquadPlayer> players = plan.AllPlayers
            .Where(player => team.Contains(player.Id) || Shortlist.Current.PlayerCodes.Contains(player.Code));

        try
        {
            await FormBook.Current.LoadAsync(_fpl, players, season.Fixtures, refresh);
            return true;
        }
        catch (FplException error)
        {
            StatusText.Text = error.Message;
            return false;
        }
    }

    // Each FPL ID has its own plan, so looking at a friend's team does not touch yours.
    private static string PlanFileName(int fplId) => $"plan-{fplId}.json";

    private static string TransfersFileName(int fplId) => $"transfers-{fplId}.json";

    private bool SavePlan()
    {
        try
        {
            AppFiles.Save(PlanFileName(_loadedFplId), _season!.Plan.Changes);
            AppFiles.Save(TransfersFileName(_loadedFplId), _season.Plan.Transfers);
            StatusText.Text = "";
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"Could not save your plan: {error.Message}";
            return false;
        }
    }

    private string DescribeRemoved(IReadOnlyList<PlannedTransfer> removed) => removed.Count == 0
        ? ""
        : "Cancelled planned transfers that no longer fit: "
            + string.Join(", ", removed.Select(item => $"{NameOf(item.OutId)} → {NameOf(item.InId)}")) + ".";

    private string NameOf(int playerId) => _season!.Plan.FindPlayer(playerId)?.Name ?? "unknown player";

    private void ShowProfile(EntryDto profile)
    {
        TeamNameText.Text = profile.Name;
        string points = profile.SummaryOverallPoints?.ToString("N0") ?? "-";
        string rank = profile.SummaryOverallRank?.ToString("N0") ?? "-";
        ManagerText.Text = $"{profile.PlayerFirstName} {profile.PlayerLastName}  ·  {points} points  ·  Rank {rank}";
        ProfilePanel.Visibility = Visibility.Visible;
    }

    private void ShowValue(TeamPlan plan)
    {
        decimal bank = plan.GetBank(_gameweek);
        TeamValueText.Text = PlayerText.Money(plan.GetTeamValue(_gameweek));
        BankText.Text = PlayerText.Money(bank);
        BankText.Foreground = (Brush)FindResource(bank < 0 ? "WarningBrush" : "TextBrush");
        SellingValueText.Text = PlayerText.Money(plan.GetSellingValue(_gameweek));

        // FPL only tells us what the team is worth now, so there is nothing to show for older gameweeks.
        ValuePanel.Visibility = _gameweek < plan.CurrentGameweek ? Visibility.Hidden : Visibility.Visible;
    }

    private async Task GoToGameweekAsync(int gameweek)
    {
        SeasonData season = _season!;
        gameweek = Math.Clamp(gameweek, season.FirstGameweek, season.Plan.LastGameweek);

        GameweekResult? result = null;
        if (season.Plan.IsLocked(gameweek))
        {
            // The old gameweek stays on screen until the new one is here, so ignore clicks until then.
            if (_isLoadingResult)
            {
                return;
            }

            result = await LoadResultAsync(gameweek);
            if (result is null || season != _season)
            {
                return;
            }
        }

        _gameweek = gameweek;
        _result = result;
        _selectedPlayerId = null;
        ShowGameweek();
    }

    /// <summary>Downloads the points from a gameweek. Returns null, with a message on screen, if that fails.</summary>
    private async Task<GameweekResult?> LoadResultAsync(int gameweek)
    {
        _isLoadingResult = true;
        StatusText.Text = $"Loading gameweek {gameweek}...";
        try
        {
            GameweekResult result = await _fpl.GetResultAsync(_loadedFplId, gameweek);
            StatusText.Text = "";
            return result;
        }
        catch (FplException error)
        {
            StatusText.Text = error.Message;
            return null;
        }
        finally
        {
            _isLoadingResult = false;
        }
    }

    /// <summary>Redraws everything that depends on the gameweek, the selection or the plan.</summary>
    private void ShowGameweek()
    {
        TeamPlan plan = _season!.Plan;
        Lineup lineup = _result?.Lineup ?? plan.GetLineup(_gameweek);
        bool isLocked = plan.IsLocked(_gameweek);

        GameweekText.Text = $"Gameweek {_gameweek}";
        DeadlineText.Text = _season.Deadlines.TryGetValue(_gameweek, out DateTimeOffset deadline)
            ? $"Deadline {deadline.LocalDateTime:ddd d MMM HH:mm}"
            : "";
        PreviousButton.IsEnabled = _gameweek > _season.FirstGameweek;
        NextButton.IsEnabled = _gameweek < plan.LastGameweek;
        ResetButton.Visibility = plan.HasChanges(_gameweek) ? Visibility.Visible : Visibility.Collapsed;
        ScoreText.Text = _result is null ? "" : $"{_result.Total} points";
        ScoreText.Visibility = _result is null ? Visibility.Collapsed : Visibility.Visible;
        HintText.Text = GetHint();

        _projections = new MatchProjections(_season.Table, LeaguePrediction.Current, _season.Fixtures, FormBook.Current);
        ShowValue(plan);
        ShowTransfers();
        ShowSuggestions();

        HashSet<int> arrivals = plan.GetTransfers(_gameweek).Select(transfer => transfer.InId).ToHashSet();
        List<PlayerCard> starters = lineup.Starters.Select(MakeCard).ToList();
        GoalkeeperRow.ItemsSource = StartersIn(PlayerPosition.Goalkeeper);
        DefenderRow.ItemsSource = StartersIn(PlayerPosition.Defender);
        MidfielderRow.ItemsSource = StartersIn(PlayerPosition.Midfielder);
        ForwardRow.ItemsSource = StartersIn(PlayerPosition.Forward);
        BenchRow.ItemsSource = lineup.Bench.Select(MakeCard).ToList();

        SquadPanel.Visibility = Visibility.Visible;

        List<PlayerCard> StartersIn(PlayerPosition position) =>
            starters.Where(card => plan.GetPlayer(card.PlayerId).Position == position).ToList();

        PlayerCard MakeCard(int playerId)
        {
            SquadPlayer player = plan.GetPlayer(playerId);
            PlayerProjection projection = Project(player);
            List<Opponent> opponents = _season.Fixtures.GetOpponents(player.ClubId, _gameweek).ToList();

            // Until the player's first match kicks off, a result of 0 points says nothing, so keep the projection.
            PlayerResult? result = _result?.Players[playerId];
            bool hasStarted = result is not null && opponents.All(opponent => opponent.Kickoff <= DateTimeOffset.Now)
                || result?.Minutes > 0;
            return new PlayerCard(
                playerId,
                player.Name,
                player.Club,
                // Prices are today's, so they do not belong on an older gameweek.
                _gameweek < plan.CurrentGameweek ? "" : PlayerText.Money(player.Price),
                GetBadge(playerId),
                MakeOpponentTags(opponents, projection, result),
                hasStarted ? DescribeResult(result!) : DescribePoints(opponents, projection),
                hasStarted ? DescribeResultSource(player, result!) : DescribeSource(player, projection),
                IsResult: hasStarted,
                GetState(playerId),
                CanClick: !isLocked);
        }

        // A player who has changed clubs since then had other matches than their club of today.
        static IReadOnlyList<OpponentTag> MakeOpponentTags(
            List<Opponent> opponents, PlayerProjection projection, PlayerResult? result) =>
            result is not null && !result.MatchIds.SetEquals(opponents.Select(opponent => opponent.MatchId))
                ? [OpponentTag.OtherClub]
                : opponents.Count > 0 ? MakeTags(opponents, projection) : [OpponentTag.NoMatch];

        // The captain's points count double, or triple with the Triple Captain chip.
        static string DescribeResult(PlayerResult result) => result.Multiplier > 1
            ? $"{result.Points} × {result.Multiplier} = {result.Points * result.Multiplier} pts"
            : $"{result.Points} pts";

        static string DescribeResultSource(SquadPlayer player, PlayerResult result) =>
            $"{player.Name} got {result.Points} points in {result.Minutes} minutes."
                + (result.Multiplier == 0 ? " On the bench, so they did not count." : "");

        // A blank gameweek gives 0 points, and a double gameweek shows both matches and their sum.
        static string DescribePoints(List<Opponent> opponents, PlayerProjection projection)
        {
            List<double> points = opponents.Select(projection.GetPoints).OfType<double>().ToList();
            string total = $"{PlayerText.PerMatch(points.Sum())} pts";
            return opponents.Count > 0 && points.Count == 0 ? ""
                : points.Count > 1 ? $"{string.Join(" + ", points.Select(item => PlayerText.PerMatch(item)))} = {total}"
                : total;
        }

        static string DescribeSource(SquadPlayer player, PlayerProjection projection)
        {
            string source = !player.CanBuy ? "They have left the league."
                : PlayerText.Form(projection.Form)
                    + (Shortlist.Current.Estimates.TryGetValue(player.Code, out int estimate) ? $"\nYour estimate is {estimate}." : "");
            return $"{player.Name} has {player.Points} points, and {PlayerText.Points(projection.PointsLeft)} more to come "
                + $"in {projection.MatchesLeft} matches.\n{source}";
        }

        string GetBadge(int playerId)
        {
            string armband = playerId == lineup.CaptainId ? "C" : playerId == lineup.ViceCaptainId ? "V" : "";
            return arrivals.Contains(playerId) ? $"{armband} NEW".Trim() : armband;
        }

        CardState GetState(int playerId) => _selectedPlayerId switch
        {
            null => CardState.Normal,
            int selected when selected == playerId => CardState.Selected,
            int selected when plan.CanSwap(_gameweek, selected, playerId) => CardState.Target,
            _ => CardState.Dimmed,
        };
    }

    /// <summary>Redraws the panel on the right: what is planned, what it costs, and who can be bought.</summary>
    private void ShowTransfers()
    {
        TeamPlan plan = _season!.Plan;
        if (plan.IsLocked(_gameweek))
        {
            // Hidden keeps its space, so the gameweek buttons stay under the mouse.
            TransferPanel.Visibility = Visibility.Hidden;
            return;
        }

        TransferPanel.Visibility = Visibility.Visible;
        IReadOnlyList<PlannedTransfer> planned = plan.GetTransfers(_gameweek);
        FreeTransfersText.Text = $"{planned.Count} planned, {plan.GetFreeTransfers(_gameweek)} free";

        int hit = plan.GetHit(_gameweek);
        SetOptionalText(HitText, hit > 0 ? $"Points hit: -{hit}" : "");
        SetOptionalText(BudgetText, GetBudgetWarning());

        PlannedTransferList.ItemsSource = planned
            .Select(transfer => new PlannedTransferRow(
                transfer,
                NameOf(transfer.OutId),
                NameOf(transfer.InId),
                $"Sell for {PlayerText.Money(plan.GetSellingPrice(_gameweek - 1, transfer.OutId))}, "
                    + $"buy for {PlayerText.Money(plan.GetPlayer(transfer.InId).Price)}"))
            .ToList();

        // Show the matches from the gameweek on screen onwards, not from today.
        DateTimeOffset from = _season.Deadlines.GetValueOrDefault(_gameweek, DateTimeOffset.Now);
        SquadPlayer? selling = _selectedPlayerId is int id ? plan.GetPlayer(id) : null;
        SellingPanel.Visibility = selling is null ? Visibility.Collapsed : Visibility.Visible;
        SellingRow.Content = selling is null ? null : MakeSellingRow(selling);

        List<TransferSection> sections = plan.AllPlayers
            .Where(player => Shortlist.Current.PlayerCodes.Contains(player.Code))
            .Where(player => selling is null || player.Position == selling.Position)
            .OrderByDescending(GetNextPoints)
            .ThenByDescending(player => player.Points)
            .ThenByDescending(player => player.Price)
            .GroupBy(player => player.Position)
            .OrderBy(group => group.Key)
            .Select(group => new TransferSection(PositionTitle(group.Key), group.Select(MakeRow).ToList()))
            .ToList();
        TransferList.ItemsSource = sections;

        SetOptionalText(ShortlistTitleText, (sections.Count, selling) switch
        {
            (0, null) => "Your shortlist is empty",
            (0, _) => $"No {PositionTitle(selling.Position).ToLowerInvariant()} on your shortlist",
            _ => "",
        });
        ShortlistHintText.Text = (sections.Count, selling) switch
        {
            (0, _) => "You can only buy players who are on your shortlist. Add the ones you like, and they show up here.",
            (_, null) => "Only players on your shortlist show up here. Click a player in your team to sell them for one of these.",
            _ => "Only players on your shortlist show up here, most points in the next 5 matches first.",
        };

        TransferRow MakeSellingRow(SquadPlayer player) => new(
            player.Id,
            player.Name,
            player.Club,
            PlayerText.Money(plan.GetSellingPrice(_gameweek, player.Id)),
            DescribeNextPoints(player),
            "",
            IsWarning: false,
            CanClick: false,
            IsBlocked: false,
            GetNextMatches(player));

        TransferRow MakeRow(SquadPlayer player)
        {
            TransferProblem problem =
                selling is null ? TransferProblem.None : plan.GetTransferProblem(_gameweek, selling.Id, player.Id);
            bool isPossible = selling is not null && problem == TransferProblem.None;
            decimal bankAfter = isPossible ? plan.GetBankAfter(_gameweek, selling!.Id, player.Id) : 0;
            string note = problem switch
            {
                TransferProblem.AlreadyOwned => "Already in your team",
                TransferProblem.LeftTheLeague => "Has left the league",
                TransferProblem.TooManyFromClub => $"You already have 3 players from {player.Club}",
                TransferProblem.NotAllowed => "Not allowed",
                _ when !isPossible => "",
                _ when bankAfter < 0 => $"Too expensive by {PlayerText.Money(-bankAfter)}",
                _ => $"Leaves {PlayerText.Money(bankAfter)} in the bank",
            };
            return new TransferRow(
                player.Id,
                player.Name,
                player.Club,
                PlayerText.Money(player.Price),
                DescribeNextPoints(player),
                note,
                IsWarning: bankAfter < 0,
                CanClick: isPossible,
                IsBlocked: problem != TransferProblem.None,
                GetNextMatches(player));
        }

        IEnumerable<Opponent> FindNextMatches(SquadPlayer player) =>
            _season.Fixtures.GetNextMatches(player.ClubId, ShortlistRow.MatchCount, from);

        List<OpponentTag> GetNextMatches(SquadPlayer player) => MakeTags(FindNextMatches(player), Project(player));

        double? GetNextPoints(SquadPlayer player) => Project(player).GetTotal(FindNextMatches(player));

        string DescribeNextPoints(SquadPlayer player) => $"{PlayerText.PerMatch(GetNextPoints(player))} pts";

        string GetBudgetWarning()
        {
            decimal bank = plan.GetBank(_gameweek);
            return bank < 0 ? $"Over budget by {PlayerText.Money(-bank)}"
                : plan.FindFirstOverBudget() is int gameweek ? $"Over budget in gameweek {gameweek}"
                : "";
        }

        static void SetOptionalText(TextBlock block, string text)
        {
            block.Text = text;
            block.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible;
        }

        static string PositionTitle(PlayerPosition position) => position switch
        {
            PlayerPosition.Goalkeeper => "Goalkeepers",
            PlayerPosition.Defender => "Defenders",
            PlayerPosition.Midfielder => "Midfielders",
            _ => "Attackers",
        };
    }

    /// <summary>Redraws the box under the team: the best transfers to add to what is already planned.</summary>
    private void ShowSuggestions()
    {
        TeamPlan plan = _season!.Plan;
        if (plan.IsLocked(_gameweek))
        {
            SuggestionPanel.Visibility = Visibility.Collapsed;
            return;
        }

        SuggestionPanel.Visibility = Visibility.Visible;
        int lastGameweek = Math.Min(plan.LastGameweek, _gameweek + SuggestionGameweeks - 1);
        string period = lastGameweek == _gameweek ? $"gameweek {_gameweek}" : $"gameweeks {_gameweek} to {lastGameweek}";

        List<SquadPlayer> shortlisted = plan.AllPlayers
            .Where(player => Shortlist.Current.PlayerCodes.Contains(player.Code))
            .ToList();
        var suggester = new TransferSuggester(plan, _gameweek, SuggestionGameweeks, GetPoints);
        List<SuggestionRow> rows = suggester.FindBest(shortlisted, SuggestionCount).Select(MakeRow).ToList();
        SuggestionList.ItemsSource = rows;
        SuggestionPeriodText.Text = rows.Count == 0 ? "" : $"Points gained in {period}, after any hit. Click one to plan it.";

        NoSuggestionText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoSuggestionText.Text =
            shortlisted.Count == 0 ? "Add players to your shortlist to get suggestions."
            : plan.FindFirstOverBudget() is not null ? "Your plan is over budget, and no single transfer from your shortlist fixes that and gains points."
            : $"No transfer from your shortlist gains points in {period}, after any hit.";

        double GetPoints(SquadPlayer player, int gameweek)
        {
            PlayerProjection projection = Project(player);
            return _season.Fixtures.GetOpponents(player.ClubId, gameweek)
                .Sum(opponent => projection.GetPoints(opponent) ?? 0);
        }

        SuggestionRow MakeRow(SuggestedTransfer suggestion)
        {
            string outName = NameOf(suggestion.Transfer.OutId);
            string inName = NameOf(suggestion.Transfer.InId);
            string points = PlayerText.PerMatch(suggestion.Points);
            string hit = suggestion.Hit switch
            {
                > 0 => $"Includes -{suggestion.Hit} hit",
                < 0 => $"Saves a {-suggestion.Hit} point hit",
                _ => "No hit",
            };
            return new SuggestionRow(
                suggestion.Transfer,
                outName,
                inName,
                $"+{points}",
                $"{hit}, {PlayerText.Money(suggestion.Bank)} left",
                HasHit: suggestion.Hit > 0,
                $"Sell {outName} and buy {inName}: your team gets {points} more points in {period}, "
                    + "with the best eleven and captain each gameweek.\n"
                    + "Each suggestion is worked out on its own, on top of the transfers you have planned.");
        }
    }

    private PlayerProjection Project(SquadPlayer player) => _projections!.Project(
        player,
        Shortlist.Current.Estimates.TryGetValue(player.Code, out int estimate) ? estimate : null);

    private static List<OpponentTag> MakeTags(IEnumerable<Opponent> opponents, PlayerProjection projection) => opponents
        .Select(opponent => OpponentTag.For(opponent, projection.GetPoints(opponent)))
        .ToList();

    private string GetHint()
    {
        if (_result is not null)
        {
            string average = _season!.AverageScores.GetValueOrDefault(_gameweek) is int score and > 0
                ? $"The average was {score}."
                : "";
            string hit = _result.Hit > 0 ? $"Extra transfers cost you {_result.Hit}." : "";
            string chip = _result.Chip is null ? "" : $"{_result.Chip} played.";
            return string.Join(" ", new[] { average, hit, chip }.Where(text => text != ""));
        }

        if (_selectedPlayerId is int selected)
        {
            return $"Click a green player to swap with {NameOf(selected)}, or pick a replacement on the right.";
        }

        return "Click a player to swap or sell them. Changes carry on into later gameweeks.";
    }
}
