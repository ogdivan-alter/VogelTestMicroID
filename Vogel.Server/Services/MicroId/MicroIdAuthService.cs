using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vogel.Server.Configuration;
using Vogel.Server.Models.MicroId;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;

namespace Vogel.Server.Services.MicroId;

/// <summary>
/// Implementación del proveedor de autenticación y autorización BFF contra MicroID.
/// </summary>
public sealed class MicroIdAuthService : IAuthProviderService
{
    private const string SystemAdminModuleAction = "admsec/system";
    private const string SecurityLockedMessage = "El usuario se encuentra bloqueado por seguridad. Contacte al administrador del sistema.";
    private static readonly string[] AdminOnlySecurityModuleActions =
    [
        "admsec/priv",
        "admsec/role",
        "admsec/user"
    ];

    private readonly IMicroIdApiClient _apiClient;
    private readonly ISystemAdminAuthorizationService _systemAdminAuthorization;
    private readonly ILogger<MicroIdAuthService> _logger;

    [ActivatorUtilitiesConstructor]
    public MicroIdAuthService(
        IMicroIdApiClient apiClient,
        ISystemAdminAuthorizationService systemAdminAuthorization,
        ILogger<MicroIdAuthService> logger)
    {
        _apiClient = apiClient;
        _systemAdminAuthorization = systemAdminAuthorization;
        _logger = logger;
    }

    /// <summary>
    /// Constructor de compatibilidad para pruebas unitarias aisladas sin servicio de autorización admin inyectado (fail-closed).
    /// </summary>
    public MicroIdAuthService(
        IMicroIdApiClient apiClient,
        ILogger<MicroIdAuthService> logger)
        : this(
            apiClient,
            DenyAllSystemAdminAuthorizationService.Instance,
            logger)
    {
    }

    private sealed class DenyAllSystemAdminAuthorizationService : ISystemAdminAuthorizationService
    {
        public static readonly DenyAllSystemAdminAuthorizationService Instance = new();

