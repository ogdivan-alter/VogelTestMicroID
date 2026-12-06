using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Vogel.Client.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmRole;

/// <summary>
/// Code-behind del diálogo flotante "Ver Privilegios" para asignar privilegios a un rol,
/// editar permisos granulares y reubicar jerarquía mediante Drag &amp; Drop con guardado diferido.
/// </summary>
public partial class AdmRolePrivilegesModal : ComponentBase
{
    private const string PrivilegeModuleAction = "/admsec/priv";

    [Inject]
    protected IAdmRoleStateService AdmRoleState { get; set; } = default!;

    [Inject]
    protected SessionState SessionState { get; set; } = default!;

    [Parameter]
    public int IdRole { get; set; }

    [Parameter]
    public int? TargetSystemId { get; set; }

    [Parameter]
    public string RoleName { get; set; } = string.Empty;

    [Parameter]
    public string RoleCodename { get; set; } = string.Empty;

    [Parameter]
    public bool CanModify { get; set; }

    [Parameter]
    public EventCallback OnClose { get; set; }

    [Parameter]
    public EventCallback OnUnauthorized { get; set; }

    [Parameter]
    public EventCallback<string> OnSaved { get; set; }

    private readonly Dictionary<int, RolePrivilegeNodeViewModel> _nodesById = new();
    private bool _hasLoaded;
    private int _loadedRoleId;
    private int? _loadedSystemId;

    protected bool IsLoading { get; private set; }
    protected bool IsSaving { get; private set; }
    protected string? ErrorMessage { get; private set; }
    protected string SearchFilter { get; private set; } = string.Empty;
    protected int? SelectedPrivilegeId { get; private set; }
    protected int? DraggedPrivilegeId { get; private set; }
    protected bool IsRootDragOver { get; private set; }

    protected IReadOnlyList<RolePrivilegeNodeViewModel> RootNodes { get; private set; } = Array.Empty<RolePrivilegeNodeViewModel>();

