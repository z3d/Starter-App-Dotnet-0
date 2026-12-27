namespace StarterApp.Application.Infrastructure;

public sealed class RecordVersionsMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context, RecordVersions versions)
    {
        context.Response.OnStarting(() =>
        {
            // A save that was rolled back names a version that never was. One that stood before the request failed goes untold: a form is then refused, never let through.
            if (context.Response.StatusCode < StatusCodes.Status400BadRequest && versions.HeaderValue is { } moves)
                context.Response.Headers[RecordVersions.Header] = moves;
            return Task.CompletedTask;
        });
        return next(context);
    }
}
