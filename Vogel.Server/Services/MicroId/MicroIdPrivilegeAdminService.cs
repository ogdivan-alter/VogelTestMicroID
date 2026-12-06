using System.Net;
using Microsoft.Extensions.Options;
using Vogel.Server.Configuration;
using Vogel.Server.Models.MicroId;
using Vogel.Shared.DTOs;

namespace Vogel.Server.Services.MicroId;

/// <summary>
/// Implementación de <see cref="IPrivilegeAdminProviderService"/> contra los endpoints /priv/* de MicroID.
/// </summary>
public sealed class MicroIdPrivilegeAdminService : IPrivilegeAdminProviderService
{
    private const int MaxCodenameLength = 100;
    private const int MaxGroupNameLength = 100;
    private const int MaxTitleLength = 150;
    private const int MaxActionLength = 250;
    private const int MaxIconLength = 100;
    private const int MaxDelDescriptionLength = 500;

    private readonly IMicroIdApiClient _apiClient;
    private readonly MicroIdOptions _options;
    private readonly ILogger<MicroIdPrivilegeAdminService> _logger;

    public MicroIdPrivilegeAdminService(
        IMicroIdApiClient apiClient,
        IOptions<MicroIdOptions> options,
        ILogger<MicroIdPrivilegeAdminService> logger)
    {
        _apiClient = apiClient;
        _options = options.Value;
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

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);
        var normalizedStatus = NormalizeStatusFilter(status);

        var request = new MicroIdListPrivilegeRequest(
            IdSystem: effectiveSystemId,
            Filter: new MicroIdListPrivilegeFilter(
                Status: normalizedStatus,
                GroupName: null,
                Search: null));

