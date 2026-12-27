using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace FplPlanner.Pages;

/// <summary>One team in the real table, as text ready to draw.</summary>
public record StandingRow(
    int Position,
    string Name,
    int Played,
    int Won,
    int Drawn,
    int Lost,
    string GoalDifference,
    int Points,
    int ProjectedPosition,
    string SameRateFinish,
    string SameRatePerMatch,
    string SameRateDetails)
{
    public static StandingRow For(TeamStanding team) => new(
        team.Position,
        team.Name,
        team.Outlook.MatchesPlayed,
        team.Won,
        team.Drawn,
        team.Lost,
        team.GoalDifference.ToString("+0;-0;0", CultureInfo.InvariantCulture),
        team.Outlook.Points,
        team.ProjectedPosition,
        PlayerText.Points(team.Outlook.SameRateFinish),
        PlayerText.PerMatch(team.Outlook.PointsPerMatch),
        $"{team.Outlook.Points} points in {team.Outlook.MatchesPlayed} matches so far, {team.Outlook.MatchesLeft} matches left.");
}

/// <summary>
/// One team in your own table. Unlike the rows above, this one changes while it is on screen, so it
/// raises PropertyChanged to tell the page what to redraw.
/// </summary>
public class PredictionRow(TeamStanding team, PointsRange range) : INotifyPropertyChanged
{
    private const int PointsForWin = 3;

    private int _place;
    private bool _isDragged;
    private string _low = ToText(range.Low);
    private string _high = ToText(range.High);

    public event PropertyChangedEventHandler? PropertyChanged;

    public int TeamCode => team.Code;

    public string Name => team.Name;

    public string SameRateFinish => PlayerText.Points(team.Outlook.SameRateFinish);

    public string LowLabel => $"The fewest points you think {Name} ends the season with";

    public string HighLabel => $"The most points you think {Name} ends the season with";

    /// <summary>Where you have put the team, from 1.</summary>
    public int Place
    {
        get => _place;
        set
        {
            _place = value;
            Changed();
            Changed(nameof(Move));
            Changed(nameof(IsUp));
            Changed(nameof(IsDown));
        }
    }

    public bool IsUp => _place < team.Position;

    public bool IsDown => _place > team.Position;

    /// <summary>How far your place is from the real one, such as "▲2".</summary>
    public string Move => IsUp ? $"▲{team.Position - _place}" : IsDown ? $"▼{_place - team.Position}" : "";

    /// <summary>True while the team is being dragged, so that the page can highlight it.</summary>
    public bool IsDragged
    {
        get => _isDragged;
        set
        {
            _isDragged = value;
            Changed();
        }
    }

    /// <summary>What is in the first points box. Anything that is not a digit is dropped.</summary>
    public string Low
    {
        get => _low;
        set
        {
            _low = OnlyDigits(value);
            RangeChanged();
        }
    }

    /// <summary>What is in the second points box.</summary>
    public string High
    {
        get => _high;
        set
        {
            _high = OnlyDigits(value);
            RangeChanged();
        }
    }

    public PointsRange Range => new(ToNumber(_low), ToNumber(_high));

    /// <summary>Why the range can't come true, or null if it can.</summary>
    public string? Problem
    {
        get
        {
            int most = team.Outlook.Points + PointsForWin * team.Outlook.MatchesLeft;
            (int? low, int? high) = Range;
            return low > high ? "Low is above high"
                : low < team.Outlook.Points || high < team.Outlook.Points ? $"Has {team.Outlook.Points} already"
                : low > most || high > most ? $"Can only reach {most}"
                : null;
        }
    }

    public bool HasProblem => Problem is not null;

    /// <summary>The points needed in each remaining match for your range, or what is wrong with the range.</summary>
    public string PerMatch
    {
        get
        {
            if (Problem is string problem)
            {
                return problem;
            }

            IEnumerable<string> ends = new[] { Range.Low, Range.High }
                .OfType<int>()
                .Select(points => PlayerText.PerMatch(team.Outlook.GetPointsPerMatchLeft(points)))
                .Distinct();
            return string.Join(" - ", ends);
        }
    }

    private static string ToText(int? points) => points?.ToString(CultureInfo.InvariantCulture) ?? "";

    private static int? ToNumber(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int points) ? points : null;

    private static string OnlyDigits(string text) => string.Concat(text.Where(char.IsAsciiDigit));

    private void RangeChanged()
    {
        Changed(nameof(Low));
        Changed(nameof(High));
        Changed(nameof(HasProblem));
        Changed(nameof(PerMatch));
    }

    // CallerMemberName fills in the name of the property that called this.
    private void Changed([CallerMemberName] string property = "") =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
