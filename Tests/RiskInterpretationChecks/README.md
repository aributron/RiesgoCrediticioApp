# Interpretación descriptiva mediante IA

## Arquitectura

`MainViewModel` coordina `IRiskInterpretationService` → `RiskInterpretationService` → OpenAI Chat Completions con JSON Schema estricto. No se utilizan frameworks de agentes, herramientas, búsqueda, historial conversacional ni una segunda evaluación del riesgo.

Cada `RiskAssessment` conserva un `Id` local y el `ModelInput` de cuatro predictores realmente enviado a Python. Ese DTO es sellado, con propiedades init-only de valores simples. Editar el formulario no modifica la instantánea histórica. La interpretación se construye exclusivamente desde esa instantánea y el resultado almacenado.

El servicio tiene estado, cancelación y mensajes propios. En producción se inyecta explícitamente desde `App.axaml.cs`; el parámetro opcional del ViewModel permite conservar las suites anteriores sin introducir llamadas a IA.

El resultado ML, probabilidad, nivel, horizonte, evento y versión se siguen mostrando desde `AssessmentResult`. `sourceResult` es únicamente un control de correspondencia y no alimenta ninguna etiqueta numérica de la interfaz. Las instrucciones piden no duplicar esos resultados en la narrativa.

## Configuración y uso

Se reutiliza la credencial existente: `OPENAI_API_KEY` tiene prioridad sobre `AiConfig:OpenAIApiKey`. No es necesario copiar ni mostrar la clave. Agregar estas opciones a la sección `AiConfig` de `appsettings.json` si se quieren explicitar o ajustar los valores predeterminados:

```json
"RiskInterpretationModel": "gpt-4o",
"RiskInterpretationTimeoutSeconds": 60
```

El timeout admite enteros entre 1 y 300 segundos. Estas opciones son independientes de las de extracción documental. Se reutiliza el HttpClient de OpenAI, sin modificar headers por defecto; cada request lleva su propia autorización y token de cancelación. Se envía `store: false` y un máximo de 2000 tokens de salida; esto no constituye una garantía sobre todas las políticas de retención del proveedor.

Con FastAPI iniciado, completar y validar la documentación, obtener la predicción y pulsar **Generar interpretación**. La generación es exclusivamente manual. El mismo botón permite reintentar después de un error; **Cancelar** cancela solo la interpretación.

Sin configuración de OpenAI o ante fallo del agente, el resultado ML permanece disponible. No se utilizan respuestas simuladas en la aplicación.

## Contrato de entrada

Solo se envían estos nueve campos, nunca los modelos completos de solicitud, solicitante o documento:

```json
{
  "ageYears": 35,
  "debtRatio": 0.35,
  "latePayments30To59DaysLast24Months": 1,
  "latePayments60To89DaysLast24Months": 0,
  "defaultProbability": 0.1164822345899684,
  "riskLevel": "Medio",
  "predictionHorizonMonths": 24,
  "targetEvent": "delinquency_90_days_or_more",
  "modelVersion": "gmsc-logreg-v1"
}
```

No se envían nombre, DNI, CUIL, empleador, ingresos absolutos, archivos, texto documental, monto solicitado, plazo, antigüedad laboral ni identificadores locales de solicitud/evaluación.

## Contrato de salida y ejemplo controlado

Este ejemplo es una respuesta de prueba, no una generación real de OpenAI. La entrada con FastAPI real conserva el baseline aprobado; el handler de OpenAI se sustituye solo en las pruebas:

```json
{
  "sourceResult": {
    "defaultProbability": 0.1164822345899684,
    "riskLevel": "Medio",
    "predictionHorizonMonths": 24,
    "targetEvent": "delinquency_90_days_or_more",
    "modelVersion": "gmsc-logreg-v1"
  },
  "summary": "La estimación orienta la revisión del caso y expresa incertidumbre sobre un evento futuro. Debe contextualizarse con las limitaciones del baseline académico.",
  "variablesAnalysis": [
    {
      "variable": "ageYears",
      "description": "La edad sitúa el perfil declarado, sin permitir atribuirle una contribución individual al resultado."
    },
    {
      "variable": "debtRatio",
      "description": "El ratio reúne obligaciones y gastos habituales sobre ingreso bruto; por sí solo no determina capacidad de pago."
    },
    {
      "variable": "latePayments30To59DaysLast24Months",
      "description": "Conviene contextualizar los atrasos declarados, sin inferir su causa ni su contribución al modelo."
    },
    {
      "variable": "latePayments60To89DaysLast24Months",
      "description": "Este intervalo describe solo una parte del historial y no sustituye información crediticia externa."
    }
  ],
  "favorableAspects": [
    "No se declaran atrasos en el intervalo de mayor duración informado; esto no garantiza cumplimiento futuro."
  ],
  "riskAspects": [
    "Los atrasos declarados requieren revisar su contexto y la calidad de la información disponible."
  ],
  "analystConsiderations": [
    "El historial es declarado y no fue verificado mediante fuentes externas.",
    "La interpretación no determina el aporte de cada variable ni sustituye la revisión del analista."
  ]
}
```

