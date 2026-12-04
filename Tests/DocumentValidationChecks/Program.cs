using System.Text.Json;
using Microsoft.Extensions.Configuration;
using RiesgoFiscalApp.Models;
using RiesgoFiscalApp.Services;
using RiesgoFiscalApp.ViewModels;

var checks = 0;
void Check(bool condition, string label)
{
    checks++;
    if (!condition) throw new Exception("FALLÓ: " + label);
}
var today = new DateOnly(2026, 12, 3);
var clock = new TestClock(today);
IConfiguration Config(params (string Key, string? Value)[] entries) => new ConfigurationBuilder()
    .AddInMemoryCollection(entries.ToDictionary(e => "DocumentValidation:" + e.Key, e => e.Value)).Build();
DocumentValidationService Validator(IConfiguration? config = null) => new(config, clock);
FinancialData Data(string? name = "María Laura García", string? dni = "30.123.456", string? cuil = null,
    decimal? gross = 1200000m, decimal? net = 1000000m, DateOnly? date = null,
    int? seniority = 36, string? employer = "Empresa XYZ", bool missingDate = false) => new()
{
    EmployeeFullName = name, EmployeeDni = dni, EmployeeCuil = cuil,
    Employer = employer, GrossIncome = gross, NetIncome = net,
    ReceiptDate = missingDate ? null : date ?? today, EmploymentSeniorityMonths = seniority
};
CreditApplication Application(decimal? income = 1200000) => new()
{
    Solicitante = { Nombre = "María Laura García", Dni = "30123456", Edad = 35, IngresoBrutoMensualDeclarado = income }
};
var temporary = Path.Combine(Path.GetTempPath(), "DocumentValidationChecks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temporary);
var pdfPath = Path.Combine(temporary, "receipt.pdf");
File.WriteAllText(pdfPath, "Fixture local: el lector PDF real se prueba en DocumentProcessingChecks.");
Document Receipt(CreditApplication application, FinancialData? data, string fileName = "receipt.pdf")
{
    var document = new Document { CreditApplicationId = application.Id, FilePath = pdfPath, FileName = fileName };
    if (data != null) document.CompleteProcessing(data);
    application.Documents.Add(document);
    return document;
}
DocumentValidationResult Validate(FinancialData data, decimal? income = 1200000, IConfiguration? config = null)
{
    var app = Application(income);
    Receipt(app, data);
    return Validator(config).Validate(app);
}
bool Has(DocumentValidationResult result, string code, DocumentValidationSeverity? severity = null) =>
    result.Findings.Any(f => f.Code == code && (severity == null || f.Severity == severity));
// Genera identificadores sintéticos con checksum; no afirma existencia en registros externos.
string Cuil(string dni, string prefix = "20")
{
    var first = prefix + dni.PadLeft(8, '0');
    int[] weights = { 5, 4, 3, 2, 7, 6, 5, 4, 3, 2 };
    var digit = (11 - Enumerable.Range(0, 10).Sum(i => (first[i] - '0') * weights[i]) % 11) % 11;
    if (digit == 10 && prefix != "23") return Cuil(dni, "23");
    if (digit == 10) throw new Exception("Elegir otro prefijo para la fixture.");
    return prefix + "-" + dni.PadLeft(8, '0') + "-" + digit;
}
MainViewModel ViewModel(CountingRiskService risk, IConfiguration? config = null, IPdfTextExtractionService? pdf = null)
{
    var vm = new MainViewModel(pdf ?? new TestPdf(), new TestExtraction(Data()), risk, new RiskLevelService(), Validator(config))
    {
        IncomeInput = "1200000", AgeInput = "35", CommitmentsInput = "420000", Late30Input = "1",
        Late60Input = "0", AmountInput = "1500000", TermInput = "12"
    };
    vm.CurrentCustomer.Nombre = "María Laura García";
    vm.CurrentCustomer.Dni = "30.123.456";
    Receipt(vm.CurrentApplication, Data());
    return vm;
}
try
{
    var defaults = DocumentValidationOptions.Read(null);
    Check(defaults.IncomeTolerancePercent == 5 && defaults.MaxReceiptAgeDays == 90 &&
        defaults.FutureReceiptToleranceDays == 0, "Defaults académicos aprobados");
    foreach (var name in new[] { "MARIA LAURA GARCIA", "  García,  María   Laura ", "Laura García María" })
        Check(Validate(Data(name: name)).CanEvaluate, "Nombre normalizado: " + name);
    foreach (var name in new string?[] { null, "María García", "M. Laura García", "María", "", "María 123 García" })
    {
        var result = Validate(Data(name: name));
        Check(!result.CanEvaluate && Has(result, "NAME_PENDING", DocumentValidationSeverity.Pending), "Nombre incompleto no es contradicción");
        Check(!Has(result, "NAME_MISMATCH"), "No presenta nombre ausente/parcial como diferente");
    }
    Check(Has(Validate(Data(name: "Roberto Pérez")), "NAME_MISMATCH", DocumentValidationSeverity.Critical), "Nombre completo distinto es crítico");
    Check(IdentityNormalization.CompareNames("Ana Ana Pérez", "Ana Pérez") == NameComparison.Incomplete, "Conserva multiplicidad de palabras");
    Check(IdentityNormalization.CompareNames("María Peña", "Maria Pena") == NameComparison.Different, "Ñ se conserva como letra diferente");

    foreach (var dni in new[] { "30123456", "30.123.456", "30 123 456", "30-123-456" })
        Check(Validate(Data(dni: dni)).CanEvaluate, "Formato habitual DNI: " + dni);
    foreach (var dni in new string?[] { null, "", "00000000", "123456", "123456789", "30X123456", "３０１２３４５６", "30..123.456", "301-23-456" })
    {
        var result = Validate(Data(dni: dni));
        Check(!result.CanEvaluate && Has(result, "IDENTIFIER_PENDING"), "DNI ausente/inválido queda pendiente");
        Check(!Has(result, "IDENTIFIER_MATCH") && !Has(result, "IDENTIFIER_MISMATCH"), "DNI inválido no coincide ni contradice");
    }
    Check(Has(Validate(Data(dni: "32123456")), "IDENTIFIER_MISMATCH", DocumentValidationSeverity.Critical), "DNI diferente es crítico");
    var cuil = Cuil("30123456");
    foreach (var formatted in new[] { cuil, cuil.Replace("-", ""), cuil.Replace("-", " "), cuil.Replace("30123456", "30.123.456") })
        Check(Validate(Data(dni: null, cuil: formatted)).CanEvaluate, "CUIL válido y DNI derivado: " + formatted);
    var badCuil = cuil[..^1] + ((cuil[^1] - '0' + 1) % 10);
    foreach (var malformed in new[] { badCuil, "30-30123456-0", "20-30123456", "XX-30123456-0", cuil.Replace("-", "--") })
    {
        var result = Validate(Data(cuil: malformed)); // DNI bueno no oculta CUIL inválido.
        Check(!result.CanEvaluate && Has(result, "IDENTIFIER_PENDING") && !Has(result, "IDENTIFIER_MATCH"), "CUIL inválido no produce coincidencia verificada");
    }
    Check(Validate(Data(cuil: cuil)).CanEvaluate, "DNI y CUIL coherentes");
    Check(Has(Validate(Data(cuil: Cuil("32123456"))), "DOCUMENT_IDENTIFIERS_CONFLICT"), "Contradicción interna DNI/CUIL");
    var seven = Application();
    seven.Solicitante.Dni = "1.234.567";
    Receipt(seven, Data(dni: null, cuil: Cuil("01234567")));
    Check(Validator().Validate(seven).CanEvaluate, "DNI de siete dígitos comparable con componente CUIL de ocho");

    foreach (var declared in new[] { 1140000m, 1200000m, 1260000m })
        Check(Validate(Data(), declared).CanEvaluate, "Dentro del 5 %, incluidos límites");
    foreach (var declared in new[] { 1139999.99m, 1260000.01m })
        Check(Has(Validate(Data(), declared), "INCOME_MISMATCH", DocumentValidationSeverity.Critical), "Fuera del 5 % es crítico");
    Check(Validate(Data(), 1300000, Config(("IncomeTolerancePercent", "10"))).CanEvaluate, "Tolerancia configurable");
    Check(!Validate(Data(), 1200000.01m, Config(("IncomeTolerancePercent", "0"))).CanEvaluate, "Tolerancia cero exige igualdad");
    foreach (var income in new decimal?[] { null, 0, -1 })
        Check(Has(Validate(Data(), income), "INCOME_PENDING"), "Ingreso declarado no comparable queda pendiente");
    var missingGross = Validate(Data(gross: null));
    Check(!missingGross.CanEvaluate && Has(missingGross, "INCOME_PENDING") && !Has(missingGross, "INCOME_MISMATCH"), "Bruto no obtenido no es contradicción");
    foreach (var gross in new[] { 0m, -1m })
        Check(Has(Validate(Data(gross: gross)), "GROSS_INVALID", DocumentValidationSeverity.Critical), "Bruto no positivo es crítico");
    Check(Has(Validate(Data(net: -1)), "NET_INCONSISTENT"), "Neto negativo");
    Check(Has(Validate(Data(net: 1200000.02m)), "NET_INCONSISTENT"), "Neto sobre bruto fuera de redondeo");
    Check(Validate(Data(net: 1200000.01m)).CanEvaluate, "Redondeo de un centavo admitido");
    Check(Validate(Data(net: 0)).CanEvaluate, "Neto cero no se inventa ni descarta");
    Check(Validate(Data(net: null, employer: null, seniority: null)).CanEvaluate, "Ausencias no esenciales no bloquean");
    Check(Has(Validate(Data(gross: 0.0000000000000000000000000001m), decimal.MaxValue), "INCOME_RANGE"), "Overflow de comparación controlado");

    Check(Validate(Data(date: today.AddDays(-90))).CanEvaluate, "Recibo de exactamente 90 días vigente");
    var expired = Validate(Data(date: today.AddDays(-91)));
    Check(!expired.CanEvaluate && Has(expired, "DATE_OLD", DocumentValidationSeverity.Warning) &&
        Has(expired, "REFERENCE_EXPIRED", DocumentValidationSeverity.Pending), "Vencido: advertencia y falta de referencia vigente");
    Check(Has(Validate(Data(date: today.AddDays(1))), "DATE_FUTURE", DocumentValidationSeverity.Critical), "Fecha futura con tolerancia cero");
    Check(Validate(Data(date: today.AddDays(1)), config: Config(("FutureReceiptToleranceDays", "1"))).CanEvaluate, "Tolerancia de fecha futura configurable");
    Check(!Validate(Data(date: today.AddDays(-1)), config: Config(("MaxReceiptAgeDays", "0"))).CanEvaluate, "Vigencia configurable");
    Check(Has(Validate(Data(missingDate: true)), "DATE_PENDING") && !Validate(Data(missingDate: true)).CanEvaluate, "Fecha ausente impide ordenar y verificar vigencia");
    Check(Has(Validate(Data(seniority: 421)), "SENIORITY_INVALID"), "Antigüedad mayor que edad en meses");
    Check(Has(Validate(Data(seniority: -1)), "SENIORITY_INVALID"), "Antigüedad negativa");
    Check(Validate(Data(seniority: 0)).CanEvaluate, "No impone mínimo laboral");

    var multi = Application();
    Receipt(multi, Data(date: today.AddDays(-100), gross: 900000, net: 750000, seniority: 33), "old.pdf");
    var newest = Receipt(multi, Data(), "new.pdf");
    var resultMulti = Validator().Validate(multi);
    Check(resultMulti.CanEvaluate && resultMulti.ReferenceDocumentId == newest.Id, "Más reciente referencia; histórico vencido no bloquea");
    Check(Has(resultMulti, "HISTORIC_INCOME_CHANGE") && Has(resultMulti, "DATE_OLD"), "Variaciones históricas y vigencia visibles");
    multi.Solicitante.IngresoBrutoMensualDeclarado = 900000;
    Check(Has(Validator().Validate(multi), "INCOME_MISMATCH"), "No elige recibo histórico que mejor coincide");
    multi.Solicitante.IngresoBrutoMensualDeclarado = 1200000;
    multi.Documents[0].CompleteProcessing(Data(dni: "32123456", date: today.AddDays(-100)));
    Check(!Validator().Validate(multi).CanEvaluate, "Identidad contradictoria en histórico bloquea");
    multi.Documents[0].CompleteProcessing(Data(dni: null, date: today.AddDays(-100)));
    Check(!Validator().Validate(multi).CanEvaluate, "Identidad esencial ausente en histórico bloquea");
    multi.Documents[0].CompleteProcessing(Data(missingDate: true));
    Check(!Validator().Validate(multi).CanEvaluate, "Fecha ausente en otro recibo impide referencia inequívoca");
    multi.Documents[0].CompleteProcessing(Data(gross: 1300000));
    var ambiguous = Validator().Validate(multi);
    Check(!ambiguous.CanEvaluate && ambiguous.ReferenceDocumentId == null && Has(ambiguous, "REFERENCE_AMBIGUOUS"), "Empate contradictorio bloquea sin sumar");
    Check(ambiguous.Findings.Single(f => f.Code == "REFERENCE_AMBIGUOUS").Message.Contains("quitá"), "Ambigüedad indica cómo resolver");
    multi.Documents[0].CompleteProcessing(Data());
    Check(Validator().Validate(multi).CanEvaluate && Has(Validator().Validate(multi), "REFERENCE_DUPLICATE"), "Duplicados equivalentes sin doble conteo");
    multi.Documents[0].CompleteProcessing(Data(date: today.AddDays(-30), employer: "Otra empresa"));
    Check(Validator().Validate(multi).CanEvaluate && Has(Validator().Validate(multi), "EMPLOYERS_DIFFER"), "Diferente empleador advierte");
    multi.Documents[0].CompleteProcessing(Data(date: today.AddDays(-30), seniority: 50));
    Check(Has(Validator().Validate(multi), "SENIORITY_EVOLUTION"), "Retroceso de antigüedad advierte");
    multi.Documents[0].CompleteProcessing(Data(date: today.AddDays(-30), seniority: 1));
    Check(Has(Validator().Validate(multi), "SENIORITY_EVOLUTION"), "Salto de antigüedad advierte");

    var empty = Application();
    Check(!Validator().Validate(empty).CanEvaluate, "Sin documentos bloquea");
    var pending = Receipt(empty, null);
    foreach (var status in new[] { DocumentProcessingStatus.Pending, DocumentProcessingStatus.Processing,
        DocumentProcessingStatus.Error, DocumentProcessingStatus.NoText })
    {
        if (status == DocumentProcessingStatus.Processing) pending.BeginProcessing();
        else if (status != DocumentProcessingStatus.Pending) pending.FailProcessing(status, "Prueba");
        Check(Has(Validator().Validate(empty), "EXTRACTION_PENDING") && !Validator().Validate(empty).CanEvaluate, "Procesamiento no completo bloquea: " + status);
    }
    empty.Documents.Clear();
    empty.Documents.Add(new Document { CreditApplicationId = Guid.NewGuid(), FilePath = pdfPath });
    Check(Has(Validator().Validate(empty), "DOCUMENT_SCOPE"), "No valida documento ajeno");
    empty.Documents.Clear();
    empty.Documents.Add(new Document { CreditApplicationId = empty.Id, FilePath = pdfPath + ".missing" });
    Check(Has(Validator().Validate(empty), "DOCUMENT_UNAVAILABLE"), "PDF ausente queda pendiente");
    foreach (var (key, value) in new[]
    {
        ("IncomeTolerancePercent", "NaN"), ("IncomeTolerancePercent", "-1"), ("IncomeTolerancePercent", "101"),
        ("MaxReceiptAgeDays", "1.5"), ("MaxReceiptAgeDays", "-1"), ("MaxReceiptAgeDays", "36501"),
        ("FutureReceiptToleranceDays", "abc"), ("IncomeRoundingToleranceAmount", "-1"), ("IncomeRoundingToleranceAmount", "2")
    })
    {
        var invalid = Validate(Data(), config: Config((key, value)));
        Check(!invalid.CanEvaluate && Has(invalid, "CONFIG_INVALID", DocumentValidationSeverity.Pending), "Configuración inválida bloquea: " + key);
    }

    var risk = new CountingRiskService();
    var vm = ViewModel(risk);
    Check(vm.EvaluateCommand.CanExecute(null), "Formulario e identidad con DNI puntuado habilitan");
    await vm.EvaluateRiskAsync();
    Check(vm.HasAssessment && risk.Calls == 1 && risk.LastInput!.DebtRatio == 0.35, "ML usa datos declarados validados");
    var initialIncome = vm.IncomeInput;
    vm.Documents[0].CompleteProcessing(Data(gross: 1250000)); // Dentro de tolerancia; NO sobrescribir.
    Check(!vm.HasAssessment && vm.IncomeInput == initialIncome && vm.CurrentCustomer.IngresoBrutoMensualDeclarado == 1200000,
        "Cambio de extracción invalida sin sobrescribir");
    await vm.EvaluateRiskAsync();
    Check(risk.LastInput!.DebtRatio == 0.35, "Ingreso extraído distinto dentro de tolerancia no alimenta ML");
    vm.CurrentCustomer.Nombre = "Otro Solicitante";
    var prior = risk.Calls;
    Check(!vm.HasAssessment && !vm.EvaluateCommand.CanExecute(null), "Nombre distinto bloquea interfaz");
    await vm.EvaluateRiskAsync();
    Check(risk.Calls == prior && !vm.HasAssessment, "Invocación directa no elude bloqueo crítico");
    vm.CurrentCustomer.Nombre = "María Laura García";
    Check(vm.EvaluateCommand.CanExecute(null), "Corrección vuelve a habilitar");
    await vm.EvaluateRiskAsync();
    vm.Documents[0].BeginProcessing();
    Check(!vm.HasAssessment && !vm.EvaluateCommand.CanExecute(null), "Reprocesamiento invalida de inmediato");
    prior = risk.Calls;
    await vm.EvaluateRiskAsync();
    Check(risk.Calls == prior, "Pendiente esencial bloquea lógica");
    vm.Documents[0].CompleteProcessing(Data());
    await vm.EvaluateRiskAsync();
    var removed = vm.Documents[0];
    vm.Documents.Remove(removed);
    Check(!vm.HasAssessment && !vm.EvaluateCommand.CanExecute(null), "Eliminar documento invalida y bloquea");
    Receipt(vm.CurrentApplication, Data());
    await vm.EvaluateRiskAsync();
    removed.BeginProcessing();
    Check(vm.HasAssessment, "Documento eliminado ya no tiene suscripciones activas");
    vm.Documents.Clear();
    Check(!vm.HasAssessment, "Reset de colección invalida");

    foreach (var incorrect in new[] { Data(name: "Otro Solicitante"), Data(dni: "32123456"),
        Data(name: null), Data(dni: null), Data(gross: null), Data(missingDate: true), Data(date: today.AddDays(-91)), Data(cuil: badCuil) })
    {
        var blockedRisk = new CountingRiskService();
        var blockedVm = ViewModel(blockedRisk);
        blockedVm.Documents[0].CompleteProcessing(incorrect);
        await blockedVm.EvaluateRiskAsync();
        Check(blockedRisk.Calls == 0 && !blockedVm.EvaluateCommand.CanExecute(null), "Comprobación documental bloquea antes de red");
    }

    var waiting = new TaskCompletionSource<CreditRiskResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
    var delayedRisk = new CountingRiskService(waiting.Task);
    var delayedVm = ViewModel(delayedRisk);
    var operation = delayedVm.EvaluateRiskAsync();
    delayedVm.Documents[0].BeginProcessing();
    Check(delayedRisk.Token.IsCancellationRequested, "Cambio documental cancela predicción en curso");
    waiting.SetResult(CountingRiskService.Response());
    await operation;
    Check(!delayedVm.HasAssessment && !delayedVm.IsBusy, "Descarta predicción de extracción anterior aunque ignore cancelación");

    var waitingPdf = new WaitingPdf();
    var processingVm = ViewModel(new CountingRiskService(), pdf: waitingPdf);
    await processingVm.EvaluateRiskAsync();
    var processing = processingVm.ProcessDocumentAsync(processingVm.Documents[0]);
    Check(!processingVm.HasAssessment && processingVm.IsBusy, "Inicio real de reprocesamiento invalida resultado");
    processingVm.IncomeInput = "1600000";
    waitingPdf.Completion.SetResult("Texto sintético");
    await processing;
    Check(!processingVm.EvaluateCommand.CanExecute(null) && Has(processingVm.DocumentValidation, "INCOME_MISMATCH"),
        "Extracción terminada compara con datos declarados actuales");

    var mutableConfig = Config();
    var configuredVm = ViewModel(new CountingRiskService(), mutableConfig);
    await configuredVm.EvaluateRiskAsync();
    mutableConfig["DocumentValidation:IncomeTolerancePercent"] = "10";
    configuredVm.ValidateDocumentation();
    Check(!configuredVm.HasAssessment && configuredVm.DocumentValidation.CanEvaluate, "Cambio de parámetros invalida resultado previo");
    mutableConfig["DocumentValidation:IncomeTolerancePercent"] = "invalid";
    await configuredVm.EvaluateRiskAsync();
    Check(!configuredVm.HasAssessment && !configuredVm.EvaluateCommand.CanExecute(null), "Configuración inválida no elude bloqueo");

    var datedVm = ViewModel(new CountingRiskService());
    datedVm.Documents[0].CompleteProcessing(Data(date: today.AddDays(-90)));
    await datedVm.EvaluateRiskAsync();
    Check(datedVm.HasAssessment, "Resultado vigente en día límite");
    clock.Today = today.AddDays(1);
    datedVm.ValidateDocumentation();
    Check(!datedVm.HasAssessment && !datedVm.EvaluateCommand.CanExecute(null), "Cambio de día vence documentación e invalida");
    clock.Today = today;

    var clockWaiting = new TaskCompletionSource<CreditRiskResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
    var midnightVm = ViewModel(new CountingRiskService(clockWaiting.Task));
    midnightVm.Documents[0].CompleteProcessing(Data(date: today.AddDays(-90)));
    var midnightOperation = midnightVm.EvaluateRiskAsync();
    clock.Today = today.AddDays(1); // Sin evento UI; EvaluateRiskAsync vuelve a verificar al recibir.
    clockWaiting.SetResult(CountingRiskService.Response());
    await midnightOperation;
    Check(!midnightVm.HasAssessment, "No publica predicción si la documentación venció durante la consulta");
    clock.Today = today;

    var configWaiting = new TaskCompletionSource<CreditRiskResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
    var pendingConfig = Config();
    var configVm = ViewModel(new CountingRiskService(configWaiting.Task), pendingConfig);
    var configOperation = configVm.EvaluateRiskAsync();
    pendingConfig["DocumentValidation:IncomeTolerancePercent"] = "10";
    configWaiting.SetResult(CountingRiskService.Response());
    await configOperation;
    Check(!configVm.HasAssessment, "No publica resultado calculado bajo parámetros documentales anteriores");

    var replacementVm = ViewModel(new CountingRiskService());
    var previousDocument = replacementVm.Documents[0];
    replacementVm.Documents[0].CompleteProcessing(Data(dni: "32123456"));
    Check(!replacementVm.EvaluateCommand.CanExecute(null), "Documento incorrecto bloquea antes de reemplazar");
    replacementVm.Documents.Remove(previousDocument);
    Receipt(replacementVm.CurrentApplication, Data(), "replacement.pdf");
    await replacementVm.EvaluateRiskAsync();
    Check(replacementVm.HasAssessment, "Reemplazar documento por uno coherente habilita evaluación");
    Check(replacementVm.Documents[0].ValidationFindings.Count > 0, "Hallazgos asociados también a cada documento");

    var pendingIdentity = ViewModel(new CountingRiskService());
    pendingIdentity.Documents[0].CompleteProcessing(Data(dni: null));
    var identityRisk = pendingIdentity.DocumentValidation.Findings.Single(f => f.Code == "IDENTIFIER_PENDING");
    Check(identityRisk.Severity == DocumentValidationSeverity.Pending && identityRisk.BlocksEvaluation &&
        pendingIdentity.DocumentValidation.Findings.All(f => f.Severity != DocumentValidationSeverity.Critical),
        "Identidad ausente bloquea por pendiente esencial, sin contradicción confirmada");

    // La disponibilidad local se comprueba también inmediatamente antes de enviar.
    var fileRisk = new CountingRiskService();
    var fileVm = ViewModel(fileRisk);
    File.Delete(pdfPath);
    await fileVm.EvaluateRiskAsync();
    Check(fileRisk.Calls == 0 && Has(fileVm.DocumentValidation, "DOCUMENT_UNAVAILABLE"), "PDF eliminado externamente no llega a ML");
    File.WriteAllText(pdfPath, "Fixture restaurada por la propia prueba.");

    var immutableApp = Application();
    var immutableData = Data();
    var immutableDocument = Receipt(immutableApp, immutableData);
    var before = JsonSerializer.Serialize(immutableApp.Solicitante);
    var extractedBefore = JsonSerializer.Serialize(immutableData);
    var validation = Validator().Validate(immutableApp);
    Check(before == JsonSerializer.Serialize(immutableApp.Solicitante) && extractedBefore == JsonSerializer.Serialize(immutableData), "Reglas no modifican datos de entrada");
    Check(immutableDocument.ReviewStatus == "Pendiente de revisión", "Validación automática no aprueba revisión humana");
    Check(validation.Findings.All(f => !string.IsNullOrWhiteSpace(f.Code) && !string.IsNullOrWhiteSpace(f.SeverityText)), "Hallazgos estructurados y categorías visibles");
    Console.WriteLine($"{checks} comprobaciones de validación documental satisfactorias. Sin llamadas a OpenAI ni Python.");
}
finally
{
    File.Delete(pdfPath);
    Directory.Delete(temporary);
}

sealed class TestClock(DateOnly today) : TimeProvider
{
    public DateOnly Today { get; set; } = today;
    public override DateTimeOffset GetUtcNow() => new(Today.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}
sealed class TestPdf : IPdfTextExtractionService
{
    public Task<string> ExtractTextAsync(string filePath, CancellationToken cancellationToken = default) => Task.FromResult("Texto sintético");
}
sealed class WaitingPdf : IPdfTextExtractionService
{
    public TaskCompletionSource<string> Completion { get; } = new();
    public Task<string> ExtractTextAsync(string filePath, CancellationToken cancellationToken = default) => Completion.Task;
}
sealed class TestExtraction(FinancialData data) : IDocumentExtractionService
{
    public Task<FinancialData> ExtractAsync(string receiptText, CancellationToken cancellationToken = default) => Task.FromResult(data);
}
sealed class CountingRiskService(Task<CreditRiskResponse>? waiting = null) : ICreditRiskService
{
    public int Calls { get; private set; }
    public CreditRiskRequest? LastInput { get; private set; }
    public CancellationToken Token { get; private set; }
    public static CreditRiskResponse Response() => new()
    {
        DefaultProbability = 0.1164822345899684, ModelVersion = "test-model",
        PredictionHorizonMonths = 24, TargetEvent = CreditRiskResponse.ExpectedTargetEvent
    };
    public Task<CreditRiskResponse> PredictAsync(CreditRiskRequest request, CancellationToken cancellationToken = default)
    {
        Calls++; LastInput = request; Token = cancellationToken;
        return waiting ?? Task.FromResult(Response());
    }
}
