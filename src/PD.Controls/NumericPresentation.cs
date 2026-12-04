using System.Globalization;

namespace PD.Controls;

public enum NumericNotation { FullPrecision, SignificantDigits, FixedPoint, Scientific, Compact }

/// <summary>Formatting for a binary64 value. It does not participate in parsing or storage.</summary>
public sealed record NumericPresentation(NumericNotation Notation = NumericNotation.SignificantDigits,
    int Precision = 6, string Unit = "")
{
    public bool IsValid => Enum.IsDefined(Notation) && Precision is >= 0 and <= 17 &&
        (Notation is not (NumericNotation.SignificantDigits or NumericNotation.Compact) || Precision > 0) &&
        Unit is { Length: <= 64 } && !Unit.Any(char.IsControl);

    public string Format(double value, CultureInfo? culture = null)
    {
        if (!IsValid) { throw new InvalidOperationException("The numerical presentation is invalid."); }
        culture ??= CultureInfo.InvariantCulture;
        string text = Notation switch
        {
            NumericNotation.FullPrecision => value.ToString("R", culture),
            NumericNotation.FixedPoint => value.ToString($"F{Precision}", culture),
            NumericNotation.Scientific => value.ToString($"E{Precision}", culture),
            NumericNotation.Compact => Compact(value, culture),
            _ => value.ToString($"G{Precision}", culture)
        };
        return Unit.Length == 0 ? text : $"{text} {Unit}";
    }

    private string Compact(double value, CultureInfo culture)
    {
        double magnitude = Math.Abs(value);
        if (!double.IsFinite(value) || magnitude is < 1_000 or >= 1e15)
        {
            return value.ToString($"G{Precision}", culture);
        }
        ReadOnlySpan<char> suffixes = ['k', 'M', 'G', 'T'];
        int index = magnitude < 1e6 ? 0 : magnitude < 1e9 ? 1 : magnitude < 1e12 ? 2 : 3;
        var general = $"G{Precision}";
        double scaled = Rounded(index);
        if (Math.Abs(scaled) >= 1_000 && index < suffixes.Length - 1) { scaled = Rounded(++index); }
        return scaled.ToString("0.#################", culture) + suffixes[index];

        double Rounded(int unit)
        {
            double factor = unit switch { 0 => 1e3, 1 => 1e6, 2 => 1e9, _ => 1e12 };
            string digits = (value / factor).ToString(general, CultureInfo.InvariantCulture);
            return double.Parse(digits, CultureInfo.InvariantCulture);
        }
    }
}
