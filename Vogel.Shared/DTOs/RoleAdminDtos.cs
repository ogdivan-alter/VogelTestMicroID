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

/// <summary>
/// Matriz booleana de los 7 permisos granulares de un privilegio asociado a un rol.
/// Definido como record para proveer comparación estructural por valor.
/// </summary>
public sealed record PrivilegeAccessDto
{
    public bool Read { get; set; }

    public bool Create { get; set; }

    public bool Modify { get; set; }

    public bool Delete { get; set; }

    public bool Validate { get; set; }

    public bool Execute { get; set; }

    public bool Approve { get; set; }

    /// <summary>
    /// Devuelve una matriz con los 7 permisos deshabilitados (<c>false</c>).
    /// </summary>
    public static PrivilegeAccessDto None() => new();

    /// <summary>
    /// Devuelve la configuración por defecto al asociar un privilegio nuevo al rol (<c>Read = true</c>, los demás <c>false</c>).
    /// </summary>
    public static PrivilegeAccessDto DefaultAssociated() => new() { Read = true };

    /// <summary>
    /// Devuelve una matriz con los 7 permisos habilitados (<c>true</c>).
    /// </summary>
    public static PrivilegeAccessDto All() => new()
    {
        Read = true,
        Create = true,
        Modify = true,
        Delete = true,
        Validate = true,
        Execute = true,
        Approve = true
    };

    /// <summary>
    /// Crea una copia por valor independiente de la matriz actual.
    /// </summary>
    public PrivilegeAccessDto Copy() => this with { };
}

/// <summary>
/// Representa un nodo del árbol jerárquico de privilegios activos del sistema para el modal "Ver Privilegios" de un rol.
/// IdParent == 0 representa un nodo ubicado en la raíz.
/// </summary>
public sealed class RolePrivilegeNodeDto
{
    public int IdPrivilege { get; set; }

    public int IdSystem { get; set; }

    public int IdParent { get; set; }

    public string Codename { get; set; } = string.Empty;

    public string GroupName { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public string? Icon { get; set; }

    public int SortOrder { get; set; }

    public string Status { get; set; } = "A";

    public bool IsAssigned { get; set; }

    public PrivilegeAccessDto Access { get; set; } = new();
}

/// <summary>
/// Respuesta consolidada del BFF con todos los privilegios activos del sistema del rol y su estado de asociación/permisos.
/// </summary>
public sealed class RolePrivilegesTreeResponseDto
{
    public int IdRole { get; set; }

    public int IdSystem { get; set; }

    public List<RolePrivilegeNodeDto> Items { get; set; } = new();
}

/// <summary>
/// Elemento de alta o modificación de permisos granulares de un privilegio asociado a un rol.
/// </summary>
public sealed class RolePrivilegeMutationItemDto
{
    [Range(1, int.MaxValue, ErrorMessage = "El identificador del privilegio debe ser mayor a 0.")]
    public int IdPrivilege { get; set; }

    [Required(ErrorMessage = "La matriz de permisos del privilegio es obligatoria.")]
    public PrivilegeAccessDto Access { get; set; } = PrivilegeAccessDto.DefaultAssociated();
}

/// <summary>
/// Operación de reasignación de padre jerárquico de un privilegio (0 = mover a la raíz).
/// </summary>
public sealed class PrivilegeReparentItemDto
{
    [Range(1, int.MaxValue, ErrorMessage = "El identificador del privilegio debe ser mayor a 0.")]
    public int IdPrivilege { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "El identificador del privilegio padre debe ser mayor o igual a 0.")]
    public int NewIdParent { get; set; }
}

/// <summary>
/// Operación de reordenamiento de un privilegio dentro de su nivel jerárquico (sort_order >= 0).
/// </summary>
public sealed class PrivilegeSortOrderItemDto
{
    [Range(1, int.MaxValue, ErrorMessage = "El identificador del privilegio debe ser mayor a 0.")]
    public int IdPrivilege { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "El orden del privilegio (sort_order) debe ser mayor o igual a 0.")]
    public int NewSortOrder { get; set; }
}

/// <summary>
/// Solicitud consolidada para sincronizar asociaciones de privilegios, permisos granulares y jerarquía desde "Ver Privilegios".
/// </summary>
public sealed class SyncRolePrivilegesRequestDto : IValidatableObject
{
    public const int MaxPrivilegesPerSync = 200;

    public List<RolePrivilegeMutationItemDto> AddPrivileges { get; set; } = new();

    public List<RolePrivilegeMutationItemDto> UpdatePrivileges { get; set; } = new();

    public List<int> RemovePrivilegeIds { get; set; } = new();

    public List<PrivilegeReparentItemDto> ReparentChanges { get; set; } = new();

