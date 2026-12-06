using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;

namespace Vogel.Client.Services;

/// <summary>
/// Implementación del estado compartido para Administración de Usuarios (AdmUser).
/// Consume exclusivamente el endpoint BFF 'api/users' adjuntando el token Bearer de sesión.
/// Nunca registra contraseñas ni secretos en logs.
/// </summary>
public sealed class AdmUserStateService : IAdmUserStateService
{
    private const string DefaultSystemCode = "MICROID";
    private const string ModuleRouteAction = "/admsec/user";
    private const int DefaultPageSize = 10;

    private static readonly HashSet<string> AllowedSysauthFilters = new(StringComparer.OrdinalIgnoreCase)
    {
        "ALL",
        "self",
        "LDAP",
        "OIDC"
    };

    private readonly HttpClient _httpClient;
    private readonly ISecureSessionStorageService _sessionStorage;
    private readonly IClientLogger _logger;
    private readonly SessionState _sessionState;

    private List<UserAdminItemDto> _allItems = new();
    private List<UserAdminItemDto> _filteredItems = new();
    private List<UserAdminItemDto> _pagedItems = new();

    public AdmUserStateService(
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

    public string SystemCode { get; private set; } = string.Empty;

    public int IdSystem { get; private set; }

    public bool IsLoading { get; private set; }

    public string? ErrorMessage { get; private set; }

    public string? SuccessMessage { get; private set; }

    public string StatusFilter { get; private set; } = "A";

    public string SysauthFilter { get; private set; } = "ALL";

    public string SearchFilter { get; private set; } = string.Empty;

    public IReadOnlyList<UserAdminItemDto> AllItems => _allItems;

    public IReadOnlyList<UserAdminItemDto> FilteredItems => _filteredItems;

    public IReadOnlyList<UserAdminItemDto> PagedItems => _pagedItems;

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
        IsLoading = true;
        ErrorMessage = null;
        NotifyStateChanged();

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Get, "api/users");
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                _allItems = new List<UserAdminItemDto>();
                ApplyFiltersAndPagination(resetPage: true);

                ErrorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible cargar los usuarios del sistema. Intente nuevamente.");

                await _logger.LogWarningAsync(
                    $"Consulta a api/users rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmUserStateService));
                return;
            }

            var payload = await response.Content.ReadFromJsonAsync<UserAdminListResponseDto>();
            if (payload is null)
            {
                _allItems = new List<UserAdminItemDto>();
                ApplyFiltersAndPagination(resetPage: true);
                ErrorMessage = "Respuesta vacía del servidor al consultar usuarios.";
                return;
            }

            SystemCode = !string.IsNullOrWhiteSpace(payload.SystemCode) ? payload.SystemCode : DefaultSystemCode;
            IdSystem = payload.IdSystem;
            _allItems = payload.Items ?? new List<UserAdminItemDto>();

