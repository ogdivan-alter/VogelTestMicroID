using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmPriv;

/// <summary>
/// Code-behind de la vista de árbol de Administración de Privilegios.
/// Renderiza los privilegios filtrados en esquema jerárquico ordenado por orden ascendente,
/// permite reordenar (Subir/Bajar y Drag &amp; Drop) y reasignar padre con guardado inmediato contra el BFF,
/// y expone las acciones RBAC de detalle (editar, consultar y reactivar) sobre el privilegio seleccionado.
/// </summary>
public partial class AdmPrivList : ComponentBase, IDisposable
{
    private const string ModuleRouteAction = "/admsec/priv";

    [Inject]
    protected SessionState SessionState { get; set; } = default!;

    [Inject]
    protected IAdmPrivStateService AdmPrivState { get; set; } = default!;

    [Inject]
    protected NavigationManager NavigationManager { get; set; } = default!;

    [Parameter]
    public BlockWork? BlockWork { get; set; }

    private readonly Dictionary<int, AdmPrivTreeNodeViewModel> _nodesById = new();

    private string EffectiveCodename =>
        !string.IsNullOrWhiteSpace(BlockWork?.Codename) ? BlockWork.Codename : AdmPrivState.ModuleCodename;

    private bool HasModuleAccess(PrivilegeAction action) =>
        SessionState.IsSystemAdmin &&
        (SessionState.HasPrivilegeAccessByAction(ModuleRouteAction, action) ||
         SessionState.HasPrivilegeAccess(EffectiveCodename, action));

    protected bool CanRead => HasModuleAccess(PrivilegeAction.Read);

    protected bool CanCreate => HasModuleAccess(PrivilegeAction.Create);

    protected bool CanModify => HasModuleAccess(PrivilegeAction.Modify);

    protected int? SelectedPrivilegeId { get; private set; }
    protected int? DraggedPrivilegeId { get; private set; }
    protected bool IsRootDragOver { get; private set; }
    protected bool IsOrganizing { get; private set; }
    protected int? ReactivatingPrivilegeId { get; private set; }

    protected IReadOnlyList<AdmPrivTreeNodeViewModel> RootNodes { get; private set; } = Array.Empty<AdmPrivTreeNodeViewModel>();

    protected AdmPrivTreeNodeViewModel? SelectedNode =>
        SelectedPrivilegeId is { } id && _nodesById.TryGetValue(id, out var node)
            ? node
            : null;

    protected bool IsBusy => IsOrganizing || AdmPrivState.IsLoading || ReactivatingPrivilegeId.HasValue;

    protected bool HasSuccessMessage => !string.IsNullOrWhiteSpace(AdmPrivState.SuccessMessage);

    protected bool HasErrorMessage => !string.IsNullOrWhiteSpace(AdmPrivState.ErrorMessage);

    protected bool CanMoveSelectedUp
    {
        get
        {
            if (!CanModify || IsBusy || SelectedNode is not { IsActive: true })
            {
                return false;
            }

            var siblings = GetOrderedActiveSiblings(SelectedNode.IdParent);
            var index = siblings.FindIndex(n => n.IdPrivilege == SelectedNode.IdPrivilege);
            return index > 0;
        }
    }

    protected bool CanMoveSelectedDown
    {
        get
        {
            if (!CanModify || IsBusy || SelectedNode is not { IsActive: true })
            {
                return false;
            }

            var siblings = GetOrderedActiveSiblings(SelectedNode.IdParent);
            var index = siblings.FindIndex(n => n.IdPrivilege == SelectedNode.IdPrivilege);
            return index >= 0 && index < siblings.Count - 1;
        }
    }

    protected override void OnInitialized()
    {
        AdmPrivState.OnStateChanged += HandleStateChanged;
        RebuildTree();
    }

    protected bool IsReactivating(int idPrivilege)
    {
        return ReactivatingPrivilegeId == idPrivilege;
    }

    protected void HandleSelectNode(int idPrivilege)
    {
        if (_nodesById.ContainsKey(idPrivilege))
        {
            SelectedPrivilegeId = idPrivilege;
        }
    }

    protected void HandleDragStartNode(int idPrivilege)
    {
        if (!CanModify || IsBusy)
        {
            return;
        }

        if (!_nodesById.TryGetValue(idPrivilege, out var node) || !node.IsActive)
        {
            return;
        }

        AdmPrivState.ClearMessages();
        DraggedPrivilegeId = idPrivilege;
    }

    protected void HandleDragEndNode()
    {
        DraggedPrivilegeId = null;
        IsRootDragOver = false;
    }

