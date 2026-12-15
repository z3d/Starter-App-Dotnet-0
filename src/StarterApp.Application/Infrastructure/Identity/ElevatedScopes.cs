namespace StarterApp.Application.Infrastructure.Identity;

public static class ElevatedScopes
{
    // A scope that changes something for a whole tenant; only an issuer with GrantsElevatedScopes keeps it when the identity is mapped.
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        "settings:write",
    };
}