Todos los campos son obligatorios. Se rechazan propiedades desconocidas y duplicadas en cada objeto, estructuras incorrectas, textos vacíos y datos incompatibles. Se exige exactamente un análisis por cada predictor. Resumen: hasta 1200 caracteres; descripciones y elementos: hasta 600; máximo tres elementos por lista. Las listas de aspectos favorables/de atención pueden estar vacías, pero debe existir al menos una consideración para el analista.

`sourceResult` debe coincidir con la evaluación original. Sus números se comparan como coeficiente y exponente decimales exactos mediante BigInteger, sin epsilon ni redondeo a double: `0.23`, `0.2300` y `2.3e-1` son equivalentes; `0.230000000000000001` es una alteración y se rechaza. Se aplica también al horizonte (`24`, `24.0`, `2.4e1`). Hay límites de longitud/profundidad para respuestas y números.

La respuesta válida se congela en colecciones de solo lectura. Fecha, modelo de IA utilizado, versión del prompt e identificador de evaluación son metadata local, no campos aceptados desde la salida de OpenAI.

## Prompt utilizado

El texto exacto está en `Services/RiskInterpretationService.cs`, constante pública `Instructions`, versión `credit-risk-description-v1`. Forma el mensaje de sistema; el único mensaje de usuario contiene el JSON de nueve campos.

El prompt pide contexto útil y breve, sin limitarse a repetir números, y establece:

- Copiar `sourceResult` sin modificar probabilidad, clasificación, horizonte, evento ni versión.
- Mantener los resultados numéricos y la clasificación en la tarjeta original de C#, evitando duplicarlos en la narrativa.
- Describir únicamente los cuatro predictores y hechos proporcionados.
- No inventar pesos, importancia, contribuciones individuales, causalidad ni explicaciones matemáticas.
- No calificar edad o ratio como favorables/adversos sin evidencia o criterios proporcionados.
- Distinguir ratio de compromisos/gastos de un ratio exclusivamente de deudas; no inferir capacidad de pago o ahorro.
- No inferir ausencia de todo historial de mora por un conteo cero en un intervalo.
- Recordar que el historial es declarado y que el baseline histórico externo no demuestra validación argentina ni calibración uniforme.
- No aprobar, rechazar, recomendar otorgamiento ni presentar estimaciones como garantías.
- No introducir identidad, documentación, monto, plazo, antigüedad ni otras variables no recibidas.
- Permitir listas vacías y limitar extensión de las cinco secciones.

La aplicación añade una aclaración fija: **Interpretación descriptiva generada mediante Inteligencia Artificial. No constituye una explicación matemática del modelo y requiere revisión del analista.**

