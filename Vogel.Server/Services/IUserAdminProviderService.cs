using Vogel.Shared.DTOs;

namespace Vogel.Server.Services;

/// <summary>
/// Resultado normalizado de la consulta administrativa de usuarios en el BFF.
/// </summary>
public sealed record UserAdminListResult(
    bool Success,
    int StatusCode,
    UserAdminListResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la consulta individual de un usuario en el BFF.
/// </summary>
public sealed record UserAdminDetailResult(
    bool Success,
    int StatusCode,
    UserAdminItemDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la creación y vinculación de un usuario en el BFF.
/// </summary>
public sealed record CreateUserResult(
    bool Success,
    int StatusCode,
    CreateUserResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la actualización de un usuario en el BFF.
/// </summary>
public sealed record UpdateUserResult(
    bool Success,
    int StatusCode,
    UpdateUserResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la inactivación lógica de un usuario en el BFF.
/// </summary>
public sealed record DeactivateUserResult(
    bool Success,
    int StatusCode,
    DeactivateUserResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la reactivación lógica de un usuario en el BFF.
/// </summary>
public sealed record ReactivateUserResult(
    bool Success,
    int StatusCode,
    ReactivateUserResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la búsqueda predictiva global de usuarios en el BFF.
/// </summary>
public sealed record UserAdminSearchResult(
    bool Success,
    int StatusCode,
    UserSearchResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la asociación, actualización y reactivación opcional de un usuario existente en el BFF.
/// </summary>
public sealed record UserAdminEnrollResult(
    bool Success,
    int StatusCode,
    EnrollExistingUserResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la consulta de sistemas asociados y disponibles para un usuario en el BFF.
/// </summary>
public sealed record UserAdminSystemsResult(
    bool Success,
    int StatusCode,
    UserSystemsResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la sincronización de sistemas asociados y disponibles de un usuario en el BFF.
/// </summary>
public sealed record UserAdminSyncSystemsResult(
    bool Success,
    int StatusCode,
    SyncUserSystemsResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la consulta de roles activos asignables del sistema actual en el BFF.
/// </summary>
public sealed record UserAdminAssignableRolesResult(
    bool Success,
    int StatusCode,
    List<UserRoleAssignmentItemDto>? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la consulta de roles activos asignados y disponibles de un usuario en el BFF.
/// </summary>
public sealed record UserAdminRolesResult(
    bool Success,
    int StatusCode,
    UserRolesResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Resultado normalizado de la sincronización de roles activos asignados y disponibles de un usuario en el BFF.
/// </summary>
public sealed record UserAdminSyncRolesResult(
    bool Success,
    int StatusCode,
    SyncUserRolesResponseDto? Data,
    BackendErrorDto? Error);

/// <summary>
/// Abstracción genérica de proveedor para administración de usuarios del sistema configurado en el BFF.
/// Permite intercambiar la fuente de datos (MicroID Api, Mock) sin acoplar el controlador.
/// </summary>
public interface IUserAdminProviderService
{
    Task<UserAdminListResult> ListUsersAsync(
        string token,
        string? status = null,
        string? sysauth = null,
        string? search = null,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null);

    Task<UserAdminDetailResult> GetUserAsync(
        string token,
        int idUser,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null);

    Task<CreateUserResult> CreateUserAsync(
        string token,
        CreateUserRequestDto request,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null);

    Task<UpdateUserResult> UpdateUserAsync(
        string token,
        int idUser,
        UpdateUserRequestDto request,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null);

    Task<DeactivateUserResult> DeactivateUserAsync(
        string token,
        int idUser,
        DeactivateUserRequestDto? request = null,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null);

    Task<ReactivateUserResult> ReactivateUserAsync(
        string token,
        int idUser,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null);

    Task<UserAdminSearchResult> SearchGlobalUsersAsync(
        string token,
        string term,
        CancellationToken cancellationToken = default);

    Task<UserAdminEnrollResult> EnrollExistingUserAsync(
        string token,
        int idUser,
        EnrollExistingUserRequestDto request,
        CancellationToken cancellationToken = default);

    Task<UserAdminSystemsResult> GetUserSystemsAsync(
        string token,
        int idUser,
        CancellationToken cancellationToken = default);

    Task<UserAdminSyncSystemsResult> SyncUserSystemsAsync(
        string token,
        int idUser,
        SyncUserSystemsRequestDto request,
        CancellationToken cancellationToken = default);

    Task<UserAdminAssignableRolesResult> ListAssignableRolesAsync(
        string token,
        CancellationToken cancellationToken = default);

    Task<UserAdminRolesResult> GetUserRolesAsync(
        string token,
        int idUser,
        CancellationToken cancellationToken = default);

    Task<UserAdminSyncRolesResult> SyncUserRolesAsync(
        string token,
        int idUser,
        SyncUserRolesRequestDto request,
        CancellationToken cancellationToken = default);
}
