namespace StarterApp.Application.Infrastructure.Identity.Session;

public sealed class BrowserSessionResponse
{
    public string Subject { get; set; } = string.Empty;

    public string Issuer { get; set; } = string.Empty;

    public string TenantId { get; set; } = string.Empty;

    public string? DisplayName { get; set; }

    public string Scope { get; set; } = string.Empty;

    public List<string> AuthenticationMethods { get; set; } = [];

    // The roles the person holds, after the issuer's staff-role filter, so the screens can show what each role uses; the API still decides.
    public List<string> Roles { get; set; } = [];

    public DateTimeOffset? AccessExpiresAt { get; set; }

    public string? CsrfToken { get; set; }

    public int IdleMinutes { get; set; }
}
