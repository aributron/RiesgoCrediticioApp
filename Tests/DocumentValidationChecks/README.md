# Validación documental determinística

Esta etapa compara datos declarados e información extraída, sin sobrescribir ninguno. Evalúa consistencia, no autenticidad del recibo ni existencia de una identidad en registros externos. La revisión humana continúa como **Pendiente de revisión**.

## Ejecución

Desde la raíz del repositorio, ejecutar secuencialmente:

```powershell
dotnet build --no-restore
dotnet run --project Tests/DocumentValidationChecks/DocumentValidationChecks.csproj
dotnet run --project Tests/DocumentProcessingChecks/DocumentProcessingChecks.csproj
dotnet run --project Tests/CreditRiskChecks/CreditRiskChecks.csproj
```

Las suites comparten el proyecto Avalonia; evitar compilarlas simultáneamente sobre el mismo `obj/`.

Regresión Python, desde `ml_service/`:

```powershell
.\.venv\Scripts\python.exe -m unittest discover -s tests -v
```

Con FastAPI local iniciado, desde la raíz:

```powershell
dotnet run --project Tests/CreditRiskChecks/CreditRiskChecks.csproj -- --integration http://127.0.0.1:8000
```

Las pruebas de reglas usan fecha fija y servicios controlados. No llaman a OpenAI ni a Python. La suite documental prueba el lector PdfPig real con PDFs sintéticos. El modo integración crediticia sí consulta el modelo real por HTTP, con extracción documental controlada.

Resultados de esta implementación:

- 148 comprobaciones de validación documental satisfactorias.
- 194 comprobaciones de procesamiento documental satisfactorias.
- 236 comprobaciones de riesgo aisladas; 239 al incluir FastAPI real.
- 33 pruebas Python satisfactorias, incluyendo integridad del artefacto y consistencia con el pipeline directo.
- Compilación Avalonia/XAML correcta. No se realizó revisión visual interactiva ni extracción real con OpenAI.

En la integración HTTP, después de superar la validación documental, el request `ageYears=35`, `debtRatio=0.35`, atrasos `1/0` conservó la probabilidad `0.1164822345899684`, nivel **Medio**, modelo `gmsc-logreg-v1` y horizonte de 24 meses.

## Configuración

Agregar esta sección a `appsettings.json` si se quieren explicitar o ajustar los valores predeterminados. No es necesario reemplazar las secciones existentes ni las credenciales.

```json
"DocumentValidation": {
  "IncomeTolerancePercent": 5,
  "MaxReceiptAgeDays": 90,
  "FutureReceiptToleranceDays": 0,
  "IncomeRoundingToleranceAmount": 0.01
}
```

Son parámetros académicos, no políticas crediticias de una entidad financiera. Se exige tolerancia porcentual entre 0 y 100, días enteros entre 0 y 36500 y redondeo entre 0 y 1 ARS. Una configuración inválida queda pendiente y bloquea ML. La configuración se recarga sin reiniciar la aplicación.

## Reglas

- Nombres: normalización de mayúsculas, acentos, espacios, puntuación y orden de palabras; se conservan repeticiones y la letra Ñ. Nombres completos distintos son críticos; parciales, abreviados, vacíos o con caracteres ambiguos quedan pendientes. No hay comparación difusa.
- DNI: siete u ocho dígitos ASCII, con puntos, espacios o guiones opcionales; se normaliza a ocho posiciones, conservando la distinción entre ausencia y cero. Se rechaza un DNI compuesto solo por ceros. La comprobación es de formato y coincidencia, no de existencia.
- CUIL del trabajador: once dígitos, separadores habituales, prefijo personal admitido (20, 23, 24 o 27) y checksum módulo 11. No se utiliza el CUIT del empleador. Solo un CUIL técnicamente válido puede aportar su componente DNI a la comparación. Un identificador presente pero inválido deja pendiente la comprobación, incluso si el otro identificador coincide.
- Identificadores válidos diferentes del declarado, o DNI y CUIL válidos contradictorios dentro del recibo: críticos.
- Ingresos: `abs(declarado - extraído) / extraído * 100`, con el bruto extraído positivo como denominador. La comparación no se redondea; una diferencia exactamente del 5 % está admitida. Una diferencia superior es crítica. Un valor faltante queda pendiente, sin declararlo contradictorio.
- Bruto positivo; neto no negativo ni mayor al bruto salvo redondeo configurado. Neto cero se conserva. Neto ausente: pendiente no esencial.
- Vigencia: hasta 90 días inclusive; fecha futura fuera de tolerancia: crítica. Un recibo antiguo genera advertencia; si todos están vencidos, falta una referencia vigente y se bloquea. Fecha ausente en cualquier recibo: pendiente esencial, ya que podría ser el más reciente.
- Antigüedad: ausencia genera advertencia; negativa o mayor a la edad declarada en meses es crítica. No se exige antigüedad mínima. Retrocesos o saltos superiores al tiempo transcurrido entre recibos del mismo empleador generan advertencias; se emplea un margen de dos meses para esa comprobación orientativa.
- Empleador ausente: pendiente no esencial; distintos empleadores: advertencia. Cambios históricos del bruto: advertencia, sin exigir igualdad con el ingreso declarado actual.

