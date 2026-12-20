namespace StarterApp.Application.Infrastructure.Identity;

public static class StaffRoles
{
    // A role that admits a person as staff; only an issuer with GrantsStaffRoles keeps it when the identity is mapped.
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        "staff",
    };
}
