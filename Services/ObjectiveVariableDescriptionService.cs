using System.Globalization;
using RiesgoFiscalApp.Models;

namespace RiesgoFiscalApp.Services;

public static class ObjectiveVariableDescriptionService
{
    // Observaciones descriptivas desde la instantánea, no contribuciones individuales al resultado ML.
    // Solo los conteos declarados de cada intervalo determinan estas listas; edad y ratio quedan fuera.
    public static IReadOnlyList<string> FavorableObservations(RiskAssessment assessment) => Observations(assessment, favorable: true);

    public static IReadOnlyList<string> AttentionObservations(RiskAssessment assessment) => Observations(assessment, favorable: false);

    private static IReadOnlyList<string> Observations(RiskAssessment assessment, bool favorable)
    {
        var input = assessment.ModelInput;
        var intervals = new[]
        {
            (Count: input.LatePayments30To59DaysLast24Months, Interval: "30–59"),
            (Count: input.LatePayments60To89DaysLast24Months, Interval: "60–89")
        };
        var observations = intervals
            .Where(item => favorable ? item.Count == 0 : item.Count > 0)
            .Select(item => DescribeArrears(item.Count, item.Interval) +
                (favorable ? string.Empty : " Corresponde revisar este antecedente declarado."))
            .ToArray();
        return Array.AsReadOnly(observations);
    }

    public static IReadOnlyList<InterpretationVariable> Describe(RiskAssessment assessment)
    {
        var input = assessment.ModelInput;
        var percentage = input.DebtRatio.ToString("0.##############################%", CultureInfo.GetCultureInfo("es-AR")).Replace("%", " %");
        return Array.AsReadOnly(new[]
        {
            new InterpretationVariable { Variable = "ageYears", Description = $"El solicitante declara tener {input.AgeYears} años." },
            new InterpretationVariable { Variable = "debtRatio", Description = $"Los compromisos y gastos mensuales declarados representan el {percentage} del ingreso bruto mensual declarado." },
            new InterpretationVariable { Variable = "latePayments30To59DaysLast24Months", Description = DescribeArrears(input.LatePayments30To59DaysLast24Months, "30–59") },
            new InterpretationVariable { Variable = "latePayments60To89DaysLast24Months", Description = DescribeArrears(input.LatePayments60To89DaysLast24Months, "60–89") }
        });
    }

    private static string DescribeArrears(int count, string interval) => count switch
    {
        0 => $"No se declaran atrasos de {interval} días durante los últimos 24 meses.",
        1 => $"Se declara un atraso de {interval} días durante los últimos 24 meses.",
        _ => $"Se declaran {count} atrasos de {interval} días durante los últimos 24 meses."
    };
}
