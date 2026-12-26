using System.Diagnostics;
using Microsoft.Extensions.Options;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Tests.Infrastructure.Payloads;

// The capture reads up to 1 MiB that anybody sent, before sign-in and before the rate limiter. A pattern that goes back over what it has read turns that into minutes, and a few requests stop the server.
[Collection(AloneOnTheMachine)]
public class PayloadPatternCostTests
{
    // Beside a thousand other tests a clock says more about them than about the pattern.
    public const string AloneOnTheMachine = "Alone on the machine";

    private const int Size = 1 << 20;

    // Generous for a busy machine: each takes well under a second alone, and one that goes back takes hours. A body of many small costs is held by a count and not by a clock (PayloadSecretMaskerTests, strings that only look like JSON).
    private static readonly TimeSpan Enough = TimeSpan.FromSeconds(30);

    // Each repeated to 1 MiB: what begins a match over and over, what could be split many ways, and what never ends.
    private static readonly string[] Repeated =
    [
        " ", "-", "a", "1", "a ", "1 ", "1-", "\"", "\\", "\n", "=a", "&a=", "&abc=", "\"a\":\"", "\"a\":\"\\\\", "\"a\" ", "\"{\",", "\"{}x}\",", "\"{\\\"a}\",", "\"[]\",", "\"[1,]\",", "\"\\ud800\",", "{\"a\":", "[", "[\"a\",", "0a", "a@", "a.", "a@a.", ".a@",
        "TFN", "TFN ", "no TFN ", "tax ", "tax file reference identification number ", "social  ", "social security ", "ref", "ref ", "ref no no no no ", "account 123456782 is ", "123456782 is his ",
        "ref                                    ~123456782 ", "ref------------------------------------~123456782 ", "123456782", "123456782 ", "123 456 782 ", "123.456.782 ", "TFN 123456782 ",
        "4111 1111 1111 1111 ", "1111-", "a1b2c3d4-", "12345678-1234-1234-1234-", "2026-12-26T0", "111-111    ", "[\"TFN\",\"123456782\"],", "１",
    ];

    public static TheoryData<string> Texts => [.. Repeated];

    [Theory]
    [MemberData(nameof(Texts))]
    public void EveryPatternOfTheCapture_ReadsAMegabyteOnce(string repeated)
    {
        var patterns = Patterns().ToList();
        Assert.True(patterns.Count > 10, $"The check is blind; it found only {string.Join(", ", patterns.Select(pattern => pattern.Name))}.");
        var text = Filled(repeated);
        foreach (var (name, pattern) in patterns)
            WithinReason(name, () => pattern.Count(text));
    }

    [Theory]
    [MemberData(nameof(Texts))]
    public async Task ABodyAPathAndAQueryOfAMegabyte_AreCapturedInTime(string repeated)
    {
        var store = new InMemoryPayloadArchiveStore();
        var options = Options.Create(new PayloadCaptureOptions());
        var sink = new PayloadCaptureSink(store, new JsonPayloadRedactor(options), TimeProvider.System, options, NullLogger<PayloadCaptureSink>.Instance);
        var text = Filled(repeated);
        foreach (var body in new[] { text, $"[{string.Concat(Enumerable.Repeat(repeated, Size / repeated.Length))}0]", JsonSerializer.Serialize(new { note = text, id = text }), $"{{\"note\":\"{text}" })
        {
            // One slow turn of a busy machine is not a slow body.
            var elapsed = await CaptureAsync();
            if (elapsed > Enough)
                elapsed = await CaptureAsync();
            Assert.True(elapsed < Enough, $"The capture of 1 MiB of '{repeated}' took {elapsed.TotalSeconds:0.0} s.");

            async Task<TimeSpan> CaptureAsync()
            {
                var watch = Stopwatch.StartNew();
                await sink.CaptureAsync(new PayloadCaptureRequest
                {
                    Channel = "http",
                    Operation = "POST /" + text[..8192],
                    ContentType = "application/json",
                    Payload = body,
                    Metadata = new Dictionary<string, string> { ["path"] = "/" + text[..8192], ["queryString"] = "?" + text[..8192] },
                }, CancellationToken.None);
                return watch.Elapsed;
            }
        }
    }

    // The masks on every log line, the library's own among them; a path or a refused value reaches one before anybody is signed in.
    [Theory]
    [MemberData(nameof(Texts))]
    public void ALogLineOfWhatSomebodySent_IsMaskedInTime(string repeated)
    {
        using var logger = Logging.SensitiveLogMaskingTests.BuildApiLogger([]);
        var text = Filled(repeated)[..65536];

        WithinReason("the log's masks", () => logger.Information("Refused {Value}", text));
    }

    private static IEnumerable<(string Name, Regex Pattern)> Patterns()
    {
        const BindingFlags any = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        var types = new[] { typeof(PayloadSecretMasker).Assembly, typeof(IApplicationMarker).Assembly }.SelectMany(assembly => assembly.GetTypes()).Where(type => type.Namespace?.EndsWith(".Payloads", StringComparison.Ordinal) == true && !type.Name.Contains('<', StringComparison.Ordinal));
        foreach (var type in types)
        {
            foreach (var field in type.GetFields(any).Where(field => field.FieldType == typeof(Regex)))
                yield return ($"{type.Name}.{field.Name}", (Regex)field.GetValue(null)!);
            foreach (var method in type.GetMethods(any).Where(method => method.ReturnType == typeof(Regex) && method.GetParameters().Length == 0))
                yield return ($"{type.Name}.{method.Name}", (Regex)method.Invoke(null, null)!);
        }
    }

    private static string Filled(string repeated) => string.Concat(Enumerable.Repeat(repeated, Size / repeated.Length + 1))[..Size];

    private static void WithinReason(string what, Action read)
    {
        var watch = Stopwatch.StartNew();
        var finished = Task.Run(read);
        Assert.True(finished.Wait(Enough), $"{what} was still reading after {watch.Elapsed.TotalSeconds:0.0} s.");
    }
}
