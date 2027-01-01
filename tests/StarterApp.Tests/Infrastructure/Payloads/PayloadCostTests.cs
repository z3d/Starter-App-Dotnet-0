using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Options;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Tests.Infrastructure.Payloads;

// A body of up to 1 MiB is read before sign-in, so its sender chooses it. Rather than the bodies somebody thought of, this makes them out of every short unit that means something to the reader, alone, in pairs and mixed, repeated and nested, and holds each to a time and to the memory it asks for.
// The gate reads the same bodies every time. New ones are made at night (made-bodies.yml), and one that costs too much is kept here in Found.
[Collection(PayloadPatternCostTests.AloneOnTheMachine)]
public class PayloadCostTests
{
    // The seeds to read, handed to the process that reads them.
    private const string Seeds = "PAYLOAD_COST_SEEDS";

    // How many new seeds to make bodies of. Set at night alone.
    private const string AtNight = "PAYLOAD_COST_NEW_SEEDS";

    // The number of that night's run: each has seeds of its own, and the same run again has the same ones.
    private const string Night = "PAYLOAD_COST_RUN";

    private const int Megabyte = 1 << 20;
    private const int Shapes = 8;

    // A seed that cost too much, from the night's output, with the day and the reason.
    private static readonly int[] Found = [];

    // Counted: all that is allocated, though most is let go at once, against the body's own size in memory. A body is read once, and so is each string of JSON in it, four deep: five readings. A reading makes the text of the bytes, looks for five things (pairs, names, cards, named numbers, bare numbers) and writes the text anew for each that it finds, twice over as the builder's and as the text, and a mask may be twice as long as what it hides: ten times.
    private const int Readings = 5;
    private const int TimesAReading = 10;
    private const int TimesTheBody = Readings * TimesAReading;

    // And the log's copy, the search for what the body is about, and the record: each a reading of the masked body, which may be three times the body ("pin":1 hides one digit behind twelve letters).
    private const int TimesTheBodyForTheWholeCapture = TimesTheBody + (3 * 3 * TimesAReading);

    // Under half a second alone; one that goes back over what it read takes hours.
    private static readonly TimeSpan Enough = TimeSpan.FromSeconds(10);

    private static readonly string[] Units =
    [
        " ", "\n", "\t", "\u00A0", "\uFEFF", "\u200B", "a", "1", "0", "-", "_", ".", ",", ":", "=", "&", "?", "%", "+", "*", "@", "#", ";", "'", "\"", "\\", "/", "{", "}", "[", "]", "(", ")", "<", "$", "\u00E9", "\uFF11", "\uD800", "\uDC00",
        "\\\"", "\\\\", "\\n", "\\u0061", "\\u0022", "\\ud800", "null", "true",
        "\"a\":", "\"a\":1,", "\"\",", "\"a\",", "{},", "[],", "1,", "{\"a\":", "[\"a\",", "data:", "data: {\"a\":1}\n",
        "\"pin\":1,", "\"password\":", "\"password\":\"x\",", "\"token\":{", "\"token\":[", "password=x&", "\"tfn\":", "\"tfn\":1,", "\"TFN\",", "TFN ", "TFN 123456782 ", "account ", "ref ", "\"123456782\",", "123456782,", "123456782", "123 456 782 ", "4111111111111111 ", "a@b.co ",
        "\"{}\",", "\"[1]\",", "\"[1,]\",", "\"{\\\"a\\\":1}\",", "\"{\\\"pin\\\":\\\"1\\\"}\",",
    ];

