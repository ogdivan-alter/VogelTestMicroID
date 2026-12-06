using Vogel.Shared.DTOs;

namespace Vogel.Server.Services;

/// <summary>
/// Resultado normalizado de la consulta administrativa de roles en el BFF.
/// </summary>
public sealed record RoleAdminListResult(
    bool Success,
    int StatusCode,
    RoleAdminListResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la consulta individual de un rol en el BFF.
/// </summary>
public sealed record RoleAdminDetailResult(
    bool Success,
    int StatusCode,
    RoleAdminItemDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la creación de un rol en el BFF.
/// </summary>
public sealed record CreateRoleResult(
    bool Success,
    int StatusCode,
    CreateRoleResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la actualización de un rol en el BFF.
/// </summary>
public sealed record UpdateRoleResult(
    bool Success,
    int StatusCode,
    UpdateRoleResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la inactivación lógica de un rol en el BFF.
/// </summary>
public sealed record DeactivateRoleResult(
    bool Success,
    int StatusCode,
    DeactivateRoleResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la reactivación lógica de un rol en el BFF.
/// </summary>
public sealed record ReactivateRoleResult(
    bool Success,
    int StatusCode,
    ReactivateRoleResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la consulta consolidada del árbol de privilegios y permisos de un rol en el BFF.
/// </summary>
public sealed record RolePrivilegesTreeResult(
    bool Success,
    int StatusCode,
    RolePrivilegesTreeResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la sincronización consolidada de privilegios y jerarquía de un rol en el BFF.
/// </summary>
public sealed record SyncRolePrivilegesResult(
    bool Success,
    int StatusCode,
    SyncRolePrivilegesResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Abstracción genérica de proveedor para administración de roles del sistema configurado en el BFF.
/// Permite intercambiar la fuente de datos (MicroID Api, Mock) sin acoplar el controlador.
/// </summary>
public interface IRoleAdminProviderService
{
    Task<RoleAdminListResult> ListRolesAsync(
        string token,
        string? status = null,
        string? search = null,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null);

    Task<RoleAdminDetailResult> GetRoleAsync(
        string token,
        int idRole,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null);

    Task<CreateRoleResult> CreateRoleAsync(
        string token,
        CreateRoleRequestDto request,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null);

    Task<UpdateRoleResult> UpdateRoleAsync(
        string token,
        int idRole,
        UpdateRoleRequestDto request,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null);

    Task<DeactivateRoleResult> DeactivateRoleAsync(
        string token,
        int idRole,
        DeactivateRoleRequestDto? request = null,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null);

    Task<ReactivateRoleResult> ReactivateRoleAsync(
        string token,
        int idRole,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null);

    Task<RolePrivilegesTreeResult> GetRolePrivilegesTreeAsync(
        string token,
        int idRole,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null);

    Task<SyncRolePrivilegesResult> SyncRolePrivilegesAsync(
        string token,
        int idRole,
        SyncRolePrivilegesRequestDto request,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null);
}
