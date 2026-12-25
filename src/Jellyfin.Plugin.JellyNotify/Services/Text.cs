using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.JellyNotify.Services;

public static partial class Text
{
    /// <summary>Lower-case letters and digits only, without accents, for comparing titles.</summary>
    public static string Normalize(string? value)
    {
        var builder = new StringBuilder();
        foreach (var c in (value ?? string.Empty).Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString();
    }

    /// <summary>Splits "Title (2024)" into title and year.</summary>
    public static (string Title, int? Year) SplitYear(string? subject)
    {
        var text = (subject ?? string.Empty).Trim();
        var match = YearSuffix().Match(text);
        return match.Success
            ? (text[..match.Index].Trim(), int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
            : (text, null);
    }

    public static string Limit(string? value, int length)
    {
        var text = (value ?? string.Empty).Trim();
        if (text.Length <= length)
        {
            return text;
        }

        // Half an emoji is not valid text.
        return char.IsHighSurrogate(text[length - 1]) ? text[..(length - 1)] : text[..length];
    }

    [GeneratedRegex(@"\((19\d\d|20\d\d)\)$")]
    private static partial Regex YearSuffix();
}
