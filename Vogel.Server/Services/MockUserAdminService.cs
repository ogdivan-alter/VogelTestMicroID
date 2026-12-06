using System.ComponentModel.DataAnnotations;
using Vogel.Shared.DTOs;
using Vogel.Shared.Services;

namespace Vogel.Server.Services;

/// <summary>
/// Implementación local thread-safe de <see cref="IUserAdminProviderService"/> basada en <see cref="IMockDataService"/>
/// para soportar el módulo administrativo de usuarios en modo AuthProvider = "Mock".
/// Nunca almacena ni registra contraseñas en logs.
/// </summary>
public sealed class MockUserAdminService : IUserAdminProviderService
{
    private const string DefaultMockSystemCode = "MICROID";
    private const int DefaultMockSystemId = 1;

    private const int MaxUsernameLength = 100;
    private const int MaxPasswordLength = 128;
    private const int MaxAliasLength = 50;
    private const int MaxFirstNameLength = 100;
    private const int MaxLastNameLength = 100;
    private const int MaxEmailLength = 150;
    private const int MaxAvatarLength = 500;
    private const int MaxSearchLength = 150;
    private const int MaxSearchTermLength = 100;
    private const int MaxPredictiveSearchResults = 5;
    private const int MaxDelDescriptionLength = 500;

    private static readonly EmailAddressAttribute EmailValidator = new();

