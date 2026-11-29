using System.ComponentModel.DataAnnotations;

namespace Vogel.Shared.DTOs;

/// <summary>
/// Representa un sistema soportado del catálogo administrativo (AdmSystem — supported_system).
/// </summary>
public sealed class SystemAdminItemDto
{
    public int IdSystem { get; set; }

    public string Alias { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public List<string> AuthOptions { get; set; } = new();

    public bool AllowSelfRegistration { get; set; }

    public string Status { get; set; } = "A";

    public DateTimeOffset DateCreation { get; set; }

    public string UserCreation { get; set; } = string.Empty;

    public DateTimeOffset? DateModification { get; set; }

    public string? UserModification { get; set; }
}

/// <summary>
/// Respuesta del BFF con el catálogo administrativo de sistemas soportados en MicroID.
/// </summary>
public sealed class SystemAdminListResponseDto
{
    public List<SystemAdminItemDto> Items { get; set; } = new();

    public int Total { get; set; }
}

/// <summary>
/// Solicitud para registrar un nuevo sistema soportado en MicroID.
/// </summary>
public sealed class CreateSystemRequestDto : IValidatableObject
{
    private static readonly HashSet<string> AllowedAuthMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "self",
        "LDAP",
        "OIDC"
    };

    [Required(ErrorMessage = "El campo alias es obligatorio.")]
    [MaxLength(50, ErrorMessage = "El campo alias no puede exceder los 50 caracteres.")]
    [RegularExpression(@"^[a-zA-Z0-9_-]+$", ErrorMessage = "El campo alias solo puede contener caracteres alfanuméricos, guiones y guiones bajos.")]
    public string Alias { get; set; } = string.Empty;

    [Required(ErrorMessage = "El campo name es obligatorio.")]
    [MaxLength(150, ErrorMessage = "El campo name no puede exceder los 150 caracteres.")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Debe seleccionar al menos una opción de autenticación.")]
    [MinLength(1, ErrorMessage = "Debe seleccionar al menos una opción de autenticación ('self', 'LDAP', 'OIDC').")]
    public List<string> AuthOptions { get; set; } = new();

    public bool AllowSelfRegistration { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (AuthOptions is null || AuthOptions.Count == 0)
        {
            yield return new ValidationResult(
                "Debe seleccionar al menos una opción de autenticación ('self', 'LDAP', 'OIDC').",
                new[] { nameof(AuthOptions) });
            yield break;
        }

        foreach (var option in AuthOptions)
        {
            var trimmed = option?.Trim() ?? string.Empty;
            if (!AllowedAuthMethods.Contains(trimmed))
            {
                yield return new ValidationResult(
                    "Las opciones de autenticación permitidas son únicamente 'self', 'LDAP' y 'OIDC'.",
                    new[] { nameof(AuthOptions) });
                yield break;
            }
        }
    }
}

/// <summary>
/// Respuesta del BFF tras crear un sistema soportado exitosamente.
/// </summary>
public sealed class CreateSystemResponseDto
{
    public int IdSystem { get; set; }

    public string Alias { get; set; } = string.Empty;

    public string Status { get; set; } = "A";

    public DateTimeOffset DateCreation { get; set; }
}

/// <summary>
/// Solicitud para actualizar un sistema soportado activo (el alias es inmutable).
/// </summary>
public sealed class UpdateSystemRequestDto : IValidatableObject
{
    private static readonly HashSet<string> AllowedAuthMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "self",
        "LDAP",
        "OIDC"
    };

    [Required(ErrorMessage = "El campo name es obligatorio.")]
    [MaxLength(150, ErrorMessage = "El campo name no puede exceder los 150 caracteres.")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Debe seleccionar al menos una opción de autenticación.")]
    [MinLength(1, ErrorMessage = "Debe seleccionar al menos una opción de autenticación ('self', 'LDAP', 'OIDC').")]
    public List<string> AuthOptions { get; set; } = new();

    public bool AllowSelfRegistration { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (AuthOptions is null || AuthOptions.Count == 0)
        {
            yield return new ValidationResult(
                "Debe seleccionar al menos una opción de autenticación ('self', 'LDAP', 'OIDC').",
                new[] { nameof(AuthOptions) });
            yield break;
        }

        foreach (var option in AuthOptions)
        {
            var trimmed = option?.Trim() ?? string.Empty;
            if (!AllowedAuthMethods.Contains(trimmed))
            {
                yield return new ValidationResult(
                    "Las opciones de autenticación permitidas son únicamente 'self', 'LDAP' y 'OIDC'.",
                    new[] { nameof(AuthOptions) });
                yield break;
            }
        }
    }
}

/// <summary>
/// Respuesta del BFF tras actualizar un sistema soportado exitosamente.
/// </summary>
public sealed class UpdateSystemResponseDto
{
    public int IdSystem { get; set; }

    public bool Updated { get; set; }

    public DateTimeOffset DateModification { get; set; }
}

/// <summary>
/// Solicitud opcional para inactivar lógicamente un sistema soportado activo.
/// </summary>
public sealed class DeactivateSystemRequestDto
{
    [MaxLength(500, ErrorMessage = "El motivo de inactivación no puede exceder los 500 caracteres.")]
    public string? DelDescription { get; set; }
}

/// <summary>
/// Respuesta del BFF tras inactivar lógicamente un sistema soportado.
/// </summary>
public sealed class DeactivateSystemResponseDto
{
    public int IdSystem { get; set; }

    public string Status { get; set; } = "I";

    public int CascadedUsers { get; set; }

    public int CascadedUserRoles { get; set; }
}

/// <summary>
/// Respuesta del BFF tras reactivar lógicamente un sistema soportado inactivo.
/// </summary>
public sealed class ReactivateSystemResponseDto
{
    public int IdSystem { get; set; }

    public string Status { get; set; } = "A";

    public DateTimeOffset DateModification { get; set; }
}
