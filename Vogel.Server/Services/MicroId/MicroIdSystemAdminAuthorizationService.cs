using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Vogel.Server.Configuration;
using Vogel.Server.Models.MicroId;
using Vogel.Shared.DTOs;

namespace Vogel.Server.Services.MicroId;

/// <summary>
/// Implementación de <see cref="ISystemAdminAuthorizationService"/> para modo Api (MicroID).
/// Aplica validación estricta fail-closed exigiendo simultáneamente:
/// 1) Instancia configurada contra el sistema base MICROID (SystemId == "MICROID" y SystemNumericId == 1).
/// 2) Token JWT activo y validado criptográficamente en servidor por MicroID (POST /auth).
/// 3) Usuario activo en MicroID (POST /user/get) con al menos un rol activo is_admin = true
///    asociado al sistema MICROID (id_system = 1) consultado en tiempo real mediante POST /user/listrole.
/// </summary>
public sealed class MicroIdSystemAdminAuthorizationService : ISystemAdminAuthorizationService
{
    private const string MicroIdSystemAlias = "MICROID";
    private const int MicroIdSystemNumericId = 1;
    private const string ForbiddenMessage = "Acceso restringido exclusivamente a administradores del sistema MicroID.";
    private const string ConfiguredSystemForbiddenMessage = "Acceso restringido exclusivamente a administradores del sistema.";

    private readonly IMicroIdApiClient _apiClient;
    private readonly IOptions<MicroIdOptions> _options;
    private readonly ILogger<MicroIdSystemAdminAuthorizationService> _logger;

    public MicroIdSystemAdminAuthorizationService(
        IMicroIdApiClient apiClient,
        IOptions<MicroIdOptions> options,
        ILogger<MicroIdSystemAdminAuthorizationService> logger)
    {
        _apiClient = apiClient;
        _options = options;
        _logger = logger;
    }

    public async Task<bool> IsMicroIdSystemAdminAsync(
        string token,
        string? username = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var opts = _options.Value;
        if (!IsConfiguredForMicroIdBaseSystem(opts))
        {
            return false;
        }

        var jwtUsername = ExtractUsernameFromJwt(token);
        if (!string.IsNullOrWhiteSpace(jwtUsername) &&
            !string.IsNullOrWhiteSpace(username) &&
            !string.Equals(jwtUsername, username.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning(
                "Discrepancia detectada entre el sujeto del JWT y el username recibido al evaluar IsMicroIdSystemAdminAsync. Acceso denegado (fail-closed).");
            return false;
        }

        var effectiveUsername = !string.IsNullOrWhiteSpace(jwtUsername)
            ? jwtUsername
            : username?.Trim();

        if (string.IsNullOrWhiteSpace(effectiveUsername))
        {
            return false;
        }

        var safeUsername = SanitizeForLog(effectiveUsername);

        try
        {
            var authResult = await _apiClient.PostAsync<AuthValidateRequest, AuthValidateResponse>(
                "auth",
                new AuthValidateRequest(effectiveUsername),
                bearerToken: token,
                cancellationToken: cancellationToken);

            if (!authResult.IsSuccess || authResult.Data is null)
            {
                _logger.LogWarning(
                    "Validación /auth en MicroID rechazada al verificar condición de administrador para '{Username}' (Code: {Code}).",
                    safeUsername,
                    SanitizeForLog(authResult.Code));
                return false;
            }

            var roleCheck = await EvaluateSystemAdminRoleAsync(token, effectiveUsername, MicroIdSystemNumericId, cancellationToken);
            return roleCheck.IsAdmin;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Excepción al validar condición de administrador en MicroID para '{Username}'. Retornando false (fail-closed).",
                safeUsername);
            return false;
        }
    }

