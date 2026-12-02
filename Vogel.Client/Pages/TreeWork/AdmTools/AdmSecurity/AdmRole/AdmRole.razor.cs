using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmRole;

/// <summary>
/// Code-behind de la vista principal de Administración de Roles (/admsec/role).
/// </summary>
public partial class AdmRole : ComponentBase
{
    private const string ModuleRouteAction = "/admsec/role";

    [Inject]
    protected SessionState SessionState { get; set; } = default!;

    [Inject]
    protected NavigationManager NavigationManager { get; set; } = default!;

    [Inject]
    protected IAdmRoleStateService AdmRoleState { get; set; } = default!;

    protected BlockWork ModuleBlockWork { get; private set; } = new();

    protected bool CanRead =>
        SessionState.IsSystemAdmin &&
        (SessionState.HasPrivilegeAccessByAction(ModuleRouteAction, PrivilegeAction.Read) ||
         SessionState.HasPrivilegeAccess(AdmRoleState.ModuleCodename, PrivilegeAction.Read));

    protected override async Task OnInitializedAsync()
    {
        ModuleBlockWork = CreateBlockWork();

        if (!SessionState.IsAuthenticated)
        {
            AdmRoleState.ClearCatalog();
            NavigationManager.NavigateTo("/login", replace: true);
            return;
        }

        if (!SessionState.IsSystemAdmin)
        {
            AdmRoleState.ClearCatalog();
            NavigationManager.NavigateTo("/", replace: true);
            return;
        }

        var resolvedPrivilege = SessionState.GetPrivilegeByAction(ModuleRouteAction);
        if (!string.IsNullOrWhiteSpace(resolvedPrivilege?.Codename))
        {
            ModuleBlockWork.Codename = resolvedPrivilege.Codename;
        }

        AdmRoleState.SetModuleCodename(ModuleBlockWork.Codename);

        if (SessionState.IsMicroIdSystemAdmin)
        {
            await AdmRoleState.LoadAvailableSystemsAsync();
        }

        if (!CanRead)
        {
            AdmRoleState.ClearCatalog();
            return;
        }

        var pendingError = AdmRoleState.ErrorMessage;
        await AdmRoleState.LoadAsync();
        if (!string.IsNullOrWhiteSpace(pendingError) && string.IsNullOrWhiteSpace(AdmRoleState.ErrorMessage))
        {
            AdmRoleState.SetErrorMessage(pendingError);
        }
    }
}
