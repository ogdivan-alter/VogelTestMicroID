using System.ComponentModel.DataAnnotations;

namespace Vogel.Shared.DTOs;

/// <summary>
/// Validador compartido de rutas/URLs de avatar para prevenir esquemas ejecutables (XSS/SSRF como javascript:, data:, vbscript:, file:).
/// Permite únicamente rutas relativas seguras o URLs absolutas con esquema explícito http:// o https://.
/// </summary>
public static class UserAvatarValidator
{
    public const string InvalidAvatarMessage =
        "El avatar solo admite una ruta relativa segura o una dirección web http(s) válida.";

    public static bool IsValid(string? avatar)
    {
        if (string.IsNullOrWhiteSpace(avatar))
        {
            return true;
        }

        var trimmed = avatar.Trim();
        foreach (var ch in trimmed)
        {
            if (char.IsControl(ch))
            {
                return false;
            }
        }

        // Rechazar URLs relativas al protocolo (//evil.com/...)
        if (trimmed.StartsWith("//", StringComparison.Ordinal) ||
            trimmed.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        // Si contiene ':', debe ser obligatoriamente una URI absoluta http:// o https://
        if (trimmed.Contains(':', StringComparison.Ordinal))
        {
            return Uri.TryCreate(trimmed, UriKind.Absolute, out var absoluteUri) &&
                   (string.Equals(absoluteUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(absoluteUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase));
        }

        return Uri.TryCreate(trimmed, UriKind.Relative, out _);
    }
}

/// <summary>
/// Representa un usuario vinculado al sistema configurado para la vista administrativa (AdmUser — app_user).
/// Nunca incluye contraseñas ni secretos de autenticación.
/// </summary>
public sealed class UserAdminItemDto
{
    public int IdUser { get; set; }

    public string ExternalId { get; set; } = string.Empty;

    public string Username { get; set; } = string.Empty;

    public string Sysauth { get; set; } = "self";

    public string Mfa { get; set; } = "NO";

    public string Alias { get; set; } = string.Empty;

    public string FirstName { get; set; } = string.Empty;

    public string? LastName { get; set; }

    public string Email { get; set; } = string.Empty;

    public string? Avatar { get; set; }

    public string Status { get; set; } = "A";

    public DateTimeOffset DateCreation { get; set; }

    public string? UserCreation { get; set; }

    public DateTimeOffset? DateModification { get; set; }

    public string? UserModification { get; set; }
}

/// <summary>
/// Respuesta del BFF con el catálogo administrativo de usuarios del sistema configurado.
/// </summary>
public sealed class UserAdminListResponseDto
{
    public string SystemCode { get; set; } = string.Empty;

    public int IdSystem { get; set; }

    public List<UserAdminItemDto> Items { get; set; } = new();

    public int Total { get; set; }
}

/// <summary>
/// Solicitud para crear un nuevo usuario y vincularlo automáticamente al sistema configurado del BFF.
/// La contraseña solo se solicita cuando sysauth es 'self'.
/// </summary>
public sealed class CreateUserRequestDto : IValidatableObject
{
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

    [Range(1, int.MaxValue, ErrorMessage = "El sistema seleccionado no es válido.")]
    public int? IdSystem { get; set; }

    [Required(ErrorMessage = "El nombre de usuario es obligatorio.")]
    [MaxLength(100, ErrorMessage = "El nombre de usuario no puede exceder los 100 caracteres.")]
    public string Username { get; set; } = string.Empty;

    [MaxLength(128, ErrorMessage = "La contraseña no puede exceder los 128 caracteres.")]
    public string? Password { get; set; }

    [Required(ErrorMessage = "El método de autenticación es obligatorio.")]
    [MaxLength(20, ErrorMessage = "El método de autenticación no puede exceder los 20 caracteres.")]
    public string Sysauth { get; set; } = "self";

    [Required(ErrorMessage = "La verificación en dos pasos es obligatoria.")]
    [MaxLength(10, ErrorMessage = "La verificación en dos pasos no puede exceder los 10 caracteres.")]
    public string Mfa { get; set; } = "NO";

    [MaxLength(50, ErrorMessage = "El alias no puede exceder los 50 caracteres.")]
    public string? Alias { get; set; }

    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [MaxLength(100, ErrorMessage = "El nombre no puede exceder los 100 caracteres.")]
    public string FirstName { get; set; } = string.Empty;

    [MaxLength(100, ErrorMessage = "El apellido no puede exceder los 100 caracteres.")]
    public string? LastName { get; set; }

    [Required(ErrorMessage = "El correo electrónico es obligatorio.")]
    [MaxLength(150, ErrorMessage = "El correo electrónico no puede exceder los 150 caracteres.")]
    [EmailAddress(ErrorMessage = "El correo electrónico debe tener un formato de correo electrónico válido.")]
    public string Email { get; set; } = string.Empty;

    [MaxLength(500, ErrorMessage = "El avatar no puede exceder los 500 caracteres.")]
    public string? Avatar { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var normalizedSysauth = Sysauth?.Trim() ?? string.Empty;
        if (!AllowedSysauthMethods.Contains(normalizedSysauth))
        {
            yield return new ValidationResult(
                "Seleccione un método de autenticación válido (Interna, Directorio Activo o Proveedor Externo).",
                new[] { nameof(Sysauth) });
        }
        else if (string.Equals(normalizedSysauth, "self", StringComparison.OrdinalIgnoreCase) &&
                 string.IsNullOrWhiteSpace(Password))
        {
            yield return new ValidationResult(
                "La contraseña es obligatoria para la autenticación interna.",
                new[] { nameof(Password) });
        }

        var normalizedMfa = Mfa?.Trim() ?? string.Empty;
        if (!AllowedMfaModes.Contains(normalizedMfa))
        {
            yield return new ValidationResult(
                "Seleccione una opción válida de verificación en dos pasos.",
                new[] { nameof(Mfa) });
        }

        if (!UserAvatarValidator.IsValid(Avatar))
        {
            yield return new ValidationResult(
                UserAvatarValidator.InvalidAvatarMessage,
                new[] { nameof(Avatar) });
        }
    }
}

/// <summary>
/// Respuesta del BFF tras crear un usuario y matricularlo en el sistema configurado.
/// Nunca expone la contraseña.
/// </summary>
public sealed class CreateUserResponseDto
{
    public int IdUser { get; set; }

    public string ExternalId { get; set; } = string.Empty;

    public string Username { get; set; } = string.Empty;

    public int IdSystem { get; set; }

    public int IdUserSystem { get; set; }

    public string Status { get; set; } = "A";

    public DateTimeOffset DateCreation { get; set; }
}

/// <summary>
/// Solicitud para actualizar atributos demográficos y de autenticación de un usuario activo.
/// El username es inmutable y este contrato no modifica contraseñas.
/// </summary>
public sealed class UpdateUserRequestDto : IValidatableObject
{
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

    [Required(ErrorMessage = "El método de autenticación es obligatorio.")]
    [MaxLength(20, ErrorMessage = "El método de autenticación no puede exceder los 20 caracteres.")]
    public string Sysauth { get; set; } = "self";

    [Required(ErrorMessage = "La verificación en dos pasos es obligatoria.")]
    [MaxLength(10, ErrorMessage = "La verificación en dos pasos no puede exceder los 10 caracteres.")]
    public string Mfa { get; set; } = "NO";

    [MaxLength(50, ErrorMessage = "El alias no puede exceder los 50 caracteres.")]
    public string? Alias { get; set; }

    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [MaxLength(100, ErrorMessage = "El nombre no puede exceder los 100 caracteres.")]
    public string FirstName { get; set; } = string.Empty;

    [MaxLength(100, ErrorMessage = "El apellido no puede exceder los 100 caracteres.")]
    public string? LastName { get; set; }

    [Required(ErrorMessage = "El correo electrónico es obligatorio.")]
    [MaxLength(150, ErrorMessage = "El correo electrónico no puede exceder los 150 caracteres.")]
    [EmailAddress(ErrorMessage = "El correo electrónico debe tener un formato de correo electrónico válido.")]
    public string Email { get; set; } = string.Empty;

    [MaxLength(500, ErrorMessage = "El avatar no puede exceder los 500 caracteres.")]
    public string? Avatar { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var normalizedSysauth = Sysauth?.Trim() ?? string.Empty;
        if (!AllowedSysauthMethods.Contains(normalizedSysauth))
        {
            yield return new ValidationResult(
                "Seleccione un método de autenticación válido (Interna, Directorio Activo o Proveedor Externo).",
                new[] { nameof(Sysauth) });
        }

        var normalizedMfa = Mfa?.Trim() ?? string.Empty;
        if (!AllowedMfaModes.Contains(normalizedMfa))
        {
            yield return new ValidationResult(
                "Seleccione una opción válida de verificación en dos pasos.",
                new[] { nameof(Mfa) });
        }

        if (!UserAvatarValidator.IsValid(Avatar))
        {
            yield return new ValidationResult(
                UserAvatarValidator.InvalidAvatarMessage,
                new[] { nameof(Avatar) });
        }
    }
}

/// <summary>
/// Respuesta del BFF tras actualizar un usuario exitosamente.
/// </summary>
public sealed class UpdateUserResponseDto
{
    public int IdUser { get; set; }

    public string ExternalId { get; set; } = string.Empty;

    public bool Updated { get; set; }

    public bool IdpSynced { get; set; }

    public DateTimeOffset DateModification { get; set; }
}

/// <summary>
/// Solicitud opcional para inactivar lógicamente un usuario activo.
/// </summary>
public sealed class DeactivateUserRequestDto
{
    [MaxLength(500, ErrorMessage = "El motivo de inactivación no puede exceder los 500 caracteres.")]
    public string? DelDescription { get; set; }
}

/// <summary>
/// Respuesta del BFF tras inactivar lógicamente un usuario.
/// </summary>
public sealed class DeactivateUserResponseDto
{
    public int IdUser { get; set; }

    public string Status { get; set; } = "I";

    public bool IdpDisabled { get; set; }

    public int CascadedSystems { get; set; }

    public int CascadedRoles { get; set; }
}

/// <summary>
/// Respuesta del BFF tras reactivar lógicamente un usuario inactivo.
/// </summary>
public sealed class ReactivateUserResponseDto
{
    public int IdUser { get; set; }

    public string Status { get; set; } = "A";

    public bool IdpEnabled { get; set; }

    public DateTimeOffset DateModification { get; set; }
}
