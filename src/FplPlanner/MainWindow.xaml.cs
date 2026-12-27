using System.IO;
using System.Net.Http;
using System.Windows;

namespace FplPlanner;

public partial class MainWindow : Window
{
    private readonly FplClient _fpl = new(new HttpClient());
    private readonly AppSettings _settings = AppSettings.Load();

    public MainWindow()
    {
        // Builds the window described in MainWindow.xaml.
        InitializeComponent();
    }

    // Runs once when the window opens: reload the team we saved last time.
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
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

    private async Task LoadTeamAsync(int fplId)
    {
        SaveButton.IsEnabled = false;
        ProfilePanel.Visibility = Visibility.Collapsed;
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

            Squad? squad = await _fpl.GetCurrentSquadAsync(profile);
            if (squad is null)
            {
                StatusText.Text = "Profile found, but it has no team yet this season.";
                return;
            }

            ShowSquad(squad);
            StatusText.Text = "";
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

    private void ShowProfile(EntryDto profile)
    {
        TeamNameText.Text = profile.Name;
        string points = profile.SummaryOverallPoints?.ToString("N0") ?? "-";
        string rank = profile.SummaryOverallRank?.ToString("N0") ?? "-";
        ManagerText.Text = $"{profile.PlayerFirstName} {profile.PlayerLastName}  ·  {points} points  ·  Rank {rank}";
        ProfilePanel.Visibility = Visibility.Visible;
    }

    private void ShowSquad(Squad squad)
    {
        // On a Free Hit the picks are temporary, so say so.
        string freeHit = squad.ActiveChip == "freehit" ? " (Free Hit team)" : "";
        GameweekText.Text = $"Gameweek {squad.Gameweek}{freeHit}";

        // The bindings in SquadPanel read their values from this object.
        SquadPanel.DataContext = squad;
        SquadPanel.Visibility = Visibility.Visible;
    }
}
