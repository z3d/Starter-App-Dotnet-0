using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Tests.Infrastructure.Payloads;

public class TaxWordSecondLookTests
{
    // The word that says what the number beside it is may stand in a field that is masked itself. The masker before this one read it there.
    [Theory]
    [InlineData("""{"taxId":"TFN","value":"078051120"}""")]
    [InlineData("""{"value":78051120,"taxNumber":"Customer's TFN"}""")]
    public void ATaxWordInAFieldThatIsMasked_StillSaysWhatTheNumberBesideItIs(string body)
    {
        Assert.DoesNotContain("78051120", PayloadSecretMasker.MaskPayload(body), StringComparison.Ordinal);
    }
}
