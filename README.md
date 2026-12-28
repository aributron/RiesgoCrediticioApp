# Solución inteligente para la evaluación de riesgo crediticio mediante Inteligencia Artificial

**Trabajo Final de Grado — Licenciatura en Tecnología de la Información**  
**Autor:** Ariel Butrón · **Universidad de Palermo** · 2026

## Descripción

Prueba de concepto (PoC) desarrollada para asistir a una fintech en la evaluación de solicitudes de créditos personales. La solución integra el procesamiento inteligente de documentación financiera, la validación de consistencia de la información, un modelo predictivo de Machine Learning y un agente de Inteligencia Artificial generativa.

Su objetivo es centralizar la información necesaria para el análisis, automatizar parcialmente tareas manuales y presentar una estimación del riesgo crediticio de forma comprensible para el analista.

**La solución no aprueba ni rechaza créditos automáticamente. La decisión final permanece bajo intervención humana.**

![Evaluación crediticia e interpretación de resultados en la aplicación](docs/images/evaluacion-crediticia.png)

*Evaluación de un escenario simulado de la PoC. Captura de elaboración propia del Trabajo Final de Grado.*

## Funcionalidades principales

- Registro de información personal, laboral, financiera y crediticia declarada por el solicitante.
- Carga de recibos de sueldo en PDF con texto embebido, extracción de su contenido y estructuración de datos mediante IA.
- Validación de consistencia entre los datos declarados y los obtenidos de la documentación, sin reemplazar la información original.
- Bloqueo de la evaluación frente a inconsistencias críticas o comprobaciones esenciales pendientes.
- Estimación de la probabilidad de morosidad grave mediante un modelo de Machine Learning.
- Asignación de un nivel de riesgo bajo, medio o alto mediante umbrales configurables.
- Presentación descriptiva de variables y observaciones mediante reglas determinísticas e interpretación en lenguaje natural mediante IA generativa.

## Flujo funcional

![Diagrama BPMN del proceso de evaluación crediticia](docs/images/flujo-bpmn.png)

*Diagrama de elaboración propia del Trabajo Final de Grado.*

El analista registra los datos y adjunta la documentación. La solución extrae, normaliza y valida la información antes de habilitar la evaluación predictiva. Una vez obtenida la estimación, el analista puede solicitar una interpretación generativa y revisar el resultado.

## Arquitectura tecnológica

La arquitectura separa las responsabilidades de la aplicación de escritorio, el servicio de Machine Learning y los servicios de IA generativa.

```mermaid
flowchart LR
    A["Analista"] --> B["Aplicación de escritorio<br/>C# · .NET 8 · Avalonia"]
    B --> C["Procesamiento documental<br/>PdfPig"]
    C --> D["API de OpenAI<br/>Extracción estructurada"]
    D --> B
    B --> E["Validación y preparación<br/>Reglas C#"]
    E -->|"HTTP / JSON"| F["FastAPI<br/>Servicio Python"]
    F --> G["Modelo de regresión logística<br/>scikit-learn"]
    G --> F
    F -->|"Probabilidad estimada"| B
    B --> H["API de OpenAI<br/>Interpretación generativa"]
    H --> B
    B --> I["Resultado para revisión humana"]
```

| Componente | Tecnologías y responsabilidades |
| --- | --- |
| Aplicación de escritorio | C#, .NET 8 y Avalonia. Interfaz, captura de datos, validaciones, preparación de variables, asignación del nivel de riesgo y coordinación de servicios. |
| Procesamiento documental | PdfPig y API de OpenAI. Extracción del texto de los PDF e identificación y estructuración de datos relevantes. |
| Modelo predictivo | Python, scikit-learn y regresión logística con regularización L2. Estimación de la probabilidad de morosidad grave. |
| Servicio de inferencia | FastAPI. Exposición del modelo mediante el endpoint `POST /v1/predict`. |
| Interpretación de resultados | Reglas determinísticas en C# y API de OpenAI. Presentación de observaciones y contextualización en lenguaje natural. |

La IA generativa no interviene en el cálculo de la probabilidad ni en la asignación del nivel de riesgo. Su interpretación es descriptiva: no constituye una explicación matemática o causal de la predicción.

## Modelo de Machine Learning

El modelo estima la probabilidad de que el solicitante incurra en una situación de morosidad grave de 90 días o más dentro de un horizonte de 24 meses.

