using Vogel.Shared.DTOs;
using Vogel.Shared.Models;
using Vogel.Shared.Services;

namespace Vogel.Server.Services;

/// <summary>
/// Implementación local de <see cref="IPrivilegeAdminProviderService"/> basada en <see cref="IMockDataService"/>
/// con estado en memoria sincronizado (thread-safe) para soportar CRUD e inactivación lógica en modo Mock.
/// </summary>
public sealed class MockPrivilegeAdminService : IPrivilegeAdminProviderService
{
    private const string MockSystemCode = "VOGEL-MOCK";
    private const int MockSystemId = 1;

    private const int MaxCodenameLength = 100;
    private const int MaxGroupNameLength = 100;
    private const int MaxTitleLength = 150;
    private const int MaxActionLength = 250;
    private const int MaxIconLength = 100;
    private const int MaxDelDescriptionLength = 500;

    private readonly IMockDataService _mockDataService;
    private readonly ILogger<MockPrivilegeAdminService> _logger;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    private readonly List<PrivilegeAdminItemDto> _items = new();
    private bool _initialized;
    private int _nextId = 1;

    public MockPrivilegeAdminService(
        IMockDataService mockDataService,
        ILogger<MockPrivilegeAdminService> logger)
    {
        _mockDataService = mockDataService;
        _logger = logger;
    }

    public async Task<PrivilegeAdminListResult> ListPrivilegesAsync(
        string token,
        string? status = null,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new PrivilegeAdminListResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        await EnsureInitializedAsync(cancellationToken);

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);
        var normalizedStatus = string.IsNullOrWhiteSpace(status)
            ? null
            : status.Trim().ToUpperInvariant();

        List<PrivilegeAdminItemDto> snapshot;
        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            snapshot = _items
                .Where(item => item.IdSystem == effectiveSystemId &&
                               (normalizedStatus is null or "ALL" ||
                                string.Equals(item.Status, normalizedStatus, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(item => item.IdParent)
                .ThenBy(item => item.SortOrder)
                .ThenBy(item => item.GroupName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Codename, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.IdPrivilege)
                .Select(CloneItem)
                .ToList();
        }
        finally
        {
            _syncLock.Release();
        }

        var response = new PrivilegeAdminListResponseDto
        {
            SystemCode = effectiveSystemId == MockSystemId ? MockSystemCode : $"Sistema #{effectiveSystemId}",
            IdSystem = effectiveSystemId,
            Items = snapshot,
            Total = snapshot.Count
        };

        _logger.LogInformation(
            "Consulta administrativa de privilegios (Mock BFF) exitosa ({Count} registros).",
            response.Items.Count);

        return new PrivilegeAdminListResult(true, StatusCodes.Status200OK, response, null);
    }

    public async Task<PrivilegeAdminDetailResult> GetPrivilegeAsync(
        string token,
        int idPrivilege,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new PrivilegeAdminDetailResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idPrivilege <= 0)
        {
            return new PrivilegeAdminDetailResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del privilegio debe ser mayor a 0."));
        }

        await EnsureInitializedAsync(cancellationToken);
        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var item = _items.FirstOrDefault(p => p.IdPrivilege == idPrivilege && p.IdSystem == effectiveSystemId);
            if (item is null || !string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
            {
                return new PrivilegeAdminDetailResult(
                    false,
                    StatusCodes.Status404NotFound,
                    null,
                    new BackendErrorDto(StatusCodes.Status404NotFound, "El privilegio solicitado no existe o se encuentra inactivo."));
            }

            return new PrivilegeAdminDetailResult(true, StatusCodes.Status200OK, CloneItem(item), null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<CreatePrivilegeResult> CreatePrivilegeAsync(
        string token,
        CreatePrivilegeRequestDto request,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new CreatePrivilegeResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var validationError = ValidatePrivilegePayload(
            request?.IdParent,
            request?.Codename,
            request?.GroupName,
            request?.Title,
            request?.Action,
            request?.Icon);

        if (validationError is not null || request is null)
        {
            return new CreatePrivilegeResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, validationError ?? "Solicitud de creación de privilegio inválida."));
        }

        await EnsureInitializedAsync(cancellationToken);

        var parentId = request.IdParent.HasValue && request.IdParent.Value > 0 ? request.IdParent.Value : 0;

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            if (parentId > 0)
            {
                var parent = _items.FirstOrDefault(p => p.IdPrivilege == parentId);
                if (parent is null || !string.Equals(parent.Status, "A", StringComparison.OrdinalIgnoreCase))
                {
                    return new CreatePrivilegeResult(
                        false,
                        StatusCodes.Status422UnprocessableEntity,
                        null,
                        new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El privilegio padre especificado no existe o se encuentra inactivo."));
                }
            }

            var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);
            var newId = _nextId++;
            var now = DateTimeOffset.UtcNow;

            var newItem = new PrivilegeAdminItemDto
            {
                IdPrivilege = newId,
                IdSystem = effectiveSystemId,
                IdParent = parentId,
                Codename = request.Codename.Trim(),
                GroupName = request.GroupName.Trim(),
                Title = request.Title.Trim(),
                Action = request.Action.Trim(),
                Icon = string.IsNullOrWhiteSpace(request.Icon) ? null : request.Icon.Trim(),
                Status = "A"
            };

            _items.Add(newItem);

            var response = new CreatePrivilegeResponseDto
            {
                IdPrivilege = newId,
                IdSystem = effectiveSystemId,
                Status = "A",
                DateCreation = now
            };

            _logger.LogInformation(
                "Privilegio {PrivilegeId} creado exitosamente en proveedor Mock BFF.",
                response.IdPrivilege);

            return new CreatePrivilegeResult(true, StatusCodes.Status201Created, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<UpdatePrivilegeResult> UpdatePrivilegeAsync(
        string token,
        int idPrivilege,
        UpdatePrivilegeRequestDto request,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new UpdatePrivilegeResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idPrivilege <= 0)
        {
            return new UpdatePrivilegeResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del privilegio debe ser mayor a 0."));
        }

        var validationError = ValidatePrivilegePayload(
            request?.IdParent,
            request?.Codename,
            request?.GroupName,
            request?.Title,
            request?.Action,
            request?.Icon);

        if (validationError is not null || request is null)
        {
            return new UpdatePrivilegeResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, validationError ?? "Solicitud de actualización de privilegio inválida."));
        }

        if (request.IdParent.HasValue && request.IdParent.Value == idPrivilege)
        {
            return new UpdatePrivilegeResult(
                false,
                StatusCodes.Status422UnprocessableEntity,
                null,
                new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "Un privilegio no puede ser su propio padre jerárquico."));
        }