    protected void HandleRootDragOver()
    {
        if (!CanModify || IsBusy || DraggedPrivilegeId is null)
        {
            return;
        }

        IsRootDragOver = true;
    }

    protected void HandleRootDragLeave()
    {
        IsRootDragOver = false;
    }

    protected async Task HandleDropOnRootAsync()
    {
        IsRootDragOver = false;
        if (!CanModify || IsBusy || DraggedPrivilegeId is not { } draggedId)
        {
            DraggedPrivilegeId = null;
            return;
        }

        DraggedPrivilegeId = null;
        await TryReparentNodeAsync(draggedId, 0);
    }

    protected async Task HandleDropOnNodeAsync(int targetParentId)
    {
        IsRootDragOver = false;
        if (!CanModify || IsBusy || DraggedPrivilegeId is not { } draggedId)
        {
            DraggedPrivilegeId = null;
            return;
        }

        DraggedPrivilegeId = null;
        await TryReparentNodeAsync(draggedId, targetParentId);
    }

    protected async Task HandleDropReorderNodeAsync((int TargetPrivilegeId, bool InsertAfter) args)
    {
        IsRootDragOver = false;
        if (!CanModify || IsBusy || DraggedPrivilegeId is not { } draggedId)
        {
            DraggedPrivilegeId = null;
            return;
        }

        DraggedPrivilegeId = null;
        await TryReorderDropAsync(draggedId, args.TargetPrivilegeId, args.InsertAfter);
    }

    protected Task HandleMoveSelectedUpAsync()
    {
        return SelectedNode is not null
            ? TryMovePrivilegeAsync(SelectedNode.IdPrivilege, -1)
            : Task.CompletedTask;
    }

    protected Task HandleMoveSelectedDownAsync()
    {
        return SelectedNode is not null
            ? TryMovePrivilegeAsync(SelectedNode.IdPrivilege, 1)
            : Task.CompletedTask;
    }

    /// <summary>
    /// Sube o baja un privilegio activo una posición dentro de su nivel jerárquico y guarda inmediatamente contra el BFF.
    /// </summary>
    public async Task<bool> TryMovePrivilegeAsync(int idPrivilege, int direction)
    {
        if (!CanModify || IsBusy || !_nodesById.TryGetValue(idPrivilege, out var node) || !node.IsActive)
        {
            return false;
        }

        var siblings = GetOrderedActiveSiblings(node.IdParent);
        var currentIndex = siblings.FindIndex(n => n.IdPrivilege == idPrivilege);
        var targetIndex = currentIndex + direction;
        if (currentIndex < 0 || targetIndex < 0 || targetIndex >= siblings.Count)
        {
            return false;
        }

        (siblings[currentIndex], siblings[targetIndex]) = (siblings[targetIndex], siblings[currentIndex]);

        var sortChanges = BuildSortOrderDelta(siblings);
        if (sortChanges.Count == 0)
        {
            return false;
        }

        SelectedPrivilegeId = idPrivilege;
        return await PersistHierarchyChangeAsync(new SyncPrivilegesHierarchyRequestDto
        {
            SortOrderChanges = sortChanges
        });
    }

    /// <summary>
    /// Reasigna el padre de un privilegio activo (0 = raíz) validando ciclos y guarda inmediatamente contra el BFF.
    /// </summary>
    public async Task<bool> TryReparentNodeAsync(int draggedId, int newParentId)
    {
        if (!CanModify || IsBusy || !_nodesById.TryGetValue(draggedId, out var draggedNode) || !draggedNode.IsActive)
        {
            return false;
        }

        var normalizedParent = newParentId > 0 ? newParentId : 0;
        if (normalizedParent == draggedId)
        {
            AdmPrivState.SetErrorMessage("No es posible asignar un privilegio como padre de sí mismo.");
            return false;
        }

        if (normalizedParent > 0)
        {
            if (!_nodesById.TryGetValue(normalizedParent, out var parentNode) || !parentNode.IsActive)
            {
                AdmPrivState.SetErrorMessage("El privilegio padre destino no está disponible o se encuentra inactivo.");
                return false;
            }

            if (IsDescendantOf(candidateId: normalizedParent, ancestorId: draggedId))
            {
                AdmPrivState.SetErrorMessage("No es posible mover un privilegio dentro de uno de sus propios descendientes.");
                return false;
            }
        }

        if (draggedNode.IdParent == normalizedParent)
        {
            return false;
        }

        SelectedPrivilegeId = draggedId;
        return await PersistHierarchyChangeAsync(new SyncPrivilegesHierarchyRequestDto
        {
            ReparentChanges =
            [
                new PrivilegeReparentItemDto
                {
                    IdPrivilege = draggedId,
                    NewIdParent = normalizedParent
                }
            ]
        });
    }

