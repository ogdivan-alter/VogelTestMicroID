using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;

namespace Vogel.Client.Services;

/// <summary>
/// Implementación del estado compartido para Administración de Roles (AdmRole).
/// Consume exclusivamente el endpoint BFF 'api/roles' adjuntando el token Bearer de sesión.
/// </summary>
public sealed class AdmRoleStateService : IAdmRoleStateService
{
    private const string DefaultSystemCode = "MICROID";
    private const string ModuleRouteAction = "/admsec/role";
    private const int DefaultPageSize = 10;

    private readonly HttpClient _httpClient;
    private readonly ISecureSessionStorageService _sessionStorage;
    private readonly IClientLogger _logger;
    private readonly SessionState _sessionState;

    private List<RoleAdminItemDto> _allItems = new();
    private List<RoleAdminItemDto> _filteredItems = new();
    private List<RoleAdminItemDto> _pagedItems = new();
    private List<SystemAdminItemDto> _availableSystems = new();

    public AdmRoleStateService(
        HttpClient httpClient,
        ISecureSessionStorageService sessionStorage,
        IClientLogger logger,
        SessionState sessionState)
    {
        _httpClient = httpClient;
        _sessionStorage = sessionStorage;
        _logger = logger;
        _sessionState = sessionState;
    }

    public string ModuleCodename { get; private set; } = string.Empty;

    public string SystemCode { get; private set; } = DefaultSystemCode;

    public int IdSystem { get; private set; }

    public bool IsLoading { get; private set; }

    public string? ErrorMessage { get; private set; }

    public string? SuccessMessage { get; private set; }

    public string StatusFilter { get; private set; } = "A";

    public string AdminTypeFilter { get; private set; } = "ALL";

    public string SearchFilter { get; private set; } = string.Empty;

    public IReadOnlyList<RoleAdminItemDto> AllItems => _allItems;

    public IReadOnlyList<RoleAdminItemDto> FilteredItems => _filteredItems;

    public IReadOnlyList<RoleAdminItemDto> PagedItems => _pagedItems;

    public int CurrentPage { get; private set; } = 1;

    public int PageSize => DefaultPageSize;

    public int TotalFilteredCount => _filteredItems.Count;

    public int TotalCount => _allItems.Count;

    public int ActiveCount => _allItems.Count(x => string.Equals(x.Status, "A", StringComparison.OrdinalIgnoreCase));

    public int InactiveCount => _allItems.Count(x => string.Equals(x.Status, "I", StringComparison.OrdinalIgnoreCase));

    public int? SelectedEditId { get; private set; }

    public IReadOnlyList<SystemAdminItemDto> AvailableSystems => _availableSystems;

    public int? SelectedSystemId { get; private set; }

    public bool IsLoadingSystems { get; private set; }

    public event Action? OnStateChanged;

    public async Task LoadAvailableSystemsAsync(CancellationToken cancellationToken = default)
    {
        if (!_sessionState.IsMicroIdSystemAdmin)
        {
            _availableSystems = new List<SystemAdminItemDto>();
            SelectedSystemId = null;
            IsLoadingSystems = false;
            NotifyStateChanged();
            return;
        }

        IsLoadingSystems = true;
        NotifyStateChanged();

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Get, "api/systems?status=A");
            using var response = await _httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _availableSystems = new List<SystemAdminItemDto>();
                await _logger.LogWarningAsync(
                    $"Consulta a api/systems?status=A rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmRoleStateService));
                return;
            }

