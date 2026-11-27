using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;

namespace Vogel.Client.Services;

/// <summary>
/// Implementación del estado compartido para Administración de Sistemas Soportados (AdmSystem).
/// Consume exclusivamente el endpoint BFF 'api/systems' adjuntando el token Bearer de sesión.
/// </summary>
public sealed class AdmSystemStateService : IAdmSystemStateService
{
    private const string ModuleRouteAction = "/admsec/system";
    private const int DefaultPageSize = 10;

    private readonly HttpClient _httpClient;
    private readonly ISecureSessionStorageService _sessionStorage;
    private readonly IClientLogger _logger;
    private readonly SessionState _sessionState;

    private List<SystemAdminItemDto> _allItems = new();
    private List<SystemAdminItemDto> _filteredItems = new();
    private List<SystemAdminItemDto> _pagedItems = new();

    public AdmSystemStateService(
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

    public bool IsLoading { get; private set; }

    public string? ErrorMessage { get; private set; }

    public string? SuccessMessage { get; private set; }

    public string StatusFilter { get; private set; } = "A";

    public string SelfRegistrationFilter { get; private set; } = "ALL";

    public string SearchFilter { get; private set; } = string.Empty;

    public IReadOnlyList<SystemAdminItemDto> AllItems => _allItems;

    public IReadOnlyList<SystemAdminItemDto> FilteredItems => _filteredItems;

    public IReadOnlyList<SystemAdminItemDto> PagedItems => _pagedItems;

    public int CurrentPage { get; private set; } = 1;

    public int PageSize => DefaultPageSize;

    public int TotalFilteredCount => _filteredItems.Count;

    public int TotalCount => _allItems.Count;

    public int ActiveCount => _allItems.Count(x => string.Equals(x.Status, "A", StringComparison.OrdinalIgnoreCase));

    public int InactiveCount => _allItems.Count(x => string.Equals(x.Status, "I", StringComparison.OrdinalIgnoreCase));

    public int? SelectedEditId { get; private set; }

    public event Action? OnStateChanged;

    public async Task LoadAsync()
    {
        if (!_sessionState.IsMicroIdSystemAdmin)
        {
            ClearCatalog();
            return;
        }

        IsLoading = true;
        ErrorMessage = null;
        NotifyStateChanged();

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Get, "api/systems");
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                _allItems = new List<SystemAdminItemDto>();
                ApplyFiltersAndPagination(resetPage: true);

                ErrorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible cargar el catálogo de sistemas soportados. Intente nuevamente.");

                await _logger.LogWarningAsync(
                    $"Consulta a api/systems rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmSystemStateService));
                return;
            }

            var payload = await response.Content.ReadFromJsonAsync<SystemAdminListResponseDto>();
            if (payload is null)
            {
                _allItems = new List<SystemAdminItemDto>();
                ApplyFiltersAndPagination(resetPage: true);
                ErrorMessage = "Respuesta vacía del servidor al consultar sistemas soportados.";
                return;
            }

            _allItems = payload.Items ?? new List<SystemAdminItemDto>();
            ApplyFiltersAndPagination(resetPage: true);
        }
        catch (Exception ex)
        {
            _allItems = new List<SystemAdminItemDto>();
            ApplyFiltersAndPagination(resetPage: true);
            ErrorMessage = "Ocurrió un error al consultar los sistemas soportados.";
            await _logger.LogErrorAsync(
                "Error inesperado al consultar api/systems.",
                ex,
                nameof(AdmSystemStateService));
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

    public async Task<SystemOperationResult<SystemAdminItemDto>> GetByIdAsync(int id)
    {
        if (id <= 0)
        {
            return new SystemOperationResult<SystemAdminItemDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "El identificador del sistema no es válido.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Get, $"api/systems/{id}");
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible consultar el detalle del sistema soportado.");

                await _logger.LogWarningAsync(
                    $"Consulta a api/systems/{id} rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmSystemStateService));

                return new SystemOperationResult<SystemAdminItemDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<SystemAdminItemDto>();
            if (data is null)
            {
                return new SystemOperationResult<SystemAdminItemDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al consultar el sistema soportado.");
            }

            return new SystemOperationResult<SystemAdminItemDto>(true, data, (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al consultar api/systems/{id}.",
                ex,
                nameof(AdmSystemStateService));

            return new SystemOperationResult<SystemAdminItemDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al consultar el detalle del sistema soportado.");
        }
    }

    public async Task<SystemOperationResult<CreateSystemResponseDto>> CreateAsync(CreateSystemRequestDto requestDto)
    {
        if (requestDto is null)
        {
            return new SystemOperationResult<CreateSystemResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "Los datos del sistema son obligatorios.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Post, "api/systems", requestDto);
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible crear el sistema soportado. Verifique los datos e intente nuevamente.");

                await _logger.LogWarningAsync(
                    $"Solicitud POST api/systems rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmSystemStateService));

                return new SystemOperationResult<CreateSystemResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<CreateSystemResponseDto>();
            if (data is null)
            {
                return new SystemOperationResult<CreateSystemResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al crear el sistema soportado.");
            }

            if (CanReloadCatalog())
            {
                await LoadAsync();
            }

            return new SystemOperationResult<CreateSystemResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                "Error inesperado al crear sistema en api/systems.",
                ex,
                nameof(AdmSystemStateService));

            return new SystemOperationResult<CreateSystemResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al crear el sistema soportado.");
        }
    }

    public async Task<SystemOperationResult<UpdateSystemResponseDto>> UpdateAsync(int id, UpdateSystemRequestDto requestDto)
    {
        if (id <= 0)
        {
            return new SystemOperationResult<UpdateSystemResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "El identificador del sistema no es válido.");
        }

        if (requestDto is null)
        {
            return new SystemOperationResult<UpdateSystemResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "Los datos del sistema son obligatorios.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Put, $"api/systems/{id}", requestDto);
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible actualizar el sistema soportado. Verifique los datos e intente nuevamente.");

                await _logger.LogWarningAsync(
                    $"Solicitud PUT api/systems/{id} rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmSystemStateService));

                return new SystemOperationResult<UpdateSystemResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<UpdateSystemResponseDto>();
            if (data is null)
            {
                return new SystemOperationResult<UpdateSystemResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al actualizar el sistema soportado.");
            }

            if (CanReloadCatalog())
            {
                await LoadAsync();
            }

            return new SystemOperationResult<UpdateSystemResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al actualizar sistema en api/systems/{id}.",
                ex,
                nameof(AdmSystemStateService));

            return new SystemOperationResult<UpdateSystemResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al actualizar el sistema soportado.");
        }
    }

    public async Task<SystemOperationResult<DeactivateSystemResponseDto>> DeactivateAsync(int id, DeactivateSystemRequestDto? requestDto = null)
    {
        if (id <= 0)
        {
            return new SystemOperationResult<DeactivateSystemResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "El identificador del sistema no es válido.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Delete, $"api/systems/{id}", requestDto);
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible inactivar el sistema soportado.");

                await _logger.LogWarningAsync(
                    $"Solicitud DELETE api/systems/{id} rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmSystemStateService));

                return new SystemOperationResult<DeactivateSystemResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<DeactivateSystemResponseDto>();
            if (data is null)
            {
                return new SystemOperationResult<DeactivateSystemResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al inactivar el sistema soportado.");
            }

            if (CanReloadCatalog())
            {
                await LoadAsync();
            }

            return new SystemOperationResult<DeactivateSystemResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al inactivar sistema en api/systems/{id}.",
                ex,
                nameof(AdmSystemStateService));

            return new SystemOperationResult<DeactivateSystemResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al inactivar el sistema soportado.");
        }
    }

    public async Task<SystemOperationResult<ReactivateSystemResponseDto>> ReactivateAsync(int id)
    {
        SuccessMessage = null;

        if (id <= 0)
        {
            ErrorMessage = "El identificador del sistema no es válido.";
            NotifyStateChanged();
            return new SystemOperationResult<ReactivateSystemResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                ErrorMessage);
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Post, $"api/systems/{id}/reactivate");
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible reactivar el sistema soportado.");

                await _logger.LogWarningAsync(
                    $"Solicitud POST api/systems/{id}/reactivate rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmSystemStateService));

                ErrorMessage = errorMessage;
                SuccessMessage = null;
                NotifyStateChanged();

                return new SystemOperationResult<ReactivateSystemResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<ReactivateSystemResponseDto>();
            if (data is null)
            {
                ErrorMessage = "Respuesta vacía del servidor al reactivar el sistema soportado.";
                SuccessMessage = null;
                NotifyStateChanged();

                return new SystemOperationResult<ReactivateSystemResponseDto>(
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
                SuccessMessage = "Sistema soportado reactivado exitosamente.";
                NotifyStateChanged();
            }

            return new SystemOperationResult<ReactivateSystemResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al reactivar sistema en api/systems/{id}/reactivate.",
                ex,
                nameof(AdmSystemStateService));

            ErrorMessage = "Ocurrió un error al reactivar el sistema soportado.";
            SuccessMessage = null;
            NotifyStateChanged();

            return new SystemOperationResult<ReactivateSystemResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                ErrorMessage);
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
        _allItems = new List<SystemAdminItemDto>();
        _filteredItems = new List<SystemAdminItemDto>();
        _pagedItems = new List<SystemAdminItemDto>();
        CurrentPage = 1;
        IsLoading = false;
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

    public void SetSelfRegistrationFilter(string selfRegFilter)
    {
        var normalized = (selfRegFilter ?? "ALL").Trim().ToUpperInvariant();
        if (normalized is not ("ALL" or "TRUE" or "FALSE"))
        {
            normalized = "ALL";
        }

        if (string.Equals(SelfRegistrationFilter, normalized, StringComparison.Ordinal))
        {
            return;
        }

        SelfRegistrationFilter = normalized;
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
        SelfRegistrationFilter = "ALL";
        SearchFilter = string.Empty;
        ApplyFiltersAndPagination(resetPage: true);
        NotifyStateChanged();
    }

    private bool CanReloadCatalog()
    {
        return _sessionState.IsMicroIdSystemAdmin &&
               (_sessionState.HasPrivilegeAccessByAction(ModuleRouteAction, PrivilegeAction.Read) ||
                _sessionState.HasPrivilegeAccess(ModuleCodename, PrivilegeAction.Read));
    }

    private void ApplyFiltersAndPagination(bool resetPage)
    {
        IEnumerable<SystemAdminItemDto> query = _allItems;

        if (!string.Equals(StatusFilter, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(item =>
                string.Equals(item.Status, StatusFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (string.Equals(SelfRegistrationFilter, "TRUE", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(item => item.AllowSelfRegistration);
        }
        else if (string.Equals(SelfRegistrationFilter, "FALSE", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(item => !item.AllowSelfRegistration);
        }

        if (!string.IsNullOrWhiteSpace(SearchFilter))
        {
            var term = SearchFilter.Trim();
            query = query.Where(item =>
                (!string.IsNullOrEmpty(item.Alias) && item.Alias.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(item.Name) && item.Name.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }

        _filteredItems = query.OrderBy(x => x.IdSystem).ToList();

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