        var result = await _apiClient.PostAsync<MicroIdListPrivilegeRequest, MicroIdListPrivilegeResponse>(
            "priv/list",
            request,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapListError(result.Code, result.StatusCode, result.Message);
            _logger.LogWarning(
                "Consulta administrativa de privilegios en MicroID (/priv/list) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                statusCode,
                SanitizeForLog(result.Code));

            return new PrivilegeAdminListResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var items = result.Data.Items
            .Select(MapToAdminItemDto)
            .OrderBy(p => p.IdParent)
            .ThenBy(p => p.SortOrder)
            .ThenBy(p => p.GroupName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Codename, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.IdPrivilege)
            .ToList();

        var response = new PrivilegeAdminListResponseDto
        {
            SystemCode = effectiveSystemId == _options.SystemNumericId ? _options.SystemId : $"Sistema #{effectiveSystemId}",
            IdSystem = result.Data.IdSystem > 0 ? result.Data.IdSystem : effectiveSystemId,
            Items = items,
            Total = result.Data.Total >= items.Count ? result.Data.Total : items.Count
        };

        _logger.LogInformation(
            "Consulta administrativa de privilegios exitosa para sistema '{SystemCode}' ({Count} registros).",
            SanitizeForLog(response.SystemCode),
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

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        var result = await _apiClient.PostAsync<MicroIdGetPrivilegeRequest, MicroIdPrivilegeDetailResponse>(
            "priv/get",
            new MicroIdGetPrivilegeRequest(idPrivilege),
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                result.Code,
                result.StatusCode,
                notFoundOnInactiveMaster: true);

            _logger.LogWarning(
                "Consulta individual de privilegio {PrivilegeId} en MicroID (/priv/get) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idPrivilege,
                statusCode,
                SanitizeForLog(result.Code));

            return new PrivilegeAdminDetailResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        if (result.Data.IdSystem != effectiveSystemId)
        {
            _logger.LogWarning(
                "Acceso bloqueado en /priv/get: el privilegio {PrivilegeId} pertenece al sistema {ReturnedSystemId} y no al sistema objetivo {TargetSystemId}.",
                idPrivilege,
                result.Data.IdSystem,
                effectiveSystemId);

            return new PrivilegeAdminDetailResult(
                false,
                StatusCodes.Status403Forbidden,
                null,
                new BackendErrorDto(StatusCodes.Status403Forbidden, "El privilegio solicitado no pertenece al sistema seleccionado."));
        }

        return new PrivilegeAdminDetailResult(
            true,
            StatusCodes.Status200OK,
            MapToAdminItemDto(result.Data),
            null);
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

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        var payload = new MicroIdCreatePrivilegeRequest(
            IdSystem: effectiveSystemId,
            IdParent: request.IdParent.HasValue && request.IdParent.Value > 0 ? request.IdParent.Value : 0,
            Codename: request.Codename.Trim(),
            GroupName: request.GroupName.Trim(),
            Title: request.Title.Trim(),
            Action: request.Action.Trim(),
            Icon: string.IsNullOrWhiteSpace(request.Icon) ? null : request.Icon.Trim());

        var result = await _apiClient.PostAsync<MicroIdCreatePrivilegeRequest, MicroIdCreatePrivilegeResponse>(
            "priv/create",
            payload,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                result.Code,
                result.StatusCode,
                notFoundOnInactiveMaster: false);

            _logger.LogWarning(
                "Creación de privilegio en MicroID (/priv/create) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                statusCode,
                SanitizeForLog(result.Code));

            return new CreatePrivilegeResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var response = new CreatePrivilegeResponseDto
        {
            IdPrivilege = result.Data.IdPrivilege,
            IdSystem = result.Data.IdSystem,
            Status = result.Data.Status,
            DateCreation = result.Data.DateCreation
        };

        _logger.LogInformation(
            "Privilegio {PrivilegeId} creado exitosamente en MicroID para sistema '{SystemCode}'.",
            response.IdPrivilege,
            SanitizeForLog(_options.SystemId));

        return new CreatePrivilegeResult(true, StatusCodes.Status201Created, response, null);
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

        var ownershipCheck = await GetPrivilegeAsync(token, idPrivilege, cancellationToken, targetSystemId);
        if (!ownershipCheck.Success)
        {
            var ownershipStatus = ownershipCheck.StatusCode == StatusCodes.Status404NotFound
                ? StatusCodes.Status422UnprocessableEntity
                : ownershipCheck.StatusCode;
            var ownershipMessage = ownershipCheck.StatusCode == StatusCodes.Status404NotFound
                ? "El privilegio o la referencia solicitada no existe o se encuentra inactivo."
                : ownershipCheck.Error?.Message ?? "No fue posible validar la pertenencia del privilegio.";

            return new UpdatePrivilegeResult(
                false,
                ownershipStatus,
                null,
                new BackendErrorDto(ownershipStatus, ownershipMessage));
        }

        var payload = new MicroIdUpdatePrivilegeRequest(
            IdPrivilege: idPrivilege,
            IdParent: request.IdParent.HasValue && request.IdParent.Value > 0 ? request.IdParent.Value : 0,
            Codename: request.Codename.Trim(),
            GroupName: request.GroupName.Trim(),
            Title: request.Title.Trim(),
            Action: request.Action.Trim(),
            Icon: string.IsNullOrWhiteSpace(request.Icon) ? string.Empty : request.Icon.Trim());

        var result = await _apiClient.PostAsync<MicroIdUpdatePrivilegeRequest, MicroIdUpdatePrivilegeResponse>(
            "priv/update",
            payload,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                result.Code,
                result.StatusCode,
                notFoundOnInactiveMaster: false);

            _logger.LogWarning(
                "Actualización de privilegio {PrivilegeId} en MicroID (/priv/update) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idPrivilege,
                statusCode,
                SanitizeForLog(result.Code));

            return new UpdatePrivilegeResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var response = new UpdatePrivilegeResponseDto
        {
            IdPrivilege = result.Data.IdPrivilege,
            Updated = result.Data.Updated,
            DateModification = result.Data.DateModification
        };

        _logger.LogInformation(
            "Privilegio {PrivilegeId} actualizado exitosamente en MicroID.",
            response.IdPrivilege);

        return new UpdatePrivilegeResult(true, StatusCodes.Status200OK, response, null);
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

        var trimmedDescription = string.IsNullOrWhiteSpace(request?.DelDescription)
            ? null
            : request.DelDescription.Trim();

        if (trimmedDescription is { Length: > MaxDelDescriptionLength })
        {
            return new DeactivatePrivilegeResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, $"El motivo de inactivación no puede exceder los {MaxDelDescriptionLength} caracteres."));
        }

