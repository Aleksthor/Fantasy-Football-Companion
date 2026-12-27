using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FplPlanner.Pages;

public partial class MyTeamPage : UserControl
{
    private readonly FplClient _fpl = new(new HttpClient());
    private readonly AppSettings _settings = AppSettings.Load();

    // The page only draws these; TeamPlan holds the rules and the planned line-ups.
    private SeasonData? _season;
    private MatchProjections? _projections;
    private int _loadedFplId;
    private int _gameweek;
    private int? _selectedPlayerId;
    private bool _hasStarted;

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

    private void PreviousButton_Click(object sender, RoutedEventArgs e) => GoToGameweek(_gameweek - 1);

    private void NextButton_Click(object sender, RoutedEventArgs e) => GoToGameweek(_gameweek + 1);

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        ApplyTransferChange(_season!.Plan.Reset(_gameweek));
    }

    // The shortlist, the estimates or the final table may have changed while another page was open.
    private void Page_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible && _season is not null)
        {
            ShowGameweek();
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

    private void UndoTransferButton_Click(object sender, RoutedEventArgs e)
    {
        PlannedTransfer transfer = ((PlannedTransferRow)((Button)sender).DataContext).Transfer;
        ApplyTransferChange(_season!.Plan.UndoTransfer(_gameweek, transfer));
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

            // Open on the gameweek that comes next, because that is the one to plan.
            GoToGameweek(season.Plan.CurrentGameweek + 1);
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
        ValuePanel.Visibility = Visibility.Visible;
    }

    private void GoToGameweek(int gameweek)
    {
        TeamPlan plan = _season!.Plan;
        _gameweek = Math.Clamp(gameweek, plan.CurrentGameweek, plan.LastGameweek);
        _selectedPlayerId = null;
        ShowGameweek();
    }

    /// <summary>Redraws everything that depends on the gameweek, the selection or the plan.</summary>
    private void ShowGameweek()
    {
        TeamPlan plan = _season!.Plan;
        Lineup lineup = plan.GetLineup(_gameweek);
        bool isLocked = plan.IsLocked(_gameweek);

        GameweekText.Text = $"Gameweek {_gameweek}";
        DeadlineText.Text = _season.Deadlines.TryGetValue(_gameweek, out DateTimeOffset deadline)
            ? $"Deadline {deadline.LocalDateTime:ddd d MMM HH:mm}"
            : "";
        PreviousButton.IsEnabled = _gameweek > plan.CurrentGameweek;
        NextButton.IsEnabled = _gameweek < plan.LastGameweek;
        ResetButton.Visibility = plan.HasChanges(_gameweek) ? Visibility.Visible : Visibility.Collapsed;
        HintText.Text = GetHint(isLocked);

        _projections = new MatchProjections(_season.Table, LeaguePrediction.Current, _season.Fixtures);
        ShowValue(plan);
        ShowTransfers();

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
            return new PlayerCard(
                playerId,
                player.Name,
                player.Club,
                player.Price,
                GetBadge(playerId),
                opponents.Count > 0 ? MakeTags(opponents, projection) : [OpponentTag.NoMatch],
                DescribePoints(opponents, projection),
                DescribeSource(player, projection),
                GetState(playerId),
                CanClick: !isLocked);
        }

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
            string source = !player.CanBuy ? "has left the league"
                : Shortlist.Current.Estimates.TryGetValue(player.Code, out int estimate) ? $"your estimate is {estimate}"
                : "at the same rate as so far";
            return $"{player.Name} has {player.Points} points, and {PlayerText.Points(projection.PointsLeft)} more to come "
                + $"in {projection.MatchesLeft} matches ({source}).";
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
            TransferPanel.Visibility = Visibility.Collapsed;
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
            .OrderByDescending(player => player.Points)
            .ThenByDescending(player => player.Price)
            .GroupBy(player => player.Position)
            .OrderBy(group => group.Key)
            .Select(group => new TransferSection(PositionTitle(group.Key), group.Select(MakeRow).ToList()))
            .ToList();
        TransferList.ItemsSource = sections;

        ShortlistHintText.Text = (sections.Count, selling) switch
        {
            (0, null) => "Your shortlist is empty. Add players on the Shortlist page.",
            (0, _) => "Nobody in this position is on your shortlist. Add players on the Shortlist page.",
            (_, null) => "Click a player in your team to sell them for one of these.",
            _ => "Buy from your shortlist",
        };

        TransferRow MakeSellingRow(SquadPlayer player) => new(
            player.Id,
            player.Name,
            player.Club,
            PlayerText.Money(plan.GetSellingPrice(_gameweek, player.Id)),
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
                note,
                IsWarning: bankAfter < 0,
                CanClick: isPossible,
                IsBlocked: problem != TransferProblem.None,
                GetNextMatches(player));
        }

        List<OpponentTag> GetNextMatches(SquadPlayer player) =>
            MakeTags(_season.Fixtures.GetNextMatches(player.ClubId, ShortlistRow.MatchCount, from), Project(player));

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

    private PlayerProjection Project(SquadPlayer player) => _projections!.Project(
        player,
        Shortlist.Current.Estimates.TryGetValue(player.Code, out int estimate) ? estimate : null);

    private List<OpponentTag> MakeTags(IEnumerable<Opponent> opponents, PlayerProjection projection) => opponents
        .Select(opponent => OpponentTag.For(opponent, projection.GetPoints(opponent)))
        .ToList();

    private string GetHint(bool isLocked)
    {
        if (isLocked)
        {
            return _season!.IsFreeHitTeam
                ? "Your Free Hit team. The deadline has passed, so it is locked."
                : "The deadline has passed, so this team is locked.";
        }

        if (_selectedPlayerId is int selected)
        {
            return $"Click a green player to swap with {NameOf(selected)}, or pick a replacement on the right.";
        }

        return "Click a player to swap or sell them. Changes carry on into later gameweeks.";
    }
}