Se entrenó una regresión logística con regularización L2 sobre la [copia OpenML 45577](https://www.openml.org/d/45577) del dataset de la [competencia original Give Me Some Credit de Kaggle](https://www.kaggle.com/competitions/GiveMeSomeCredit/overview). Los permisos de redistribución no se han verificado. Los reportes por fila quedan excluidos de Git y pueden regenerarse localmente siguiendo las [instrucciones de reproducción](ml_service/README.md#reproducción).

### Datos y entrenamiento

| Indicador | Valor |
| --- | ---: |
| Registros originales | 150.000 |
| Registros utilizados tras la depuración | 118.412 |
| Proporción de casos positivos en la población utilizada | 6,93 % |
| Conjunto de entrenamiento | 82.888 |
| Conjunto de validación | 17.762 |
| Conjunto de prueba | 17.762 |

La separación fue aleatoria y estratificada, en proporciones aproximadas de 70 %, 15 % y 15 %. El conjunto de validación se utilizó para la selección del hiperparámetro de regularización por log loss; el conjunto de prueba se mantuvo separado de la selección y del entrenamiento.

### Variables predictoras

- Edad del solicitante.
- Compromisos financieros y gastos mensuales respecto de los ingresos brutos mensuales.
- Cantidad de atrasos de 30 a 59 días en los últimos 24 meses.
- Cantidad de atrasos de 60 a 89 días en los últimos 24 meses.

El monto solicitado, el plazo del crédito y la antigüedad laboral no intervienen en el modelo predictivo de esta PoC.

### Resultados cuantitativos

| Métrica | Validación | Prueba |
| --- | ---: | ---: |
| ROC-AUC | 0,7651 | **0,7750** |
| Average precision | 0,2893 | 0,2739 |
| Brier score | 0,0571 | 0,0582 |
| Log loss | 0,2163 | 0,2186 |

El ROC-AUC de 0,775 en prueba refleja una capacidad de discriminación superior a la de un predictor constante (0,500). No equivale a un porcentaje de aciertos ni demuestra que las probabilidades estén perfectamente calibradas.

![Curvas ROC y precisión-recall del modelo](ml_service/reports/discrimination_curves.png)

*Gráfico de elaboración propia del Trabajo Final de Grado, generado a partir de los resultados del modelo.*

La documentación completa del entrenamiento, la evaluación, la comparación con el predictor constante y las limitaciones de calibración se encuentra disponible en el [informe de resultados](ml_service/reports/RESULTS.md).

### Niveles de riesgo

| Nivel | Probabilidad estimada |
| --- | --- |
| Bajo | Menor al 10 % |
| Medio | Desde el 10 % hasta menos del 25 % |
| Alto | Igual o superior al 25 % |

Los umbrales se definieron para el alcance académico y pueden configurarse en la aplicación. No representan una política crediticia bancaria validada.

### Escenarios funcionales de la PoC

Durante las pruebas de integración se evaluaron tres escenarios con información simulada. Se utilizó FastAPI real para obtener las probabilidades y respuestas controladas de OpenAI para comprobar la integración con el componente de interpretación. Los datos de entrada y las comprobaciones están en la [documentación de pruebas de interpretación](Tests/RiskInterpretationChecks/README.md#casos-manuales-recomendados).

| Escenario | Probabilidad estimada | Nivel asignado |
| --- | ---: | --- |
| 1 | 5,71 % | Bajo |
| 2 | 10,24 % | Medio |
| 3 | 96,94 % | Alto |

Estos escenarios verifican el funcionamiento del flujo y la asignación de niveles de riesgo. No constituyen una validación estadística de las probabilidades individuales.

## Instalación y ejecución local

### Requisitos

- Git.
- SDK de .NET 8.
- Python 3.12, conforme a la documentación del servicio de ML.
- Una clave propia de la API de OpenAI para la extracción documental y la interpretación generativa. Estas operaciones requieren conexión a Internet y pueden generar cargos de API.

### 1. Obtener el proyecto

```powershell
git clone https://github.com/aributron/RiesgoCrediticioApp.git
cd RiesgoCrediticioApp
```

### 2. Configurar e iniciar el servicio de Machine Learning

Los siguientes comandos están orientados a Windows (PowerShell). Desde la raíz del repositorio:

```powershell
cd ml_service
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements-api.lock.txt
.\.venv\Scripts\python.exe -m uvicorn api.main:app --host 127.0.0.1 --port 8000 --workers 1 --no-access-log
```

Mantener esta terminal abierta mientras se utiliza la aplicación. El servicio utiliza el artefacto del modelo incluido en el repositorio; no es necesario volver a entrenarlo para la inferencia.

Consultar el [README del servicio ML](ml_service/README.md) y la [documentación de la API](ml_service/api/README.md) para conocer su contrato, dependencias y procedimientos de reproducción.

### 3. Configurar y ejecutar la aplicación .NET

Abrir una segunda terminal en la raíz del repositorio. Se recomienda configurar la clave mediante la variable de entorno `OPENAI_API_KEY` en esa sesión. La aplicación le da prioridad sobre `AiConfig.OpenAIApiKey`. En PowerShell, ingresar la clave sin mostrarla en pantalla ni dejarla escrita en el comando:

```powershell
$env:OPENAI_API_KEY = (Get-Credential -UserName 'OpenAI' -Message 'Ingresá tu clave de API en el campo de contraseña').GetNetworkCredential().Password
```

Para personalizar la configuración local, crear una copia del archivo de ejemplo si todavía no existe:

```powershell
if (-not (Test-Path appsettings.json)) {
    Copy-Item appsettings.Example.json appsettings.json
}
```

Si se usa `appsettings.json`:

- Usar `AiConfig.OpenAIApiKey` como alternativa a la variable de entorno cuando sea necesario.
- Mantener `CreditRiskApi.BaseUrl` en `http://127.0.0.1:8000` para una ejecución local.
- Conservar los valores de ejemplo de las validaciones y los umbrales para reproducir el alcance académico.

Mantener `appsettings.json` fuera del repositorio. La compilación puede copiar este archivo a la carpeta de salida. Antes de compartir una compilación, verificar que no incluya credenciales y evitar distribuirla si las contiene.

```powershell
dotnet restore RiesgoFiscalApp.csproj
dotnet run --project RiesgoFiscalApp.csproj
```

### 4. Reproducir el flujo de evaluación

1. Registrar los datos de una solicitud simulada de un trabajador en relación de dependencia.
2. Adjuntar un recibo de sueldo de prueba en PDF con texto embebido.
3. Procesar el documento y verificar la consistencia de la información.
4. Ejecutar la evaluación de riesgo cuando las comprobaciones esenciales estén completas.
5. Solicitar la interpretación generativa y revisar los resultados.

Los [casos de prueba García y Molina](Datos_Prueba_Argentina/README.md) representan a personas físicas en relación de dependencia. Todos sus documentos y datos fueron generados artificialmente con fines académicos.

## Estructura del repositorio

```text
RiesgoCrediticioApp/
├── Controls/                 # Controles de interfaz
├── Models/                   # Modelos de datos
├── Services/                 # Servicios y lógica de aplicación
├── ViewModels/               # Estado y comportamiento de la interfaz
├── Tests/                    # Pruebas de la aplicación
├── Datos_Prueba_Argentina/   # Material de prueba
├── ml_service/
│   ├── api/                  # Servicio FastAPI
│   ├── artifacts/            # Modelo entrenado y metadatos
│   ├── credit_risk/          # Preparación, modelo y evaluación
│   ├── training/             # Entrenamiento reproducible
│   ├── reports/              # Métricas, gráficos y resultados
│   └── tests/                # Pruebas del servicio y del modelo
├── docs/images/              # Evidencia visual de la PoC
├── appsettings.Example.json  # Configuración de ejemplo
└── RiesgoFiscalApp.csproj    # Proyecto .NET
```

## Alcance y limitaciones

- La PoC se orienta a créditos personales de personas físicas en relación de dependencia.
- El procesamiento documental admite recibos de sueldo mensuales en PDF con texto embebido. No incluye reconocimiento óptico de caracteres (OCR) ni comprobación de autenticidad documental.
- El modelo se entrenó con un conjunto de datos histórico externo, sin una validación específica para la población argentina
- El historial de atrasos es declarado para la demostración académica. En producción sería necesario obtenerlo de fuentes crediticias verificadas.
- La solución no calcula el monto máximo a otorgar ni decide la aprobación o el rechazo del crédito. No constituye un sistema bancario productivo.
- Durante el procesamiento documental, la aplicación transmite a OpenAI el texto extraído de los recibos de sueldo. Usar únicamente documentación sintética para las demostraciones y evaluar las medidas de privacidad y seguridad antes de procesar información real.

## Líneas futuras de desarrollo

- Ampliar el procesamiento documental para incorporar otros documentos financieros y OCR.
- Evaluar algoritmos alternativos, técnicas de explicabilidad y calibración de probabilidades.
- Incorporar fuentes externas de información financiera y crediticia.
- Validar el modelo con datos representativos de la población objetivo, incluyendo análisis de sesgos y desempeño.
- Evolucionar la arquitectura hacia un entorno productivo, contemplando persistencia, seguridad, escalabilidad, auditoría y monitoreo del modelo.

## Documentación técnica

- [Servicio de Machine Learning: entrenamiento y reproducción](ml_service/README.md).
- [Servicio de inferencia: contrato de la API](ml_service/api/README.md).
- [Informe de resultados y limitaciones del modelo](ml_service/reports/RESULTS.md).
- [Dataset Give Me Some Credit](https://www.openml.org/d/45577).

---

Desarrollado por **Ariel Butrón** como Trabajo Final de Grado de la Licenciatura en Tecnología de la Información, Universidad de Palermo, 2026.
