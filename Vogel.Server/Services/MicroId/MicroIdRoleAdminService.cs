using System.Net;
using Microsoft.Extensions.Options;
using Vogel.Server.Configuration;
using Vogel.Server.Models.MicroId;
using Vogel.Shared.DTOs;

namespace Vogel.Server.Services.MicroId;

/// <summary>
/// Implementación de <see cref="IRoleAdminProviderService"/> contra los endpoints /role/* de MicroID,
/// aplicando ownership check anti-BOLA/IDOR contra <see cref="MicroIdOptions.SystemNumericId"/>.
/// </summary>
public sealed class MicroIdRoleAdminService : IRoleAdminProviderService
{
    private const int MaxCodenameLength = 100;
    private const int MaxNameLength = 150;
    private const int MaxDescriptionLength = 300;
    private const int MaxSearchLength = 150;
    private const int MaxDelDescriptionLength = 500;

    private readonly IMicroIdApiClient _apiClient;
    private readonly MicroIdOptions _options;
    private readonly ILogger<MicroIdRoleAdminService> _logger;

    public MicroIdRoleAdminService(
        IMicroIdApiClient apiClient,
        IOptions<MicroIdOptions> options,
        ILogger<MicroIdRoleAdminService> logger)
    {
        _apiClient = apiClient;
        _options = options.Value;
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

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);
        var normalizedStatus = NormalizeStatusFilter(status);

        var request = new MicroIdListRoleRequest(
            IdSystem: effectiveSystemId,
            Filter: new MicroIdListRoleFilter(
                Status: normalizedStatus,
                Search: trimmedSearch));

