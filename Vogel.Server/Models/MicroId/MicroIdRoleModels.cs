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

/// <summary>
/// Filtro opcional para POST /role/listpriv en MicroID.
/// </summary>
public sealed record MicroIdListRolePrivilegesFilter(
    [property: JsonPropertyName("group_name")] string? GroupName = null,
    [property: JsonPropertyName("search")] string? Search = null);

/// <summary>
/// Payload de solicitud para POST /role/listpriv en MicroID (privilegios activos asignados al rol).
/// </summary>
public sealed record MicroIdListRolePrivilegesRequest(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("filter")] MicroIdListRolePrivilegesFilter? Filter = null);

/// <summary>
/// Elemento de privilegio asignado a un rol retornado por POST /role/listpriv en MicroID.
/// </summary>
public sealed record MicroIdRolePrivilegeItemResponse(
    [property: JsonPropertyName("id_role_privilege")] int IdRolePrivilege,
    [property: JsonPropertyName("id_privilege")] int IdPrivilege,
    [property: JsonPropertyName("id_parent")] int IdParent,
    [property: JsonPropertyName("codename")] string Codename,
    [property: JsonPropertyName("group_name")] string GroupName,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("icon")] string? Icon,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("access")] MicroIdPrivilegeAccess Access,
    [property: JsonPropertyName("date_creation")] DateTimeOffset DateCreation,
    [property: JsonPropertyName("user_creation")] string UserCreation,
    [property: JsonPropertyName("sort_order")] int SortOrder = 0);

/// <summary>
/// Respuesta de POST /role/listpriv en MicroID.
/// </summary>
public sealed record MicroIdListRolePrivilegesResponse(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("items")] IReadOnlyList<MicroIdRolePrivilegeItemResponse> Items,
    [property: JsonPropertyName("total")] int Total);

/// <summary>
/// Filtro opcional para POST /role/oplistpriv en MicroID.
/// </summary>
public sealed record MicroIdOpListRolePrivilegesFilter(
    [property: JsonPropertyName("group_name")] string? GroupName = null,
    [property: JsonPropertyName("search")] string? Search = null);

/// <summary>
/// Payload de solicitud para POST /role/oplistpriv en MicroID (privilegios activos del sistema no asignados al rol).
/// </summary>
public sealed record MicroIdOpListRolePrivilegesRequest(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("filter")] MicroIdOpListRolePrivilegesFilter? Filter = null);

/// <summary>
/// Respuesta de POST /role/oplistpriv en MicroID.
/// </summary>
public sealed record MicroIdOpListRolePrivilegesResponse(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("items")] IReadOnlyList<MicroIdPrivilegeDetailResponse> Items,
    [property: JsonPropertyName("total")] int Total);

/// <summary>
/// Elemento de asociación/modificación de privilegio y matriz JSONB access para POST /role/add y POST /role/updatepriv.
/// </summary>
public sealed record MicroIdRolePrivilegeMutationItem(
    [property: JsonPropertyName("id_privilege")] int IdPrivilege,
    [property: JsonPropertyName("access")] MicroIdPrivilegeAccess Access);

/// <summary>
/// Payload de solicitud para POST /role/add en MicroID.
/// </summary>
public sealed record MicroIdAddPrivilegeToRoleRequest(
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("privileges")] IReadOnlyList<MicroIdRolePrivilegeMutationItem> Privileges);

/// <summary>
/// Respuesta de POST /role/add en MicroID.
/// </summary>
public sealed record MicroIdAddPrivilegeToRoleResponse(
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("processed_privileges")] IReadOnlyList<int> ProcessedPrivileges,
    [property: JsonPropertyName("omitted_privileges")] IReadOnlyList<int> OmittedPrivileges);

/// <summary>
/// Payload de solicitud para POST /role/updatepriv en MicroID.
/// </summary>
public sealed record MicroIdUpdatePrivilegeOfRoleRequest(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("privileges")] IReadOnlyList<MicroIdRolePrivilegeMutationItem> Privileges);

/// <summary>
/// Respuesta de POST /role/updatepriv en MicroID.
/// </summary>
public sealed record MicroIdUpdatePrivilegeOfRoleResponse(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("updated_privileges")] IReadOnlyList<int> UpdatedPrivileges,
    [property: JsonPropertyName("total_updated")] int TotalUpdated);

/// <summary>
/// Payload de solicitud para POST /role/remove en MicroID.
/// </summary>
public sealed record MicroIdRemovePrivilegeFromRoleRequest(
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("id_privileges")] IReadOnlyList<int> IdPrivileges,
    [property: JsonPropertyName("del_description")] string? DelDescription = null);

/// <summary>
/// Respuesta de POST /role/remove en MicroID.
/// </summary>
public sealed record MicroIdRemovePrivilegeFromRoleResponse(
    [property: JsonPropertyName("id_role")] int IdRole,
    [property: JsonPropertyName("removed_privileges")] IReadOnlyList<int> RemovedPrivileges);
