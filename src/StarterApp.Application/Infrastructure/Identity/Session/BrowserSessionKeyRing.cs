using Microsoft.AspNetCore.DataProtection;

namespace StarterApp.Application.Infrastructure.Identity.Session;

public static class BrowserSessionKeyRing
{
    public const string ApplicationName = "starterapp";

    public static IDataProtectionBuilder AddBrowserSessionKeyRing(this IServiceCollection services) =>
        services.AddDataProtection().SetApplicationName(ApplicationName);
}
