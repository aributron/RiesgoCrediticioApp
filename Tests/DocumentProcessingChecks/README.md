# Comprobaciones del procesamiento documental

Desde la raíz del proyecto:

```powershell
dotnet run --project Tests/DocumentProcessingChecks/DocumentProcessingChecks.csproj
```

La suite es una aplicación de consola sin paquetes de pruebas adicionales. Genera PDF sintéticos temporales con PdfPig y utiliza respuestas HTTP controladas: no consume créditos ni envía documentos a OpenAI.

Comprueba lectura, documentos sin texto, archivos inválidos o ausentes, contrato JSON de ocho campos (identidad y finanzas), campos nulos, errores HTTP, conexión, timeout, reprocesamiento, estados y separación de los datos declarados. También comprueba bloqueo previo a extracción, corrección del ingreso declarado e invalidación del resultado al reprocesar. El servicio crediticio se sustituye exclusivamente en estas pruebas por una respuesta controlada.

La extracción valida estructura y tipos. Los valores numéricos negativos no se corrigen ni se descartan silenciosamente: las reglas de consistencia los clasifican después como hallazgos críticos. Los identificadores se extraen como cadenas y se validan mediante reglas C#.

La antigüedad se solicita al modelo según las reglas del prompt; estas pruebas no certifican la exactitud de un modelo real.

## Prueba manual de extracción real

Copiar `appsettings.Example.json` a `appsettings.json`, completar `AiConfig:OpenAIApiKey` y mantener un modelo con soporte de JSON Schema estricto. Alternativamente, definir `OPENAI_API_KEY` en el entorno del proceso (tiene prioridad sobre el archivo).

El timeout de extracción se configura con `AiConfig:DocumentExtractionTimeoutSeconds` (1–300 segundos; predeterminado 60). La aplicación inicia sin clave; la extracción y la interpretación mediante OpenAI requieren credenciales. La interpretación tiene modelo/timeout propios y no modifica este servicio de extracción.

Ejecutar `dotnet run --project RiesgoFiscalApp.csproj`, adjuntar un recibo PDF con texto y pulsar **Procesar recibo**. Verificar los ocho campos contra el documento original. Los valores nulos deben verse como **No obtenido**, el resultado como **Pendiente de revisión**, y el ingreso declarado debe permanecer intacto. La sección **Validación de documentación** muestra los hallazgos antes de habilitar ML.

Repetir con un PDF sin texto y con un PDF inválido. No deben producir una llamada al modelo de extracción. Los datos extraídos son de solo lectura; las comprobaciones esenciales pendientes impiden consultar ML.

Estas pruebas no consumen la API Python ni implementan OCR, revisión aprobada, persistencia ni interpretación crediticia. Las reglas se verifican en Tests/DocumentValidationChecks y la integración ML en Tests/CreditRiskChecks.

La nueva interpretación se verifica por separado en `Tests/RiskInterpretationChecks`; estas comprobaciones documentales continúan sin generar contenido mediante IA ni consumir créditos reales.