        public Task<bool> IsMicroIdSystemAdminAsync(
            string token,
            string? username = null,
            CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task<SystemAdminAuthorizationResult> AuthorizeMicroIdSystemAdminAsync(
            string token,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new SystemAdminAuthorizationResult(
                false,
                StatusCodes.Status403Forbidden,
                new BackendErrorDto(StatusCodes.Status403Forbidden, "Acceso restringido exclusivamente a administradores del sistema MicroID.")));

        public Task<bool> IsConfiguredSystemAdminAsync(
            string token,
            string? username = null,
            CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task<SystemAdminAuthorizationResult> AuthorizeConfiguredSystemAdminAsync(
            string token,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new SystemAdminAuthorizationResult(
                false,
                StatusCodes.Status403Forbidden,
                new BackendErrorDto(StatusCodes.Status403Forbidden, "Acceso restringido exclusivamente a administradores del sistema.")));

        public Task<TargetSystemResolutionResult> AuthorizeAndResolveTargetSystemAsync(
            string token,
            int? requestedSystemId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new TargetSystemResolutionResult(
                false,
                StatusCodes.Status403Forbidden,
                null,
                new BackendErrorDto(StatusCodes.Status403Forbidden, "Acceso restringido exclusivamente a administradores del sistema.")));
    }

    public async Task<AuthLoginResult> LoginAsync(
        LoginRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var trimmedUsername = request.Username.Trim();
        var safeUsername = SanitizeForLog(trimmedUsername);

        var loginPayload = new MicroIdLoginRequest(
            Username: trimmedUsername,
            Credential: new LoginCredentialRequest(Secret: request.Password));

        var loginResult = await _apiClient.PostAsync<MicroIdLoginRequest, MicroIdLoginResponse>(
            "login",
            loginPayload,
            cancellationToken: cancellationToken);

        if (!loginResult.IsSuccess ||
            loginResult.Data is null ||
            string.IsNullOrWhiteSpace(loginResult.Data.Token))
        {
            var (statusCode, errorMessage) = MapLoginError(loginResult.Code, loginResult.StatusCode, loginResult.Message);
            _logger.LogWarning(
                "Autenticación MicroID rechazada para usuario '{Username}' (StatusCode: {StatusCode}, Code: {Code}).",
                safeUsername,
                statusCode,
                loginResult.Code);

            return new AuthLoginResult(false, statusCode, errorMessage, null, null);
        }

        var token = loginResult.Data.Token;
        var normalizedLock = UserLockStatus.Normalize(loginResult.Data.Locked);

        if (UserLockStatus.IsSecurityLocked(normalizedLock))
        {
            _logger.LogWarning(
                "Autenticación MicroID rechazada para usuario '{Username}': usuario bloqueado por seguridad (locked = S).",
                safeUsername);

            return new AuthLoginResult(
                false,
                StatusCodes.Status403Forbidden,
                SecurityLockedMessage,
                null,
                null);
        }

        if (UserLockStatus.IsPendingPasswordChange(normalizedLock))
        {
            var restrictedUser = new User
            {
                Username = trimmedUsername,
                Name = trimmedUsername,
                Avatar = string.Empty,
                TypeAuthentication = "INTERNA",
                AllowPasswordChange = true,
                BaseRole = "Único",
                IsMicroIdSystemAdmin = false,
                IsSystemAdmin = false,
                Locked = UserLockStatus.PendingPasswordChange,
                Privileges = new List<Privilege>()
            };

            _logger.LogInformation(
                "Autenticación MicroID en modo restringido (locked = P) para usuario '{Username}': requiere cambio obligatorio de contraseña.",
                safeUsername);

            return new AuthLoginResult(true, StatusCodes.Status200OK, string.Empty, restrictedUser, token);
        }

        if (!string.Equals(normalizedLock, UserLockStatus.None, StringComparison.Ordinal))
        {
            _logger.LogWarning(
                "Autenticación MicroID rechazada (fail-closed) para usuario '{Username}': estado de bloqueo no reconocido '{Locked}'.",
                safeUsername,
                SanitizeForLog(normalizedLock));

            return new AuthLoginResult(
                false,
                StatusCodes.Status403Forbidden,
                SecurityLockedMessage,
                null,
                null);
        }

        if (loginResult.Data.Privileges is null || loginResult.Data.Privileges.Count == 0)
        {
            _logger.LogWarning(
                "Acceso denegado en MicroID para usuario '{Username}': sin privilegios efectivos.",
                safeUsername);

            return new AuthLoginResult(
                false,
                StatusCodes.Status403Forbidden,
                "El usuario no cuenta con privilegios en el sistema",
                null,
                null);
        }

        var isMicroIdSystemAdmin = await _systemAdminAuthorization.IsMicroIdSystemAdminAsync(
            token,
            trimmedUsername,
            cancellationToken);

        var isSystemAdmin = isMicroIdSystemAdmin ||
            await _systemAdminAuthorization.IsConfiguredSystemAdminAsync(
                token,
                trimmedUsername,
                cancellationToken);

        var visiblePrivilegeNodes = FilterPrivilegesByAdminStatus(
            loginResult.Data.Privileges,
            isMicroIdSystemAdmin,
            isSystemAdmin).ToList();

        if (visiblePrivilegeNodes.Count == 0)
        {
            _logger.LogWarning(
                "Acceso denegado en MicroID para usuario '{Username}': sin privilegios efectivos tras aplicar política de administrador de sistema.",
                safeUsername);

            return new AuthLoginResult(
                false,
                StatusCodes.Status403Forbidden,
                "El usuario no cuenta con privilegios en el sistema",
                null,
                null);
        }

        // Enriquecer perfil mediante POST /user/get (con fallback seguro si falla)
        var (name, avatar, typeAuth, allowPasswordChange) =
            await TryGetUserProfileAsync(trimmedUsername, safeUsername, token, cancellationToken);

        var privileges = visiblePrivilegeNodes
            .Select((node, index) => MapToPrivilege(node, index + 1))
            .ToList();

        var user = new User
        {
            Username = trimmedUsername,
            Name = name,
            Avatar = avatar,
            TypeAuthentication = typeAuth,
            AllowPasswordChange = allowPasswordChange,
            BaseRole = "Único",
            IsMicroIdSystemAdmin = isMicroIdSystemAdmin,
            IsSystemAdmin = isSystemAdmin,
            Locked = UserLockStatus.None,
            Privileges = privileges
        };

        _logger.LogInformation(
            "Autenticación MicroID exitosa para usuario '{Username}' ({PrivilegeCount} privilegios, IsMicroIdSystemAdmin: {IsMicroIdAdmin}, IsSystemAdmin: {IsSystemAdmin}).",
            safeUsername,
            privileges.Count,
            isMicroIdSystemAdmin,
            isSystemAdmin);

        return new AuthLoginResult(true, StatusCodes.Status200OK, string.Empty, user, token);
    }

    public async Task<AuthPrivilegesResult> GetPrivilegesAsync(
        string bearerToken,
        string? username = null,
        CancellationToken cancellationToken = default)
    {
        var jwtUsername = ExtractUsernameFromJwt(bearerToken);
        if (!string.IsNullOrWhiteSpace(jwtUsername) &&
            !string.IsNullOrWhiteSpace(username) &&
            !string.Equals(jwtUsername, username.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return new AuthPrivilegesResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "El usuario solicitado no coincide con el sujeto del token de sesión."));
        }

        var effectiveUsername = !string.IsNullOrWhiteSpace(jwtUsername)
            ? jwtUsername
            : username?.Trim();

        if (string.IsNullOrWhiteSpace(effectiveUsername))
        {
            return new AuthPrivilegesResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "No se pudo identificar al usuario desde el token de sesión."));
        }

