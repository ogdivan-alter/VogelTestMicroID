using System.ComponentModel.DataAnnotations;

namespace Vogel.Shared.DTOs;

/// <summary>
/// Representa un rol del sistema configurado para la vista administrativa de roles (AdmRole — role).
/// </summary>
public sealed class RoleAdminItemDto
{
    public int IdRole { get; set; }

    public int IdSystem { get; set; }

    public string Codename { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsAdmin { get; set; }

    public string Status { get; set; } = "A";

    public DateTimeOffset DateCreation { get; set; }

    public string UserCreation { get; set; } = string.Empty;

    public DateTimeOffset? DateModification { get; set; }

    public string? UserModification { get; set; }
}

/// <summary>
/// Respuesta del BFF con el catálogo administrativo de roles del sistema configurado.
/// </summary>
public sealed class RoleAdminListResponseDto
{
    public string SystemCode { get; set; } = string.Empty;

    public int IdSystem { get; set; }

    public List<RoleAdminItemDto> Items { get; set; } = new();

    public int Total { get; set; }
}

/// <summary>
/// Solicitud para crear un nuevo rol.
/// IdSystem es opcional y solo es considerado por el BFF cuando el usuario es administrador de MicroID;
/// en cualquier otro caso el BFF impone el sistema en el que inició sesión.
/// </summary>
public sealed class CreateRoleRequestDto
{
    [Range(1, int.MaxValue, ErrorMessage = "El sistema seleccionado no es válido.")]
    public int? IdSystem { get; set; }

    [Required(ErrorMessage = "El código es obligatorio.")]
    [MaxLength(100, ErrorMessage = "El código no puede exceder los 100 caracteres.")]
    public string Codename { get; set; } = string.Empty;

    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [MaxLength(150, ErrorMessage = "El nombre no puede exceder los 150 caracteres.")]
    public string Name { get; set; } = string.Empty;

    [MaxLength(300, ErrorMessage = "La descripción no puede exceder los 300 caracteres.")]
    public string? Description { get; set; }

    public bool IsAdmin { get; set; }
}

/// <summary>
/// Respuesta del BFF tras crear un rol exitosamente.
/// </summary>
public sealed class CreateRoleResponseDto
{
    public int IdRole { get; set; }

    public int IdSystem { get; set; }

    public string Status { get; set; } = "A";

    public DateTimeOffset DateCreation { get; set; }
}

/// <summary>
/// Solicitud para actualizar los atributos de un rol activo perteneciente al sistema configurado.
/// </summary>
public sealed class UpdateRoleRequestDto
{
    [Required(ErrorMessage = "El código es obligatorio.")]
    [MaxLength(100, ErrorMessage = "El código no puede exceder los 100 caracteres.")]
    public string Codename { get; set; } = string.Empty;

    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [MaxLength(150, ErrorMessage = "El nombre no puede exceder los 150 caracteres.")]
    public string Name { get; set; } = string.Empty;

    [MaxLength(300, ErrorMessage = "La descripción no puede exceder los 300 caracteres.")]
    public string? Description { get; set; }

    public bool IsAdmin { get; set; }
}

/// <summary>
/// Respuesta del BFF tras actualizar un rol exitosamente.
/// </summary>
public sealed class UpdateRoleResponseDto
{
    public int IdRole { get; set; }

    public bool Updated { get; set; }

    public DateTimeOffset DateModification { get; set; }
}

/// <summary>
/// Solicitud opcional para inactivar lógicamente un rol activo.
/// </summary>
public sealed class DeactivateRoleRequestDto
{
    [MaxLength(500, ErrorMessage = "El motivo de inactivación no puede exceder los 500 caracteres.")]
    public string? DelDescription { get; set; }
}

/// <summary>
/// Respuesta del BFF tras inactivar lógicamente un rol.
/// </summary>
public sealed class DeactivateRoleResponseDto
{
    public int IdRole { get; set; }

    public string Status { get; set; } = "I";

    public int CascadedPrivileges { get; set; }

    public int CascadedUsers { get; set; }
}

/// <summary>
/// Respuesta del BFF tras reactivar lógicamente un rol inactivo.
/// </summary>
public sealed class ReactivateRoleResponseDto
{
    public int IdRole { get; set; }

    public string Status { get; set; } = "A";

    public DateTimeOffset DateModification { get; set; }
}