    public List<PrivilegeSortOrderItemDto> SortOrderChanges { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var addList = AddPrivileges ?? new List<RolePrivilegeMutationItemDto>();
        var updateList = UpdatePrivileges ?? new List<RolePrivilegeMutationItemDto>();
        var removeList = RemovePrivilegeIds ?? new List<int>();
        var reparentList = ReparentChanges ?? new List<PrivilegeReparentItemDto>();
        var sortOrderList = SortOrderChanges ?? new List<PrivilegeSortOrderItemDto>();

        if (addList.Count == 0 &&
            updateList.Count == 0 &&
            removeList.Count == 0 &&
            reparentList.Count == 0 &&
            sortOrderList.Count == 0)
        {
            yield return new ValidationResult(
                "Debe especificar al menos un cambio de privilegios, jerarquía u orden para sincronizar.",
                new[]
                {
                    nameof(AddPrivileges),
                    nameof(UpdatePrivileges),
                    nameof(RemovePrivilegeIds),
                    nameof(ReparentChanges),
                    nameof(SortOrderChanges)
                });
        }

        if (addList.Count + updateList.Count + removeList.Count > MaxPrivilegesPerSync)
        {
            yield return new ValidationResult(
                $"No se pueden sincronizar más de {MaxPrivilegesPerSync} cambios de asignación de privilegios en una sola operación.",
                new[] { nameof(AddPrivileges), nameof(UpdatePrivileges), nameof(RemovePrivilegeIds) });
        }

        if (reparentList.Count > MaxPrivilegesPerSync)
        {
            yield return new ValidationResult(
                $"No se pueden sincronizar más de {MaxPrivilegesPerSync} cambios de jerarquía en una sola operación.",
                new[] { nameof(ReparentChanges) });
        }

        if (sortOrderList.Count > MaxPrivilegesPerSync)
        {
            yield return new ValidationResult(
                $"No se pueden sincronizar más de {MaxPrivilegesPerSync} cambios de orden en una sola operación.",
                new[] { nameof(SortOrderChanges) });
        }

        if (addList.Any(item => item is null || item.IdPrivilege <= 0))
        {
            yield return new ValidationResult(
                "Los privilegios seleccionados para asociar deben tener un identificador mayor a 0.",
                new[] { nameof(AddPrivileges) });
        }

        if (addList.Any(item => item is not null && item.Access is null))
        {
            yield return new ValidationResult(
                "Todos los privilegios a asociar deben incluir su matriz de permisos.",
                new[] { nameof(AddPrivileges) });
        }

        if (updateList.Any(item => item is null || item.IdPrivilege <= 0))
        {
            yield return new ValidationResult(
                "Los privilegios seleccionados para actualizar permisos deben tener un identificador mayor a 0.",
                new[] { nameof(UpdatePrivileges) });
        }

        if (updateList.Any(item => item is not null && item.Access is null))
        {
            yield return new ValidationResult(
                "Todos los privilegios a actualizar deben incluir su matriz de permisos.",
                new[] { nameof(UpdatePrivileges) });
        }

        if (removeList.Any(id => id <= 0))
        {
            yield return new ValidationResult(
                "Los privilegios seleccionados para desasociar deben tener un identificador mayor a 0.",
                new[] { nameof(RemovePrivilegeIds) });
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
                "El orden del privilegio (sort_order) debe ser mayor o igual a 0.",
                new[] { nameof(SortOrderChanges) });
        }

        var addIds = new HashSet<int>();
        foreach (var item in addList)
        {
            if (item is not null && item.IdPrivilege > 0 && !addIds.Add(item.IdPrivilege))
            {
                yield return new ValidationResult(
                    "Existen privilegios duplicados en la lista de privilegios a asociar.",
                    new[] { nameof(AddPrivileges) });
                break;
            }
        }

        var updateIds = new HashSet<int>();
        foreach (var item in updateList)
        {
            if (item is not null && item.IdPrivilege > 0 && !updateIds.Add(item.IdPrivilege))
            {
                yield return new ValidationResult(
                    "Existen privilegios duplicados en la lista de privilegios a actualizar.",
                    new[] { nameof(UpdatePrivileges) });
                break;
            }
        }

        var removeIds = new HashSet<int>();
        foreach (var id in removeList)
        {
            if (id > 0 && !removeIds.Add(id))
            {
                yield return new ValidationResult(
                    "Existen privilegios duplicados en la lista de privilegios a desasociar.",
                    new[] { nameof(RemovePrivilegeIds) });
                break;
            }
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

        if (addIds.Overlaps(updateIds) ||
            addIds.Overlaps(removeIds) ||
            updateIds.Overlaps(removeIds))
        {
            yield return new ValidationResult(
                "Un mismo privilegio no puede incluirse simultáneamente en altas, actualizaciones y bajas en la misma operación.",
                new[] { nameof(AddPrivileges), nameof(UpdatePrivileges), nameof(RemovePrivilegeIds) });
        }
    }
}

/// <summary>
/// Respuesta consolidada del BFF tras sincronizar privilegios y jerarquía de un rol.
/// </summary>
public sealed class SyncRolePrivilegesResponseDto
{
    public int IdRole { get; set; }

    public int IdSystem { get; set; }

    public List<RolePrivilegeNodeDto> Items { get; set; } = new();

    public int AddedCount { get; set; }

    public int UpdatedCount { get; set; }

    public int RemovedCount { get; set; }

    public int ReparentedCount { get; set; }

    public int ReorderedCount { get; set; }
}
