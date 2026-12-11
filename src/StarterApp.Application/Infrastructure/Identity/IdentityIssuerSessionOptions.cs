namespace StarterApp.Application.Infrastructure.Identity;

// The browser-session client one issuer signs people in with. The session's own limits and the web origin stay under Identity:Session.
public sealed class IdentityIssuerSessionOptions
{
    public string? ClientId { get; set; }

    public string? ClientSecret { get; set; }

    public string Scope { get; set; } = "openid";

    public string? Audience { get; set; }

    public string? Organization { get; set; }

    public bool Enabled => !string.IsNullOrWhiteSpace(ClientId);

    public IReadOnlyList<string> Scopes =>
        Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
