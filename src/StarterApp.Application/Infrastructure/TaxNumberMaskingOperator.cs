using StarterApp.ServiceDefaults.Payloads;
using Serilog.Enrichers.Sensitive;

namespace StarterApp.Application.Infrastructure;

// The payload archive's own mask, for every ordinary log line.
public sealed class TaxNumberMaskingOperator : IMaskingOperator
{
    public MaskingResult Mask(string input, string mask)
    {
        var masked = PayloadSecretMasker.MaskTaxNumbers(input);
        return ReferenceEquals(masked, input) || masked == input ? MaskingResult.NoMatch : new MaskingResult { Match = true, Result = masked };
    }
}
