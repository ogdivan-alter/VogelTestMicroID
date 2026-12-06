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

    /// <summary>
    /// Lista opcional de sistemas activos a asociar al crear un usuario desde MICROID.
    /// En sistemas satélite se ignora y se vincula automáticamente al sistema configurado.
    /// </summary>
    public List<int>? SystemIds { get; set; }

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

        if (SystemIds is not null)
        {
            if (SystemIds.Count > SyncUserSystemsRequestDto.MaxSystemsPerSync)
            {
                yield return new ValidationResult(
                    $"No se pueden asociar más de {SyncUserSystemsRequestDto.MaxSystemsPerSync} sistemas en una sola operación.",
                    new[] { nameof(SystemIds) });
            }

            if (SystemIds.Any(id => id <= 0))
            {
                yield return new ValidationResult(
                    "Los sistemas seleccionados para asociar no son válidos.",
                    new[] { nameof(SystemIds) });
            }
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

/// <summary>
/// Resultado individual de búsqueda predictiva global de usuarios (activos e inactivos) para txtUsername.
/// Nunca expone contraseñas ni secretos.
/// </summary>
public sealed class UserSearchItemDto
{
    public int IdUser { get; set; }

    public string Username { get; set; } = string.Empty;

    public string FirstName { get; set; } = string.Empty;

    public string? LastName { get; set; }

    public string Email { get; set; } = string.Empty;

    public string Alias { get; set; } = string.Empty;

    public string Sysauth { get; set; } = "self";

    public string Mfa { get; set; } = "NO";

    public string? Avatar { get; set; }

    public string Status { get; set; } = "A";
}

/// <summary>
/// Respuesta del BFF para la búsqueda predictiva global de usuarios (máximo 5 coincidencias).
/// </summary>
public sealed class UserSearchResponseDto
{
    public List<UserSearchItemDto> Items { get; set; } = new();

    public int Total { get; set; }
}

/// <summary>
/// Solicitud para asociar (y opcionalmente actualizar/reactivar) un usuario existente al sistema actual.
/// </summary>
public sealed class EnrollExistingUserRequestDto : IValidatableObject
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

    /// <summary>
    /// Confirmación explícita requerida cuando el usuario existente se encontraba inactivo.
    /// </summary>
    public bool ConfirmReactivate { get; set; }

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
/// Respuesta del BFF tras asociar/actualizar (y opcionalmente reactivar) un usuario existente al sistema actual.
/// </summary>
public sealed class EnrollExistingUserResponseDto
{
    public int IdUser { get; set; }

    public int IdSystem { get; set; }

    public int IdUserSystem { get; set; }

    public bool Reactivated { get; set; }

    public bool Updated { get; set; }

    public string Status { get; set; } = "A";
}

/// <summary>
/// Representa un sistema dentro del diálogo "Ver Sistemas" (asociado o disponible para un usuario).
/// </summary>
public sealed class UserSystemAssignmentItemDto
{
    public int IdSystem { get; set; }

    public string Alias { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Status { get; set; } = "A";
}

/// <summary>
/// Respuesta del BFF con los sistemas asociados y los sistemas activos disponibles para un usuario.
/// </summary>
public sealed class UserSystemsResponseDto
{
    public int IdUser { get; set; }

    public List<UserSystemAssignmentItemDto> Associated { get; set; } = new();

    public List<UserSystemAssignmentItemDto> Available { get; set; } = new();
}

/// <summary>
/// Solicitud para sincronizar las asociaciones de sistemas de un usuario desde el diálogo "Ver Sistemas".
/// </summary>
public sealed class SyncUserSystemsRequestDto : IValidatableObject
{
    public const int MaxSystemsPerSync = 100;

    public List<int> AssociateSystemIds { get; set; } = new();

    public List<int> DisassociateSystemIds { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (AssociateSystemIds.Count + DisassociateSystemIds.Count > MaxSystemsPerSync)
        {
            yield return new ValidationResult(
                $"No se pueden sincronizar más de {MaxSystemsPerSync} cambios de sistemas en una sola operación.",
                new[] { nameof(AssociateSystemIds), nameof(DisassociateSystemIds) });
        }

        if (AssociateSystemIds.Any(id => id <= 0))
        {
            yield return new ValidationResult(
                "Los sistemas seleccionados para asociar no son válidos.",
                new[] { nameof(AssociateSystemIds) });
        }

        if (DisassociateSystemIds.Any(id => id <= 0))
        {
            yield return new ValidationResult(
                "Los sistemas seleccionados para desasociar no son válidos.",
                new[] { nameof(DisassociateSystemIds) });
        }

        if (AssociateSystemIds.Intersect(DisassociateSystemIds).Any())
        {
            yield return new ValidationResult(
                "No es posible asociar y desasociar el mismo sistema en la misma operación.",
                new[] { nameof(AssociateSystemIds), nameof(DisassociateSystemIds) });
        }
    }
}

/// <summary>
/// Respuesta del BFF tras sincronizar las asociaciones de sistemas de un usuario.
/// </summary>
public sealed class SyncUserSystemsResponseDto
{
    public int IdUser { get; set; }

    public int AssociatedCount { get; set; }

    public int DisassociatedCount { get; set; }

    public List<UserSystemAssignmentItemDto> Associated { get; set; } = new();

    public List<UserSystemAssignmentItemDto> Available { get; set; } = new();
}

/// <summary>
/// Representa un rol activo dentro del diálogo "Ver Roles" (asignado o disponible para un usuario en un sistema).
/// </summary>
public sealed class UserRoleAssignmentItemDto
{
    public int IdRole { get; set; }

    public int IdSystem { get; set; }

    public string Codename { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsAdmin { get; set; }

    public string Status { get; set; } = "A";
}

/// <summary>
/// Respuesta del BFF con los roles activos asignados y disponibles para un usuario en el sistema de sesión.
/// </summary>
public sealed class UserRolesResponseDto
{
    public int IdUser { get; set; }

    public int IdSystem { get; set; }

    public List<UserRoleAssignmentItemDto> Assigned { get; set; } = new();

    public List<UserRoleAssignmentItemDto> Available { get; set; } = new();
}

/// <summary>
/// Solicitud para sincronizar las asignaciones de roles activos de un usuario desde el diálogo "Ver Roles".
/// </summary>
public sealed class SyncUserRolesRequestDto : IValidatableObject
{
    public const int MaxRolesPerSync = 200;

    public List<int> AssociateRoleIds { get; set; } = new();

    public List<int> DisassociateRoleIds { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var associateIds = AssociateRoleIds ?? new List<int>();
        var disassociateIds = DisassociateRoleIds ?? new List<int>();

        if (associateIds.Count == 0 && disassociateIds.Count == 0)
        {
            yield return new ValidationResult(
                "Debe seleccionar al menos un rol para asignar o desasignar.",
                new[] { nameof(AssociateRoleIds), nameof(DisassociateRoleIds) });
        }

        if (associateIds.Count + disassociateIds.Count > MaxRolesPerSync)
        {
            yield return new ValidationResult(
                $"No se pueden sincronizar más de {MaxRolesPerSync} cambios de roles en una sola operación.",
                new[] { nameof(AssociateRoleIds), nameof(DisassociateRoleIds) });
        }

        if (associateIds.Any(id => id <= 0))
        {
            yield return new ValidationResult(
                "Los roles seleccionados para asignar no son válidos.",
                new[] { nameof(AssociateRoleIds) });
        }

        if (disassociateIds.Any(id => id <= 0))
        {
            yield return new ValidationResult(
                "Los roles seleccionados para desasignar no son válidos.",
                new[] { nameof(DisassociateRoleIds) });
        }

        if (associateIds.Intersect(disassociateIds).Any())
        {
            yield return new ValidationResult(
                "No es posible asignar y desasignar el mismo rol en la misma operación.",
                new[] { nameof(AssociateRoleIds), nameof(DisassociateRoleIds) });
        }
    }
}

/// <summary>
/// Respuesta del BFF tras sincronizar las asignaciones de roles activos de un usuario.
/// </summary>
public sealed class SyncUserRolesResponseDto
{
    public int IdUser { get; set; }

    public int IdSystem { get; set; }

    public List<UserRoleAssignmentItemDto> Assigned { get; set; } = new();

    public List<UserRoleAssignmentItemDto> Available { get; set; } = new();

    public int AddedCount { get; set; }

    public int RemovedCount { get; set; }
}
