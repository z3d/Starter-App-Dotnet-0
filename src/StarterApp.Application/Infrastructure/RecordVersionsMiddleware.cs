namespace StarterApp.Application.Infrastructure;

public sealed class RecordVersionsMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context, RecordVersions versions)
    {
        context.Response.OnStarting(() =>
        {
            if (versions.HeaderValue is { } moves)
                context.Response.Headers[RecordVersions.Header] = moves;
            return Task.CompletedTask;
        });
        return next(context);
    }
}
