using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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
async Task<T> Fails<T>(Func<Task> action, string label) where T : Exception
{
    try { await action(); }
    catch (T error) { Check(true, label); return error; }
    throw new Exception("FALLÓ: " + label);
}
IConfiguration Config(params (string Key, string? Value)[] overrides)
{
    var values = new Dictionary<string, string?>
    {
        ["AiConfig:OpenAIApiKey"] = "test-risk-key",
        ["AiConfig:RiskInterpretationModel"] = "gpt-4o",
        ["AiConfig:RiskInterpretationTimeoutSeconds"] = "1"
    };
    foreach (var pair in overrides) values[pair.Key] = pair.Value;
    return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
RiskAssessment Assessment(double probability = 0.1164822345899684, int age = 35, double ratio = 0.35, int late30 = 1, int late60 = 0) => new()
{
    ModelInput = new CreditRiskRequest
    {
        AgeYears = age, DebtRatio = ratio,
        LatePayments30To59DaysLast24Months = late30, LatePayments60To89DaysLast24Months = late60
    },
    ProbabilidadMorosidadGrave = probability, NivelRiesgo = new RiskLevelService().Classify(probability),
    HorizonteMeses = 24, EventoObjetivo = CreditRiskResponse.ExpectedTargetEvent, VersionModelo = "gmsc-logreg-v1"
};
string Envelope(string? content, string finish = "stop", string? refusal = null) => JsonSerializer.Serialize(new
{
    choices = new[] { new { finish_reason = finish, message = new { content, refusal } } }
});
var originalKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
Environment.SetEnvironmentVariable("OPENAI_API_KEY", null);
var temporary = Path.Combine(Path.GetTempPath(), "RiskInterpretationChecks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temporary);
var receiptPath = Path.Combine(temporary, "receipt.pdf");
File.WriteAllText(receiptPath, "Fixture procesada. El lector PdfPig real se comprueba en DocumentProcessingChecks.");
var today = new DateOnly(2026, 12, 4);
var clock = new TestClock(today);
FinancialData Financial(DateOnly? receiptDate = null) => new()
{
    EmployeeFullName = "Persona Privada", EmployeeDni = "30123456", EmployeeCuil = null,
    Employer = "Empleador Privado", GrossIncome = 1200000, NetIncome = 1000000,
    ReceiptDate = receiptDate ?? today, EmploymentSeniorityMonths = 36
};
MainViewModel Vm(IRiskInterpretationService agent, ICreditRiskService? risk = null, FinancialData? data = null)
{
    var vm = new MainViewModel(new TestPdf(), new TestExtraction(Financial()), risk ?? new TestRisk(), new RiskLevelService(),
        new DocumentValidationService(timeProvider: clock), agent)
    {
        AgeInput = "35", IncomeInput = "1200000", CommitmentsInput = "420000", Late30Input = "1", Late60Input = "0",
        AmountInput = "1500000", TermInput = "12"
    };
    vm.CurrentCustomer.Nombre = "Persona Privada";
    vm.CurrentCustomer.Dni = "30123456";
    var document = new Document { CreditApplicationId = vm.CurrentApplication.Id, FileName = "private-receipt.pdf", FilePath = receiptPath };
    document.CompleteProcessing(data ?? Financial());
    vm.Documents.Add(document);
    return vm;
}
try
{
    Check(RiskInterpretationService.PromptVersion == "credit-risk-description-v4", "Prompt v4");
    foreach (var example in new[] { "Su edad indica estabilidad financiera o madurez laboral",
        "Existe equilibrio entre ingresos y obligaciones", "Los atrasos demuestran dificultades financieras o mala gestión",
        "Regularizó sus deudas", "Este predictor elevó/redujo la probabilidad", "El ratio del 15 % es favorable",
        "La edad de 40 años es un aspecto favorable", "Declara un atraso en cada intervalo",
        "cinco de 30–59 días y tres de 60–89 días", "Verificar la composición de los compromisos y gastos declarados" })
        Check(RiskInterpretationService.Instructions.Contains(example), "Ejemplos concretos del prompt v4");
    foreach (var (ratio, count, expected) in new[] { (0.15, 0, "15 %"), (0.35, 1, "35 %"), (0.80, 3, "80 %"), (1.5, 24, "150 %") })
    {
        var snapshot = new RiskAssessment
        {
            ModelInput = new CreditRiskRequest { AgeYears = 40, DebtRatio = ratio, LatePayments30To59DaysLast24Months = count,
                LatePayments60To89DaysLast24Months = 0 },
            ProbabilidadMorosidadGrave = 0.2, NivelRiesgo = "Medio", HorizonteMeses = 24,
            EventoObjetivo = CreditRiskResponse.ExpectedTargetEvent, VersionModelo = "gmsc-logreg-v1"
        };
        var descriptions = ObjectiveVariableDescriptionService.Describe(snapshot);
        Check(descriptions.Count == 4 && descriptions[0].Description == "El solicitante declara tener 40 años.", "Edad objetiva desde instantánea");
        Check(descriptions[1].Description.Contains(expected) && descriptions[1].Description.Contains("declarado"), "Ratio declarado porcentual sin limitar a uno");
        Check(descriptions[2].Description.Contains(count == 0 ? "No se declaran atrasos" : count == 1 ? "Se declara un atraso" : $"Se declaran {count} atrasos"), "Singular/plural/cero correctos");
        Check(descriptions[3].Description == "No se declaran atrasos de 60–89 días durante los últimos 24 meses.", "Ausencia limitada al intervalo preciso");
        Check(((ICollection<InterpretationVariable>)descriptions).IsReadOnly, "Descripciones objetivas de solo lectura");
    }
    // Reproduce los tres errores observados con OpenAI: ratio favorable, edad favorable y conteos 5/3 alterados.
    var scenarios = new[]
    {
        (Ratio: 0.15, Late30: 0, Late60: 0, Favorable: new[] {
            "No se declaran atrasos de 30–59 días durante los últimos 24 meses.",
            "No se declaran atrasos de 60–89 días durante los últimos 24 meses." }, Attention: Array.Empty<string>()),
        (Ratio: 0.35, Late30: 1, Late60: 0, Favorable: new[] {
            "No se declaran atrasos de 60–89 días durante los últimos 24 meses." }, Attention: new[] {
            "Se declara un atraso de 30–59 días durante los últimos 24 meses. Corresponde revisar este antecedente declarado." }),
        (Ratio: 0.80, Late30: 5, Late60: 3, Favorable: Array.Empty<string>(), Attention: new[] {
            "Se declaran 5 atrasos de 30–59 días durante los últimos 24 meses. Corresponde revisar este antecedente declarado.",
            "Se declaran 3 atrasos de 60–89 días durante los últimos 24 meses. Corresponde revisar este antecedente declarado." })
    };
    foreach (var scenario in scenarios)
    {
        var snapshot = Assessment(age: 40, ratio: scenario.Ratio, late30: scenario.Late30, late60: scenario.Late60);
        var favorable = ObjectiveVariableDescriptionService.FavorableObservations(snapshot);
        var attention = ObjectiveVariableDescriptionService.AttentionObservations(snapshot);
        Check(favorable.SequenceEqual(scenario.Favorable), "Observaciones favorables exactas: ratio " + scenario.Ratio);
        Check(attention.SequenceEqual(scenario.Attention), "Cantidades, intervalos y horizonte exactos: ratio " + scenario.Ratio);
        Check(((ICollection<string>)favorable).IsReadOnly && ((ICollection<string>)attention).IsReadOnly, "Observaciones de solo lectura");
        foreach (var (age, ratio) in new[] { (18, 0d), (40, 0.15), (85, 2d) })
        {
            var variant = Assessment(age: age, ratio: ratio, late30: scenario.Late30, late60: scenario.Late60);
            Check(ObjectiveVariableDescriptionService.FavorableObservations(variant).SequenceEqual(favorable) &&
                ObjectiveVariableDescriptionService.AttentionObservations(variant).SequenceEqual(attention),
                "Edad y ratio no generan ni alteran observaciones favorables/de atención");
        }
    }
    foreach (var (late30, late60) in new[] { (0, 1), (24, 24) })
    {
        var snapshot = Assessment(late30: late30, late60: late60);
        Check(ObjectiveVariableDescriptionService.FavorableObservations(snapshot).Count == (late30 == 0 ? 1 : 0), "Cero evaluado por intervalo");
        var attention = ObjectiveVariableDescriptionService.AttentionObservations(snapshot);
        Check(attention.Count == (late30 > 0 ? 2 : 1) && attention.Last().StartsWith(late60 == 1 ? "Se declara un atraso de 60–89" : "Se declaran 24 atrasos de 60–89"),
            "Singular y máximo de 24 preservados en segundo intervalo");
    }
    foreach (var instruction in new[] { "mencioná explícitamente el nivel de riesgo", "Evitá repetir observaciones",
        "ratio de compromisos y gastos sobre ingresos brutos", "0.35 se presenta como 35 %", "no demuestra ausencia de todos los atrasos",
        "ni regularización de deudas", "sin valoraciones demográficas", "ni afirmar que no influye", "No atribuyas problemas de gestión financiera",
        "No introduzcas umbrales", "No inventes aspectos", "acciones concretas", "No lo presentes como verificado externamente",
        "Generá exclusivamente summary y analystConsiderations", "No devuelvas variablesAnalysis, favorableAspects ni riskAspects",
        "No describas un conteo distinto", "ni la edad como favorables o desfavorables" })
        Check(RiskInterpretationService.Instructions.Contains(instruction), "Instrucción enviada al agente: " + instruction);
    Check(!RiskInterpretationService.Instructions.Contains("no demuestra\n        validación para la población argentina"),
        "Las limitaciones metodológicas se presentan en la interfaz");
    // Comprueba geometría real de layout, sin abrir una ventana ni utilizar servicios externos.
    var panel = new RiesgoFiscalApp.Controls.ResponsiveGridPanel();
    panel.Children.Add(new LayoutItem(60)); panel.Children.Add(new LayoutItem(80)); panel.Children.Add(new LayoutItem(50));
    foreach (var (width, columns, height) in new[] { (1000d, 3, 80d), (650d, 2, 142d), (512d, 1, 214d) })
    {
        panel.Measure(new Avalonia.Size(width, double.PositiveInfinity));
        panel.Arrange(new Avalonia.Rect(0, 0, width, panel.DesiredSize.Height));
        Check(Math.Abs(panel.DesiredSize.Height - height) < 0.01, "Altura adaptativa sin espacios verticales vacíos");
        Check(Math.Abs(panel.Children[0].Bounds.Width - (width - 12 * (columns - 1)) / columns) <= 1,
            "Tarjetas ocupan el ancho disponible con redondeo de píxeles");
        Check(panel.Children.All(child => child.Bounds.Right <= width + 1), "Tarjetas dentro del ancho en notebook");
    }
    var request = RiskInterpretationRequest.FromAssessment(Assessment());
    var originalJson = Fixtures.Json(request);
    var content = originalJson;
    var status = HttpStatusCode.OK;
    var finish = "stop";
    string? refusal = null;
    string? rawEnvelope = null;
    var httpCalls = 0;
    var expectedKey = "test-risk-key";
    using var http = new HttpClient(new TestHandler(async (message, token) =>
    {
        httpCalls++;
        Check(message.Method == HttpMethod.Post && message.RequestUri!.AbsoluteUri == "https://api.openai.com/v1/chat/completions", "Endpoint de interpretación");
        Check(message.Headers.Authorization?.Scheme == "Bearer" && message.Headers.Authorization.Parameter == expectedKey, "Credencial solo en header");
        var body = await message.Content!.ReadAsStringAsync(token);
        using var payload = JsonDocument.Parse(body);
        var root = payload.RootElement;
        Check(!root.GetProperty("store").GetBoolean() && root.GetProperty("max_completion_tokens").GetInt32() == 2000, "Sin almacenamiento opcional y salida acotada");
        Check(root.GetProperty("messages").GetArrayLength() == 2 && root.GetProperty("messages")[0].GetProperty("content").GetString() == RiskInterpretationService.Instructions, "Prompt versionado sin historia ni herramientas");
        var userContent = root.GetProperty("messages")[1].GetProperty("content").GetString()!;
        using var sent = JsonDocument.Parse(userContent);
        var names = sent.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Check(names.Length == 9 && names.ToHashSet().SetEquals(new[]
        {
            "ageYears", "debtRatio", "latePayments30To59DaysLast24Months", "latePayments60To89DaysLast24Months",
            "defaultProbability", "riskLevel", "predictionHorizonMonths", "targetEvent", "modelVersion"
        }), "Lista cerrada de nueve campos");
        Check(!body.Contains("Persona Privada") && !body.Contains("30123456") && !body.Contains("Empleador Privado") &&
            !body.Contains("private-receipt.pdf") && !body.Contains("test-risk-key") && !body.Contains("1500000"), "Sin identidad, recibos, monto ni credenciales en el cuerpo");
        var schema = root.GetProperty("response_format").GetProperty("json_schema");
        var fields = schema.GetProperty("schema").GetProperty("properties").EnumerateObject().Select(p => p.Name).ToHashSet();
        Check(schema.GetProperty("strict").GetBoolean() && schema.GetProperty("schema").GetProperty("required").GetArrayLength() == 3 &&
            fields.SetEquals(new[] { "sourceResult", "summary", "analystConsiderations" }) &&
            !schema.GetProperty("schema").GetProperty("additionalProperties").GetBoolean(), "Contrato estructurado estricto sin listas ni análisis generado");
        return new HttpResponseMessage(status) { Content = new StringContent(rawEnvelope ?? Envelope(content, finish, refusal), Encoding.UTF8, "application/json") };
    }));
    var service = new RiskInterpretationService(http, Config());
    var response = await service.InterpretAsync(request);
    Check(response.SourceResult.Matches(request), "Interpretación coherente y completa");
    Check(response.GenerationModel == "gpt-4o" && response.PromptVersion == RiskInterpretationService.PromptVersion &&
        response.GeneratedAt != default && response.AssessmentId == Guid.Empty, "Metadata local, identificador se asocia en aplicación");
    Check(((ICollection<string>)response.AnalystConsiderations).IsReadOnly,
        "Colecciones de interpretación congeladas");

    foreach (var (probability, riskLevel) in new[] { (0.05, "Bajo"), (0.23, "Medio"), (0.6, "Alto"), (0d, "Bajo"), (1d, "Alto"), (double.Epsilon, "Bajo") })
    {
        var profile = RiskInterpretationRequest.FromAssessment(Assessment(probability));
        content = Fixtures.Json(profile);
        var result = await service.InterpretAsync(profile);
        Check(result.SourceResult.Matches(profile) && profile.RiskLevel == riskLevel, "Generación para nivel " + riskLevel);
    }
    content = originalJson;
    foreach (var (ratio, late30, late60, probability, level) in new[]
    {
        (0.15, 0, 0, 0.0571, "Bajo"), (0.35, 1, 0, 0.1024, "Medio"), (0.80, 5, 3, 0.9694, "Alto")
    })
    {
        // Valores redondeados informados en pruebas manuales, usados como fixtures estructurales.
        var profile = request with { AgeYears = 40, DebtRatio = ratio, LatePayments30To59DaysLast24Months = late30,
            LatePayments60To89DaysLast24Months = late60, DefaultProbability = probability, RiskLevel = level };
        content = Fixtures.Json(profile);
        var result = await service.InterpretAsync(profile);
        Check(result.SourceResult.Matches(profile) && result.Summary.Contains(level), "Contrato del caso manual " + level);
        Check(profile.DebtRatio == ratio, "Ratio decimal conservado en contrato interno");
    }
    content = originalJson;
    foreach (var probability in new[] { "0.116482234589968400000", "1.164822345899684e-1", "1164822345899684e-16" })
    {
        var node = JsonNode.Parse(originalJson)!;
        node["sourceResult"]!["defaultProbability"] = JsonNode.Parse(probability);
        node["sourceResult"]!["predictionHorizonMonths"] = JsonNode.Parse("2.40e1");
        content = node.ToJsonString();
        Check((await service.InterpretAsync(request)).SourceResult.Matches(request), "Representaciones numéricas equivalentes aceptadas");
    }
    foreach (var probability in new[] { "0.116482234589968400001", "0.11648223458996841", "0.11648", "11.64822345899684", "-1", "1.01" })
    {
        var node = JsonNode.Parse(originalJson)!;
        node["sourceResult"]!["defaultProbability"] = JsonNode.Parse(probability);
        content = node.ToJsonString();
        await Fails<RiskInterpretationException>(() => service.InterpretAsync(request), "Cambio real de probabilidad rechazado incluso si redondea al mismo double");
    }
    var badContracts = new List<string> { "", "not JSON", "null", "[]", "{}" };
    void AddBad(Action<JsonNode> edit)
    {
        var node = JsonNode.Parse(originalJson)!;
        edit(node);
        badContracts.Add(node.ToJsonString());
    }
    foreach (var field in new[] { "sourceResult", "summary", "analystConsiderations" })
        AddBad(n => n.AsObject().Remove(field));
    foreach (var (field, value) in new[] { ("riskLevel", "Alto"), ("targetEvent", "wrong"), ("modelVersion", "wrong") })
        AddBad(n => n["sourceResult"]![field] = value);
    AddBad(n => n["sourceResult"]!["predictionHorizonMonths"] = JsonNode.Parse("24.000000000000000001"));
    AddBad(n => n["sourceResult"]!["defaultProbability"] = "0.1164822345899684");
    AddBad(n => n["sourceResult"]!["defaultProbability"] = null);
    AddBad(n => n["sourceResult"] = null);
    AddBad(n => n["sourceResult"]!.AsObject().Remove("modelVersion"));
    AddBad(n => n["sourceResult"]!["extra"] = true);
    AddBad(n => n["extra"] = true);
    AddBad(n => n["variablesAnalysis"] = new JsonArray());
    AddBad(n => n["assessmentId"] = Guid.NewGuid().ToString());
    AddBad(n => n["generationModel"] = "invented");
    AddBad(n => n["summary"] = " ");
    AddBad(n => n["summary"] = new string('a', 1201));
    AddBad(n => n["favorableAspects"] = null);
    AddBad(n => n["favorableAspects"] = new JsonArray("El ratio del 15 % es favorable.", "La edad de 40 años es favorable."));
    AddBad(n => n["riskAspects"] = new JsonArray("Declara un atraso en cada intervalo."));
    AddBad(n => n["riskAspects"] = new JsonArray(""));
    AddBad(n => n["riskAspects"] = new JsonArray("a", "b", "c", "d"));
    AddBad(n => n["analystConsiderations"] = new JsonArray());
    AddBad(n => n["analystConsiderations"] = null);
    AddBad(n => n["analystConsiderations"] = new JsonArray(" "));
    AddBad(n => n["analystConsiderations"] = new JsonArray("a", "b", "c", "d"));
    AddBad(n => n["analystConsiderations"] = new JsonArray(new string('a', 601)));
    badContracts.Add(originalJson.Replace("\"summary\":", "\"summary\":\"duplicate\",\"summary\":"));
    badContracts.Add(originalJson.Replace("\"defaultProbability\":", "\"defaultProbability\":0,\"defaultProbability\":"));
    foreach (var bad in badContracts)
    {
        content = bad;
        await Fails<RiskInterpretationException>(() => service.InterpretAsync(request), "Contrato incompleto/adicional/duplicado/inválido rechazado");
    }
    content = originalJson;
    foreach (var malformed in new[] { "not JSON", "{}", "{\"choices\":[]}", Envelope(originalJson, "length"),
        Envelope(originalJson, "stop", "refusal"), Envelope(null), Envelope(""), Envelope(originalJson, "content_filter") })
    {
        rawEnvelope = malformed;
        await Fails<RiskInterpretationException>(() => service.InterpretAsync(request), "Error de envoltorio, rechazo o respuesta truncada");
    }
    rawEnvelope = null;
    foreach (var errorStatus in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests,
        HttpStatusCode.InternalServerError, HttpStatusCode.ServiceUnavailable, HttpStatusCode.BadRequest })
    {
        status = errorStatus;
        var error = await Fails<RiskInterpretationException>(() => service.InterpretAsync(request), "Error HTTP controlado");
        Check(!error.Message.Contains("test-risk-key") && !error.Message.Contains(originalJson), "Mensaje no filtra cuerpos ni claves");
    }
    status = HttpStatusCode.OK;
    var before = httpCalls;
    foreach (var overrideSetting in new[] { ("AiConfig:OpenAIApiKey", ""), ("AiConfig:OpenAIApiKey", "your-openai-key-here"),
        ("AiConfig:RiskInterpretationModel", ""), ("AiConfig:RiskInterpretationTimeoutSeconds", "0"),
        ("AiConfig:RiskInterpretationTimeoutSeconds", "301"), ("AiConfig:RiskInterpretationTimeoutSeconds", "abc") })
        await Fails<RiskInterpretationException>(() => new RiskInterpretationService(http, Config(overrideSetting)).InterpretAsync(request), "Configuración inválida/ausente");
    foreach (var invalid in new[] { request with { AgeYears = 17 }, request with { DebtRatio = double.NaN },
        request with { DefaultProbability = -1 }, request with { RiskLevel = "unknown" }, request with { PredictionHorizonMonths = 12 },
        request with { TargetEvent = "wrong" }, request with { ModelVersion = "texto no permitido" } })
        await Fails<RiskInterpretationException>(() => service.InterpretAsync(invalid), "Entrada inválida no llega a OpenAI");
    Check(httpCalls == before, "Sin llamadas ante configuración o entrada inválida");
    Environment.SetEnvironmentVariable("OPENAI_API_KEY", "env-test-key"); expectedKey = "env-test-key";
    await new RiskInterpretationService(http, Config(("AiConfig:OpenAIApiKey", ""))).InterpretAsync(request);
    Check(true, "Prioridad de OPENAI_API_KEY conservada");
    Environment.SetEnvironmentVariable("OPENAI_API_KEY", null); expectedKey = "test-risk-key";
    using var offline = new HttpClient(new TestHandler((_, _) => throw new HttpRequestException("detalle interno no visible")));
    var offlineError = await Fails<RiskInterpretationException>(() => new RiskInterpretationService(offline, Config()).InterpretAsync(request), "Fallo de conexión");
    Check(!offlineError.Message.Contains("detalle interno"), "No expone excepciones internas");
    using var slow = new HttpClient(new TestHandler(async (_, token) =>
    {
        await Task.Delay(5000, token);
        return new HttpResponseMessage(HttpStatusCode.OK);
    }));
    var timeoutError = await Fails<RiskInterpretationException>(() => new RiskInterpretationService(slow, Config()).InterpretAsync(request), "Timeout");
    Check(timeoutError.Message.Contains("tiempo de espera"), "Timeout distinguido de cancelación");
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    await Fails<OperationCanceledException>(() => service.InterpretAsync(request, cancelled.Token), "Cancelación explícita");

    var agent = new TestAgent();
    var vm = Vm(agent);
    Check(!vm.GenerateInterpretationCommand.CanExecute(null), "Sin evaluación no se puede generar");
    await vm.GenerateInterpretationAsync();
    Check(agent.Calls == 0, "Invocación directa no elude evaluación previa");
    await vm.EvaluateRiskAsync();
    Check(agent.Calls == 0 && !vm.HasInterpretation && vm.GenerateInterpretationCommand.CanExecute(null), "Generación manual, nunca automática");
    var assessment = vm.AssessmentResult!;
    Check(assessment.Id != Guid.Empty && assessment.ModelInput.DebtRatio == 0.35, "Evaluación conserva identificador y snapshot");
    var savedJson = JsonSerializer.Serialize(assessment);
    await vm.GenerateInterpretationAsync();
    Check(vm.HasInterpretation && vm.InterpretationResult!.AssessmentId == assessment.Id &&
        vm.CurrentApplication.InterpretationStatus == RiskInterpretationStatus.Available, "Interpretación asociada a evaluación original");
    Check(ReferenceEquals(assessment, vm.AssessmentResult) && JsonSerializer.Serialize(assessment) == savedJson, "IA no modifica resultado ni snapshot");
    Check(agent.LastInput!.AgeYears == assessment.ModelInput.AgeYears && agent.LastInput.DefaultProbability == assessment.ProbabilidadMorosidadGrave,
        "DTO de IA procede del snapshot y resultado almacenados");
    Check(vm.InterpretedInputsText.Contains("35") && !vm.InterpretedInputsText.Contains("Persona Privada"), "Valores descriptivos visibles desde snapshot sin identidad");
    Check(vm.InterpretedInputsText.Contains("35 %") && !vm.InterpretedInputsText.Contains("0,35"), "Ratio visible como porcentaje");
    var objectiveSnapshot = vm.ObjectiveVariables;
    Check(objectiveSnapshot.Count == 4 && objectiveSnapshot[1].Description.Contains("35 %"), "ViewModel presenta descripciones locales");
    var favorableSnapshot = vm.ObjectiveFavorableAspects;
    var attentionSnapshot = vm.ObjectiveRiskAspects;
    Check(favorableSnapshot.SequenceEqual(scenarios[1].Favorable) && attentionSnapshot.SequenceEqual(scenarios[1].Attention),
        "ViewModel presenta observaciones exactas desde instantánea, no desde OpenAI");
    Check(!vm.HasNoObjectiveFavorableAspects && !vm.HasNoObjectiveRiskAspects, "Estados de listas vacías proceden de C#");
    var notifications = new HashSet<string?>();
    vm.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
    Check(vm.IsMediumRisk && !vm.IsLowRisk && !vm.IsHighRisk, "Color corresponde a la clasificación original");
    vm.CommitmentsInput = "500000";
    Check(!vm.HasAssessment && !vm.HasInterpretation && !vm.GenerateInterpretationCommand.CanExecute(null), "Edición invalida ambas evaluaciones");
    Check(assessment.ModelInput.DebtRatio == 0.35, "La instantánea histórica no cambia al editar el formulario");
    Check(vm.ObjectiveVariables.Count == 0 && objectiveSnapshot[1].Description.Contains("35 %"), "Invalidación limpia descripción visible y conserva snapshot histórico");
    Check(vm.ObjectiveFavorableAspects.Count == 0 && vm.ObjectiveRiskAspects.Count == 0 &&
        vm.HasNoObjectiveFavorableAspects && vm.HasNoObjectiveRiskAspects &&
        favorableSnapshot.SequenceEqual(scenarios[1].Favorable) && attentionSnapshot.SequenceEqual(scenarios[1].Attention),
        "Invalidación limpia observaciones visibles y preserva las históricas");
    Check(new[] { nameof(vm.ObjectiveFavorableAspects), nameof(vm.ObjectiveRiskAspects),
        nameof(vm.HasNoObjectiveFavorableAspects), nameof(vm.HasNoObjectiveRiskAspects) }.All(notifications.Contains),
        "Enlaces de listas y estados reciben notificaciones de invalidación");

    foreach (var (probability, level, horizon, version) in new[]
    {
        (double.NaN, "Medio", 24, "gmsc-logreg-v1"), (0.2, "Otro", 24, "gmsc-logreg-v1"),
        (0.2, "Medio", 12, "gmsc-logreg-v1"), (0.2, "Medio", 24, "texto no permitido")
    })
    {
        var invalidAgent = new TestAgent();
        var invalidVm = Vm(invalidAgent);
        await invalidVm.EvaluateRiskAsync();
        invalidVm.CurrentApplication.Resultado = new RiskAssessment
        {
            ModelInput = assessment.ModelInput, ProbabilidadMorosidadGrave = probability, NivelRiesgo = level,
            HorizonteMeses = horizon, VersionModelo = version, EventoObjetivo = CreditRiskResponse.ExpectedTargetEvent
        };
        Check(!invalidVm.GenerateInterpretationCommand.CanExecute(null), "Metadata de evaluación inválida no habilita el botón");
        await invalidVm.GenerateInterpretationAsync();
        Check(invalidAgent.Calls == 0, "Metadata de evaluación inválida tampoco llega al agente por invocación directa");
    }

    foreach (var error in new Exception[] { new RiskInterpretationException("sin clave"), new RiskInterpretationException("HTTP 429"),
        new RiskInterpretationException("HTTP 503"), new RiskInterpretationException("tiempo de espera"), new InvalidDataException("contrato inválido"),
        new OperationCanceledException(), new Exception("detalle privado") })
    {
        var failing = new TestAgent { Error = error };
        var failedVm = Vm(failing);
        await failedVm.EvaluateRiskAsync();
        var ml = failedVm.AssessmentResult;
        var mlMessage = failedVm.CurrentApplication.EvaluationMessage;
        await failedVm.GenerateInterpretationAsync();
        Check(!failedVm.HasInterpretation && ReferenceEquals(ml, failedVm.AssessmentResult) &&
            failedVm.CurrentApplication.EvaluationStatus == CreditEvaluationStatus.Available && failedVm.CurrentApplication.EvaluationMessage == mlMessage,
            "Fallo del agente conserva ML y su estado");
        Check(failedVm.CurrentApplication.InterpretationStatus == RiskInterpretationStatus.Unavailable &&
            failedVm.GenerateInterpretationCommand.CanExecute(null), "Error permite reintento manual");
        Check(failedVm.ObjectiveFavorableAspects.SequenceEqual(scenarios[1].Favorable) &&
            failedVm.ObjectiveRiskAspects.SequenceEqual(scenarios[1].Attention), "Fallo generativo no altera observaciones locales");
        failing.Error = null;
        await failedVm.GenerateInterpretationAsync();
        Check(failedVm.HasInterpretation && failing.Calls == 2, "Reintento manual recupera interpretación");
    }
    var mismatched = new TestAgent { Transform = input => Fixtures.Result(input with { RiskLevel = "Alto" }) };
    var mismatchedVm = Vm(mismatched);
    await mismatchedVm.EvaluateRiskAsync();
    await mismatchedVm.GenerateInterpretationAsync();
    Check(!mismatchedVm.HasInterpretation && mismatchedVm.AssessmentResult?.NivelRiesgo == "Medio", "ViewModel vuelve a validar sourceResult sin confiar en implementaciones del servicio");

    foreach (var (label, edit) in new (string, Action<MainViewModel>)[]
    {
        ("edad", view => view.AgeInput = "36"), ("ingreso", view => view.IncomeInput = "1300000"),
        ("compromisos", view => view.CommitmentsInput = "500000"), ("atrasos30", view => view.Late30Input = "2"),
        ("atrasos60", view => view.Late60Input = "1"), ("monto", view => view.AmountInput = "2000000"),
        ("plazo", view => view.TermInput = "24"), ("nombre", view => view.CurrentCustomer.Nombre = "Otra Persona"),
        ("DNI", view => view.CurrentCustomer.Dni = "32123456"), ("documento eliminado", view => view.Documents.Clear()),
        ("reprocesamiento", view => view.Documents[0].BeginProcessing()),
        ("extracción nueva", view => view.Documents[0].CompleteProcessing(Financial())),
        ("nueva solicitud", view => view.NewApplicationCommand.Execute(null)),
        ("configuración IA", view => view.OnInterpretationConfigurationChanged())
    })
    {
        var completion = new TaskCompletionSource<RiskInterpretation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deferred = new TestAgent { Waiting = completion.Task }; // Ignora la cancelación deliberadamente.
        var pendingVm = Vm(deferred);
        await pendingVm.EvaluateRiskAsync();
        var pendingInput = RiskInterpretationRequest.FromAssessment(pendingVm.AssessmentResult!);
        var operation = pendingVm.GenerateInterpretationAsync();
        Check(pendingVm.IsInterpreting && pendingVm.CurrentApplication.InterpretationStatus == RiskInterpretationStatus.Generating, "Estado generando visible");
        await pendingVm.GenerateInterpretationAsync();
        Check(deferred.Calls == 1 && !pendingVm.GenerateInterpretationCommand.CanExecute(null), "No duplica solicitudes concurrentes");
        edit(pendingVm);
        Check(deferred.Token.IsCancellationRequested, "Solicita cancelación ante " + label);
        completion.SetResult(Fixtures.Result(pendingInput));
        await operation;
        Check(!pendingVm.HasInterpretation && !pendingVm.IsInterpreting, "Descarta interpretación anterior: " + label);
        Check(label == "configuración IA"
            ? pendingVm.ObjectiveFavorableAspects.SequenceEqual(scenarios[1].Favorable) && pendingVm.ObjectiveRiskAspects.SequenceEqual(scenarios[1].Attention)
            : pendingVm.ObjectiveFavorableAspects.Count == 0 && pendingVm.ObjectiveRiskAspects.Count == 0,
            "Observaciones siguen la vigencia de ML ante " + label);
    }
    var lateErrorCompletion = new TaskCompletionSource<RiskInterpretation>(TaskCreationOptions.RunContinuationsAsynchronously);
    var lateErrorVm = Vm(new TestAgent { Waiting = lateErrorCompletion.Task });
    await lateErrorVm.EvaluateRiskAsync();
    var lateErrorOperation = lateErrorVm.GenerateInterpretationAsync();
    lateErrorVm.AgeInput = "36";
    lateErrorCompletion.SetException(new RiskInterpretationException("old-error-marker"));
    await lateErrorOperation;
    Check(!lateErrorVm.CurrentApplication.InterpretationMessage.Contains("old-error-marker"), "Descarta también errores de versiones anteriores");

    var cancellationCompletion = new TaskCompletionSource<RiskInterpretation>(TaskCreationOptions.RunContinuationsAsynchronously);
    var cancellationAgent = new TestAgent { Waiting = cancellationCompletion.Task };
    var cancellationVm = Vm(cancellationAgent);
    await cancellationVm.EvaluateRiskAsync();
    var originalAssessment = cancellationVm.AssessmentResult;
    var cancelOperation = cancellationVm.GenerateInterpretationAsync();
    cancellationVm.CancelInterpretationCommand.Execute(null);
    Check(cancellationAgent.Token.IsCancellationRequested && cancellationVm.HasAssessment, "Cancelar solo cancela IA");
    cancellationCompletion.SetResult(Fixtures.Result(cancellationAgent.LastInput!));
    await cancelOperation;
    Check(!cancellationVm.HasInterpretation && ReferenceEquals(originalAssessment, cancellationVm.AssessmentResult), "Respuesta posterior a cancelar no aparece");

    var secondEvaluationCompletion = new TaskCompletionSource<RiskInterpretation>(TaskCreationOptions.RunContinuationsAsynchronously);
    var secondAgent = new TestAgent { Waiting = secondEvaluationCompletion.Task };
    var secondVm = Vm(secondAgent);
    await secondVm.EvaluateRiskAsync();
    var firstId = secondVm.AssessmentResult!.Id;
    var firstInterpretation = secondVm.GenerateInterpretationAsync();
    await secondVm.EvaluateRiskAsync(); // Mismos datos, nueva identidad de evaluación.
    Check(secondVm.AssessmentResult!.Id != firstId && secondAgent.Token.IsCancellationRequested, "Reevaluación con mismos datos cambia identificador y cancela IA");
    secondEvaluationCompletion.SetResult(Fixtures.Result(secondAgent.LastInput!));
    await firstInterpretation;
    Check(secondVm.HasAssessment && !secondVm.HasInterpretation, "No asocia respuesta a segunda evaluación");

    var expiredVm = Vm(new TestAgent(), data: Financial(today.AddDays(-90)));
    await expiredVm.EvaluateRiskAsync();
    await expiredVm.GenerateInterpretationAsync();
    clock.Today = today.AddDays(1);
    expiredVm.ValidateDocumentation();
    Check(!expiredVm.HasAssessment && !expiredVm.HasInterpretation, "Vencimiento documental invalida interpretación");
    clock.Today = today;

    var expiresDuring = new TaskCompletionSource<RiskInterpretation>(TaskCreationOptions.RunContinuationsAsynchronously);
    var expiresAgent = new TestAgent { Waiting = expiresDuring.Task };
    var expiresVm = Vm(expiresAgent, data: Financial(today.AddDays(-90)));
    await expiresVm.EvaluateRiskAsync();
    var expiresOperation = expiresVm.GenerateInterpretationAsync();
    clock.Today = today.AddDays(1);
    expiresDuring.SetResult(Fixtures.Result(expiresAgent.LastInput!));
    await expiresOperation;
    Check(!expiresVm.HasInterpretation && !expiresVm.HasAssessment, "Revalida vigencia antes de publicar interpretación");
    clock.Today = today;

    var blockedAgent = new TestAgent();
    var blockedVm = Vm(blockedAgent, data: new FinancialData
    {
        EmployeeFullName = null, EmployeeDni = null, EmployeeCuil = null, Employer = null,
        GrossIncome = null, NetIncome = null, ReceiptDate = null, EmploymentSeniorityMonths = null
    });
    await blockedVm.EvaluateRiskAsync();
    await blockedVm.GenerateInterpretationAsync();
    Check(blockedAgent.Calls == 0 && !blockedVm.HasAssessment && !blockedVm.HasInterpretation, "Pendientes documentales no llegan a agente");

    // Recorrido completo de aplicación + servicio HTTP controlado (sin cuenta ni cargos de OpenAI).
    content = originalJson;
    var integratedVm = Vm(service);
    await integratedVm.EvaluateRiskAsync();
    await integratedVm.GenerateInterpretationAsync();
    Check(integratedVm.HasInterpretation && integratedVm.AssessmentResult!.ProbabilidadMorosidadGrave == request.DefaultProbability,
        "Integración ViewModel → servicio → contrato JSON → UI conserva resultado original");
    var previousMl = integratedVm.AssessmentResult;
    status = HttpStatusCode.ServiceUnavailable;
    await integratedVm.GenerateInterpretationAsync();
    Check(!integratedVm.HasInterpretation && ReferenceEquals(previousMl, integratedVm.AssessmentResult), "Fallo HTTP real del servicio conserva ML");
    status = HttpStatusCode.OK;
    await integratedVm.GenerateInterpretationAsync();
    Check(integratedVm.HasInterpretation, "Reintento HTTP recupera servicio");

    if (args.Length == 2 && args[0] == "--integration")
    {
        using var pythonHttp = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        var pythonConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["CreditRiskApi:BaseUrl"] = args[1] }).Build();
        var realVm = Vm(service, new PythonCreditRiskService(pythonHttp, pythonConfig));
        await realVm.EvaluateRiskAsync();
        Check(realVm.HasAssessment, "FastAPI real devuelve resultado después de validación documental");
        content = Fixtures.Json(RiskInterpretationRequest.FromAssessment(realVm.AssessmentResult!));
        await realVm.GenerateInterpretationAsync();
        Check(realVm.HasInterpretation && Math.Abs(realVm.AssessmentResult!.ProbabilidadMorosidadGrave - 0.1164822345899684) < 1e-12,
            "ML real → interpretación HTTP controlada, sin cambiar baseline");
        Console.WriteLine("Ejemplo controlado (ML real; OpenAI sustituido por handler de prueba):");
        Console.WriteLine(realVm.InterpretationResult!.Summary);
        foreach (var (commitments, late30, late60, probabilityPercent, level) in new[]
        {
            ("180000", "0", "0", 5.71, "Bajo"), ("420000", "1", "0", 10.24, "Medio"), ("960000", "5", "3", 96.94, "Alto")
        })
        {
            var profileVm = Vm(service, new PythonCreditRiskService(pythonHttp, pythonConfig));
            profileVm.AgeInput = "40"; profileVm.CommitmentsInput = commitments;
            profileVm.Late30Input = late30; profileVm.Late60Input = late60;
            await profileVm.EvaluateRiskAsync();
            Check(profileVm.HasAssessment, "Perfil manual obtiene evaluación real");
            Check(Math.Round(profileVm.AssessmentResult!.ProbabilidadMorosidadGrave * 100, 2) == probabilityPercent &&
                profileVm.AssessmentResult.NivelRiesgo == level, "Porcentaje y nivel reales del caso " + level);
            content = Fixtures.Json(RiskInterpretationRequest.FromAssessment(profileVm.AssessmentResult));
            await profileVm.GenerateInterpretationAsync();
            Check(profileVm.HasInterpretation && profileVm.ObjectiveVariables[0].Description.Contains("40 años"),
                "Informe conserva descripción local y contextualización controlada");
            var expected = scenarios.Single(scenario => scenario.Late30.ToString() == late30 && scenario.Late60.ToString() == late60);
            Check(profileVm.ObjectiveFavorableAspects.SequenceEqual(expected.Favorable) &&
                profileVm.ObjectiveRiskAspects.SequenceEqual(expected.Attention), "Observaciones exactas para evaluación real " + level);
            Check(profileVm.HasNoObjectiveFavorableAspects == (expected.Favorable.Length == 0) &&
                profileVm.HasNoObjectiveRiskAspects == (expected.Attention.Length == 0), "Listas vacías sin inventar observaciones: " + level);
            Console.WriteLine($"Caso real: {probabilityPercent:N2} % / {level}");
        }
    }
    Console.WriteLine($"{checks} comprobaciones de interpretación satisfactorias. Sin llamadas reales a OpenAI.");
}
finally
{
    Environment.SetEnvironmentVariable("OPENAI_API_KEY", originalKey);
    File.Delete(receiptPath);
    Directory.Delete(temporary);
}

