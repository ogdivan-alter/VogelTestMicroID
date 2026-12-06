using Microsoft.AspNetCore.Components;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmPriv;

/// <summary>
/// Code-behind del nodo recursivo del árbol de Administración de Privilegios (<see cref="AdmPrivList"/>).
/// </summary>
public partial class AdmPrivTreeNode : ComponentBase
{
    [Parameter, EditorRequired]
    public AdmPrivTreeNodeViewModel Node { get; set; } = default!;

    [Parameter]
    public int? SelectedPrivilegeId { get; set; }

    [Parameter]
    public int? DraggedPrivilegeId { get; set; }

    [Parameter]
    public bool CanModify { get; set; }

    [Parameter]
    public bool IsBusy { get; set; }

    [Parameter]
    public bool IsLastSibling { get; set; }

    [Parameter]
    public EventCallback<int> OnSelectNode { get; set; }

    [Parameter]
    public EventCallback<int> OnDragStartNode { get; set; }

    [Parameter]
    public EventCallback OnDragEndNode { get; set; }

    [Parameter]
    public EventCallback<int> OnDropOnNode { get; set; }

    [Parameter]
    public EventCallback<(int TargetPrivilegeId, bool InsertAfter)> OnDropReorderNode { get; set; }

    protected bool IsDragOver { get; private set; }
    protected bool IsDropBeforeOver { get; private set; }
    protected bool IsDropAfterOver { get; private set; }

    protected bool CanOrganizeNode => CanModify && Node.IsActive;
    protected bool IsSelected => SelectedPrivilegeId == Node.IdPrivilege;
    protected bool IsDraggingAny => DraggedPrivilegeId is not null && DraggedPrivilegeId != Node.IdPrivilege;

    protected async Task HandleSelectAsync()
    {
        await OnSelectNode.InvokeAsync(Node.IdPrivilege);
    }

    protected async Task HandleDragStart()
    {
        if (!CanOrganizeNode || IsBusy)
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
        if (!CanOrganizeNode || IsBusy || DraggedPrivilegeId is null || DraggedPrivilegeId == Node.IdPrivilege)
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
        if (!CanOrganizeNode || IsBusy)
        {
            return;
        }

        await OnDropOnNode.InvokeAsync(Node.IdPrivilege);
    }

    protected void HandleDropBeforeDragOver()
    {
        if (!CanOrganizeNode || IsBusy || DraggedPrivilegeId is null || DraggedPrivilegeId == Node.IdPrivilege)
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
        if (!CanOrganizeNode || IsBusy)
        {
            return;
        }

        await OnDropReorderNode.InvokeAsync((Node.IdPrivilege, false));
    }

    protected void HandleDropAfterDragOver()
    {
        if (!CanOrganizeNode || IsBusy || DraggedPrivilegeId is null || DraggedPrivilegeId == Node.IdPrivilege)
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
        if (!CanOrganizeNode || IsBusy)
        {
            return;
        }

        await OnDropReorderNode.InvokeAsync((Node.IdPrivilege, true));
    }
}
