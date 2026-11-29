using System.Text.Json.Serialization;

namespace Vogel.Server.Models.MicroId;

/// <summary>
/// Filtro de consulta para POST /supsys/list en MicroID.
/// </summary>
public sealed record MicroIdListSystemFilter(
    [property: JsonPropertyName("status")] string? Status = null,
    [property: JsonPropertyName("allow_self_registration")] bool? AllowSelfRegistration = null,
    [property: JsonPropertyName("search")] string? Search = null);

/// <summary>
/// Payload de solicitud para POST /supsys/list en MicroID.
/// </summary>
public sealed record MicroIdListSystemRequest(
    [property: JsonPropertyName("filter")] MicroIdListSystemFilter? Filter = null);

/// <summary>
/// Detalle de un sistema soportado retornado por POST /supsys/get y POST /supsys/list en MicroID.
/// </summary>
public sealed record MicroIdSystemDetailResponse(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("alias")] string Alias,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("auth_options")] IReadOnlyList<string> AuthOptions,
    [property: JsonPropertyName("allow_self_registration")] bool AllowSelfRegistration,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("date_creation")] DateTimeOffset DateCreation,
    [property: JsonPropertyName("user_creation")] string UserCreation,
    [property: JsonPropertyName("date_modification")] DateTimeOffset? DateModification = null,
    [property: JsonPropertyName("user_modification")] string? UserModification = null);

/// <summary>
/// Respuesta de POST /supsys/list en MicroID.
/// </summary>
public sealed record MicroIdListSystemResponse(
    [property: JsonPropertyName("items")] IReadOnlyList<MicroIdSystemDetailResponse> Items,
    [property: JsonPropertyName("total")] int Total);

/// <summary>
/// Payload de solicitud para POST /supsys/get en MicroID.
/// </summary>
public sealed record MicroIdGetSystemRequest(
    [property: JsonPropertyName("id_system")] int? IdSystem = null,
    [property: JsonPropertyName("alias")] string? Alias = null);

/// <summary>
/// Payload de solicitud para POST /supsys/create en MicroID.
/// </summary>
public sealed record MicroIdCreateSystemRequest(
    [property: JsonPropertyName("alias")] string Alias,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("auth_options")] IReadOnlyList<string> AuthOptions,
    [property: JsonPropertyName("allow_self_registration")] bool AllowSelfRegistration);

/// <summary>
/// Respuesta de POST /supsys/create en MicroID.
/// </summary>
public sealed record MicroIdCreateSystemResponse(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("alias")] string Alias,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("date_creation")] DateTimeOffset DateCreation);

/// <summary>
/// Payload de solicitud para POST /supsys/update en MicroID.
/// </summary>
public sealed record MicroIdUpdateSystemRequest(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("auth_options")] IReadOnlyList<string> AuthOptions,
    [property: JsonPropertyName("allow_self_registration")] bool AllowSelfRegistration);

/// <summary>
/// Respuesta de POST /supsys/update en MicroID.
/// </summary>
public sealed record MicroIdUpdateSystemResponse(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("updated")] bool Updated,
    [property: JsonPropertyName("date_modification")] DateTimeOffset DateModification);

/// <summary>
/// Payload de solicitud para POST /supsys/delete en MicroID.
/// </summary>
public sealed record MicroIdDeleteSystemRequest(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("del_description")] string? DelDescription = null);

/// <summary>
/// Respuesta de POST /supsys/delete en MicroID.
/// </summary>
public sealed record MicroIdDeleteSystemResponse(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("cascaded_users")] int CascadedUsers,
    [property: JsonPropertyName("cascaded_user_roles")] int CascadedUserRoles);

/// <summary>
/// Payload de solicitud para POST /supsys/reactivate en MicroID.
/// </summary>
public sealed record MicroIdReactivateSystemRequest(
    [property: JsonPropertyName("id_system")] int IdSystem);

/// <summary>
/// Respuesta de POST /supsys/reactivate en MicroID.
/// </summary>
public sealed record MicroIdReactivateSystemResponse(
    [property: JsonPropertyName("id_system")] int IdSystem,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("date_modification")] DateTimeOffset DateModification);