        var ownershipCheck = await GetPrivilegeAsync(token, idPrivilege, cancellationToken, targetSystemId);
        if (!ownershipCheck.Success)
        {
            var ownershipStatus = ownershipCheck.StatusCode == StatusCodes.Status404NotFound
                ? StatusCodes.Status422UnprocessableEntity
                : ownershipCheck.StatusCode;
            var ownershipMessage = ownershipCheck.StatusCode == StatusCodes.Status404NotFound
                ? "El privilegio o la referencia solicitada no existe o se encuentra inactivo."
                : ownershipCheck.Error?.Message ?? "No fue posible validar la pertenencia del privilegio.";

            return new DeactivatePrivilegeResult(
                false,
                ownershipStatus,
                null,
                new BackendErrorDto(ownershipStatus, ownershipMessage));
        }

        var payload = new MicroIdDeletePrivilegeRequest(
            IdPrivilege: idPrivilege,
            DelDescription: trimmedDescription);

        var result = await _apiClient.PostAsync<MicroIdDeletePrivilegeRequest, MicroIdDeletePrivilegeResponse>(
            "priv/delete",
            payload,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                result.Code,
                result.StatusCode,
                notFoundOnInactiveMaster: false);

            _logger.LogWarning(
                "Inactivación de privilegio {PrivilegeId} en MicroID (/priv/delete) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idPrivilege,
                statusCode,
                SanitizeForLog(result.Code));

            return new DeactivatePrivilegeResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var response = new DeactivatePrivilegeResponseDto
        {
            IdPrivilege = result.Data.IdPrivilege,
            Status = result.Data.Status,
            CascadedRolePrivileges = result.Data.CascadedRolePrivileges
        };

        _logger.LogInformation(
            "Privilegio {PrivilegeId} inactivado exitosamente en MicroID (asignaciones trasladadas: {Cascaded}).",
            response.IdPrivilege,
            response.CascadedRolePrivileges);

        return new DeactivatePrivilegeResult(true, StatusCodes.Status200OK, response, null);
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

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        var ownershipList = await ListPrivilegesAsync(token, status: "I", cancellationToken, effectiveSystemId);
        if (!ownershipList.Success || ownershipList.Data is null)
        {
            return new ReactivatePrivilegeResult(
                false,
                ownershipList.StatusCode,
                null,
                ownershipList.Error ?? new BackendErrorDto(
                    ownershipList.StatusCode,
                    "No fue posible validar la pertenencia del privilegio."));
        }

        var belongsToTargetSystem = ownershipList.Data.Items.Any(item =>
            item.IdPrivilege == idPrivilege &&
            item.IdSystem == effectiveSystemId &&
            string.Equals(item.Status, "I", StringComparison.OrdinalIgnoreCase));

        if (!belongsToTargetSystem)
        {
            _logger.LogWarning(
                "Reactivación bloqueada en /priv/reactivate: el privilegio {PrivilegeId} no existe como inactivo en el sistema {TargetSystemId}.",
                idPrivilege,
                effectiveSystemId);

            return new ReactivatePrivilegeResult(
                false,
                StatusCodes.Status422UnprocessableEntity,
                null,
                new BackendErrorDto(
                    StatusCodes.Status422UnprocessableEntity,
                    "El privilegio solicitado no existe como inactivo en el sistema seleccionado."));
        }

        var payload = new MicroIdReactivatePrivilegeRequest(IdPrivilege: idPrivilege);

        var result = await _apiClient.PostAsync<MicroIdReactivatePrivilegeRequest, MicroIdReactivatePrivilegeResponse>(
            "priv/reactivate",
            payload,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                result.Code,
                result.StatusCode,
                notFoundOnInactiveMaster: false);

            _logger.LogWarning(
                "Reactivación de privilegio {PrivilegeId} en MicroID (/priv/reactivate) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idPrivilege,
                statusCode,
                SanitizeForLog(result.Code));

            return new ReactivatePrivilegeResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var response = new ReactivatePrivilegeResponseDto
        {
            IdPrivilege = result.Data.IdPrivilege,
            Status = result.Data.Status,
            DateModification = result.Data.DateModification
        };

