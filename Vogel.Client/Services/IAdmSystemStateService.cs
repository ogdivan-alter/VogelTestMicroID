using Vogel.Shared.DTOs;

namespace Vogel.Client.Services;

/// <summary>
/// Resultado tipado de operaciones individuales contra los endpoints BFF de administración de sistemas soportados.
/// </summary>
public sealed record SystemOperationResult<T>(
    bool Success,
    T? Data,
    int StatusCode,
    string? ErrorMessage);

/// <summary>
/// Servicio de estado compartido (Scoped) para coordinar las vistas dinámicas
/// de Administración de Sistemas Soportados (AdmSystemInfo, AdmSystemCapture, AdmSystemFilter, AdmSystemList y AdmSystemForm).
/// </summary>
public interface IAdmSystemStateService
{
    string ModuleCodename { get; }

    void SetModuleCodename(string? codename);

    bool IsLoading { get; }

    string? ErrorMessage { get; }

    string? SuccessMessage { get; }

    /// <summary>
    /// Filtro de estado: "A" (Activos, por defecto), "I" (Inactivos) o "ALL" (Todos).
    /// </summary>
    string StatusFilter { get; }

    /// <summary>
    /// Filtro de autorregistro: "ALL" (Todos, por defecto), "TRUE" (Sí) o "FALSE" (No).
    /// </summary>
    string SelfRegistrationFilter { get; }

    /// <summary>
    /// Filtro de texto libre sobre alias o nombre.
    /// </summary>
    string SearchFilter { get; }

    IReadOnlyList<SystemAdminItemDto> AllItems { get; }

    IReadOnlyList<SystemAdminItemDto> FilteredItems { get; }

    IReadOnlyList<SystemAdminItemDto> PagedItems { get; }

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

    Task<SystemOperationResult<SystemAdminItemDto>> GetByIdAsync(int id);

    Task<SystemOperationResult<CreateSystemResponseDto>> CreateAsync(CreateSystemRequestDto request);

    Task<SystemOperationResult<UpdateSystemResponseDto>> UpdateAsync(int id, UpdateSystemRequestDto request);

    Task<SystemOperationResult<DeactivateSystemResponseDto>> DeactivateAsync(int id, DeactivateSystemRequestDto? request = null);

    Task<SystemOperationResult<ReactivateSystemResponseDto>> ReactivateAsync(int id);

    void ClearMessages();

    void SetErrorMessage(string message);

    void ClearCatalog();

    void SetStatusFilter(string statusFilter);

    void SetSelfRegistrationFilter(string selfRegFilter);

    void SetSearchFilter(string searchFilter);

    void SetPage(int page);

    void ResetFilters();
}
