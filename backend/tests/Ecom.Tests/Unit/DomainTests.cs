using Ecom.Domain;
using Xunit;

namespace Ecom.Tests.Unit;

public class TenantStateMachineTests
{
    private static readonly TenantStatus[] All = Enum.GetValues<TenantStatus>();

    [Fact]
    public void Onboarding_path_reaches_active()
    {
        var path = new[]
        {
            TenantStatus.Draft, TenantStatus.Submitted, TenantStatus.UnderReview, TenantStatus.Approved, TenantStatus.Active,
        };
        for (var i = 0; i < path.Length - 1; i++)
            Assert.True(TenantStateMachine.CanTransition(path[i], path[i + 1]), $"{path[i]} -> {path[i + 1]}");
    }

    [Fact]
    public void Review_loop_between_needs_info_and_under_review_is_allowed()
    {
        Assert.True(TenantStateMachine.CanTransition(TenantStatus.UnderReview, TenantStatus.NeedsInfo));
        Assert.True(TenantStateMachine.CanTransition(TenantStatus.NeedsInfo, TenantStatus.UnderReview));
    }

    [Theory]
    [InlineData(TenantStatus.Draft, TenantStatus.Active)]
    [InlineData(TenantStatus.Draft, TenantStatus.Approved)]
    [InlineData(TenantStatus.Submitted, TenantStatus.Approved)]
    [InlineData(TenantStatus.Rejected, TenantStatus.Active)]
    public void Skipping_steps_is_rejected(TenantStatus from, TenantStatus to) =>
        Assert.False(TenantStateMachine.CanTransition(from, to));

    [Fact]
    public void Closed_is_terminal() =>
        Assert.All(All, s => Assert.False(TenantStateMachine.CanTransition(TenantStatus.Closed, s)));

    [Fact]
    public void Suspended_can_reactivate_or_terminate()
    {
        Assert.True(TenantStateMachine.CanTransition(TenantStatus.Suspended, TenantStatus.Active));
        Assert.True(TenantStateMachine.CanTransition(TenantStatus.Suspended, TenantStatus.Terminating));
    }

    [Fact]
    public void Only_active_is_operational() =>
        Assert.All(All, s => Assert.Equal(s == TenantStatus.Active, TenantStateMachine.IsOperational(s)));
}

public class RoleRulesTests
{
    private static readonly HashSet<string> Actor = new() { "role.manage", "product.read", "product.write" };

    [Fact]
    public void Unknown_permissions_are_flagged()
    {
        Assert.Equal(new[] { "root.everything" }, RoleRules.UnknownPermissions(new[] { "product.read", "root.everything" }));
        Assert.Equal(new[] { "platform.tenant.review" }, RoleRules.UnknownPermissions(new[] { "platform.tenant.review" }));
    }

    [Fact]
    public void Actor_may_only_grant_what_they_hold()
    {
        Assert.Empty(RoleRules.EscalatedPermissions(Actor, Array.Empty<string>(), new[] { "product.read", "product.write" }));
        Assert.Equal(new[] { "refund.approve" },
            RoleRules.EscalatedPermissions(Actor, Array.Empty<string>(), new[] { "product.read", "refund.approve" }));
    }

    [Fact]
    public void Permissions_a_role_already_had_are_not_penalised() =>
        Assert.Empty(RoleRules.EscalatedPermissions(Actor, new[] { "refund.approve" }, new[] { "refund.approve", "product.read" }));

    [Fact]
    public void Newly_added_permission_the_actor_lacks_is_blocked_even_if_others_pre_existed() =>
        Assert.Equal(new[] { "payment.config" },
            RoleRules.EscalatedPermissions(Actor, new[] { "refund.approve" }, new[] { "refund.approve", "payment.config" }));

    [Fact]
    public void Result_is_deduplicated() =>
        Assert.Equal(new[] { "x" }, RoleRules.EscalatedPermissions(Actor, Array.Empty<string>(), new[] { "x", "x" }));
}

public class TokenUtilTests
{
    [Fact]
    public void Hash_is_deterministic_and_matches_generate()
    {
        var (token, hash) = TokenUtil.Generate();
        Assert.Equal(hash, TokenUtil.Hash(token));
        Assert.Matches("^[0-9a-f]{64}$", hash);
    }

    [Fact]
    public void Tokens_are_unique_url_safe_and_long_enough()
    {
        var a = TokenUtil.Generate();
        var b = TokenUtil.Generate();
        Assert.NotEqual(a.Token, b.Token);
        Assert.True(a.Token.Length >= 43);
        Assert.DoesNotContain("+", a.Token);
        Assert.DoesNotContain("/", a.Token);
        Assert.DoesNotContain("=", a.Token);
    }
}

public class PermissionCatalogTests
{
    [Fact]
    public void Codes_are_unique()
    {
        var all = Permissions.Tenant.Concat(Permissions.Platform).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
    }

    [Fact]
    public void Tenant_codes_never_use_the_platform_prefix() =>
        Assert.All(Permissions.Tenant, p => Assert.DoesNotContain("platform.", p));

    [Fact]
    public void Platform_codes_always_use_the_platform_prefix() =>
        Assert.All(Permissions.Platform, p => Assert.StartsWith("platform.", p));
}
