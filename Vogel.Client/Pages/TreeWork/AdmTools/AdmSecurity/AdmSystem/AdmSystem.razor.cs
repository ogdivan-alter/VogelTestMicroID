using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmSystem;

/// <summary>
/// Code-behind de la vista principal de Administración de Sistemas Soportados (/admsec/system).
/// Impone guard doble obligatorio (IsMicroIdSystemAdmin + permiso Read) antes de renderizar o consultar /api/systems.
/// </summary>
public partial class AdmSystem : ComponentBase
{
    private const string ModuleRouteAction = "/admsec/system";

    [Inject]
    protected SessionState SessionState { get; set; } = default!;

    [Inject]
    protected NavigationManager NavigationManager { get; set; } = default!;

    [Inject]
    protected IAdmSystemStateService AdmSystemState { get; set; } = default!;

    protected BlockWork ModuleBlockWork { get; private set; } = new();

    protected bool CanRead =>
        SessionState.IsMicroIdSystemAdmin &&
        (SessionState.HasPrivilegeAccessByAction(ModuleRouteAction, PrivilegeAction.Read) ||
         SessionState.HasPrivilegeAccess(AdmSystemState.ModuleCodename, PrivilegeAction.Read));

    protected override async Task OnInitializedAsync()
    {
        ModuleBlockWork = CreateBlockWork();

        if (!SessionState.IsAuthenticated)
        {
            AdmSystemState.ClearCatalog();
            NavigationManager.NavigateTo("/login", replace: true);
            return;
        }

        if (!SessionState.IsMicroIdSystemAdmin)
        {
            AdmSystemState.ClearCatalog();
            NavigationManager.NavigateTo("/", replace: true);
            return;
        }

        var resolvedPrivilege = SessionState.GetPrivilegeByAction(ModuleRouteAction);
        if (!string.IsNullOrWhiteSpace(resolvedPrivilege?.Codename))
        {
            ModuleBlockWork.Codename = resolvedPrivilege.Codename;
        }

        AdmSystemState.SetModuleCodename(ModuleBlockWork.Codename);

        if (!CanRead)
        {
            AdmSystemState.ClearCatalog();
            return;
        }

        var pendingError = AdmSystemState.ErrorMessage;
        await AdmSystemState.LoadAsync();
        if (!string.IsNullOrWhiteSpace(pendingError) && string.IsNullOrWhiteSpace(AdmSystemState.ErrorMessage))
        {
            AdmSystemState.SetErrorMessage(pendingError);
        }
    }
}
