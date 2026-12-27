using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace FplPlanner.Pages;

public partial class TeamsPage : UserControl
{
    private readonly FplClient _fpl = new(new HttpClient());
    private readonly LeaguePrediction _prediction = LeaguePrediction.Current;

    // An ObservableCollection tells the page when a row moves, so the list on screen follows by itself.
    private readonly ObservableCollection<PredictionRow> _myRows = [];

    // The team being dragged, or null.
    private PredictionRow? _draggedRow;
    private int _dragStart;
    private bool _hasStarted;

    public TeamsPage()
    {
        InitializeComponent();
        MyTable.ItemsSource = _myRows;
    }

    // Wait with the download until the page is opened for the first time.
    private async void Page_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible && !_hasStarted)
        {
            _hasStarted = true;
            await LoadTableAsync();
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await LoadTableAsync();

    // Clicks in the points boxes never get here, because a text box keeps them to itself.
    private void MyTable_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Capturing the mouse means we keep hearing about it when it leaves the list.
        if ((e.OriginalSource as FrameworkElement)?.DataContext is PredictionRow row && MyTable.CaptureMouse())
        {
            _draggedRow = row;
            _dragStart = _myRows.IndexOf(row);
            row.IsDragged = true;
        }
    }

    private void MyTable_MouseMove(object sender, MouseEventArgs e)
    {
        if (_draggedRow is null)
        {
            return;
        }

        // All rows are equally tall, so the height of the mouse in the list gives the place it is over.
        double rowHeight = MyTable.ActualHeight / _myRows.Count;
        int target = Math.Clamp((int)(e.GetPosition(MyTable).Y / rowHeight), 0, _myRows.Count - 1);
        int current = _myRows.IndexOf(_draggedRow);
        if (target == current)
        {
            return;
        }

        _myRows.Move(current, target);
        ShowPlaces();

        // In a small window, scroll along with the team.
        MyTable.UpdateLayout();
        (MyTable.ItemContainerGenerator.ContainerFromIndex(target) as FrameworkElement)?.BringIntoView();
    }

    private void MyTable_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => MyTable.ReleaseMouseCapture();

    // Runs when the button is let go, and also if Windows ends the drag, such as when you switch to another app.
    private void MyTable_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_draggedRow is null)
        {
            return;
        }

        bool hasMoved = _myRows.IndexOf(_draggedRow) != _dragStart;
        _draggedRow.IsDragged = false;
        _draggedRow = null;

        // A click that moves nothing saves nothing, so an untouched table keeps following the real one.
        if (hasMoved)
        {
            _prediction.TeamCodes = _myRows.Select(row => row.TeamCode).ToList();
            SavePrediction();
        }
    }

    // Runs on every key press, after the typed text has reached the row.
    private void RangeBox_SourceUpdated(object sender, DataTransferEventArgs e)
    {
        var row = (PredictionRow)((TextBox)sender).DataContext;
        if (row.Range is { Low: null, High: null })
        {
            _prediction.Ranges.Remove(row.TeamCode);
        }
        else
        {
            _prediction.Ranges[row.TeamCode] = row.Range;
        }

        SavePrediction();
    }

    private async Task LoadTableAsync()
    {
        RefreshButton.IsEnabled = false;
        StatusText.Text = "Loading from FPL...";

        try
        {
            LeagueTable table = await _fpl.GetLeagueTableAsync();
            StatusText.Text = "";
            ShowTables(table);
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

    private void ShowTables(LeagueTable table)
    {
        // The rows are about to be replaced, so finish any drag first.
        MyTable.ReleaseMouseCapture();

        CurrentTable.ItemsSource = table.Teams.Select(StandingRow.For).ToList();

        _myRows.Clear();
        foreach (TeamStanding team in _prediction.Sort(table))
        {
            PointsRange range = _prediction.Ranges.GetValueOrDefault(team.Code, new PointsRange(null, null));
            _myRows.Add(new PredictionRow(team, range));
        }

        ShowPlaces();
        TablesPanel.Visibility = Visibility.Visible;
    }

    private void ShowPlaces()
    {
        for (int index = 0; index < _myRows.Count; index++)
        {
            _myRows[index].Place = index + 1;
        }
    }

    private void SavePrediction()
    {
        try
        {
            _prediction.Save();
            StatusText.Text = "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"Could not save your table: {error.Message}";
        }
    }
}
