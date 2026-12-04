using System.Text.Json.Serialization;

namespace Vogel.Server.Models.MicroId;

/// <summary>
/// Payload de solicitud para POST /sysusr/create en MicroID.
/// </summary>
public sealed record MicroIdCreateUserSystemRequest(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_user")] int IdUser);

/// <summary>
/// Respuesta de POST /sysusr/create en MicroID.
/// </summary>
public sealed record MicroIdCreateUserSystemResponse(
    [property: JsonPropertyName("id_user_system")] int IdUserSystem,
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("date_creation")] DateTimeOffset DateCreation,
    [property: JsonPropertyName("user_creation")] string UserCreation);

/// <summary>
/// Payload de solicitud para POST /sysusr/get en MicroID.
/// </summary>
public sealed record MicroIdGetUserSystemRequest(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_user")] int IdUser);

/// <summary>
/// Respuesta de POST /sysusr/get en MicroID.
/// </summary>
public sealed record MicroIdUserSystemDetailResponse(
    [property: JsonPropertyName("id_user_system")] int IdUserSystem,
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("date_creation")] DateTimeOffset DateCreation,
    [property: JsonPropertyName("user_creation")] string UserCreation);

/// <summary>
/// Payload de solicitud para POST /sysusr/delete en MicroID.
/// </summary>
public sealed record MicroIdDeleteUserSystemRequest(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("del_description")] string? DelDescription = null);

/// <summary>
/// Respuesta de POST /sysusr/delete en MicroID.
/// </summary>
public sealed record MicroIdDeleteUserSystemResponse(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("deleted")] bool Deleted,
    [property: JsonPropertyName("cascaded_roles")] int CascadedRoles);

/// <summary>
/// Filtro para POST /sysusr/listsys en MicroID.
/// </summary>
public sealed record MicroIdListUserSystemsFilter(
    [property: JsonPropertyName("status")] string? Status = null,
    [property: JsonPropertyName("search")] string? Search = null);

/// <summary>
/// Payload de solicitud para POST /sysusr/listsys en MicroID.
/// </summary>
public sealed record MicroIdListUserSystemsRequest(
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("filter")] MicroIdListUserSystemsFilter? Filter = null);

/// <summary>
/// Elemento de sistema devuelto por POST /sysusr/listsys y POST /sysusr/oplistsys en MicroID.
/// </summary>
public sealed record MicroIdUserSystemItemResponse(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("alias")] string Alias,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("auth_options")] IReadOnlyList<string>? AuthOptions,
    [property: JsonPropertyName("allow_self_registration")] bool AllowSelfRegistration,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("date_creation")] DateTimeOffset DateCreation);

/// <summary>
/// Respuesta de POST /sysusr/listsys en MicroID.
/// </summary>
public sealed record MicroIdListUserSystemsResponse(
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("systems")] IReadOnlyList<MicroIdUserSystemItemResponse> Systems,
    [property: JsonPropertyName("total")] int Total);

/// <summary>
/// Filtro para POST /sysusr/oplistsys en MicroID.
/// </summary>
public sealed record MicroIdOpListUserSystemsFilter(
    [property: JsonPropertyName("allow_self_registration")] bool? AllowSelfRegistration = null,
    [property: JsonPropertyName("search")] string? Search = null);

/// <summary>
/// Payload de solicitud para POST /sysusr/oplistsys en MicroID.
/// </summary>
public sealed record MicroIdOpListUserSystemsRequest(
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("filter")] MicroIdOpListUserSystemsFilter? Filter = null);

/// <summary>
/// Respuesta de POST /sysusr/oplistsys en MicroID.
/// </summary>
public sealed record MicroIdOpListUserSystemsResponse(
    [property: JsonPropertyName("id_user")] int IdUser,
    [property: JsonPropertyName("available_systems")] IReadOnlyList<MicroIdUserSystemItemResponse> AvailableSystems,
    [property: JsonPropertyName("total")] int Total);
