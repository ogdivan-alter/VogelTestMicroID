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
