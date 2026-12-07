# Interpretación descriptiva mediante IA

## Arquitectura

`MainViewModel` coordina `IRiskInterpretationService` → `RiskInterpretationService` → OpenAI Chat Completions con JSON Schema estricto. No se utilizan frameworks de agentes, herramientas, búsqueda, historial conversacional ni una segunda evaluación del riesgo.

Cada `RiskAssessment` conserva un `Id` local y el `ModelInput` de cuatro predictores realmente enviado a Python. Ese DTO es sellado, con propiedades init-only de valores simples. Editar el formulario no modifica la instantánea histórica. La interpretación se construye exclusivamente desde esa instantánea y el resultado almacenado.

El servicio tiene estado, cancelación y mensajes propios. En producción se inyecta explícitamente desde `App.axaml.cs`; el parámetro opcional del ViewModel permite conservar las suites anteriores sin introducir llamadas a IA.

El resultado ML, probabilidad, nivel, horizonte, evento y versión se muestran desde `AssessmentResult`. `sourceResult` controla correspondencia. El resumen menciona el nivel recibido y contextualiza el caso. Los textos visibles expresan el ratio como porcentaje, mientras el contrato conserva su decimal original.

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
  "summary": "La solicitud presenta un nivel de riesgo Medio. Presenta antecedentes de atrasos declarados en los intervalos informados que corresponde verificar.",
  "analystConsiderations": [
    "Confirmar qué gastos y obligaciones se incluyeron en los compromisos mensuales.",
    "Precisar el período de los atrasos declarados y verificar su correspondencia con los últimos veinticuatro meses."
  ]
}
```

Los tres campos son obligatorios. Se rechazan propiedades desconocidas y duplicadas en cada objeto, estructuras incorrectas, textos vacíos y datos incompatibles. El contrato excluye `variablesAnalysis`, `favorableAspects` y `riskAspects`: su presencia es un error de contrato. Resumen: hasta 1200 caracteres; entre una y tres consideraciones no vacías de hasta 600 caracteres cada una.

Las descripciones de los cuatro predictores y las dos listas de observaciones se generan en C# desde la instantánea de `RiskAssessment`, con textos declarativos neutrales, porcentajes y singular/plural. Las listas locales pueden estar vacías, sin inventar elementos para completarlas.

`sourceResult` debe coincidir con la evaluación original. Sus números se comparan como coeficiente y exponente decimales exactos mediante BigInteger, sin epsilon ni redondeo a double: `0.23`, `0.2300` y `2.3e-1` son equivalentes; `0.230000000000000001` es una alteración y se rechaza. Se aplica también al horizonte (`24`, `24.0`, `2.4e1`). Hay límites de longitud/profundidad para respuestas y números.

La respuesta válida se congela en colecciones de solo lectura. Fecha, modelo de IA utilizado, versión del prompt e identificador de evaluación son metadata local, no campos aceptados desde la salida de OpenAI.

## Prompt utilizado

Las secciones visuales de análisis de variables, aspectos favorables y aspectos que requieren atención utilizan `ObjectiveVariableDescriptionService` a través de `MainViewModel.ObjectiveVariables`, `ObjectiveFavorableAspects` y `ObjectiveRiskAspects`. El servicio recibe exclusivamente `RiskAssessment` y lee su `ModelInput` inmutable. Sus textos identifican datos declarados y no afirman verificación externa. No contiene juicios sobre edad, equilibrio financiero, dificultades ni contribuciones individuales. Su contenido no procede de OpenAI.

La respuesta de OpenAI tiene tres campos: `sourceResult`, `summary` y `analystConsiderations`. Las cinco secciones visuales se conservan: dos generativas y tres determinísticas. Las listas locales solo consideran los dos conteos de atrasos: cero genera una observación favorable limitada a ese intervalo; un conteo positivo genera un aspecto que requiere revisión, con su cantidad exacta, intervalo y últimos 24 meses. Edad y ratio nunca añaden ni alteran estas listas.

| Caso | Atrasos 30–59 / 60–89 | Observaciones favorables | Aspectos que requieren atención |
| --- | --- | --- | --- |
| Bajo, ratio 15 % | 0 / 0 | Ausencia declarada en cada uno de los dos intervalos | Ninguno |
| Medio, ratio 35 % | 1 / 0 | Ausencia declarada de atrasos de 60–89 días | Un atraso declarado de 30–59 días |
| Alto, ratio 80 % | 5 / 3 | Ninguna | Cinco atrasos declarados de 30–59 días y tres de 60–89 días |

Cada texto explicita los últimos 24 meses. Son observaciones descriptivas, no contribuciones matemáticas al resultado ML.

El texto exacto está en `Services/RiskInterpretationService.cs`, constante pública `Instructions`, versión `credit-risk-description-v4`. Forma el mensaje de sistema; el único mensaje de usuario contiene el JSON de nueve campos.

El prompt pide contexto útil y breve, sin limitarse a repetir números, y establece:

- Copiar `sourceResult` sin modificar probabilidad, clasificación, horizonte, evento ni versión.
- Mencionar el nivel de riesgo en un resumen breve e individual, sin repetir todos los datos ni las otras secciones.
- Mostrar el ratio de compromisos y gastos sobre ingresos brutos como porcentaje en los textos, manteniendo el decimal en el contrato.
- Describir únicamente los cuatro predictores y hechos proporcionados.
- No inventar pesos, importancia, contribuciones individuales, causalidad ni explicaciones matemáticas.
- No calificar edad o ratio como favorables/adversos, adecuados, equilibrados o excesivos.
- Distinguir ratio de compromisos/gastos de un ratio exclusivamente de deudas; no inferir capacidad de pago o ahorro.
- No inferir ausencia de todo historial de mora por un conteo cero en un intervalo.
- Identificar el historial como declarado, precisar los intervalos de mora y evitar inferir regularización, comportamientos personales o contribuciones individuales.
- Formular verificaciones concretas sobre la información disponible, incluida la composición de los compromisos y gastos declarados, sin inferir solvencia. Las limitaciones metodológicas se muestran en un texto fijo de evaluación.
- No aprobar, rechazar, recomendar otorgamiento ni presentar estimaciones como garantías.
- Incluir ejemplos concretos permitidos y prohibidos sobre edad, ratio, intervalos declarados y atribuciones matemáticas. Los valores de los ejemplos no autorizan a agregarlos a otros casos.
- No introducir identidad, documentación, monto, plazo, antigüedad ni otras variables no recibidas.
- Generar solo resumen y consideraciones. Reservar cantidades exactas, edad y cifras del ratio para las secciones determinísticas y evitar repeticiones entre textos.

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

- 819 comprobaciones de interpretación aisladas; 864 con FastAPI real y los tres perfiles de edad 40. Incluyen el prompt v4, las tres secciones locales, rechazo de las listas generativas del contrato anterior, invariancia de observaciones ante cambios de edad/ratio, los tres perfiles manuales y geometría de tarjetas en anchos de 512, 650 y 1000 unidades.
- 310 comprobaciones de procesamiento documental, incluido el PDF real con antigüedad explícita de 72 meses.
- 148 comprobaciones de validación documental.
- 236 comprobaciones crediticias aisladas; 239 con FastAPI real.
- 33 pruebas Python, incluyendo integridad de artefacto y consistencia con el pipeline.
- Compilación Avalonia/XAML sin errores ni advertencias.

Se cubren Bajo/Medio/Alto; nueve campos autorizados; JSON/metadata; representación numérica equivalente y alteraciones mínimas; vacíos/duplicados; credenciales; HTTP/conexión/timeout; cancelación; reintentos; ausencia de generación automática; concurrencia; invalidación por cada tipo de edición; nuevos Id de evaluación; vencimiento documental; descarte de errores antiguos y conservación del resultado ML.

Las pruebas Python requirieron ejecución fuera del sandbox por restricciones de permisos de sus archivos temporales. No se realizaron llamadas reales a OpenAI ni revisión visual interactiva de Avalonia.

## Casos manuales recomendados

### Verificación del prompt v4 y las observaciones locales

Secciones 1 y 2 conservan sus columnas. Las secciones 3, 4 y 5 utilizan el ancho completo. `Controls/ResponsiveGridPanel.cs` distribuye tarjetas de validación, análisis de variables y aspectos favorables/de atención según el ancho disponible. La etiqueta de riesgo mantiene texto y utiliza verde, ámbar o rojo.

Las seis combinaciones de texto/fondo de riesgo en temas claro y oscuro tienen contraste calculado entre 6,15:1 y 10,25:1. La geometría se comprueba mediante medición y disposición de controles Avalonia. La revisión visual interactiva sigue siendo una comprobación manual.

La sección de evaluación muestra el texto fijo aprobado sobre finalidad académica, validación adicional para Argentina y cautela con probabilidades elevadas. El informe individual se concentra en la solicitud.

Repetir los tres casos informados por el usuario con edad de 40 años y ratios decimales 0,15, 0,35 y 0,80, con atrasos 0/0, 1/0 y 5/3 respectivamente. Los resultados manuales informados fueron 5,71 % / Bajo, 10,24 % / Medio y 96,94 % / Alto. La suite usa estos valores redondeados como fixtures estructurales, sin certificar la calidad de futuras respuestas reales.

En la verificación de este incremento se consultó FastAPI real y se reprodujeron los tres porcentajes informados. Las respuestas de OpenAI se probaron mediante HTTP controlado. La revisión de redacción del prompt v4 con llamadas reales y la revisión visual interactiva están pendientes de ejecución manual. La validación estructural comprueba el contrato, los metadatos y el prompt enviado; no certifica la calidad semántica de futuras respuestas del proveedor.

Revisar en ventanas de 900, 1200 y 1366 píxeles, y en ambos temas, que las tarjetas se distribuyan o apilen sin recortes, que el ratio visible sea 15 %, 35 % u 80 % y que el resumen mencione el nivel correcto sin generalizar los intervalos de mora ni introducir causas o valoraciones demográficas.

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
11. Con 0/0 comprobar dos observaciones favorables y ninguna de atención; con 1/0, una en cada lista; con 5/3, ninguna favorable y dos de atención que conserven exactamente cinco y tres. Todas deben indicar intervalo y últimos 24 meses.
12. Confirmar que la edad y el ratio no aparecen como valoraciones favorables/adversas y que el agente solo contextualiza el resultado y sugiere verificaciones concretas. No debe atribuir contribuciones individuales ni confundir datos declarados con verificados.

## Límites y diferencias respecto de la propuesta

Este incremento incorpora el prompt v4 y las observaciones favorables/de atención en C#. La distribución visual se conserva y se adaptan únicamente los enlaces de datos de las dos listas y sus estados vacíos. Se mantienen comparación decimal exacta, cancelación e invalidación. Python, sus predictores, el contrato FastAPI, los umbrales, las reglas y el procesamiento documentales conservan su implementación.

La validación del esquema y `sourceResult` no certifica la fidelidad de todo el lenguaje natural. Un texto puede contener errores aunque su metadata coincida: requiere revisión humana y pruebas manuales con OpenAI real antes de la demostración. No se implementa un verificador semántico formal ni se usa otra IA para decidir si la respuesta es correcta.

Las limitaciones de calibración/representatividad del baseline y de extracción documental continúan vigentes. No se incorporan explicabilidad formal, fuentes externas, decisiones crediticias automáticas, OCR ni persistencia.