    /// <summary>
    /// Reubica un privilegio activo mediante Drag &amp; Drop antes o después de un nodo destino y guarda inmediatamente contra el BFF.
    /// </summary>
    public async Task<bool> TryReorderDropAsync(int draggedId, int targetPrivilegeId, bool insertAfter)
    {
        if (!CanModify || IsBusy ||
            draggedId == targetPrivilegeId ||
            !_nodesById.TryGetValue(draggedId, out var draggedNode) ||
            !draggedNode.IsActive ||
            !_nodesById.TryGetValue(targetPrivilegeId, out var targetNode) ||
            !targetNode.IsActive)
        {
            return false;
        }

        var targetParentId = targetNode.IdParent;
        if (targetParentId == draggedId)
        {
            AdmPrivState.SetErrorMessage("No es posible asignar un privilegio como padre de sí mismo.");
            return false;
        }

        if (targetParentId > 0 && IsDescendantOf(candidateId: targetParentId, ancestorId: draggedId))
        {
            AdmPrivState.SetErrorMessage("No es posible mover un privilegio dentro de uno de sus propios descendientes.");
            return false;
        }

        var siblings = GetOrderedActiveSiblings(targetParentId)
            .Where(n => n.IdPrivilege != draggedId)
            .ToList();

        var targetIndex = siblings.FindIndex(n => n.IdPrivilege == targetPrivilegeId);
        if (targetIndex < 0)
        {
            return false;
        }

        var insertIndex = insertAfter ? targetIndex + 1 : targetIndex;
        siblings.Insert(insertIndex, draggedNode);

        var reparentChanges = new List<PrivilegeReparentItemDto>();
        if (draggedNode.IdParent != targetParentId)
        {
            reparentChanges.Add(new PrivilegeReparentItemDto
            {
                IdPrivilege = draggedId,
                NewIdParent = targetParentId
            });
        }

        var sortChanges = BuildSortOrderDelta(siblings);
        if (reparentChanges.Count == 0 && sortChanges.Count == 0)
        {
            return false;
        }

        SelectedPrivilegeId = draggedId;
        return await PersistHierarchyChangeAsync(new SyncPrivilegesHierarchyRequestDto
        {
            ReparentChanges = reparentChanges,
            SortOrderChanges = sortChanges
        });
    }

