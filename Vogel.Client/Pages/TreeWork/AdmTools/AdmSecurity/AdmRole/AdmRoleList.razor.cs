using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.DTOs;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmRole;

/// <summary>
/// Code-behind de la vista List de Administración de Roles.
/// </summary>
public partial class AdmRoleList : ComponentBase, IDisposable
{
    private const string ModuleRouteAction = "/admsec/role";

    [Inject]
    protected SessionState SessionState { get; set; } = default!;

    [Inject]
    protected IAdmRoleStateService AdmRoleState { get; set; } = default!;

    [Inject]
    protected NavigationManager NavigationManager { get; set; } = default!;

    [Parameter]
    public BlockWork? BlockWork { get; set; }

    private string EffectiveCodename =>
        !string.IsNullOrWhiteSpace(BlockWork?.Codename) ? BlockWork.Codename : AdmRoleState.ModuleCodename;

    private bool HasModuleAccess(PrivilegeAction action) =>
        SessionState.IsSystemAdmin &&
        (SessionState.HasPrivilegeAccessByAction(ModuleRouteAction, action) ||
         SessionState.HasPrivilegeAccess(EffectiveCodename, action));

    protected bool CanRead => HasModuleAccess(PrivilegeAction.Read);

    protected bool CanCreate => HasModuleAccess(PrivilegeAction.Create);

    protected bool CanModify => HasModuleAccess(PrivilegeAction.Modify);

    protected int? ReactivatingRoleId { get; private set; }

    protected bool HasSuccessMessage => !string.IsNullOrWhiteSpace(AdmRoleState.SuccessMessage);

    protected bool HasErrorMessage => !string.IsNullOrWhiteSpace(AdmRoleState.ErrorMessage);

    protected override void OnInitialized()
    {
        AdmRoleState.OnStateChanged += HandleStateChanged;
    }

    protected bool IsActive(RoleAdminItemDto item) =>
        item is not null && string.Equals(item.Status, "A", StringComparison.OrdinalIgnoreCase);

    protected bool IsInactive(RoleAdminItemDto item) =>
        item is not null && string.Equals(item.Status, "I", StringComparison.OrdinalIgnoreCase);

    protected bool IsReactivating(int idRole) => ReactivatingRoleId == idRole;

    protected Task HandlePageChangedAsync(int page)
    {
        AdmRoleState.SetPage(page);
        return Task.CompletedTask;
    }

    protected void HandleEditClick(RoleAdminItemDto item)
    {
        if (!CanModify || !CanRead || !IsActive(item))
        {
            return;
        }

        AdmRoleState.ClearMessages();
        AdmRoleState.SetSelectedEditId(item.IdRole);
        NavigationManager.NavigateTo("/admsec/role/edit");
    }

    protected void HandleViewClick(RoleAdminItemDto item)
    {
        if (!CanRead || !IsActive(item))
        {
            return;
        }

        AdmRoleState.ClearMessages();
        AdmRoleState.SetSelectedEditId(item.IdRole);
        NavigationManager.NavigateTo("/admsec/role/edit");
    }

    protected async Task HandleReactivateClickAsync(RoleAdminItemDto item)
    {
        if (!CanCreate || !IsInactive(item) || ReactivatingRoleId.HasValue)
        {
            return;
        }

        ReactivatingRoleId = item.IdRole;
        StateHasChanged();

        try
        {
            await AdmRoleState.ReactivateAsync(item.IdRole);
        }
        finally
        {
            ReactivatingRoleId = null;
            StateHasChanged();
        }
    }

    protected void DismissAlert() => AdmRoleState.ClearMessages();

    private void HandleStateChanged()
    {
        _ = InvokeAsync(StateHasChanged);
    }

    public void Dispose()
    {
        AdmRoleState.OnStateChanged -= HandleStateChanged;
    }
}
