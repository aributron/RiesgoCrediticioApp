using RiesgoFiscalApp.Models;

namespace RiesgoFiscalApp.Services;

public interface IRiskInterpretationService
{
    Task<RiskInterpretation> InterpretAsync(RiskInterpretationRequest request, CancellationToken cancellationToken = default);
}
