using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace RiesgoFiscalApp.Services;

// Parámetros académicos de consistencia; no son políticas de una entidad financiera.
public sealed record DocumentValidationOptions
{
    public decimal IncomeTolerancePercent { get; init; } = 5m;
    public int MaxReceiptAgeDays { get; init; } = 90;
    public int FutureReceiptToleranceDays { get; init; }
    public decimal IncomeRoundingToleranceAmount { get; init; } = 0.01m;

    public static DocumentValidationOptions Read(IConfiguration? configuration)
    {
        decimal ReadNumber(string key, decimal fallback)
        {
            var raw = configuration?[$"DocumentValidation:{key}"];
            if (raw == null) return fallback;
            if (!decimal.TryParse(raw, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture, out var value))
                throw new ArgumentException($"DocumentValidation:{key} debe ser un número válido.");
            return value;
        }
        int ReadDays(string key, int fallback)
        {
            var value = ReadNumber(key, fallback);
            if (value < 0 || value > 36500 || value != decimal.Truncate(value))
                throw new ArgumentException($"DocumentValidation:{key} debe ser un entero entre 0 y 36500.");
            return (int)value;
        }
        var tolerance = ReadNumber(nameof(IncomeTolerancePercent), 5m);
        var rounding = ReadNumber(nameof(IncomeRoundingToleranceAmount), 0.01m);
        if (tolerance < 0 || tolerance > 100 || rounding < 0 || rounding > 1)
            throw new ArgumentException("DocumentValidation: tolerancia porcentual entre 0 y 100; redondeo entre 0 y 1 ARS.");
        return new DocumentValidationOptions
        {
            IncomeTolerancePercent = tolerance,
            IncomeRoundingToleranceAmount = rounding,
            MaxReceiptAgeDays = ReadDays(nameof(MaxReceiptAgeDays), 90),
            FutureReceiptToleranceDays = ReadDays(nameof(FutureReceiptToleranceDays), 0)
        };
    }
}
