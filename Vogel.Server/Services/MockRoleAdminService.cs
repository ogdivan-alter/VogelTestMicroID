using Vogel.Shared.DTOs;
using Vogel.Shared.Services;

namespace Vogel.Server.Services;

/// <summary>
/// Implementación local thread-safe de <see cref="IRoleAdminProviderService"/> basada en <see cref="IMockDataService"/>
/// para soportar el módulo administrativo de roles en modo AuthProvider = "Mock".
/// </summary>
public sealed class MockRoleAdminService : IRoleAdminProviderService
{
    private const string MockSystemCode = "MICROID";
    private const int MockSystemId = 1;

    private const int MaxCodenameLength = 100;
    private const int MaxNameLength = 150;
    private const int MaxDescriptionLength = 300;
    private const int MaxSearchLength = 150;
    private const int MaxDelDescriptionLength = 500;

    private readonly IMockDataService _mockDataService;
    private readonly MockSessionStore _sessionStore;
    private readonly ILogger<MockRoleAdminService> _logger;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    private readonly List<RoleAdminItemDto> _items = new();
    private bool _initialized;
    private int _nextId = 1;

    public MockRoleAdminService(
        IMockDataService mockDataService,
        MockSessionStore sessionStore,
        ILogger<MockRoleAdminService> logger)
    {
        _mockDataService = mockDataService;
        _sessionStore = sessionStore;
        _logger = logger;
    }

