using System.ComponentModel.DataAnnotations;

namespace Vogel.Shared.DTOs;

/// <summary>
/// Representa un privilegio del sistema para la vista de administración de privilegios (AdmPriv).
/// </summary>
public sealed class PrivilegeAdminItemDto
{
    public int IdPrivilege { get; set; }

    public int IdSystem { get; set; }

    public int IdParent { get; set; }

    public string Codename { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string GroupName { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public string? Icon { get; set; }

    public int SortOrder { get; set; }

    public string Status { get; set; } = "A";
}

/// <summary>
/// Respuesta del BFF con el catálogo administrativo de privilegios del sistema configurado.
/// </summary>
public sealed class PrivilegeAdminListResponseDto
{
    public string SystemCode { get; set; } = string.Empty;

    public int IdSystem { get; set; }

    public List<PrivilegeAdminItemDto> Items { get; set; } = new();

    public int Total { get; set; }
}

/// <summary>
/// Solicitud para crear un nuevo privilegio.
/// IdSystem es opcional y solo es considerado por el BFF cuando el usuario es administrador de MicroID;
/// en cualquier otro caso el BFF impone el sistema en el que inició sesión.
/// </summary>
public sealed class CreatePrivilegeRequestDto
{
    [Range(1, int.MaxValue, ErrorMessage = "El sistema seleccionado no es válido.")]
    public int? IdSystem { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "El privilegio padre debe ser mayor o igual a 0.")]
    public int? IdParent { get; set; }

    [Required(ErrorMessage = "El código es obligatorio.")]
    [MaxLength(100, ErrorMessage = "El código no puede exceder los 100 caracteres.")]
    public string Codename { get; set; } = string.Empty;

    [Required(ErrorMessage = "El grupo es obligatorio.")]
    [MaxLength(100, ErrorMessage = "El grupo no puede exceder los 100 caracteres.")]
    public string GroupName { get; set; } = string.Empty;

    [Required(ErrorMessage = "El título es obligatorio.")]
    [MaxLength(150, ErrorMessage = "El título no puede exceder los 150 caracteres.")]
    public string Title { get; set; } = string.Empty;

    [Required(ErrorMessage = "La ruta de acción es obligatoria.")]
    [MaxLength(250, ErrorMessage = "La ruta de acción no puede exceder los 250 caracteres.")]
    public string Action { get; set; } = string.Empty;

    [MaxLength(100, ErrorMessage = "El ícono no puede exceder los 100 caracteres.")]
    public string? Icon { get; set; }
}

/// <summary>
/// Respuesta del BFF tras crear un privilegio exitosamente.
/// </summary>
public sealed class CreatePrivilegeResponseDto
{
    public int IdPrivilege { get; set; }

    public int IdSystem { get; set; }

    public string Status { get; set; } = "A";

    public DateTimeOffset DateCreation { get; set; }
}

/// <summary>
/// Solicitud para actualizar atributos y jerarquía de un privilegio activo.
/// </summary>
public sealed class UpdatePrivilegeRequestDto
{
    [Range(0, int.MaxValue, ErrorMessage = "El privilegio padre debe ser mayor o igual a 0.")]
    public int? IdParent { get; set; }

    [Required(ErrorMessage = "El código es obligatorio.")]
    [MaxLength(100, ErrorMessage = "El código no puede exceder los 100 caracteres.")]
    public string Codename { get; set; } = string.Empty;

    [Required(ErrorMessage = "El grupo es obligatorio.")]
    [MaxLength(100, ErrorMessage = "El grupo no puede exceder los 100 caracteres.")]
    public string GroupName { get; set; } = string.Empty;

    [Required(ErrorMessage = "El título es obligatorio.")]
    [MaxLength(150, ErrorMessage = "El título no puede exceder los 150 caracteres.")]
    public string Title { get; set; } = string.Empty;

    [Required(ErrorMessage = "La ruta de acción es obligatoria.")]
    [MaxLength(250, ErrorMessage = "La ruta de acción no puede exceder los 250 caracteres.")]
    public string Action { get; set; } = string.Empty;

    [MaxLength(100, ErrorMessage = "El ícono no puede exceder los 100 caracteres.")]
    public string? Icon { get; set; }
}

/// <summary>
/// Respuesta del BFF tras actualizar un privilegio exitosamente.
/// </summary>
public sealed class UpdatePrivilegeResponseDto
{
    public int IdPrivilege { get; set; }

    public bool Updated { get; set; }

    public DateTimeOffset DateModification { get; set; }
}

/// <summary>
/// Solicitud opcional para inactivar lógicamente un privilegio activo.
/// </summary>
public sealed class DeactivatePrivilegeRequestDto
{
    [MaxLength(500, ErrorMessage = "El motivo de inactivación no puede exceder los 500 caracteres.")]
    public string? DelDescription { get; set; }
}

/// <summary>
/// Respuesta del BFF tras inactivar lógicamente un privilegio.
/// </summary>
public sealed class DeactivatePrivilegeResponseDto
{
    public int IdPrivilege { get; set; }