        await EnsureInitializedAsync(cancellationToken);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);
            var item = _items.FirstOrDefault(p => p.IdPrivilege == idPrivilege && p.IdSystem == effectiveSystemId);
            if (item is null || !string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
            {
                return new UpdatePrivilegeResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El privilegio no existe o se encuentra inactivo."));
            }

            if (request.IdParent.HasValue)
            {
                if (request.IdParent.Value > 0)
                {
                    var parent = _items.FirstOrDefault(p => p.IdPrivilege == request.IdParent.Value);
                    if (parent is null || !string.Equals(parent.Status, "A", StringComparison.OrdinalIgnoreCase))
                    {
                        return new UpdatePrivilegeResult(
                            false,
                            StatusCodes.Status422UnprocessableEntity,
                            null,
                            new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El privilegio padre especificado no existe o se encuentra inactivo."));
                    }

                    if (HasCircularHierarchy(idPrivilege, parent.IdPrivilege))
                    {
                        return new UpdatePrivilegeResult(
                            false,
                            StatusCodes.Status422UnprocessableEntity,
                            null,
                            new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "Dependencia jerárquica circular detectada en la relación de privilegios."));
                    }

                    item.IdParent = parent.IdPrivilege;
                }
                else
                {
                    item.IdParent = 0;
                }
            }

            item.Codename = request.Codename.Trim();
            item.GroupName = request.GroupName.Trim();
            item.Title = request.Title.Trim();
            item.Action = request.Action.Trim();
            item.Icon = string.IsNullOrWhiteSpace(request.Icon) ? null : request.Icon.Trim();

            var response = new UpdatePrivilegeResponseDto
            {
                IdPrivilege = item.IdPrivilege,
                Updated = true,
                DateModification = DateTimeOffset.UtcNow
            };

            _logger.LogInformation(
                "Privilegio {PrivilegeId} actualizado exitosamente en proveedor Mock BFF.",
                response.IdPrivilege);

            return new UpdatePrivilegeResult(true, StatusCodes.Status200OK, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<DeactivatePrivilegeResult> DeactivatePrivilegeAsync(
        string token,
        int idPrivilege,
        DeactivatePrivilegeRequestDto? request = null,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new DeactivatePrivilegeResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idPrivilege <= 0)
        {
            return new DeactivatePrivilegeResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del privilegio debe ser mayor a 0."));
        }

        if (request?.DelDescription is { Length: > MaxDelDescriptionLength })
        {
            return new DeactivatePrivilegeResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, $"El motivo de inactivación no puede exceder los {MaxDelDescriptionLength} caracteres."));
        }

        await EnsureInitializedAsync(cancellationToken);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);
            var item = _items.FirstOrDefault(p => p.IdPrivilege == idPrivilege && p.IdSystem == effectiveSystemId);
            if (item is null || !string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
            {
                return new DeactivatePrivilegeResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El privilegio no existe o ya se encuentra inactivo."));
            }

            item.Status = "I";

            var response = new DeactivatePrivilegeResponseDto
            {
                IdPrivilege = item.IdPrivilege,
                Status = "I",
                CascadedRolePrivileges = 0
            };

            _logger.LogInformation(
                "Privilegio {PrivilegeId} inactivado exitosamente en proveedor Mock BFF.",
                response.IdPrivilege);

            return new DeactivatePrivilegeResult(true, StatusCodes.Status200OK, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<ReactivatePrivilegeResult> ReactivatePrivilegeAsync(
        string token,
        int idPrivilege,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new ReactivatePrivilegeResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (idPrivilege <= 0)
        {
            return new ReactivatePrivilegeResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del privilegio debe ser mayor a 0."));
        }

        await EnsureInitializedAsync(cancellationToken);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);
            var item = _items.FirstOrDefault(p => p.IdPrivilege == idPrivilege && p.IdSystem == effectiveSystemId);
            if (item is null)
            {
                return new ReactivatePrivilegeResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El privilegio solicitado no existe."));
            }

            if (string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
            {
                return new ReactivatePrivilegeResult(
                    false,
                    StatusCodes.Status400BadRequest,
                    null,
                    new BackendErrorDto(StatusCodes.Status400BadRequest, "El privilegio ya se encuentra activo."));
            }

            if (item.IdParent > 0)
            {
                var parent = _items.FirstOrDefault(p => p.IdPrivilege == item.IdParent);
                if (parent is null || !string.Equals(parent.Status, "A", StringComparison.OrdinalIgnoreCase))
                {
                    return new ReactivatePrivilegeResult(
                        false,
                        StatusCodes.Status422UnprocessableEntity,
                        null,
                        new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "El privilegio padre especificado no existe o se encuentra inactivo."));
                }
            }

            item.Status = "A";

            var response = new ReactivatePrivilegeResponseDto
            {
                IdPrivilege = item.IdPrivilege,
                Status = "A",
                DateModification = DateTimeOffset.UtcNow
            };

            _logger.LogInformation(
                "Privilegio {PrivilegeId} reactivado exitosamente en proveedor Mock BFF.",
                response.IdPrivilege);

            return new ReactivatePrivilegeResult(true, StatusCodes.Status200OK, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<SyncPrivilegesHierarchyResult> SyncHierarchyAsync(
        string token,
        SyncPrivilegesHierarchyRequestDto request,
        CancellationToken cancellationToken = default,
        int? targetSystemId = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new SyncPrivilegesHierarchyResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (request is null)
        {
            return new SyncPrivilegesHierarchyResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "La solicitud de organización de privilegios es obligatoria."));
        }

        var reparentItems = request.ReparentChanges ?? new List<PrivilegeReparentItemDto>();
        var sortOrderItems = request.SortOrderChanges ?? new List<PrivilegeSortOrderItemDto>();

        if (reparentItems.Count == 0 && sortOrderItems.Count == 0)
        {
            return new SyncPrivilegesHierarchyResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "Debe especificar al menos un cambio de jerarquía u orden."));
        }

        if (reparentItems.Count > SyncPrivilegesHierarchyRequestDto.MaxChangesPerSync ||
            sortOrderItems.Count > SyncPrivilegesHierarchyRequestDto.MaxChangesPerSync)
        {
            return new SyncPrivilegesHierarchyResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, $"No se pueden procesar más de {SyncPrivilegesHierarchyRequestDto.MaxChangesPerSync} cambios en una sola operación."));
        }

        await EnsureInitializedAsync(cancellationToken);
        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            var activeById = _items
                .Where(p => p.IdSystem == effectiveSystemId && string.Equals(p.Status, "A", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(p => p.IdPrivilege);

            var parentMap = activeById.ToDictionary(kv => kv.Key, kv => kv.Value.IdParent > 0 ? kv.Value.IdParent : 0);
            var seenReparentIds = new HashSet<int>();
            var seenSortOrderIds = new HashSet<int>();

            foreach (var reparent in reparentItems)
            {
                if (reparent is null || reparent.IdPrivilege <= 0)
                {
                    return new SyncPrivilegesHierarchyResult(
                        false,
                        StatusCodes.Status400BadRequest,
                        null,
                        new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del privilegio debe ser mayor a 0."));
                }

                if (!activeById.ContainsKey(reparent.IdPrivilege))
                {
                    return new SyncPrivilegesHierarchyResult(
                        false,
                        StatusCodes.Status422UnprocessableEntity,
                        null,
                        new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, $"El privilegio {reparent.IdPrivilege} no existe, está inactivo o no pertenece al sistema seleccionado."));
                }

                if (reparent.NewIdParent < 0 || reparent.NewIdParent == reparent.IdPrivilege)
                {
                    return new SyncPrivilegesHierarchyResult(
                        false,
                        StatusCodes.Status400BadRequest,
                        null,
                        new BackendErrorDto(StatusCodes.Status400BadRequest, "El privilegio padre destino no es válido."));
                }

                if (reparent.NewIdParent > 0 && !activeById.ContainsKey(reparent.NewIdParent))
                {
                    return new SyncPrivilegesHierarchyResult(
                        false,
                        StatusCodes.Status422UnprocessableEntity,
                        null,
                        new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, $"El privilegio padre destino {reparent.NewIdParent} no existe, está inactivo o no pertenece al sistema seleccionado."));
                }

                if (!seenReparentIds.Add(reparent.IdPrivilege))
                {
                    return new SyncPrivilegesHierarchyResult(
                        false,
                        StatusCodes.Status400BadRequest,
                        null,
                        new BackendErrorDto(StatusCodes.Status400BadRequest, "Existen privilegios duplicados en la lista de cambios de jerarquía."));
                }

                parentMap[reparent.IdPrivilege] = reparent.NewIdParent;
            }

            if (reparentItems.Count > 0 && HasHierarchyCycle(parentMap))
            {
                return new SyncPrivilegesHierarchyResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "La reasignación solicitada generaría una jerarquía circular entre privilegios."));
            }

            foreach (var sortChange in sortOrderItems)
            {
                if (sortChange is null || sortChange.IdPrivilege <= 0)
                {
                    return new SyncPrivilegesHierarchyResult(
                        false,
                        StatusCodes.Status400BadRequest,
                        null,
                        new BackendErrorDto(StatusCodes.Status400BadRequest, "El identificador del privilegio debe ser mayor a 0."));
                }

                if (!activeById.ContainsKey(sortChange.IdPrivilege))
                {
                    return new SyncPrivilegesHierarchyResult(
                        false,
                        StatusCodes.Status422UnprocessableEntity,
                        null,
                        new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, $"El privilegio {sortChange.IdPrivilege} no existe, está inactivo o no pertenece al sistema seleccionado."));
                }

                if (!seenSortOrderIds.Add(sortChange.IdPrivilege))
                {
                    return new SyncPrivilegesHierarchyResult(
                        false,
                        StatusCodes.Status400BadRequest,
                        null,
                        new BackendErrorDto(StatusCodes.Status400BadRequest, "Existen privilegios duplicados en la lista de cambios de orden."));
                }

                if (sortChange.NewSortOrder < 0)
                {
                    return new SyncPrivilegesHierarchyResult(
                        false,
                        StatusCodes.Status400BadRequest,
                        null,
                        new BackendErrorDto(StatusCodes.Status400BadRequest, "El orden del privilegio debe ser mayor o igual a 0."));
                }
            }

            var reparentedCount = 0;
            foreach (var reparent in reparentItems)
            {
                activeById[reparent.IdPrivilege].IdParent = reparent.NewIdParent;
                reparentedCount++;
            }

            var reorderedCount = 0;
            foreach (var sortChange in sortOrderItems)
            {
                activeById[sortChange.IdPrivilege].SortOrder = sortChange.NewSortOrder;
                reorderedCount++;
            }

            var orderedSnapshot = _items
                .Where(item => item.IdSystem == effectiveSystemId)
                .OrderBy(item => item.IdParent)
                .ThenBy(item => item.SortOrder)
                .ThenBy(item => item.GroupName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Codename, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.IdPrivilege)
                .Select(CloneItem)
                .ToList();

            var response = new SyncPrivilegesHierarchyResponseDto
            {
                IdSystem = effectiveSystemId,
                Items = orderedSnapshot,
                ReparentedCount = reparentedCount,
                ReorderedCount = reorderedCount
            };

            _logger.LogInformation(
                "Organización de privilegios exitosa en proveedor Mock BFF para sistema {SystemId} (reasignados: {ReparentedCount}, reordenados: {ReorderedCount}).",
                effectiveSystemId,
                reparentedCount,
                reorderedCount);

            return new SyncPrivilegesHierarchyResult(true, StatusCodes.Status200OK, response, null);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    private static bool HasHierarchyCycle(Dictionary<int, int> parentMap)
    {
        foreach (var startId in parentMap.Keys)
        {
            var visited = new HashSet<int> { startId };
            var current = parentMap[startId];
            while (current > 0)
            {
                if (!visited.Add(current))
                {
                    return true;
                }

                if (!parentMap.TryGetValue(current, out var nextParent))
                {
                    break;
                }

                current = nextParent;
            }
        }

        return false;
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

            var rootPrivileges = await _mockDataService.GetRootPrivilegesAsync();
            var visited = new HashSet<int>();
            var queue = new Queue<Privilege>();
            var allPrivileges = new List<Privilege>();

            foreach (var root in rootPrivileges)
            {
                if (visited.Add(root.Id))
                {
                    queue.Enqueue(root);
                }
            }

            while (queue.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var current = queue.Dequeue();
                allPrivileges.Add(current);

                var children = await _mockDataService.GetSubPrivilegesAsync(current.Id);
                foreach (var child in children)
                {
                    if (visited.Add(child.Id))
                    {
                        queue.Enqueue(child);
                    }
                }
            }

            _items.Clear();
            foreach (var p in allPrivileges)
            {
                _items.Add(new PrivilegeAdminItemDto
                {
                    IdPrivilege = p.Id,
                    IdSystem = MockSystemId,
                    IdParent = p.IdParent,
                    Codename = p.Codename,
                    Title = p.Title,
                    GroupName = p.Group ?? string.Empty,
                    Action = p.Action,
                    Icon = p.Icon,
                    Status = "A"
                });
            }

            _nextId = _items.Count > 0 ? _items.Max(x => x.IdPrivilege) + 1 : 1;
            _initialized = true;
        }
        finally
        {
            _syncLock.Release();
        }
    }

    private bool HasCircularHierarchy(int targetPrivilegeId, int candidateParentId)
    {
        var currentId = candidateParentId;
        var visited = new HashSet<int>();

        while (currentId > 0)
        {
            if (currentId == targetPrivilegeId)
            {
                return true;
            }

            if (!visited.Add(currentId))
            {
                break;
            }

            var current = _items.FirstOrDefault(p => p.IdPrivilege == currentId);
            if (current is null)
            {
                break;
            }

            currentId = current.IdParent;
        }

        return false;
    }

    private static PrivilegeAdminItemDto CloneItem(PrivilegeAdminItemDto item)
    {
        return new PrivilegeAdminItemDto
        {
            IdPrivilege = item.IdPrivilege,
            IdSystem = item.IdSystem,
            IdParent = item.IdParent,
            Codename = item.Codename,
            Title = item.Title,
            GroupName = item.GroupName,
            Action = item.Action,
            Icon = item.Icon,
            SortOrder = item.SortOrder,
            Status = item.Status
        };
    }

    private static string? ValidatePrivilegePayload(
        int? idParent,
        string? codename,
        string? groupName,
        string? title,
        string? action,
        string? icon)
    {
        if (idParent.HasValue && idParent.Value < 0)
        {
            return "El privilegio padre debe ser mayor o igual a 0.";
        }

        if (string.IsNullOrWhiteSpace(codename))
        {
            return "El código es obligatorio.";
        }

        if (codename.Trim().Length > MaxCodenameLength)
        {
            return $"El código no puede exceder los {MaxCodenameLength} caracteres.";
        }

        if (string.IsNullOrWhiteSpace(groupName))
        {
            return "El grupo es obligatorio.";
        }

        if (groupName.Trim().Length > MaxGroupNameLength)
        {
            return $"El grupo no puede exceder los {MaxGroupNameLength} caracteres.";
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return "El título es obligatorio.";
        }

        if (title.Trim().Length > MaxTitleLength)
        {
            return $"El título no puede exceder los {MaxTitleLength} caracteres.";
        }

        if (string.IsNullOrWhiteSpace(action))
        {
            return "La ruta de acción es obligatoria.";
        }

        if (action.Trim().Length > MaxActionLength)
        {
            return $"La ruta de acción no puede exceder los {MaxActionLength} caracteres.";
        }

        if (!string.IsNullOrWhiteSpace(icon) && icon.Trim().Length > MaxIconLength)
        {
            return $"El ícono no puede exceder los {MaxIconLength} caracteres.";
        }

        return null;
    }
}