    public async Task<bool> IsConfiguredSystemAdminAsync(
        string token,
        string? username = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var opts = _options.Value;
        if (opts is null || opts.SystemNumericId <= 0)
        {
            return false;
        }

        var jwtUsername = ExtractUsernameFromJwt(token);
        if (!string.IsNullOrWhiteSpace(jwtUsername) &&
            !string.IsNullOrWhiteSpace(username) &&
            !string.Equals(jwtUsername, username.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning(
                "Discrepancia detectada entre el sujeto del JWT y el username recibido al evaluar IsConfiguredSystemAdminAsync. Acceso denegado (fail-closed).");
            return false;
        }

        var effectiveUsername = !string.IsNullOrWhiteSpace(jwtUsername)
            ? jwtUsername
            : username?.Trim();

        if (string.IsNullOrWhiteSpace(effectiveUsername))
        {
            return false;
        }

        var safeUsername = SanitizeForLog(effectiveUsername);

        try
        {
            var authResult = await _apiClient.PostAsync<AuthValidateRequest, AuthValidateResponse>(
                "auth",
                new AuthValidateRequest(effectiveUsername),
                bearerToken: token,
                cancellationToken: cancellationToken);

            if (!authResult.IsSuccess || authResult.Data is null)
            {
                _logger.LogWarning(
                    "Validación /auth en MicroID rechazada al verificar rol administrador de sistema para '{Username}' (Code: {Code}).",
                    safeUsername,
                    SanitizeForLog(authResult.Code));
                return false;
            }

            var roleCheck = await EvaluateSystemAdminRoleAsync(token, effectiveUsername, opts.SystemNumericId, cancellationToken);
            return roleCheck.IsAdmin;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Excepción al validar rol administrador en el sistema {SystemId} para '{Username}'. Retornando false (fail-closed).",
                opts.SystemNumericId,
                safeUsername);
            return false;
        }
    }

    public Task<SystemAdminAuthorizationResult> AuthorizeMicroIdSystemAdminAsync(
        string token,
        CancellationToken cancellationToken = default) =>
        AuthorizeSystemAdminInternalAsync(token, requireBaseMicroIdSystem: true, cancellationToken);

