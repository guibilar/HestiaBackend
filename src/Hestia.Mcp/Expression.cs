using System.Globalization;
using ModelContextProtocol;

namespace Hestia.Mcp;

/// <summary>
/// Calculates an expression with decimal numbers, so 0.1 + 0.2 is 0.3: + - * / ^ and parentheses. It does not know
/// percent signs or thousands separators, because their meaning is not clear in an expression.
/// </summary>
public ref struct Expression
{
    private const int MaxLength = 1_000;
    private const int MaxDepth = 50;
    private const int MaxPower = 10_000;

    private readonly ReadOnlySpan<char> _text;
    private int _position;
    private int _depth;

    private Expression(ReadOnlySpan<char> text) => _text = text;

    public static decimal Calculate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLength)
        {
            throw new McpException($"expression must have 1 to {MaxLength} characters.");
        }
        try
        {
            var expression = new Expression(text);
            var value = expression.Sum();
            return expression.Next() is '\0' ? value : throw expression.Unexpected();
        }
        catch (DivideByZeroException)
        {
            throw new McpException("The expression divides by zero.");
        }
        catch (OverflowException)
        {
            throw new McpException("A number in this calculation is too large.");
        }
    }

    /// <summary><paramref name="value"/> to a whole power, without a conversion to binary numbers.</summary>
    public static decimal Power(decimal value, int exponent)
    {
        var result = 1m;
        for (var left = Math.Abs(exponent); left > 0; left >>= 1)
        {
            if ((left & 1) == 1)
            {
                result *= value;
            }
            if (left > 1)
            {
                value *= value;
            }
        }
        return exponent < 0 ? 1m / result : result;
    }

    private decimal Sum()
    {
        var value = Product();
        while (true)
        {
            if (Take('+'))
            {
                value += Product();
            }
            else if (Take('-'))
            {
                value -= Product();
            }
            else
            {
                return value;
            }
        }
    }

    private decimal Product()
    {
        var value = Signed();
        while (true)
        {
            if (Take('*'))
            {
                value *= Signed();
            }
            else if (Take('/'))
            {
                value /= Signed();
            }
            else
            {
                return value;
            }
        }
    }

    // As in mathematics: -2^2 is -4, and 2^3^2 is 2^9.
    private decimal Signed()
    {
        if (++_depth > MaxDepth)
        {
            throw new McpException("The expression has too many levels. Calculate it in parts.");
        }
        var value = Take('-') ? -Signed() : Take('+') ? Signed() : Raised();
        _depth--;
        return value;
    }

    private decimal Raised()
    {
        var value = Atom();
        if (!Take('^'))
        {
            return value;
        }
        var exponent = Signed();
        if (exponent == decimal.Truncate(exponent) && Math.Abs(exponent) <= MaxPower)
        {
            return Power(value, (int)exponent);
        }
        // A root, for example 1.05^(1/12): about 15 digits are exact.
        var root = Math.Pow((double)value, (double)exponent);
        return double.IsFinite(root) ? (decimal)root : throw new McpException("This power has no result.");
    }

    private decimal Atom()
    {
        if (Take('('))
        {
            var value = Sum();
            return Take(')') ? value : throw Unexpected();
        }
        Next();
        var start = _position;
        while (_position < _text.Length && (char.IsAsciiDigit(_text[_position]) || _text[_position] == '.'))
        {
            _position++;
        }
        return decimal.TryParse(_text[start.._position], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
            ? number
            : throw Unexpected();
    }

    /// <summary>The next character that is not a space; '\0' at the end.</summary>
    private char Next()
    {
        while (_position < _text.Length && char.IsWhiteSpace(_text[_position]))
        {
            _position++;
        }
        return _position < _text.Length ? _text[_position] : '\0';
    }

    private bool Take(char wanted)
    {
        if (Next() != wanted)
        {
            return false;
        }
        _position++;
        return true;
    }

    private McpException Unexpected() => new(
        $"The expression is not correct at character {_position + 1}. Use only numbers such as 1234.56, + - * / ^ and parentheses. "
        + "Write 5% as 0.05, and write no thousands separators.");
}
