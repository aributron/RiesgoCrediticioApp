using System.Globalization;
using System.Text.RegularExpressions;

namespace RiesgoFiscalApp.Services;

public static class EmploymentSeniorityService
{
    private const string Years = @"(?<years>\d+)\s*a[ñn]os?";
    private const string Months = @"(?<months>\d+)\s*mes(?:es)?";

    private const string TimeValue = @"[+\-]?\d+(?:[.,]\d+)?\s*(?:anos?|mes(?:es)?)";
    private const string TimeExpression = TimeValue + @"(?:\s*(?:\(\s*|/\s*|=\s*|y\s+|o\s+|,\s*|\s+)(?:" + TimeValue + @")\s*\)?)*";
    private static readonly string[] DateFormats = { "d/M/yyyy", "dd/MM/yyyy", "d-M-yyyy", "dd-MM-yyyy", "d.M.yyyy", "dd.MM.yyyy", "yyyy-MM-dd" };

    public static int? Resolve(string? explicitText, DateOnly? employmentStartDate, DateOnly? receiptDate, string documentText) =>
        ResolveDetailed(explicitText, employmentStartDate, receiptDate, documentText).Months;

    public static EmploymentSeniorityResolution ResolveDetailed(string? explicitText, DateOnly? employmentStartDate,
        DateOnly? receiptDate, string documentText)
    {
        var document = NormalizeWhitespace(documentText);
        // El contexto "antigüedad" identifica tiempo laboral, sin depender de los espacios entre etiquetas.
        // No se buscan cifras aisladas ni se usan los importes del concepto salarial.
        var pattern = @"antiguedad(?:\s*laboral)?\s*(?:[:=]|-(?=\s))?\s*\(?\s*(?<value>" + TimeExpression + @")";
        var candidates = Regex.Matches(document, pattern, RegexOptions.CultureInvariant);
        var values = new List<int>();
        foreach (Match candidate in candidates)
        {
            try
            {
                var value = ParseExplicit(candidate.Groups["value"].Value.Trim().TrimEnd('.', ',', ';'));
                if (value == null)
                    return Pending("La expresión documental de antigüedad es ambigua o tiene un formato no reconocido. Revisá el recibo.");
                values.Add(value.Value);
            }
            catch (DocumentExtractionException ex)
            {
                return new(null, EmploymentSeniorityStatus.Contradictory, ex.Message);
            }
        }
        if (values.Distinct().Count() > 1)
            return new(null, EmploymentSeniorityStatus.Contradictory,
                "El documento contiene valores explícitos de antigüedad distintos. No se utilizó el cálculo por fechas.");

        var quotedValue = ReadQuotedValue(explicitText);
        var unbackedQuote = explicitText != null && (quotedValue == null || !values.Contains(quotedValue.Value));
        if (values.Count > 0)
            return new(values[0], EmploymentSeniorityStatus.Explicit, unbackedQuote
                ? "El fragmento de OpenAI no coincide con la evidencia. Se utilizó la antigüedad explícita respaldada por el documento."
                : string.Empty);

        // Una cita no respaldada es un problema de extracción, no una contradicción del documento.
        var prefix = explicitText == null ? string.Empty : "El fragmento de antigüedad devuelto por OpenAI no tiene respaldo documental. ";
        if (employmentStartDate == null || receiptDate == null)
            return Pending(prefix + "Faltan fechas documentales inequívocas para calcular la antigüedad.");

        var startDates = ReadDocumentDates(document, @"(?:fecha\s*de\s*)?ingreso(?:\s*laboral)?");
        var receiptDates = ReadDocumentDates(document, @"(?:fecha\s*de\s*)?(?:emision(?:\s*y\s*pago)?|recibo)");
        if (startDates.Length > 1 || receiptDates.Length > 1)
            return new(null, EmploymentSeniorityStatus.Contradictory,
                prefix + "El documento presenta fechas de ingreso o emisión distintas. Revisá las fechas antes de resolver la antigüedad.");
        if (startDates.Length != 1 || receiptDates.Length != 1 ||
            startDates[0] != employmentStartDate.Value || receiptDates[0] != receiptDate.Value)
            return Pending(prefix + "Las fechas extraídas no pudieron verificarse de forma inequívoca con sus etiquetas de ingreso y emisión en el PDF.");
        if (receiptDate < employmentStartDate)
            return new(null, EmploymentSeniorityStatus.Contradictory,
                "La fecha documental de ingreso es posterior a la fecha de emisión del recibo.");

        var start = employmentStartDate.Value;
        var end = receiptDate.Value;
        var months = (end.Year - start.Year) * 12 + end.Month - start.Month;
        if (end.Day < start.Day) months--;
        return new(months, EmploymentSeniorityStatus.Calculated, explicitText == null ? string.Empty :
            prefix + "La antigüedad se calculó mediante las fechas documentales verificadas.");
    }

