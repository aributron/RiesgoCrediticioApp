using System.Text.Json.Serialization;

namespace RiesgoFiscalApp.Models;

public sealed class FinancialData
{
    [JsonPropertyName("employeeFullName")]
    public required string? EmployeeFullName { get; init; }
    [JsonPropertyName("employeeDni")]
    public required string? EmployeeDni { get; init; }
    [JsonPropertyName("employeeCuil")]
    public required string? EmployeeCuil { get; init; }
    [JsonPropertyName("employer")]
    public required string? Employer { get; init; }
    [JsonPropertyName("grossIncome")]
    public required decimal? GrossIncome { get; init; }
    [JsonPropertyName("netIncome")]
    public required decimal? NetIncome { get; init; }
    [JsonPropertyName("receiptDate")]
    public required DateOnly? ReceiptDate { get; init; }
    [JsonPropertyName("employmentSeniorityMonths")]
    public required int? EmploymentSeniorityMonths { get; init; }
    // Diagnóstico local del campo complementario, sin modificar el contrato enviado a OpenAI.
    [JsonIgnore]
    public string EmploymentSeniorityMessage { get; init; } = string.Empty;
    [JsonIgnore]
    public string EmploymentSeniorityDisplay => EmploymentSeniorityMonths?.ToString(System.Globalization.CultureInfo.InvariantCulture)
        ?? "Pendiente de revisión";
}

