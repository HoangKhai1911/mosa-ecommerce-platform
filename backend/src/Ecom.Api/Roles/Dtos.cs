using System.ComponentModel.DataAnnotations;

namespace Ecom.Api.Roles;

public sealed class CreateRoleRequest
{
    [Required, MinLength(2), MaxLength(60)] public string Name { get; init; } = "";
    [Required, MinLength(1, ErrorMessage = "Choose at least one permission for the role."), MaxLength(100)] public List<string> Permissions { get; init; } = new();
}

public sealed class UpdateRoleRequest
{
    [MinLength(2), MaxLength(60)] public string? Name { get; init; }
    [MinLength(1, ErrorMessage = "Choose at least one permission for the role."), MaxLength(100)] public List<string>? Permissions { get; init; }
}