static class Fixtures
{
    public static string Json(RiskInterpretationRequest request) => JsonSerializer.Serialize(new
    {
        sourceResult = new { request.DefaultProbability, request.RiskLevel, request.PredictionHorizonMonths, request.TargetEvent, request.ModelVersion },
        summary = $"La solicitud presenta un nivel de riesgo {request.RiskLevel}. " +
            (request.LatePayments30To59DaysLast24Months == 0 && request.LatePayments60To89DaysLast24Months == 0
                ? "No se declaran atrasos en los intervalos de 30–59 y 60–89 días durante los últimos 24 meses."
                : "Presenta antecedentes de atrasos declarados en los intervalos informados que corresponde verificar."),
        analystConsiderations = new[] { "Confirmar qué gastos y obligaciones se incluyeron en los compromisos mensuales.",
            "Precisar el período de los atrasos declarados y verificar su correspondencia con los últimos veinticuatro meses." }
    }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    public static RiskInterpretation Result(RiskInterpretationRequest request) => JsonSerializer.Deserialize<RiskInterpretation>(Json(request))!;
}
sealed class LayoutItem(double height) : Avalonia.Controls.Control
{
    protected override Avalonia.Size MeasureOverride(Avalonia.Size availableSize) => new(availableSize.Width, height);
}
sealed class TestHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token);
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
sealed class TestExtraction(FinancialData data) : IDocumentExtractionService
{
    public Task<FinancialData> ExtractAsync(string text, CancellationToken cancellationToken = default) => Task.FromResult(data);
}
sealed class TestRisk : ICreditRiskService
{
    public Task<CreditRiskResponse> PredictAsync(CreditRiskRequest input, CancellationToken cancellationToken = default) => Task.FromResult(new CreditRiskResponse
    {
        DefaultProbability = 0.1164822345899684, ModelVersion = "gmsc-logreg-v1", PredictionHorizonMonths = 24,
        TargetEvent = CreditRiskResponse.ExpectedTargetEvent
    });
}
sealed class TestAgent : IRiskInterpretationService
{
    public int Calls { get; private set; }
    public RiskInterpretationRequest? LastInput { get; private set; }
    public CancellationToken Token { get; private set; }
    public Task<RiskInterpretation>? Waiting { get; set; }
    public Exception? Error { get; set; }
    public Func<RiskInterpretationRequest, RiskInterpretation>? Transform { get; set; }
    public Task<RiskInterpretation> InterpretAsync(RiskInterpretationRequest request, CancellationToken cancellationToken = default)
    {
        Calls++; LastInput = request; Token = cancellationToken;
        if (Error != null) throw Error;
        return Waiting ?? Task.FromResult(Transform?.Invoke(request) ?? Fixtures.Result(request));
    }
}
