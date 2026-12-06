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
/// - Auto-vinculación vía POST /sysusr/create tras crear o matricular un usuario.
/// - Ownership check anti-BOLA/IDOR vía POST /sysusr/get en Get, Update y Delete.
/// - Desasociación segura multi-sistema vía POST /sysusr/delete (sin inactivar globalmente app_user).
/// - Bloqueo de auto-desasociación del usuario autenticado (422).
/// - Re-vinculación automática al sistema configurado tras POST /user/reactivate.
/// - Cero registro de contraseñas en logs.
/// </summary>
public sealed class MicroIdUserAdminService : IUserAdminProviderService
{
    private const string MicroIdBaseSystemAlias = "MICROID";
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

    private readonly IMicroIdApiClient _apiClient;
    private readonly MicroIdOptions _options;
    private readonly ILogger<MicroIdUserAdminService> _logger;

    private bool IsConfiguredAsMicroIdBaseSystem =>
        string.Equals(_options.SystemId?.Trim(), MicroIdBaseSystemAlias, StringComparison.OrdinalIgnoreCase);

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

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);
        var normalizedStatus = NormalizeStatusFilter(status);
        var normalizedSysauth = NormalizeSysauthFilter(sysauth);

        var request = new MicroIdListUserRequest(
            IdSystem: IsConfiguredAsMicroIdBaseSystem ? null : effectiveSystemId,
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
            .OrderBy(u => u.IdUser)
            .ToList();

        var response = new UserAdminListResponseDto
        {
            SystemCode = _options.SystemId,
            IdSystem = effectiveSystemId,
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

        if (!IsConfiguredAsMicroIdBaseSystem)
        {
            var ownershipError = await VerifyUserSystemLinkAsync(token, idUser, ResolveEffectiveSystemId(targetSystemId), notFoundOnMissing: true, cancellationToken);
            if (ownershipError is not null)
            {
                return new UserAdminDetailResult(
                    false,
                    ownershipError.Value.StatusCode,
                    null,
                    ownershipError.Value.Error);
            }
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

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        // En MICROID se asocian únicamente los sistemas indicados en request.SystemIds (puede ser vacío);
        // en sistemas satélite se ignora request.SystemIds y se asocia automáticamente al sistema configurado.
        var systemIdsToLink = IsConfiguredAsMicroIdBaseSystem
            ? (request.SystemIds ?? new List<int>()).Distinct().ToList()
            : new List<int> { effectiveSystemId };

        var firstLinkedSystemId = 0;
        var firstUserSystemId = 0;

        foreach (var systemId in systemIdsToLink)
        {
            var linkPayload = new MicroIdCreateUserSystemRequest(
                IdSystem: systemId,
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
                    "Usuario {UserId} ('{Username}') fue creado en MicroID pero falló la vinculación /sysusr/create en el sistema {SystemId} (StatusCode: {StatusCode}, Code: {Code}).",
                    createResult.Data.IdUser,
                    SanitizeForLog(trimmedUsername),
                    systemId,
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
                        $"El usuario '{trimmedUsername}' fue creado (ID: {createResult.Data.IdUser}), pero no fue posible vincularlo al sistema seleccionado: {linkDetail}"));
            }

            if (firstLinkedSystemId == 0)
            {
                firstLinkedSystemId = linkResult.Data.IdSystem;
                firstUserSystemId = linkResult.Data.IdUserSystem;
            }
        }

        var response = new CreateUserResponseDto
        {
            IdUser = createResult.Data.IdUser,
            ExternalId = createResult.Data.ExternalId,
            Username = createResult.Data.Username,
            IdSystem = firstLinkedSystemId,
            IdUserSystem = firstUserSystemId,
            Status = createResult.Data.Status,
            DateCreation = createResult.Data.DateCreation
        };

        _logger.LogInformation(
            "Usuario {UserId} ('{Username}') creado exitosamente en '{SystemCode}' (sistemas asociados: {LinkedCount}, IdUserSystem: {IdUserSystem}).",
            response.IdUser,
            SanitizeForLog(response.Username),
            SanitizeForLog(_options.SystemId),
            systemIdsToLink.Count,
            response.IdUserSystem);

        return new CreateUserResult(true, StatusCodes.Status201Created, response, null);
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

        if (!IsConfiguredAsMicroIdBaseSystem)
        {
            var ownershipError = await VerifyUserSystemLinkAsync(token, idUser, ResolveEffectiveSystemId(targetSystemId), notFoundOnMissing: true, cancellationToken);
            if (ownershipError is not null)
            {
                return new UpdateUserResult(
                    false,
                    ownershipError.Value.StatusCode,
                    null,
                    ownershipError.Value.Error);
            }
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

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        var ownershipError = await VerifyUserSystemLinkAsync(token, idUser, effectiveSystemId, notFoundOnMissing: true, cancellationToken);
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
                "Desasociación de usuario {UserId} rechazada (401 fail-closed): no fue posible extraer el usuario autenticado desde el token.",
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
                "Intento bloqueado de auto-desasociación del usuario autenticado '{Username}' (UserId: {UserId}, SystemId: {SystemId}).",
                SanitizeForLog(jwtUsername),
                idUser,
                effectiveSystemId);

            return new DeactivateUserResult(
                false,
                StatusCodes.Status422UnprocessableEntity,
                null,
                new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "No está permitido desasociar su propia cuenta de usuario del sistema actual."));
        }

        var payload = new MicroIdDeleteUserSystemRequest(
            IdSystem: effectiveSystemId,
            IdUser: idUser,
            DelDescription: trimmedDescription);

        var result = await _apiClient.PostAsync<MicroIdDeleteUserSystemRequest, MicroIdDeleteUserSystemResponse>(
            "sysusr/delete",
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
                "Desasociación de usuario {UserId} en MicroID (/sysusr/delete) para el sistema {SystemId} rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idUser,
                effectiveSystemId,
                statusCode,
                SanitizeForLog(result.Code));

            return new DeactivateUserResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var response = new DeactivateUserResponseDto
        {
            IdUser = idUser,
            Status = "A",
            IdpDisabled = false,
            CascadedSystems = 1,
            CascadedRoles = result.Data.CascadedRoles
        };

        _logger.LogInformation(
            "Usuario {UserId} desasociado exitosamente del sistema {SystemId} en MicroID (roles revocados: {CascadedRoles}).",
            response.IdUser,
            effectiveSystemId,
            response.CascadedRoles);

        return new DeactivateUserResult(true, StatusCodes.Status200OK, response, null);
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

        var effectiveSystemId = ResolveEffectiveSystemId(targetSystemId);

        // Anti-BOLA/IDOR: validar que el usuario exista como inactivo asociado al sistema objetivo
        var ownershipList = await ListUsersAsync(token, status: "I", sysauth: null, search: null, cancellationToken, effectiveSystemId);
        if (!ownershipList.Success || ownershipList.Data is null)
        {
            return new ReactivateUserResult(
                false,
                ownershipList.StatusCode,
                null,
                ownershipList.Error ?? new BackendErrorDto(
                    ownershipList.StatusCode,
                    "No fue posible validar la pertenencia del usuario al sistema seleccionado."));
        }

        var belongsToTargetSystem = ownershipList.Data.Items.Any(item =>
            item.IdUser == idUser &&
            string.Equals(item.Status, "I", StringComparison.OrdinalIgnoreCase));

        if (!belongsToTargetSystem)
        {
            _logger.LogWarning(
                "Anti-BOLA/IDOR bloqueado en /user/reactivate: el usuario {UserId} no existe como inactivo en el sistema {TargetSystemId}.",
                idUser,
                effectiveSystemId);

            return new ReactivateUserResult(
                false,
                StatusCodes.Status422UnprocessableEntity,
                null,
                new BackendErrorDto(
                    StatusCodes.Status422UnprocessableEntity,
                    "El usuario solicitado no existe como inactivo en el sistema seleccionado."));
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

        // En sistemas satélite, re-vincular al sistema objetivo si user_system fue trasladado a _hst
        if (!IsConfiguredAsMicroIdBaseSystem)
        {
            var existingLink = await _apiClient.PostAsync<MicroIdGetUserSystemRequest, MicroIdUserSystemDetailResponse>(
                "sysusr/get",
                new MicroIdGetUserSystemRequest(effectiveSystemId, idUser),
                bearerToken: token,
                cancellationToken: cancellationToken);

            if (!existingLink.IsSuccess || existingLink.Data is null)
            {
                var relinkResult = await _apiClient.PostAsync<MicroIdCreateUserSystemRequest, MicroIdCreateUserSystemResponse>(
                    "sysusr/create",
                    new MicroIdCreateUserSystemRequest(effectiveSystemId, idUser),
                    bearerToken: token,
                    cancellationToken: cancellationToken);

                if (!relinkResult.IsSuccess)
                {
                    _logger.LogWarning(
                        "Usuario {UserId} fue reactivado en MicroID, pero falló la re-vinculación /sysusr/create en el sistema {SystemId} (Code: {Code}).",
                        idUser,
                        effectiveSystemId,
                        SanitizeForLog(relinkResult.Code));
                }
            }
        }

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

        var request = new MicroIdListUserRequest(
            IdSystem: null,
            Filter: new MicroIdListUserFilter(
                Status: null,
                Sysauth: null,
                Search: trimmedTerm));

        var result = await _apiClient.PostAsync<MicroIdListUserRequest, MicroIdListUserResponse>(
            "user/list",
            request,
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapListError(result.Code, result.StatusCode);
            _logger.LogWarning(
                "Búsqueda predictiva global de usuarios en MicroID (/user/list) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                statusCode,
                SanitizeForLog(result.Code));

            return new UserAdminSearchResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var items = result.Data.Items
            .Where(u => !string.IsNullOrWhiteSpace(u.Username) &&
                        u.Username.Contains(trimmedTerm, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(u => u.Username.StartsWith(trimmedTerm, StringComparison.OrdinalIgnoreCase))
            .ThenBy(u => u.Username, StringComparer.OrdinalIgnoreCase)
            .Take(MaxPredictiveSearchResults)
            .Select(MapToSearchItemDto)
            .ToList();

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

        // Consultar globalmente en app_user para conocer el estado real ('A' o 'I') sin filtrar por sistema
        var globalListResult = await _apiClient.PostAsync<MicroIdListUserRequest, MicroIdListUserResponse>(
            "user/list",
            new MicroIdListUserRequest(
                IdSystem: null,
                Filter: new MicroIdListUserFilter(Status: null, Sysauth: null, Search: null)),
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!globalListResult.IsSuccess || globalListResult.Data is null)
        {
            var (statusCode, errorMessage) = MapListError(globalListResult.Code, globalListResult.StatusCode);
            _logger.LogWarning(
                "Consulta global previa a asociación de usuario {UserId} en MicroID (/user/list) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idUser,
                statusCode,
                SanitizeForLog(globalListResult.Code));

            return new UserAdminEnrollResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var existingUser = globalListResult.Data.Items.FirstOrDefault(u => u.IdUser == idUser);
        if (existingUser is null)
        {
            return new UserAdminEnrollResult(
                false,
                StatusCodes.Status404NotFound,
                null,
                new BackendErrorDto(StatusCodes.Status404NotFound, "El usuario solicitado no existe."));
        }

        var isInactive = !string.Equals(existingUser.Status, "A", StringComparison.OrdinalIgnoreCase);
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
                    "Reactivación previa a asociación de usuario {UserId} en MicroID (/user/reactivate) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                    idUser,
                    statusCode,
                    SanitizeForLog(reactivateResult.Code));

                return new UserAdminEnrollResult(
                    false,
                    statusCode,
                    null,
                    new BackendErrorDto(statusCode, errorMessage));
            }

            reactivated = true;
        }

        var normalizedSysauth = NormalizeCanonicalSysauth(request.Sysauth);
        var normalizedMfa = request.Mfa.Trim().ToUpperInvariant();

        var updatePayload = new MicroIdUpdateUserRequest(
            IdUser: idUser,
            Sysauth: normalizedSysauth,
            Mfa: normalizedMfa,
            Alias: string.IsNullOrWhiteSpace(request.Alias) ? null : request.Alias.Trim(),
            FirstName: request.FirstName.Trim(),
            LastName: request.LastName is null ? null : request.LastName.Trim(),
            Email: request.Email.Trim(),
            Avatar: request.Avatar is null ? string.Empty : request.Avatar.Trim());

        var updateResult = await _apiClient.PostAsync<MicroIdUpdateUserRequest, MicroIdUpdateUserResponse>(
            "user/update",
            updatePayload,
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
                "Actualización durante asociación de usuario {UserId} en MicroID (/user/update) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idUser,
                statusCode,
                SanitizeForLog(updateResult.Code));

            return new UserAdminEnrollResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var effectiveSystemId = _options.SystemNumericId;
        var linkResult = await _apiClient.PostAsync<MicroIdCreateUserSystemRequest, MicroIdCreateUserSystemResponse>(
            "sysusr/create",
            new MicroIdCreateUserSystemRequest(IdSystem: effectiveSystemId, IdUser: idUser),
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!linkResult.IsSuccess || linkResult.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                linkResult.Code,
                linkResult.StatusCode,
                linkResult.Message,
                notFoundOnInactiveMaster: false);

            _logger.LogWarning(
                "Vinculación de usuario existente {UserId} al sistema {SystemId} en MicroID (/sysusr/create) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idUser,
                effectiveSystemId,
                statusCode,
                SanitizeForLog(linkResult.Code));

            return new UserAdminEnrollResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var response = new EnrollExistingUserResponseDto
        {
            IdUser = idUser,
            IdSystem = effectiveSystemId,
            IdUserSystem = linkResult.Data.IdUserSystem,
            Reactivated = reactivated,
            Updated = true,
            Status = "A"
        };

        _logger.LogInformation(
            "Usuario existente {UserId} asociado exitosamente al sistema {SystemId} en MicroID (Reactivated: {Reactivated}, IdUserSystem: {IdUserSystem}).",
            response.IdUser,
            response.IdSystem,
            response.Reactivated,
            response.IdUserSystem);

        return new UserAdminEnrollResult(true, StatusCodes.Status200OK, response, null);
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

        var associatedTask = _apiClient.PostAsync<MicroIdListUserSystemsRequest, MicroIdListUserSystemsResponse>(
            "sysusr/listsys",
            new MicroIdListUserSystemsRequest(
                IdUser: idUser,
                Filter: new MicroIdListUserSystemsFilter(Status: "A")),
            bearerToken: token,
            cancellationToken: cancellationToken);

        var availableTask = _apiClient.PostAsync<MicroIdOpListUserSystemsRequest, MicroIdOpListUserSystemsResponse>(
            "sysusr/oplistsys",
            new MicroIdOpListUserSystemsRequest(IdUser: idUser),
            bearerToken: token,
            cancellationToken: cancellationToken);

        await Task.WhenAll(associatedTask, availableTask);

        var associatedResult = await associatedTask;
        if (!associatedResult.IsSuccess || associatedResult.Data is null)
        {
            var (statusCode, errorMessage) = MapOperationError(
                associatedResult.Code,
                associatedResult.StatusCode,
                associatedResult.Message,
                notFoundOnInactiveMaster: true);

            _logger.LogWarning(
                "Consulta de sistemas asociados para usuario {UserId} en MicroID (/sysusr/listsys) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idUser,
                statusCode,
                SanitizeForLog(associatedResult.Code));

            return new UserAdminSystemsResult(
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
                "Consulta de sistemas disponibles para usuario {UserId} en MicroID (/sysusr/oplistsys) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idUser,
                statusCode,
                SanitizeForLog(availableResult.Code));

            return new UserAdminSystemsResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var associated = associatedResult.Data.Systems
            .Select(MapToSystemAssignmentDto)
            .OrderBy(s => s.Alias, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var available = availableResult.Data.AvailableSystems
            .Select(MapToSystemAssignmentDto)
            .OrderBy(s => s.Alias, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var response = new UserSystemsResponseDto
        {
            IdUser = idUser,
            Associated = associated,
            Available = available
        };

        return new UserAdminSystemsResult(true, StatusCodes.Status200OK, response, null);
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

        // Anti-self-lockout: impedir que el administrador autenticado se desasocie a sí mismo del sistema actual
        if (disassociateIds.Contains(_options.SystemNumericId))
        {
            var jwtUsername = ExtractUsernameFromJwt(token);
            if (string.IsNullOrWhiteSpace(jwtUsername))
            {
                _logger.LogWarning(
                    "Sincronización de sistemas de usuario {UserId} rechazada (401 fail-closed): no fue posible extraer el usuario autenticado desde el token.",
                    idUser);

                return new UserAdminSyncSystemsResult(
                    false,
                    StatusCodes.Status401Unauthorized,
                    null,
                    new BackendErrorDto(StatusCodes.Status401Unauthorized, "No fue posible identificar al usuario autenticado desde el token de sesión."));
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
                    notFoundOnInactiveMaster: true);

                return new UserAdminSyncSystemsResult(
                    false,
                    detailStatus,
                    null,
                    new BackendErrorDto(detailStatus, detailMessage));
            }

            if (string.Equals(userDetailResult.Data.Username, jwtUsername, StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning(
                    "Intento bloqueado de auto-desasociación del sistema actual {SystemId} en SyncUserSystemsAsync para usuario '{Username}' (UserId: {UserId}).",
                    _options.SystemNumericId,
                    SanitizeForLog(jwtUsername),
                    idUser);

                return new UserAdminSyncSystemsResult(
                    false,
                    StatusCodes.Status422UnprocessableEntity,
                    null,
                    new BackendErrorDto(StatusCodes.Status422UnprocessableEntity, "No puede desasociarse a sí mismo del sistema actual."));
            }
        }

        var associatedCount = 0;
        foreach (var systemId in associateIds)
        {
            var createResult = await _apiClient.PostAsync<MicroIdCreateUserSystemRequest, MicroIdCreateUserSystemResponse>(
                "sysusr/create",
                new MicroIdCreateUserSystemRequest(IdSystem: systemId, IdUser: idUser),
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
                    "Error al asociar usuario {UserId} al sistema {SystemId} en MicroID (/sysusr/create) (StatusCode: {StatusCode}, Code: {Code}).",
                    idUser,
                    systemId,
                    statusCode,
                    SanitizeForLog(createResult.Code));

                return new UserAdminSyncSystemsResult(
                    false,
                    statusCode,
                    null,
                    new BackendErrorDto(statusCode, errorMessage));
            }

            associatedCount++;
        }

        var disassociatedCount = 0;
        foreach (var systemId in disassociateIds)
        {
            var deleteResult = await _apiClient.PostAsync<MicroIdDeleteUserSystemRequest, MicroIdDeleteUserSystemResponse>(
                "sysusr/delete",
                new MicroIdDeleteUserSystemRequest(IdSystem: systemId, IdUser: idUser, DelDescription: null),
                bearerToken: token,
                cancellationToken: cancellationToken);

            if (!deleteResult.IsSuccess || deleteResult.Data is null)
            {
                var (statusCode, errorMessage) = MapOperationError(
                    deleteResult.Code,
                    deleteResult.StatusCode,
                    deleteResult.Message,
                    notFoundOnInactiveMaster: false);

                _logger.LogWarning(
                    "Error al desasociar usuario {UserId} del sistema {SystemId} en MicroID (/sysusr/delete) (StatusCode: {StatusCode}, Code: {Code}).",
                    idUser,
                    systemId,
                    statusCode,
                    SanitizeForLog(deleteResult.Code));

                return new UserAdminSyncSystemsResult(
                    false,
                    statusCode,
                    null,
                    new BackendErrorDto(statusCode, errorMessage));
            }

            disassociatedCount++;
        }

        var updatedSystemsResult = await GetUserSystemsAsync(token, idUser, cancellationToken);
        if (!updatedSystemsResult.Success || updatedSystemsResult.Data is null)
        {
            return new UserAdminSyncSystemsResult(
                false,
                updatedSystemsResult.StatusCode,
                null,
                updatedSystemsResult.Error ?? new BackendErrorDto(
                    updatedSystemsResult.StatusCode,
                    "Los cambios fueron aplicados, pero no fue posible recargar los sistemas del usuario."));
        }

        var response = new SyncUserSystemsResponseDto
        {
            IdUser = idUser,
            AssociatedCount = associatedCount,
            DisassociatedCount = disassociatedCount,
            Associated = updatedSystemsResult.Data.Associated,
            Available = updatedSystemsResult.Data.Available
        };

        _logger.LogInformation(
            "Sincronización de sistemas exitosa para usuario {UserId} en MicroID (asociados: {AssociatedCount}, desasociados: {DisassociatedCount}).",
            idUser,
            associatedCount,
            disassociatedCount);

        return new UserAdminSyncSystemsResult(true, StatusCodes.Status200OK, response, null);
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

        var effectiveSystemId = _options.SystemNumericId;
        var result = await _apiClient.PostAsync<MicroIdListRoleRequest, MicroIdListRoleResponse>(
            "role/list",
            new MicroIdListRoleRequest(
                IdSystem: effectiveSystemId,
                Filter: new MicroIdListRoleFilter(Status: "A")),
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!result.IsSuccess || result.Data is null)
        {
            var (statusCode, errorMessage) = MapListError(result.Code, result.StatusCode);
            _logger.LogWarning(
                "Consulta de roles asignables en MicroID (/role/list) para sistema {SystemId} rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                effectiveSystemId,
                statusCode,
                SanitizeForLog(result.Code));

            return new UserAdminAssignableRolesResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var roles = result.Data.Items
            .Where(r => r.IdSystem == effectiveSystemId && string.Equals(r.Status, "A", StringComparison.OrdinalIgnoreCase))
            .Select(MapToRoleAssignmentDto)
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Codename, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new UserAdminAssignableRolesResult(true, StatusCodes.Status200OK, roles, null);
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

        var effectiveSystemId = _options.SystemNumericId;

        var assignedTask = _apiClient.PostAsync<MicroIdListUserRolesRequest, MicroIdListUserRolesResponse>(
            "user/listrole",
            new MicroIdListUserRolesRequest(
                IdSystem: effectiveSystemId,
                IdUser: idUser,
                Filter: new MicroIdListUserRolesFilter(Status: "A")),
            bearerToken: token,
            cancellationToken: cancellationToken);

        var availableTask = _apiClient.PostAsync<MicroIdOpListUserRolesRequest, MicroIdOpListUserRolesResponse>(
            "user/oplistrole",
            new MicroIdOpListUserRolesRequest(
                IdSystem: effectiveSystemId,
                IdUser: idUser),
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
                "Consulta de roles asignados para usuario {UserId} en MicroID (/user/listrole) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idUser,
                statusCode,
                SanitizeForLog(assignedResult.Code));

            return new UserAdminRolesResult(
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
                "Consulta de roles disponibles para usuario {UserId} en MicroID (/user/oplistrole) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                idUser,
                statusCode,
                SanitizeForLog(availableResult.Code));

            return new UserAdminRolesResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var assigned = assignedResult.Data.Items
            .Where(r => r.IdSystem == effectiveSystemId && string.Equals(r.Status, "A", StringComparison.OrdinalIgnoreCase))
            .Select(MapToRoleAssignmentDto)
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Codename, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var available = availableResult.Data.Items
            .Where(r => r.IdSystem == effectiveSystemId && string.Equals(r.Status, "A", StringComparison.OrdinalIgnoreCase))
            .Select(MapToRoleAssignmentDto)
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Codename, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var response = new UserRolesResponseDto
        {
            IdUser = idUser,
            IdSystem = effectiveSystemId,
            Assigned = assigned,
            Available = available
        };

        return new UserAdminRolesResult(true, StatusCodes.Status200OK, response, null);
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

        var associateIds = (request.AssociateRoleIds ?? new List<int>()).Distinct().ToList();
        var disassociateIds = (request.DisassociateRoleIds ?? new List<int>()).Distinct().ToList();

        if (associateIds.Count == 0 && disassociateIds.Count == 0)
        {
            return new UserAdminSyncRolesResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "Debe especificar al menos un rol para asociar o desasociar."));
        }

        if (associateIds.Count + disassociateIds.Count > SyncUserRolesRequestDto.MaxRolesPerSync)
        {
            return new UserAdminSyncRolesResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, $"No se pueden procesar más de {SyncUserRolesRequestDto.MaxRolesPerSync} roles en una sola operación."));
        }

        if (associateIds.Any(id => id <= 0) || disassociateIds.Any(id => id <= 0))
        {
            return new UserAdminSyncRolesResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "Los identificadores de roles seleccionados deben ser mayores a 0."));
        }

        if (associateIds.Intersect(disassociateIds).Any())
        {
            return new UserAdminSyncRolesResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "No es posible asociar y desasociar el mismo rol en la misma operación."));
        }

        var effectiveSystemId = _options.SystemNumericId;
        var addedCount = 0;
        var removedCount = 0;

        if (associateIds.Count > 0)
        {
            var addResult = await _apiClient.PostAsync<MicroIdAddRoleToUserRequest, MicroIdAddRoleToUserResponse>(
                "user/addrole",
                new MicroIdAddRoleToUserRequest(
                    IdSystem: effectiveSystemId,
                    IdUser: idUser,
                    IdRoles: associateIds),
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
                    "Asociación de roles para usuario {UserId} en sistema {SystemId} (/user/addrole) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                    idUser,
                    effectiveSystemId,
                    statusCode,
                    SanitizeForLog(addResult.Code));

                return new UserAdminSyncRolesResult(
                    false,
                    statusCode,
                    null,
                    new BackendErrorDto(statusCode, errorMessage));
            }

            addedCount = addResult.Data.AssignedRoles?.Count ?? 0;
        }

        if (disassociateIds.Count > 0)
        {
            var removeResult = await _apiClient.PostAsync<MicroIdRemoveRoleFromUserRequest, MicroIdRemoveRoleFromUserResponse>(
                "user/removerole",
                new MicroIdRemoveRoleFromUserRequest(
                    IdSystem: effectiveSystemId,
                    IdUser: idUser,
                    IdRoles: disassociateIds),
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
                    "Desasociación de roles para usuario {UserId} en sistema {SystemId} (/user/removerole) rechazada (StatusCode: {StatusCode}, Code: {Code}).",
                    idUser,
                    effectiveSystemId,
                    statusCode,
                    SanitizeForLog(removeResult.Code));

                return new UserAdminSyncRolesResult(
                    false,
                    statusCode,
                    null,
                    new BackendErrorDto(statusCode, errorMessage));
            }

            removedCount = removeResult.Data.RemovedRoles?.Count ?? 0;
        }

        var updatedRolesResult = await GetUserRolesAsync(token, idUser, cancellationToken);
        if (!updatedRolesResult.Success || updatedRolesResult.Data is null)
        {
            return new UserAdminSyncRolesResult(
                false,
                updatedRolesResult.StatusCode,
                null,
                updatedRolesResult.Error ?? new BackendErrorDto(
                    updatedRolesResult.StatusCode,
                    "Los cambios fueron aplicados, pero no fue posible recargar los roles del usuario."));
        }

        var response = new SyncUserRolesResponseDto
        {
            IdUser = idUser,
            IdSystem = effectiveSystemId,
            Assigned = updatedRolesResult.Data.Assigned,
            Available = updatedRolesResult.Data.Available,
            AddedCount = addedCount,
            RemovedCount = removedCount
        };

        _logger.LogInformation(
            "Sincronización de roles exitosa para usuario {UserId} en sistema {SystemId} (asociados: {AddedCount}, desasociados: {RemovedCount}).",
            idUser,
            effectiveSystemId,
            addedCount,
            removedCount);

        return new UserAdminSyncRolesResult(true, StatusCodes.Status200OK, response, null);
    }

    private async Task<(int StatusCode, BackendErrorDto Error)?> VerifyUserSystemLinkAsync(
        string token,
        int idUser,
        int effectiveSystemId,
        bool notFoundOnMissing,
        CancellationToken cancellationToken)
    {
        var sysUsrResult = await _apiClient.PostAsync<MicroIdGetUserSystemRequest, MicroIdUserSystemDetailResponse>(
            "sysusr/get",
            new MicroIdGetUserSystemRequest(
                IdSystem: effectiveSystemId,
                IdUser: idUser),
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (sysUsrResult.IsSuccess && sysUsrResult.Data is not null &&
            sysUsrResult.Data.IdSystem == effectiveSystemId &&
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
            "Anti-BOLA/IDOR bloqueado sobre usuario {UserId}: sin vínculo activo en /sysusr/get para el sistema {TargetSystemId} (Code: {Code}).",
            idUser,
            effectiveSystemId,
            SanitizeForLog(sysUsrResult.Code));

        var statusCode = notFoundOnMissing ? StatusCodes.Status404NotFound : StatusCodes.Status422UnprocessableEntity;
        return (
            statusCode,
            new BackendErrorDto(statusCode, "El usuario solicitado no existe o no se encuentra vinculado al sistema seleccionado."));
    }

    private int ResolveEffectiveSystemId(int? _) => _options.SystemNumericId;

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

    private static UserSearchItemDto MapToSearchItemDto(UserDetailResponse item)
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

    private static UserSystemAssignmentItemDto MapToSystemAssignmentDto(MicroIdUserSystemItemResponse item)
    {
        return new UserSystemAssignmentItemDto
        {
            IdSystem = item.IdSystem,
            Alias = item.Alias,
            Name = item.Name,
            Status = item.Status
        };
    }

    private static UserRoleAssignmentItemDto MapToRoleAssignmentDto(MicroIdUserRoleItemResponse item)
    {
        return new UserRoleAssignmentItemDto
        {
            IdRole = item.IdRole,
            IdSystem = item.IdSystem,
            Codename = item.Codename,
            Name = item.Name,
            Description = item.Description,
            IsAdmin = item.IsAdmin,
            Status = item.Status
        };
    }

    private static UserRoleAssignmentItemDto MapToRoleAssignmentDto(MicroIdRoleDetailResponse item)
    {
        return new UserRoleAssignmentItemDto
        {
            IdRole = item.IdRole,
            IdSystem = item.IdSystem,
            Codename = item.Codename,
            Name = item.Name,
            Description = item.Description,
            IsAdmin = item.IsAdmin,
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
