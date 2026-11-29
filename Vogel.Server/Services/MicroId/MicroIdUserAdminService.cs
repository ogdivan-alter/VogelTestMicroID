using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Vogel.Server.Configuration;
using Vogel.Server.Models.MicroId;
using Vogel.Shared.DTOs;

namespace Vogel.Server.Services.MicroId;

/// <summary>
/// Implementación de <see cref="IUserAdminProviderService"/> contra los endpoints /user/* y /sysusr/* de MicroID.
/// Garantiza:
/// - Auto-vinculación vía POST /sysusr/create tras crear un usuario.
/// - Ownership check anti-BOLA/IDOR vía POST /sysusr/get en Get, Update y Delete.
/// - Bloqueo de auto-inactivación del usuario autenticado (422).
/// - Re-vinculación automática al sistema configurado tras POST /user/reactivate.
/// - Cero registro de contraseñas en logs.
/// </summary>
public sealed class MicroIdUserAdminService : IUserAdminProviderService
{
    private const int MaxUsernameLength = 100;
    private const int MaxPasswordLength = 128;
    private const int MaxAliasLength = 50;
    private const int MaxFirstNameLength = 100;
    private const int MaxLastNameLength = 100;
    private const int MaxEmailLength = 150;
    private const int MaxAvatarLength = 500;
    private const int MaxSearchLength = 150;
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

    /// <summary>
    /// Caché en memoria de usuarios verificados e inactivados a través de esta instancia BFF por sistema.
    /// Compensa que MicroID traslada user_system hacia user_system_hst al inactivar (/user/delete),
    /// manteniendo visibilidad en el filtro de Inactivos para permitir su reactivación desde la UI.
    /// No almacena secretos ni contraseñas.
    /// </summary>
    private static readonly ConcurrentDictionary<(int SystemId, int UserId), UserAdminItemDto> DeactivatedSystemUsersCache = new();

    private readonly IMicroIdApiClient _apiClient;
    private readonly MicroIdOptions _options;
    private readonly ILogger<MicroIdUserAdminService> _logger;