    public Task<SystemAdminAuthorizationResult> AuthorizeMicroIdSystemManagementSessionAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return Task.FromResult(new SystemAdminAuthorizationResult(
                false,
                StatusCodes.Status401Unauthorized,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado.")));
        }

        if (!string.Equals(_options.Value?.SystemId?.Trim(), MicroIdSystemAlias, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning(
                "Acceso denegado (403) a gestión multi-sistema: la instancia configurada '{SystemId}' no corresponde al sistema base MICROID.",
                SanitizeForLog(_options.Value?.SystemId));

            return Task.FromResult(Forbidden(ForbiddenMessage));
        }

        return AuthorizeMicroIdSystemAdminAsync(token, cancellationToken);
    }

    public Task<SystemAdminAuthorizationResult> AuthorizeConfiguredSystemAdminAsync(
        string token,
        CancellationToken cancellationToken = default) =>
        AuthorizeSystemAdminInternalAsync(token, requireBaseMicroIdSystem: false, cancellationToken);

    public async Task<TargetSystemResolutionResult> AuthorizeAndResolveTargetSystemAsync(
        string token,
        int? requestedSystemId,
        CancellationToken cancellationToken = default)
    {
        var adminAuth = await AuthorizeConfiguredSystemAdminAsync(token, cancellationToken);
        if (!adminAuth.IsAuthorized)
        {
            return new TargetSystemResolutionResult(false, adminAuth.StatusCode, null, adminAuth.Error);
        }

        if (!requestedSystemId.HasValue)
        {
            return new TargetSystemResolutionResult(true, StatusCodes.Status200OK, null, null);
        }

        if (requestedSystemId.Value <= 0)
        {
            return new TargetSystemResolutionResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El sistema seleccionado no es válido."));
        }

        var configuredSystemId = _options.Value?.SystemNumericId ?? 0;
        if (requestedSystemId.Value == configuredSystemId)
        {
            return new TargetSystemResolutionResult(true, StatusCodes.Status200OK, configuredSystemId, null);
        }

        var isMicroIdAdmin = await IsMicroIdSystemAdminAsync(token, null, cancellationToken);
        if (!isMicroIdAdmin)
        {
            _logger.LogWarning(
                "Anti-BOLA/IDOR bloqueado (403): usuario no administrador de MicroID intentó operar sobre el sistema {RequestedSystemId} (sistema configurado: {ConfiguredSystemId}).",
                requestedSystemId.Value,
                configuredSystemId);

            return new TargetSystemResolutionResult(
                false,
                StatusCodes.Status403Forbidden,
                null,
                new BackendErrorDto(
                    StatusCodes.Status403Forbidden,
                    "Solo los administradores del sistema MicroID pueden operar sobre otros sistemas."));
        }

        return new TargetSystemResolutionResult(true, StatusCodes.Status200OK, requestedSystemId.Value, null);
    }

    private async Task<SystemAdminAuthorizationResult> AuthorizeSystemAdminInternalAsync(
        string token,
        bool requireBaseMicroIdSystem,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new SystemAdminAuthorizationResult(
                false,
                StatusCodes.Status401Unauthorized,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        var jwtUsername = ExtractUsernameFromJwt(token);
        if (string.IsNullOrWhiteSpace(jwtUsername))
        {
            _logger.LogWarning("Autorización Admin rechazada (401): no fue posible extraer el sujeto del token.");
            return new SystemAdminAuthorizationResult(
                false,
                StatusCodes.Status401Unauthorized,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión inválido."));
        }

        var safeUsername = SanitizeForLog(jwtUsername);

        MicroIdApiResult<AuthValidateResponse> authResult;
        try
        {
            authResult = await _apiClient.PostAsync<AuthValidateRequest, AuthValidateResponse>(
                "auth",
                new AuthValidateRequest(jwtUsername),
                bearerToken: token,
                cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error de comunicación con MicroID al autorizar administrador de sistema para '{Username}'. Acceso denegado (fail-closed).",
                safeUsername);

            return new SystemAdminAuthorizationResult(
                false,
                StatusCodes.Status502BadGateway,
                new BackendErrorDto(StatusCodes.Status502BadGateway, "No fue posible validar la sesión contra el servicio de identidad."));
        }

        if (!authResult.IsSuccess || authResult.Data is null)
        {
            var (statusCode, errorMessage) = MapAuthError(authResult.Code, authResult.StatusCode, authResult.Message);
            _logger.LogWarning(
                "Validación /auth en MicroID rechazada durante autorización administrativa para '{Username}' (HTTP {StatusCode}, Code: {Code}).",
                safeUsername,
                statusCode,
                SanitizeForLog(authResult.Code));

            return new SystemAdminAuthorizationResult(
                false,
                statusCode,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var opts = _options.Value;
        int targetSystemId;
        if (requireBaseMicroIdSystem)
        {
            if (!IsConfiguredForMicroIdBaseSystem(opts))
            {
                _logger.LogWarning(
                    "Acceso denegado (403) al módulo de sistemas para usuario '{Username}': la instancia no apunta al sistema base MICROID.",
                    safeUsername);

                return Forbidden(ForbiddenMessage);
            }

            targetSystemId = MicroIdSystemNumericId;
        }
        else
        {
            if (opts is null || opts.SystemNumericId <= 0)
            {
                return Forbidden(ConfiguredSystemForbiddenMessage);
            }

            targetSystemId = opts.SystemNumericId;
        }

        try
        {
            var roleCheck = await EvaluateSystemAdminRoleAsync(token, jwtUsername, targetSystemId, cancellationToken);
            if (roleCheck.IsAdmin)
            {
                return new SystemAdminAuthorizationResult(true, StatusCodes.Status200OK, null);
            }

            if (roleCheck.IsBackendFailure)
            {
                return new SystemAdminAuthorizationResult(
                    false,
                    StatusCodes.Status502BadGateway,
                    new BackendErrorDto(StatusCodes.Status502BadGateway, "No fue posible verificar los roles administrativos en el servicio de identidad."));
            }

            _logger.LogWarning(
                "Acceso denegado (403) al módulo administrativo para usuario '{Username}': no posee un rol activo de administrador en el sistema {SystemId}.",
                safeUsername,
                targetSystemId);

            return Forbidden(requireBaseMicroIdSystem ? ForbiddenMessage : ConfiguredSystemForbiddenMessage);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Error de comunicación con MicroID al consultar roles de '{Username}' vía /user/listrole. Acceso denegado (fail-closed).",
                safeUsername);

            return new SystemAdminAuthorizationResult(
                false,
                StatusCodes.Status502BadGateway,
                new BackendErrorDto(StatusCodes.Status502BadGateway, "No fue posible verificar los roles administrativos en el servicio de identidad."));
        }
    }

    private async Task<(bool IsAdmin, bool IsBackendFailure)> EvaluateSystemAdminRoleAsync(
        string token,
        string username,
        int targetSystemId,
        CancellationToken cancellationToken)
    {
        var safeUsername = SanitizeForLog(username);

        var userResult = await _apiClient.PostAsync<GetUserRequest, UserDetailResponse>(
            "user/get",
            new GetUserRequest(Username: username),
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!userResult.IsSuccess || userResult.Data is null)
        {
            var isBackendFailure = IsServerOrIdpFailure(userResult.Code, userResult.StatusCode);
            _logger.LogWarning(
                "No fue posible resolver el usuario '{Username}' vía /user/get al validar rol admin en sistema {SystemId} (HTTP {StatusCode}, Code: {Code}).",
                safeUsername,
                targetSystemId,
                (int)userResult.StatusCode,
                SanitizeForLog(userResult.Code));
            return (false, isBackendFailure);
        }

        if (userResult.Data.IdUser <= 0 ||
            !string.Equals(userResult.Data.Status, "A", StringComparison.OrdinalIgnoreCase))
        {
            return (false, false);
        }

        var rolesResult = await _apiClient.PostAsync<MicroIdListUserRolesRequest, MicroIdListUserRolesResponse>(
            "user/listrole",
            new MicroIdListUserRolesRequest(
                IdSystem: targetSystemId,
                IdUser: userResult.Data.IdUser,
                Filter: new MicroIdListUserRolesFilter(Status: "A", IsAdmin: true)),
            bearerToken: token,
            cancellationToken: cancellationToken);

        if (!rolesResult.IsSuccess || rolesResult.Data is null)
        {
            var isBackendFailure = IsServerOrIdpFailure(rolesResult.Code, rolesResult.StatusCode);
            _logger.LogWarning(
                "No fue posible consultar roles en sistema {SystemId} vía /user/listrole para '{Username}' (UserId: {UserId}, HTTP {StatusCode}, Code: {Code}).",
                targetSystemId,
                safeUsername,
                userResult.Data.IdUser,
                (int)rolesResult.StatusCode,
                SanitizeForLog(rolesResult.Code));
            return (false, isBackendFailure);
        }

        var hasActiveAdminRole = rolesResult.Data.Items is { Count: > 0 } &&
            rolesResult.Data.Items.Any(role =>
                role.IdSystem == targetSystemId &&
                role.IsAdmin &&
                string.Equals(role.Status, "A", StringComparison.OrdinalIgnoreCase));

        return (hasActiveAdminRole, false);
    }

    private static bool IsConfiguredForMicroIdBaseSystem(MicroIdOptions? opts) =>
        opts is not null &&
        opts.SystemNumericId == MicroIdSystemNumericId &&
        string.Equals(opts.SystemId?.Trim(), MicroIdSystemAlias, StringComparison.OrdinalIgnoreCase);

    private static bool IsServerOrIdpFailure(string code, HttpStatusCode statusCode) =>
        (int)statusCode >= 500 ||
        string.Equals(code, MicroIdResponseCodes.IdpCommunication, StringComparison.Ordinal) ||
        string.Equals(code, MicroIdResponseCodes.InternalServer, StringComparison.Ordinal);

    private static SystemAdminAuthorizationResult Forbidden(string message) =>
        new(
            false,
            StatusCodes.Status403Forbidden,
            new BackendErrorDto(StatusCodes.Status403Forbidden, message));

    private static (int StatusCode, string Message) MapAuthError(
        string code,
        HttpStatusCode httpStatus,
        string rawMessage)
    {
        return code switch
        {
            MicroIdResponseCodes.AuthFailed =>
                (StatusCodes.Status401Unauthorized, "Sesión inválida o expirada."),
            MicroIdResponseCodes.InactiveMaster or MicroIdResponseCodes.SystemMismatch or MicroIdResponseCodes.EmptyEffectiveList =>
                (StatusCodes.Status403Forbidden, ForbiddenMessage),
            MicroIdResponseCodes.IdpCommunication or MicroIdResponseCodes.InternalServer =>
                (StatusCodes.Status502BadGateway, "Error de comunicación con el servicio de identidad."),
            _ => ((int)httpStatus is >= 400 and <= 599 ? (int)httpStatus : StatusCodes.Status401Unauthorized,
                string.IsNullOrWhiteSpace(rawMessage) ? "Sesión inválida o expirada." : "No fue posible validar la sesión del usuario.")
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
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Replace("\r", string.Empty, StringComparison.Ordinal)
                    .Replace("\n", string.Empty, StringComparison.Ordinal);
    }
}