    public async Task<RoleAdminListResult> ListRolesAsync(
        string token,
        string? status = null,
        string? search = null,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new RoleAdminListResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var trimmedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (trimmedSearch is { Length: > MaxSearchLength })
        {
            return new RoleAdminListResult(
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

        List<RoleAdminItemDto> snapshot;
        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            IEnumerable<RoleAdminItemDto> query = _items.Where(r => r.IdSystem == effectiveSystemId);

            if (normalizedStatus is "A" or "I")
            {
                query = query.Where(r => string.Equals(r.Status, normalizedStatus, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(trimmedSearch))
            {
                query = query.Where(r =>
                    r.Codename.Contains(trimmedSearch, StringComparison.OrdinalIgnoreCase) ||
                    r.Name.Contains(trimmedSearch, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(r.Description) && r.Description.Contains(trimmedSearch, StringComparison.OrdinalIgnoreCase)));
            }

            snapshot = query
                .OrderBy(r => r.Codename, StringComparer.OrdinalIgnoreCase)
                .Select(CloneItem)
                .ToList();
        }
        finally
        {
            _syncLock.Release();
        }

        var response = new RoleAdminListResponseDto
        {
            SystemCode = effectiveSystemId == MockSystemId ? MockSystemCode : $"Sistema #{effectiveSystemId}",
            IdSystem = effectiveSystemId,
            Items = snapshot,
            Total = snapshot.Count
        };

        _logger.LogInformation(
            "Consulta administrativa de roles (Mock BFF) exitosa ({Count} registros).",
            response.Items.Count);

        return new RoleAdminListResult(true, StatusCodes.Status200OK, response, null);
    }

    public async Task<RoleAdminDetailResult> GetRoleAsync(
        string token,
        int idRole,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new RoleAdminDetailResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idRole <= 0)
        {
            return new RoleAdminDetailResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del rol debe ser mayor a 0."));
        }

        await EnsureInitializedAsync(cancellationToken);
        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var item = _items.FirstOrDefault(r => r.IdRole == idRole);
            if (item is null ||
                item.IdSystem != effectiveSystemId ||
                !string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
            {
                return new RoleAdminDetailResult(
                    false,
                    StatusCodes.Status404NotFound,
                    null,
                    new BackendErrorDto(StatusCodes.Status404NotFound, "El rol solicitado no existe o se encuentra inactivo."));
            }

            return new RoleAdminDetailResult(true, StatusCodes.Status200OK, CloneItem(item), null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<CreateRoleResult> CreateRoleAsync(
        string token,
        CreateRoleRequestDto request,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new CreateRoleResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var validationError = ValidateRolePayload(
            request?.Codename,
            request?.Name,
            request?.Description);

        if (validationError is not null || request is null)
        {
            return new CreateRoleResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, validationError ?? "Solicitud de creación de rol inválida."));
        }

        await EnsureInitializedAsync(cancellationToken);
        var codename = request.Codename.Trim();
        var executingUser = ResolveExecutingUser(token);

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var duplicate = _items.Any(r =>
                r.IdSystem == effectiveSystemId &&
                string.Equals(r.Status, "A", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.Codename, codename, StringComparison.OrdinalIgnoreCase));

            if (duplicate)
            {
                return new CreateRoleResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "Ya existe un rol activo con el código especificado en el sistema."));
            }

            var newId = _nextId++;
            var now = DateTimeOffset.UtcNow;

            var newItem = new RoleAdminItemDto
            {
                IdRole = newId,
                IdSystem = effectiveSystemId,
                Codename = codename,
                Name = request.Name.Trim(),
                Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
                IsAdmin = request.IsAdmin,
                Status = "A",
                DateCreation = now,
                UserCreation = executingUser
            };

            _items.Add(newItem);

            var response = new CreateRoleResponseDto
            {
                IdRole = newId,
                IdSystem = effectiveSystemId,
                Status = "A",
                DateCreation = now
            };

            _logger.LogInformation(
                "Rol {RoleId} creado exitosamente en proveedor Mock BFF.",
                newId);

            return new CreateRoleResult(true, StatusCodes.Status201Created, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<UpdateRoleResult> UpdateRoleAsync(
        string token,
        int idRole,
        UpdateRoleRequestDto request,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new UpdateRoleResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idRole <= 0)
        {
            return new UpdateRoleResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del rol debe ser mayor a 0."));
        }

        var validationError = ValidateRolePayload(
            request?.Codename,
            request?.Name,
            request?.Description);

        if (validationError is not null || request is null)
        {
            return new UpdateRoleResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, validationError ?? "Solicitud de actualización de rol inválida."));
        }

        await EnsureInitializedAsync(cancellationToken);
        var codename = request.Codename.Trim();
        var executingUser = ResolveExecutingUser(token);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var item = _items.FirstOrDefault(r => r.IdRole == idRole);
            if (item is null)
            {
                return new UpdateRoleResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El rol solicitado no existe o se encuentra inactivo."));
            }

            var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

            if (item.IdSystem != effectiveSystemId)
            {
                return new UpdateRoleResult(
                    false,
                    StatusCodes.Status404NotFound,
                    null,
                    new BackendErrorDto(StatusCodes.Status404NotFound, "El rol solicitado no existe o no pertenece al sistema seleccionado."));
            }

            if (!string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
            {
                return new UpdateRoleResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El rol solicitado se encuentra inactivo."));
            }

            var duplicate = _items.Any(r =>
                r.IdSystem == effectiveSystemId &&
                r.IdRole != idRole &&
                string.Equals(r.Status, "A", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.Codename, codename, StringComparison.OrdinalIgnoreCase));

            if (duplicate)
            {
                return new UpdateRoleResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "Ya existe un rol activo con el código especificado en el sistema."));
            }

            var now = DateTimeOffset.UtcNow;
            item.Codename = codename;
            item.Name = request.Name.Trim();
            item.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
            item.IsAdmin = request.IsAdmin;
            item.DateModification = now;
            item.UserModification = executingUser;

            var response = new UpdateRoleResponseDto
            {
                IdRole = item.IdRole,
                Updated = true,
                DateModification = now
            };

            _logger.LogInformation(
                "Rol {RoleId} actualizado exitosamente en proveedor Mock BFF.",
                item.IdRole);