            ApplyFiltersAndPagination(resetPage: true);
        }
        catch (Exception ex)
        {
            _allItems = new List<UserAdminItemDto>();
            ApplyFiltersAndPagination(resetPage: true);
            ErrorMessage = "Ocurrió un error al consultar los usuarios del sistema.";
            await _logger.LogErrorAsync(
                "Error inesperado al consultar api/users.",
                ex,
                nameof(AdmUserStateService));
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

    public async Task<UserOperationResult<UserAdminItemDto>> GetByIdAsync(int id)
    {
        if (id <= 0)
        {
            return new UserOperationResult<UserAdminItemDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "El identificador del usuario no es válido.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Get, $"api/users/{id}");
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible consultar el detalle del usuario.");

                await _logger.LogWarningAsync(
                    $"Consulta a api/users/{id} rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmUserStateService));

                return new UserOperationResult<UserAdminItemDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<UserAdminItemDto>();
            if (data is null)
            {
                return new UserOperationResult<UserAdminItemDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al consultar el usuario.");
            }

            return new UserOperationResult<UserAdminItemDto>(true, data, (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al consultar api/users/{id}.",
                ex,
                nameof(AdmUserStateService));

            return new UserOperationResult<UserAdminItemDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al consultar el detalle del usuario.");
        }
    }

    public async Task<UserOperationResult<CreateUserResponseDto>> CreateAsync(CreateUserRequestDto requestDto)
    {
        if (requestDto is null)
        {
            return new UserOperationResult<CreateUserResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "Los datos del usuario son obligatorios.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Post, "api/users", requestDto);
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible crear el usuario. Verifique los datos e intente nuevamente.");

                await _logger.LogWarningAsync(
                    $"Solicitud POST api/users rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmUserStateService));

                return new UserOperationResult<CreateUserResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<CreateUserResponseDto>();
            if (data is null)
            {
                return new UserOperationResult<CreateUserResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al crear el usuario.");
            }

            if (CanReloadCatalog())
            {
                await LoadAsync();
            }

            return new UserOperationResult<CreateUserResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                "Error inesperado al crear usuario en api/users.",
                ex,
                nameof(AdmUserStateService));

            return new UserOperationResult<CreateUserResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al crear el usuario.");
        }
    }

    public async Task<UserOperationResult<UpdateUserResponseDto>> UpdateAsync(int id, UpdateUserRequestDto requestDto)
    {
        if (id <= 0)
        {
            return new UserOperationResult<UpdateUserResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "El identificador del usuario no es válido.");
        }

        if (requestDto is null)
        {
            return new UserOperationResult<UpdateUserResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "Los datos del usuario son obligatorios.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Put, $"api/users/{id}", requestDto);
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible actualizar el usuario. Verifique los datos e intente nuevamente.");

                await _logger.LogWarningAsync(
                    $"Solicitud PUT api/users/{id} rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmUserStateService));

                return new UserOperationResult<UpdateUserResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<UpdateUserResponseDto>();
            if (data is null)
            {
                return new UserOperationResult<UpdateUserResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al actualizar el usuario.");
            }

            if (CanReloadCatalog())
            {
                await LoadAsync();
            }

            return new UserOperationResult<UpdateUserResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al actualizar usuario en api/users/{id}.",
                ex,
                nameof(AdmUserStateService));

            return new UserOperationResult<UpdateUserResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al actualizar el usuario.");
        }
    }

    public async Task<UserOperationResult<DeactivateUserResponseDto>> DeactivateAsync(int id, DeactivateUserRequestDto? requestDto = null)
    {
        if (id <= 0)
        {
            return new UserOperationResult<DeactivateUserResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "El identificador del usuario no es válido.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Delete, $"api/users/{id}", requestDto);
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible inactivar el usuario.");

                await _logger.LogWarningAsync(
                    $"Solicitud DELETE api/users/{id} rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmUserStateService));

                return new UserOperationResult<DeactivateUserResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<DeactivateUserResponseDto>();
            if (data is null)
            {
                return new UserOperationResult<DeactivateUserResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al inactivar el usuario.");
            }

            if (CanReloadCatalog())
            {
                await LoadAsync();
            }

            return new UserOperationResult<DeactivateUserResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al inactivar usuario en api/users/{id}.",
                ex,
                nameof(AdmUserStateService));

            return new UserOperationResult<DeactivateUserResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al inactivar el usuario.");
        }
    }

    public async Task<UserOperationResult<ReactivateUserResponseDto>> ReactivateAsync(int id)
    {
        SuccessMessage = null;

        if (id <= 0)
        {
            ErrorMessage = "El identificador del usuario no es válido.";
            NotifyStateChanged();
            return new UserOperationResult<ReactivateUserResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                ErrorMessage);
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Post, $"api/users/{id}/reactivate");
            using var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible reactivar el usuario.");

                await _logger.LogWarningAsync(
                    $"Solicitud POST api/users/{id}/reactivate rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmUserStateService));

                ErrorMessage = errorMessage;
                SuccessMessage = null;
                NotifyStateChanged();

                return new UserOperationResult<ReactivateUserResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<ReactivateUserResponseDto>();
            if (data is null)
            {
                ErrorMessage = "Respuesta vacía del servidor al reactivar el usuario.";
                SuccessMessage = null;
                NotifyStateChanged();

                return new UserOperationResult<ReactivateUserResponseDto>(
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
                SuccessMessage = "Usuario reactivado exitosamente.";
                NotifyStateChanged();
            }

            return new UserOperationResult<ReactivateUserResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al reactivar usuario en api/users/{id}/reactivate.",
                ex,
                nameof(AdmUserStateService));

            ErrorMessage = "Ocurrió un error al reactivar el usuario.";
            SuccessMessage = null;
            NotifyStateChanged();

            return new UserOperationResult<ReactivateUserResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                ErrorMessage);
        }
    }

    public async Task<UserOperationResult<UserSearchResponseDto>> SearchGlobalUsersAsync(
        string term,
        CancellationToken cancellationToken = default)
    {
        var trimmed = term?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            return new UserOperationResult<UserSearchResponseDto>(
                true,
                new UserSearchResponseDto { Items = new List<UserSearchItemDto>(), Total = 0 },
                (int)HttpStatusCode.OK,
                null);
        }

        try
        {
            var relativeUri = $"api/users/search?term={Uri.EscapeDataString(trimmed)}";
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Get, relativeUri);
            using var response = await _httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible buscar usuarios existentes.");

                await _logger.LogWarningAsync(
                    $"Consulta a api/users/search rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmUserStateService));

                return new UserOperationResult<UserSearchResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<UserSearchResponseDto>(cancellationToken: cancellationToken);
            return new UserOperationResult<UserSearchResponseDto>(
                true,
                data ?? new UserSearchResponseDto { Items = new List<UserSearchItemDto>(), Total = 0 },
                (int)response.StatusCode,
                null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                "Error inesperado al consultar api/users/search.",
                ex,
                nameof(AdmUserStateService));

            return new UserOperationResult<UserSearchResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al buscar usuarios existentes.");
        }
    }

    public async Task<UserOperationResult<EnrollExistingUserResponseDto>> EnrollExistingUserAsync(
        int idUser,
        EnrollExistingUserRequestDto requestDto,
        CancellationToken cancellationToken = default)
    {
        if (idUser <= 0)
        {
            return new UserOperationResult<EnrollExistingUserResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "El identificador del usuario no es válido.");
        }

        if (requestDto is null)
        {
            return new UserOperationResult<EnrollExistingUserResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "Los datos del usuario son obligatorios.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Post, $"api/users/{idUser}/enroll", requestDto);
            using var response = await _httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible asociar el usuario al sistema actual.");

                await _logger.LogWarningAsync(
                    $"Solicitud POST api/users/{idUser}/enroll rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmUserStateService));

                return new UserOperationResult<EnrollExistingUserResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<EnrollExistingUserResponseDto>(cancellationToken: cancellationToken);
            if (data is null)
            {
                return new UserOperationResult<EnrollExistingUserResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al asociar el usuario.");
            }

            if (CanReloadCatalog())
            {
                await LoadAsync();
            }

            return new UserOperationResult<EnrollExistingUserResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al asociar usuario en api/users/{idUser}/enroll.",
                ex,
                nameof(AdmUserStateService));

            return new UserOperationResult<EnrollExistingUserResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al asociar el usuario al sistema actual.");
        }
    }

    public async Task<UserOperationResult<UserSystemsResponseDto>> GetUserSystemsAsync(
        int idUser,
        CancellationToken cancellationToken = default)
    {
        if (idUser <= 0)
        {
            return new UserOperationResult<UserSystemsResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "El identificador del usuario no es válido.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Get, $"api/users/{idUser}/systems");
            using var response = await _httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible consultar los sistemas del usuario.");

                await _logger.LogWarningAsync(
                    $"Consulta a api/users/{idUser}/systems rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmUserStateService));

                return new UserOperationResult<UserSystemsResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<UserSystemsResponseDto>(cancellationToken: cancellationToken);
            if (data is null)
            {
                return new UserOperationResult<UserSystemsResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al consultar los sistemas del usuario.");
            }

            return new UserOperationResult<UserSystemsResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al consultar api/users/{idUser}/systems.",
                ex,
                nameof(AdmUserStateService));

            return new UserOperationResult<UserSystemsResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al consultar los sistemas del usuario.");
        }
    }

    public async Task<UserOperationResult<IReadOnlyList<UserSystemAssignmentItemDto>>> GetActiveSystemsForNewUserAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_sessionState.IsMicroIdSystemAdmin)
        {
            return new UserOperationResult<IReadOnlyList<UserSystemAssignmentItemDto>>(
                false,
                null,
                (int)HttpStatusCode.Forbidden,
                "No cuenta con permisos suficientes para consultar los sistemas soportados.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Get, "api/systems?status=A");
            using var response = await _httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible consultar los sistemas activos disponibles.");

                await _logger.LogWarningAsync(
                    $"Consulta a api/systems?status=A rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmUserStateService));

                return new UserOperationResult<IReadOnlyList<UserSystemAssignmentItemDto>>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var payload = await response.Content.ReadFromJsonAsync<SystemAdminListResponseDto>(cancellationToken: cancellationToken);
            var activeSystems = (payload?.Items ?? new List<SystemAdminItemDto>())
                .Where(s => string.Equals(s.Status, "A", StringComparison.OrdinalIgnoreCase))
                .OrderBy(s => s.Alias, StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .Select(s => new UserSystemAssignmentItemDto
                {
                    IdSystem = s.IdSystem,
                    Alias = s.Alias,
                    Name = s.Name,
                    Status = s.Status
                })
                .ToList();

            return new UserOperationResult<IReadOnlyList<UserSystemAssignmentItemDto>>(
                true,
                activeSystems,
                (int)response.StatusCode,
                null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                "Error inesperado al consultar api/systems?status=A.",
                ex,
                nameof(AdmUserStateService));

            return new UserOperationResult<IReadOnlyList<UserSystemAssignmentItemDto>>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al consultar los sistemas activos disponibles.");
        }
    }

    public async Task<UserOperationResult<SyncUserSystemsResponseDto>> SyncUserSystemsAsync(
        int idUser,
        SyncUserSystemsRequestDto requestDto,
        CancellationToken cancellationToken = default)
    {
        if (idUser <= 0)
        {
            return new UserOperationResult<SyncUserSystemsResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "El identificador del usuario no es válido.");
        }

        if (requestDto is null)
        {
            return new UserOperationResult<SyncUserSystemsResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "Los cambios de sistemas son obligatorios.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Put, $"api/users/{idUser}/systems", requestDto);
            using var response = await _httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible actualizar las asociaciones de sistemas del usuario.");

                await _logger.LogWarningAsync(
                    $"Solicitud PUT api/users/{idUser}/systems rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmUserStateService));

                return new UserOperationResult<SyncUserSystemsResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<SyncUserSystemsResponseDto>(cancellationToken: cancellationToken);
            if (data is null)
            {
                return new UserOperationResult<SyncUserSystemsResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al actualizar las asociaciones de sistemas.");
            }

            if (CanReloadCatalog())
            {
                await LoadAsync();
            }

            return new UserOperationResult<SyncUserSystemsResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al actualizar sistemas en api/users/{idUser}/systems.",
                ex,
                nameof(AdmUserStateService));

            return new UserOperationResult<SyncUserSystemsResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al actualizar las asociaciones de sistemas del usuario.");
        }
    }

    public async Task<UserOperationResult<IReadOnlyList<UserRoleAssignmentItemDto>>> GetAssignableRolesAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Get, "api/users/assignable-roles");
            using var response = await _httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible consultar los roles activos disponibles del sistema.");

                await _logger.LogWarningAsync(
                    $"Consulta a api/users/assignable-roles rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmUserStateService));

                return new UserOperationResult<IReadOnlyList<UserRoleAssignmentItemDto>>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<List<UserRoleAssignmentItemDto>>(cancellationToken: cancellationToken);
            return new UserOperationResult<IReadOnlyList<UserRoleAssignmentItemDto>>(
                true,
                data ?? new List<UserRoleAssignmentItemDto>(),
                (int)response.StatusCode,
                null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                "Error inesperado al consultar api/users/assignable-roles.",
                ex,
                nameof(AdmUserStateService));

            return new UserOperationResult<IReadOnlyList<UserRoleAssignmentItemDto>>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al consultar los roles disponibles del sistema.");
        }
    }

    public async Task<UserOperationResult<UserRolesResponseDto>> GetUserRolesAsync(
        int idUser,
        CancellationToken cancellationToken = default)
    {
        if (idUser <= 0)
        {
            return new UserOperationResult<UserRolesResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "El identificador del usuario no es válido.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(HttpMethod.Get, $"api/users/{idUser}/roles");
            using var response = await _httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible consultar los roles del usuario.");

                await _logger.LogWarningAsync(
                    $"Consulta a api/users/{idUser}/roles rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmUserStateService));

                return new UserOperationResult<UserRolesResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<UserRolesResponseDto>(cancellationToken: cancellationToken);
            if (data is null)
            {
                return new UserOperationResult<UserRolesResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al consultar los roles del usuario.");
            }

            return new UserOperationResult<UserRolesResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al consultar api/users/{idUser}/roles.",
                ex,
                nameof(AdmUserStateService));

            return new UserOperationResult<UserRolesResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al consultar los roles del usuario.");
        }
    }

    public async Task<UserOperationResult<SyncUserRolesResponseDto>> SyncUserRolesAsync(
        int idUser,
        SyncUserRolesRequestDto requestDto,
        CancellationToken cancellationToken = default)
    {
        if (idUser <= 0)
        {
            return new UserOperationResult<SyncUserRolesResponseDto>(
                false,
                null,
                (int)HttpStatusCode.BadRequest,
                "El identificador del usuario no es válido.");
        }

        try
        {
            using var request = await CreateAuthenticatedRequestAsync(
                HttpMethod.Put,
                $"api/users/{idUser}/roles",
                requestDto);
            using var response = await _httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorMessage = await ExtractErrorMessageAsync(
                    response,
                    "No fue posible actualizar los roles del usuario.");

                await _logger.LogWarningAsync(
                    $"Solicitud PUT api/users/{idUser}/roles rechazada con código {(int)response.StatusCode}.",
                    nameof(AdmUserStateService));

                return new UserOperationResult<SyncUserRolesResponseDto>(
                    false,
                    null,
                    (int)response.StatusCode,
                    errorMessage);
            }

            var data = await response.Content.ReadFromJsonAsync<SyncUserRolesResponseDto>(cancellationToken: cancellationToken);
            if (data is null)
            {
                return new UserOperationResult<SyncUserRolesResponseDto>(
                    false,
                    null,
                    (int)HttpStatusCode.InternalServerError,
                    "Respuesta vacía del servidor al actualizar los roles del usuario.");
            }

            if (CanReloadCatalog())
            {
                await LoadAsync();
            }

            return new UserOperationResult<SyncUserRolesResponseDto>(true, data, (int)response.StatusCode, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await _logger.LogErrorAsync(
                $"Error inesperado al actualizar roles en api/users/{idUser}/roles.",
                ex,
                nameof(AdmUserStateService));

            return new UserOperationResult<SyncUserRolesResponseDto>(
                false,
                null,
                (int)HttpStatusCode.InternalServerError,
                "Ocurrió un error al actualizar los roles del usuario.");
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
        _allItems = new List<UserAdminItemDto>();
        _filteredItems = new List<UserAdminItemDto>();
        _pagedItems = new List<UserAdminItemDto>();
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

    public void SetSysauthFilter(string sysauthFilter)
    {
        var trimmed = (sysauthFilter ?? "ALL").Trim();
        if (!AllowedSysauthFilters.Contains(trimmed))
        {
            trimmed = "ALL";
        }
        else if (string.Equals(trimmed, "all", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "ALL";
        }
        else if (string.Equals(trimmed, "self", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "self";
        }
        else if (string.Equals(trimmed, "LDAP", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "LDAP";
        }
        else if (string.Equals(trimmed, "OIDC", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "OIDC";
        }

        if (string.Equals(SysauthFilter, trimmed, StringComparison.Ordinal))
        {
            return;
        }

        SysauthFilter = trimmed;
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
        SysauthFilter = "ALL";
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
        IEnumerable<UserAdminItemDto> query = _allItems;

        if (!string.Equals(StatusFilter, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(item =>
                string.Equals(item.Status, StatusFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.Equals(SysauthFilter, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(item =>
                string.Equals(item.Sysauth, SysauthFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(SearchFilter))
        {
            var term = SearchFilter.Trim();
            query = query.Where(item =>
                (!string.IsNullOrEmpty(item.Username) && item.Username.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(item.FirstName) && item.FirstName.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(item.LastName) && item.LastName.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(item.Email) && item.Email.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(item.Alias) && item.Alias.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }

        _filteredItems = query.OrderBy(x => x.IdUser).ToList();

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
