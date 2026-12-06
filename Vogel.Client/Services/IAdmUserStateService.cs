using Vogel.Shared.DTOs;

namespace Vogel.Client.Services;

/// <summary>
/// Resultado tipado de operaciones individuales contra los endpoints BFF de administración de usuarios.
/// </summary>
public sealed record UserOperationResult<T>(
    bool Success,
    T? Data,
    int StatusCode,
    string? ErrorMessage);

/// <summary>
/// Servicio de estado compartido (Scoped) para coordinar las vistas dinámicas
/// de Administración de Usuarios (AdmUserInfo, AdmUserCapture, AdmUserFilter, AdmUserList y AdmUserForm).
/// </summary>
public interface IAdmUserStateService
{
    string ModuleCodename { get; }

    void SetModuleCodename(string? codename);

    string SystemCode { get; }

    int IdSystem { get; }

    bool IsLoading { get; }

    string? ErrorMessage { get; }

    string? SuccessMessage { get; }

    /// <summary>
    /// Filtro de estado: "A" (Activos, por defecto), "I" (Inactivos) o "ALL" (Todos).
    /// </summary>
    string StatusFilter { get; }

    /// <summary>
    /// Filtro por método de autenticación: "ALL" (Todos, por defecto), "self", "LDAP" u "OIDC".
    /// </summary>
    string SysauthFilter { get; }

    /// <summary>
    /// Filtro de texto libre sobre username, nombre, apellido, correo o alias.
    /// </summary>
    string SearchFilter { get; }

    IReadOnlyList<UserAdminItemDto> AllItems { get; }

    IReadOnlyList<UserAdminItemDto> FilteredItems { get; }

    IReadOnlyList<UserAdminItemDto> PagedItems { get; }

    int CurrentPage { get; }

    int PageSize { get; }

    int TotalFilteredCount { get; }

    int TotalCount { get; }

    int ActiveCount { get; }

    int InactiveCount { get; }

    int? SelectedEditId { get; }

    event Action? OnStateChanged;

    Task LoadAsync();

    void SetSelectedEditId(int id);

    void ClearSelectedEditId();

    Task<UserOperationResult<UserAdminItemDto>> GetByIdAsync(int id);

    Task<UserOperationResult<CreateUserResponseDto>> CreateAsync(CreateUserRequestDto request);

    Task<UserOperationResult<UpdateUserResponseDto>> UpdateAsync(int id, UpdateUserRequestDto request);

    Task<UserOperationResult<DeactivateUserResponseDto>> DeactivateAsync(int id, DeactivateUserRequestDto? request = null);

    Task<UserOperationResult<ReactivateUserResponseDto>> ReactivateAsync(int id);

    Task<UserOperationResult<UserSearchResponseDto>> SearchGlobalUsersAsync(string term, CancellationToken cancellationToken = default);

    Task<UserOperationResult<EnrollExistingUserResponseDto>> EnrollExistingUserAsync(int idUser, EnrollExistingUserRequestDto request, CancellationToken cancellationToken = default);

    Task<UserOperationResult<UserSystemsResponseDto>> GetUserSystemsAsync(int idUser, CancellationToken cancellationToken = default);

    Task<UserOperationResult<IReadOnlyList<UserSystemAssignmentItemDto>>> GetActiveSystemsForNewUserAsync(CancellationToken cancellationToken = default);

    Task<UserOperationResult<SyncUserSystemsResponseDto>> SyncUserSystemsAsync(int idUser, SyncUserSystemsRequestDto request, CancellationToken cancellationToken = default);

    Task<UserOperationResult<IReadOnlyList<UserRoleAssignmentItemDto>>> GetAssignableRolesAsync(CancellationToken cancellationToken = default);

    Task<UserOperationResult<UserRolesResponseDto>> GetUserRolesAsync(int idUser, CancellationToken cancellationToken = default);

    Task<UserOperationResult<SyncUserRolesResponseDto>> SyncUserRolesAsync(int idUser, SyncUserRolesRequestDto request, CancellationToken cancellationToken = default);

    void ClearMessages();

    void SetErrorMessage(string message);

    void ClearCatalog();

    void SetStatusFilter(string statusFilter);

    void SetSysauthFilter(string sysauthFilter);

    void SetSearchFilter(string searchFilter);

    void SetPage(int page);

    void ResetFilters();
}
