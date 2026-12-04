using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;
using Vogel.Shared.Services;

namespace Vogel.Server.Services;

/// <summary>
/// Implementación local de <see cref="IAuthProviderService"/> basada en <see cref="IMockDataService"/>.
/// </summary>
public sealed class MockAuthProviderService : IAuthProviderService
{
    private const string SystemAdminModuleAction = "admsec/system";
    private static readonly string[] AdminOnlySecurityModuleActions =
    [
        "admsec/priv",
        "admsec/role",
        "admsec/user"
    ];

    private readonly IMockDataService _mockDataService;
    private readonly MockSessionStore _sessionStore;
    private readonly ISystemAdminAuthorizationService _systemAdminAuthorization;
    private readonly ILogger<MockAuthProviderService> _logger;

    [ActivatorUtilitiesConstructor]
    public MockAuthProviderService(
        IMockDataService mockDataService,
        MockSessionStore sessionStore,
        ISystemAdminAuthorizationService systemAdminAuthorization,
        ILogger<MockAuthProviderService> logger)
    {
        _mockDataService = mockDataService;
        _sessionStore = sessionStore;
        _systemAdminAuthorization = systemAdminAuthorization;
        _logger = logger;
    }

    /// <summary>
    /// Constructor de compatibilidad para pruebas unitarias con MockSessionStore explícito.
    /// </summary>
    public MockAuthProviderService(
        IMockDataService mockDataService,
        MockSessionStore sessionStore,
        ILogger<MockAuthProviderService> logger)
        : this(
            mockDataService,
            sessionStore,
            new MockSystemAdminAuthorizationService(
                mockDataService,
                sessionStore,
                NullLogger<MockSystemAdminAuthorizationService>.Instance),
            logger)
    {
    }

    /// <summary>
    /// Constructor de compatibilidad para pruebas unitarias heredadas.
    /// </summary>
    public MockAuthProviderService(
        IMockDataService mockDataService,
        ILogger<MockAuthProviderService> logger)
        : this(mockDataService, new MockSessionStore(), logger)
    {
    }

