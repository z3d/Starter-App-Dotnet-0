using System.Text.Json.Serialization;
using Microsoft.Azure.Functions.Worker.Builder;
using StarterApp.Application.Infrastructure.ClientEvents;
using StarterApp.ServiceDefaults;

namespace StarterApp.Tests.Infrastructure;

public sealed class DatabasePrecisionTimeProviderTests
{
    private static readonly DateTimeOffset Nine = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static readonly Dictionary<string, string?> HostSettings = new()
    {
        ["ConnectionStrings:database"] = "Host=localhost;Database=none;Username=none;Password=none",
        ["ConnectionStrings:redis"] = "localhost:6379",
        ["ConnectionStrings:servicebus"] = "starterapp.servicebus.windows.net",
        ["Identity:Authority"] = "https://idp.example.com/realms/starterapp",
        ["Identity:Audience"] = "starterapp-api",
    };

    [Fact]
    public void ToStoredPrecision_DropsTheTicksFinerThanAMicrosecond()
    {
        Assert.Equal(Nine.AddTicks(1_234_560), DatabasePrecisionTimeProvider.ToStoredPrecision(Nine.AddTicks(1_234_567)));
        Assert.Equal(Nine.AddTicks(1_234_560), DatabasePrecisionTimeProvider.ToStoredPrecision(Nine.AddTicks(1_234_560)));
    }

    [Fact]
    public void GetUtcNow_IsAWholeMicrosecond()
    {
        Assert.Equal(0, DatabasePrecisionTimeProvider.Instance.GetUtcNow().Ticks % TimeSpan.TicksPerMicrosecond);
    }

    [Fact]
    public void GetUtcNow_ThroughABackwardStep_GivesEachCallALaterMicrosecond()
    {
        var wall = new SteppedClock(Nine.AddTicks(1_234_567));
        var clock = new DatabasePrecisionTimeProvider(wall);

        var first = clock.GetUtcNow();
        wall.Now = Nine.AddMilliseconds(-250);
        var duringTheStep = clock.GetUtcNow();
        var laterInTheStep = clock.GetUtcNow();
        wall.Now = Nine.AddSeconds(1);
        var after = clock.GetUtcNow();

        Assert.Equal(Nine.AddTicks(1_234_560), first);
        Assert.Equal(first.AddMicroseconds(1), duringTheStep);
        Assert.Equal(first.AddMicroseconds(2), laterInTheStep);
        Assert.Equal(Nine.AddSeconds(1), after);
        Assert.Equal(TimeSpan.Zero, duringTheStep.Offset);
    }

    [Fact]
    public void GetUtcNow_WithinOneMicrosecondOfItsSource_StillGivesDistinctTimes()
    {
        var wall = new SteppedClock(Nine);
        var clock = new DatabasePrecisionTimeProvider(wall);

        var first = clock.GetUtcNow();
        var sameMicrosecond = clock.GetUtcNow();
        wall.Now = Nine.AddTicks(5);
        var stillWithinIt = clock.GetUtcNow();

        Assert.Equal(Nine, first);
        Assert.Equal(Nine.AddMicroseconds(1), sameMicrosecond);
        Assert.Equal(Nine.AddMicroseconds(2), stillWithinIt);
    }

    [Fact]
    public void GetUtcNow_ReturnsToItsSourcesTime_OnceTheSourcePassesWhatItGave()
    {
        var wall = new SteppedClock(Nine);
        var clock = new DatabasePrecisionTimeProvider(wall);

        clock.GetUtcNow();
        wall.Now = Nine.AddMilliseconds(-100);
        for (var call = 0; call < 10; call++)
            clock.GetUtcNow();
        var ahead = clock.GetUtcNow();
        wall.Now = Nine.AddMicroseconds(5);
        var stillAhead = clock.GetUtcNow();
        wall.Now = Nine.AddMicroseconds(50).AddTicks(7);
        var caughtUp = clock.GetUtcNow();

        Assert.Equal(Nine.AddMicroseconds(11), ahead);
        Assert.Equal(Nine.AddMicroseconds(12), stillAhead);
        Assert.Equal(Nine.AddMicroseconds(50), caughtUp);
    }

    [Fact]
    public void GetUtcNow_AfterAForwardJumpIsCorrected_FollowsItsSourceRatherThanStall()
    {
        var wall = new SteppedClock(Nine);
        var clock = new DatabasePrecisionTimeProvider(wall);

        wall.Now = Nine.AddHours(1);
        var jumped = clock.GetUtcNow();
        wall.Now = Nine.AddSeconds(1);
        var corrected = clock.GetUtcNow();
        wall.Now = Nine.AddSeconds(2);
        var later = clock.GetUtcNow();

        Assert.Equal(Nine.AddHours(1), jumped);
        Assert.Equal(Nine.AddSeconds(1), corrected);
        Assert.Equal(Nine.AddSeconds(2), later);
    }

    [Fact]
    public void GetUtcNow_NeverLeadsItsSourceByMoreThanMaxLead()
    {
        var wall = new SteppedClock(Nine);
        var clock = new DatabasePrecisionTimeProvider(wall);
        clock.GetUtcNow();

        foreach (var back in new[] { 1, 4, 6, 3600 })
        {
            wall.Now = Nine.AddSeconds(-back);
            Assert.True(clock.GetUtcNow() - wall.Now <= DatabasePrecisionTimeProvider.MaxLead);
        }
    }

