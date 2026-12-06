using System.Text.Json.Serialization;
using Vogel.Shared.Enums;

namespace Vogel.Server.Models.MicroId;

/// <summary>
/// Payload de solicitud para POST /user/get en MicroID.
/// </summary>
public sealed record GetUserRequest(
    [property: JsonPropertyName("id_user")] int? IdUser = null,
    [property: JsonPropertyName("username")] string? Username = null);

/// <summary>
/// Detalle de usuario devuelto por POST /user/get en MicroID.
/// </summary>
public sealed record UserDetailResponse
{
    [JsonPropertyName("id_user")]
    public int IdUser { get; init; }

    [JsonPropertyName("external_id")]
    public string ExternalId { get; init; } = string.Empty;

    [JsonPropertyName("username")]
    public string Username { get; init; } = string.Empty;

    [JsonPropertyName("sysauth")]
    public string Sysauth { get; init; } = string.Empty;

    [JsonPropertyName("mfa")]
    public string Mfa { get; init; } = "NO";

    [JsonPropertyName("alias")]
    public string Alias { get; init; } = string.Empty;

    [JsonPropertyName("first_name")]
    public string FirstName { get; init; } = string.Empty;

    [JsonPropertyName("last_name")]
    public string? LastName { get; init; }

    [JsonPropertyName("email")]
    public string Email { get; init; } = string.Empty;

    [JsonPropertyName("avatar")]
    public string? Avatar { get; init; }

    [JsonPropertyName("status")]
    public string Status { get; init; } = "A";

    [JsonPropertyName("locked")]
    public string Locked { get; init; } = UserLockStatus.None;

    [JsonPropertyName("date_creation")]
    public DateTimeOffset DateCreation { get; init; }

    [JsonPropertyName("user_creation")]
    public string? UserCreation { get; init; }

    [JsonPropertyName("date_modification")]
    public DateTimeOffset? DateModification { get; init; }

    [JsonPropertyName("user_modification")]
    public string? UserModification { get; init; }
}

/// <summary>
/// Payload de solicitud para POST /user/changepw en MicroID.
/// </summary>
public sealed record MicroIdChangePasswordRequest(
    [property: JsonPropertyName("username")] string Username,
    [property: JsonPropertyName("current_password")] string? CurrentPassword,
    [property: JsonPropertyName("verification_code")] string? VerificationCode,
    [property: JsonPropertyName("new_password")] string NewPassword);

/// <summary>
/// Respuesta de POST /user/changepw en MicroID.
/// </summary>
public sealed record MicroIdChangePasswordResponse(
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("password_updated_in_idp")] bool PasswordUpdatedInIdp,
    [property: JsonPropertyName("date_modification")] DateTimeOffset DateModification,
    [property: JsonPropertyName("locked")] string Locked = UserLockStatus.None);

/// <summary>
/// Filtro de consulta para POST /user/list en MicroID.
/// </summary>
public sealed record MicroIdListUserFilter(
    [property: JsonPropertyName("status")] string? Status = null,
    [property: JsonPropertyName("sysauth")] string? Sysauth = null,
    [property: JsonPropertyName("search")] string? Search = null);

/// <summary>
/// Payload de solicitud para POST /user/list en MicroID.
/// Permite IdSystem = null para búsqueda global en app_user (activos e inactivos).
/// </summary>
public sealed record MicroIdListUserRequest(
    [property: JsonPropertyName("id_system")] int? IdSystem,
    [property: JsonPropertyName("filter")] MicroIdListUserFilter? Filter = null);

/// <summary>
/// Respuesta de POST /user/list en MicroID.
/// </summary>
public sealed record MicroIdListUserResponse(
    [property: JsonPropertyName("items")] IReadOnlyList<UserDetailResponse> Items,
    [property: JsonPropertyName("total")] int Total);

/// <summary>
/// Payload de solicitud para POST /user/create en MicroID.
/// La propiedad Password nunca debe registrarse en logs.
/// </summary>
public sealed record MicroIdCreateUserRequest(
    [property: JsonPropertyName("username")] string Username,
    [property: JsonPropertyName("password")] string? Password,
    [property: JsonPropertyName("sysauth")] string Sysauth,
    [property: JsonPropertyName("mfa")] string Mfa,
    [property: JsonPropertyName("alias")] string? Alias,
    [property: JsonPropertyName("first_name")] string FirstName,
    [property: JsonPropertyName("last_name")] string? LastName,
    [property: JsonPropertyName("email")] string Email,
    [property: JsonPropertyName("avatar")] string? Avatar);

/// <summary>
/// Respuesta de POST /user/create en MicroID.
/// </summary>
public sealed record MicroIdCreateUserResponse(
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("external_id")] string ExternalId,
    [property: JsonPropertyName("username")] string Username,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("date_creation")] DateTimeOffset DateCreation,
    [property: JsonPropertyName("locked")] string Locked = UserLockStatus.None);