        var result = await _apiClient.PostAsync<MicroIdListRoleRequest, MicroIdListRoleResponse>(
            "role/list",
            request,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapListError(result.Code, result.StatusCode);
            _logger.LogWarning(
                "Consulta administrativa de roles en MicroID (/role/list) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                statusCode,
                SanitizeForLog(result.Code));

            return new RoleAdminListResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var items = result.Data.Items
            .Where(r => r.IdSystem == effectiveSystemId)
            .Select(MapToAdminItemDto)
            .ToList();

        var response = new RoleAdminListResponseDto
        {
            SystemCode = effectiveSystemId == _options.SystemNumericId ? _options.SystemId : $"Sistema #{effectiveSystemId}",
            IdSystem = result.Data.IdSystem > 0 ? result.Data.IdSystem : effectiveSystemId,
            Items = items,
            Total = items.Count
        };

        _logger.LogInformation(
            "Consulta administrativa de roles exitosa para sistema '{SystemCode}' ({Count} registros).",
            SanitizeForLog(response.SystemCode),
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

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        var result = await _apiClient.PostAsync<MicroIdGetRoleRequest, MicroIdRoleDetailResponse>(
            "role/get",
            new MicroIdGetRoleRequest(idRole),
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                result.Code,
                result.StatusCode,
                result.Message,
                notFoundOnInactiveMaster: true);

            _logger.LogWarning(
                "Consulta individual de rol {RoleId} en MicroID (/role/get) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idRole,
                statusCode,
                SanitizeForLog(result.Code));

            return new RoleAdminDetailResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        if (result.Data.IdSystem != effectiveSystemId)
        {
            _logger.LogWarning(
                "Anti-BOLA/IDOR en /role/get: el rol {RoleId} pertenece al sistema {ReturnedSystemId} y no al sistema objetivo {TargetSystemId}.",
                idRole,
                result.Data.IdSystem,
                effectiveSystemId);

            return new RoleAdminDetailResult(
                false,
                StatusCodes.Status404NotFound,
                null,
                new BackendErrorDto(StatusCodes.Status404NotFound, "El rol solicitado no existe o se encuentra inactivo."));
        }

        return new RoleAdminDetailResult(
            true,
            StatusCodes.Status200OK,
            MapToAdminItemDto(result.Data),
            null);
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

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        var payload = new MicroIdCreateRoleRequest(
            IdSystem: effectiveSystemId,
            Codename: request.Codename.Trim(),
            Name: request.Name.Trim(),
            Description: string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            IsAdmin: request.IsAdmin);

        var result = await _apiClient.PostAsync<MicroIdCreateRoleRequest, MicroIdCreateRoleResponse>(
            "role/create",
            payload,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                result.Code,
                result.StatusCode,
                result.Message,
                notFoundOnInactiveMaster: false);

            _logger.LogWarning(
                "Creación de rol en MicroID (/role/create) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                statusCode,
                SanitizeForLog(result.Code));

            return new CreateRoleResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var response = new CreateRoleResponseDto
        {
            IdRole = result.Data.IdRole,
            IdSystem = result.Data.IdSystem,
            Status = result.Data.Status,
            DateCreation = result.Data.DateCreation
        };

        _logger.LogInformation(
            "Rol {RoleId} creado exitosamente en MicroID para sistema '{SystemCode}'.",
            response.IdRole,
            SanitizeForLog(_options.SystemId));

        return new CreateRoleResult(true, StatusCodes.Status201Created, response, null);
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

        var ownershipError = await VerifyActiveRoleOwnershipAsync(token, idRole, ResolveEffectiveSystemId(targetSystemId), cancellationToken);
        if (ownershipError is not null)
        {
            return new UpdateRoleResult(
                false,
                ownershipError.Value.StatusCode,
                null,
                ownershipError.Value.Error);
        }

        var payload = new MicroIdUpdateRoleRequest(
            IdRole: idRole,
            Codename: request.Codename.Trim(),
            Name: request.Name.Trim(),
            Description: string.IsNullOrWhiteSpace(request.Description) ? string.Empty : request.Description.Trim(),
            IsAdmin: request.IsAdmin);

        var result = await _apiClient.PostAsync<MicroIdUpdateRoleRequest, MicroIdUpdateRoleResponse>(
            "role/update",
            payload,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                result.Code,
                result.StatusCode,
                result.Message,
                notFoundOnInactiveMaster: false);

            _logger.LogWarning(
                "Actualización de rol {RoleId} en MicroID (/role/update) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idRole,
                statusCode,
                SanitizeForLog(result.Code));

            return new UpdateRoleResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var response = new UpdateRoleResponseDto
        {
            IdRole = result.Data.IdRole,
            Updated = result.Data.Updated,
            DateModification = result.Data.DateModification
        };

        _logger.LogInformation(
            "Rol {RoleId} actualizado exitosamente en MicroID.",
            response.IdRole);

        return new UpdateRoleResult(true, StatusCodes.Status200OK, response, null);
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

        var trimmedDescription = string.IsNullOrWhiteSpace(request?.DelDescription)
            ? null
            : request.DelDescription.Trim();

        if (trimmedDescription is { Length: > MaxDelDescriptionLength })
        {
            return new DeactivateRoleResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, $"El motivo de inactivación no puede exceder los {MaxDelDescriptionLength} caracteres."));
        }

        var ownershipError = await VerifyActiveRoleOwnershipAsync(token, idRole, ResolveEffectiveSystemId(targetSystemId), cancellationToken);
        if (ownershipError is not null)
        {
            return new DeactivateRoleResult(
                false,
                ownershipError.Value.StatusCode,
                null,
                ownershipError.Value.Error);
        }

        var payload = new MicroIdDeleteRoleRequest(
            IdRole: idRole,
            DelDescription: trimmedDescription);

        var result = await _apiClient.PostAsync<MicroIdDeleteRoleRequest, MicroIdDeleteRoleResponse>(
            "role/delete",
            payload,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                result.Code,
                result.StatusCode,
                result.Message,
                notFoundOnInactiveMaster: false);

            _logger.LogWarning(
                "Inactivación de rol {RoleId} en MicroID (/role/delete) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idRole,
                statusCode,
                SanitizeForLog(result.Code));

            return new DeactivateRoleResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var response = new DeactivateRoleResponseDto
        {
            IdRole = result.Data.IdRole,
            Status = result.Data.Status,
            CascadedPrivileges = result.Data.CascadedPrivileges,
            CascadedUsers = result.Data.CascadedUsers
        };

