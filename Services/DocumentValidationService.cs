using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using RiesgoFiscalApp.Models;

namespace RiesgoFiscalApp.Services;

public sealed class DocumentValidationService(IConfiguration? configuration = null, TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private static readonly CultureInfo DisplayCulture = CultureInfo.GetCultureInfo("es-AR");

    public DocumentValidationResult Validate(CreditApplication application)
    {
        var today = DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
        var findings = new List<DocumentValidationFinding>();
        DocumentValidationOptions options;
        try { options = DocumentValidationOptions.Read(configuration); }
        catch (ArgumentException ex)
        {
            return new DocumentValidationResult
            {
                ContextKey = $"{today:yyyy-MM-dd}:invalid",
                Findings = new[] { new DocumentValidationFinding("CONFIG_INVALID", "Configuración",
                    DocumentValidationSeverity.Pending, ex.Message + " Corregí la configuración y volvé a validar.", IsEssential: true) }
            };
        }
        var context = $"{today:yyyy-MM-dd}:{JsonSerializer.Serialize(options)}";
        // Copias de valores declarados y resultados inmutables; las reglas nunca escriben sobre ellos.
        var name = application.Solicitante.Nombre;
        var declaredDni = application.Solicitante.Dni;
        var income = application.Solicitante.IngresoBrutoMensualDeclarado;
        var age = application.Solicitante.Edad;
        var documents = application.Documents.ToArray();
        var processed = new List<(Document Document, FinancialData Data)>();

        void Add(string code, string field, DocumentValidationSeverity severity, string message,
            Document? document = null, string declared = "—", string extracted = "—", bool essential = false) =>
            findings.Add(new(code, field, severity, message, document?.Id,
                document == null ? "Solicitud" : string.IsNullOrWhiteSpace(document.FileName) ? "Recibo sin nombre" : document.FileName,
                declared, extracted, essential));

        if (documents.Length == 0)
            Add("DOCUMENT_REQUIRED", "Documentación", DocumentValidationSeverity.Pending,
                "Adjuntá y procesá al menos un recibo de sueldo PDF.", essential: true);

        foreach (var document in documents)
        {
            if (document.CreditApplicationId != application.Id || document.Tipo != "Recibo de sueldo")
            {
                Add("DOCUMENT_SCOPE", "Documentación", DocumentValidationSeverity.Pending,
                    "El documento no corresponde a esta solicitud o al tipo admitido. Quitalo y adjuntá el recibo correcto.", document, essential: true);
                continue;
            }
            if (!File.Exists(document.FilePath) || !string.Equals(Path.GetExtension(document.FilePath), ".pdf", StringComparison.OrdinalIgnoreCase))
            {
                Add("DOCUMENT_UNAVAILABLE", "Documentación", DocumentValidationSeverity.Pending,
                    "El PDF local no está disponible. Reemplazalo y procesá nuevamente.", document, essential: true);
                continue;
            }
            var data = document.FinancialData;
            if (document.ProcessingStatus != DocumentProcessingStatus.Processed || data == null)
            {
                Add("EXTRACTION_PENDING", "Extracción", DocumentValidationSeverity.Pending,
                    $"Procesamiento: {document.ProcessingStatusText}. Procesá, reintentá o reemplazá el recibo; no se confirmó ninguna contradicción.", document, essential: true);
                continue;
            }
            processed.Add((document, data));
            switch (IdentityNormalization.CompareNames(name, data.EmployeeFullName))
            {
                case NameComparison.Match:
                    Add("NAME_MATCH", "Nombre y apellido", DocumentValidationSeverity.Satisfactory,
                        "Coincide tras normalizar acentos, espacios y orden de las palabras.", document, name, data.EmployeeFullName!);
                    break;
                case NameComparison.Different:
                    Add("NAME_MISMATCH", "Nombre y apellido", DocumentValidationSeverity.Critical,
                        "Los nombres completos difieren. Corregí lo declarado o reemplazá el recibo si corresponde.", document, name, data.EmployeeFullName!);
                    break;
                default:
                    Add("NAME_PENDING", "Nombre y apellido", DocumentValidationSeverity.Pending,
                        "Nombre ausente, parcial o abreviado. Completá lo declarado o aportá un recibo con identidad legible; no se confirmó contradicción.",
                        document, name, data.EmployeeFullName ?? "No obtenido", true);
                    break;
            }

            var declaredValid = IdentityNormalization.TryDni(declaredDni, out var normalizedDeclared);
            var hasDni = data.EmployeeDni != null;
            var hasCuil = data.EmployeeCuil != null;
            var dniValid = IdentityNormalization.TryDni(data.EmployeeDni, out var extractedDni);
            var cuilValid = IdentityNormalization.TryCuilDni(data.EmployeeCuil, out var cuilDni);
            var identifiers = $"DNI: {data.EmployeeDni ?? "No obtenido"}; CUIL: {data.EmployeeCuil ?? "No obtenido"}";
            var invalidIdentifier = !declaredValid || (hasDni && !dniValid) || (hasCuil && !cuilValid);
            if (invalidIdentifier || (!dniValid && !cuilValid))
                Add("IDENTIFIER_PENDING", "DNI / CUIL", DocumentValidationSeverity.Pending,
                    "Identificador ausente o inválido (formato, prefijo personal o dígito verificador del CUIL). Revisá los datos o reemplazá el recibo; no cuenta como coincidencia.",
                    document, declaredDni, identifiers, true);

            // Un identificador inválido nunca participa en la comparación. Los válidos sí pueden contradecirse.
            if (dniValid && cuilValid && extractedDni != cuilDni)
                Add("DOCUMENT_IDENTIFIERS_CONFLICT", "DNI / CUIL", DocumentValidationSeverity.Critical,
                    "El DNI y el componente DNI del CUIL del trabajador se contradicen dentro del recibo.", document, declaredDni, identifiers);
            if (declaredValid && ((dniValid && normalizedDeclared != extractedDni) || (cuilValid && normalizedDeclared != cuilDni)))
                Add("IDENTIFIER_MISMATCH", "DNI / CUIL", DocumentValidationSeverity.Critical,
                    "El identificador documental válido corresponde a un DNI diferente del declarado.", document, declaredDni, identifiers);
            else if (!invalidIdentifier && (dniValid || cuilValid) && !(dniValid && cuilValid && extractedDni != cuilDni))
                Add("IDENTIFIER_MATCH", "DNI / CUIL", DocumentValidationSeverity.Satisfactory,
                    dniValid ? "DNI coincidente tras normalizar separadores." : "Coincide con el DNI derivado del CUIL válido del trabajador.", document, declaredDni, identifiers);

            if (data.GrossIncome == null)
                Add("GROSS_PENDING", "Ingreso bruto", DocumentValidationSeverity.Pending,
                    "Ingreso bruto no obtenido. Reprocesá o reemplazá el recibo.", document, extracted: "No obtenido");
            else if (data.GrossIncome <= 0)
                Add("GROSS_INVALID", "Ingreso bruto", DocumentValidationSeverity.Critical,
                    "El ingreso bruto del recibo debe ser positivo.", document, extracted: Amount(data.GrossIncome));
            if (data.NetIncome == null)
                Add("NET_PENDING", "Ingreso neto", DocumentValidationSeverity.Pending,
                    "No se obtuvo el neto; queda pendiente esta comprobación no esencial.", document, extracted: "No obtenido");
            else if (data.NetIncome < 0 || (data.GrossIncome > 0 && data.NetIncome > data.GrossIncome &&
                data.NetIncome.Value - data.GrossIncome.Value > options.IncomeRoundingToleranceAmount))
                Add("NET_INCONSISTENT", "Bruto / neto", DocumentValidationSeverity.Critical,
                    $"Neto negativo o superior al bruto. Tolerancia de redondeo: {Amount(options.IncomeRoundingToleranceAmount)} ARS.",
                    document, extracted: $"Bruto: {Amount(data.GrossIncome)}; neto: {Amount(data.NetIncome)}");
            else if (data.GrossIncome > 0)
                Add("NET_CONSISTENT", "Bruto / neto", DocumentValidationSeverity.Satisfactory,
                    "Ingreso neto coherente con el bruto.", document, extracted: $"Bruto: {Amount(data.GrossIncome)}; neto: {Amount(data.NetIncome)}");

            if (data.ReceiptDate is not { } date)
                Add("DATE_PENDING", "Fecha del recibo", DocumentValidationSeverity.Pending,
                    "Fecha no obtenida. No puede determinarse vigencia ni cuál es el recibo más reciente. Aportá un recibo con fecha inequívoca.", document, essential: true);
            else
            {
                var days = today.DayNumber - date.DayNumber;
                if (days < -options.FutureReceiptToleranceDays)
                    Add("DATE_FUTURE", "Fecha del recibo", DocumentValidationSeverity.Critical,
                        $"Fecha futura fuera de la tolerancia de {options.FutureReceiptToleranceDays} día(s). Revisá o reemplazá el recibo.", document, extracted: date.ToString("yyyy-MM-dd"));
                else if (days > options.MaxReceiptAgeDays)
                    Add("DATE_OLD", "Vigencia", DocumentValidationSeverity.Warning,
                        $"Recibo de hace {days} días; supera el máximo académico de {options.MaxReceiptAgeDays} días. Puede conservarse como antecedente si existe uno vigente.", document, extracted: date.ToString("yyyy-MM-dd"));
                else
                    Add("DATE_CURRENT", "Vigencia", DocumentValidationSeverity.Satisfactory,
                        $"Dentro del máximo académico de {options.MaxReceiptAgeDays} días.", document, extracted: date.ToString("yyyy-MM-dd"));
            }
            if (data.EmploymentSeniorityMonths is not { } seniority)
                Add("SENIORITY_MISSING", "Antigüedad laboral", DocumentValidationSeverity.Warning,
                    "Antigüedad no obtenida. No se inventa ni se exige un mínimo laboral.", document, extracted: "No obtenido");
            else if (seniority < 0 || (age is >= 18 and <= 120 && seniority > age.Value * 12))
                Add("SENIORITY_INVALID", "Antigüedad laboral", DocumentValidationSeverity.Critical,
                    "Antigüedad negativa o superior a la edad declarada en meses.", document, age?.ToString() ?? "No declarado", seniority.ToString());
            else
                Add("SENIORITY_PLAUSIBLE", "Antigüedad laboral", DocumentValidationSeverity.Satisfactory,
                    "Sin contradicción básica con la edad declarada; no verifica el vínculo laboral.", document, extracted: seniority.ToString());
            if (string.IsNullOrWhiteSpace(data.Employer))
                Add("EMPLOYER_MISSING", "Empleador", DocumentValidationSeverity.Pending,
                    "Empleador no obtenido; revisión no esencial pendiente.", document, extracted: "No obtenido");
        }

        Document? reference = null;
        var dated = processed.Where(p => p.Data.ReceiptDate != null).OrderByDescending(p => p.Data.ReceiptDate).ToArray();
        if (dated.Length > 0)
        {
            var latest = dated.Where(p => p.Data.ReceiptDate == dated[0].Data.ReceiptDate).ToArray();
            // Empates solo se resuelven automáticamente si todos los campos extraídos son equivalentes.
            string Signature(FinancialData d) => JsonSerializer.Serialize(new
            {
                Name = IdentityNormalization.NormalizeName(d.EmployeeFullName),
                Dni = IdentityNormalization.TryDni(d.EmployeeDni, out var dni) ? dni : d.EmployeeDni,
                Cuil = d.EmployeeCuil?.Replace("-", "").Replace(" ", "").Replace(".", ""),
                Employer = IdentityNormalization.NormalizeName(d.Employer), d.GrossIncome, d.NetIncome, d.EmploymentSeniorityMonths
            });
            if (latest.Select(p => Signature(p.Data)).Distinct().Count() > 1)
                Add("REFERENCE_AMBIGUOUS", "Recibo de referencia", DocumentValidationSeverity.Pending,
                    "Hay varios recibos con la fecha más reciente y datos diferentes. Revisá si son complementos o ajustes; quitá los que no correspondan y dejá el recibo mensual de referencia. No se suman ni promedian importes.", essential: true);
            else
            {
                var chosen = latest.OrderBy(p => p.Document.FileName, StringComparer.Ordinal).ThenBy(p => p.Document.Id).First();
                reference = chosen.Document;
                var data = chosen.Data;
                if (latest.Length > 1)
                    Add("REFERENCE_DUPLICATE", "Recibo de referencia", DocumentValidationSeverity.Warning,
                        "Hay recibos de igual fecha y datos equivalentes. Se utiliza uno solo, sin sumar importes.", reference);
                if (today.DayNumber - data.ReceiptDate!.Value.DayNumber > options.MaxReceiptAgeDays)
                    Add("REFERENCE_EXPIRED", "Recibo de referencia", DocumentValidationSeverity.Pending,
                        "Ningún recibo está vigente. Adjuntá y procesá un recibo actual.", reference, essential: true);
                if (data.GrossIncome is not > 0 || income is not > 0)
                    Add("INCOME_PENDING", "Comparación de ingresos", DocumentValidationSeverity.Pending,
                        "Se necesita un ingreso declarado y un bruto documental positivos para comparar.", reference, Amount(income), Amount(data.GrossIncome), true);
                else
                {
                    // Se divide antes de multiplicar para reducir overflow; nunca se redondea para decidir.
                    try
                    {
                        var difference = Math.Abs(income.Value - data.GrossIncome.Value) / data.GrossIncome.Value;
                        var matches = difference <= options.IncomeTolerancePercent / 100m;
                        var percent = difference <= decimal.MaxValue / 100m
                            ? (difference * 100m).ToString("0.####", DisplayCulture) + " %" : "fuera de rango";
                        Add(matches ? "INCOME_MATCH" : "INCOME_MISMATCH", "Comparación de ingresos",
                            matches ? DocumentValidationSeverity.Satisfactory : DocumentValidationSeverity.Critical,
                            $"Diferencia: {percent}; tolerancia: {options.IncomeTolerancePercent.ToString(DisplayCulture)} %. Se usa el recibo más reciente, sin reemplazar el ingreso declarado.",
                            reference, Amount(income), Amount(data.GrossIncome));
                    }
                    catch (OverflowException)
                    {
                        Add("INCOME_RANGE", "Comparación de ingresos", DocumentValidationSeverity.Pending,
                            "Importes fuera del rango de comparación. Revisá los datos.", reference, essential: true);
                    }
                }
            }
        }
        else
            Add("REFERENCE_MISSING", "Recibo de referencia", DocumentValidationSeverity.Pending,
                "No hay un recibo procesado con fecha identificable para utilizar como referencia.", essential: true);

        var employers = processed.Where(p => !string.IsNullOrWhiteSpace(p.Data.Employer))
            .Select(p => IdentityNormalization.NormalizeName(p.Data.Employer)).Distinct().ToArray();
        if (employers.Length > 1)
            Add("EMPLOYERS_DIFFER", "Empleador", DocumentValidationSeverity.Warning,
                "Se identifican distintos empleadores. Revisá si hubo cambio laboral; esta versión no consolida ingresos de múltiples empleos.");
        foreach (var group in dated.Where(p => !string.IsNullOrWhiteSpace(p.Data.Employer))
            .GroupBy(p => IdentityNormalization.NormalizeName(p.Data.Employer)))
        {
            var chronological = group.OrderBy(p => p.Data.ReceiptDate).ToArray();
            for (var i = 1; i < chronological.Length; i++)
            {
                var previous = chronological[i - 1];
                var current = chronological[i];
                if (previous.Data.GrossIncome != null && current.Data.GrossIncome != null && previous.Data.GrossIncome != current.Data.GrossIncome)
                    Add("HISTORIC_INCOME_CHANGE", "Ingresos históricos", DocumentValidationSeverity.Warning,
                        "El bruto cambió respecto de otro recibo del mismo empleador. Solo el más reciente se compara con el ingreso declarado.", current.Document);
                if (previous.Data.EmploymentSeniorityMonths is { } before && current.Data.EmploymentSeniorityMonths is { } after)
                {
                    var days = current.Data.ReceiptDate!.Value.DayNumber - previous.Data.ReceiptDate!.Value.DayNumber;
                    if (after < before || (long)after - before > days / 28 + 2)
                        Add("SENIORITY_EVOLUTION", "Antigüedad laboral", DocumentValidationSeverity.Warning,
                            "La antigüedad retrocede o aumenta más de lo esperable entre recibos del mismo empleador. Revisá el documento original.", current.Document);
                }
            }
        }
        return new DocumentValidationResult
        {
            ContextKey = context, ReferenceDocumentId = reference?.Id,
            ReferenceDocumentName = reference == null ? "Sin referencia inequívoca" : $"Referencia de ingresos: {reference.FileName}",
            Findings = Array.AsReadOnly(findings.ToArray())
        };
    }

    private static string Amount(decimal? amount) => amount?.ToString("N2", DisplayCulture) ?? "No obtenido";
}