    public MicroIdUserAdminService(
        IMicroIdApiClient apiClient,
        IOptions<MicroIdOptions> options,
        ILogger<MicroIdUserAdminService> logger)
    {
        _apiClient = apiClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<UserAdminListResult> ListUsersAsync(
        string token,
        string? status = null,
        string? sysauth = null,
        string? search = null,
        CancellationToken cancellationToken = default)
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

        var normalizedStatus = NormalizeStatusFilter(status);
        var normalizedSysauth = NormalizeSysauthFilter(sysauth);

        var request = new MicroIdListUserRequest(
            IdSystem: _options.SystemNumericId,
            Filter: new MicroIdListUserFilter(
                Status: normalizedStatus,
                Sysauth: normalizedSysauth,
                Search: trimmedSearch));

        var result = await _apiClient.PostAsync<MicroIdListUserRequest, MicroIdListUserResponse>(
            "user/list",
            request,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapListError(result.Code, result.StatusCode);
            _logger.LogWarning(
                "Consulta administrativa de usuarios en MicroID (/user/list) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                statusCode,
                SanitizeForLog(result.Code));

            return new UserAdminListResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var items = result.Data.Items
            .Select(MapToAdminItemDto)
            .ToList();

        // Incorporar usuarios inactivados recientemente en este sistema cuando el filtro incluye inactivos
        if (normalizedStatus is null or "I")
        {
            var existingIds = items.Select(u => u.IdUser).ToHashSet();
            foreach (var kvp in DeactivatedSystemUsersCache)
            {
                if (kvp.Key.SystemId != _options.SystemNumericId || existingIds.Contains(kvp.Key.UserId))
                {
                    continue;
                }

                var cached = kvp.Value;
                if (normalizedSysauth is not null &&
                    !string.Equals(cached.Sysauth, normalizedSysauth, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(trimmedSearch) && !MatchesSearch(cached, trimmedSearch))
                {
                    continue;
                }

                items.Add(CloneUserItem(cached));
            }
        }

        items = items.OrderBy(u => u.IdUser).ToList();

        var response = new UserAdminListResponseDto
        {
            SystemCode = _options.SystemId,
            IdSystem = _options.SystemNumericId,
            Items = items,
            Total = items.Count
        };

        _logger.LogInformation(
            "Consulta administrativa de usuarios exitosa para sistema '{SystemCode}' ({Count} registros).",
            SanitizeForLog(response.SystemCode),
            response.Items.Count);

        return new UserAdminListResult(true, StatusCodes.Status200OK, response, null);
    }

    public async Task<UserAdminDetailResult> GetUserAsync(
        string token,
        int idUser,
        CancellationToken cancellationToken = default)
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

        var ownershipError = await VerifyUserSystemLinkAsync(token, idUser, notFoundOnMissing: true, cancellationToken);
        if (ownershipError is not null)
        {
            return new UserAdminDetailResult(
                false,
                ownershipError.Value.StatusCode,
                null,
                ownershipError.Value.Error);
        }

        var result = await _apiClient.PostAsync<GetUserRequest, UserDetailResponse>(
            "user/get",
            new GetUserRequest(IdUser: idUser),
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
                "Consulta individual de usuario {UserId} en MicroID (/user/get) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idUser,
                statusCode,
                SanitizeForLog(result.Code));

            return new UserAdminDetailResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        return new UserAdminDetailResult(
            true,
            StatusCodes.Status200OK,
            MapToAdminItemDto(result.Data),
            null);
    }

    public async Task<CreateUserResult> CreateUserAsync(
        string token,
        CreateUserRequestDto request,
        CancellationToken cancellationToken = default)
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

        var normalizedSysauth = NormalizeCanonicalSysauth(request.Sysauth);
        var normalizedMfa = request.Mfa.Trim().ToUpperInvariant();
        var trimmedUsername = request.Username.Trim();
        var effectivePassword = string.Equals(normalizedSysauth, "self", StringComparison.Ordinal)
            ? request.Password
            : null;

        var payload = new MicroIdCreateUserRequest(
            Username: trimmedUsername,
            Password: effectivePassword,
            Sysauth: normalizedSysauth,
            Mfa: normalizedMfa,
            Alias: string.IsNullOrWhiteSpace(request.Alias) ? trimmedUsername : request.Alias.Trim(),
            FirstName: request.FirstName.Trim(),
            LastName: string.IsNullOrWhiteSpace(request.LastName) ? null : request.LastName.Trim(),
            Email: request.Email.Trim(),
            Avatar: string.IsNullOrWhiteSpace(request.Avatar) ? null : request.Avatar.Trim());

        var createResult = await _apiClient.PostAsync<MicroIdCreateUserRequest, MicroIdCreateUserResponse>(
            "user/create",
            payload,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!createResult.IsSuccess || createResult.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                createResult.Code,
                createResult.StatusCode,
                createResult.Message,
                notFoundOnInactiveMaster: false);

            _logger.LogWarning(
                "Creación de usuario '{Username}' en MicroID (/user/create) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                SanitizeForLog(trimmedUsername),
                statusCode,
                SanitizeForLog(createResult.Code));

            return new CreateUserResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        // Auto-vinculación obligatoria al sistema configurado vía POST /sysusr/create
        var linkPayload = new MicroIdCreateUserSystemRequest(
            IdSystem: _options.SystemNumericId,
            IdUser: createResult.Data.IdUser);

        var linkResult = await _apiClient.PostAsync<MicroIdCreateUserSystemRequest, MicroIdCreateUserSystemResponse>(
            "sysusr/create",
            linkPayload,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!linkResult.IsSuccess || linkResult.Data is null)
        {
            var (linkStatusCode, linkDetail) = MapOperationError(
                linkResult.Code,
                linkResult.StatusCode,
                linkResult.Message,
                notFoundOnInactiveMaster: false);

            _logger.LogWarning(
                "Usuario {UserId} ('{Username}') fue creado en MicroID pero falló la auto-vinculación /sysusr/create en el sistema {SystemId} (StatusCode: {StatusCode}, Code: {Code}).",
                createResult.Data.IdUser,
                SanitizeForLog(trimmedUsername),
                _options.SystemNumericId,
                linkStatusCode,
                SanitizeForLog(linkResult.Code));

            var effectiveStatus = linkStatusCode is >= 400 and <= 599
                ? linkStatusCode
                : StatusCodes.Status422UnprocessableEntity;

            return new CreateUserResult(
                false,
                effectiveStatus,
                null,
                new BackendErrorDto(
                    effectiveStatus,
                    $"El usuario '{trimmedUsername}' fue creado (ID: {createResult.Data.IdUser}), pero no fue posible vincularlo automáticamente al sistema '{_options.SystemId}': {linkDetail}"));
        }

        DeactivatedSystemUsersCache.TryRemove((_options.SystemNumericId, createResult.Data.IdUser), out _);

        var response = new CreateUserResponseDto
        {
            IdUser = createResult.Data.IdUser,
            ExternalId = createResult.Data.ExternalId,
            Username = createResult.Data.Username,
            IdSystem = linkResult.Data.IdSystem,
            IdUserSystem = linkResult.Data.IdUserSystem,
            Status = createResult.Data.Status,
            DateCreation = createResult.Data.DateCreation
        };

        _logger.LogInformation(
            "Usuario {UserId} ('{Username}') creado y vinculado exitosamente al sistema '{SystemCode}' (IdUserSystem: {IdUserSystem}).",
            response.IdUser,
            SanitizeForLog(response.Username),
            SanitizeForLog(_options.SystemId),
            response.IdUserSystem);

        return new CreateUserResult(true, StatusCodes.Status201Created, response, null);
    }

