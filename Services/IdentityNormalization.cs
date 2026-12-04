using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RiesgoFiscalApp.Services;

public enum NameComparison { Match, Different, Incomplete }

public static class IdentityNormalization
{
    public static string NormalizeName(string? name)
    {
        var decomposed = (name ?? string.Empty).ToUpperInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder();
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                // Ñ es una letra distinta: Peña y Pena no deben convertirse en coincidencia.
                if (character == '\u0303' && builder.Length > 0 && builder[^1] == 'N') builder[^1] = 'Ñ';
                continue;
            }
            builder.Append(character);
        }
        var text = builder.ToString();
        return string.Join(" ", Regex.Split(text, @"[^\p{L}]+").Where(t => t.Length > 0)
            .OrderBy(t => t, StringComparer.Ordinal));
    }

    public static NameComparison CompareNames(string? declared, string? extracted)
    {
        var left = NormalizeName(declared).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var right = NormalizeName(extracted).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Incomplete(string? raw, string[] words) => string.IsNullOrWhiteSpace(raw) || words.Length < 2 ||
            words.Any(w => w.Length == 1) || raw.Any(c => !char.IsLetter(c) && !char.IsWhiteSpace(c) &&
                c is not '.' and not ',' and not '-' and not '\'' and not '’');
        if (Incomplete(declared, left) || Incomplete(extracted, right)) return NameComparison.Incomplete;
        if (left.SequenceEqual(right)) return NameComparison.Match;
        // Un nombre parcial no demuestra contradicción. Se conservan las multiplicidades.
        bool Contains(string[] all, string[] some) => some.GroupBy(t => t).All(g => all.Count(t => t == g.Key) >= g.Count());
        return Contains(left, right) || Contains(right, left) ? NameComparison.Incomplete : NameComparison.Different;
    }

    private static bool TryDigits(string? raw, out string digits)
    {
        digits = string.Empty;
        if (string.IsNullOrWhiteSpace(raw) || raw.Any(c => !(c >= '0' && c <= '9') &&
            !char.IsWhiteSpace(c) && c != '.' && c != '-')) return false;
        digits = new string(raw.Where(c => c >= '0' && c <= '9').ToArray());
        return digits.Length > 0;
    }

    private static string FormatText(string? raw) => Regex.Replace(
        Regex.Replace((raw ?? string.Empty).Trim(), @"\s+", " "), @"\s*([.-])\s*", "$1");

    public static bool TryDni(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (!Regex.IsMatch(FormatText(raw), @"^(?:[0-9]{7,8}|[0-9]{1,2}(?:[. -][0-9]{3}){2})$") ||
            !TryDigits(raw, out var digits) || digits.All(c => c == '0')) return false;
        normalized = digits.PadLeft(8, '0');
        return true;
    }

    public static bool TryCuilDni(string? raw, out string dni)
    {
        dni = string.Empty;
        if (!Regex.IsMatch(FormatText(raw), @"^(?:[0-9]{11}|[0-9]{2}[. -](?:[0-9]{8}|[0-9]{2}\.[0-9]{3}\.[0-9]{3})[. -][0-9])$") ||
            !TryDigits(raw, out var digits) || digits.Length != 11 ||
            digits[..2] is not ("20" or "23" or "24" or "27")) return false;
        int[] weights = { 5, 4, 3, 2, 7, 6, 5, 4, 3, 2 };
        var sum = Enumerable.Range(0, 10).Sum(i => (digits[i] - '0') * weights[i]);
        var check = (11 - sum % 11) % 11;
        if (check == 10 || check != digits[10] - '0') return false;
        return TryDni(digits.Substring(2, 8), out dni);
    }
}
