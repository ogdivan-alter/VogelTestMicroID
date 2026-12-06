using Vogel.Shared.DTOs;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmRole;

/// <summary>
/// Modelo en memoria para representar un nodo del árbol de privilegios dentro de <see cref="AdmRolePrivilegesModal"/>.
/// </summary>
public sealed class RolePrivilegeNodeViewModel
{
    public int IdPrivilege { get; init; }
    public int IdSystem { get; init; }
    public string Codename { get; init; } = string.Empty;
    public string GroupName { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Action { get; init; } = string.Empty;
    public string? Icon { get; init; }

    public int InitialIdParent { get; set; }
    public int InitialSortOrder { get; set; }
    public bool InitialIsAssigned { get; set; }
    public PrivilegeAccessDto InitialAccess { get; set; } = PrivilegeAccessDto.None();

    public int IdParent { get; set; }
    public int SortOrder { get; set; }
    public bool IsAssigned { get; set; }
    public PrivilegeAccessDto Access { get; set; } = PrivilegeAccessDto.None();

    public bool IsOrphaned { get; set; }
    public List<RolePrivilegeNodeViewModel> Children { get; } = new();
}