    public async Task<AuthLoginResult> LoginAsync(
        LoginRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var safeUsername = SanitizeForLog(request.Username);
        var mockResult = await _mockDataService.AuthenticateAsync(request);

        if (!mockResult.Success || mockResult.User == null)
        {
            if (string.Equals(mockResult.Message, MockDataService.SecurityLockedMessage, StringComparison.Ordinal))
            {
                _logger.LogWarning("Autenticación rechazada (Mock BFF) para usuario '{Username}': bloqueado por seguridad.", safeUsername);
                return new AuthLoginResult(
                    false,
                    StatusCodes.Status403Forbidden,
                    MockDataService.SecurityLockedMessage,
                    null,
                    null);
            }

            _logger.LogWarning("Autenticación fallida (Mock BFF) para usuario '{Username}'.", safeUsername);
            return new AuthLoginResult(
                false,
                StatusCodes.Status401Unauthorized,
                mockResult.Message ?? "Usuario o Clave incorrectos",
                null,
                null);
        }

        var normalizedLock = UserLockStatus.Normalize(mockResult.User.Locked);

        if (UserLockStatus.IsSecurityLocked(normalizedLock))
        {
            _logger.LogWarning("Autenticación rechazada (Mock BFF) para usuario '{Username}': bloqueado por seguridad.", safeUsername);
            return new AuthLoginResult(
                false,
                StatusCodes.Status403Forbidden,
                MockDataService.SecurityLockedMessage,
                null,
                null);
        }

        if (!UserLockStatus.IsPendingPasswordChange(normalizedLock) &&
            !string.Equals(normalizedLock, UserLockStatus.None, StringComparison.Ordinal))
        {
            _logger.LogWarning(
                "Autenticación rechazada (Mock BFF, fail-closed) para usuario '{Username}': estado de bloqueo no reconocido '{Locked}'.",
                safeUsername,
                SanitizeForLog(normalizedLock));
            return new AuthLoginResult(
                false,
                StatusCodes.Status403Forbidden,
                MockDataService.SecurityLockedMessage,
                null,
                null);
        }

        var mockToken = $"vogel.mock_session_token.{Guid.NewGuid():N}";
        _sessionStore.RegisterSession(mockToken, mockResult.User.Username);

        if (UserLockStatus.IsPendingPasswordChange(normalizedLock))
        {
            mockResult.User.Locked = UserLockStatus.PendingPasswordChange;
            mockResult.User.Privileges = new List<Privilege>();
            mockResult.User.IsMicroIdSystemAdmin = false;
            mockResult.User.IsSystemAdmin = false;
            mockResult.User.AllowPasswordChange = true;
            mockResult.User.TypeAuthentication = "INTERNA";

            _logger.LogInformation(
                "Autenticación en modo restringido (Mock BFF, locked = P) para usuario '{Username}': requiere cambio obligatorio de contraseña.",
                safeUsername);

            return new AuthLoginResult(
                true,
                StatusCodes.Status200OK,
                string.Empty,
                mockResult.User,
                mockToken);
        }

        var isMicroIdSystemAdmin = await _systemAdminAuthorization.IsMicroIdSystemAdminAsync(
            mockToken,
            mockResult.User.Username,
            cancellationToken);

        var isSystemAdmin = isMicroIdSystemAdmin ||
            await _systemAdminAuthorization.IsConfiguredSystemAdminAsync(
                mockToken,
                mockResult.User.Username,
                cancellationToken);

        mockResult.User.IsMicroIdSystemAdmin = isMicroIdSystemAdmin;
        mockResult.User.IsSystemAdmin = isSystemAdmin;
        if (mockResult.User.Privileges is not null)
        {
            mockResult.User.Privileges = mockResult.User.Privileges
                .Where(p =>
                    (isMicroIdSystemAdmin || !IsSystemAdminModuleAction(p.Action)) &&
                    (isSystemAdmin || !IsAdminOnlySecurityModuleAction(p.Action)))
                .ToList();
        }

        _logger.LogInformation(
            "Autenticación exitosa (Mock BFF) para usuario '{Username}' (IsMicroIdSystemAdmin: {IsMicroIdAdmin}, IsSystemAdmin: {IsSystemAdmin}).",
            safeUsername,
            isMicroIdSystemAdmin,
            isSystemAdmin);

        return new AuthLoginResult(
            true,
            StatusCodes.Status200OK,
            string.Empty,
            mockResult.User,
            mockToken);
    }

    public async Task<AuthPrivilegesResult> GetPrivilegesAsync(
        string token,
        string? username = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new AuthPrivilegesResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (!_sessionStore.TryGetUsername(token, out var sessionUsername) ||
            string.IsNullOrWhiteSpace(sessionUsername))
        {
            _logger.LogWarning("Consulta de privilegios (Mock BFF) rechazada: sesión no válida o expirada.");
            return new AuthPrivilegesResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Sesión no válida o expirada."));
        }

        if (!string.IsNullOrWhiteSpace(username) &&
            !string.Equals(sessionUsername, username.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("Consulta de privilegios (Mock BFF) rechazada: discrepancia entre sesión activa y usuario solicitado.");
            return new AuthPrivilegesResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "El usuario solicitado no coincide con la sesión activa."));
        }

