using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmRole;

/// <summary>
/// Code-behind de la vista Capture de Administración de Roles.
/// </summary>
public partial class AdmRoleCapture : ComponentBase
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

    protected bool CanCreate =>
        SessionState.IsSystemAdmin &&
        (SessionState.HasPrivilegeAccessByAction(ModuleRouteAction, PrivilegeAction.Create) ||
         SessionState.HasPrivilegeAccess(EffectiveCodename, PrivilegeAction.Create));

    protected void HandleCreateRoleClick()
    {
        if (!CanCreate)
        {
            return;
        }

        AdmRoleState.ClearMessages();
        AdmRoleState.ClearSelectedEditId();
        NavigationManager.NavigateTo("/admsec/role/create");
    }
}