## Múltiples recibos y habilitación

Todos los adjuntos deben estar disponibles y procesados. Se compara identidad en todos, incluso los antiguos. Se usa la fecha más reciente como referencia de ingresos, sin elegir el recibo que mejor coincide, sumar ni promediar.

Si varios recibos tienen la fecha más reciente y los campos extraídos difieren, la referencia queda pendiente. El analista debe revisar los originales, identificar el recibo mensual ordinario, quitar los complementos o archivos incorrectos y volver a validar. Si son equivalentes, se utiliza uno solo y se advierte la duplicación. No se consideran equivalentes solo por tener el mismo bruto.

Para evaluar se requiere formulario válido, referencia vigente e inequívoca, nombre comparable, identificador comparable, bruto positivo y ausencia de críticas o pendientes esenciales. Identidad ausente en cualquier recibo también bloquea. Empleador, neto o antigüedad ausentes no bloquean por sí solos. Las advertencias no bloquean y siguen visibles.

La comprobación se ejecuta al cambiar datos o documentos, con **Validar documentación**, antes de enviar a ML y antes de publicar la respuesta. Un temporizador de un minuto actualiza vigencia y disponibilidad local durante la sesión. Cambiar la configuración revalida; cambiar el contexto invalida la evaluación previa.

Editar datos relevantes, agregar/quitar documentos, comenzar un reprocesamiento o recibir una extracción nueva limpia el resultado ML y cancela/descarta respuestas anteriores. Las suscripciones de documentos eliminados se liberan. El estado humano de revisión es independiente.

## Casos manuales recomendados

Usar recibos de prueba, mensuales ordinarios en ARS, PDF con texto, con fecha relativa al día de ejecución. Para comprobar los límites exactamente conviene un recibo de bruto 1.200.000 ARS.

| Caso | Resultado esperado |
|---|---|
| Declarar identidad e ingreso coincidentes y procesar PDF vigente | Habilita ML; continúa revisión humana pendiente. |
| Cambiar orden, acentos o espacios del nombre; DNI con puntos | Mantiene coincidencia de datos completos. |
| Declarar otro nombre completo o DNI | Crítica visible; botón bloqueado. |
| Recibo sin nombre, DNI/CUIL, bruto o fecha | Pendiente esencial; sin acusación de contradicción. |
| CUIL con checksum incorrecto | Pendiente; nunca coincidencia verificada. |
| Bruto documental 1.200.000 y declarado 1.260.000 | Diferencia exactamente 5 %: permite continuar. |
| Bruto documental 1.200.000 y declarado 1.260.000,01 | Crítica por superar tolerancia. |
| Neto mayor al bruto en más de 0,01 ARS | Crítica por incoherencia interna. |
| Recibo de hace exactamente 90 días / de hace 91 | Vigente / advertencia más referencia vigente pendiente. |
| Recibo fechado mañana, tolerancia 0 | Crítica por fecha futura. |
| Recibo actual correcto y uno histórico de otra persona | Bloquea por identidad histórica. |
| Recibos de meses distintos y brutos distintos | El más reciente es referencia; advertencia de variación. |
| Dos recibos de fecha más reciente con datos diferentes | Ambigüedad pendiente con instrucciones para resolver. |
| Corregir lo declarado o quitar/reemplazar un recibo | Revalida y habilita si se resuelven los bloqueos. |
| Evaluar y luego reprocesar, cambiar datos o quitar un recibo | Desaparece inmediatamente el resultado anterior. |
| PDF sin texto o inválido | Mensaje de procesamiento; evaluación bloqueada, sin OCR. |
| Documentación válida y FastAPI detenido | Evaluación no disponible; sin respaldo simulado. |

## Limitaciones

La extracción generativa puede equivocarse aunque cumpla el esquema. Las reglas no verifican autenticidad, identidad externa, vínculo laboral ni moneda/período mediante fuentes externas. Se supone recibo mensual ordinario en ARS; aguinaldo, ajustes, pagos quincenales, complementos y múltiples empleos requieren revisión, sin consolidación automática.

Los nombres parciales y los empates de referencia deben resolverse corrigiendo lo declarado o aportando documentación suficiente; no existe botón para ignorar bloqueos. La antigüedad sigue siendo extraída y solo tiene comprobaciones básicas/orientativas en C#.

Se detecta desaparición del PDF local, pero no se certifica su integridad ni se vigilan cambios de contenido externos. Si se reemplaza un archivo en disco, debe reprocesarse desde la aplicación.

La predicción sigue usando exclusivamente los cuatro predictores declarados; las tolerancias y umbrales de riesgo son independientes. No se modifican el artefacto, entrenamiento, API, variables ni clasificación de riesgo del baseline.

La interpretación IA posterior es manual y depende de la evaluación ML vigente. Invalidar esa evaluación invalida también su interpretación; las reglas de este incremento documental permanecen sin cambios. Ver `Tests/RiskInterpretationChecks/README.md` para el flujo y las pruebas nuevas.