            return new UpdateRoleResult(true, StatusCodes.Status200OK, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<DeactivateRoleResult> DeactivateRoleAsync(
        string token,
        int idRole,
        DeactivateRoleRequestDto? request = null,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new DeactivateRoleResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idRole <= 0)
        {
            return new DeactivateRoleResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del rol debe ser mayor a 0."));
        }

        if (request?.DelDescription is { Length: > MaxDelDescriptionLength })
        {
            return new DeactivateRoleResult(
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
            var item = _items.FirstOrDefault(r => r.IdRole == idRole);
            if (item is null)
            {
                return new DeactivateRoleResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El rol solicitado no existe o ya se encuentra inactivo."));
            }

            if (item.IdSystem != ResolveEffectiveSystemId(targetSystemId))
            {
                return new DeactivateRoleResult(
                    false,
                    StatusCodes.Status404NotFound,
                    null,
                    new BackendErrorDto(StatusCodes.Status404NotFound, "El rol solicitado no existe o no pertenece al sistema seleccionado."));
            }

            if (!string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
            {
                return new DeactivateRoleResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El rol ya se encuentra inactivo."));
            }

            item.Status = "I";
            item.DateModification = DateTimeOffset.UtcNow;
            item.UserModification = executingUser;

            var response = new DeactivateRoleResponseDto
            {
                IdRole = item.IdRole,
                Status = "I",
                CascadedPrivileges = 0,
                CascadedUsers = 0
            };

            _logger.LogInformation(
                "Rol {RoleId} inactivado exitosamente en proveedor Mock BFF.",
                item.IdRole);

            return new DeactivateRoleResult(true, StatusCodes.Status200OK, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<ReactivateRoleResult> ReactivateRoleAsync(
        string token,
        int idRole,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new ReactivateRoleResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idRole <= 0)
        {
            return new ReactivateRoleResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del rol debe ser mayor a 0."));
        }

        await EnsureInitializedAsync(cancellationToken);
        var executingUser = ResolveExecutingUser(token);
        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var item = _items.FirstOrDefault(r => r.IdRole == idRole && r.IdSystem == effectiveSystemId);
            if (item is null)
            {
                return new ReactivateRoleResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El rol solicitado no existe en el sistema seleccionado."));
            }

            if (string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
            {
                return new ReactivateRoleResult(
                    false,
                    StatusCodes.Status400BadRequest,
                    null,
                    new BackendErrorDto(StatusCodes.Status400BadRequest, "El rol ya se encuentra activo."));
            }

            var duplicate = _items.Any(r =>
                r.IdSystem == effectiveSystemId &&
                r.IdRole != idRole &&
                string.Equals(r.Status, "A", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.Codename, item.Codename, StringComparison.OrdinalIgnoreCase));

            if (duplicate)
            {
                return new ReactivateRoleResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "No es posible reactivar el rol porque ya existe otro rol activo con el mismo código."));
            }

            var now = DateTimeOffset.UtcNow;
            item.Status = "A";
            item.DateModification = now;
            item.UserModification = executingUser;

            var response = new ReactivateRoleResponseDto
            {
                IdRole = item.IdRole,
                Status = "A",
                DateModification = now
            };

            _logger.LogInformation(
                "Rol {RoleId} reactivado exitosamente en proveedor Mock BFF.",
                item.IdRole);

            return new ReactivateRoleResult(true, StatusCodes.Status200OK, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<RolePrivilegesTreeResult> GetRolePrivilegesTreeAsync(
        string token,
        int idRole,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new RolePrivilegesTreeResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idRole <= 0)
        {
            return new RolePrivilegesTreeResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del rol debe ser mayor a 0."));
        }

        await EnsureInitializedAsync(cancellationToken);
        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        RoleAdminItemDto? roleSnapshot;
        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            roleSnapshot = _items.FirstOrDefault(r => r.IdRole == idRole);
        }
        finally
        {
            _syncLock.Release();
        }

        if (roleSnapshot is not null)
        {
            await _mockDataService.UpsertRoleAsync(CloneItem(roleSnapshot));
        }

        var result = await _mockDataService.GetRolePrivilegesTreeAsync(idRole, effectiveSystemId);
        if (!result.Success || result.Data is null)
        {
            return new RolePrivilegesTreeResult(
                false,
                result.StatusCode,
                null,
                new BackendErrorDto(result.StatusCode, result.ErrorMessage ?? "Error al consultar los privilegios del rol."));
        }

        return new RolePrivilegesTreeResult(true, StatusCodes.Status200OK, result.Data, null);
    }

    public async Task<SyncRolePrivilegesResult> SyncRolePrivilegesAsync(
        string token,
        int idRole,
        SyncRolePrivilegesRequestDto request,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new SyncRolePrivilegesResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idRole <= 0)
        {
            return new SyncRolePrivilegesResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del rol debe ser mayor a 0."));
        }

        if (request is null)
        {
            return new SyncRolePrivilegesResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "La solicitud de sincronización de privilegios es obligatoria."));
        }

        await EnsureInitializedAsync(cancellationToken);
        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        RoleAdminItemDto? roleSnapshot;
        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            roleSnapshot = _items.FirstOrDefault(r => r.IdRole == idRole);
        }
        finally
        {
            _syncLock.Release();
        }