    [Fact]
    public async Task NoBodyOfAMegabyte_CostsMoreThanAFewTimesItself()
    {
        if (Environment.GetEnvironmentVariable(Seeds) is { } given)
        {
            await MakeAndReadAsync([.. given.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(seed => int.Parse(seed, CultureInfo.InvariantCulture))]);
            return;
        }

        await InAProcessOfItsOwnAsync([.. Enumerable.Range(1, 60), .. Found], TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task NoNewBody_CostsMoreThanAFewTimesItself()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable(AtNight), NumberStyles.None, CultureInfo.InvariantCulture, out var count))
            Assert.Skip($"New bodies are made at night; set {AtNight} to how many.");
        Assert.True(int.TryParse(Environment.GetEnvironmentVariable(Night), NumberStyles.None, CultureInfo.InvariantCulture, out var night), $"Set {Night} to the number of the run.");
        await InAProcessOfItsOwnAsync([.. Enumerable.Range(checked(night * count) + 1000, count)], TimeSpan.FromMinutes(45));
    }

    private static async Task InAProcessOfItsOwnAsync(int[] seeds, TimeSpan patience)
    {
        var start = new ProcessStartInfo("dotnet", ["exec", typeof(PayloadCostTests).Assembly.Location, "-method", $"{typeof(PayloadCostTests).FullName}.{nameof(NoBodyOfAMegabyte_CostsMoreThanAFewTimesItself)}"]) { RedirectStandardError = true, RedirectStandardOutput = true };
        start.Environment[Seeds] = string.Join(',', seeds);
        // 384 MiB, so what goes wrong in it ends that process and takes nothing from the rest of the machine.
        start.Environment["DOTNET_GCHeapHardLimit"] = "0x18000000";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var end = new CancellationTokenSource(patience);
        try
        {
            await process.WaitForExitAsync(end.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill();
        }

        Assert.True(process.HasExited && process.ExitCode == 0, $"Seeds {seeds.Min()} to {seeds.Max()}. Put a seed named below in Found. The process ended badly: {string.Concat((await errors + await output).Take(4000))}");
        // Seen to have read them, and not to have found no test to run.
        Assert.Contains("Total: 1,", await output, StringComparison.Ordinal);
    }

    private static async Task MakeAndReadAsync(int[] seeds)
    {
        var dear = new List<string>();
        // Every unit and every pair of them, each in one shape and small: one that grows with its square is over the limit here already.
        for (var one = 0; one < Units.Length; one++)
        {
            await CaptureAsync(Shaped([Units[one]], one % Shapes, 1 << 17), Units[one], dear);
            for (var other = 0; other < Units.Length; other++)
                Read(Shaped([Units[one], Units[other]], (one + other) % Shapes, 1 << 13), Units[one] + Units[other], dear);
        }

        // 39 times its size, the dearest found on 26 December 2026: a mask in a string, four deep.
        Read(Shaped(["TFN 123456782 ", "{"], 6, Megabyte), "TFN 123456782 {", dear);
        foreach (var seed in seeds)
        {
            var (units, shape) = MadeOf(seed);
            Read(Shaped(units, shape, Megabyte), $"seed {seed}: {string.Join('|', units.Distinct())}", dear);
        }

        Assert.True(dear.Count == 0, $"{dear.Count} cost too much:\n{string.Join('\n', dear.Take(20))}");
    }

#pragma warning disable CA5394 // A seed is printed so that its body can be made again; nothing here is kept from anybody.
    // One body for one seed: one unit, a pair, or up to a dozen in no order.
    private static (string[] Units, int Shape) MadeOf(int seed)
    {
        var random = new Random(seed);
        var few = random.GetItems(Units, random.Next(1, 13));
        return (few.Length <= 2 ? few : random.GetItems(few, 4096), random.Next(Shapes));
    }
#pragma warning restore CA5394

    // Alone; as a list and as an object, where the units make one; in a string of a body; behind a secret with no end; in as many strings of strings as fit; and after marks and nesting.
    private static string Shaped(string[] units, int shape, int size)
    {
        var text = new System.Text.StringBuilder(size);
        for (var index = 0; text.Length < size; index++)
            text.Append(units[index % units.Length]);
        var whole = text.ToString();
        // The serialiser refuses half a surrogate pair.
        var writable = System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(whole));
        return shape switch
        {
            0 => whole,
            1 => $"[{whole}0]",
            2 => $"{{{whole}\"z\":0}}",
            3 => JsonSerializer.Serialize(new { note = writable }, Plainly)[..size],
            4 => JsonSerializer.Serialize(new { note = writable[..(size / 8)] }),
            5 => "{\"token\":{" + whole,
            6 => Nested(writable[..(size / 64)], size),
            _ => new string('[', 60) + whole,
        };
    }

    private static string Nested(string text, int size)
    {
        for (var strings = 0; strings < 12 && text.Length < size / 2; strings++)
            text = JsonSerializer.Serialize(new { note = text }, Plainly);
        return text;
    }

    private static readonly JsonSerializerOptions Plainly = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static void Read(string body, string unit, List<string> dear)
    {
        var isCut = body.Length % 2 == 1;
        var (time, memory) = Cost(() => PayloadSecretMasker.TryMaskPayload(body, out _, out _, isCut));
        if (time > Enough)
            time = Cost(() => PayloadSecretMasker.TryMaskPayload(body, out _, out _, isCut)).Time;
        Judge(body, unit, isCut ? "masking, cut" : "masking", time, memory, TimesTheBody, dear);
    }

    // Everything the capture does with it: masks, screens for the log, looks for what it is about, and stores.
    private static async Task CaptureAsync(string body, string unit, List<string> dear)
    {
        var options = Options.Create(new PayloadCaptureOptions());
        var sink = new PayloadCaptureSink(new InMemoryPayloadArchiveStore(), new JsonPayloadRedactor(options), TimeProvider.System, options, NullLogger<PayloadCaptureSink>.Instance);
        var (before, watch) = (GC.GetTotalAllocatedBytes(precise: true), Stopwatch.StartNew());
        await sink.CaptureAsync(new PayloadCaptureRequest { Channel = "http", Operation = "POST /api/v1/orders", ContentType = "application/json", Payload = body }, CancellationToken.None);
        Judge(body, unit, "the capture", watch.Elapsed, GC.GetTotalAllocatedBytes(precise: true) - before, TimesTheBodyForTheWholeCapture, dear);
    }

    private static (TimeSpan Time, long Memory) Cost(Func<bool> read)
    {
        var (before, watch) = (GC.GetAllocatedBytesForCurrentThread(), Stopwatch.StartNew());
        _ = read();
        return (watch.Elapsed, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static void Judge(string body, string unit, string what, TimeSpan time, long memory, int times, List<string> dear)
    {
        // A pattern's states are made when they are first needed, and do not grow with the body.
        var most = times * 2L * body.Length + (512 << 10);
        if (time > Enough || memory > most)
            dear.Add($"'{unit}' ({what}, beginning {body[..24]}): {time.TotalSeconds:0.0} s, {memory / (2.0 * body.Length):0} times the body");
    }
}
