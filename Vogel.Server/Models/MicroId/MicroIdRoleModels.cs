using System.Text.Json.Serialization;

namespace Vogel.Server.Models.MicroId;

/// <summary>
/// Filtro de consulta para POST /role/list en MicroID.
/// </summary>
public sealed record MicroIdListRoleFilter(
    [property: JsonPropertyName("status")] string? Status = null,
    [property: JsonPropertyName("search")] string? Search = null);

/// <summary>
/// Payload de solicitud para POST /role/list en MicroID.
/// </summary>
public sealed record MicroIdListRoleRequest(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("filter")] MicroIdListRoleFilter? Filter = null);

/// <summary>
/// Detalle de un rol retornado por POST /role/get y POST /role/list en MicroID.
/// </summary>
public sealed record MicroIdRoleDetailResponse(
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("codename")] string Codename,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("is_admin")] bool IsAdmin,
    [property: JsonPropertyName("date_creation")] DateTimeOffset DateCreation,
    [property: JsonPropertyName("user_creation")] string UserCreation,
    [property: JsonPropertyName("date_modification")] DateTimeOffset? DateModification = null,
    [property: JsonPropertyName("user_modification")] string? UserModification = null);

/// <summary>
/// Respuesta de POST /role/list en MicroID.
/// </summary>
public sealed record MicroIdListRoleResponse(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("items")] IReadOnlyList<MicroIdRoleDetailResponse> Items,
    [property: JsonPropertyName("total")] int Total);

/// <summary>
/// Payload de solicitud para POST /role/get en MicroID.
/// </summary>
public sealed record MicroIdGetRoleRequest(
    [property: JsonPropertyName("id_role")] int IdRole);

/// <summary>
/// Payload de solicitud para POST /role/create en MicroID.
/// </summary>
public sealed record MicroIdCreateRoleRequest(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("codename")] string Codename,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string? Description = null,
    [property: JsonPropertyName("is_admin")] bool IsAdmin = false);

/// <summary>
/// Respuesta de POST /role/create en MicroID.
/// </summary>
public sealed record MicroIdCreateRoleResponse(
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("date_creation")] DateTimeOffset DateCreation);

/// <summary>
/// Payload de solicitud para POST /role/update en MicroID.
/// </summary>
public sealed record MicroIdUpdateRoleRequest(
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("codename")] string Codename,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string? Description = null,
    [property: JsonPropertyName("is_admin")] bool IsAdmin = false);

/// <summary>
/// Respuesta de POST /role/update en MicroID.
/// </summary>
public sealed record MicroIdUpdateRoleResponse(
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("updated")] bool Updated,
    [property: JsonPropertyName("date_modification")] DateTimeOffset DateModification);

/// <summary>
/// Payload de solicitud para POST /role/delete en MicroID.
/// </summary>
public sealed record MicroIdDeleteRoleRequest(
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("del_description")] string? DelDescription = null);

/// <summary>
/// Respuesta de POST /role/delete en MicroID.
/// </summary>
public sealed record MicroIdDeleteRoleResponse(
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("cascaded_privileges")] int CascadedPrivileges,
    [property: JsonPropertyName("cascaded_users")] int CascadedUsers);

/// <summary>
/// Payload de solicitud para POST /role/reactivate en MicroID.
/// </summary>
public sealed record MicroIdReactivateRoleRequest(
    [property: JsonPropertyName("id_role")] int IdRole);

/// <summary>
/// Respuesta de POST /role/reactivate en MicroID.
/// </summary>
public sealed record MicroIdReactivateRoleResponse(
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("date_modification")] DateTimeOffset DateModification);
