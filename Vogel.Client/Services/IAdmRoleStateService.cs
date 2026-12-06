using Vogel.Shared.DTOs;

namespace Vogel.Client.Services;

/// <summary>
/// Resultado tipado de operaciones individuales contra los endpoints BFF de administración de roles.
/// </summary>
public sealed record RoleOperationResult<T>(
    bool Success,
    T? Data,
    int StatusCode,
    string? ErrorMessage);

/// <summary>
/// Servicio de estado compartido (Scoped) para coordinar las vistas dinámicas
/// de Administración de Roles (AdmRoleInfo, AdmRoleCapture, AdmRoleFilter, AdmRoleList y AdmRoleForm).
/// </summary>
public interface IAdmRoleStateService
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
    /// Filtro por tipo de rol: "ALL" (Todos, por defecto), "ADMIN" (IsAdmin = true) o "STANDARD" (IsAdmin = false).
    /// </summary>
    string AdminTypeFilter { get; }

    /// <summary>
    /// Filtro de texto libre sobre codename, nombre o descripción.
    /// </summary>
    string SearchFilter { get; }

    IReadOnlyList<RoleAdminItemDto> AllItems { get; }

    IReadOnlyList<RoleAdminItemDto> FilteredItems { get; }

    IReadOnlyList<RoleAdminItemDto> PagedItems { get; }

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

    Task<RoleOperationResult<RoleAdminItemDto>> GetByIdAsync(int id, int? targetSystemId = null);

    Task<RoleOperationResult<CreateRoleResponseDto>> CreateAsync(CreateRoleRequestDto request);

    Task<RoleOperationResult<UpdateRoleResponseDto>> UpdateAsync(int id, UpdateRoleRequestDto request, int? targetSystemId = null);

    Task<RoleOperationResult<DeactivateRoleResponseDto>> DeactivateAsync(int id, DeactivateRoleRequestDto? request = null, int? targetSystemId = null);

    Task<RoleOperationResult<ReactivateRoleResponseDto>> ReactivateAsync(int id, int? targetSystemId = null);

    Task<RoleOperationResult<RolePrivilegesTreeResponseDto>> GetRolePrivilegesAsync(int idRole, int? targetSystemId = null, CancellationToken cancellationToken = default);

    Task<RoleOperationResult<SyncRolePrivilegesResponseDto>> SyncRolePrivilegesAsync(int idRole, SyncRolePrivilegesRequestDto request, int? targetSystemId = null, CancellationToken cancellationToken = default);

    void ClearMessages();

    void SetErrorMessage(string message);

    void ClearCatalog();

    void SetStatusFilter(string statusFilter);

    void SetAdminTypeFilter(string adminTypeFilter);

    void SetSearchFilter(string searchFilter);

    void SetPage(int page);

    void ResetFilters();
}
