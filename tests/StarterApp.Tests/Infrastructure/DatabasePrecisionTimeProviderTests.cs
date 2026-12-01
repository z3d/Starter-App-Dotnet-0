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
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Configuration.AddInMemoryCollection(HostSettings);

        builder.AddServiceDefaults();
        builder.AddApplication(builder.Configuration.GetConnectionString("database")!);
        builder.Services.AddApiProblemDetails();
        builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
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

        using var provider = builder.Services.BuildServiceProvider();
        Assert.Same(DatabasePrecisionTimeProvider.Instance, provider.GetRequiredService<TimeProvider>());
    }
}
