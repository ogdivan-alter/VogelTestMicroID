namespace Vogel.Client.Services;

/// <summary>
/// Servicio para validar la instancia del servidor y detectar reinicios del servicio.
/// Permite invalidar sesiones almacenadas en el cliente cuando el servidor se reinicia.
/// </summary>
public interface ISessionValidationService
{
    /// <summary>
    /// Valida si la instancia actual del servidor coincide con la última instancia conocida.
    /// </summary>
    /// <returns>True si la instancia del servidor es válida (no ha reiniciado), False si ha reiniciado o no existe registro.</returns>
    Task<bool> ValidateServerInstanceAsync();

    /// <summary>
    /// Asegura la validez de la sesión contra la instancia del servidor aplicando la política TTL.
    /// Debe invocarse al ingresar a cada opción controlada por privilegios.
    /// </summary>
    Task<bool> EnsureValidAsync();

    /// <summary>
    /// Registra el marcador de la instancia actual del servidor al establecer una nueva sesión
    /// (por ejemplo, tras un login exitoso), sin aplicar invalidación previa.
    /// </summary>
    /// <returns>True si el marcador fue registrado correctamente.</returns>
    Task<bool> EstablishSessionAsync();

    /// <summary>
    /// Registra el marcador de la instancia actual del servidor al establecer una nueva sesión,
    /// permitiendo omitir el envío del token Bearer (p. ej. usuarios en estado locked = 'P'
    /// cuyo token no puede consultar /auth hasta completar el cambio obligatorio de clave).
    /// </summary>
    /// <param name="skipTokenValidation">Si es true, consulta api/session/validate sin adjuntar Authorization Bearer.</param>
    /// <returns>True si el marcador fue registrado correctamente.</returns>
    Task<bool> EstablishSessionAsync(bool skipTokenValidation) => EstablishSessionAsync();

    /// <summary>
    /// Invalida inmediatamente la caché de validación TTL, limpia el almacenamiento seguro de sesión
    /// y vacía el estado de usuario autenticado (idempotente y libre de bloqueos).
    /// </summary>
    Task InvalidateSessionAsync();

    /// <summary>
    /// Tiempo de inactividad en minutos informado por el servidor (Vogel.Server/appsettings.json),
    /// o null si aún no se ha recibido política del servidor.
    /// </summary>
    int? ServerInactivityTimeoutMinutes => null;
}
