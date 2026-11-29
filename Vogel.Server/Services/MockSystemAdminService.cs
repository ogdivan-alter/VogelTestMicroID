using System.Text.RegularExpressions;
using Vogel.Shared.DTOs;
using Vogel.Shared.Services;

namespace Vogel.Server.Services;

/// <summary>
/// Implementación local thread-safe de <see cref="ISystemAdminProviderService"/> basada en <see cref="IMockDataService"/>
/// para soportar el módulo administrativo de sistemas soportados en modo AuthProvider = "Mock".
/// </summary>
public sealed class MockSystemAdminService : ISystemAdminProviderService
{
    private const int MicroIdBaseSystemId = 1;
    private const string MicroIdBaseSystemAlias = "MICROID";
    private const int MaxAliasLength = 50;
    private const int MaxNameLength = 150;
    private const int MaxSearchLength = 150;
    private const int MaxDelDescriptionLength = 500;

    private static readonly Regex AliasRegex = new(@"^[a-zA-Z0-9_-]+$", RegexOptions.Compiled);
    private static readonly HashSet<string> AllowedAuthMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "self",
        "LDAP",
        "OIDC"
    };

    private readonly IMockDataService _mockDataService;
    private readonly MockSessionStore _sessionStore;
    private readonly ILogger<MockSystemAdminService> _logger;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    private readonly List<SystemAdminItemDto> _items = new();
    private bool _initialized;
    private int _nextId = 1;

    public MockSystemAdminService(
        IMockDataService mockDataService,
        MockSessionStore sessionStore,
        ILogger<MockSystemAdminService> logger)
    {
        _mockDataService = mockDataService;
        _sessionStore = sessionStore;
        _logger = logger;
    }

    public async Task<SystemAdminListResult> ListSystemsAsync(
        string token,
        string? status = null,
        bool? allowSelfRegistration = null,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new SystemAdminListResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var trimmedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (trimmedSearch is { Length: > MaxSearchLength })
        {
            return new SystemAdminListResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, $"El filtro de búsqueda no puede exceder los {MaxSearchLength} caracteres."));
        }

        await EnsureInitializedAsync(cancellationToken);

        var normalizedStatus = string.IsNullOrWhiteSpace(status)
            ? null
            : status.Trim().ToUpperInvariant();

        List<SystemAdminItemDto> snapshot;
        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            IEnumerable<SystemAdminItemDto> query = _items;

            if (normalizedStatus is "A" or "I")
            {
                query = query.Where(s => string.Equals(s.Status, normalizedStatus, StringComparison.OrdinalIgnoreCase));
            }

            if (allowSelfRegistration.HasValue)
            {
                query = query.Where(s => s.AllowSelfRegistration == allowSelfRegistration.Value);
            }

            if (!string.IsNullOrWhiteSpace(trimmedSearch))
            {
                query = query.Where(s =>
                    s.Alias.Contains(trimmedSearch, StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Contains(trimmedSearch, StringComparison.OrdinalIgnoreCase));
            }

            snapshot = query
                .OrderBy(s => s.IdSystem)
                .Select(CloneItem)
                .ToList();
        }
        finally
        {
            _syncLock.Release();
        }

        var response = new SystemAdminListResponseDto
        {
            Items = snapshot,
            Total = snapshot.Count
        };

        _logger.LogInformation(
            "Consulta administrativa de sistemas (Mock BFF) exitosa ({Count} registros).",
            response.Items.Count);

        return new SystemAdminListResult(true, StatusCodes.Status200OK, response, null);
    }

    public async Task<SystemAdminDetailResult> GetSystemAsync(
        string token,
        int idSystem,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new SystemAdminDetailResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idSystem <= 0)
        {
            return new SystemAdminDetailResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del sistema debe ser mayor a 0."));
        }

        await EnsureInitializedAsync(cancellationToken);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var item = _items.FirstOrDefault(s => s.IdSystem == idSystem);
            if (item is null || !string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
            {
                return new SystemAdminDetailResult(
                    false,
                    StatusCodes.Status404NotFound,
                    null,
                    new BackendErrorDto(StatusCodes.Status404NotFound, "El sistema soportado solicitado no existe o se encuentra inactivo."));
            }

            return new SystemAdminDetailResult(true, StatusCodes.Status200OK, CloneItem(item), null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<CreateSystemResult> CreateSystemAsync(
        string token,
        CreateSystemRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new CreateSystemResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var validationError = ValidateCreatePayload(request);
        if (validationError is not null || request is null)
        {
            return new CreateSystemResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, validationError ?? "Solicitud de creación de sistema inválida."));
        }

        await EnsureInitializedAsync(cancellationToken);

        var alias = request.Alias.Trim();
        var executingUser = ResolveExecutingUser(token);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var duplicate = _items.Any(s => string.Equals(s.Alias, alias, StringComparison.OrdinalIgnoreCase));
            if (duplicate)
            {
                return new CreateSystemResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "Ya existe un sistema soportado registrado con el alias especificado."));
            }

            var newId = _nextId++;
            var now = DateTimeOffset.UtcNow;

            var newItem = new SystemAdminItemDto
            {
                IdSystem = newId,
                Alias = alias,
                Name = request.Name.Trim(),
                AuthOptions = NormalizeAuthOptions(request.AuthOptions),
                AllowSelfRegistration = request.AllowSelfRegistration,
                Status = "A",
                DateCreation = now,
                UserCreation = executingUser
            };

            _items.Add(newItem);

            var response = new CreateSystemResponseDto
            {
                IdSystem = newId,
                Alias = alias,
                Status = "A",
                DateCreation = now
            };

            _logger.LogInformation(
                "Sistema soportado {SystemId} ('{Alias}') creado exitosamente en proveedor Mock BFF.",
                newId,
                SanitizeForLog(alias));

            return new CreateSystemResult(true, StatusCodes.Status201Created, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<UpdateSystemResult> UpdateSystemAsync(
        string token,
        int idSystem,
        UpdateSystemRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new UpdateSystemResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idSystem <= 0)
        {
            return new UpdateSystemResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del sistema debe ser mayor a 0."));
        }

        var validationError = ValidateUpdatePayload(request);
        if (validationError is not null || request is null)
        {
            return new UpdateSystemResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, validationError ?? "Solicitud de actualización de sistema inválida."));
        }

        await EnsureInitializedAsync(cancellationToken);
        var executingUser = ResolveExecutingUser(token);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var item = _items.FirstOrDefault(s => s.IdSystem == idSystem);
            if (item is null || !string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
            {
                return new UpdateSystemResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El sistema soportado no existe o se encuentra inactivo."));
            }

            var now = DateTimeOffset.UtcNow;
            item.Name = request.Name.Trim();
            item.AuthOptions = NormalizeAuthOptions(request.AuthOptions);
            item.AllowSelfRegistration = request.AllowSelfRegistration;
            item.DateModification = now;
            item.UserModification = executingUser;

            var response = new UpdateSystemResponseDto
            {
                IdSystem = item.IdSystem,
                Updated = true,
                DateModification = now
            };

            _logger.LogInformation(
                "Sistema soportado {SystemId} actualizado exitosamente en proveedor Mock BFF.",
                item.IdSystem);

            return new UpdateSystemResult(true, StatusCodes.Status200OK, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<DeactivateSystemResult> DeactivateSystemAsync(
        string token,
        int idSystem,
        DeactivateSystemRequestDto? request = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new DeactivateSystemResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idSystem <= 0)
        {
            return new DeactivateSystemResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del sistema debe ser mayor a 0."));
        }

        if (idSystem == MicroIdBaseSystemId)
        {
            return new DeactivateSystemResult(
                false,
                StatusCodes.Status422UnprocessableEntity,
                null,
                new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "No está permitido inactivar el sistema base MICROID."));
        }

        if (request?.DelDescription is { Length: > MaxDelDescriptionLength })
        {
            return new DeactivateSystemResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, $"El motivo de inactivación no puede exceder los {MaxDelDescriptionLength} caracteres."));
        }

        await EnsureInitializedAsync(cancellationToken);
        var executingUser = ResolveExecutingUser(token);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var item = _items.FirstOrDefault(s => s.IdSystem == idSystem);
            if (item is null || !string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
            {
                return new DeactivateSystemResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El sistema soportado no existe o ya se encuentra inactivo."));
            }

            if (string.Equals(item.Alias, MicroIdBaseSystemAlias, StringComparison.OrdinalIgnoreCase))
            {
                return new DeactivateSystemResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "No está permitido inactivar el sistema base MICROID."));
            }

            item.Status = "I";
            item.DateModification = DateTimeOffset.UtcNow;
            item.UserModification = executingUser;

            var response = new DeactivateSystemResponseDto
            {
                IdSystem = item.IdSystem,
                Status = "I",
                CascadedUsers = 0,
                CascadedUserRoles = 0
            };

            _logger.LogInformation(
                "Sistema soportado {SystemId} inactivado exitosamente en proveedor Mock BFF.",
                item.IdSystem);

            return new DeactivateSystemResult(true, StatusCodes.Status200OK, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<ReactivateSystemResult> ReactivateSystemAsync(
        string token,
        int idSystem,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new ReactivateSystemResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idSystem <= 0)
        {
            return new ReactivateSystemResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del sistema debe ser mayor a 0."));
        }

        await EnsureInitializedAsync(cancellationToken);
        var executingUser = ResolveExecutingUser(token);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var item = _items.FirstOrDefault(s => s.IdSystem == idSystem);
            if (item is null)
            {
                return new ReactivateSystemResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El sistema soportado solicitado no existe."));
            }

            if (string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
            {
                return new ReactivateSystemResult(
                    false,
                    StatusCodes.Status400BadRequest,
                    null,
                    new BackendErrorDto(StatusCodes.Status400BadRequest, "El sistema soportado ya se encuentra activo."));
            }

            var now = DateTimeOffset.UtcNow;
            item.Status = "A";
            item.DateModification = now;
            item.UserModification = executingUser;

            var response = new ReactivateSystemResponseDto
            {
                IdSystem = item.IdSystem,
                Status = "A",
                DateModification = now
            };

            _logger.LogInformation(
                "Sistema soportado {SystemId} reactivado exitosamente en proveedor Mock BFF.",
                item.IdSystem);

            return new ReactivateSystemResult(true, StatusCodes.Status200OK, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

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

            var seedSystems = await _mockDataService.GetSupportedSystemsAsync();
            _items.Clear();
            foreach (var system in seedSystems)
            {
                _items.Add(CloneItem(system));
            }

            _nextId = _items.Count > 0 ? _items.Max(s => s.IdSystem) + 1 : 1;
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

    private static SystemAdminItemDto CloneItem(SystemAdminItemDto item)
    {
        return new SystemAdminItemDto
        {
            IdSystem = item.IdSystem,
            Alias = item.Alias,
            Name = item.Name,
            AuthOptions = item.AuthOptions?.ToList() ?? new List<string>(),
            AllowSelfRegistration = item.AllowSelfRegistration,
            Status = item.Status,
            DateCreation = item.DateCreation,
            UserCreation = item.UserCreation,
            DateModification = item.DateModification,
            UserModification = item.UserModification
        };
    }

    private static List<string> NormalizeAuthOptions(IEnumerable<string> authOptions)
    {
        var list = new List<string>();
        foreach (var opt in authOptions)
        {
            var trimmed = opt?.Trim() ?? string.Empty;
            if (string.Equals(trimmed, "self", StringComparison.OrdinalIgnoreCase))
            {
                list.Add("self");
            }
            else if (string.Equals(trimmed, "LDAP", StringComparison.OrdinalIgnoreCase))
            {
                list.Add("LDAP");
            }
            else if (string.Equals(trimmed, "OIDC", StringComparison.OrdinalIgnoreCase))
            {
                list.Add("OIDC");
            }
        }

        return list.Distinct(StringComparer.Ordinal).ToList();
    }

    private static string? ValidateCreatePayload(CreateSystemRequestDto? request)
    {
        if (request is null)
        {
            return "Los datos del sistema son obligatorios.";
        }

        if (string.IsNullOrWhiteSpace(request.Alias))
        {
            return "El campo alias es obligatorio.";
        }

        var alias = request.Alias.Trim();
        if (alias.Length > MaxAliasLength)
        {
            return $"El campo alias no puede exceder los {MaxAliasLength} caracteres.";
        }

        if (!AliasRegex.IsMatch(alias))
        {
            return "El campo alias solo puede contener caracteres alfanuméricos, guiones y guiones bajos.";
        }

        return ValidateCommonFields(request.Name, request.AuthOptions);
    }

    private static string? ValidateUpdatePayload(UpdateSystemRequestDto? request)
    {
        if (request is null)
        {
            return "Los datos del sistema son obligatorios.";
        }

        return ValidateCommonFields(request.Name, request.AuthOptions);
    }

    private static string? ValidateCommonFields(string? name, IReadOnlyCollection<string>? authOptions)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "El campo name es obligatorio.";
        }

        if (name.Trim().Length > MaxNameLength)
        {
            return $"El campo name no puede exceder los {MaxNameLength} caracteres.";
        }

        if (authOptions is null || authOptions.Count == 0)
        {
            return "Debe seleccionar al menos una opción de autenticación ('self', 'LDAP', 'OIDC').";
        }

        foreach (var opt in authOptions)
        {
            var trimmed = opt?.Trim() ?? string.Empty;
            if (!AllowedAuthMethods.Contains(trimmed))
            {
                return "Las opciones de autenticación permitidas son únicamente 'self', 'LDAP' y 'OIDC'.";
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
