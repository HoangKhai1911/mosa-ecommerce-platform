using System.ComponentModel.DataAnnotations;
using Ecom.Domain;

namespace Ecom.Api.Staff;

public sealed class InviteStaffRequest
{
    [Required, EmailAddress, MaxLength(254)] public string Email { get; init; } = "";
    public Guid RoleId { get; init; }
}

public sealed class CreateStaffRequest
{
    [Required, EmailAddress, MaxLength(254)] public string Email { get; init; } = "";
    /// <summary>A temporary password the owner hands over; the person must replace it at first sign-in.</summary>
    [Required, MinLength(12), MaxLength(128)] public string TemporaryPassword { get; init; } = "";
    public Guid RoleId { get; init; }
}

public sealed class AcceptInvitationRequest
{
    [Required, MinLength(20), MaxLength(200)] public string Token { get; init; } = "";
    /// <summary>Required only when the invited email has no account yet.</summary>
    [MinLength(12), MaxLength(128)] public string? Password { get; init; }
}

public sealed class UpdateStaffRequest
{
    public Guid? RoleId { get; init; }
    public MembershipStatus? Status { get; init; }
}
