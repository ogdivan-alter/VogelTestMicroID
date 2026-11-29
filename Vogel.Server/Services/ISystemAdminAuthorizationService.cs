using Vogel.Shared.DTOs;

namespace Vogel.Server.Services;

/// <summary>
/// Resultado tipado de la verificación de administrador exclusivo del sistema base MICROID en el BFF.
/// Permite distinguir ausencia/invalidez de sesión (401), acceso prohibido (403) y falla del proveedor (502).
/// </summary>
public sealed record SystemAdminAuthorizationResult(
    bool IsAuthorized,
    int StatusCode,
    BackendErrorDto? Error);

/// <summary>
/// Abstracción agnóstica al proveedor para determinar y autorizar si el usuario autenticado
/// posee condición de administrador activo del sistema base MICROID o del sistema configurado.
/// Aplica evaluación estricta fail-closed.
/// </summary>
public interface ISystemAdminAuthorizationService
{
    /// <summary>
    /// Evalúa de forma booleana (fail-closed) si el usuario propietario del <paramref name="token"/>
    /// es administrador activo del sistema base MICROID.
    /// Se emplea en el BFF para poblar User.IsMicroIdSystemAdmin, filtrar /admsec/system
    /// y habilitar el selector multi-sistema en módulos administrativos.
    /// </summary>
    Task<bool> IsMicroIdSystemAdminAsync(
        string token,
        string? username = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Autoriza en tiempo real que el portador del <paramref name="token"/> tenga sesión activa válida
    /// y sea administrador del sistema base MICROID antes de ejecutar endpoints del módulo /api/systems.
    /// Nunca confía en parámetros de cliente no verificados y aplica comportamiento fail-closed.
    /// </summary>
    Task<SystemAdminAuthorizationResult> AuthorizeMicroIdSystemAdminAsync(
        string token,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Evalúa de forma booleana (fail-closed) si el usuario propietario del <paramref name="token"/>
    /// posee un rol activo de administrador en el sistema configurado del BFF.
    /// Se emplea para poblar User.IsSystemAdmin y filtrar /admsec/priv, /admsec/role y /admsec/user.
    /// </summary>
    Task<bool> IsConfiguredSystemAdminAsync(
        string token,
        string? username = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Autoriza en tiempo real que el portador del <paramref name="token"/> tenga sesión activa válida
    /// y posea un rol activo de administrador en el sistema configurado del BFF antes de ejecutar
    /// endpoints de /api/privileges, /api/roles y /api/users (fail-closed).
    /// </summary>
    Task<SystemAdminAuthorizationResult> AuthorizeConfiguredSystemAdminAsync(
        string token,
        CancellationToken cancellationToken = default);
}
