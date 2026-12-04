using System.Text.Json.Serialization;

namespace RiesgoFiscalApp.Models;

// Lista explícita de datos permitidos. Nunca serializar la solicitud o el solicitante completos.
public sealed record RiskInterpretationRequest
{
    [JsonPropertyName("ageYears")]
    public required int AgeYears { get; init; }
    [JsonPropertyName("debtRatio")]
    public required double DebtRatio { get; init; }
    [JsonPropertyName("latePayments30To59DaysLast24Months")]
    public required int LatePayments30To59DaysLast24Months { get; init; }
    [JsonPropertyName("latePayments60To89DaysLast24Months")]
    public required int LatePayments60To89DaysLast24Months { get; init; }
    [JsonPropertyName("defaultProbability")]
    public required double DefaultProbability { get; init; }
    [JsonPropertyName("riskLevel")]
    public required string RiskLevel { get; init; }
    [JsonPropertyName("predictionHorizonMonths")]
    public required int PredictionHorizonMonths { get; init; }
    [JsonPropertyName("targetEvent")]
    public required string TargetEvent { get; init; }
    [JsonPropertyName("modelVersion")]
    public required string ModelVersion { get; init; }

    public static RiskInterpretationRequest FromAssessment(RiskAssessment assessment) => new()
    {
        AgeYears = assessment.ModelInput.AgeYears,
        DebtRatio = assessment.ModelInput.DebtRatio,
        LatePayments30To59DaysLast24Months = assessment.ModelInput.LatePayments30To59DaysLast24Months,
        LatePayments60To89DaysLast24Months = assessment.ModelInput.LatePayments60To89DaysLast24Months,
        DefaultProbability = assessment.ProbabilidadMorosidadGrave,
        RiskLevel = assessment.NivelRiesgo,
        PredictionHorizonMonths = assessment.HorizonteMeses,
        TargetEvent = assessment.EventoObjetivo,
        ModelVersion = assessment.VersionModelo
    };

    public void Validate()
    {
        if (AgeYears is < 18 or > 120 || !double.IsFinite(DebtRatio) || DebtRatio < 0 ||
            LatePayments30To59DaysLast24Months is < 0 or > 24 ||
            LatePayments60To89DaysLast24Months is < 0 or > 24 ||
            !double.IsFinite(DefaultProbability) || DefaultProbability < 0 || DefaultProbability > 1 ||
            RiskLevel is not ("Bajo" or "Medio" or "Alto") ||
            PredictionHorizonMonths != CreditRiskResponse.ExpectedHorizonMonths ||
            TargetEvent != CreditRiskResponse.ExpectedTargetEvent || string.IsNullOrWhiteSpace(ModelVersion) ||
            ModelVersion.Length > 80 || ModelVersion.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '.' and not '-' and not '_'))
            throw new InvalidDataException("La evaluación no contiene datos válidos para interpretar.");
    }
}
