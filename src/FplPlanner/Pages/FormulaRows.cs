using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace FplPlanner.Pages;

/// <summary>One group of numbers on the Formula page, such as "Form".</summary>
public record NumberGroup(string Title, IReadOnlyList<NumberInput> Numbers);

/// <summary>One of the formula's numbers while you edit it. The text box and the slider show the same number.</summary>
public class NumberInput(FormulaNumber number) : INotifyPropertyChanged
{
    private string _name = number.Name;
    private string _text = Show(number.Value);
    private string _error = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Group => number.Group;

    public string Note => number.Note;

    public string Name
    {
        get => _name;
        set => Change(ref _name, value.Trim(), nameof(Name));
    }

    public string Text
    {
        get => _text;
        set
        {
            Change(ref _text, value, nameof(Text));
            Raise(nameof(SliderValue));
        }
    }

    // A typed number may be outside the slider's range, so make room for it.
    public double Min { get; private set; } = Math.Min(number.Min, number.Value);

    public double Max { get; private set; } = Math.Max(number.Max, number.Value);

    /// <summary>Whole numbers if the slider covers many of them, else small steps.</summary>
    public double Step => IsWhole ? 1 : 0.05;

    public double SliderValue
    {
        get => double.IsFinite(Value) ? Math.Clamp(Value, Min, Max) : Min;
        set
        {
            // The slider also writes when it is moved by a typed number. Only listen to real changes.
            if (Math.Abs(value - SliderValue) > 1e-9)
            {
                Text = Show(Math.Round(value, 2));
            }
        }
    }

    /// <summary>What is typed, or "not a number". A decimal comma works too.</summary>
    public double Value => double.TryParse(
        _text.Trim().Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value)
        ? value
        : double.NaN;

    public string Error
    {
        get => _error;
        set => Change(ref _error, value, nameof(Error));
    }

    // Counting matches in halves makes no sense.
    private bool IsWhole => number.Name.EndsWith("_matches", StringComparison.Ordinal) || number.Name.EndsWith("_after", StringComparison.Ordinal);

    public FormulaNumber ToNumber() => number with { Name = _name, Value = Value };

    private static string Show(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private void Change(ref string field, string value, string property)
    {
        if (field != value)
        {
            field = value;
            Raise(property);
        }
    }

    private void Raise(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}

/// <summary>One of the formula's steps while you edit it, with its answer for the player on the right.</summary>
public class StepInput(FormulaStep step) : INotifyPropertyChanged
{
    private string _name = step.Name;
    private string _expression = step.Expression;
    private string _error = "";
    private string _answer = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Note => step.Note;

    /// <summary>False for the last step, which every formula needs.</summary>
    public bool CanRemove => step.Name != FormulaSheet.ResultName;

    public bool IsResult => !CanRemove;

    public string Name
    {
        get => _name;
        set => Change(ref _name, value.Trim(), nameof(Name));
    }

    public string Expression
    {
        get => _expression;
        set => Change(ref _expression, value, nameof(Expression));
    }

    public string Error
    {
        get => _error;
        set => Change(ref _error, value, nameof(Error));
    }

    public string Answer
    {
        get => _answer;
        set => Change(ref _answer, value, nameof(Answer));
    }

    public FormulaStep ToStep() => step with { Name = _name, Expression = _expression };

    private void Change(ref string field, string value, string property)
    {
        if (field != value)
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        }
    }
}

/// <summary>A name or function you can click to put in a step.</summary>
public record InsertItem(string Name, string Insert, string Details);

public record InsertGroup(string Title, string Hint, IReadOnlyList<InsertItem> Items);

/// <summary>A number before and after your changes, as text ready to draw.</summary>
public record ChangeText(string Before, string After, string Change, Brush Color)
{
    private static readonly Brush Up = Frozen("#3FCF8E");
    private static readonly Brush Down = Frozen("#FF8FA3");
    private static readonly Brush Same = Frozen("#B8D4C8");

    public static ChangeText For(double? before, double? after, int decimals)
    {
        string format = "F" + decimals;

        // Round first, so that the change is always the difference between the two numbers on screen.
        double change = after is double now && before is double then
            ? Math.Round(Math.Round(now, decimals) - Math.Round(then, decimals), decimals)
            : 0;
        return new ChangeText(
            Show(before),
            Show(after),
            change == 0 ? "" : $"{(change > 0 ? "+" : "-")}{Show(Math.Abs(change))}",
            change == 0 ? Same : change > 0 ? Up : Down);

        string Show(double? value) =>
            value is double number ? Math.Round(number, decimals).ToString(format, CultureInfo.InvariantCulture) : "-";
    }

    private static SolidColorBrush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}

/// <summary>One coming match in the preview.</summary>
public record PreviewMatch(int MatchId, string Gameweek, OpponentTag Opponent, ChangeText Points);

/// <summary>A total in the preview, such as the next 5 matches.</summary>
public record PreviewTotal(string Title, ChangeText Points);

/// <summary>Shows something only if there is text to show.</summary>
public class ShowWhenTextConverter : System.Windows.Data.IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