    public async Task<UpdateUserResult> UpdateUserAsync(
        string token,
        int idUser,
        UpdateUserRequestDto request,
        CancellationToken cancellationToken = default)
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

        var ownershipError = await VerifyUserSystemLinkAsync(token, idUser, notFoundOnMissing: true, cancellationToken);
        if (ownershipError is not null)
        {
            return new UpdateUserResult(
                false,
                ownershipError.Value.StatusCode,
                null,
                ownershipError.Value.Error);
        }

        var normalizedSysauth = NormalizeCanonicalSysauth(request.Sysauth);
        var normalizedMfa = request.Mfa.Trim().ToUpperInvariant();

        var payload = new MicroIdUpdateUserRequest(
            IdUser: idUser,
            Sysauth: normalizedSysauth,
            Mfa: normalizedMfa,
            Alias: string.IsNullOrWhiteSpace(request.Alias) ? null : request.Alias.Trim(),
            FirstName: request.FirstName.Trim(),
            LastName: request.LastName is null ? null : request.LastName.Trim(),
            Email: request.Email.Trim(),
            Avatar: request.Avatar is null ? string.Empty : request.Avatar.Trim());

        var result = await _apiClient.PostAsync<MicroIdUpdateUserRequest, MicroIdUpdateUserResponse>(
            "user/update",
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
                "Actualización de usuario {UserId} en MicroID (/user/update) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idUser,
                statusCode,
                SanitizeForLog(result.Code));

            return new UpdateUserResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var response = new UpdateUserResponseDto
        {
            IdUser = result.Data.IdUser,
            ExternalId = result.Data.ExternalId,
            Updated = result.Data.Updated,
            IdpSynced = result.Data.IdpSynced,
            DateModification = result.Data.DateModification
        };

        _logger.LogInformation(
            "Usuario {UserId} actualizado exitosamente en MicroID (IdpSynced: {IdpSynced}).",
            response.IdUser,
            response.IdpSynced);

