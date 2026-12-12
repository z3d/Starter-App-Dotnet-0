namespace StarterApp.Tests;

internal static class TestOwnerOnlyPolicy
{
    public static IOwnerOnlyPolicy Instance { get; } = new OwnerOnlyPolicy(new CurrentUser(
        TestOwnership.OwnerSubject,
        AuthenticatedPrincipalType.User,
        TestOwnership.TenantId,
        ["customers:read", "customers:write", "orders:read", "orders:write", "products:read", "products:write", "settings:read", "settings:write"]), new OwnerPolicyEvaluationTracker());

    public static IOwnerOnlyPolicy For(string subject, string tenantId)
    {
        return new OwnerOnlyPolicy(new CurrentUser(
            subject,
            AuthenticatedPrincipalType.User,
            tenantId,
            ["customers:read", "customers:write", "orders:read", "orders:write", "products:read", "products:write", "settings:read", "settings:write"]), new OwnerPolicyEvaluationTracker());
    }
}
