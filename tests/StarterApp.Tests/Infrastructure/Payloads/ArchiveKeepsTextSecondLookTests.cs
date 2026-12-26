using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Tests.Infrastructure.Payloads;

public class ArchiveKeepsTextSecondLookTests
{
    // The archive keeps a body in full but for what is private in it. A note that begins with a bracket is a note: it was neither cut nor JSON.
    [Theory]
    [InlineData("""{"note":"[1] Rang the customer, who agreed to $400 a week"}""")]
    [InlineData("""{"note":"[2026-12-26 10:14] Payment stopped at the customer's request"}""")]
    [InlineData("[2026-12-26 10:14] Payment stopped at the customer's request")]
    public void OrdinaryTextThatBeginsWithABracket_IsKeptWhole(string body)
    {
        PayloadSecretMasker.TryMaskPayload(body, out var masked, out var leftOut);

        Assert.Equal(body, masked);
        Assert.Null(leftOut);
    }
}