        var user = await _mockDataService.GetUserByUsernameAsync(sessionUsername);
        if (user is null)
        {
            _logger.LogWarning(
                "Consulta de privilegios (Mock BFF) rechazada: usuario '{Username}' no encontrado.",
                SanitizeForLog(sessionUsername));
            return new AuthPrivilegesResult(
                false,
                StatusCodes.Status401Unauthorized,
                null,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Sesión no válida o expirada."));
        }

        if (user.IsSecurityLocked || user.IsPendingPasswordChange)
        {
            var normalizedLock = UserLockStatus.Normalize(user.Locked);
            _logger.LogWarning(
                "Consulta de privilegios (Mock BFF) rechazada para usuario '{Username}': usuario en estado de bloqueo '{Locked}'.",
                SanitizeForLog(sessionUsername),
                normalizedLock);

            var lockMessage = user.IsSecurityLocked
                ? MockDataService.SecurityLockedMessage
                : "El usuario se encuentra bloqueado y debe completar el cambio obligatorio de contraseña.";

            return new AuthPrivilegesResult(
                false,
                StatusCodes.Status403Forbidden,
                null,
                new BackendErrorDto(StatusCodes.Status403Forbidden, lockMessage));
        }

        var isMicroIdSystemAdmin = await _systemAdminAuthorization.IsMicroIdSystemAdminAsync(
            token,
            sessionUsername,
            cancellationToken);

        var isSystemAdmin = isMicroIdSystemAdmin ||
            await _systemAdminAuthorization.IsConfiguredSystemAdminAsync(
                token,
                sessionUsername,
                cancellationToken);

        var visiblePrivileges = (user.Privileges ?? new List<Privilege>())
            .Where(p =>
                (isMicroIdSystemAdmin || !IsSystemAdminModuleAction(p.Action)) &&
                (isSystemAdmin || !IsAdminOnlySecurityModuleAction(p.Action)));

        var privilegeItems = visiblePrivileges.Select(p => new BackendPrivilegeItemDto(
            p.IdParent,
            p.Id,
            p.Codename,
            p.Group ?? string.Empty,
            p.Title,
            p.Action,
            p.Icon ?? string.Empty,
            new BackendAccessDto(
                p.Access?.Read ?? false,
                p.Access?.Modify ?? false,
                p.Access?.Create ?? false,
                p.Access?.Delete ?? false,
                p.Access?.Approve ?? false,
                p.Access?.Validate ?? false,
                p.Access?.Execute ?? false)
        )).ToList();

        var responseDto = new BackendPrivilegesResponseDto(user.Username, privilegeItems);
        return new AuthPrivilegesResult(true, StatusCodes.Status200OK, responseDto, null);
    }

    public async Task<AuthChangePasswordResult> ChangePasswordAsync(
        string? token,
        ChangePasswordRequestDto request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(token))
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

        if (!_sessionStore.TryGetUsername(token, out var sessionUsername) ||
            string.IsNullOrWhiteSpace(sessionUsername))
        {
            _logger.LogWarning("Cambio de contraseña (Mock BFF) rechazado: sesión no válida o expirada.");
            return new AuthChangePasswordResult(
                false,
                StatusCodes.Status401Unauthorized,
                new ChangePasswordResponseDto
                {
                    Success = false,
                    Message = "Sesión no válida o expirada."
                });
        }

        if (string.IsNullOrWhiteSpace(request.CurrentPassword))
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

        if (string.IsNullOrWhiteSpace(request.NewPassword))
        {
            return new AuthChangePasswordResult(
                false,
                StatusCodes.Status400BadRequest,
                new ChangePasswordResponseDto
                {
                    Success = false,
                    Message = "La nueva contraseña es requerida."
                });
        }

        var currentUser = await _mockDataService.GetUserByUsernameAsync(sessionUsername);
        var wasPendingPasswordChange = currentUser?.IsPendingPasswordChange == true;

        var result = await _mockDataService.ChangePasswordAsync(
            sessionUsername,
            request.CurrentPassword,
            request.NewPassword);

        var safeUsername = SanitizeForLog(sessionUsername);
        if (!result.Success)
        {
            _logger.LogWarning(
                "Cambio de contraseña (Mock BFF) rechazado para usuario '{Username}' (StatusCode: {StatusCode}).",
                safeUsername,
                result.StatusCode);
        }
        else
        {
            if (wasPendingPasswordChange)
            {
                // Fail-closed: revocar de inmediato el token restringido en el servidor
                // para exigir un nuevo inicio de sesión tras la transición 'P' -> 'N'.
                _sessionStore.RemoveSession(token);
            }

            _logger.LogInformation(
                "Contraseña actualizada exitosamente (Mock BFF) para usuario '{Username}'.",
                safeUsername);
        }

        return new AuthChangePasswordResult(
            result.Success,
            result.StatusCode,
            new ChangePasswordResponseDto
            {
                Success = result.Success,
                Message = result.Message
            });
    }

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

    public Task LogoutAsync(string? token, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(token))
        {
            _sessionStore.RemoveSession(token);
        }

        return Task.CompletedTask;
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
