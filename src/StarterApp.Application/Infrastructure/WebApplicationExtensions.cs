using Microsoft.Extensions.Primitives;

namespace StarterApp.Application.Infrastructure;

public static class WebApplicationExtensions
{
    public static WebApplication UseSecurityHeaders(this WebApplication app)
    {
        var isDevelopment = app.Environment.IsDevelopment();

        app.Use((context, next) =>
        {
            // UseExceptionHandler clears the response headers. An OnStarting callback runs after that, and it sets the header rather than appending to it.
            context.Response.OnStarting(static state =>
            {
                var (httpContext, development) = ((HttpContext, bool))state;
                ApplySecurityHeaders(httpContext, development);
                return Task.CompletedTask;
            }, (context, isDevelopment));

            return next();
        });

        return app;
    }

    internal static void ApplySecurityHeaders(HttpContext context, bool isDevelopment)
    {
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        // OWASP says to send "0". Browsers have removed the XSS auditor, and turning it on created cross-site leaks.
        headers["X-XSS-Protection"] = "0";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";

        // What the API says about a person is not left on a shared computer's disk for the next one.
        if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) && StringValues.IsNullOrEmpty(headers.CacheControl))
            headers.CacheControl = "no-store";

        // The web app's own policy, in every environment: in development the API serves the site only when a built one is given.
        if (context.Items.ContainsKey(WebApp.WebAppHosting.ServedItemKey))
        {
            headers["Content-Security-Policy"] = WebApp.WebAppHosting.ContentSecurityPolicy;
            return;
        }

        if (isDevelopment)
            return;

        headers["Content-Security-Policy"] =
            "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'";
    }

    public static WebApplication UseExceptionHandling(this WebApplication app)
    {
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            StatusCodeSelector = ResolveExceptionStatusCode
        });

        app.UseStatusCodePages();

        return app;
    }

    public static WebApplication UseJwtIdentity(this WebApplication app)
    {
        // Must come after UseRouting, because the authorization metadata is on the endpoint, and before UseRateLimiter, which partitions on ICurrentUser.
        app.UseMiddleware<Identity.Session.BrowserSessionMiddleware>();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseMiddleware<JwtIdentityMiddleware>();
        return app;
    }

    internal static int ResolveExceptionStatusCode(Exception ex)
    {
        return ex switch
        {
            OperationCanceledException => 499,
            _ when DbUpdateExceptionExtensions.HoldsTextPostgresRefuses(ex) => StatusCodes.Status400BadRequest,
            DbUpdateConcurrencyException => StatusCodes.Status409Conflict,
            DbUpdateException dbUpdateException when dbUpdateException.IsUniqueConstraintViolation() => StatusCodes.Status409Conflict,
            DbUpdateException dbUpdateException when dbUpdateException.IsForeignKeyViolation() => StatusCodes.Status409Conflict,
            DbUpdateException dbUpdateException when dbUpdateException.IsStringTruncationViolation => StatusCodes.Status400BadRequest,
            DbUpdateException dbUpdateException when dbUpdateException.IsCheckConstraintViolation() => StatusCodes.Status400BadRequest,
            DbUpdateException dbUpdateException when dbUpdateException.IsNotNullViolation => StatusCodes.Status400BadRequest,
            ValidationException => StatusCodes.Status400BadRequest,
            ForbiddenAccessException => StatusCodes.Status403Forbidden,
            UnauthorizedAccessException => StatusCodes.Status401Unauthorized,
            ArgumentNullException => StatusCodes.Status400BadRequest,
            ArgumentOutOfRangeException => StatusCodes.Status400BadRequest,
            ArgumentException => StatusCodes.Status400BadRequest,
            BadHttpRequestException => StatusCodes.Status400BadRequest,
            EntityNotFoundException => StatusCodes.Status404NotFound,
            FeatureToggles.FeatureDisabledException => StatusCodes.Status503ServiceUnavailable,
            Identity.Session.BrowserSessionKeyRingUnavailableException => StatusCodes.Status503ServiceUnavailable,
            Assistant.AssistantUnavailableException assistantUnavailable => assistantUnavailable.StatusCode,
            DomainRuleException => StatusCodes.Status409Conflict,
            Idempotency.IdempotencyKeyReusedException => StatusCodes.Status422UnprocessableEntity,
            Upstream.UpstreamServiceException { IsPermanent: false } => StatusCodes.Status502BadGateway,
            // A plain .NET exception is a server bug. It falls through to a 500 so alerting sees it.
            _ => StatusCodes.Status500InternalServerError
        };
    }
}