        return new UpdateUserResult(true, StatusCodes.Status200OK, response, null);
    }

    public async Task<DeactivateUserResult> DeactivateUserAsync(
        string token,
        int idUser,
        DeactivateUserRequestDto? request = null,
        CancellationToken cancellationToken = default)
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

        var trimmedDescription = string.IsNullOrWhiteSpace(request?.DelDescription)
            ? null
            : request.DelDescription.Trim();

        if (trimmedDescription is { Length: > MaxDelDescriptionLength })
        {
            return new DeactivateUserResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, $"El motivo de inactivación no puede exceder los {MaxDelDescriptionLength} caracteres."));
        }

        var ownershipError = await VerifyUserSystemLinkAsync(token, idUser, notFoundOnMissing: true, cancellationToken);
        if (ownershipError is not null)
        {
            return new DeactivateUserResult(
                false,
                ownershipError.Value.StatusCode,
                null,
                ownershipError.Value.Error);
        }

        var userDetailResult = await _apiClient.PostAsync<GetUserRequest, UserDetailResponse>(
            "user/get",
            new GetUserRequest(IdUser: idUser),
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!userDetailResult.IsSuccess || userDetailResult.Data is null)
        {
            var (detailStatus, detailMessage) = MapOperationError(
                userDetailResult.Code,
                userDetailResult.StatusCode,
                userDetailResult.Message,
                notFoundOnInactiveMaster: false);

            return new DeactivateUserResult(
                false,
                detailStatus,
                null,
                new BackendErrorDto(detailStatus, detailMessage));
        }

        var jwtUsername = ExtractUsernameFromJwt(token);
        if (string.IsNullOrWhiteSpace(jwtUsername))
        {
            _logger.LogWarning(
                "Inactivación de usuario {UserId} rechazada (401 fail-closed): no fue posible extraer el usuario autenticado desde el token.",
                idUser);

            return new DeactivateUserResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "No fue posible identificar al usuario autenticado desde el token de sesión."));
        }

        if (string.Equals(userDetailResult.Data.Username, jwtUsername, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning(
                "Intento bloqueado de auto-inactivación del usuario autenticado '{Username}' (UserId: {UserId}).",
                SanitizeForLog(jwtUsername),
                idUser);

            return new DeactivateUserResult(
                false,
                StatusCodes.Status422UnprocessableEntity,
                null,
                new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "No está permitido inactivar su propia cuenta de usuario."));
        }

        var payload = new MicroIdDeleteUserRequest(
            IdUser: idUser,
            DelDescription: trimmedDescription);

        var result = await _apiClient.PostAsync<MicroIdDeleteUserRequest, MicroIdDeleteUserResponse>(
            "user/delete",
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
                "Inactivación de usuario {UserId} en MicroID (/user/delete) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idUser,
                statusCode,
                SanitizeForLog(result.Code));

            return new DeactivateUserResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var cachedInactiveItem = MapToAdminItemDto(userDetailResult.Data);
        cachedInactiveItem.Status = "I";
        cachedInactiveItem.DateModification = DateTimeOffset.UtcNow;
        cachedInactiveItem.UserModification = jwtUsername;
        DeactivatedSystemUsersCache[(_options.SystemNumericId, idUser)] = cachedInactiveItem;

        var response = new DeactivateUserResponseDto
        {
            IdUser = result.Data.IdUser,
            Status = result.Data.Status,
            IdpDisabled = result.Data.IdpDisabled,
            CascadedSystems = result.Data.CascadedSystems,
            CascadedRoles = result.Data.CascadedRoles
        };

        _logger.LogInformation(
            "Usuario {UserId} inactivado exitosamente en MicroID (IdpDisabled: {IdpDisabled}, sistemas: {CascadedSystems}, roles: {CascadedRoles}).",
            response.IdUser,
            response.IdpDisabled,
            response.CascadedSystems,
            response.CascadedRoles);

        return new DeactivateUserResult(true, StatusCodes.Status200OK, response, null);
    }

    public async Task<ReactivateUserResult> ReactivateUserAsync(
        string token,
        int idUser,
        CancellationToken cancellationToken = default)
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

        // Anti-BOLA/IDOR: validar que el usuario exista como inactivo asociado al sistema configurado
        var ownershipList = await ListUsersAsync(token, status: "I", sysauth: null, search: null, cancellationToken);
        if (!ownershipList.Success || ownershipList.Data is null)
        {
            return new ReactivateUserResult(
                false,
                ownershipList.StatusCode,
                null,
                ownershipList.Error ?? new BackendErrorDto(
                    ownershipList.StatusCode,
                    "No fue posible validar la pertenencia del usuario al sistema configurado."));
        }

        var belongsToConfiguredSystem = ownershipList.Data.Items.Any(item =>
            item.IdUser == idUser &&
            string.Equals(item.Status, "I", StringComparison.OrdinalIgnoreCase));

        if (!belongsToConfiguredSystem)
        {
            _logger.LogWarning(
                "Anti-BOLA/IDOR bloqueado en /user/reactivate: el usuario {UserId} no existe como inactivo en el sistema configurado {ConfiguredSystemId}.",
                idUser,
                _options.SystemNumericId);

            return new ReactivateUserResult(
                false,
                StatusCodes.Status422UnprocessableEntity,
                null,
                new BackendErrorDto(
                    StatusCodes.Status422UnprocessableEntity,
                    "El usuario solicitado no existe como inactivo en el sistema configurado."));
        }

        var reactivateResult = await _apiClient.PostAsync<MicroIdReactivateUserRequest, MicroIdReactivateUserResponse>(
            "user/reactivate",
            new MicroIdReactivateUserRequest(IdUser: idUser),
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!reactivateResult.IsSuccess || reactivateResult.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                reactivateResult.Code,
                reactivateResult.StatusCode,
                reactivateResult.Message,
                notFoundOnInactiveMaster: false);

            _logger.LogWarning(
                "Reactivación de usuario {UserId} en MicroID (/user/reactivate) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idUser,
                statusCode,
                SanitizeForLog(reactivateResult.Code));

            return new ReactivateUserResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        // Re-vincular al sistema configurado si user_system fue trasladado a _hst durante la inactivación
        var existingLink = await _apiClient.PostAsync<MicroIdGetUserSystemRequest, MicroIdUserSystemDetailResponse>(
            "sysusr/get",
            new MicroIdGetUserSystemRequest(_options.SystemNumericId, idUser),
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!existingLink.IsSuccess || existingLink.Data is null)
        {
            var relinkResult = await _apiClient.PostAsync<MicroIdCreateUserSystemRequest, MicroIdCreateUserSystemResponse>(
                "sysusr/create",
                new MicroIdCreateUserSystemRequest(_options.SystemNumericId, idUser),
                bearerToken: token,
                cancellationToken: cancellationToken);

            if (!relinkResult.IsSuccess)
            {
                _logger.LogWarning(
                    "Usuario {UserId} fue reactivado en MicroID, pero falló la re-vinculación /sysusr/create en el sistema {SystemId} (Code: {Code}).",
                    idUser,
                    _options.SystemNumericId,
                    SanitizeForLog(relinkResult.Code));
            }
        }

        DeactivatedSystemUsersCache.TryRemove((_options.SystemNumericId, idUser), out _);

        var response = new ReactivateUserResponseDto
        {
            IdUser = reactivateResult.Data.IdUser,
            Status = reactivateResult.Data.Status,
            IdpEnabled = reactivateResult.Data.IdpEnabled,
            DateModification = reactivateResult.Data.DateModification
        };

        _logger.LogInformation(
            "Usuario {UserId} reactivado exitosamente en MicroID (IdpEnabled: {IdpEnabled}).",
            response.IdUser,
            response.IdpEnabled);

        return new ReactivateUserResult(true, StatusCodes.Status200OK, response, null);
    }

    private async Task<(int StatusCode, BackendErrorDto Error)?> VerifyUserSystemLinkAsync(
        string token,
        int idUser,
        bool notFoundOnMissing,
        CancellationToken cancellationToken)
    {
        var sysUsrResult = await _apiClient.PostAsync<MicroIdGetUserSystemRequest, MicroIdUserSystemDetailResponse>(
            "sysusr/get",
            new MicroIdGetUserSystemRequest(
                IdSystem: _options.SystemNumericId,
                IdUser: idUser),
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (sysUsrResult.IsSuccess && sysUsrResult.Data is not null &&
            sysUsrResult.Data.IdSystem == _options.SystemNumericId &&
            sysUsrResult.Data.IdUser == idUser)
        {
            return null;
        }

        if (sysUsrResult.Code == MicroIdResponseCodes.AuthFailed)
        {
            return (
                StatusCodes.Status401Unauthorized,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Sesión inválida o expirada."));
        }

        if (sysUsrResult.Code is MicroIdResponseCodes.IdpCommunication or MicroIdResponseCodes.InternalServer)
        {
            return (
                StatusCodes.Status502BadGateway,
                new BackendErrorDto(StatusCodes.Status502BadGateway, "Error de comunicación con el servicio de identidad."));
        }

        _logger.LogWarning(
            "Anti-BOLA/IDOR bloqueado sobre usuario {UserId}: sin vínculo activo en /sysusr/get para el sistema configurado {ConfiguredSystemId} (Code: {Code}).",
            idUser,
            _options.SystemNumericId,
            SanitizeForLog(sysUsrResult.Code));

        var statusCode = notFoundOnMissing ? StatusCodes.Status404NotFound : StatusCodes.Status422UnprocessableEntity;
        return (
            statusCode,
            new BackendErrorDto(statusCode, "El usuario solicitado no existe o no se encuentra vinculado al sistema configurado."));
    }

    private static UserAdminItemDto MapToAdminItemDto(UserDetailResponse item)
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

    private static UserAdminItemDto CloneUserItem(UserAdminItemDto item)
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

    private static bool MatchesSearch(UserAdminItemDto item, string search)
    {
        return item.Username.Contains(search, StringComparison.OrdinalIgnoreCase) ||
               item.FirstName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
               (!string.IsNullOrEmpty(item.LastName) && item.LastName.Contains(search, StringComparison.OrdinalIgnoreCase)) ||
               item.Email.Contains(search, StringComparison.OrdinalIgnoreCase) ||
               (!string.IsNullOrEmpty(item.Alias) && item.Alias.Contains(search, StringComparison.OrdinalIgnoreCase));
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
            return "El campo username es obligatorio.";
        }

        if (request.Username.Trim().Length > MaxUsernameLength)
        {
            return $"El campo username no puede exceder los {MaxUsernameLength} caracteres.";
        }

        var normalizedSysauth = request.Sysauth?.Trim() ?? string.Empty;
        if (!AllowedSysauthMethods.Contains(normalizedSysauth))
        {
            return "El campo sysauth solo admite 'self', 'LDAP' u 'OIDC'.";
        }

        if (string.Equals(normalizedSysauth, "self", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(request.Password))
            {
                return "El campo password es obligatorio cuando el método de autenticación es 'self'.";
            }

            if (request.Password.Length > MaxPasswordLength)
            {
                return $"El campo password no puede exceder los {MaxPasswordLength} caracteres.";
            }
        }
        else if (!string.IsNullOrEmpty(request.Password) && request.Password.Length > MaxPasswordLength)
        {
            return $"El campo password no puede exceder los {MaxPasswordLength} caracteres.";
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
            return "El campo sysauth solo admite 'self', 'LDAP' u 'OIDC'.";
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
            return "El campo mfa solo admite 'NO', 'TOTP' o 'EMAIL'.";
        }

        if (!string.IsNullOrWhiteSpace(alias) && alias.Trim().Length > MaxAliasLength)
        {
            return $"El campo alias no puede exceder los {MaxAliasLength} caracteres.";
        }

        if (string.IsNullOrWhiteSpace(firstName))
        {
            return "El campo first_name es obligatorio.";
        }

        if (firstName.Trim().Length > MaxFirstNameLength)
        {
            return $"El campo first_name no puede exceder los {MaxFirstNameLength} caracteres.";
        }

        if (!string.IsNullOrWhiteSpace(lastName) && lastName.Trim().Length > MaxLastNameLength)
        {
            return $"El campo last_name no puede exceder los {MaxLastNameLength} caracteres.";
        }

        if (string.IsNullOrWhiteSpace(email))
        {
            return "El campo email es obligatorio.";
        }

        var trimmedEmail = email.Trim();
        if (trimmedEmail.Length > MaxEmailLength)
        {
            return $"El campo email no puede exceder los {MaxEmailLength} caracteres.";
        }

        if (!EmailValidator.IsValid(trimmedEmail))
        {
            return "El campo email debe tener un formato de correo electrónico válido.";
        }

        if (!string.IsNullOrWhiteSpace(avatar))
        {
            if (avatar.Trim().Length > MaxAvatarLength)
            {
                return $"El campo avatar no puede exceder los {MaxAvatarLength} caracteres.";
            }

            if (!UserAvatarValidator.IsValid(avatar))
            {
                return UserAvatarValidator.InvalidAvatarMessage;
            }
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

    private static string? NormalizeSysauthFilter(string? sysauth)
    {
        if (string.IsNullOrWhiteSpace(sysauth))
        {
            return null;
        }

        var trimmed = sysauth.Trim();
        if (string.Equals(trimmed, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return AllowedSysauthMethods.Contains(trimmed) ? NormalizeCanonicalSysauth(trimmed) : null;
    }

    private static (int StatusCode, string Message) MapListError(string code, HttpStatusCode httpStatus)
    {
        return code switch
        {
            MicroIdResponseCodes.AuthFailed =>
                (StatusCodes.Status401Unauthorized, "Sesión inválida o expirada."),
            MicroIdResponseCodes.InactiveMaster or MicroIdResponseCodes.SystemMismatch or MicroIdResponseCodes.EmptyEffectiveList =>
                (StatusCodes.Status403Forbidden, "Acceso denegado al catálogo de usuarios del sistema."),
            MicroIdResponseCodes.IdpCommunication or MicroIdResponseCodes.InternalServer =>
                (StatusCodes.Status502BadGateway, "Error de comunicación con el servicio de identidad."),
            _ => ((int)httpStatus >= 400 && (int)httpStatus < 500
                ? (int)httpStatus
                : StatusCodes.Status502BadGateway,
                "Error al consultar los usuarios del sistema.")
        };
    }

    private static (int StatusCode, string Message) MapOperationError(
        string code,
        HttpStatusCode httpStatus,
        string rawMessage,
        bool notFoundOnInactiveMaster)
    {
        var isDuplicateUsername = !string.IsNullOrWhiteSpace(rawMessage) &&
                                  rawMessage.Contains("usuario", StringComparison.OrdinalIgnoreCase) &&
                                  rawMessage.Contains("registrado", StringComparison.OrdinalIgnoreCase);

        if (isDuplicateUsername)
        {
            return (StatusCodes.Status422UnprocessableEntity, "El nombre de usuario especificado ya se encuentra registrado.");
        }

        return code switch
        {
            MicroIdResponseCodes.AuthFailed =>
                (StatusCodes.Status401Unauthorized, "Sesión inválida o expirada."),
            MicroIdResponseCodes.PasswordPolicy =>
                (StatusCodes.Status400BadRequest, "La contraseña proporcionada no cumple la política de seguridad requerida."),
            MicroIdResponseCodes.IncompatibleSysauth =>
                (StatusCodes.Status422UnprocessableEntity, "El método de autenticación del usuario no es compatible con las opciones del sistema configurado."),
            MicroIdResponseCodes.InvalidPayload =>
                (StatusCodes.Status400BadRequest, "Los datos enviados para el usuario no son válidos."),
            MicroIdResponseCodes.InactiveMaster =>
                (notFoundOnInactiveMaster ? StatusCodes.Status404NotFound : StatusCodes.Status422UnprocessableEntity,
                    "El usuario solicitado no existe o se encuentra inactivo."),
            MicroIdResponseCodes.SystemMismatch =>
                (StatusCodes.Status422UnprocessableEntity, "El usuario no cumple las reglas de vinculación al sistema configurado."),
            MicroIdResponseCodes.IdpCommunication or MicroIdResponseCodes.InternalServer =>
                (StatusCodes.Status502BadGateway, "Error de comunicación con el servicio de identidad."),
            _ => ((int)httpStatus >= 400 && (int)httpStatus < 500
                ? (int)httpStatus
                : StatusCodes.Status502BadGateway,
                "No fue posible completar la operación sobre el usuario.")
        };
    }

    private static string? ExtractUsernameFromJwt(string bearerToken)
    {
        if (string.IsNullOrWhiteSpace(bearerToken))
        {
            return null;
        }

        var parts = bearerToken.Split('.');
        if (parts.Length < 2)
        {
            return null;
        }

        try
        {
            var payloadBase64 = parts[1]
                .Replace('-', '+')
                .Replace('_', '/');

            switch (payloadBase64.Length % 4)
            {
                case 2:
                    payloadBase64 += "==";
                    break;
                case 3:
                    payloadBase64 += "=";
                    break;
            }

            var bytes = Convert.FromBase64String(payloadBase64);
            using var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement;

            foreach (var claim in new[] { "preferred_username", "unique_name", "sub" })
            {
                if (root.TryGetProperty(claim, out var prop) &&
                    prop.ValueKind == JsonValueKind.String)
                {
                    var val = prop.GetString();
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        return val.Trim();
                    }
                }
            }
        }
        catch (FormatException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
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
