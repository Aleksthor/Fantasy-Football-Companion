using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

namespace FplPlanner.Pages;

public partial class MyTeamPage : UserControl
{
    private readonly FplClient _fpl = new(new HttpClient());
    private readonly AppSettings _settings = AppSettings.Load();

    // The page only draws these; TeamPlan holds the rules and the planned line-ups.
    private SeasonData? _season;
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
        _season!.Plan.Reset(_gameweek);
        _selectedPlayerId = null;
        SavePlan();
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
        GameweekPanel.Visibility = Visibility.Collapsed;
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

            season.Plan.Restore(AppFiles.Load<Dictionary<int, Lineup>>(PlanFileName(fplId)));
            _season = season;
            _loadedFplId = fplId;
            StatusText.Text = "";
            ShowValue(season.Plan);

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

    private void SavePlan()
    {
        try
        {
            AppFiles.Save(PlanFileName(_loadedFplId), _season!.Plan.Changes);
            StatusText.Text = "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"Could not save your plan: {error.Message}";
        }
    }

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
        TeamValueText.Text = Money(plan.TeamValue);
        BankText.Text = Money(plan.Bank);
        SellingValueText.Text = Money(plan.SellingValue);
        ValuePanel.Visibility = Visibility.Visible;

        static string Money(decimal millions) => string.Create(CultureInfo.InvariantCulture, $"£{millions:0.0}m");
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

        List<PlayerCard> starters = lineup.Starters.Select(MakeCard).ToList();
        GoalkeeperRow.ItemsSource = StartersIn(PlayerPosition.Goalkeeper);
        DefenderRow.ItemsSource = StartersIn(PlayerPosition.Defender);
        MidfielderRow.ItemsSource = StartersIn(PlayerPosition.Midfielder);
        ForwardRow.ItemsSource = StartersIn(PlayerPosition.Forward);
        BenchRow.ItemsSource = lineup.Bench.Select(MakeCard).ToList();

        GameweekPanel.Visibility = Visibility.Visible;
        SquadPanel.Visibility = Visibility.Visible;

        List<PlayerCard> StartersIn(PlayerPosition position) =>
            starters.Where(card => plan.GetPlayer(card.PlayerId).Position == position).ToList();

        PlayerCard MakeCard(int playerId)
        {
            SquadPlayer player = plan.GetPlayer(playerId);
            List<OpponentTag> opponents =
                _season.Fixtures.GetOpponents(player.ClubId, _gameweek).Select(OpponentTag.For).ToList();
            return new PlayerCard(
                playerId,
                player.Name,
                player.Club,
                player.Price,
                playerId == lineup.CaptainId ? "C" : playerId == lineup.ViceCaptainId ? "V" : "",
                opponents.Count > 0 ? opponents : [OpponentTag.NoMatch],
                GetState(playerId),
                CanClick: !isLocked);
        }

        CardState GetState(int playerId) => _selectedPlayerId switch
        {
            null => CardState.Normal,
            int selected when selected == playerId => CardState.Selected,
            int selected when plan.CanSwap(_gameweek, selected, playerId) => CardState.Target,
            _ => CardState.Dimmed,
        };
    }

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
            return $"Click a green player to swap with {_season!.Plan.GetPlayer(selected).Name}.";
        }

        return "Click two players to swap them. Changes carry on into later gameweeks.";
    }
}