    private static EmploymentSeniorityResolution Pending(string message) => new(null, EmploymentSeniorityStatus.Pending, message);

    private static int? ReadQuotedValue(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 256) return null;
        var value = Regex.Replace(NormalizeWhitespace(text), @"^antiguedad(?:\s*laboral)?\s*[:=\-]?\s*", "").TrimEnd('.', ',', ';');
        try { return ParseExplicit(value); }
        catch (DocumentExtractionException) { return null; }
    }

    private static DateOnly[] ReadDocumentDates(string document, string label)
    {
        var datePattern = @"(?<date>(?:\d{4}-\d{1,2}-\d{1,2}|\d{1,2}[/.-]\d{1,2}[/.-]\d{4}))(?!\d)";
        var dates = new List<DateOnly>();
        foreach (Match match in Regex.Matches(document, label + @"\s*[:=\-]?\s*" + datePattern, RegexOptions.CultureInvariant))
            if (DateOnly.TryParseExact(match.Groups["date"].Value, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                dates.Add(date);
        return dates.Distinct().ToArray();
    }
    private static int? ParseExplicit(string value)
    {
        // Total explícito entre paréntesis, con componente opcional de años y meses.
        var yearExpression = Years + @"(?:\s+(?:y\s+)?(?<remainder>\d+)\s*mes(?:es)?)?";
        var totalExpression = @"(?<total>\d+)\s*mes(?:es)?";
        var redundant = Regex.Match(value, "^(?:" + yearExpression + @"\s*\(\s*" + totalExpression + @"\s*\)|" +
            totalExpression + @"\s*\(\s*" + yearExpression + @"\s*\))$", RegexOptions.IgnoreCase);
        if (redundant.Success)
        {
            var remainder = redundant.Groups["remainder"].Success ? Number(redundant.Groups["remainder"].Value) : 0;
            var total = Number(redundant.Groups["total"].Value);
            if (remainder >= 12 || (long)Number(redundant.Groups["years"].Value) * 12 + remainder != total)
                throw new DocumentExtractionException("La antigüedad explícita en años y meses es contradictoria. Revisá el recibo; no se sustituyó por un cálculo.");
            return total;
        }
        var combined = Regex.Match(value, "^" + Years + @"\s+(?:y\s+)?" + Months + "$", RegexOptions.IgnoreCase);
        if (combined.Success)
        {
            var remainder = Number(combined.Groups["months"].Value);
            if (remainder >= 12) throw new DocumentExtractionException("La antigüedad explícita tiene una combinación ambigua de años y meses. Revisá el recibo.");
            return Total(Number(combined.Groups["years"].Value), remainder);
        }
        var months = Regex.Match(value, "^" + Months + "$", RegexOptions.IgnoreCase);
        if (months.Success) return Number(months.Groups["months"].Value);
        var years = Regex.Match(value, "^" + Years + "$", RegexOptions.IgnoreCase);
        if (years.Success) return Total(Number(years.Groups["years"].Value), 0);
        // No utilizar las fechas para ocultar múltiples valores explícitos o importes negativos.
        if (Regex.Matches(value, @"-?\d+\s*(?:a[ñn]os?|mes(?:es)?)", RegexOptions.IgnoreCase).Count > 1 ||
            Regex.IsMatch(value, @"-\s*\d+\s*(?:a[ñn]os?|mes(?:es)?)", RegexOptions.IgnoreCase))
            throw new DocumentExtractionException("La antigüedad explícita contiene valores contradictorios o ambiguos. Revisá el recibo.");
        return null; // Texto no inequívoco: solo puede resolverse mediante las dos fechas documentales.
    }

    private static int Number(string value) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result)
        ? result : throw new DocumentExtractionException("La antigüedad explícita está fuera del rango admitido.");

    private static int Total(int years, int months)
    {
        var total = (long)years * 12 + months;
        return total <= int.MaxValue ? (int)total : throw new DocumentExtractionException("La antigüedad explícita está fuera del rango admitido.");
    }

    private static string NormalizeWhitespace(string value)
    {
        var decomposed = value.Normalize(System.Text.NormalizationForm.FormKD).ToLowerInvariant();
        var characters = decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) is not
            (UnicodeCategory.NonSpacingMark or UnicodeCategory.Format)).Select(c => c switch
            {
                '[' or '{' => '(', ']' or '}' => ')',
                '\u2010' or '\u2011' or '\u2012' or '\u2013' or '\u2014' or '\u2212' => '-',
                _ => c
            }).ToArray();
        return Regex.Replace(new string(characters), @"\s+", " ").Trim();
    }
}

public enum EmploymentSeniorityStatus { Explicit, Calculated, Pending, Contradictory }

public sealed record EmploymentSeniorityResolution(int? Months, EmploymentSeniorityStatus Status, string Message);
