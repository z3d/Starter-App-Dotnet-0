using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace StarterApp.Application.Infrastructure.Identity;

public static class IdentityIssuerRegistration
{
    // The schemes are added when the authentication options are first read, not here: a test host's settings arrive after this runs.
    public static IServiceCollection AddIdentityIssuers(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddOptions<IdentityIssuersOptions>()
            .Bind(configuration.GetSection("Identity"))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<IdentityIssuersOptions>>(new IdentityIssuersValidation(configuration, environment));
        services.TryAddSingleton<IdentityIssuers>();

        // Tokens are validated locally. Never add a token introspection call here.
        services.AddAuthentication(IdentityIssuers.ForwardingScheme)
            .AddJwtBearer(IdentityIssuers.DefaultScheme)
            .AddPolicyScheme(IdentityIssuers.ForwardingScheme, displayName: null, options => options.ForwardDefaultSelector = IssuerSchemeSelector.Select);

        services.AddOptions<AuthenticationOptions>().Configure<IdentityIssuers>((authentication, issuers) =>
        {
            foreach (var issuer in issuers.All.Where(issuer => !issuer.IsDefault))
                authentication.AddScheme(issuer.SchemeName, scheme => scheme.HandlerType = typeof(JwtBearerHandler));
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<JwtBearerOptions>, IssuerBearerOptionsSetup>());
        services.AddTransient<IStartupFilter, IssuerRequirementCheck>();

        return services;
    }
}
