using StarterApp.Application.Infrastructure.Tenancy;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Application;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Contracts;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Data;

namespace StarterApp.Tests.SyntheticModules.Modules.Billing;

public static class BillingModule
{
    public static IServiceCollection AddBillingModule(this IServiceCollection services)
    {
        services.AddDbContext<BillingDbContext>((provider, options) =>
            options.UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>(), postgres =>
                postgres.EnableRetryOnFailure(maxRetryCount: 6, maxRetryDelay: TimeSpan.FromSeconds(30), errorCodesToAdd: null))
                   .EnableSensitiveDataLogging(false)
                   .AddInterceptors(
                       new TenantConnectionInterceptor(provider.GetService<ICurrentUser>()),
                       new DomainEventsInterceptor(provider.GetRequiredService<TimeProvider>())));

        services.AddScoped<IInvoiceReads, InvoiceReads>();

        return services;
    }
}
