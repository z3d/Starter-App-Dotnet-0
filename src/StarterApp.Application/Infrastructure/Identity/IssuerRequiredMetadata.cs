namespace StarterApp.Application.Infrastructure.Identity;

// Any one of these issuers satisfies it; several on one route (a group's and the endpoint's) must all be satisfied.
public sealed record IssuerRequiredMetadata(IReadOnlyList<string> Issuers);