    protected string HeaderSubtitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(RoleName) && !string.IsNullOrWhiteSpace(RoleCodename))
            {
                return $"{RoleName} ({RoleCodename})";
            }

            return !string.IsNullOrWhiteSpace(RoleName) ? RoleName : RoleCodename;
        }
    }

    protected bool CanReparent =>
        CanModify &&
        SessionState.IsSystemAdmin &&
        SessionState.HasPrivilegeAccessByAction(PrivilegeModuleAction, PrivilegeAction.Modify);

    protected int TotalCount => _nodesById.Count;
    protected int AssignedCount => _nodesById.Values.Count(n => n.IsAssigned);

    protected RolePrivilegeNodeViewModel? SelectedNode =>
        SelectedPrivilegeId is { } id && _nodesById.TryGetValue(id, out var node)
            ? node
            : null;

    protected bool CanEditSelectedPermissions =>
        CanModify && !IsLoading && !IsSaving && SelectedNode is { IsAssigned: true };

    protected bool CanMoveSelectedUp
    {
        get
        {
            if (!CanReparent || IsLoading || IsSaving || SelectedNode is null)
            {
                return false;
            }

            var siblings = GetOrderedSiblings(SelectedNode.IdParent);
            var index = siblings.FindIndex(n => n.IdPrivilege == SelectedNode.IdPrivilege);
            return index > 0;
        }
    }

    protected bool CanMoveSelectedDown
    {
        get
        {
            if (!CanReparent || IsLoading || IsSaving || SelectedNode is null)
            {
                return false;
            }

            var siblings = GetOrderedSiblings(SelectedNode.IdParent);
            var index = siblings.FindIndex(n => n.IdPrivilege == SelectedNode.IdPrivilege);
            return index >= 0 && index < siblings.Count - 1;
        }
    }

    private List<RolePrivilegeMutationItemDto> PendingAddPrivileges =>
        _nodesById.Values
            .Where(n => !n.InitialIsAssigned && n.IsAssigned)
            .Select(n => new RolePrivilegeMutationItemDto
            {
                IdPrivilege = n.IdPrivilege,
                Access = n.Access.Copy()
            })
            .ToList();

    private List<RolePrivilegeMutationItemDto> PendingUpdatePrivileges =>
        _nodesById.Values
            .Where(n => n.InitialIsAssigned && n.IsAssigned && n.Access != n.InitialAccess)
            .Select(n => new RolePrivilegeMutationItemDto
            {
                IdPrivilege = n.IdPrivilege,
                Access = n.Access.Copy()
            })
            .ToList();

    private List<int> PendingRemovePrivilegeIds =>
        _nodesById.Values
            .Where(n => n.InitialIsAssigned && !n.IsAssigned)
            .Select(n => n.IdPrivilege)
            .ToList();

    private List<PrivilegeReparentItemDto> PendingReparentChanges =>
        _nodesById.Values
            .Where(n => n.IdParent != n.InitialIdParent)
            .Select(n => new PrivilegeReparentItemDto
            {
                IdPrivilege = n.IdPrivilege,
                NewIdParent = n.IdParent
            })
            .ToList();

    private List<PrivilegeSortOrderItemDto> PendingSortOrderChanges =>
        _nodesById.Values
            .Where(n => n.SortOrder != n.InitialSortOrder)
            .Select(n => new PrivilegeSortOrderItemDto
            {
                IdPrivilege = n.IdPrivilege,
                NewSortOrder = n.SortOrder
            })
            .ToList();

    protected bool HasPendingChanges =>
        PendingAddPrivileges.Count > 0 ||
        PendingUpdatePrivileges.Count > 0 ||
        PendingRemovePrivilegeIds.Count > 0 ||
        PendingReparentChanges.Count > 0 ||
        PendingSortOrderChanges.Count > 0;

    protected string PendingSummaryText
    {
        get
        {
            var parts = new List<string>(5);
            var addCount = PendingAddPrivileges.Count;
            var updCount = PendingUpdatePrivileges.Count;
            var remCount = PendingRemovePrivilegeIds.Count;
            var repCount = PendingReparentChanges.Count;
            var sortCount = PendingSortOrderChanges.Count;

            if (addCount > 0) parts.Add($"+{addCount} asociados");
            if (updCount > 0) parts.Add($"~{updCount} actualizados");
            if (remCount > 0) parts.Add($"-{remCount} removidos");
            if (repCount > 0) parts.Add($"{repCount} reubicados");
            if (sortCount > 0) parts.Add($"{sortCount} reordenados");

            return string.Join(" / ", parts);
        }
    }

    protected bool CanAcceptChanges =>
        CanModify && !IsLoading && !IsSaving && HasPendingChanges;

    protected override async Task OnParametersSetAsync()
    {
        if (_hasLoaded && _loadedRoleId == IdRole && _loadedSystemId == TargetSystemId)
        {
            return;
        }

        _hasLoaded = true;
        _loadedRoleId = IdRole;
        _loadedSystemId = TargetSystemId;

        await LoadTreeAsync();
    }

    private async Task LoadTreeAsync()
    {
        IsLoading = true;
        ErrorMessage = null;
        SearchFilter = string.Empty;
        SelectedPrivilegeId = null;
        DraggedPrivilegeId = null;

        try
        {
            var result = await AdmRoleState.GetRolePrivilegesAsync(IdRole, TargetSystemId);
            if (!result.Success || result.Data is null)
            {
                if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                {
                    await OnUnauthorized.InvokeAsync();
                    return;
                }

                _nodesById.Clear();
                RootNodes = Array.Empty<RolePrivilegeNodeViewModel>();
                ErrorMessage = result.ErrorMessage ?? "No fue posible consultar los privilegios del rol.";
                return;
            }

            ApplyTreePayload(result.Data.Items);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ApplyTreePayload(IEnumerable<RolePrivilegeNodeDto>? items)
    {
        _nodesById.Clear();
        foreach (var item in items ?? Array.Empty<RolePrivilegeNodeDto>())
        {
            var initialAccess = (item.Access ?? PrivilegeAccessDto.None()).Copy();
            var normalizedParent = item.IdParent > 0 ? item.IdParent : 0;

            _nodesById[item.IdPrivilege] = new RolePrivilegeNodeViewModel
            {
                IdPrivilege = item.IdPrivilege,
                IdSystem = item.IdSystem,
                Codename = item.Codename,
                GroupName = item.GroupName,
                Title = item.Title,
                Action = item.Action,
                Icon = item.Icon,
                InitialIdParent = normalizedParent,
                InitialSortOrder = item.SortOrder >= 0 ? item.SortOrder : 0,
                InitialIsAssigned = item.IsAssigned,
                InitialAccess = initialAccess,
                IdParent = normalizedParent,
                SortOrder = item.SortOrder >= 0 ? item.SortOrder : 0,
                IsAssigned = item.IsAssigned,
                Access = initialAccess.Copy()
            };
        }

        RebuildTree();

        if (SelectedPrivilegeId is null || !_nodesById.ContainsKey(SelectedPrivilegeId.Value))
        {
            SelectedPrivilegeId = RootNodes.FirstOrDefault()?.IdPrivilege;
        }
    }

    private void RebuildTree()
    {
        foreach (var node in _nodesById.Values)
        {
            node.Children.Clear();
            node.IsOrphaned = false;
        }

        var visibleIds = ComputeVisibleNodeIds();
        var roots = new List<RolePrivilegeNodeViewModel>();

        foreach (var node in _nodesById.Values
                     .Where(n => visibleIds.Contains(n.IdPrivilege))
                     .OrderBy(n => n.SortOrder)
                     .ThenBy(n => n.GroupName, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(n => n.Codename, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(n => n.IdPrivilege))
        {
            RolePrivilegeNodeViewModel? parentNode = null;
            var hasActiveParent =
                node.IdParent > 0 &&
                node.IdParent != node.IdPrivilege &&
                _nodesById.TryGetValue(node.IdParent, out parentNode);

            if (hasActiveParent && visibleIds.Contains(parentNode!.IdPrivilege) && !WouldFormRenderCycle(node.IdPrivilege, parentNode.IdPrivilege))
            {
                parentNode.Children.Add(node);
            }
            else
            {
                node.IsOrphaned = node.IdParent > 0 && !hasActiveParent;
                roots.Add(node);
            }
        }

        RootNodes = roots;
    }

    private HashSet<int> ComputeVisibleNodeIds()
    {
        if (string.IsNullOrWhiteSpace(SearchFilter))
        {
            return _nodesById.Keys.ToHashSet();
        }

        var term = SearchFilter.Trim();
        var visible = new HashSet<int>();

        foreach (var node in _nodesById.Values)
        {
            var matches =
                node.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                node.Codename.Contains(term, StringComparison.OrdinalIgnoreCase);

            if (!matches)
            {
                continue;
            }

            visible.Add(node.IdPrivilege);
            var parentId = node.IdParent;
            var guard = new HashSet<int> { node.IdPrivilege };
            while (parentId > 0 && guard.Add(parentId) && _nodesById.TryGetValue(parentId, out var parent))
            {
                visible.Add(parent.IdPrivilege);
                parentId = parent.IdParent;
            }
        }

        return visible;
    }

    private bool WouldFormRenderCycle(int nodeId, int targetParentId)
    {
        var current = targetParentId;
        var visited = new HashSet<int> { nodeId };
        while (current > 0)
        {
            if (!visited.Add(current))
            {
                return true;
            }

            if (!_nodesById.TryGetValue(current, out var parent))
            {
                break;
            }

            current = parent.IdParent;
        }

        return false;
    }

    protected void HandleSearchFilterInput(ChangeEventArgs e)
    {
        SearchFilter = e.Value?.ToString() ?? string.Empty;
        RebuildTree();
    }

    protected void HandleToggleAssign((int IdPrivilege, bool IsAssigned) args)
    {
        if (!CanModify || IsSaving || !_nodesById.TryGetValue(args.IdPrivilege, out var node))
        {
            return;
        }

        ErrorMessage = null;
        node.IsAssigned = args.IsAssigned;
        if (args.IsAssigned && node.Access == PrivilegeAccessDto.None())
        {
            node.Access = PrivilegeAccessDto.DefaultAssociated();
        }

        SelectedPrivilegeId = args.IdPrivilege;
    }

    protected void HandleSelectNode(int idPrivilege)
    {
        if (_nodesById.ContainsKey(idPrivilege))
        {
            SelectedPrivilegeId = idPrivilege;
        }
    }

    protected void UpdatePermission(Func<PrivilegeAccessDto, PrivilegeAccessDto> updater)
    {
        if (!CanEditSelectedPermissions || SelectedNode is null)
        {
            return;
        }

        ErrorMessage = null;
        SelectedNode.Access = updater(SelectedNode.Access);
    }

    protected void HandleDragStartNode(int idPrivilege)
    {
        if (!CanReparent || IsSaving)
        {
            return;
        }

        ErrorMessage = null;
        DraggedPrivilegeId = idPrivilege;
    }

    protected void HandleDragEndNode()
    {
        DraggedPrivilegeId = null;
        IsRootDragOver = false;
    }

    protected void HandleDropOnNode(int targetParentId)
    {
        IsRootDragOver = false;
        if (!CanReparent || IsSaving || DraggedPrivilegeId is not { } draggedId)
        {
            DraggedPrivilegeId = null;
            return;
        }

        DraggedPrivilegeId = null;
        TryReparentNode(draggedId, targetParentId);
    }

    protected void HandleRootDragOver()
    {
        if (!CanReparent || IsSaving || DraggedPrivilegeId is null)
        {
            return;
        }

        IsRootDragOver = true;
    }

    protected void HandleRootDragLeave()
    {
        IsRootDragOver = false;
    }

    protected void HandleDropOnRootAsync()
    {
        IsRootDragOver = false;
        if (!CanReparent || IsSaving || DraggedPrivilegeId is not { } draggedId)
        {
            DraggedPrivilegeId = null;
            return;
        }

        DraggedPrivilegeId = null;
        TryReparentNode(draggedId, 0);
    }

    protected void HandleMoveSelectedUp()
    {
        if (SelectedNode is not null)
        {
            TryMovePrivilegeUp(SelectedNode.IdPrivilege);
        }
    }

    protected void HandleMoveSelectedDown()
    {
        if (SelectedNode is not null)
        {
            TryMovePrivilegeDown(SelectedNode.IdPrivilege);
        }
    }

    protected void HandleDropReorderNode((int TargetPrivilegeId, bool InsertAfter) args)
    {
        IsRootDragOver = false;
        if (!CanReparent || IsSaving || DraggedPrivilegeId is not { } draggedId)
        {
            DraggedPrivilegeId = null;
            return;
        }

        DraggedPrivilegeId = null;
        TryReorderDrop(draggedId, args.TargetPrivilegeId, args.InsertAfter);
    }

    /// <summary>
    /// Sube un privilegio una posición dentro de su nivel jerárquico (decrementa su posición / sort_order).
    /// </summary>
    public bool TryMovePrivilegeUp(int idPrivilege) => TryMovePrivilege(idPrivilege, -1);

    /// <summary>
    /// Baja un privilegio una posición dentro de su nivel jerárquico (incrementa su posición / sort_order).
    /// </summary>
    public bool TryMovePrivilegeDown(int idPrivilege) => TryMovePrivilege(idPrivilege, 1);

    private bool TryMovePrivilege(int idPrivilege, int direction)
    {
        if (!CanReparent || IsSaving || !_nodesById.TryGetValue(idPrivilege, out var node))
        {
            return false;
        }

        var siblings = GetOrderedSiblings(node.IdParent);
        var currentIndex = siblings.FindIndex(n => n.IdPrivilege == idPrivilege);
        var targetIndex = currentIndex + direction;
        if (currentIndex < 0 || targetIndex < 0 || targetIndex >= siblings.Count)
        {
            return false;
        }

        (siblings[currentIndex], siblings[targetIndex]) = (siblings[targetIndex], siblings[currentIndex]);
        ReindexSiblingSortOrders(siblings);

        ErrorMessage = null;
        RebuildTree();
        SelectedPrivilegeId = idPrivilege;
        return true;
    }

    /// <summary>
    /// Reubica un nodo mediante Drag &amp; Drop antes o después de un nodo destino,
    /// actualizando su sort_order (y su IdParent si cambia de nivel jerárquico) con validación anti-ciclos.
    /// </summary>
    public bool TryReorderDrop(int draggedId, int targetPrivilegeId, bool insertAfter)
    {
        if (!CanReparent || IsSaving ||
            draggedId == targetPrivilegeId ||
            !_nodesById.TryGetValue(draggedId, out var draggedNode) ||
            !_nodesById.TryGetValue(targetPrivilegeId, out var targetNode))
        {
            return false;
        }

        var targetParentId = targetNode.IdParent > 0 ? targetNode.IdParent : 0;
        if (targetParentId == draggedId)
        {
            ErrorMessage = "No es posible asignar un privilegio como padre de sí mismo.";
            return false;
        }

        if (targetParentId > 0 && IsDescendantOf(candidateId: targetParentId, ancestorId: draggedId))
        {
            ErrorMessage = "No es posible mover un privilegio dentro de uno de sus propios descendientes.";
            return false;
        }

        var siblings = GetOrderedSiblings(targetParentId)
            .Where(n => n.IdPrivilege != draggedId)
            .ToList();

        var targetIndex = siblings.FindIndex(n => n.IdPrivilege == targetPrivilegeId);
        if (targetIndex < 0)
        {
            return false;
        }

        var insertIndex = insertAfter ? targetIndex + 1 : targetIndex;
        siblings.Insert(insertIndex, draggedNode);
        draggedNode.IdParent = targetParentId;
        ReindexSiblingSortOrders(siblings);

        ErrorMessage = null;
        RebuildTree();
        SelectedPrivilegeId = draggedId;
        return true;
    }

    private List<RolePrivilegeNodeViewModel> GetOrderedSiblings(int idParent)
    {
        var normalizedParent = idParent > 0 ? idParent : 0;
        return _nodesById.Values
            .Where(n => (n.IdParent > 0 ? n.IdParent : 0) == normalizedParent)
            .OrderBy(n => n.SortOrder)
            .ThenBy(n => n.GroupName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(n => n.Codename, StringComparer.OrdinalIgnoreCase)
            .ThenBy(n => n.IdPrivilege)
            .ToList();
    }

    private static void ReindexSiblingSortOrders(List<RolePrivilegeNodeViewModel> siblings)
    {
        for (var i = 0; i < siblings.Count; i++)
        {
            siblings[i].SortOrder = i;
        }
    }

    /// <summary>
    /// Reubica un nodo en memoria validando prevención de ciclos (mismo nodo o descendiente).
    /// </summary>
    public bool TryReparentNode(int draggedId, int newParentId)
    {
        if (!CanReparent || !_nodesById.TryGetValue(draggedId, out var draggedNode))
        {
            return false;
        }

        var normalizedParent = newParentId > 0 ? newParentId : 0;
        if (normalizedParent == draggedId)
        {
            ErrorMessage = "No es posible asignar un privilegio como padre de sí mismo.";
            return false;
        }

        if (normalizedParent > 0)
        {
            if (!_nodesById.ContainsKey(normalizedParent))
            {
                ErrorMessage = "El privilegio padre destino no está disponible.";
                return false;
            }

            if (IsDescendantOf(candidateId: normalizedParent, ancestorId: draggedId))
            {
                ErrorMessage = "No es posible mover un privilegio dentro de uno de sus propios descendientes.";
                return false;
            }
        }

        if (draggedNode.IdParent == normalizedParent)
        {
            return false;
        }

        ErrorMessage = null;
        draggedNode.IdParent = normalizedParent;
        RebuildTree();
        SelectedPrivilegeId = draggedId;
        return true;
    }

    private bool IsDescendantOf(int candidateId, int ancestorId)
    {
        var current = candidateId;
        var visited = new HashSet<int>();

        while (current > 0 && visited.Add(current))
        {
            if (!_nodesById.TryGetValue(current, out var node))
            {
                return false;
            }

            if (node.IdParent == ancestorId)
            {
                return true;
            }

            current = node.IdParent;
        }

        return false;
    }

    protected string GetParentDisplayName(RolePrivilegeNodeViewModel node)
    {
        if (node.IdParent <= 0)
        {
            return "Raíz";
        }

        return _nodesById.TryGetValue(node.IdParent, out var parent)
            ? $"{parent.Title} ({parent.Codename})"
            : "Raíz (padre no disponible)";
    }

    protected async Task HandleAcceptChangesAsync()
    {
        if (!CanAcceptChanges)
        {
            return;
        }

        IsSaving = true;
        ErrorMessage = null;

        try
        {
            var request = new SyncRolePrivilegesRequestDto
            {
                AddPrivileges = PendingAddPrivileges,
                UpdatePrivileges = PendingUpdatePrivileges,
                RemovePrivilegeIds = PendingRemovePrivilegeIds,
                ReparentChanges = PendingReparentChanges,
                SortOrderChanges = PendingSortOrderChanges
            };

            var result = await AdmRoleState.SyncRolePrivilegesAsync(IdRole, request, TargetSystemId);
            if (!result.Success || result.Data is null)
            {
                if (result.StatusCode == (int)HttpStatusCode.Unauthorized)
                {
                    await OnUnauthorized.InvokeAsync();
                    return;
                }

                ErrorMessage = result.ErrorMessage ?? "No fue posible actualizar los privilegios del rol.";
                return;
            }

            ApplyTreePayload(result.Data.Items);
            await OnSaved.InvokeAsync("Los privilegios del rol se actualizaron exitosamente.");
        }
        finally
        {
            IsSaving = false;
        }
    }

    protected async Task HandleCloseAsync()
    {
        if (IsSaving)
        {
            return;
        }

        await OnClose.InvokeAsync();
    }

    protected async Task HandleKeyDownAsync(KeyboardEventArgs e)
    {
        if (string.Equals(e.Key, "Escape", StringComparison.OrdinalIgnoreCase))
        {
            await HandleCloseAsync();
        }
    }
}
