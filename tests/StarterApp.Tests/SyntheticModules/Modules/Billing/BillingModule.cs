namespace StarterApp.Tests.SyntheticModules.Modules.Billing;

public static class BillingModule
{
    public static IServiceCollection AddBillingModule(this IServiceCollection services)
    {
        services.AddDbContext<Data.BillingDbContext>((provider, options) =>
            options.UseNpgsql(provider.GetRequiredService<Npgsql.NpgsqlDataSource>(), postgres =>
                postgres.EnableRetryOnFailure(maxRetryCount: 6, maxRetryDelay: TimeSpan.FromSeconds(30), errorCodesToAdd: null))
                   .EnableSensitiveDataLogging(false)
                   .AddInterceptors(
                       new StarterApp.Application.Infrastructure.Tenancy.TenantConnectionInterceptor(provider.GetService<ICurrentUser>()),
                       new DomainEventsInterceptor(provider.GetRequiredService<TimeProvider>()),
                       new RecordVersionsInterceptor(provider.GetService<RecordVersions>())));

        services.AddScoped<Contracts.IInvoiceReads, Application.InvoiceReads>();

        return services;
    }
}
