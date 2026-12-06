using Vogel.Shared.DTOs;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmPriv;

/// <summary>
/// Modelo en memoria para representar un nodo del árbol administrativo de privilegios en <see cref="AdmPrivList"/>.
/// </summary>
public sealed class AdmPrivTreeNodeViewModel
{
    public PrivilegeAdminItemDto Item { get; init; } = default!;

    public int IdPrivilege => Item.IdPrivilege;
    public int IdSystem => Item.IdSystem;
    public int IdParent => Item.IdParent > 0 ? Item.IdParent : 0;
    public int SortOrder => Item.SortOrder;
    public string Codename => Item.Codename;
    public string Title => Item.Title;
    public string GroupName => Item.GroupName;
    public string Action => Item.Action;
    public string? Icon => Item.Icon;
    public string Status => Item.Status;

    public bool IsActive => string.Equals(Item.Status, "A", StringComparison.OrdinalIgnoreCase);
    public bool IsInactive => string.Equals(Item.Status, "I", StringComparison.OrdinalIgnoreCase);

    public bool IsOrphaned { get; set; }
    public List<AdmPrivTreeNodeViewModel> Children { get; } = new();
}
