using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using RiesgoFiscalApp.Models;
using RiesgoFiscalApp.Services;
using RiesgoFiscalApp.ViewModels;
using UglyToad.PdfPig.Writer;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;

var checks = 0;
void Check(bool condition, string label)
{
    checks++;
    if (!condition) throw new Exception("FALLÓ: " + label);
}
async Task Fails<T>(Func<Task> action, string label) where T : Exception
{
    try { await action(); }
    catch (T) { Check(true, label); return; }
    throw new Exception("FALLÓ: " + label);
}
const string validJson = """
    {"employeeFullName":"María García","employeeDni":"30.123.456","employeeCuil":null,"employer":"Empresa XYZ","grossIncome":1450000,"netIncome":1180000,"receiptDate":"2026-09-30","employmentSeniorityText":"36 meses","employmentStartDate":null}
    """;
const string nullJson = """
    {"employeeFullName":null,"employeeDni":null,"employeeCuil":null,"employer":null,"grossIncome":null,"netIncome":null,"receiptDate":null,"employmentSeniorityText":null,"employmentStartDate":null}
    """;
string Envelope(string content, string finish = "stop", string? refusal = null) =>
    JsonSerializer.Serialize(new { choices = new[] { new { finish_reason = finish, message = new { content, refusal } } } });
