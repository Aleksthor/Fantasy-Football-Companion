using System.ComponentModel;
using System.Globalization;

namespace FplPlanner.Pages;

/// <summary>
/// The box where you type your own season total for a player. The page's text box writes to
/// <see cref="Text"/>, and PropertyChanged tells the page to redraw <see cref="PerMatch"/>.
/// </summary>
public class EstimateInput(int playerCode, SeasonOutlook outlook, int? points) : INotifyPropertyChanged
{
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
        }
    }

    public string PerMatch => PlayerText.PerMatch(Points is int points ? outlook.GetPointsPerMatchLeft(points) : null);
}
