namespace StarterApp.Tests.Conventions.SyntheticFinalStatus;

public enum ClaimStatus
{
    Submitted,
    Approved,
    Paid,
    Rejected
}

public enum TicketStatus
{
    Open,
    Closed
}

public sealed class ClaimWithPaidBackEdge : IStatusTransitions<ClaimStatus>
{
    private static readonly Dictionary<ClaimStatus, ClaimStatus[]> AllowedTransitions = new()
    {
        [ClaimStatus.Submitted] = [ClaimStatus.Approved, ClaimStatus.Rejected],
        [ClaimStatus.Approved] = [ClaimStatus.Paid],
        [ClaimStatus.Paid] = [ClaimStatus.Approved],
    };

    public static bool IsFinal(ClaimStatus status) => status is ClaimStatus.Paid or ClaimStatus.Rejected;

    public static bool CanTransition(ClaimStatus from, ClaimStatus to) =>
        AllowedTransitions.TryGetValue(from, out var allowed) && allowed.Contains(to);
}

public sealed class ForwardOnlyClaim : IStatusTransitions<ClaimStatus>
{
    private static readonly Dictionary<ClaimStatus, ClaimStatus[]> AllowedTransitions = new()
    {
        [ClaimStatus.Submitted] = [ClaimStatus.Approved, ClaimStatus.Rejected],
        [ClaimStatus.Approved] = [ClaimStatus.Paid],
    };

    public static bool IsFinal(ClaimStatus status) => status is ClaimStatus.Paid or ClaimStatus.Rejected;

    public static bool CanTransition(ClaimStatus from, ClaimStatus to) =>
        AllowedTransitions.TryGetValue(from, out var allowed) && allowed.Contains(to);
}

public sealed class TicketThatReopens : IStatusTransitions<TicketStatus>
{
    public static bool IsFinal(TicketStatus status) => status == TicketStatus.Closed;

    public static bool CanTransition(TicketStatus from, TicketStatus to) => from == TicketStatus.Closed || to == TicketStatus.Closed;
}
