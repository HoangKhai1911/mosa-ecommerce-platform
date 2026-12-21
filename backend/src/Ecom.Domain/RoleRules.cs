namespace Ecom.Domain;

public static class RoleRules
{
    private static readonly HashSet<string> Known = new(Permissions.Tenant);

    /// <summary>Permission codes that are not part of the tenant permission catalog.</summary>
    public static IReadOnlyList<string> UnknownPermissions(IEnumerable<string> requested) =>
        requested.Distinct().Where(p => !Known.Contains(p)).ToList();

    /// <summary>
    /// Privilege-escalation guard. Returns the permissions in <paramref name="next"/> the actor may NOT hand out:
    /// anything newly added (not already in <paramref name="current"/>) that the actor does not hold.
    /// Pass an empty <paramref name="current"/> when assigning a role to a person.
    /// </summary>
    public static IReadOnlyList<string> EscalatedPermissions(
        IReadOnlySet<string> actor, IEnumerable<string> current, IEnumerable<string> next)
    {
        var existing = new HashSet<string>(current);
        return next.Distinct().Where(p => !existing.Contains(p) && !actor.Contains(p)).ToList();
    }
}
