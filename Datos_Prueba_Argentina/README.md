# Documentación sintética para pruebas

Los documentos y sus datos se generaron artificialmente con fines académicos para probar y demostrar la evaluación de solicitudes de crédito personal. Los casos representan a personas físicas que trabajan en relación de dependencia.

| Caso | Documentos | Uso |
| --- | --- | --- |
| García | [Recibo de marzo de 2026](03_Dependencia_Garcia/Recibo_Sueldo_Garcia_03_2026.pdf) y [declaración PEP](03_Dependencia_Garcia/DDJJ_PEP_Garcia_NoEsPEP.pdf) | El recibo permite demostrar el procesamiento documental. La declaración acompaña el caso como material de referencia. |
| Molina | [Recibo de noviembre de 2026](04_Dependencia_Molina/Recibo_Sueldo_Molina_Noviembre_2026.pdf) | El recibo se usa en la [prueba de regresión de procesamiento documental](../Tests/DocumentProcessingChecks/README.md). |

Usar estos archivos como material de prueba. Durante la extracción documental, la aplicación envía a OpenAI el texto extraído del recibo.
