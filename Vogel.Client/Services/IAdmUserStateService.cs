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

    IReadOnlyList<SystemAdminItemDto> AvailableSystems { get; }

    int? SelectedSystemId { get; }

    bool IsLoadingSystems { get; }

    event Action? OnStateChanged;

    Task LoadAsync();

    Task LoadAvailableSystemsAsync(CancellationToken cancellationToken = default);

    Task SetSelectedSystemAsync(int? idSystem, CancellationToken cancellationToken = default);

    void SetSelectedEditId(int id);

    void ClearSelectedEditId();

    Task<UserOperationResult<UserAdminItemDto>> GetByIdAsync(int id, int? targetSystemId = null);

    Task<UserOperationResult<CreateUserResponseDto>> CreateAsync(CreateUserRequestDto request);

    Task<UserOperationResult<UpdateUserResponseDto>> UpdateAsync(int id, UpdateUserRequestDto request, int? targetSystemId = null);

    Task<UserOperationResult<DeactivateUserResponseDto>> DeactivateAsync(int id, DeactivateUserRequestDto? request = null, int? targetSystemId = null);

    Task<UserOperationResult<ReactivateUserResponseDto>> ReactivateAsync(int id, int? targetSystemId = null);

    void ClearMessages();

    void SetErrorMessage(string message);

    void ClearCatalog();

    void SetStatusFilter(string statusFilter);

    void SetSysauthFilter(string sysauthFilter);

    void SetSearchFilter(string searchFilter);

    void SetPage(int page);

    void ResetFilters();
}
