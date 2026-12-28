using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace FplPlanner.Pages;

public partial class ShortlistPage : UserControl
{
    private static readonly (PlayerPosition Position, string Title, string AddText)[] Positions =
    [
        (PlayerPosition.Goalkeeper, "Goalkeepers", "+ Add goalkeeper"),
        (PlayerPosition.Defender, "Defenders", "+ Add defender"),
        (PlayerPosition.Midfielder, "Midfielders", "+ Add midfielder"),
        (PlayerPosition.Forward, "Attackers", "+ Add attacker"),
    ];

    private readonly FplClient _fpl = new(new HttpClient());
    private readonly Shortlist _shortlist = Shortlist.Current;

    // Null until the first download has finished.
    private PlayerPool? _pool;
    private PlayerPosition _pickerPosition;
    private bool _hasStarted;

    public ShortlistPage()
    {
        InitializeComponent();
    }

    // Wait with the download until the page is opened for the first time. After that, only redraw:
    // the final table on the Teams page may have changed, and the projections depend on it.
    private async void Page_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible && !_hasStarted)
        {
            _hasStarted = true;
            await LoadPlayersAsync();
        }
        else if (IsVisible && _pool is not null)
        {
            ShowSections();
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await LoadPlayersAsync();

    private void AddButton_Click(object sender, RoutedEventArgs e)
    {
        var section = (ShortlistSection)((Button)sender).DataContext;
        _pickerPosition = section.Position;
        PickerTitle.Text = section.AddText.TrimStart('+', ' ');
        SearchBox.Text = "";
        ShowPickerRows();
        ShowPicker(true);
        SearchBox.Focus();
    }

    private void RemoveButton_Click(object sender, RoutedEventArgs e)
    {
        int playerCode = ((ShortlistRow)((Button)sender).DataContext).PlayerCode;
        _shortlist.PlayerCodes.Remove(playerCode);
        _shortlist.Estimates.Remove(playerCode);
        SaveShortlist();
        ShowSections();
    }

    // Runs on every key press, after the typed text has reached EstimateInput.Text.
    private void EstimateBox_SourceUpdated(object sender, DataTransferEventArgs e)
    {
        var estimate = ((ShortlistRow)((TextBox)sender).DataContext).Estimate;
        if (estimate.Points is int points)
        {
            _shortlist.Estimates[estimate.PlayerCode] = points;
        }
        else
        {
            _shortlist.Estimates.Remove(estimate.PlayerCode);
        }

        SaveShortlist();
    }

    private async void PickerRow_Click(object sender, RoutedEventArgs e)
    {
        _shortlist.PlayerCodes.Add(((PickerRow)((Button)sender).DataContext).PlayerCode);
        SaveShortlist();
        ShowSections();
        ShowPicker(false);

        // The new player shows the same-rate projection until their form is here.
        try
        {
            await LoadFormAsync(_pool!, refresh: false);
            ShowSections();
        }
        catch (FplException error)
        {
            StatusText.Text = error.Message;
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) => ShowPicker(false);

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ShowPickerRows();

    private async Task LoadPlayersAsync()
    {
        RefreshButton.IsEnabled = false;
        StatusText.Text = "Loading from FPL...";

        try
        {
            PlayerPool pool = await _fpl.GetPlayerPoolAsync();
            await LoadFormAsync(pool, refresh: true);
            _pool = pool;
            StatusText.Text = "";
            ShowSections();
        }
        catch (FplException error)
        {
            StatusText.Text = error.Message;
        }
        finally
        {
            RefreshButton.IsEnabled = true;
        }
    }

    private Task LoadFormAsync(PlayerPool pool, bool refresh) => FormBook.Current.LoadAsync(
        _fpl,
        pool.Players.Where(player => _shortlist.PlayerCodes.Contains(player.Code)).Select(player => player.Id),
        pool.Fixtures,
        refresh);

    private void SaveShortlist()
    {
        try
        {
            _shortlist.Save();
            StatusText.Text = "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"Could not save your shortlist: {error.Message}";
        }
    }

    private void ShowPicker(bool isOpen)
    {
        PickerPanel.Visibility = isOpen ? Visibility.Visible : Visibility.Collapsed;
        ListPanel.Visibility = isOpen ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Redraws the four lists from the shortlist and the latest download.</summary>
    private void ShowSections()
    {
        DateTimeOffset now = DateTimeOffset.Now;
        var projections = new MatchProjections(_pool!.Table, LeaguePrediction.Current, _pool.Fixtures, FormBook.Current);
        ILookup<PlayerPosition, PlayerStats> players = _pool.Players
            .Where(player => _shortlist.PlayerCodes.Contains(player.Code))
            .BestFirst()
            .ToLookup(player => player.Position);

        SectionList.ItemsSource = Positions
            .Select(item => new ShortlistSection(
                item.Position,
                item.Title,
                item.AddText,
                ShortlistRow.GetStatHeaders(item.Position),
                players[item.Position].Select(player => CreateRow(player)).ToList()))
            .ToList();

        ShortlistRow CreateRow(PlayerStats player)
        {
            int? estimate = _shortlist.Estimates.TryGetValue(player.Code, out int points) ? points : null;
            return ShortlistRow.For(player, _pool.Fixtures, projections, estimate, now);
        }
    }

    private void ShowPickerRows()
    {
        string search = SearchBox.Text.Trim();
        List<PickerRow> rows = _pool!.Players
            .Where(player => player.Position == _pickerPosition && player.CanBuy)
            .Where(player => Matches(player.Name) || Matches(player.FullName) || Matches(player.ClubName))
            .BestFirst()
            .Select(player => PickerRow.For(player, canAdd: !_shortlist.PlayerCodes.Contains(player.Code)))
            .ToList();

        PickerList.ItemsSource = rows;
        NoResultsText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (rows.Count > 0)
        {
            PickerList.ScrollIntoView(rows[0]);
        }

        // Ignores accents, so "Muharemovic" finds "Muharemović".
        bool Matches(string text) => CultureInfo.InvariantCulture.CompareInfo.IndexOf(
            text, search, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }
}
