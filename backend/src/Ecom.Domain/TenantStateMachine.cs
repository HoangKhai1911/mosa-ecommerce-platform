namespace Ecom.Domain;

/// <summary>Tenant lifecycle state machine. Pure logic, no database dependency.</summary>
public static class TenantStateMachine
{
    private static readonly Dictionary<TenantStatus, TenantStatus[]> Transitions = new()
    {
        [TenantStatus.Draft] = new[] { TenantStatus.Submitted },
        [TenantStatus.Submitted] = new[] { TenantStatus.UnderReview },
        [TenantStatus.UnderReview] = new[] { TenantStatus.NeedsInfo, TenantStatus.Approved, TenantStatus.Rejected },
        [TenantStatus.NeedsInfo] = new[] { TenantStatus.UnderReview },
        [TenantStatus.Approved] = new[] { TenantStatus.Active },
        [TenantStatus.Active] = new[] { TenantStatus.Suspended, TenantStatus.Terminating },
        [TenantStatus.Suspended] = new[] { TenantStatus.Active, TenantStatus.Terminating },
        [TenantStatus.Terminating] = new[] { TenantStatus.Closed },
        [TenantStatus.Rejected] = new[] { TenantStatus.Draft }, // resubmission (attempt limit is checked in the service)
        [TenantStatus.Closed] = Array.Empty<TenantStatus>(),
    };

    public static bool CanTransition(TenantStatus from, TenantStatus to) =>
        Transitions.TryGetValue(from, out var next) && next.Contains(to);

    /// <summary>Only active tenants may expose a storefront, accept orders or enable the AI assistant.</summary>
    public static bool IsOperational(TenantStatus status) => status == TenantStatus.Active;
}
