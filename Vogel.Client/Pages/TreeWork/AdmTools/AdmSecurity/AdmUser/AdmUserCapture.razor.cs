using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmUser;

/// <summary>
/// Code-behind de la vista Capture de Administración de Usuarios.
/// </summary>
public partial class AdmUserCapture : ComponentBase
{
    private const string ModuleRouteAction = "/admsec/user";

    [Inject]
    protected SessionState SessionState { get; set; } = default!;

    [Inject]
    protected IAdmUserStateService AdmUserState { get; set; } = default!;

    [Inject]
    protected NavigationManager NavigationManager { get; set; } = default!;

    [Parameter]
    public BlockWork? BlockWork { get; set; }

    private string EffectiveCodename =>
        !string.IsNullOrWhiteSpace(BlockWork?.Codename) ? BlockWork.Codename : AdmUserState.ModuleCodename;

    protected bool CanCreate =>
        SessionState.IsSystemAdmin &&
        (SessionState.HasPrivilegeAccessByAction(ModuleRouteAction, PrivilegeAction.Create) ||
         SessionState.HasPrivilegeAccess(EffectiveCodename, PrivilegeAction.Create));

    protected void HandleCreateUserClick()
    {
        if (!CanCreate)
        {
            return;
        }

        AdmUserState.ClearMessages();
        AdmUserState.ClearSelectedEditId();
        NavigationManager.NavigateTo("/admsec/user/create");
    }
}