    public string Status { get; set; } = "I";

    public int CascadedRolePrivileges { get; set; }
}

/// <summary>
/// Respuesta del BFF tras reactivar lógicamente un privilegio inactivo.
/// </summary>
public sealed class ReactivatePrivilegeResponseDto
{
    public int IdPrivilege { get; set; }

    public string Status { get; set; } = "A";

    public DateTimeOffset DateModification { get; set; }
}

/// <summary>
/// Solicitud consolidada para actualizar la jerarquía (IdParent) y/o el orden (SortOrder)
/// de privilegios activos desde Administración de Privilegios.
/// </summary>
public sealed class SyncPrivilegesHierarchyRequestDto : IValidatableObject
{
    public const int MaxChangesPerSync = SyncRolePrivilegesRequestDto.MaxPrivilegesPerSync;

    public List<PrivilegeReparentItemDto> ReparentChanges { get; set; } = new();

    public List<PrivilegeSortOrderItemDto> SortOrderChanges { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var reparentList = ReparentChanges ?? new List<PrivilegeReparentItemDto>();
        var sortOrderList = SortOrderChanges ?? new List<PrivilegeSortOrderItemDto>();

        if (reparentList.Count == 0 && sortOrderList.Count == 0)
        {
            yield return new ValidationResult(
                "Debe especificar al menos un cambio de jerarquía u orden para actualizar.",
                new[] { nameof(ReparentChanges), nameof(SortOrderChanges) });
        }

        if (reparentList.Count > MaxChangesPerSync)
        {
            yield return new ValidationResult(
                $"No se pueden procesar más de {MaxChangesPerSync} cambios de jerarquía en una sola operación.",
                new[] { nameof(ReparentChanges) });
        }

        if (sortOrderList.Count > MaxChangesPerSync)
        {
            yield return new ValidationResult(
                $"No se pueden procesar más de {MaxChangesPerSync} cambios de orden en una sola operación.",
                new[] { nameof(SortOrderChanges) });
        }

        if (reparentList.Any(item => item is null || item.IdPrivilege <= 0))
        {
            yield return new ValidationResult(
                "Los privilegios con cambio de padre deben tener un identificador mayor a 0.",
                new[] { nameof(ReparentChanges) });
        }

        if (reparentList.Any(item => item is not null && item.NewIdParent < 0))
        {
            yield return new ValidationResult(
                "El identificador del privilegio padre debe ser mayor o igual a 0.",
                new[] { nameof(ReparentChanges) });
        }

        if (reparentList.Any(item => item is not null && item.IdPrivilege > 0 && item.IdPrivilege == item.NewIdParent))
        {
            yield return new ValidationResult(
                "Un privilegio no puede asignarse como su propio padre jerárquico.",
                new[] { nameof(ReparentChanges) });
        }

        if (sortOrderList.Any(item => item is null || item.IdPrivilege <= 0))
        {
            yield return new ValidationResult(
                "Los privilegios con cambio de orden deben tener un identificador mayor a 0.",
                new[] { nameof(SortOrderChanges) });
        }

        if (sortOrderList.Any(item => item is not null && item.NewSortOrder < 0))
        {
            yield return new ValidationResult(
                "El orden del privilegio debe ser mayor o igual a 0.",
                new[] { nameof(SortOrderChanges) });
        }

        var reparentIds = new HashSet<int>();
        foreach (var item in reparentList)
        {
            if (item is not null && item.IdPrivilege > 0 && !reparentIds.Add(item.IdPrivilege))
            {
                yield return new ValidationResult(
                    "Existen privilegios duplicados en la lista de cambios de jerarquía.",
                    new[] { nameof(ReparentChanges) });
                break;
            }
        }

        var sortOrderIds = new HashSet<int>();
        foreach (var item in sortOrderList)
        {
            if (item is not null && item.IdPrivilege > 0 && !sortOrderIds.Add(item.IdPrivilege))
            {
                yield return new ValidationResult(
                    "Existen privilegios duplicados en la lista de cambios de orden.",
                    new[] { nameof(SortOrderChanges) });
                break;
            }
        }
    }
}

/// <summary>
/// Respuesta consolidada del BFF tras actualizar la jerarquía y/o el orden de privilegios.
/// </summary>
public sealed class SyncPrivilegesHierarchyResponseDto
{
    public int IdSystem { get; set; }

    public List<PrivilegeAdminItemDto> Items { get; set; } = new();

    public int ReparentedCount { get; set; }

    public int ReorderedCount { get; set; }
}
