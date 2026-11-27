using Vogel.Shared.DTOs;

namespace Vogel.Server.Services;

/// <summary>
/// Resultado normalizado de la consulta administrativa de sistemas soportados en el BFF.
/// </summary>
public sealed record SystemAdminListResult(
    bool Success,
    int StatusCode,
    SystemAdminListResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la consulta individual de un sistema soportado en el BFF.
/// </summary>
public sealed record SystemAdminDetailResult(
    bool Success,
    int StatusCode,
    SystemAdminItemDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la creación de un sistema soportado en el BFF.
/// </summary>
public sealed record CreateSystemResult(
    bool Success,
    int StatusCode,
    CreateSystemResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la actualización de un sistema soportado en el BFF.
/// </summary>
public sealed record UpdateSystemResult(
    bool Success,
    int StatusCode,
    UpdateSystemResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la inactivación lógica de un sistema soportado en el BFF.
/// </summary>
public sealed record DeactivateSystemResult(
    bool Success,
    int StatusCode,
    DeactivateSystemResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la reactivación lógica de un sistema soportado en el BFF.
/// </summary>
public sealed record ReactivateSystemResult(
    bool Success,
    int StatusCode,
    ReactivateSystemResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Abstracción genérica de proveedor para administración de sistemas soportados en el BFF.
/// Permite intercambiar la fuente de datos (MicroID Api, Mock) sin acoplar el controlador.
/// </summary>
public interface ISystemAdminProviderService
{
    Task<SystemAdminListResult> ListSystemsAsync(
        string token,
        string? status = null,
        bool? allowSelfRegistration = null,
        string? search = null,
        CancellationToken cancellationToken = default);

    Task<SystemAdminDetailResult> GetSystemAsync(
        string token,
        int idSystem,
        CancellationToken cancellationToken = default);

    Task<CreateSystemResult> CreateSystemAsync(
        string token,
        CreateSystemRequestDto request,
        CancellationToken cancellationToken = default);

    Task<UpdateSystemResult> UpdateSystemAsync(
        string token,
        int idSystem,
        UpdateSystemRequestDto request,
        CancellationToken cancellationToken = default);

    Task<DeactivateSystemResult> DeactivateSystemAsync(
        string token,
        int idSystem,
        DeactivateSystemRequestDto? request = null,
        CancellationToken cancellationToken = default);

    Task<ReactivateSystemResult> ReactivateSystemAsync(
        string token,
        int idSystem,
        CancellationToken cancellationToken = default);
}
