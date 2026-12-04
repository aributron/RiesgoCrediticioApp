namespace RiesgoFiscalApp.Models;

public sealed record DocumentValidationFinding(
    string Code,
    string Field,
    DocumentValidationSeverity Severity,
    string Message,
    Guid? DocumentId = null,
    string DocumentName = "Solicitud",
    string DeclaredValue = "—",
    string ExtractedValue = "—",
    bool IsEssential = false)
{
    public bool BlocksEvaluation => Severity == DocumentValidationSeverity.Critical ||
        (Severity == DocumentValidationSeverity.Pending && IsEssential);
    public string SeverityText => Severity switch
    {
        DocumentValidationSeverity.Satisfactory => "✓ Satisfactoria",
        DocumentValidationSeverity.Warning => "! Advertencia",
        DocumentValidationSeverity.Critical => "✕ Inconsistencia crítica",
        _ => "? Pendiente de validación"
    };
    public string AccentColor => Severity switch
    {
        DocumentValidationSeverity.Satisfactory => "#16803D",
        DocumentValidationSeverity.Warning => "#B7791F",
        DocumentValidationSeverity.Critical => "#DC2626",
        _ => "#3B82F6"
    };
    public string ValuesText => $"Declarado: {DeclaredValue} · Extraído: {ExtractedValue}";
}
