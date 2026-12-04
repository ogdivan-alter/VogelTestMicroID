using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;
using Vogel.Shared.Services;

namespace Vogel.Server.Services;

/// <summary>
/// Implementación de <see cref="ISystemAdminAuthorizationService"/> para modo Mock.
/// Valida que el token corresponda a una sesión activa en <see cref="MockSessionStore"/> y evalúa
/// sobre <see cref="IMockDataService"/> que el usuario posea al menos un rol activo con IsAdmin = true
/// vinculado al sistema base MICROID (IdSystem = 1).
/// </summary>
public sealed class MockSystemAdminAuthorizationService : ISystemAdminAuthorizationService
{
    private const string ForbiddenMessage = "Acceso restringido exclusivamente a administradores del sistema MicroID.";
    private const string ConfiguredSystemForbiddenMessage = "Acceso restringido exclusivamente a administradores del sistema.";

    private readonly IMockDataService _mockDataService;
    private readonly MockSessionStore _sessionStore;
    private readonly ILogger<MockSystemAdminAuthorizationService> _logger;
    private readonly int _configuredSystemId;

    public MockSystemAdminAuthorizationService(
        IMockDataService mockDataService,
        MockSessionStore sessionStore,
        ILogger<MockSystemAdminAuthorizationService> logger,
        int configuredSystemId = MockDataService.MicroIdBaseSystemId)
    {
        _mockDataService = mockDataService;
        _sessionStore = sessionStore;
        _logger = logger;
        _configuredSystemId = configuredSystemId;
    }

    public async Task<bool> IsMicroIdSystemAdminAsync(
        string token,
        string? username = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        if (!_sessionStore.TryGetUsername(token, out var sessionUsername) ||
            string.IsNullOrWhiteSpace(sessionUsername))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(username) &&
            !string.Equals(sessionUsername, username.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning(
                "Discrepancia entre usuario de sesión Mock y username informado en IsMicroIdSystemAdminAsync. Acceso denegado (fail-closed).");
            return false;
        }

        var user = await _mockDataService.GetUserByUsernameAsync(sessionUsername);
        if (user is null ||
            user.IsSecurityLocked ||
            user.IsPendingPasswordChange ||
            !string.Equals(UserLockStatus.Normalize(user.Locked), UserLockStatus.None, StringComparison.Ordinal))
        {
            return false;
        }

        return await _mockDataService.HasActiveMicroIdAdminRoleAsync(sessionUsername);
    }

    public async Task<bool> IsConfiguredSystemAdminAsync(
        string token,
        string? username = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(token) || _configuredSystemId <= 0)
        {
            return false;
        }

        if (!_sessionStore.TryGetUsername(token, out var sessionUsername) ||
            string.IsNullOrWhiteSpace(sessionUsername))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(username) &&
            !string.Equals(sessionUsername, username.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning(
                "Discrepancia entre usuario de sesión Mock y username informado en IsConfiguredSystemAdminAsync. Acceso denegado (fail-closed).");
            return false;
        }

        var user = await _mockDataService.GetUserByUsernameAsync(sessionUsername);
        if (user is null ||
            user.IsSecurityLocked ||
            user.IsPendingPasswordChange ||
            !string.Equals(UserLockStatus.Normalize(user.Locked), UserLockStatus.None, StringComparison.Ordinal))
        {
            return false;
        }

