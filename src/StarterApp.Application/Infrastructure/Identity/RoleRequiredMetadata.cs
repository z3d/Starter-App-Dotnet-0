namespace StarterApp.Application.Infrastructure.Identity;

public sealed record RoleRequiredMetadata(IReadOnlyList<string> Roles);
