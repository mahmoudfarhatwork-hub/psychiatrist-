using System.Globalization;
using System.Text;

namespace Clinic.Desktop;

/// <summary>
/// Parses user-entered monetary amounts with support for localized Arabic numerals
/// and separators as well as the invariant decimal point commonly used on keyboards.
/// </summary>
public static class LocalizedAmountParser
{
    public static bool TryParse(string? text, CultureInfo culture, out decimal amount)
    {
        ArgumentNullException.ThrowIfNull(culture);
        amount = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var input = text.Trim();
        var cultureDecimalSeparator = culture.NumberFormat.NumberDecimalSeparator;

        // Respect cultures whose decimal separator is not the invariant period.
        // Do not parse an invariant "." as a group separator in those cultures.
        if (!string.Equals(cultureDecimalSeparator, ".", StringComparison.Ordinal) &&
            input.Contains(cultureDecimalSeparator, StringComparison.Ordinal) &&
            decimal.TryParse(input, NumberStyles.Number, culture, out amount))
        {
            return IsValidAmount(amount);
        }

        var normalized = NormalizeArabicDigitsAndSeparators(input);
        if (!decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out amount))
        {
            amount = 0m;
            return false;
        }

        return IsValidAmount(amount);
    }

    private static bool IsValidAmount(decimal amount) =>
        amount > 0m && decimal.Round(amount, 2, MidpointRounding.AwayFromZero) == amount;

    private static string NormalizeArabicDigitsAndSeparators(string input)
    {
        var characters = input.ToCharArray();
        for (var index = 0; index < characters.Length; index++)
        {
            var character = characters[index];
            if (character is >= '\u0660' and <= '\u0669')
                characters[index] = (char)('0' + character - '\u0660');
            else if (character is >= '\u06F0' and <= '\u06F9')
                characters[index] = (char)('0' + character - '\u06F0');
            else if (character == '\u066B')
                characters[index] = '.';
            else if (character == '\u066C')
                characters[index] = ',';
        }

        return new string(characters);
    }
}
