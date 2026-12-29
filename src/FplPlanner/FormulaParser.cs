using System.Globalization;

namespace FplPlanner;

/// <summary>A mistake in a formula, with a message to show next to it.</summary>
public class FormulaException(string message) : Exception(message);

/// <summary>
/// Turns text such as "1 + 2 * form" into something that can be run. Each Read method handles one level of
/// "what goes first" and calls the next level for its parts, so times is worked out before plus.
/// A missing value (null) makes the whole sum missing, unless "first", "has" or "if" deals with it.
/// </summary>
/// <param name="findName">Finds one of the formula's own numbers or steps, or returns null if there is none with that name.</param>
public class FormulaParser(string text, Func<string, Func<FormulaContext, double?>?> findName)
{
    private readonly List<string> _tokens = Split(text);
    private int _next;

    // How many average_last or average_left calls we are inside.
    private int _pastDepth;
    private int _leftDepth;

    /// <summary>The numbers and steps the text uses, and whether each one is used outside average_left and total_left.</summary>
    public Dictionary<string, bool> UsedNames { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True if the answer depends on which match it is about.</summary>
    public bool UsesMatch { get; private set; }

    public static bool IsName(string text) =>
        text.Length > 0 && !char.IsAsciiDigit(text[0]) && text.All(IsNameCharacter) && text.ToLowerInvariant() is not ("and" or "or" or "not");

    public Func<FormulaContext, double?> Parse()
    {
        if (_tokens.Count == 0)
        {
            throw new FormulaException("Write a formula here.");
        }

        Func<FormulaContext, double?> result = ReadOr();
        return _next == _tokens.Count
            ? result
            : throw new FormulaException(Peek() == ","
                ? "There is a comma outside a function. Write decimals with a point, such as 0.5."
                : $"Didn't expect \"{Peek()}\" here.");
    }

    private Func<FormulaContext, double?> ReadOr()
    {
        Func<FormulaContext, double?> left = ReadAnd();
        while (Accept("or"))
        {
            Func<FormulaContext, double?> first = left, second = ReadAnd();
            left = c => IsTrue(first(c)) || IsTrue(second(c)) ? 1 : 0;
        }

        return left;
    }

    private Func<FormulaContext, double?> ReadAnd()
    {
        Func<FormulaContext, double?> left = ReadNot();
        while (Accept("and"))
        {
            Func<FormulaContext, double?> first = left, second = ReadNot();
            left = c => IsTrue(first(c)) && IsTrue(second(c)) ? 1 : 0;
        }

        return left;
    }

    private Func<FormulaContext, double?> ReadNot()
    {
        if (!Accept("not"))
        {
            return ReadComparison();
        }

        Func<FormulaContext, double?> value = ReadNot();
        return c => IsTrue(value(c)) ? 0 : 1;
    }

    private Func<FormulaContext, double?> ReadComparison()
    {
        Func<FormulaContext, double?> left = ReadSum();
        return Peek() switch
        {
            "<" => Compare((a, b) => a < b),
            ">" => Compare((a, b) => a > b),
            "<=" => Compare((a, b) => a <= b),
            ">=" => Compare((a, b) => a >= b),
            "=" or "==" => Compare((a, b) => a == b),
            "!=" => Compare((a, b) => a != b),
            _ => left,
        };

        Func<FormulaContext, double?> Compare(Func<double, double, bool> test)
        {
            _next++;
            return Combine(left, ReadSum(), (a, b) => test(a, b) ? 1 : 0);
        }
    }

    private Func<FormulaContext, double?> ReadSum()
    {
        Func<FormulaContext, double?> left = ReadProduct();
        while (true)
        {
            if (Accept("+"))
            {
                left = Combine(left, ReadProduct(), (a, b) => a + b);
            }
            else if (Accept("-"))
            {
                left = Combine(left, ReadProduct(), (a, b) => a - b);
            }
            else
            {
                return left;
            }
        }
    }

    private Func<FormulaContext, double?> ReadProduct()
    {
        Func<FormulaContext, double?> left = ReadMinus();
        while (true)
        {
            if (Accept("*"))
            {
                left = Combine(left, ReadMinus(), (a, b) => a * b);
            }
            else if (Accept("/"))
            {
                left = Combine(left, ReadMinus(), (a, b) => a / b);
            }
            else
            {
                return left;
            }
        }
    }

    private Func<FormulaContext, double?> ReadMinus()
    {
        if (!Accept("-"))
        {
            return ReadPower();
        }

        Func<FormulaContext, double?> value = ReadMinus();
        return c => -value(c);
    }

    private Func<FormulaContext, double?> ReadPower()
    {
        Func<FormulaContext, double?> value = ReadValue();
        return Accept("^") ? Combine(value, ReadMinus(), Math.Pow) : value;
    }

    private Func<FormulaContext, double?> ReadValue()
    {
        if (Peek() is not string token)
        {
            throw new FormulaException("The formula stops too early.");
        }

        _next++;
        if (token == "(")
        {
            Func<FormulaContext, double?> inside = ReadOr();
            Expect(")");
            return inside;
        }

        if (char.IsAsciiDigit(token[0]) || token[0] == '.')
        {
            return double.TryParse(token, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number)
                ? _ => number
                : throw new FormulaException($"\"{token}\" is not a number.");
        }

        if (!IsName(token))
        {
            throw new FormulaException($"Didn't expect \"{token}\" here.");
        }

        return Accept("(") ? ReadFunction(token.ToLowerInvariant()) : ReadName(token);
    }

    private Func<FormulaContext, double?> ReadName(string name)
    {
        if (findName(name) is Func<FormulaContext, double?> own)
        {
            UsedNames[name] = UsedNames.GetValueOrDefault(name) || _leftDepth == 0;
            return own;
        }

        if (FormulaNames.Variables.FirstOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is not FormulaVariable variable)
        {
            throw new FormulaException(FormulaNames.Functions.FirstOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is FormulaFunction function
                ? $"\"{name}\" needs brackets, such as {function.Example}."
                : $"There is nothing called \"{name}\".");
        }

        if (variable.Scope == FormulaScope.PastMatch && _pastDepth == 0)
        {
            throw new FormulaException($"\"{name}\" is about one past match, so it only works inside average_last or total_last.");
        }

        if (_leftDepth == 0 && (variable.Scope == FormulaScope.Match || variable.Name == FormulaNames.SameOpponent))
        {
            UsesMatch = true;
        }

        return variable.Read;
    }

    // The opening bracket has been read already.
    private Func<FormulaContext, double?> ReadFunction(string name)
    {
        switch (name)
        {
            case "average_last" or "total_last":
            {
                Func<FormulaContext, double?> count = ReadOr();
                Expect(",", $"{name} needs two parts, such as {name}(5, points).");
                _pastDepth++;
                Func<FormulaContext, double?> value = ReadOr();
                _pastDepth--;
                Expect(")");
                return name == "average_last"
                    ? c => c.GetLast(count(c), value) is { Count: > 0 } values ? values.Average() : null
                    : c => c.GetLast(count(c), value)?.Sum();
            }

            case "average_left" or "total_left":
            {
                _leftDepth++;
                Func<FormulaContext, double?> value = ReadOr();
                _leftDepth--;
                Expect(")");
                return name == "average_left"
                    ? c => c.GetLeft(value) is { Count: > 0 } values ? values.Average() : null
                    : c => c.GetLeft(value).Sum();
            }
        }

        List<Func<FormulaContext, double?>> parts = [];
        if (!Accept(")"))
        {
            do
            {
                parts.Add(ReadOr());
            }
            while (Accept(","));
            Expect(")");
        }

        switch (name)
        {
            case "if":
                Need(2, 3);
                return c => IsTrue(parts[0](c)) ? parts[1](c) : parts.Count > 2 ? parts[2](c) : null;
            case "first":
                Need(1, int.MaxValue);
                return c => parts.Select(part => part(c)).FirstOrDefault(value => value is not null);
            case "has":
                Need(1, 1);
                return c => parts[0](c) is null ? 0 : 1;
            case "mix":
                Need(3, 3);
                return All(values => double.Lerp(values[0], values[1], values[2]));
            case "min":
                Need(1, int.MaxValue);
                return All(values => values.Min());
            case "max":
                Need(1, int.MaxValue);
                return All(values => values.Max());
            case "clamp":
                Need(3, 3);
                return All(values => Math.Max(values[1], Math.Min(values[2], values[0])));
            case "round":
                Need(1, 1);
                return All(values => Math.Round(values[0], MidpointRounding.AwayFromZero));
            case "abs":
                Need(1, 1);
                return All(values => Math.Abs(values[0]));
            case "sqrt":
                Need(1, 1);
                return All(values => Math.Sqrt(values[0]));
            case "past_season":
                Need(1, 1);
                return c => c.GetPastSeason(parts[0](c));
            case "past_seasons":
                Need(1, int.MaxValue);
                return c => c.GetPastSeasons(parts.Select(part => part(c)));
            default:
                throw new FormulaException($"There is no function called \"{name}\".");
        }

        void Need(int least, int most)
        {
            if (parts.Count < least || parts.Count > most)
            {
                string example = FormulaNames.Functions.First(function => function.Name == name).Example;
                throw new FormulaException($"{name} has the wrong number of parts. Example: {example}.");
            }
        }

        Func<FormulaContext, double?> All(Func<double[], double> work) => c =>
        {
            var values = new double[parts.Count];
            for (int i = 0; i < values.Length; i++)
            {
                if (parts[i](c) is not double value)
                {
                    return null;
                }

                values[i] = value;
            }

            return KeepFinite(work(values));
        };
    }

    private static Func<FormulaContext, double?> Combine(
        Func<FormulaContext, double?> left, Func<FormulaContext, double?> right, Func<double, double, double> work) =>
        c => left(c) is double a && right(c) is double b ? KeepFinite(work(a, b)) : null;

    // Dividing by zero gives infinity or "not a number". Both count as missing.
    private static double? KeepFinite(double value) => double.IsFinite(value) ? value : null;

    private static bool IsTrue(double? value) => value is not (null or 0);

    private string? Peek() => _next < _tokens.Count ? _tokens[_next] : null;

    private bool Accept(string token)
    {
        if (!string.Equals(Peek(), token, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        _next++;
        return true;
    }

    private void Expect(string token, string? message = null)
    {
        if (!Accept(token))
        {
            throw new FormulaException(message ?? (Peek() is string found
                ? $"Expected \"{token}\" before \"{found}\"."
                : $"A \"{token}\" is missing at the end."));
        }
    }

    private static bool IsNameCharacter(char character) => char.IsAsciiLetterOrDigit(character) || character == '_';

    // Cuts the text into numbers, names and signs.
    private static List<string> Split(string text)
    {
        List<string> tokens = [];
        int start = 0;
        while (start < text.Length)
        {
            char character = text[start];
            int end = start + 1;
            if (char.IsWhiteSpace(character))
            {
                start++;
                continue;
            }

            if (char.IsAsciiDigit(character) || character == '.')
            {
                while (end < text.Length && (char.IsAsciiDigit(text[end]) || text[end] == '.'))
                {
                    end++;
                }
            }
            else if (IsNameCharacter(character))
            {
                while (end < text.Length && IsNameCharacter(text[end]))
                {
                    end++;
                }
            }
            else if (character is '<' or '>' or '=' or '!' && end < text.Length && text[end] == '=')
            {
                end++;
            }

            tokens.Add(text[start..end]);
            start = end;
        }

        return tokens;
    }
}