        _logger.LogInformation(
            "Rol {RoleId} inactivado exitosamente en MicroID (privilegios: {CascadedPrivileges}, usuarios: {CascadedUsers}).",
            response.IdRole,
            response.CascadedPrivileges,
            response.CascadedUsers);

        return new DeactivateRoleResult(true, StatusCodes.Status200OK, response, null);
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

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        var ownershipList = await ListRolesAsync(token, status: "I", search: null, cancellationToken, effectiveSystemId);
        if (!ownershipList.Success || ownershipList.Data is null)
        {
            return new ReactivateRoleResult(
                false,
                ownershipList.StatusCode,
                null,
                ownershipList.Error ?? new BackendErrorDto(
                    ownershipList.StatusCode,
                    "No fue posible validar la pertenencia del rol."));
        }

        var belongsToTargetSystem = ownershipList.Data.Items.Any(item =>
            item.IdRole == idRole &&
            item.IdSystem == effectiveSystemId &&
            string.Equals(item.Status, "I", StringComparison.OrdinalIgnoreCase));

        if (!belongsToTargetSystem)
        {
            _logger.LogWarning(
                "Reactivación bloqueada en /role/reactivate: el rol {RoleId} no existe como inactivo en el sistema {TargetSystemId}.",
                idRole,
                effectiveSystemId);

            return new ReactivateRoleResult(
                false,
                StatusCodes.Status422UnprocessableEntity,
                null,
                new BackendErrorDto(
                    StatusCodes.Status422UnprocessableEntity,
                    "El rol solicitado no existe como inactivo en el sistema seleccionado."));
        }

        var payload = new MicroIdReactivateRoleRequest(IdRole: idRole);

        var result = await _apiClient.PostAsync<MicroIdReactivateRoleRequest, MicroIdReactivateRoleResponse>(
            "role/reactivate",
            payload,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                result.Code,
                result.StatusCode,
                result.Message,
                notFoundOnInactiveMaster: false);

            _logger.LogWarning(
                "Reactivación de rol {RoleId} en MicroID (/role/reactivate) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idRole,
                statusCode,
                SanitizeForLog(result.Code));

            return new ReactivateRoleResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var response = new ReactivateRoleResponseDto
        {
            IdRole = result.Data.IdRole,
            Status = result.Data.Status,
            DateModification = result.Data.DateModification
        };

        _logger.LogInformation(
            "Rol {RoleId} reactivado exitosamente en MicroID.",
            response.IdRole);

        return new ReactivateRoleResult(true, StatusCodes.Status200OK, response, null);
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

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        var ownershipFailure = await VerifyActiveRoleOwnershipAsync(token, idRole, effectiveSystemId, cancellationToken);
        if (ownershipFailure is not null)
        {
            return new RolePrivilegesTreeResult(
                false,
                ownershipFailure.Value.StatusCode,
                null,
                ownershipFailure.Value.Error);
        }

        var assignedTask = _apiClient.PostAsync<MicroIdListRolePrivilegesRequest, MicroIdListRolePrivilegesResponse>(
            "role/listpriv",
            new MicroIdListRolePrivilegesRequest(
                IdSystem: effectiveSystemId,
                IdRole: idRole),
            bearerToken: token,
            cancellationToken: cancellationToken);

        var availableTask = _apiClient.PostAsync<MicroIdOpListRolePrivilegesRequest, MicroIdOpListRolePrivilegesResponse>(
            "role/oplistpriv",
            new MicroIdOpListRolePrivilegesRequest(
                IdSystem: effectiveSystemId,
                IdRole: idRole),
            bearerToken: token,
            cancellationToken: cancellationToken);

        await Task.WhenAll(assignedTask, availableTask);

        var assignedResult = await assignedTask;
        if (!assignedResult.IsSuccess || assignedResult.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                assignedResult.Code,
                assignedResult.StatusCode,
                assignedResult.Message,
                notFoundOnInactiveMaster: true);

            _logger.LogWarning(
                "Consulta de privilegios asignados para rol {RoleId} en MicroID (/role/listpriv) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idRole,
                statusCode,
                SanitizeForLog(assignedResult.Code));