        if (roleSnapshot is not null)
        {
            await _mockDataService.UpsertRoleAsync(CloneItem(roleSnapshot));
        }

        var result = await _mockDataService.SyncRolePrivilegesAsync(idRole, request, effectiveSystemId);
        if (!result.Success || result.Data is null)
        {
            return new SyncRolePrivilegesResult(
                false,
                result.StatusCode,
                null,
                new BackendErrorDto(result.StatusCode, result.ErrorMessage ?? "No fue posible sincronizar los privilegios del rol."));
        }

        _logger.LogInformation(
            "Sincronización de privilegios exitosa para rol {RoleId} en proveedor Mock BFF (agregados: {AddedCount}, actualizados: {UpdatedCount}, removidos: {RemovedCount}, reasignados: {ReparentedCount}, reordenados: {ReorderedCount}).",
            idRole,
            result.Data.AddedCount,
            result.Data.UpdatedCount,
            result.Data.RemovedCount,
            result.Data.ReparentedCount,
            result.Data.ReorderedCount);

        return new SyncRolePrivilegesResult(true, StatusCodes.Status200OK, result.Data, null);
    }

    private static int ResolveEffectiveSystemId(int? targetSystemId) =>
        targetSystemId is > 0 ? targetSystemId.Value : MockSystemId;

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

            var seedRoles = await _mockDataService.GetRolesAsync();
            _items.Clear();
            foreach (var role in seedRoles)
            {
                _items.Add(CloneItem(role));
            }

            _nextId = _items.Count > 0 ? _items.Max(r => r.IdRole) + 1 : 1;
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

    private static RoleAdminItemDto CloneItem(RoleAdminItemDto item)
    {
        return new RoleAdminItemDto
        {
            IdRole = item.IdRole,
            IdSystem = item.IdSystem,
            Codename = item.Codename,
            Name = item.Name,
            Description = item.Description,
            IsAdmin = item.IsAdmin,
            Status = item.Status,
            DateCreation = item.DateCreation,
            UserCreation = item.UserCreation,
            DateModification = item.DateModification,
            UserModification = item.UserModification
        };
    }

    private static string? ValidateRolePayload(
        string? codename,
        string? name,
        string? description)
    {
        if (string.IsNullOrWhiteSpace(codename))
        {
            return "El código es obligatorio.";
        }

        if (codename.Trim().Length > MaxCodenameLength)
        {
            return $"El código no puede exceder los {MaxCodenameLength} caracteres.";
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return "El nombre es obligatorio.";
        }

        if (name.Trim().Length > MaxNameLength)
        {
            return $"El nombre no puede exceder los {MaxNameLength} caracteres.";
        }

        if (!string.IsNullOrWhiteSpace(description) && description.Trim().Length > MaxDescriptionLength)
        {
            return $"La descripción no puede exceder los {MaxDescriptionLength} caracteres.";
        }

        return null;
    }
}
