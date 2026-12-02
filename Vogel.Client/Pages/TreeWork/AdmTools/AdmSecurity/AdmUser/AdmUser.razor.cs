using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmUser;

/// <summary>
/// Code-behind de la vista principal de Administración de Usuarios (/admsec/user).
/// </summary>
public partial class AdmUser : ComponentBase
{
    private const string ModuleRouteAction = "/admsec/user";

    [Inject]
    protected SessionState SessionState { get; set; } = default!;

    [Inject]
    protected NavigationManager NavigationManager { get; set; } = default!;

    [Inject]
    protected IAdmUserStateService AdmUserState { get; set; } = default!;

    protected BlockWork ModuleBlockWork { get; private set; } = new();

    protected bool CanRead =>
        SessionState.IsSystemAdmin &&
        (SessionState.HasPrivilegeAccessByAction(ModuleRouteAction, PrivilegeAction.Read) ||
         SessionState.HasPrivilegeAccess(AdmUserState.ModuleCodename, PrivilegeAction.Read));

    protected override async Task OnInitializedAsync()
    {
        ModuleBlockWork = CreateBlockWork();

        if (!SessionState.IsAuthenticated)
        {
            AdmUserState.ClearCatalog();
            NavigationManager.NavigateTo("/login", replace: true);
            return;
        }

        if (!SessionState.IsSystemAdmin)
        {
            AdmUserState.ClearCatalog();
            NavigationManager.NavigateTo("/", replace: true);
            return;
        }

        var resolvedPrivilege = SessionState.GetPrivilegeByAction(ModuleRouteAction);
        if (!string.IsNullOrWhiteSpace(resolvedPrivilege?.Codename))
        {
            ModuleBlockWork.Codename = resolvedPrivilege.Codename;
        }

        AdmUserState.SetModuleCodename(ModuleBlockWork.Codename);

        if (SessionState.IsMicroIdSystemAdmin)
        {
            await AdmUserState.LoadAvailableSystemsAsync();
        }

        if (!CanRead)
        {
            AdmUserState.ClearCatalog();
            return;
        }

        var pendingError = AdmUserState.ErrorMessage;
        await AdmUserState.LoadAsync();
        if (!string.IsNullOrWhiteSpace(pendingError) && string.IsNullOrWhiteSpace(AdmUserState.ErrorMessage))
        {
            AdmUserState.SetErrorMessage(pendingError);
        }
    }
}