            return new RolePrivilegesTreeResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var availableResult = await availableTask;
        if (!availableResult.IsSuccess || availableResult.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                availableResult.Code,
                availableResult.StatusCode,
                availableResult.Message,
                notFoundOnInactiveMaster: true);

            _logger.LogWarning(
                "Consulta de privilegios disponibles para rol {RoleId} en MicroID (/role/oplistpriv) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idRole,
                statusCode,
                SanitizeForLog(availableResult.Code));

            return new RolePrivilegesTreeResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var nodesById = new Dictionary<int, RolePrivilegeNodeDto>();

        foreach (var item in assignedResult.Data.Items.Where(p => string.Equals(p.Status, "A", StringComparison.OrdinalIgnoreCase)))
        {
            nodesById[item.IdPrivilege] = new RolePrivilegeNodeDto
            {
                IdPrivilege = item.IdPrivilege,
                IdSystem = effectiveSystemId,
                IdParent = item.IdParent > 0 ? item.IdParent : 0,
                Codename = item.Codename,
                GroupName = item.GroupName,
                Title = item.Title,
                Action = item.Action,
                Icon = item.Icon,
                SortOrder = item.SortOrder,
                Status = item.Status,
                IsAssigned = true,
                Access = MapAccessToDto(item.Access)
            };
        }

        foreach (var item in availableResult.Data.Items.Where(p =>
                     p.IdSystem == effectiveSystemId &&
                     string.Equals(p.Status, "A", StringComparison.OrdinalIgnoreCase)))
        {
            if (nodesById.ContainsKey(item.IdPrivilege))
            {
                continue;
            }

            nodesById[item.IdPrivilege] = new RolePrivilegeNodeDto
            {
                IdPrivilege = item.IdPrivilege,
                IdSystem = item.IdSystem,
                IdParent = item.IdParent > 0 ? item.IdParent : 0,
                Codename = item.Codename,
                GroupName = item.GroupName,
                Title = item.Title,
                Action = item.Action,
                Icon = item.Icon,
                SortOrder = item.SortOrder,
                Status = item.Status,
                IsAssigned = false,
                Access = PrivilegeAccessDto.None()
            };
        }