    [Fact]
    public void GetUtcNow_DropsTheTicksFinerThanAMicrosecond_FromItsSource()
    {
        var wall = new SteppedClock(Nine.AddTicks(1_234_567));
        var clock = new DatabasePrecisionTimeProvider(wall);

        Assert.Equal(Nine.AddTicks(1_234_560), clock.GetUtcNow());
        wall.Now = Nine.AddTicks(2_000_009);
        Assert.Equal(Nine.AddTicks(2_000_000), clock.GetUtcNow());
    }

    [Fact]
    public void GetUtcNow_CalledConcurrentlyThroughSteps_GivesEveryCallerADistinctLaterTime()
    {
        const int Threads = 8;
        const int CallsEach = 5_000;
        var wall = new SteppingBackEveryThirdRead(Nine);
        var clock = new DatabasePrecisionTimeProvider(wall);
        var returned = new DateTimeOffset[Threads][];

        Parallel.For(0, Threads, new ParallelOptions { MaxDegreeOfParallelism = Threads }, thread =>
        {
            var seen = new DateTimeOffset[CallsEach];
            for (var call = 0; call < CallsEach; call++)
                seen[call] = clock.GetUtcNow();
            returned[thread] = seen;
        });

        foreach (var seen in returned)
        {
            for (var call = 1; call < seen.Length; call++)
                Assert.True(seen[call] > seen[call - 1], $"{seen[call]:O} did not come after {seen[call - 1]:O}");
            Assert.All(seen, at => Assert.Equal(0, at.Ticks % TimeSpan.TicksPerMicrosecond));
        }

        var all = returned.SelectMany(seen => seen).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.True(clock.GetUtcNow() > all.Max());
    }

    [Fact]
    public void TheSystemClock_GivesNoTwoCallsTheSameTime()
    {
        var clock = new DatabasePrecisionTimeProvider(TimeProvider.System);
        var seen = new DateTimeOffset[10_000];
        for (var call = 0; call < seen.Length; call++)
            seen[call] = clock.GetUtcNow();

        for (var call = 1; call < seen.Length; call++)
            Assert.True(seen[call] > seen[call - 1], $"{seen[call]:O} did not come after {seen[call - 1]:O}");
    }

    private sealed class SteppedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class SteppingBackEveryThirdRead(DateTimeOffset start) : TimeProvider
    {
        private long _reads;

        public override DateTimeOffset GetUtcNow()
        {
            var read = Interlocked.Increment(ref _reads);
            var at = start.AddTicks(read * TimeSpan.TicksPerMicrosecond + 3);
            return read % 3 == 0 ? at.AddMilliseconds(-250) : at;
        }
    }

    [Fact]
    public void TheApplicationsClock_IsTheMicrosecondOne()
    {
        var services = new ServiceCollection();
        services.AddCallerIdentity();

        Assert.Same(DatabasePrecisionTimeProvider.Instance, services.BuildServiceProvider().GetRequiredService<TimeProvider>());
    }

    // Registered as the API's Program.cs registers them, so a framework call that adds the system clock first shows up here.
    [Fact]
    public void TheApiHost_ResolvesTheMicrosecondClock()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production, Args = ["--hostBuilder:reloadConfigOnChange=false"] });
        builder.Configuration.AddInMemoryCollection(HostSettings);

        builder.AddServiceDefaults();
        builder.AddApplication(builder.Configuration.GetConnectionString("database")!);
        builder.Services.AddApiProblemDetails();
        builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddApiOpenApi();
        builder.Services.AddApiCors(builder.Configuration, builder.Environment);
        builder.Services.AddJwtIdentity(builder.Configuration, builder.Environment);
        builder.Services.AddApiRateLimiting();
        builder.Services.AddOptions<ClientOptions>().BindConfiguration(ClientOptions.SectionName);
        builder.Services.AddApiHealthChecks(builder.Configuration);
        builder.Services.AddServiceBusPublisher(builder.Configuration, builder.Environment);
        builder.AddPayloadCapture();
        builder.AddJobRunRecording();

        using var provider = builder.Services.BuildServiceProvider();
        Assert.Same(DatabasePrecisionTimeProvider.Instance, provider.GetRequiredService<TimeProvider>());
    }

    [Fact]
    public void TheWorkerHost_ResolvesTheMicrosecondClock()
    {
        var builder = FunctionsApplication.CreateBuilder([]);
        builder.Configuration.AddInMemoryCollection(HostSettings);

        builder.AddServiceDefaults();
        builder.AddPayloadCapture();
        builder.AddJobRunRecording();
        builder.AddMessageInbox();
        builder.AddWorkerOperations();
        builder.AddWorkerHealth();

        // FunctionsApplication.CreateBuilder watches its settings files whatever its args say, until their file provider is disposed.
        using var settingsFiles = ((IConfigurationBuilder)builder.Configuration).GetFileProvider() as IDisposable;
        using var provider = builder.Services.BuildServiceProvider();
        Assert.Same(DatabasePrecisionTimeProvider.Instance, provider.GetRequiredService<TimeProvider>());
    }
}
