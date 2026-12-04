namespace RiesgoFiscalApp.Models;

public sealed class DocumentValidationResult
{
    public IReadOnlyList<DocumentValidationFinding> Findings { get; init; } = Array.Empty<DocumentValidationFinding>();
    public Guid? ReferenceDocumentId { get; init; }
    public string ReferenceDocumentName { get; init; } = "Sin recibo de referencia";
    // Identifica fecha y configuración, sin datos personales.
    public string ContextKey { get; init; } = string.Empty;
    public bool CanEvaluate => ReferenceDocumentId != null && !Findings.Any(f => f.BlocksEvaluation);
    public string Summary => CanEvaluate
        ? "Comprobaciones esenciales completas. Documentación habilitada para evaluación ML."
        : $"Evaluación bloqueada: {Findings.Count(f => f.Severity == DocumentValidationSeverity.Critical)} inconsistencia(s) crítica(s), " +
          $"{Findings.Count(f => f.Severity == DocumentValidationSeverity.Pending && f.IsEssential)} comprobación(es) esencial(es) pendiente(s).";
}
