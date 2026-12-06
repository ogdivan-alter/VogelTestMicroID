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
    public EventCallback<(int IdPrivilege, bool IsAssigned)> OnToggleAssign { get; set; }

    [Parameter]
    public EventCallback<int> OnSelectNode { get; set; }

    [Parameter]
    public EventCallback<int> OnDragStartNode { get; set; }

    [Parameter]
    public EventCallback OnDragEndNode { get; set; }

    [Parameter]
    public EventCallback<int> OnDropOnNode { get; set; }

    protected bool IsDragOver { get; private set; }

    protected bool IsSelected => SelectedPrivilegeId == Node.IdPrivilege;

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
}