    private static readonly HashSet<string> AllowedSysauthMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "self",
        "LDAP",
        "OIDC"
    };

    private static readonly HashSet<string> AllowedMfaModes = new(StringComparer.OrdinalIgnoreCase)
    {
        "NO",
        "TOTP",
        "EMAIL"
    };

    private readonly IMockDataService _mockDataService;
    private readonly MockSessionStore _sessionStore;
    private readonly ILogger<MockUserAdminService> _logger;
    private readonly int _configuredSystemId;
    private readonly string _configuredSystemCode;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    private bool IsConfiguredAsMicroIdBaseSystem =>
        string.Equals(_configuredSystemCode, DefaultMockSystemCode, StringComparison.OrdinalIgnoreCase) &&
        _configuredSystemId == DefaultMockSystemId;

    private readonly List<UserAdminItemDto> _users = new();
    private readonly List<SystemAdminItemDto> _systems = new();
    private readonly HashSet<(int IdUser, int IdSystem)> _userSystemLinks = new();
    private bool _initialized;
    private int _nextUserId = 1;
    private int _nextUserSystemId = 1;

    public MockUserAdminService(
        IMockDataService mockDataService,
        MockSessionStore sessionStore,
        ILogger<MockUserAdminService> logger,
        int configuredSystemId = DefaultMockSystemId,
        string configuredSystemCode = DefaultMockSystemCode)
    {
        _mockDataService = mockDataService;
        _sessionStore = sessionStore;
        _logger = logger;
        _configuredSystemId = configuredSystemId > 0 ? configuredSystemId : DefaultMockSystemId;
        _configuredSystemCode = !string.IsNullOrWhiteSpace(configuredSystemCode)
            ? configuredSystemCode.Trim()
            : DefaultMockSystemCode;
    }

    public async Task<UserAdminListResult> ListUsersAsync(
        string token,
        string? status = null,
        string? sysauth = null,
        string? search = null,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new UserAdminListResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var trimmedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (trimmedSearch is { Length: > MaxSearchLength })
        {
            return new UserAdminListResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, $"El filtro de búsqueda no puede exceder los {MaxSearchLength} caracteres."));
        }

        await EnsureInitializedAsync(cancellationToken);

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);
        var normalizedStatus = string.IsNullOrWhiteSpace(status)
            ? null
            : status.Trim().ToUpperInvariant();

        var normalizedSysauth = string.IsNullOrWhiteSpace(sysauth) ||
                                string.Equals(sysauth.Trim(), "ALL", StringComparison.OrdinalIgnoreCase)
            ? null
            : sysauth.Trim();

        List<UserAdminItemDto> snapshot;
        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            IEnumerable<UserAdminItemDto> query = IsConfiguredAsMicroIdBaseSystem
                ? _users
                : _users.Where(u => _userSystemLinks.Contains((u.IdUser, effectiveSystemId)));

            if (normalizedStatus is "A" or "I")
            {
                query = query.Where(u => string.Equals(u.Status, normalizedStatus, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(normalizedSysauth))
            {
                query = query.Where(u => string.Equals(u.Sysauth, normalizedSysauth, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(trimmedSearch))
            {
                query = query.Where(u =>
                    u.Username.Contains(trimmedSearch, StringComparison.OrdinalIgnoreCase) ||
                    u.FirstName.Contains(trimmedSearch, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(u.LastName) && u.LastName.Contains(trimmedSearch, StringComparison.OrdinalIgnoreCase)) ||
                    u.Email.Contains(trimmedSearch, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(u.Alias) && u.Alias.Contains(trimmedSearch, StringComparison.OrdinalIgnoreCase)));
            }

            snapshot = query
                .OrderBy(u => u.IdUser)
                .Select(CloneItem)
                .ToList();
        }
        finally
        {
            _syncLock.Release();
        }

        var response = new UserAdminListResponseDto
        {
            SystemCode = effectiveSystemId == _configuredSystemId ? _configuredSystemCode : $"Sistema #{effectiveSystemId}",
            IdSystem = effectiveSystemId,
            Items = snapshot,
            Total = snapshot.Count
        };

        _logger.LogInformation(
            "Consulta administrativa de usuarios (Mock BFF) exitosa ({Count} registros).",
            response.Items.Count);

        return new UserAdminListResult(true, StatusCodes.Status200OK, response, null);
    }

    public async Task<UserAdminDetailResult> GetUserAsync(
        string token,
        int idUser,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new UserAdminDetailResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idUser <= 0)
        {
            return new UserAdminDetailResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        await EnsureInitializedAsync(cancellationToken);
        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            if (!IsConfiguredAsMicroIdBaseSystem && !_userSystemLinks.Contains((idUser, effectiveSystemId)))
            {
                return new UserAdminDetailResult(
                    false,
                    StatusCodes.Status404NotFound,
                    null,
                    new BackendErrorDto(StatusCodes.Status404NotFound, "El usuario solicitado no existe o no se encuentra vinculado al sistema seleccionado."));
            }

            var item = _users.FirstOrDefault(u => u.IdUser == idUser);
            if (item is null || !string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
            {
                return new UserAdminDetailResult(
                    false,
                    StatusCodes.Status404NotFound,
                    null,
                    new BackendErrorDto(StatusCodes.Status404NotFound, "El usuario solicitado no existe o se encuentra inactivo."));
            }

            return new UserAdminDetailResult(true, StatusCodes.Status200OK, CloneItem(item), null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<CreateUserResult> CreateUserAsync(
        string token,
        CreateUserRequestDto request,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new CreateUserResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var validationError = ValidateCreatePayload(request);
        if (validationError is not null || request is null)
        {
            return new CreateUserResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, validationError ?? "Solicitud de creación de usuario inválida."));
        }

        await EnsureInitializedAsync(cancellationToken);

        var trimmedUsername = request.Username.Trim();
        var normalizedSysauth = NormalizeCanonicalSysauth(request.Sysauth);
        var normalizedMfa = request.Mfa.Trim().ToUpperInvariant();
        var executingUser = ResolveExecutingUser(token);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var duplicate = _users.Any(u => string.Equals(u.Username, trimmedUsername, StringComparison.OrdinalIgnoreCase));
            if (duplicate)
            {
                return new CreateUserResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El nombre de usuario especificado ya se encuentra registrado."));
            }

            var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

            // En MICROID se asocian únicamente los sistemas activos indicados en request.SystemIds (puede ser vacío);
            // en sistemas satélite se ignora request.SystemIds y se asocia automáticamente al sistema configurado.
            List<int> systemIdsToLink;
            if (IsConfiguredAsMicroIdBaseSystem)
            {
                systemIdsToLink = (request.SystemIds ?? new List<int>()).Distinct().ToList();
                if (systemIdsToLink.Count > 0)
                {
                    var activeSystemIds = _systems
                        .Where(s => string.Equals(s.Status, "A", StringComparison.OrdinalIgnoreCase))
                        .Select(s => s.IdSystem)
                        .ToHashSet();

                    if (systemIdsToLink.Any(id => !activeSystemIds.Contains(id)))
                    {
                        return new CreateUserResult(
                            false,
                            StatusCodes.Status422UnprocessableEntity,
                            null,
                            new BackendErrorDto(
                                StatusCodes.Status422UnprocessableEntity,
                                "Uno o más sistemas seleccionados no existen o se encuentran inactivos."));
                    }
                }
            }
            else
            {
                systemIdsToLink = new List<int> { effectiveSystemId };
            }

            var newId = _nextUserId++;
            var now = DateTimeOffset.UtcNow;
            var externalId = Guid.NewGuid().ToString("D");

            var newItem = new UserAdminItemDto
            {
                IdUser = newId,
                ExternalId = externalId,
                Username = trimmedUsername,
                Sysauth = normalizedSysauth,
                Mfa = normalizedMfa,
                Alias = string.IsNullOrWhiteSpace(request.Alias) ? trimmedUsername : request.Alias.Trim(),
                FirstName = request.FirstName.Trim(),
                LastName = string.IsNullOrWhiteSpace(request.LastName) ? null : request.LastName.Trim(),
                Email = request.Email.Trim(),
                Avatar = string.IsNullOrWhiteSpace(request.Avatar) ? null : request.Avatar.Trim(),
                Status = "A",
                DateCreation = now,
                UserCreation = executingUser
            };

            _users.Add(newItem);

            var firstLinkedSystemId = 0;
            var firstUserSystemId = 0;
            foreach (var systemId in systemIdsToLink)
            {
                _userSystemLinks.Add((newId, systemId));
                var linkId = _nextUserSystemId++;
                if (firstLinkedSystemId == 0)
                {
                    firstLinkedSystemId = systemId;
                    firstUserSystemId = linkId;
                }
            }

            var response = new CreateUserResponseDto
            {
                IdUser = newId,
                ExternalId = externalId,
                Username = trimmedUsername,
                IdSystem = firstLinkedSystemId,
                IdUserSystem = firstUserSystemId,
                Status = "A",
                DateCreation = now
            };

            _logger.LogInformation(
                "Usuario {UserId} ('{Username}') creado en proveedor Mock BFF (sistemas asociados: {LinkedCount}).",
                newId,
                SanitizeForLog(trimmedUsername),
                systemIdsToLink.Count);

            return new CreateUserResult(true, StatusCodes.Status201Created, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<UpdateUserResult> UpdateUserAsync(
        string token,
        int idUser,
        UpdateUserRequestDto request,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new UpdateUserResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idUser <= 0)
        {
            return new UpdateUserResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        var validationError = ValidateUpdatePayload(request);
        if (validationError is not null || request is null)
        {
            return new UpdateUserResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, validationError ?? "Solicitud de actualización de usuario inválida."));
        }

        await EnsureInitializedAsync(cancellationToken);
        var executingUser = ResolveExecutingUser(token);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            if (!IsConfiguredAsMicroIdBaseSystem && !_userSystemLinks.Contains((idUser, ResolveEffectiveSystemId(targetSystemId))))
            {
                return new UpdateUserResult(
                    false,
                    StatusCodes.Status404NotFound,
                    null,
                    new BackendErrorDto(StatusCodes.Status404NotFound, "El usuario solicitado no existe o no se encuentra vinculado al sistema seleccionado."));
            }

            var item = _users.FirstOrDefault(u => u.IdUser == idUser);
            if (item is null || !string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
            {
                return new UpdateUserResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El usuario solicitado no existe o se encuentra inactivo."));
            }

            var now = DateTimeOffset.UtcNow;
            item.Sysauth = NormalizeCanonicalSysauth(request.Sysauth);
            item.Mfa = request.Mfa.Trim().ToUpperInvariant();
            if (!string.IsNullOrWhiteSpace(request.Alias))
            {
                item.Alias = request.Alias.Trim();
            }

            item.FirstName = request.FirstName.Trim();
            item.LastName = string.IsNullOrWhiteSpace(request.LastName) ? null : request.LastName.Trim();
            item.Email = request.Email.Trim();
            item.Avatar = string.IsNullOrWhiteSpace(request.Avatar) ? null : request.Avatar.Trim();
            item.DateModification = now;
            item.UserModification = executingUser;

            var response = new UpdateUserResponseDto
            {
                IdUser = item.IdUser,
                ExternalId = item.ExternalId,
                Updated = true,
                IdpSynced = true,
                DateModification = now
            };

            _logger.LogInformation(
                "Usuario {UserId} actualizado exitosamente en proveedor Mock BFF.",
                item.IdUser);

            return new UpdateUserResult(true, StatusCodes.Status200OK, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<DeactivateUserResult> DeactivateUserAsync(
        string token,
        int idUser,
        DeactivateUserRequestDto? request = null,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new DeactivateUserResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idUser <= 0)
        {
            return new DeactivateUserResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        if (request?.DelDescription is { Length: > MaxDelDescriptionLength })
        {
            return new DeactivateUserResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, $"El motivo de inactivación no puede exceder los {MaxDelDescriptionLength} caracteres."));
        }

        await EnsureInitializedAsync(cancellationToken);
        if (!_sessionStore.TryGetUsername(token, out var sessionUsername) ||
            string.IsNullOrWhiteSpace(sessionUsername))
        {
            _logger.LogWarning(
                "Inactivación de usuario {UserId} en proveedor Mock BFF rechazada (401 fail-closed): sesión no válida.",
                idUser);

            return new DeactivateUserResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Sesión no válida o expirada."));
        }

        var executingUser = sessionUsername;

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            if (!_userSystemLinks.Contains((idUser, effectiveSystemId)))
            {
                return new DeactivateUserResult(
                    false,
                    StatusCodes.Status404NotFound,
                    null,
                    new BackendErrorDto(StatusCodes.Status404NotFound, "El usuario solicitado no existe o no se encuentra vinculado al sistema seleccionado."));
            }

            var item = _users.FirstOrDefault(u => u.IdUser == idUser);
            if (item is null)
            {
                return new DeactivateUserResult(
                    false,
                    StatusCodes.Status404NotFound,
                    null,
                    new BackendErrorDto(StatusCodes.Status404NotFound, "El usuario solicitado no existe."));
            }

            if (string.Equals(item.Username, sessionUsername, StringComparison.OrdinalIgnoreCase))
            {
                return new DeactivateUserResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "No está permitido desasociar su propia cuenta de usuario del sistema actual."));
            }

            // Desasociar únicamente del sistema actual sin inactivar la cuenta global (multi-sistema)
            _userSystemLinks.Remove((idUser, effectiveSystemId));

            var response = new DeactivateUserResponseDto
            {
                IdUser = item.IdUser,
                Status = item.Status,
                IdpDisabled = false,
                CascadedSystems = 1,
                CascadedRoles = 0
            };

            _logger.LogInformation(
                "Usuario {UserId} desasociado exitosamente del sistema {SystemId} en proveedor Mock BFF (por '{ExecutingUser}').",
                item.IdUser,
                effectiveSystemId,
                SanitizeForLog(executingUser));

            return new DeactivateUserResult(true, StatusCodes.Status200OK, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<ReactivateUserResult> ReactivateUserAsync(
        string token,
        int idUser,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new ReactivateUserResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idUser <= 0)
        {
            return new ReactivateUserResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        await EnsureInitializedAsync(cancellationToken);
        var executingUser = ResolveExecutingUser(token);
        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            if (!IsConfiguredAsMicroIdBaseSystem && !_userSystemLinks.Contains((idUser, effectiveSystemId)))
            {
                return new ReactivateUserResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El usuario solicitado no existe en el sistema seleccionado."));
            }

            var item = _users.FirstOrDefault(u => u.IdUser == idUser);
            if (item is null)
            {
                return new ReactivateUserResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El usuario solicitado no existe."));
            }

            if (string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
            {
                return new ReactivateUserResult(
                    false,
                    StatusCodes.Status400BadRequest,
                    null,
                    new BackendErrorDto(StatusCodes.Status400BadRequest, "El usuario ya se encuentra activo."));
            }

            var now = DateTimeOffset.UtcNow;
            item.Status = "A";
            item.DateModification = now;
            item.UserModification = executingUser;
            if (!IsConfiguredAsMicroIdBaseSystem)
            {
                _userSystemLinks.Add((item.IdUser, effectiveSystemId));
            }

            var response = new ReactivateUserResponseDto
            {
                IdUser = item.IdUser,
                Status = "A",
                IdpEnabled = true,
                DateModification = now
            };

            _logger.LogInformation(
                "Usuario {UserId} reactivado exitosamente en proveedor Mock BFF.",
                item.IdUser);

            return new ReactivateUserResult(true, StatusCodes.Status200OK, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<UserAdminSearchResult> SearchGlobalUsersAsync(
        string token,
        string term,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new UserAdminSearchResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var trimmedTerm = term?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedTerm))
        {
            return new UserAdminSearchResult(
                true,
                StatusCodes.Status200OK,
                new UserSearchResponseDto { Items = new List<UserSearchItemDto>(), Total = 0 },
                null);
        }

        if (trimmedTerm.Length > MaxSearchTermLength)
        {
            return new UserAdminSearchResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, $"El término de búsqueda no puede exceder los {MaxSearchTermLength} caracteres."));
        }

        await EnsureInitializedAsync(cancellationToken);

        List<UserSearchItemDto> items;
        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            items = _users
                .Where(u => !string.IsNullOrWhiteSpace(u.Username) &&
                            u.Username.Contains(trimmedTerm, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(u => u.Username.StartsWith(trimmedTerm, StringComparison.OrdinalIgnoreCase))
                .ThenBy(u => u.Username, StringComparer.OrdinalIgnoreCase)
                .Take(MaxPredictiveSearchResults)
                .Select(MapToSearchItemDto)
                .ToList();
        }
        finally
        {
            _syncLock.Release();
        }

        return new UserAdminSearchResult(
            true,
            StatusCodes.Status200OK,
            new UserSearchResponseDto
            {
                Items = items,
                Total = items.Count
            },
            null);
    }

    public async Task<UserAdminEnrollResult> EnrollExistingUserAsync(
        string token,
        int idUser,
        EnrollExistingUserRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new UserAdminEnrollResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idUser <= 0)
        {
            return new UserAdminEnrollResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        var validationError = ValidateEnrollPayload(request);
        if (validationError is not null || request is null)
        {
            return new UserAdminEnrollResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, validationError ?? "Solicitud de asociación de usuario inválida."));
        }

        await EnsureInitializedAsync(cancellationToken);
        var executingUser = ResolveExecutingUser(token);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var item = _users.FirstOrDefault(u => u.IdUser == idUser);
            if (item is null)
            {
                return new UserAdminEnrollResult(
                    false,
                    StatusCodes.Status404NotFound,
                    null,
                    new BackendErrorDto(StatusCodes.Status404NotFound, "El usuario solicitado no existe."));
            }

            var isInactive = !string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase);
            var reactivated = false;

            if (isInactive)
            {
                if (!request.ConfirmReactivate)
                {
                    return new UserAdminEnrollResult(
                        false,
                        StatusCodes.Status409Conflict,
                        null,
                        new BackendErrorDto(
                            StatusCodes.Status409Conflict,
                            "Este usuario estaba desactivado previamente, por favor confirmar que desea activarlo"));
                }

                item.Status = "A";
                reactivated = true;
            }

            var now = DateTimeOffset.UtcNow;
            item.Sysauth = NormalizeCanonicalSysauth(request.Sysauth);
            item.Mfa = request.Mfa.Trim().ToUpperInvariant();
            if (!string.IsNullOrWhiteSpace(request.Alias))
            {
                item.Alias = request.Alias.Trim();
            }

            item.FirstName = request.FirstName.Trim();
            item.LastName = string.IsNullOrWhiteSpace(request.LastName) ? null : request.LastName.Trim();
            item.Email = request.Email.Trim();
            item.Avatar = string.IsNullOrWhiteSpace(request.Avatar) ? null : request.Avatar.Trim();
            item.DateModification = now;
            item.UserModification = executingUser;

            var effectiveSystemId = _configuredSystemId;
            _userSystemLinks.Add((item.IdUser, effectiveSystemId));
            var idUserSystem = _nextUserSystemId++;

            var response = new EnrollExistingUserResponseDto
            {
                IdUser = item.IdUser,
                IdSystem = effectiveSystemId,
                IdUserSystem = idUserSystem,
                Reactivated = reactivated,
                Updated = true,
                Status = "A"
            };

            _logger.LogInformation(
                "Usuario existente {UserId} asociado al sistema {SystemId} en proveedor Mock BFF (Reactivated: {Reactivated}).",
                response.IdUser,
                response.IdSystem,
                response.Reactivated);

            return new UserAdminEnrollResult(true, StatusCodes.Status200OK, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<UserAdminSystemsResult> GetUserSystemsAsync(
        string token,
        int idUser,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new UserAdminSystemsResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idUser <= 0)
        {
            return new UserAdminSystemsResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        await EnsureInitializedAsync(cancellationToken);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var user = _users.FirstOrDefault(u => u.IdUser == idUser);
            if (user is null)
            {
                return new UserAdminSystemsResult(
                    false,
                    StatusCodes.Status404NotFound,
                    null,
                    new BackendErrorDto(StatusCodes.Status404NotFound, "El usuario solicitado no existe."));
            }

            var response = BuildUserSystemsSnapshot(idUser);
            return new UserAdminSystemsResult(true, StatusCodes.Status200OK, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<UserAdminSyncSystemsResult> SyncUserSystemsAsync(
        string token,
        int idUser,
        SyncUserSystemsRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new UserAdminSyncSystemsResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idUser <= 0)
        {
            return new UserAdminSyncSystemsResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        if (request is null)
        {
            return new UserAdminSyncSystemsResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "La solicitud de sincronización de sistemas es obligatoria."));
        }

        var associateIds = (request.AssociateSystemIds ?? new List<int>()).Distinct().ToList();
        var disassociateIds = (request.DisassociateSystemIds ?? new List<int>()).Distinct().ToList();

        if (associateIds.Any(id => id <= 0))
        {
            return new UserAdminSyncSystemsResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "Los sistemas seleccionados para asociar no son válidos."));
        }

        if (disassociateIds.Any(id => id <= 0))
        {
            return new UserAdminSyncSystemsResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "Los sistemas seleccionados para desasociar no son válidos."));
        }

        if (associateIds.Intersect(disassociateIds).Any())
        {
            return new UserAdminSyncSystemsResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "No es posible asociar y desasociar el mismo sistema en la misma operación."));
        }

        await EnsureInitializedAsync(cancellationToken);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var user = _users.FirstOrDefault(u => u.IdUser == idUser);
            if (user is null)
            {
                return new UserAdminSyncSystemsResult(
                    false,
                    StatusCodes.Status404NotFound,
                    null,
                    new BackendErrorDto(StatusCodes.Status404NotFound, "El usuario solicitado no existe."));
            }

            if (disassociateIds.Contains(_configuredSystemId))
            {
                if (!_sessionStore.TryGetUsername(token, out var sessionUsername) ||
                    string.IsNullOrWhiteSpace(sessionUsername))
                {
                    return new UserAdminSyncSystemsResult(
                        false,
                        StatusCodes.Status401Unauthorized,
                        null,
                        new BackendErrorDto(StatusCodes.Status401Unauthorized, "Sesión no válida o expirada."));
                }

                if (string.Equals(user.Username, sessionUsername, StringComparison.OrdinalIgnoreCase))
                {
                    return new UserAdminSyncSystemsResult(
                        false,
                        StatusCodes.Status422UnprocessableEntity,
                        null,
                        new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "No puede desasociarse a sí mismo del sistema actual."));
                }
            }

            var activeSystemIds = _systems
                .Where(s => string.Equals(s.Status, "A", StringComparison.OrdinalIgnoreCase))
                .Select(s => s.IdSystem)
                .ToHashSet();

            if (associateIds.Any(id => !activeSystemIds.Contains(id)))
            {
                return new UserAdminSyncSystemsResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "Uno o más sistemas seleccionados no existen o se encuentran inactivos."));
            }

            var associatedCount = 0;
            foreach (var systemId in associateIds)
            {
                _userSystemLinks.Add((idUser, systemId));
                associatedCount++;
            }

            var disassociatedCount = 0;
            foreach (var systemId in disassociateIds)
            {
                if (_userSystemLinks.Remove((idUser, systemId)))
                {
                    disassociatedCount++;
                }
            }

            var snapshot = BuildUserSystemsSnapshot(idUser);
            var response = new SyncUserSystemsResponseDto
            {
                IdUser = idUser,
                AssociatedCount = associatedCount,
                DisassociatedCount = disassociatedCount,
                Associated = snapshot.Associated,
                Available = snapshot.Available
            };

            _logger.LogInformation(
                "Sincronización de sistemas exitosa para usuario {UserId} en proveedor Mock BFF (asociados: {AssociatedCount}, desasociados: {DisassociatedCount}).",
                idUser,
                associatedCount,
                disassociatedCount);

            return new UserAdminSyncSystemsResult(true, StatusCodes.Status200OK, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<UserAdminAssignableRolesResult> ListAssignableRolesAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new UserAdminAssignableRolesResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var result = await _mockDataService.GetAssignableRolesAsync(_configuredSystemId);
        if (!result.Success || result.Data is null)
        {
            return new UserAdminAssignableRolesResult(
                false,
                result.StatusCode,
                null,
                new BackendErrorDto(result.StatusCode, result.ErrorMessage ?? "Error al consultar los roles asignables del sistema."));
        }

        return new UserAdminAssignableRolesResult(true, StatusCodes.Status200OK, result.Data, null);
    }

    public async Task<UserAdminRolesResult> GetUserRolesAsync(
        string token,
        int idUser,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new UserAdminRolesResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idUser <= 0)
        {
            return new UserAdminRolesResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        await EnsureInitializedAsync(cancellationToken);

        UserAdminItemDto? userSnapshot;
        List<int> linkedSystems;
        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            userSnapshot = _users.FirstOrDefault(u => u.IdUser == idUser);
            linkedSystems = _userSystemLinks
                .Where(l => l.IdUser == idUser)
                .Select(l => l.IdSystem)
                .ToList();
        }
        finally
        {
            _syncLock.Release();
        }

        if (userSnapshot is not null)
        {
            await _mockDataService.UpsertAdminUserAsync(CloneItem(userSnapshot), linkedSystems);
        }

        var result = await _mockDataService.GetUserRolesAsync(idUser, _configuredSystemId);
        if (!result.Success || result.Data is null)
        {
            return new UserAdminRolesResult(
                false,
                result.StatusCode,
                null,
                new BackendErrorDto(result.StatusCode, result.ErrorMessage ?? "Error al consultar los roles del usuario."));
        }

        return new UserAdminRolesResult(true, StatusCodes.Status200OK, result.Data, null);
    }

    public async Task<UserAdminSyncRolesResult> SyncUserRolesAsync(
        string token,
        int idUser,
        SyncUserRolesRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new UserAdminSyncRolesResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idUser <= 0)
        {
            return new UserAdminSyncRolesResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del usuario debe ser mayor a 0."));
        }

        if (request is null)
        {
            return new UserAdminSyncRolesResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "La solicitud de sincronización de roles es obligatoria."));
        }

        await EnsureInitializedAsync(cancellationToken);

        UserAdminItemDto? userSnapshot;
        List<int> linkedSystems;
        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            userSnapshot = _users.FirstOrDefault(u => u.IdUser == idUser);
            linkedSystems = _userSystemLinks
                .Where(l => l.IdUser == idUser)
                .Select(l => l.IdSystem)
                .ToList();
        }
        finally
        {
            _syncLock.Release();
        }

        if (userSnapshot is not null)
        {
            await _mockDataService.UpsertAdminUserAsync(CloneItem(userSnapshot), linkedSystems);
        }

        var result = await _mockDataService.SyncUserRolesAsync(idUser, _configuredSystemId, request);
        if (!result.Success || result.Data is null)
        {
            return new UserAdminSyncRolesResult(
                false,
                result.StatusCode,
                null,
                new BackendErrorDto(result.StatusCode, result.ErrorMessage ?? "No fue posible sincronizar los roles del usuario."));
        }

        if (result.Data.AddedCount > 0)
        {
            await _syncLock.WaitAsync(cancellationToken);
            try
            {
                _userSystemLinks.Add((idUser, _configuredSystemId));
            }
            finally
            {
                _syncLock.Release();
            }
        }

        _logger.LogInformation(
            "Sincronización de roles exitosa para usuario {UserId} en proveedor Mock BFF (sistema: {SystemId}, agregados: {AddedCount}, removidos: {RemovedCount}).",
            idUser,
            _configuredSystemId,
            result.Data.AddedCount,
            result.Data.RemovedCount);

        return new UserAdminSyncRolesResult(true, StatusCodes.Status200OK, result.Data, null);
    }

    private UserSystemsResponseDto BuildUserSystemsSnapshot(int idUser)
    {
        var activeSystems = _systems
            .Where(s => string.Equals(s.Status, "A", StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.Alias, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var associated = new List<UserSystemAssignmentItemDto>();
        var available = new List<UserSystemAssignmentItemDto>();

        foreach (var system in activeSystems)
        {
            var dto = new UserSystemAssignmentItemDto
            {
                IdSystem = system.IdSystem,
                Alias = system.Alias,
                Name = system.Name,
                Status = system.Status
            };

            if (_userSystemLinks.Contains((idUser, system.IdSystem)))
            {
                associated.Add(dto);
            }
            else
            {
                available.Add(dto);
            }
        }

        return new UserSystemsResponseDto
        {
            IdUser = idUser,
            Associated = associated,
            Available = available
        };
    }

    private int ResolveEffectiveSystemId(int? _) => _configuredSystemId;

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (_initialized)
        {
            return;
        }

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            if (_initialized)
            {
                return;
            }

            var seedUsers = await _mockDataService.GetAdminUsersAsync();
            var seedLinks = await _mockDataService.GetUserSystemLinksAsync();
            var seedSystems = await _mockDataService.GetSupportedSystemsAsync();

            _users.Clear();
            foreach (var user in seedUsers)
            {
                _users.Add(CloneItem(user));
            }

            _systems.Clear();
            foreach (var system in seedSystems)
            {
                _systems.Add(system);
            }

            _userSystemLinks.Clear();
            foreach (var link in seedLinks)
            {
                _userSystemLinks.Add(link);
            }

            _nextUserId = _users.Count > 0 ? _users.Max(u => u.IdUser) + 1 : 1;
            _nextUserSystemId = _userSystemLinks.Count + 1;
            _initialized = true;
        }
        finally
        {
            _syncLock.Release();
        }
    }

    private string ResolveExecutingUser(string token)
    {
        return _sessionStore.TryGetUsername(token, out var username) && !string.IsNullOrWhiteSpace(username)
            ? username
            : "SYSTEM";
    }

    private static UserAdminItemDto CloneItem(UserAdminItemDto item)
    {
        return new UserAdminItemDto
        {
            IdUser = item.IdUser,
            ExternalId = item.ExternalId,
            Username = item.Username,
            Sysauth = item.Sysauth,
            Mfa = item.Mfa,
            Alias = item.Alias,
            FirstName = item.FirstName,
            LastName = item.LastName,
            Email = item.Email,
            Avatar = item.Avatar,
            Status = item.Status,
            DateCreation = item.DateCreation,
            UserCreation = item.UserCreation,
            DateModification = item.DateModification,
            UserModification = item.UserModification
        };
    }

    private static UserSearchItemDto MapToSearchItemDto(UserAdminItemDto item)
    {
        return new UserSearchItemDto
        {
            IdUser = item.IdUser,
            Username = item.Username,
            FirstName = item.FirstName,
            LastName = item.LastName,
            Email = item.Email,
            Alias = item.Alias,
            Sysauth = item.Sysauth,
            Mfa = item.Mfa,
            Avatar = item.Avatar,
            Status = item.Status
        };
    }

    private static string NormalizeCanonicalSysauth(string sysauth)
    {
        var trimmed = sysauth.Trim();
        if (string.Equals(trimmed, "self", StringComparison.OrdinalIgnoreCase))
        {
            return "self";
        }

        if (string.Equals(trimmed, "LDAP", StringComparison.OrdinalIgnoreCase))
        {
            return "LDAP";
        }

        return "OIDC";
    }

    private static string? ValidateCreatePayload(CreateUserRequestDto? request)
    {
        if (request is null)
        {
            return "Los datos del usuario son obligatorios.";
        }

        if (string.IsNullOrWhiteSpace(request.Username))
        {
            return "El nombre de usuario es obligatorio.";
        }

        if (request.Username.Trim().Length > MaxUsernameLength)
        {
            return $"El nombre de usuario no puede exceder los {MaxUsernameLength} caracteres.";
        }

        var normalizedSysauth = request.Sysauth?.Trim() ?? string.Empty;
        if (!AllowedSysauthMethods.Contains(normalizedSysauth))
        {
            return "Seleccione un método de autenticación válido (Interna, Directorio Activo o Proveedor Externo).";
        }

        if (string.Equals(normalizedSysauth, "self", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(request.Password))
            {
                return "La contraseña es obligatoria para la autenticación interna.";
            }

            if (request.Password.Length > MaxPasswordLength)
            {
                return $"La contraseña no puede exceder los {MaxPasswordLength} caracteres.";
            }
        }
        else if (!string.IsNullOrEmpty(request.Password) && request.Password.Length > MaxPasswordLength)
        {
            return $"La contraseña no puede exceder los {MaxPasswordLength} caracteres.";
        }

        if (request.SystemIds is not null)
        {
            if (request.SystemIds.Count > SyncUserSystemsRequestDto.MaxSystemsPerSync)
            {
                return $"No se pueden asociar más de {SyncUserSystemsRequestDto.MaxSystemsPerSync} sistemas en una sola operación.";
            }

            if (request.SystemIds.Any(id => id <= 0))
            {
                return "Los sistemas seleccionados para asociar no son válidos.";
            }
        }

        return ValidateCommonFields(
            request.Mfa,
            request.Alias,
            request.FirstName,
            request.LastName,
            request.Email,
            request.Avatar);
    }

    private static string? ValidateUpdatePayload(UpdateUserRequestDto? request)
    {
        if (request is null)
        {
            return "Los datos del usuario son obligatorios.";
        }

        var normalizedSysauth = request.Sysauth?.Trim() ?? string.Empty;
        if (!AllowedSysauthMethods.Contains(normalizedSysauth))
        {
            return "Seleccione un método de autenticación válido (Interna, Directorio Activo o Proveedor Externo).";
        }

        return ValidateCommonFields(
            request.Mfa,
            request.Alias,
            request.FirstName,
            request.LastName,
            request.Email,
            request.Avatar);
    }

    private static string? ValidateEnrollPayload(EnrollExistingUserRequestDto? request)
    {
        if (request is null)
        {
            return "Los datos del usuario son obligatorios.";
        }

        var normalizedSysauth = request.Sysauth?.Trim() ?? string.Empty;
        if (!AllowedSysauthMethods.Contains(normalizedSysauth))
        {
            return "Seleccione un método de autenticación válido (Interna, Directorio Activo o Proveedor Externo).";
        }

        return ValidateCommonFields(
            request.Mfa,
            request.Alias,
            request.FirstName,
            request.LastName,
            request.Email,
            request.Avatar);
    }

    private static string? ValidateCommonFields(
        string? mfa,
        string? alias,
        string? firstName,
        string? lastName,
        string? email,
        string? avatar)
    {
        var normalizedMfa = mfa?.Trim() ?? string.Empty;
        if (!AllowedMfaModes.Contains(normalizedMfa))
        {
            return "Seleccione una opción válida de verificación en dos pasos.";
        }

        if (!string.IsNullOrWhiteSpace(alias) && alias.Trim().Length > MaxAliasLength)
        {
            return $"El alias no puede exceder los {MaxAliasLength} caracteres.";
        }

        if (string.IsNullOrWhiteSpace(firstName))
        {
            return "El nombre es obligatorio.";
        }

        if (firstName.Trim().Length > MaxFirstNameLength)
        {
            return $"El nombre no puede exceder los {MaxFirstNameLength} caracteres.";
        }

        if (!string.IsNullOrWhiteSpace(lastName) && lastName.Trim().Length > MaxLastNameLength)
        {
            return $"El apellido no puede exceder los {MaxLastNameLength} caracteres.";
        }

        if (string.IsNullOrWhiteSpace(email))
        {
            return "El correo electrónico es obligatorio.";
        }

        var trimmedEmail = email.Trim();
        if (trimmedEmail.Length > MaxEmailLength)
        {
            return $"El correo electrónico no puede exceder los {MaxEmailLength} caracteres.";
        }

        if (!EmailValidator.IsValid(trimmedEmail))
        {
            return "El correo electrónico debe tener un formato de correo electrónico válido.";
        }

        if (!string.IsNullOrWhiteSpace(avatar))
        {
            if (avatar.Trim().Length > MaxAvatarLength)
            {
                return $"El avatar no puede exceder los {MaxAvatarLength} caracteres.";
            }

            if (!UserAvatarValidator.IsValid(avatar))
            {
                return UserAvatarValidator.InvalidAvatarMessage;
            }
        }

        return null;
    }

    private static string SanitizeForLog(string? value)
    {
        return string.IsNullOrEmpty(value)
            ? string.Empty
            : value.Replace("\r", string.Empty, StringComparison.Ordinal)
                   .Replace("\n", string.Empty, StringComparison.Ordinal);
    }
}