La implementación sigue el mecanismo existente de JSON Schema estricto documentado en [OpenAI Structured Outputs](https://developers.openai.com/api/docs/guides/structured-outputs?api-mode=chat). El cumplimiento del esquema no demuestra exactitud semántica.

## Vigencia, concurrencia y errores

Para generar se requieren formulario válido, evaluación ML disponible y documentación vigente con comprobaciones esenciales completas. Se vuelve a comprobar antes de enviar y antes de publicar la interpretación.

Cambiar datos, adjuntar/quitar documentos, reprocesar, recibir otra extracción, iniciar otra evaluación, crear otra solicitud o cambiar la configuración invalida/cancela la interpretación. Una evaluación nueva recibe otro Id aunque tenga los mismos predictores. Se cotejan Id de solicitud, Id de evaluación y revisiones locales para descartar respuestas y errores antiguos, incluso si el servicio ignora cancelación.

Solo puede existir una generación en curso. La edición y las operaciones documentales siguen disponibles según el estado habitual de la aplicación; invalidan el agente cuando corresponda. Si una implementación del servicio ignora cancelación, se espera a que termine antes de habilitar otra generación, evitando consultas duplicadas.

Se distinguen credenciales/configuración ausentes o inválidas, HTTP 401/403/429/otros errores, conexión fallida, timeout, cancelación, rechazo del modelo, respuesta truncada, JSON inválido y contrato incompatible. Se muestra **Interpretación no disponible** con reintento manual. El agente nunca escribe sobre el resultado, estado o mensaje ML al fallar. No se registran cuerpos, credenciales ni contenidos completos del caso.

## Pruebas automatizadas

Desde la raíz, ejecutar secuencialmente para no compilar simultáneamente el mismo proyecto Avalonia:

```powershell
dotnet build --no-restore
dotnet run --project Tests/RiskInterpretationChecks/RiskInterpretationChecks.csproj
dotnet run --project Tests/DocumentProcessingChecks/DocumentProcessingChecks.csproj
dotnet run --project Tests/DocumentValidationChecks/DocumentValidationChecks.csproj
dotnet run --project Tests/CreditRiskChecks/CreditRiskChecks.csproj
```

Desde `ml_service/`:

```powershell
.\.venv\Scripts\python.exe -m unittest discover -s tests -v
```

Con FastAPI local iniciado, desde la raíz:

```powershell
dotnet run --project Tests/CreditRiskChecks/CreditRiskChecks.csproj -- --integration http://127.0.0.1:8000
dotnet run --project Tests/RiskInterpretationChecks/RiskInterpretationChecks.csproj -- --integration http://127.0.0.1:8000
```

El modo integración de interpretación consume FastAPI real, pero sustituye OpenAI por un handler HTTP controlado. No lee ni envía credenciales reales: la suite usa una clave ficticia y restaura la variable de entorno al terminar. No consume créditos de OpenAI.

Resultados comprobados:

- 716 comprobaciones de interpretación aisladas; 725 al incluir FastAPI real.
- 194 comprobaciones de procesamiento documental.
- 148 comprobaciones de validación documental.
- 236 comprobaciones crediticias aisladas; 239 con FastAPI real.
- 33 pruebas Python, incluyendo integridad de artefacto y consistencia con el pipeline.
- Compilación Avalonia/XAML sin errores ni advertencias.

Se cubren Bajo/Medio/Alto; nueve campos autorizados; JSON/metadata; representación numérica equivalente y alteraciones mínimas; vacíos/duplicados; credenciales; HTTP/conexión/timeout; cancelación; reintentos; ausencia de generación automática; concurrencia; invalidación por cada tipo de edición; nuevos Id de evaluación; vencimiento documental; descarte de errores antiguos y conservación del resultado ML.

Las pruebas Python requirieron ejecución fuera del sandbox por restricciones de permisos de sus archivos temporales. No se realizaron llamadas reales a OpenAI ni revisión visual interactiva de Avalonia.

## Casos manuales recomendados

1. Obtener una evaluación con documentación vigente y comprobar que no se llama automáticamente al agente.
2. Pulsar **Generar interpretación**: observar progreso y cinco secciones; contrastar su contenido con los predictores originales y el resultado.
3. Repetir con perfiles que produzcan Bajo, Medio y Alto, sin modificar umbrales ni forzar probabilidades del modelo.
4. Verificar que la narrativa aporta contexto sin atribuir causalidad, importancia individual ni recomendar aprobar/rechazar.
5. Pulsar varias veces durante la consulta: debe existir una sola solicitud.
6. Cancelar; editar un predictor; quitar o reprocesar un recibo durante la generación: no debe aparecer una interpretación anterior.
7. Reevaluar los mismos datos: se debe requerir una interpretación nueva, asociada a otro Id de evaluación.
8. Probar clave ausente/inválida o desconexión: ML debe permanecer visible; corregir configuración y reintentar.
9. Cambiar configuración del agente: invalida la interpretación y conserva ML si la documentación sigue vigente.
10. Revisar legibilidad y contraste en temas claro y oscuro, incluidas listas vacías y mensajes largos.

## Límites y diferencias respecto de la propuesta

Se conserva el alcance aprobado. Se añade comparación decimal exacta para representaciones equivalentes, botón explícito de cancelación y la instrucción de no duplicar resultados ML en la prosa. No cambian Python, sus predictores, el contrato FastAPI, los umbrales ni las reglas documentales.

La validación del esquema y `sourceResult` no certifica la fidelidad de todo el lenguaje natural. Un texto puede contener errores aunque su metadata coincida: requiere revisión humana y pruebas manuales con OpenAI real antes de la demostración. No se implementa un verificador semántico formal ni se usa otra IA para decidir si la respuesta es correcta.

Las limitaciones de calibración/representatividad del baseline y de extracción documental continúan vigentes. No se incorporan explicabilidad formal, fuentes externas, decisiones crediticias automáticas, OCR ni persistencia.
