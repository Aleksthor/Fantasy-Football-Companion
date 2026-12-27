using System.Windows.Media;

namespace FplPlanner.Pages;

public enum CardState
{
    /// <summary>Nobody is selected.</summary>
    Normal,

    /// <summary>This player was clicked first and is waiting for a partner.</summary>
    Selected,

    /// <summary>Clicking this player completes the substitution.</summary>
    Target,

    /// <summary>This player cannot trade places with the selected one.</summary>
    Dimmed,
}

/// <summary>One player as drawn on the My Team page.</summary>
/// <param name="Points">The points the player got, such as "7 pts", or is expected to get, such as "5.2 pts".</param>
/// <param name="PointsDetails">Where the points come from.</param>
/// <param name="IsResult">True for points the player really got. They are drawn in yellow.</param>
public record PlayerCard(
    int PlayerId,
    string Name,
    string Club,
    string Price,
    string Badge,
    IReadOnlyList<OpponentTag> Opponents,
    string Points,
    string PointsDetails,
    bool IsResult,
    CardState State,
    bool CanClick);

/// <summary>The coloured label that says who a player faces, such as "ARS (H)".</summary>
/// <param name="Points">The player's projected points in this match, or empty where the page has none.</param>
public record OpponentTag(string Text, string Details, string Points, Brush Background, Brush Foreground)
{
    // Index 0 is a blank gameweek; 1-5 are FPL's difficulty ratings, green to dark red.
    private static readonly Brush[] Backgrounds =
        [Solid("#5A6670"), Solid("#1E8E5A"), Solid("#3FCF8E"), Solid("#D5D9DC"), Solid("#F0506E"), Solid("#8E1538")];

    private static readonly Brush[] Foregrounds =
        [Brushes.White, Brushes.White, Brushes.Black, Brushes.Black, Brushes.Black, Brushes.White];

    public static OpponentTag NoMatch { get; } =
        new("No match", "This player's club has no match in this gameweek.", "", Backgrounds[0], Foregrounds[0]);

    public static OpponentTag OtherClub { get; } =
        new("Other club", "This player was at another club in this gameweek.", "", Backgrounds[0], Foregrounds[0]);

    /// <param name="points">The player's projected points in this match, on pages that show them.</param>
    public static OpponentTag For(Opponent opponent, double? points = null)
    {
        int difficulty = Math.Clamp(opponent.Difficulty, 1, 5);
        string kickoff = opponent.Kickoff is DateTimeOffset time ? $"\n{time.LocalDateTime:ddd d MMM HH:mm}" : "";
        return new OpponentTag(
            $"{opponent.ShortName} ({(opponent.IsHome ? "H" : "A")})",
            $"{opponent.Name}, {(opponent.IsHome ? "home" : "away")}. Difficulty {difficulty} of 5.{kickoff}",
            points is null ? "" : PlayerText.PerMatch(points),
            Backgrounds[difficulty],
            Foregrounds[difficulty]);
    }

    private static SolidColorBrush Solid(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze(); // Read-only from now on, which lets WPF share it cheaply.
        return brush;
    }
}