var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
{
    ["AiConfig:OpenAIApiKey"] = "test-key-not-real",
    ["AiConfig:DocumentExtractionModel"] = "gpt-4o",
    ["AiConfig:DocumentExtractionTimeoutSeconds"] = "1"
}).Build();
var previousKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
Environment.SetEnvironmentVariable("OPENAI_API_KEY", null);
var temp = Path.Combine(Path.GetTempPath(), "DocumentProcessingChecks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
try
{
    foreach (var (literal, expected) in new[] { ("72 meses", 72), ("6 años", 72), ("6 años (72 meses)", 72),
        ("6 años y 2 meses", 74), ("6 años 2 meses (74 meses)", 74), ("72 meses (6 años)", 72),
        ("74 meses (6 años y 2 meses)", 74), ("0 meses", 0), ("Antigüedad: 72 meses.", 72) })
    {
        var result = EmploymentSeniorityService.ResolveDetailed(literal, new DateOnly(2020,8,1), new DateOnly(2026,9,30), "Antigüedad laboral" + literal + "Categoría");
        Check(result.Months == expected && result.Status == EmploymentSeniorityStatus.Explicit, "Valor explícito en contexto concatenado: " + literal);
    }
    foreach (var (start, end, expected) in new[]
    {
        (new DateOnly(2020,11,1), new DateOnly(2026,11,30), 72),
        (new DateOnly(2020,9,30), new DateOnly(2026,9,29), 71),
        (new DateOnly(2020,9,30), new DateOnly(2026,10,1), 72),
        (new DateOnly(2024,2,29), new DateOnly(2025,2,28), 11),
        (new DateOnly(2024,2,29), new DateOnly(2025,3,1), 12),
        (new DateOnly(2026,1,31), new DateOnly(2026,2,28), 0),
        (new DateOnly(2026,1,1), new DateOnly(2026,1,1), 0)
    })
    {
        var documentText = $"Fecha de ingreso{start:dd/MM/yyyy}Fecha de emisión{end:dd/MM/yyyy}";
        var result = EmploymentSeniorityService.ResolveDetailed(null, start, end, documentText);
        Check(result.Months == expected && result.Status == EmploymentSeniorityStatus.Calculated, "Meses completos con fechas respaldadas");
    }
    foreach (var literal in new[] { "6 años (73 meses)", "6 años (71 meses)", "73 meses (6 años)", "72 meses / 73 meses", "-1 meses", "6 años 72 meses", "999999999999999 meses" })
    {
        var result = EmploymentSeniorityService.ResolveDetailed("72 meses", new DateOnly(2020,11,1), new DateOnly(2026,11,30),
            "Antigüedad:" + literal + " Fecha de ingreso01/11/2020Fecha de emisión30/11/2026");
        Check(result.Months == null && result.Status == EmploymentSeniorityStatus.Contradictory && result.Message.Length > 0,
            "Contradicción documental no se oculta mediante fechas");
    }
    foreach (var formatted in new[] { "ANTIGÜEDAD LABORAL6 AÑOS (72 MESES)Categoría", "Antigüedad\n laboral\t6 años\n(72 meses)Categoría",
        "Antigu\u0308edad laboral6 an\u0303os（72\u00A0meses）Categoría", "Antigüedad laboral6\u200Baños [72 meses]Categoría", "Antigüedad laboral: 72 meses (6 años).Categoría" })
        Check(EmploymentSeniorityService.Resolve("6 años (72 meses)", null, null, formatted) == 72, "Formato/Unicode/equivalencia respaldados");
    var noEvidence = EmploymentSeniorityService.ResolveDetailed("72 meses", null, null, "Código 72 Importe $ 72.000 Edad 72 años");
    Check(noEvidence.Months == null && noEvidence.Status == EmploymentSeniorityStatus.Pending && noEvidence.Message.Contains("no tiene respaldo"), "No toma cifras o edad ajenas a antigüedad");
    foreach (var negative in new[] { "Antigüedad -1 meses", "Antigüedad laboral\u22121meses" })
    {
        var result = EmploymentSeniorityService.ResolveDetailed(null, null, null, negative);
        Check(result.Months == null && result.Status == EmploymentSeniorityStatus.Contradictory, "No confunde un signo negativo con puntuación de etiqueta");
    }
    var datesText = "Fecha de ingreso01/11/2020Fecha de emisión30/11/2026";
    var fallback = EmploymentSeniorityService.ResolveDetailed("6 años (73 meses)", new DateOnly(2020,11,1), new DateOnly(2026,11,30), datesText);
    Check(fallback.Months == 72 && fallback.Status == EmploymentSeniorityStatus.Calculated && fallback.Message.Contains("no tiene respaldo"),
        "Contradicción solo en cita de IA no es contradicción documental");
    var recovered = EmploymentSeniorityService.ResolveDetailed("73 meses", null, null, "Antigüedad laboral6 años (72 meses)Categoría");
    Check(recovered.Months == 72 && recovered.Status == EmploymentSeniorityStatus.Explicit && recovered.Message.Length > 0, "Recupera evidencia real frente a cita incorrecta");
    Check(EmploymentSeniorityService.Resolve(null, null, new DateOnly(2026,11,30), datesText) == null, "Sin fecha de ingreso extraída queda pendiente");
    Check(EmploymentSeniorityService.Resolve(null, new DateOnly(2020,11,1), null, datesText) == null, "Sin fecha del recibo no usa fecha actual");
    Check(EmploymentSeniorityService.Resolve(null, new DateOnly(2020,11,1), new DateOnly(2026,11,30), "Fecha de ingreso01/11/2020") == null, "Fecha de emisión no respaldada impide cálculo");
    var reversed = EmploymentSeniorityService.ResolveDetailed(null, new DateOnly(2026,12,1), new DateOnly(2026,11,30), "Ingreso01/12/2026Emisión30/11/2026");
    Check(reversed.Months == null && reversed.Status == EmploymentSeniorityStatus.Contradictory, "Fechas documentales invertidas se informan");
    var ambiguousDates = EmploymentSeniorityService.ResolveDetailed(null, new DateOnly(2020,11,1), new DateOnly(2026,11,30), datesText + " Fecha de ingreso02/11/2020");
    Check(ambiguousDates.Months == null && ambiguousDates.Status == EmploymentSeniorityStatus.Contradictory, "Fechas documentales múltiples sin selección silenciosa");
    var inconsistentValues = EmploymentSeniorityService.ResolveDetailed("72 meses", null, null, "Antigüedad laboral72 mesesCategoría Antigüedad (7 años)010$270.000");
    Check(inconsistentValues.Months == null && inconsistentValues.Status == EmploymentSeniorityStatus.Contradictory, "Compara campos documentales múltiples");
    // Este texto se lee realmente con el mismo servicio PdfPig usado por la aplicación.
    var repositoryRoot = new DirectoryInfo(AppContext.BaseDirectory);
    while (repositoryRoot != null && !File.Exists(Path.Combine(repositoryRoot.FullName, "RiesgoFiscalApp.csproj"))) repositoryRoot = repositoryRoot.Parent;
    if (repositoryRoot == null) throw new Exception("No se encontró la raíz del repositorio para la regresión PDF.");
    var realPdfPath = Path.Combine(repositoryRoot.FullName, "Datos_Prueba_Argentina", "04_Dependencia_Molina", "Recibo_Sueldo_Molina_Noviembre_2026.pdf");
    var realText = await new PdfTextExtractionService().ExtractTextAsync(realPdfPath);
    Check(realText.Contains("Antigüedad laboral6 años (72 meses)Categoría"), "Se reproduce la concatenación real de PdfPig");
    var realSeniority = EmploymentSeniorityService.ResolveDetailed("6 años (72 meses)", new DateOnly(2020,11,1), new DateOnly(2026,11,30), realText);
    Check(realSeniority.Months == 72 && realSeniority.Status == EmploymentSeniorityStatus.Explicit, "PDF real: prioridad de 72 meses explícitos");
    var realTextWithoutSeniority = realText.Replace("Antigüedad laboral6 años (72 meses)", "Antigüedad laboral no informada")
        .Replace("Antigüedad (6 años)", "Antigüedad salarial");
    var realDateCalculation = EmploymentSeniorityService.ResolveDetailed("73 meses", new DateOnly(2020,11,1), new DateOnly(2026,11,30), realTextWithoutSeniority);
    Check(realDateCalculation.Months == 72 && realDateCalculation.Status == EmploymentSeniorityStatus.Calculated,
        "Formato real de fechas ingreso/emisión permite cálculo sin evidencia explícita");
    Console.WriteLine("PDF real procesado mediante PdfPig: antigüedad explícita 72 meses.");
    var pdfPath = Path.Combine(temp, "receipt.pdf");
    var builder = new PdfDocumentBuilder();
    var font = builder.AddStandard14Font(Standard14Font.Helvetica);
    builder.AddPage(595, 842).AddText("Recibo de sueldo Empresa XYZ", 12, new PdfPoint(30, 800), font);
    File.WriteAllBytes(pdfPath, builder.Build());
    var emptyPath = Path.Combine(temp, "empty.pdf");
    var blank = new PdfDocumentBuilder();
    blank.AddPage(595, 842);
    File.WriteAllBytes(emptyPath, blank.Build());
    var damagedPath = Path.Combine(temp, "damaged.pdf");
    File.WriteAllText(damagedPath, "not a PDF");
    var reader = new PdfTextExtractionService();
    Check((await reader.ExtractTextAsync(pdfPath)).Contains("Empresa"), "PdfPig extrae texto embebido");
    Check(string.IsNullOrWhiteSpace(await reader.ExtractTextAsync(emptyPath)), "PDF sin texto");
    await Fails<System.IO.InvalidDataException>(() => reader.ExtractTextAsync(damagedPath), "PDF inválido");
    await Fails<System.IO.InvalidDataException>(() => reader.ExtractTextAsync(Path.Combine(temp, "missing.pdf")), "PDF ausente");
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    await Fails<OperationCanceledException>(() => reader.ExtractTextAsync(pdfPath, cancelled.Token), "Cancelación lectura");

    var responseBody = Envelope(validJson);
    var status = HttpStatusCode.OK;
    var httpCalls = 0;
    var expectedReceiptText = "texto del recibo Antigüedad: 36 meses";
    using var http = new HttpClient(new TestHandler(async (request, token) =>
    {
        httpCalls++;
        Check(request.RequestUri!.AbsoluteUri == "https://api.openai.com/v1/chat/completions", "Endpoint");
        using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
        var root = payload.RootElement;
        Check(root.GetProperty("messages")[1].GetProperty("content").GetString() == expectedReceiptText, "Solo texto documental como entrada");
        var schema = root.GetProperty("response_format").GetProperty("json_schema");
        Check(schema.GetProperty("strict").GetBoolean(), "Esquema estricto");
        Check(schema.GetProperty("schema").GetProperty("required").GetArrayLength() == 9, "Nueve campos obligatorios");
        Check(!schema.GetProperty("schema").GetProperty("additionalProperties").GetBoolean(), "Sin campos adicionales");
        return new HttpResponseMessage(status) { Content = new StringContent(responseBody, Encoding.UTF8, "application/json") };
    }));
    var extraction = new DocumentExtractionService(http, config);
    var financial = await extraction.ExtractAsync("texto del recibo Antigüedad: 36 meses");
    Check(financial.EmployeeFullName == "María García" && financial.EmployeeDni == "30.123.456" &&
        financial.EmployeeCuil == null && financial.Employer == "Empresa XYZ" && financial.GrossIncome == 1450000m &&
        financial.NetIncome == 1180000m && financial.ReceiptDate == new DateOnly(2026, 9, 30) &&
        financial.EmploymentSeniorityMonths == 36, "Deserialización completa");

    foreach (var (literal, startDate, documentText, expected) in new (string?, string?, string, int?)[]
    {
        ("72 meses", "2020-08-01", "Antigüedad: 72 meses", 72),
        ("6 años (72 meses)", "2020-08-01", "Antigüedad: 6 años (72 meses)", 72),
        (null, "2020-09-30", "Ingreso: 30/09/2020. Emisión: 30/09/2026", 72),
        (null, null, "Sin fechas", null)
    })
    {
        var wire = System.Text.Json.Nodes.JsonNode.Parse(validJson)!;
        wire["employmentSeniorityText"] = literal;
        wire["employmentStartDate"] = startDate;
        responseBody = Envelope(wire.ToJsonString());
        expectedReceiptText = documentText;
        Check((await extraction.ExtractAsync(documentText)).EmploymentSeniorityMonths == expected, "Servicio de extracción usa resolución determinística");
    }
    var conflictingWire = System.Text.Json.Nodes.JsonNode.Parse(validJson)!;
    conflictingWire["employmentSeniorityText"] = "6 años (73 meses)";
    conflictingWire["employmentStartDate"] = "2020-09-30";
    responseBody = Envelope(conflictingWire.ToJsonString());
    expectedReceiptText = "Antigüedad: 6 años (73 meses)";
    var conflictData = await extraction.ExtractAsync(expectedReceiptText);
    Check(conflictData.EmploymentSeniorityMonths == null && conflictData.GrossIncome == 1450000 && conflictData.EmployeeDni == "30.123.456" && conflictData.EmploymentSeniorityMessage.Contains("contradictoria"), "Contradicción complementaria conserva los campos esenciales");
    var pendingDocument = new Document();
    pendingDocument.CompleteProcessing(conflictData);
    Check(pendingDocument.HasFinancialData && pendingDocument.ProcessingStatus == DocumentProcessingStatus.Processed &&
        pendingDocument.ProcessingMessage.Contains("pendiente de revisión") && conflictData.EmploymentSeniorityDisplay == "Pendiente de revisión",
        "Documento procesado conserva datos y presenta motivo complementario");
    var validationApplication = new CreditApplication();
    validationApplication.Solicitante.Nombre = "María García";
    validationApplication.Solicitante.Dni = "30123456";
    validationApplication.Solicitante.Edad = 35;
    validationApplication.Solicitante.IngresoBrutoMensualDeclarado = 1450000;
    var validationDocument = new Document { CreditApplicationId = validationApplication.Id, FilePath = pdfPath, FileName = "receipt.pdf" };
    validationApplication.Documents.Add(validationDocument);
    validationDocument.CompleteProcessing(conflictData);
    var validator = new DocumentValidationService(timeProvider: new FixedClock());
    Check(validator.Validate(validationApplication).CanEvaluate, "Antigüedad pendiente no bloquea cuando todos los campos esenciales son coherentes");
    foreach (var (field, value) in new[] { ("employeeDni", "\"32123456\""), ("grossIncome", "1000000"), ("receiptDate", "\"2026-01-01\"") })
    {
        var wire = System.Text.Json.Nodes.JsonNode.Parse(conflictingWire.ToJsonString())!;
        wire[field] = System.Text.Json.Nodes.JsonNode.Parse(value);
        responseBody = Envelope(wire.ToJsonString());
        validationDocument.CompleteProcessing(await extraction.ExtractAsync(expectedReceiptText));
        Check(!validator.Validate(validationApplication).CanEvaluate, "La antigüedad pendiente no elude el bloqueo esencial de " + field);
    }
    var realWire = System.Text.Json.Nodes.JsonNode.Parse(validJson)!;
    realWire["receiptDate"] = "2026-11-30";
    realWire["employmentStartDate"] = "2020-11-01";
    realWire["employmentSeniorityText"] = "6 años (72 meses)";
    responseBody = Envelope(realWire.ToJsonString()); expectedReceiptText = realText;
    var realFinancial = await extraction.ExtractAsync(realText);
    Check(realFinancial.EmploymentSeniorityMonths == 72 && realFinancial.GrossIncome == 1450000 && realFinancial.EmployeeDni == "30.123.456",
        "PDF real → servicio de extracción con respuesta HTTP controlada → FinancialData conserva 72 meses y demás campos");

    foreach (var (field, value) in new[] { ("employmentSeniorityText", "123"), ("employmentStartDate", "\"2020-11\""), ("employmentStartDate", "42") })
    {
        var wire = System.Text.Json.Nodes.JsonNode.Parse(validJson)!;
        wire["employmentSeniorityText"] = null;
        wire[field] = System.Text.Json.Nodes.JsonNode.Parse(value);
        responseBody = Envelope(wire.ToJsonString()); expectedReceiptText = "Sin antigüedad ni fechas";
        var partial = await extraction.ExtractAsync(expectedReceiptText);
        Check(partial.EmploymentSeniorityMonths == null && partial.EmployeeFullName == "María García" && partial.GrossIncome == 1450000 &&
            partial.NetIncome == 1180000 && partial.ReceiptDate == new DateOnly(2026,9,30) && partial.EmploymentSeniorityMessage.Length > 0,
            "Campos complementarios mal formados no descartan identidad/ingresos/fecha");
    }
    var missingComplement = System.Text.Json.Nodes.JsonNode.Parse(validJson)!;
    missingComplement.AsObject().Remove("employmentSeniorityText"); missingComplement.AsObject().Remove("employmentStartDate");
    responseBody = Envelope(missingComplement.ToJsonString()); expectedReceiptText = "Sin antigüedad ni fechas";
    var incompleteComplement = await extraction.ExtractAsync(expectedReceiptText);
    Check(incompleteComplement.EmploymentSeniorityMonths == null && incompleteComplement.GrossIncome == 1450000 && incompleteComplement.EmploymentSeniorityMessage.Length > 0,
        "Respuesta sin campos complementarios conserva los campos centrales y el diagnóstico");

    responseBody = Envelope(nullJson);
    expectedReceiptText = "Sin datos";
    var unknown = await extraction.ExtractAsync(expectedReceiptText);
    Check(unknown.EmployeeFullName == null && unknown.EmployeeDni == null && unknown.EmployeeCuil == null &&
        unknown.Employer == null && unknown.GrossIncome == null && unknown.NetIncome == null &&
        unknown.ReceiptDate == null && unknown.EmploymentSeniorityMonths == null, "Null no se reemplaza por cero");
    expectedReceiptText = "texto del recibo Antigüedad: 36 meses";
    foreach (var badJson in new[]
    {
        "not JSON", "null", "[]", "{}",
        validJson.Replace("1450000", "\"1450000\""),
        validJson.Replace("2026-09-30", "2026-09"),
        validJson.Replace("2026-09-30", "2026-02-30"),
        
        validJson.Replace("Empresa XYZ", " "),
        validJson.Replace("\"employeeDni\":\"30.123.456\"", "\"employeeDni\":30123456"),
        validJson.Replace("\"employeeCuil\":null,", ""),
        validJson.Replace("María García", " "),
        validJson.Replace("\"employer\":", "\"extra\":1,\"employer\":"),
        validJson.Replace("\"employer\":", "\"employer\":null,\"employer\":")
    })
    {
        responseBody = Envelope(badJson);
        await Fails<DocumentExtractionException>(() => extraction.ExtractAsync("texto del recibo Antigüedad: 36 meses"), "Rechaza JSON/valores inválidos");
    }
    responseBody = Envelope(validJson.Replace("1450000", "-1").Replace("1180000", "-2")
        );
    var inconsistent = await extraction.ExtractAsync("texto del recibo Antigüedad: 36 meses");
    Check(inconsistent.GrossIncome == -1 && inconsistent.NetIncome == -2 && inconsistent.EmploymentSeniorityMonths == 36,
        "Valores numéricos incoherentes se conservan para clasificarlos con reglas, sin corregirlos");
    foreach (var malformed in new[] { "not JSON", "{}", "{\"choices\":[]}", Envelope(validJson, "length"), Envelope(validJson, "stop", "refusal"), Envelope("") })
    {
        responseBody = malformed;
        await Fails<DocumentExtractionException>(() => extraction.ExtractAsync("texto del recibo Antigüedad: 36 meses"), "Respuesta API inválida/incompleta/negativa");
    }
    foreach (var errorStatus in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests, HttpStatusCode.InternalServerError })
    {
        status = errorStatus;
        await Fails<DocumentExtractionException>(() => extraction.ExtractAsync("texto del recibo Antigüedad: 36 meses"), "Error HTTP controlado");
    }
    status = HttpStatusCode.OK;
    var before = httpCalls;
    await Fails<DocumentExtractionException>(() => extraction.ExtractAsync(""), "No envía texto vacío");
    await Fails<DocumentExtractionException>(() => extraction.ExtractAsync(new string('a', 60001)), "No trunca texto extenso");
    var missingConfig = new DocumentExtractionService(http, new ConfigurationBuilder().Build());
    await Fails<DocumentExtractionException>(() => missingConfig.ExtractAsync("texto del recibo Antigüedad: 36 meses"), "Clave ausente");
    Check(httpCalls == before, "Sin llamadas con entrada/configuración inválida");

    using var disconnectedHttp = new HttpClient(new TestHandler((_, _) => throw new HttpRequestException("simulada")));
    await Fails<DocumentExtractionException>(() => new DocumentExtractionService(disconnectedHttp, config).ExtractAsync("texto del recibo Antigüedad: 36 meses"), "Fallo de red");
    using var slowHttp = new HttpClient(new TestHandler(async (_, token) =>
    {
        await Task.Delay(5000, token);
        return new HttpResponseMessage(HttpStatusCode.OK);
    }));
    var slowService = new DocumentExtractionService(slowHttp, config);
    await Fails<DocumentExtractionException>(() => slowService.ExtractAsync("texto del recibo Antigüedad: 36 meses"), "Timeout controlado");
    await Fails<OperationCanceledException>(() => slowService.ExtractAsync("texto del recibo Antigüedad: 36 meses", cancelled.Token), "Cancelación externa");

    var fakeExtraction = new FakeExtraction(financial);
    var vm = new MainViewModel(reader, fakeExtraction, new TestRiskService(), new RiskLevelService(),
        new DocumentValidationService(timeProvider: new FixedClock()));
    var document = new Document { CreditApplicationId = vm.CurrentApplication.Id, FilePath = pdfPath, FileName = "receipt.pdf" };
    vm.Documents.Add(document);
    Check(document.ProcessingStatus == DocumentProcessingStatus.Pending && !document.HasFinancialData, "Estado inicial");
    vm.CurrentCustomer.Nombre = "María García";
    vm.CurrentCustomer.Dni = "30123456";
    vm.IncomeInput = "850000,50";
    vm.AmountInput = "1500000";
    vm.TermInput = "12";
    vm.AgeInput = "35"; vm.CommitmentsInput = "420000"; vm.Late30Input = "1"; vm.Late60Input = "0";
    Check(!vm.EvaluateCommand.CanExecute(null), "Extracción esencial pendiente bloquea evaluación");
    await vm.EvaluateRiskAsync();
    Check(!vm.HasAssessment, "La lógica también bloquea evaluación antes de extraer");
    await vm.ProcessDocumentAsync(document);
    Check(document.ProcessingStatus == DocumentProcessingStatus.Processed && document.HasFinancialData, "Extracción por documento");
    Check(document.ReviewStatus == "Pendiente de revisión", "Estado revisión inicial");
    Check(vm.CurrentCustomer.IngresoBrutoMensualDeclarado == 850000.50m && vm.IncomeInput == "850000,50", "No sobrescribe datos declarados");
    Check(!vm.HasAssessment && !vm.EvaluateCommand.CanExecute(null), "Diferencia de ingreso bloquea sin sobrescribir");
    vm.IncomeInput = "1450000";
    await vm.EvaluateRiskAsync();
    Check(vm.AssessmentResult?.ProbabilidadMorosidadGrave == 0.2, "Corrección habilita ML con datos declarados");
    fakeExtraction.Fail = true;
    await vm.ProcessDocumentAsync(document);
    Check(!vm.HasAssessment && !vm.EvaluateCommand.CanExecute(null), "Reprocesamiento invalida evaluación anterior");
    Check(document.ProcessingStatus == DocumentProcessingStatus.Error && document.FinancialData == null &&
        document.ReviewStatus == "Sin resultado documental", "Reintento fallido limpia extracción anterior");
    fakeExtraction.Fail = false;
    await vm.ProcessDocumentAsync(document);
    Check(document.HasFinancialData, "Recupera extracción con reintento");
    var emptyDocument = new Document { CreditApplicationId = vm.CurrentApplication.Id, FilePath = emptyPath };
    vm.Documents.Add(emptyDocument);
    before = fakeExtraction.Calls;
    await vm.ProcessDocumentAsync(emptyDocument);
    Check(emptyDocument.ProcessingStatus == DocumentProcessingStatus.NoText && emptyDocument.ProcessingMessage.Contains("OCR no disponible"), "Sin texto avisa versión");
    Check(fakeExtraction.Calls == before, "Sin texto no llama IA");
    var brokenDocument = new Document { CreditApplicationId = vm.CurrentApplication.Id, FilePath = damagedPath };
    vm.Documents.Add(brokenDocument);
    await vm.ProcessDocumentAsync(brokenDocument);
    Check(brokenDocument.ProcessingStatus == DocumentProcessingStatus.Error && !vm.IsBusy, "Error lectura recuperable");
    Check(fakeExtraction.Calls == before, "Error lectura no llama IA");
    var foreign = new Document { CreditApplicationId = Guid.NewGuid(), FilePath = pdfPath };
    vm.Documents.Add(foreign);
    await vm.ProcessDocumentAsync(foreign);
    Check(foreign.ProcessingStatus == DocumentProcessingStatus.Pending, "No procesa documento ajeno");

    var waitingPdf = new WaitingPdf();
    var busyVm = new MainViewModel(waitingPdf, new FakeExtraction(financial), new TestRiskService(), new RiskLevelService());
    var busyDoc = new Document { CreditApplicationId = busyVm.CurrentApplication.Id, FilePath = pdfPath };
    busyVm.Documents.Add(busyDoc);
    var processing = busyVm.ProcessDocumentAsync(busyDoc);
    Check(busyVm.IsBusy && busyDoc.ProcessingStatus == DocumentProcessingStatus.Processing, "Estado procesando observable");
    Check(!busyVm.ProcessDocumentCommand.CanExecute(busyDoc) && !busyVm.RemoveDocumentCommand.CanExecute(busyDoc) &&
        !busyVm.NewApplicationCommand.CanExecute(null), "No permite operaciones concurrentes");
    await busyVm.ProcessDocumentAsync(busyDoc);
    Check(waitingPdf.Calls == 1, "No duplica procesamiento");
    waitingPdf.Completion.SetResult("texto del recibo Antigüedad: 36 meses");
    await processing;
    Check(!busyVm.IsBusy && busyDoc.HasFinancialData, "Libera estado ocupado");
    Console.WriteLine($"{checks} comprobaciones satisfactorias. No se realizaron llamadas reales a OpenAI.");
}
finally
{
    Environment.SetEnvironmentVariable("OPENAI_API_KEY", previousKey);
    // Solo los archivos sintéticos creados por esta ejecución.
    foreach (var file in Directory.GetFiles(temp)) File.Delete(file);
    Directory.Delete(temp);
}

sealed class TestHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token);
}
sealed class FakeExtraction(FinancialData data) : IDocumentExtractionService
{
    public int Calls { get; private set; }
    public bool Fail { get; set; }
    public Task<FinancialData> ExtractAsync(string text, CancellationToken cancellationToken = default)
    {
        Calls++;
        if (Fail) throw new DocumentExtractionException("Error simulado");
        return Task.FromResult(data);
    }
}
sealed class WaitingPdf : IPdfTextExtractionService
{
    public int Calls { get; private set; }
    public TaskCompletionSource<string> Completion { get; } = new();
    public Task<string> ExtractTextAsync(string filePath, CancellationToken cancellationToken = default)
    {
        Calls++;
        return Completion.Task;
    }
}

sealed class TestRiskService : ICreditRiskService
{
    public Task<CreditRiskResponse> PredictAsync(CreditRiskRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new CreditRiskResponse
        {
            DefaultProbability = 0.2, ModelVersion = "document-check-only",
            PredictionHorizonMonths = 24, TargetEvent = CreditRiskResponse.ExpectedTargetEvent
        });
}

sealed class FixedClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}