        var safeUsername = SanitizeForLog(effectiveUsername);

        var authResult = await _apiClient.PostAsync<AuthValidateRequest, AuthValidateResponse>(
            "auth",
            new AuthValidateRequest(effectiveUsername),
            bearerToken: bearerToken,
            cancellationToken: cancellationToken);

        if (!authResult.IsSuccess || authResult.Data is null)
        {
            var (statusCode, errorMessage) = MapError(authResult.Code, authResult.StatusCode, authResult.Message);
            _logger.LogWarning(
                "Validación de privilegios MicroID (/auth) rechazada para usuario '{Username}' (StatusCode: {StatusCode}, Code: {Code}).",
                safeUsername,
                statusCode,
                authResult.Code);

            return new AuthPrivilegesResult(
                false,
                statusCode,
                null,
                new BackendErrorDto(statusCode, errorMessage));
        }

        var isMicroIdSystemAdmin = await _systemAdminAuthorization.IsMicroIdSystemAdminAsync(
            bearerToken,
            effectiveUsername,
            cancellationToken);

        var isSystemAdmin = isMicroIdSystemAdmin ||
            await _systemAdminAuthorization.IsConfiguredSystemAdminAsync(
                bearerToken,
                effectiveUsername,
                cancellationToken);

        var sourcePrivileges = authResult.Data.Privileges ?? Array.Empty<PrivilegeNodeDto>();
        var filteredPrivileges = FilterPrivilegesByAdminStatus(
            sourcePrivileges,
            isMicroIdSystemAdmin,
            isSystemAdmin);

        var items = filteredPrivileges
            .Select(node => new BackendPrivilegeItemDto(
                IdParent: node.IdParent,
                Id: node.IdPrivilege,
                Codename: node.Codename,
                Group: node.GroupName ?? string.Empty,
                Title: node.Title,
                Action: node.Action,
                Icon: node.Icon ?? string.Empty,
                Access: new BackendAccessDto(
                    Read: node.Access.Read,
                    Modify: node.Access.Modify,
                    Write: node.Access.Create,
                    Delete: node.Access.Delete,
                    Approve: node.Access.Approve,
                    Validate: node.Access.Validate,
                    Execute: node.Access.Execute)))
            .ToList();

