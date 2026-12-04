namespace Vogel.Shared.Enums;

/// <summary>
/// Catálogo oficial de estados de bloqueo de autenticación del usuario (campo <c>locked</c> en MicroID).
/// </summary>
public static class UserLockStatus
{
    /// <summary>
    /// Sin bloqueo: el usuario puede iniciar sesión y operar normalmente según sus privilegios.
    /// </summary>
    public const string None = "N";

    /// <summary>
    /// Bloqueado por cambio de contraseña pendiente: el usuario solo puede completar el cambio obligatorio de clave.
    /// </summary>
    public const string PendingPasswordChange = "P";

    /// <summary>
    /// Bloqueado por seguridad: acceso completamente restringido en autenticación y endpoints protegidos.
    /// </summary>
    public const string Security = "S";

    /// <summary>
    /// Normaliza el valor del estado de bloqueo. Valores nulos o vacíos se interpretan como <see cref="None"/> (<c>"N"</c>).
    /// </summary>
    public static string Normalize(string? locked)
    {
        if (string.IsNullOrWhiteSpace(locked))
        {
            return None;
        }

        return locked.Trim().ToUpperInvariant();
    }

    /// <summary>
    /// Indica si el estado corresponde a cambio de contraseña obligatorio pendiente (<c>"P"</c>).
    /// </summary>
    public static bool IsPendingPasswordChange(string? locked)
        => string.Equals(Normalize(locked), PendingPasswordChange, StringComparison.Ordinal);

    /// <summary>
    /// Indica si el estado corresponde a bloqueo por seguridad (<c>"S"</c>).
    /// </summary>
    public static bool IsSecurityLocked(string? locked)
        => string.Equals(Normalize(locked), Security, StringComparison.Ordinal);
}
