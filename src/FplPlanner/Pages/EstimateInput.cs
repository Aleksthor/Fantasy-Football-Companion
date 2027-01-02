using System.ComponentModel;
using System.Globalization;

namespace FplPlanner.Pages;

/// <summary>
/// The box where you type your own season total for a player. The page's text box writes to
/// <see cref="Text"/>, and PropertyChanged tells the page to redraw
/// <see cref="PerMatch"/> and <see cref="NextPoints"/>.
/// </summary>
/// <param name="projectNext">Works out the points in the next matches from an estimate, or without one if the box is empty.</param>
public class EstimateInput(int playerCode, Func<int?, double?> projectNext, int? points) : INotifyPropertyChanged
{
    private const double MatchesPerSeason = 38;

    private string _text = points?.ToString(CultureInfo.InvariantCulture) ?? "";

    public event PropertyChangedEventHandler? PropertyChanged;

    public int PlayerCode => playerCode;

    /// <summary>The typed total, or null while the box is empty.</summary>
    public int? Points =>
        int.TryParse(_text, NumberStyles.None, CultureInfo.InvariantCulture, out int points) ? points : null;

    /// <summary>What is in the box. Anything that is not a digit is dropped.</summary>
    public string Text
    {
        get => _text;
        set
        {
            _text = string.Concat(value.Where(char.IsAsciiDigit));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PerMatch)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NextPoints)));
        }
    }

    /// <summary>The estimate spread over a whole season, the same as in the default formula.</summary>
    public string PerMatch => PlayerText.PerMatch(Points / MatchesPerSeason);

    /// <summary>The projected points in the player's next matches together.</summary>
    public string NextPoints => PlayerText.PerMatch(projectNext(Points));
}