        _logger.LogInformation(
            "Privilegio {PrivilegeId} reactivado exitosamente en MicroID.",
            response.IdPrivilege);

        return new ReactivatePrivilegeResult(true, StatusCodes.Status200OK, response, null);
    }

    private int ResolveEffectiveSystemId(int? targetSystemId) =>
        targetSystemId is > 0 ? targetSystemId.Value : _options.SystemNumericId;

    private static PrivilegeAdminItemDto MapToAdminItemDto(MicroIdPrivilegeDetailResponse item)
    {
        return new PrivilegeAdminItemDto
        {
            IdPrivilege = item.IdPrivilege,
            IdSystem = item.IdSystem,
            IdParent = item.IdParent,
            Codename = item.Codename,
            Title = item.Title,
            GroupName = item.GroupName ?? string.Empty,
            Action = item.Action,
            Icon = item.Icon,
            SortOrder = item.SortOrder,
            Status = item.Status
        };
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

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);
        var currentListResult = await ListPrivilegesAsync(token, status: null, cancellationToken, effectiveSystemId);
        if (!currentListResult.Success || currentListResult.Data is null)
        {
            return new SyncPrivilegesHierarchyResult(
                false,
                currentListResult.StatusCode,
                null,
                currentListResult.Error ?? new BackendErrorDto(currentListResult.StatusCode, "No fue posible validar la jerarquía actual de privilegios."));
        }

        var activeParentMap = currentListResult.Data.Items
            .Where(i => i.IdSystem == effectiveSystemId &&
                        string.Equals(i.Status, "A", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(i => i.IdPrivilege, i => i.IdParent > 0 ? i.IdParent : 0);

        var reparentMap = new Dictionary<int, int>();
        var sortOrderMap = new Dictionary<int, int>();
        var updateOrderIds = new List<int>();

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

            if (!activeParentMap.ContainsKey(reparent.IdPrivilege))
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

            if (reparent.NewIdParent > 0 && !activeParentMap.ContainsKey(reparent.NewIdParent))
            {
                return new SyncPrivilegesHierarchyResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, $"El privilegio padre destino {reparent.NewIdParent} no existe, está inactivo o no pertenece al sistema seleccionado."));
            }

            if (!reparentMap.TryAdd(reparent.IdPrivilege, reparent.NewIdParent))
            {
                return new SyncPrivilegesHierarchyResult(
                    false,
                    StatusCodes.Status400BadRequest,
                    null,
                    new BackendErrorDto(StatusCodes.Status400BadRequest, "Existen privilegios duplicados en la lista de cambios de jerarquía."));
            }

            activeParentMap[reparent.IdPrivilege] = reparent.NewIdParent;
            updateOrderIds.Add(reparent.IdPrivilege);
        }

        if (reparentItems.Count > 0 && HasHierarchyCycle(activeParentMap))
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

            if (!activeParentMap.ContainsKey(sortChange.IdPrivilege))
            {
                return new SyncPrivilegesHierarchyResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, $"El privilegio {sortChange.IdPrivilege} no existe, está inactivo o no pertenece al sistema seleccionado."));
            }

            if (sortChange.NewSortOrder < 0)
            {
                return new SyncPrivilegesHierarchyResult(
                    false,
                    StatusCodes.Status400BadRequest,
                    null,
                    new BackendErrorDto(StatusCodes.Status400BadRequest, "El orden del privilegio debe ser mayor o igual a 0."));
            }

            if (!sortOrderMap.TryAdd(sortChange.IdPrivilege, sortChange.NewSortOrder))
            {
                return new SyncPrivilegesHierarchyResult(
                    false,
                    StatusCodes.Status400BadRequest,
                    null,
                    new BackendErrorDto(StatusCodes.Status400BadRequest, "Existen privilegios duplicados en la lista de cambios de orden."));
            }

            if (!reparentMap.ContainsKey(sortChange.IdPrivilege))
            {
                updateOrderIds.Add(sortChange.IdPrivilege);
            }
        }

        var reparentedCount = 0;
        var reorderedCount = 0;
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
                    notFoundOnInactiveMaster: false);

                _logger.LogWarning(
                    "Actualización de jerarquía/orden para privilegio {PrivilegeId} (/priv/update) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                    privId,
                    statusCode,
                    SanitizeForLog(privUpdateResult.Code));

                return new SyncPrivilegesHierarchyResult(
                    false,
                    statusCode,
                    null,
                    new BackendErrorDto(statusCode, errorMessage));
            }

            if (newIdParent.HasValue) reparentedCount++;
            if (newSortOrder.HasValue) reorderedCount++;
        }

        var refreshedList = await ListPrivilegesAsync(token, status: null, cancellationToken, effectiveSystemId);
        if (!refreshedList.Success || refreshedList.Data is null)
        {
            return new SyncPrivilegesHierarchyResult(
                false,
                refreshedList.StatusCode,
                null,
                refreshedList.Error ?? new BackendErrorDto(refreshedList.StatusCode, "Los cambios fueron aplicados, pero no fue posible recargar los privilegios."));
        }

        var response = new SyncPrivilegesHierarchyResponseDto
        {
            IdSystem = effectiveSystemId,
            Items = refreshedList.Data.Items,
            ReparentedCount = reparentedCount,
            ReorderedCount = reorderedCount
        };

        _logger.LogInformation(
            "Organización de privilegios exitosa en sistema {SystemId} (reasignados: {ReparentedCount}, reordenados: {ReorderedCount}).",
            effectiveSystemId,
            reparentedCount,
            reorderedCount);

        return new SyncPrivilegesHierarchyResult(true, StatusCodes.Status200OK, response, null);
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

    private static string? NormalizeStatusFilter(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return null;
        }

        var trimmed = status.Trim().ToUpperInvariant();
        return trimmed is "A" or "I" ? trimmed : null;
    }

    private static (int StatusCode, string Message) MapListError(
        string code,
        HttpStatusCode httpStatus,
        string rawMessage)
    {
        _ = rawMessage;
        return code switch
        {
            MicroIdResponseCodes.AuthFailed =>
                (StatusCodes.Status401Unauthorized, "Sesión inválida o expirada."),
            MicroIdResponseCodes.InactiveMaster or MicroIdResponseCodes.SystemMismatch or MicroIdResponseCodes.EmptyEffectiveList =>
                (StatusCodes.Status403Forbidden, "Acceso denegado a los privilegios del sistema."),
            MicroIdResponseCodes.IdpCommunication or MicroIdResponseCodes.InternalServer =>
                (StatusCodes.Status502BadGateway, "Error de comunicación con el servicio de identidad."),
            _ => ((int)httpStatus >= 400 && (int)httpStatus < 500
                ? (int)httpStatus
                : StatusCodes.Status502BadGateway,
                "Error al consultar los privilegios del sistema.")
        };
    }

    private static (int StatusCode, string Message) MapOperationError(
        string code,
        HttpStatusCode httpStatus,
        bool notFoundOnInactiveMaster)
    {
        return code switch
        {
            MicroIdResponseCodes.AuthFailed =>
                (StatusCodes.Status401Unauthorized, "Sesión inválida o expirada."),
            MicroIdResponseCodes.InvalidPayload =>
                (StatusCodes.Status400BadRequest, "Los datos enviados para el privilegio no son válidos."),
            MicroIdResponseCodes.InactiveMaster =>
                (notFoundOnInactiveMaster ? StatusCodes.Status404NotFound : StatusCodes.Status422UnprocessableEntity,
                    "El privilegio o la referencia solicitada no existe o se encuentra inactivo."),
            MicroIdResponseCodes.SystemMismatch =>
                (StatusCodes.Status422UnprocessableEntity,
                    "La jerarquía o pertenencia al sistema del privilegio no es válida."),
            MicroIdResponseCodes.IdpCommunication or MicroIdResponseCodes.InternalServer =>
                (StatusCodes.Status502BadGateway, "Error de comunicación con el servicio de identidad."),
            _ => ((int)httpStatus >= 400 && (int)httpStatus < 500
                ? (int)httpStatus
                : StatusCodes.Status502BadGateway,
                "No fue posible completar la operación sobre el privilegio.")
        };
    }

    private static string SanitizeForLog(string? value)
    {
        return string.IsNullOrEmpty(value)
            ? string.Empty
            : value.Replace("\r", string.Empty).Replace("\n", string.Empty);
    }
}
