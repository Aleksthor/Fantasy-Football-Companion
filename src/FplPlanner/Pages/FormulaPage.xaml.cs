using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FplPlanner.Pages;

public partial class FormulaPage : UserControl
{
    private const int NextMatches = 5;
    private const int MostSearchResults = 50;
    private const string OwnNumbers = "Your own numbers";

    private readonly FplClient _fpl = new(new HttpClient());

    // The rows you edit. Nothing outside this page changes until you press Save.
    private readonly List<NumberInput> _numbers = [];
    private readonly List<StepInput> _steps = [];

    private readonly CompiledFormula _default = new(FormulaSheet.Default);
    private CompiledFormula _draft = CompiledFormula.Current;

    // Null until the first download has finished.
    private PlayerPool? _pool;
    private PlayerStats? _player;
    private int? _matchId;

    // The box that a clicked name goes into.
    private TextBox? _expressionBox;
    private bool _isLoading;
    private bool _isDrawing;

    public FormulaPage()
    {
        InitializeComponent();
        InsertList.ItemsSource = MakeInsertGroups();
        ShowSheet(CompiledFormula.Current.Sheet);
        ShowTab();
    }

    // The estimates or the final table may have changed on another page, so also redraw when coming back.
    private async void Page_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible)
        {
            return;
        }

        ShowPreview();
        if (_pool is null && !_isLoading)
        {
            await LoadPlayersAsync();
        }
    }

    private void Tab_Click(object sender, RoutedEventArgs e) => ShowTab();

    private void Compare_Click(object sender, RoutedEventArgs e) => ShowPreview();

    private void AddButton_Click(object sender, RoutedEventArgs e)
    {
        if (StepsTab.IsChecked == true)
        {
            // Above the last step, because that one uses the others.
            _steps.Insert(_steps.Count - 1, Watch(new StepInput(new FormulaStep(FindFreeName("step"), "0"))));
            ShowRows();
            StepScroller.ScrollToEnd();
        }
        else
        {
            _numbers.Add(Watch(new NumberInput(new FormulaNumber(FindFreeName("number"), 1, 0, 10, OwnNumbers, "Use its name in a step."))));
            ShowRows();
            NumbersPanel.ScrollToEnd();
        }

        Recalculate();
    }

    private void RemoveNumberButton_Click(object sender, RoutedEventArgs e)
    {
        _numbers.Remove((NumberInput)((Button)sender).DataContext);
        ShowRows();
        Recalculate();
    }

    private void RemoveStepButton_Click(object sender, RoutedEventArgs e)
    {
        _steps.Remove((StepInput)((Button)sender).DataContext);
        ShowRows();
        Recalculate();
    }

    private void DefaultButton_Click(object sender, RoutedEventArgs e) => ShowSheet(FormulaSheet.Default);

    private void UndoButton_Click(object sender, RoutedEventArgs e) => ShowSheet(CompiledFormula.Current.Sheet);

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CompiledFormula.Use(_draft);
            Recalculate();
            StatusText.Text = "Saved. Every page uses this formula now.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"Could not save the formula: {error.Message}";
        }
    }

    private void ExpressionBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => _expressionBox = (TextBox)sender;

    private void InsertButton_Click(object sender, RoutedEventArgs e)
    {
        if (_expressionBox is not { IsVisible: true } box)
        {
            StatusText.Text = "Click in a step's formula first, then on the name to put there.";
            return;
        }

        string insert = ((InsertItem)((Button)sender).DataContext).Insert;
        int start = box.SelectionStart;
        box.SelectedText = insert;
        box.Select(start + insert.Length, 0);
        box.Focus();
    }

    private void SearchBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => ShowSearchResults();

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (SearchBox.IsKeyboardFocused)
        {
            ShowSearchResults();
        }
    }

    private async void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down or Key.Up:
                int row = SearchList.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                SearchList.SelectedIndex = Math.Clamp(row, 0, Math.Max(0, SearchList.Items.Count - 1));
                SearchList.ScrollIntoView(SearchList.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter:
                e.Handled = true;
                await PickAsync((SearchList.SelectedItem ?? SearchList.Items.Cast<object>().FirstOrDefault()) as PlayerStats);
                break;
            case Key.Escape:
                SearchPopup.IsOpen = false;
                e.Handled = true;
                break;
        }
    }

    private async void SearchList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is PlayerStats player)
        {
            await PickAsync(player);
        }
    }

    private void MatchList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isDrawing && MatchList.SelectedItem is PreviewMatch match)
        {
            _matchId = match.MatchId;
            ShowPreview();
        }
    }

    private void ShowTab()
    {
        bool isSteps = StepsTab.IsChecked == true;
        NumbersPanel.Visibility = isSteps ? Visibility.Collapsed : Visibility.Visible;
        StepsPanel.Visibility = isSteps ? Visibility.Visible : Visibility.Collapsed;
        AddButton.Content = isSteps ? "+ Add step" : "+ Add number";
        HintText.Text = isSteps
            ? "Each step can use the numbers, the other steps and the names on the right. The last one, projection, is the points in a match."
            : "Drag a slider or type a number to see the player on the right change. The Steps tab shows how they are used.";
    }

    private async Task LoadPlayersAsync()
    {
        _isLoading = true;
        StatusText.Text = "Loading from FPL...";
        try
        {
            _pool = await _fpl.GetPlayerPoolAsync();
            ShowStatus();
            await PickAsync(FindPlayers("").FirstOrDefault());
        }
        catch (FplException error)
        {
            StatusText.Text = $"{error.Message} Open this page again to retry.";
        }
        finally
        {
            _isLoading = false;
        }
    }

    private async Task PickAsync(PlayerStats? player)
    {
        SearchPopup.IsOpen = false;
        if (player is null || _pool is null)
        {
            return;
        }

        SearchBox.Text = "";
        _player = player;
        _matchId = null;
        try
        {
            await FormBook.Current.LoadAsync(_fpl, [player], _pool.Fixtures);
        }
        catch (FplException error)
        {
            StatusText.Text = $"{error.Message} Showing {player.Name} at the same rate as so far this season.";
        }

        // Another player may have been picked during the download.
        if (player == _player)
        {
            ShowPreview();
        }
    }

    private void ShowSearchResults()
    {
        if (_pool is null)
        {
            return;
        }

        SearchList.ItemsSource = FindPlayers(SearchBox.Text.Trim()).Take(MostSearchResults).ToList();
        SearchPopup.IsOpen = SearchList.Items.Count > 0;
    }

    /// <summary>The players that match, with those on your shortlist first.</summary>
    private IEnumerable<PlayerStats> FindPlayers(string search)
    {
        return _pool!.Players
            .Where(player => player.CanBuy && (Matches(player.Name) || Matches(player.FullName) || Matches(player.ClubName)))
            .BestFirst()
            .OrderByDescending(player => Shortlist.Current.PlayerCodes.Contains(player.Code));

        // Ignores accents, so "Muharemovic" finds "Muharemović".
        bool Matches(string text) => CultureInfo.InvariantCulture.CompareInfo.IndexOf(
            text, search, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }

    /// <summary>Fills the rows from a sheet.</summary>
    private void ShowSheet(FormulaSheet sheet)
    {
        _numbers.Clear();
        _numbers.AddRange(sheet.Numbers.Select(number => Watch(new NumberInput(number))));
        _steps.Clear();
        _steps.AddRange(sheet.Steps.Select(step => Watch(new StepInput(step))));
        ShowRows();
        Recalculate();
    }

    private void ShowRows()
    {
        NumberList.ItemsSource = _numbers
            .GroupBy(number => number.Group)
            .Select(group => new NumberGroup(group.Key, group.ToList()))
            .ToList();
        StepList.ItemsSource = _steps.ToList();
        _expressionBox = null;
    }

    private NumberInput Watch(NumberInput number)
    {
        number.PropertyChanged += (_, e) => RecalculateAfter(e, nameof(NumberInput.Text), nameof(NumberInput.Name));
        return number;
    }

    private StepInput Watch(StepInput step)
    {
        step.PropertyChanged += (_, e) => RecalculateAfter(e, nameof(StepInput.Expression), nameof(StepInput.Name));
        return step;
    }

    // Errors and answers are also shown through these events, and must not start a new round.
    private void RecalculateAfter(PropertyChangedEventArgs e, params string[] typed)
    {
        if (typed.Contains(e.PropertyName))
        {
            Recalculate();
        }
    }

    /// <summary>Turns the rows into a formula, and shows what is wrong with it or what it does.</summary>
    private void Recalculate()
    {
        _draft = new CompiledFormula(new FormulaSheet(
            _numbers.Select(number => number.ToNumber()).ToList(),
            _steps.Select(step => step.ToStep()).ToList()));
        foreach ((NumberInput number, string? error) in _numbers.Zip(_draft.NumberErrors))
        {
            number.Error = error ?? "";
        }

        foreach ((StepInput step, string? error) in _steps.Zip(_draft.StepErrors))
        {
            step.Error = error ?? "";
        }

        bool hasChanges = HasChanges();
        SaveButton.IsEnabled = hasChanges && _draft.IsValid;
        UndoButton.IsEnabled = hasChanges;
        DefaultButton.IsEnabled = !_draft.Sheet.Equals(FormulaSheet.Default);
        ShowStatus();
        ShowPreview();
    }

    private bool HasChanges() => !_draft.Sheet.Equals(CompiledFormula.Current.Sheet);

    /// <summary>Says whether the formula works and is saved.</summary>
    private void ShowStatus()
    {
        int numbers = _draft.NumberErrors.Count(error => error is not null);
        int steps = _draft.StepErrors.Count(error => error is not null);
        StatusText.Text = (numbers, steps) switch
        {
            (0, 0) when HasChanges() => "Not saved yet. Other pages still use the saved formula.",
            (0, 0) => CompiledFormula.SavedWasBroken ? "Your saved formula does not work, so this is the default." : "",
            (0, _) => "Fix the pink messages on the Steps tab to see the new points.",
            (_, 0) => "Fix the pink messages on the Numbers tab to see the new points.",
            _ => "Fix the pink messages on both tabs to see the new points.",
        };
    }

    /// <summary>Redraws the player on the right, and the answer next to each step.</summary>
    private void ShowPreview()
    {
        if (!_draft.IsValid)
        {
            // These answers belong to an older version of the formula.
            PreviewPanel.Opacity = 0.4;
            foreach (StepInput step in _steps)
            {
                step.Answer = "";
            }

            return;
        }

        PreviewPanel.Opacity = 1;
        if (_player is null || _pool is null)
        {
            return;
        }

        bool isAgainstDefault = CompareDefault.IsChecked == true;
        int? estimate = Shortlist.Current.Estimates.TryGetValue(_player.Code, out int typed) ? typed : null;
        PlayerProjection before = Project(isAgainstDefault ? _default : CompiledFormula.Current);
        PlayerProjection after = Project(_draft);

        PreviewPanel.Visibility = Visibility.Visible;
        PlayerText.Text = _player.Name;
        PlayerDetailsText.Text = $"{_player.ClubName}  ·  {Pages.PlayerText.Money(_player.Price)}  ·  {_player.Points} points so far"
            + (estimate is null ? "" : $"  ·  Your estimate: {estimate}");
        BeforeHeading.Text = isAgainstDefault ? "Default" : "Saved";

        List<Opponent> matches = after.Matches.ToList();
        List<Opponent> next = matches.Take(NextMatches).ToList();
        TotalList.ItemsSource = new List<PreviewTotal>
        {
            new($"Next {NextMatches} matches", ChangeText.For(before.GetTotal(next), after.GetTotal(next), 1)),
            new("Average match", ChangeText.For(before.PointsPerMatch, after.PointsPerMatch, 2)),
            new("End of season", ChangeText.For(_player.Points + before.PointsLeft, _player.Points + after.PointsLeft, 0)),
        };

        _matchId ??= matches.FirstOrDefault()?.MatchId;
        List<PreviewMatch> rows = matches
            .Select(match => new PreviewMatch(
                match.MatchId,
                match.Gameweek is int gameweek ? $"GW{gameweek}" : "TBC",
                OpponentTag.For(match),
                ChangeText.For(before.GetPoints(match), after.GetPoints(match), 2)))
            .ToList();

        // Choosing the row here is not a click.
        _isDrawing = true;
        MatchList.ItemsSource = rows;
        MatchList.SelectedItem = rows.FirstOrDefault(row => row.MatchId == _matchId);
        _isDrawing = false;

        foreach ((int index, StepInput step) in _steps.Index())
        {
            step.Answer = after.GetStep(index, _matchId) is double answer ? Pages.PlayerText.Exact(answer) : "missing";
        }

        PlayerProjection Project(CompiledFormula formula) =>
            new MatchProjections(_pool.Table, LeaguePrediction.Current, _pool.Fixtures, FormBook.Current, formula).Project(_player, estimate);
    }

    private string FindFreeName(string start)
    {
        HashSet<string> taken = _numbers.Select(number => number.Name).Concat(_steps.Select(step => step.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        int number = 1;
        while (taken.Contains($"my_{start}_{number}"))
        {
            number++;
        }

        return $"my_{start}_{number}";
    }

    private static List<InsertGroup> MakeInsertGroups()
    {
        return
        [
            new("Functions", "", FormulaNames.Functions.Select(item => new InsertItem(item.Name, item.Example, $"{item.Example}\n{item.Details}")).ToList()),
            Variables("Player", "", FormulaScope.Player),
            Variables("Coming match", "", FormulaScope.Match),
            Variables("Past match", "Only inside average_last and total_last.", FormulaScope.PastMatch),
            new("Compare", "", new[] { "<", ">", "<=", ">=", "=", "!=", "and", "or", "not" }
                .Select(sign => new InsertItem(sign, $" {sign} ", "Gives 1 if it is true, else 0. Use it as the first part of if.")).ToList()),
        ];

        static InsertGroup Variables(string title, string hint, FormulaScope scope) => new(
            title,
            hint,
            FormulaNames.Variables.Where(item => item.Scope == scope).Select(item => new InsertItem(item.Name, item.Name, item.Details)).ToList());
    }
}
