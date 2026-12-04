using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RiesgoFiscalApp.Models;

public sealed record RiskInterpretation
{
    [JsonPropertyName("sourceResult")]
    public required InterpretationSourceResult SourceResult { get; init; }
    [JsonPropertyName("summary")]
    public required string Summary { get; init; }
    [JsonPropertyName("variablesAnalysis")]
    public required IReadOnlyList<InterpretationVariable> VariablesAnalysis { get; init; }
    [JsonPropertyName("favorableAspects")]
    public required IReadOnlyList<string> FavorableAspects { get; init; }
    [JsonPropertyName("riskAspects")]
    public required IReadOnlyList<string> RiskAspects { get; init; }
    [JsonPropertyName("analystConsiderations")]
    public required IReadOnlyList<string> AnalystConsiderations { get; init; }

    // Metadata local: nunca aceptada como parte del contrato generado por OpenAI.
    [JsonIgnore] public Guid AssessmentId { get; init; }
    [JsonIgnore] public DateTimeOffset GeneratedAt { get; init; }
    [JsonIgnore] public string GenerationModel { get; init; } = string.Empty;
    [JsonIgnore] public string PromptVersion { get; init; } = string.Empty;
    [JsonIgnore] public bool HasFavorableAspects => FavorableAspects.Count > 0;
    [JsonIgnore] public bool HasRiskAspects => RiskAspects.Count > 0;
    [JsonIgnore] public bool HasNoFavorableAspects => !HasFavorableAspects;
    [JsonIgnore] public bool HasNoRiskAspects => !HasRiskAspects;

    public void Validate(RiskInterpretationRequest request)
    {
        request.Validate();
        if (SourceResult == null || !SourceResult.Matches(request))
            throw new InvalidDataException("La interpretación no corresponde al resultado ML original.");
        if (!ValidText(Summary, 1200) || VariablesAnalysis == null || VariablesAnalysis.Count != 4 ||
            VariablesAnalysis.Any(v => v == null || !InterpretationVariable.SupportedVariables.Contains(v.Variable) || !ValidText(v.Description, 600)) ||
            VariablesAnalysis.Select(v => v.Variable).Distinct().Count() != 4 ||
            !ValidList(FavorableAspects, false) || !ValidList(RiskAspects, false) || !ValidList(AnalystConsiderations, true))
            throw new InvalidDataException("La interpretación está incompleta o no cumple el contrato esperado.");
    }

    private static bool ValidText(string? text, int maximum) => !string.IsNullOrWhiteSpace(text) && text.Length <= maximum;
    private static bool ValidList(IReadOnlyList<string>? items, bool required) => items != null &&
        items.Count <= 3 && (!required || items.Count > 0) && items.All(item => ValidText(item, 600));

    public RiskInterpretation Freeze() => this with
    {
        VariablesAnalysis = Array.AsReadOnly(VariablesAnalysis.OrderBy(v =>
            Array.IndexOf(InterpretationVariable.SupportedVariables, v.Variable)).ToArray()),
        FavorableAspects = Array.AsReadOnly(FavorableAspects.ToArray()),
        RiskAspects = Array.AsReadOnly(RiskAspects.ToArray()),
        AnalystConsiderations = Array.AsReadOnly(AnalystConsiderations.ToArray())
    };
}

public sealed record InterpretationVariable
{
    internal static readonly string[] SupportedVariables =
    {
        "ageYears", "debtRatio", "latePayments30To59DaysLast24Months", "latePayments60To89DaysLast24Months"
    };
    [JsonPropertyName("variable")] public required string Variable { get; init; }
    [JsonPropertyName("description")] public required string Description { get; init; }
    [JsonIgnore] public string Label => Variable switch
    {
        "ageYears" => "Edad declarada",
        "debtRatio" => "Compromisos y gastos / ingreso bruto declarado",
        "latePayments30To59DaysLast24Months" => "Atrasos de 30–59 días — últimos 24 meses",
        "latePayments60To89DaysLast24Months" => "Atrasos de 60–89 días — últimos 24 meses",
        _ => "Variable no reconocida"
    };
}

public sealed record InterpretationSourceResult
{
    // JsonElement conserva la representación decimal completa para no ocultar alteraciones al redondear a double.
    [JsonPropertyName("defaultProbability")] public required JsonElement DefaultProbability { get; init; }
    [JsonPropertyName("riskLevel")] public required string RiskLevel { get; init; }
    [JsonPropertyName("predictionHorizonMonths")] public required JsonElement PredictionHorizonMonths { get; init; }
    [JsonPropertyName("targetEvent")] public required string TargetEvent { get; init; }
    [JsonPropertyName("modelVersion")] public required string ModelVersion { get; init; }

    public bool Matches(RiskInterpretationRequest request) =>
        SameNumber(DefaultProbability, JsonSerializer.Serialize(request.DefaultProbability)) &&
        SameNumber(PredictionHorizonMonths, JsonSerializer.Serialize(request.PredictionHorizonMonths)) &&
        RiskLevel == request.RiskLevel && TargetEvent == request.TargetEvent && ModelVersion == request.ModelVersion;

    private static bool SameNumber(JsonElement actual, string expected) => actual.ValueKind == JsonValueKind.Number &&
        NormalizeNumber(actual.GetRawText()) is { } left && NormalizeNumber(expected) is { } right && left == right;

    private static (BigInteger Coefficient, long Exponent)? NormalizeNumber(string raw)
    {
        // Comparación decimal exacta: 0.23 == 2.3e-1; 0.230000000000000001 != 0.23.
        // No se aplica epsilon, redondeo ni conversión a porcentaje.
        if (raw.Length > 128) return null;
        var exponentAt = raw.IndexOfAny(new[] { 'e', 'E' });
        var mantissa = exponentAt < 0 ? raw : raw[..exponentAt];
        long exponent = 0;
        if (exponentAt >= 0 && (!long.TryParse(raw[(exponentAt + 1)..], NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out exponent) || exponent is < -10000 or > 10000)) return null;
        var dot = mantissa.IndexOf('.');
        if (dot >= 0) exponent -= mantissa.Length - dot - 1;
        if (!BigInteger.TryParse(mantissa.Replace(".", ""), NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var coefficient)) return null;
        if (coefficient == 0) return (BigInteger.Zero, 0);
        while (coefficient % 10 == 0) { coefficient /= 10; exponent++; }
        return (coefficient, exponent);
    }
}