/// <summary>
/// Payload de solicitud para POST /user/update en MicroID.
/// </summary>
public sealed record MicroIdUpdateUserRequest(
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("sysauth")] string Sysauth,
    [property: JsonPropertyName("mfa")] string Mfa,
    [property: JsonPropertyName("alias")] string? Alias,
    [property: JsonPropertyName("first_name")] string FirstName,
    [property: JsonPropertyName("last_name")] string? LastName,
    [property: JsonPropertyName("email")] string Email,
    [property: JsonPropertyName("avatar")] string? Avatar);

/// <summary>
/// Respuesta de POST /user/update en MicroID.
/// </summary>
public sealed record MicroIdUpdateUserResponse(
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("external_id")] string ExternalId,
    [property: JsonPropertyName("updated")] bool Updated,
    [property: JsonPropertyName("idp_synced")] bool IdpSynced,
    [property: JsonPropertyName("date_modification")] DateTimeOffset DateModification);

/// <summary>
/// Payload de solicitud para POST /user/delete en MicroID.
/// </summary>
public sealed record MicroIdDeleteUserRequest(
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("del_description")] string? DelDescription = null);

/// <summary>
/// Respuesta de POST /user/delete en MicroID.
/// </summary>
public sealed record MicroIdDeleteUserResponse(
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("idp_disabled")] bool IdpDisabled,
    [property: JsonPropertyName("cascaded_systems")] int CascadedSystems,
    [property: JsonPropertyName("cascaded_roles")] int CascadedRoles);

/// <summary>
/// Payload de solicitud para POST /user/reactivate en MicroID.
/// </summary>
public sealed record MicroIdReactivateUserRequest(
    [property: JsonPropertyName("id_user")] int IdUser);

/// <summary>
/// Respuesta de POST /user/reactivate en MicroID.
/// </summary>
public sealed record MicroIdReactivateUserResponse(
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("idp_enabled")] bool IdpEnabled,
    [property: JsonPropertyName("date_modification")] DateTimeOffset DateModification);

/// <summary>
/// Filtro de consulta para POST /user/listrole en MicroID.
/// </summary>
public sealed record MicroIdListUserRolesFilter(
    [property: JsonPropertyName("status")] string? Status = null,
    [property: JsonPropertyName("is_admin")] bool? IsAdmin = null,
    [property: JsonPropertyName("search")] string? Search = null);

/// <summary>
/// Payload de solicitud para POST /user/listrole en MicroID.
/// </summary>
public sealed record MicroIdListUserRolesRequest(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("filter")] MicroIdListUserRolesFilter? Filter = null);

/// <summary>
/// Elemento de rol asignado a un usuario devuelto por POST /user/listrole en MicroID.
/// </summary>
public sealed record MicroIdUserRoleItemResponse(
    [property: JsonPropertyName("id_user_role")] int IdUserRole,
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("codename")] string Codename,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("is_admin")] bool IsAdmin,
    [property: JsonPropertyName("date_creation")] DateTimeOffset DateCreation,
    [property: JsonPropertyName("user_creation")] string UserCreation);

/// <summary>
/// Respuesta de POST /user/listrole en MicroID.
/// </summary>
public sealed record MicroIdListUserRolesResponse(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("items")] IReadOnlyList<MicroIdUserRoleItemResponse> Items,
    [property: JsonPropertyName("total")] int Total);

/// <summary>
/// Filtro opcional para POST /user/oplistrole en MicroID.
/// </summary>
public sealed record MicroIdOpListUserRolesFilter(
    [property: JsonPropertyName("is_admin")] bool? IsAdmin = null,
    [property: JsonPropertyName("search")] string? Search = null);

/// <summary>
/// Payload de solicitud para POST /user/oplistrole en MicroID (roles activos del sistema no asignados al usuario).
/// </summary>
public sealed record MicroIdOpListUserRolesRequest(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("filter")] MicroIdOpListUserRolesFilter? Filter = null);

/// <summary>
/// Respuesta de POST /user/oplistrole en MicroID.
/// </summary>
public sealed record MicroIdOpListUserRolesResponse(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("items")] IReadOnlyList<MicroIdRoleDetailResponse> Items,
    [property: JsonPropertyName("total")] int Total);

/// <summary>
/// Payload de solicitud para POST /user/addrole en MicroID.
/// </summary>
public sealed record MicroIdAddRoleToUserRequest(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("id_roles")] IReadOnlyList<int> IdRoles);

/// <summary>
/// Respuesta de POST /user/addrole en MicroID.
/// </summary>
public sealed record MicroIdAddRoleToUserResponse(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("assigned_roles")] IReadOnlyList<int> AssignedRoles,
    [property: JsonPropertyName("omitted_roles")] IReadOnlyList<int> OmittedRoles);

/// <summary>
/// Payload de solicitud para POST /user/removerole en MicroID.
/// </summary>
public sealed record MicroIdRemoveRoleFromUserRequest(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("id_roles")] IReadOnlyList<int> IdRoles,
    [property: JsonPropertyName("del_description")] string? DelDescription = null);

/// <summary>
/// Respuesta de POST /user/removerole en MicroID.
/// </summary>
public sealed record MicroIdRemoveRoleFromUserResponse(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("removed_roles")] IReadOnlyList<int> RemovedRoles);
