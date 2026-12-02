using Microsoft.AspNetCore.Components;
using Vogel.Client.Services;
using Vogel.Shared.Enums;
using Vogel.Shared.Models;

namespace Vogel.Client.Pages.TreeWork.AdmTools.AdmSecurity.AdmPriv;

/// <summary>
/// Code-behind de la vista principal de Administración de Privilegios (/admsec/priv).
/// Inicializa el BlockWork del módulo (fuente única del codename en el frontend) y
/// valida la sesión autenticada y el permiso de lectura antes de cargar el catálogo.
/// </summary>
public partial class AdmPriv : ComponentBase
{
    private const string ModuleRouteAction = "/admsec/priv";

    [Inject]
    protected SessionState SessionState { get; set; } = default!;

    [Inject]
    protected NavigationManager NavigationManager { get; set; } = default!;

    [Inject]
    protected IAdmPrivStateService AdmPrivState { get; set; } = default!;

    protected BlockWork ModuleBlockWork { get; private set; } = new();

    protected bool CanRead =>
        SessionState.IsSystemAdmin &&
        (SessionState.HasPrivilegeAccessByAction(ModuleRouteAction, PrivilegeAction.Read) ||
         SessionState.HasPrivilegeAccess(AdmPrivState.ModuleCodename, PrivilegeAction.Read));

    protected override async Task OnInitializedAsync()
    {
        ModuleBlockWork = CreateBlockWork();

        if (!SessionState.IsAuthenticated)
        {
            AdmPrivState.ClearCatalog();
            NavigationManager.NavigateTo("/login", replace: true);
            return;
        }

        if (!SessionState.IsSystemAdmin)
        {
            AdmPrivState.ClearCatalog();
            NavigationManager.NavigateTo("/", replace: true);
            return;
        }

        var resolvedPrivilege = SessionState.GetPrivilegeByAction(ModuleRouteAction);
        if (!string.IsNullOrWhiteSpace(resolvedPrivilege?.Codename))
        {
            ModuleBlockWork.Codename = resolvedPrivilege.Codename;
        }

        AdmPrivState.SetModuleCodename(ModuleBlockWork.Codename);

        if (SessionState.IsMicroIdSystemAdmin)
        {
            await AdmPrivState.LoadAvailableSystemsAsync();
        }

        if (!CanRead)
        {
            AdmPrivState.ClearCatalog();
            return;
        }

        var pendingError = AdmPrivState.ErrorMessage;
        await AdmPrivState.LoadAsync();
        if (!string.IsNullOrWhiteSpace(pendingError) && string.IsNullOrWhiteSpace(AdmPrivState.ErrorMessage))
        {
            AdmPrivState.SetErrorMessage(pendingError);
        }
    }
}
