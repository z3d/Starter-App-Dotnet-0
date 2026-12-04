namespace StarterApp.Application.Infrastructure.WebApp;

// The web app's built files served by the API on its own origin, in place of a web server in front of it (docs/decisions/2026-12-04-the-api-serves-the-web-app.md).
public static class WebAppHosting
{
    public const string RootSettingName = "WebApp:Root";
    public const string ServedItemKey = "StarterApp.WebApp.Served";
    public const string IndexFile = "index.html";
    public const string AssetsPath = "/assets";

    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; font-src 'self' https://fonts.gstatic.com; img-src 'self' data: https:; connect-src 'self'; frame-ancestors 'none'; object-src 'none'; base-uri 'self'; form-action 'self'";

    // Every path the API answers itself; WebAppRouteConventionTests holds each mapped route to one of them.
    public static readonly IReadOnlyList<string> ServerPathPrefixes = ["/api", "/health", "/alive", "/liveness", "/healthiness", "/openapi", "/scalar"];

    public static bool IsServerPath(PathString path) => ServerPathPrefixes.Any(prefix => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase));

    // A read of a page or a file, on no path the API answers itself.
    public static bool IsWebAppRequest(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) && !IsServerPath(context.Request.Path);
    }

    // The configured folder, else wwwroot under the content root; null when it holds no index.html, as in local development, where Vite serves the app.
    public static string? ResolveRoot(IConfiguration configuration, string contentRootPath)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var configured = configuration[RootSettingName];
        var root = string.IsNullOrWhiteSpace(configured) ? Path.Combine(contentRootPath, "wwwroot") : Path.GetFullPath(configured, contentRootPath);
        return File.Exists(Path.Combine(root, IndexFile)) ? root : null;
    }

    public static WebApplication UseWebApp(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (ResolveRoot(app.Configuration, app.Environment.ContentRootPath) is not { } root)
            return app;

        var files = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(root);
        // "/" is the shell; the client-route fallback's constraint never sees an empty path.
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = files,
            OnPrepareResponse = file => MarkServed(file.Context, file.File.Name),
        });
        return app;
    }

    // Mapped last, for reads outside the server paths only: an unknown /api route or a write meets routing and authorization as before.
    public static WebApplication MapWebAppFallback(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (ResolveRoot(app.Configuration, app.Environment.ContentRootPath) is not { } root)
            return app;

        var index = Path.Combine(root, IndexFile);
        app.MapMethods(ClientRoutePattern, [HttpMethods.Get, HttpMethods.Head], async context =>
            {
                MarkServed(context, IndexFile);
                context.Response.ContentType = "text/html; charset=utf-8";
                await context.Response.SendFileAsync(index, context.RequestAborted);
            })
            .WithOrder(int.MaxValue)
            .AllowAnonymous()
            .DisableRateLimiting()
            .ExcludeFromDescription();
        return app;
    }

    // Any path but a server path; the routing's regex constraint ignores case, as IsServerPath does.
    public static string ClientRoutePattern =>
        $"{{*path:regex(^(?!({string.Join('|', ServerPathPrefixes.Select(prefix => prefix.TrimStart('/')))})(/|$)).*$)}}";

    private static void MarkServed(HttpContext context, string fileName)
    {
        context.Items[ServedItemKey] = true;
        if (string.Equals(fileName, IndexFile, StringComparison.OrdinalIgnoreCase))
            context.Response.Headers.CacheControl = "no-store";
        else if (context.Request.Path.StartsWithSegments(AssetsPath, StringComparison.OrdinalIgnoreCase))
            context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
    }
}
