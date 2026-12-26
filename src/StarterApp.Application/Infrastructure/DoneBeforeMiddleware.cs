namespace StarterApp.Application.Infrastructure;

public sealed class DoneBeforeMiddleware
{
    private readonly RequestDelegate _next;

    public DoneBeforeMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public Task InvokeAsync(HttpContext context, DoneBefore doneBefore)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.OnStarting(() =>
        {
            if (doneBefore.At is { } at)
                context.Response.Headers[DoneBefore.HeaderName] = at.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            return Task.CompletedTask;
        });
        return _next(context);
    }
}
