using System.Diagnostics;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Tests.Infrastructure.Payloads;

public class MaskerSecondLookTests
{
    // The capture runs before sign-in and before the rate limiter, on bodies of up to 1 MiB, paths and query strings, and the same mask runs on every log line.
    [Theory]
    [InlineData(' ')]
    [InlineData('-')]
    public void ABodyThatSpacesAWordFromItsNumber_IsMaskedInTime(char filler)
    {
        PayloadSecretMasker.MaskPayload("ref 123456782");
        var body = string.Concat(Enumerable.Repeat($"ref{new string(filler, 36)}~123456782 ", 10));
        var watch = Stopwatch.StartNew();

        PayloadSecretMasker.MaskPayload(body);

        Assert.True(watch.ElapsedMilliseconds < 500, $"{body.Length} characters took {watch.ElapsedMilliseconds} ms.");
    }
}
