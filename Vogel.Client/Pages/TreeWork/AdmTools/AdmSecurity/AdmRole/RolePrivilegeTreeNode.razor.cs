using Microsoft.AspNetCore.Components;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmRole;

/// <summary>
/// Code-behind del nodo recursivo del árbol de privilegios en <see cref="AdmRolePrivilegesModal"/>.
/// </summary>
public partial class RolePrivilegeTreeNode : ComponentBase
{
    [Parameter, EditorRequired]
    public RolePrivilegeNodeViewModel Node { get; set; } = default!;

    [Parameter]
    public int? SelectedPrivilegeId { get; set; }

    [Parameter]
    public int? DraggedPrivilegeId { get; set; }

    [Parameter]
    public bool CanModify { get; set; }

    [Parameter]
    public bool CanReparent { get; set; }

    [Parameter]
    public bool IsSaving { get; set; }

    [Parameter]
    public bool IsFirstSibling { get; set; }

    [Parameter]
    public bool IsLastSibling { get; set; }

    [Parameter]
    public EventCallback<(int IdPrivilege, bool IsAssigned)> OnToggleAssign { get; set; }

    [Parameter]
    public EventCallback<int> OnSelectNode { get; set; }

    [Parameter]
    public EventCallback<int> OnDragStartNode { get; set; }

    [Parameter]
    public EventCallback OnDragEndNode { get; set; }

    [Parameter]
    public EventCallback<int> OnDropOnNode { get; set; }

    [Parameter]
    public EventCallback<int> OnMoveUpNode { get; set; }

    [Parameter]
    public EventCallback<int> OnMoveDownNode { get; set; }

    [Parameter]
    public EventCallback<(int TargetPrivilegeId, bool InsertAfter)> OnDropReorderNode { get; set; }

    protected bool IsDragOver { get; private set; }
    protected bool IsDropBeforeOver { get; private set; }
    protected bool IsDropAfterOver { get; private set; }

    protected bool IsSelected => SelectedPrivilegeId == Node.IdPrivilege;
    protected bool IsDraggingAny => DraggedPrivilegeId is not null && DraggedPrivilegeId != Node.IdPrivilege;

    protected async Task HandleCheckboxChangedAsync(ChangeEventArgs e)
    {
        if (!CanModify || IsSaving)
        {
            return;
        }

        var isChecked = e.Value is bool b && b;
        await OnToggleAssign.InvokeAsync((Node.IdPrivilege, isChecked));
    }

    protected async Task HandleSelectAsync()
    {
        await OnSelectNode.InvokeAsync(Node.IdPrivilege);
    }

    protected async Task HandleDragStart()
    {
        if (!CanReparent || IsSaving)
        {
            return;
        }

        await OnDragStartNode.InvokeAsync(Node.IdPrivilege);
    }

    protected async Task HandleDragEnd()
    {
        IsDragOver = false;
        IsDropBeforeOver = false;
        IsDropAfterOver = false;
        await OnDragEndNode.InvokeAsync();
    }

    protected void HandleDragOver()
    {
        if (!CanReparent || IsSaving || DraggedPrivilegeId is null || DraggedPrivilegeId == Node.IdPrivilege)
        {
            return;
        }

        IsDragOver = true;
    }

    protected void HandleDragLeave()
    {
        IsDragOver = false;
    }

    protected async Task HandleDropAsync()
    {
        IsDragOver = false;
        if (!CanReparent || IsSaving)
        {
            return;
        }

        await OnDropOnNode.InvokeAsync(Node.IdPrivilege);
    }

    protected async Task HandleMoveUpAsync()
    {
        if (!CanReparent || IsSaving || IsFirstSibling)
        {
            return;
        }

        await OnMoveUpNode.InvokeAsync(Node.IdPrivilege);
    }

    protected async Task HandleMoveDownAsync()
    {
        if (!CanReparent || IsSaving || IsLastSibling)
        {
            return;
        }

        await OnMoveDownNode.InvokeAsync(Node.IdPrivilege);
    }

    protected void HandleDropBeforeDragOver()
    {
        if (!CanReparent || IsSaving || DraggedPrivilegeId is null || DraggedPrivilegeId == Node.IdPrivilege)
        {
            return;
        }

        IsDropBeforeOver = true;
    }

    protected void HandleDropBeforeDragLeave()
    {
        IsDropBeforeOver = false;
    }

    protected async Task HandleDropBeforeAsync()
    {
        IsDropBeforeOver = false;
        if (!CanReparent || IsSaving)
        {
            return;
        }

        await OnDropReorderNode.InvokeAsync((Node.IdPrivilege, false));
    }

    protected void HandleDropAfterDragOver()
    {
        if (!CanReparent || IsSaving || DraggedPrivilegeId is null || DraggedPrivilegeId == Node.IdPrivilege)
        {
            return;
        }

        IsDropAfterOver = true;
    }

    protected void HandleDropAfterDragLeave()
    {
        IsDropAfterOver = false;
    }

    protected async Task HandleDropAfterAsync()
    {
        IsDropAfterOver = false;
        if (!CanReparent || IsSaving)
        {
            return;
        }

        await OnDropReorderNode.InvokeAsync((Node.IdPrivilege, true));
    }
}
