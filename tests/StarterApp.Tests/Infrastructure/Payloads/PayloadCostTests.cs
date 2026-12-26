using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Options;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Tests.Infrastructure.Payloads;

// A body of up to 1 MiB is read before sign-in, so its sender chooses it. Rather than the bodies somebody thought of, this makes them: every short unit that means something to the reader, alone, in pairs and mixed, repeated and nested, each held to a time and to the memory it asks for.
[Collection(PayloadPatternCostTests.AloneOnTheMachine)]
public class PayloadCostTests
{
    private const string InAProcessOfItsOwn = "PAYLOAD_COST_SEED";

    // Set, every unit, pair and mixture is read in all eight shapes: some ten minutes. All passed on 26 December 2026.
    private const string EveryShape = "PAYLOAD_COST_EVERY_SHAPE";
    private const int Megabyte = 1 << 20;

    // Of a pair this much, so that all of them are tried; as many as the seed picks are tried at a megabyte.
    private const int OfAPair = 1 << 15;
    private const int PairsAtAMegabyte = 60;
    private const int Mixtures = 40;

    // All that is allocated, not what is held at once, against the body's own size in memory. The dearest today is 22 (a one-digit tax number becomes a mask of thirteen letters); one copy for each unit is thousands.
    private const int TimesTheBody = 32;
    private const int TimesTheBodyForTheWholeCapture = 80;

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
        if (int.TryParse(Environment.GetEnvironmentVariable(InAProcessOfItsOwn), out var given))
        {
            await MakeAndReadAsync(new Random(given));
            return;
        }

        // The same bodies again with PAYLOAD_COST_RERUN set to the seed that a failure names.
        var seed = int.TryParse(Environment.GetEnvironmentVariable("PAYLOAD_COST_RERUN"), out var again) ? again : Environment.TickCount;
        var start = new ProcessStartInfo("dotnet", ["exec", typeof(PayloadCostTests).Assembly.Location, "-method", $"{typeof(PayloadCostTests).FullName}.{nameof(NoBodyOfAMegabyte_CostsMoreThanAFewTimesItself)}"]) { RedirectStandardError = true, RedirectStandardOutput = true };
        start.Environment[InAProcessOfItsOwn] = seed.ToString(CultureInfo.InvariantCulture);
        // 384 MiB, so what goes wrong in it ends that process and takes nothing from the rest of the machine.
        start.Environment["DOTNET_GCHeapHardLimit"] = "0x18000000";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var patience = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        try
        {
            await process.WaitForExitAsync(patience.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill();
        }

        Assert.True(process.HasExited && process.ExitCode == 0, $"Seed {seed}. The process ended badly: {string.Concat((await errors + await output).Take(3000))}");
        // Seen to have read them, and not to have found no test to run.
        Assert.Contains("Total: 1,", await output, StringComparison.Ordinal);
    }

#pragma warning disable CA5394 // The seed is printed so that the same bodies can be made again; nothing here is kept from anybody.
    private static async Task MakeAndReadAsync(Random random)
    {
        var dear = new List<string>();
        foreach (var unit in Units)
        {
            var shapes = Some(Shapes([unit], Megabyte), 3);
            foreach (var body in shapes)
                Read(body, unit, dear);
            foreach (var body in Some(shapes, 1))
                await CaptureAsync(body, unit, dear);
        }

        foreach (var one in Units)
            foreach (var other in Units)
                foreach (var body in Some(Shapes([one, other], OfAPair), 1))
                    Read(body, one + other, dear);

        for (var pair = 0; pair < PairsAtAMegabyte; pair++)
        {
            string[] units = [random.GetItems(Units, 1)[0], random.GetItems(Units, 1)[0]];
            foreach (var body in Some(Shapes(units, Megabyte), 1))
                Read(body, string.Concat(units), dear);
        }

        for (var mixture = 0; mixture < Mixtures; mixture++)
        {
            var units = random.GetItems(random.GetItems(Units, random.Next(3, 12)), 4096);
            foreach (var body in Some(Shapes(units, Megabyte), 1))
                Read(body, $"mixture {mixture}: {string.Join('|', units.Distinct())}", dear);
        }

        // The first shape is the body as it is, and is always among them; the seed picks the others.
        List<string> Some(IReadOnlyList<string> bodies, int others) =>
            Environment.GetEnvironmentVariable(EveryShape) is not null ? [.. bodies] : [bodies[0], .. random.GetItems([.. bodies.Skip(1).DefaultIfEmpty(bodies[0])], others)];

        Assert.True(dear.Count == 0, $"{dear.Count} cost too much:\n{string.Join('\n', dear.Take(20))}");
    }
#pragma warning restore CA5394

    // Alone; as a list and as an object, where the units make one; in a string of a body; behind a secret with no end; in as many strings of strings as fit; and after marks and nesting.
    private static List<string> Shapes(string[] units, int size)
    {
        var text = new System.Text.StringBuilder(size);
        for (var index = 0; text.Length < size; index++)
            text.Append(units[index % units.Length]);
        var whole = text.ToString();
        // The serialiser refuses half a surrogate pair.
        var writable = System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(whole));
        var nested = writable[..(size / 64)];
        for (var strings = 0; strings < 12 && nested.Length < size / 2; strings++)
            nested = JsonSerializer.Serialize(new { note = nested }, Plainly);
        return
        [
            whole,
            $"[{whole}0]",
            $"{{{whole}\"z\":0}}",
            JsonSerializer.Serialize(new { note = writable }, Plainly)[..size],
            JsonSerializer.Serialize(new { note = writable[..(size / 8)] }),
            "{\"token\":{" + whole,
            nested,
            new string('[', 60) + whole,
        ];
    }

    private static readonly JsonSerializerOptions Plainly = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static void Read(string body, string unit, List<string> dear)
    {
        foreach (var isCut in new[] { false, true })
        {
            var (time, memory) = Cost(() => PayloadSecretMasker.TryMaskPayload(body, out _, out _, isCut));
            if (time > Enough)
                time = Cost(() => PayloadSecretMasker.TryMaskPayload(body, out _, out _, isCut)).Time;
            Judge(body, unit, isCut ? "masking, cut" : "masking", time, memory, TimesTheBody, dear);
        }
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
        // A small body pays once for what does not grow with it.
        var most = times * 2L * body.Length + (64 << 10);
        if (time > Enough || memory > most)
            dear.Add($"'{unit}' ({what}, beginning {body[..24]}): {time.TotalSeconds:0.0} s, {memory / (2.0 * body.Length):0} times the body");
    }
}
