# Comprobaciones del procesamiento documental

Desde la raíz del proyecto:

```powershell
dotnet run --project Tests/DocumentProcessingChecks/DocumentProcessingChecks.csproj
```

La suite es una aplicación de consola sin paquetes de pruebas adicionales. Genera PDF sintéticos temporales y lee también el PDF de Molina mediante el servicio PdfPig real. Las respuestas HTTP de OpenAI son controladas y no consumen créditos ni envían documentación a una cuenta externa.

Comprueba lectura, documentos sin texto, archivos inválidos o ausentes, contrato JSON de nueve campos de extracción, campos nulos, errores HTTP, conexión, timeout, reprocesamiento, estados y separación de los datos declarados. También comprueba bloqueo previo a extracción, corrección del ingreso declarado e invalidación del resultado al reprocesar. El servicio crediticio se sustituye exclusivamente en estas pruebas por una respuesta controlada.

La extracción valida estructura y tipos. Los valores numéricos negativos no se corrigen ni se descartan silenciosamente: las reglas de consistencia los clasifican después como hallazgos críticos. Los identificadores se extraen como cadenas y se validan mediante reglas C#.

OpenAI devuelve `employmentSeniorityText` (fragmento literal) y `employmentStartDate` (fecha ISO o null), junto a identidad, empleador, bruto, neto y fecha del recibo. No devuelve meses calculados. `DocumentExtractionService` transforma esta respuesta en el mismo FinancialData de ocho campos, resolviendo EmploymentSeniorityMonths con EmploymentSeniorityService.

La evidencia de antigüedad se reconoce junto a la etiqueta documental `Antigüedad` o `Antigüedad laboral`, incluyendo conceptos salariales que indiquen años o meses. Se normalizan mayúsculas, Unicode, espacios, saltos, caracteres de formato y paréntesis equivalentes. Se tolera que PdfPig concatene etiquetas y valores. Las cifras aisladas, edades y los importes salariales no constituyen evidencia de antigüedad. Se comparan todos los valores temporales reconocidos en esos contextos, aunque OpenAI devuelva un fragmento parcial, diferente o ausente.

Se reconocen meses, años, años con meses adicionales y equivalencias entre paréntesis en ambos órdenes. «6 años (72 meses)» y «72 meses (6 años)» producen 72. Un fragmento de OpenAI sin respaldo se distingue de una contradicción presente en el documento. Ante valores documentales distintos o equivalencias contradictorias, la antigüedad queda pendiente con el motivo y no se sustituye por un cálculo.

Cuando falta evidencia explícita verificable y no hay contradicciones reconocidas, el cálculo utiliza ingreso y emisión del recibo. Ambas fechas deben estar disponibles, aparecer con sus etiquetas en el PDF y coincidir con los valores extraídos. Fechas distintas, invertidas o no verificables dejan el campo pendiente. Se restan los meses calendario y se descuenta un mes cuando el día de emisión es menor que el día de ingreso. Esto implica, por ejemplo, cero meses completos entre 31 de enero y 28 de febrero. Nunca se utiliza la fecha actual.

`ResolveDetailed` devuelve meses, estado y diagnóstico. `Resolve` conserva la firma anterior y devuelve los meses o null. Los problemas complementarios de antigüedad o fecha de ingreso (incluidos campos ausentes o mal formados en la respuesta) conservan los demás campos extraídos. Los tipos y la estructura de los campos centrales siguen siendo validados. No se agregan reglas de bloqueo documental.

FinancialData conserva el motivo en metadata local `EmploymentSeniorityMessage`, excluida de JSON. El documento sigue como procesado, muestra `Pendiente de revisión` en antigüedad y añade el motivo al mensaje existente. Identidad, ingresos y vigencia siguen sujetos a sus comprobaciones habituales. El caso de antigüedad pendiente con datos esenciales correctos puede continuar; DNI distinto, ingresos inconsistentes y recibo vencido siguen bloqueados.

OpenAI sigue estructurando el documento y proponiendo las fechas. El reconocimiento temporal de C# cubre formatos numéricos y etiquetas conocidos, no todo lenguaje natural. Las comprobaciones no certifican autenticidad ni exactitud de toda la extracción. Formatos no reconocidos o ambiguos requieren revisión.

Resultado actual: 310 comprobaciones satisfactorias. Se cubren equivalencias y Unicode, concatenaciones, signos negativos, ausencia de evidencia, citas incorrectas de IA, fechas respaldadas, contradicciones, preservación de los campos esenciales, presentación pendiente y controles de bloqueo.

## Regresión del PDF real

El archivo `Datos_Prueba_Argentina/04_Dependencia_Molina/Recibo_Sueldo_Molina_Noviembre_2026.pdf` forma parte de la regresión. Debe estar disponible al ejecutar la suite. El servicio PdfPig devuelve literalmente el segmento `Antigüedad laboral6 años (72 meses)Categoría`, que antes era rechazado por los límites de palabra de la comparación literal.

Se verifican 72 meses como valor explícito prioritario, ingreso 01/11/2020 y emisión 30/11/2026. Se prueba también una variante del texto real sin las expresiones de antigüedad para comprobar el cálculo con el formato real de ambas fechas. El recorrido PDF real → texto PdfPig → servicio de extracción utiliza una respuesta HTTP controlada y obtiene 72 meses. Esta prueba no certifica una llamada real a OpenAI.

## Prueba manual de extracción real

Copiar `appsettings.Example.json` a `appsettings.json`, completar `AiConfig:OpenAIApiKey` y mantener un modelo con soporte de JSON Schema estricto. Alternativamente, definir `OPENAI_API_KEY` en el entorno del proceso (tiene prioridad sobre el archivo).

El timeout de extracción se configura con `AiConfig:DocumentExtractionTimeoutSeconds` (1–300 segundos; predeterminado 60). La aplicación inicia sin clave; la extracción y la interpretación mediante OpenAI requieren credenciales. La interpretación tiene modelo/timeout propios y no modifica este servicio de extracción.

Ejecutar `dotnet run --project RiesgoFiscalApp.csproj`, adjuntar un recibo PDF con texto y pulsar **Procesar recibo**. Verificar los ocho campos contra el documento original. Los valores nulos generales se muestran como **No obtenido**. La antigüedad no resuelta se muestra como **Pendiente de revisión**, con su motivo en el mensaje documental. El ingreso declarado debe permanecer intacto. La sección **Validación de documentación** muestra los hallazgos antes de habilitar ML.

Repetir con un PDF sin texto y con un PDF inválido. No deben producir una llamada al modelo de extracción. Los datos extraídos son de solo lectura; las comprobaciones esenciales pendientes impiden consultar ML.

Reprocesar el PDF de Molina con OpenAI real y confirmar 72 meses. Revisar también un recibo con «72 meses» explícitos, otro con «6 años (72 meses)», otro solo con ingreso/emisión y uno con «6 años (73 meses)». Los dos primeros deben mostrar 72, el tercero los meses completos respaldados y el último antigüedad pendiente con el motivo de contradicción, conservando los demás datos. Confirmar la información contra el PDF original.

Estas pruebas no consumen la API Python ni implementan OCR, revisión aprobada, persistencia ni interpretación crediticia. Las reglas se verifican en Tests/DocumentValidationChecks y la integración ML en Tests/CreditRiskChecks.

La nueva interpretación se verifica por separado en `Tests/RiskInterpretationChecks`; estas comprobaciones documentales continúan sin generar contenido mediante IA ni consumir créditos reales.