        return await _mockDataService.HasActiveSystemAdminRoleAsync(sessionUsername, _configuredSystemId);
    }

    public Task<SystemAdminAuthorizationResult> AuthorizeMicroIdSystemAdminAsync(
        string token,
        CancellationToken cancellationToken = default) =>
        AuthorizeInternalAsync(token, requireBaseMicroIdSystem: true, cancellationToken);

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

        if (_configuredSystemId != MockDataService.MicroIdBaseSystemId)
        {
            _logger.LogWarning(
                "Acceso denegado (Mock BFF 403) a gestión multi-sistema: el sistema configurado ({ConfiguredSystemId}) no corresponde al sistema base MICROID.",
                _configuredSystemId);

            return Task.FromResult(new SystemAdminAuthorizationResult(
                false,
                StatusCodes.Status403Forbidden,
                new BackendErrorDto(StatusCodes.Status403Forbidden, ForbiddenMessage)));
        }

        return AuthorizeMicroIdSystemAdminAsync(token, cancellationToken);
    }

    public Task<SystemAdminAuthorizationResult> AuthorizeConfiguredSystemAdminAsync(
        string token,
        CancellationToken cancellationToken = default) =>
        AuthorizeInternalAsync(token, requireBaseMicroIdSystem: false, cancellationToken);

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
            return new TargetSystemResolutionResult(true, StatusCodes.Status200OK, _configuredSystemId, null);
        }

        if (requestedSystemId.Value <= 0)
        {
            return new TargetSystemResolutionResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                new BackendErrorDto(StatusCodes.Status400BadRequest, "El sistema seleccionado no es válido."));
        }

        if (requestedSystemId.Value == _configuredSystemId)
        {
            return new TargetSystemResolutionResult(true, StatusCodes.Status200OK, _configuredSystemId, null);
        }

        var isMicroIdAdmin = await IsMicroIdSystemAdminAsync(token, null, cancellationToken);
        if (!isMicroIdAdmin)
        {
            _logger.LogWarning(
                "Anti-BOLA/IDOR bloqueado (Mock BFF 403): usuario no administrador de MicroID intentó operar sobre el sistema {RequestedSystemId} (sistema configurado: {ConfiguredSystemId}).",
                requestedSystemId.Value,
                _configuredSystemId);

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

    private async Task<SystemAdminAuthorizationResult> AuthorizeInternalAsync(
        string token,
        bool requireBaseMicroIdSystem,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(token))
        {
            return new SystemAdminAuthorizationResult(
                false,
                StatusCodes.Status401Unauthorized,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Token de sesión no proporcionado."));
        }

        if (!_sessionStore.TryGetUsername(token, out var sessionUsername) ||
            string.IsNullOrWhiteSpace(sessionUsername))
        {
            _logger.LogWarning("Autorización administrativa (Mock BFF) rechazada (401): sesión no válida o expirada.");
            return new SystemAdminAuthorizationResult(
                false,
                StatusCodes.Status401Unauthorized,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Sesión no válida o expirada."));
        }

        var safeUsername = SanitizeForLog(sessionUsername);
        var user = await _mockDataService.GetUserByUsernameAsync(sessionUsername);
        if (user is null)
        {
            _logger.LogWarning(
                "Autorización administrativa (Mock BFF) rechazada (401): usuario '{Username}' no encontrado.",
                safeUsername);
            return new SystemAdminAuthorizationResult(
                false,
                StatusCodes.Status401Unauthorized,
                new BackendErrorDto(StatusCodes.Status401Unauthorized, "Sesión no válida o expirada."));
        }

        if (user.IsSecurityLocked ||
            user.IsPendingPasswordChange ||
            !string.Equals(UserLockStatus.Normalize(user.Locked), UserLockStatus.None, StringComparison.Ordinal))
        {
            var normalizedLock = UserLockStatus.Normalize(user.Locked);
            _logger.LogWarning(
                "Autorización administrativa (Mock BFF) rechazada (403) para usuario '{Username}': estado de bloqueo '{Locked}'.",
                safeUsername,
                SanitizeForLog(normalizedLock));

            var lockMessage = user.IsSecurityLocked
                ? MockDataService.SecurityLockedMessage
                : "El usuario se encuentra bloqueado y no puede acceder a módulos administrativos.";

            return new SystemAdminAuthorizationResult(
                false,
                StatusCodes.Status403Forbidden,
                new BackendErrorDto(StatusCodes.Status403Forbidden, lockMessage));
        }

        var isAuthorized = requireBaseMicroIdSystem
            ? await _mockDataService.HasActiveMicroIdAdminRoleAsync(sessionUsername)
            : await _mockDataService.HasActiveSystemAdminRoleAsync(sessionUsername, _configuredSystemId);

        if (!isAuthorized)
        {
            _logger.LogWarning(
                "Acceso denegado (403) al módulo administrativo (Mock BFF) para usuario '{Username}': carece de rol activo de administrador.",
                safeUsername);

            return new SystemAdminAuthorizationResult(
                false,
                StatusCodes.Status403Forbidden,
                new BackendErrorDto(
                    StatusCodes.Status403Forbidden,
                    requireBaseMicroIdSystem ? ForbiddenMessage : ConfiguredSystemForbiddenMessage));
        }

        return new SystemAdminAuthorizationResult(true, StatusCodes.Status200OK, null);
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