            var payload = await response.Content.ReadFromJsonAsync<SystemAdminListResponseDto>(cancellationToken: cancellationToken);
            _availableSystems = (payload?.Items ?? new List<SystemAdminItemDto>())
                .Where(s => string.Equals(s.Status, "A", StringComparison.OrdinalIgnoreCase))
                .OrderBy(s => s.IdSystem)
                .ToList();
        }
        catch (Exception ex)
        {
            _availableSystems = new List<SystemAdminItemDto>();
            await _logger.LogErrorAsync(
                "Error inesperado al consultar api/systems?status=A.",
                ex,
                nameof(AdmRoleStateService));
        }
        finally
        {
            IsLoadingSystems = false;
            NotifyStateChanged();
        }
    }

    public async Task SetSelectedSystemAsync(int? idSystem, CancellationToken cancellationToken = default)
    {
        if (!_sessionState.IsMicroIdSystemAdmin)
        {
            return;
        }

        var normalized = idSystem is > 0 ? idSystem : null;
        if (SelectedSystemId == normalized)
        {
            return;
        }

        SelectedSystemId = normalized;
        NotifyStateChanged();
        await LoadAsync();
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        ErrorMessage = null;
        NotifyStateChanged();

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Get, AppendSystemQuery("api/roles"));
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                _allItems = new List<RoleAdminItemDto>();
                ApplyFiltersAndPagination(resetPage: true);

                ErrorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible cargar los roles del sistema. Intente nuevamente.");

                await _logger.LogWarningAsync(
                    $"Consulta a api/roles rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmRoleStateService));
                return;
            }

            var payload = await response.Content.ReadFromJsonAsync<RoleAdminListResponseDto>();
            if (payload is null)
            {
                _allItems = new List<RoleAdminItemDto>();
                ApplyFiltersAndPagination(resetPage: true);
                ErrorMessage = "Respuesta vacía del servidor al consultar roles.";
                return;
            }

            SystemCode = !string.IsNullOrWhiteSpace(payload.SystemCode) ? payload.SystemCode : DefaultSystemCode;
            IdSystem = payload.IdSystem;
            _allItems = payload.Items ?? new List<RoleAdminItemDto>();

            ApplyFiltersAndPagination(resetPage: true);
        }
        catch (Exception ex)
        {
            _allItems = new List<RoleAdminItemDto>();
            ApplyFiltersAndPagination(resetPage: true);
            ErrorMessage = "Ocurrió un error al consultar los roles del sistema.";
            await _logger.LogErrorAsync(
                "Error inesperado al consultar api/roles.",
                ex,
                nameof(AdmRoleStateService));
        }
        finally
        {
            IsLoading = false;
            NotifyStateChanged();
        }
    }

    public void SetSelectedEditId(int id)
    {
        var normalized = id > 0 ? id : (int?)null;
        if (SelectedEditId == normalized)
        {
            return;
        }

        SelectedEditId = normalized;
        NotifyStateChanged();
    }

    public void ClearSelectedEditId()
    {
        if (!SelectedEditId.HasValue)
        {
            return;
        }

        SelectedEditId = null;
        NotifyStateChanged();
    }

    public async Task<RoleOperationResult<RoleAdminItemDto>> GetByIdAsync(int id, int? targetSystemId = null)
    {
        if (id <= 0)
        {
            return new RoleOperationResult<RoleAdminItemDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "El identificador del rol no es válido.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Get, AppendSystemQuery($"api/roles/{id}", targetSystemId));
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible consultar el detalle del rol.");

                await _logger.LogWarningAsync(
                    $"Consulta a api/roles/{id} rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmRoleStateService));

                return new RoleOperationResult<RoleAdminItemDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<RoleAdminItemDto>();
            if (data is null)
            {
                return new RoleOperationResult<RoleAdminItemDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al consultar el rol.");
            }

            return new RoleOperationResult<RoleAdminItemDto>(true, data, (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al consultar api/roles/{id}.",
                ex,
                nameof(AdmRoleStateService));

            return new RoleOperationResult<RoleAdminItemDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al consultar el detalle del rol.");
        }
    }

    public async Task<RoleOperationResult<CreateRoleResponseDto>> CreateAsync(CreateRoleRequestDto requestDto)
    {
        if (requestDto is null)
        {
            return new RoleOperationResult<CreateRoleResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "Los datos del rol son obligatorios.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Post, AppendSystemQuery("api/roles", requestDto.IdSystem), requestDto);
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible crear el rol. Verifique los datos e intente nuevamente.");

                await _logger.LogWarningAsync(
                    $"Solicitud POST api/roles rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmRoleStateService));

                return new RoleOperationResult<CreateRoleResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<CreateRoleResponseDto>();
            if (data is null)
            {
                return new RoleOperationResult<CreateRoleResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al crear el rol.");
            }

            if (CanReloadCatalog())
            {
                await LoadAsync();
            }

            return new RoleOperationResult<CreateRoleResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                "Error inesperado al crear rol en api/roles.",
                ex,
                nameof(AdmRoleStateService));

            return new RoleOperationResult<CreateRoleResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al crear el rol.");
        }
    }

    public async Task<RoleOperationResult<UpdateRoleResponseDto>> UpdateAsync(int id, UpdateRoleRequestDto requestDto, int? targetSystemId = null)
    {
        if (id <= 0)
        {
            return new RoleOperationResult<UpdateRoleResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "El identificador del rol no es válido.");
        }

        if (requestDto is null)
        {
            return new RoleOperationResult<UpdateRoleResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "Los datos del rol son obligatorios.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Put, AppendSystemQuery($"api/roles/{id}", targetSystemId), requestDto);
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible actualizar el rol. Verifique los datos e intente nuevamente.");

                await _logger.LogWarningAsync(
                    $"Solicitud PUT api/roles/{id} rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmRoleStateService));

                return new RoleOperationResult<UpdateRoleResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<UpdateRoleResponseDto>();
            if (data is null)
            {
                return new RoleOperationResult<UpdateRoleResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al actualizar el rol.");
            }

            if (CanReloadCatalog())
            {
                await LoadAsync();
            }

            return new RoleOperationResult<UpdateRoleResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al actualizar rol en api/roles/{id}.",
                ex,
                nameof(AdmRoleStateService));

            return new RoleOperationResult<UpdateRoleResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al actualizar el rol.");
        }
    }

    public async Task<RoleOperationResult<DeactivateRoleResponseDto>> DeactivateAsync(int id, DeactivateRoleRequestDto? requestDto = null, int? targetSystemId = null)
    {
        if (id <= 0)
        {
            return new RoleOperationResult<DeactivateRoleResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "El identificador del rol no es válido.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Delete, AppendSystemQuery($"api/roles/{id}", targetSystemId), requestDto);
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible inactivar el rol.");

                await _logger.LogWarningAsync(
                    $"Solicitud DELETE api/roles/{id} rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmRoleStateService));

                return new RoleOperationResult<DeactivateRoleResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<DeactivateRoleResponseDto>();
            if (data is null)
            {
                return new RoleOperationResult<DeactivateRoleResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al inactivar el rol.");
            }

            if (CanReloadCatalog())
            {
                await LoadAsync();
            }

            return new RoleOperationResult<DeactivateRoleResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al inactivar rol en api/roles/{id}.",
                ex,
                nameof(AdmRoleStateService));

            return new RoleOperationResult<DeactivateRoleResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al inactivar el rol.");
        }
    }

    public async Task<RoleOperationResult<ReactivateRoleResponseDto>> ReactivateAsync(int id, int? targetSystemId = null)
    {
        SuccessMessage = null;

        if (id <= 0)
        {
            ErrorMessage = "El identificador del rol no es válido.";
            NotifyStateChanged();
            return new RoleOperationResult<ReactivateRoleResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                ErrorMessage);
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Post, AppendSystemQuery($"api/roles/{id}/reactivate", targetSystemId));
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible reactivar el rol.");

                await _logger.LogWarningAsync(
                    $"Solicitud POST api/roles/{id}/reactivate rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmRoleStateService));

                ErrorMessage = errorMessage;
                SuccessMessage = null;
                NotifyStateChanged();

                return new RoleOperationResult<ReactivateRoleResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<ReactivateRoleResponseDto>();
            if (data is null)
            {
                ErrorMessage = "Respuesta vacía del servidor al reactivar el rol.";
                SuccessMessage = null;
                NotifyStateChanged();

                return new RoleOperationResult<ReactivateRoleResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    ErrorMessage);
            }

            if (CanReloadCatalog())
            {
                await LoadAsync();
            }

            if (string.IsNullOrWhiteSpace(ErrorMessage))
            {
                SuccessMessage = "Rol reactivado exitosamente.";
                NotifyStateChanged();
            }

            return new RoleOperationResult<ReactivateRoleResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al reactivar rol en api/roles/{id}/reactivate.",
                ex,
                nameof(AdmRoleStateService));

            ErrorMessage = "Ocurrió un error al reactivar el rol.";
            SuccessMessage = null;
            NotifyStateChanged();

            return new RoleOperationResult<ReactivateRoleResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                ErrorMessage);
        }
    }

    public async Task<RoleOperationResult<RolePrivilegesTreeResponseDto>> GetRolePrivilegesAsync(
        int idRole,
        int? targetSystemId = null,
        CancellationToken cancellationToken = default)
    {
        if (idRole <= 0)
        {
            return new RoleOperationResult<RolePrivilegesTreeResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "El identificador del rol no es válido.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(
                HttpMethod.Get,
                AppendSystemQuery($"api/roles/{idRole}/privileges", targetSystemId));
            using var response = await _httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible consultar los privilegios del rol.");

                await _logger.LogWarningAsync(
                    $"Consulta a api/roles/{idRole}/privileges rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmRoleStateService));

                return new RoleOperationResult<RolePrivilegesTreeResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<RolePrivilegesTreeResponseDto>(cancellationToken: cancellationToken);
            if (data is null)
            {
                return new RoleOperationResult<RolePrivilegesTreeResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al consultar los privilegios del rol.");
            }

            return new RoleOperationResult<RolePrivilegesTreeResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al consultar api/roles/{idRole}/privileges.",
                ex,
                nameof(AdmRoleStateService));

            return new RoleOperationResult<RolePrivilegesTreeResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al consultar los privilegios del rol.");
        }
    }

    public async Task<RoleOperationResult<SyncRolePrivilegesResponseDto>> SyncRolePrivilegesAsync(
        int idRole,
        SyncRolePrivilegesRequestDto requestDto,
        int? targetSystemId = null,
        CancellationToken cancellationToken = default)
    {
        if (idRole <= 0)
        {
            return new RoleOperationResult<SyncRolePrivilegesResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "El identificador del rol no es válido.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(
                HttpMethod.Put,
                AppendSystemQuery($"api/roles/{idRole}/privileges", targetSystemId),
                requestDto);
            using var response = await _httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible actualizar los privilegios del rol.");

                await _logger.LogWarningAsync(
                    $"Solicitud PUT api/roles/{idRole}/privileges rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmRoleStateService));

                return new RoleOperationResult<SyncRolePrivilegesResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<SyncRolePrivilegesResponseDto>(cancellationToken: cancellationToken);
            if (data is null)
            {
                return new RoleOperationResult<SyncRolePrivilegesResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al actualizar los privilegios del rol.");
            }

            return new RoleOperationResult<SyncRolePrivilegesResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al actualizar privilegios en api/roles/{idRole}/privileges.",
                ex,
                nameof(AdmRoleStateService));

            return new RoleOperationResult<SyncRolePrivilegesResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al actualizar los privilegios del rol.");
        }
    }

    public void SetModuleCodename(string? codename)
    {
        var normalized = codename?.Trim() ?? string.Empty;
        if (string.Equals(ModuleCodename, normalized, StringComparison.Ordinal))
        {
            return;
        }

        ModuleCodename = normalized;
        NotifyStateChanged();
    }

    public void ClearMessages()
    {
        if (ErrorMessage is null && SuccessMessage is null)
        {
            return;
        }

        ErrorMessage = null;
        SuccessMessage = null;
        NotifyStateChanged();
    }

    public void SetErrorMessage(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        ErrorMessage = message.Trim();
        SuccessMessage = null;
        NotifyStateChanged();
    }

    public void ClearCatalog()
    {
        _allItems = new List<RoleAdminItemDto>();
        _filteredItems = new List<RoleAdminItemDto>();
        _pagedItems = new List<RoleAdminItemDto>();
        _availableSystems = new List<SystemAdminItemDto>();
        SelectedSystemId = null;
        CurrentPage = 1;
        IsLoading = false;
        IsLoadingSystems = false;
        NotifyStateChanged();
    }

    public void SetStatusFilter(string statusFilter)
    {
        var normalized = (statusFilter ?? "A").Trim().ToUpperInvariant();
        if (normalized is not ("A" or "I" or "ALL"))
        {
            normalized = "A";
        }

        if (string.Equals(StatusFilter, normalized, StringComparison.Ordinal))
        {
            return;
        }

        StatusFilter = normalized;
        ApplyFiltersAndPagination(resetPage: true);
        NotifyStateChanged();
    }

    public void SetAdminTypeFilter(string adminTypeFilter)
    {
        var normalized = (adminTypeFilter ?? "ALL").Trim().ToUpperInvariant();
        if (normalized is not ("ALL" or "ADMIN" or "STANDARD"))
        {
            normalized = "ALL";
        }

        if (string.Equals(AdminTypeFilter, normalized, StringComparison.Ordinal))
        {
            return;
        }

        AdminTypeFilter = normalized;
        ApplyFiltersAndPagination(resetPage: true);
        NotifyStateChanged();
    }

    public void SetSearchFilter(string searchFilter)
    {
        var value = searchFilter ?? string.Empty;
        if (string.Equals(SearchFilter, value, StringComparison.Ordinal))
        {
            return;
        }

        SearchFilter = value;
        ApplyFiltersAndPagination(resetPage: true);
        NotifyStateChanged();
    }

    public void SetPage(int page)
    {
        var totalPages = Math.Max(1, (int)Math.Ceiling((double)_filteredItems.Count / PageSize));
        var targetPage = Math.Clamp(page, 1, totalPages);

        if (CurrentPage == targetPage)
        {
            return;
        }

        CurrentPage = targetPage;
        UpdatePagedItems();
        NotifyStateChanged();
    }

    public void ResetFilters()
    {
        StatusFilter = "A";
        AdminTypeFilter = "ALL";
        SearchFilter = string.Empty;
        ApplyFiltersAndPagination(resetPage: true);
        NotifyStateChanged();
    }

    private bool CanReloadCatalog()
    {
        return _sessionState.HasPrivilegeAccessByAction(ModuleRouteAction, PrivilegeAction.Read) ||
               _sessionState.HasPrivilegeAccess(ModuleCodename, PrivilegeAction.Read);
    }

    private void ApplyFiltersAndPagination(bool resetPage)
    {
        IEnumerable<RoleAdminItemDto> query = _allItems;

        if (!string.Equals(StatusFilter, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(item =>
                string.Equals(item.Status, StatusFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (string.Equals(AdminTypeFilter, "ADMIN", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(item => item.IsAdmin);
        }
        else if (string.Equals(AdminTypeFilter, "STANDARD", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(item => !item.IsAdmin);
        }

        if (!string.IsNullOrWhiteSpace(SearchFilter))
        {
            var term = SearchFilter.Trim();
            query = query.Where(item =>
                (!string.IsNullOrEmpty(item.Codename) && item.Codename.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(item.Name) && item.Name.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(item.Description) && item.Description.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }

        _filteredItems = query.OrderBy(x => x.Codename, StringComparer.OrdinalIgnoreCase).ToList();

        if (resetPage)
        {
            CurrentPage = 1;
        }
        else
        {
            var totalPages = Math.Max(1, (int)Math.Ceiling((double)_filteredItems.Count / PageSize));
            CurrentPage = Math.Clamp(CurrentPage, 1, totalPages);
        }

        UpdatePagedItems();
    }

    private void UpdatePagedItems()
    {
        _pagedItems = _filteredItems
            .Skip((CurrentPage - 1) * PageSize)
            .Take(PageSize)
            .ToList();
    }

    private string AppendSystemQuery(string baseUri, int? targetSystemId = null)
    {
        var effectiveId = _sessionState.IsMicroIdSystemAdmin
            ? (targetSystemId is > 0 ? targetSystemId : SelectedSystemId)
            : null;

        return effectiveId is > 0
            ? $"{baseUri}?idSystem={effectiveId.Value}"
            : baseUri;
    }

    private async Task<HttpRequestMessage> CreateAuthenticatedRequestAsync(
        HttpMethod method,
        string relativeUri,
        object? payload = null)
    {
        var token = await _sessionStorage.GetItemDecryptedAsync(AuthenticationService.BackendTokenKey);
        var request = new HttpRequestMessage(method, relativeUri);

        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (payload is not null)
        {
            request.Content = JsonContent.Create(payload);
        }

        return request;
    }

    private static async Task<string> ExtractErrorMessageAsync(HttpResponseMessage response, string defaultMessage)
    {
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            return "Su sesión ha expirado o no es válida. Por favor inicie sesión nuevamente.";
        }

        try
        {
            var errorDto = await response.Content.ReadFromJsonAsync<BackendErrorDto>();
            if (!string.IsNullOrWhiteSpace(errorDto?.Message))
            {
                return errorDto.Message;
            }
        }
        catch
        {
            // Ignorar errores de deserialización y retornar el mensaje genérico sanitizado.
        }

        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            return "No cuenta con permisos suficientes para realizar esta operación.";
        }

        return defaultMessage;
    }

    private void NotifyStateChanged() => OnStateChanged?.Invoke();
}