        var orderedItems = nodesById.Values
            .OrderBy(n => n.IdParent)
            .ThenBy(n => n.SortOrder)
            .ThenBy(n => n.GroupName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(n => n.Codename, StringComparer.OrdinalIgnoreCase)
            .ThenBy(n => n.IdPrivilege)
            .ToList();

        var response = new RolePrivilegesTreeResponseDto
        {
            IdRole = idRole,
            IdSystem = effectiveSystemId,
            Items = orderedItems
        };

        return new RolePrivilegesTreeResult(true, StatusCodes.Status200OK, response, null);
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

        var addItems = request.AddPrivileges ?? new List<RolePrivilegeMutationItemDto>();
        var updateItems = request.UpdatePrivileges ?? new List<RolePrivilegeMutationItemDto>();
        var removeIds = (request.RemovePrivilegeIds ?? new List<int>()).Distinct().ToList();
        var reparentItems = request.ReparentChanges ?? new List<PrivilegeReparentItemDto>();
        var sortOrderItems = request.SortOrderChanges ?? new List<PrivilegeSortOrderItemDto>();

        if (addItems.Count == 0 &&
            updateItems.Count == 0 &&
            removeIds.Count == 0 &&
            reparentItems.Count == 0 &&
            sortOrderItems.Count == 0)
        {
            return new SyncRolePrivilegesResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "Debe especificar al menos un cambio sobre privilegios, jerarquía u orden."));
        }

        if (addItems.Count + updateItems.Count + removeIds.Count > SyncRolePrivilegesRequestDto.MaxPrivilegesPerSync ||
            reparentItems.Count > SyncRolePrivilegesRequestDto.MaxPrivilegesPerSync ||
            sortOrderItems.Count > SyncRolePrivilegesRequestDto.MaxPrivilegesPerSync)
        {
            return new SyncRolePrivilegesResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, $"No se pueden procesar más de {SyncRolePrivilegesRequestDto.MaxPrivilegesPerSync} privilegios por operación."));
        }

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        var ownershipFailure = await VerifyActiveRoleOwnershipAsync(token, idRole, effectiveSystemId, cancellationToken);
        if (ownershipFailure is not null)
        {
            return new SyncRolePrivilegesResult(
                false,
                ownershipFailure.Value.StatusCode,
                null,
                ownershipFailure.Value.Error);
        }

        var reparentedCount = 0;
        var reorderedCount = 0;
        if (reparentItems.Count > 0 || sortOrderItems.Count > 0)
        {
            var currentTreeResult = await GetRolePrivilegesTreeAsync(token, idRole, cancellationToken, effectiveSystemId);
            if (!currentTreeResult.Success || currentTreeResult.Data is null)
            {
                return new SyncRolePrivilegesResult(
                    false,
                    currentTreeResult.StatusCode,
                    null,
                    currentTreeResult.Error ?? new BackendErrorDto(currentTreeResult.StatusCode, "No fue posible validar la jerarquía actual de privilegios."));
            }

            var parentMap = currentTreeResult.Data.Items.ToDictionary(i => i.IdPrivilege, i => i.IdParent);
            var reparentMap = new Dictionary<int, int>();
            var sortOrderMap = new Dictionary<int, int>();
            var updateOrderIds = new List<int>();

            foreach (var reparent in reparentItems)
            {
                if (!parentMap.ContainsKey(reparent.IdPrivilege))
                {
                    return new SyncRolePrivilegesResult(
                        false,
                        StatusCodes.Status422UnprocessableEntity,
                        null,
                        new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, $"El privilegio {reparent.IdPrivilege} no existe, está inactivo o no pertenece al sistema del rol."));
                }

                if (reparent.NewIdParent < 0 || reparent.NewIdParent == reparent.IdPrivilege)
                {
                    return new SyncRolePrivilegesResult(
                        false,
                        StatusCodes.Status400BadRequest,
                        null,
                        new BackendErrorDto(StatusCodes.Status400BadRequest, "El privilegio padre destino no es válido."));
                }

                if (reparent.NewIdParent > 0 && !parentMap.ContainsKey(reparent.NewIdParent))
                {
                    return new SyncRolePrivilegesResult(
                        false,
                        StatusCodes.Status422UnprocessableEntity,
                        null,
                        new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, $"El privilegio padre destino {reparent.NewIdParent} no existe, está inactivo o no pertenece al sistema del rol."));
                }

                parentMap[reparent.IdPrivilege] = reparent.NewIdParent;
                if (reparentMap.TryAdd(reparent.IdPrivilege, reparent.NewIdParent))
                {
                    updateOrderIds.Add(reparent.IdPrivilege);
                }
            }

            if (reparentItems.Count > 0 && HasHierarchyCycle(parentMap))
            {
                return new SyncRolePrivilegesResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "La reasignación solicitada generaría una jerarquía circular entre privilegios."));
            }

            foreach (var sortChange in sortOrderItems)
            {
                if (!parentMap.ContainsKey(sortChange.IdPrivilege))
                {
                    return new SyncRolePrivilegesResult(
                        false,
                        StatusCodes.Status422UnprocessableEntity,
                        null,
                        new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, $"El privilegio {sortChange.IdPrivilege} no existe, está inactivo o no pertenece al sistema del rol."));
                }

                if (sortChange.NewSortOrder < 0)
                {
                    return new SyncRolePrivilegesResult(
                        false,
                        StatusCodes.Status400BadRequest,
                        null,
                        new BackendErrorDto(StatusCodes.Status400BadRequest, "El orden del privilegio (sort_order) debe ser mayor o igual a 0."));
                }

                if (sortOrderMap.TryAdd(sortChange.IdPrivilege, sortChange.NewSortOrder) && !reparentMap.ContainsKey(sortChange.IdPrivilege))
                {
                    updateOrderIds.Add(sortChange.IdPrivilege);
                }
            }

            foreach (var privId in updateOrderIds)
            {
                int? newIdParent = reparentMap.TryGetValue(privId, out var p) ? p : null;
                int? newSortOrder = sortOrderMap.TryGetValue(privId, out var s) ? s : null;

                var privUpdateResult = await _apiClient.PostAsync<MicroIdUpdatePrivilegeRequest, MicroIdUpdatePrivilegeResponse>(
                    "priv/update",
                    new MicroIdUpdatePrivilegeRequest(
                        IdPrivilege: privId,
                        IdParent: newIdParent,
                        SortOrder: newSortOrder),
                    bearerToken: token,
                    cancellationToken: cancellationToken);

                if (!privUpdateResult.IsSuccess || privUpdateResult.Data is null)
                {
                    var (statusCode, errorMessage) = MapOperationError(
                        privUpdateResult.Code,
                        privUpdateResult.StatusCode,
                        privUpdateResult.Message,
                        notFoundOnInactiveMaster: false);

                    _logger.LogWarning(
                        "Actualización de jerarquía/orden para privilegio {PrivilegeId} (/priv/update) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                        privId,
                        statusCode,
                        SanitizeForLog(privUpdateResult.Code));

                    return new SyncRolePrivilegesResult(
                        false,
                        statusCode,
                        null,
                        new BackendErrorDto(statusCode, errorMessage));
                }

                if (newIdParent.HasValue) reparentedCount++;
                if (newSortOrder.HasValue) reorderedCount++;
            }
        }

        var removedCount = 0;
        if (removeIds.Count > 0)
        {
            var removeResult = await _apiClient.PostAsync<MicroIdRemovePrivilegeFromRoleRequest, MicroIdRemovePrivilegeFromRoleResponse>(
                "role/remove",
                new MicroIdRemovePrivilegeFromRoleRequest(
                    IdRole: idRole,
                    IdPrivileges: removeIds),
                bearerToken: token,
                cancellationToken: cancellationToken);

            if (!removeResult.IsSuccess || removeResult.Data is null)
            {
                var (statusCode, errorMessage) = MapOperationError(
                    removeResult.Code,
                    removeResult.StatusCode,
                    removeResult.Message,
                    notFoundOnInactiveMaster: false);

                _logger.LogWarning(
                    "Desasociación de privilegios del rol {RoleId} (/role/remove) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                    idRole,
                    statusCode,
                    SanitizeForLog(removeResult.Code));

                return new SyncRolePrivilegesResult(
                    false,
                    statusCode,
                    null,
                    new BackendErrorDto(statusCode, errorMessage));
            }

            removedCount = removeResult.Data.RemovedPrivileges?.Count ?? 0;
        }

        var addedCount = 0;
        if (addItems.Count > 0)
        {
            var addPayload = addItems
                .Select(i => new MicroIdRolePrivilegeMutationItem(
                    IdPrivilege: i.IdPrivilege,
                    Access: MapAccessToMicroId(i.Access)))
                .ToList();

            var addResult = await _apiClient.PostAsync<MicroIdAddPrivilegeToRoleRequest, MicroIdAddPrivilegeToRoleResponse>(
                "role/add",
                new MicroIdAddPrivilegeToRoleRequest(
                    IdRole: idRole,
                    Privileges: addPayload),
                bearerToken: token,
                cancellationToken: cancellationToken);

            if (!addResult.IsSuccess || addResult.Data is null)
            {
                var (statusCode, errorMessage) = MapOperationError(
                    addResult.Code,
                    addResult.StatusCode,
                    addResult.Message,
                    notFoundOnInactiveMaster: false);

                _logger.LogWarning(
                    "Asociación de privilegios al rol {RoleId} (/role/add) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                    idRole,
                    statusCode,
                    SanitizeForLog(addResult.Code));

                return new SyncRolePrivilegesResult(
                    false,
                    statusCode,
                    null,
                    new BackendErrorDto(statusCode, errorMessage));
            }

            addedCount = addResult.Data.ProcessedPrivileges?.Count ?? 0;
        }

        var updatedCount = 0;
        if (updateItems.Count > 0)
        {
            var updatePayload = updateItems
                .Select(i => new MicroIdRolePrivilegeMutationItem(
                    IdPrivilege: i.IdPrivilege,
                    Access: MapAccessToMicroId(i.Access)))
                .ToList();

            var updateResult = await _apiClient.PostAsync<MicroIdUpdatePrivilegeOfRoleRequest, MicroIdUpdatePrivilegeOfRoleResponse>(
                "role/updatepriv",
                new MicroIdUpdatePrivilegeOfRoleRequest(
                    IdSystem: effectiveSystemId,
                    IdRole: idRole,
                    Privileges: updatePayload),
                bearerToken: token,
                cancellationToken: cancellationToken);

            if (!updateResult.IsSuccess || updateResult.Data is null)
            {
                var (statusCode, errorMessage) = MapOperationError(
                    updateResult.Code,
                    updateResult.StatusCode,
                    updateResult.Message,
                    notFoundOnInactiveMaster: false);

                _logger.LogWarning(
                    "Actualización de permisos granulares del rol {RoleId} (/role/updatepriv) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                    idRole,
                    statusCode,
                    SanitizeForLog(updateResult.Code));

                return new SyncRolePrivilegesResult(
                    false,
                    statusCode,
                    null,
                    new BackendErrorDto(statusCode, errorMessage));
            }

            updatedCount = updateResult.Data.TotalUpdated;
        }

        var refreshedTreeResult = await GetRolePrivilegesTreeAsync(token, idRole, cancellationToken, effectiveSystemId);
        if (!refreshedTreeResult.Success || refreshedTreeResult.Data is null)
        {
            return new SyncRolePrivilegesResult(
                false,
                refreshedTreeResult.StatusCode,
                null,
                refreshedTreeResult.Error ?? new BackendErrorDto(
                    refreshedTreeResult.StatusCode,
                    "Los cambios fueron aplicados, pero no fue posible recargar el árbol de privilegios del rol."));
        }

        var response = new SyncRolePrivilegesResponseDto
        {
            IdRole = idRole,
            IdSystem = effectiveSystemId,
            Items = refreshedTreeResult.Data.Items,
            AddedCount = addedCount,
            UpdatedCount = updatedCount,
            RemovedCount = removedCount,
            ReparentedCount = reparentedCount,
            ReorderedCount = reorderedCount
        };

        _logger.LogInformation(
            "Sincronización de privilegios exitosa para rol {RoleId} en sistema {SystemId} (agregados: {AddedCount}, actualizados: {UpdatedCount}, removidos: {RemovedCount}, reasignados: {ReparentedCount}, reordenados: {ReorderedCount}).",
            idRole,
            effectiveSystemId,
            addedCount,
            updatedCount,
            removedCount,
            reparentedCount,
            reorderedCount);

        return new SyncRolePrivilegesResult(true, StatusCodes.Status200OK, response, null);
    }

    private static PrivilegeAccessDto MapAccessToDto(MicroIdPrivilegeAccess? access)
    {
        return access is null
            ? PrivilegeAccessDto.None()
            : new PrivilegeAccessDto
            {
                Read = access.Read,
                Create = access.Create,
                Modify = access.Modify,
                Delete = access.Delete,
                Validate = access.Validate,
                Execute = access.Execute,
                Approve = access.Approve
            };
    }

    private static MicroIdPrivilegeAccess MapAccessToMicroId(PrivilegeAccessDto? access)
    {
        return access is null
            ? new MicroIdPrivilegeAccess()
            : new MicroIdPrivilegeAccess(
                Create: access.Create,
                Modify: access.Modify,
                Read: access.Read,
                Delete: access.Delete,
                Validate: access.Validate,
                Execute: access.Execute,
                Approve: access.Approve);
    }

    private static bool HasHierarchyCycle(IReadOnlyDictionary<int, int> parentMap)
    {
        foreach (var nodeId in parentMap.Keys)
        {
            var visited = new HashSet<int> { nodeId };
            var current = parentMap[nodeId];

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

    private async Task<(int StatusCode, BackendErrorDto Error)?> VerifyActiveRoleOwnershipAsync(
        string token,
        int idRole,
        int effectiveSystemId,
        CancellationToken cancellationToken)
    {
        var getResult = await _apiClient.PostAsync<MicroIdGetRoleRequest, MicroIdRoleDetailResponse>(
            "role/get",
            new MicroIdGetRoleRequest(idRole),
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!getResult.IsSuccess || getResult.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                getResult.Code,
                getResult.StatusCode,
                getResult.Message,
                notFoundOnInactiveMaster: false);

            return (statusCode, new BackendErrorDto(statusCode, errorMessage));
        }

        if (getResult.Data.IdSystem != effectiveSystemId)
        {
            _logger.LogWarning(
                "Anti-BOLA/IDOR bloqueado sobre rol {RoleId}: pertenece al sistema {ReturnedSystemId} y no al sistema objetivo {TargetSystemId}.",
                idRole,
                getResult.Data.IdSystem,
                effectiveSystemId);

            return (
                StatusCodes.Status404NotFound,
                new BackendErrorDto(StatusCodes.Status404NotFound, "El rol solicitado no existe o no pertenece al sistema seleccionado."));
        }

        return null;
    }

    private int ResolveEffectiveSystemId(int? targetSystemId) =>
        targetSystemId is > 0 ? targetSystemId.Value : _options.SystemNumericId;

    private static RoleAdminItemDto MapToAdminItemDto(MicroIdRoleDetailResponse item)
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

    private static string? NormalizeStatusFilter(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return null;
        }

        var trimmed = status.Trim().ToUpperInvariant();
        return trimmed is "A" or "I" ? trimmed : null;
    }

    private static (int StatusCode, string Message) MapListError(string code, HttpStatusCode httpStatus)
    {
        return code switch
        {
            MicroIdResponseCodes.AuthFailed =>
                (StatusCodes.Status401Unauthorized, "Sesión inválida o expirada."),
            MicroIdResponseCodes.InactiveMaster or MicroIdResponseCodes.SystemMismatch or MicroIdResponseCodes.EmptyEffectiveList =>
                (StatusCodes.Status403Forbidden, "Acceso denegado a los roles del sistema."),
            MicroIdResponseCodes.IdpCommunication or MicroIdResponseCodes.InternalServer =>
                (StatusCodes.Status502BadGateway, "Error de comunicación con el servicio de identidad."),
            _ => ((int)httpStatus >= 400 && (int)httpStatus < 500
                ? (int)httpStatus
                : StatusCodes.Status502BadGateway,
                "Error al consultar los roles del sistema.")
        };
    }

    private static (int StatusCode, string Message) MapOperationError(
        string code,
        HttpStatusCode httpStatus,
        string rawMessage,
        bool notFoundOnInactiveMaster)
    {
        var isDuplicateCodename = !string.IsNullOrWhiteSpace(rawMessage) &&
                                  rawMessage.Contains("codename", StringComparison.OrdinalIgnoreCase);

        if (isDuplicateCodename)
        {
            return (StatusCodes.Status422UnprocessableEntity, "Ya existe un rol activo con el código especificado en el sistema.");
        }

        return code switch
        {
            MicroIdResponseCodes.AuthFailed =>
                (StatusCodes.Status401Unauthorized, "Sesión inválida o expirada."),
            MicroIdResponseCodes.InvalidPayload =>
                (StatusCodes.Status400BadRequest, "Los datos enviados para el rol no son válidos."),
            MicroIdResponseCodes.InactiveMaster =>
                (notFoundOnInactiveMaster ? StatusCodes.Status404NotFound : StatusCodes.Status422UnprocessableEntity,
                    "El rol solicitado no existe o se encuentra inactivo."),
            MicroIdResponseCodes.SystemMismatch =>
                (StatusCodes.Status422UnprocessableEntity, "El rol no cumple las reglas de unicidad o pertenencia al sistema configurado."),
            MicroIdResponseCodes.IdpCommunication or MicroIdResponseCodes.InternalServer =>
                (StatusCodes.Status502BadGateway, "Error de comunicación con el servicio de identidad."),
            _ => ((int)httpStatus >= 400 && (int)httpStatus < 500
                ? (int)httpStatus
                : StatusCodes.Status502BadGateway,
                "No fue posible completar la operación sobre el rol.")
        };
    }

    private static string SanitizeForLog(string? value)
    {
        return string.IsNullOrEmpty(value)
            ? string.Empty
            : value.Replace("\r", string.Empty, StringComparison.Ordinal)
                   .Replace("\n", string.Empty, StringComparison.Ordinal);
    }
}