        return new AuthPrivilegesResult(
            true,
            StatusCodes.Status200OK,
            new BackendPrivilegesResponseDto(effectiveUsername, items),
            null);
    }

    public async Task<AuthChangePasswordResult> ChangePasswordAsync(
        string? bearerToken,
        ChangePasswordRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var hasVerificationCode = !string.IsNullOrWhiteSpace(request.VerificationCode);

        if (string.IsNullOrWhiteSpace(bearerToken))
        {
            return new AuthChangePasswordResult(
                false,
                StatusCodes.Status401Unauthorized,
                new ChangePasswordResponseDto
                {
                    Success = false,
                    Message = "Token de sesión no proporcionado."
                });
        }

        if (!hasVerificationCode && string.IsNullOrWhiteSpace(request.CurrentPassword))
        {
            return new AuthChangePasswordResult(
                false,
                StatusCodes.Status400BadRequest,
                new ChangePasswordResponseDto
                {
                    Success = false,
                    Message = "La contraseña actual es requerida."
                });
        }

        var username = ExtractUsernameFromJwt(bearerToken);
        if (string.IsNullOrWhiteSpace(username))
        {
            return new AuthChangePasswordResult(
                false,
                StatusCodes.Status401Unauthorized,
                new ChangePasswordResponseDto
                {
                    Success = false,
                    Message = "Token de sesión inválido."
                });
        }

        var safeUsername = SanitizeForLog(username);

        // Anti-BOLA/IDOR: enviar username derivado exclusivamente del token Bearer autenticado,
        // sin invocar /user/get (que MicroID bloquea con 403 ERR_USER_LOCKED cuando locked = 'P').
        var changePayload = new MicroIdChangePasswordRequest(
            Username: username,
            CurrentPassword: request.CurrentPassword,
            VerificationCode: request.VerificationCode,
            NewPassword: request.NewPassword);

        var changeResult = await _apiClient.PostAsync<MicroIdChangePasswordRequest, MicroIdChangePasswordResponse>(
            "user/changepw",
            changePayload,
            bearerToken: hasVerificationCode ? null : bearerToken,
            cancellationToken: cancellationToken);

        if (!changeResult.IsSuccess)
        {
            var (statusCode, errorMessage) = MapChangePasswordError(
                changeResult.Code,
                changeResult.StatusCode,
                changeResult.Message);

            _logger.LogWarning(
                "Cambio de contraseña rechazado en MicroID para '{Username}' (StatusCode: {StatusCode}, Code: {Code}).",
                safeUsername,
                statusCode,
                changeResult.Code);

            return new AuthChangePasswordResult(
                false,
                statusCode,
                new ChangePasswordResponseDto
                {
                    Success = false,
                    Message = errorMessage
                });
        }

        _logger.LogInformation(
            "Contraseña actualizada exitosamente en MicroID para '{Username}'.",
            safeUsername);

        return new AuthChangePasswordResult(
            true,
            StatusCodes.Status200OK,
            new ChangePasswordResponseDto
            {
                Success = true,
                Message = "Contraseña actualizada exitosamente."
            });
    }

    private async Task<(string Name, string Avatar, string TypeAuthentication, bool AllowPasswordChange)>
        TryGetUserProfileAsync(
            string username,
            string safeUsername,
            string bearerToken,
            CancellationToken cancellationToken)
    {
        try
        {
            var userResult = await _apiClient.PostAsync<GetUserRequest, UserDetailResponse>(
                "user/get",
                new GetUserRequest(Username: username),
                bearerToken: bearerToken,
                cancellationToken: cancellationToken);

            if (userResult.IsSuccess && userResult.Data is not null)
            {
                var detail = userResult.Data;
                var fullName = $"{detail.FirstName} {detail.LastName}".Trim();
                var displayName = !string.IsNullOrWhiteSpace(fullName)
                    ? fullName
                    : (!string.IsNullOrWhiteSpace(detail.Alias) ? detail.Alias : username);

                var typeAuth = string.Equals(detail.Sysauth, "self", StringComparison.OrdinalIgnoreCase)
                    ? "INTERNA"
                    : "EXTERNA";

                var allowPasswordChange = string.Equals(typeAuth, "INTERNA", StringComparison.Ordinal);

                return (displayName, detail.Avatar ?? string.Empty, typeAuth, allowPasswordChange);
            }

            _logger.LogWarning(
                "No se pudo enriquecer perfil vía /user/get para '{Username}' (Code: {Code}). Usando valores por defecto.",
                safeUsername,
                userResult.Code);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Excepción al consultar /user/get para '{Username}'. Usando valores de perfil por defecto.",
                safeUsername);
        }

        return (username, string.Empty, "INTERNA", true);
    }

    private static Privilege MapToPrivilege(PrivilegeNodeDto node, int order) => new()
    {
        Id = node.IdPrivilege,
        IdParent = node.IdParent,
        Codename = node.Codename,
        Group = node.GroupName ?? string.Empty,
        Title = node.Title,
        Action = node.Action,
        Icon = node.Icon ?? string.Empty,
        Order = order,
        Access = new PrivilegeAccess
        {
            Create = node.Access.Create,
            Modify = node.Access.Modify,
            Read = node.Access.Read,
            Delete = node.Access.Delete,
            Validate = node.Access.Validate,
            Execute = node.Access.Execute,
            Approve = node.Access.Approve
        }
    };

    private static IEnumerable<PrivilegeNodeDto> FilterPrivilegesByAdminStatus(
        IEnumerable<PrivilegeNodeDto> source,
        bool isMicroIdSystemAdmin,
        bool isSystemAdmin) =>
        source.Where(node =>
            (isMicroIdSystemAdmin || !IsSystemAdminModuleAction(node.Action)) &&
            (isSystemAdmin || !IsAdminOnlySecurityModuleAction(node.Action)));

    private static bool IsSystemAdminModuleAction(string? action)
    {
        if (string.IsNullOrWhiteSpace(action))
        {
            return false;
        }

        var normalized = action.Trim().Trim('/');
        return string.Equals(normalized, SystemAdminModuleAction, StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith($"{SystemAdminModuleAction}/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAdminOnlySecurityModuleAction(string? action)
    {
        if (string.IsNullOrWhiteSpace(action))
        {
            return false;
        }

        var normalized = action.Trim().Trim('/');
        return AdminOnlySecurityModuleActions.Any(restricted =>
            string.Equals(normalized, restricted, StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith($"{restricted}/", StringComparison.OrdinalIgnoreCase));
    }

    private static (int StatusCode, string Message) MapLoginError(
        string code,
        HttpStatusCode httpStatus,
        string rawMessage)
    {
        return code switch
        {
            MicroIdResponseCodes.AuthFailed => (StatusCodes.Status401Unauthorized, "Usuario o Clave incorrectos"),
            MicroIdResponseCodes.UserLocked => (StatusCodes.Status403Forbidden, SecurityLockedMessage),
            MicroIdResponseCodes.InactiveMaster or MicroIdResponseCodes.SystemMismatch =>
                ((int)httpStatus is >= 400 and < 500 ? (int)httpStatus : StatusCodes.Status403Forbidden, rawMessage),
            MicroIdResponseCodes.EmptyEffectiveList =>
                (StatusCodes.Status403Forbidden, "El usuario no cuenta con privilegios en el sistema"),
            MicroIdResponseCodes.IdpCommunication or MicroIdResponseCodes.InternalServer =>
                (StatusCodes.Status502BadGateway, "Error de comunicación con el servicio de identidad."),
            _ => ((int)httpStatus >= 400 ? (int)httpStatus : StatusCodes.Status401Unauthorized,
                string.IsNullOrWhiteSpace(rawMessage) ? "Usuario o Clave incorrectos" : rawMessage)
        };
    }

    private static (int StatusCode, string Message) MapChangePasswordError(
        string code,
        HttpStatusCode httpStatus,
        string rawMessage)
    {
        return code switch
        {
            MicroIdResponseCodes.PasswordPolicy =>
                (StatusCodes.Status400BadRequest, string.IsNullOrWhiteSpace(rawMessage) ? "La nueva contraseña no cumple la política de seguridad." : rawMessage),
            MicroIdResponseCodes.IncompatibleSysauth =>
                (StatusCodes.Status400BadRequest, string.IsNullOrWhiteSpace(rawMessage) ? "El usuario no tiene habilitado el cambio de contraseña local." : rawMessage),
            MicroIdResponseCodes.AuthFailed =>
                (StatusCodes.Status401Unauthorized, string.IsNullOrWhiteSpace(rawMessage) ? "Credenciales actuales inválidas o sesión expirada." : rawMessage),
            MicroIdResponseCodes.UserLocked =>
                (StatusCodes.Status403Forbidden, SecurityLockedMessage),
            MicroIdResponseCodes.IdpCommunication or MicroIdResponseCodes.InternalServer =>
                (StatusCodes.Status502BadGateway, "Error de comunicación con el servicio de identidad."),
            _ => ((int)httpStatus >= 400 ? (int)httpStatus : StatusCodes.Status400BadRequest, rawMessage)
        };
    }

    private static (int StatusCode, string Message) MapError(
        string code,
        HttpStatusCode httpStatus,
        string rawMessage)
    {
        return code switch
        {
            MicroIdResponseCodes.AuthFailed =>
                (StatusCodes.Status401Unauthorized, string.IsNullOrWhiteSpace(rawMessage) ? "Sesión inválida o expirada." : rawMessage),
            MicroIdResponseCodes.UserLocked =>
                (StatusCodes.Status403Forbidden, "El usuario se encuentra bloqueado y no puede acceder a este recurso."),
            MicroIdResponseCodes.InactiveMaster or MicroIdResponseCodes.SystemMismatch or MicroIdResponseCodes.EmptyEffectiveList =>
                (StatusCodes.Status403Forbidden, rawMessage),
            MicroIdResponseCodes.IdpCommunication or MicroIdResponseCodes.InternalServer =>
                (StatusCodes.Status502BadGateway, "Error de comunicación con el servicio de identidad."),
            _ => ((int)httpStatus >= 400 ? (int)httpStatus : StatusCodes.Status401Unauthorized, rawMessage)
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