    protected void HandleEditClick(PrivilegeAdminItemDto item)
    {
        if (!CanModify || !CanRead || !string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        AdmPrivState.ClearMessages();
        AdmPrivState.SetSelectedEditPrivilegeId(item.IdPrivilege);
        NavigationManager.NavigateTo("/admsec/priv/edit");
    }

    protected void HandleViewClick(PrivilegeAdminItemDto item)
    {
        if (!CanRead || !string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        AdmPrivState.ClearMessages();
        AdmPrivState.SetSelectedEditPrivilegeId(item.IdPrivilege);
        NavigationManager.NavigateTo("/admsec/priv/edit");
    }

    protected async Task HandleReactivateClickAsync(PrivilegeAdminItemDto item)
    {
        if (!CanCreate || !string.Equals(item.Status, "I", StringComparison.OrdinalIgnoreCase) || ReactivatingPrivilegeId.HasValue)
        {
            return;
        }

        ReactivatingPrivilegeId = item.IdPrivilege;
        StateHasChanged();

        try
        {
            await AdmPrivState.ReactivateAsync(item.IdPrivilege);
        }
        finally
        {
            ReactivatingPrivilegeId = null;
            StateHasChanged();
        }
    }

    protected void DismissAlert()
    {
        AdmPrivState.ClearMessages();
    }

    protected string GetParentDisplayName(AdmPrivTreeNodeViewModel node)
    {
        if (node.IdParent <= 0)
        {
            return "Raíz";
        }

        var parent = AdmPrivState.AllItems.FirstOrDefault(p => p.IdPrivilege == node.IdParent);
        return parent is not null
            ? $"{parent.Title} ({parent.Codename})"
            : "Raíz (padre no disponible)";
    }

    protected virtual void RequestRender()
    {
        StateHasChanged();
    }

    private async Task<bool> PersistHierarchyChangeAsync(SyncPrivilegesHierarchyRequestDto request)
    {
        IsOrganizing = true;
        RequestRender();

        try
        {
            var result = await AdmPrivState.SyncHierarchyAsync(request);
            return result.Success;
        }
        finally
        {
            IsOrganizing = false;
            RebuildTree();
            RequestRender();
        }
    }

    private void RebuildTree()
    {
        _nodesById.Clear();

        var allById = AdmPrivState.AllItems.ToDictionary(i => i.IdPrivilege);
        var visibleIds = new HashSet<int>();

        foreach (var item in AdmPrivState.FilteredItems)
        {
            visibleIds.Add(item.IdPrivilege);

            if (!string.IsNullOrWhiteSpace(AdmPrivState.TitleFilter) &&
                string.IsNullOrWhiteSpace(AdmPrivState.IdParentFilter))
            {
                var parentId = item.IdParent;
                var guard = new HashSet<int> { item.IdPrivilege };
                while (parentId > 0 && guard.Add(parentId) && allById.TryGetValue(parentId, out var parent))
                {
                    if (string.Equals(AdmPrivState.StatusFilter, "ALL", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(parent.Status, AdmPrivState.StatusFilter, StringComparison.OrdinalIgnoreCase))
                    {
                        visibleIds.Add(parent.IdPrivilege);
                    }

                    parentId = parent.IdParent;
                }
            }
        }

        foreach (var id in visibleIds)
        {
            if (allById.TryGetValue(id, out var item))
            {
                _nodesById[id] = new AdmPrivTreeNodeViewModel { Item = item };
            }
        }

        var roots = new List<AdmPrivTreeNodeViewModel>();
        foreach (var node in _nodesById.Values
                     .OrderBy(n => n.SortOrder)
                     .ThenBy(n => n.GroupName, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(n => n.Codename, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(n => n.IdPrivilege))
        {
            AdmPrivTreeNodeViewModel? parentNode = null;
            var hasVisibleParent =
                node.IdParent > 0 &&
                node.IdParent != node.IdPrivilege &&
                _nodesById.TryGetValue(node.IdParent, out parentNode);

            if (hasVisibleParent && !WouldFormRenderCycle(node.IdPrivilege, parentNode!.IdPrivilege))
            {
                parentNode.Children.Add(node);
            }
            else
            {
                var parentExistsActive =
                    node.IdParent > 0 &&
                    allById.TryGetValue(node.IdParent, out var rawParent) &&
                    string.Equals(rawParent.Status, "A", StringComparison.OrdinalIgnoreCase);

                node.IsOrphaned = node.IdParent > 0 && !parentExistsActive;
                roots.Add(node);
            }
        }

        RootNodes = roots;

        if (SelectedPrivilegeId is null || !_nodesById.ContainsKey(SelectedPrivilegeId.Value))
        {
            SelectedPrivilegeId = RootNodes.FirstOrDefault()?.IdPrivilege;
        }
    }

    private List<AdmPrivTreeNodeViewModel> GetOrderedActiveSiblings(int idParent)
    {
        var normalizedParent = idParent > 0 ? idParent : 0;
        return AdmPrivState.AllItems
            .Where(p => string.Equals(p.Status, "A", StringComparison.OrdinalIgnoreCase) &&
                        (p.IdParent > 0 ? p.IdParent : 0) == normalizedParent)
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.GroupName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Codename, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.IdPrivilege)
            .Select(p => new AdmPrivTreeNodeViewModel { Item = p })
            .ToList();
    }

    private static List<PrivilegeSortOrderItemDto> BuildSortOrderDelta(List<AdmPrivTreeNodeViewModel> orderedSiblings)
    {
        var changes = new List<PrivilegeSortOrderItemDto>();
        for (var i = 0; i < orderedSiblings.Count; i++)
        {
            if (orderedSiblings[i].SortOrder != i)
            {
                changes.Add(new PrivilegeSortOrderItemDto
                {
                    IdPrivilege = orderedSiblings[i].IdPrivilege,
                    NewSortOrder = i
                });
            }
        }

        return changes;
    }

    private bool IsDescendantOf(int candidateId, int ancestorId)
    {
        var allById = AdmPrivState.AllItems.ToDictionary(i => i.IdPrivilege);
        var current = candidateId;
        var visited = new HashSet<int>();

        while (current > 0 && visited.Add(current))
        {
            if (!allById.TryGetValue(current, out var item))
            {
                return false;
            }

            if (item.IdParent == ancestorId)
            {
                return true;
            }

            current = item.IdParent;
        }

        return false;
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

    protected virtual void RequestAsyncRender()
    {
        _ = InvokeAsync(StateHasChanged);
    }

    private void HandleStateChanged()
    {
        RebuildTree();
        RequestAsyncRender();
    }

    public void Dispose()
    {
        AdmPrivState.OnStateChanged -= HandleStateChanged;
    }
}
